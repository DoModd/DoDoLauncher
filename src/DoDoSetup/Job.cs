using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace DoDoSetup;

public readonly struct JobState(double fraction, long received, long total, bool unpacking)
{
    public double Fraction { get; } = fraction;
    public long Received { get; } = received;
    public long Total { get; } = total;
    public bool Unpacking { get; } = unpacking;
}

/// <summary>One install or update, from either the embedded package or the release server.</summary>
static class Job
{
    static string ReleaseUrl => Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "ReleaseUrl")?.Value ?? "";

    public static bool Online => ReleaseUrl.Length > 0;

    static string Version => Assembly.GetExecutingAssembly().GetName().Version!.ToString(3);

    public static async Task Run(string folder, bool desktop, bool menu, IProgress<JobState>? progress, CancellationToken cancel)
    {
        if (Path.GetPathRoot(folder) == folder) throw new InvalidOperationException(Loc.T("Chọn một thư mục, không chọn cả ổ đĩa."));
        if (Installer.IsLauncherRunning()) throw new InvalidOperationException(Loc.T("DoDo launcher đang mở. Đóng nó rồi thử lại."));

        var version = Version;
        string? package = null;
        if (Online)
        {
            var url = new Uri(ReleaseUrl);
            var release = await Installer.FetchRelease(url, cancel);
            // "version" is a fixed legacy number for old launchers; "semver" is the real one.
            version = release.SemVer.Length > 0 ? release.SemVer : release.Version;
            // Named after its hash, so a half download is resumed only for the same release.
            package = Path.Combine(Path.GetTempPath(), "dodo-setup-" + release.Sha256 + ".zip");
            var size = release.Size;
            await Installer.Download(new Uri(url, release.File), package, size,
                new Progress<long>(n => progress?.Report(new JobState((double)n / size, n, size, false))), cancel);
            if (await Task.Run(() => Installer.Sha256(package)) != release.Sha256.ToLowerInvariant())
            {
                File.Delete(package);
                throw new InvalidDataException(Loc.T("File tải về sai SHA-256, bấm Thử lại."));
            }
        }

        cancel.ThrowIfCancellationRequested();
        progress?.Report(new JobState(0, 0, 0, true));
        var unpack = new Progress<double>(f => progress?.Report(new JobState(f, 0, 0, true)));
        await Task.Run(() =>
        {
            using var zip = package is null
                ? Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip")
                    ?? throw new InvalidOperationException(Loc.T("Trình cài này không kèm gói cài."))
                : File.OpenRead(package);
            Installer.Extract(zip, folder, unpack);
        });
        if (desktop || menu || string.Equals(Windows.InstalledFolder(), folder, StringComparison.OrdinalIgnoreCase)) Windows.Register(folder, version, desktop, menu);
        if (package is not null) File.Delete(package);
    }
}
