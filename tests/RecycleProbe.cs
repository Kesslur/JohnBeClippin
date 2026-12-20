// Optional real Windows Shell integration. Recycles one tiny generated folder.
// No existing clip or entry in the Recycle Bin is opened or emptied.
using System;
using System.IO;
using JohnBeClippin;

internal static class RecycleProbe
{
    [STAThread]
    static int Main()
    {
        string home = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
        string root = Path.Combine(home,"RecycleProbe-"+Guid.NewGuid().ToString("N"));
        string path = Path.Combine(root,"Clip 2000-01-01  00-00-00.001");
        if (Directory.Exists(root) || Path.GetDirectoryName(root) != home.TrimEnd('\\')) return 1;
        try
        {
            var tracks = Directory.CreateDirectory(Path.Combine(path,"Tracks"));
            Clips.WriteWave(Path.Combine(tracks.FullName,"PC audio.wav"),new short[] { 50,30,10,0 });
            var request = new ClipRemoval(Clip.Load(path),root);
            request.Execute(root,WindowsBin.Move);
            if (Directory.Exists(path)) throw new IOException("Windows left the test clip in place.");
            Console.WriteLine("Windows Shell confirmed recycling the generated clip.");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally
        {
            if (Directory.Exists(root) && Path.GetDirectoryName(root) == home.TrimEnd('\\') &&
                Path.GetFileName(root).StartsWith("RecycleProbe-",StringComparison.Ordinal)) Directory.Delete(root,true);
        }
    }
}
