using System;
using System.Collections.Generic;
using System.IO;

namespace JohnBeClippin
{
    internal sealed partial class TrackOverview
    {
        // A piece points directly into an original WAV or decoded buffer.
        // Available can be shorter than Count for a track ending in silence.
        // Saving an edit for undo never copies PCM or chains old edits together.
        struct Piece
        {
            internal readonly TrackOverview Source;
            internal readonly int Offset, Count, Available;

            internal Piece(TrackOverview source, int offset, int count, int available)
            {
                Count = count;
                Available = Math.Max(0,Math.Min(count,available));
                Source = Available == 0 ? null : source;
                Offset = Available == 0 ? 0 : offset;
            }
        }

        readonly Piece[] pieces;
        internal readonly int[] Joins = new int[0];

        TrackOverview(List<Piece> spans)
        {
            pieces = spans.ToArray();
            Joins = new int[pieces.Length-1];
            for (int i = 0; i < pieces.Length; i++)
            {
                if (i > 0) Joins[i-1] = Frames;
                Frames += pieces[i].Count;
            }
            EditedPeaks(0,Frames,Peaks);
        }

        int PieceAt(int frame)
        {
            int i = Array.BinarySearch(Joins,frame);
            return i < 0 ? ~i : i+1;
        }

        int PieceStart(int i) { return i == 0 ? 0 : Joins[i-1]; }

        static void Append(List<Piece> spans, TrackOverview track, int start, int count)
        {
            if (count == 0) return;
            if (track == null || track.pieces == null)
            {
                spans.Add(new Piece(track,start,count,track == null ? 0 : track.Frames-start));
                return;
            }
            // Extend the final span with silence if the timeline is longer
            // than this lane. Never bring back samples from a trimmed edge.
            for (int i = track.PieceAt(start); count > 0; i++)
            {
                var part = track.pieces[i];
                int skip = start-track.PieceStart(i);
                int take = i == track.Joins.Length ? count : Math.Min(count,part.Count-skip);
                spans.Add(new Piece(part.Source,part.Offset+skip,take,part.Available-skip));
                start += take;
                count -= take;
            }
        }

        internal static TrackOverview Slice(TrackOverview source, int timelineFrames, int start, int count)
        {
            if (timelineFrames < 1 || timelineFrames > ImportLimit) throw new ArgumentOutOfRangeException("timelineFrames");
            if (count < 1 || start < 0 || start > timelineFrames-count) throw new ArgumentOutOfRangeException("count");
            var spans = new List<Piece>();
            Append(spans,source,start,count);
            return new TrackOverview(spans);
        }

        internal static TrackOverview Splice(TrackOverview source, int timelineFrames, int at, int remove,
                                             TrackOverview insert, int insertFrames)
        {
            if (timelineFrames < 0 || timelineFrames > ImportLimit) throw new ArgumentOutOfRangeException("timelineFrames");
            if (at < 0 || at > timelineFrames) throw new ArgumentOutOfRangeException("at");
            if (remove < 0 || remove > timelineFrames-at) throw new ArgumentOutOfRangeException("remove");
            int kept = timelineFrames-remove;
            if (insertFrames < 0 || insertFrames > ImportLimit-kept) throw new ArgumentOutOfRangeException("insertFrames");
            if (kept+insertFrames == 0) throw new ArgumentException("Keep at least one frame of audio.");
            if (remove == 0 && insertFrames == 0) return Slice(source,timelineFrames,0,timelineFrames);
            var spans = new List<Piece>();
            Append(spans,source,0,at);
            Append(spans,insert,0,insertFrames);
            Append(spans,source,at+remove,kept-at);
            return new TrackOverview(spans);
        }

        // Fade into and out of each interior join for two milliseconds.
        // Use the edit timeline, never the current preview or buffer edges.
        const int FadeFrames = History.Rate / 500;
        int FadeDistance(int i, int frame)
        {
            int distance = i == 0 ? FadeFrames : frame;
            return i == Joins.Length ? distance : Math.Min(distance,pieces[i].Count-frame-1);
        }

        int PiecePeak(int i, int start, int end)
        {
            var part = pieces[i];
            end = Math.Min(end,part.Available);
            if (start >= end) return 0;
            var source = part.Source;
            if (source.importedPcm == null)
            {
                // Align adjacent bars to the same cached bin. Discard partial
                // bins at a cut so a removed peak cannot leak past the join.
                int first = part.Offset+start, stop = part.Offset+end;
                int a = (first+(start == 0 ? PeakFrames-1 : PeakFrames/2))/PeakFrames;
                int round = end == part.Available ? 0 : PeakFrames/2;
                int b = (stop+(stop == source.Frames ? PeakFrames-1 : round))/PeakFrames;
                if (a >= b)
                {
                    a = ((first+stop-1)/2)/PeakFrames;
                    b = a+1;
                }
                return source.CachedPeak(a,b);
            }

            int peak = 0;
            while (start < end)
            {
                int left = FadeDistance(i,start), right = FadeDistance(i,end-1);
                if (left >= FadeFrames && right >= FadeFrames) break;
                int frame = left < right ? start++ : --end;
                int pos = part.Offset+frame;
                peak = Math.Max(peak,source.SamplePeak(pos,pos+1)*Math.Min(left,right)/FadeFrames);
            }
            return Math.Max(peak,source.ImportedPeak(part.Offset+start,part.Offset+end));
        }

