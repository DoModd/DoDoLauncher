using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using DoDoLauncher.Core;
using FileSystem = Microsoft.VisualBasic.FileIO.FileSystem;
using RecycleOption = Microsoft.VisualBasic.FileIO.RecycleOption;
using UIOption = Microsoft.VisualBasic.FileIO.UIOption;

namespace DoDoLauncher;

public sealed class IniRow(string key, string value)
{
    public string Key { get; } = key;
    public string Original { get; } = value;
    public string Value { get; set; } = value;
}

public sealed record Shot(string Name, string Path);

public partial class MainWindow
{
    Graphics _graphics = null!;
    VietHoa _vi = null!;
    AsiModules _asi = null!;
    LuaMods _lua = null!;
    List<IniRow> _iniRows = [];
    ViManifest? _viManifest;
    bool _viBusy;
    int _page = 1;
    OnlineMod? _onlineMod;
    List<(string Period, OnlineMod Mod)>? _top;
    readonly List<OnlineMod> _online = [];
    int _browseRequest;
    static readonly (string Label, string Key)[] OnlineSorts =
    [
        (Loc.T("Mới cập nhật"), "Generic_LatestUpdated"), (Loc.T("Mới đăng"), "Generic_Newest"), (Loc.T("Nhiều tim"), "Generic_MostLiked"),
        (Loc.T("Xem nhiều"), "Generic_MostViewed"), (Loc.T("Tải nhiều"), "Generic_MostDownloaded"),
    ];
    bool _initializing = true;

    void InitTabs()
    {
        SortBox.ItemsSource = new[] { Loc.T("Theo nhân vật"), Loc.T("Theo tên"), Loc.T("Theo thư mục") };
        SortBox.SelectedIndex = 0;
        OnlineSort.ItemsSource = OnlineSorts.Select(s => s.Label).ToList();
        OnlineSort.SelectedIndex = 0;
        OnlineCategory.ItemsSource = new[] { Loc.T("Tất cả nhân vật") }.Concat(ModLibrary.Characters).ToList();
        OnlineCategory.SelectedIndex = 0;
        HideRated.IsChecked = !_settings.ShowRated;
        EngineBox.ItemsSource = new[] { Loc.T("Intel XeSS (mọi RTX)"), "NVIDIA DLSS (RTX 40+)" };
        MultiplierBox.ItemsSource = new[] { 2, 3, 4, 5, 6 };
        LoaderBox.ItemsSource = Loader.Wrappers;
        LoaderBox.SelectedItem = _settings.LoaderDll;
        ViAutoBox.IsChecked = _settings.ViAutoUpdate;
        LanguageBox.ItemsSource = new[]
        {
            Loc.TF("Tự động (Windows: {0})", System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName),
            "Tiếng Việt", "English"
        };
        LanguageBox.SelectedIndex = _settings.Language switch { "vi" => 1, "en" => 2, _ => 0 };
        _initializing = false;
    }

    void BindExtras()
    {
        _graphics = new Graphics(_game, _localAppData);
        _filters = new FilterLibrary(_game, _app);
        _downloader = new Downloader(_app);
        _vi = new VietHoa(_game, _app, _localAppData);
        _asi = new AsiModules(_app);
        _lua = new LuaMods(_game);
        AddonBox.ItemsSource = Directory.Exists(_app.Addons)
            ? Directory.EnumerateDirectories(_app.Addons).Select(d => Path.GetFileName(d)).ToList()
            : null;
    }

    void SaveSettings() => Files.WriteJson(_app.SettingsFile, _settings);

