using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Media.Imaging;

namespace JohnBeClippin
{
    internal static class Brand
    {
        static Stream Open()
        {
            return Assembly.GetExecutingAssembly().GetManifestResourceStream("AppIcon.ico");
        }

        internal static void Apply(Window window)
        {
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
