using System.Text;
using System.Text.RegularExpressions;

namespace DoDoLauncher.Core;

public enum KeyStyle { Unreal, CameraPlus, FreeCam }

/// <summary>One hotkey a mod reads from a text file. <paramref name="Line"/> is the name before '=' in that file.</summary>
public sealed record PanelKey(string Label, string File, string Line, KeyStyle Style, IReadOnlyList<string> Allowed, string? Default)
{
    /// <summary>Camera+ keeps a single "CP1 Key level" record instead of name=value lines.</summary>
    bool IsRecord => Style == KeyStyle.CameraPlus;

    // Latin-1 maps every byte to one char and back, so comments in any encoding survive a rewrite.
    static readonly Encoding Bytes = Encoding.Latin1;

    Regex Setting => new($@"(?m)^([ \t]*{Regex.Escape(Line)}[ \t]*=[ \t]*)([A-Za-z0-9_]*)");
    static readonly Regex Record = new(@"^\s*CP1 (\w+) ([0-3])\s*$");

    /// <summary>The key in the file; the mod's default when the file or line does not exist; null when unknown.</summary>
    public string? Read()
    {
        if (!System.IO.File.Exists(File)) return Default;
        if (TryLoad() is not { } text) return null;
        var match = IsRecord ? Record.Match(text) : Setting.Match(text);
        return match.Success ? match.Groups[IsRecord ? 1 : 2].Value : Default;
    }

    /// <summary>The mod writes the file on first run; only Camera+'s format is simple enough to create here.</summary>
    public bool CanWrite => IsRecord || System.IO.File.Exists(File) && TryLoad() is { } text && Setting.IsMatch(text);

    // The running game may hold the file; the key then shows as unknown.
    string? TryLoad()
    {
        try { return System.IO.File.ReadAllText(File, Bytes); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public void Write(string key)
    {
        if (!Allowed.Contains(key)) throw new InvalidOperationException(Loc.TF("Mod này không nhận phím {0}.", key));
        if (!CanWrite) throw new InvalidOperationException(Loc.T("Chưa có file cấu hình. Vào game một lần để mod tạo file rồi sửa."));
        string text;
        if (IsRecord)
        {
            var match = System.IO.File.Exists(File) ? Record.Match(System.IO.File.ReadAllText(File, Bytes)) : Match.Empty;
            text = $"CP1 {key} {(match.Success ? match.Groups[2].Value : "0")}";
            Directory.CreateDirectory(Path.GetDirectoryName(File)!);
        }
        else text = Setting.Replace(System.IO.File.ReadAllText(File, Bytes), m => m.Groups[1].Value + key, 1);
        System.IO.File.WriteAllText(File, text, Bytes);
    }
}

public static class PanelKeys
{
    static readonly string[] FunctionKeys = [.. Enumerable.Range(1, 12).Select(i => "F" + i)];
    static readonly string[] Digits = ["Zero", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine"];
    static readonly string[] Navigation = ["Home", "Insert", "End", "PageUp", "PageDown", "Delete"];
    static readonly string[] Punctuation = ["LeftBracket", "RightBracket", "Semicolon", "Comma", "Period", "Slash", "Backslash"];
    static IEnumerable<string> Letters(string set = "ABCDEFGHIJKLMNOPQRSTUVWXYZ") => set.Select(c => c.ToString());

    static readonly string[] Unreal = [.. FunctionKeys, .. Navigation, .. Punctuation, "Apostrophe", "Tilde", "Hyphen", "Equals", .. Digits, .. Letters()];
    static readonly string[] Snow = [.. FunctionKeys, .. Navigation, .. Punctuation, .. Digits, .. Letters()];
    // Camera+'s own list: F6 is its camera mode and A, D, S, W move the character.
    static readonly string[] CameraPlus =
    [
        "Home", "Insert", "End", "PageUp", "PageDown", "Delete", "Pause", .. Punctuation, "Hyphen", "Equals",
        .. FunctionKeys.Where(k => k != "F6"), .. Enumerable.Range(0, 10).Select(i => "NumPad" + i), .. Letters("BCEFGHIJKLMNOPQRTUVXYZ"),
    ];
    static readonly string[] FreeCam =
    [
        .. FunctionKeys, "SPACE", "TAB", "ENTER", "INSERT", "DELETE", "HOME", "END", "PGUP", "PGDN",
        .. Enumerable.Range(0, 10).Select(i => "NUMPAD" + i), .. Letters(), .. Enumerable.Range(0, 10).Select(i => i.ToString()),
    ];

    /// <summary>Editable keys of a mod, recognised by the scripts it ships. Empty for mods whose key is built into the blueprint.</summary>
    public static IReadOnlyList<PanelKey> For(ModReport report, string gameRoot)
    {
        var saved = Path.Combine(gameRoot, "SilverPalace", "Saved");
        bool Ships(string text) => report.Assets.Any(a => a.Contains(text, StringComparison.OrdinalIgnoreCase));

        if (Ships("OSnow_Menu.luac"))
            return [new(Loc.T("Mở bảng Snow"), Path.Combine(saved, "OSnow_Config.txt"), "key_menu", KeyStyle.Unreal, Snow, "Zero")];
        if (Ships("DragoHorse_") && Ships("Bureau/CameraUnlock.txt"))
            return [new(Loc.T("Mở bảng Camera+"), Path.Combine(saved, "DragoHorse_CameraPlusControls.txt"), "", KeyStyle.CameraPlus, CameraPlus, "Home")];
        if (Ships("UMG_Common_BottomPlayerInfo.luac"))
        {
            var file = Path.Combine(saved, "HUDMenu", "settings.txt");
            return
            [
                new(Loc.T("Mở bảng HUD"), file, "open_key", KeyStyle.Unreal, Unreal, null),
                new(Loc.T("Ẩn HUD"), file, "hide_key", KeyStyle.Unreal, Unreal, null),
            ];
        }
        return [];
    }

    public static IReadOnlyList<PanelKey> ForFreeCam(string win64)
    {
        var file = Path.Combine(win64, "ue4ss", "Mods", "FreeCamDither", "freecam.ini");
        if (!File.Exists(file)) return [];
        return
        [
            new(Loc.T("Bật/tắt FreeCam"), file, "key_toggle", KeyStyle.FreeCam, FreeCam, null),
            new(Loc.T("Làm mờ vật thể"), file, "key_dither", KeyStyle.FreeCam, FreeCam, null),
            new(Loc.T("Khoá camera"), file, "key_lock", KeyStyle.FreeCam, FreeCam, null),
        ];
    }

    /// <summary>Keys a mod's own readme mentions, for panels whose key cannot be edited from outside.</summary>
    public static IReadOnlyList<string> FromReadme(string folder)
    {
        if (!Directory.Exists(folder)) return [];
        return Directory.EnumerateFiles(folder, "README*", SearchOption.AllDirectories)
            .Where(f => new FileInfo(f).Length < 200_000)
            .SelectMany(f => File.ReadLines(f))
            .Where(line => Regex.IsMatch(line, @"(?i)\b(press|toggle|hotkey|key|panel|menu)\b|按|键"))
            .SelectMany(line => Regex.Matches(line, @"(?<![A-Za-z0-9])(F1[0-2]|F[1-9]|Home|Insert)(?![A-Za-z0-9])").Select(m => m.Value))
            .Distinct().Take(3).ToList();
    }
}