    void OnTabChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource != Tabs || Tabs.SelectedItem is not TabItem tab) return;
        if (Tabs.Template?.FindName("PART_SelectedContentHost", Tabs) is FrameworkElement host) Motion.FadeIn(host);
        // The page appears first and is filled right after, so switching never waits on the disk.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => Guard(() =>
        {
            if (Tabs.SelectedItem != tab) return;
            switch (Tabs.SelectedIndex)
            {
                case 3: ShowGraphics(); break;
                case 1: if (OnlineList.ItemsSource is null) { _ = BrowseAsync(); _ = ShowTopAsync(); } break;
                case 4: ShowFilters(); break;
                case 6: ShowPlugins(); break;
                case 2: ShowAddons(); _ = CheckAddonsAsync(); break;
                case 7: ShowShots(); break;
                case 5: ShowViTool(); break;
                case 9: ShowHotkeys(); ShowResources(); ShowModFolder(); break;
            }
        }));
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () => Loc.Apply(this));
    }

    // Mods

    void OnSearch(object sender, TextChangedEventArgs e) => Guard(ShowMods);

    void SetSelected(bool enabled)
    {
        var source = ModList.SelectedItems.Count > 0 ? ModList.SelectedItems.Cast<Mod>() : ModList.Items.Cast<Mod>();
        var selected = source.Select(m => m.Id).ToList();
        Change(() =>
        {
            foreach (var id in selected)
            {
                var mod = _library.Scan().FirstOrDefault(m => m.Id == id);
                if (mod is not null) _library.SetEnabled(mod, enabled);
            }
        }, live: true);
    }

    void OnEnableSelected(object sender, RoutedEventArgs e) => SetSelected(true);
    void OnDisableSelected(object sender, RoutedEventArgs e) => SetSelected(false);

    void OnRename(object sender, RoutedEventArgs e)
    {
        if (ModList.SelectedItem is Mod mod) Change(() => _library.Rename(mod, NameBox.Text.Trim()));
    }

    void OnGroup(object sender, RoutedEventArgs e)
    {
        if (ModList.SelectedItem is Mod mod) Change(() => _library.SetGroup(mod, GroupBox.Text.Trim()));
    }

    void OnNote(object sender, RoutedEventArgs e)
    {
        if (ModList.SelectedItem is not Mod mod) return;
        Guard(() =>
        {
            if (NoteBox.Text.Trim().Length == 0) _settings.Notes.Remove(mod.Id);
            else _settings.Notes[mod.Id] = NoteBox.Text.Trim();
            SaveSettings();
            Log(Loc.T("Đã lưu ghi chú."));
        });
    }

    void OnInstallAddon(object sender, RoutedEventArgs e)
    {
        if (AddonBox.SelectedItem is string addon)
            Change(() => Log(Loc.T("Đã cài addon vào ") + _library.Install(Path.Combine(_app.Addons, addon), addon)));
    }

    // GameBanana

    async Task BrowseAsync()
    {
        var request = ++_browseRequest;
        try
        {
            PageText.Text = Loc.T("Đang tải...");
            MoreButton.IsEnabled = false;
            var category = OnlineCategory.SelectedIndex > 0 ? GameBanana.Categories[(string)OnlineCategory.SelectedItem] : (int?)null;
            var search = OnlineSearch.Text.Trim();
            var mods = await GameBanana.Browse(search, category, _page, OnlineSorts[Math.Max(OnlineSort.SelectedIndex, 0)].Key);
            if (request != _browseRequest) return;

            if (_page == 1) _online.Clear();
            _online.AddRange(mods.Where(m => _online.All(o => o.Id != m.Id)));
            var shown = _online.Where(m => _settings.ShowRated || !m.Rated).ToList();
            var offset = OnlineScroll.VerticalOffset;
            OnlineList.ItemsSource = shown;
            if (_page == 1) OnlineScroll.ScrollToTop();
            else _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => OnlineScroll.ScrollToVerticalOffset(offset));
            TopSection.Visibility = search.Length == 0 && category is null ? Visibility.Visible : Visibility.Collapsed;
            MoreButton.Visibility = mods.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            PageText.Text = $"{shown.Count} mod";
        }
        catch (Exception e)
        {
            PageText.Text = "";
            Log(Loc.T("LỖI GameBanana: ") + e.Message);
        }
        finally { MoreButton.IsEnabled = true; }
    }

    async Task ShowTopAsync()
    {
        try
        {
            _top ??= await GameBanana.Top();
            var period = PeriodPanel.Children.OfType<RadioButton>()
                .First(b => b.IsChecked == true).Tag as string;
            var best = _top.Where(t => t.Period == period && (_settings.ShowRated || !t.Mod.Rated))
                .Select(t => t.Mod).Take(3).ToList();
            TopList.ItemsSource = best;
            var dated = await Task.WhenAll(best.Select(GameBanana.WithDates));
            if (ReferenceEquals(TopList.ItemsSource, best)) TopList.ItemsSource = dated;
        }
        catch (Exception e) { Log(Loc.T("LỖI GameBanana: ") + e.Message); }
    }

    async void OnBrowse(object sender, RoutedEventArgs e) { _page = 1; await BrowseAsync(); }
    async void OnNextPage(object sender, RoutedEventArgs e) { _page++; await BrowseAsync(); }

    async void OnOnlineFilter(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        _page = 1;
        await BrowseAsync();
    }

    async void OnOnlineSearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        _page = 1;
        await BrowseAsync();
    }

    async void OnPeriod(object sender, RoutedEventArgs e)
    {
        if (!_initializing) await ShowTopAsync();
    }

    async void OnHideRated(object sender, RoutedEventArgs e)
    {
        Guard(() =>
        {
            _settings.ShowRated = HideRated.IsChecked != true;
            SaveSettings();
        });
        _page = 1;
        await BrowseAsync();
        await ShowTopAsync();
    }

    void OnCloseOnline(object sender, RoutedEventArgs e)
    {
        OnlineDetail.Visibility = Visibility.Collapsed;
        LightBox.Visibility = Visibility.Collapsed;
        OnlineList.UnselectAll();
        TopList.UnselectAll();
    }
    async void OnOnlineSelected(object sender, SelectionChangedEventArgs e)
    {
        if (((ListView)sender).SelectedItem is not OnlineMod mod) return;
        (sender == TopList ? OnlineList : TopList).UnselectAll();
        _onlineMod = mod;
        OnlineTitle.Text = mod.Name;
        OnlineMeta.Text = $"{mod.Author} · {mod.Category} · ♡ {mod.Likes}  {mod.ViewsText}";
        OnlineWhen.Text = mod.When;
        _gallery = [];
        Gallery.ItemsSource = null;
        GalleryCount.Text = "";
        OnlineImage.Source = null;
        ImageStatus.Text = Loc.T("Đang tải ảnh...");
        if (OnlineDetail.Visibility != Visibility.Visible)
        {
            OnlineDetail.Visibility = Visibility.Visible;
            Motion.FadeIn(OnlineDetail);
        }
        await LoadPage(mod);
    }

    async void OnRetryPage(object sender, RoutedEventArgs e)
    {
        if (_onlineMod is { } mod) await LoadPage(mod);
    }

    async Task LoadPage(OnlineMod mod)
    {
        FileList.ItemsSource = null;
        FileList.Visibility = Visibility.Collapsed;
        FileText.Text = Loc.T("Đang tải danh sách file...");
        DownloadButton.IsEnabled = false;
        RetryButton.Visibility = Visibility.Collapsed;
        try
        {
            var page = await GameBanana.GetPage(mod.Id);
            if (!ReferenceEquals(_onlineMod, mod)) return;
            OnlineWhen.Text = OnlineMod.Ago(page.Added, page.Updated, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            ShowGallery(page.Images);
            if (page.Images.Count == 0) ImageStatus.Text = Loc.T("Mod không có ảnh.");
            FileText.Text = page.Files.Count > 0 ? ""
                : Loc.T("Mod này hiện không có file nào tải được trên GameBanana")
                    + (page.Archived > 0 ? Loc.TF(" (tác giả đã lưu trữ {0} file cũ)", page.Archived) : "")
                    + Loc.T(". Bấm 'Mở trang mod' để xem tác giả để ở đâu.");
            FileList.ItemsSource = page.Files;
            FileList.Visibility = page.Files.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            FileList.SelectedIndex = page.Files.Count == 1 ? 0 : -1;
            DownloadButton.IsEnabled = page.Files.Count > 0;
        }
        catch (Exception error)
        {
            if (!ReferenceEquals(_onlineMod, mod)) return;
            ImageStatus.Text = "";
            FileText.Text = Loc.T("Không tải được trang mod (mạng lỗi hoặc GameBanana bận).");
            RetryButton.Visibility = Visibility.Visible;
            Log(Loc.T("LỖI GameBanana: ") + error.Message);
        }
    }
    void OnFileSelected(object sender, SelectionChangedEventArgs e) =>
        FileText.Text = (FileList.SelectedItem as OnlineFile)?.Description ?? "";

    void OnOpenPage(object sender, RoutedEventArgs e)
    {
        if (_onlineMod is { } mod) Open($"https://gamebanana.com/mods/{mod.Id}");
    }

    void Open(string target) => Guard(() => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }));

    async void OnDownload(object sender, RoutedEventArgs e)
    {
        if (_onlineMod is not { } mod) return;
        if (FileList.SelectedItem is not OnlineFile file)
        {
            FileText.Text = Loc.T("Chọn một file trong danh sách trước.");
            return;
        }
        var button = (Button)sender;
        button.IsEnabled = false;
        string? download = null;
        try
        {
            Log(Loc.T("Đang tải ") + file.Name);
            download = await GameBanana.Download(file);
            var existing = _library.Scan().FirstOrDefault(m => ReadSource(m)?.ModId == mod.Id);
            if (existing is not null && MessageBox.Show(this, Loc.TF("'{0}' đã cài từ mod này. Thay bằng file mới (bản cũ vào Thùng rác)?", existing.Name),
                    Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;

            Change(() =>
            {
                var name = GameBanana.SafeFolderName(mod.Name);
                // Install under a temporary name first so a bad archive never costs the old copy.
                var staged = _library.Install(download, existing is null ? name : name + Loc.T(" (mới)"));
                Files.WriteJson(Path.Combine(staged, GameBanana.SourceFile), new ModSourceInfo(mod.Id, file.Id, file.Added));
                if (existing is not null && Directory.Exists(existing.Folder))
                {
                    FileSystem.DeleteDirectory(existing.Folder, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                    // Taking the old folder keeps the id, and with it notes, character and presets.
                    _library.Replace(existing, _library.Scan().First(m => m.Folder == staged));
                }
                if (existing is not null) ((OutdatedConverter)FindResource("Outdated")).Ids.Remove(existing.Id);
                Log(Loc.T("Đã cài ") + mod.Name);
            });
        }
        catch (Exception error) { Log(Loc.T("LỖI: ") + error.Message); }
        finally
        {
            button.IsEnabled = true;
            if (download is not null) Guard(() => Directory.Delete(Path.GetDirectoryName(download)!, true));
        }
    }

    static ModSourceInfo? ReadSource(Mod mod) =>
        Directory.Exists(mod.Folder) ? Files.ReadJson<ModSourceInfo>(Path.Combine(mod.Folder, GameBanana.SourceFile)) : null;

    async void OnCheckUpdates(object sender, RoutedEventArgs e)
    {
        try
        {
            var tracked = _mods.Select(m => (Mod: m, Source: ReadSource(m))).Where(x => x.Source is not null).ToList();
            if (tracked.Count == 0)
            {
                Log(Loc.T("Chưa có mod nào cài qua tab GameBanana của DoDoLauncher nên không biết bản gốc để so."));
                return;
            }
            var outdated = 0;
            var marks = (OutdatedConverter)FindResource("Outdated");
            marks.Ids.Clear();
            foreach (var (mod, source) in tracked)
            {
                var files = await GameBanana.GetFiles(source!.ModId);
                if (files.Any(f => f.Added > source.Added))
                {
                    Log(Loc.TF("CÓ BẢN MỚI: {0}  https://gamebanana.com/mods/{1}", mod.Name, source.ModId));
                    outdated++;
                    marks.Ids.Add(mod.Id);
                }
            }
            ModList.Items.Refresh();
            Log(Loc.TF("Đã kiểm tra {0} mod, {1} mod có bản mới.", tracked.Count, outdated));
        }
        catch (Exception error) { Log(Loc.T("LỖI: ") + error.Message); }
    }

    // DLSS5, frame gen

    static readonly string[] HotkeyNames = ["KeyOverlay", "KeyNextPreset", "KeyPreviousPreset"];
    TextBox[] HotkeyBoxes => [OverlayKeyBox, NextKeyBox, PrevKeyBox];

    static string DescribeHotkey(string? value)
    {
        var p = (value ?? "").Split(',');
        if (p.Length < 4 || !int.TryParse(p[0], out var vk) || vk == 0) return Loc.T("(không)");
        return (p[1] == "1" ? "Ctrl+" : "") + (p[2] == "1" ? "Shift+" : "") + (p[3] == "1" ? "Alt+" : "") + KeyInterop.KeyFromVirtualKey(vk) switch
        {
            Key.OemOpenBrackets => "[",
            Key.OemCloseBrackets => "]",
            Key.Snapshot => "PrintScreen",
            var key => key.ToString(),
        };
    }

    void OnHotkey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        // Tab and Esc stay with the window so the box can be left by keyboard.
        if (key is Key.Tab or Key.Escape) return;
        e.Handled = true;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt) return;
        var m = Keyboard.Modifiers;
        int Flag(ModifierKeys k) => m.HasFlag(k) ? 1 : 0;
        var box = (TextBox)sender;
        box.Tag = $"{KeyInterop.VirtualKeyFromKey(key)},{Flag(ModifierKeys.Control)},{Flag(ModifierKeys.Shift)},{Flag(ModifierKeys.Alt)}";
        box.Text = DescribeHotkey((string)box.Tag);
    }

    // The controls hold real values only after they were filled from an ini.
    bool _graphicsLoaded;

    void ShowGraphics()
    {
        _graphicsLoaded = false;
        ShowDlss();
        LookBox.ItemsSource = _graphics.LookPresets();
        _iniRows = [];
        KeyGrid.ItemsSource = null;
        if (!_graphics.HasReShade) return;

        var ini = _graphics.Open();
        var options = _graphics.ReadFrameGen();
        var generation = Dlss5.GpuNames().Select(Dlss5.Generation).DefaultIfEmpty(0).Max();
        NrBox.IsChecked = options.Nr;
        FrameGenBox.IsChecked = options.FrameGen;
        EngineBox.SelectedIndex = options.NvidiaEngine ? 1 : 0;
        MultiplierBox.SelectedItem = options.Multiplier;
        VSyncBox.IsChecked = ini.Get(Graphics.DlssSection, "NRFrameGenVSync") == "1";
        IntensitySlider.Value = double.TryParse(ini.Get(Graphics.DlssSection, "NRIntensity"),
            System.Globalization.CultureInfo.InvariantCulture, out var intensity) ? intensity : 1;
        OsdBox.IsChecked = ini.Get("FGStats", "Show") == "1";
        for (var i = 0; i < HotkeyNames.Length; i++)
        {
            var value = ini.Get("INPUT", HotkeyNames[i]);
            HotkeyBoxes[i].Tag = value;
            HotkeyBoxes[i].Text = DescribeHotkey(value);
        }
        _iniRows = ini.Entries(Graphics.DlssSection).Select(x => new IniRow(x.Key, x.Value)).ToList();
        ShowKeys();

        var unsupported = options.FrameGen && options.NvidiaEngine && generation is > 0 and < 40;
        FrameGenWarningBox.Visibility = unsupported ? Visibility.Visible : Visibility.Collapsed;
        FrameGenWarning.Text = unsupported
            ? Loc.TF("⚠ Frame gen đang đặt engine NVIDIA DLSS, card RTX {0} không chạy được. Chọn Intel XeSS rồi bấm 'Ghi vào game'.", generation)
            : "";
        _graphicsLoaded = true;
    }

    void ShowKeys() => KeyGrid.ItemsSource =
        _iniRows.Where(r => r.Key.Contains(KeyFilter.Text.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();

    void OnKeyFilter(object sender, TextChangedEventArgs e) => Guard(ShowKeys);

    void OnReloadGraphics(object sender, RoutedEventArgs e) => Guard(ShowGraphics);

    // ReShade rewrites its ini when the game closes, so all writes go through Change (game must be closed).
    void ChangeGraphics(Action action, string done) => Change(() =>
    {
        action();
        ShowGraphics();
        Log(done);
    });

    void OnApplyGraphics(object sender, RoutedEventArgs e) => ChangeGraphics(() =>
    {
        if (!_graphicsLoaded) throw new InvalidOperationException(Loc.T("Chưa đọc được cấu hình từ game. Cài DLSS5 rồi bấm nạp lại trước khi ghi."));
        var nvidia = EngineBox.SelectedIndex == 1;
        var generation = Dlss5.GpuNames().Select(Dlss5.Generation).DefaultIfEmpty(0).Max();
        if (FrameGenBox.IsChecked == true && nvidia && generation < 40)
            throw new InvalidOperationException(Loc.T("NVIDIA DLSS frame gen cần RTX 40 trở lên. Chọn Intel XeSS."));
        var values = Graphics.FrameGenValues(new FrameGenOptions(NrBox.IsChecked == true, FrameGenBox.IsChecked == true,
            nvidia, MultiplierBox.SelectedItem is int m ? m : 2));
        values[(Graphics.DlssSection, "NRFrameGenVSync")] = VSyncBox.IsChecked == true ? "1" : "0";
        values[(Graphics.DlssSection, "NRIntensity")] = IntensitySlider.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        values[("FGStats", "Show")] = OsdBox.IsChecked == true ? "1" : "0";
        for (var i = 0; i < HotkeyNames.Length; i++)
            if (HotkeyBoxes[i].Tag is string key) values[("INPUT", HotkeyNames[i])] = key;
        _graphics.Apply(values);
    }, Loc.T("Đã ghi cấu hình DLSS5."));

    void OnApplyKeys(object sender, RoutedEventArgs e)
    {
        KeyGrid.CommitEdit(DataGridEditingUnit.Row, true);
        var edited = _iniRows.Where(r => r.Value != r.Original)
            .ToDictionary(r => (Graphics.DlssSection, r.Key), r => r.Value);
        if (edited.Count > 0) ChangeGraphics(() => _graphics.Apply(edited), Loc.TF("Đã ghi {0} khoá.", edited.Count));
    }

    void OnApplyLook(object sender, RoutedEventArgs e) =>
        ChangeGraphics(() => _graphics.ApplyLook(LookBox.Text.Trim()), Loc.T("Đã áp dụng preset."));

    void OnSaveLook(object sender, RoutedEventArgs e) => Guard(() =>
    {
        var name = LookBox.Text.Trim();
        if (name.Length == 0) throw new InvalidOperationException(Loc.T("Gõ tên preset trước."));
        if (File.Exists(Path.Combine(_graphics.LookDir, name + ".ini"))
            && MessageBox.Show(this, Loc.TF("Ghi đè preset '{0}'?", name), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        _graphics.SaveLook(name);
        LookBox.ItemsSource = _graphics.LookPresets();
        Log(Loc.T("Đã lưu preset ") + name);
    });

    // Modules and Lua

    void ShowPlugins()
    {
        AsiList.ItemsSource = _asi.List();
        LuaList.ItemsSource = _lua.List();
        var keys = PanelKeys.ForFreeCam(_game.Win64);
        FreeCamBox.Visibility = keys.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        FreeCamKeys.ItemsSource = keys.Select(Row).ToList();
    }

    void OnToggleAsi(object sender, RoutedEventArgs e)
    {
        var box = (CheckBox)sender;
        Change(() => _asi.SetEnabled((Plugin)box.DataContext, box.IsChecked == true));
        Guard(ShowPlugins);
    }

    void OnToggleLua(object sender, RoutedEventArgs e)
    {
        var box = (CheckBox)sender;
        Change(() => _lua.SetEnabled((Plugin)box.DataContext, box.IsChecked == true));
        Guard(ShowPlugins);
    }

    void OnAddAsi(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "ASI|*.asi" };
        if (dialog.ShowDialog() == true) Change(() => { _asi.Add(dialog.FileName); ShowPlugins(); });
    }

    void OnInstallLua(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Mod Lua|*.zip" };
        if (dialog.ShowDialog() == true)
            Change(() => { Log(Loc.T("Đã cài mod Lua ") + _lua.Install(dialog.FileName)); ShowPlugins(); });
    }

    void OnOpenLua(object sender, RoutedEventArgs e)
    {
        var folder = (LuaList.SelectedItem as Plugin)?.Path ?? _lua.Root;
        if (Directory.Exists(folder)) Open(folder);
    }

    // Panel hotkeys

    void OnPanelKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        // Tab and Esc stay with the window so the box can be left by keyboard.
        if (key is Key.Tab or Key.Escape) return;
        e.Handled = true;
        if (((FrameworkElement)sender).DataContext is not KeyRow { Setting: { } setting }) return;
        if (KeyName(key, setting.Style) is not { } name) return;
        Change(() =>
        {
            if (File.Exists(setting.File))
            {
                var folder = Path.Combine(_app.Data, "backups", "keys");
                Directory.CreateDirectory(folder);
                File.Copy(setting.File, Path.Combine(folder, $"{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Path.GetFileName(setting.File)}"));
            }
            setting.Write(name);
            Log(Loc.TF("{0}: đã đổi sang phím {1}.", setting.Label, name));
        });
        ShowPlugins();
        ShowHotkeys();
    }

    static string? KeyName(Key key, KeyStyle style)
    {
        var freeCam = style == KeyStyle.FreeCam;
        if (key is >= Key.A and <= Key.Z or >= Key.F1 and <= Key.F12) return key.ToString();
        if (key is >= Key.D0 and <= Key.D9)
        {
            var digit = key - Key.D0;
            return freeCam ? digit.ToString() : new[] { "Zero", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine" }[digit];
        }
        if (key is >= Key.NumPad0 and <= Key.NumPad9) return (freeCam ? "NUMPAD" : "NumPad") + (key - Key.NumPad0);
        if (freeCam)
            return key switch
            {
                Key.Space => "SPACE", Key.Tab => "TAB", Key.Enter => "ENTER", Key.Insert => "INSERT", Key.Delete => "DELETE",
                Key.Home => "HOME", Key.End => "END", Key.PageUp => "PGUP", Key.PageDown => "PGDN", _ => null,
            };
        return key switch
        {
            Key.Home or Key.Insert or Key.End or Key.Delete or Key.Pause => key.ToString(),
            Key.PageUp => "PageUp", Key.PageDown => "PageDown",
            Key.OemOpenBrackets => "LeftBracket", Key.OemCloseBrackets => "RightBracket", Key.OemSemicolon => "Semicolon",
            Key.OemComma => "Comma", Key.OemPeriod => "Period", Key.OemQuestion => "Slash", Key.OemPipe => "Backslash",
            Key.OemQuotes => "Apostrophe", Key.OemTilde => "Tilde", Key.OemMinus => "Hyphen", Key.OemPlus => "Equals",
            _ => null,
        };
    }

    // Screenshots

    IEnumerable<string> Screenshots() => new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Silver Palace", "Photo"),
            _game.Win64,
        }
        .Where(Directory.Exists)
        .SelectMany(d => Directory.EnumerateFiles(d, "*.png").Concat(Directory.EnumerateFiles(d, "*.jpg")))
        .OrderByDescending(File.GetLastWriteTime);

    void ShowShots() => ShotList.ItemsSource = Screenshots().Select(p => new Shot(Path.GetFileName(p), p)).ToList();

    void OnShotSelected(object sender, SelectionChangedEventArgs e)
    {
        var shot = ShotList.SelectedItem as Shot;
        ShotPreview.Source = shot is null ? null : LoadImage(shot.Path);
    }

    void OnOpenShot(object sender, RoutedEventArgs e)
    {
        if (ShotList.SelectedItem is Shot shot) Open(shot.Path);
    }

    void OnDeleteShot(object sender, RoutedEventArgs e)
    {
        if (ShotList.SelectedItem is not Shot shot) return;
        Guard(() =>
        {
            FileSystem.DeleteFile(shot.Path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
            ShowShots();
        });
    }

    // Settings

    void OnLoaderChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing || LoaderBox.SelectedItem is not string dll) return;
        Guard(() =>
        {
            if (GamePaths.IsGameRunning()) throw new InvalidOperationException(Loc.T("Đang chạy game."));
            _loader.Remove();
            _settings.LoaderDll = dll;
            SaveSettings();
            _loader = new Loader(_game, _app, dll);
        });
    }

    void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        Guard(() =>
        {
            var choice = LanguageBox.SelectedIndex switch { 1 => "vi", 2 => "en", _ => "auto" };
            _settings.Language = choice;
            SaveSettings();
            Loc.Set(choice);
            var sort = SortBox.SelectedIndex;
            var onlineSort = OnlineSort.SelectedIndex;
            var onlineCategory = OnlineCategory.SelectedIndex;
            InitTabs();
            _initializing = true;
            try
            {
                if (sort >= 0 && sort < SortBox.Items.Count) SortBox.SelectedIndex = sort;
                if (onlineSort >= 0 && onlineSort < OnlineSort.Items.Count) OnlineSort.SelectedIndex = onlineSort;
                if (onlineCategory >= 0 && onlineCategory < OnlineCategory.Items.Count) OnlineCategory.SelectedIndex = onlineCategory;
            }
            finally { _initializing = false; }
            switch (Tabs.SelectedIndex)
            {
                case 3: ShowGraphics(); break;
                case 1: if (OnlineList.ItemsSource is null) { _ = BrowseAsync(); _ = ShowTopAsync(); } break;
                case 4: ShowFilters(); break;
                case 6: ShowPlugins(); break;
                case 2: ShowAddons(); _ = CheckAddonsAsync(); break;
                case 7: ShowShots(); break;
                case 5: ShowViTool(); break;
                case 9: ShowHotkeys(); ShowResources(); ShowModFolder(); break;
            }
            Loc.Apply(this);
        });
    }
}
