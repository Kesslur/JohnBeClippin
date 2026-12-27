using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace JohnBeClippin
{
    internal sealed partial class Shell
    {
        const string UpdateHint = "Review changes before installing.";
        CancellationTokenSource updateRequest;
        CancellationTokenSource startupRequest;
        GitHubUpdate offeredUpdate;
        bool installing, startupChecked;
        internal Func<int,CancellationToken,Task> StartupDelay = Task.Delay;
        internal Func<Version,CancellationToken,GitHubUpdate> CheckRelease;
        internal Func<GitHubUpdate,CancellationToken,byte[]> DownloadUpdate;

        void SetupUpdates(bool updated)
        {
            if (!offline)
            {
                CheckRelease = GitHubUpdate.Latest;
                DownloadUpdate = (release, token) => release.Download(token);
                if (!updated) Window.SourceInitialized += delegate
                {
                    Window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,
                        new Action(async () => await CheckAtStartup()));
                };
            }
            Label("UpdateVersion").Text = "JohnBeClippin v" + UpdateInstaller.Current.ToString(3);
            On("CheckUpdates",() => CheckForUpdates(null));
            On("FullReleaseNotes",OpenReleasePage);
            On("UpdateLater",DismissOffer);
            On("InstallUpdate",AcceptOffer);
            On("AutoUpdates",delegate
            {
                settings.CheckAtStartup = !settings.CheckAtStartup;
                if (!settings.CheckAtStartup) DismissOffer();
                SyncUpdateSwitch();
                Changed();
            });
            SyncUpdateSwitch();
            UpdateStatus(UpdateHint);
        }

        void SyncUpdateSwitch()
        {
            bool on = settings.CheckAtStartup;
            Label("AutoUpdateState").Text = on ? "On" : "Off";
            Box("AutoUpdateSwitch").Background = on ? Color("Accent") : Color("Muted");
            Find<FrameworkElement>("AutoUpdateKnob").HorizontalAlignment =
                on ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        }

        // Both normal and tray-only starts create the HWND. Only query metadata
        // once, off the dispatcher, after the recorder and hotkey are ready.
        internal async Task CheckAtStartup()
        {
            if (startupChecked || !settings.CheckAtStartup || CheckRelease == null ||
                updateRequest != null || closing || quitAfterWrite) return;
            startupChecked = true;
            using (var stop = startupRequest = new CancellationTokenSource())
            {
                try
                {
                    await StartupDelay(30000,stop.Token);
                    if (stop.IsCancellationRequested || closing || quitAfterWrite ||
                        !settings.CheckAtStartup || updateRequest != null) return;
                    // The network timeout starts only after the startup delay.
                    stop.CancelAfter(20000);
                    var release = await Task.Run(() => CheckRelease(UpdateInstaller.Current,stop.Token),stop.Token);
                    if (release == null || stop.IsCancellationRequested || closing || quitAfterWrite ||
                        !settings.CheckAtStartup || updateRequest != null) return;
                    ShowOffer(release);
                }
                catch (Exception e)
                {
                    // Offline sign-in and an unreachable feed should be silent.
                    // The manual check in Settings still reports errors.
                    CloseResponse(e);
                }
                finally { startupRequest = null; }
            }
        }

        static void CloseResponse(Exception error)
        {
            var network = error as WebException;
            if (network != null && network.Response != null) network.Response.Close();
        }

        void ShowOffer(GitHubUpdate release)
        {
            offeredUpdate = release;
            Label("UpdateTitle").Text = "What’s new in v" + release.Version;
            Label("UpdateNotes").Text = release.Notes;
            Box("UpdatePrompt").Visibility = Visibility.Visible;
            Find<ScrollViewer>("UpdateNotesScroll").ScrollToTop();
            UpdateStatus("Review v" + release.Version + " above.","Mint");
            if (!Window.IsVisible && tray != null)
                tray.ShowBalloonTip(8000,"JohnBeClippin v" + release.Version + " is available",
                    "Open JohnBeClippin to see what’s new.",System.Windows.Forms.ToolTipIcon.Info);
        }

        void OpenReleasePage()
        {
            if (offeredUpdate == null || offline) return;
            // Only open the known repository and validated version, never a link from the notes.
            try { Process.Start(new ProcessStartInfo(offeredUpdate.ReleasePage) { UseShellExecute = true }); }
            catch (Exception) { Toast("Couldn’t open the release page in your browser."); }
        }

        void DismissOffer()
        {
            if (startupRequest != null) startupRequest.Cancel();
            if (offeredUpdate == null) return;
            offeredUpdate = null;
            Box("UpdatePrompt").Visibility = Visibility.Collapsed;
            Label("UpdateNotes").Text = "";
            UpdateStatus(UpdateHint);
        }

        void AcceptOffer()
        {
            var release = offeredUpdate;
            if (release == null || updateRequest != null || closing || quitAfterWrite) return;
            Options(true);
            LicenseView(false);
            Btn("CheckUpdates").BringIntoView();
            CheckForUpdates(release);
        }

        void UpdateStatus(string message, string color = "Muted")
        {
            Label("UpdateStatus").Text = message;
            Label("UpdateStatus").Foreground = Color(color);
        }

        void CancelUpdate()
        {
            if (updateRequest != null && !installing) updateRequest.Cancel();
        }

        async void CheckForUpdates(GitHubUpdate offered)
        {
            if (updateRequest != null) { CancelUpdate(); return; }
            if (closing || quitAfterWrite || CheckRelease == null) return;

            startupChecked = true;
            DismissOffer();
            var button = Btn("CheckUpdates");
            var stop = updateRequest = new CancellationTokenSource();
            button.Content = "Cancel";
            UpdateStatus(offered == null ? "Checking GitHub…" : "Downloading v" + offered.Version + "…");
            try
            {
                using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
                {
                    deadline.CancelAfter(45000);
                    if (offered == null)
                    {
                        var available = await Task.Run(() => CheckRelease(UpdateInstaller.Current,deadline.Token));
                        deadline.Token.ThrowIfCancellationRequested();
                        if (available == null) UpdateStatus("You’re up to date.","Mint");
                        else ShowOffer(available);
                        return;
                    }

                    if (DownloadUpdate == null) return;
                    var bytes = await Task.Run(() => DownloadUpdate(offered,deadline.Token));
                    deadline.Token.ThrowIfCancellationRequested();
                    if (offline) return;
                    if (editing != null && MessageBox.Show(Window,
                        "Install v" + offered.Version + " and restart? Your current edit and unsaved replay will be cleared.",
                        "JohnBeClippin update",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)
                        != MessageBoxResult.Yes)
                    {
                        UpdateStatus("Update canceled. Your edit is unchanged.");
                        return;
                    }
                    stop.Token.ThrowIfCancellationRequested();
                    if (work != 0 || pickingTone || deleting || quitAfterWrite || closing)
                    {
                        UpdateStatus("Finish the current file operation and try again.","Amber");
                        return;
                    }

                    installing = true;
                    button.Content = "Installing…";
                    Window.IsEnabled = false;
                    UpdateStatus("Restarting with v" + offered.Version + "…");
                    await Task.Run(() => UpdateInstaller.Install(offered,bytes));
                    installing = false;
                    Window.Close();
                }
            }
            catch (Exception e)
            {
                CloseResponse(e);
                if (closing) return;
                if (stop.IsCancellationRequested) UpdateStatus("Update canceled.");
                else if (e is InvalidDataException || e is BadImageFormatException)
                    UpdateStatus("Couldn’t verify the update. Please try again later.","Amber");
                else if (e is WebException || e is OperationCanceledException)
                    UpdateStatus("Couldn’t reach GitHub. Try again later.","Amber");
                else if (e is UnauthorizedAccessException)
                    UpdateStatus("Move the app to a writable folder and try again.","Amber");
                else UpdateStatus("Update failed. Check folder access and retry.","Amber");
            }
            finally
            {
                installing = false;
                updateRequest = null;
                stop.Dispose();
                if (!closing)
                {
                    button.Content = "Check for updates";
                    Window.IsEnabled = true;
                }
            }
        }
    }
}
