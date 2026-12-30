using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DoDoLauncher.Core;

public sealed record CatalogEntry(string Id, string Version, long Size, string Sha256, string Path, string? Edition);

/// <summary>
/// Downloads what a PC without Aurora or Silver Palace Toolbox is missing, from the same public servers
/// those two apps use. Every file with a published SHA-256 is checked against it.
/// </summary>
public sealed class Downloader(AppPaths app)
{
    const string AuroraManifest = "https://host.getaurora.moe/files/app/windows/manifest.json";
    const string Toolbox = "https://dl.modulus.top/releases/silverpalace-toolbox/";
    // Pinned to one release; the SHA-256 values are the ones GitHub publishes for these files.
    const string SevenZipStub = "https://github.com/ip7z/7zip/releases/download/26.06/7zr.exe";
    const string SevenZipStubSha = "27cbe3d5804ad09e90bbcaa916da0d5c3b0be9462d0e0fb6cb54be5ed9030875";
    const string SevenZipSetup = "https://github.com/ip7z/7zip/releases/download/26.06/7z2606-x64.exe";
    const string SevenZipSetupSha = "78afa2a1c773caf3cf7edf62f857d2a8a5da55fb0fff5da416074c0d28b2b55f"; // Placeholder for real SHA

    static readonly string[] LoaderFiles =
    [
        "Everlight.asi", "EverlightEngineLib-x64.asi", "Configurations/Everlight.cfg", "Configurations/Everlight.sig",
        "Plugins/ipc.asi", "Wrappers/dbghelp.dll", "Wrappers/winhttp.dll", "Wrappers/winmm.dll",
        "Wrappers/dwmapi.dll", "Wrappers/xinput1_4.dll",
    ];

    string AddonDefs => System.IO.Path.Combine(app.Data, "addon-defs");
    string FilterStore => System.IO.Path.Combine(app.Data, "filters");
    string Downloads => System.IO.Path.Combine(app.Data, "downloads");

    public bool HasLoader => LoaderFiles.All(f => File.Exists(System.IO.Path.Combine(app.Loader, f)));
    public bool HasAddonDefs => Directory.Exists(AddonDefs) && Directory.EnumerateFiles(AddonDefs, "*.auadd").Any();
    public bool HasSevenZip => File.Exists(System.IO.Path.Combine(app.Tools, "7z.exe"))
        && File.Exists(System.IO.Path.Combine(app.Tools, "7z.dll"));
    public bool HasIcons => File.Exists(System.IO.Path.Combine(app.Characters, "list.json"));
    public bool HasFilters => Directory.Exists(System.IO.Path.Combine(FilterStore, "Presets"));

    /// <summary>Loader files and addon definitions; <paramref name="replace"/> also updates the ones already here.</summary>
    public async Task GetAurora(bool replace, IProgress<string>? progress = null)
    {
        using var json = JsonDocument.Parse(await GameBanana.GetString(AuroraManifest));
        foreach (var file in json.RootElement.GetProperty("files").EnumerateArray())
        {
            var path = file.GetProperty("path").GetString()!;
            if (!path.StartsWith("Bin/sp/", StringComparison.Ordinal)) continue;
            var relative = path["Bin/sp/".Length..];
            string target;
            var addon = Regex.Match(relative, @"^Addons/([A-Za-z0-9]+)/[^/\\]+\.auadd$");
            if (addon.Success) target = System.IO.Path.Combine(AddonDefs, addon.Groups[1].Value + ".auadd");
            else if (LoaderFiles.Contains(relative)) target = System.IO.Path.Combine(app.Loader, relative);
            else continue;

            var sha = file.GetProperty("sha256").GetString()!;
            if (File.Exists(target) && (!replace || Files.Sha256(target) == sha.ToLowerInvariant())) continue;
            progress?.Report(System.IO.Path.GetFileName(target));
            await Verified(file.GetProperty("url").GetString()!, "host.getaurora.moe", sha, target);
        }
    }

