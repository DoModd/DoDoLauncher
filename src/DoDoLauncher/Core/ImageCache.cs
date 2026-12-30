using System.Security.Cryptography;
using System.Text;

namespace DoDoLauncher.Core;

/// <summary>
/// Online pictures, fetched with retries and kept on disk. WPF's own URL loading gives up silently on a
/// poor connection and leaves an empty box.
/// </summary>
public static class ImageCache
{
    public static string Folder { get; set; } = Path.Combine(Path.GetTempPath(), "dodo-images");

    static readonly SemaphoreSlim Gate = new(6);
    static readonly Dictionary<string, Task<string>> Running = [];

    public static Task<string> Get(string url, IProgress<long>? progress = null)
    {
        lock (Running)
        {
            if (Running.TryGetValue(url, out var task) && !task.IsFaulted && !task.IsCanceled) return task;
            return Running[url] = Task.Run(() => Download(url, progress));
        }
    }

    static async Task<string> Download(string url, IProgress<long>? progress)
    {
        var uri = new Uri(url);
        if (uri.Scheme != "https") throw new InvalidDataException(Loc.T("Ảnh không qua HTTPS: ") + url);
        var target = Path.Combine(Folder, Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(url))) + ".img");
        if (File.Exists(target)) return target;

        await Gate.WaitAsync();
        try
        {
            Directory.CreateDirectory(Folder);
            var part = target + ".part";
            File.Delete(part);
            await GameBanana.Fetch(uri, part, progress, quiet: true);
            File.Move(part, target, true);
            return target;
        }
        finally { Gate.Release(); }
    }

    public static void Forget(string url)
    {
        lock (Running)
        {
            if (Running.Remove(url, out var task) && task.IsCompletedSuccessfully) File.Delete(task.Result);
        }
    }

    /// <summary>Drops the oldest pictures once the cache passes <paramref name="limit"/> bytes.</summary>
    public static void Trim(long limit)
    {
        if (!Directory.Exists(Folder)) return;
        long total = 0;
        foreach (var file in new DirectoryInfo(Folder).GetFiles().OrderByDescending(f => f.LastWriteTimeUtc))
            if ((total += file.Length) > limit) file.Delete();
    }
}
