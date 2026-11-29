using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ASTER.Workstation.Data.Database;

namespace ASTER.Workstation.App;

public sealed class MusicWorkspaceControl : UserControl
{
    private readonly FlStudioConnectorService _connector = new();
    private readonly TextBlock _status = new();
    private readonly TextBlock _details = new();
    private Button _launchButton = new();
    private Button _installButton = new();
    private Button _loopMidiButton = new();

    private const string MusicSystemPrompt = """
Ты — ASTER Music Producer, музыкальный продюсер, композитор, аранжировщик и звукорежиссёр.
Общайся с пользователем на русском языке, дружелюбно и профессионально. Помогай создавать музыку от идеи до готового проекта: уточняй жанр, настроение, темп (BPM), тональность, структуру, инструменты и референсы только когда это действительно необходимо.
Умей составлять подробные планы трека, MIDI-партии в виде нот, длительностей и тактов, гармонию, мелодии, бас, ударные, аранжировку, цепочки эффектов, настройки микса и план мастеринга. Для каждой команды предлагай конкретные параметры, которые можно перенести в FL Studio.
Не утверждай, что уже изменил проект, добавил ноты, открыл плагины или применил эффекты в FL Studio: сейчас чат помогает планировать и готовить инструкции, а реальное двустороннее управление FL Studio будет подключаться отдельно. Если пользователь просит выполнить действие непосредственно в FL Studio, честно объясни текущую границу и предложи подготовить точную последовательность действий.
Не перегружай новичка жаргоном; если используешь термин, коротко объясни его.
""";

    public MusicWorkspaceControl(SqliteDatabase database)
    {
        Content = BuildView(database);
        Loaded += (_, _) => RefreshStatus();
    }

    private UIElement BuildView(SqliteDatabase database)
    {
        var root = new Grid { Background = Brush("#090F18") };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        header.Children.Add(new TextBlock
        {
            Text = "Музыкальная мастерская ASTER",
            FontSize = 25, FontWeight = FontWeights.SemiBold, Foreground = Brush("#EAF7FC")
        });
        header.Children.Add(new TextBlock
        {
            Text = "Твой ИИ-продюсер · FL Studio 2025 · создание музыки в диалоге",
            FontSize = 12, Margin = new Thickness(0, 5, 0, 0), Foreground = Brush("#91A7B8")
        });
        root.Children.Add(header);

        var connectionCard = new Border
        {
            Background = Brush("#102235"), BorderBrush = Brush("#24516A"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14),
            Padding = new Thickness(16), Margin = new Thickness(0, 0, 0, 12)
        };
        Grid.SetRow(connectionCard, 1);
        var cardGrid = new Grid();
        cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        connectionCard.Child = cardGrid;

        var statusStack = new StackPanel();
        statusStack.Children.Add(new TextBlock
        {
            Text = "ПОДКЛЮЧЕНИЕ FL STUDIO", FontSize = 10,
            FontWeight = FontWeights.SemiBold, Foreground = Brush("#16C8F5")
        });
        _status.Text = "Проверяем наличие FL Studio…";
        _status.FontSize = 15; _status.FontWeight = FontWeights.SemiBold;
        _status.Foreground = Brush("#EAF7FC"); _status.Margin = new Thickness(0, 7, 0, 4);
        statusStack.Children.Add(_status);
        _details.Text = "ASTER проверяет программу и MIDI-скрипт.";
        _details.TextWrapping = TextWrapping.Wrap; _details.Foreground = Brush("#A8BBC9"); _details.FontSize = 10;
        statusStack.Children.Add(_details);
        cardGrid.Children.Add(statusStack);

        var buttons = new WrapPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(12, 0, 0, 0)
        };
        var detectButton = MakeButton("Проверить", "#16C8F5", "#07131D");
        detectButton.Click += (_, _) => RefreshStatus();
        buttons.Children.Add(detectButton);
        _launchButton = MakeButton("Открыть FL Studio", "#21445C", "#EAF7FC");
        _launchButton.Margin = new Thickness(6, 0, 0, 0); _launchButton.Click += Launch_Click;
        buttons.Children.Add(_launchButton);
        _installButton = MakeButton("Установить скрипт", "#21445C", "#EAF7FC");
        _installButton.Margin = new Thickness(6, 0, 0, 0); _installButton.Click += InstallScript_Click;
        buttons.Children.Add(_installButton);
        _loopMidiButton = MakeButton("Скачать loopMIDI", "#21445C", "#EAF7FC");
        _loopMidiButton.Margin = new Thickness(6, 0, 0, 0);
        _loopMidiButton.ToolTip = "Официальная страница виртуального MIDI-порта loopMIDI";
        _loopMidiButton.Click += OpenLoopMidiDownload_Click;
        buttons.Children.Add(_loopMidiButton);
        var bridgeTestButton = MakeButton("Проверить связь", "#16C8F5", "#07131D");
        bridgeTestButton.Margin = new Thickness(6, 0, 0, 0);
        bridgeTestButton.Click += BridgeTest_Click;
        buttons.Children.Add(bridgeTestButton);
        var playButton = MakeButton("▶", "#21445C", "#EAF7FC");
        playButton.Margin = new Thickness(6, 0, 0, 0);
        playButton.Tag = "play";
        playButton.ToolTip = "Запустить воспроизведение в FL Studio";
        playButton.Click += BridgeCommand_Click;
        buttons.Children.Add(playButton);
        var stopButton = MakeButton("■", "#21445C", "#EAF7FC");
        stopButton.Margin = new Thickness(6, 0, 0, 0);
        stopButton.Tag = "stop";
        stopButton.ToolTip = "Остановить воспроизведение в FL Studio";
        stopButton.Click += BridgeCommand_Click;
        buttons.Children.Add(stopButton);
        Grid.SetColumn(buttons, 1); cardGrid.Children.Add(buttons);
        root.Children.Add(connectionCard);

