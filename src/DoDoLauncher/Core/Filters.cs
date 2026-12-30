using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DoDoLauncher.Core;

public sealed record FilterPreset(string File, string Title, string Note, IReadOnlyList<string> Tags,
    IReadOnlyList<string> Effects, int Cost, IReadOnlyList<string> Missing, bool Mine, bool Edited);

public sealed record FilterPackInfo(string? Version, int Presets, int Shaders, int Textures, long Size)
{
    // Same thresholds the Toolbox uses to tell the two editions apart.
    public bool Full => Shaders >= 300 || Textures >= 200 || Size >= 100L * 1024 * 1024;
}

/// <summary>ReShade presets: the downloaded pack, the user's own imports, and what is in the game.</summary>
public sealed class FilterLibrary(GamePaths game, AppPaths app)
{
    public const string Off = "Disabled.ini";
    const string FiltersDir = "DLSS5-XeFG-ReShade";
    static readonly string[] Parts = ["Presets", "Shaders", "Textures"];
    static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".webp"];

    public string Store => Path.Combine(app.Data, "filters");
    public string UserStore => Path.Combine(app.Data, "filters-user");
    string Covers => Path.Combine(app.Data, "filter-covers");
    string SyncRecord => Path.Combine(app.Data, "filters-synced.json");
    string GameDir => Path.Combine(game.Win64, FiltersDir);
    public string GamePresets => Path.Combine(GameDir, "Presets");
    string IniPath => Path.Combine(game.Win64, "ReShade.ini");
    public bool HasReShade => System.IO.File.Exists(IniPath);
    public bool HasPack => Directory.Exists(Path.Combine(Store, "Presets"));

    static string Stem(string file) => Path.GetFileNameWithoutExtension(file);

    static readonly Dictionary<string, string> TagNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Scenery"] = Loc.T("Phong cảnh"), ["Portrait"] = Loc.T("Chân dung"), ["Realistic"] = Loc.T("Tả thực"), ["Cinematic"] = Loc.T("Điện ảnh"),
        ["Anime"] = "Anime", ["Soft"] = Loc.T("Dịu"), ["Lighting"] = Loc.T("Ánh sáng"), ["Sharp"] = Loc.T("Sắc nét"), ["Bokeh"] = Loc.T("Xoá phông"),
        ["Depth"] = Loc.T("Chiều sâu"), ["Gloss"] = Loc.T("Bóng bẩy"),
    };

    // Effect families and weights as the Toolbox computes them from a preset's technique list.
    static readonly (Regex Match, string Name)[] Families = new (string, string)[]
    {
        ("launchpad|uimask|letterbox|depth.?to|displaydepth", ""),
        (@"rtgi|turbogi|specgi|radiantgi|ssgi|\bgi\b", Loc.T("Ánh sáng toàn cục")),
        ("mxao|ssao|gtao|hbao|ambientocclusion", Loc.T("Đổ bóng khe")),
        ("ssr|reflection", Loc.T("Phản chiếu")),
        ("dof|bokeh", Loc.T("Xoá phông")),
        ("relight|ambientlight", Loc.T("Chiếu sáng lại")),
        ("bloom|glow", Loc.T("Toả sáng")),
        ("hdr", "HDR"),
        (@"sharpen|\bcas\b|clarity|lumasharpen", Loc.T("Làm nét")),
        ("lut|grade|lightroom|curves|levels|prod80|chromaticity|contrast|vibrance|tonemap|exposure|daltonize|color", Loc.T("Chỉnh màu")),
        (@"aa\b|antialias|fxaa|smaa|tfaa|taa", Loc.T("Khử răng cưa")),
        ("fog|haze", Loc.T("Sương")),
        ("denoise|deband|blur", Loc.T("Làm mịn")),
    }.Select(x => (new Regex(x.Item1, RegexOptions.IgnoreCase), x.Item2)).ToArray();

    static readonly Regex Heavy = new("rtgi|turbogi|specgi|radiantgi|ssgi|immerse.*gi", RegexOptions.IgnoreCase);
    static readonly Regex Medium = new("mxao|ssao|gtao|hbao|ambientocclusion|ssr|reflection|relight|dof|bokeh", RegexOptions.IgnoreCase);

    public static List<(string Name, string? File)> Techniques(IEnumerable<string> lines)
    {
        foreach (var raw in lines)
        {
            var line = raw.Trim().TrimStart('\uFEFF');
            if (line.StartsWith('[')) break;
            var at = line.IndexOf('=');
            if (at < 0 || !line[..at].Trim().Equals("Techniques", StringComparison.OrdinalIgnoreCase)) continue;
            return line[(at + 1)..].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(t => t.LastIndexOf('@') is var split and > 0 ? (t[..split], (string?)t[(split + 1)..]) : (t, null))
                .ToList();
        }
        return [];
    }

    public static (List<string> Effects, int Cost) Rate(IReadOnlyList<(string Name, string? File)> techniques)
    {
        var effects = new List<string>();
        var weight = 0.0;
        foreach (var (name, _) in techniques)
        {
            var family = Families.FirstOrDefault(f => f.Match.IsMatch(name)).Name;
            if (!string.IsNullOrEmpty(family) && !effects.Contains(family)) effects.Add(family);
            weight += Families[0].Match.IsMatch(name) ? 0 : Medium.IsMatch(name) ? 1 : 0.25;
        }
        var cost = techniques.Any(t => Heavy.IsMatch(t.Name)) || weight >= 3 ? 3 : weight >= 1.5 ? 2 : 1;
        return (effects.Take(4).ToList(), cost);
    }

    static IEnumerable<string> FilesIn(string folder, string pattern = "*") =>
        Directory.Exists(folder) ? Directory.EnumerateFiles(folder, pattern, SearchOption.AllDirectories) : [];

    /// <summary>Hashes of what was last written into the game, by us or by the Toolbox.</summary>
    Dictionary<string, string> Recorded()
    {
        var record = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var toolbox = Path.Combine(GameDir, ".sp-filters.json");
        if (System.IO.File.Exists(toolbox))
        {
            using var json = JsonDocument.Parse(System.IO.File.ReadAllText(toolbox));
            if (json.RootElement.TryGetProperty("files", out var files))
                foreach (var file in files.EnumerateObject()) record[file.Name] = file.Value.GetString() ?? "";
        }
        foreach (var (key, value) in Files.ReadJson<Dictionary<string, string>>(SyncRecord) ?? []) record[key] = value;
        return record;
    }

    public List<FilterPreset> List()
    {
        var meta = Path.Combine(Store, "filters.json");
        using var json = System.IO.File.Exists(meta) ? JsonDocument.Parse(System.IO.File.ReadAllText(meta)) : null;
        var shaders = new[] { Path.Combine(Store, "Shaders"), Path.Combine(UserStore, "Shaders"), Path.Combine(GameDir, "Shaders") }
            .SelectMany(d => FilesIn(d)).Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var recorded = Recorded();
        var folders = new[] { GamePresets, Path.Combine(UserStore, "Presets"), Path.Combine(Store, "Presets") };

        var presets = new List<(int Order, FilterPreset Preset)>();
        foreach (var file in folders.Where(Directory.Exists).SelectMany(d => Directory.EnumerateFiles(d, "*.ini"))
                     .Select(p => Path.GetFileName(p)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (file.Equals(Off, StringComparison.OrdinalIgnoreCase)) continue;
            var path = folders.Select(d => Path.Combine(d, file)).First(System.IO.File.Exists);
            var techniques = Techniques(System.IO.File.ReadLines(path));
            var (effects, cost) = Rate(techniques);
            var packed = Path.Combine(Store, "Presets", file);
            // A preset the Toolbox wrote into the game came from a pack, even if this store does not carry it.
            var mine = System.IO.File.Exists(Path.Combine(UserStore, "Presets", file))
                || !System.IO.File.Exists(packed) && !recorded.ContainsKey("Presets/" + file);

            var title = Stem(file);
            var note = "";
            var order = 1000;
            var tags = new List<string>();
            if (!mine && json is not null && json.RootElement.GetProperty("presets").TryGetProperty(file, out var entry))
            {
                if (entry.TryGetProperty("title", out var t) && t.TryGetProperty("en", out var en)) title = en.GetString() ?? title;
                if (entry.TryGetProperty("noteEn", out var n)) note = n.GetString() ?? "";
                if (entry.TryGetProperty("order", out var o)) order = o.GetInt32();
                if (entry.TryGetProperty("tags", out var list))
                    foreach (var tag in list.EnumerateArray().Select(x => x.GetString()!))
                    {
                        var english = json.RootElement.TryGetProperty("tagNames", out var names) && names.TryGetProperty(tag, out var name)
                            ? name.GetString()! : tag;
                        tags.Add(TagNames.GetValueOrDefault(english, english));
                    }
            }

            var edited = false;
            var inGame = Path.Combine(GamePresets, file);
            if (!mine && System.IO.File.Exists(packed) && System.IO.File.Exists(inGame) && recorded.TryGetValue("Presets/" + file, out var hash))
            {
                var current = Files.Sha256(inGame);
                edited = current != hash && current != Files.Sha256(packed);
            }
            var missing = techniques.Where(t => t.File is not null && !shaders.Contains(t.File)).Select(t => t.File!)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            presets.Add((order, new FilterPreset(file, title, note, tags, effects, cost, missing, mine, edited)));
        }
        return presets.OrderBy(p => p.Order).ThenBy(p => p.Preset.Title).Select(p => p.Preset).ToList();
    }

    public FilterPackInfo? Info()
    {
        if (!HasPack) return null;
        var version = Path.Combine(Store, ".version");
        string? number = System.IO.File.Exists(version) ? System.IO.File.ReadAllText(version).Trim() : null;
        var toolbox = Path.Combine(GameDir, ".sp-filters.json");
        if (number is null && System.IO.File.Exists(toolbox))
        {
            using var json = JsonDocument.Parse(System.IO.File.ReadAllText(toolbox));
            number = json.RootElement.TryGetProperty("version", out var v) ? v.GetString() : null;
        }
        return new FilterPackInfo(number,
            FilesIn(Path.Combine(Store, "Presets"), "*.ini").Count(),
            FilesIn(Path.Combine(Store, "Shaders")).Count(),
            FilesIn(Path.Combine(Store, "Textures")).Count(),
            Parts.SelectMany(p => FilesIn(Path.Combine(Store, p))).Sum(f => new FileInfo(f).Length));
    }

    /// <summary>Path of a picture for a preset: the user's own cover first, then the pack's.</summary>
    public string? Preview(string file, bool dlss)
    {
        var stem = Stem(file);
        var own = ImageExtensions.Select(x => Path.Combine(Covers, stem + x)).FirstOrDefault(System.IO.File.Exists);
        if (own is not null) return own;
        var suffixes = dlss ? new[] { ".dlss5.webp", ".webp" } : new[] { ".webp" };
        return suffixes.Select(s => Path.Combine(Store, "Previews", stem + s)).FirstOrDefault(System.IO.File.Exists);
    }

    /// <summary>The untouched picture of the same scene as a preset's preview, when the pack ships one.</summary>
    public string? Original(string file, bool dlss)
    {
        var path = Path.Combine(Store, "Previews", Stem(file) + (dlss ? ".base_dlss5.webp" : ".orig.webp"));
        return System.IO.File.Exists(path) ? path : null;
    }

    public void SetCover(string file, string image)
    {
        var extension = Path.GetExtension(image).ToLowerInvariant();
        if (!ImageExtensions.Contains(extension)) throw new InvalidDataException(Loc.T("Chỉ nhận ảnh png, jpg hoặc webp."));
        var stem = Stem(file);
        Directory.CreateDirectory(Covers);
        ClearCover(file);
        System.IO.File.Copy(image, Path.Combine(Covers, stem + extension), true);
    }

    public void ClearCover(string file)
    {
        foreach (var old in ImageExtensions.Select(x => Path.Combine(Covers, Stem(file) + x)).Where(System.IO.File.Exists))
            System.IO.File.Delete(old);
    }

    /// <summary>Pack files first, then the user's; a shader the pack already has keeps the pack's version.</summary>
    IEnumerable<(string Relative, string Source)> Wanted()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in new[] { Store, UserStore })
            foreach (var part in Parts)
                foreach (var source in FilesIn(Path.Combine(root, part)))
                {
                    var relative = Path.GetRelativePath(root, source).Replace('\\', '/');
                    if (seen.Add(relative) || part == "Presets") yield return (relative, source);
                }
    }

    public bool NeedsSync() => Wanted().Any(f => !System.IO.File.Exists(Path.Combine(GameDir, f.Relative)));

    /// <summary>
    /// Copies the pack and the user's imports into the game. A preset adjusted in the game is left as it is;
    /// any other file that gets replaced is kept as .bak.
    /// </summary>
    public int Sync()
    {
        var recorded = Recorded();
        var written = Files.ReadJson<Dictionary<string, string>>(SyncRecord) ?? [];
        var copied = 0;
        foreach (var (relative, source) in Wanted())
        {
            var target = Path.Combine(GameDir, relative);
            var hash = Files.Sha256(source);
            if (System.IO.File.Exists(target))
            {
                var current = Files.Sha256(target);
                if (current == hash) { written[relative] = hash; continue; }
                if (relative.StartsWith("Presets/", StringComparison.OrdinalIgnoreCase)
                    && recorded.TryGetValue(relative, out var last) && last != current) continue;
                System.IO.File.Copy(target, target + ".bak", true);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            System.IO.File.Copy(source, target, true);
            written[relative] = hash;
            copied++;
        }
        EnsureOffPreset();
        Files.WriteJson(SyncRecord, written);
        return copied;
    }

    void EnsureOffPreset()
    {
        var off = Path.Combine(GamePresets, Off);
        if (System.IO.File.Exists(off)) return;
        Directory.CreateDirectory(GamePresets);
        System.IO.File.WriteAllText(off, "Techniques=\r\nTechniqueSorting=\r\n", new UTF8Encoding(false));
    }

    static string IniValue(string file) => $@".\{FiltersDir}\Presets\{Path.GetFileName(file)}";

    public string? Current() => HasReShade ? Path.GetFileName(new IniFile(IniPath).Get("GENERAL", "PresetPath")) : null;

    /// <summary>Writes the choice into ReShade.ini for the next start. The game must be closed.</summary>
    public void Apply(string file)
    {
        if (!HasReShade) throw new FileNotFoundException(Loc.T("Chưa có ReShade.ini. Cài DLSS5 trước."), IniPath);
        if (file.Equals(Off, StringComparison.OrdinalIgnoreCase)) EnsureOffPreset();
        else if (!System.IO.File.Exists(Path.Combine(GamePresets, file))) Sync();

        var ini = new IniFile(IniPath);
        foreach (var (key, part) in new[] { ("EffectSearchPaths", "Shaders"), ("TextureSearchPaths", "Textures") })
        {
            var own = $@".\{FiltersDir}\{part}\**";
            var others = (ini.Get("GENERAL", key) ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Where(p => !p.Equals(own, StringComparison.OrdinalIgnoreCase));
            ini.Set("GENERAL", key, string.Join(',', others.Prepend(own)));
        }
        ini.Set("GENERAL", "PresetPath", IniValue(file));
        ini.Save();
    }

    /// <summary>The preset the in-game switcher addon reports, or null when it is not running.</summary>
    public string? LivePreset()
    {
        var path = Path.Combine(GameDir, ".azur-filters-live");
        if (!System.IO.File.Exists(path)) return null;
        var lines = System.IO.File.ReadAllLines(path);
        if (lines.Length < 2 || !int.TryParse(lines[0], out var id) || id <= 0) return null;
        try
        {
            using var process = Process.GetProcessById(id);
            if (!process.ProcessName.StartsWith("SilverPalaceClient", StringComparison.OrdinalIgnoreCase)) return null;
        }
        catch (ArgumentException) { return null; }
        return Path.GetFileName(lines[1].Trim());
    }

    /// <summary>Asks the addon in the running game to switch; true once it confirms.</summary>
    public async Task<bool> ApplyLive(string file)
    {
        if (file.Equals(Off, StringComparison.OrdinalIgnoreCase)) EnsureOffPreset();
        else if (!System.IO.File.Exists(Path.Combine(GamePresets, file)))
            throw new InvalidOperationException(Loc.T("Preset này chưa có trong game. Thoát game rồi bấm 'Đồng bộ vào game'."));

        var request = Path.Combine(GameDir, ".azur-preset-request");
        System.IO.File.WriteAllText(request + ".tmp", $"{DateTime.UtcNow.Ticks}\n{IniValue(file)}\n", new UTF8Encoding(false));
        System.IO.File.Move(request + ".tmp", request, true);
        for (var i = 0; i < 20; i++)
        {
            await Task.Delay(150);
            if (file.Equals(LivePreset(), StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>Takes a .ini, a folder, a .zip or a filter .sppack; returns how many presets or files arrived.</summary>
    public int Import(string input)
    {
        if (input.EndsWith(".sppack", StringComparison.OrdinalIgnoreCase))
            return Unpack(input, null);
        if (input.EndsWith(".ini", StringComparison.OrdinalIgnoreCase))
        {
            AddPreset(input);
            return 1;
        }
        if (Directory.Exists(input)) return ImportFolder(input);
        if (!input.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(Loc.T("Chỉ nhận .ini, .zip, thư mục hoặc gói .sppack."));

        var staging = Path.Combine(Path.GetTempPath(), "dodo-filter-" + Guid.NewGuid().ToString("N"));
        try
        {
            ZipFile.ExtractToDirectory(input, staging);
            return ImportFolder(staging);
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
        }
    }

    void AddPreset(string file)
    {
        if (Techniques(System.IO.File.ReadLines(file)).Count == 0)
            throw new InvalidDataException(Loc.TF("{0} không phải preset ReShade (không có dòng Techniques).", Path.GetFileName(file)));
        var target = Path.Combine(UserStore, "Presets", Path.GetFileName(file));
        if (System.IO.File.Exists(target) || System.IO.File.Exists(Path.Combine(Store, "Presets", Path.GetFileName(file))))
            throw new IOException(Loc.T("Đã có preset cùng tên: ") + Path.GetFileName(file));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        System.IO.File.Copy(file, target);
    }

    int ImportFolder(string folder)
    {
        var presets = Directory.EnumerateFiles(folder, "*.ini", SearchOption.AllDirectories)
            .Where(f => Techniques(System.IO.File.ReadLines(f)).Count > 0).ToList();
        var folders = Directory.EnumerateDirectories(folder, "*", SearchOption.AllDirectories).Prepend(folder).ToList();
        var assets = folders.Where(d => Path.GetFileName(d) is var n
            && (n.Equals("Shaders", StringComparison.OrdinalIgnoreCase) || n.Equals("Textures", StringComparison.OrdinalIgnoreCase))).ToList();
        if (presets.Count == 0 && assets.Count == 0) throw new InvalidDataException(Loc.T("Không thấy preset hay thư mục Shaders nào."));

        foreach (var asset in assets)
            Files.CopyDirectory(asset, Path.Combine(UserStore,
                Path.GetFileName(asset).Equals("Shaders", StringComparison.OrdinalIgnoreCase) ? "Shaders" : "Textures"));
        foreach (var preset in presets) AddPreset(preset);
        return presets.Count;
    }

    /// <summary>Unpacks a filter pack over the store.</summary>
    public int Unpack(string pack, string? version)
    {
        var count = SpPack.Extract(pack, e => e.Component != "filters" ? null
            : e.Name == "filters.json" || e.Name.StartsWith("Previews/") || Parts.Any(p => e.Name.StartsWith(p + "/"))
                ? Path.Combine(Store, e.Name) : null);
        if (count == 0) throw new InvalidDataException(Loc.T("Gói này không chứa filter."));
        if (version is not null) System.IO.File.WriteAllText(Path.Combine(Store, ".version"), version);
        return count;
    }
}
