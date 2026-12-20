using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using JohnBeClippin;

internal static class AudioFileProbe
{
    const int Rate = 44100;

    static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Expected the audio input to be rejected.");
    }

    static short[] Generate(int rate, int channels)
    {
        short[] data = new short[rate * channels];
        for (int i = 0; i < rate; i++)
        {
            data[i*channels] = (short)(12500 * Math.Sin(i*440*2*Math.PI / rate));
            if (channels == 2) data[i*channels+1] = (short)(4000 * Math.Sin(i*880*2*Math.PI / rate));
        }
        return data;
    }

    static short[] WriteWave(string file, int rate, int channels)
    {
        short[] data = Generate(rate, channels);
        using (var w = new BinaryWriter(File.Create(file)))
        {
            w.Write(0x46464952); w.Write(36 + data.Length * 2); w.Write(0x45564157);
            w.Write(0x20746D66); w.Write(16); w.Write((short)1); w.Write((short)channels);
            w.Write(rate); w.Write(rate * channels * 2); w.Write((short)(channels * 2)); w.Write((short)16);
            w.Write(0x61746164); w.Write(data.Length * 2);
            foreach (short sample in data) w.Write(sample);
        }
        return data;
    }

    static short[] Decode(string file)
    {
        return AudioFile.Decode(file, 2 * Rate, false, CancellationToken.None);
    }

    [MTAThread]
    static int Main()
    {
        string home = AppDomain.CurrentDomain.BaseDirectory;
        string root = Path.Combine(home, "AudioFileTest-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            string stereo = Path.Combine(root, "Stereo & left #1.wav");
            string mono = Path.Combine(root, "Mono.WAV");
            string mp3 = Path.Combine(root, "Compressed.mp3");
            string bad = Path.Combine(root, "Broken.wav");
            var original = WriteWave(stereo, Rate, 2);
            WriteWave(mono, 48000, 1);
            Check(Decode(stereo).SequenceEqual(original), "Stereo WAV preserves both channels.");
            Check(AudioFile.Decode(stereo, Rate, false, CancellationToken.None).SequenceEqual(original),
                "An exact duration match fits.");
            Reject(() => AudioFile.Decode(stereo, Rate - 1, false, CancellationToken.None));
            var trimmed = AudioFile.Decode(stereo, 3141, true, CancellationToken.None);
            Check(trimmed.SequenceEqual(original.Take(6282)), "Short custom sounds stop at the frame cap.");
            Console.WriteLine("PCM WAV, exact duration and truncation passed.");
            var converted = Decode(mono);
            Check(Math.Abs(converted.Length / 2 - Rate) < 64 && converted.Max() > 5000,
                "48 kHz mono converts to 44.1 kHz stereo. Got " + converted.Length / 2 + " frames.");
            for (int i = 0; i < converted.Length; i += 2)
                Check(Math.Abs(converted[i] - converted[i+1]) <= 3, "Mono is audible on both sides.");
            Console.WriteLine("Mono resampling passed.");
            Mp3.Write(mp3, original);
            var decoded = Decode(mp3);
            Check(decoded.Length >= 2 * (Rate - 2048) && decoded.Length <= 2 * (Rate + 4608) &&
                  decoded.Max() > 5000, "Reopen the recorder's own MP3.");
            Console.WriteLine("MP3 round trip passed.");
            File.WriteAllBytes(bad, new byte[64]);
            Reject(() => Decode(bad));
            File.WriteAllText(bad, "RIFFxxxxWAVEinvalid");
            Reject(() => Decode(bad));
            Reject(() => Decode(Path.Combine(root, "playlist.m3u")));
            Reject(() => Decode("https://example.invalid/sample.mp3"));
            Reject(() => Decode(@"\\example.invalid\share\sample.wav"));
            File.WriteAllText(bad, "#EXTM3U\nnot-a-clip.mp3");
            Reject(() => Decode(bad));
            File.WriteAllBytes(bad, new byte[0]);
            Reject(() => Decode(bad));
            var cancelled = new CancellationToken(true);
            try
            {
                AudioFile.Decode(mp3, Rate, true, cancelled);
                throw new Exception("Cancelled operation ran.");
            }
            catch (OperationCanceledException) { }
            Parallel.For(0, 10, new ParallelOptions { MaxDegreeOfParallelism = 2 },
                i => Check(Decode(i % 2 == 0 ? mono : mp3).Length > Rate, "Concurrent reads."));
            Console.WriteLine("Invalid data, cancellation and concurrent imports passed.");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally
        {
            if (Directory.Exists(root) && Path.GetDirectoryName(root) == home.TrimEnd('\\') &&
                Path.GetFileName(root).StartsWith("AudioFileTest-", StringComparison.Ordinal))
                Directory.Delete(root, true);
        }
    }
}
