using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using JohnBeClippin;

// Requires a Windows playback device. These fixtures emit only zeros.
// The source can be longer than the playback range or end unexpectedly.
internal static class AudioPlaybackProbe
{
    const int Rate = 44100;

    sealed class PartialReads : MemoryStream
    {
        internal PartialReads(int frames) : base(new byte[frames * 4]) { }

        public override int Read(byte[] buffer, int offset, int count)
        {
            // Include incomplete frames to exercise byte-accurate assembly.
            return base.Read(buffer,offset,Math.Min(count,271));
        }
    }

    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    static void Range(int frames, int start)
    {
        using (var pcm = new PartialReads(start + frames + 137))
        {
            pcm.Position = start * 4L;
            var positions = new List<int>();
            var timer = Stopwatch.StartNew();
            AudioPlayback.Run(pcm,frames,positions.Add,CancellationToken.None);
            Check(pcm.Position == (start + frames) * 4L, "The player read outside the requested range.");
            Check(positions.Count >= 2 && positions[0] == 0 && positions[positions.Count-1] == frames,
                "Playback must report the first and final frame.");
            for (int i = 1; i < positions.Count; i++)
                Check(positions[i] > positions[i - 1], "The device cursor moved backwards or repeated.");
            if (frames >= Rate / 2)
            {
                Check(positions.Count >= frames * 8L / Rate, "Insufficient playback position updates.");
                Check(timer.ElapsedMilliseconds >= frames * 1000L / Rate - 150, "Audio stopped too soon.");
            }
            Console.WriteLine("PASS {0} frames from offset {1}, {2} device reports, {3} ms",
                frames,start,positions.Count,timer.ElapsedMilliseconds);
        }
    }

    static void Cancel()
    {
        using (var pcm = new PartialReads(Rate*5))
        using (var cancel = new CancellationTokenSource())
        {
            int last = -1;
            var timer = new Stopwatch();
            try
            {
                AudioPlayback.Run(pcm,Rate*5,delegate(int position)
                {
                    last = position;
                    if (position > 0)
                    {
                        timer.Start();
                        cancel.Cancel();
                    }
                },cancel.Token);
                throw new Exception("Cancellation was ignored.");
            }
            catch (OperationCanceledException)
            {
                Check(timer.IsRunning && timer.ElapsedMilliseconds < 1500, "Playback did not stop promptly.");
                Check(last > 0 && last < Rate && pcm.Position < Rate * 4, "Playback read too far ahead.");
            }
        }
    }

    static int Main()
    {
        try
        {
            ClipSound.Play(new short[Rate/5],CancellationToken.None);
            Range(5*Rate + 317,0);        // full playback exceeds the Soundboard limit
            Range(Rate * 7 / 10,1931);    // selection beginning inside a longer track
            for (int i = 0; i < 5; i++) Cancel();
            Console.WriteLine("PASS rapid stop and bounded read-ahead");
            using (var pcm = new PartialReads(Rate))
            {
                try
                {
                    AudioPlayback.Run(pcm,Rate+1,delegate { },CancellationToken.None);
                    throw new Exception("A truncated source was accepted.");
                }
                catch (EndOfStreamException) { }
                pcm.Position = 0;
                try
                {
                    AudioPlayback.Run(pcm,Rate,delegate(int n) { if (n > 0) throw new ApplicationException(); },
                                      CancellationToken.None);
                    throw new Exception("A failed callback was ignored.");
                }
                catch (ApplicationException) { }
                pcm.Position = 0;
                try
                {
                    AudioPlayback.Run(pcm,Rate,delegate { },new CancellationToken(true));
                    throw new Exception("Pre-cancelled playback started.");
                }
                catch (OperationCanceledException) { Check(pcm.Position == 0,"Read after cancellation."); }
            }
            Range(1,5);
            Console.WriteLine("PASS incomplete audio, callback failure, cancellation and output reuse");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
