using System;
using System.IO;

namespace JohnBeClippin
{
    // Full playback and short previews share the same sample math. The result
    // doesn't depend on the selection, the read size or the order of the lanes.
    internal sealed class TrackMix : Stream
    {
        const int FrameBytes = 4;
        const int MaxFrames = Int32.MaxValue / FrameBytes;

        static void Validate(TrackOverview[] tracks)
        {
            if (tracks == null || tracks.Length == 0)
                throw new ArgumentException("Select at least one audio track.");
            foreach (var track in tracks)
                if (track == null) throw new ArgumentException("Wait for the selected tracks to load.");
        }

        // Accumulate before limiting so opposite signals can cancel even when
        // a boosted lane by itself would exceed the 16-bit output range.
        const long Unity = 1L << 24;

        sealed class Fader
        {
            readonly ClipGain control;
            long scale, target;
            int db, ramp;

            internal Fader(ClipGain control)
            {
                this.control = control;
                db = control == null ? 0 : control.Decibels;
                scale = target = Scale(db);
            }

            static long Scale(int value)
            {
                return (long)Math.Round(Unity * Math.Pow(10,value / 20.0));
            }

            internal void Add(long[] sum, short[] samples, int size)
            {
                int next = control == null ? 0 : control.Decibels;
                if (next != db)
                {
                    db = next;
                    target = Scale(next);
                    ramp = History.Rate / 200; // five milliseconds per change
                }
                int i = 0;
                while (ramp > 0 && i < size)
                {
                    scale += (target - scale) / ramp--;
                    sum[i] += samples[i] * scale;
                    sum[i+1] += samples[i+1] * scale;
                    i += 2;
                }
                for (; i < size; i++) sum[i] += samples[i] * scale;
            }
        }

        void Render(int samples)
        {
            // Keep single tracks bit-exact at unity. For a solo boost the
            // original sample is the floor for the soft knee, so raising
            // the fader never makes a loud sample quieter.
            for (int i = 0; i < samples; i++)
            {
                int v = (int)Math.Round(sum[i] / (double)Unity);
                int knee = 23170;
                if (inputs.Length == 1) knee = Math.Max(knee,Math.Abs((int)pcm[i]));
                if (v > knee || v < -knee)
                {
                    int room = Int16.MaxValue - knee;
                    if (room <= 0) continue; // solo source is already at full scale
                    double excess = (Math.Abs(v) - knee) / (double)room;
                    v = Math.Sign(v) * (knee + (int)Math.Round(room * Math.Tanh(excess)));
                }
                pcm[i] = (short)v;
            }
        }

        internal static short[] Cut(TrackOverview[] tracks, int start, int count, int[] levelsDb = null)
        {
            Validate(tracks);
            if (levelsDb != null && levelsDb.Length != tracks.Length)
                throw new ArgumentException("Each track needs a volume.");
            ClipGain[] levels = levelsDb == null ? null :
                Array.ConvertAll(levelsDb, db => new ClipGain { Decibels = db });
            // Freeze the levels on export and Auto. Read through the same
            // mixer as playback, including padding for shorter imports.
            using (var stream = new TrackMix(tracks,start,count,levels,true,false))
            {
                var result = new short[count*2];
                var bytes = new byte[16384];
                int n;
                while ((n = stream.Read(bytes,0,bytes.Length)) > 0)
                    Buffer.BlockCopy(bytes,0,result,(int)stream.Position-n,n);
                return result;
            }
        }

        readonly Stream[] inputs;
        readonly int[] sizes;
        readonly Fader[] faders;
        readonly byte[] block = new byte[4096];
        readonly short[] pcm = new short[2048];
        readonly long[] sum = new long[2048];
        readonly int length;
        readonly bool fade;
        int position, offsetInBlock, buffered;
        bool disposed;

        internal static Stream Full(TrackOverview[] tracks, int frames, ClipGain[] levels = null)
        {
            return new TrackMix(tracks,0,frames,levels,false,false);
        }

        internal static Stream Preview(TrackOverview[] tracks, int start, int count, ClipGain[] levels)
        {
            return new TrackMix(tracks,start,count,levels,true,true);
        }

        TrackMix(TrackOverview[] tracks, int start, int frames, ClipGain[] levels, bool cut, bool fade)
        {
            Validate(tracks);
            if (frames < 1 || frames > (cut ? Clips.Limit : MaxFrames)) throw new ArgumentOutOfRangeException("frames");
            if (start < 0 || start > MaxFrames - frames) throw new ArgumentOutOfRangeException("start");
            if (levels != null && levels.Length != tracks.Length) throw new ArgumentException("Each track needs a volume.");
            this.fade = fade;
            length = frames * FrameBytes;
            inputs = new Stream[tracks.Length];
            sizes = new int[tracks.Length];
            faders = new Fader[tracks.Length];
            try
            {
                for (int i = 0; i < inputs.Length; i++)
                {
                    int at = Math.Min(start,tracks[i].Frames);
                    inputs[i] = tracks[i].FullTrack(at);
                    sizes[i] = (tracks[i].Frames-at) * FrameBytes;
                    faders[i] = new Fader(levels == null ? null : levels[i]);
                }
            }
            catch { Dispose(); throw; }
        }

        void Fill()
        {
            offsetInBlock = 0;
            buffered = Math.Min(length - position, block.Length);
            Array.Clear(sum, 0, buffered / 2);
            for (int i = 0; i < inputs.Length; i++)
            {
                int size = Math.Max(0, Math.Min(buffered, sizes[i] - position));
                for (int read = 0; read < size;)
                {
                    int n = inputs[i].Read(block, read, size - read);
                    if (n == 0) throw new EndOfStreamException("A selected track is incomplete.");
                    read += n;
                }
                Buffer.BlockCopy(block, 0, pcm, 0, size);
                faders[i].Add(sum,pcm,size/2);
            }
            Render(buffered / 2);
            if (fade) Clips.FadeEdges(pcm,position/FrameBytes,buffered/FrameBytes,length/FrameBytes);
            Buffer.BlockCopy(pcm, 0, block, 0, buffered);
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (disposed) throw new ObjectDisposedException("TrackMix");
            if (buffer == null) throw new ArgumentNullException("buffer");
            if (offset < 0 || offset > buffer.Length) throw new ArgumentOutOfRangeException("offset");
            if (count < 0 || count > buffer.Length - offset) throw new ArgumentOutOfRangeException("count");
            int total = Math.Min(count, length - position);
            for (int copied = 0; copied < total;)
            {
                if (offsetInBlock == buffered)
                {
                    try { Fill(); }
                    catch { Dispose(); throw; }
                }
                int take = Math.Min(total - copied, buffered - offsetInBlock);
                Buffer.BlockCopy(block, offsetInBlock, buffer, offset + copied, take);
                position += take;
                copied += take;
                offsetInBlock += take;
            }
            return total;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !disposed)
            {
                disposed = true;
                foreach (var input in inputs) if (input != null) input.Dispose();
            }
            base.Dispose(disposing);
        }

        public override bool CanRead { get { return !disposed; } }
        public override bool CanWrite { get { return false; } }
        public override bool CanSeek { get { return false; } }
        public override long Length { get { return length; } }
        public override long Position
        {
            get { return position; }
            set { throw new NotSupportedException(); }
        }
        public override void Flush() { }
        public override long Seek(long position, SeekOrigin origin) { throw new NotSupportedException(); }
        public override void SetLength(long length) { throw new NotSupportedException(); }
        public override void Write(byte[] input, int index, int count) { throw new NotSupportedException(); }
    }
}
