using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DoDoLauncher.Core;

namespace DoDoLauncher;

public sealed record HotkeyRow(GameHotkey Hotkey, string Current, string Header)
{
    public Visibility HeaderVisibility => Header.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
}

public sealed record ResourceRow(string Name, bool Ready, string State);

public partial class MainWindow
{
    Downloader _downloader = null!;
    bool _downloading;
    List<GalleryImage> _gallery = [];
    int _galleryIndex;

    // Mod folder

    ModVault _vault = null!;

    /// <summary>Asked once; a PC with no mods yet simply starts out with them next to the launcher.</summary>
    void OfferModFolder()
    {
        if (_settings.ModsInLauncher is not null || !_game.IsValid || GamePaths.IsGameRunning()) return;
        var move = !_vault.HasModsInGame || MessageBox.Show(this,
            Loc.TF("Chuyển mod vào thư mục của launcher?\n\n{0}\n\nThư mục mod trong game sẽ thành liên kết trỏ về đó, game vẫn đọc như cũ. ", _vault.Folder) +
            Loc.T("Trả lại được trong tab Cài đặt."), Title, MessageBoxButton.YesNo) == MessageBoxResult.Yes;
        if (move) MoveModsHere();
        else { _settings.ModsInLauncher = false; SaveSettings(); }
    }

    void MoveModsHere() => Change(() =>
    {
        _vault.Adopt();
        _settings.ModsInLauncher = true;
        Log(Loc.T("Mod đang nằm ở ") + _vault.Folder);
        ShowModFolder();
    });

    void ShowModFolder()
    {
        var linked = _game.IsValid && _vault.IsLinked;
        ModFolderText.Text = linked
            ? Loc.TF("{0}\nThư mục mod trong game đang trỏ về đây. Đừng xoá thư mục launcher khi chưa trả mod về.", _vault.Folder)
            : Loc.T("Mod đang nằm trong thư mục game.");
        ModFolderMove.Visibility = linked ? Visibility.Collapsed : Visibility.Visible;
        ModFolderBack.Visibility = linked ? Visibility.Visible : Visibility.Collapsed;
    }

    void OnModFolderMove(object sender, RoutedEventArgs e) => MoveModsHere();

    void OnModFolderBack(object sender, RoutedEventArgs e) => Change(() =>
    {
        _vault.Release();
        _settings.ModsInLauncher = false;
        Log(Loc.T("Đã trả mod về thư mục game."));
        ShowModFolder();
    });

    void OnModFolderOpen(object sender, RoutedEventArgs e) =>
        Open(_game.IsValid && _vault.IsLinked ? _vault.Folder : _game.Paks);

    // Downloads

    /// <summary>One download job at a time; its files show on the download page.</summary>
    async Task Download(string what, Func<IProgress<double>, Task> work)
    {
        if (_downloading)
        {
            Log(Loc.T("Đang tải thứ khác, đợi xong rồi bấm lại."));
            return;
        }
        _downloading = true;
        Log(Loc.TF("Đang tải {0}...", what));
        try { await work(new Progress<double>()); }
        catch (Exception error) { Log(Loc.TF("LỖI tải {0}: {1}", what, error.Message)); }
        finally
        {
            _downloading = false;
            Guard(ShowResources);
        }
    }

    /// <summary>Fetches the small pieces nothing else on this PC provided.</summary>
    async Task EnsureResourcesAsync()
    {
        var missing = new List<(string Name, Func<Task> Get)>();
        if (!_downloader.HasLoader || !_downloader.HasAddonDefs) missing.Add((Loc.T("loader mod và danh sách addon"), () => _downloader.GetAurora(false)));
        if (!_downloader.HasSevenZip) missing.Add(("7-Zip", _downloader.GetSevenZip));
        if (!_downloader.HasIcons) missing.Add((Loc.T("icon nhân vật"), _downloader.GetIcons));
        if (missing.Count == 0) return;

        await Download(Loc.T("tài nguyên còn thiếu"), async progress =>
        {
            var done = 0;
            foreach (var (name, get) in missing)
            {
                // One server being unreachable must not stop the others.
                try
                {
                    await get();
                    Log(Loc.T("Đã tải ") + name + ".");
                }
                catch (Exception error) { Log(Loc.TF("LỖI tải {0}: {1}", name, error.Message)); }
                progress.Report((double)++done / missing.Count);
            }
            _addons = _addonStore.Load();
            if (_game.IsValid) Refresh();
        });
    }

