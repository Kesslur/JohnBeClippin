using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace JohnBeClippin
{
    internal sealed partial class Shell
    {
        // While choosing the second part, use the regular editor with its own
        // zoom, preview, mix and gain. Cancel restores the destination intact.
        EditState destination;
        CancellationTokenSource addRead;
        Button replaceAudio, layerAudio;
        enum Placement { After, Replace, Layer }

        void ChooseAudio()
        {
            if (!CanOpenClip() || selected == null || exporting) return;
            StopPreview();
            var menu = Picker(addAudio);
            var browse = new MenuItem { Header = "Open audio file…" };
            browse.Click += delegate
            {
                try
                {
                    var path = PickAudioFile("Choose audio to add");
                    if (path == null) return;
                    path = AudioPath(path);
                    BeginAdd(new Clip { Folder = Path.GetDirectoryName(path), Tracks = new[] { path }, Imported = true });
                }
                catch (Exception e) { Toast(e.Message); }
            };
            menu.Items.Add(browse);
            var original = new MenuItem { Header = "Another part of this recording" };
            original.Click += delegate { BeginAdd(editing); };
            menu.Items.Add(original);
            try
            {
                var recent = Clip.Recent(settings.Folder);
                if (recent.Length > 0)
                {
                    menu.Items.Add(new MenuItem { Header = "Recent clips", IsEnabled = false, Foreground = Color("Muted") });
                    foreach (var clip in recent)
                    {
                        var item = new MenuItem { Header = clip.DisplayTime(true), ToolTip = clip.Folder };
                        item.Click += delegate { BeginAdd(clip); };
                        menu.Items.Add(item);
                    }
                }
            }
            catch (Exception e) { Toast("Could not list recent clips. " + e.Message); }
            menu.IsOpen = true;
        }

        internal void BeginAdd(Clip source)
        {
            if (!CanOpenClip() || selected == null || exporting || source == null) return;
            destination = CaptureEdit();
            BuildEditor(source,editorLibrary,null);
        }

        void CancelAdd()
        {
            if (destination != null) ShowState(destination);
        }

        void AddInstructions(StackPanel root)
        {
            if (!editing.Imported)
            {
                var source = Text(editing.Title.StartsWith("Clip ",StringComparison.OrdinalIgnoreCase) ?
                    editing.DisplayTime(true) : editing.Title,true);
                source.Foreground = Color("Accent");
                source.Margin = new Thickness(2,0,0,7);
                root.Children.Add(source);
            }
            var info = Text(String.Format("Choose the part to add. Insert after {0:0.00#} s, replace {1:0.00#}–{0:0.00#} s, or layer from {1:0.00#} s.",
                destination.End/(double)History.Rate,destination.Start/(double)History.Rate),true);
            info.Margin = new Thickness(2,0,0,12);
            info.TextWrapping = TextWrapping.Wrap;
            root.Children.Add(info);
        }

        FrameworkElement BuildInsertActions(StackPanel root)
        {
            var row = new DockPanel();
            export = Button("Insert after",() => AddSelection(Placement.After),"Primary");
            export.ToolTip = "Put this audio directly after the original selection, moving later audio to the right.";
            root.RegisterName("InsertAudio",export);
            replaceAudio = Button("Replace",() => AddSelection(Placement.Replace));
            replaceAudio.ToolTip = "Replace the original selection across all tracks.";
            root.RegisterName("ReplaceAudio",replaceAudio);
            layerAudio = Button("Layer",() => AddSelection(Placement.Layer));
            layerAudio.ToolTip = "Play this audio over the original tracks, starting at the left edge of the selection.";
            root.RegisterName("LayerAudio",layerAudio);
            foreach (var b in new[] { layerAudio, replaceAudio, export })
            {
                b.IsEnabled = false;
                b.Height = 42;
                b.Padding = new Thickness(6,4,6,4);
                if (b != export)
                {
                    DockPanel.SetDock(b,Dock.Right);
                    b.Width = b == layerAudio ? 79 : 87;
                    b.Margin = new Thickness(8,0,0,0);
                }
                row.Children.Add(b);
            }
            return row;
        }

        static EditState JoinAudio(EditState target, TrackOverview part, string name, Placement mode)
        {
            int at = mode == Placement.After ? target.End : target.Start;
            int remove = mode == Placement.Replace ? target.End-target.Start : 0;
            int end = at+part.Frames;
            int total = mode == Placement.Layer ? Math.Max(target.Frames,end) : target.Frames-remove+part.Frames;
            if (total > TrackOverview.ImportLimit)
                throw new InvalidDataException("Keep the combined timeline at 10 minutes or less. Try Keep only first.");
            int n = target.Sources.Length;
            var tracks = new TrackOverview[n+1];
            for (int i = 0; i < n; i++)
            {
                var source = target.Sources[i];
                if (source == null) continue;
                tracks[i] = mode == Placement.Layer ?
                    (total == target.Frames ? source : TrackOverview.Slice(source,total,0,total)) :
                    TrackOverview.Splice(source,target.Frames,at,remove,null,part.Frames);
            }
            // A separate lane keeps each addition independently adjustable.
            tracks[n] = TrackOverview.Splice(null,total,at,part.Frames,part,part.Frames);
            int start = target.Start;
            if (mode == Placement.Layer) end = Math.Max(end,target.End);
            if (end-start > Clips.Limit)
            {
                // Keep both sides of the join in view for oversize combinations.
                start = Math.Max(start,Math.Min(at-Clips.Limit/2,end-Clips.Limit));
                end = start+Clips.Limit;
            }
            var next = target.Changed(tracks,total,start,end);
            next.AddedNames = target.AddedNames.Concat(new[] { name }).ToArray();
            next.Levels = target.Levels.Concat(new[] { 0 }).ToArray();
            next.Included = target.Included.Concat(new[] { true }).ToArray();
            next.Focus = n;
            next.TrackScroll = Double.PositiveInfinity;
            return next;
        }

        async void AddSelection(Placement mode)
        {
            if (destination == null || selected == null || addRead != null || !export.IsEnabled ||
                closing || quitAfterWrite) return;
            StopPreview();
            var target = destination;
            var mix = Included();
            var sources = mix.Select(l => l.Source).ToArray();
            var levels = mix.Select(l => l.Gain.Decibels).ToArray();
            int start = selected.Wave.Start, count = selected.Wave.End-start;
            int db = clipGain.Decibels;
            int revision = editRevision;
            string name = editing.Imported && editing.Tracks.Length == 1 ? Clip.FileName(editing.Tracks[0]) :
                mix.Length == 1 ? mix[0].Title : "Mix " + (target.AddedNames.Length+1);
            using (var cancel = addRead = new CancellationTokenSource())
            {
                UpdateEditButtons();
                try
                {
                    // Render only the chosen part. No temporary files, secondary
                    // MP3 encoding, or long-lived copy of the donor recording.
                    var part = await Task.Run(() =>
                    {
                        var pcm = TrackMix.Cut(sources,start,count,levels);
                        cancel.Token.ThrowIfCancellationRequested();
                        ClipGain.Apply(pcm,db);
                        return TrackOverview.FromPcm(pcm);
                    },cancel.Token);
                    if (cancel.IsCancellationRequested || closing || quitAfterWrite || destination != target) return;
                    if (revision != editRevision)
                    {
                        Toast("The selection changed. Choose how to add this part again.");
                        return;
                    }
                    var result = JoinAudio(target,part,name,mode);
                    addRead = null;
                    CommitEdit(target,result);
                    if (mode == Placement.After && target.End-target.Start+count > Clips.Limit)
                        Toast("Both parts are on the timeline. Export uses the highlighted 10 seconds.");
                }
                catch (OperationCanceledException) { }
                catch (Exception e)
                {
                    if (addRead == cancel && !closing) Toast("Could not add audio. " + e.Message);
                }
                finally
                {
                    if (addRead == cancel)
                    {
                        addRead = null;
                        UpdateEditButtons();
                    }
                }
            }
        }
    }
}
