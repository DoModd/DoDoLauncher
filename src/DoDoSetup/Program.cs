using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;

namespace DoDoSetup;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Contains("/uninstall", StringComparer.OrdinalIgnoreCase)) return Uninstall();

        // "/silent /dir=<folder>" installs without a window and without shortcuts.
        if (args.Contains("/silent", StringComparer.OrdinalIgnoreCase))
        {
            var folder = args.FirstOrDefault(a => a.StartsWith("/dir=", StringComparison.OrdinalIgnoreCase))?.Substring(5) ?? Windows.DefaultFolder;
            try
            {
                Job.Run(Path.GetFullPath(folder), false, false, null, CancellationToken.None).GetAwaiter().GetResult();
                return 0;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e.Message);
                return 1;
            }
        }

        string? Value(string name) => args.FirstOrDefault(a => a.StartsWith(name, StringComparison.OrdinalIgnoreCase))?.Substring(name.Length);
        var update = args.Contains("/update", StringComparer.OrdinalIgnoreCase) ? Value("/dir=") : null;
        int.TryParse(Value("/wait="), out var waitFor);
        return new Application().Run(new SetupWindow(update, waitFor));
    }

    static int Uninstall()
    {
        var folder = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!;
        if (MessageBox.Show(Loc.TF("Gỡ DoDo launcher khỏi\n{0}?\n\nThư mục Data và Mods được giữ lại, vì game có thể đang đọc mod từ đó. ", folder) +
                Loc.T("Muốn xoá hẳn, hãy mở launcher và bấm \"Trả mod về thư mục game\" trước."), "DoDo launcher",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return 0;
        if (Installer.IsLauncherRunning())
        {
            MessageBox.Show(Loc.T("Đóng DoDo launcher trước đã."), "DoDo launcher");
            return 1;
        }
        try
        {
            Installer.RemoveFiles(folder);
            Windows.Unregister();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Loc.T("Gỡ chưa xong: ") + e.Message, "DoDo launcher");
            return 1;
        }
        MessageBox.Show(Loc.T("Đã gỡ."), "DoDo launcher");
        // The running uninstaller cannot delete itself; rmdir only takes the folder if nothing is left in it.
        Process.Start(new ProcessStartInfo("cmd.exe",
            $"/c ping 127.0.0.1 -n 3 > nul & del \"{Path.Combine(folder, Windows.Uninstaller)}\" & rmdir \"{folder}\"")
        { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
        return 0;
    }
}
