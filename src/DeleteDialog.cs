using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace JohnBeClippin
{
    internal sealed partial class Shell
    {
        ClipRemoval deleteRequest;
        bool deleting;
        internal Action<string> Recycle = WindowsBin.Move;

        void AskDelete(Clip clip)
        {
            if (deleteRequest != null || closing || quitAfterWrite || (editing != null && editing != clip)) return;
            if (editing == clip && (pendingRead != null || analyzing))
            {
                Toast("Wait for the clip to finish loading or analyzing before deleting it.");
                return;
            }
            if (work != 0) { Toast("Wait for the current export to finish before deleting a clip."); return; }
            try { deleteRequest = new ClipRemoval(clip,settings.Folder); }
            catch (Exception e) { Reload(); Toast(e.Message); return; }
            if (editing == clip || currentPreview == clip.Folder) StopPreview();
            string name = deleteRequest.Name;
            DateTime time;
            if (DateTime.TryParseExact(name,"yyyy-MM-dd  HH-mm-ss.fff",CultureInfo.InvariantCulture,DateTimeStyles.None,out time))
                name = time.ToString("MMM d, yyyy  ·  h:mm:ss.fff tt",CultureInfo.CurrentCulture);
            Label("DeleteName").Text = name;
            Label("DeleteName").ToolTip = clip.Folder;
            Label("DeleteDetails").Text = "Move the clip folder to the Recycle Bin, including " +
                (deleteRequest.Tracks == 1 ? "1 WAV track" : deleteRequest.Tracks + " WAV tracks") +
                (deleteRequest.Mp3s == 0 ? "" : deleteRequest.Mp3s == 1 ? " and 1 MP3" :
                    " and " + deleteRequest.Mp3s + " MP3s") + ".";
            Box("Notice").Visibility = Visibility.Collapsed;
            Find<Grid>("Header").IsEnabled = false;
            Find<ScrollViewer>("Scroll").IsEnabled = false;
            Find<Grid>("DeletePanel").Visibility = Visibility.Visible;
            Btn("CancelDelete").Focus();
        }

        void DismissDelete()
        {
            if (deleting || deleteRequest == null) return;
            deleteRequest = null;
            Find<Grid>("DeletePanel").Visibility = Visibility.Collapsed;
            Find<Grid>("Header").IsEnabled = true;
            Find<ScrollViewer>("Scroll").IsEnabled = true;
        }

        async void DeleteSelected()
        {
            var request = deleteRequest;
            if (request == null || deleting || closing || quitAfterWrite) return;
            if (work != 0)
            {
                DismissDelete();
                Toast("An export is in progress. Try again after it finishes.");
                return;
            }
            var editor = editing;
            bool moved = false;
            work++;
            deleting = true;
            Btn("ConfirmDelete").Content = "Deleting…";
            Btn("CancelDelete").IsEnabled = Btn("ConfirmDelete").IsEnabled = false;
            try
            {
                string root = settings.Folder;
                var recycle = Recycle;
                // StopPreview signals cancellation. The playback worker closes
                // the WAV handles before releasing its slot on the UI thread.
                if (playback == null)
                {
                    if (!await playbackSlot.WaitAsync(3000))
                        throw new System.IO.IOException("Playback is still stopping. Try deleting the clip again.");
                    playbackSlot.Release();
                }
                // Shell file operations require an STA. Don't block the audio UI
                // or the global hotkey if the drive takes time to respond.
                var done = new TaskCompletionSource<bool>();
                var worker = new Thread(delegate()
                {
                    try { request.Execute(root,recycle); done.SetResult(true); }
                    catch (Exception e) { done.SetException(e); }
                }) { Name = "Recycle clip", IsBackground = true };
                worker.SetApartmentState(ApartmentState.STA);
                worker.Start();
                await done.Task;
                moved = true;
            }
            catch (Exception e) { Toast(e.Message); }
            finally
            {
                deleting = false;
                Btn("ConfirmDelete").Content = "Delete clip";
                Btn("CancelDelete").IsEnabled = Btn("ConfirmDelete").IsEnabled = true;
                DismissDelete();
                try
                {
                    Reload();
                    if (moved && !quitAfterWrite)
                    {
                        if (editor != null && editor == editing) AdvanceAfterDelete();
                        Toast("Clip moved to the Recycle Bin.");
                    }
                }
                finally { Finished(); }
            }
        }
    }
}
