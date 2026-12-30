using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DoDoLauncher.Core;

namespace DoDoLauncher;

public partial class MainWindow
{
    readonly ObservableCollection<DownloadJob> _jobs = [];

    void InitDownloads()
    {
        DownloadList.ItemsSource = _jobs;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        timer.Tick += (_, _) => ShowDownloads();
        timer.Start();
        ShowDownloads();
    }

    void ShowDownloads()
    {
        var jobs = Downloads.All();
        foreach (var gone in _jobs.Except(jobs).ToList()) _jobs.Remove(gone);
        for (var i = 0; i < jobs.Count; i++)
            if (!_jobs.Contains(jobs[i])) _jobs.Insert(Math.Min(i, _jobs.Count), jobs[i]);
        foreach (var job in _jobs) job.Refresh();

        var active = jobs.Where(j => j.Active).ToList();
        var speed = active.Sum(j => j.Speed);
        var summary = active.Count == 0 ? "" : Loc.TF("{0} file đang tải", active.Count) + (speed >= 1 ? $" · {DownloadJob.Size((long)speed)}/s" : "");
        DownloadSummary.Text = active.Count > 0 ? summary : jobs.Count > 0 ? Loc.T("Không còn file nào đang tải.") : Loc.T("Chưa tải gì trong phiên này.");
        DownloadInfo.Text = summary;
        var total = active.Sum(j => j.Total);
        DownloadBar.Value = total > 0 ? (double)active.Where(j => j.Total > 0).Sum(j => j.Received) / total : 0;
        DownloadBar.Visibility = active.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void OnDownloadToggle(object sender, RoutedEventArgs e)
    {
        ((DownloadJob)((FrameworkElement)sender).DataContext).Toggle();
        ShowDownloads();
    }

    void OnDownloadCancel(object sender, RoutedEventArgs e)
    {
        ((DownloadJob)((FrameworkElement)sender).DataContext).Cancel();
        ShowDownloads();
    }

    void OnDownloadClear(object sender, RoutedEventArgs e)
    {
        Downloads.ClearFinished();
        ShowDownloads();
    }
}
