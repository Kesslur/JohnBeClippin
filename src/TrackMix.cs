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

        static void Add(long[] sum, short[] pcm, int samples)
        {
            for (int i = 0; i < samples; i++) sum[i] += pcm[i];
        }

        static void Render(long[] sum, short[] pcm, int samples)
        {
            // Unity gain up to -3 dBFS, then roll off smoothly toward full scale.
            // Only the combined signal is limited, never an individual track.
            const int knee = 23170, room = Int16.MaxValue - knee;
            for (int i = 0; i < samples; i++)
            {
                long v = sum[i];
                if (v > knee || v < -knee)
                {
                    double excess = (Math.Abs(v) - knee) / (double)room;
                    v = Math.Sign(v) * (knee + (int)Math.Round(room * Math.Tanh(excess)));
                }
                pcm[i] = (short)v;
            }
        }

        internal static short[] Cut(TrackOverview[] tracks, int start, int count)
        {
            Validate(tracks);
            if (count < 1 || count > Clips.Limit) throw new ArgumentOutOfRangeException("count");
            if (start < 0 || start > MaxFrames - count) throw new ArgumentOutOfRangeException("start");
            long[] sum = tracks.Length == 1 ? null : new long[count * 2];
            short[] result = null;
            foreach (var track in tracks)
            {
                int take = Math.Min(count, track.Frames - start);
                if (take <= 0)
                {
                    // A later selection can lie entirely in this lane's padding.
                    // Still check for a stale file just as full playback does.
                    using (track.FullTrack()) { }
                    continue;
                }
                var cut = track.ReadCut(start, take);
                if (sum == null)
                {
                    if (take < count) Array.Resize(ref cut, count * 2);
                    return cut;
                }
                Add(sum, cut, cut.Length);
                if (take == count) result = cut; // Reuse one of the private copies.
            }
            if (result == null) result = new short[count * 2];
            if (sum != null) Render(sum, result, result.Length);
            return result;
        }

        // Only the handles and source lengths scale with track count. One PCM
        // block doubles as scratch space for every source and the output queue.
        readonly Stream[] inputs;
        readonly int[] sizes;
        readonly byte[] block = new byte[16384];
        readonly short[] pcm;
        readonly long[] sum;
        readonly int length;
        int position, offsetInBlock, buffered;
        bool disposed;

        internal static Stream Full(TrackOverview[] tracks, int frames)
        {
            Validate(tracks);
            if (frames < 1 || frames > MaxFrames) throw new ArgumentOutOfRangeException("frames");
            return new TrackMix(tracks, frames);
        }

        TrackMix(TrackOverview[] tracks, int frames)
        {
            length = frames * FrameBytes;
            inputs = new Stream[tracks.Length];
            sizes = new int[tracks.Length];
            if (tracks.Length > 1)
            {
                pcm = new short[block.Length / 2];
                sum = new long[pcm.Length];
            }
            try
            {
                for (int i = 0; i < inputs.Length; i++)
                {
                    inputs[i] = tracks[i].FullTrack();
                    sizes[i] = tracks[i].Frames * FrameBytes;
                }
            }
            catch { Dispose(); throw; }
        }

        void Fill()
        {
            offsetInBlock = 0;
            buffered = Math.Min(length - position, block.Length);
            if (sum != null) Array.Clear(sum, 0, buffered / 2);
            for (int i = 0; i < inputs.Length; i++)
            {
                int size = Math.Max(0, Math.Min(buffered, sizes[i] - position));
                for (int read = 0; read < size;)
                {
                    int n = inputs[i].Read(block, read, size - read);
                    if (n == 0) throw new EndOfStreamException("A selected track is incomplete.");
                    read += n;
                }
                if (sum == null)
                {
                    Array.Clear(block, size, buffered - size);
                    return;
                }
                Buffer.BlockCopy(block, 0, pcm, 0, size);
                Add(sum, pcm, size / 2);
            }
            Render(sum, pcm, buffered / 2);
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
