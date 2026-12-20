using System;
using System.IO;
using System.Threading;

namespace JohnBeClippin
{
    // One setting per editor session. Playback reads changes on its worker.
    // An export snapshots the setting when the user presses Export.
    internal sealed class ClipGain
    {
        internal const int MaxDb = 24;
        const int Ceiling = 29204; // -1 dBFS sample peak for boosted audio
        int decibels;

        internal int Decibels
        {
            get { return Volatile.Read(ref decibels); }
            set { Validate(value); Volatile.Write(ref decibels,value); }
        }

        static void Validate(int db)
        {
            if (db < -MaxDb || db > MaxDb) throw new ArgumentOutOfRangeException("db");
        }

        // Use the actual faded stereo mix so cancellation and overlapping
        // voices are accounted for. Leave silence (including dither) alone.
        internal static int Auto(short[] samples)
        {
            int peak = 0;
            foreach (short s in samples) peak = Math.Max(peak,Math.Abs((int)s));
            if (peak <= 2) return -1;
            int db = (int)Math.Floor(20 * Math.Log10((double)Ceiling / peak));
            return Math.Max(0,Math.Min(MaxDb,db));
        }

        internal static void Apply(short[] samples, int db)
        {
            Validate(db);
            if (samples == null || samples.Length % 2 != 0) throw new ArgumentException("Expected stereo audio.");
            if (db != 0) new Processor(db).Process(samples,samples.Length,db);
        }

        internal Stream Listen(Stream source) { return new GainStream(source,this); }

        sealed class Processor
        {
            // A change during playback ramps over 5 ms. After a loud peak,
            // recover smoothly with an 80 ms time constant. Both channels
            // always receive the same gain to preserve stereo placement.
            const int RampFrames = History.Rate / 200;
            const double Recovery = 1 / (.080 * History.Rate);
            int setting, ramp;
            double gain, target;

            internal Processor(int db)
            {
                setting = db;
                gain = target = Math.Pow(10,db/20.0);
            }

            internal void Process(short[] pcm, int length, int db)
            {
                if (db != setting)
                {
                    setting = db;
                    target = Math.Pow(10,db/20.0);
                    ramp = RampFrames;
                }
                if (db == 0 && ramp == 0) return;
                for (int i = 0; i < length; i += 2)
                {
                    if (ramp > 0)
                    {
                        gain += (target - gain) / ramp;
                        if (--ramp == 0) gain = target;
                    }
                    else if (gain != target) gain += (target - gain) * Recovery;

                    int left = pcm[i], right = pcm[i+1];
                    if (db > 0 || gain > 1)
                    {
                        int peak = Math.Max(Math.Abs(left),Math.Abs(right));
                        if (peak * gain > Ceiling) gain = (double)Ceiling / peak;
                    }
                    pcm[i] = (short)Math.Round(left * gain);
                    pcm[i+1] = (short)Math.Round(right * gain);
                }
            }
        }

        // Stage whole stereo frames independently of the consumer's read size.
        // Full playback stays streaming even for a ten-minute import.
        sealed class GainStream : Stream
        {
            readonly Stream source;
            readonly ClipGain level;
            readonly Processor processor;
            readonly byte[] bytes = new byte[4096];
            readonly short[] samples = new short[2048];
            readonly long length;
            long position;
            int offset, available;
            bool disposed;

            internal GainStream(Stream source, ClipGain level)
            {
                this.source = source;
                this.level = level;
                processor = new Processor(level.Decibels);
                length = source.Length;
                if (length % 4 != 0)
                {
                    source.Dispose();
                    throw new InvalidDataException("Incomplete stereo frame.");
                }
            }

            void Fill()
            {
                int size = (int)Math.Min(length-position,bytes.Length);
                for (int read = 0; read < size;)
                {
                    int n = source.Read(bytes,read,size-read);
                    if (n == 0) throw new EndOfStreamException("A selected track is incomplete.");
                    read += n;
                }
                Buffer.BlockCopy(bytes,0,samples,0,size);
                processor.Process(samples,size/2,level.Decibels);
                Buffer.BlockCopy(samples,0,bytes,0,size);
                offset = 0;
                available = size;
            }

            public override int Read(byte[] buffer, int index, int count)
            {
                if (disposed) throw new ObjectDisposedException("GainStream");
                if (buffer == null) throw new ArgumentNullException("buffer");
                if (index < 0 || index > buffer.Length) throw new ArgumentOutOfRangeException("index");
                if (count < 0 || count > buffer.Length - index) throw new ArgumentOutOfRangeException("count");
                int total = (int)Math.Min(count,length-position);
                for (int i = 0; i < total;)
                {
                    if (available == 0) Fill();
                    int n = Math.Min(available,total-i);
                    Buffer.BlockCopy(bytes,offset,buffer,index+i,n);
                    offset += n;
                    available -= n;
                    position += n;
                    i += n;
                }
                return total;
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing && !disposed) { disposed = true; source.Dispose(); }
                base.Dispose(disposing);
            }

            public override long Length { get { return length; } }
            public override long Position
            {
                get { return position; }
                set { throw new NotSupportedException(); }
            }
            public override bool CanRead { get { return !disposed; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return false; } }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
            public override void SetLength(long value) { throw new NotSupportedException(); }
            public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
        }
    }
}
