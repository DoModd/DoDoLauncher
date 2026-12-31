using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DoDoLauncher.Core;

public sealed record OnlineMod(int Id, string Name, string Author, string Category, int Likes, bool Rated, string? Thumbnail, long Updated, int Views = 0, long Added = 0)
{
    public string When => Ago(Added, Updated, DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    public static string Ago(long added, long updated, long now)
    {
        var stamp = Math.Max(added, updated);
        if (stamp <= 0) return "";
        var seconds = Math.Max(now - stamp, 0);
        var ago = seconds < 3600 ? Loc.TF("{0} phút", Math.Max(seconds / 60, 1)) : seconds < 86400 ? Loc.TF("{0} giờ", seconds / 3600)
            : seconds < 30 * 86400 ? Loc.TF("{0} ngày", seconds / 86400) : seconds < 365 * 86400 ? Loc.TF("{0} tháng", seconds / (30 * 86400))
            : Loc.TF("{0} năm", seconds / (365 * 86400));
        // A new upload carries the same stamp twice, give or take the time it took to publish.
        return Loc.TF("{0} {1} trước", (updated > added + 3600 ? Loc.T("Đã cập nhật") : Loc.T("Đăng")), ago);
    }
    public string ViewsText => Views == 0 ? "" : Views < 1000 ? $"👁 {Views}" : FormattableString.Invariant($"👁 {Views / 1000.0:0.#}k");
}
public sealed record OnlineFile(int Id, string Name, long Size, string Url, string? Md5, string Description, long Added)
{
    public string Label => $"{Name}  ({Size / 1048576.0:0.0} MB)";
}
public sealed record GalleryImage(string Thumbnail, string Full);
public sealed record ModPage(List<OnlineFile> Files, List<GalleryImage> Images, int Archived, long Added, long Updated);
public sealed record ModSourceInfo(int ModId, int FileId, long Added);

public static class GameBanana
{
    public const int GameId = 24145;
    public const string SourceFile = "dodo-source.json";
    const string Api = "https://gamebanana.com/apiv11";

    static readonly HttpClient Http = CreateClient();

    static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DoDoLauncher/1.0");
        return client;
    }

    // Category ids are the ones GameBanana lists for Silver Palace characters (same table as Aurora).
    public static readonly Dictionary<string, int> Categories =
        ModLibrary.Characters.Select((name, i) => (name, id: 52708 + i)).ToDictionary(x => x.name, x => x.id);

    public static async Task<List<OnlineMod>> Browse(string search, int? category, int page, string sort = "Generic_LatestUpdated")
    {
        // The game subfeed carries view counts but only offers these two orders.
        var feedSort = sort switch { "Generic_LatestUpdated" => "updated", "Generic_Newest" => "new", _ => null };
        string url;
        if (search.Length >= 3)
            url = $"{Api}/Util/Search/Results?_sModelName=Mod&_idGameRow={GameId}&_sSearchString={Uri.EscapeDataString(search)}&_nPage={page}&_nPerpage=15";
        else if (category is not null)
            url = $"{Api}/Mod/Index?_aFilters%5BGeneric_Category%5D={category}&_sSort={sort}&_nPage={page}&_nPerpage=30";
        else if (feedSort is not null)
            url = $"{Api}/Game/{GameId}/Subfeed?_csvModelInclusions=Mod&_sSort={feedSort}&_nPage={page}&_nPerpage=15";
        else
            url = $"{Api}/Mod/Index?_aFilters%5BGeneric_Game%5D={GameId}&_sSort={sort}&_nPage={page}&_nPerpage=30";

        using var json = JsonDocument.Parse(await GetString(url));
        return ParseRecords(json.RootElement);
    }

