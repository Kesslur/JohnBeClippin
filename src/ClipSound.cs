using System;
using System.IO;
using System.Threading;

namespace JohnBeClippin
{
    internal static class ClipSound
    {
        internal static readonly string[] Names = { "Prism", "Arcade", "Shutter", "Pulse", "Marimba" };
        const int Rate = 44100;
        const double Tau = 2 * Math.PI;
        const int PresetPeak = 27500; // about -1.5 dBFS at full volume
        static readonly short[][] presets = new short[Names.Length][];

        // Only render presets the user actually plays. Cached stereo PCM is
        // read-only. The volume control applies its gain to a separate copy.
        internal static short[] Make(int index)
        {
            if (index < 0 || index >= Names.Length) throw new ArgumentOutOfRangeException("index");
            lock (presets)
            {
                if (presets[index] == null) presets[index] = Render(index);
                return presets[index];
            }
        }

        static short[] Render(int index)
        {
            double[] mix;
            switch (index)
            {
                case 0: // Prism: a bright glass flourish with a quiet octave bloom.
                    mix = BufferFor(375);
                    Note(mix,   0, 183, 587.33, .92, -.16, Glass);
                    Note(mix,  67, 180, 880.00, .93,  .16, Glass);
                    Note(mix, 134, 241, 1174.66, .88,  .05, Glass);
                    Note(mix, 144, 213, 587.33, .28, -.18, Glass);
                    break;
                case 1: // Arcade: short steps, a held high note and a low echo.
                    mix = BufferFor(301);
                    Note(mix,   0,  51, 392.00, .91, -.10, Chip);
                    Note(mix,  52,  51, 493.88, .91,  .00, Chip);
                    Note(mix, 104,  51, 587.33, .91,  .10, Chip);
                    Note(mix, 156, 116, 880.00, .88,  .00, Chip);
                    Note(mix, 210,  91, 440.00, .20,  .14, Chip);
                    break;
                case 2: // Shutter: a spring snap followed by a heavier latch.
                    mix = BufferFor(171);
                    Note(mix,   0,  74, 970, .88, -.16, Snap);
                    Note(mix,  58, 113, 525, 1.0,  .13, Snap);
                    Note(mix,  83,  62, 805, .40,  .00, Snap);
                    break;
                case 3: // Pulse: a quick upwards sweep resolving onto an octave.
                    mix = BufferFor(316);
                    Note(mix,   0, 250, 440, .96, -.08, Sweep);
                    Note(mix,  92, 224, 880, .75,  .13, Sweep);
                    break;
                default: // Marimba: warm wooden mallets and a light rebound.
                    mix = BufferFor(359);
                    Note(mix,   0, 210, 659.25, .95, -.12, Wood);
                    Note(mix, 110, 249, 440.00, 1.0,  .10, Wood);
                    Note(mix, 164, 146, 880.00, .21, -.04, Wood);
                    break;
            }

            // Mild soft saturation gives quieter details more presence without
            // hard clipping. Use one peak for the whole two-channel sound.
            double peak = 0;
            foreach (double v in mix) peak = Math.Max(peak,Math.Abs(v));
            double drive = index == 2 ? 2.35 : 1.2;
            double scale = PresetPeak / Math.Tanh(drive);
            var samples = new short[mix.Length];
            for (int i = 0; i < samples.Length; i++)
                samples[i] = (short)Math.Round(scale * Math.Tanh(mix[i] * drive / peak));
            return samples;
        }

        static double[] BufferFor(int ms) { return new double[2 * (ms * Rate / 1000)]; }

        static void Note(double[] mix, int startMs, int lengthMs, double hz, double gain,
                         double pan, Func<double,double,double> voice)
        {
            int start = startMs * Rate / 1000, end = (startMs + lengthMs) * Rate / 1000;
            for (int i = start; i < end; i++)
            {
                double t = (double)(i - start) / Rate;
                double fade = Math.Min(1.0,Math.Min((i - start) / 88.0,(end - 1 - i) / 441.0));
                double envelope = fade * fade * (3 - 2 * fade);
                double value = voice(t,Tau * hz * t) * envelope * gain;
                mix[i*2] += value * (1 - pan);
                mix[i*2+1] += value * (1 + pan);
            }
        }

        static double Glass(double t, double p)
        {
            return Math.Exp(-11 * t) * (Math.Sin(p) + .17 * Math.Sin(p * 2.006) +
                .12 * Math.Exp(-36 * t) * Math.Sin(p * 3.96));
        }

        static double Chip(double t, double p)
        {
            // A few odd harmonics give the notes a retro console texture.
            return Math.Exp(-26 * t) * (Math.Sin(p) + .31 * Math.Cos(3*p) + .15 * Math.Sin(5*p) + .08 * Math.Cos(7*p));
        }

        static double Snap(double t, double p)
        {
            double body = p * .58 + 6 * (1 - Math.Exp(-230 * t));
            double spring = .39 * Math.Sin(2.21 * p) + .29 * Math.Sin(3.47 * p) +
                .21 * Math.Sin(4.81 * p) + .18 * Math.Sin(6.28 * p);
            return Math.Exp(-34 * t) * (.8 * Math.Sin(body) + Math.Exp(-56 * t) * spring);
        }

        static double Sweep(double t, double p)
        {
            double phase = p - 21 * (1 - Math.Exp(-48 * t));
            return Math.Exp(-12 * t) * (Math.Sin(phase) + .25 * Math.Sin(2 * phase) + .11 * Math.Sin(3 * phase));
        }

        static double Wood(double t, double p)
        {
            return Math.Exp(-13 * t) * (Math.Sin(p) + .32 * Math.Exp(-34 * t) * Math.Sin(3.985 * p) +
                .12 * Math.Exp(-78 * t) * Math.Sin(7.83 * p));
        }


        static void Validate(short[] samples)
        {
            if (samples == null || samples.Length < 6 || (samples.Length & 1) != 0)
                throw new InvalidDataException("Choose a sound with at least a few frames of audio.");
        }

        // Apply a common gain to both channels. Fades protect against an abrupt
        // start or a cut through a loud sample at the notification time limit.
        internal static short[] Prepare(short[] samples)
        {
            Validate(samples);
            int frames = samples.Length / 2;
            int fadeIn = Math.Min(frames / 2, 132), fadeOut = Math.Min(frames / 2, 441);
            int peak = 0;
            for (int i = 0; i < frames; i++)
            {
                double gain = i < fadeIn ? (double)i / fadeIn :
                    i >= frames - fadeOut ? (double)(frames - i - 1) / fadeOut : 1;
                for (int j = 2 * i; j < 2 * i + 2; j++)
                {
                    samples[j] = (short)(samples[j] * gain);
                    peak = Math.Max(peak, Math.Abs((int)samples[j]));
                }
            }
            if (peak <= 2) throw new InvalidDataException("The beginning of this sound is silent. Choose another sound.");
            if (peak > 12000)
                for (int i = 0; i < samples.Length; i++)
                    samples[i] = (short)(samples[i] * 12000 / peak);
            return samples;
        }

        // Each run has its own output handle, so a confirmation never
        // interrupts a track the user is playing in the editor.
        internal static void Play(short[] samples, CancellationToken cancel)
        {
            Validate(samples);
            using (var stream = new PcmStream(samples))
                AudioPlayback.Run(stream,samples.Length/2,delegate { },cancel);
        }
    }
}
