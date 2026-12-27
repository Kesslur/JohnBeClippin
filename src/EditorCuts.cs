using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace JohnBeClippin
{
    internal sealed partial class Shell
    {
        // Keep the edit history local to one open recording. Sources are immutable
        // lists of frame ranges, so undo doesn't duplicate the recording's PCM.
        sealed class EditState
        {
            internal Clip Clip;
            internal TrackOverview[] Sources;
            internal string[] AddedNames;
            internal int[] Levels;
            internal bool[] Included;
            internal int Frames, Start, End, Focus, Master, InitialStart, DiscordStart;
            internal TimelineView View, Fine;
            internal int DetailStart;
            internal double Scroll, TrackScroll;

            internal EditState Changed(TrackOverview[] tracks, int frames, int start, int end)
            {
                var next = (EditState)MemberwiseClone();
                next.Sources = tracks;
                next.Frames = frames;
                next.Start = start;
                next.End = end;
                next.InitialStart = -1;
                next.View = next.Fine = null;
                next.DetailStart = -1;
                return next;
            }
        }

        readonly List<EditState> undo = new List<EditState>(), redo = new List<EditState>();
        Button cutOut, keepOnly, addAudio, undoEdit, redoEdit;

        void ResetEdits()
        {
            undo.Clear();
            redo.Clear();
            destination = null;
        }

        EditState CaptureEdit()
        {
            return new EditState {
                Clip = editing, Frames = frames,
                Start = selected.Wave.Start, End = selected.Wave.End,
                InitialStart = initialStart, DiscordStart = discordStart,
                Focus = Array.IndexOf(lanes,selected), Master = clipGain.Decibels,
                Sources = lanes.Select(l => l.Source).ToArray(),
                AddedNames = lanes.Where(l => l.Added).Select(l => l.Title).ToArray(),
                Levels = lanes.Select(l => l.Gain.Decibels).ToArray(),
                Included = lanes.Select(l => l.Included).ToArray(),
                View = timeline, Fine = fineView, DetailStart = detailStart,
                Scroll = Find<ScrollViewer>("Scroll").VerticalOffset, TrackScroll = trackList.VerticalOffset
            };
        }

        void RestoreEdit(EditState state)
        {
            frames = state.Frames;
            initialStart = state.InitialStart;
            discordStart = state.DiscordStart;
            selected = lanes[state.Focus];
            for (int i = 0; i < lanes.Length; i++)
            {
                var lane = lanes[i];
                lane.Source = state.Sources[i];
                if (lane.Source == null)
                {
                    lane.Mark.Foreground = Color("Amber");
                    lane.Mark.Text = "\uE7BA";
                    lane.Row.ToolTip = "Track unavailable. Reopen the recording to retry.";
                    continue;
                }
                lane.Wave.Load(lane.Source,frames);
                lane.Label.IsEnabled = lane.Solo.IsEnabled = true;
                lane.Included = state.Included[i];
                if (lane.Fader != null) lane.Fader.Value = state.Levels[i];
            }
            gainSlider.Value = state.Master;
            SetTimeline(state.Start,state.End,state);
            Find<ScrollViewer>("Scroll").ScrollToVerticalOffset(state.Scroll);
            trackList.ScrollToVerticalOffset(state.TrackScroll);
        }

        void SetTimeline(int start, int end, EditState state)
        {
            timeline = state != null && state.View != null ? state.View : new TimelineView(frames);
            fineView = state != null && state.Fine != null ? state.Fine : new TimelineView(DetailFrames);
            if (timeline.Zoomed) DrawTimeline();
            else UpdateRuler();
            if (state != null && state.DetailStart >= 0 && frames > TrackOverview.FineTrimThreshold)
            {
                detailStart = state.DetailStart;
                detail.Tint = selected.Wave.Tint;
                DrawFineView();
                SizeTracks();
                detailTime.Visibility = detail.Visibility = Visibility.Visible;
            }
            updating = true;
            length.Minimum = Math.Min(.1,(end-start) / (double)History.Rate);
            length.Maximum = Math.Min(Clips.Limit,frames) / (double)History.Rate;
            updating = false;
            discordLength.IsEnabled = length.IsEnabled = true;
            RefreshMix();
            SetRange(start,end);
        }

        void ShowState(EditState state)
        {
            destination = null;
            BuildEditor(state.Clip,editorLibrary,state);
        }

        void CommitEdit(EditState before, EditState after)
        {
            redo.Clear();
            if (undo.Count == 32) undo.RemoveAt(0);
            undo.Add(before);
            ShowState(after);
        }

        void MoveInHistory(List<EditState> from, List<EditState> to)
        {
            if (from.Count == 0 || selected == null || destination != null || exporting) return;
            to.Add(CaptureEdit());
            var state = from[from.Count-1];
            from.RemoveAt(from.Count-1);
            ShowState(state);
        }

        void TrimTimeline(bool keep)
        {
            if (selected == null || destination != null || exporting || selectionFrames >= frames) return;
            var before = CaptureEdit();
            int count = before.End-before.Start;
            int total = keep ? count : frames-count;
            var tracks = new TrackOverview[lanes.Length];
            for (int i = 0; i < tracks.Length; i++)
            {
                var source = before.Sources[i];
                if (source == null) continue;
                // Muted lanes must stay aligned when brought back into the mix.
                tracks[i] = keep ? TrackOverview.Slice(source,frames,before.Start,count) :
                    TrackOverview.Splice(source,frames,before.Start,count,null,0);
            }
            int span = Math.Min(total,Clips.Limit);
            int start = Math.Max(0,Math.Min(total-span,before.Start-span/2));
            var after = before.Changed(tracks,total,start,start+span);
            if (total > Clips.Limit && timeline.Zoomed)
                after.View = timeline.AtJoin(total,before.Start);
            CommitEdit(before,after);
        }

        Button EditButton(string id, string text, string hint, Action action)
        {
            var b = Button(text,action,"Quiet");
            b.Height = b.MinHeight = 29;
            b.FontSize = 13;
            b.Padding = new Thickness(8,0,8,0);
            b.Margin = new Thickness(0,0,6,0);
            b.Background = Color("Control");
            b.ToolTip = hint;
            ToolTipService.SetShowOnDisabled(b,true);
            b.IsEnabled = false;
            AutomationProperties.SetName(b,text);
            AutomationProperties.SetAutomationId(b,id);
            Panel("Editor").RegisterName(id,b);
            return b;
        }

        StackPanel EditButtons()
        {
            var tools = new StackPanel { Orientation = Orientation.Horizontal };
            cutOut = EditButton("CutOut","✂  Cut out",
                "Drag the edges to select part of the clip. Remove it across all tracks and join the sides (Delete).",
                () => TrimTimeline(false));
            cutOut.Foreground = Color("Rose");
            keepOnly = EditButton("KeepOnly","Keep only","Keep just the selection across all tracks.",() => TrimTimeline(true));
            addAudio = EditButton("AddAudio","+  Add audio","Choose a file or recent recording to insert, replace or layer.",ChooseAudio);
            addAudio.Foreground = Color("Accent");
            addAudio.Background = Color("SoftAccent");
            undoEdit = EditButton("UndoEdit","Undo","Undo the last cut or addition (Ctrl+Z).",() => MoveInHistory(undo,redo));
            redoEdit = EditButton("RedoEdit","Redo","Redo the last edit (Ctrl+Y).",() => MoveInHistory(redo,undo));
            undoEdit.Margin = new Thickness(6,0,5,0);
            foreach (var button in new[] { cutOut,keepOnly,addAudio,undoEdit,redoEdit }) tools.Children.Add(button);
            return tools;
        }

        void UpdateEditButtons()
        {
            if (destination != null)
            {
                bool ready = selected != null && addRead == null && lanes.Any(l => l.Included);
                export.IsEnabled = replaceAudio.IsEnabled = layerAudio.IsEnabled = ready;
                return;
            }
            bool enabled = selected != null && !exporting;
            cutOut.IsEnabled = keepOnly.IsEnabled = enabled && selectionFrames > 0 && selectionFrames < frames;
            addAudio.IsEnabled = enabled;
            undoEdit.IsEnabled = enabled && undo.Count > 0;
            redoEdit.IsEnabled = enabled && redo.Count > 0;
        }

        bool HandleEditKey(KeyEventArgs e)
        {
            if (editing == null || deleteRequest != null || Find<Grid>("Options").Visibility == Visibility.Visible)
                return false;
            if (destination != null)
            {
                if (e.Key != Key.Escape) return false;
                if (!e.IsRepeat) CancelAdd();
                return true;
            }
            if (selected == null || !CanOpenClip()) return false;
            var mods = Keyboard.Modifiers;
            Button button = e.Key == Key.Delete && mods == ModifierKeys.None ? cutOut :
                e.Key == Key.Z && mods == ModifierKeys.Control ? undoEdit :
                (e.Key == Key.Y && mods == ModifierKeys.Control) ||
                (e.Key == Key.Z && mods == (ModifierKeys.Control | ModifierKeys.Shift)) ? redoEdit : null;
            if (button == null) return false;
            if (button.IsEnabled && !e.IsRepeat) button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            return true;
        }
    }
}