    void ShowResources()
    {
        static ResourceRow Row(string name, bool ready, string? detail = null) => new(name, ready, detail ?? (ready ? Loc.T("Đã có") : Loc.T("Thiếu")));
        var gpu = Dlss5.ThisPc();
        var pack = gpu == GpuClass.Unsupported ? null : _dlss.Load(gpu);
        var filters = _filters.Info();
        ResourceList.ItemsSource = new[]
        {
            Row("Loader mod (Everlight)", _downloader.HasLoader),
            Row(Loc.T("Danh sách addon"), _downloader.HasAddonDefs),
            Row(Loc.T("7-Zip (mở .7z, .rar)"), _downloader.HasSevenZip),
            Row(Loc.T("Icon nhân vật"), _downloader.HasIcons),
            Row(Loc.T("Bộ filter ReShade"), filters is not null, filters is null ? Loc.T("Chưa tải") : filters.Full ? Loc.T("Đã có (đầy đủ)") : Loc.T("Đã có (bản preset)")),
            Row(Loc.T("Gói DLSS5"), pack is not null, pack is not null ? Loc.T("Đã có") : gpu == GpuClass.Unsupported ? Loc.T("Card không hỗ trợ") : Loc.T("Chưa tải")),
        };
    }

    async void OnGetMissing(object sender, RoutedEventArgs e)
    {
        await EnsureResourcesAsync();
        if (_filters.Info() is null) await DownloadFilters("presets");
        ShowResources();
        Log(Loc.T("Đã kiểm tra tài nguyên."));
    }

    async void OnUpdateLoader(object sender, RoutedEventArgs e)
    {
        if (GamePaths.IsGameRunning())
        {
            Log(Loc.T("LỖI: đang chạy game, thoát game trước."));
            return;
        }
        await Download(Loc.T("loader mới nhất"), async _ =>
        {
            // The deployed copy has to come out before the stored one changes under it.
            _loader.Remove();
            await _downloader.GetAurora(true, new Progress<string>(name => Log(Loc.T("Đang tải ") + name)));
            _addons = _addonStore.Load();
            Log(Loc.T("Loader và danh sách addon đã mới nhất."));
        });
    }

