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
        var existing = Windows.InstalledFolder();
        FolderBox.Text = existing ?? Windows.DefaultFolder;
        MainButton.Content = existing is null ? "Cài đặt" : "Cập nhật";
        Subtitle.Text = Job.Online ? "Trình cài · tải bản mới nhất" : "Trình cài";
        Status.Text = existing is null ? "" : "Đã cài ở máy này. Dữ liệu và mod được giữ nguyên.";
        if (updateFolder is null) return;

        _update = true;
        _waitFor = waitFor;
        FolderBox.Text = updateFolder;
        Subtitle.Text = "Đang cập nhật";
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
        using var dialog = new System.Windows.Forms.FolderBrowserDialog { Description = "Chọn thư mục cài DoDo launcher" };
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
        MainButton.Content = "Huỷ";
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
                if (state.Unpacking) Status.Text = "Đang giải nén...";
                else if (state.Total > 0)
                {
                    if (first < 0) first = state.Received;
                    var speed = (state.Received - first) / Math.Max(clock.Elapsed.TotalSeconds, 0.5);
                    Status.Text = $"Đang tải {state.Received / 1048576.0:0.0} / {state.Total / 1048576.0:0.0} MB"
                        + (speed > 1 ? $" · {speed / 1048576:0.0} MB/s · còn {Math.Ceiling((state.Total - state.Received) / speed):0} giây" : "");
                }
            });
            Status.Text = Job.Online ? "Đang hỏi bản mới nhất..." : "Đang chuẩn bị...";
            await WaitForLauncher();
            await Job.Run(folder, !_update && DesktopBox.IsChecked == true, !_update && MenuBox.IsChecked == true, progress, _cancel.Token);
            _installed = folder;
            Progress.Value = 1;
            Status.Text = "Cài xong.";
            MainButton.Content = "Mở DoDo launcher";
        }
        catch (Exception error)
        {
            Status.Text = _cancel.IsCancellationRequested ? "Đã huỷ. Bấm lại để tải tiếp."
                : error is UnauthorizedAccessException ? "Không ghi được vào thư mục này, hãy chọn thư mục khác."
                : "Lỗi: " + error.Message;
            MainButton.Content = "Thử lại";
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
        catch (Win32Exception) { Status.Text = "Chưa mở được launcher (bạn đã từ chối quyền quản trị?)."; }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Files are being replaced; closing now would leave half an install.
        e.Cancel = _unpacking;
        _cancel?.Cancel();
        base.OnClosing(e);
    }
}
