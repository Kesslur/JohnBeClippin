// Offline stereo PCM fixtures. No capture devices or playback.
using System;
using System.IO;
using System.Linq;
using System.Threading;
using JohnBeClippin;

internal static class TrackMixProbe
{
    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException("Expected " + typeof(T).Name);
    }

    static short[] Full(TrackOverview[] tracks, int frames)
    {
        using (var stream = TrackMix.Full(tracks, frames))
        {
            Check(stream.CanRead && !stream.CanSeek && !stream.CanWrite &&
                stream.Length == frames * 4 && stream.Position == 0, "Raw PCM stream shape");
            var bytes = new byte[frames * 4];
            var buffer = new byte[25003];
            int[] chunks = { 1, 3, 41, 16383, 7, 24999, 18 };
            int pos = 0, iteration = 0;
            Check(stream.Read(buffer, 0, 0) == 0 && stream.Position == 0, "Empty read");
            while (pos < bytes.Length)
            {
                int want = chunks[iteration++ % chunks.Length];
                int expected = Math.Min(want, bytes.Length - pos);
                buffer[2] = buffer[3 + expected] = 123;
                int got = stream.Read(buffer, 3, want);
                Check(got == expected && buffer[2] == 123 && buffer[3 + got] == 123, "Read bounds");
                Buffer.BlockCopy(buffer, 3, bytes, pos, got);
                pos += got;
                Check(stream.Position == pos, "Byte position across partial stereo frames");
            }
            Check(stream.Read(buffer, 0, 1) == 0, "End of mix");
            var result = new short[frames * 2];
            Buffer.BlockCopy(bytes, 0, result, 0, bytes.Length);
            return result;
        }
    }

    static void Levels(string folder)
    {
        string path = Path.Combine(folder, "Peaks.wav");
        short[] data = { 3000, -881, 11585, -11585, 14000, -14000, 16384, -16384, 32767, -32768 };
        Clips.WriteWave(path, data);
        var track = new TrackOverview(path, CancellationToken.None);
        var solo = new[] { track };
        Check(Full(solo, 5).SequenceEqual(data) && TrackMix.Cut(solo, 0, 5).SequenceEqual(data),
            "A single track must be bit-exact at both full-scale extremes");
        var pair = new[] { track, track };
        var mixed = Full(pair, 5);
        Check(mixed.SequenceEqual(TrackMix.Cut(pair, 0, 5)), "Same limiter in both paths");
        Check(mixed.Take(4).SequenceEqual(new short[] { 6000, -1762, 23170, -23170 }),
            "Linear stereo sum below the limiter");
        Check(mixed[4] > 23170 && mixed[4] < 28000 && mixed[4] == -mixed[5] &&
            mixed[6] > mixed[4] && mixed[6] < mixed[8] && mixed[6] == -mixed[7],
            "Gradual, symmetric rolloff without hard clipping");
        var loud = Enumerable.Repeat(track, 12).ToArray();
        var peaks = Full(loud, 5);
        Check(peaks[8] > 32700 && peaks[9] < -32700 &&
            peaks.SequenceEqual(TrackMix.Cut(loud, 0, 5)), "Overload must never wrap");
        Reject<ArgumentException>(() => TrackMix.Cut(new TrackOverview[0], 0, 1));
        Reject<ArgumentException>(() => TrackMix.Full(new[] { track, null }, 1));
        Reject<ArgumentOutOfRangeException>(() => TrackMix.Full(solo, 0));
        Reject<ArgumentOutOfRangeException>(() => TrackMix.Full(solo, Int32.MaxValue));
        Reject<ArgumentOutOfRangeException>(() => TrackMix.Cut(solo, 0, 0));
        Reject<ArgumentOutOfRangeException>(() => TrackMix.Cut(solo, -1, 1));
        Reject<ArgumentOutOfRangeException>(() => TrackMix.Cut(solo, 0, Clips.Limit + 1));
        Reject<ArgumentOutOfRangeException>(() => TrackMix.Cut(solo, Int32.MaxValue, 2));
    }

    static void Zoom(string folder)
    {
        const int rate = History.Rate, bars = TrackOverview.Bars;
        const int frames = 30 * rate, span = rate / 4;
        int start = 22 * rate + 17;
        var audio = new short[frames * 2];
        audio[0] = Int16.MinValue;
        audio[audio.Length-1] = Int16.MaxValue;
        var expected = new int[bars];
        for (int bar = 0; bar < bars; bar++)
        {
            // One hit at the center of each non-silent bar, about 2 ms apart.
            int frame = start + (2 * bar + 1) * span / (2 * bars);
            expected[bar] = bar % 3 == 0 ? 0 : 1200 + 119 * bar;
            audio[frame*2 + bar%2] = (short)-expected[bar];
        }
        string path = Path.Combine(folder,"Zoom.wav");
        Clips.WriteWave(path,audio);
        var track = new TrackOverview(path,CancellationToken.None);
        var peaks = new int[bars];
        using (File.Open(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
        {
            track.DetailPeaks(start,span,peaks);
            Check(peaks.SequenceEqual(expected),"Resolve individual hits without reopening the 30-second WAV");
            track.DetailPeaks(0,span,peaks);
            Check(peaks.First() == 32768 && peaks.Skip(1).All(p => p == 0),"Zoom at the first sample");
            track.DetailPeaks(frames-span,span,peaks);
            Check(peaks.Last() == 32767 && peaks.Take(bars-1).All(p => p == 0),"Zoom at the last sample");
            track.DetailPeaks(rate,frames-2*rate,peaks);
            Check(peaks.Max() == expected.Max(),"Keep peaks in wide zoomed views");
            track.DetailPeaks(0,frames,peaks);
            Check(peaks.SequenceEqual(track.Peaks),"Reset zoom to the exact overview");
        }
        Reject<ArgumentOutOfRangeException>(() => track.DetailPeaks(-1,span,peaks));
        Reject<ArgumentOutOfRangeException>(() => track.DetailPeaks(frames-span+1,span,peaks));
    }

    static void Timeline(string folder)
    {
        var rng = new Random(191);
        int frames = Clips.Limit + 8397, shorter = 2 * History.Rate + 17;
        string path = Path.Combine(folder, "Track.wav");
        string second = Path.Combine(folder, "Import.wav");
        var a = new short[frames * 2];
        var b = new short[shorter * 2];
        for (int i = 0; i < a.Length; i++) a[i] = (short)rng.Next(-9000, 9000);
        for (int i = 0; i < b.Length; i++) b[i] = (short)rng.Next(-9000, 9000);
        Clips.WriteWave(path, a);
        Clips.WriteWave(second, b);
        var native = new TrackOverview(path, CancellationToken.None);
        var imported = new TrackOverview(second, CancellationToken.None, true);
        File.Delete(second); // Imports use a private decoded snapshot.
        var tracks = new[] { native, imported };
        var solo = new[] { imported };
        var full = Full(tracks, frames);
        var padded = Full(solo, frames);
        for (int i = 0; i < full.Length; i++)
        {
            int value = i < b.Length ? b[i] : 0;
            Check(full[i] == a[i] + value && padded[i] == value, "Stereo alignment and zero padding");
        }
        Check(Full(new[] { imported, native }, frames).SequenceEqual(full), "Order independence");
        Check(imported.Frames == shorter && native.Frames == frames, "Real lengths remain unchanged");
        var peaks = new int[TrackOverview.Bars];
        foreach (int width in new[] { 119, History.Rate / 4, 12 * History.Rate })
        foreach (int start in new[] { 0, 17, shorter - 29, shorter, frames })
        {
            imported.DetailPeaks(start,width,peaks);
            int i = 2*start;
            for (int bar = 0; bar < peaks.Length; bar++)
            {
                int stop = Math.Min(b.Length,2*(start + width*(bar+1)/peaks.Length));
                int peak = 0;
                while (i < stop) peak = Math.Max(peak,Math.Abs((int)b[i++]));
                Check(peak == peaks[bar],"Fine trim must match exact imported peaks through padded silence");
            }
        }
        Check(TrackMix.Cut(solo, shorter - 1, 2).SequenceEqual(new short[] { b[b.Length-2], b[b.Length-1], 0, 0 }),
            "Partial final cut");
        Check(TrackMix.Cut(solo, shorter, 23).All(s => s == 0), "Cut within padding");
        for (int step = 0; step < 64; step++)
        {
            int start = step == 0 ? 135 : rng.Next(frames);
            int count = step == 0 ? Clips.Limit : rng.Next(1, Math.Min(8192, frames - start) + 1);
            var cut = TrackMix.Cut(tracks, start, count);
            Check(cut.Length == count * 2, "Exact cut length");
            for (int i = 0; i < cut.Length; i++) Check(cut[i] == full[start*2+i], "Cut and full disagreement");
        }

        var stream = TrackMix.Full(tracks, frames);
        Reject<ArgumentNullException>(() => stream.Read(null, 0, 0));
        Reject<ArgumentOutOfRangeException>(() => stream.Read(new byte[1], 1, Int32.MaxValue));
        Check(stream.ReadByte() >= 0, "Early playback stop");
        stream.Dispose();
        stream.Dispose();
        Check(!stream.CanRead, "Disposed stream");
        Reject<ObjectDisposedException>(() => stream.ReadByte());
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }

        string stale = Path.Combine(folder, "Stale.wav");
        Clips.WriteWave(stale, b);
        tracks[1] = new TrackOverview(stale, CancellationToken.None);
        File.SetLastWriteTimeUtc(stale, File.GetLastWriteTimeUtc(stale).AddMinutes(-5));
        Reject<InvalidDataException>(() => TrackMix.Full(tracks, frames));
        Reject<InvalidDataException>(() => TrackMix.Cut(tracks, 0, 1));
        Reject<InvalidDataException>(() => TrackMix.Cut(tracks, shorter + 1, 1));
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
    }

    [MTAThread]
    static int Main()
    {
        var folder = Path.Combine(Path.GetTempPath(), "TrackMix-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            Levels(folder);
            Zoom(folder);
            Timeline(folder);
            Console.WriteLine("Track mixing passed: levels, cached zoom, 64 cuts, uneven imports, odd reads, stale files and disposal.");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally
        {
            foreach (var file in Directory.GetFiles(folder, "*.wav")) File.Delete(file);
            Directory.Delete(folder);
        }
    }
}
