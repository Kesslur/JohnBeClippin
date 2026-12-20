using System;
using System.IO;
using System.Threading;

namespace JohnBeClippin
{
    internal static class ClipSound
    {
        internal static readonly string[] Names = { "Chime", "Pop", "Click" };
        const int Rate = 44100;
        const double Tau = 2 * Math.PI;

        // A soft strike with a brighter, faster-decaying overtone.
        static double Bell(double t, double hz)
        {
            if (t <= 0) return 0;
            double phase = Tau * hz * t;
            double ring = Math.Exp(-21 * t);
            return ring * (1 - Math.Exp(-520 * t)) *
                (Math.Sin(phase) + .18 * ring * Math.Sin(2.005 * phase));
        }

        internal static short[] Make(int index)
        {
            if (index < 0 || index >= Names.Length) throw new ArgumentOutOfRangeException("index");
            int frames = Rate * (index == 0 ? 345 : index == 1 ? 150 : 80) / 1000;
            var data = new short[frames * 2];
            for (int i = 0; i < frames; i++)
            {
                double t = (double)i / Rate;
                double sample;
                if (index == 0)
                    sample = .77 * Bell(t, 659.26) + .85 * Bell(t - .074, 987.77);
                else if (index == 1)
                {
                    // Integrate a short rising pitch sweep to keep phase continuous.
                    double phase = Tau * (790 * t - 6 * (1 - Math.Exp(-75 * t)));
                    sample = Math.Exp(-44 * t) * (Math.Sin(phase) + .10 * Math.Sin(phase * 2));
                }
                else
                    sample = Math.Exp(-102 * t) * (Math.Sin(Tau * 840 * t) +
                        .44 * Math.Sin(Tau * 1580 * t) + .22 * Math.Sin(Tau * 2600 * t));
                data[i * 2] = data[i * 2 + 1] = (short)(9200 * sample);
            }
            return Prepare(data);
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
