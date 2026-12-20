using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace JohnBeClippin
{
    internal sealed class AudioDevice
    {
        public string Id, Name;
    }

    internal sealed class AudioApp
    {
        public int Pid;
        public string Name;
        public bool Active, Opening;
    }

    // The COM callback never inspects or retains the borrowed session pointer.
    // Signal the monitor and return to the Windows audio service immediately.
    [ComVisible(true), Guid("641DD20B-4D41-49CC-ABA3-174B9477BB08")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioSessionNotification
    {
        [PreserveSig] int OnSessionCreated(IntPtr session);
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed class SessionSignal : IAudioSessionNotification
    {
        internal volatile Action Notify;
        public int OnSessionCreated(IntPtr session)
        {
            var notify = Notify;
            try { if (notify != null) notify(); }
            catch (ObjectDisposedException) { } // A notification raced shutdown.
            return 0;
        }
    }

    // Construct, refresh and dispose on one non-UI MTA thread.
    internal sealed class SessionWatcher : IDisposable
    {
        readonly SessionSignal signal = new SessionSignal();
        readonly Dictionary<string, Devices.IAudioSessionManager2> managers =
            new Dictionary<string, Devices.IAudioSessionManager2>(StringComparer.OrdinalIgnoreCase);

        public SessionWatcher(Action onNewSession)
        {
            if (onNewSession == null) throw new ArgumentNullException("onNewSession");
            signal.Notify = onNewSession;
        }

        public void Refresh()
        {
            if (signal.Notify == null) return;
            try { Devices.RefreshWatches(managers, signal); }
            catch (COMException) { Clear(); }
            catch (UnauthorizedAccessException) { Clear(); }
        }

        void Clear()
        {
            foreach (var manager in managers.Values) Devices.Unwatch(manager, signal);
            managers.Clear();
        }

        public void Dispose()
        {
            signal.Notify = null;
            Clear();
        }
    }

    // Enumerate on the monitor's MTA thread. Every scan opens a fresh session
    // enumerator, since an existing enumerator is a snapshot of one endpoint.
    internal static class Devices
    {
        public static List<AudioDevice> Outputs() { return Endpoints(false); }
        public static List<AudioDevice> Inputs() { return Endpoints(true); }

        public static string DefaultId(bool input)
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            IMMDevice device = null;
            try
            {
                string id;
                if (enumerator.GetDefaultAudioEndpoint(input ? 1 : 0, 1, out device) < 0) return null;
                return device.GetId(out id) >= 0 ? id : null;
            }
            finally { Release(device); Release(enumerator); }
        }

        private static List<AudioDevice> Endpoints(bool input)
        {
            var result = new List<AudioDevice>();
            VisitEndpoints(input, delegate(IMMDevice device)
            {
                string id;
                if (device.GetId(out id) >= 0)
                    result.Add(new AudioDevice { Id = id, Name = FriendlyName(device) ?? id });
            });
            return result;
        }

        private static void VisitEndpoints(bool input, Action<IMMDevice> visit)
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            IMMDeviceCollection devices = null;
            try
            {
                int count;
                Marshal.ThrowExceptionForHR(enumerator.EnumAudioEndpoints(input ? 1 : 0, 1, out devices));
                Marshal.ThrowExceptionForHR(devices.GetCount(out count));
                for (int i = 0; i < count; ++i)
                {
                    IMMDevice device = null;
                    try
                    {
                        // Hot-plugged devices can vanish during enumeration.
                        if (devices.Item(i, out device) >= 0) visit(device);
                    }
                    finally { Release(device); }
                }
            }
            finally { Release(devices); Release(enumerator); }
        }

        private static string FriendlyName(IMMDevice device)
        {
            var key = new PropertyKey { Format = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 14 };
            var value = new PropVariant();
            IPropertyStore store = null;
            try
            {
                if (device.OpenPropertyStore(0, out store) >= 0 &&
                    store.GetValue(ref key, out value) >= 0 && value.Type == 31) // VT_LPWSTR
                    return Marshal.PtrToStringUni(value.Text);
                return null;
            }
            finally { PropVariantClear(ref value); Release(store); }
        }

        internal static void RefreshWatches(Dictionary<string, IAudioSessionManager2> managers, SessionSignal signal)
        {
            var missing = new HashSet<string>(managers.Keys, managers.Comparer);
            VisitEndpoints(false, delegate(IMMDevice device)
            {
                string id;
                if (device.GetId(out id) < 0 || String.IsNullOrEmpty(id)) return;
                missing.Remove(id);
                IAudioSessionManager2 manager;
                if (managers.TryGetValue(id, out manager))
                {
                    // A device can be reconnected with the same ID between scans.
                    if (Prime(manager)) return;
                    Unwatch(manager, signal);
                    managers.Remove(id);
                }
                var iid = typeof(IAudioSessionManager2).GUID;
                if (device.Activate(ref iid, 23, IntPtr.Zero, out manager) < 0) return;
                if (manager.RegisterSessionNotification(signal) < 0) { Release(manager); return; }
                if (!Prime(manager)) { Unwatch(manager, signal); return; }
                managers.Add(id, manager);
            });
            foreach (var id in missing)
            {
                Unwatch(managers[id], signal);
                managers.Remove(id);
            }
        }

        // Windows discards callbacks until GetCount has run on this manager.
        private static bool Prime(IAudioSessionManager2 manager)
        {
            IAudioSessionEnumerator items = null;
            try
            {
                int count;
                return manager.GetSessionEnumerator(out items) >= 0 && items.GetCount(out count) >= 0;
            }
            finally { Release(items); }
        }

        internal static void Unwatch(IAudioSessionManager2 manager, SessionSignal signal)
        {
            try { manager.UnregisterSessionNotification(signal); }
            finally { Release(manager); }
        }

        public static List<AudioApp> Apps()
        {
            var sessions = new Dictionary<int, bool>();
            bool scanned = false;
            int lastError = 0;
            VisitEndpoints(false, delegate(IMMDevice device)
            {
                int status = ReadSessions(device, sessions);
                if (status < 0) lastError = status;
                else scanned = true;
            });
            // A missing endpoint is normal during device changes. If every
            // endpoint rejects the scan, tell the UI that splitting is unavailable.
            if (!scanned && lastError < 0) Marshal.ThrowExceptionForHR(lastError);
            if (sessions.Count == 0) return new List<AudioApp>();
            return Targets(sessions, Processes(), GetCurrentProcessId());
        }

        private static int ReadSessions(IMMDevice device, Dictionary<int, bool> sessions)
        {
            var iid = typeof(IAudioSessionManager2).GUID;
            IAudioSessionManager2 manager = null;
            IAudioSessionEnumerator items = null;
            try
            {
                int count;
                int status = device.Activate(ref iid, 23, IntPtr.Zero, out manager);
                if (status < 0) return status;
                status = manager.GetSessionEnumerator(out items);
                if (status < 0) return status;
                status = items.GetCount(out count);
                if (status < 0) return status;
                for (int i = 0; i < count; ++i)
                {
                    object control = null;
                    try
                    {
                        if (items.GetSession(i, out control) < 0) continue;
                        var session = control as IAudioSessionControl2;
                        int state, pid;
                        if (session == null || session.GetState(out state) < 0 || state == 2 ||
                            session.GetProcessId(out pid) < 0 || pid <= 0 ||
                            session.IsSystemSoundsSession() == 0) continue;
                        // A single app may play through several devices simultaneously.
                        if (state == 1 || !sessions.ContainsKey(pid)) sessions[pid] = state == 1;
                    }
                    finally { Release(control); }
                }
                return 0;
            }
            finally { Release(items); Release(manager); }
        }

        internal sealed class ProcessInfo
        {
            internal int Id, Parent;
            internal string Image;
            internal long? Started;
        }

        private static Dictionary<int, ProcessInfo> Processes()
        {
            var result = new Dictionary<int, ProcessInfo>();
            using (var snapshot = CreateToolhelp32Snapshot(2, 0)) // TH32CS_SNAPPROCESS
            {
                if (snapshot.IsInvalid) throw new System.ComponentModel.Win32Exception();
                var entry = new ProcessEntry { Size = Marshal.SizeOf(typeof(ProcessEntry)) };
                if (!Process32FirstW(snapshot, ref entry)) throw new System.ComponentModel.Win32Exception();
                do
                {
                    if (entry.Id == 0) continue;
                    var name = entry.Exe;
                    if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        name = name.Substring(0, name.Length - 4);
                    result[entry.Id] = new ProcessInfo { Id = entry.Id, Parent = entry.Parent, Image = name };
                }
                while (Process32NextW(snapshot, ref entry));
            }
            return result;
        }

        private static long Started(ProcessInfo process)
        {
            if (process.Started.HasValue) return process.Started.Value;
            using (var handle = OpenProcess(0x1000, false, process.Id)) // QUERY_LIMITED_INFORMATION
            {
                long created, exit, kernel, user;
                process.Started = !handle.IsInvalid && GetProcessTimes(handle, out created, out exit, out kernel, out user)
                    ? created : 0;
            }
            return process.Started.Value;
        }

        private static IEnumerable<ProcessInfo> Lineage(Dictionary<int, ProcessInfo> processes, int pid)
        {
            var visited = new HashSet<int>();
            ProcessInfo node;
            if (!processes.TryGetValue(pid, out node)) yield break;
            while (visited.Add(node.Id))
            {
                yield return node;
                ProcessInfo parent;
                if (!processes.TryGetValue(node.Parent, out parent)) yield break;
                // A dead process's PID may have been reused by an unrelated app.
                if (Started(node) != 0 && Started(parent) > Started(node)) yield break;
                node = parent;
            }
        }

        internal static bool IsDiscord(string image)
        {
            return String.Equals(image, "Discord", StringComparison.OrdinalIgnoreCase) ||
                   String.Equals(image, "DiscordPTB", StringComparison.OrdinalIgnoreCase) ||
                   String.Equals(image, "DiscordCanary", StringComparison.OrdinalIgnoreCase);
        }

        internal static List<AudioApp> Targets(Dictionary<int, bool> sessions,
            Dictionary<int, ProcessInfo> processes, int self)
        {
            // Process loopback always includes children. Never select the recorder
            // itself or a launcher (e.g. Explorer) whose tree contains the recorder.
            var excluded = new HashSet<int> { self };
            foreach (var ancestor in Lineage(processes, self)) excluded.Add(ancestor.Id);

            var roots = new Dictionary<int, AudioApp>();
            foreach (var session in sessions)
            {
                ProcessInfo root = null;
                foreach (var node in Lineage(processes, session.Key))
                {
                    if (excluded.Contains(node.Id)) break;
                    if (root != null && !String.Equals(node.Image, root.Image, StringComparison.OrdinalIgnoreCase))
                        break;
                    root = node;
                    // Discord renderers can expose independent audio. Keep the
                    // actual PID without guessing who or what is playing. Other
                    // browser apps keep their stable root across renderer restarts.
                    if (IsDiscord(node.Image)) break;
                }
                if (root == null) continue;
                AudioApp app;
                if (!roots.TryGetValue(root.Id, out app))
                    roots[root.Id] = app = new AudioApp { Pid = root.Id, Name = root.Image };
                app.Active |= session.Value;
            }

            // Multiple processes in one tree can own sessions. An active
            // ancestor already captures its descendants. Drop idle launchers if
            // only their child is playing so the child keeps its own name.
            var hidden = new HashSet<int>();
            foreach (var root in roots.Values)
            {
                foreach (var node in Lineage(processes, root.Pid))
                {
                    AudioApp parent;
                    if (node.Id == root.Pid || !roots.TryGetValue(node.Id, out parent)) continue;
                    // A new renderer can still report idle when its session
                    // opens. Keep it available to arm beside an active sibling.
                    if (!parent.Active && (root.Active || IsDiscord(root.Name))) hidden.Add(parent.Pid);
                    else hidden.Add(root.Pid);
                }
            }
            var result = new List<AudioApp>();
            foreach (var app in roots.Values)
                if (!hidden.Contains(app.Pid)) result.Add(app);
            result.Sort(delegate(AudioApp a, AudioApp b)
            {
                if (a.Active != b.Active) return a.Active ? -1 : 1;
                int byName = String.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                return byName != 0 ? byName : a.Pid.CompareTo(b.Pid);
            });
            return result;
        }

        private static void Release(object value)
        {
            if (value != null) Marshal.ReleaseComObject(value);
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ProcessEntry
        {
            public int Size, Usage, Id;
            public IntPtr Heap;
            public int Module, Threads, Parent, Priority, Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Exe;
        }

        [DllImport("kernel32.dll")] private static extern int GetCurrentProcessId();
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern SafeFileHandle CreateToolhelp32Snapshot(int flags, int pid);
        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        private static extern bool Process32FirstW(SafeFileHandle snapshot, ref ProcessEntry entry);
        [DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern bool Process32NextW(SafeFileHandle snapshot, ref ProcessEntry entry);
        [DllImport("kernel32.dll")]
        private static extern SafeFileHandle OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll")]
        private static extern bool GetProcessTimes(SafeFileHandle process, out long created,
            out long exit, out long kernel, out long user);

        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyKey { public Guid Format; public int Id; }
        [StructLayout(LayoutKind.Explicit, Size = 24)]
        private struct PropVariant
        {
            [FieldOffset(0)] public ushort Type;
            [FieldOffset(8)] public IntPtr Text;
        }
        [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropVariant value);

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumerator { }
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IMMDeviceCollection devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        }
        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int Item(int index, out IMMDevice device);
        }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int context, IntPtr args, out IAudioSessionManager2 manager);
            [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }
        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            void GetCount();
            void GetAt();
            [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
        }
        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IAudioSessionManager2
        {
            void GetAudioSessionControl();
            void GetSimpleAudioVolume();
            [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator items);
            [PreserveSig] int RegisterSessionNotification(IAudioSessionNotification callback);
            [PreserveSig] int UnregisterSessionNotification(IAudioSessionNotification callback);
        }
        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IAudioSessionEnumerator
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
        }
        [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionControl2
        {
            [PreserveSig] int GetState(out int state);
            void GetDisplayName();
            void SetDisplayName();
            void GetIconPath();
            void SetIconPath();
            void GetGroupingParam();
            void SetGroupingParam();
            void RegisterAudioSessionNotification();
            void UnregisterAudioSessionNotification();
            void GetSessionIdentifier();
            void GetSessionInstanceIdentifier();
            [PreserveSig] int GetProcessId(out int pid);
            [PreserveSig] int IsSystemSoundsSession();
        }
    }
}
