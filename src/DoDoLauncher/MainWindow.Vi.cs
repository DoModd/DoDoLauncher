using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using DoDoLauncher.Core;

namespace DoDoLauncher;

public partial class MainWindow
{
    DispatcherTimer? _viWatch;
    bool _viToolSeen;
    bool _viInstalling;
    string? _viDeclined;
    DateTime _viGameChecked;
    DateTime _viAppChecked;
    bool _viSetupStarted;
    WindowVeil? _viVeil;

    void InitViTool()
    {
        LogPanel.IsVisibleChanged += (_, _) =>
            // The embedded window is drawn above WPF content, so it has to make room for the log.
            ViPage.Margin = new Thickness(0, 0, 0, LogPanel.IsVisible ? LogPanel.Height + 4 : 0);
        Closing += (_, _) =>
        {
            ViHost.CloseTool();
            _viVeil?.Dispose();
        };
    }

    string ViProcess => Path.GetFileNameWithoutExtension(_vi.ToolExe);

    /// <summary>First visit to the tab: open the app, then keep adopting it, including after it updates itself.</summary>
    void ShowViTool()
    {
        EnsureViWatcher();
        if (!_viSetupStarted)
        {
            _viSetupStarted = true;
            _ = SetupViAsync();
        }
        else
        {
            if (_settings.ViAutoUpdate && DateTime.UtcNow - _viAppChecked > TimeSpan.FromMinutes(5)) _ = RefreshViAppAsync();
            // The app stays open while the tab is not shown, but may have been closed or never started.
            Guard(StartViTool);
        }
        ShowVi();
        Guard(WatchViTool);
    }

    /// <summary>
    /// Hides the app's window from the moment it appears and moves it into the launcher, wherever it was
    /// started from: the tab, an update, or the installer opening it when it finishes.
    /// </summary>
    void EnsureViWatcher()
    {
        if (_viWatch is not null) return;
        _viVeil = new WindowVeil(ViProcess, () => !ViHost.HasTool);
        _viWatch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _viWatch.Tick += (_, _) => Guard(WatchViTool);
        _viWatch.Start();
    }

    /// <summary>Installs the app that came with the launcher when this PC does not have it, then opens it.</summary>
    async Task SetupViAsync()
    {
        if (!File.Exists(_vi.ToolExe) && VietHoa.BundledSetup(Environment.ProcessPath) is { } setup)
            await RunViSetupAsync(setup);
        // Before the app starts, so it never finds itself outdated and runs its own updater.
        if (_settings.ViAutoUpdate) await RefreshViAppAsync();
        Guard(StartViTool);
    }

    async Task RefreshViAppAsync()
    {
        _viAppChecked = DateTime.UtcNow;
        try
        {
            _viManifest = await VietHoa.FetchManifest();
            ShowVi();
            await UpdateViAppAsync(_viManifest);
        }
        catch (Exception e) { Log(Loc.T("Không cập nhật được app Việt hóa: ") + e.Message); }
    }

    async Task<bool> CloseViAppAsync(bool force)
    {
        ViHost.CloseTool();
        if (!force)
            foreach (var process in Process.GetProcessesByName(ViProcess))
                using (process) process.CloseMainWindow();
        for (var i = 0; i < 40 && Process.GetProcessesByName(ViProcess).Length > 0; i++)
        {
            // Asked politely first; a copy left behind without a window has to be ended.
            if (force && i == 12)
                foreach (var process in Process.GetProcessesByName(ViProcess))
                    using (process) process.Kill();
            await Task.Delay(250);
        }
        return Process.GetProcessesByName(ViProcess).Length == 0;
    }

    async Task RunViSetupAsync(string setup)
    {
        // Before the installer runs: it starts the app itself when it finishes.
        EnsureViWatcher();
        _viInstalling = true;
        try
        {
            Log(Loc.T("Đang cài app Việt hóa..."));
            await VietHoa.RunSetup(setup);
            Log(Loc.T("Đã cài app Việt hóa."));
        }
        catch (Exception e) { Log(Loc.T("LỖI: ") + e.Message); }
        finally { _viInstalling = false; }
    }