    async void OnDownloadDlss(object sender, RoutedEventArgs e)
    {
        var gpu = Dlss5.ThisPc();
        if (gpu == GpuClass.Unsupported)
        {
            Log(Loc.T("LỖI: máy này không có card RTX."));
            return;
        }
        try
        {
            var entry = (await Downloader.Catalog()).First(c => c.Id == Dlss5.PackId(gpu));
            if (MessageBox.Show(this, Loc.TF("Tải gói DLSS5 v{0} ({1:0} MB)?", entry.Version, entry.Size / 1048576.0)
                    + (_dlss.Load(gpu) is null ? "" : Loc.T(" Gói đang lưu trong launcher sẽ được thay.")), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            await Download(Loc.T("gói DLSS5"), async progress =>
            {
                var pack = await _downloader.GetPack(entry, progress);
                var count = await Task.Run(() => _dlss.ImportPack(pack, gpu));
                File.Delete(pack);
                Log(Loc.TF("Đã lưu gói DLSS5: {0} file. Bấm '2. Cài DLSS5' để cài vào game.", count));
                ShowDlss();
            });
        }
        catch (Exception error) { Log(Loc.T("LỖI: ") + error.Message); }
    }

    // Hotkeys

    void ShowHotkeys()
    {
        var ini = _graphics.HasReShade ? _graphics.Open() : null;
        var rows = new List<HotkeyRow>();
        var used = new List<(string Keys, string Label)>();
        var group = "";
        foreach (var hotkey in Hotkeys.All)
        {
            if (ini is null) break;
            var (vk, ctrl, shift, alt) = hotkey.Parse(ini.Get(hotkey.Section, hotkey.Key));
            var text = vk == 0 ? Loc.T("(không)") : DescribeHotkey($"{vk},{(ctrl ? 1 : 0)},{(shift ? 1 : 0)},{(alt ? 1 : 0)}");
            if (vk != 0) used.Add((text, hotkey.Label));
            rows.Add(new HotkeyRow(hotkey, text, hotkey.Group == group ? "" : hotkey.Group));
            group = hotkey.Group;
        }
        HotkeyList.ItemsSource = rows;

        var mods = _game.IsValid
            ? _mods.SelectMany(m => _reports.TryGetValue(m.Id, out var report) ? PanelKeys.For(report, _game.Root) : [])
                .Concat(PanelKeys.ForFreeCam(_game.Win64))
                .DistinctBy(k => (k.File, k.Line)).ToList()
            : [];
        ModKeyList.ItemsSource = mods.Select(Row).ToList();
        ModKeyHeader.Visibility = mods.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var key in mods)
            if (key.Read() is { Length: > 0 } value) used.Add((value, key.Label));

        var clashes = used.GroupBy(u => u.Keys, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1)
            .Select(g => $"{g.Key}: {string.Join(", ", g.Select(x => x.Label))}").ToList();
        var notice = ini is null ? Loc.T("Chưa cài ReShade nên chưa có phím của DLSS5 và filter. ")
            : clashes.Count > 0 ? Loc.T("Trùng phím. ") + string.Join("; ", clashes) : "";
        HotkeyNotice.Text = notice;
        HotkeyNoticeBox.Visibility = notice.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ModKeyNote.Text = Loc.T("Phím của mod khác nằm trong blueprint đã đóng gói nên launcher không đổi được.");
    }

    void SetHotkey(object sender, Func<GameHotkey, string> value)
    {
        var hotkey = ((HotkeyRow)((FrameworkElement)sender).DataContext).Hotkey;
        Change(() =>
        {
            _graphics.Apply(new Dictionary<(string, string), string> { [(hotkey.Section, hotkey.Key)] = value(hotkey) });
            Log(Loc.T("Đã đổi phím: ") + hotkey.Label);
        });
        Guard(ShowHotkeys);
    }

    void CaptureHotkey(object sender, Key key)
    {
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt
            or Key.LWin or Key.RWin) return;
        var m = Keyboard.Modifiers;
        SetHotkey(sender, hotkey => hotkey.Format(KeyInterop.VirtualKeyFromKey(key),
            m.HasFlag(ModifierKeys.Control), m.HasFlag(ModifierKeys.Shift), m.HasFlag(ModifierKeys.Alt)));
    }

