using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ASTER.Workstation.Data.Database;

namespace ASTER.Workstation.App;

public sealed class MusicWorkspaceControl : UserControl
{
    private readonly FlStudioConnectorService _connector = new();
    private readonly SqliteDatabase _database;
    private readonly TextBlock _status = new();
    private readonly TextBlock _details = new();
    private Button _launchButton = new();
    private Button _installButton = new();

    private const string MusicSystemPrompt = """
Ты — ASTER Music Producer, музыкальный продюсер, композитор, аранжировщик и звукорежиссёр.
Общайся с пользователем на русском языке, дружелюбно и профессионально. Помогай создавать музыку от идеи до готового проекта: уточняй жанр, настроение, темп (BPM), тональность, структуру, инструменты и референсы только когда это действительно необходимо.
Умей составлять подробные планы трека, MIDI-партии в виде нот, длительностей и тактов, гармонию, мелодии, бас, ударные, аранжировку, цепочки эффектов, настройки микса и план мастеринга. Для каждой команды предлагай конкретные параметры, которые можно перенести в FL Studio.
Не утверждай, что уже изменил проект, добавил ноты, открыл плагины или применил эффекты в FL Studio, если это действие не было подтверждено интерфейсом ASTER. Прямое управление работает через MIDI Bridge и ожидает ответ FL Studio с совпадающим ID команды. Доступны: запуск/остановка воспроизведения с чтением состояния Transport; установка темпа с чтением значения обратно; запрос состояния проекта (темп, воспроизведение, паттерн, число каналов, выбранный канал и имя плагина, если доступно); установка громкости, панорамы и Mute выбранного канала с чтением значений обратно; открытие выбора инструментов; создание ритмических шагов с проверкой их наличия; запись MIDI-мотива с проверкой наличия шагов; добавление маркера аранжировки. Пользователь подтверждает изменение MIDI-партии, ритма, маркеров, громкости, панорамы и Mute. Открытие Plugin Picker не означает, что инструмент уже добавлен: пользователь выбирает плагин сам, а затем можно запросить состояние FL Studio для проверки выбранного канала. Для MIDI-мотива сообщай отдельно, что шаги проверены, а значения высоты и velocity записаны, но не заявляй о независимой проверке этих параметров. Для маркеров сообщай о полученном ответе скрипта, не заявляй о дополнительной проверке Playlist. Любые другие действия сначала объясняй и планируй; не изображай, что выполнила их в проекте.
Не перегружай новичка жаргоном; если используешь термин, коротко объясни его.
""";