    /// <summary>
    /// The app's own updater gives up when the download breaks, after it has already taken the translation
    /// out of the game. Updating it from here, with resuming downloads, keeps it from getting that far.
    /// </summary>
    async Task UpdateViAppAsync(ViManifest manifest)
    {
        if (_viInstalling || !File.Exists(_vi.ToolExe) || !VietHoa.IsNewer(manifest.AppVersion, VietHoa.ToolVersion())) return;
        if (_viBusy || manifest.AppVersion == _viDeclined || GamePaths.IsGameRunning()) return;
        _viInstalling = true;
        try
        {
            Log(Loc.T("Đang tải app Việt hóa ") + manifest.AppVersion);
            using var setup = await VietHoa.DownloadTool(manifest);
            if (_viBusy || GamePaths.IsGameRunning()) return;
            var running = Process.GetProcessesByName(ViProcess).Length > 0;
            if (!Confirm(Loc.TF("Đã tải app Việt hóa {0}. Chạy bộ cài ngay?", manifest.AppVersion)
                    + (running ? Loc.T("\n\nApp Việt hóa đang mở sẽ bị đóng. Nếu nó đang cài dở, đợi xong rồi hãy đồng ý.") : "")
                    + $"\n\n{manifest.AppNotes}"))
            {
                _viDeclined = manifest.AppVersion;
                return;
            }
            // Opened while the question was up: nobody has agreed to closing it.
            if (!running && Process.GetProcessesByName(ViProcess).Length > 0) return;
            if (!await CloseViAppAsync(force: false))
                throw new InvalidOperationException(Loc.T("App Việt hóa chưa đóng, đóng nó rồi bấm nút cập nhật app."));
            await RunViSetupAsync(setup.Name);
        }
        finally
        {
            _viInstalling = false;
            if (Tabs.SelectedIndex == 5) Guard(StartViTool);
            ShowVi();
        }
    }

    async void OnViUpdateApp(object sender, RoutedEventArgs e)
    {
        if (_viInstalling || _viBusy || _viManifest is not { } manifest) return;
        if (!Confirm(Loc.TF("Cập nhật app Việt hóa lên {0}?\n\n{1}", manifest.AppVersion, manifest.AppNotes))) return;
        // An automatic check may have started while the question was up.
        if (_viInstalling || _viBusy) return;
        _viInstalling = true;
        ViUpdateButton.IsEnabled = false;
        try
        {
            Log(Loc.T("Đang tải app Việt hóa ") + manifest.AppVersion);
            using var setup = await VietHoa.DownloadTool(manifest);
            if (!await CloseViAppAsync(force: true))
                throw new InvalidOperationException(Loc.T("App Việt hóa chưa đóng, đóng nó rồi bấm lại."));
            await RunViSetupAsync(setup.Name);
        }
        catch (Exception error) { Log(Loc.T("LỖI: ") + error.Message); }
        finally
        {
            _viInstalling = false;
            ViUpdateButton.IsEnabled = true;
            Guard(StartViTool);
            ShowVi();
        }
    }

    void StartViTool()
    {
        if (_viInstalling || !File.Exists(_vi.ToolExe) || Process.GetProcessesByName(ViProcess).Length > 0) return;
        Process.Start(new ProcessStartInfo(_vi.ToolExe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(_vi.ToolExe) });
    }

