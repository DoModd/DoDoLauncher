using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;
using DoDoLauncher.Core;

namespace DoDoLauncher;

public sealed record FilterCard(FilterPreset? Preset, string File, string Title, ImageSource? Picture, bool Active, bool CanApply)
{
    public string Flags => string.Join(" · ", new[]
    {
        Active ? Loc.T("Đang dùng") : null, Preset?.Mine == true ? Loc.T("Của tôi") : null, Preset?.Edited == true ? Loc.T("Đã chỉnh trong game") : null,
    }.OfType<string>());
    public Visibility FlagVisibility => Flags.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string CostDots => Preset is null ? "—" : new string('●', Preset.Cost) + new string('○', 3 - Preset.Cost);
    public string CostName => Preset?.Cost switch { 3 => Loc.T("Nặng"), 2 => Loc.T("Vừa"), 1 => Loc.T("Nhẹ"), _ => Loc.T("Không tốn hiệu năng") };
    public string TagText => Preset is null ? Loc.T("Ảnh gốc") : string.Join(" · ", Preset.Tags);
    public string EffectText => Preset is null ? Loc.T("Chỉ giữ DLSS5 và frame gen")
        : Preset.Effects.Count > 0 ? string.Join(", ", Preset.Effects) : Loc.T("Hiệu ứng tuỳ chỉnh");
    public string Note => Preset?.Note ?? "";
    public string? NoteTip => Note.Length > 0 ? Note : null;
    public string MissingText => Preset?.Missing.Count > 0 ? Loc.TF("Thiếu {0} shader: {1}", Preset.Missing.Count, string.Join(", ", Preset.Missing)) : "";
    public Visibility MissingVisibility => MissingText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility DeleteVisibility => Preset?.Mine == true ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ToolsVisibility => Preset is null ? Visibility.Collapsed : Visibility.Visible;
    public string Action => Active ? Loc.T("Đã áp dụng") : Loc.T("Áp dụng");
}

public partial class MainWindow
{
    static string MineTag => Loc.T("Của tôi");
    FilterLibrary _filters = null!;
    List<FilterPreset> _presets = [];
    string _tag = "";
    CatalogEntry? _filterUpdate;
    bool _showingFilters;

    void ShowFilters()
    {
        _presets = _filters.List();
        var info = _filters.Info();
        var live = GamePaths.IsGameRunning() ? _filters.LivePreset() : null;
        var current = live ?? _filters.Current();

        FilterText.Text = info is null
            ? Loc.T("Launcher chưa có bộ filter. Bản cơ bản khoảng 24 MB, bản đầy đủ khoảng 292 MB.")
            : $"{(info.Version is null ? "Không rõ phiên bản" : "v" + info.Version)} · {(info.Full ? "bản đầy đủ" : "bản preset")} · " +
              $"{info.Presets} preset · {info.Shaders} shader · {info.Textures} texture · {info.Size / 1048576.0:0} MB";
        FilterCurrent.Text = !_filters.HasReShade ? Loc.T("Chưa cài ReShade")
            : current is null ? Loc.T("Chưa chọn")
            : current.Equals(FilterLibrary.Off, StringComparison.OrdinalIgnoreCase) ? Loc.T("Đã tắt filter")
            : _presets.FirstOrDefault(p => p.File.Equals(current, StringComparison.OrdinalIgnoreCase))?.Title ?? current;
        FilterLive.Text = !GamePaths.IsGameRunning() ? ""
            : live is not null ? Loc.T("Game đang chạy: bấm Áp dụng là đổi ngay") : Loc.T("Game đang chạy, không thấy addon đổi filter");

        var notice = !_filters.HasReShade ? Loc.T("Filter chạy bằng ReShade. Cài DLSS5 ở tab 'DLSS5 và Frame Gen' trước.")
            : info is not null && _filters.NeedsSync() ? Loc.T("Có filter chưa được chép vào game. Bấm 'Đồng bộ vào game'.")
            : "";
        if (_filterUpdate is not null && _filterUpdate.Version != info?.Version)
            notice = Loc.TF("Máy chủ có bộ filter v{0} (bản preset {1:0} MB). {2}", _filterUpdate.Version, _filterUpdate.Size / 1048576.0, notice);
        FilterNotice.Text = notice;
        FilterNoticeBox.Visibility = notice.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        FilterGetButton.Content = info is null ? Loc.T("Tải bộ filter") : Loc.T("Cập nhật bộ filter");
        FilterFullButton.Visibility = info?.Full == true ? Visibility.Collapsed : Visibility.Visible;
        FilterRemoveButton.Visibility = info is null ? Visibility.Collapsed : Visibility.Visible;

        string Key(string name) => DescribeHotkey(_filters.HasReShade ? _graphics.Open().Get("INPUT", name) : null);
        FilterLegend.Text = Loc.T("Chấm tròn là mức tốn hiệu năng: ● nhẹ, ●● vừa, ●●● nặng.")
            + (_filters.HasReShade ? Loc.TF("  Trong game: {0} / {1} đổi preset kế tiếp / trước.", Key("KeyNextPreset"), Key("KeyPreviousPreset")) : "");

        ShowTags();
        ShowCards(current);
        ShowCompare();
    }

