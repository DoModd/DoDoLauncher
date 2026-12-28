using System;
using System.IO;
using System.Reflection;
using Microsoft.Win32;

namespace DoDoSetup;

/// <summary>Shortcuts and the entry in Windows' list of installed apps, all for the current user.</summary>
static class Windows
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\DoDoLauncher";
    public const string Uninstaller = "Uninstall.exe";

    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "DoDoLauncher");

    static string DesktopLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "DoDo launcher.lnk");
    static string MenuLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "DoDo launcher.lnk");

    public static string? InstalledFolder()
    {
        using var key = Registry.CurrentUser.OpenSubKey(Key);
        return key?.GetValue("InstallLocation") is string folder && File.Exists(Path.Combine(folder, Installer.AppExe)) ? folder : null;
    }

    public static void Register(string folder, string version, bool desktop, bool menu)
    {
        var uninstaller = Path.Combine(folder, Uninstaller);
        var self = Assembly.GetExecutingAssembly().Location;
        if (!string.Equals(self, uninstaller, StringComparison.OrdinalIgnoreCase)) File.Copy(self, uninstaller, true);

        var exe = Path.Combine(folder, Installer.AppExe);
        if (desktop) Shortcut(DesktopLink, exe);
        if (menu) Shortcut(MenuLink, exe);

        using var key = Registry.CurrentUser.CreateSubKey(Key);
        key.SetValue("DisplayName", "DoDo launcher");
        key.SetValue("DisplayVersion", version);
        key.SetValue("Publisher", "DoDo");
        key.SetValue("DisplayIcon", exe);
        key.SetValue("InstallLocation", folder);
        key.SetValue("UninstallString", $"\"{uninstaller}\" /uninstall");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    public static void Unregister()
    {
        File.Delete(DesktopLink);
        File.Delete(MenuLink);
        Registry.CurrentUser.DeleteSubKey(Key, false);
    }

    static void Shortcut(string link, string target)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell");
        var shell = Activator.CreateInstance(type);
        var shortcut = type.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { link })!;
        void Set(string name, string value) =>
            shortcut.GetType().InvokeMember(name, BindingFlags.SetProperty, null, shortcut, new object[] { value });
        Set("TargetPath", target);
        Set("WorkingDirectory", Path.GetDirectoryName(target)!);
        shortcut.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
    }
}
