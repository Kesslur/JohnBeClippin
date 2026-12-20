using System;
using System.IO;
using System.Runtime.InteropServices;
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

        // Run on a worker. A separate waveOut handle leaves the editor's
        // SoundPlayer preview alone. Hold the header and PCM until completion.
        internal static unsafe void Play(short[] samples, CancellationToken cancel)
        {
            Validate(samples);
            cancel.ThrowIfCancellationRequested();
            const uint Mapper = 0xffffffff, CallbackEvent = 0x50000;
            const int Done = 1, InQueue = 16;
            var format = new WaveFormat { Tag = 1, Channels = 2, Rate = Rate,
                BytesPerSecond = Rate * 4, Align = 4, Bits = 16 };
            using (var signal = new AutoResetEvent(false))
            fixed (short* pcm = samples)
            {
                var header = new WaveHeader { Data = (IntPtr)pcm, Bytes = checked(samples.Length * 2) };
                int size = sizeof(WaveHeader);
                IntPtr device;
                Check(waveOutOpen(out device, Mapper, ref format,
                    signal.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CallbackEvent));
                try
                {
                    Check(waveOutPrepareHeader(device, &header, size));
                    try
                    {
                        Check(waveOutWrite(device, &header, size));
                        int wait = 2000 + (int)(samples.Length * 500L / Rate);
                        var handles = new WaitHandle[] { signal, cancel.WaitHandle };
                        while ((header.Flags & Done) == 0)
                        {
                            int result = WaitHandle.WaitAny(handles,wait);
                            if (result == 1) return; // Reset and release the old cue before the next one.
                            if (result == WaitHandle.WaitTimeout && (header.Flags & Done) == 0)
                                throw new TimeoutException("The playback device did not finish the clip sound.");
                        }
                    }
                    finally
                    {
                        if ((header.Flags & InQueue) != 0) waveOutReset(device);
                        // If a driver is still returning the buffer after a reset,
                        // keep the pinned data valid until it releases the header.
                        while (waveOutUnprepareHeader(device, &header, size) == 33) // WAVERR_STILLPLAYING
                            signal.WaitOne(100);
                    }
                }
                finally { waveOutClose(device); }
            }
        }

        static void Check(int result)
        {
            if (result != 0) throw new InvalidOperationException(
                "Windows could not play the clip sound. Check your output device (error " + result + ").");
        }

        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        struct WaveFormat
        {
            internal ushort Tag, Channels;
            internal int Rate, BytesPerSecond;
            internal ushort Align, Bits, Extra;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WaveHeader
        {
            internal IntPtr Data;
            internal int Bytes, Recorded;
            internal IntPtr User;
            internal volatile int Flags;
            internal int Loops;
            internal IntPtr Next, Reserved;
        }

        [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr device, uint id, ref WaveFormat format,
            IntPtr callback, IntPtr instance, uint flags);
        [DllImport("winmm.dll")] static extern unsafe int waveOutPrepareHeader(IntPtr device, WaveHeader* header, int size);
        [DllImport("winmm.dll")] static extern unsafe int waveOutWrite(IntPtr device, WaveHeader* header, int size);
        [DllImport("winmm.dll")] static extern unsafe int waveOutUnprepareHeader(IntPtr device, WaveHeader* header, int size);
        [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr device);
        [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr device);
    }
}