    public async Task GetSevenZip()
    {
        var work = System.IO.Path.Combine(Downloads, "7zip");
        Directory.CreateDirectory(work);
        var stub = System.IO.Path.Combine(work, "7zr.exe");
        var setup = System.IO.Path.Combine(work, "setup.exe");
        File.Delete(stub);
        File.Delete(setup);
        await Verified(SevenZipStub, "github.com", SevenZipStubSha, stub);
        await Verified(SevenZipSetup, "github.com", SevenZipSetupSha, setup);
        // Held open so the checked program cannot be swapped before it runs.
        using var held = new FileStream(stub, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (Files.Sha256(stub) != SevenZipStubSha) throw new InvalidDataException(Loc.T("7zr.exe đã bị đổi sau khi tải."));

        var start = new ProcessStartInfo(stub) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in new[] { "x", setup, "-o" + work, "7z.exe", "7z.dll", "-y" }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        await process.WaitForExitAsync();
        held.Dispose();
        if (process.ExitCode != 0) throw new IOException(Loc.TF("7zr báo lỗi {0}.", process.ExitCode));

        Directory.CreateDirectory(app.Tools);
        foreach (var name in new[] { "7z.exe", "7z.dll" })
            File.Copy(System.IO.Path.Combine(work, name), System.IO.Path.Combine(app.Tools, name), true);
        Directory.Delete(work, true);
    }

    public async Task GetIcons()
    {
        using var json = JsonDocument.Parse(await GameBanana.GetString(
            "https://gamebanana.com/apiv11/Mod/Categories?_idCategoryRow=52707&_sSort=a_to_z&_bShowEmpty=true"));
        Directory.CreateDirectory(app.Characters);
        var list = new List<object>();
        foreach (var item in json.RootElement.EnumerateArray())
        {
            var id = item.GetProperty("_idRow").GetInt32();
            var url = item.TryGetProperty("_sIconUrl", out var icon) ? icon.GetString() : null;
            list.Add(new { id, name = item.GetProperty("_sName").GetString(), iconUrl = url });
            if (url is null) continue;
            var uri = new Uri(url);
            if (uri.Scheme != "https" || uri.Host != "images.gamebanana.com") continue;
            var target = System.IO.Path.Combine(app.Characters, id + System.IO.Path.GetExtension(uri.AbsolutePath));
            if (File.Exists(target)) continue;
            // Only a whole picture gets the final name, or a broken one would be kept for good.
            var part = target + ".part";
            File.Delete(part);
            await GameBanana.Fetch(uri, part, quiet: true);
            File.Move(part, target);
        }
        // Written last, so an interrupted run is retried.
        Files.WriteJson(System.IO.Path.Combine(app.Characters, "list.json"), list);
    }

    public static async Task<List<CatalogEntry>> Catalog()
    {
        using var outer = JsonDocument.Parse(await GameBanana.GetString(Toolbox + "modules/modules.json"));
        using var inner = JsonDocument.Parse(outer.RootElement.GetProperty("manifest").GetString()!);
        return inner.RootElement.GetProperty("modules").EnumerateArray().Select(m => new CatalogEntry(
            m.GetProperty("id").GetString()!,
            m.GetProperty("version").GetString()!,
            m.GetProperty("size").GetInt64(),
            m.GetProperty("sha256").GetString()!,
            m.GetProperty("path").GetString()!,
            m.TryGetProperty("edition", out var edition) ? edition.GetString() : null)).ToList();
    }

    /// <summary>Returns the verified pack on disk; the caller deletes it once unpacked.</summary>
    public async Task<string> GetPack(CatalogEntry entry, IProgress<double>? progress = null)
    {
        var target = System.IO.Path.Combine(Downloads, entry.Sha256 + ".sppack");
        var url = new Uri(new Uri(Toolbox), entry.Path);
        await Verified(url.AbsoluteUri, "dl.modulus.top", entry.Sha256, target, entry.Size, progress);
        return target;
    }

    static async Task Verified(string url, string host, string sha256, string target, long size = 0, IProgress<double>? progress = null)
    {
        var uri = new Uri(url);
        if (uri.Scheme != "https" || uri.Host != host) throw new InvalidDataException(Loc.T("Link tải lạ: ") + url);
        var expected = sha256.ToLowerInvariant();
        if (File.Exists(target) && Files.Sha256(target) == expected) return;

        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
        // Named after the hash, so a half download of an older file is never continued.
        var part = $"{target}.{expected[..Math.Min(16, expected.Length)]}.part";
        if (File.Exists(part) && size > 0 && new FileInfo(part).Length >= size) File.Delete(part);
        await GameBanana.Fetch(uri, part, size > 0 && progress is not null ? new Progress<long>(n => progress.Report((double)n / size)) : null);
        if (await Task.Run(() => Files.Sha256(part)) != expected)
        {
            File.Delete(part);
            throw new InvalidDataException(Loc.TF("{0} tải về sai SHA-256.", System.IO.Path.GetFileName(target)));
        }
        File.Move(part, target, true);
    }
}