    Task PrepareFilterPicturesAsync()
    {
        var filters = _filters;
        var dlss = DlssPreview.IsChecked == true;
        return Task.Run(() =>
        {
            try
            {
                foreach (var file in filters.List().Select(p => p.File).Append(FilterLibrary.Off))
                    LoadImage(filters.Preview(file, dlss), 420);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                // The page reports the same problem when it is opened.
            }
        });
    }

    void ShowTags()
    {
        var tags = _presets.SelectMany(p => p.Tags).Distinct().ToList();
        if (_presets.Any(p => p.Mine)) tags.Add(MineTag);
        if (!tags.Contains(_tag)) _tag = "";
        TagPanel.Children.Clear();
        foreach (var tag in tags.Prepend(""))
        {
            var button = new RadioButton
            {
                Style = (Style)FindResource("Segment"), GroupName = "FilterTag", Content = tag.Length == 0 ? Loc.T("Tất cả") : tag,
                IsChecked = tag == _tag, Tag = tag, Margin = new Thickness(0, 0, 4, 4),
            };
            button.Checked += (sender, _) =>
            {
                _tag = (string)((RadioButton)sender).Tag;
                Guard(() => ShowCards(FilterCurrentFile()));
            };
            TagPanel.Children.Add(button);
        }
    }

    string? FilterCurrentFile() => (GamePaths.IsGameRunning() ? _filters.LivePreset() : null) ?? _filters.Current();

    void ShowCards(string? current)
    {
        var text = FilterSearch.Text.Trim();
        bool Matches(FilterPreset p) => (_tag.Length == 0 || (_tag == MineTag ? p.Mine : p.Tags.Contains(_tag)))
            && (text.Length == 0 || new[] { p.Title, p.File }.Concat(p.Tags).Concat(p.Effects)
                .Any(x => x.Contains(text, StringComparison.OrdinalIgnoreCase)));
        var dlss = DlssPreview.IsChecked == true;
        FilterCard Card(FilterPreset? p, string file, string title) => new(p, file, title,
            LoadImage(_filters.Preview(file, dlss), 420), file.Equals(current, StringComparison.OrdinalIgnoreCase),
            _filters.HasReShade && !file.Equals(current, StringComparison.OrdinalIgnoreCase));

        var cards = _presets.Where(Matches).Select(p => Card(p, p.File, p.Title)).ToList();
        if (_tag.Length == 0 && text.Length == 0) cards.Add(Card(null, FilterLibrary.Off, Loc.T("Tắt filter")));
        FilterList.ItemsSource = cards;
    }

    void ShowCompare()
    {
        var pictures = _presets.Select(p => (p.File, p.Title)).Prepend((File: FilterLibrary.Off, Title: Loc.T("Ảnh gốc")))
            .Where(p => _filters.Preview(p.File, false) is not null)
            .Select(p => new CompareChoice(p.File, p.Title)).ToList();
        var left = (LeftFilter.SelectedItem as CompareChoice)?.File;
        var right = (RightFilter.SelectedItem as CompareChoice)?.File;

        _showingFilters = true;
        LeftFilter.ItemsSource = pictures;
        RightFilter.ItemsSource = pictures;
        LeftFilter.SelectedItem = pictures.FirstOrDefault(p => p.File == left) ?? pictures.FirstOrDefault();
        RightFilter.SelectedItem = pictures.FirstOrDefault(p => p.File == right) ?? pictures.Skip(1).FirstOrDefault();
        _showingFilters = false;

        CompareExpander.Visibility = pictures.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        ShowComparePictures();
    }

