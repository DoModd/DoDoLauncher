using System.Text;

namespace DoDoLauncher.Core;

/// <summary>Edits an ini file while leaving every line it was not asked to change.</summary>
public sealed class IniFile
{
    readonly List<string> _lines;
    readonly bool _bom;
    public string Path { get; }

    public IniFile(string path)
    {
        Path = path;
        var bytes = File.ReadAllBytes(path);
        _bom = bytes is [0xEF, 0xBB, 0xBF, ..];
        _lines = File.ReadAllLines(path, Encoding.UTF8).ToList();
    }

    (int Start, int End) Section(string section)
    {
        var start = _lines.FindIndex(l => l.Trim().Equals($"[{section}]", StringComparison.OrdinalIgnoreCase));
        if (start < 0) return (-1, -1);
        var end = _lines.FindIndex(start + 1, l => l.TrimStart().StartsWith('['));
        return (start, end < 0 ? _lines.Count : end);
    }

    static bool IsKey(string line, string key)
    {
        var at = line.IndexOf('=');
        return at > 0 && line[..at].Trim().Equals(key, StringComparison.OrdinalIgnoreCase);
    }

    public string? Get(string section, string key)
    {
        var (start, end) = Section(section);
        for (var i = start + 1; start >= 0 && i < end; i++)
            if (IsKey(_lines[i], key)) return _lines[i][(_lines[i].IndexOf('=') + 1)..];
        return null;
    }

    public List<(string Key, string Value)> Entries(string section)
    {
        var (start, end) = Section(section);
        if (start < 0) return [];
        return _lines.Skip(start + 1).Take(end - start - 1)
            .Where(l => l.IndexOf('=') > 0)
            .Select(l => (l[..l.IndexOf('=')], l[(l.IndexOf('=') + 1)..]))
            .ToList();
    }

    public void Set(string section, string key, string value)
    {
        if (value.Contains('\n') || value.Contains('\r')) throw new InvalidDataException(Loc.T("Giá trị ini không được xuống dòng."));
        var (start, end) = Section(section);
        if (start < 0)
        {
            _lines.Add($"[{section}]");
            _lines.Add($"{key}={value}");
            return;
        }
        for (var i = start + 1; i < end; i++)
            if (IsKey(_lines[i], key)) { _lines[i] = $"{key}={value}"; return; }
        while (end > start + 1 && _lines[end - 1].Trim().Length == 0) end--;
        _lines.Insert(end, $"{key}={value}");
    }

    public void Save()
    {
        var backup = Path + ".dodo-backup";
        if (!File.Exists(backup)) File.Copy(Path, backup);
        var temp = Path + ".tmp";
        File.WriteAllLines(temp, _lines, new UTF8Encoding(_bom));
        File.Move(temp, Path, true);
    }
}

public sealed record FrameGenOptions(bool Nr, bool FrameGen, bool NvidiaEngine, int Multiplier);

public sealed class Graphics(GamePaths game, string localAppData)
{
    public const string DlssSection = "RenoDX.DLSS5";

    public string IniPath => Path.Combine(game.Win64, "ReShade.ini");
    public bool HasReShade => File.Exists(IniPath);
    public string LookDir => Path.Combine(localAppData, "RenoDX", "DLSS5", "Presets");

    public IniFile Open() => HasReShade
        ? new IniFile(IniPath)
        : throw new FileNotFoundException(Loc.T("Chưa có ReShade.ini. Cài DLSS5 trước."), IniPath);

    public void Apply(IReadOnlyDictionary<(string Section, string Key), string> values)
    {
        var ini = Open();
        foreach (var ((section, key), value) in values) ini.Set(section, key, value);
        ini.Save();
    }

    public FrameGenOptions ReadFrameGen()
    {
        var ini = Open();
        var mode = ini.Get(DlssSection, "NRFrameGen");
        var multiplier = int.TryParse(ini.Get(DlssSection, "NRFrameGenMultiplier"), out var m) ? m + 2 : 2;
        return new FrameGenOptions(
            ini.Get(DlssSection, "NeuralUplift") != "0",
            mode is "1" or "2",
            ini.Get(DlssSection, "NRFrameGenEngine") == "0",
            multiplier);
    }

    // Same keys AzurFrame / Silver Palace Toolbox writes. Frame generation in NR needs NR itself on.
    public static Dictionary<(string, string), string> FrameGenValues(FrameGenOptions o) => new()
    {
        [(DlssSection, "NeuralUplift")] = o.Nr || o.FrameGen ? "1" : "0",
        [(DlssSection, "NRFrameGen")] = o.FrameGen ? "1" : "0",
        [(DlssSection, "NRFrameGenHost")] = o.FrameGen ? "1" : "0",
        [(DlssSection, "NRFrameGenEngine")] = o.NvidiaEngine ? "0" : "1",
        [(DlssSection, "NRFrameGenMultiplier")] = (Math.Clamp(o.Multiplier, 2, 6) - 2).ToString(),
        [(DlssSection, "NRXeFg")] = "1",
    };

    public List<string> LookPresets() => Directory.Exists(LookDir)
        ? Directory.EnumerateFiles(LookDir, "*.ini").Select(p => Path.GetFileNameWithoutExtension(p)).ToList()
        : [];

    public void ApplyLook(string name)
    {
        var look = new IniFile(Path.Combine(LookDir, name + ".ini"));
        var values = look.Entries("RenoDX DLSS5 preset")
            .Where(e => e.Key.StartsWith("NR", StringComparison.Ordinal))
            .ToDictionary(e => (DlssSection, e.Key), e => e.Value);
        if (values.Count == 0) throw new InvalidDataException(Loc.T("Preset không có khoá NR nào."));
        Apply(values);
    }

    public void SaveLook(string name)
    {
        if (name != Path.GetFileName(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidDataException(Loc.T("Tên preset không hợp lệ."));
        var lines = new List<string> { "[RenoDX DLSS5 preset]", $"Name={name}" };
        lines.AddRange(Open().Entries(DlssSection)
            .Where(e => e.Key.StartsWith("NR", StringComparison.Ordinal) && !e.Key.StartsWith("NRFrameGen", StringComparison.Ordinal) && !e.Key.EndsWith("Key", StringComparison.Ordinal))
            .Select(e => $"{e.Key}={e.Value}"));
        Directory.CreateDirectory(LookDir);
        File.WriteAllLines(Path.Combine(LookDir, name + ".ini"), lines, new UTF8Encoding(false));
    }
}
