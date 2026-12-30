using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace DoDoLauncher.Core;

public sealed record ViFile(string Name, string Url, string Sha256);
public sealed record ViManifest(string AppVersion, string AppUrl, string AppSha256, string AppNotes,
    string Version, string GameVersion, string Notes, List<ViFile> Files);

/// <summary>
/// Installs and updates the SilverPalaceTools Vietnamese translation. The pak itself is built by the
/// installed SilverPalaceTools app; this class only feeds it data and places the result.
/// </summary>
public sealed class VietHoa(GamePaths game, AppPaths app, string localAppData)
{
    const string ManifestUrl = "https://assets.silverpalacetools.com/vi-tools/manifest.json";
    const string PakName = "pakchunk99999-ViMod-WindowsClient_99_P.pak";

    public string ToolExe => Path.Combine(localAppData, "Programs", "SilverPalaceTools Viet Hoa", "silverpalace-vi-tools.exe");
    string ToolHome => Path.Combine(localAppData, "SilverPalaceViTools");
    public string DataDir => Path.Combine(ToolHome, "data");
    string RecordPath => Path.Combine(game.Root, "SilverPalace", ".vi_mod_installed.json");

    /// <summary>Hotfix version the game's own launcher last reported, from its hesdk_monitor_meta.json; null if not found.</summary>
    public static string? GameVersion(string gameRoot)
    {
        if (Path.GetDirectoryName(gameRoot.TrimEnd('\\', '/')) is not { } launcher || !Directory.Exists(launcher)) return null;
        var meta = Directory.EnumerateDirectories(launcher)
            .Select(folder => Path.Combine(folder, "hesdk_monitor_meta.json"))
            .Where(File.Exists)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
        if (meta is null) return null;
        var match = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(meta), "\"gameHotfixVersion\"\\s*:\\s*\"([0-9.]+)\"");
        return match.Success ? match.Groups[1].Value : null;
    }

    public string? InstalledVersion => File.Exists(RecordPath)
        ? JsonNode.Parse(File.ReadAllText(RecordPath))?["translation_version"]?.GetValue<string>()
        : null;

    public static ViManifest ParseManifest(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var appNode = doc.RootElement.GetProperty("app");
        var t = doc.RootElement.GetProperty("translation");
        static string S(JsonElement e, string name) => e.GetProperty(name).GetString() ?? "";
        return new ViManifest(
            S(appNode, "version"), S(appNode, "url"), S(appNode, "sha256"), S(appNode, "notes"),
            S(t, "version"), S(t, "game_version"), S(t, "notes"),
            t.GetProperty("files").EnumerateArray().Select(f => new ViFile(S(f, "name"), S(f, "url"), S(f, "sha256"))).ToList());
    }

    public static async Task<ViManifest> FetchManifest() =>
        ParseManifest(await GameBanana.GetString($"{ManifestUrl}?t={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}"));

    public static string? ToolVersion()
    {
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var uninstall = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            foreach (var name in uninstall?.GetSubKeyNames() ?? [])
            {
                using var key = uninstall!.OpenSubKey(name);
                if (key?.GetValue("DisplayName") is string display && display.Contains("SilverPalaceTools", StringComparison.OrdinalIgnoreCase))
                    return key.GetValue("DisplayVersion") as string;
            }
        }
        return null;
    }

    static async Task<byte[]> Fetch(string url, string sha256)
    {
        var uri = new Uri(url);
        if (uri.Scheme != "https" || uri.Host != "assets.silverpalacetools.com")
            throw new InvalidDataException(Loc.T("Link tải lạ: ") + url);
        if (sha256.Length != 64 || !sha256.All(char.IsAsciiHexDigit)) throw new InvalidDataException($"Sai SHA-256: {url}");
        // Resumed downloads: a single request often dies part way on a poor connection. Named after the
        // hash, so a later try continues it and never continues a different file.
        var part = Path.Combine(Path.GetTempPath(), $"dodo-vi-{sha256.ToLowerInvariant()}.part");
        await GameBanana.Fetch(uri, part, label: Path.GetFileName(uri.AbsolutePath));
        var bytes = await File.ReadAllBytesAsync(part);
        File.Delete(part);
        if (!Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)).Equals(sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Sai SHA-256: {url}");
        return bytes;
    }

    /// <summary>The installer shipped in the "VietHoa" folder beside the launcher, or null.</summary>
    public static string? BundledSetup(string? processPath)
    {
        var folder = Path.Combine(Path.GetDirectoryName(processPath) ?? "", "VietHoa");
        static Version Stamped(string file) =>
            Version.TryParse(FileVersionInfo.GetVersionInfo(file).ProductVersion?.Trim(), out var version) ? version : new Version();
        // Updates used to leave the older installers behind.
        return Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.exe").OrderByDescending(Stamped).FirstOrDefault() : null;
    }

    /// <summary>An empty temp folder with an unguessable name; earlier ones of the same kind are cleared.</summary>
    internal static string FreshFolder(string prefix)
    {
        foreach (var old in Directory.EnumerateDirectories(Path.GetTempPath(), prefix + "*"))
        {
            try { Directory.Delete(old, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"))).FullName;
    }

    /// <summary>Runs the app's Inno Setup installer without its wizard, and with it when that fails.</summary>
    public static async Task RunSetup(string setup)
    {
        static async Task<int> Run(string file, string arguments)
        {
            using var process = Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = true })!;
            await process.WaitForExitAsync();
            return process.ExitCode;
        }
        if (await Run(setup, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART") == 0) return;
        // The wizard shows what the silent run could not.
        var code = await Run(setup, "");
        if (code != 0) throw new InvalidOperationException(Loc.T("Bộ cài app Việt hóa lỗi, mã ") + code);
    }

    public static bool IsNewer(string? latest, string? installed) =>
        Version.TryParse(latest, out var a) && Version.TryParse(installed, out var b) && a > b;

    /// <summary>
    /// Downloads the newest installer of the translation app. The manifest's app link is the bare exe;
    /// the installer is the file the app fetches to update itself. No hash is published for it, so the
    /// version stamped inside the file is checked instead. The returned stream keeps the file (its
    /// <see cref="FileStream.Name"/>) from being replaced; dispose it once the installer has started.
    /// </summary>
    public static async Task<FileStream> DownloadTool(ViManifest manifest)
    {
        if (!Version.TryParse(manifest.AppVersion, out _)) throw new InvalidDataException(Loc.T("Phiên bản lạ: ") + manifest.AppVersion);
        var name = $"SilverPalaceTools-VietHoa-Setup-{manifest.AppVersion}.exe";
        var folder = FreshFolder("dodo-vi-setup-");
        var path = Path.Combine(folder, name);
        FileStream? held = null;
        try
        {
            await GameBanana.Fetch(new Uri("https://assets.silverpalacetools.com/vi-tools/" + name), path);
            held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var info = FileVersionInfo.GetVersionInfo(path);
            if (info.ProductName?.StartsWith("SilverPalaceTools", StringComparison.Ordinal) != true
                || info.ProductVersion?.Trim() != manifest.AppVersion)
                throw new InvalidDataException(Loc.T("File tải về không phải bộ cài app Việt hóa ") + manifest.AppVersion);
            return held;
        }
        catch
        {
            held?.Dispose();
            Directory.Delete(folder, true);
            throw;
        }
    }

    /// <summary>Downloads every data file first, then swaps them in, keeping the previous ones.</summary>
    public async Task DownloadData(ViManifest manifest, IProgress<string>? progress = null)
    {
        var downloaded = new List<(string Name, byte[] Bytes)>();
        foreach (var file in manifest.Files)
        {
            if (file.Name != Path.GetFileName(file.Name) || file.Name.Length == 0)
                throw new InvalidDataException(Loc.T("Tên file lạ: ") + file.Name);
            var current = Path.Combine(DataDir, file.Name);
            if (File.Exists(current) && Files.Sha256(current).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase)) continue;
            progress?.Report(Loc.T("Đang tải ") + file.Name);
            downloaded.Add((file.Name, await Fetch(file.Url, file.Sha256)));
        }

        Directory.CreateDirectory(DataDir);
        var backup = Path.Combine(app.Data, "vi-backup");
        Directory.CreateDirectory(backup);
        foreach (var (name, bytes) in downloaded)
        {
            var target = Path.Combine(DataDir, name);
            if (File.Exists(target)) File.Copy(target, Path.Combine(backup, name), true);
            await File.WriteAllBytesAsync(target, bytes);
        }
    }

    /// <summary>
    /// Runs the tool's headless build. It deletes everything inside the output folder before writing,
    /// so the output is always a folder created here, never a data or game folder.
    /// </summary>
    public async Task<string> Build(bool gameFonts, string uidFooter)
    {
        if (!File.Exists(ToolExe)) throw new FileNotFoundException(Loc.T("Chưa cài SilverPalaceTools Việt Hóa."), ToolExe);
        var output = Path.Combine(Path.GetTempPath(), "dodo-vi-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(output);

        var start = new ProcessStartInfo(ToolExe)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        start.ArgumentList.Add("--build-mod");
        start.ArgumentList.Add(output);
        if (gameFonts) start.ArgumentList.Add("--with-game-fonts");
        if (uidFooter.Length > 0) start.ArgumentList.Add("--hide-uid-footer=" + uidFooter);
        start.Environment["SPVI_NO_GAME_LAUNCH"] = "1";

        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            process.Kill();
            throw new TimeoutException(Loc.T("Dựng bản Việt hóa quá 3 phút."));
        }

        var log = await stdout + await stderr;
        if (!log.Contains("BUILT_MOD ") || log.Contains("BUILD_MOD_FAILED")
            || !File.Exists(Path.Combine(output, "SilverPalace", "Binaries", "Win64", PakName)))
        {
            Directory.Delete(output, true);
            throw new InvalidOperationException(Loc.T("Dựng bản Việt hóa lỗi: ") + log.Trim().Split('\n').LastOrDefault());
        }
        if (gameFonts && WantsCustomFont() && !log.Contains("GAME_FONT "))
        {
            Directory.Delete(output, true);
            throw new InvalidOperationException(Loc.T("Bản dựng không có font đã chọn, chưa cài. Thử font khác."));
        }
        return output;
    }

    /// <summary>Copies a built output into the game and writes the record the translation app itself reads.</summary>
    public void Install(string buildOutput, string translationVersion)
    {
        var manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(buildOutput, "mod_manifest.json")))!;
        var relative = new[] { $"SilverPalace/Binaries/Win64/{PakName}", "SilverPalace/Binaries/Win64/xinput1_4.dll" };
        var known = ReadInstalled();

        foreach (var rel in relative)
        {
            var source = Path.Combine(buildOutput, rel);
            var target = Path.Combine(game.Root, rel);
            if (!File.Exists(source)) throw new FileNotFoundException(Loc.T("Bản dựng thiếu file."), source);
            if (File.Exists(target) && rel.EndsWith(".dll") && Files.Sha256(target) != Files.Sha256(source)
                && !known.Any(k => k.Path == rel && k.Sha256 == Files.Sha256(target)))
                throw new IOException(Loc.TF("{0} là của chương trình khác, không ghi đè.", target));
        }

        var installed = new JsonArray();
        foreach (var rel in relative)
        {
            var source = Path.Combine(buildOutput, rel);
            var target = Path.Combine(game.Root, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target, true);
            installed.Add(new JsonObject
            {
                ["rel_path"] = rel,
                ["size_bytes"] = new FileInfo(target).Length,
                ["sha256"] = Files.Sha256(target),
                ["backup_rel_path"] = null,
            });
        }

        var record = new JsonObject
        {
            ["schema_version"] = 4,
            ["mod_name"] = "silverpalace-vi-l10n",
            ["game_version"] = manifest["game_version"]?.DeepClone(),
            ["patch_version"] = manifest["patch_version"]?.DeepClone(),
            ["target_lang"] = "en",
            ["total_strings"] = manifest["total_strings"]?.DeepClone(),
            ["installed_at_utc"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            ["installed_files"] = installed,
            ["translation_version"] = translationVersion,
        };
        File.WriteAllText(RecordPath, record.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    List<(string Path, string Sha256)> ReadInstalled() => File.Exists(RecordPath)
        ? JsonNode.Parse(File.ReadAllText(RecordPath))!["installed_files"]!.AsArray()
            .Select(f => (f!["rel_path"]!.GetValue<string>(), f["sha256"]!.GetValue<string>())).ToList()
        : [];

    public List<string> Uninstall()
    {
        if (!File.Exists(RecordPath)) throw new InvalidOperationException(Loc.T("Chưa cài bản Việt hóa."));
        var skipped = new List<string>();
        var root = Path.GetFullPath(game.Root) + Path.DirectorySeparatorChar;
        foreach (var (relative, sha) in ReadInstalled())
        {
            var target = Path.GetFullPath(Path.Combine(game.Root, relative));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(target)) continue;
            if (Files.Sha256(target) == sha) File.Delete(target);
            else skipped.Add(target);
        }
        File.Delete(RecordPath);
        return skipped;
    }

    /// <summary>Keeps the translation app's own "current version" in step with what was installed here.</summary>
    public void StampToolConfig(ViManifest manifest)
    {
        var path = Path.Combine(ToolHome, "config.json");
        if (!File.Exists(path) || JsonNode.Parse(File.ReadAllText(path)) is not { } config || config["update"] is not JsonObject update) return;
        update["translation_version"] = manifest.Version;
        update["translation_game_version"] = manifest.GameVersion;
        if (config["game_font"] is { } fonts) config["game_font_installed"] = fonts.DeepClone();
        File.WriteAllText(path, config.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    public bool ToolReplacesInGameUid()
    {
        var path = Path.Combine(ToolHome, "config.json");
        return File.Exists(path) && JsonNode.Parse(File.ReadAllText(path))?["uid_replace"]?.GetValue<bool>() == true;
    }

    public string ConfigPath => Path.Combine(ToolHome, "config.json");

    JsonObject ReadConfig() => File.Exists(ConfigPath) && JsonNode.Parse(File.ReadAllText(ConfigPath)) is JsonObject config
        ? config
        : throw new FileNotFoundException(Loc.T("Chưa có config.json của app Việt hóa. Mở app đó một lần trước."), ConfigPath);

    void WriteConfig(JsonObject config) =>
        File.WriteAllText(ConfigPath, config.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

    public (FontChoice Default, FontChoice Serif, int SizePercent) ReadFonts()
    {
        var fonts = ReadConfig()["game_font"];
        return (FontChoice.FromJson(fonts?["default"]), FontChoice.FromJson(fonts?["serif"]),
            fonts?["size_pct"]?.GetValue<int>() ?? 100);
    }

    public void SetFonts(FontChoice normal, FontChoice serif, int sizePercent)
    {
        var config = ReadConfig();
        // A non-zero weight makes the headless build leave the fonts out without saying so.
        config["game_font"] = new JsonObject
        {
            ["default"] = normal.ToJson(), ["serif"] = serif.ToJson(),
            ["size_pct"] = Math.Clamp(sizePercent, 80, 130), ["weight"] = 0,
        };
        WriteConfig(config);
    }

    public bool WantsCustomFont()
    {
        if (!File.Exists(ConfigPath)) return false;
        var (normal, serif, _) = ReadFonts();
        return normal.Kind != "stock" || serif.Kind != "stock";
    }

    public string UidFooterFromTool()
    {
        var path = Path.Combine(ToolHome, "config.json");
        return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path))?["uid_footer_installed"]?.GetValue<string>() ?? "" : "";
    }
}
