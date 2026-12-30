// The installer follows the Windows display language; there is no setting to save.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace DoDoSetup;

internal static class Loc
{
    private static readonly bool En = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en";

    public static string T(string vi) => En && Plain.TryGetValue(vi, out var en) ? en : vi;

    public static string TF(string pattern, params object[] args)
    {
        var p = En && Interp.TryGetValue(pattern, out var en) ? en : pattern;
        try { return string.Format(En ? CultureInfo.InvariantCulture : CultureInfo.CurrentCulture, p, args); }
        catch (FormatException)
        {
            var s = p;
            for (var i = 0; i < args.Length; i++) s = s.Replace("{" + i + "}", args[i]?.ToString() ?? "");
            return s;
        }
    }

    private static readonly Dictionary<string, string> Plain = new()
    {
        ["release.json thiếu thông tin."] = "release.json is missing information.",
        ["Mạng đứt quá nhiều lần: "] = "Network dropped too many times: ",
        ["Tải không trọn file sau nhiều lần thử."] = "Download kept coming up short after several tries.",
        ["Chỉ tải qua HTTPS: "] = "HTTPS only: ",
        ["Gói cài có đường dẫn lạ: "] = "Package contains an unexpected path: ",
        ["Gói cài không có "] = "Package is missing ",
        ["Chọn một thư mục, không chọn cả ổ đĩa."] = "Choose a folder, not a whole drive.",
        ["DoDo launcher đang mở. Đóng nó rồi thử lại."] = "DoDo Launcher is open. Close it and try again.",
        ["File tải về sai SHA-256, bấm Thử lại."] = "Downloaded file failed the SHA-256 check. Click Retry.",
        ["Trình cài này không kèm gói cài."] = "This installer has no embedded package.",
        ["Muốn xoá hẳn, hãy mở launcher và bấm \"Trả mod về thư mục game\" trước."] = "To remove it completely, open the launcher and click \"Return mods to the game folder\" first.",
        ["Đóng DoDo launcher trước đã."] = "Close DoDo Launcher first.",
        ["Gỡ chưa xong: "] = "Uninstall incomplete: ",
        ["Đã gỡ."] = "Removed.",
        ["Cài đặt"] = "Install",
        ["Cập nhật"] = "Update",
        ["Trình cài · tải bản mới nhất"] = "Installer · downloads the latest version",
        ["Trình cài"] = "Installer",
        ["Đã cài ở máy này. Dữ liệu và mod được giữ nguyên."] = "Already installed on this PC. Your data and mods are kept.",
        ["Đang cập nhật"] = "Updating",
        ["Chọn thư mục cài DoDo launcher"] = "Choose where to install DoDo Launcher",
        ["Huỷ"] = "Cancel",
        ["Đang giải nén..."] = "Extracting...",
        ["Đang hỏi bản mới nhất..."] = "Checking for the latest version...",
        ["Đang chuẩn bị..."] = "Preparing...",
        ["Cài xong."] = "Installed.",
        ["Mở DoDo launcher"] = "Open DoDo Launcher",
        ["Đã huỷ. Bấm lại để tải tiếp."] = "Cancelled. Click again to continue the download.",
        ["Không ghi được vào thư mục này, hãy chọn thư mục khác."] = "Can't write to this folder. Please choose another one.",
        ["Lỗi: "] = "Error: ",
        ["Thử lại"] = "Retry",
        ["Chưa mở được launcher (bạn đã từ chối quyền quản trị?)."] = "Couldn't open the launcher (did you decline administrator rights?).",
        ["Cài DoDo launcher"] = "Install DoDo Launcher",
        ["Cài vào"] = "Install to",
        ["Chọn..."] = "Browse...",
        ["Tạo lối tắt ngoài màn hình"] = "Create a desktop shortcut",
        ["Thêm vào menu Start"] = "Add to the Start menu",
    };

    private static readonly Dictionary<string, string> Interp = new()
    {
        ["Gỡ DoDo launcher khỏi\n{0}?\n\nThư mục Data và Mods được giữ lại, vì game có thể đang đọc mod từ đó. "] = "Remove DoDo Launcher from\n{0}?\n\nThe Data and Mods folders are kept, because the game may be reading mods from them. ",
        ["Đang tải {0:0.0} / {1:0.0} MB"] = "Downloading {0:0.0} / {1:0.0} MB",
        [" · {0:0.0} MB/s · còn {1:0} giây"] = " · {0:0.0} MB/s · {1:0}s left",
    };
}