    void ShowComparePictures()
    {
        var dlss = DlssPreview.IsChecked == true;
        ImageSource? Picture(ComboBox box, ComboBox other)
        {
            if (box.SelectedItem is not CompareChoice choice) return null;
            // Some presets are photographed in their own scene; "original" has to match it.
            var original = choice.File == FilterLibrary.Off && other.SelectedItem is CompareChoice partner
                ? _filters.Original(partner.File, dlss) : null;
            return LoadImage(original ?? _filters.Preview(choice.File, dlss), 1280);
        }
        LeftImage.Source = Picture(LeftFilter, RightFilter);
        RightImage.Source = Picture(RightFilter, LeftFilter);
        MoveSplit();
    }

    void MoveSplit()
    {
        var x = CompareBox.ActualWidth * CompareSlider.Value / 100;
        LeftImage.Clip = new RectangleGeometry(new Rect(0, 0, Math.Max(x, 0), CompareBox.ActualHeight));
        CompareLine.Margin = new Thickness(Math.Max(x - 1, 0), 0, 0, 0);
    }

    void OnCompareSize(object sender, SizeChangedEventArgs e) => MoveSplit();
    void OnCompareSlider(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (CompareBox is not null) MoveSplit();
    }

    void OnCompareMouse(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || CompareBox.ActualWidth <= 0) return;
        CompareBox.CaptureMouse();
        CompareSlider.Value = Math.Clamp(e.GetPosition(CompareBox).X / CompareBox.ActualWidth * 100, 0, 100);
    }

    void OnCompareRelease(object sender, MouseButtonEventArgs e) => CompareBox.ReleaseMouseCapture();

    void OnCompareChanged(object sender, SelectionChangedEventArgs e)
    {
        e.Handled = true;
        if (!_showingFilters) Guard(ShowComparePictures);
    }

    void OnCompareSwap(object sender, RoutedEventArgs e) =>
        (LeftFilter.SelectedIndex, RightFilter.SelectedIndex) = (RightFilter.SelectedIndex, LeftFilter.SelectedIndex);

    void OnDlssPreview(object sender, RoutedEventArgs e) => Guard(ShowFilters);
    void OnFilterSearch(object sender, TextChangedEventArgs e) => Guard(() => ShowCards(FilterCurrentFile()));

    static FilterCard FilterOf(object sender) => (FilterCard)((FrameworkElement)sender).DataContext;

    async void OnSelectFilter(object sender, RoutedEventArgs e)
    {
        var card = FilterOf(sender);
        if (!GamePaths.IsGameRunning())
        {
            Change(() => { _filters.Apply(card.File); Log(Loc.T("Đã chọn filter: ") + card.Title); });
            Guard(ShowFilters);
            return;
        }
        try
        {
            if (_filters.LivePreset() is null)
                throw new InvalidOperationException(Loc.T("Đang chạy game mà addon đổi filter không hoạt động, thoát game rồi chọn."));
            Log(await _filters.ApplyLive(card.File)
                ? Loc.T("Đã đổi filter ngay trong game: ") + card.Title
                : Loc.T("Đã gửi yêu cầu nhưng game chưa xác nhận: ") + card.Title);
        }
        catch (Exception error) { Log(Loc.T("LỖI: ") + error.Message); }
        Guard(ShowFilters);
    }

    void OnInstallFilters(object sender, RoutedEventArgs e)
    {
        Change(() => Log(Loc.TF("Đã chép {0} file filter vào game.", _filters.Sync())));
        Guard(ShowFilters);
    }

    void OnImportFilter(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Filter|*.ini;*.zip;*.sppack", Multiselect = true };
        if (dialog.ShowDialog() == true) ImportFilters(dialog.FileNames);
    }

    void OnFilterDrop(object sender, DragEventArgs e)
    {
        // Without this the window would try to install the files as mods.
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) ImportFilters(paths);
    }

    void ImportFilters(IEnumerable<string> paths)
    {
        foreach (var path in paths) Guard(() => Log(Loc.TF("Đã nhập {0} mục từ {1}.", _filters.Import(path), Path.GetFileName(path))));
        if (_filters.HasReShade && !GamePaths.IsGameRunning()) Guard(() => _filters.Sync());
        Guard(ShowFilters);
    }

    void OnOpenPresets(object sender, RoutedEventArgs e)
    {
        var folder = Directory.Exists(_filters.GamePresets) ? _filters.GamePresets : Path.Combine(_filters.Store, "Presets");
        if (Directory.Exists(folder)) Open(folder);
        else Log(Loc.T("Chưa có thư mục preset."));
    }

    void OnFilterDelete(object sender, RoutedEventArgs e)
    {
        var card = FilterOf(sender);
        if (MessageBox.Show(this, Loc.TF("Chuyển preset '{0}' vào Thùng rác?", card.Title), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        Change(() =>
        {
            foreach (var file in new[] { Path.Combine(_filters.GamePresets, card.File), Path.Combine(_filters.UserStore, "Presets", card.File) })
                if (File.Exists(file)) FileSystem.DeleteFile(file, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
        });
        Guard(ShowFilters);
    }

    void OnFilterRemovePack(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, Loc.T("Xoá bộ filter đã tải trong launcher (chuyển vào Thùng rác)? Filter đã chép vào game và preset của bạn vẫn giữ."),
                Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        Guard(() =>
        {
            FileSystem.DeleteDirectory(_filters.Store, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
            ShowFilters();
        });
    }

    void OnCoverPick(object sender, RoutedEventArgs e)
    {
        var card = FilterOf(sender);
        var dialog = new OpenFileDialog { Filter = Loc.T("Ảnh|*.png;*.jpg;*.jpeg;*.webp") };
        if (dialog.ShowDialog() != true) return;
        Guard(() => { _filters.SetCover(card.File, dialog.FileName); ShowFilters(); });
    }

    void OnCoverShot(object sender, RoutedEventArgs e)
    {
        var card = FilterOf(sender);
        Guard(() =>
        {
            var shot = Screenshots().FirstOrDefault() ?? throw new FileNotFoundException(Loc.T("Chưa có ảnh chụp nào."));
            _filters.SetCover(card.File, shot);
            ShowFilters();
        });
    }

    void OnCoverReset(object sender, RoutedEventArgs e) => Guard(() =>
    {
        _filters.ClearCover(FilterOf(sender).File);
        ShowFilters();
    });

    async void OnFilterCheck(object sender, RoutedEventArgs e)
    {
        try
        {
            _filterUpdate = (await Downloader.Catalog()).First(c => c.Id == "reshade-filters" && c.Edition != "full");
            var have = _filters.Info()?.Version;
            Log(have == _filterUpdate.Version ? Loc.TF("Bộ filter v{0} là mới nhất.", have) : Loc.TF("Máy chủ đang có bộ filter v{0}.", _filterUpdate.Version));
            ShowFilters();
        }
        catch (Exception error) { Log(Loc.T("LỖI: ") + error.Message); }
    }

    async void OnFilterDownload(object sender, RoutedEventArgs e) => await DownloadFilters("presets");
    async void OnFilterDownloadFull(object sender, RoutedEventArgs e) => await DownloadFilters("full");

    Task DownloadFilters(string edition) => Download(Loc.T("bộ filter"), async progress =>
    {
        var entry = (await Downloader.Catalog()).First(c => c.Id == "reshade-filters" && (c.Edition ?? "presets") == edition);
        var pack = await _downloader.GetPack(entry, progress);
        var count = await Task.Run(() => _filters.Unpack(pack, entry.Version));
        File.Delete(pack);
        _filterUpdate = entry;
        Log(Loc.TF("Đã tải bộ filter v{0}: {1} file.", entry.Version, count));
        if (_filters.HasReShade && !GamePaths.IsGameRunning())
            Log(Loc.TF("Đã chép {0} file filter vào game.", await Task.Run(_filters.Sync)));
        ShowFilters();
    });
}

public sealed record CompareChoice(string File, string Title);
