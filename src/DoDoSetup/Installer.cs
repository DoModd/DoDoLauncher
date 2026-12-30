using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace DoDoSetup;

[DataContract]
public sealed class Release
{
    [DataMember(Name = "version")] public string Version = "";
    [DataMember(Name = "semver")] public string SemVer = "";
    [DataMember(Name = "file")] public string File = "";
    [DataMember(Name = "sha256")] public string Sha256 = "";
    [DataMember(Name = "size")] public long Size;
}

public static class Installer
{
    public const string AppExe = "DoDoLauncher.exe";
    public const string FileList = "install-files.txt";

    static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    public static async Task<Release> FetchRelease(Uri url, CancellationToken cancel)
    {
        RequireSecure(url);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                limit.CancelAfter(TimeSpan.FromSeconds(30));
                using var response = await Http.GetAsync(url, limit.Token);
                response.EnsureSuccessStatusCode();
                using var stream = await response.Content.ReadAsStreamAsync();
                var release = (Release?)new DataContractJsonSerializer(typeof(Release)).ReadObject(stream);
                if (release is null || release.Size <= 0 || release.Sha256.Length != 64 || release.File.Length == 0)
                    throw new InvalidDataException(Loc.T("release.json thiếu thông tin."));
                return release;
            }
            catch (Exception e) when (attempt < 5 && !cancel.IsCancellationRequested
                && e is HttpRequestException or IOException or OperationCanceledException or WebException)
            {
                await Task.Delay(500 * attempt, cancel);
            }
        }
    }

    /// <summary>Continues from where the file on disk ends, so a dropped connection costs nothing.</summary>
    public static async Task Download(Uri url, string target, long size, IProgress<long>? progress, CancellationToken cancel)
    {
        RequireSecure(url);
        const int Attempts = 60;
        // Attempts count only the tries that got no further, so any number of breaks is survived.
        long Length() => System.IO.File.Exists(target) ? new FileInfo(target).Length : 0;
        var furthest = Length();
        for (var attempt = 1; ; attempt++)
        {
            cancel.ThrowIfCancellationRequested();
            var have = Length();
            if (have == size) return;
            if (have > size) { System.IO.File.Delete(target); have = 0; }
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                limit.CancelAfter(TimeSpan.FromSeconds(40));
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                if (have > 0) request.Headers.Range = new RangeHeaderValue(have, null);
                using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
                response.EnsureSuccessStatusCode();
                var resumed = response.StatusCode == HttpStatusCode.PartialContent;
                using var source = await response.Content.ReadAsStreamAsync();
                // Reads on .NET Framework ignore the token, so closing the stream is what ends a stalled one.
                using var abort = limit.Token.Register(source.Dispose);
                using var output = new FileStream(target, resumed ? FileMode.Append : FileMode.Create);
                var buffer = new byte[1 << 17];
                for (int read; (read = await source.ReadAsync(buffer, 0, buffer.Length, limit.Token)) > 0;)
                {
                    output.Write(buffer, 0, read);
                    limit.CancelAfter(TimeSpan.FromSeconds(40));
                    progress?.Report(output.Length);
                }
                if (output.Length == size) return;
            }
            catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException
                or WebException or ObjectDisposedException)
            {
                cancel.ThrowIfCancellationRequested();
                if (Length() > furthest) (furthest, attempt) = (Length(), 0);
                else if (attempt >= Attempts) throw new IOException(Loc.T("Mạng đứt quá nhiều lần: ") + e.Message);
                await Task.Delay(500, cancel);
                continue;
            }
            if (Length() > furthest) (furthest, attempt) = (Length(), 0);
            else if (attempt >= Attempts) throw new IOException(Loc.T("Tải không trọn file sau nhiều lần thử."));
        }
    }

    static void RequireSecure(Uri url)
    {
        if (url.Scheme != "https" && !url.IsLoopback) throw new InvalidDataException(Loc.T("Chỉ tải qua HTTPS: ") + url);
    }

    public static string Sha256(string path)
    {
        using var stream = System.IO.File.OpenRead(path);
        using var hash = SHA256.Create();
        return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
    }

    /// <summary>
    /// Unpacks the launcher over <paramref name="folder"/>. The user's "Data" and "Mods" are never written,
    /// and the list of files put there is kept for uninstalling.
    /// </summary>
    public static void Extract(Stream zip, string folder, IProgress<double>? progress)
    {
        folder = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
        using var archive = new ZipArchive(zip, ZipArchiveMode.Read);
        var files = new List<(ZipArchiveEntry Entry, string Relative)>();
        foreach (var entry in archive.Entries)
        {
            var name = entry.FullName.Replace('/', '\\');
            if (name.StartsWith("DoDoLauncher\\", StringComparison.OrdinalIgnoreCase)) name = name.Substring("DoDoLauncher\\".Length);
            if (name.Length == 0 || name.EndsWith("\\")) continue;
            var target = Path.GetFullPath(folder + name);
            if (!target.StartsWith(folder, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(Loc.T("Gói cài có đường dẫn lạ: ") + entry.FullName);
            var relative = target.Substring(folder.Length);
            if (IsUsers(relative)) continue;
            files.Add((entry, relative));
        }
        if (!files.Any(f => f.Relative.Equals(AppExe, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException(Loc.T("Gói cài không có ") + AppExe);

        Directory.CreateDirectory(folder);
        var total = Math.Max(files.Sum(f => f.Entry.Length), 1);
        long done = 0;
        foreach (var (entry, relative) in files)
        {
            var target = folder + relative;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var fresh = target + ".new";
            using (var source = entry.Open())
            using (var output = new FileStream(fresh, FileMode.Create))
            {
                var buffer = new byte[1 << 17];
                for (int read; (read = source.Read(buffer, 0, buffer.Length)) > 0;)
                {
                    output.Write(buffer, 0, read);
                    done += read;
                    progress?.Report((double)done / total);
                }
            }
            if (System.IO.File.Exists(target)) System.IO.File.Delete(target);
            System.IO.File.Move(fresh, target);
        }
        var listed = files.Select(f => f.Relative).ToList();
        RemoveStale(folder, listed);
        System.IO.File.WriteAllLines(folder + FileList, listed);
    }

    static bool IsUsers(string relative)
    {
        var top = relative.Split('\\')[0];
        return top.Equals("Data", StringComparison.OrdinalIgnoreCase) || top.Equals("Mods", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Deletes what the previous version listed and this one no longer ships.</summary>
    static void RemoveStale(string folder, List<string> listed)
    {
        var list = folder + FileList;
        if (!System.IO.File.Exists(list)) return;
        var shipped = new HashSet<string>(listed, StringComparer.OrdinalIgnoreCase);
        foreach (var line in System.IO.File.ReadAllLines(list))
        {
            var target = Path.GetFullPath(folder + line);
            if (!target.StartsWith(folder, StringComparison.OrdinalIgnoreCase)) continue;
            var relative = target.Substring(folder.Length);
            if (shipped.Contains(relative) || IsUsers(relative) || !System.IO.File.Exists(target)) continue;
            try { System.IO.File.Delete(target); }
            // Still in use: stays listed, so a later update or uninstall takes it.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { listed.Add(relative); }
        }
    }

    /// <summary>Deletes only what Extract listed. Data and Mods stay, because the game may be reading the mods.</summary>
    public static void RemoveFiles(string folder)
    {
        folder = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
        var list = folder + FileList;
        if (!System.IO.File.Exists(list)) return;
        foreach (var relative in System.IO.File.ReadAllLines(list))
        {
            var target = Path.GetFullPath(folder + relative);
            if (!target.StartsWith(folder, StringComparison.OrdinalIgnoreCase)) continue;
            if (System.IO.File.Exists(target)) System.IO.File.Delete(target);
            var parent = Path.GetDirectoryName(target)!;
            if (parent.Length + 1 > folder.Length && Directory.Exists(parent) && !Directory.EnumerateFileSystemEntries(parent).Any())
                Directory.Delete(parent);
        }
        System.IO.File.Delete(list);
    }

    public static bool IsLauncherRunning() => Process.GetProcessesByName(Path.GetFileNameWithoutExtension(AppExe)).Length > 0;
}
