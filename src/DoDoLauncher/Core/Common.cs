global using System.IO;

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace DoDoLauncher.Core;

public sealed class Settings
{
    public string GameRoot { get; set; } = @"C:\Program Files\SilverPalaceLauncherGlobal\Silver Palace";
    public bool OneModPerCharacter { get; set; }
    public string LoaderDll { get; set; } = "dbghelp.dll";
    // Null until the user has been asked; "auto" | "vi" | "en".
    public string? Language { get; set; }
    // Adult mods stay hidden until the user asks for them.
    public bool ShowRated { get; set; }
    // Null until the user has been asked whether to move the mods next to the launcher.
    public bool? ModsInLauncher { get; set; }
    public HashSet<string> AutoAddons { get; set; } = [];
    public bool ViAutoUpdate { get; set; } = true;
    public bool ViGameFonts { get; set; } = true;
    public string? ViUidFooter { get; set; }
    public Dictionary<string, string> Notes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> CharacterOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, List<string>> Presets { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    // Paks this launcher turned off, per mod, so re-enabling does not switch on parts that were already off.
    public Dictionary<string, List<string>> DisabledParts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class AppPaths(string dataRoot)
{
    public string Data { get; } = dataRoot;
    public string SettingsFile => Path.Combine(Data, "settings.json");
    public string Loader => Path.Combine(Data, "loader");
    public string Modules => Path.Combine(Data, "modules");
    public string Characters => Path.Combine(Data, "characters");
    public string Tools => Path.Combine(Data, "tools");
    public string Addons => Path.Combine(Data, "addons");
    public string AsiAddons => Path.Combine(Data, "asi-addons");
    public string Dlss5 => Path.Combine(Data, "dlss5");
    public string LoaderRecord => Path.Combine(Data, "loader-deployed.json");
    public string Dlss5Record => Path.Combine(Data, "dlss5-installed.json");
    public string Dlss5Backup => Path.Combine(Data, "dlss5-backup");
}

public sealed class GamePaths(string root)
{
    public string Root { get; } = root;
    public string Win64 => Path.Combine(Root, "SilverPalace", "Binaries", "Win64");
    public string Paks => Path.Combine(Root, "SilverPalace", "Content", "Paks");
    public bool IsValid => File.Exists(Path.Combine(Root, "SilverPalaceClient.exe")) && Directory.Exists(Paks);

    public string? LauncherExe => new[] { Root, Path.GetDirectoryName(Root) }
        .Where(d => d is not null)
        .Select(d => Path.Combine(d!, "Launcher.exe"))
        .FirstOrDefault(File.Exists);

    public static bool IsGameRunning() =>
        new[] { "SilverPalaceClient-Win64-Shipping", "SilverPalaceClient" }
            .Any(n => Process.GetProcessesByName(n).Length > 0);
}

public static class Files
{
    static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static string Sha256(string path) =>
        RustBridge.Sha256File(path) ?? Sha256Managed(path);

    public static string Sha256Managed(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    public static T? ReadJson<T>(string path) =>
        File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) : default;

    public static void WriteJson<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, Indented));
        File.Move(temp, path, true);
    }

    public static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source))
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), true);
        foreach (var dir in Directory.EnumerateDirectories(source))
            CopyDirectory(dir, Path.Combine(destination, Path.GetFileName(dir)));
    }
}
