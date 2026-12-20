using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Threading;

namespace JohnClipper
{
    internal sealed class Discovery : IDisposable
    {
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly Thread thread;
        volatile bool quitting;
        volatile int options;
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
            if (!quitting)
                try { wake.Set(); } catch (ObjectDisposedException) { }
        }

        void Scan()
        {
            SessionWatcher watcher = null;
            try
            {
                while (!quitting)
                {
                    int flags = options;
                    State state = new State();
                    if ((flags & 2) == 0 && watcher != null)
                    {
                        watcher.Dispose();
                        watcher = null;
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
                            }
                        }
                        catch (Exception e) { state.Error = e.Message; }
                        if (!quitting && !dispatcher.HasShutdownStarted)
                            dispatcher.BeginInvoke(new Action(delegate { if (!quitting && flags == options) changed(state); }));
                    }
                    // Session creation wakes immediately. Periodic reconciliation
                    // handles expired sessions, endpoint changes and reconnection.
                    if (wake.WaitOne(flags == 0 ? Timeout.Infinite : 2000) && !quitting)
                        Thread.Sleep(48);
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
            wake.Set();
            thread.Join(600);
        }
    }
}
