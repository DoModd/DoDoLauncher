using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using DoDoLauncher.Core;

namespace DoDoLauncher;

public sealed record CharacterEntry(string? Name, string Label, ImageSource? Icon, string Count)
{
    public bool Idle => Count.StartsWith("0/", StringComparison.Ordinal);
}

/// <summary>A hotkey as shown in the list; <paramref name="Setting"/> is null when it can only be read.</summary>
public sealed record KeyRow(PanelKey? Setting, string Label, string Current, bool CanEdit, string Hint);

public partial class MainWindow : Window
{
    static string All => Loc.T("Tất cả");

    readonly string _localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    readonly string _roamingAppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    readonly AppPaths _app;
    readonly Settings _settings;
    GamePaths _game = null!;
    ModLibrary _library = null!;
    Loader _loader = null!;
    Dlss5 _dlss = null!;
    List<Mod> _mods = [];
    string? _character;
    bool _refreshing;
    bool _playing;
    string _shownConflicts = "";
    string? _detailShown;
    Dictionary<string, ModReport> _reports = [];
    Dictionary<string, List<Mod>> _copies = [];
    Dictionary<string, List<(Mod Other, int Files)>> _overlaps = [];

    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => DarkTitleBar.Apply(this);
        _app = new AppPaths(Portable.DataRoot(Environment.ProcessPath, Path.Combine(_localAppData, "DoDoLauncher")));
        _settings = Files.ReadJson<Settings>(_app.SettingsFile) ?? new Settings();
        Loc.Set(_settings.Language);
        if (!new GamePaths(_settings.GameRoot).IsValid && Portable.FindGame() is { } found) _settings.GameRoot = found;
        ImageCache.Folder = Path.Combine(_app.Data, "cache", "images");
        ImageCache.Trim(300L * 1024 * 1024);
        CharacterBox.ItemsSource = ModLibrary.Characters.Append(ModLibrary.Unsorted).ToList();
        OnePerCharacter.IsChecked = _settings.OneModPerCharacter;
        SmoothScroll.Attach(this);
        // Keep room for the grid in a short window.
        SizeChanged += (_, _) => Hero.Height = ActualHeight < 760 ? 82 : 128;
        InitTabs();
        InitViTool();
        InitDownloads();

