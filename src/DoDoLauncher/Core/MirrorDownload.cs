using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http;

namespace DoDoLauncher.Core;

/// <summary>
/// Fetches one file in pieces from several of GameBanana's file servers at once. Each connection is slow
/// on its own, so quick servers take more pieces and a lagging one is swapped for another.
/// The caller checks the result against the published MD5.
/// </summary>
public static class MirrorDownload
{
    const int PieceSize = 1 << 19, Connections = 10;
    static readonly TimeSpan Stall = TimeSpan.FromSeconds(8);

    // Bytes per second last seen from each server; 0 for one that does not have the files.
    static readonly ConcurrentDictionary<string, double> Speeds = new();

    sealed class Piece(long start, int length)
    {
        public long Start => start;
        public int Length => length;
        public bool Done;
        public int Owners, Got;
        public long Since;
    }

    /// <summary>The same path on every numbered file cache; the ones without the file drop out on first use.</summary>
    public static List<Uri> Sources(Uri resolved)
    {
        var mirrors = Enumerable.Range(20, 41)
            .Select(n => new UriBuilder(resolved) { Host = $"filecache{n}.gamebanana.com" }.Uri)
            .Where(u => u.Host != resolved.Host)
            // Servers known to be quick first, then untried ones, those without files last.
            .OrderByDescending(u => Speeds.TryGetValue(u.Host, out var speed) ? speed : 50_000)
            .ThenBy(_ => Random.Shared.Next());
        return [resolved, .. mirrors];
    }

    internal static async Task Run(HttpClient http, IReadOnlyList<Uri> sources, string target, long size, DownloadJob? job)
    {
        var pieces = new List<Piece>();
        for (long at = 0; at < size; at += PieceSize) pieces.Add(new Piece(at, (int)Math.Min(PieceSize, size - at)));
        var idle = new Queue<Uri>(sources);
        var clock = Stopwatch.StartNew();
        await using var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.Read);
        output.SetLength(size);

        void Report()
        {
            long received = 0;
            foreach (var p in pieces) received += p.Done ? p.Length : p.Got;
            job?.Report(received, size);
        }

        // A piece nobody has; near the end, one that has been stuck with a single server for a while.
        Piece? Take()
        {
            var piece = pieces.FirstOrDefault(p => !p.Done && p.Owners == 0)
                ?? pieces.Where(p => !p.Done && p.Owners == 1 && clock.ElapsedMilliseconds - p.Since > 3000).MinBy(p => p.Since);
            if (piece is null) return null;
            if (piece.Owners++ == 0) piece.Since = clock.ElapsedMilliseconds;
            return piece;
        }

        async Task Work(CancellationToken user)
        {
            Uri? server = null;
            var failures = 0;
            while (true)
            {
                user.ThrowIfCancellationRequested();
                Piece? piece;
                lock (pieces)
                {
                    if (pieces.All(p => p.Done)) return;
                    if (server is null && !idle.TryDequeue(out server)) return;
                    piece = Take();
                }
                if (piece is null)
                {
                    await Task.Delay(100, user);
                    continue;
                }

                var started = clock.Elapsed;
                try
                {
                    var data = new byte[piece.Length];
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(user);
                    limit.CancelAfter(Stall);
                    using var request = new HttpRequestMessage(HttpMethod.Get, server);
                    request.Headers.Range = new(piece.Start, piece.Start + piece.Length - 1);
                    using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
                    response.EnsureSuccessStatusCode();
                    if (response.StatusCode != HttpStatusCode.PartialContent || response.Content.Headers.ContentRange?.Length != size)
                        throw new InvalidDataException(Loc.T("Máy chủ giữ file khác."));
                    await using var source = await response.Content.ReadAsStreamAsync(limit.Token);
                    var have = 0;
                    while (have < data.Length && !piece.Done)
                    {
                        var read = await source.ReadAsync(data.AsMemory(have), limit.Token);
                        if (read == 0) throw new IOException(Loc.T("Kết nối đóng sớm."));
                        have += read;
                        limit.CancelAfter(Stall);
                        lock (pieces)
                        {
                            piece.Got = Math.Max(piece.Got, have);
                            Report();
                        }
                    }
                    lock (pieces)
                    {
                        piece.Owners--;
                        if (!piece.Done)
                        {
                            output.Position = piece.Start;
                            output.Write(data);
                            piece.Done = true;
                            Report();
                        }
                        failures = 0;
                        if (have == data.Length) Speeds[server.Host] = have / Math.Max((clock.Elapsed - started).TotalSeconds, 0.1);
                        // Under 60 KB/s another server is worth a try.
                        if (have / Math.Max((clock.Elapsed - started).TotalSeconds, 0.1) < 60_000 && idle.Count > 0)
                        {
                            idle.Enqueue(server);
                            server = null;
                        }
                    }
                }
                catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or OperationCanceledException
                    && !user.IsCancellationRequested)
                {
                    lock (pieces)
                    {
                        if (--piece.Owners == 0 && !piece.Done) piece.Got = 0;
                        var gone = e is InvalidDataException || e is HttpRequestException { StatusCode: >= HttpStatusCode.BadRequest };
                        if (gone) Speeds[server!.Host] = 0;
                        if (gone || ++failures >= 2)
                        {
                            // A server that only timed out goes to the back of the line, one without the file is forgotten.
                            if (!gone) idle.Enqueue(server!);
                            server = null;
                            failures = 0;
                        }
                    }
                }
            }
        }

        var rounds = 0;
        while (true)
        {
            var user = job is null ? CancellationToken.None : await job.Connect();
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(user);
                limit.CancelAfter(TimeSpan.FromMinutes(20));
                await Task.WhenAll(Enumerable.Range(0, Connections).Select(_ => Task.Run(() => Work(limit.Token))));
            }
            catch (OperationCanceledException) when (job?.Interrupted == true)
            {
                lock (pieces)
                {
                    foreach (var p in pieces) (p.Owners, p.Got) = (0, p.Done ? p.Length : 0);
                    idle = new Queue<Uri>(sources);
                }
                continue;
            }
            if (pieces.All(p => p.Done)) return;
            if (++rounds >= 3) throw new IOException(Loc.T("Không máy chủ nào tải trọn được file."));
            idle = new Queue<Uri>(sources);
        }
    }
}