    void OnSettingKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        // Tab and Esc stay with the window so the box can be left by keyboard.
        if (key is Key.Tab or Key.Escape) return;
        e.Handled = true;
        CaptureHotkey(sender, key);
    }

    // Windows only reports PrintScreen when it is released.
    void OnSettingKeyUp(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key != Key.Snapshot) return;
        e.Handled = true;
        CaptureHotkey(sender, key);
    }

    void OnHotkeyClear(object sender, RoutedEventArgs e) => SetHotkey(sender, h => h.Format(0, false, false, false));
    void OnHotkeyDefault(object sender, RoutedEventArgs e) => SetHotkey(sender, h => h.Default);

    // GameBanana pictures

    void ShowGallery(List<GalleryImage> images)
    {
        _gallery = images;
        _galleryIndex = 0;
        GalleryCount.Text = images.Count > 1 ? Loc.TF("{0} ảnh · bấm vào ảnh để phóng to", images.Count) : "";
        Gallery.Visibility = images.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        Gallery.ItemsSource = images;
        if (images.Count > 0) Gallery.SelectedIndex = 0;
    }

    /// <summary>Shows the small picture at once, then the full one with its progress.</summary>
    static async Task ShowPicture(Image view, TextBlock status, GalleryImage picture, Func<bool> stillWanted)
    {
        view.Source = null;
        status.Text = Loc.T("Đang tải ảnh...");
        var full = Remote.Load(picture.Full, 0, new Progress<long>(n =>
        {
            if (stillWanted() && status.Text.Length > 0) status.Text = Loc.TF("Đang tải ảnh... {0:0.0} MB", n / 1048576.0);
        }));
        if (picture.Thumbnail != picture.Full)
        {
            var small = await Remote.Load(picture.Thumbnail);
            if (stillWanted() && view.Source is null) view.Source = small;
        }
        var image = await full;
        if (!stillWanted()) return;
        if (image is not null) view.Source = image;
        status.Text = image is not null ? "" : Loc.T("Không tải được ảnh. Bấm để thử lại.");
    }

    void ShowDetailPicture()
    {
        var index = _galleryIndex;
        var picture = _gallery[index];
        _ = ShowPicture(OnlineImage, ImageStatus, picture, () => _galleryIndex < _gallery.Count && ReferenceEquals(_gallery[_galleryIndex], picture));
    }

    void OnGallerySelected(object sender, SelectionChangedEventArgs e)
    {
        e.Handled = true;
        if (Gallery.SelectedIndex < 0) return;
        _galleryIndex = Gallery.SelectedIndex;
        ShowDetailPicture();
    }

    void ShowLight(int index)
    {
        if (_gallery.Count == 0) return;
        _galleryIndex = (index % _gallery.Count + _gallery.Count) % _gallery.Count;
        Gallery.SelectedIndex = _galleryIndex;
        var picture = _gallery[_galleryIndex];
        LightCount.Text = $"{_galleryIndex + 1} / {_gallery.Count}";
        LightBox.Visibility = Visibility.Visible;
        _ = ShowPicture(LightImage, LightStatus, picture,
            () => LightBox.Visibility == Visibility.Visible && _galleryIndex < _gallery.Count && ReferenceEquals(_gallery[_galleryIndex], picture));
    }

    void OnThumbnailClick(object sender, MouseButtonEventArgs e) =>
        ShowLight(_gallery.IndexOf((GalleryImage)((FrameworkElement)sender).DataContext));

    void OnZoomImage(object sender, MouseButtonEventArgs e)
    {
        if (ImageStatus.Text.StartsWith(Loc.T("Không"), StringComparison.Ordinal)) ShowDetailPicture();
        else ShowLight(_galleryIndex);
    }

    void OnLightImage(object sender, MouseButtonEventArgs e)
    {
        if (LightStatus.Text.StartsWith(Loc.T("Không"), StringComparison.Ordinal)) ShowLight(_galleryIndex);
    }

    void OnLightPrevious(object sender, RoutedEventArgs e) => ShowLight(_galleryIndex - 1);
    void OnLightNext(object sender, RoutedEventArgs e) => ShowLight(_galleryIndex + 1);
    void OnLightClose(object sender, RoutedEventArgs e) => LightBox.Visibility = Visibility.Collapsed;

    void OnLightKey(object sender, KeyEventArgs e)
    {
        if (LightBox.Visibility != Visibility.Visible) return;
        if (e.Key == Key.Escape) LightBox.Visibility = Visibility.Collapsed;
        else if (e.Key == Key.Left) ShowLight(_galleryIndex - 1);
        else if (e.Key == Key.Right) ShowLight(_galleryIndex + 1);
        else return;
        e.Handled = true;
    }
}
