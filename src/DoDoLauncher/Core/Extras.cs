using System.IO.Compression;

namespace DoDoLauncher.Core;

public sealed record Plugin(string Name, string Path, bool Enabled);

/// <summary>.asi modules loaded by Everlight, kept in the launcher and deployed at launch.</summary>
public sealed class AsiModules(AppPaths app)
{
    public List<Plugin> List() => Directory.Exists(app.Modules)
        ? Directory.EnumerateFiles(app.Modules)
            .Where(f => f.EndsWith(".asi", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".asi.disabled", StringComparison.OrdinalIgnoreCase))
            .Select(f => new Plugin(Path.GetFileName(f).Replace(".disabled", ""), f, f.EndsWith(".asi", StringComparison.OrdinalIgnoreCase)))
            .OrderBy(p => p.Name).ToList()
        : [];

    public void Add(string file)
    {
        if (!file.EndsWith(".asi", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(Loc.T("Chỉ nhận file .asi"));
        Directory.CreateDirectory(app.Modules);
        File.Copy(file, Path.Combine(app.Modules, Path.GetFileName(file)), false);
    }

    public void SetEnabled(Plugin plugin, bool enabled)
    {
        if (plugin.Enabled == enabled) return;
        File.Move(plugin.Path, enabled ? plugin.Path[..^".disabled".Length] : plugin.Path + ".disabled");
    }
}

/// <summary>UE4SS Lua mods already present in the game folder (FreeCam, CameraUnlock and so on).</summary>
public sealed class LuaMods(GamePaths game)
{
    public string Root => Path.Combine(game.Win64, "ue4ss", "Mods");
    public bool Available => Directory.Exists(Root);
    string ModsTxt => Path.Combine(Root, "mods.txt");

    Dictionary<string, bool> ReadFlags() => File.Exists(ModsTxt)
        ? File.ReadAllLines(ModsTxt)
            .Where(l => !l.TrimStart().StartsWith(';') && l.Contains(':'))
            .Select(l => l.Split(':', 2))
            .GroupBy(p => p[0].Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Last()[1].Trim() == "1", StringComparer.OrdinalIgnoreCase)
        : new(StringComparer.OrdinalIgnoreCase);

    public List<Plugin> List()
    {
        if (!Available) return [];
        var flags = ReadFlags();
        // UE4SS starts a mod that has enabled.txt regardless of mods.txt.
        return Directory.EnumerateDirectories(Root)
            .Where(d => Directory.Exists(Path.Combine(d, "Scripts")) || Directory.Exists(Path.Combine(d, "dlls")))
            .Select(d => new Plugin(Path.GetFileName(d), d,
                File.Exists(Path.Combine(d, "enabled.txt")) || flags.GetValueOrDefault(Path.GetFileName(d))))
            .ToList();
    }

    public void SetEnabled(Plugin plugin, bool enabled)
    {
        var lines = File.Exists(ModsTxt) ? File.ReadAllLines(ModsTxt).ToList() : [];
        var entry = $"{plugin.Name} : {(enabled ? 1 : 0)}";
        var at = lines.FindIndex(l => l.Split(':', 2)[0].Trim().Equals(plugin.Name, StringComparison.OrdinalIgnoreCase));
        if (at >= 0) lines[at] = entry; else lines.Add(entry);
        File.WriteAllLines(ModsTxt, lines);

        var marker = Path.Combine(plugin.Path, "enabled.txt");
        if (!enabled && File.Exists(marker)) File.Move(marker, marker + ".off", true);
        else if (enabled && File.Exists(marker + ".off")) File.Move(marker + ".off", marker, true);
    }

    public string Install(string zip)
    {
        if (!Available) throw new DirectoryNotFoundException(Loc.T("Game chưa có UE4SS (thư mục ue4ss\\Mods)."));
        var staging = Path.Combine(Path.GetTempPath(), "dodo-lua-" + Guid.NewGuid().ToString("N"));
        try
        {
            ZipFile.ExtractToDirectory(zip, staging);
            var main = Directory.EnumerateFiles(staging, "main.lua", SearchOption.AllDirectories).FirstOrDefault()
                ?? throw new InvalidDataException(Loc.T("Zip không có Scripts\\main.lua."));
            var scripts = Path.GetDirectoryName(main)!;
            var modDir = Path.GetFileName(scripts).Equals("Scripts", StringComparison.OrdinalIgnoreCase)
                ? Path.GetDirectoryName(scripts)! : throw new InvalidDataException(Loc.T("main.lua phải nằm trong thư mục Scripts."));
            var name = Path.TrimEndingDirectorySeparator(modDir) == Path.TrimEndingDirectorySeparator(staging)
                ? Path.GetFileNameWithoutExtension(zip) : Path.GetFileName(modDir);
            var target = Path.Combine(Root, name);
            if (Directory.Exists(target)) throw new IOException(Loc.TF("Đã có mod Lua '{0}'.", name));
            Files.CopyDirectory(modDir, target);
            SetEnabled(new Plugin(name, target, false), true);
            return name;
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
        }
    }
}
