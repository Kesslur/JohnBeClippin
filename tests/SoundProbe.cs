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
            for (int i=0; i<ClipSound.Names.Length; i++)
            {
                short[] samples = ClipSound.Make(i);
                int peak = samples.Max(v => Math.Abs((int)v));
                Check(peak > 1000 && peak <= 12000, "Audible confirmation with headroom");
                Check(samples.Length % 2 == 0 && samples.Length < 44100, "Short stereo sound");
                Check(samples.First()==0 && samples.Last()==0, "No edge clicks");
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
                var quiet = ClipSound.Make(0).Select(s => (short)(s/4)).ToArray();
                ClipSound.Play(quiet,System.Threading.CancellationToken.None);
                Console.WriteLine("Windows played the test confirmation and released the output.");
            }
            return 0;
        }
        catch(Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
