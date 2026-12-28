namespace DoDoLauncher.Core;

/// <summary>A hotkey stored in ReShade.ini. <paramref name="Single"/> keys take no Ctrl/Shift/Alt.</summary>
public sealed record GameHotkey(string Group, string Label, string Section, string Key, bool Single, string Default)
{
    /// <summary>ReShade writes "vk,ctrl,shift,alt"; the DLSS5 addon writes the bare virtual key.</summary>
    public (int Vk, bool Ctrl, bool Shift, bool Alt) Parse(string? value)
    {
        var p = (value ?? Default).Split(',');
        var vk = int.TryParse(p[0], out var v) && v is > 0 and < 256 ? v : 0;
        bool Flag(int i) => vk != 0 && p.Length > i && p[i] == "1";
        return (vk, Flag(1), Flag(2), Flag(3));
    }

    public string Format(int vk, bool ctrl, bool shift, bool alt)
    {
        if (!Single) return $"{vk},{(ctrl ? 1 : 0)},{(shift ? 1 : 0)},{(alt ? 1 : 0)}";
        if (ctrl || shift || alt) throw new InvalidOperationException($"{Label} chỉ nhận một phím đơn, không kèm Ctrl/Shift/Alt.");
        return vk.ToString();
    }
}

public static class Hotkeys
{
    const string ReShade = "ReShade và filter";
    const string Frame = "DLSS5, frame gen và FPS";
    const string Dlss = Graphics.DlssSection;

    // Defaults are the ones Silver Palace Toolbox writes.
    public static readonly GameHotkey[] All =
    [
        new(ReShade, "Mở bảng ReShade", "INPUT", "KeyOverlay", false, "36,0,0,0"),
        new(ReShade, "Filter kế tiếp", "INPUT", "KeyNextPreset", false, "221,1,0,0"),
        new(ReShade, "Filter trước", "INPUT", "KeyPreviousPreset", false, "219,1,0,0"),
        new(ReShade, "Bật/tắt toàn bộ hiệu ứng", "INPUT", "KeyEffects", false, "0,0,0,0"),
        new(ReShade, "Chụp ảnh", "INPUT", "KeyScreenshot", false, "44,0,0,0"),
        new(ReShade, "Nạp lại shader", "INPUT", "KeyReload", false, "0,0,0,0"),
        new(Frame, "Bật/tắt DLSS5 (NR)", Dlss, "NRToggleKey", true, "117"),
        new(Frame, "Bật/tắt frame gen", Dlss, "NRFrameGenKey", true, "0"),
        new(Frame, "Mở menu ReShade của NR", Dlss, "NRReShadeMenuKey", true, "0"),
        new(Frame, "Hiện/ẩn bảng FPS", "FGStats", "OsdKey", false, "121,1,0,0"),
        new(Frame, "Mở menu bảng FPS", "FGStats", "MenuKey", false, "122,1,0,0"),
    ];
}
