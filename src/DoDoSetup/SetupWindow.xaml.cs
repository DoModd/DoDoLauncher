using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace DoDoSetup;

public partial class SetupWindow : Window
{
    CancellationTokenSource? _cancel;
    bool _unpacking;
    string? _installed;

    /// <summary>Set when the launcher started this installer to replace itself.</summary>
    readonly bool _update;
    readonly int _waitFor;

    public SetupWindow(string? updateFolder = null, int waitFor = 0)
    {
        InitializeComponent();
        Title = Loc.T("Cài DoDo launcher");
        InstallLabel.Text = Loc.T("Cài vào");
        BrowseButton.Content = Loc.T("Chọn...");
        DesktopBox.Content = Loc.T("Tạo lối tắt ngoài màn hình");
        MenuBox.Content = Loc.T("Thêm vào menu Start");
        var existing = Windows.InstalledFolder();
        FolderBox.Text = existing ?? Windows.DefaultFolder;
        MainButton.Content = existing is null ? Loc.T("Cài đặt") : Loc.T("Cập nhật");
        Subtitle.Text = Job.Online ? Loc.T("Trình cài · tải bản mới nhất") : Loc.T("Trình cài");
        Status.Text = existing is null ? "" : Loc.T("Đã cài ở máy này. Dữ liệu và mod được giữ nguyên.");
        if (updateFolder is null) return;

        _update = true;
        _waitFor = waitFor;
        FolderBox.Text = updateFolder;
        Subtitle.Text = Loc.T("Đang cập nhật");
        Options.Visibility = Visibility.Collapsed;
        Loaded += (_, _) => OnMain(this, new RoutedEventArgs());
    }

    async Task WaitForLauncher()
    {
        if (_waitFor == 0) return;
        try
        {
            using var launcher = Process.GetProcessById(_waitFor);
            await Task.Run(() => launcher.WaitForExit(20000));
        }
        catch (ArgumentException)
        {
            // Already gone.
        }
    }

    void OnBrowse(object sender, RoutedEventArgs e)
    {
        using var dialog = new System.Windows.Forms.FolderBrowserDialog { Description = Loc.T("Chọn thư mục cài DoDo launcher") };
        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
        var folder = dialog.SelectedPath;
        // Never spreads files over a folder that already holds other things.
        if (Directory.EnumerateFileSystemEntries(folder).Any() && !File.Exists(Path.Combine(folder, Installer.AppExe)))
            folder = Path.Combine(folder, "DoDoLauncher");
        FolderBox.Text = folder;
    }

    async void OnMain(object sender, RoutedEventArgs e)
    {
        if (_installed is not null)
        {
            Launch();
            return;
        }
        if (_cancel is not null)
        {
            _cancel.Cancel();
            return;
        }
        _cancel = new CancellationTokenSource();
        Options.IsEnabled = false;
        Progress.Visibility = Visibility.Visible;
        Progress.Value = 0;
        MainButton.Content = Loc.T("Huỷ");
        try
        {
            var folder = Path.GetFullPath(FolderBox.Text.Trim());
            var clock = Stopwatch.StartNew();
            long first = -1;
            var progress = new Progress<JobState>(state =>
            {
                // Reports are posted, so the last ones can arrive after the job has finished.
                if (_installed is not null || _cancel is null) return;
                Progress.Value = state.Fraction;
                _unpacking = state.Unpacking;
                MainButton.IsEnabled = !state.Unpacking;
                if (state.Unpacking) Status.Text = Loc.T("Đang giải nén...");
                else if (state.Total > 0)
                {
                    if (first < 0) first = state.Received;
                    var speed = (state.Received - first) / Math.Max(clock.Elapsed.TotalSeconds, 0.5);
                    Status.Text = Loc.TF("Đang tải {0:0.0} / {1:0.0} MB", state.Received / 1048576.0, state.Total / 1048576.0)
                        + (speed > 1 ? Loc.TF(" · {0:0.0} MB/s · còn {1:0} giây", speed / 1048576, Math.Ceiling((state.Total - state.Received) / speed)) : "");
                }
            });
            Status.Text = Job.Online ? Loc.T("Đang hỏi bản mới nhất...") : Loc.T("Đang chuẩn bị...");
            await WaitForLauncher();
            await Job.Run(folder, !_update && DesktopBox.IsChecked == true, !_update && MenuBox.IsChecked == true, progress, _cancel.Token);
            _installed = folder;
            Progress.Value = 1;
            Status.Text = Loc.T("Cài xong.");
            MainButton.Content = Loc.T("Mở DoDo launcher");
        }
        catch (Exception error)
        {
            Status.Text = _cancel.IsCancellationRequested ? Loc.T("Đã huỷ. Bấm lại để tải tiếp.")
                : error is UnauthorizedAccessException ? Loc.T("Không ghi được vào thư mục này, hãy chọn thư mục khác.")
                : Loc.T("Lỗi: ") + error.Message;
            MainButton.Content = Loc.T("Thử lại");
            Options.IsEnabled = true;
        }
        finally
        {
            _cancel.Dispose();
            _cancel = null;
            _unpacking = false;
            MainButton.IsEnabled = true;
        }
        // Only once nothing blocks the window from closing.
        if (_update && _installed is not null) Launch();
    }

    void Launch()
    {
        try
        {
            // UseShellExecute lets Windows show the administrator prompt the launcher asks for.
            Process.Start(new ProcessStartInfo(Path.Combine(_installed!, Installer.AppExe)) { UseShellExecute = true, WorkingDirectory = _installed });
            Close();
        }
        catch (Win32Exception) { Status.Text = Loc.T("Chưa mở được launcher (bạn đã từ chối quyền quản trị?)."); }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Files are being replaced; closing now would leave half an install.
        e.Cancel = _unpacking;
        _cancel?.Cancel();
        base.OnClosing(e);
    }
}
