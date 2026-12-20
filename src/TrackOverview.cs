using System;
using System.IO;
using System.Threading;

namespace JohnBeClippin
{
    // Keep only the peaks for display. Preview/export read the requested frames
    // directly, even when a long clip has many separate application tracks.
    internal sealed class TrackOverview
    {
        public const int Bars = 119;
        public readonly int[] Peaks = new int[Bars];
        public readonly int Frames, SuggestedStart;
        readonly string path;
        readonly DateTime modified;

        public TrackOverview(string path, CancellationToken cancel)
        {
            this.path = path;
            using (var f = new BinaryReader(File.OpenRead(path)))
            {
                modified = File.GetLastWriteTimeUtc(path);
                Frames = Clips.ValidateWave(f) / 4;
                var block = new byte[32768];
                var pcm = new short[block.Length/2];
                int pos = 0, last = -1;
                for (int bin = 0; bin < Bars; bin++)
                {
                    int end = Frames * (bin + 1) / Bars;
                    int peak = 0;
                    while (pos < end)
                    {
                        cancel.ThrowIfCancellationRequested();
                        int count = Math.Min(end - pos, block.Length / 4);
                        ReadBlock(f, block, count * 4);
                        Buffer.BlockCopy(block, 0, pcm, 0, count * 4);
                        for (int i = 0; i < count; i++)
                        {
                            int l = pcm[i*2], r = pcm[i*2+1];
                            int sample = Math.Max(Math.Abs(l), Math.Abs(r));
                            if (sample > peak) peak = sample;
                            if (sample > 32) last = pos + i;
                        }
                        pos += count;
                    }
                    Peaks[bin] = peak;
                }
                SuggestedStart = Clips.AutoStart(Frames,last);
            }
        }

        static void ReadBlock(BinaryReader f, byte[] block, int bytes)
        {
            int pos = 0;
            while (pos < bytes)
            {
                int got = f.Read(block,pos,bytes-pos);
                if (got == 0) throw new EndOfStreamException("This track is incomplete.");
                pos += got;
            }
        }

        public short[] ReadCut(int start, int count)
        {
            using (var f = new BinaryReader(File.OpenRead(path)))
            {
                // A source may have been replaced since the editor drew its peaks.
                // Keep the read handle open throughout the check and the cut.
                if (Clips.ValidateWave(f) / 4 != Frames || File.GetLastWriteTimeUtc(path) != modified ||
                    count < 1 || count > Clips.Limit || start < 0 || start > Frames-count)
                    throw new InvalidDataException("The selected track has changed. Reopen the clip.");
                f.BaseStream.Seek(start*4,SeekOrigin.Current);
                var block = new byte[count*4];
                ReadBlock(f,block,block.Length);
                var cut = new short[count*2];
                Buffer.BlockCopy(block,0,cut,0,block.Length);
                return cut;
            }
        }
    }
}