    void WatchViTool()
    {
        // The game keeps the translation pak open, so the app cannot replace it until the game is closed.
        if (DateTime.UtcNow - _viGameChecked > TimeSpan.FromSeconds(1))
        {
            _viGameChecked = DateTime.UtcNow;
            ViGameBar.Visibility = GamePaths.IsGameRunning() ? Visibility.Visible : Visibility.Collapsed;
        }
        if (!ViHost.HasTool)
        {
            var window = ToolHost.FindWindow(ViProcess);
            if (window != IntPtr.Zero)
            {
                ViHost.Adopt(window);
                _viVeil?.Reveal(window);
                _viToolSeen = true;
            }
            _viVeil?.RevealStale(TimeSpan.FromSeconds(8));
        }
        var embedded = ViHost.HasTool;
        ViHost.Fit();
        ViHost.Visibility = embedded ? Visibility.Visible : Visibility.Hidden;
        ViPlaceholder.Visibility = embedded ? Visibility.Collapsed : Visibility.Visible;
        if (embedded) return;

        var installed = File.Exists(_vi.ToolExe);
        var running = Process.GetProcessesByName(ViProcess).Length > 0;
        ViHint.Text = _viInstalling ? Loc.T("Đang cài app Việt hóa...") : !installed ? Loc.T("Chưa cài app SilverPalaceTools Việt Hóa.")
            : running ? Loc.T("Đang mở app Việt hóa...")
            : _viToolSeen ? Loc.T("App Việt hóa đã đóng. Nếu nó đang tự cập nhật, đợi một lát.")
            : Loc.T("App Việt hóa chưa mở.");
        ViOpenButton.Visibility = installed && !running && !_viInstalling ? Visibility.Visible : Visibility.Collapsed;
        // Running without a window: closed earlier but never exited. Only offered, since it may be the overlay.
        ViRestartButton.Visibility = running && !_viInstalling ? Visibility.Visible : Visibility.Collapsed;
        ViGetButton.Visibility = installed || _viInstalling ? Visibility.Collapsed : Visibility.Visible;
    }

    async void OnViCloseGame(object sender, RoutedEventArgs e)
    {
        if (!Confirm(Loc.T("Đóng game Silver Palace bây giờ?"))) return;
        ViCloseGameButton.IsEnabled = false;
        try
        {
            foreach (var process in GameProcesses()) process.CloseMainWindow();
            for (var i = 0; i < 20 && GamePaths.IsGameRunning(); i++) await Task.Delay(500);
            if (GamePaths.IsGameRunning())
            {
                if (!Confirm(Loc.T("Game chưa chịu đóng. Tắt hẳn tiến trình? Phần chưa lưu sẽ mất."))) return;
                foreach (var process in GameProcesses()) process.Kill();
                for (var i = 0; i < 20 && GamePaths.IsGameRunning(); i++) await Task.Delay(500);
            }
            Log(GamePaths.IsGameRunning() ? Loc.T("LỖI: game vẫn đang chạy, đóng bằng Task Manager.") : Loc.T("Đã đóng game. Bấm \"Thử lại\" trong app Việt hóa."));
        }
        catch (Exception error) { Log(Loc.T("LỖI đóng game: ") + error.Message); }
        finally { ViCloseGameButton.IsEnabled = true; }
    }

    static Process[] GameProcesses() =>
        [.. Process.GetProcessesByName("SilverPalaceClient-Win64-Shipping"), .. Process.GetProcessesByName("SilverPalaceClient")];

    async void OnViRestart(object sender, RoutedEventArgs e)
    {
        try
        {
            foreach (var process in Process.GetProcessesByName(ViProcess))
                using (process) process.Kill();
            for (var i = 0; i < 20 && Process.GetProcessesByName(ViProcess).Length > 0; i++) await Task.Delay(250);
            Guard(StartViTool);
        }
        catch (Exception error) { Log(Loc.T("LỖI: ") + error.Message); }
    }

