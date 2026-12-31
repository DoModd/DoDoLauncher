using System.Diagnostics;
using System.IO.Compression;

namespace DoDoLauncher.Core;

public sealed record Mod(string Id, string Name, string Folder, string Source, string Character,
    IReadOnlyList<string> Paks, string? Preview)
{
    public bool Enabled => Paks.Any(ModLibrary.IsLivePak);
}

public sealed class ModLibrary(GamePaths game, Settings settings, AppPaths app)
{
    public static string Unsorted => Loc.T("Khác");
    public static readonly string[] Roots = ["AuroraMods", "~mods", "SilverPalaceMods"];
    const string GroupPrefix = "AU GRP - ";
    const string Disabled = ".disabled";
    const string Bypassed = ".llc";

    public static readonly string[] Characters =
    [
        "Alf", "Argos", "Bentham", "Captain Kaboom", "Cinderella", "Cordelia", "Cynthia II", "Feys",
        "Firtho", "Gratia", "Grimm", "Gucia", "Hugin", "Lorin", "Morgane", "Munin", "Red Rose", "Rex",
        "Skink", "Susan", "Tinsley",
    ];

    // Ashley and Faessy are the asset names used by the Cinderella and Feys paks.
    static readonly (string Token, string Character)[] Aliases =
    [
        ("ashley", "Cinderella"), ("faessy", "Feys"), ("cynthia", "Cynthia II"),
        ("kaboom", "Captain Kaboom"), ("redrose", "Red Rose"),
    ];

    public static bool IsLivePak(string path) => path.EndsWith(".pak", StringComparison.OrdinalIgnoreCase);

    static bool IsAnyPak(string path) => IsLivePak(path)
        || path.EndsWith(".pak" + Disabled, StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(".pak" + Bypassed, StringComparison.OrdinalIgnoreCase);

    static string LiveName(string path) => IsLivePak(path) ? path : path[..path.LastIndexOf('.')];

    public static string Classify(params string[] names)
    {
        foreach (var name in names)
        {
            var text = Normalize(name);
            foreach (var character in Characters)
                if (text.Contains(Normalize(character))) return character;
            foreach (var (token, character) in Aliases)
                if (text.Contains(token)) return character;
        }
        return Unsorted;
    }

    // Short names such as "Rex" must not match inside another word, so matching is on whole tokens.
    static string Normalize(string name)
    {
        var chars = new List<char> { ' ' };
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (!char.IsLetterOrDigit(c)) { chars.Add(' '); continue; }
            if (i > 0 && char.IsUpper(c) && char.IsLower(name[i - 1])) chars.Add(' ');
            chars.Add(char.ToLowerInvariant(c));
        }
        chars.Add(' ');
        var text = string.Join(' ', new string([.. chars]).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return $" {text} ".Replace(" red rose ", " redrose ");
    }

    public List<Mod> Scan()
    {
        var mods = new List<Mod>();
        foreach (var source in Roots)
        {
            var root = Path.Combine(game.Paks, source);
            if (!Directory.Exists(root)) continue;

            // A loose pak keeps one id whatever its suffix; live ones go first so they win it if two copies exist.
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.EnumerateFiles(root).Where(IsAnyPak).OrderByDescending(IsLivePak))
            {
                var id = $"{source}/{Path.GetFileName(LiveName(file))}";
                if (ids.Add(id)) Adopt(id);
                else id = $"{source}/{Path.GetFileName(file)}";
                mods.Add(Create(source, Path.GetFileNameWithoutExtension(LiveName(file)), file, id, [file]));
            }

            var folders = Directory.EnumerateDirectories(root)
                .SelectMany(d => Path.GetFileName(d).StartsWith(GroupPrefix, StringComparison.OrdinalIgnoreCase)
                    ? Directory.EnumerateDirectories(d)
                    : [d]);
            foreach (var folder in folders)
            {
                var paksRaw = RustBridge.ScanFilesJson(folder);
                var paks = (paksRaw ?? Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).ToList()).Where(IsAnyPak).ToList();
                if (paks.Count > 0)
                    mods.Add(Create(source, Path.GetFileName(folder), folder, $"{source}/{Path.GetRelativePath(root, folder)}", paks));
            }
        }
        return mods.OrderBy(m => m.Character).ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Moves what older versions saved under a loose pak's suffixed file name to its stable id.</summary>
    void Adopt(string id)
    {
        foreach (var old in new[] { id + Disabled, id + Bypassed })
            Rekey(old, id, overwrite: false);
    }

    void Rekey(string from, string to, bool overwrite = true)
    {
        void Map<T>(Dictionary<string, T> map)
        {
            if ((overwrite || !map.ContainsKey(to)) && map.Remove(from, out var value)) map[to] = value;
        }
        Map(settings.CharacterOverrides);
        Map(settings.DisabledParts);
        Map(settings.Notes);
        foreach (var preset in settings.Presets.Values)
            for (var i = 0; i < preset.Count; i++)
                if (preset[i].Equals(from, StringComparison.OrdinalIgnoreCase)) preset[i] = to;
    }

