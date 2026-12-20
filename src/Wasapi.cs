using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace JohnBeClippin
{
    // Public for the COM callable wrapper. Activation completes on a Windows MTA
    // thread. Only signal here; the capture thread owns and releases the client.
    [ComVisible(true), Guid("41D949AB-9862-444A-80F6-C261334DA5EB")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IWasapiCompletion
    {
        [PreserveSig] int ActivateCompleted(IntPtr operation);
    }

    [ComVisible(true), Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IWasapiAgileObject { }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed class WasapiCompletion : IWasapiCompletion, IWasapiAgileObject, IDisposable
    {
        internal ManualResetEvent Done = new ManualResetEvent(false);

        public int ActivateCompleted(IntPtr operation)
        {
            // The recorder may already have been stopped before activation finished.
            lock (this) { if (Done != null) Done.Set(); }
            return 0;
        }

        public void Dispose()
        {
            lock (this)
            {
                if (Done != null) Done.Dispose();
                Done = null;
            }
        }
    }

    internal sealed class Wasapi
    {
        const int Rate = History.Rate;
        const uint Loopback = 0x00020000, EventCallback = 0x00040000, ConvertPcm = 0x80000000;
        const int Silent = 2, BadTimestamp = 4;

        // Positive PID includes that process tree. -2 includes all output except
        // this process tree (so preview playback stays out). 0 and -1 are physical
        // playback loopback and microphone, respectively. Runs on the caller's MTA.
        public static void Run(int pid, string deviceId, WaitHandle stop, Action<long, short[], int> audio,
            Action ready, Action pollGate = null)
        {
            if (pid < -2) throw new ArgumentOutOfRangeException("pid");
            if (stop.WaitOne(0)) return;
            using (var available = new AutoResetEvent(false))
            {
                IClient client = null;
                ICapture capture = null;
                bool running = false;
                try
                {
                    client = pid > 0 || pid == -2 ? OpenVirtual(pid, stop) : OpenDevice(pid == -1, deviceId);
                    if (client == null || stop.WaitOne(0)) return;

                    // Shared mode delegates downmixing and sample-rate conversion
                    // to the audio engine, including for mono USB microphones.
                    WaveFormat format = new WaveFormat
                    {
                        Type = 1, Channels = 2, SampleRate = Rate, BytesPerSecond = Rate * 4,
                        BlockAlign = 4, Bits = 16
                    };
                    uint flags = EventCallback | ConvertPcm;
                    if (pid != -1) flags |= Loopback;
                    Check(client.Initialize(0, flags, 0, 0, ref format, IntPtr.Zero), "Initialize audio");
                    int capacity;
                    Check(client.GetBufferSize(out capacity), "Read audio buffer size");
                    short[] samples = new short[checked(capacity * 2)];
                    Guid iid = typeof(ICapture).GUID;
                    Check(client.GetService(ref iid, out capture), "Get audio stream");
                    Check(client.SetEventHandle(available.SafeWaitHandle.DangerousGetHandle()), "Set audio event");
                    Check(client.Start(), "Start audio");
                    running = true;
                    if (pollGate != null) pollGate();
                    ready();
                    Read(capture, stop, available, samples, audio, pollGate);
                }
                finally
                {
                    if (running) client.Stop();
                    if (capture != null) Marshal.ReleaseComObject(capture);
                    if (client != null) Marshal.ReleaseComObject(client);
                }
            }
        }

        static unsafe void Read(ICapture capture, WaitHandle stop, WaitHandle available,
            short[] samples, Action<long, short[], int> audio, Action pollGate)
        {
            // Framework WaitAny allocates temporary arrays on every wake. Keep a
            // fixed pair of handles for the lifetime of this stream instead.
            var stopHandle = stop.SafeWaitHandle;
            var audioHandle = available.SafeWaitHandle;
            bool heldStop = false, heldAudio = false;
            try
            {
                stopHandle.DangerousAddRef(ref heldStop);
                audioHandle.DangerousAddRef(ref heldAudio);
                IntPtr* handles = stackalloc IntPtr[2];
                handles[0] = stopHandle.DangerousGetHandle();
                handles[1] = audioHandle.DangerousGetHandle();
                while (true)
                {
                    // An event normally arrives every 10 ms. Only push-to-talk
                    // needs to check the key when a driver delays an event.
                    uint result = WaitForMultipleObjects(2, handles, false, pollGate == null ? 1000 : 10);
                    if (result == 0) return;
                    if (result == 0xffffffff) throw new Win32Exception(Marshal.GetLastWin32Error());
                    if (result == 258 && pollGate != null) pollGate(); // WAIT_TIMEOUT
                    while (true)
                    {
                        IntPtr data;
                        int frames, flags;
                        long position, timestamp;
                        Check(capture.GetNextPacketSize(out frames), "Read packet size");
                        if (frames == 0) break;
                        Check(capture.GetBuffer(out data, out frames, out flags, out position, out timestamp), "Read audio");
                        if (frames == 0) break;
                        try
                        {
                            int count = checked(frames * 2);
                            if ((flags & Silent) != 0) Array.Clear(samples, 0, count);
                            else Marshal.Copy(data, samples, 0, count);
                        }
                        finally { Check(capture.ReleaseBuffer(frames), "Release audio packet"); }

                        // GetBuffer already returns the first frame's QPC in
                        // 100 ns units. Estimate only if the driver marks it invalid.
                        if ((flags & BadTimestamp) != 0 || timestamp <= 0)
                        {
                            long length = (frames * 10000000L + Rate / 2) / Rate;
                            timestamp = (long)(Stopwatch.GetTimestamp() * (10000000.0 / Stopwatch.Frequency)) - length;
                        }
                        if (stop.WaitOne(0)) return;
                        audio(timestamp, samples, frames);
                    }
                }
            }
            finally
            {
                if (heldAudio) audioHandle.DangerousRelease();
                if (heldStop) stopHandle.DangerousRelease();
            }
        }

        static unsafe IClient OpenVirtual(int pid, WaitHandle stop)
        {
            // AUDIOCLIENT_ACTIVATION_PARAMS inside a VT_BLOB PROPVARIANT.
            int* args = stackalloc int[3];
            args[0] = 1; // AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK
            args[1] = pid > 0 ? pid : GetCurrentProcessId();
            args[2] = pid > 0 ? 0 : 1;
            Blob blob = new Blob { Type = 65, Size = 12, Data = (IntPtr)args };
            Guid iid = typeof(IClient).GUID;
            using (var signal = new WasapiCompletion())
            {
                IActivation operation = null;
                try
                {
                    Check(ActivateAudioInterfaceAsync(@"VAD\Process_Loopback", ref iid, ref blob, signal, out operation),
                          "Request app recording");
                    int wake = WaitHandle.WaitAny(new WaitHandle[] { stop, signal.Done }, 10000);
                    if (wake == 0) return null;
                    if (wake == WaitHandle.WaitTimeout) throw new TimeoutException("Windows did not start app recording.");
                    int hr;
                    object activated;
                    Check(operation.GetActivateResult(out hr, out activated), "Get app recording result");
                    Check(hr, "Open app audio");
                    return (IClient)activated;
                }
                finally { if (operation != null) Marshal.ReleaseComObject(operation); }
            }
        }

        static IClient OpenDevice(bool microphone, string id)
        {
            var devices = (IDevices)new DeviceEnumerator();
            IDevice endpoint = null;
            try
            {
                int hr = String.IsNullOrEmpty(id)
                    ? devices.GetDefaultAudioEndpoint(microphone ? 1 : 0, 1, out endpoint)
                    : devices.GetDevice(id, out endpoint);
                Check(hr, microphone ? "Find microphone" : "Find playback device");
                IClient client;
                Guid iid = typeof(IClient).GUID;
                Check(endpoint.Activate(ref iid, 23, IntPtr.Zero, out client),
                    microphone ? "Open microphone" : "Open playback device");
                return client;
            }
            finally
            {
                if (endpoint != null) Marshal.ReleaseComObject(endpoint);
                Marshal.ReleaseComObject(devices);
            }
        }

        static void Check(int hr, string action)
        {
            if (hr >= 0) return;
            string reason;
            switch (unchecked((uint)hr))
            {
                case 0x80070005: reason = "access denied. Check Windows privacy settings"; break;
                case 0x80070490:
                case 0x88890004: reason = "device unavailable"; break;
                case 0x88890008: reason = "unsupported audio format"; break;
                case 0x8889000A: reason = "device busy"; break;
                case 0x88890010: reason = "Windows Audio service stopped"; break;
                default: reason = "Windows audio error"; break;
            }
            throw new COMException(action + " failed (" + reason + ", 0x" + hr.ToString("X8") + ").", hr);
        }

        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        struct WaveFormat
        {
            public ushort Type, Channels;
            public int SampleRate, BytesPerSecond;
            public ushort BlockAlign, Bits, ExtraBytes;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Blob { public long Type; public int Size; public IntPtr Data; }

        [DllImport("kernel32.dll")] static extern int GetCurrentProcessId();
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern unsafe uint WaitForMultipleObjects(int count, IntPtr* handles, bool all, int timeout);
        [DllImport("Mmdevapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int ActivateAudioInterfaceAsync(string path, ref Guid iid, ref Blob parameters,
            IWasapiCompletion callback, out IActivation operation);

        [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IActivation
        {
            [PreserveSig] int GetActivateResult(out int hr, [MarshalAs(UnmanagedType.IUnknown)] out object client);
        }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class DeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevices
        {
            void EnumAudioEndpoints();
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice endpoint);
            [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice endpoint);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int context, IntPtr parameters, out IClient client);
        }

        [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IClient
        {
            [PreserveSig] int Initialize(int mode, uint flags, long bufferDuration, long period, ref WaveFormat format, IntPtr session);
            [PreserveSig] int GetBufferSize(out int frames);
            void GetStreamLatency();
            void GetCurrentPadding();
            void IsFormatSupported();
            void GetMixFormat();
            void GetDevicePeriod();
            [PreserveSig] int Start();
            [PreserveSig] int Stop();
            void Reset();
            [PreserveSig] int SetEventHandle(IntPtr handle);
            [PreserveSig] int GetService(ref Guid iid, out ICapture capture);
        }

        [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ICapture
        {
            [PreserveSig] int GetBuffer(out IntPtr data, out int frames, out int flags, out long position, out long timestamp);
            [PreserveSig] int ReleaseBuffer(int frames);
            [PreserveSig] int GetNextPacketSize(out int frames);
        }
    }
}
