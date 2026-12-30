using Microsoft.Win32;

namespace DoDoLauncher.Core;

/// <summary>Keeps everything the launcher owns next to its exe, so the folder can be moved or shared.</summary>
public static class Portable
{
    /// <summary>
    /// "Data" beside DoDoLauncher.exe. An earlier install under %LOCALAPPDATA% is moved there once;
    /// when that is not possible the old folder stays in use.
    /// </summary>
    public static string DataRoot(string? processPath, string legacy)
    {
        var name = Path.GetFileNameWithoutExtension(processPath) ?? "";
        // A renamed copy ("DoDoLauncher (1).exe") stays portable when its settings already sit beside it.
        var renamed = name.StartsWith("DoDoLauncher", StringComparison.OrdinalIgnoreCase)
            && File.Exists(Path.Combine(Path.GetDirectoryName(processPath)!, "Data", "settings.json"));
        var copy = name.StartsWith("DoDoLauncher (", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("DoDoLauncher - ", StringComparison.OrdinalIgnoreCase);
        if (!name.Equals("DoDoLauncher", StringComparison.OrdinalIgnoreCase) && !renamed && !copy)
            return legacy;
        var data = Path.Combine(Path.GetDirectoryName(processPath)!, "Data");
        if (Directory.Exists(data) || !Directory.Exists(legacy)) return data;
        try
        {
            if (string.Equals(Path.GetPathRoot(data), Path.GetPathRoot(legacy), StringComparison.OrdinalIgnoreCase))
                Directory.Move(legacy, data);
            else
            {
                Files.CopyDirectory(legacy, data + ".new");
                Directory.Move(data + ".new", data);
            }
            return data;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return legacy;
        }
    }

    /// <summary>True for an exe opened from inside a zip: the archiver deletes that folder, and the mods with it.</summary>
    public static bool IsInsideArchive(string? processPath, string temp) =>
        processPath is not null && processPath.StartsWith(temp, StringComparison.OrdinalIgnoreCase)
        && processPath[temp.Length..].Split('\\', '/').Any(folder =>
            System.Text.RegularExpressions.Regex.IsMatch(folder, @"^(Rar\$|7z[OE]|Temp\d+_|BNZ\.)"));

    /// <summary>Looks for the game where its installer usually puts it, for a PC the default path does not fit.</summary>
    public static string? FindGame()
    {
        var candidates = new List<string>();
        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
            foreach (var root in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
            {
                using var key = hive.OpenSubKey(root);
                foreach (var name in key?.GetSubKeyNames() ?? [])
                {
                    using var entry = key!.OpenSubKey(name);
                    if (entry?.GetValue("DisplayName") is string title && title.Replace(" ", "").Contains("SilverPalace", StringComparison.OrdinalIgnoreCase)
                        && entry.GetValue("InstallLocation") is string location && location.Length > 0)
                        candidates.Add(location.Trim('"'));
                }
            }
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
            foreach (var parent in new[] { "Program Files", "Games", "" })
                candidates.Add(Path.Combine(drive.Name, parent, "SilverPalaceLauncherGlobal"));

        return candidates.SelectMany(c => new[] { c, Path.Combine(c, "Silver Palace") })
            .FirstOrDefault(c => new GamePaths(c).IsValid);
    }
}

/// <summary>
/// The mods live in the launcher's "Mods" folder; the game's mod folders become links to it, so nothing
/// is stored twice and the rest of the launcher keeps working on the game's paths.
/// </summary>
public sealed class ModVault(GamePaths game, string folder)
{
    public string Folder => folder;

    string InGame(string root) => Path.Combine(game.Paks, root);
    string InVault(string root) => Path.Combine(folder, root);

    static string? Link(string path) => new DirectoryInfo(path).LinkTarget;

    bool PointsHere(string root) =>
        string.Equals(Link(InGame(root)), InVault(root), StringComparison.OrdinalIgnoreCase);

    public bool IsLinked => ModLibrary.Roots.Any(PointsHere);

    /// <summary>True when the game holds real mod folders that could be moved here.</summary>
    public bool HasModsInGame => ModLibrary.Roots.Any(r =>
        Directory.Exists(InGame(r)) && Link(InGame(r)) is null && Directory.EnumerateFileSystemEntries(InGame(r)).Any());

    /// <summary>Moves the game's mods here and links the game's folders back to them.</summary>
    public void Adopt()
    {
        foreach (var root in ModLibrary.Roots)
        {
            var source = InGame(root);
            var target = InVault(root);
            if (PointsHere(root)) continue;
            if (Link(source) is { } other)
            {
                if (Directory.Exists(other)) throw new IOException(Loc.TF("{0} đang trỏ tới {1}. Trả mod về game từ launcher đó trước.", source, other));
                Directory.Delete(source);
            }
            // Only the launcher's own mod folder is created when the game never had it.
            else if (!Directory.Exists(source) && !Directory.Exists(target) && root != ModLibrary.Roots[0]) continue;

            Directory.CreateDirectory(target);
            if (Directory.Exists(source)) MoveContents(source, target);
            if (Directory.Exists(source)) Directory.Delete(source);
            try
            {
                Directory.CreateDirectory(game.Paks);
                Directory.CreateSymbolicLink(source, target);
            }
            catch
            {
                Directory.CreateDirectory(source);
                MoveContents(target, source);
                throw;
            }
        }
    }

    /// <summary>Puts links back after the launcher folder was moved or the game was reinstalled.</summary>
    public void Repair()
    {
        foreach (var root in ModLibrary.Roots)
        {
            var source = InGame(root);
            if (PointsHere(root) || !Directory.Exists(InVault(root)) || !Directory.Exists(game.Paks)) continue;
            if (Link(source) is { } other)
            {
                // A link to a folder that still exists belongs to another copy of the launcher.
                if (Directory.Exists(other)) continue;
                Directory.Delete(source);
            }
            else if (Directory.Exists(source))
            {
                if (Directory.EnumerateFileSystemEntries(source).Any()) MoveContents(source, InVault(root));
                Directory.Delete(source);
            }
            Directory.CreateSymbolicLink(source, InVault(root));
        }
    }

    /// <summary>Removes the links and returns the mods to the game folder.</summary>
    public void Release()
    {
        foreach (var root in ModLibrary.Roots.Where(PointsHere))
        {
            var source = InGame(root);
            // Removes the link only, never what it points to.
            Directory.Delete(source);
            Directory.CreateDirectory(source);
            try
            {
                if (Directory.Exists(InVault(root))) MoveContents(InVault(root), source);
            }
            catch
            {
                // Nothing moved: link again, so the next attempt starts over instead of skipping this root.
                if (!Directory.EnumerateFileSystemEntries(source).Any())
                {
                    Directory.Delete(source);
                    Directory.CreateSymbolicLink(source, InVault(root));
                }
                throw;
            }
        }
    }

    /// <summary>Moves every entry, refusing before touching anything if a name is already taken.</summary>
    static void MoveContents(string source, string target)
    {
        var entries = Directory.EnumerateFileSystemEntries(source).ToList();
        var taken = entries.Select(e => Path.Combine(target, Path.GetFileName(e))).FirstOrDefault(Path.Exists);
        if (taken is not null) throw new IOException(Loc.T("Đã tồn tại, không ghi đè: ") + taken);

        var sameDrive = string.Equals(Path.GetPathRoot(source), Path.GetPathRoot(target), StringComparison.OrdinalIgnoreCase);
        var copied = new List<string>();
        try
        {
            foreach (var entry in entries)
            {
                var destination = Path.Combine(target, Path.GetFileName(entry));
                if (Directory.Exists(entry))
                {
                    if (sameDrive) Directory.Move(entry, destination);
                    // Listed before copying, so a half-made copy is removed too.
                    else { copied.Add(entry); Files.CopyDirectory(entry, destination); }
                }
                else if (sameDrive) File.Move(entry, destination);
                else { copied.Add(entry); File.Copy(entry, destination); }
            }
        }
        catch
        {
            foreach (var entry in entries)
            {
                var destination = Path.Combine(target, Path.GetFileName(entry));
                try
                {
                    if (sameDrive)
                    {
                        if (Directory.Exists(destination)) Directory.Move(destination, entry);
                        else if (File.Exists(destination)) File.Move(destination, entry);
                    }
                    // The originals are all still there; only what this call copied goes.
                    else if (copied.Contains(entry))
                    {
                        if (Directory.Exists(destination)) Directory.Delete(destination, true);
                        else File.Delete(destination);
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            throw;
        }
        // Across drives the originals go only once every copy has succeeded.
        foreach (var entry in copied)
        {
            try
            {
                if (Directory.Exists(entry)) Directory.Delete(entry, true);
                else File.Delete(entry);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new IOException(Loc.TF("Đã chép xong sang {0} nhưng không xoá được bản cũ {1}. Xoá phần còn lại trong {2} rồi thử lại.", target, entry, source), e);
            }
        }
    }
}
