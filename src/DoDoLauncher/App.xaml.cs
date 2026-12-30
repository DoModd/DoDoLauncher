using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using DoDoLauncher.Core;

namespace DoDoLauncher;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        var (settings, settingsFile) = LoadSettings();
        if (settings.Language is not null) Loc.Set(settings.Language);
        if (Portable.IsInsideArchive(Environment.ProcessPath, Path.GetTempPath()))
        {
            MessageBox.Show(Loc.T("Bạn đang mở launcher ngay trong file nén.\n\nGiải nén cả thư mục DoDoLauncher ra chỗ khác (ví dụ D:\\Games) rồi mở lại. ") +
                Loc.T("Chạy từ trong file nén thì mod và dữ liệu sẽ bị xoá khi đóng phần mềm giải nén."), "DoDoLauncher", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown();
            return;
        }
        // WPF loads this the first time it shows a tooltip. Loading it now means replacing the exe while
        // the launcher is running cannot take it down later.
        System.Reflection.Assembly.Load("Accessibility");
        base.OnStartup(e);
        if (settings.Language is null) ChooseLanguage(settings, settingsFile);
        new MainWindow().Show();
    }

    static (Settings Settings, string File) LoadSettings()
    {
        var dataRoot = Portable.DataRoot(Environment.ProcessPath,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DoDoLauncher"));
        var file = new AppPaths(dataRoot).SettingsFile;
        return (Files.ReadJson<Settings>(file) ?? new Settings(), file);
    }

    static void ChooseLanguage(Settings settings, string settingsFile)
    {
        var picked = false;
        void Save(string choice)
        {
            settings.Language = choice;
            Files.WriteJson(settingsFile, settings);
            Loc.Set(choice);
            picked = true;
        }

        var window = new Window
        {
            Title = "DoDo Launcher",
            Width = 400,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = true
        };
        var stack = new StackPanel { Margin = new Thickness(24) };
        stack.Children.Add(new TextBlock
        {
            Text = "Choose your language\nChọn ngôn ngữ của bạn",
            FontSize = 15,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 0, 0, 16)
        });
        Button Make(string content, string choice)
        {
            var button = new Button { Content = content, Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(0, 8, 0, 8) };
            button.Click += (_, _) => { Save(choice); window.Close(); };
            stack.Children.Add(button);
            return button;
        }
        Make(Loc.TF("Tự động (Windows: {0})", CultureInfo.CurrentUICulture.TwoLetterISOLanguageName), "auto");
        Make("Tiếng Việt", "vi");
        Make("English", "en");
        window.Content = stack;
        window.Closing += (_, _) => { if (!picked) Save("auto"); };
        window.ShowDialog();
    }
}
