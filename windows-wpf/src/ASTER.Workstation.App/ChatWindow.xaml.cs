using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ASTER.Workstation.Core.Services;
using ASTER.Workstation.Data.Database;
using Microsoft.Win32;

namespace ASTER.Workstation.App;

public sealed class ChatMessageView
{
    public string Author { get; init; } = "";
    public string Content { get; init; } = "";
}

public partial class ChatWindow : UserControl
{
    private readonly SqliteDatabase _database;
    private readonly ObservableCollection<ChatMessageView> _messages = new();
    private readonly string _workspaceKey;
    private readonly string _sectionTitle;
    private readonly string _systemPrompt;
    private bool _sending;
    private readonly List<string> _attachments = new();

    public ChatWindow(
        SqliteDatabase database,
        string workspaceKey = "CHAT",
        string sectionTitle = "ИИ-чат",
        string systemPrompt = "",
        bool showCloseButton = true)
    {
        InitializeComponent();
        _database = database;
        _workspaceKey = workspaceKey;
        _sectionTitle = sectionTitle;
        _systemPrompt = systemPrompt;
        CloseWorkspaceButton.Visibility = showCloseButton && workspaceKey != "HOME" ? Visibility.Visible : Visibility.Collapsed;
        if (workspaceKey == "MUSIC")
        {
            QuickActionAnalyze.Content = "♧\nАнализ трека";
            QuickActionAnalyze.Tag = "Помоги проанализировать мой музыкальный замысел или текущий трек. Составь понятный план.";
            QuickActionCreate.Content = "⚒\nСоздать трек";
            QuickActionCreate.Tag = "Помоги создать новый трек с нуля. Предложи жанр, BPM, тональность и структуру.";
            QuickActionArrange.Content = "◇\nАранжировка";
            QuickActionArrange.Tag = "Составь подробную аранжировку трека по тактам: вступление, куплет, припев, переходы и финал.";
            QuickActionSound.Content = "✧\nЗвук и микс";
            QuickActionSound.Tag = "Предложи звучание, инструменты, эффекты и настройки микса для моего трека.";
            QuickActionExport.Content = "⌘\nЭкспорт";
            QuickActionExport.Tag = "Помоги подготовить проект FL Studio к экспорту: настройки качества, формат и проверка перед рендером.";
        }
        MessagesList.ItemsSource = _messages;
        Loaded += async (_, _) => await LoadMessagesAsync();
    }

    private async Task LoadMessagesAsync()
    {
        await using var connection = _database.CreateConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Role, Content FROM AiMessages WHERE Workspace = $workspace ORDER BY Id;";
        command.Parameters.AddWithValue("$workspace", _workspaceKey);
        await using var reader = await command.ExecuteReaderAsync();
        var loadedCount = 0;
        while (await reader.ReadAsync())
        {
            AddMessage(reader.GetString(0), reader.GetString(1));
            loadedCount++;
        }
        WorkspaceActivityLog.Write("CHAT", $"Загружена история раздела «{_sectionTitle}»: {loadedCount} сообщений.");
        ScrollToEnd();
    }

    private void Attach_Click(object sender, RoutedEventArgs e)
    {
        AddPopup.IsOpen = !AddPopup.IsOpen;
        IntegrationIconsPanel.Visibility = Visibility.Visible;
        AttachmentOptionsPanel.Visibility = Visibility.Collapsed;
    }

