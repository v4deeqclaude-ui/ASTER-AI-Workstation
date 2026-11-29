using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ASTER.Workstation.App;

public sealed class MusicWorkspaceControl : UserControl
{
    private readonly FlStudioConnectorService _connector = new();
    private readonly TextBlock _status = new();
    private readonly TextBlock _details = new();
    private readonly Button _launchButton = new();
    private readonly Button _installButton = new();

    public MusicWorkspaceControl()
    {
        Content = BuildView();
        Loaded += (_, _) => RefreshStatus();
    }

    private UIElement BuildView()
    {
        var root = new Grid { Background = Brush("#090F18") };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 20) };
        header.Children.Add(new TextBlock
        {
            Text = "Музыкальная мастерская ASTER",
            FontSize = 25,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brush("#EAF7FC")
        });
        header.Children.Add(new TextBlock
        {
            Text = "FL Studio 2025 · автономный музыкальный продюсер",
            FontSize = 12,
            Margin = new Thickness(0, 5, 0, 0),
            Foreground = Brush("#91A7B8")
        });
        root.Children.Add(header);

        var card = new Border
        {
            GridRow = 1,
            Background = Brush("#102235"),
            BorderBrush = Brush("#24516A"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(18),
            Margin = new Thickness(0, 0, 0, 16)
        };
        var cardStack = new StackPanel();
        card.Child = cardStack;

        var title = new TextBlock
        {
            Text = "ПОДКЛЮЧЕНИЕ FL STUDIO",
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brush("#16C8F5")
        };
        cardStack.Children.Add(title);

        _status.Text = "Проверяем наличие FL Studio…";
        _status.FontSize = 16;
        _status.FontWeight = FontWeights.SemiBold;
        _status.Foreground = Brush("#EAF7FC");
        _status.Margin = new Thickness(0, 12, 0, 6);
        cardStack.Children.Add(_status);

        _details.Text = "ASTER найдёт установленную программу и подготовит MIDI-скрипт связи.";
        _details.TextWrapping = TextWrapping.Wrap;
        _details.Foreground = Brush("#A8BBC9");
        _details.FontSize = 11;
        cardStack.Children.Add(_details);

        var buttons = new WrapPanel { Margin = new Thickness(0, 18, 0, 0) };
        var detectButton = MakeButton("Проверить FL Studio", "#16C8F5", "#07131D");
        detectButton.Click += (_, _) => RefreshStatus();
        buttons.Children.Add(detectButton);

        _launchButton = MakeButton("Открыть FL Studio", "#21445C", "#EAF7FC");
        _launchButton.Margin = new Thickness(8, 0, 0, 0);
        _launchButton.Click += Launch_Click;
        buttons.Children.Add(_launchButton);

        _installButton = MakeButton("Установить скрипт ASTER", "#21445C", "#EAF7FC");
        _installButton.Margin = new Thickness(8, 0, 0, 0);
        _installButton.Click += InstallScript_Click;
        buttons.Children.Add(_installButton);
        cardStack.Children.Add(buttons);
        root.Children.Add(card);

        var info = new Border
        {
            GridRow = 2,
            Background = Brush("#101A27"),
            BorderBrush = Brush("#263B50"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(18),
            VerticalAlignment = VerticalAlignment.Top
        };
        var infoStack = new StackPanel();
        info.Child = infoStack;
        infoStack.Children.Add(new TextBlock
        {
            Text = "ЧТО ПРОИСХОДИТ НА ЭТОМ ЭТАПЕ",
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brush("#91A7B8")
        });
        infoStack.Children.Add(InfoLine("1", "ASTER обнаруживает установленную FL Studio и её версию."));
        infoStack.Children.Add(InfoLine("2", "При необходимости запускает FL Studio."));
        infoStack.Children.Add(InfoLine("3", "Устанавливает скрипт ASTER в пользовательскую папку MIDI Scripts."));
        infoStack.Children.Add(InfoLine("4", "Ты выбираешь ASTER AI Music Bridge в настройках MIDI FL Studio."));
        var note = new TextBlock
        {
            Text = "Важно: установка скрипта ещё не означает, что двустороннее управление уже подключено. После выбора скрипта проверим его запуск, затем добавим MIDI-команды и подтверждение связи.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("#E8C98A"),
            FontSize = 11,
            Margin = new Thickness(0, 14, 0, 0)
        };
        infoStack.Children.Add(note);
        root.Children.Add(info);
        return root;
    }

    private void RefreshStatus()
    {
        try
        {
            var result = _connector.Inspect();
            _status.Text = result.Installation is null
                ? "FL Studio не обнаружена"
                : result.IsRunning
                    ? "FL Studio обнаружена · запущена"
                    : "FL Studio обнаружена · не запущена";
            _details.Text = result.Installation is null
                ? result.Message
                : $"Версия: {result.Installation.ProductVersion}\nПуть: {result.Installation.ExecutablePath}\n" +
                  $"Скрипт ASTER: {(result.BridgeScriptInstalled ? "установлен" : "ещё не установлен")}\n" +
                  $"Состояние: {result.Message}";
            _launchButton.IsEnabled = result.Installation is not null && !result.IsRunning;
            _installButton.IsEnabled = result.Installation is not null;
            WorkspaceActivityLog.Write("FL_STUDIO", result.Message);
        }
        catch (Exception ex)
        {
            _status.Text = "Ошибка проверки FL Studio";
            _details.Text = ex.Message;
            _launchButton.IsEnabled = false;
            _installButton.IsEnabled = false;
            WorkspaceActivityLog.Write("ERROR", "FL Studio discovery failed: " + ex.Message);
        }
    }

    private void Launch_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var installation = _connector.DiscoverInstallation();
            if (installation is null)
            {
                MessageBox.Show(Window.GetWindow(this), "FL Studio не найдена. Установи её в стандартную папку или сообщи нам путь установки.",
                    "ASTER Music", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _connector.Launch(installation);
            _status.Text = "Команда запуска FL Studio отправлена";
            _details.Text = "Ожидаем запуск программы. Нажми «Проверить FL Studio», чтобы обновить состояние.";
            WorkspaceActivityLog.Write("FL_STUDIO", "Запущена FL Studio: " + installation.ExecutablePath);
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), ex.Message, "ASTER Music — ошибка запуска",
                MessageBoxButton.OK, MessageBoxImage.Error);
            WorkspaceActivityLog.Write("ERROR", "FL Studio launch failed: " + ex.Message);
        }
    }

    private void InstallScript_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = _connector.InstallBridgeScript();
            RefreshStatus();
            MessageBox.Show(Window.GetWindow(this),
                "Скрипт ASTER установлен:

" + path +
                "

Следующий шаг — выбрать «ASTER AI Music Bridge (user)» в Options → MIDI settings → Controller type внутри FL Studio.",
                "ASTER Music — скрипт установлен", MessageBoxButton.OK, MessageBoxImage.Information);
            WorkspaceActivityLog.Write("FL_STUDIO", "Установлен MIDI script: " + path);
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), "Не удалось установить скрипт ASTER.

" + ex.Message,
                "ASTER Music — ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
            WorkspaceActivityLog.Write("ERROR", "FL Studio script installation failed: " + ex.Message);
        }
    }

    private static TextBlock InfoLine(string number, string text)
    {
        var line = new TextBlock
        {
            Text = number + "   " + text,
            FontSize = 12,
            Foreground = Brush("#D8E6EF"),
            Margin = new Thickness(0, 10, 0, 0),
            TextWrapping = TextWrapping.Wrap
        };
        return line;
    }

    private static Button MakeButton(string text, string background, string foreground) => new()
    {
        Content = text,
        Padding = new Thickness(13, 9, 13, 9),
        Background = Brush(background),
        Foreground = Brush(foreground),
        BorderBrush = Brush("#31516B"),
        BorderThickness = new Thickness(1),
        FontSize = 11,
        Cursor = System.Windows.Input.Cursors.Hand
    };

    private static SolidColorBrush Brush(string color) =>
        new((Color)ColorConverter.ConvertFromString(color));
}
