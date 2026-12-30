using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace DoDoLauncher;

public partial class MainWindow
{
    /// <summary>
    /// Opens every page once behind the loading screen, so their controls and pictures are already built
    /// when the user gets to them. A slow network only costs its time limit.
    /// </summary>
    async Task PreloadAsync()
    {
        var total = Stopwatch.StartNew();
        var home = Tabs.SelectedItem;
        // The translation page is left out: opening it starts another program.
        var pages = Tabs.Items.Cast<TabItem>().Where((t, i) => i != 5 && t != home).ToList();
        try
        {
            SplashText.Text = Loc.T("Đang nạp ảnh filter...");
            SplashBar.Maximum = pages.Count + 1;
            await PrepareFilterPicturesAsync();
            SplashBar.Value = 1;

            foreach (var page in pages)
            {
                SplashText.Text = Loc.TF("Đang chuẩn bị {0}...", page.Header);
                Tabs.SelectedItem = page;
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                if ((string)page.Header == "GameBanana")
                {
                    var clock = Stopwatch.StartNew();
                    while (OnlineList.ItemsSource is null && clock.Elapsed < TimeSpan.FromSeconds(6)) await Task.Delay(100);
                }
                SplashBar.Value++;
            }
        }
        catch (Exception e) { Log(Loc.T("Nạp sẵn chưa xong: ") + e.Message); }
        finally
        {
            Tabs.SelectedItem = home;
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Splash.Visibility = Visibility.Collapsed;
            Log(Loc.TF("Đã nạp sẵn các trang trong {0:0.0} giây.", total.Elapsed.TotalSeconds));
        }
    }
}