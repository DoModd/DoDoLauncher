using System.ComponentModel;
using System.Diagnostics;

namespace DoDoLauncher.Core;

public enum DownloadState { Running, Paused, Done, Failed, Cancelled }

/// <summary>One file being fetched, as the download page shows it.</summary>
public sealed class DownloadJob(string name) : INotifyPropertyChanged
{
    readonly object _gate = new();
    readonly Queue<(double At, long Bytes)> _samples = new();
    readonly Stopwatch _clock = Stopwatch.StartNew();
    CancellationTokenSource _connection = new();
    TaskCompletionSource? _resume;
    string _error = "";

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name => name;
    public DownloadState State { get; private set; }
    public long Received { get; private set; }
    public long Total { get; private set; }
    public bool Active => State is DownloadState.Running or DownloadState.Paused;

    public double Fraction => State == DownloadState.Done ? 1 : Total > 0 ? Math.Min((double)Received / Total, 1) : 0;
    public string PauseText => State == DownloadState.Paused ? Loc.T("Tiếp tục") : Loc.T("Tạm dừng");

    /// <summary>Bytes per second over the last few seconds.</summary>
    public double Speed
    {
        get
        {
            lock (_gate)
            {
                if (State != DownloadState.Running || _samples.Count == 0) return 0;
                var (at, bytes) = _samples.Peek();
                var span = _clock.Elapsed.TotalSeconds - at;
                return span < 0.3 ? 0 : Math.Max(Received - bytes, 0) / span;
            }
        }
    }

    public string Detail
    {
        get
        {
            var size = Total > 0 ? $"{Size(Received)} / {Size(Total)}" : Size(Received);
            var speed = Speed;
            return State switch
            {
                DownloadState.Running => speed < 1 ? Loc.TF("{0} · đang kết nối...", size)
                    : $"{size} · {Size((long)speed)}/s" + (Total > Received ? Loc.TF(" · còn {0}", Duration((Total - Received) / speed)) : ""),
                DownloadState.Paused => Loc.TF("{0} · đã tạm dừng", size),
                DownloadState.Done => $"{Size(Received)} · xong",
                DownloadState.Cancelled => Loc.T("Đã huỷ"),
                _ => Loc.T("Lỗi: ") + _error,
            };
        }
    }

    public static string Size(long bytes) => bytes < 1024 * 1024 ? $"{bytes / 1024.0:0} KB"
        : bytes < 1L << 30 ? $"{bytes / 1048576.0:0.0} MB" : $"{bytes / 1073741824.0:0.00} GB";

    public static string Duration(double seconds) => seconds < 60 ? Loc.TF("{0:0} giây", Math.Ceiling(seconds))
        : seconds < 3600 ? Loc.TF("{0:0} phút", Math.Ceiling(seconds / 60)) : Loc.TF("{0:0.0} giờ", seconds / 3600);

    public void Toggle()
    {
        lock (_gate)
        {
            if (State == DownloadState.Running)
            {
                State = DownloadState.Paused;
                _resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _connection.Cancel();
                _samples.Clear();
            }
            else if (State == DownloadState.Paused)
            {
                State = DownloadState.Running;
                _resume?.TrySetResult();
            }
        }
        Refresh();
    }

    public void Cancel()
    {
        lock (_gate)
        {
            if (!Active) return;
            State = DownloadState.Cancelled;
            _connection.Cancel();
            _resume?.TrySetResult();
        }
        Refresh();
    }

    /// <summary>Waits out a pause, then gives the token that pause or cancel will trip.</summary>
    internal async Task<CancellationToken> Connect()
    {
        while (true)
        {
            Task wait;
            lock (_gate)
            {
                if (State == DownloadState.Cancelled) throw new OperationCanceledException(Loc.T("Đã huỷ tải."));
                if (State != DownloadState.Paused)
                {
                    State = DownloadState.Running;
                    if (_connection.IsCancellationRequested) _connection = new CancellationTokenSource();
                    return _connection.Token;
                }
                wait = _resume!.Task;
            }
            await wait;
        }
    }

    internal bool Interrupted => State is DownloadState.Paused or DownloadState.Cancelled;

    internal void Report(long received, long? total)
    {
        lock (_gate)
        {
            Received = received;
            if (total is > 0) Total = total.Value;
            var now = _clock.Elapsed.TotalSeconds;
            if (_samples.Count == 0 || now - _samples.Last().At > 0.25) _samples.Enqueue((now, received));
            while (_samples.Count > 1 && now - _samples.Peek().At > 4) _samples.Dequeue();
        }
    }

    internal void Complete()
    {
        lock (_gate) State = DownloadState.Done;
    }

    internal void Fail(string error)
    {
        lock (_gate)
        {
            if (State == DownloadState.Cancelled) return;
            State = DownloadState.Failed;
            _error = error;
        }
    }

    public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
}

/// <summary>Every download of this session, newest first.</summary>
public static class Downloads
{
    static readonly List<DownloadJob> Jobs = [];

    public static DownloadJob Start(string name)
    {
        var job = new DownloadJob(name);
        lock (Jobs) Jobs.Insert(0, job);
        return job;
    }

    public static List<DownloadJob> All()
    {
        lock (Jobs) return [.. Jobs];
    }

    public static void ClearFinished()
    {
        lock (Jobs) Jobs.RemoveAll(j => !j.Active);
    }
}
