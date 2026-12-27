using System;
using System.Diagnostics;
using System.IO;
using JohnBeClippin;

// Standalone encoder check. Compile with src/Mp3.cs and run on Windows x64.
internal static class Mp3Probe
{
    const int Rate = 44100;
    const int DiscordFrames = Rate * 49 / 10;

    static double Inspect(byte[] mp3)
    {
        int offset = 0, frames = 0;
        if (mp3.Length >= 10 && mp3[0] == 'I' && mp3[1] == 'D' && mp3[2] == '3')
        {
            // The ID3v2 header uses a 28-bit sync-safe size, excluding the header.
            for (int i = 6; i < 10; i++) offset = (offset << 7) | mp3[i];
            offset += 10;
        }
        while (offset < mp3.Length)
        {
            if (mp3.Length - offset == 128 && mp3[offset] == 'T' && mp3[offset+1] == 'A' && mp3[offset+2] == 'G')
                break;
            // MPEG-1 Layer III, stereo or joint stereo, 44.1 kHz, 160 kbps.
            if (offset + 4 > mp3.Length || mp3[offset] != 0xff || (mp3[offset+1] & 0xfe) != 0xfa ||
                (mp3[offset+2] & 0xfc) != 0xa0 || (mp3[offset+3] >> 6) > 1)
                throw new InvalidDataException("Unexpected MP3 header at byte " + offset);
            offset += 144 * 160000 / Rate + ((mp3[offset+2] >> 1) & 1);
            if (offset > mp3.Length) throw new InvalidDataException("Incomplete final MP3 frame.");
            frames++;
        }
        return frames * 1152.0 / Rate;
    }

    static void Encode(int frameCount)
    {
        short[] samples = new short[frameCount * 2];
        for (int i = 0; i < frameCount; i++)
        {
            samples[i * 2] = (short)(Math.Sin(2 * Math.PI * 440 * i / Rate) * 15000);
            samples[i * 2 + 1] = (short)(Math.Sin(2 * Math.PI * 660 * i / Rate) * 15000);
        }
        string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "MP3 test " + Guid.NewGuid().ToString("N") + ".mp3");
        try
        {
            var timer = Stopwatch.StartNew();
            Mp3.Write(path, samples);
            timer.Stop();
            byte[] bytes = File.ReadAllBytes(path);
            double seconds = Inspect(bytes);
            double input = (double)frameCount / Rate;
            // Allow encoder padding, retaining the five-second ceiling for Discord cuts.
            if (seconds < input || seconds > input + 0.1 || (frameCount <= DiscordFrames && seconds > 5) ||
                bytes.Length > 512000)
                throw new InvalidDataException("Unexpected encoded duration or file size.");
            Console.WriteLine("{0} input frames, {1:F4} s with padding, {2} bytes, {3} ms elapsed",
                frameCount, seconds, bytes.Length, timer.ElapsedMilliseconds);
        }
        finally { File.Delete(path); }
    }

    [MTAThread]
    static int Main()
    {
        try
        {
            foreach (int frames in new int[] { Rate / 10, Rate, Rate * 3 + 17, DiscordFrames - 1, DiscordFrames,
                DiscordFrames + 1, Rate * 10 - 1, Rate * 10 })
                Encode(frames);
            try { Mp3.Write("invalid.mp3", new short[3]); }
            catch (ArgumentException) { return 0; }
            throw new InvalidDataException("Odd stereo input length accepted.");
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