        void EditedPeaks(int start, int count, int[] peaks)
        {
            int i = PieceAt(start), pos = start;
            for (int bar = 0; bar < peaks.Length; bar++)
            {
                int end = start+(int)((long)count*(bar+1)/peaks.Length), peak = 0;
                while (pos < end)
                {
                    int first = PieceStart(i), stop = first+pieces[i].Count;
                    int next = Math.Min(end,stop);
                    peak = Math.Max(peak,PiecePeak(i,pos-first,next-first));
                    if (next == stop) i++;
                    pos = next;
                }
                peaks[bar] = peak;
            }
        }

        sealed class SpliceStream : Stream
        {
            readonly TrackOverview track;
            readonly Dictionary<TrackOverview,Stream> files = new Dictionary<TrackOverview,Stream>();
            readonly byte[] block = new byte[4096];
            readonly short[] pcm = new short[2048];
            readonly int length;
            int frame, index, position, offset, buffered;
            bool disposed;

            internal SpliceStream(TrackOverview edited, int start)
            {
                track = edited;
                frame = start;
                index = track.PieceAt(start);
                length = (track.Frames-start)*4;
                // Validate native tracks once and hold their handles across
                // joins so a file cannot change midway through an export.
                try
                {
                    foreach (var part in track.pieces)
                    {
                        var source = part.Source;
                        if (source != null && source.importedPcm == null && !files.ContainsKey(source))
                            files.Add(source,source.FullTrack());
                    }
                }
                catch { Dispose(); throw; }
            }

            void Fill()
            {
                var part = track.pieces[index];
                int start = frame-track.PieceStart(index);
                int count = Math.Min(part.Count-start,block.Length/4);
                int audio = Math.Max(0,Math.Min(count,part.Available-start));
                if (audio > 0)
                {
                    int sourceFrame = part.Offset+start;
                    if (part.Source.importedPcm != null)
                        Buffer.BlockCopy(part.Source.importedPcm,sourceFrame*4,block,0,audio*4);
                    else
                    {
                        var file = files[part.Source];
                        if (position == 0 || start == 0)
                            file.Seek((sourceFrame-part.Source.Frames)*4L,SeekOrigin.End);
                        ReadBlock(file,block,audio*4);
                    }
                    if (track.FadeDistance(index,start) < FadeFrames ||
                        track.FadeDistance(index,start+audio-1) < FadeFrames)
                    {
                        Buffer.BlockCopy(block,0,pcm,0,audio*4);
                        for (int i = 0; i < audio; i++)
                        {
                            int d = track.FadeDistance(index,start+i);
                            if (d >= FadeFrames) continue;
                            pcm[2*i] = (short)(pcm[2*i]*d/FadeFrames);
                            pcm[2*i+1] = (short)(pcm[2*i+1]*d/FadeFrames);
                        }
                        Buffer.BlockCopy(pcm,0,block,0,audio*4);
                    }
                }
                if (audio < count) Array.Clear(block,audio*4,(count-audio)*4);
                if (start+count == part.Count) index++;
                frame += count;
                offset = 0;
                buffered = count*4;
            }

            public override int Read(byte[] buffer, int index, int count)
            {
                if (disposed) throw new ObjectDisposedException("SpliceStream");
                if (buffer == null) throw new ArgumentNullException("buffer");
                if (index < 0 || count < 0 || index > buffer.Length-count) throw new ArgumentOutOfRangeException("index");
                int total = Math.Min(count,length-position);
                for (int copied = 0; copied < total;)
                {
                    if (buffered == 0) Fill();
                    int take = Math.Min(buffered,total-copied);
                    Buffer.BlockCopy(block,offset,buffer,index+copied,take);
                    offset += take;
                    buffered -= take;
                    position += take;
                    copied += take;
                }
                return total;
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing && !disposed)
                {
                    disposed = true;
                    foreach (var file in files.Values) file.Dispose();
                }
                base.Dispose(disposing);
            }

            public override long Length { get { return length; } }
            public override long Position
            {
                get { return position; }
                set { throw new NotSupportedException(); }
            }
            public override bool CanRead { get { return !disposed; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return false; } }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
            public override void SetLength(long value) { throw new NotSupportedException(); }
            public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
        }
    }
}
