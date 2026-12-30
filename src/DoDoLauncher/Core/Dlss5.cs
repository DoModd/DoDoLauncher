using System.Text.Json;
using Microsoft.Win32;

namespace DoDoLauncher.Core;

public enum GpuClass { Unsupported, Rtx20To40, Rtx50 }

public sealed record PackFile(string Scope, string Name, string Sha256);
public sealed record Pack(GpuClass Gpu, List<PackFile> Files);
public sealed record InstalledFile(string Target, string Sha256, string? Backup, bool Preexisting);

/// <summary>
/// Keeps a copy of a working DLSS5 install (made by AzurFrame Toolbox) and re-applies or removes it.
/// </summary>
public sealed class Dlss5(GamePaths game, AppPaths app, string localAppData)
{
    const string Manifest = "pack.json";
    const string FiltersDir = "DLSS5-XeFG-ReShade";

    public static List<string> GpuNames()
    {
        using var classKey = Registry.LocalMachine.OpenSubKey(
            @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
        var names = new List<string>();
        foreach (var subKey in classKey?.GetSubKeyNames() ?? [])
        {
            if (!int.TryParse(subKey, out _)) continue;
            using var adapter = classKey!.OpenSubKey(subKey);
            if (adapter?.GetValue("DriverDesc") is string name) names.Add(name);
        }
        return names.Distinct().ToList();
    }

    public static GpuClass Classify(string gpuName)
    {
        var match = System.Text.RegularExpressions.Regex.Match(gpuName, @"RTX\s*(?:PRO\s*)?([2-5])0\d\d");
        if (!match.Success) return GpuClass.Unsupported;
        return match.Groups[1].Value == "5" ? GpuClass.Rtx50 : GpuClass.Rtx20To40;
    }

    /// <summary>RTX generation (20, 30, 40, 50) of the newest card, or 0.</summary>
    public static int Generation(string gpuName)
    {
        var match = System.Text.RegularExpressions.Regex.Match(gpuName, @"RTX\s*(?:PRO\s*)?([2-5])0\d\d");
        return match.Success ? int.Parse(match.Groups[1].Value) * 10 : 0;
    }

    public static GpuClass ThisPc() =>
        GpuNames().Select(Classify).DefaultIfEmpty(GpuClass.Unsupported).Max();

    string ScopeDir(string scope) => scope switch
    {
        "game" => game.Win64,
        "runtime" => Path.Combine(localAppData, "DLSS5-NR", "runtime", "intel", "xess-3.0.2"),
        "streamline" => Path.Combine(localAppData, "DLSS5-NR", "runtime", "streamline", "2.14.16"),
        _ => throw new InvalidDataException(Loc.TF("Scope lạ trong bản ghi cài đặt: {0}", scope)),
    };

    static string SafeName(string name) =>
        name == Path.GetFileName(name) && name is not ("" or "." or "..")
            ? name
            : throw new InvalidDataException(Loc.TF("Tên file không hợp lệ: {0}", name));

    string PackDir(GpuClass gpu) => Path.Combine(app.Dlss5, gpu.ToString());

    public Pack? Load(GpuClass gpu) => Files.ReadJson<Pack>(Path.Combine(PackDir(gpu), Manifest));

    public bool IsInstalled => File.Exists(app.Dlss5Record);

    /// <summary>Copies the install currently in the game folder into the launcher's own store.</summary>
    public int Capture(GpuClass gpu)
    {
        if (gpu == GpuClass.Unsupported) throw new InvalidOperationException(Loc.T("Máy này không có card RTX."));
        var recordPath = Path.Combine(game.Win64, "sp-dlss5-install.json");
        if (!File.Exists(recordPath))
            throw new FileNotFoundException(Loc.T("Chưa thấy bản DLSS5 nào do Toolbox cài. Cài bằng Toolbox một lần rồi lưu lại."), recordPath);

        // The Toolbox re-signs its proxy DLL after install, so the signed hash is also accepted.
        var signed = new Dictionary<string, string>();
        var signState = Path.Combine(game.Win64, ".sp-dlss5-signfix", "state.json");
        if (File.Exists(signState))
        {
            using var state = JsonDocument.Parse(File.ReadAllText(signState));
            signed[state.RootElement.GetProperty("originalHash").GetString()!] =
                state.RootElement.GetProperty("signedHash").GetString()!;
        }

        using var record = JsonDocument.Parse(File.ReadAllText(recordPath));
        var staging = PackDir(gpu) + ".new";
        if (Directory.Exists(staging)) Directory.Delete(staging, true);

        var files = new List<PackFile>();
        foreach (var entry in record.RootElement.GetProperty("files").EnumerateArray())
        {
            var scope = entry.GetProperty("scope").GetString()!;
            var name = SafeName(entry.GetProperty("name").GetString()!);
            var expected = entry.GetProperty("sha256").GetString()!;
            var source = Path.Combine(ScopeDir(scope), name);
            var actual = Files.Sha256(source);
            // ReShade rewrites its own ini while the game runs.
            var userEditable = name.EndsWith(".ini", StringComparison.OrdinalIgnoreCase);
            if (!userEditable && actual != expected && actual != signed.GetValueOrDefault(expected))
                throw new InvalidDataException(Loc.TF("{0} đã bị thay đổi so với bản Toolbox cài, không lưu.", name));

            Directory.CreateDirectory(Path.Combine(staging, scope));
            File.Copy(source, Path.Combine(staging, scope, name));
            files.Add(new PackFile(scope, name, actual));
        }

        var filters = Path.Combine(game.Win64, FiltersDir);
        if (Directory.Exists(filters)) Files.CopyDirectory(filters, Path.Combine(staging, FiltersDir));

        Files.WriteJson(Path.Combine(staging, Manifest), new Pack(gpu, files));
        if (Directory.Exists(PackDir(gpu))) Directory.Delete(PackDir(gpu), true);
        Directory.Move(staging, PackDir(gpu));
        return files.Count;
    }

    public static string PackId(GpuClass gpu) => gpu == GpuClass.Rtx50 ? "quality-rtx50" : "quality-rtx2040";

    /// <summary>Fills the launcher's store from a downloaded quality pack, so no Toolbox install is needed.</summary>
    public int ImportPack(string sppack, GpuClass gpu)
    {
        var staging = PackDir(gpu) + ".new";
        if (Directory.Exists(staging)) Directory.Delete(staging, true);
        var files = new List<PackFile>();
        SpPack.Extract(sppack, entry =>
        {
            var parts = entry.Name.Split('/');
            if (entry.Component != "dlss5" || parts.Length != 2) return null;
            ScopeDir(parts[0]);
            files.Add(new PackFile(parts[0], SafeName(parts[1]), entry.Sha256.ToLowerInvariant()));
            return Path.Combine(staging, parts[0], parts[1]);
        });
        if (!files.Any(f => f.Name == "dxgi.dll")) throw new InvalidDataException(Loc.T("Gói không có ReShade (dxgi.dll)."));
        Files.WriteJson(Path.Combine(staging, Manifest), new Pack(gpu, files));
        if (Directory.Exists(PackDir(gpu))) Directory.Delete(PackDir(gpu), true);
        Directory.Move(staging, PackDir(gpu));
        return files.Count;
    }

    public void Install(GpuClass gpu)
    {
        // Everything is checked before the working install is touched.
        var pack = Load(gpu) ?? throw new InvalidOperationException(
            Loc.TF("Chưa có gói DLSS5 cho {0}. Bấm 'Lưu bản đang cài' trước.", gpu));

        var sources = pack.Files.Select(f => (File: f, Source: Path.Combine(PackDir(gpu), f.Scope, SafeName(f.Name)))).ToList();
        foreach (var (file, source) in sources)
            if (Files.Sha256(source) != file.Sha256)
                throw new InvalidDataException(Loc.TF("Gói bị hỏng: {0}", file.Name));

        // A reinstall must not throw away the hotkeys and settings the player has in the ini files.
        var kept = new List<(string Path, byte[] Bytes)>();
        if (IsInstalled)
        {
            foreach (var (file, _) in sources)
            {
                var current = Path.Combine(ScopeDir(file.Scope), file.Name);
                if (file.Name.EndsWith(".ini", StringComparison.OrdinalIgnoreCase) && File.Exists(current))
                    kept.Add((current, File.ReadAllBytes(current)));
            }
            Uninstall();
        }

        var installed = new List<InstalledFile>();
        try
        {
            foreach (var (file, source) in sources)
            {
                var target = Path.Combine(ScopeDir(file.Scope), file.Name);
                string? backup = null;
                var preexisting = false;
                if (File.Exists(target))
                {
                    preexisting = Files.Sha256(target) == file.Sha256;
                    if (!preexisting)
                    {
                        backup = Path.Combine(app.Dlss5Backup, file.Scope, file.Name);
                        Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                        File.Copy(target, backup, true);
                    }
                }
                installed.Add(new InstalledFile(target, file.Sha256, backup, preexisting));
                Files.WriteJson(app.Dlss5Record, installed);
                if (preexisting) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(source, target, true);
            }

            var filters = Path.Combine(PackDir(gpu), FiltersDir);
            var gameFilters = Path.Combine(game.Win64, FiltersDir);
            if (Directory.Exists(filters) && !Directory.Exists(gameFilters))
                Files.CopyDirectory(filters, gameFilters);
            foreach (var (path, bytes) in kept) File.WriteAllBytes(path, bytes);
        }
        catch
        {
            Uninstall();
            foreach (var (path, bytes) in kept) File.WriteAllBytes(path, bytes);
            throw;
        }
    }

    // The record holds full paths, which go stale when the launcher folder moves.
    string Backup(string recorded) => File.Exists(recorded)
        ? recorded
        : Path.Combine(app.Dlss5Backup, Path.GetFileName(Path.GetDirectoryName(recorded))!, Path.GetFileName(recorded));

    /// <summary>Removes only what Install wrote; returns files left alone because something else changed them.</summary>
    public List<string> Uninstall()
    {
        var installed = Files.ReadJson<List<InstalledFile>>(app.Dlss5Record)
            ?? throw new InvalidOperationException(Loc.T("Launcher này chưa cài DLSS5, nên không gỡ gì cả."));
        var skipped = new List<string>();
        foreach (var file in installed)
        {
            if (file.Preexisting || !File.Exists(file.Target)) continue;
            var isIni = file.Target.EndsWith(".ini", StringComparison.OrdinalIgnoreCase);
            if (!isIni && Files.Sha256(file.Target) != file.Sha256)
            {
                // A half-finished install leaves the original in place; that needs no action.
                if (file.Backup is null || Files.Sha256(file.Target) != Files.Sha256(Backup(file.Backup))) skipped.Add(file.Target);
                continue;
            }
            if (file.Backup is null) File.Delete(file.Target);
            else File.Copy(Backup(file.Backup), file.Target, true);
        }
        File.Delete(app.Dlss5Record);
        return skipped;
    }
}