    private void AddPopupTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button) return;
        var showFiles = string.Equals(button.Tag?.ToString(), "files", StringComparison.OrdinalIgnoreCase);
        IntegrationIconsPanel.Visibility = showFiles ? Visibility.Collapsed : Visibility.Visible;
        AttachmentOptionsPanel.Visibility = showFiles ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Integration_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string integrationName }) return;
        AddPopup.IsOpen = false;
        if (Window.GetWindow(this) is MainWindow mainWindow)
            mainWindow.OpenIntegrationCatalog(integrationName);
    }

    private void PopupAddFiles_Click(object sender, RoutedEventArgs e)
    {
        AddPopup.IsOpen = false;
        AddFiles("Все файлы (*.*)|*.*");
        UpdateAttachmentsLabel();
    }

    private void PopupAddImages_Click(object sender, RoutedEventArgs e)
    {
        AddPopup.IsOpen = false;
        AddFiles("Изображения|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp");
        UpdateAttachmentsLabel();
    }

    private void PopupAddCode_Click(object sender, RoutedEventArgs e)
    {
        AddPopup.IsOpen = false;
        AddFiles("Файлы кода|*.cs;*.xaml;*.json;*.xml;*.py;*.js;*.ts;*.html;*.css;*.sql;*.md;*.txt");
        UpdateAttachmentsLabel();
    }

    private void PopupAddFolder_Click(object sender, RoutedEventArgs e)
    {
        AddPopup.IsOpen = false;
        AddFolder();
        UpdateAttachmentsLabel();
    }

    private void PopupClearAttachments_Click(object sender, RoutedEventArgs e)
    {
        _attachments.Clear();
        UpdateAttachmentsLabel();
        AddPopup.IsOpen = false;
    }

    private void AddFiles(string filter)
    {
        var dialog = new OpenFileDialog { Title = "Выбери материалы для ASTER", Filter = filter, Multiselect = true };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
            foreach (var file in dialog.FileNames)
                if (!_attachments.Contains(file, StringComparer.OrdinalIgnoreCase)) _attachments.Add(file);
    }

    private void AddFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Выбери папку с материалами", Multiselect = false };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true && !_attachments.Contains(dialog.FolderName, StringComparer.OrdinalIgnoreCase))
            _attachments.Add(dialog.FolderName);
    }

    private void UpdateAttachmentsLabel()
    {
        AttachmentsText.Text = _attachments.Count == 0 ? "" : "Вложения: " + string.Join(", ", _attachments.Select(Path.GetFileName));
        AttachButton.ToolTip = _attachments.Count == 0 ? "Добавить файлы и папки" : "Вложения: " + _attachments.Count + " · правый клик — очистить";
    }

    private void CloseWorkspace_Click(object sender, RoutedEventArgs e)
    {
        (Window.GetWindow(this) as MainWindow)?.ReturnToHome();
    }

    private void AttachButton_Clear(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _attachments.Clear();
        UpdateAttachmentsLabel();
    }

    private void CopyMessage_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ChatMessageView message }) return;
        try
        {
            Clipboard.SetText(message.Content ?? string.Empty);
            StatusText.Text = "Сообщение скопировано.";
            WorkspaceActivityLog.Write("CHAT", $"Скопировано сообщение из раздела «{_sectionTitle}».");
        }
        catch (Exception ex)
        {
            StatusText.Text = "Не удалось скопировать сообщение.";
            WorkspaceActivityLog.Write("ERROR", "Chat copy failed: " + ex.Message);
            MessageBox.Show(Window.GetWindow(this), "Не удалось скопировать текст.\\n\\n" + ex.Message,
                "ASTER", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void QuickAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string prompt } && !string.IsNullOrWhiteSpace(prompt))
        {
            MessageInput.Text = prompt;
            MessageInput.Focus();
            MessageInput.CaretIndex = MessageInput.Text.Length;
        }
    }

    private async void Send_Click(object sender, RoutedEventArgs e) => await SendMessageAsync();

    private async void MessageInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
        {
            e.Handled = true;
            await SendMessageAsync();
        }
    }

    private async Task SendMessageAsync()
    {
        var text = MessageInput.Text.Trim();
        if (_sending || (string.IsNullOrWhiteSpace(text) && _attachments.Count == 0)) return;

        var promptText = text;
        foreach (var path in _attachments.ToArray())
        {
            if (File.Exists(path))
            {
                var extension = Path.GetExtension(path).ToLowerInvariant();
                var readable = new[] { ".txt", ".md", ".cs", ".json", ".xml", ".yaml", ".yml", ".log", ".csv", ".xaml", ".py", ".js", ".ts", ".html", ".css", ".sql" };
                if (readable.Contains(extension))
                {
                    try
                    {
                        var content = await File.ReadAllTextAsync(path);
                        if (content.Length > 20000) content = content[..20000] + "\n[Файл сокращён до 20 000 символов]";
                        promptText += "\n\n[Содержимое файла: " + Path.GetFileName(path) + "]\n" + content;
                    }
                    catch (Exception ex) { promptText += "\n[Не удалось прочитать " + Path.GetFileName(path) + ": " + ex.Message + "]"; }
                }
                else promptText += "\n[Прикреплён файл " + Path.GetFileName(path) + ". Текущая локальная модель не умеет анализировать этот тип вложения напрямую.]";
            }
            else if (Directory.Exists(path))
            {
                var files = Directory.GetFiles(path, "*", SearchOption.TopDirectoryOnly).Take(40);
                promptText += "\n[Папка " + path + ". Файлы верхнего уровня: " + string.Join(", ", files.Select(Path.GetFileName)) + "]";
            }
        }

        var settings = AiProviderSettings.Load();
        _sending = true;
        SendButton.IsEnabled = false;
        MessageInput.IsEnabled = false;
        MessageInput.Clear();

        WorkspaceActivityLog.Write("CHAT", $"Отправлено сообщение в раздел «{_sectionTitle}» (символов: {promptText.Length}, вложений: {_attachments.Count}).");
        AddMessage("user", string.IsNullOrWhiteSpace(text) ? "Материалы: " + string.Join(", ", _attachments.Select(Path.GetFileName)) : text);
        await SaveMessageAsync("user", promptText);
        _attachments.Clear();
        UpdateAttachmentsLabel();
        StatusText.Text = $"ASTER обращается к локальной модели {settings.OllamaModel}…";

        try
        {
            var history = await ReadRecentMessagesAsync(24);
            if (!string.IsNullOrWhiteSpace(_systemPrompt))
                history.Insert(0, ("system", _systemPrompt));

            var configuredServers = ReadConfiguredMcpServers();
            string answer;
            if (configuredServers.Any(x => x.Enabled))
            {
                var serverNames = string.Join("\n", configuredServers.Where(x => x.Enabled).Select(x =>
                    x.TransportType.Equals("streamable-http", StringComparison.OrdinalIgnoreCase)
                        ? "• " + x.Name + " — Streamable HTTP: " + x.Endpoint
                        : "• " + x.Name + " — STDIO: " + x.Command + " " + x.Arguments));
                var launchApproved = MessageBox.Show(
                    Window.GetWindow(this),
                    "Для этого запроса ASTER подключится к следующим MCP-серверам:\n\n" + serverNames + "\n\nПодключение может предоставить ИИ инструменты для действий от вашего имени. Продолжить?",
                    "Подтверждение подключения MCP-серверов",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning) == MessageBoxResult.Yes;
                if (!launchApproved)
                    throw new OperationCanceledException("Запуск MCP-серверов отменён пользователем.");
                StatusText.Text = "ASTER подключает MCP-инструменты…";
                answer = await McpRuntimeService.SendWithToolsAsync(
                    settings.OllamaEndpoint,
                    settings.OllamaModel,
                    history,
                    configuredServers,
                    (toolName, arguments) => Dispatcher.InvokeAsync(() =>
                        MessageBox.Show(
                            Window.GetWindow(this),
                            $"ASTER хочет выполнить внешний инструмент:\n\n{toolName}\n\nПараметры:\n{arguments}\n\nРазрешить выполнение?",
                            "Подтверждение MCP-действия",
                            MessageBoxButton.YesNo,
                            MessageBoxImage.Warning) == MessageBoxResult.Yes).Task);
            }
            else
            {
                answer = await OllamaChatClient.SendAsync(settings.OllamaEndpoint, settings.OllamaModel, history);
            }
            AddMessage("assistant", answer);
            await SaveMessageAsync("assistant", answer);
            StatusText.Text = "Ответ получен от локальной модели. История раздела сохранена.";
            WorkspaceActivityLog.Write("CHAT", $"Получен ответ Ollama в разделе «{_sectionTitle}».");
        }
        catch (Exception ex)
        {
            StatusText.Text = "Не удалось получить ответ от Ollama.";
            AddMessage("system", "Ошибка: " + ex.Message);
            WorkspaceActivityLog.Write("ERROR", "Ошибка локального AI-запроса: " + ex.Message);
        }
        finally
        {
            _sending = false;
            SendButton.IsEnabled = true;
            MessageInput.IsEnabled = true;
            MessageInput.Focus();
        }
    }

    private static List<McpServerEntry> ReadConfiguredMcpServers()
    {
        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ASTER", "Catalogs", "mcp-servers.json");
        if (!File.Exists(path)) return new();
        try
        {
            return JsonSerializer.Deserialize<List<McpServerEntry>>(File.ReadAllText(path)) ?? new();
        }
        catch (Exception ex)
        {
            WorkspaceActivityLog.Write("ERROR", "Не удалось прочитать конфигурацию MCP: " + ex.Message);
            return new();
        }
    }

    private async Task<List<(string Role, string Content)>> ReadRecentMessagesAsync(int limit)
    {
        var items = new List<(string Role, string Content)>();
        await using var connection = _database.CreateConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Role, Content FROM AiMessages WHERE Workspace = $workspace ORDER BY Id DESC LIMIT $limit;";
        command.Parameters.AddWithValue("$workspace", _workspaceKey);
        command.Parameters.AddWithValue("$limit", limit);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) items.Add((reader.GetString(0), reader.GetString(1)));
        items.Reverse();
        return items;
    }

    private async Task SaveMessageAsync(string role, string content)
    {
        await using var connection = _database.CreateConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO AiMessages (Role, Content, CreatedUtc, Workspace) VALUES ($role, $content, $created, $workspace);";
        command.Parameters.AddWithValue("$role", role);
        command.Parameters.AddWithValue("$content", content);
        command.Parameters.AddWithValue("$created", DateTime.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$workspace", _workspaceKey);
        await command.ExecuteNonQueryAsync();
    }

    private void AddMessage(string role, string content)
    {
        _messages.Add(new ChatMessageView
        {
            Author = role switch { "user" => "ТЫ", "assistant" => "ASTER AI", _ => "СИСТЕМА" },
            Content = content
        });
        ScrollToEnd();
    }

    private void ScrollToEnd()
    {
        if (_messages.Count > 0) MessagesList.ScrollIntoView(_messages[^1]);
    }
}