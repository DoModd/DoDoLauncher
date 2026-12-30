using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using DoDoLauncher.Core;

namespace DoDoLauncher;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        var (settings, settingsFile) = LoadSettings();
        if (settings.Language is not null) Loc.Set(settings.Language);
        if (Portable.IsInsideArchive(Environment.ProcessPath, System.IO.Path.GetTempPath()))
        {
            MessageBox.Show(Loc.T("Bạn đang mở launcher ngay trong file nén.\n\nGiải nén cả thư mục DoDoLauncher ra chỗ khác (ví dụ D:\\Games) rồi mở lại. ") +
                Loc.T("Chạy từ trong file nén thì mod và dữ liệu sẽ bị xoá khi đóng phần mềm giải nén."), "DoDoLauncher", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown();
            return;
        }
        System.Reflection.Assembly.Load("Accessibility");
        base.OnStartup(e);
        if (settings.Language is null) ChooseLanguage(settings, settingsFile);
        new MainWindow().Show();
    }

    static (Settings Settings, string File) LoadSettings()
    {
        var dataRoot = Portable.DataRoot(Environment.ProcessPath,
            System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DoDoLauncher"));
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

        var bg = (Color)ColorConverter.ConvertFromString("#0A0A0C");
        var surface = (Color)ColorConverter.ConvertFromString("#0F0F0F");
        var border = (Color)ColorConverter.ConvertFromString("#FFFFFF");
        var textMain = (Color)ColorConverter.ConvertFromString("#F5F5F7");
        var textSub = (Color)ColorConverter.ConvertFromString("#A1A1AA");
        var textAuto = (Color)ColorConverter.ConvertFromString("#09090B");
        var autoBg = (Color)ColorConverter.ConvertFromString("#09090B");
        var btnBg = (Color)ColorConverter.ConvertFromString("#18181B");
        var tagColor = (Color)ColorConverter.ConvertFromString("#71717A");

        var window = new Window
        {
            Title = "DoDo Launcher",
            Width = 420,
            Height = 540,
            Background = new SolidColorBrush(bg),
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = true,
            ShowActivated = true,
        };

        // Outer border with shadow
        var outer = new Border
        {
            Background = new SolidColorBrush(surface),
            CornerRadius = new CornerRadius(16),
            BorderBrush = new SolidColorBrush(border) { Opacity = 0.12 },
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0),
            Padding = new Thickness(28, 24, 28, 24),
        };

        var mainStack = new StackPanel { Orientation = Orientation.Vertical };

        // Header row
        var header = new Grid
        {
            Margin = new Thickness(0, 0, 0, 20),
        };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // D logo
        var logoBorder = new Border
        {
            Width = 32,
            Height = 32,
            Background = Brushes.White,
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(0, 0, 10, 0),
        };
        var logoText = new TextBlock
        {
            Text = "D",
            Foreground = new SolidColorBrush(bg),
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            FontFamily = new FontFamily("Segoe UI Variable, Inter, Be Vietnam Pro"),
        };
        logoBorder.Child = logoText;
        Grid.SetColumn(logoBorder, 0);
        header.Children.Add(logoBorder);

        var appName = new TextBlock
        {
            Text = "DoDo launcher",
            Foreground = new SolidColorBrush(textMain),
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            FontFamily = new FontFamily("Segoe UI Variable, Inter, Be Vietnam Pro"),
        };
        Grid.SetColumn(appName, 1);
        header.Children.Add(appName);

        var closeBtn = new Button
        {
            Content = "×",
            Width = 32,
            Height = 32,
            Background = Brushes.Transparent,
            BorderBrush = Brushes.Transparent,
            Foreground = new SolidColorBrush(textSub),
            FontSize = 20,
            Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        closeBtn.Click += (_, _) => { Save("auto"); window.Close(); };
        Grid.SetColumn(closeBtn, 2);
        header.Children.Add(closeBtn);

        mainStack.Children.Add(header);

        // Inset top highlight
        var highlight = new Rectangle
        {
            Height = 1,
            Fill = new SolidColorBrush(border) { Opacity = 0.12 },
            Margin = new Thickness(0, 0, 0, 20),
        };
        mainStack.Children.Add(highlight);

        // Title
        var title = new TextBlock
        {
            Text = "Choose your language",
            Foreground = new SolidColorBrush(textMain),
            FontSize = 20,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 6),
            FontFamily = new FontFamily("Segoe UI Variable, Inter, Be Vietnam Pro"),
        };
        mainStack.Children.Add(title);

        // Subtitle
        var subtitle = new TextBlock
        {
            Text = "Chọn ngôn ngữ của bạn",
            Foreground = new SolidColorBrush(textSub),
            FontSize = 13.5,
            Margin = new Thickness(0, 0, 0, 24),
            FontFamily = new FontFamily("Segoe UI Variable, Inter, Be Vietnam Pro"),
        };
        mainStack.Children.Add(subtitle);

        // Buttons container
        var buttons = new StackPanel { Margin = new Thickness(0, 0, 0, 0) };

        Button MakeButton(string content, string tag, string choice, Color fgColor, Color bgColor)
        {
            var border = new Border
            {
                Background = new SolidColorBrush(bgColor),
                CornerRadius = new CornerRadius(12),
                Margin = new Thickness(0, 0, 0, 10),
                Height = 50,
                Cursor = Cursors.Hand,
            };

            var grid = new Grid { Margin = new Thickness(16, 0, 16, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var label = new TextBlock
            {
                Text = content,
                Foreground = new SolidColorBrush(fgColor),
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                FontFamily = new FontFamily("Segoe UI Variable, Inter, Be Vietnam Pro"),
            };

            var tagText = new TextBlock
            {
                Text = tag,
                Foreground = new SolidColorBrush(tagColor),
                FontSize = 11,
                FontFamily = new FontFamily("Consolas, Cascadia Mono, monospace"),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(8, 0, 0, 0),
            };

            Grid.SetColumn(label, 0);
            Grid.SetColumn(tagText, 1);
            grid.Children.Add(label);
            grid.Children.Add(tagText);

            var btn = new Button
            {
                Content = grid,
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Cursor = Cursors.Hand,
            };

            btn.Click += (_, _) => { Save(choice); window.Close(); };

            border.Child = btn;
            buttons.Children.Add(border);

            // Hover/press transitions
            btn.MouseEnter += (_, _) => border.Background = new SolidColorBrush(bgColor) { Opacity = 0.85 };
            btn.MouseLeave += (_, _) => border.Background = new SolidColorBrush(bgColor);
            btn.PreviewMouseDown += (_, _) => border.Background = new SolidColorBrush(bgColor) { Opacity = 0.7 };
            btn.PreviewMouseUp += (_, _) => border.Background = new SolidColorBrush(bgColor) { Opacity = 0.85 };

            // Focus ring
            btn.GotFocus += (_, _) => border.BorderBrush = new SolidColorBrush(Colors.White);
            btn.GotFocus += (_, _) => border.BorderThickness = new Thickness(2);
            btn.LostFocus += (_, _) => border.BorderBrush = Brushes.Transparent;
            btn.LostFocus += (_, _) => border.BorderThickness = new Thickness(0);

            return btn;
        }

        MakeButton("Auto", "Windows: en", "auto", textAuto, autoBg);
        MakeButton("English", "EN", "en", textMain, btnBg);
        MakeButton("Tiếng Việt", "VI", "vi", textMain, btnBg);

        mainStack.Children.Add(buttons);

        outer.Child = mainStack;
        window.Content = outer;

        // Drag to move
        window.MouseLeftButtonDown += (_, e) =>
        {
            if (e.LeftButton == MouseButtonState.Pressed) window.DragMove();
        };

        window.Closing += (_, _) => { if (!picked) Save("auto"); };
        window.ShowDialog();
    }
}
