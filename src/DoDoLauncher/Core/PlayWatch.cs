using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace DoDoLauncher.Core;

public enum GameWait { Started, Cancelled, LauncherClosed, TimedOut }

/// <summary>What happens between pressing Play and the game's window: the game's own launcher opens first.</summary>
public static class PlayWatch
{
    /// <summary>
    /// Waits until the game runs. Gives up when cancelled, when nothing of the game's launcher has been running for
    /// <paramref name="grace"/> (it may restart itself while updating), or after <paramref name="limit"/>.
    /// </summary>
    public static async Task<GameWait> WaitForGame(Func<bool> gameRunning, Func<bool> launcherRunning,
        TimeSpan grace, TimeSpan limit, TimeSpan poll, CancellationToken cancel)
    {
        var watch = Stopwatch.StartNew();
        TimeSpan? goneSince = null;
        while (true)
        {
            if (gameRunning()) return GameWait.Started;
            if (cancel.IsCancellationRequested) return GameWait.Cancelled;
            if (watch.Elapsed > limit) return GameWait.TimedOut;
            if (launcherRunning()) goneSince = null;
            else
            {
                goneSince ??= watch.Elapsed;
                if (watch.Elapsed - goneSince > grace) return GameWait.LauncherClosed;
            }
            try { await Task.Delay(poll, cancel); }
            catch (OperationCanceledException) { return GameWait.Cancelled; }
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int process);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

    /// <summary>
    /// True while any program stored in <paramref name="folder"/> or below is running. Looked up by location
    /// rather than name, since the launcher may hand over to a differently named program. One that cannot be
    /// read counts as not there, which at worst leaves the cancel button as the only way out.
    /// </summary>
    public static bool AnyRunningUnder(string folder)
    {
        var prefix = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                var handle = OpenProcess(0x1000, false, process.Id);
                if (handle == IntPtr.Zero) continue;
                try
                {
                    var name = new StringBuilder(1024);
                    var size = name.Capacity;
                    if (QueryFullProcessImageName(handle, 0, name, ref size) && name.ToString().StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
                }
                finally { CloseHandle(handle); }
            }
        }
        return false;
    }
}