        // Guarded one by one: a file another program holds must not leave the launcher half set up.
        Guard(() =>
        {
            foreach (var line in Importer.Run(_app, _localAppData, _roamingAppData)) Log(line);
        });
        Guard(Bind);
        if (!GamePaths.IsGameRunning())
        {
            Guard(() => _loader.Remove());
            if (_settings.ModsInLauncher == true) Guard(() => _vault.Repair());
            Guard(() => _library.RestoreBypassed());
        }
        Guard(Refresh);
        PreviewKeyDown += OnLightKey;
        Loaded += (_, _) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () => Loc.Apply(this));
        Loaded += async (_, _) =>
        {
            await PreloadAsync();
            Guard(OfferModFolder);
            await CheckLauncherUpdateAsync(false);
            await EnsureResourcesAsync();
            await CheckViAsync(_settings.ViAutoUpdate);
            await AutoUpdateAddonsAsync();
        };
    }

    void Bind()
    {
        _game = new GamePaths(_settings.GameRoot);
        _library = new ModLibrary(_game, _settings, _app);
        _loader = new Loader(_game, _app, _settings.LoaderDll);
        _dlss = new Dlss5(_game, _app, _localAppData);
        _addonStore = new AddonStore(_game, _app, _localAppData);
        Guard(() => _addons = _addonStore.Load());
        BindExtras();
        _vault = new ModVault(_game, Path.Combine(Path.GetDirectoryName(_app.Data)!, "Mods"));
        GameRootBox.Text = _game.Root;
    }

    void Log(string message)
    {
        LogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        LogBox.ScrollToEnd();
        LogDot.Fill = (Brush)FindResource(message.StartsWith(Loc.T("LỖI")) ? "Bad" : message.StartsWith(Loc.T("TRÙNG")) ? "Warn" : "Good");
        LogLine.Text = message.Split('\n')[0].Trim();
    }

    void Guard(Action action)
    {
        try { action(); }
        catch (Exception e) { Log(Loc.T("LỖI: ") + e.Message); }
    }

    // Every operation that writes into the game folder goes through here.
    /// <summary>With <paramref name="live"/> the change is allowed during play: the loader mounts its own copies of the paks.</summary>
    void Change(Action action, bool live = false) => Guard(() =>
    {
        try
        {
            if (!_game.IsValid) throw new DirectoryNotFoundException(Loc.T("Thư mục game không đúng, xem tab Cài đặt."));
            var running = GamePaths.IsGameRunning();
            if (running && !live) throw new InvalidOperationException(Loc.T("Đang chạy game, thoát game trước."));
            // Saved even on failure: what did get renamed must stay recorded.
            try { action(); }
            finally { Files.WriteJson(_app.SettingsFile, _settings); }
            if (running) Log(Loc.T("Đã đổi mod khi game đang chạy. Vào game bấm phím hot reload của loader để nạp lại (thử F10)."));
        }
        finally { Refresh(); }
    });

    void Refresh()
    {
        if (!_game.IsValid)
        {
            Log(Loc.T("Không thấy game ở ") + _game.Root);
            return;
        }

        _refreshing = true;
        try
        {
            var selected = (ModList.SelectedItem as Mod)?.Id;
            _mods = _library.Scan();
            Analyse();

            ShowCharacters();
            var scroll = FindScroll(ModList);
            var offset = scroll?.VerticalOffset ?? 0;
            ShowMods();
            ModList.SelectedItem = _mods.FirstOrDefault(m => m.Id == selected);
            // A rebuilt list starts at the top; put the grid back where the user was.
            if (offset > 0)
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => FindScroll(ModList)?.ScrollToVerticalOffset(offset));

            var enabled = _mods.Count(m => m.Enabled);
            Tabs.Tag = Loc.TF("{0} / {1} mod đang bật", enabled, _mods.Count);
            HeroTotal.Text = _mods.Count.ToString();
            HeroEnabled.Text = enabled.ToString();
            PlayCount.Text = $"Silver Palace · {enabled} mod";
            PresetBox.ItemsSource = _settings.Presets.Keys.ToList();
            ShowDlss();
        }
        finally { _refreshing = false; }

        ShowConflicts();
        if ((Tabs.SelectedItem as TabItem)?.Header as string == "Filter ReShade") ShowFilters();
    }

    void Analyse()
    {
        _reports = _mods.ToDictionary(m => m.Id, ModInspector.Cached);
        _copies = _mods.Where(m => _reports[m.Id].Fingerprint.Length > 0)
            .GroupBy(m => _reports[m.Id].Fingerprint)
            .Where(g => g.Count() > 1)
            .SelectMany(g => g.Select(m => (m.Id, Others: g.Where(o => o.Id != m.Id).ToList())))
            .ToDictionary(x => x.Id, x => x.Others);

        _overlaps = [];
        var enabled = _mods.Where(m => m.Enabled).ToList();
        foreach (var mod in enabled)
        {
            var shared = enabled.Where(o => o.Id != mod.Id)
                .Select(o => (Other: o, Files: _reports[o.Id].Assets.Count(_reports[mod.Id].Assets.Contains)))
                .Where(x => x.Files > 0).ToList();
            if (shared.Count > 0) _overlaps[mod.Id] = shared;
        }

        var marks = ((MarksConverter)FindResource("Marks")).Marks;
        marks.Clear();
        foreach (var mod in _mods)
        {
            var report = _reports[mod.Id];
            var keys = PanelKeys.For(report, _game.Root);
            var key = keys.Count > 0 ? keys[0].Read() : report.HasPanel ? PanelKeys.FromReadme(mod.Folder).FirstOrDefault() : null;
            marks[mod.Id] = new ModMarks(
                report.Problems.Count > 0 ? Loc.T("lỗi file") : null,
                _overlaps.ContainsKey(mod.Id) ? Loc.T("đè nhau") : _copies.ContainsKey(mod.Id) || report.Repeated ? Loc.T("bản sao") : null,
                keys.Count > 0 || report.HasPanel ? (key is null ? Loc.T("⌨ bảng") : "⌨ " + key) : null);
        }

        FilterDup.Content = Loc.TF("Trùng {0}", _mods.Count(IsDuplicate));
        FilterBad.Content = Loc.TF("Lỗi {0}", _mods.Count(IsBroken));
        FilterPanel.Content = Loc.TF("Có bảng {0}", _mods.Count(HasPanel));
    }

    bool IsDuplicate(Mod mod) => _copies.ContainsKey(mod.Id) || _overlaps.ContainsKey(mod.Id) || _reports[mod.Id].Repeated;
    bool IsBroken(Mod mod) => _reports[mod.Id].Problems.Count > 0;
    bool HasPanel(Mod mod) => _reports[mod.Id].HasPanel || PanelKeys.For(_reports[mod.Id], _game.Root).Count > 0;

    void ShowDetailReport(Mod? mod)
    {
        DetailProblems.Visibility = DetailKeys.Visibility = Visibility.Collapsed;
        if (mod is null || !_reports.TryGetValue(mod.Id, out var report)) return;

        static string Where(Mod m) => $"{m.Id} ({(m.Enabled ? "đang bật" : "đang tắt")})";
        var lines = report.Problems.Select(p => Loc.T("Lỗi: ") + p).ToList();
        if (_copies.TryGetValue(mod.Id, out var copies))
            lines.Add(Loc.T("Bản sao giống hệt của: ") + string.Join("; ", copies.Select(Where)));
        if (report.Repeated) lines.Add(Loc.T("Trong thư mục mod này có hai bộ file giống hệt nhau, chỉ cần một."));
        if (_overlaps.TryGetValue(mod.Id, out var overlaps))
            lines.AddRange(overlaps.Select(o => Loc.TF("Sửa chung {0} file với {1}, chỉ một bên có tác dụng.", o.Files, o.Other.Name)));
        DetailProblemText.Text = string.Join("\n", lines);
        DetailProblems.Visibility = lines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        var keys = PanelKeys.For(report, _game.Root);
        if (keys.Count == 0 && !report.HasPanel) return;
        DetailKeys.Visibility = Visibility.Visible;
        DetailKeyList.ItemsSource = keys.Select(Row).ToList();
        if (keys.Count > 0)
        {
            DetailKeyNote.Text = Loc.T("Thoát game trước khi đổi phím. Bản cũ được sao lưu.");
            return;
        }
        var readme = PanelKeys.FromReadme(mod.Folder);
        DetailKeyNote.Text = (readme.Count > 0 ? Loc.TF("Phím theo README của mod: {0}. ", string.Join(", ", readme)) : Loc.T("Mod không ghi phím nào trong README. "))
            + Loc.T("Phím nằm trong blueprint đã đóng gói nên launcher không đổi được; nếu bảng trong game có mục đổi phím thì đổi ở đó.");
    }

    static KeyRow Row(PanelKey key)
    {
        var current = key.Read();
        var hint = !key.CanWrite ? Loc.T("Chưa có file cấu hình. Vào game một lần để mod tạo file.")
            : !File.Exists(key.File) ? Loc.T("Đang dùng phím mặc định của mod.") : "";
        return new KeyRow(key, key.Label, current ?? "?", key.CanWrite, hint);
    }

    void ShowConflicts()
    {
        var lines = _overlaps.SelectMany(pair => pair.Value
                .Where(o => string.CompareOrdinal(pair.Key, o.Other.Id) < 0)
                .Select(o => Loc.TF("{0} và {1} sửa chung {2} file", _mods.First(m => m.Id == pair.Key).Name, o.Other.Name, o.Files)))
            .ToList();
        if (!_settings.OneModPerCharacter)
            lines.AddRange(_mods.Where(m => m.Enabled && m.Character != ModLibrary.Unsorted)
                .GroupBy(m => m.Character).Where(g => g.Count() > 1)
                .Select(g => Loc.TF("{0} đang bật {1} mod cùng lúc", g.Key, g.Count())));
        ConflictBox.Visibility = lines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ConflictText.Text = Loc.T("Xung đột mod: ") + string.Join("; ", lines.Take(2)) + (lines.Count > 2 ? Loc.TF("; và {0} mục nữa (xem bộ lọc Trùng)", lines.Count - 2) : "");

        var broken = _mods.Where(IsBroken).Select(m => Loc.TF("LỖI mod {0}: {1}", m.Name, string.Join(", ", _reports[m.Id].Problems)));
        var message = string.Join(Environment.NewLine, broken.Concat(lines.Select(l => Loc.T("TRÙNG: ") + l)));
        if (message.Length > 0 && message != _shownConflicts) Log(message);
        _shownConflicts = message;
    }
    void ShowCharacters()
    {
        static string Count(IReadOnlyCollection<Mod> mods) => $"{mods.Count(m => m.Enabled)}/{mods.Count}";
        var text = CharacterSearch.Text.Trim();
        var entries = new List<CharacterEntry> { new(null, Loc.T("Tất cả mod"), null, Count(_mods)) };
        foreach (var name in ModLibrary.Characters.Append(ModLibrary.Unsorted))
        {
            var own = _mods.Where(m => m.Character == name).ToList();
            if (own.Count > 0 && name.Contains(text, StringComparison.OrdinalIgnoreCase))
                entries.Add(new(name, name, CharacterIcon(name), Count(own)));
        }
        var refreshing = _refreshing;
        _refreshing = true;
        CharacterList.ItemsSource = entries;
        CharacterList.SelectedItem = entries.FirstOrDefault(e => e.Name == _character) ?? entries[0];
        _refreshing = refreshing;
    }

    static ScrollViewer? FindScroll(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if ((child as ScrollViewer ?? FindScroll(child)) is { } found) return found;
        }
        return null;
    }
    ImageSource? CharacterIcon(string name)
    {
        var list = Path.Combine(_app.Characters, "list.json");
        if (!File.Exists(list)) return null;
        using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(list));
        foreach (var item in json.RootElement.EnumerateArray())
        {
            if (item.GetProperty("name").GetString() != name) continue;
            var id = item.GetProperty("id").GetInt32();
            return new[] { ".webp", ".png" }
                .Select(extension => LoadImage(Path.Combine(_app.Characters, id + extension)))
                .FirstOrDefault(image => image is not null);
        }
        return null;
    }

    // Decoding the preview pictures again on every visit is what made pages slow to open.
    static readonly System.Collections.Concurrent.ConcurrentDictionary<(string, int), (DateTime Written, ImageSource Image)> Pictures = new();

    static ImageSource? LoadImage(string? path, int width = 520)
    {
        if (path is null || !File.Exists(path)) return null;
        var written = File.GetLastWriteTimeUtc(path);
        if (Pictures.TryGetValue((path, width), out var known) && known.Written == written) return known.Image;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            // Without this WPF keeps its own copy by address and would show a replaced picture unchanged.
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(path);
            image.DecodePixelWidth = width;
            image.EndInit();
            image.Freeze();
            Pictures[(path, width)] = (written, image);
            return image;
        }
        catch (Exception e) when (e is NotSupportedException or IOException or FormatException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    void ShowMods()
    {
        var text = SearchBox.Text.Trim();
        bool Matches(Mod m) => text.Length == 0
            || m.Name.Contains(text, StringComparison.OrdinalIgnoreCase)
            || ModLibrary.GroupOf(m).Contains(text, StringComparison.OrdinalIgnoreCase)
            || _settings.Notes.GetValueOrDefault(m.Id, "").Contains(text, StringComparison.OrdinalIgnoreCase);
        bool Passes(Mod m) =>
            FilterOn.IsChecked == true ? m.Enabled
            : FilterOff.IsChecked == true ? !m.Enabled
            : FilterDup.IsChecked == true ? IsDuplicate(m)
            : FilterBad.IsChecked == true ? IsBroken(m)
            : FilterPanel.IsChecked != true || HasPanel(m);
        var shown = _mods.Where(m => (_character is null || m.Character == _character) && Matches(m) && Passes(m));
        // 0: by character, 1: by name without groups, 2: by folder
        // Copies sit next to each other.
        var copiesTogether = FilterDup.IsChecked == true;
        if (copiesTogether) shown = shown.OrderBy(m => _reports[m.Id].Fingerprint, StringComparer.Ordinal).ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase);
        else if (SortBox.SelectedIndex == 1) shown = shown.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase);
        else if (SortBox.SelectedIndex == 2) shown = shown.OrderBy(m => m.Source);
        var view = new ListCollectionView(shown.ToList());
        if (SortBox.SelectedIndex != 1 && !copiesTogether)
            view.GroupDescriptions.Add(new PropertyGroupDescription(SortBox.SelectedIndex == 2 ? nameof(Mod.Source) : nameof(Mod.Character)));
        ModList.ItemsSource = view;
        HeroCharacter.Text = Loc.TF("{0} · {1} mod đang hiện", _character ?? Loc.T("Tất cả nhân vật"), view.Count);
    }

    void ChangeView(Action action)
    {
        if (_initializing) return;
        Guard(() =>
        {
            action();
            Motion.FadeIn(ModList);
        });
    }

    void OnStatusFilter(object sender, RoutedEventArgs e) => ChangeView(ShowMods);

    void OnSort(object sender, SelectionChangedEventArgs e) => ChangeView(ShowMods);

    void OnCharacterSearch(object sender, TextChangedEventArgs e) => Guard(ShowCharacters);

    void OnToggleLog(object sender, RoutedEventArgs e)
    {
        LogPanel.Visibility = LogPanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (LogPanel.Visibility != Visibility.Visible) return;
        Motion.FadeIn(LogPanel);
        LogBox.ScrollToEnd();
    }

    void OpenDetail()
    {
        if (DetailDrawer.Visibility == Visibility.Visible) return;
        DetailDrawer.Visibility = Visibility.Visible;
        Motion.FadeIn(DetailDrawer);
    }

    void OnTileMenu(object sender, RoutedEventArgs e)
    {
        var mod = (Mod)((FrameworkElement)sender).DataContext;
        ModList.SelectedItems.Clear();
        ModList.SelectedItem = mod;
        OpenDetail();
    }

    void OnTileDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(ModList, source) is not null) OpenDetail();
    }

    void OnCloseDetail(object sender, RoutedEventArgs e)
    {
        DetailDrawer.Visibility = Visibility.Collapsed;
        ModList.UnselectAll();
    }

    void OnUnloadAll(object sender, RoutedEventArgs e)
    {
        var count = _mods.Count(m => m.Enabled);
        if (count == 0 || MessageBox.Show(this, Loc.TF("Tắt cả {0} mod đang bật?", count), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        Change(() =>
        {
            foreach (var mod in _library.Scan().Where(m => m.Enabled)) _library.SetEnabled(mod, false);
        }, live: true);
    }
    void ShowDlss()
    {
        var gpu = Dlss5.ThisPc();
        GpuText.Text = $"Card: {string.Join(", ", Dlss5.GpuNames())}  →  " +
            (gpu == GpuClass.Unsupported ? Loc.T("không hỗ trợ DLSS5") : gpu.ToString());
        var pack = gpu == GpuClass.Unsupported ? null : _dlss.Load(gpu);
        Dlss5Dot.Fill = (Brush)FindResource(_dlss.IsInstalled ? "Good" : "Muted");
        Dlss5Text.Text =
            (pack is null ? Loc.T("Launcher chưa lưu gói nào cho card này. ") : Loc.TF("Đã lưu gói {0}: {1} file. ", gpu, pack.Files.Count)) +
            (_dlss.IsInstalled ? Loc.T("DLSS5 đang được launcher quản lý.") : Loc.T("Launcher chưa cài DLSS5 vào game."));
    }

    void OnCharacterSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshing || CharacterList.SelectedItem is not CharacterEntry entry) return;
        _character = entry.Name;
        ShowMods();
        Motion.FadeIn(ModList);
    }

    void OnModSelected(object sender, SelectionChangedEventArgs e)
    {
        var mod = ModList.SelectedItem as Mod;
        DetailPanel.Visibility = mod is null ? Visibility.Collapsed : Visibility.Visible;
        DetailEmpty.Visibility = mod is null ? Visibility.Visible : Visibility.Collapsed;
        // Refresh reselects the same mod, which must not replay the fade.
        if (mod is not null && mod.Id != _detailShown) Motion.FadeIn(DetailPanel);
        if (mod is not null || !_refreshing) _detailShown = mod?.Id;
        if (mod is null && !_refreshing) DetailDrawer.Visibility = Visibility.Collapsed;
        Preview.Source = LoadImage(mod?.Preview);
        CharacterBox.SelectedItem = mod?.Character;
        NameBox.Text = mod?.Name ?? "";
        GroupBox.Text = mod is null ? "" : ModLibrary.GroupOf(mod);
        NoteBox.Text = mod is null ? "" : _settings.Notes.GetValueOrDefault(mod.Id, "");
        ShowDetailReport(mod);
    }

    void OnToggle(object sender, RoutedEventArgs e)
    {
        var box = (CheckBox)sender;
        var mod = (Mod)box.DataContext;
        Change(() => _library.SetEnabled(mod, box.IsChecked == true), live: true);
    }

    void OnRefresh(object sender, RoutedEventArgs e) => Guard(Refresh);

    void OnInstall(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Mod|*.zip;*.7z;*.rar;*.pak", Multiselect = true };
        if (dialog.ShowDialog() == true) InstallAll(dialog.FileNames);
    }

    void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) InstallAll(paths);
    }

    void InstallAll(IReadOnlyCollection<string> paths)
    {
        foreach (var path in ModLibrary.CollapseSiblings(paths))
            Change(() => Log(Loc.T("Đã cài vào ") + _library.Install(path)));
    }

    void OnOnePerCharacter(object sender, RoutedEventArgs e) => Guard(() =>
    {
        _settings.OneModPerCharacter = OnePerCharacter.IsChecked == true;
        Files.WriteJson(_app.SettingsFile, _settings);
        ShowConflicts();
    });

    void OnSavePreset(object sender, RoutedEventArgs e) => Guard(() =>
    {
        var name = PresetBox.Text.Trim();
        if (name.Length == 0) throw new InvalidOperationException(Loc.T("Gõ tên preset vào ô trước."));
        _settings.Presets[name] = _mods.Where(m => m.Enabled).Select(m => m.Id).ToList();
        Files.WriteJson(_app.SettingsFile, _settings);
        PresetBox.ItemsSource = _settings.Presets.Keys.ToList();
        Log(Loc.TF("Đã lưu preset '{0}'.", name));
    });

    void OnApplyPreset(object sender, RoutedEventArgs e)
    {
        var name = PresetBox.Text.Trim();
        if (_settings.Presets.ContainsKey(name)) Change(() => _library.ApplyPreset(name));
    }

    void OnAssign(object sender, RoutedEventArgs e)
    {
        if (ModList.SelectedItem is not Mod mod || CharacterBox.SelectedItem is not string character) return;
        Guard(() =>
        {
            _settings.CharacterOverrides[mod.Id] = character;
            Files.WriteJson(_app.SettingsFile, _settings);
            Refresh();
        });
    }

    void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        if (ModList.SelectedItem is not Mod mod) return;
        var folder = Directory.Exists(mod.Folder) ? mod.Folder : Path.GetDirectoryName(mod.Folder)!;
        Guard(() => Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"")));
    }

    void OnDelete(object sender, RoutedEventArgs e)
    {
        if (ModList.SelectedItem is not Mod mod) return;
        if (MessageBox.Show(this, Loc.TF("Chuyển '{0}' vào Thùng rác?", mod.Name), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        Change(() => Recycle(mod));
    }

    void OnCapture(object sender, RoutedEventArgs e) =>
        Change(() => Log(Loc.TF("Đã lưu {0} file DLSS5 vào launcher.", _dlss.Capture(Dlss5.ThisPc()))));

    // The graphics page is reread afterwards, since these add or remove the ini its controls come from.
    void OnInstallDlss(object sender, RoutedEventArgs e)
    {
        Change(() =>
        {
            _dlss.Install(Dlss5.ThisPc());
            Log(Loc.T("Đã cài DLSS5."));
        });
        Guard(ShowGraphics);
    }

    void OnUninstallDlss(object sender, RoutedEventArgs e)
    {
        Change(() =>
        {
            var skipped = _dlss.Uninstall();
            Log(skipped.Count == 0 ? Loc.T("Đã gỡ DLSS5.") : Loc.T("Giữ lại vì đã bị thay đổi: ") + string.Join(", ", skipped));
        });
        Guard(ShowGraphics);
    }

    void OnPickGame(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { InitialDirectory = _game.Root };
        if (dialog.ShowDialog() != true) return;
        Guard(() =>
        {
            if (!new GamePaths(dialog.FolderName).IsValid)
                throw new DirectoryNotFoundException(Loc.T("Thư mục này không có SilverPalaceClient.exe."));
            _loader.Remove();
            _settings.GameRoot = dialog.FolderName;
            Files.WriteJson(_app.SettingsFile, _settings);
            Bind();
            Refresh();
        });
    }

    CancellationTokenSource? _playCancel;

    async void OnPlay(object sender, RoutedEventArgs e)
    {
        // While waiting for the game, this button is the way out.
        if (_playing) _playCancel?.Cancel();
        else await Play(modded: true);
    }

    void SetPlayWaiting(bool waiting)
    {
        PlayButton.IsEnabled = waiting;
        PlayLabel.Text = waiting ? Loc.T("Hủy chờ") : Loc.T("Chơi");
        PlayButton.ToolTip = waiting ? Loc.T("Không vào game nữa: bỏ chờ và trả mod về như cũ") : null;
    }

    async void OnPlayClean(object sender, RoutedEventArgs e) => await Play(modded: false);

    async Task Play(bool modded)
    {
        if (_playing) return;
        try
        {
            if (!_game.IsValid || GamePaths.IsGameRunning())
                throw new InvalidOperationException(Loc.T("Sai thư mục game hoặc game đang chạy."));
            var launcher = _game.LauncherExe ?? throw new FileNotFoundException(Loc.T("Không thấy Launcher.exe."));
            _playing = true;
            PlayButton.IsEnabled = PlayCleanButton.IsEnabled = false;

            if (_settings.ViAutoUpdate) await CheckViAsync(true);
            if (modded) await AutoUpdateAddonsAsync();
            if (modded)
            {
                _library.RestoreBypassed();
                // The old files come out first, or the newer ones would look like someone else's.
                _loader.Remove();
                foreach (var line in Importer.SyncLoader(_app, _localAppData)) Log(line);
                _loader.Deploy();
            }
            else
            {
                _loader.Remove();
                Log(Loc.TF("Tạm tắt {0} file pak.", _library.Bypass()));
            }
            Process.Start(new ProcessStartInfo(launcher) { WorkingDirectory = Path.GetDirectoryName(launcher), UseShellExecute = true });
            Log(Loc.T("Đã mở launcher game, bấm Play trong đó. Đóng launcher game hoặc bấm Hủy chờ nếu không chơi nữa."));

            _playCancel = new CancellationTokenSource();
            GameWait outcome;
            SetPlayWaiting(true);
            try
            {
                var folder = Path.GetDirectoryName(launcher)!;
                outcome = await PlayWatch.WaitForGame(GamePaths.IsGameRunning, () => PlayWatch.AnyRunningUnder(folder),
                    TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(15), TimeSpan.FromSeconds(1), _playCancel.Token);
            }
            finally
            {
                SetPlayWaiting(false);
                _playCancel.Dispose();
                _playCancel = null;
            }
            if (outcome != GameWait.Started)
            {
                Log(outcome switch
                {
                    GameWait.Cancelled => Loc.T("Đã hủy chờ game."),
                    GameWait.LauncherClosed => Loc.T("Launcher game đã đóng, chưa vào game. Đã bỏ chờ."),
                    _ => Loc.T("Không thấy game chạy sau 15 phút."),
                });
                return;
            }
            Log(Loc.T("Game đang chạy."));
            await WaitFor(() => !GamePaths.IsGameRunning(), Timeout.InfiniteTimeSpan);
            Log(Loc.T("Game đã thoát."));        }
        catch (Exception error) { Log(Loc.T("LỖI: ") + error.Message); }
        finally
        {
            if (_playing && !GamePaths.IsGameRunning())
                Guard(() =>
                {
                    _loader.Remove();
                    var restored = _library.RestoreBypassed();
                    if (restored > 0) Log(Loc.TF("Đã bật lại {0} file pak.", restored));
                    Refresh();
                });
            _playing = false;
            PlayButton.IsEnabled = PlayCleanButton.IsEnabled = true;
        }
    }
    static async Task<bool> WaitFor(Func<bool> condition, TimeSpan limit)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (limit != Timeout.InfiniteTimeSpan && watch.Elapsed > limit) return false;
            await Task.Delay(2000);
        }
        return true;
    }

    void OnRemoveLoader(object sender, RoutedEventArgs e) => Guard(() =>
    {
        if (GamePaths.IsGameRunning()) throw new InvalidOperationException(Loc.T("Đang chạy game, thoát game trước."));
        _loader.Remove();
        Log(Loc.T("Đã gỡ loader do launcher đặt."));
    });
}
