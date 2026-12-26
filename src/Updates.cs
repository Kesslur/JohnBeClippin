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
        bool installing;
        internal Func<Version,CancellationToken,GitHubUpdate> CheckRelease;

        void SetupUpdates()
        {
            if (!offline) CheckRelease = GitHubUpdate.Latest;
            Label("UpdateVersion").Text = "JohnBeClippin v" + UpdateInstaller.Current.ToString(3);
            On("CheckUpdates",CheckForUpdates);
            UpdateStatus(UpdateHint);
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

        async void CheckForUpdates()
        {
            if (updateRequest != null) { CancelUpdate(); return; }
            if (closing || quitAfterWrite || CheckRelease == null) return;

            var button = Btn("CheckUpdates");
            var stop = updateRequest = new CancellationTokenSource();
            button.Content = "Cancel";
            UpdateStatus("Checking GitHub…");
            try
            {
                using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
                {
                    deadline.CancelAfter(45000);
                    var release = await Task.Run(() => CheckRelease(UpdateInstaller.Current,deadline.Token));
                    deadline.Token.ThrowIfCancellationRequested();
                    if (release == null)
                    {
                        UpdateStatus("You’re up to date.","Mint");
                        return;
                    }
                    UpdateStatus("Downloading v" + release.Version + "…");
                    var bytes = await Task.Run(() => release.Download(deadline.Token));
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
                var network = e as WebException;
                if (network != null && network.Response != null) network.Response.Close();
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
