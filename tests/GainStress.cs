// Synthetic stereo PCM only. Exercise the export processor and live stream
// without playing a sound, opening a microphone or writing a test recording.
using System;
using System.IO;
using System.Linq;
using JohnBeClippin;

internal static class GainStress
{
    const int Ceiling = 29204;

    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    // A short read can even split a 16-bit sample. For the truncation case,
    // advertise a complete final frame but end one byte too soon.
    sealed class Fragmented : MemoryStream
    {
        int reads;
        internal Fragmented(byte[] data) : base(data,false) { }
        public override long Length { get { return (base.Length+3) & ~3L; } }
        public override int Read(byte[] buffer, int offset, int count)
        {
            return base.Read(buffer,offset,Math.Min(count,1 + reads++ * 47 % 251));
        }
    }

    static byte[] Bytes(short[] pcm)
    {
        var result = new byte[pcm.Length*2];
        Buffer.BlockCopy(pcm,0,result,0,result.Length);
        return result;
    }

    static void AutoLevels()
    {
        Check(ClipGain.Auto(new short[] { 0,0,-2,1 }) == -1,"Silence and dither must not trigger Auto");
        // Check both sides of every whole-decibel boundary, including the
        // asymmetric negative extreme which Math.Abs(short.MinValue) rejects.
        for (int db=0; db<=24; db++)
        {
            int boundary = (int)(Ceiling / Math.Pow(10,db/20.0));
            foreach (int peak in new[] { 3, boundary, boundary+1, 32768 })
            {
                var input = new short[] { 0,1,1,(short)-peak };
                int gain = ClipGain.Auto(input);
                Check(gain >= 0 && gain <= 24 && (gain == 0 || peak*Math.Pow(10,gain/20.0) <= Ceiling+.001),
                    "Auto exceeded available headroom at peak " + peak);
                Check(gain == 24 || peak*Math.Pow(10,(gain+1)/20.0) > Ceiling,
                    "Auto left a whole decibel unused at peak " + peak);
                Check(input[3] == -peak,"Auto changed its source");
            }
        }
    }

    static void Fixed(short[] input, int db)
    {
        var pcm = (short[])input.Clone();
        ClipGain.Apply(pcm,db);
        double scale = Math.Pow(10,db/20.0);
        if (db == 0) Check(pcm.SequenceEqual(input),"Unity changed a sample");
        for (int i=0; i<pcm.Length; i+=2)
        {
            int l=input[i], r=input[i+1], a=pcm[i], b=pcm[i+1];
            if (db < 0 || i == 0)
                Check(Math.Abs(a-l*scale)<=1 && Math.Abs(b-r*scale)<=1,"Incorrect gain on a linear sample");
            if (db <= 0) continue;
            Check(Math.Abs(a)<=Ceiling && Math.Abs(b)<=Ceiling && l*a>=0 && r*b>=0,"Overload or polarity reversal");
            Check(Math.Abs(l*b-r*a)<=Math.Abs(l)+Math.Abs(r),"Limiter changed stereo balance");
            if (l==0 || r==0) Check((l!=0 || a==0) && (r!=0 || b==0),"Signal leaked into a silent channel");
        }

        var raw = new Fragmented(Bytes(input));
        using (var stream = new ClipGain { Decibels=db }.Listen(raw))
        {
            var expected = Bytes(pcm);
            var buffer = new byte[16400];
            int[] sizes = { 1,3,83,4097,2,1023,16383 };
            int pos=0, step=0;
            while (pos < expected.Length)
            {
                int size = sizes[step++ % sizes.Length];
                int maximum = Math.Min(size,expected.Length-pos);
                buffer[2] = buffer[3+maximum] = 99;
                Check(stream.Read(buffer,3,0)==0,"Empty read consumed samples");
                int got = stream.Read(buffer,3,size);
                Check(got>0 && got<=maximum && buffer[2]==99 && buffer[3+maximum]==99,"Invalid read or buffer overwrite");
                for (int j=0; j<got; j++)
                    if (expected[pos+j] != buffer[3+j])
                        throw new Exception("Playback differs from export at byte " + (pos+j) + " for " + db + " dB");
                pos += got;
            }
            Check(stream.ReadByte()==-1,"Extra audio after final sample");
        }
        Check(!raw.CanRead,"Gain stream leaked its input");
    }

    static void Changes()
    {
        var control = new ClipGain();
        var block = new byte[1024];
        var pcm = new short[2*History.Rate*6];
        for (int i=0; i<pcm.Length; i+=2) { pcm[i]=500; pcm[i+1]=-500; }
        using (var stream = control.Listen(new Fragmented(Bytes(pcm))))
        {
            for (int i=0; i<900; i++)
            {
                control.Decibels = i < 500 ? (i%2==0 ? 24 : -24) : i < 700 ? 12 : 0;
                ReadBlock(stream,block);
                int left = BitConverter.ToInt16(block,block.Length-4);
                int right = BitConverter.ToInt16(block,block.Length-2);
                Check(left>0 && left<=7925 && Math.Abs(left+right)<=1,"Rapid adjustment broke the stereo signal");
                if (i==699) Check(Math.Abs(left-1991)<=1,"Live playback ignored +12 dB");
                if (i==899) Check(left==500,"Live reset did not return to unity");
            }
        }
    }

    static void ReadBlock(Stream stream, byte[] block)
    {
        for (int offset=0; offset<block.Length;)
        {
            int got = stream.Read(block,offset,block.Length-offset);
            if (got==0) throw new Exception("Unexpected early EOF");
            offset += got;
        }
    }

    public static int Main()
    {
        try
        {
            AutoLevels();
            var random = new Random(93527);
            for (int db=-24; db<=24; db++)
            {
                var pcm = new short[2*(db==24 ? Clips.Limit : 8193)];
                pcm[0]=109; pcm[1]=-371;
                for (int i=2; i<pcm.Length; i++) pcm[i]=(short)random.Next(-32768,32768);
                foreach (int frame in new[] { 1,1023,1024,4095,4096,8192 })
                {
                    pcm[frame*2]=Int16.MinValue;
                    pcm[frame*2+1]=(short)(frame%2==0 ? 0 : 16384);
                }
                Array.Clear(pcm,12000,1025);
                Fixed(pcm,db);
                Fixed(new short[] { -400,127 },db);
            }
            Changes();
            var broken = new Fragmented(new byte[4095]);
            bool rejected = false;
            using (var stream = new ClipGain { Decibels=6 }.Listen(broken))
            {
                try { ReadBlock(stream,new byte[4096]); }
                catch (EndOfStreamException) { rejected=true; }
            }
            Check(rejected && !broken.CanRead,"Truncated stereo input must fail and close");
            Console.WriteLine("Gain passed all 49 levels, Auto boundaries, linked stereo peaks, fragmented reads, 500 rapid changes and truncated PCM.");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
