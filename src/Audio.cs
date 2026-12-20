using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace JohnBeClippin
{
    // Align all streams on the same performance-counter clock. Silence need not
    // arrive in packets, so a missing or expired page reads as zero.
    internal sealed class History
    {
        public const int Rate = 44100;
        public const int MaxSeconds = 300;
        const int Block = Rate / 10;
        const int Bin = Block / 10;
        sealed class Page
        {
            public long Number;
            public readonly short[] Data = new short[Block * 2];
            public readonly int[] Peaks = new int[10];
        }
        sealed class Reservation
        {
            public long First, End;
            public Dictionary<long,Page> Saved;
        }
        Page[] pages;
        readonly List<WeakReference<Reservation>> pending = new List<WeakReference<Reservation>>();
        long until, lastSignal;
        internal long HeldThrough;
        long firstAllowed;
        int duration;
        long lastStamp, lastFrom;
        int lastFrames;

        public static long Frame(long ticks100ns)
        {
            return (long)Math.Round(ticks100ns * (Rate / 10000000.0));
        }

        public static long Now
        {
            get { return (long)(Stopwatch.GetTimestamp() * ((double)Rate / Stopwatch.Frequency)); }
        }

        public History(int seconds, long start)
        {
            firstAllowed = start;
            Resize(seconds, start);
        }

        public void Resize(int seconds, long now)
        {
            lock (this)
            {
                // Growing the ring must not bring back expired pages that were
                // left untouched during a long silent interval.
                int kept = duration == 0 ? seconds : Math.Min(seconds,duration);
                firstAllowed = Math.Max(firstAllowed, now - kept * Rate);
                duration = seconds;
                // Allow late packets to arrive while a save is taking its snapshot.
                var next = new Page[(seconds + 1) * 10];
                if (pages != null)
                {
                    long first = Math.Max(0, Math.Max(until, now) / Block - next.Length + 1);
                    foreach (Page p in pages)
                    {
                        if (p == null) continue;
                        if (p.Number >= first) next[p.Number % next.Length] = p;
                        else Preserve(p);
                    }
                }
                pages = next;
            }
        }

        public void Append(long stamp, short[] samples, int frames, long from = 0, long end = long.MaxValue)
        {
            long pos = Frame(stamp);
            if (pos >= end || pos + frames <= from) return;
            lock (this)
            {
                // A late retry can fit inside the jitter tolerance. Do not
                // slide already-consumed audio on top of the next packet.
                if (pos + frames <= until) return;
                // A single packet can overlap two separate button holds.
                if (stamp == lastStamp && frames == lastFrames && from == lastFrom) return;
                lastStamp = stamp;
                lastFrames = frames;
                lastFrom = from;
                // Compensate for jitter only inside a hold. Never slide a sample
                // across either edge or close a short gap between two presses.
                if (until > 0 && Math.Abs(pos - until) <= Rate / 500 &&
                    Math.Min(pos, until) >= from && Math.Max(pos, until) + frames <= end) pos = until;
                frames = (int)Math.Min(frames, end - pos);
                long first = Math.Max(from, Math.Max(firstAllowed, until));
                int skip = (int)Math.Min(frames, Math.Max(0, first - pos));
                pos += skip;
                int offset = skip * 2;
                frames -= skip;
                while (frames > 0)
                {
                    long number = pos / Block;
                    int start = (int)(pos % Block);
                    int count = Math.Min(frames, Bin - start % Bin);
                    int peak = 0;
                    for (int i = offset; i < offset + count * 2; i++)
                    {
                        int s = samples[i];
                        if (s < 0) s = -s;
                        if (s > peak) peak = s;
                    }
                    int index = (int)(number % pages.Length);
                    Page page = pages[index];
                    // The Windows PCM converter can dither silence to +/-1.
                    if (peak > 2)
                    {
                        if (page == null || (page.Number != number && Preserve(page)))
                            page = pages[index] = new Page();
                        else if (page.Number != number)
                        {
                            Array.Clear(page.Data, 0, page.Data.Length);
                            Array.Clear(page.Peaks, 0, page.Peaks.Length);
                        }
                        page.Number = number;
                        Buffer.BlockCopy(samples, offset * 2, page.Data, start * 4, count * 4);
                        int bin = start / Bin;
                        page.Peaks[bin] = Math.Max(peak, page.Peaks[bin]);
                        // The last bin can end with silence or converter dither.
                        int last = offset + count * 2 - 1;
                        while (samples[last] >= -2 && samples[last] <= 2) last--;
                        lastSignal = pos + (last - offset) / 2 + 1;
                    }
                    pos += count;
                    frames -= count;
                    offset += count * 2;
                }
                until = Math.Max(until, pos);
            }
        }

        // Saving waits briefly for late driver packets. A mark keeps its requested
        // time range alive across duration changes without copying PCM on the UI.
        internal Func<short[]> Reserve(long first, int frames)
        {
            lock (this)
            {
                var request = new Reservation { First = Math.Max(first,firstAllowed), End = first+frames };
                var token = new WeakReference<Reservation>(request);
                pending.Add(token);
                return delegate
                {
                    lock (this)
                    {
                        pending.Remove(token);
                        return lastSignal > first ? Copy(first,frames,request.First,request.Saved) : null;
                    }
                };
            }
        }

        // Retain a page only when it is about to be discarded during a pending
        // save. Weak references prevent an abandoned mark retaining audio.
        bool Preserve(Page page)
        {
            bool needed = false;
            for (int i = pending.Count-1; i >= 0; i--)
            {
                Reservation request;
                if (!pending[i].TryGetTarget(out request)) { pending.RemoveAt(i); continue; }
                if ((page.Number+1)*Block <= request.First || page.Number*Block >= request.End) continue;
                if (request.Saved == null) request.Saved = new Dictionary<long,Page>();
                request.Saved[page.Number] = page;
                needed = true;
            }
            return needed;
        }

        public short[] Read(long first, int frames)
        {
            lock (this) return Copy(first,frames,firstAllowed,null);
        }

        short[] Copy(long first, int frames, long floor, Dictionary<long,Page> saved)
        {
            short[] result = new short[frames * 2];
            long end = first + frames;
            for (long pos = Math.Max(floor, first); pos < end; )
            {
                long number = pos / Block;
                int offset = (int)(pos % Block);
                int length = (int)Math.Min(end - pos, Block - offset);
                Page page;
                if (saved == null || !saved.TryGetValue(number,out page)) page = pages[number % pages.Length];
                if (page != null && page.Number == number)
                    Buffer.BlockCopy(page.Data, offset * 4, result, (int)(pos - first) * 4, length * 4);
                pos += length;
            }
            return result;
        }

        public bool HasSignal(long first)
        {
            lock (this) return lastSignal > Math.Max(first,firstAllowed);
        }

        public void Peaks(long first, int frames, int[] bars)
        {
            lock (this)
            {
                // Display bars can be shorter than a 10 ms peak bin. Use the
                // cached maximum only for complete bins within the bar.
                long pos = Math.Max(firstAllowed, first);
                for (int i = 0; i < bars.Length; i++)
                {
                    long end = first + ((i+1L)*frames + bars.Length-1) / bars.Length;
                    while (pos < end)
                    {
                        long number = pos / Block;
                        int offset = (int)(pos % Block);
                        int count = (int)Math.Min(end-pos,Bin-offset%Bin);
                        Page page = pages[number % pages.Length];
                        if (page != null && page.Number == number && page.Peaks[offset/Bin] > bars[i])
                        {
                            if (count == Bin) bars[i] = page.Peaks[offset/Bin];
                            else for (int k = offset*2; k < (offset+count)*2; k++)
                                bars[i] = Math.Max(bars[i],Math.Abs((int)page.Data[k]));
                        }
                        pos += count;
                    }
                }
            }
        }
    }

    internal sealed class Channel
    {
        public readonly string Name, DeviceId;
        public readonly int Pid;
        public readonly History Buffer;
        public volatile string Error;
        public volatile bool Ready;
        public volatile bool Speaking;
        public long LastSeen, RetryAt;
        public bool Running { get { return cancel != null; } }
        volatile ManualResetEvent cancel;
        readonly Func<bool> gate;
        struct Hold { public long From, End; }
        readonly Queue<Hold> completed;
        long pressedAt;

        public Channel(int pid, string name, string id, int seconds, Func<bool> gate, History history = null)
        {
            Name = name;
            DeviceId = id;
            Pid = pid;
            LastSeen = History.Now;
            Buffer = history ?? new History(seconds, LastSeen);
            this.gate = gate;
            if (gate != null) completed = new Queue<Hold>();
        }

        void PollGate() { ObserveGate(gate(), History.Now); }

        // Record button transitions on the capture thread, even if the device
        // batches its packets. The queue contains timestamps only, never audio.
        internal void ObserveGate(bool down, long now)
        {
            if (down || Speaking) Volatile.Write(ref Buffer.HeldThrough, now);
            if (down == Speaking) return;
            if (down) pressedAt = now;
            else if (now > pressedAt)
            {
                // Bound state during a prolonged driver stall.
                if (completed.Count == 128) completed.Dequeue();
                completed.Enqueue(new Hold { From = pressedAt, End = now });
            }
            Speaking = down;
        }

        internal void Accept(long t, short[] data, int frames)
        {
            if (gate == null) { Buffer.Append(t, data, frames); return; }
            PollGate();
            // Delivery can lag behind key-up. Accept only the frames that were
            // captured during a measured hold, including partial edge packets.
            long pos = History.Frame(t);
            while (completed.Count > 0 && completed.Peek().End <= pos) completed.Dequeue();
            foreach (var hold in completed)
            {
                if (hold.From >= pos + frames) break;
                Buffer.Append(t, data, frames, hold.From, hold.End);
            }
            if (Speaking) Buffer.Append(t, data, frames, pressedAt, Buffer.HeldThrough);
        }

        public void Start()
        {
            if (Running) return;
            Error = null;
            var signal = cancel = new ManualResetEvent(false);
            var worker = new Thread(delegate()
            {
                try
                {
                    if (completed != null) completed.Clear();
                    Wasapi.Run(Pid, DeviceId, signal, Accept, delegate { Ready = true; },
                        gate == null ? null : (Action)PollGate);
                    if (!signal.WaitOne(0)) Error = "Audio device disconnected.";
                }
                catch (Exception e) { if (!signal.WaitOne(0)) Error = e.Message; }
                finally
                {
                    lock (this)
                    {
                        if (cancel == signal) { Ready = false; Speaking = false; }
                        signal.Dispose();
                        if (cancel == signal) cancel = null;
                    }
                }
            });
            worker.IsBackground = true;
            worker.Name = "Audio - " + Name;
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start();
        }

        public void Stop()
        {
            lock (this)
            {
                if (cancel != null) cancel.Set();
                Ready = false;
                Speaking = false;
            }
        }
    }

    internal sealed class Take
    {
        public long First;
        public int Frames;
        public Channel Pc, Mic;
        public Channel[] Apps;
        public DateTime Time;
        public bool MicHeld, MicUnavailable;
        public int MicMode;
        readonly Dictionary<Channel,Func<short[]>> pending = new Dictionary<Channel,Func<short[]>>();

        internal void Reserve(Channel c)
        {
            if (c != null) pending[c] = c.Buffer.Reserve(First,Frames);
        }

        internal short[] Read(Channel c)
        {
            if (c == null) return null;
            Func<short[]> read;
            if (!pending.TryGetValue(c,out read))
                return c.Buffer.HasSignal(First) ? c.Buffer.Read(First,Frames) : null;
            pending.Remove(c);
            return read();
        }
    }

    // Mutations run on the UI dispatcher. Only device discovery, audio readers
    // and file writers run on background threads.
    internal sealed class Recorder : IDisposable
    {
        readonly Dictionary<int,Channel> apps = new Dictionary<int,Channel>();
        readonly List<Channel> retired = new List<Channel>();
        public Channel Pc, Mic;
        public int Seconds;
        public long Since;
        public bool Paused = true;
        public bool Separate = true;
        public string DiscoveryError;
        public bool EndpointOnly;
        public int MicMode;
        public string MicId;
        public Func<bool> IsHeld = delegate { return false; };
        public IEnumerable<Channel> Apps { get { return apps.Values; } }

        public Recorder(int seconds) { Seconds = seconds; }

        public void Resume()
        {
            if (!Paused) return;
            Paused = false;
            Since = History.Now;
            StartPc(null);
            SetMic(MicMode, MicId);
        }

        void StartPc(string id)
        {
            if (Pc != null) Pc.Stop();
            Pc = new Channel(EndpointOnly ? 0 : -2, "PC audio", id, Seconds, null);
            Pc.Start();
        }

        public void SetMic(int mode, string device)
        {
            if (Mic != null && Mic.Running && MicMode == mode && MicId == device) return;
            MicMode = mode;
            MicId = device;
            RestartMic(null);
        }

        void RestartMic(History history)
        {
            if (Mic != null) Mic.Stop();
            Mic = null;
            if (Paused || MicMode == 0) return;
            Mic = new Channel(-1, "Microphone", MicId, Seconds, MicMode == 2 ? IsHeld : null, history);
            Mic.Start();
        }

        public void SetDuration(int seconds)
        {
            if (Seconds == seconds) return;
            long now = History.Now;
            Since = Math.Max(Since, now - Seconds * History.Rate);
            Seconds = seconds;
            foreach (var c in All()) c.Buffer.Resize(seconds, now);
        }

        IEnumerable<Channel> All()
        {
            if (Pc != null) yield return Pc;
            if (Mic != null) yield return Mic;
            foreach (var c in apps.Values) yield return c;
            foreach (var c in retired) yield return c;
        }

        public void ClearApps()
        {
            foreach (var c in apps.Values) c.Stop();
            apps.Clear();
            retired.Clear();
        }

        public void Pause()
        {
            if (Pc != null) Pc.Stop();
            if (Mic != null) Mic.Stop();
            Pc = Mic = null;
            ClearApps();
            Paused = true;
        }

        public void Dispose() { Pause(); }

        public void Refresh(IList<AudioApp> current, string defaultOutput, bool inputChanged)
        {
            if (Paused) return;
            long now = History.Now;
            if (Pc.Error != null && !EndpointOnly)
            {
                EndpointOnly = true;
                StartPc(defaultOutput);
            }
            else if (EndpointOnly && defaultOutput != null && Pc.DeviceId != defaultOutput)
                StartPc(defaultOutput);
            else Retry(Pc, now);

            if (Mic != null)
            {
                // Following Windows to a new default device must not erase
                // the part of the replay already captured on the old device.
                if (inputChanged && String.IsNullOrEmpty(MicId)) RestartMic(Mic.Buffer);
                else Retry(Mic, now);
            }
            if (!Separate || current == null) return;
            retired.RemoveAll(c => !c.Buffer.HasSignal(now - (Seconds + 1) * History.Rate));
            // A Discord parent stream includes its children. Stop a superseded
            // capture before opening the replacement to avoid recording both.
            foreach (var c in apps.Values.Where(old => Devices.IsDiscord(old.Name) &&
                !current.Any(app => app.Pid == old.Pid && app.Name == old.Name)).ToArray())
                Retire(c, now);
            foreach (AudioApp a in current)
            {
                if ((!a.Active && !a.Opening) || a.Pid <= 0) continue;
                Channel c;
                if (apps.TryGetValue(a.Pid, out c) && c.Name != a.Name)
                    Retire(c, now);
                if (!apps.TryGetValue(a.Pid, out c))
                {
                    c = retired.FirstOrDefault(old => old.Pid == a.Pid && old.Name == a.Name && !old.Running);
                    if (c == null) c = new Channel(a.Pid, a.Name, null, Seconds, null);
                    else retired.Remove(c);
                    apps.Add(a.Pid, c);
                    c.Start();
                }
                c.LastSeen = now;
                Retry(c, now);
            }
            foreach (var c in apps.Values.Where(a => a.LastSeen < now - 3 * History.Rate).ToArray())
                Retire(c, now);
        }

        void Retire(Channel c, long now)
        {
            c.Stop();
            apps.Remove(c.Pid);
            if (c.Buffer.HasSignal(now - Seconds * History.Rate)) retired.Add(c);
        }

        static void Retry(Channel c, long now)
        {
            if (c.Error == null || c.Running || now < c.RetryAt) return;
            c.RetryAt = now + 6 * History.Rate;
            c.Start();
        }

        public Take Mark()
        {
            long now = History.Now;
            long start = Math.Max(Since, now - Seconds * History.Rate);
            if (Paused || now - start < History.Rate / 10) return null;
            var take = new Take { Pc = Pc, Mic = Mic, Apps = apps.Values.Concat(retired).ToArray(),
                MicMode = MicMode, MicUnavailable = MicMode > 0 && (Mic == null || !Mic.Ready || Mic.Error != null),
                MicHeld = Mic != null && MicMode == 2 && Volatile.Read(ref Mic.Buffer.HeldThrough) > start,
                First = start, Frames = (int)(now - start), Time = DateTime.Now };
            take.Reserve(Pc);
            take.Reserve(Mic);
            foreach (var c in take.Apps) take.Reserve(c);
            return take;
        }
    }
}
