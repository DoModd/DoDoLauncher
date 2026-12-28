using System.Windows;
using DoDoLauncher.Core;

namespace DoDoLauncher;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        if (Portable.IsInsideArchive(Environment.ProcessPath, Path.GetTempPath()))
        {
            MessageBox.Show("Bạn đang mở launcher ngay trong file nén.\n\nGiải nén cả thư mục DoDoLauncher ra chỗ khác (ví dụ D:\\Games) rồi mở lại. " +
                "Chạy từ trong file nén thì mod và dữ liệu sẽ bị xoá khi đóng phần mềm giải nén.", "DoDoLauncher", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown();
            return;
        }
        // WPF loads this the first time it shows a tooltip. Loading it now means replacing the exe while
        // the launcher is running cannot take it down later.
        System.Reflection.Assembly.Load("Accessibility");
        base.OnStartup(e);
        new MainWindow().Show();
    }
}