    void OnViSite(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
    {
        Guard(() => Open(e.Uri.AbsoluteUri));
        e.Handled = true;
    }

    void OnViOpen(object sender, RoutedEventArgs e) => Guard(StartViTool);

    async void OnViGet(object sender, RoutedEventArgs e)
    {
        if (_viInstalling) return;
        try
        {
            var manifest = await VietHoa.FetchManifest();
            if (_viInstalling || !Confirm(Loc.TF("Tải và chạy bộ cài app Việt hóa {0}?\n\n{1}", manifest.AppVersion, manifest.AppNotes))) return;
            _viInstalling = true;
            try
            {
                using var setup = await VietHoa.DownloadTool(manifest);
                Open(setup.Name);
            }
            finally { _viInstalling = false; }
        }
        catch (Exception error) { Log(Loc.T("LỖI: ") + error.Message); }
    }

    void ShowVi()
    {
        var installed = _vi.InstalledVersion;
        var game = VietHoa.GameVersion(_game.Root);
        var outdated = _viManifest is not null && installed is not null && installed != _viManifest.Version;
        var mismatch = _viManifest is not null && game is not null && game != _viManifest.GameVersion;
        ViStatus.Text = Loc.T("Bản dịch: ") + (installed ?? Loc.T("chưa cài"))
            + (outdated ? Loc.TF(" · có bản mới {0}", _viManifest!.Version) : "")
            + (mismatch ? Loc.TF(" · lệch phiên bản: game {0}, bản dịch làm cho {1}", game, _viManifest!.GameVersion) : "");
        var newApp = _viManifest is not null && VietHoa.IsNewer(_viManifest.AppVersion, VietHoa.ToolVersion());
        ViUpdateButton.Visibility = newApp ? Visibility.Visible : Visibility.Collapsed;
        if (newApp) ViUpdateButton.Content = Loc.T("Cập nhật app ") + _viManifest!.AppVersion;
        ViStatus.Foreground = (Brush)FindResource(outdated || mismatch ? "Warn" : "Muted");
    }

    async Task CheckViAsync(bool update)
    {
        if (_viBusy) return;
        try
        {
            _viManifest = await VietHoa.FetchManifest();
            ShowVi();
            if (update) await UpdateViAppAsync(_viManifest);
            var installed = _vi.InstalledVersion;
            if (installed is null || installed == _viManifest.Version) return;
            Log(Loc.TF("Có bản dịch mới {0} (đang dùng {1}).", _viManifest.Version, installed));
            if (update) await InstallViAsync(_viManifest);
        }
        catch (Exception e) { Log(Loc.T("Không kiểm tra/cập nhật được Việt hóa: ") + e.Message); }
    }

    /// <summary>The unattended update before playing; fonts and UID text are whatever the app was last set to.</summary>
    async Task InstallViAsync(ViManifest manifest)
    {
        if (_viBusy) return;
        if (!_game.IsValid || GamePaths.IsGameRunning())
        {
            Log(Loc.T("Đang chạy game hoặc sai thư mục game, chưa cài Việt hóa."));
            return;
        }
        _viBusy = true;
        string? output = null;
        try
        {
            if (!File.Exists(_vi.ToolExe)) throw new FileNotFoundException(Loc.T("Chưa có app Việt hóa, mở tab Việt hóa để cài."));
            await _vi.DownloadData(manifest, new Progress<string>(Log));
            if (_vi.ToolReplacesInGameUid())
                Log(Loc.T("Lưu ý: phần đổi UID trên thẻ hồ sơ trong game không dựng được từ đây. Muốn giữ thì bấm Cài lại trong tab Việt hóa."));
            Log(Loc.T("Đang dựng bản Việt hóa..."));
            output = await _vi.Build(_vi.WantsCustomFont(), _vi.UidFooterFromTool());
            if (GamePaths.IsGameRunning()) throw new InvalidOperationException(Loc.T("Game vừa được mở, chưa cài."));
            _vi.Install(output, manifest.Version);
            _vi.StampToolConfig(manifest);
            Log(Loc.T("Đã cài Việt hóa ") + manifest.Version);
        }
        finally
        {
            if (output is not null) Guard(() => Directory.Delete(output, true));
            _viBusy = false;
            ShowVi();
        }
    }

    void OnViOptions(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        Guard(() =>
        {
            _settings.ViAutoUpdate = ViAutoBox.IsChecked == true;
            SaveSettings();
        });
    }
}