    /// <summary>GameBanana's "best of" picks, tagged today, week, month, 3month or 6month.</summary>
    public static async Task<List<(string Period, OnlineMod Mod)>> Top()
    {
        using var json = JsonDocument.Parse(await GetString($"{Api}/Game/{GameId}/TopSubs"));
        return json.RootElement.EnumerateArray().Where(r => Text(r, "_sModelName") == "Mod").Select(r => (Text(r, "_sPeriod"), new OnlineMod(
            r.GetProperty("_idRow").GetInt32(),
            Text(r, "_sName"),
            r.TryGetProperty("_aSubmitter", out var who) ? Text(who, "_sName") : "",
            r.TryGetProperty("_aRootCategory", out var cat) ? Text(cat, "_sName") : "",
            r.TryGetProperty("_nLikeCount", out var likes) ? likes.GetInt32() : 0,
            Text(r, "_sInitialVisibility") != "show",
            Text(r, "_sImageUrl").Replace("/800-90_", "/530-90_") is { Length: > 0 } image ? image : null,
            0))).ToList();
    }
    public static List<OnlineMod> ParseRecords(JsonElement root) =>
        root.GetProperty("_aRecords").EnumerateArray().Select(r =>
        {
            string? thumbnail = null;
            if (r.TryGetProperty("_aPreviewMedia", out var media) && media.TryGetProperty("_aImages", out var images) && images.GetArrayLength() > 0)
            {
                var image = images[0];
                var file = image.TryGetProperty("_sFile220", out var small) ? small : image.GetProperty("_sFile");
                thumbnail = $"{image.GetProperty("_sBaseUrl").GetString()}/{file.GetString()}";
            }
            var views = r.TryGetProperty("_nViewCount", out var seen) ? seen.GetInt32() : 0;
            return new OnlineMod(
                r.GetProperty("_idRow").GetInt32(),
                Text(r, "_sName"),
                r.TryGetProperty("_aSubmitter", out var who) ? Text(who, "_sName") : "",
                r.TryGetProperty("_aRootCategory", out var cat) ? Text(cat, "_sName") : "",
                r.TryGetProperty("_nLikeCount", out var likes) ? likes.GetInt32() : 0,
                r.TryGetProperty("_bHasContentRatings", out var rated) && rated.GetBoolean(),
                thumbnail,
                Number(r, "_tsDateUpdated"),
                views,
                Number(r, "_tsDateAdded"));
        }).ToList();

