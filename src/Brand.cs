using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;

namespace JohnBeClippin
{
    internal static class Brand
    {
        [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
        struct FileInfo
        {
            public IntPtr Icon;
            public int Index;
            public uint Attributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst=260)] public string DisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst=80)] public string TypeName;
        }

        [DllImport("shell32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern IntPtr SHGetFileInfoW(string path, uint attributes, out FileInfo info, uint size, uint flags);
        [DllImport("shell32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern void SHUpdateImageW(string path, int index, uint flags, int image);
        [DllImport("shell32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern void SHChangeNotify(uint change, uint flags, string path, IntPtr other);

        // An in-place upgrade can keep the old startup icon in the shell's
        // system image list. Refresh this executable only, off the UI thread.
        internal static void RefreshShellIcon()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    string path = Assembly.GetExecutingAssembly().Location;
                    FileInfo info;
                    const uint SystemIconIndex = 0x4000, UpdateItem = 0x2000, UnicodePath = 5;
                    if (SHGetFileInfoW(path,0,out info,(uint)Marshal.SizeOf(typeof(FileInfo)),SystemIconIndex) != IntPtr.Zero
                        && info.Index > 0)
                        SHUpdateImageW(path,0,0,info.Index);
                    SHChangeNotify(UpdateItem,UnicodePath,path,IntPtr.Zero);
                }
                catch (EntryPointNotFoundException) { } // Optional shell refresh.
                catch (DllNotFoundException) { }
            });
        }

        static Stream Open()
        {
            return Assembly.GetExecutingAssembly().GetManifestResourceStream("AppIcon.ico");
        }

        internal static void Apply(Window window)
        {
            var version = typeof(Brand).Assembly.GetName().Version;
            ((System.Windows.Controls.TextBlock)window.FindName("AppVersion")).Text = "v" + version.ToString(3);
            using (var stream = Open())
            {
                var decoder = new IconBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                var image = decoder.Frames.OrderByDescending(frame => frame.PixelWidth).First();
                window.Icon = image;
                ((System.Windows.Controls.Image)window.FindName("BrandIcon")).Source = image;
            }
        }

        internal static Icon TrayIcon()
        {
            var size = System.Windows.Forms.SystemInformation.SmallIconSize;
            using (var stream = Open())
            using (var icon = new Icon(stream,size.Width,size.Height))
                return (Icon)icon.Clone();
        }
    }
}
