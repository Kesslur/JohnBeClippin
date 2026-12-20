using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;

namespace JohnBeClippin
{
    internal static class FirstRun
    {
        internal static bool Choose(Settings settings)
        {
            return CreateWindow(settings).ShowDialog() == true;
        }

        // Reuse the window chrome and styles without starting the recorder,
        // registering a hotkey or creating the tray icon.
        internal static Window CreateWindow(Settings settings)
        {
            Window window;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                window = (Window)XamlReader.Load(stream);
            Brand.Apply(window);
            window.Title = "JohnBeClippin · Choose your clips folder";
            window.ResizeMode = ResizeMode.NoResize;
            window.Width = Math.Min(536, SystemParameters.WorkArea.Width);
            window.MaxHeight = SystemParameters.WorkArea.Height;
            window.SizeToContent = SizeToContent.Height;
            var header = (Grid)window.FindName("Header");
            ((Button)window.FindName("Folder")).Visibility = Visibility.Collapsed;
            var exit = (Button)window.FindName("Exit");
            foreach (UIElement item in ((Panel)exit.Parent).Children)
                if (item != exit) item.Visibility = Visibility.Collapsed;
            exit.IsCancel = true;
            header.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed) window.DragMove();
            };
            var body = (StackPanel)XamlReader.Parse(@"
<StackPanel xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Margin='24,6,24,24'>
  <TextBlock Text='Choose your clips folder' FontWeight='SemiBold' FontSize='23'/>
  <TextBlock Text='Each clip gets its own folder with WAV tracks and soundboard MP3s. You can change this location in Settings.'
             Margin='0,7,0,18' TextWrapping='Wrap' LineHeight='21' Foreground='#C0C1CE'/>
  <Border Style='{DynamicResource Panel}' Padding='16,14'>
    <DockPanel>
      <Button Name='Browse' DockPanel.Dock='Right' Content='Browse…' VerticalAlignment='Center' Margin='16,0,0,0'/>
      <Path DockPanel.Dock='Left' Style='{DynamicResource FolderMark}' Stroke='{DynamicResource Accent}' Margin='0,0,12,0'/>
      <TextBlock Name='Destination' VerticalAlignment='Center' TextWrapping='Wrap' LineHeight='20'/>
    </DockPanel>
  </Border>
  <TextBlock Name='Problem' Margin='0,12,0,0' TextWrapping='Wrap' Foreground='#FFD198' Visibility='Collapsed'/>
  <StackPanel Orientation='Horizontal' HorizontalAlignment='Right' Margin='0,22,0,0'>
    <Button Content='Cancel' IsCancel='True' MinWidth='90' Height='40' Margin='0,0,10,0'/>
    <Button Name='Accept' Content='Use this folder' Style='{DynamicResource Primary}' MinWidth='148' Height='40' IsDefault='True'/>
  </StackPanel>
</StackPanel>");
            ((ScrollViewer)window.FindName("Scroll")).Content = body;
            var path = (TextBlock)body.FindName("Destination");
            var error = (TextBlock)body.FindName("Problem");
            path.Text = settings.Folder;
            ((Button)body.FindName("Browse")).Click += delegate
            {
                try
                {
                    string selection = PickFolder(window, path.Text);
                    if (selection == null) return;
                    path.Text = selection;
                    error.Visibility = Visibility.Collapsed;
                }
                catch (Exception e)
                {
                    error.Text = "Could not open the folder picker. " + e.Message;
                    error.Visibility = Visibility.Visible;
                }
            };
            ((Button)body.FindName("Accept")).Click += delegate
            {
                try { SaveFolder(settings, path.Text); }
                catch (Exception e)
                {
                    error.Text = e.Message;
                    error.Visibility = Visibility.Visible;
                    return;
                }
                window.DialogResult = true;
            };
            return window;
        }

        internal static void SaveFolder(Settings settings, string folder)
        {
            try
            {
                if (!Path.IsPathRooted(folder)) throw new IOException("Choose a full folder path.");
                folder = Path.GetFullPath(folder);
                Directory.CreateDirectory(folder);
                string probe = Path.Combine(folder, ".johnbeclippin-" + Guid.NewGuid().ToString("N") + ".tmp");
                using (var file = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                                                 1, FileOptions.DeleteOnClose))
                    file.WriteByte(0);
            }
            catch (Exception e)
            {
                throw new IOException("Choose a folder you can write to. " + e.Message, e);
            }

            string previous = settings.Folder;
            settings.Folder = folder;
            try { settings.Save(); }
            catch (Exception e)
            {
                settings.Folder = previous;
                throw new IOException("Could not save your settings. " + e.Message, e);
            }
            settings.NeedsFolder = false;
        }

        // .NET Framework's FolderBrowserDialog lacks the Windows address bar.
        // Use the system folder picker so people can paste a path or create a folder.
        internal static string PickFolder(Window owner, string current)
        {
            const uint folders = 0x20, fileSystem = 0x40, pathExists = 0x800, noRecent = 0x02000000;
            const uint fileSystemPath = 0x80058000;
            var dialog = (IFileDialog)new FileOpenDialog();
            IShellItem initial = null, result = null;
            try
            {
                uint options;
                dialog.GetOptions(out options);
                dialog.SetOptions(options | folders | fileSystem | pathExists | noRecent);
                dialog.SetTitle("Choose your clips folder");
                string start = Directory.Exists(current) ? current : Path.GetDirectoryName(current);
                Guid iid = typeof(IShellItem).GUID;
                if (Directory.Exists(start) &&
                    SHCreateItemFromParsingName(start, IntPtr.Zero, ref iid, out initial) == 0)
                    dialog.SetFolder(initial);
                int status = dialog.Show(new WindowInteropHelper(owner).Handle);
                if (status == unchecked((int)0x800704C7)) return null; // Cancel
                Marshal.ThrowExceptionForHR(status);
                dialog.GetResult(out result);
                string selected;
                result.GetDisplayName(fileSystemPath, out selected);
                return selected;
            }
            finally
            {
                if (result != null) Marshal.ReleaseComObject(result);
                if (initial != null) Marshal.ReleaseComObject(initial);
                Marshal.ReleaseComObject(dialog);
            }
        }

        [ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
        class FileOpenDialog { }

        [ComImport, Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr parent);
            void SetFileTypes();
            void SetFileTypeIndex();
            void GetFileTypeIndex();
            void Advise();
            void Unadvise();
            void SetOptions(uint options);
            void GetOptions(out uint options);
            void SetDefaultFolder();
            void SetFolder(IShellItem item);
            void GetFolder();
            void GetCurrentSelection();
            void SetFileName();
            void GetFileName();
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel();
            void SetFileNameLabel();
            void GetResult(out IShellItem item);
        }

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler();
            void GetParent();
            void GetDisplayName(uint format, [MarshalAs(UnmanagedType.LPWStr)] out string name);
        }

        [DllImport("shell32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid, out IShellItem item);
    }
}
