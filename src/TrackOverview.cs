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
        readonly short[] importedPcm;
        // A 10 ms peak cache keeps fine trimming responsive without holding
        // another full five-minute PCM recording in memory.
        const int PeakFrames = History.Rate / 100;
        internal const int FineTrimThreshold = 30 * History.Rate;
        readonly ushort[] detailPeaks;
        internal const int ImportLimit = 10 * 60 * History.Rate;
        static readonly SemaphoreSlim ImportSlot = new SemaphoreSlim(1,1);

        public TrackOverview(string path, CancellationToken cancel, bool imported = false, int remaining = ImportLimit)
        {
            this.path = path;
            // Keep an imported snapshot for exact preview and export, without
            // locking or rewriting the original. Limit concurrent large decodes.
            if (imported)
            {
                ImportSlot.Wait(cancel);
                try
                {
                    if (remaining < 1) throw new InvalidDataException("Choose up to 10 minutes across all tracks.");
                    importedPcm = AudioFile.Decode(path, Math.Min(ImportLimit,remaining), false, cancel);
                }
                finally { ImportSlot.Release(); }
            }
            using (var f = imported ? null : new BinaryReader(File.OpenRead(path)))
            {
                if (imported) Frames = importedPcm.Length / 2;
                else
                {
                    modified = File.GetLastWriteTimeUtc(path);
                    Frames = Clips.ValidateWave(f) / 4;
                }
                // Even a short import can share a long timeline with other tracks.
                if (imported || Frames > FineTrimThreshold)
                    detailPeaks = new ushort[(Frames + PeakFrames - 1) / PeakFrames];
                var block = imported ? null : new byte[32768];
                var pcm = importedPcm ?? new short[block.Length/2];
                int pos = 0, last = -1;
                for (int bin = 0; bin < Bars; bin++)
                {
                    int end = (int)((long)Frames * (bin + 1) / Bars);
                    int peak = 0;
                    while (pos < end)
                    {
                        cancel.ThrowIfCancellationRequested();
                        int count = Math.Min(end - pos, 8192);
                        if (!imported)
                        {
                            ReadBlock(f, block, count * 4);
                            Buffer.BlockCopy(block, 0, pcm, 0, count * 4);
                        }
                        int offset = imported ? pos * 2 : 0;
                        for (int i = 0; i < count; i++)
                        {
                            int l = pcm[offset+i*2], r = pcm[offset+i*2+1];
                            int sample = Math.Max(Math.Abs(l), Math.Abs(r));
                            if (detailPeaks != null)
                            {
                                int index = (pos + i) / PeakFrames;
                                if (sample > detailPeaks[index]) detailPeaks[index] = (ushort)sample;
                            }
                            if (sample > peak) peak = sample;
                            if (sample > 32) last = pos + i;
                        }
                        pos += count;
                    }
                    Peaks[bin] = peak;
                }
                SuggestedStart = imported ? 0 : Clips.AutoStart(Frames,last);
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

        // The detail waveform also supplies aligned peaks for padded imports.
        // Reuse that snapshot without re-decoding the file or allocating a cut.
        internal void DetailPeaks(int start, int count, int[] peaks)
        {
            int limit = importedPcm == null ? Frames : ImportLimit;
            if (detailPeaks == null || count < 1 || start < 0 || start > limit - count)
                throw new ArgumentOutOfRangeException("start");
            if (importedPcm == null)
            {
                int bin = start / PeakFrames;
                for (int bar = 0; bar < peaks.Length; bar++)
                {
                    int end = start + (int)((long)count * (bar + 1) / peaks.Length);
                    int stop = (end + PeakFrames - 1) / PeakFrames;
                    int peak = 0;
                    while (bin < stop) peak = Math.Max(peak,(int)detailPeaks[bin++]);
                    peaks[bar] = peak;
                }
                return;
            }
            // Imported tracks retain the samples. Read only partial bins at
            // each bar's edges to preserve exact peaks, even on padded tracks.
            int pos = start;
            for (int bar = 0; bar < peaks.Length; bar++)
            {
                int peak = 0;
                int end = Math.Min(Frames, start + (int)((long)count * (bar + 1) / peaks.Length));
                while (pos < end)
                {
                    int bin = pos / PeakFrames;
                    int stop = Math.Min(end,(bin + 1) * PeakFrames);
                    if (detailPeaks[bin] > peak)
                    {
                        if (stop - pos == PeakFrames) peak = detailPeaks[bin];
                        else for (int i = pos * 2; i < stop * 2; i++)
                            peak = Math.Max(peak, Math.Abs((int)importedPcm[i]));
                    }
                    pos = stop;
                }
                peaks[bar] = peak;
            }
        }

        internal Stream FullTrack()
        {
            // The imported buffer is immutable and already in playback format.
            if (importedPcm != null) return new PcmStream(importedPcm);
            var file = File.OpenRead(path);
            try
            {
                using (var f = new BinaryReader(file,System.Text.Encoding.UTF8,true))
                {
                    if (Clips.ValidateWave(f) / 4 != Frames || File.GetLastWriteTimeUtc(path) != modified)
                        throw new InvalidDataException("The selected track has changed. Reopen the clip.");
                }
                return file; // positioned directly after the WAV header
            }
            catch { file.Dispose(); throw; }
        }

        public short[] ReadCut(int start, int count)
        {
            if (importedPcm != null)
            {
                if (count < 1 || count > Clips.Limit || start < 0 || start > Frames-count)
                    throw new InvalidDataException("Choose a valid selection up to 4.9 seconds long.");
                var selection = new short[count*2];
                Buffer.BlockCopy(importedPcm,start*4,selection,0,count*4);
                return selection;
            }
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
