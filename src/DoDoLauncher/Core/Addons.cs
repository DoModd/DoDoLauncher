using System.IO.Compression;

namespace DoDoLauncher.Core;

/// <summary>An addon as Aurora describes it in its .auadd file (KEY|value lines).</summary>
public sealed record AddonDef(string Id, string Name, string Author, string Version, string Description, string Link,
    string? Match, string? Exclude, string? DirectUrl, IReadOnlyList<(string Label, string Url)> Variants, string? Image)
{
    /// <summary>ReShade and OptiScaler are .asi plugins from Aurora's own server, not GameBanana paks.</summary>
    public bool IsPlugin => DirectUrl is not null || Variants.Count > 0;

    public int ModId => int.TryParse(Link.TrimEnd('/').Split('/')[^1], out var id) ? id : 0;
}

public sealed record AddonState(string Version, int FileId, long Added);

public sealed class AddonStore(GamePaths game, AppPaths app, string localAppData)
{
    // The pak each addon ships, which finds copies installed by Aurora or by hand.
    static readonly Dictionary<string, string> Markers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CensorshipRemover"] = "pakchunk0-CameraUnlock-WindowsClient_99_P.pak",
        ["HideUID"] = "HideUID_99_P.pak",
        ["HUDControl"] = "HUDControl_99_P.pak",
        ["InteractiveMap"] = "SPInteractiveMap_99_P.pak",
        ["MoreLikeAAA"] = "MoreLikeAAA_99_P.pak",
        ["ReadableDialogue"] = "ReadableText_99_P.pak",
        ["SnowySP"] = "OSnowSP_99_P.pak",
    };

    string Definitions => Path.Combine(app.Data, "addon-defs");
    string StateFile => Path.Combine(app.Data, "addons-installed.json");

    public string PluginDir(AddonDef addon) => Path.Combine(app.AsiAddons, addon.Id);

    public static AddonDef? Parse(string id, IEnumerable<string> lines)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var variants = new List<(string, string)>();
        foreach (var line in lines)
        {
            var parts = line.Trim().Split('|');
            if (parts.Length == 3 && parts[0] == "VARIANT") variants.Add((parts[1], parts[2]));
            else if (parts.Length >= 2) values[parts[0]] = string.Join('|', parts[1..]);
        }
        string Value(string key) => values.GetValueOrDefault(key, "");
        if (Value("NAME").Length == 0) return null;
        return new AddonDef(id, Value("NAME"), Value("AUTHOR"), Value("VERSION"), Value("DESCRIPTION"), Value("LINK"),
            values.GetValueOrDefault("FILE_MATCH"), values.GetValueOrDefault("FILE_EXCLUDE"),
            values.GetValueOrDefault("FILE"), variants, values.GetValueOrDefault("IMAGE"));
    }

    /// <summary>Refreshes the private copy from Aurora when it is installed, so the list survives without it.</summary>
    public List<AddonDef> Load()
    {
        var aurora = Path.Combine(localAppData, "Aurora", "Bin", "sp", "Addons");
        if (Directory.Exists(aurora))
        {
            Directory.CreateDirectory(Definitions);
            foreach (var file in Directory.EnumerateFiles(aurora, "*.auadd", SearchOption.AllDirectories))
                File.Copy(file, Path.Combine(Definitions, Path.GetFileName(Path.GetDirectoryName(file)!) + ".auadd"), true);
        }
        if (!Directory.Exists(Definitions)) return [];
        return Directory.EnumerateFiles(Definitions, "*.auadd")
            .Select(f => Parse(Path.GetFileNameWithoutExtension(f), File.ReadLines(f)))
            .OfType<AddonDef>()
            .OrderBy(a => a.IsPlugin).ThenBy(a => a.Name)
            .ToList();
    }

    public static OnlineFile? PickFile(AddonDef addon, IEnumerable<OnlineFile> files) => files
        .Where(f => addon.Match is null || f.Name.Contains(addon.Match, StringComparison.OrdinalIgnoreCase))
        .Where(f => addon.Exclude is null || !f.Name.Contains(addon.Exclude, StringComparison.OrdinalIgnoreCase))
        .OrderByDescending(f => f.Added)
        .FirstOrDefault();

    public static List<Mod> Installed(AddonDef addon, IEnumerable<Mod> mods) =>
        Markers.TryGetValue(addon.Id, out var marker)
            ? mods.Where(m => m.Paks.Any(p => PakName(p).Equals(marker, StringComparison.OrdinalIgnoreCase))).ToList()
            : mods.Where(m => m.Name.Equals(GameBanana.SafeFolderName(addon.Name), StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>False only for a pak that is certainly not the one this addon is recognised by.</summary>
    public static bool IsOwnPak(AddonDef addon, string path) =>
        !Markers.TryGetValue(addon.Id, out var marker) || PakName(path).Equals(marker, StringComparison.OrdinalIgnoreCase);

    public static string PakName(string path) =>
        Path.GetFileName(ModLibrary.IsLivePak(path) ? path : path[..path.LastIndexOf('.')]);

    public Dictionary<string, AddonState> States() =>
        Files.ReadJson<Dictionary<string, AddonState>>(StateFile) ?? [];

    public void SetState(string id, AddonState? state)
    {
        var states = States();
        if (state is null) states.Remove(id);
        else states[id] = state;
        Files.WriteJson(StateFile, states);
    }

    public bool PluginInstalled(AddonDef addon) => Directory.Exists(PluginDir(addon));

    /// <summary>Unpacks a plugin zip into the launcher's store; Loader places it in the game at launch.</summary>
    public void InstallPlugin(AddonDef addon, string zip)
    {
        var staging = PluginDir(addon) + ".new";
        if (Directory.Exists(staging)) Directory.Delete(staging, true);
        ZipFile.ExtractToDirectory(zip, staging);
        if (!Directory.EnumerateFiles(staging, "*.asi", SearchOption.AllDirectories).Any())
        {
            Directory.Delete(staging, true);
            throw new InvalidDataException(Loc.T("Gói không có file .asi."));
        }
        if (PluginInstalled(addon)) Directory.Delete(PluginDir(addon), true);
        Directory.Move(staging, PluginDir(addon));
    }

    public void RemovePlugin(AddonDef addon)
    {
        if (PluginInstalled(addon)) Directory.Delete(PluginDir(addon), true);
    }

    /// <summary>A ReShade already hooked into the game through dxgi.dll, such as the DLSS5 pack's.</summary>
    public bool HasProxyReShade => File.Exists(Path.Combine(game.Win64, "dxgi.dll"));
}
