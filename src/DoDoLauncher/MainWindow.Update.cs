using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using DoDoLauncher.Core;

namespace DoDoLauncher;

public partial class MainWindow
{
    bool _updating;
    LauncherRelease? _newRelease;
    DispatcherTimer? _updateTimer;
    DateTime _updateChecked;

    /// <summary>At startup this asks right away; later finds only light up the notice, without interrupting.</summary>
    async Task CheckLauncherUpdateAsync(bool asked)
    {
        var current = SelfUpdate.Format(SelfUpdate.Current);
        if (SelfUpdate.ReleaseUrl.Length == 0)
        {
            VersionText.Text = Loc.TF("Bản {0}. Bản build này không có nơi để cập nhật.", current);
            return;
        }
        WatchLauncherUpdates();
        if (_updating) return;
        _updating = true;
        try
        {
            if (await FindLauncherUpdateAsync() is not { } release)
            {
                if (asked) Log(Loc.T("DoDo launcher đang là bản mới nhất."));
                return;
            }
            await InstallLauncherUpdateAsync(release);
        }
        catch (Exception e) { Log(Loc.T("Không cập nhật được launcher: ") + e.Message); }
        finally { _updating = false; }
    }

    void WatchLauncherUpdates()
    {
        if (_updateTimer is not null) return;
        _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(30) };
        _updateTimer.Tick += async (_, _) => await NoticeLauncherUpdateAsync();
        _updateTimer.Start();
        // Coming back to the window is when a notice is most likely to be seen.
        Activated += async (_, _) =>
        {
            if (DateTime.UtcNow - _updateChecked > TimeSpan.FromMinutes(5)) await NoticeLauncherUpdateAsync();
        };
    }

    async Task NoticeLauncherUpdateAsync()
    {
        if (_updating) return;
        try { await FindLauncherUpdateAsync(); }
        catch (Exception e) { Log(Loc.T("Chưa kiểm tra được bản mới: ") + e.Message); }
    }

    async Task<LauncherRelease?> FindLauncherUpdateAsync()
    {
        _updateChecked = DateTime.UtcNow;
        var release = await SelfUpdate.Check();
        var current = SelfUpdate.Format(SelfUpdate.Current);
        VersionText.Text = release is null ? Loc.T("Bản ") + current : Loc.TF("Bản {0} · có bản mới {1}", current, SelfUpdate.Format(release.Version));
        UpdateNotice.Visibility = release is null ? Visibility.Collapsed : Visibility.Visible;
        if (release is null) return null;

        UpdateNoticeText.Text = Loc.TF("Có bản mới {0}", SelfUpdate.Format(release.Version));
        if (_newRelease?.Version != release.Version)
        {
            Log(Loc.TF("Có DoDo launcher bản mới {0}.", SelfUpdate.Format(release.Version)));
            if (!IsActive) FlashTaskbar();
        }
        return _newRelease = release;
    }

    async Task InstallLauncherUpdateAsync(LauncherRelease release)
    {
        if (!Confirm(Loc.TF("Có DoDo launcher bản {0} (đang dùng {1}). Cập nhật ngay?\n\nMod và cài đặt được giữ nguyên.", SelfUpdate.Format(release.Version), SelfUpdate.Format(SelfUpdate.Current)))) return;
        if (GamePaths.IsGameRunning()) throw new InvalidOperationException(Loc.T("Đang chạy game, thoát game rồi cập nhật."));
        UpdateNotice.IsEnabled = false;
        UpdateNoticeText.Text = Loc.T("Đang tải bản mới...");
        try
        {
            await SelfUpdate.StartUpdate(release, Path.GetDirectoryName(Environment.ProcessPath)!);
            Close();
        }
        finally
        {
            UpdateNotice.IsEnabled = true;
            UpdateNoticeText.Text = Loc.TF("Có bản mới {0}", SelfUpdate.Format(release.Version));
        }
    }

    async void OnUpdateNotice(object sender, RoutedEventArgs e)
    {
        if (_updating || _newRelease is not { } release) return;
        _updating = true;
        try { await InstallLauncherUpdateAsync(release); }
        catch (Exception error) { Log(Loc.T("Không cập nhật được launcher: ") + error.Message); }
        finally { _updating = false; }
    }

    async void OnCheckUpdate(object sender, RoutedEventArgs e) => await CheckLauncherUpdateAsync(true);

    [StructLayout(LayoutKind.Sequential)]
    struct FlashInfo
    {
        public uint Size;
        public IntPtr Window;
        public uint Flags, Count, Timeout;
    }

    [DllImport("user32.dll")] static extern bool FlashWindowEx(ref FlashInfo info);

    void FlashTaskbar()
    {
        const uint FLASHW_TRAY = 0x2, FLASHW_TIMERNOFG = 0xC;
        var info = new FlashInfo
        {
            Size = (uint)Marshal.SizeOf<FlashInfo>(), Window = new WindowInteropHelper(this).Handle,
            Flags = FLASHW_TRAY | FLASHW_TIMERNOFG,
        };
        FlashWindowEx(ref info);
    }
}