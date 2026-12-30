using System.Windows;
using System.Windows.Controls;
using DoDoLauncher.Core;
using Microsoft.VisualBasic.FileIO;

namespace DoDoLauncher;

public sealed record AddonCard(AddonDef Addon, string Author, string Version, string Status, string Action,
    bool CanAct, bool Installed, bool Outdated, bool Auto)
{
    public bool CanAuto => !Addon.IsPlugin;
}

public partial class MainWindow
{
    AddonStore _addonStore = null!;
    List<AddonDef> _addons = [];
    readonly Dictionary<string, (string Version, OnlineFile File)> _latest = [];
    bool _addonBusy;

    void ShowAddons()
    {
        var states = _addonStore.States();
        var cards = _addons.Select(a => Card(a, states.GetValueOrDefault(a.Id))).ToList();
        AddonList.ItemsSource = cards;
        AddonCount.Text = Loc.TF("{0} addon · {1} đã cài", cards.Count, cards.Count(c => c.Installed));
        AddonEmpty.Visibility = cards.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    AddonCard Card(AddonDef addon, AddonState? state)
    {
        var installed = addon.IsPlugin ? _addonStore.PluginInstalled(addon) : AddonStore.Installed(addon, _mods).Count > 0;
        var latest = _latest.TryGetValue(addon.Id, out var found) ? found : default;
        var version = addon.IsPlugin ? addon.Version : latest.Version ?? addon.Version;
        var outdated = installed && (addon.IsPlugin
            ? state is not null && state.Version != addon.Version
            : latest.File is not null && state is not null && latest.File.Added > state.Added);
        var unknown = installed && state is null;
        var status = !installed ? Loc.T("Chưa cài") : outdated ? Loc.T("Có bản mới") : unknown ? Loc.T("Đã cài, chưa rõ bản nào") : Loc.T("Đã cài");
        var action = !installed ? Loc.T("Cài") : outdated || unknown ? Loc.T("Cập nhật") : Loc.T("Cài lại");
        return new AddonCard(addon, Loc.T("bởi ") + addon.Author, "v" + version.TrimStart('v'), status, action, !_addonBusy,
            installed, outdated, _settings.AutoAddons.Contains(addon.Id));
    }

    async Task CheckAddonsAsync()
    {
        foreach (var addon in _addons.Where(a => !a.IsPlugin && a.ModId > 0 && !_latest.ContainsKey(a.Id)).ToList())
        {
            try
            {
                var (version, files) = await GameBanana.GetProfile(addon.ModId);
                if (AddonStore.PickFile(addon, files) is not { } file) continue;
                // A mod page can hold several products; the file name then carries this one's version (v034 = 0.3.4).
                if (addon.Match is not null && System.Text.RegularExpressions.Regex.Match(file.Name, @"-v(\d)(\d)(\d)\.") is { Success: true } m)
                    version = $"{m.Groups[1]}.{m.Groups[2]}.{m.Groups[3]}";
                _latest[addon.Id] = (version.TrimStart('v'), file);
                ShowAddons();
            }
            catch (Exception e)
            {
                Log(Loc.TF("Không xem được bản mới của {0}: {1}", addon.Name, e.Message));
            }
        }
    }

    async Task AutoUpdateAddonsAsync()
    {
        if (_settings.AutoAddons.Count == 0 || GamePaths.IsGameRunning()) return;
        await CheckAddonsAsync();
        var states = _addonStore.States();
        foreach (var addon in _addons.Where(a => _settings.AutoAddons.Contains(a.Id)).ToList())
            if (Card(addon, states.GetValueOrDefault(addon.Id)).Outdated)
                await InstallAddonAsync(addon, ask: false);
    }

    async Task InstallAddonAsync(AddonDef addon, bool ask)
    {
        if (_addonBusy) return;
        string? download = null;
        _addonBusy = true;
        ShowAddons();
        try
        {
            if (!_game.IsValid || GamePaths.IsGameRunning()) throw new InvalidOperationException(Loc.T("Thoát game trước."));
            if (addon.IsPlugin)
            {
                download = await InstallPluginAddonAsync(addon);
                return;
            }
            if (!_latest.ContainsKey(addon.Id)) await CheckAddonsAsync();
            if (!_latest.TryGetValue(addon.Id, out var latest)) throw new InvalidOperationException(Loc.T("Không tìm được file trên GameBanana."));

            Log(Loc.TF("Đang tải {0} {1}...", addon.Name, latest.Version));
            download = await GameBanana.Download(latest.File);
            var old = Replaceable(addon, download);
            if (ask && old.Count > 0 && !Confirm(Loc.TF("Thay {0} bản đang cài bằng bản {1}? Bản cũ vào Thùng rác:\n\n", old.Count, latest.Version)
                    + string.Join("\n", old.Select(m => m.Id)))) return;

            Change(() =>
            {
                var name = GameBanana.SafeFolderName(addon.Name);
                var taken = Directory.Exists(Path.Combine(_game.Paks, ModLibrary.Roots[0], name));
                // The new copy goes in first, so a bad archive never costs the old one.
                var folder = _library.Install(download, taken ? name + Loc.T(" (mới)") : name);
                Files.WriteJson(Path.Combine(folder, GameBanana.SourceFile), new ModSourceInfo(addon.ModId, latest.File.Id, latest.File.Added));
                var keepOff = old.Count > 0 && old.All(m => !m.Enabled);
                foreach (var mod in old) Recycle(mod);
                var fresh = _library.Scan().First(m => m.Folder == folder);
                if (keepOff) _library.SetEnabled(fresh, false);
                if (taken && !Directory.Exists(Path.Combine(_game.Paks, ModLibrary.Roots[0], name))) _library.Rename(fresh, name);
                _addonStore.SetState(addon.Id, new AddonState(latest.Version, latest.File.Id, latest.File.Added));
                Log(Loc.TF("Đã cài addon {0} {1}.", addon.Name, latest.Version));
            });
        }
        catch (Exception e) { Log(Loc.TF("LỖI addon {0}: {1}", addon.Name, e.Message)); }
        finally
        {
            if (download is not null) Guard(() => Directory.Delete(Path.GetDirectoryName(download)!, true));
            _addonBusy = false;
            ShowAddons();
        }
    }

    /// <summary>Installed copies that hold nothing but this addon's paks, so replacing them loses nothing else.</summary>
    List<Mod> Replaceable(AddonDef addon, string download)
    {
        var shipped = _library.PakNames(download);
        var copies = AddonStore.Installed(addon, _library.Scan());
        foreach (var mod in copies.Where(m => !m.Paks.All(p => shipped.Contains(AddonStore.PakName(p)))))
            Log(Loc.TF("Giữ nguyên {0} vì thư mục còn chứa mod khác.", mod.Id));
        return copies.Where(m => m.Paks.All(p => shipped.Contains(AddonStore.PakName(p)))).ToList();
    }

    async Task<string?> InstallPluginAddonAsync(AddonDef addon)
    {
        var warning = Loc.TF("{0} là plugin .asi, được nạp qua loader khi bấm Chơi. Launcher chưa thử nó trong game.", addon.Name);
        if (_addonStore.HasProxyReShade)
            warning += Loc.T("\n\nGame đã có sẵn một ReShade (dxgi.dll, đi cùng DLSS5). Chạy thêm plugin này rất dễ làm game văng.");
        if (!Confirm(warning + Loc.T("\n\nVẫn cài?"))) return null;

        var nvidia = Dlss5.GpuNames().Any(n => n.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase));
        var url = addon.DirectUrl
            ?? addon.Variants.FirstOrDefault(v => v.Label.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) == nvidia).Url
            ?? throw new InvalidOperationException(Loc.T("Không có gói cho card này."));
        Log(Loc.TF("Đang tải {0} {1}...", addon.Name, addon.Version));
        var download = await GameBanana.DownloadPlugin(url);
        Change(() =>
        {
            _loader.Remove();
            _addonStore.InstallPlugin(addon, download);
            _addonStore.SetState(addon.Id, new AddonState(addon.Version, 0, 0));
            Log(Loc.TF("Đã cài {0}. Plugin chỉ chạy khi mở game bằng nút Chơi.", addon.Name));
        });
        return download;
    }

    bool Confirm(string message) => MessageBox.Show(this, message, Title, MessageBoxButton.YesNo) == MessageBoxResult.Yes;

    void Recycle(Mod mod)
    {
        if (Directory.Exists(mod.Folder))
            FileSystem.DeleteDirectory(mod.Folder, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
        else RecyclePak(mod.Folder);
    }

    /// <summary>One .pak with its .utoc/.ucas, which stay while another copy of the same pak still needs them.</summary>
    static void RecyclePak(string pak)
    {
        var live = Path.Combine(Path.GetDirectoryName(pak)!, AddonStore.PakName(pak));
        var shared = new[] { live, live + ".disabled", live + ".llc" }
            .Any(p => !p.Equals(pak, StringComparison.OrdinalIgnoreCase) && File.Exists(p));
        string[] files = shared ? [pak] : [pak, Path.ChangeExtension(live, ".utoc"), Path.ChangeExtension(live, ".ucas")];
        foreach (var file in files)
            if (File.Exists(file)) FileSystem.DeleteFile(file, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
    }

    /// <summary>A folder that also holds other paks and was not installed as this addon.</summary>
    static bool IsMixed(AddonDef addon, Mod mod)
    {
        if (!Directory.Exists(mod.Folder) || mod.Paks.All(p => AddonStore.IsOwnPak(addon, p))) return false;
        try { return ReadSource(mod)?.ModId != addon.ModId; }
        // Unreadable: assume it holds other mods, so only the addon's own pak goes.
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException) { return true; }
    }

    static AddonCard CardOf(object sender) => (AddonCard)((FrameworkElement)sender).DataContext;

    async void OnAddonAction(object sender, RoutedEventArgs e) => await InstallAddonAsync(CardOf(sender).Addon, ask: true);

    void OnAddonRemove(object sender, RoutedEventArgs e)
    {
        var addon = CardOf(sender).Addon;
        var copies = addon.IsPlugin ? [] : AddonStore.Installed(addon, _mods);
        var what = addon.IsPlugin ? Loc.TF("Gỡ {0}?", addon.Name) : Loc.TF("Chuyển {0} bản của {1} vào Thùng rác?\n\n{2}", copies.Count, addon.Name, string.Join("\n", copies.Select(m => IsMixed(addon, m) ? m.Id + Loc.T(" (chỉ xoá file pak của addon, giữ mod khác)") : m.Id)));
        if (!Confirm(what)) return;
        Change(() =>
        {
            if (addon.IsPlugin)
            {
                _loader.Remove();
                _addonStore.RemovePlugin(addon);
            }
            else
                foreach (var mod in copies)
                    if (IsMixed(addon, mod))
                        foreach (var pak in mod.Paks.Where(p => AddonStore.IsOwnPak(addon, p))) RecyclePak(pak);
                    else Recycle(mod);
            _addonStore.SetState(addon.Id, null);
            _settings.AutoAddons.Remove(addon.Id);
            Log(Loc.T("Đã gỡ ") + addon.Name);
        });
        ShowAddons();
    }

    void OnAddonAuto(object sender, RoutedEventArgs e) => Guard(() =>
    {
        var box = (CheckBox)sender;
        var id = CardOf(sender).Addon.Id;
        if (box.IsChecked == true) _settings.AutoAddons.Add(id);
        else _settings.AutoAddons.Remove(id);
        SaveSettings();
        ShowAddons();
    });

    void OnAddonPage(object sender, RoutedEventArgs e)
    {
        var addon = CardOf(sender).Addon;
        if (Uri.TryCreate(addon.Link, UriKind.Absolute, out var link) && link.Scheme == "https") Open(link.AbsoluteUri);
        else Log(addon.Name + Loc.T(" không có trang GameBanana."));
    }
}
