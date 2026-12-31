using System.Runtime.InteropServices;
using System.Text.Json;

namespace DoDoLauncher.Core;

/// <summary>
/// Thin P/Invoke bridge to native/dodo_core.dll (Rust, cdylib, x86_64-pc-windows-gnu).
/// All heavy CPU/I/O work is done natively; if the DLL cannot load, every call falls back
/// to managed C# so the launcher keeps working 100%.
/// </summary>
public static class RustBridge
{
    const string DllName = "dodo_core.dll";
    static readonly string? NativePath;

    static RustBridge()
    {
        NativePath = ResolveNativePath();
        Available = NativePath is not null;
    }

    public static bool Available { get; }

    static string? ResolveNativePath()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, DllName),
            Path.Combine(AppContext.BaseDirectory, "Data", DllName),
        };
        foreach (var c in candidates)
        {
            if (File.Exists(c)) return c;
        }
        return null;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, SetLastError = true)]
    static extern IntPtr dodo_core_version();

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, SetLastError = true)]
    static extern int dodo_core_sha256_file(string path, IntPtr outHex);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, SetLastError = true)]
    static extern int dodo_core_md5_file(string path, IntPtr outHex);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, SetLastError = true)]
    static extern long dodo_core_count_files(string root);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, SetLastError = true)]
    static extern IntPtr dodo_core_scan_files_json(string root);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, SetLastError = true)]
    static extern void dodo_core_free_string(IntPtr s);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, SetLastError = true)]
    static extern long dodo_core_file_size(string path);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, SetLastError = true)]
    static extern int dodo_core_path_exists(string path);

    static string PtrToString(IntPtr p) => p == IntPtr.Zero ? "" : Marshal.PtrToStringAnsi(p) ?? "";

    public static string? Version() => Available ? PtrToString(dodo_core_version()) : null;

    public static string? Sha256File(string path)
    {
        if (!Available) return null;
        var buf = Marshal.AllocHGlobal(65);
        try
        {
            var rc = dodo_core_sha256_file(path, buf);
            return rc == 0 ? PtrToString(buf) : null;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    public static string? Md5File(string path)
    {
        if (!Available) return null;
        var buf = Marshal.AllocHGlobal(33);
        try
        {
            var rc = dodo_core_md5_file(path, buf);
            return rc == 0 ? PtrToString(buf) : null;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    public static long CountFiles(string root)
    {
        if (!Available) return -1;
        try { return dodo_core_count_files(root); }
        catch { return -1; }
    }

    public static List<string>? ScanFilesJson(string root)
    {
        if (!Available) return null;
        var ptr = dodo_core_scan_files_json(root);
        if (ptr == IntPtr.Zero) return null;
        try
        {
            var json = PtrToString(ptr);
            if (string.IsNullOrEmpty(json)) return null;
            var list = JsonSerializer.Deserialize<List<string>>(json);
            return list ?? new List<string>();
        }
        catch { return null; }
        finally { dodo_core_free_string(ptr); }
    }

    public static long FileSize(string path)
    {
        if (!Available) return -1;
        try { return dodo_core_file_size(path); }
        catch { return -1; }
    }

    public static bool PathExists(string path)
    {
        if (!Available) return false;
        try { return dodo_core_path_exists(path) == 1; }
        catch { return false; }
    }

    static readonly System.Text.Json.JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static string Sha256FileManaged(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(stream));
    }

    public static List<string> ScanFilesJsonManaged(string root) =>
        Directory.Exists(root)
            ? Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).ToList()
            : new List<string>();
}
