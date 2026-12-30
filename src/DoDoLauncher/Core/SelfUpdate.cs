using System.Diagnostics;
using System.Reflection;
using System.Text.Json;

namespace DoDoLauncher.Core;

public sealed record LauncherRelease(Version Version, Uri Setup, string SetupSha256);

/// <summary>
/// Asks the release page for a newer launcher. The installer published there does the replacing,
/// since a running exe cannot overwrite itself.
/// </summary>
public static class SelfUpdate
{
    /// <summary>Set by publish.ps1; empty in builds that have nowhere to update from.</summary>
    public static string ReleaseUrl => typeof(SelfUpdate).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "ReleaseUrl")?.Value ?? "";

    /// <summary>Always four parts, so that 1.0.0 and 1.0.0.0 compare as the same release.</summary>
    static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));

    public static Version Current => Normalize(typeof(SelfUpdate).Assembly.GetName().Version!);

    /// <summary>1.0.0 as people write it; builds from before SemVer keep their fourth part.</summary>
    public static string Format(Version v) => v.Revision > 0 ? v.ToString() : $"{v.Major}.{v.Minor}.{Math.Max(v.Build, 0)}";

    public static bool IsNewer(Version latest, Version current) => Normalize(latest) > Normalize(current);

    public static Version ParseSemVer(string text)
    {
        var match = System.Text.RegularExpressions.Regex.Match(text, @"^(\d+)\.(\d+)\.(\d+)$");
        if (!match.Success) throw new InvalidDataException(Loc.T("Phiên bản lạ: ") + text);
        return new Version(int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value), int.Parse(match.Groups[3].Value), 0);
    }

    /// <summary>
    /// "semver" is the release's own version. "version" is only there for launchers from before 1.0.0, which
    /// compared it as a date-stamped number; it is a fixed value above every such date and is never read here.
    /// A file without "semver" therefore never counts as newer, whatever its "version" says.
    /// </summary>
    static Version ReadVersion(JsonElement root) =>
        root.TryGetProperty("semver", out var text) && text.GetString() is { } semver ? ParseSemVer(semver) : new Version(0, 0, 0, 0);

    public static LauncherRelease Parse(string json, Uri source)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var setup = new Uri(source, root.GetProperty("setup").GetString()!);
        if (setup.Scheme != "https" || setup.Host != source.Host) throw new InvalidDataException(Loc.T("Link trình cài lạ: ") + setup);
        return new LauncherRelease(ReadVersion(root), setup, root.GetProperty("setupSha256").GetString()!);
    }

    /// <summary>Null when this is already the newest, or the build has no release page.</summary>
    public static async Task<LauncherRelease?> Check()
    {
        if (ReleaseUrl.Length == 0) return null;
        var source = new Uri(ReleaseUrl);
        var release = Parse(await GameBanana.GetString(ReleaseUrl), source);
        return IsNewer(release.Version, Current) ? release : null;
    }

    /// <summary>Starts the new installer, which waits for this process to exit and then replaces its files.</summary>
    public static async Task StartUpdate(LauncherRelease release, string folder)
    {
        var sha = release.SetupSha256.ToLowerInvariant();
        if (sha.Length != 64 || !sha.All(char.IsAsciiHexDigit)) throw new InvalidDataException(Loc.T("Trình cài tải về sai SHA-256."));
        var name = $"DoDoLauncher-Setup-{Format(release.Version)}.exe";
        // Named after the hash, so a later try resumes it only for the same release.
        var part = Path.Combine(Path.GetTempPath(), $"DoDoLauncher-Setup-{sha}.part");
        await GameBanana.Fetch(release.Setup, part, label: name);
        var setup = Path.Combine(VietHoa.FreshFolder("dodo-self-update-"), name);
        File.Move(part, setup);
        // Held until the installer is running, so it cannot be swapped after the check.
        using var held = new FileStream(setup, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (Files.Sha256(setup) != sha)
        {
            held.Dispose();
            File.Delete(setup);
            throw new InvalidDataException(Loc.T("Trình cài tải về sai SHA-256."));
        }
        var start = new ProcessStartInfo(setup) { UseShellExecute = false };
        start.ArgumentList.Add("/update");
        start.ArgumentList.Add("/dir=" + folder.TrimEnd('\\'));
        start.ArgumentList.Add("/wait=" + Environment.ProcessId);
        Process.Start(start)!.Dispose();
    }
}
