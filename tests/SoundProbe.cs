using System;
using System.IO;
using System.Linq;
using JohnBeClippin;

internal static class SoundProbe
{
    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    static int Main(string[] args)
    {
        try
        {
            Check(ClipSound.Names.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 5, "Five distinct preset names");
            for (int i=0; i<ClipSound.Names.Length; i++)
            {
                string name = ClipSound.Names[i];
                short[] samples = ClipSound.Make(i);
                Check(samples.Length % 2 == 0 && samples.Length < 44100, name + " must be a short stereo sound");
                int peak = samples.Max(v => Math.Abs((int)v));
                double rmsDb = 10 * Math.Log10(samples.Average(v => (double)v * v) / (32768.0 * 32768.0));
                Console.WriteLine("{0}: peak {1}, RMS {2:0.0} dBFS",name,peak,rmsDb);
                Check(peak >= 26000 && peak <= 28500, name + " needs a strong peak with headroom");
                Check(rmsDb >= -13 && rmsDb <= -10, name + " should match the other presets in level");
                Check(samples[0] == 0 && samples[1] == 0 && samples[samples.Length-2] == 0 &&
                    samples[samples.Length-1] == 0, name + " should fade both stereo channels");
            }
            bool invalid = false;
            try { ClipSound.Prepare(new short[100]); }
            catch (InvalidDataException) { invalid = true; }
            Check(invalid,"Reject silent custom files");
            var loud = ClipSound.Prepare(Enumerable.Repeat(short.MinValue,88200).ToArray());
            Check(loud.Min() == -12000 && loud.First()==0 && loud.Last()==0, "Safe custom peak and fades");
            Console.WriteLine("Sound presets, clipping protection, fade and silence checks passed.");
            if (args.Length == 1 && args[0] == "--play")
            {
                var quiet = ClipSound.Make(0).Select(s => (short)(s/12)).ToArray();
                ClipSound.Play(quiet,System.Threading.CancellationToken.None);
                Console.WriteLine("Windows played the test confirmation and released the output.");
            }
            return 0;
        }
        catch(Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
