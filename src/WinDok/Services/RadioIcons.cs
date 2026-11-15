using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinDok.Fsapi;

namespace WinDok.Services;

/// <summary>
/// The radios' own pictures (iconList of their UPnP description), cached next to settings.json in
/// icons\&lt;host&gt;.img so a radio that is off still shows its picture.
/// </summary>
public static class RadioIcons
{
    private static string Folder => Path.Combine(Path.GetDirectoryName(AppSettings.FilePath)!, "icons");

    private static string FileFor(string host) =>
        Path.Combine(Folder, string.Concat(host.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' ? c : '_')) + ".img");

    /// <summary>The cached picture, or null.</summary>
    public static ImageSource? LoadCached(string host)
    {
        try
        {
            var file = FileFor(host);
            return File.Exists(file) ? Decode(File.ReadAllBytes(file)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Downloads the current picture from the radio and caches it; null when the radio has none or is off.</summary>
    public static async Task<ImageSource?> RefreshAsync(string host)
    {
        var bytes = await RadioDiscovery.DownloadIconAsync(host);
        if (bytes is null || bytes.Length == 0) return null;
        ImageSource image;
        try
        {
            image = Decode(bytes);
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException or IOException)
        {
            return null; // not a picture WPF can read
        }
        try
        {
            Directory.CreateDirectory(Folder);
            await File.WriteAllBytesAsync(FileFor(host), bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the picture still shows, it is just not cached
        }
        return image;
    }

    /// <summary>Removes the cached picture of a radio that was removed from the list.</summary>
    public static void Forget(string host)
    {
        try { File.Delete(FileFor(host)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static ImageSource Decode(byte[] bytes)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = 160;
        image.StreamSource = new MemoryStream(bytes);
        image.EndInit();
        image.Freeze();
        return image;
    }
}
