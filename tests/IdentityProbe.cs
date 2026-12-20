// Verify the executable itself, including the Win32 resources loaded by
// Explorer and Startup apps. Never create or change a startup entry here.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;

internal static class IdentityProbe
{
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern uint PrivateExtractIconsW(string file, int index, int width, int height,
        out IntPtr handle, out uint resource, uint count, uint flags);

    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);

    static Bitmap Extract(string file, int size)
    {
        IntPtr handle;
        uint resource;
        if (PrivateExtractIconsW(file,0,size,size,out handle,out resource,1,0) != 1 || handle == IntPtr.Zero)
            throw new InvalidDataException("Missing Windows icon in " + file);
        try
        {
            using (var icon = Icon.FromHandle(handle)) return icon.ToBitmap();
        }
        finally { DestroyIcon(handle); }
    }

    static int Main(string[] args)
    {
        try
        {
            string file = Path.GetFullPath(args[0]);
            var info = FileVersionInfo.GetVersionInfo(file);
            if (info.CompanyName != "Kesslur" || info.ProductName != "JohnBeClippin" ||
                info.FileDescription != "JohnBeClippin")
                throw new InvalidDataException("Unexpected Windows publisher or name.");
            foreach (int size in new[] { 16,20,24,32,40,48,64,128,256 })
            using (var actual = Extract(file,size))
            using (var artwork = Extract(Path.GetFullPath(@"assets\JohnBeClippin.ico"),size))
            {
                if (actual.Width != size || actual.Height != size) throw new Exception("Wrong icon size");
                for (int x=0; x<size; ++x)
                    for (int y=0; y<size; ++y)
                        if (actual.GetPixel(x,y) != artwork.GetPixel(x,y))
                            throw new Exception("Windows icon does not match artwork at " + size + "px");
            }
            Console.WriteLine("Windows resources passed for {0} {1}, {2}, all nine icon sizes.",
                info.ProductName, info.FileVersion, info.CompanyName);
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
