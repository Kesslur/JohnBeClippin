using System;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace JohnBeClippin
{
    internal sealed partial class Shell
    {
        const string UpdateHint = "Installs from GitHub and restarts. Save your replay first.";
        CancellationTokenSource updateRequest;
        CancellationTokenSource startupRequest;
        GitHubUpdate offeredUpdate;
        bool installing, startupChecked;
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
            using (var stop = startupRequest = new CancellationTokenSource(20000))
            {
                try
                {
                    var release = await Task.Run(() => CheckRelease(UpdateInstaller.Current,stop.Token));
                    if (release == null || stop.IsCancellationRequested || closing || quitAfterWrite ||
                        !settings.CheckAtStartup || updateRequest != null) return;
                    offeredUpdate = release;
                    string title = "JohnBeClippin v" + release.Version + " is available";
                    Label("UpdateTitle").Text = title;
                    Box("UpdatePrompt").Visibility = Visibility.Visible;
                    if (!Window.IsVisible && tray != null)
                        tray.ShowBalloonTip(8000,title,"Open JohnBeClippin to review the update.",
                            System.Windows.Forms.ToolTipIcon.Info);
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

        void DismissOffer()
        {
            if (startupRequest != null) startupRequest.Cancel();
            offeredUpdate = null;
            Box("UpdatePrompt").Visibility = Visibility.Collapsed;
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
            UpdateStatus("Checking GitHub…");
            try
            {
                using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
                {
                    deadline.CancelAfter(45000);
                    var release = offered ?? await Task.Run(() => CheckRelease(UpdateInstaller.Current,deadline.Token));
                    deadline.Token.ThrowIfCancellationRequested();
                    if (release == null)
                    {
                        UpdateStatus("You’re up to date.","Mint");
                        return;
                    }
                    UpdateStatus("Downloading v" + release.Version + "…");
                    if (DownloadUpdate == null) return;
                    var bytes = await Task.Run(() => DownloadUpdate(release,deadline.Token));
                    deadline.Token.ThrowIfCancellationRequested();
                    if (offline) return;
                    if (editing != null && MessageBox.Show(Window,
                        "Install v" + release.Version + " and restart? Your current edit and unsaved replay will be cleared.",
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
                    UpdateStatus("Restarting with v" + release.Version + "…");
                    await Task.Run(() => UpdateInstaller.Install(release,bytes));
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
