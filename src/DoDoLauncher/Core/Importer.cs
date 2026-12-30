namespace DoDoLauncher.Core;

/// <summary>Takes a private copy of what the older launchers installed, so they are no longer needed.</summary>
public static class Importer
{
    public static List<string> Run(AppPaths app, string localAppData, string roamingAppData)
    {
        var log = new List<string>();

        log.AddRange(SyncLoader(app, localAppData));

        var aurora = Path.Combine(localAppData, "Aurora", "Bin", "sp");
        if (Directory.Exists(aurora))
        {
            var addons = Path.Combine(aurora, "Addons");
            if (Directory.Exists(addons))
                foreach (var addon in Directory.EnumerateDirectories(addons))
                {
                    var target = Path.Combine(app.Addons, Path.GetFileName(addon));
                    if (Directory.Exists(target) || !Directory.EnumerateFiles(addon, "*.pak").Any()) continue;
                    Files.CopyDirectory(addon, target);
                    log.Add(Loc.TF("Đã nhập addon {0} từ Aurora.", Path.GetFileName(addon)));
                }
        }

        var filters = Path.Combine(localAppData, "Programs", "SilverPalaceToolbox", "modules", "silver", "reshade-filters", "files");
        var filterStore = Path.Combine(app.Data, "filters");
        if (!Directory.Exists(filterStore) && Directory.Exists(filters))
        {
            Files.CopyDirectory(filters, filterStore);
            log.Add(Loc.T("Đã nhập bộ filter từ Toolbox."));
        }

        var sideKeys = Path.Combine(roamingAppData, "Aurora", "UserData", "ThirdParty", "sp", "Modules");
        if (!Directory.Exists(app.Modules) && Directory.Exists(sideKeys))
        {
            Files.CopyDirectory(sideKeys, app.Modules);
            log.Add(Loc.T("Đã nhập module .asi bạn thêm trong Aurora."));
        }

        var characters = Path.Combine(roamingAppData, "com.modmanager.app", "characters", "SP");
        if (!Directory.Exists(app.Characters) && Directory.Exists(characters))
        {
            Files.CopyDirectory(characters, app.Characters);
            log.Add(Loc.T("Đã nhập icon nhân vật từ ARG."));
        }

        var archiver = Path.Combine(localAppData, "Programs", "SilverPalaceToolbox", "resources", "silver", "archiver");
        if (!Directory.Exists(app.Tools) && Directory.Exists(archiver))
        {
            Files.CopyDirectory(archiver, app.Tools);
            log.Add(Loc.T("Đã nhập 7-Zip từ Toolbox."));
        }
        return log;
    }

    /// <summary>
    /// Takes Aurora's loader whenever its copy is newer: a stale engine library can stop the game from starting
    /// after Aurora has already moved on.
    /// </summary>
    public static List<string> SyncLoader(AppPaths app, string localAppData)
    {
        var aurora = Path.Combine(localAppData, "Aurora", "Bin", "sp");
        var updated = new List<string>();
        foreach (var relative in new[]
        {
            "Everlight.asi", "EverlightEngineLib-x64.asi", @"Configurations\Everlight.cfg", @"Configurations\Everlight.sig", @"Plugins\ipc.asi",
        }.Concat(Loader.Wrappers.Select(w => Path.Combine("Wrappers", w))))
        {
            var source = Path.Combine(aurora, relative);
            var target = Path.Combine(app.Loader, relative);
            if (!File.Exists(source) || File.Exists(target) && File.GetLastWriteTimeUtc(source) <= File.GetLastWriteTimeUtc(target)) continue;
            CopyIfPresent(source, target);
            updated.Add(Path.GetFileName(relative));
        }
        return updated.Count == 0 ? [] : [Loc.T("Đã lấy loader mới từ Aurora: ") + string.Join(", ", updated)];
    }

    static void CopyIfPresent(string source, string destination)
    {
        if (!File.Exists(source)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.Copy(source, destination, true);
    }
}
