using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Threading;

namespace JohnBeClippin
{
    internal sealed class Discovery : IDisposable
    {
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly Thread thread;
        volatile bool quitting;
        volatile int options;
        int newSession;
        readonly Dispatcher dispatcher;
        readonly Action<State> changed;

        internal sealed class State
        {
            public string Output, Input, Error;
            public List<AudioDevice> Devices;
            public List<AudioApp> Apps;
        }

        public Discovery(Dispatcher dispatcher, Action<State> changed)
        {
            this.dispatcher = dispatcher;
            this.changed = changed;
            thread = new Thread(Scan) { IsBackground = true, Name = "Audio sessions" };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        public void Update(Recorder recorder)
        {
            options = recorder.Paused ? 0 : (1 | (recorder.Separate ? 2 : 0) |
                (recorder.MicMode == 0 ? 0 : 4) | (recorder.EndpointOnly ? 8 : 0));
            wake.Set();
        }

        void Signal()
        {
            Interlocked.Exchange(ref newSession, 1);
            if (!quitting)
                try { wake.Set(); } catch (ObjectDisposedException) { }
        }

        void Scan()
        {
            SessionWatcher watcher = null;
            var known = new HashSet<int>();
            try
            {
                while (!quitting)
                {
                    int flags = options;
                    bool opening = Interlocked.Exchange(ref newSession, 0) != 0;
                    State state = new State();
                    if ((flags & 2) == 0 && watcher != null)
                    {
                        watcher.Dispose();
                        watcher = null;
                        known.Clear();
                    }
                    if (flags != 0)
                    {
                        try
                        {
                            if ((flags & 4) != 0)
                            {
                                state.Input = Devices.DefaultId(true);
                                state.Devices = Devices.Inputs();
                            }
                            if ((flags & 8) != 0) state.Output = Devices.DefaultId(false);
                            if ((flags & 2) != 0)
                            {
                                try
                                {
                                    if (watcher == null) watcher = new SessionWatcher(Signal);
                                    watcher.Refresh();
                                }
                                catch (Exception) { /* Polling still works without notifications. */ }
                                state.Apps = Devices.Apps();
                                // Session creation precedes the active flag on Windows.
                                // Arm a new stream immediately, before the first sound.
                                var current = new HashSet<int>();
                                foreach (var app in state.Apps)
                                {
                                    app.Opening = opening && !known.Contains(app.Pid);
                                    current.Add(app.Pid);
                                }
                                known = current;
                            }
                        }
                        catch (Exception e) { state.Error = e.Message; }
                        if (!quitting && !dispatcher.HasShutdownStarted)
                            dispatcher.BeginInvoke(new Action(delegate { if (!quitting && flags == options) changed(state); }));
                    }
                    // Session creation wakes immediately. Periodic reconciliation
                    // handles expired sessions, endpoint changes and reconnection.
                    wake.WaitOne(flags == 0 ? Timeout.Infinite : opening ? 90 : 2000);
                }
            }
            finally
            {
                if (watcher != null) watcher.Dispose();
                wake.Dispose();
            }
        }

        public void Dispose()
        {
            quitting = true;
            try { wake.Set(); } catch (ObjectDisposedException) { }
            thread.Join(600);
        }
    }
}