    static long Number(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;

    /// <summary>"Best of" entries carry no dates, so they are asked for one by one.</summary>
    public static async Task<OnlineMod> WithDates(OnlineMod mod)
    {
        using var json = JsonDocument.Parse(await GetString($"{Api}/Mod/{mod.Id}?_csvProperties=_tsDateAdded,_tsDateUpdated"));
        return mod with { Added = Number(json.RootElement, "_tsDateAdded"), Updated = Number(json.RootElement, "_tsDateUpdated") };
    }

    static string Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.GetString() ?? "" : "";

    /// <summary>Tries again when the connection drops or stalls.</summary>
    internal static async Task<string> GetString(string url)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                return await Http.GetStringAsync(url, limit.Token);
            }
            catch (Exception e) when (attempt < 5 && (e is IOException or OperationCanceledException
                || e is HttpRequestException { StatusCode: null or >= System.Net.HttpStatusCode.InternalServerError }))
            {
                await Task.Delay(400 * attempt);
            }
        }
    }

    /// <summary>Files plus every illustration: the preview gallery and the pictures inside the description.</summary>
    public static async Task<ModPage> GetPage(int modId)
    {
        using var json = JsonDocument.Parse(await GetString($"{Api}/Mod/{modId}/ProfilePage"));
        var root = json.RootElement;
        var archived = root.TryGetProperty("_aArchivedFiles", out var old) && old.ValueKind == JsonValueKind.Array ? old.GetArrayLength() : 0;
        return new ModPage(ParseFiles(root), ParseImages(root), archived, Number(root, "_tsDateAdded"), Number(root, "_tsDateUpdated"));
    }

    public static List<GalleryImage> ParseImages(JsonElement root)
    {
        var images = new List<GalleryImage>();
        if (root.TryGetProperty("_aPreviewMedia", out var media) && media.TryGetProperty("_aImages", out var list))
            foreach (var image in list.EnumerateArray())
            {
                var folder = Text(image, "_sBaseUrl");
                var full = Text(image, "_sFile");
                var small = Text(image, "_sFile220");
                if (folder.Length > 0 && full.Length > 0)
                    images.Add(new GalleryImage($"{folder}/{(small.Length > 0 ? small : full)}", $"{folder}/{full}"));
            }
        foreach (Match match in Regex.Matches(Text(root, "_sText"), @"<img\b[^>]*?\bsrc=""(https://[^""]+)""", RegexOptions.IgnoreCase))
        {
            var url = System.Net.WebUtility.HtmlDecode(match.Groups[1].Value);
            if (Uri.IsWellFormedUriString(url, UriKind.Absolute) && images.All(i => i.Full != url))
                images.Add(new GalleryImage(url, url));
        }
        return images;
    }

    static List<OnlineFile> ParseFiles(JsonElement root) =>
        !root.TryGetProperty("_aFiles", out var files) ? [] : files.EnumerateArray().Select(f => new OnlineFile(
            f.GetProperty("_idRow").GetInt32(),
            Text(f, "_sFile"),
            f.GetProperty("_nFilesize").GetInt64(),
            Text(f, "_sDownloadUrl"),
            f.TryGetProperty("_sMd5Checksum", out var md5) ? md5.GetString() : null,
            Text(f, "_sDescription"),
            f.GetProperty("_tsDateAdded").GetInt64())).ToList();

    public static async Task<List<OnlineFile>> GetFiles(int modId) => (await GetProfile(modId)).Files;

    public static async Task<(string Version, List<OnlineFile> Files)> GetProfile(int modId)
    {
        using var json = JsonDocument.Parse(await GetString($"{Api}/Mod/{modId}/ProfilePage"));
        return (Text(json.RootElement, "_sVersion"), ParseFiles(json.RootElement));
    }

    /// <summary>Plugin archives come from Aurora's server, which publishes no checksum.</summary>
    public static async Task<string> DownloadPlugin(string url)
    {
        var uri = new Uri(url);
        if (uri.Scheme != "https" || uri.Host != "host.getaurora.moe") throw new InvalidDataException(Loc.T("Link tải lạ: ") + url);
        var folder = Path.Combine(Path.GetTempPath(), "dodo-dl-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, "plugin.zip");
        try
        {
            await Fetch(uri, target);
            return target;
        }
        catch
        {
            Directory.Delete(folder, true);
            throw;
        }
    }

    /// <summary>
    /// Continues where a broken connection stopped, which large files on a poor link need. Unless
    /// <paramref name="quiet"/>, the file is listed on the download page, where it can be paused or cancelled.
    /// </summary>
    internal static async Task Fetch(Uri uri, string target, IProgress<long>? progress = null, bool quiet = false, string? label = null)
    {
        var name = Path.GetFileName(target);
        var job = quiet ? null : Downloads.Start(label ?? (name.EndsWith(".part", StringComparison.Ordinal) ? Path.GetFileName(uri.AbsolutePath) : name));
        try
        {
            await Fetch(uri, target, progress, job);
            job?.Complete();
        }
        catch (Exception e)
        {
            job?.Fail(e.Message);
            throw;
        }
    }

    static async Task Fetch(Uri uri, string target, IProgress<long>? progress, DownloadJob? job)
    {
        const int Attempts = 40;
        // A connection that goes silent would otherwise hang the download for good.
        var stalled = TimeSpan.FromSeconds(40);
        // Attempts count only the tries that got no further, so a large file survives any number of breaks.
        long Length() => File.Exists(target) ? new FileInfo(target).Length : 0;
        var furthest = Length();
        for (var attempt = 1; ; attempt++)
        {
            var user = job is null ? CancellationToken.None : await job.Connect();
            try
            {
                var have = Length();
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(user);
                limit.CancelAfter(stalled);
                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                if (have > 0) request.Headers.Range = new(have, null);
                using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
                // A kept partial file that is already as long as the server's copy, or longer, starts over.
                if (have > 0 && response.StatusCode == System.Net.HttpStatusCode.RequestedRangeNotSatisfiable)
                {
                    File.Delete(target);
                    continue;
                }
                response.EnsureSuccessStatusCode();
                var resumed = response.StatusCode == System.Net.HttpStatusCode.PartialContent;
                var total = resumed ? response.Content.Headers.ContentRange?.Length : response.Content.Headers.ContentLength;
                await using var source = await response.Content.ReadAsStreamAsync(limit.Token);
                await using var output = new FileStream(target, resumed ? FileMode.Append : FileMode.Create);
                job?.Report(output.Length, total);
                var buffer = new byte[1 << 17];
                for (int read; (read = await source.ReadAsync(buffer, limit.Token)) > 0;)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), user);
                    limit.CancelAfter(stalled);
                    progress?.Report(output.Length);
                    job?.Report(output.Length, total);
                }
                if (total is null || output.Length >= total) return;
            }
            catch (Exception) when (job?.Interrupted == true)
            {
                // Paused or cancelled; Connect waits or throws.
                attempt--;
                continue;
            }
            catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException
                // A missing or refused file will not appear by asking again.
                && e is not HttpRequestException { StatusCode: >= System.Net.HttpStatusCode.BadRequest and < System.Net.HttpStatusCode.InternalServerError })
            {
                if (Length() > furthest) (furthest, attempt) = (Length(), 0);
                else if (attempt >= Attempts) throw;
                await Task.Delay(500);
                continue;
            }
            if (Length() > furthest) (furthest, attempt) = (Length(), 0);
            else if (attempt >= Attempts) throw new IOException(Loc.T("Tải không trọn file sau nhiều lần thử."));
        }
    }
    public static string SafeFolderName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim(' ', '.');
        if (clean.Length > 80) clean = clean[..80].TrimEnd(' ', '.');
        return clean.Length == 0 ? "mod" : clean;
    }

    static async Task<bool> Matches(string path, string md5)
    {
        var rust = RustBridge.Md5File(path);
        if (rust is not null)
            return rust.Equals(md5, StringComparison.OrdinalIgnoreCase);
        await using var check = File.OpenRead(path);
        return Convert.ToHexStringLower(await MD5.HashDataAsync(check)).Equals(md5, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>False when the several-server download cannot be done, so the plain one should run.</summary>
    static async Task<bool> TryMirrors(Uri uri, string target, OnlineFile file)
    {
        Uri resolved;
        try
        {
            // The download link redirects to whichever file cache GameBanana picks.
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Range = new(0, 0);
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            response.EnsureSuccessStatusCode();
            resolved = response.RequestMessage!.RequestUri!;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException) { return false; }
        if (resolved.Scheme != "https" || !resolved.Host.EndsWith(".gamebanana.com", StringComparison.Ordinal)) return false;

        var job = Downloads.Start(file.Name);
        try
        {
            await MirrorDownload.Run(Http, MirrorDownload.Sources(resolved), target, file.Size, job);
            if (!await Matches(target, file.Md5!)) throw new InvalidDataException(Loc.T("File tải về sai MD5."));
            job.Complete();
            return true;
        }
        catch (Exception e)
        {
            job.Fail(e.Message);
            if (job.State == DownloadState.Cancelled) throw;
            return false;
        }
    }

    /// <summary>Downloads into a fresh temp folder and checks the MD5 GameBanana publishes.</summary>
    public static async Task<string> Download(OnlineFile file)
    {
        var uri = new Uri(file.Url);
        if (uri.Scheme != "https" || uri.Host != "gamebanana.com") throw new InvalidDataException(Loc.T("Link tải lạ: ") + file.Url);

        var folder = Path.Combine(Path.GetTempPath(), "dodo-dl-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, SafeFolderName(Path.GetFileName(file.Name)));
        // Outlives a failed try so the next one resumes; the name changes with the file's content.
        var part = Path.Combine(Path.GetTempPath(),
            SafeFolderName($"dodo-gb-{file.Id}-{file.Size}-{(string.IsNullOrEmpty(file.Md5) ? file.Added.ToString() : file.Md5)}") + ".part");
        try
        {
            // Splitting needs a known size, and the MD5 to prove the pieces belong together.
            if (!File.Exists(part) && file.Size > 2 * 1024 * 1024 && !string.IsNullOrEmpty(file.Md5) && await TryMirrors(uri, target, file))
                return target;

            File.Delete(target);
            await Fetch(uri, part, label: file.Name);
            if (!string.IsNullOrEmpty(file.Md5) ? !await Matches(part, file.Md5) : file.Size > 0 && new FileInfo(part).Length != file.Size)
            {
                File.Delete(part);
                throw new InvalidDataException(Loc.T("File tải về sai MD5."));
            }
            File.Move(part, target, true);
            return target;
        }
        catch
        {
            Directory.Delete(folder, true);
            throw;
        }
    }
}