    Mod Create(string source, string name, string folder, string id, List<string> paks)
    {
        if (!settings.CharacterOverrides.TryGetValue(id, out var character))
            character = Classify([name, .. paks.Select(p => Path.GetFileName(p))]);
        var preview = Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp")
                .OrderByDescending(f => Path.GetFileName(f).StartsWith("preview", StringComparison.OrdinalIgnoreCase))
                .FirstOrDefault()
            : null;
        return new Mod(id, name, folder, source, character, paks, preview);
    }

    public static List<(string Pak, List<string> Mods)> Conflicts(IEnumerable<Mod> mods) =>
        mods.SelectMany(m => m.Paks.Where(IsLivePak).Select(p => (Pak: Path.GetFileName(p), m.Id)))
            .GroupBy(x => x.Pak, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.Key, g.Select(x => x.Id).Distinct().ToList()))
            .Where(c => c.Item2.Count > 1)
            .ToList();

    public void SetEnabled(Mod mod, bool enabled)
    {
        var others = enabled && settings.OneModPerCharacter && mod.Character != Unsorted
            ? Scan().Where(o => o.Enabled && o.Id != mod.Id && o.Character == mod.Character).ToList()
            : [];
        var parts = new Dictionary<string, List<string>>(settings.DisabledParts, settings.DisabledParts.Comparer);
        var done = new List<(string From, string To)>();
        try
        {
            Toggle(mod, enabled, done);
            foreach (var other in others) Toggle(other, false, done);
        }
        catch
        {
            foreach (var (from, to) in Enumerable.Reverse(done))
                try { File.Move(to, from); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            settings.DisabledParts = parts;
            throw;
        }
    }

    void Toggle(Mod mod, bool enabled, List<(string From, string To)> done)
    {
        var renames = new List<(string From, string To)>();
        if (enabled)
        {
            var off = mod.Paks.Where(p => !IsLivePak(p)).ToList();
            if (settings.DisabledParts.TryGetValue(mod.Id, out var mine))
            {
                var ours = off.Where(p => mine.Contains(Path.GetFileName(LiveName(p)), StringComparer.OrdinalIgnoreCase)).ToList();
                if (ours.Count > 0) off = ours;
            }
            renames.AddRange(off.Select(p => (p, LiveName(p))));
        }
        else
        {
            renames.AddRange(mod.Paks.Where(IsLivePak).Select(p => (p, p + Disabled)));
        }

        foreach (var (from, to) in renames)
        {
            if (File.Exists(to)) throw new IOException(Loc.TF("Đã tồn tại: {0}", to));
            File.Move(from, to);
            done.Add((from, to));
        }

        if (enabled) settings.DisabledParts.Remove(mod.Id);
        else if (renames.Count > 0) settings.DisabledParts[mod.Id] = renames.Select(r => Path.GetFileName(r.From)).ToList();
    }

    /// <summary>Puts a freshly installed copy where <paramref name="old"/> was (already deleted), in the same on/off state.</summary>
    public void Replace(Mod old, Mod fresh)
    {
        var off = old.Paks.Where(p => !IsLivePak(p)).Select(p => Path.GetFileName(LiveName(p)))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        settings.DisabledParts.Remove(old.Id);
        if (!old.Enabled) Toggle(fresh, false, []);
        else
            foreach (var pak in fresh.Paks.Where(p => IsLivePak(p) && off.Contains(Path.GetFileName(p))))
                File.Move(pak, pak + Disabled);
        Move(fresh, old.Folder);
    }

    /// <summary>Names of the paks installing this file would bring.</summary>
    public HashSet<string> PakNames(string input)
    {
        var extension = Path.GetExtension(input).ToLowerInvariant();
        if (extension == ".pak") return new([Path.GetFileName(input)], StringComparer.OrdinalIgnoreCase);
        if (extension == ".zip")
        {
            using var archive = ZipFile.OpenRead(input);
            return archive.Entries.Select(e => e.Name).Where(IsLivePak).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        var staging = Path.Combine(Path.GetTempPath(), "dodo-list-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            Extract7z(input, staging);
            return Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories).Where(IsLivePak)
                .Select(p => Path.GetFileName(p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        finally { Directory.Delete(staging, true); }
    }

    public void ApplyPreset(string name)
    {
        var wanted = settings.Presets[name].ToHashSet(StringComparer.OrdinalIgnoreCase);
        var onePerCharacter = settings.OneModPerCharacter;
        settings.OneModPerCharacter = false;
        try
        {
            foreach (var mod in Scan().Where(m => m.Enabled != wanted.Contains(m.Id)))
                SetEnabled(mod, wanted.Contains(mod.Id));
        }
        finally { settings.OneModPerCharacter = onePerCharacter; }
    }

    /// <summary>Drops the .utoc/.ucas of a .pak that is in the same batch; installing the .pak copies them.</summary>
    public static List<string> CollapseSiblings(IReadOnlyCollection<string> inputs)
    {
        var paks = inputs.Where(IsLivePak).Select(p => Path.ChangeExtension(p, null)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return inputs.Where(p => !(Path.GetExtension(p).ToLowerInvariant() is ".utoc" or ".ucas"
            && paks.Contains(Path.ChangeExtension(p, null)!))).ToList();
    }

    /// <summary>Renames every live pak to .pak.llc (Aurora's suffix) so the game starts unmodded.</summary>
    public int Bypass()
    {
        var count = 0;
        foreach (var file in AllPaks().Where(IsLivePak).ToList())
        {
            if (File.Exists(file + Bypassed)) continue;
            File.Move(file, file + Bypassed);
            count++;
        }
        return count;
    }

    public int RestoreBypassed()
    {
        var count = 0;
        foreach (var file in AllPaks().Where(f => f.EndsWith(Bypassed, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            var live = LiveName(file);
            if (File.Exists(live)) continue;
            File.Move(file, live);
            count++;
        }
        return count;
    }

    IEnumerable<string> AllPaks() => Roots.Select(r => Path.Combine(game.Paks, r)).Where(Directory.Exists)
        .SelectMany(r => RustBridge.ScanFilesJson(r) ?? Directory.EnumerateFiles(r, "*", SearchOption.AllDirectories))
        .Where(IsAnyPak);

    static string CheckName(string name) =>
        name.Length > 0 && name == Path.GetFileName(name) && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
            && name.Trim(' ', '.') == name ? name : throw new InvalidDataException(Loc.T("Tên không hợp lệ."));

    void Move(Mod mod, string target)
    {
        if (!Directory.Exists(mod.Folder)) throw new InvalidOperationException(Loc.T("Mod này là file .pak lẻ, không đổi tên/nhóm được."));
        if (Directory.Exists(target)) throw new IOException(Loc.T("Đã có thư mục: ") + target);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        Directory.Move(mod.Folder, target);

        var newId = $"{mod.Source}/{Path.GetRelativePath(Path.Combine(game.Paks, mod.Source), target)}";
        Rekey(mod.Id, newId);
    }

    public void Rename(Mod mod, string name) =>
        Move(mod, Path.Combine(Path.GetDirectoryName(mod.Folder)!, CheckName(name)));

    /// <summary>Puts the mod into an Aurora-style group folder, or back to the root when the group is empty.</summary>
    public void SetGroup(Mod mod, string group)
    {
        var root = Path.Combine(game.Paks, mod.Source);
        var parent = group.Length == 0 ? root : Path.Combine(root, GroupPrefix + CheckName(group));
        var target = Path.Combine(parent, Path.GetFileName(mod.Folder));
        if (!target.Equals(mod.Folder, StringComparison.OrdinalIgnoreCase)) Move(mod, target);
    }

    public static string GroupOf(Mod mod)
    {
        var parent = Path.GetFileName(Path.GetDirectoryName(mod.Folder)) ?? "";
        return parent.StartsWith(GroupPrefix, StringComparison.OrdinalIgnoreCase) ? parent[GroupPrefix.Length..] : "";
    }

    /// <summary>Installs a .zip/.7z/.rar, a .pak (with its .utoc/.ucas) or a folder into AuroraMods.</summary>
    public string Install(string input, string? modName = null)
    {
        var name = modName is null ? Path.GetFileNameWithoutExtension(input.TrimEnd('\\', '/')) : CheckName(modName);
        var target = Path.Combine(game.Paks, Roots[0], name);
        if (Directory.Exists(target)) throw new IOException(Loc.TF("Mod '{0}' đã có. Xoá hoặc đổi tên file trước.", name));

        var staging = Path.Combine(Path.GetTempPath(), "dodo-mod-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            var extension = Path.GetExtension(input).ToLowerInvariant();
            if (Directory.Exists(input)) Files.CopyDirectory(input, staging);
            else if (extension == ".zip") ZipFile.ExtractToDirectory(input, staging);
            else if (extension is ".7z" or ".rar") Extract7z(input, staging);
            else if (extension == ".pak")
                foreach (var part in new[] { ".pak", ".utoc", ".ucas" }.Select(e => Path.ChangeExtension(input, e)).Where(File.Exists))
                    File.Copy(part, Path.Combine(staging, Path.GetFileName(part)));
            else throw new InvalidDataException(Loc.TF("Không hỗ trợ định dạng {0}", extension));

            if (!Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories).Any(IsAnyPak))
                throw new InvalidDataException(Loc.T("Không tìm thấy file .pak nào bên trong."));

            Files.CopyDirectory(staging, target);
            return target;
        }
        finally { Directory.Delete(staging, true); }
    }

    void Extract7z(string archive, string destination)
    {
        var tool = Path.Combine(app.Tools, "7z.exe");
        if (!File.Exists(tool)) throw new FileNotFoundException(Loc.T("Thiếu 7z.exe để giải nén .7z/.rar"), tool);
        var start = new ProcessStartInfo(tool) { CreateNoWindow = true, UseShellExecute = false };
        foreach (var argument in new[] { "x", "-y", "-p-", $"-o{destination}", archive })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidDataException(Loc.TF("7z lỗi, mã {0} (có thể file có mật khẩu).", process.ExitCode));
    }
}
