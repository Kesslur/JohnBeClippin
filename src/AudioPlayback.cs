using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace JohnBeClippin
{
    // Each run owns one device and three 100 ms buffers. This keeps long
    // imports and full WAVs on the same path without a second full PCM copy.
    internal static unsafe class AudioPlayback
    {
        const int Rate = 44100, FrameBytes = 4, Slots = 3, BufferBytes = Rate / 10 * FrameBytes;
        const int Done = 1, StillPlaying = 33;

        // The caller supplies PCM positioned at the first requested stereo
        // frame, retains stream ownership and dispatches reports to the UI.
        internal static void Run(Stream pcm, int frames, Action<int> report, CancellationToken cancel)
        {
            if (pcm == null) throw new ArgumentNullException("pcm");
            if (!pcm.CanRead) throw new ArgumentException("The audio stream is not readable.", "pcm");
            if (frames < 1 || frames > Int32.MaxValue / FrameBytes) throw new ArgumentOutOfRangeException("frames");
            if (report == null) throw new ArgumentNullException("report");
            cancel.ThrowIfCancellationRequested();

            var format = new WaveFormat { Tag = 1, Channels = 2, Rate = Rate,
                BytesPerSecond = Rate * FrameBytes, Align = FrameBytes, Bits = 16 };
            var data = new byte[Slots * BufferBytes];
            WaveHeader* headers = stackalloc WaveHeader[Slots];
            using (var signal = new AutoResetEvent(false))
            fixed (byte* address = data)
            {
                IntPtr device;
                const uint Mapper = 0xffffffff, CallbackEvent = 0x50000;
                Check(waveOutOpen(out device, Mapper, ref format,
                    signal.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CallbackEvent));
                int prepared = 0;
                try
                {
                    Check(waveOutPause(device));
                    for (int i = 0; i < Slots; i++)
                    {
                        headers[i] = new WaveHeader { Data = (IntPtr)(address + BufferBytes * i), Bytes = BufferBytes };
                        Check(waveOutPrepareHeader(device, headers + i, sizeof(WaveHeader)));
                        prepared++;
                    }
                    Pump(device, headers, data, signal, pcm, frames, report, cancel);
                }
                finally
                {
                    // Even cancellation, truncated files and UI callback failures
                    // must release queued audio before unpinning its memory.
                    waveOutReset(device);
                    for (int i = 0; i < prepared; i++)
                        while (waveOutUnprepareHeader(device,headers + i,sizeof(WaveHeader)) == StillPlaying)
                            signal.WaitOne(50);
                    waveOutClose(device);
                }
            }
        }

        static void Pump(IntPtr device, WaveHeader* headers, byte[] data, AutoResetEvent signal,
                         Stream pcm, int frames, Action<int> report, CancellationToken cancel)
        {
            var waits = new WaitHandle[] { signal, cancel.WaitHandle };
            int first = 0, queued = 0, submitted = 0, completed = 0, last = 0;
            bool started = false;
            var watchdog = Stopwatch.StartNew();
            for (;;)
            {
                cancel.ThrowIfCancellationRequested();
                // Event signals may coalesce. Drain every completed header in order.
                while (queued > 0 && (headers[first].Flags & Done) != 0)
                {
                    completed += headers[first].Bytes / FrameBytes;
                    first = (first + 1) % Slots;
                    queued--;
                    watchdog.Restart();
                }
                if (completed == frames) { report(frames); return; }

                while (queued < Slots && submitted < frames)
                {
                    int slot = (first + queued) % Slots;
                    int size = Math.Min(BufferBytes, (frames - submitted) * FrameBytes);
                    for (int filled = 0; filled < size;)
                    {
                        cancel.ThrowIfCancellationRequested();
                        int n = pcm.Read(data, slot * BufferBytes + filled, size - filled);
                        if (n == 0) throw new EndOfStreamException("The audio file ended before the selected range.");
                        filled += n;
                    }
                    cancel.ThrowIfCancellationRequested();
                    headers[slot].Bytes = size;
                    Check(waveOutWrite(device,headers + slot,sizeof(WaveHeader)));
                    submitted += size / FrameBytes;
                    queued++;
                }
                if (!started)
                {
                    report(0);
                    cancel.ThrowIfCancellationRequested();
                    Check(waveOutRestart(device));
                    started = true;
                    watchdog.Restart();
                }

                int position = Math.Min(submitted, Position(device,completed));
                if (position > last && position < frames)
                {
                    report(position);
                    last = position;
                }
                if (watchdog.ElapsedMilliseconds > 4000)
                    throw new TimeoutException("Playback stalled. Check your output device and try again.");
                WaitHandle.WaitAny(waits,30);
            }
        }

        static int Position(IntPtr device, int completed)
        {
            const uint Milliseconds = 1, Samples = 2, Bytes = 4;
            var clock = new MultimediaTime { Type = Samples };
            // Drivers may substitute another unit, even when samples were requested.
            // If no position is supported, use completed buffers, never time queued.
            if (waveOutGetPosition(device,ref clock,sizeof(MultimediaTime)) == 0)
            {
                switch (clock.Type)
                {
                    case Samples: return (int)clock.Value;
                    case Bytes: return (int)(clock.Value / FrameBytes);
                    case Milliseconds: return (int)(clock.Value * (long)Rate / 1000);
                }
            }
            return completed;
        }

        static void Check(int error)
        {
            if (error != 0) throw new InvalidOperationException(
                "Windows could not play this audio. Check your output device (error " + error + ").");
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

        [StructLayout(LayoutKind.Sequential, Size = 12)]
        struct MultimediaTime { internal uint Type, Value; }

        [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr device, uint id, ref WaveFormat format,
            IntPtr callback, IntPtr instance, uint flags);
        [DllImport("winmm.dll")] static extern int waveOutPause(IntPtr device);
        [DllImport("winmm.dll")] static extern int waveOutRestart(IntPtr device);
        [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr device, WaveHeader* header, int size);
        [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr device, WaveHeader* header, int size);
        [DllImport("winmm.dll")] static extern int waveOutGetPosition(IntPtr device, ref MultimediaTime time, int size);
        [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr device, WaveHeader* header, int size);
        [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr device);
        [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr device);
    }
}