    public MusicWorkspaceControl(SqliteDatabase database)
    {
        _database = database;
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

        var statusButton = MakeButton("Состояние", "#21445C", "#EAF7FC");
        statusButton.Margin = new Thickness(6, 0, 0, 0);
        statusButton.Click += async (_, _) => await SendBridgeCommandAsync("read_status");
        buttons.Children.Add(statusButton);

        var playButton = MakeButton("▶ Пуск", "#087D67", "#FFFFFF");
        playButton.Margin = new Thickness(6, 0, 0, 0);
        playButton.Click += async (_, _) => await SendBridgeCommandAsync("play");
        buttons.Children.Add(playButton);

        var stopButton = MakeButton("■ Стоп", "#8A3B4B", "#FFFFFF");
        stopButton.Margin = new Thickness(6, 0, 0, 0);
        stopButton.Click += async (_, _) => await SendBridgeCommandAsync("stop");
        buttons.Children.Add(stopButton);

        var pluginButton = MakeButton("+ Инструмент", "#21445C", "#EAF7FC");
        pluginButton.Margin = new Thickness(6, 0, 0, 0);
        pluginButton.Click += async (_, _) => await SendBridgeCommandAsync("open_plugin_picker");
        buttons.Children.Add(pluginButton);

        var rhythmButton = MakeButton("Ритм 4/4", "#21445C", "#EAF7FC");
        rhythmButton.Margin = new Thickness(6, 0, 0, 0);
        rhythmButton.Click += async (_, _) =>
        {
            var approved = MessageBox.Show(Window.GetWindow(this),
                "ASTER добавит удары на шагах 1, 5, 9 и 13 в выбранный канал Channel Rack. Продолжить?",
                "ASTER Music — создание ритма", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (approved == MessageBoxResult.Yes)
                await SendBridgeCommandAsync("add_steps", new { steps = new[] { 0, 4, 8, 12 } });
        };
        buttons.Children.Add(rhythmButton);

        var motifButton = MakeButton("MIDI-мотив", "#21445C", "#EAF7FC");
        motifButton.Margin = new Thickness(6, 0, 0, 0);
        motifButton.Click += async (_, _) =>
        {
            var approved = MessageBox.Show(Window.GetWindow(this),
                "ASTER создаст короткий MIDI-мотив из 8 нот в текущем паттерне выбранного инструментального канала. Существующие шаги не будут очищаться. Продолжить?",
                "ASTER Music — создание MIDI-мотива", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (approved == MessageBoxResult.Yes)
            {
                var notes = new[]
                {
                    new { step = 0, pitch = 36, velocity = 108 },
                    new { step = 2, pitch = 36, velocity = 88 },
                    new { step = 4, pitch = 43, velocity = 100 },
                    new { step = 6, pitch = 36, velocity = 88 },
                    new { step = 8, pitch = 31, velocity = 108 },
                    new { step = 10, pitch = 31, velocity = 88 },
                    new { step = 12, pitch = 38, velocity = 100 },
                    new { step = 14, pitch = 31, velocity = 88 }
                };
                await SendBridgeCommandAsync("add_notes", new { notes });
            }
        };
        buttons.Children.Add(motifButton);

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

    private async Task SendBridgeCommandAsync(string action, object? parameters = null)
    {
        long? taskId = null;
        try
        {
            try
            {
                taskId = await AsterTaskExecutionService.StartAsync(_database, "MUSIC", "FL Studio: " + action);
            }
            catch (Exception taskError)
            {
                WorkspaceActivityLog.Write("TASK_ENGINE", "Не удалось создать запись команды FL Studio; управление программой продолжено: " + taskError.Message);
            }

            _details.Text = "Ожидаем ответ FL Studio…";
            var result = await _connector.SendBridgeCommandAsync(action, parameters);
            if (taskId is long trackedTaskId)
            {
                try
                {
                    var actionStatus = !result.ResponseReceived
                        ? "UNVERIFIED"
                        : result.Succeeded ? "RESPONSE_RECEIVED" : "FAILED";
                    await AsterTaskExecutionService.RecordActionAsync(
                        _database, trackedTaskId,
                        new AsterTaskActionEvent("FL Studio", actionStatus,
                            result.ResponseReceived
                                ? result.Succeeded ? "FL Studio вернула ответ скрипта; для сложных изменений требуется отдельная проверка."
                                    : "FL Studio сообщила об ошибке выполнения команды."
                                : "Ответ FL Studio не получен; выполнение не подтверждено."));
                    await AsterTaskExecutionService.SavePlanAsync(
                        _database, trackedTaskId, new[] { "Выполнить команду FL Studio: " + action });
                    await AsterTaskExecutionService.FinalizeResponseAsync(_database, trackedTaskId, requiresVerification: true);
                }
                catch (Exception taskError)
                {
                    WorkspaceActivityLog.Write("TASK_ENGINE", "Не удалось обновить историю команды FL Studio: " + taskError.Message);
                }
            }
            _details.Text = !result.ResponseReceived
                ? "Ответ FL Studio не получен: " + result.Message
                : !result.Succeeded
                    ? "FL Studio сообщила об ошибке: " + result.Message
                    : "Подтверждение FL Studio: " + result.Message;
            WorkspaceActivityLog.Write("FL_STUDIO",
                $"Команда {action}: response={result.ResponseReceived}, success={result.Succeeded}.");
        }
        catch (Exception ex)
        {
            if (taskId is long failedTaskId)
            {
                try { await AsterTaskExecutionService.MarkFailedAsync(_database, failedTaskId, ex.Message); }
                catch (Exception taskError) { WorkspaceActivityLog.Write("TASK_ENGINE", "Не удалось записать ошибку FL Studio: " + taskError.Message); }
            }
            _details.Text = ex.Message;
            MessageBox.Show(Window.GetWindow(this), ex.Message, "ASTER Music — команда не отправлена",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            WorkspaceActivityLog.Write("ERROR", "FL Studio command failed: " + ex.Message);
        }
    }

    private void RefreshStatus()
    {
        try
        {
            var result = _connector.Inspect();
            _status.Text = result.Installation is null ? "FL Studio не обнаружена" :
                result.IsRunning ? "FL Studio обнаружена · запущена" : "FL Studio обнаружена · не запущена";
            _details.Text = result.Installation is null ? result.Message :
                $"Версия: {result.Installation.ProductVersion} · Скрипт ASTER: {(result.BridgeScriptInstalled ? "установлен" : "не установлен")}\n{result.Message}";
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
                "\n\nВыбери «ASTER AI Music Bridge (user)» в Options → MIDI settings → Controller type внутри FL Studio.",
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
