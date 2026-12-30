namespace DoDoLauncher.Core;

public sealed record DeployedFile(string Path, string Sha256);

/// <summary>Places the Everlight pak loader (imported from Aurora) before launch and removes it afterwards.</summary>
public sealed class Loader(GamePaths game, AppPaths app, string wrapper = "dbghelp.dll")
{
    public static readonly string[] Wrappers = ["dbghelp.dll", "winhttp.dll", "winmm.dll", "dwmapi.dll", "xinput1_4.dll"];

    IEnumerable<(string Source, string Target)> Plan()
    {
        string From(string relative) => Path.Combine(app.Loader, relative);
        string Engine(string relative) => Path.Combine(game.Win64, "Everlight", relative);

        var dll = Wrappers.Contains(wrapper) ? wrapper : throw new InvalidDataException(Loc.T("Loader lạ: ") + wrapper);
        yield return (From(Path.Combine("Wrappers", dll)), Path.Combine(game.Root, dll));
        yield return (From(Path.Combine("Wrappers", dll)), Path.Combine(game.Win64, dll));
        yield return (From("Everlight.asi"), Engine("Everlight.asi"));
        yield return (From(@"Configurations\Everlight.cfg"), Engine(@"Configuration\Everlight.cfg"));
        yield return (From(@"Configurations\Everlight.sig"), Engine(@"Configuration\Everlight.sig"));
        yield return (From("EverlightEngineLib-x64.asi"), Engine("EverlightEngineLib-x64.asi"));
        // Without it the game hangs during startup, before it ever reads the paks.
        yield return (From(@"Plugins\ipc.asi"), Engine(@"Plugins\ipc.asi"));

        if (Directory.Exists(app.Modules))
            foreach (var module in Directory.EnumerateFiles(app.Modules, "*.asi"))
                yield return (module, Engine(Path.Combine("Modules", Path.GetFileName(module))));

        // Plugin addons keep their folder layout, since they find their files next to the .asi.
        if (Directory.Exists(app.AsiAddons))
            foreach (var addon in Directory.EnumerateDirectories(app.AsiAddons).Where(d => !d.EndsWith(".new")))
                foreach (var file in Directory.EnumerateFiles(addon, "*", SearchOption.AllDirectories))
                    yield return (file, Engine(Path.Combine("Modules", Path.GetRelativePath(addon, file))));
    }

    // A plugin rewrites its own settings while the game runs; the copy already there wins.
    static bool KeptSettings(string target) =>
        target.EndsWith(".ini", StringComparison.OrdinalIgnoreCase) && File.Exists(target);

    public bool IsReady => Plan().All(f => File.Exists(f.Source));

    public void Deploy()
    {
        Remove();
        var plan = Plan().ToList();
        foreach (var (source, target) in plan)
        {
            if (!File.Exists(source)) throw new FileNotFoundException(Loc.T("Thiếu file loader"), source);
            if (File.Exists(target) && !KeptSettings(target) && Files.Sha256(target) != Files.Sha256(source))
                throw new IOException(Loc.TF("{0} đã tồn tại và không phải bản của launcher này. Hãy đóng/gỡ loader của launcher khác trước.", target));
        }

        var record = new List<DeployedFile>();
        try
        {
            foreach (var (source, target) in plan)
            {
                if (File.Exists(target)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                // Recorded before the copy so an interrupted deploy is still cleaned up.
                record.Add(new DeployedFile(target, Files.Sha256(source)));
                Files.WriteJson(app.LoaderRecord, record);
                File.Copy(source, target);
            }
        }
        catch
        {
            Remove();
            throw;
        }
    }

    public void Remove()
    {
        var record = Files.ReadJson<List<DeployedFile>>(app.LoaderRecord);
        if (record is null) return;
        foreach (var file in record)
            if (File.Exists(file.Path) && Files.Sha256(file.Path) == file.Sha256)
                File.Delete(file.Path);
        File.Delete(app.LoaderRecord);
    }
}