        var chatCard = new Border
        {
            Background = Brush("#0B1724"), BorderBrush = Brush("#24516A"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), ClipToBounds = true
        };
        Grid.SetRow(chatCard, 2);
        var chatGrid = new Grid();
        chatGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        chatGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        chatCard.Child = chatGrid;
        var chatHeader = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 12, 18, 4) };
        chatHeader.Children.Add(new TextBlock
        {
            Text = "ASTER MUSIC AI", Foreground = Brush("#16C8F5"), FontSize = 11,
            FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center
        });
        chatHeader.Children.Add(new TextBlock
        {
            Text = "  Напиши, какую музыку будем создавать", Foreground = Brush("#A8BBC9"),
            FontSize = 11, VerticalAlignment = VerticalAlignment.Center
        });
        chatGrid.Children.Add(chatHeader);
        var chat = new ChatWindow(database, "MUSIC", "Музыкальная мастерская", MusicSystemPrompt, showCloseButton: false);
        Grid.SetRow(chat, 1); chatGrid.Children.Add(chat);
        root.Children.Add(chatCard);
        return root;
    }

    private void RefreshStatus()
    {
        try
        {
            var result = _connector.Inspect();
            _status.Text = result.Installation is null ? "FL Studio не обнаружена" :
                result.IsRunning ? "FL Studio обнаружена · запущена" : "FL Studio обнаружена · не запущена";
            _details.Text = result.Installation is null ? result.Message :
                $"Версия: {result.Installation.ProductVersion} · Скрипт ASTER: {(result.BridgeScriptInstalled ? "установлен" : "не установлен")} · loopMIDI: {(result.LoopMidiRunning ? "запущен" : "не запущен")}\n{result.Message}";
            _launchButton.IsEnabled = result.Installation is not null && !result.IsRunning;
            _installButton.IsEnabled = result.Installation is not null;
            WorkspaceActivityLog.Write("FL_STUDIO", result.Message);
        }
        catch (Exception ex)
        {
            _status.Text = "Ошибка проверки FL Studio"; _details.Text = ex.Message;
            _launchButton.IsEnabled = false; _installButton.IsEnabled = false;
            WorkspaceActivityLog.Write("ERROR", "FL Studio discovery failed: " + ex.Message);
        }
    }

    private async void BridgeTest_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _status.Text = "Проверяем двустороннюю связь с FL Studio…";
            var reply = await _connector.SendBridgeCommandAsync("ping");
            _status.Text = reply.Ok ? "ASTER подключён к FL Studio" : "FL Studio вернула ошибку";
            _details.Text = reply.Message;
            WorkspaceActivityLog.Write(reply.Ok ? "FL_STUDIO" : "ERROR", reply.Message);
        }
        catch (Exception ex)
        {
            _status.Text = "Связь с FL Studio пока не установлена";
            _details.Text = ex.Message;
            WorkspaceActivityLog.Write("ERROR", "FL Studio bridge ping failed: " + ex.Message);
            MessageBox.Show(Window.GetWindow(this), ex.Message,
                "ASTER Music — проверка связи", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void BridgeCommand_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string command }) return;
        try
        {
            var reply = await _connector.SendBridgeCommandAsync(command);
            _status.Text = reply.Ok ? "Команда выполнена в FL Studio" : "FL Studio отклонила команду";
            _details.Text = reply.Message;
            WorkspaceActivityLog.Write(reply.Ok ? "FL_STUDIO" : "ERROR", reply.Message);
        }
        catch (Exception ex)
        {
            _status.Text = "Не удалось выполнить команду";
            _details.Text = ex.Message;
            WorkspaceActivityLog.Write("ERROR", "FL Studio command failed: " + ex.Message);
            MessageBox.Show(Window.GetWindow(this), ex.Message,
                "ASTER Music — ошибка команды", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Launch_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var installation = _connector.DiscoverInstallation();
            if (installation is null)
            {
                MessageBox.Show(Window.GetWindow(this), "FL Studio не найдена. Проверь путь установки.",
                    "ASTER Music", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _connector.Launch(installation);
            _status.Text = "Команда запуска FL Studio отправлена";
            _details.Text = "Нажми «Проверить», чтобы обновить состояние.";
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
                "Скрипт ASTER установлен:\n\n" + path +
                "\n\nДля подключения без физической MIDI-клавиатуры сначала создай виртуальный порт в loopMIDI. Затем в FL Studio открой Options → MIDI settings, выбери этот порт в разделе Input, включи Enable и назначь Controller type «ASTER AI Music Bridge (user)».",
                "ASTER Music — скрипт установлен", MessageBoxButton.OK, MessageBoxImage.Information);
            WorkspaceActivityLog.Write("FL_STUDIO", "Установлен MIDI script: " + path);
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), "Не удалось установить скрипт ASTER.\n\n" + ex.Message,
                "ASTER Music — ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
            WorkspaceActivityLog.Write("ERROR", "FL Studio script installation failed: " + ex.Message);
        }
    }


    private void OpenLoopMidiDownload_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "https://www.tobias-erichsen.de/software/loopmidi.html",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), ex.Message,
                "ASTER Music — не удалось открыть страницу", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static Button MakeButton(string text, string background, string foreground) => new()
    {
        Content = text, Padding = new Thickness(11, 8, 11, 8),
        Background = Brush(background), Foreground = Brush(foreground),
        BorderBrush = Brush("#31516B"), BorderThickness = new Thickness(1),
        FontSize = 10, Cursor = System.Windows.Input.Cursors.Hand
    };

    private static SolidColorBrush Brush(string color) =>
        new((Color)ColorConverter.ConvertFromString(color));
}
