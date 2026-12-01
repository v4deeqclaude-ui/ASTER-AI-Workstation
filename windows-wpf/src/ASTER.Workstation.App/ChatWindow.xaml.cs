using System.Net.Http;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ASTER.Workstation.Core.Models;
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
    private readonly string? _mcpServerNameFilter;
    private string _additionalWorkspaceContext = "";
    private bool _sending;
    private CancellationTokenSource? _sendCancellation;
    private readonly List<string> _attachments = new();

    public ChatWindow(
        SqliteDatabase database,
        string workspaceKey = "CHAT",
        string sectionTitle = "ИИ-чат",
        string systemPrompt = "",
        bool showCloseButton = true,
        string? mcpServerNameFilter = null)
    {
        InitializeComponent();
        _database = database;
        _workspaceKey = workspaceKey;
        _sectionTitle = sectionTitle;
        _systemPrompt = systemPrompt;
        _mcpServerNameFilter = string.IsNullOrWhiteSpace(mcpServerNameFilter) ? null : mcpServerNameFilter.Trim();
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

    public void SetWorkspaceContext(string context)
    {
        _additionalWorkspaceContext = string.IsNullOrWhiteSpace(context)
            ? ""
            : context.Trim();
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
        try
        {
            var latestTask = await AsterTaskExecutionService.GetLatestActiveAsync(_database, _workspaceKey);
            TaskProgressText.Text = latestTask is null ? "" : AsterTaskExecutionService.FormatProgress(latestTask);
        }
        catch (Exception taskError)
        {
            WorkspaceActivityLog.Write("TASK_ENGINE", "Не удалось загрузить состояние последней задачи: " + taskError.Message);
        }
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

    private void CancelSend_Click(object sender, RoutedEventArgs e)
    {
        if (_sendCancellation is null) return;
        CancelButton.IsEnabled = false;
        StatusText.Text = "Отменяем текущий запрос…";
        _sendCancellation.Cancel();
    }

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
        var requestTimer = Stopwatch.StartNew();
        _sending = true;
        SendButton.IsEnabled = false;
        MessageInput.IsEnabled = false;
        MessageInput.Clear();

        WorkspaceActivityLog.Write("CHAT", $"Отправлено сообщение в раздел «{_sectionTitle}» (символов: {promptText.Length}, вложений: {_attachments.Count}).");
        AddMessage("user", string.IsNullOrWhiteSpace(text) ? "Материалы: " + string.Join(", ", _attachments.Select(Path.GetFileName)) : text);
        try
        {
            await SaveMessageAsync("user", promptText);
        }
        catch (Exception saveError)
        {
            StatusText.Text = "Не удалось сохранить сообщение в локальную историю.";
            AddMessage("system", "Сообщение не отправлено: не удалось сохранить его в истории. " + saveError.Message);
            WorkspaceActivityLog.Write("ERROR", "Не удалось сохранить сообщение перед отправкой: " + saveError.Message);
            _sending = false;
            SendButton.IsEnabled = true;
            MessageInput.IsEnabled = true;
            MessageInput.Focus();
            return;
        }
        _sendCancellation?.Dispose();
        _sendCancellation = new CancellationTokenSource();
        var cancellationToken = _sendCancellation.Token;
        CancelButton.Visibility = Visibility.Visible;
        CancelButton.IsEnabled = true;
        StatusText.Text = "ASTER готовит запрос…";
        try
        {
            // Persist durable facts without generating an embedding before the answer.
            // Semantic vectors can be created later during explicit memory retrieval/backfill.
            await AsterMemoryService.CaptureFromUserMessageAsync(
                _database, _workspaceKey, text, cancellationToken: cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            StatusText.Text = "Запрос отменён. Твоё сообщение сохранено в истории.";
            AddMessage("system", "Запрос отменён пользователем. Сообщение сохранено — можно отправить его повторно.");
            WorkspaceActivityLog.Write("CHAT", "Запрос отменён во время подготовки памяти; сообщение осталось в истории.");
            _sending = false;
            _sendCancellation.Dispose();
            _sendCancellation = null;
            CancelButton.Visibility = Visibility.Collapsed;
            CancelButton.IsEnabled = true;
            SendButton.IsEnabled = true;
            MessageInput.IsEnabled = true;
            MessageInput.Focus();
            return;
        }
        catch (Exception memoryError)
        {
            WorkspaceActivityLog.Write("MEMORY", "Не удалось сохранить воспоминание: " + memoryError.Message);
        }
        _attachments.Clear();
        UpdateAttachmentsLabel();
        StatusText.Text = "ASTER обращается к Qwen…";
        long? activeTaskId = null;

        try
        {
            var resourceProfile = AsterResourceIntelligenceService.GetProfile();
            var history = await ReadRecentMessagesAsync(resourceProfile.MaxHistoryMessages);
            var conversationContext = AsterConversationContextService.Analyze(history, text);
            var priorUserMessage = conversationContext.PriorUserMessage;
            var priorUserMessageForIntent = conversationContext.IsNegativeReply ? null : priorUserMessage;
            var resumableTask = await AsterTaskExecutionService.GetLatestActiveAsync(_database, _workspaceKey);
            var isExplicitResume = resumableTask is not null &&
                AsterTaskExecutionService.IsExplicitResumeRequest(text);
            if (resumableTask is not null &&
                AsterTaskExecutionService.IsExplicitCompletionConfirmation(text))
            {
                var completedByUser = await AsterTaskExecutionService.ConfirmCompletionByUserAsync(
                    _database, resumableTask.Id, "Пользователь явно подтвердил завершение задачи.");
                var completionResponse = completedByUser
                    ? $"Задача #{resumableTask.Id} отмечена завершённой по твоему подтверждению."
                    : "Пока не могу закрыть задачу: в журнале есть действие с ошибкой, отменённое действие или шаг, ожидающий подтверждения. Сначала нужно разрешить эту блокировку.";
                AddMessage("assistant", completionResponse);
                await SaveMessageAsync("assistant", completionResponse);
                var completionSnapshot = await AsterTaskExecutionService.GetLatestAsync(_database, _workspaceKey);
                if (completionSnapshot is not null)
                    TaskProgressText.Text = AsterTaskExecutionService.FormatProgress(completionSnapshot);
                StatusText.Text = completedByUser ? "Задача закрыта по подтверждению пользователя." : "Задача остаётся открытой до разрешения блокировки.";
                WorkspaceActivityLog.Write("TASK_ENGINE", completedByUser
                    ? "Пользователь подтвердил завершение задачи."
                    : "Завершение отклонено: остались заблокированные или неподтверждённые действия.");
                return;
            }

            if (isExplicitResume)
                priorUserMessageForIntent = resumableTask!.Goal;
            var memoryQuery = isExplicitResume
                ? conversationContext.MemoryQuery + " " + resumableTask!.Goal
                : conversationContext.MemoryQuery;
            history = AsterConversationContextService.SelectRecentHistory(history);
            float[]? queryEmbedding = null;
            var useSemanticMemory = AsterPerformanceIntelligenceService.ShouldUseSemanticMemory(
                memoryQuery, _workspaceKey, conversationContext.IsFollowUp, resumableTask is not null);
            var embeddingTimer = Stopwatch.StartNew();
            if (useSemanticMemory)
            {
                try
                {
                    queryEmbedding = await OllamaEmbeddingClient.GetEmbeddingAsync(
                        settings.OllamaEndpoint, settings.OllamaEmbeddingModel, memoryQuery, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (Exception embeddingError)
                {
                    WorkspaceActivityLog.Write("MEMORY", "Семантический поиск недоступен; используется обычный поиск: " + embeddingError.Message);
                }
            }
            WorkspaceActivityLog.Write("PERFORMANCE",
                $"Семантический поиск памяти: {(useSemanticMemory ? "запрошен" : "пропущен коротким маршрутом")}; {embeddingTimer.ElapsedMilliseconds} мс.");

            if (queryEmbedding is not null &&
                AsterPerformanceIntelligenceService.TryBeginEmbeddingBackfill())
            {
                try
                {
                    await AsterMemoryService.BackfillMissingEmbeddingsAsync(
                        _database, settings.OllamaEndpoint, settings.OllamaEmbeddingModel, 1);
                }
                catch (Exception backfillError)
                {
                    WorkspaceActivityLog.Write("MEMORY", "Не удалось дополнить семантические векторы старых воспоминаний: " + backfillError.Message);
                }
            }

            var memorySearchTimer = Stopwatch.StartNew();
            var shouldSearchMemory = AsterPerformanceIntelligenceService.ShouldSearchMemory(memoryQuery);
            var memories = shouldSearchMemory
                ? await AsterMemoryService.SearchAsync(
                    _database, memoryQuery, resourceProfile.MaxMemoryFacts, _workspaceKey, queryEmbedding, settings.OllamaEmbeddingModel)
                : new List<AsterMemoryEntry>();
            WorkspaceActivityLog.Write("PERFORMANCE",
                shouldSearchMemory
                    ? $"Поиск памяти: {memorySearchTimer.ElapsedMilliseconds} мс; найдено {memories.Count} записей."
                    : "Поиск памяти пропущен: короткий социальный ответ.");
            var adaptiveRuleLimit = Math.Min(5, Math.Max(2, resourceProfile.MaxMemoryFacts / 2));
            var adaptiveRules = await AsterMemoryService.GetByCategoryAsync(
                _database, "Адаптивные правила", limit: adaptiveRuleLimit);
            memories = adaptiveRules
                .Concat(memories.Where(item => !string.Equals(
                    item.Category, "Адаптивные правила", StringComparison.OrdinalIgnoreCase)))
                .DistinctBy(item => item.Id)
                .Take(resourceProfile.MaxMemoryFacts)
                .ToList();

            var promptTimer = Stopwatch.StartNew();
            var activeTaskContext = await AsterTaskExecutionService.BuildResumeContextAsync(_database, _workspaceKey);
            var dependencyContext = await AsterTaskDependencyStore.BuildContextAsync(_database, _workspaceKey);
            if (!string.IsNullOrWhiteSpace(dependencyContext))
                activeTaskContext = string.Join(Environment.NewLine + Environment.NewLine,
                    new[] { activeTaskContext, dependencyContext }.Where(value => !string.IsNullOrWhiteSpace(value)));
            var intelligencePrompt = AsterIntelligenceService.BuildSystemPrompt(
                _workspaceKey, _sectionTitle, _systemPrompt, memories, text, priorUserMessageForIntent,
                conversationContext.PriorAssistantContext, conversationContext.IsNegativeReply, activeTaskContext);
            if (!string.IsNullOrWhiteSpace(_additionalWorkspaceContext))
                intelligencePrompt += "\n\n" + _additionalWorkspaceContext;
            var skillContext = AsterSkillRuntime.BuildContext(memoryQuery, _workspaceKey);
            if (!string.IsNullOrWhiteSpace(skillContext))
                intelligencePrompt += "\n\n" + skillContext;
            WorkspaceActivityLog.Write("PERFORMANCE",
                $"Формирование контекста: {promptTimer.ElapsedMilliseconds} мс; {intelligencePrompt.Length} символов.");
            history.Insert(0, ("system", intelligencePrompt));
            if (memories.Count > 0)
                await AsterMemoryService.MarkUsedAsync(_database, memories.Select(x => x.Id));

            var taskAnalysis = AsterReasoningService.Analyze(_workspaceKey, text, priorUserMessageForIntent);
            if (conversationContext.IsNegativeReply)
            {
                const string declinedResponse = "Хорошо. Не буду выполнять предложенное действие. Ничего не изменено.";
                AddMessage("assistant", declinedResponse);
                await SaveMessageAsync("assistant", declinedResponse);
                StatusText.Text = "Предложенное действие отклонено; инструменты не запускались.";
                WorkspaceActivityLog.Write("REASONING", "Пользователь отклонил последнее предложение; выполнение остановлено.");
                return;
            }

            if (taskAnalysis.RequiresClarification)
            {
                var clarification = AsterReasoningService.BuildClarificationResponse(taskAnalysis);
                AddMessage("assistant", clarification);
                await SaveMessageAsync("assistant", clarification);
                StatusText.Text = "Нужно уточнение перед выполнением задачи.";
                WorkspaceActivityLog.Write("REASONING", "Выполнение приостановлено: обнаружена неоднозначность или противоречие в запросе.");
                return;
            }

            if (taskAnalysis.RequiresPlan || taskAnalysis.RequiresVerification || taskAnalysis.RequiresApproval)
            {
                try
                {
                    var canResume = resumableTask is not null &&
                        (isExplicitResume ||
                         (conversationContext.IsFollowUp &&
                          AsterTaskExecutionService.IsSameTaskGoal(resumableTask.Goal, taskAnalysis.Goal)));
                    if (canResume)
                    {
                        activeTaskId = resumableTask!.Id;
                        await AsterTaskExecutionService.ResumeTaskAsync(_database, activeTaskId.Value);
                        TaskProgressText.Text = $"Задача #{activeTaskId}: восстановлена из контрольной точки…";
                    }
                    else
                    {
                        activeTaskId = await AsterTaskExecutionService.StartAsync(_database, _workspaceKey, taskAnalysis.ResolvedGoal);
                        TaskProgressText.Text = $"Задача #{activeTaskId}: формируется план…";
                    }
                }
                catch (Exception taskError)
                {
                    WorkspaceActivityLog.Write("TASK_ENGINE", "Не удалось восстановить или создать запись задачи; обычный чат продолжен: " + taskError.Message);
                }
            }

            var directResponse = _workspaceKey == "MUSIC"
                ? await TryExecuteMusicCommandAsync(text)
                : null;
            if (directResponse is not null)
            {
                if (activeTaskId is null)
                {
                    try { activeTaskId = await AsterTaskExecutionService.StartAsync(_database, _workspaceKey, taskAnalysis.ResolvedGoal); }
                    catch (Exception taskError) { WorkspaceActivityLog.Write("TASK_ENGINE", "Не удалось создать запись прямой команды FL Studio: " + taskError.Message); }
                }
                AddMessage("assistant", directResponse);
                await SaveMessageAsync("assistant", directResponse);
                if (activeTaskId is long musicTaskId)
                {
                    var musicSteps = AsterTaskExecutionService.ExtractPlanSteps(directResponse, taskAnalysis.ResolvedGoal);
                    await AsterTaskExecutionService.SavePlanAsync(_database, musicTaskId, musicSteps);
                    await AsterTaskDependencyStore.SaveDependenciesAsync(
                        _database, musicTaskId,
                        AsterTaskDependencyPlanner.ExtractDependencies(directResponse, musicSteps));
                    var musicActionStatus =
                        directResponse.StartsWith("Не удалось", StringComparison.OrdinalIgnoreCase) ||
                        directResponse.StartsWith("FL Studio вернула ошибку", StringComparison.OrdinalIgnoreCase)
                            ? "FAILED"
                            : directResponse.Contains("отменено", StringComparison.OrdinalIgnoreCase)
                                ? "NOT_EXECUTED"
                                : directResponse.StartsWith("FL Studio подтвердила", StringComparison.OrdinalIgnoreCase)
                                    ? "RESPONSE_RECEIVED"
                                    : "UNVERIFIED";
                    var musicActionSummary = musicActionStatus switch
                    {
                        "FAILED" => "Передача команды в FL Studio завершилась ошибкой.",
                        "NOT_EXECUTED" => "Действие отменено; команда не отправлялась.",
                        "RESPONSE_RECEIVED" => "FL Studio вернула ответ скрипта; для сложных изменений требуется отдельная проверка состояния проекта.",
                        _ => "Ответ FL Studio не получен; фактическое выполнение команды не подтверждено."
                    };
                    await AsterTaskExecutionService.RecordActionAsync(
                        _database, musicTaskId,
                        new AsterTaskActionEvent("FL Studio", musicActionStatus, musicActionSummary));
                    await AsterTaskExecutionService.FinalizeResponseAsync(_database, musicTaskId, requiresVerification: true);
                    var snapshot = await AsterTaskExecutionService.GetLatestAsync(_database, _workspaceKey);
                    if (snapshot is not null) TaskProgressText.Text = AsterTaskExecutionService.FormatProgress(snapshot);
                }
                StatusText.Text = "Команда ASTER передана в музыкальную мастерскую FL Studio.";
                WorkspaceActivityLog.Write("FL_STUDIO", "Обработана прямая команда из музыкального чата.");
                return;
            }

            var configuredServers = ReadConfiguredMcpServers(_mcpServerNameFilter);
            var configuredModel = settings.OllamaModel;
            var inferenceDecision = AsterInferenceRouter.Select(
                configuredModel,
                promptText,
                priorUserMessageForIntent);
            var selectedModel = configuredModel;
            var requiresDeepModel = inferenceDecision.Profile == "Deep" || configuredServers.Any(x => x.Enabled);
            if (settings.EnableAutomaticModelRouting)
            {
                try
                {
                    var installedModels = await AsterModelSelectionService.GetInstalledModelsAsync(
                        settings.OllamaEndpoint, cancellationToken);
                    var modelSelection = AsterModelSelectionService.Select(
                        configuredModel,
                        settings.OllamaFastModel,
                        settings.OllamaDeepModel,
                        requiresDeepModel,
                        installedModels,
                        AsterPerformanceManager.GetAvailablePhysicalMemoryBytes(),
                        requiresCoding: AsterInferenceRouter.IsCodingTask(promptText, priorUserMessageForIntent),
                        codingModel: settings.OllamaCodingModel);
                    selectedModel = modelSelection.Model;
                    WorkspaceActivityLog.Write(
                        "MODEL_ROUTER",
                        $"Выбрана модель {selectedModel} ({modelSelection.Profile}): {modelSelection.Reason}");
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception modelDiscoveryError)
                {
                    WorkspaceActivityLog.Write(
                        "MODEL_ROUTER",
                        "Не удалось обновить список моделей Ollama; используется настроенная резервная модель " +
                        configuredModel + ". " + modelDiscoveryError.Message);
                }
            }

            inferenceDecision = AsterInferenceRouter.Select(
                selectedModel,
                promptText,
                priorUserMessageForIntent,
                forceDeepReasoning: requiresDeepModel);
            WorkspaceActivityLog.Write(
                "INFERENCE_ROUTER",
                $"Выбран профиль {inferenceDecision.Profile} для {selectedModel}: {inferenceDecision.Reason}");
            string answer;
            string providerDescription;
            var modelTimer = Stopwatch.StartNew();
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
                {
                    if (activeTaskId is long declinedTaskId)
                    {
                        await AsterTaskExecutionService.RecordActionAsync(
                            _database, declinedTaskId,
                            new AsterTaskActionEvent("MCP", "NOT_EXECUTED",
                                "Пользователь отклонил запуск MCP-серверов; инструменты не запускались."));
                        var snapshot = await AsterTaskExecutionService.GetLatestAsync(_database, _workspaceKey);
                        if (snapshot is not null) TaskProgressText.Text = AsterTaskExecutionService.FormatProgress(snapshot);
                    }
                    throw new OperationCanceledException("Запуск MCP-серверов отменён пользователем.");
                }
                if (activeTaskId is null)
                    activeTaskId = await AsterTaskExecutionService.StartAsync(_database, _workspaceKey, taskAnalysis.ResolvedGoal);
                StatusText.Text = "ASTER подключает MCP-инструменты…";
                answer = await McpRuntimeService.SendWithToolsAsync(
                    settings.OllamaEndpoint,
                    selectedModel,
                    history,
                    configuredServers,
                    (toolName, arguments) => Dispatcher.InvokeAsync(() =>
                        MessageBox.Show(
                            Window.GetWindow(this),
                            $"ASTER хочет выполнить внешний инструмент:\n\n{toolName}\n\nПараметры:\n{arguments}\n\nРазрешить выполнение?",
                            "Подтверждение MCP-действия",
                            MessageBoxButton.YesNo,
                            MessageBoxImage.Warning) == MessageBoxResult.Yes).Task,
                    cancellationToken: cancellationToken,
                    onActionEvent: async actionEvent =>
                    {
                        if (activeTaskId is null)
                            activeTaskId = await AsterTaskExecutionService.StartAsync(_database, _workspaceKey, taskAnalysis.ResolvedGoal);
                        if (activeTaskId is not long taskId) return;
                        await AsterTaskExecutionService.RecordActionAsync(_database, taskId, actionEvent);
                        var snapshot = await AsterTaskExecutionService.GetLatestAsync(_database, _workspaceKey);
                        if (snapshot is not null)
                            await Dispatcher.InvokeAsync(() => TaskProgressText.Text = AsterTaskExecutionService.FormatProgress(snapshot));
                    },
                    think: inferenceDecision.Think);
                providerDescription = $"MCP + {selectedModel}";
            }
            else
            {
                answer = await SendWithOllamaRecoveryAsync(
                    settings.OllamaEndpoint, selectedModel, history, cancellationToken,
                    inferenceDecision.Think, inferenceDecision.OutputTokenBudget,
                    settings.EnableAutomaticModelUnload);
                providerDescription = $"Локальная Qwen · {selectedModel}";
            }
            WorkspaceActivityLog.Write("PERFORMANCE",
                $"Ответ модели и MCP: {modelTimer.ElapsedMilliseconds} мс; маршрут: {providerDescription}.");
            var qualityFindings = AsterResponseQualityGuard.Analyze(answer);
            if (qualityFindings.Count > 0)
            {
                try
                {
                    var review = await AsterResponseQualityGuard.ReviewAndCorrectAsync(
                        settings.OllamaEndpoint, settings.OllamaModel, history, answer);
                    answer = review.Answer;
                    qualityFindings = review.Findings;
                    if (review.WasCorrected)
                        WorkspaceActivityLog.Write("QUALITY_GUARD", "Локальная самопроверка исправила обнаруженные несоответствия до отправки ответа.");
                }
                catch (Exception reviewError)
                {
                    WorkspaceActivityLog.Write("QUALITY_GUARD", "Автоматическая коррекция не удалась; исходный ответ сохранён: " + reviewError.Message);
                }
            }
            foreach (var finding in qualityFindings)
                WorkspaceActivityLog.Write("QUALITY_GUARD", finding);

            AddMessage("assistant", answer);
            await SaveMessageAsync("assistant", answer);

            if (activeTaskId is long completedTaskId)
            {
                var plannedSteps = AsterTaskExecutionService.ExtractPlanSteps(answer, taskAnalysis.ResolvedGoal);
                await AsterTaskExecutionService.SavePlanAsync(_database, completedTaskId, plannedSteps);
                await AsterTaskDependencyStore.SaveDependenciesAsync(
                    _database, completedTaskId,
                    AsterTaskDependencyPlanner.ExtractDependencies(answer, plannedSteps));
                await AsterTaskExecutionService.FinalizeResponseAsync(
                    _database, completedTaskId, taskAnalysis.RequiresVerification);
                var snapshot = await AsterTaskExecutionService.GetLatestAsync(_database, _workspaceKey);
                if (snapshot is not null) TaskProgressText.Text = AsterTaskExecutionService.FormatProgress(snapshot);
            }

            if (text.Length >= 24)
            {
                try
                {
                    var curatedCount = await AsterMemoryCurator.CurateFromMessageAsync(
                        _database, settings.OllamaEndpoint, settings.OllamaModel,
                        _workspaceKey, text, settings.OllamaEmbeddingModel);
                    if (curatedCount > 0)
                        WorkspaceActivityLog.Write("MEMORY", $"Умный отбор сохранил или обновил фактов: {curatedCount}.");

                }
                catch (Exception curatorError)
                {
                    WorkspaceActivityLog.Write("MEMORY", "Умный отбор памяти пропущен; обычный чат продолжен: " + curatorError.Message);
                }

                try
                {
                    var learnedRules = await AsterAdaptiveLearningService.LearnFromMessageAsync(
                        _database, settings.OllamaEndpoint, settings.OllamaEmbeddingModel,
                        _workspaceKey, text);
                    if (learnedRules > 0)
                        WorkspaceActivityLog.Write("ADAPTIVE_LEARNING", $"Сохранено устойчивых правил пользователя: {learnedRules}.");
                }
                catch (Exception adaptiveError)
                {
                    WorkspaceActivityLog.Write("ADAPTIVE_LEARNING", "Адаптивное обучение пропущено; обычный чат продолжен: " + adaptiveError.Message);
                }
            }
            StatusText.Text = $"Ответ получен: {providerDescription}. История раздела сохранена.";
            WorkspaceActivityLog.Write("CHAT", $"Получен ответ через {providerDescription} в разделе «{_sectionTitle}».");
        }
        catch (Exception ex)
        {
            if (activeTaskId is long failedTaskId)
            {
                try
                {
                    await AsterTaskExecutionService.MarkFailedAsync(_database, failedTaskId, ex.Message);
                    var snapshot = await AsterTaskExecutionService.GetLatestAsync(_database, _workspaceKey);
                    if (snapshot is not null) TaskProgressText.Text = AsterTaskExecutionService.FormatProgress(snapshot);
                }
                catch (Exception taskError)
                {
                    WorkspaceActivityLog.Write("TASK_ENGINE", "Не удалось обновить состояние задачи после ошибки: " + taskError.Message);
                }
            }
            if (ex is OperationCanceledException && cancellationToken.IsCancellationRequested)
            {
                StatusText.Text = "Запрос отменён. Твоё сообщение сохранено в истории.";
                AddMessage("system", "Запрос отменён пользователем. Сообщение сохранено — можно отправить его повторно.");
                WorkspaceActivityLog.Write("CHAT", "Запрос отменён пользователем; сообщение осталось в истории.");
            }
            else
            {
                StatusText.Text = "Не удалось получить ответ от выбранной модели.";
                AddMessage("system", "Ошибка: " + ex.Message);
                WorkspaceActivityLog.Write("ERROR", "Ошибка локального AI-запроса: " + ex.Message);
            }
        }
        finally
        {
            WorkspaceActivityLog.Write("PERFORMANCE",
                $"Полный цикл запроса в «{_workspaceKey}»: {requestTimer.ElapsedMilliseconds} мс.");
            _sending = false;
            _sendCancellation?.Dispose();
            _sendCancellation = null;
            CancelButton.Visibility = Visibility.Collapsed;
            CancelButton.IsEnabled = true;
            SendButton.IsEnabled = true;
            MessageInput.IsEnabled = true;
            MessageInput.Focus();
        }
    }

    private async Task<string?> TryExecuteMusicCommandAsync(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        var normalized = text.ToLowerInvariant();
        var connector = new FlStudioConnectorService();

        try
        {
            if (normalized.Contains("проверь состояние fl studio") ||
                normalized.Contains("проверь состояние фл студио") ||
                normalized.Contains("что сейчас в fl studio") ||
                normalized.Contains("какой сейчас темп"))
            {
                var result = await connector.SendBridgeCommandAsync("read_status");
                return FormatFlStudioResult(result);
            }

            if (normalized.Contains("останови воспроизведение") ||
                normalized.Contains("останови музыку") ||
                normalized == "стоп" || normalized.Contains("нажми stop"))
            {
                var result = await connector.SendBridgeCommandAsync("stop");
                return FormatFlStudioResult(result);
            }

            if (normalized.Contains("запусти воспроизведение") ||
                normalized.Contains("начни воспроизведение") ||
                normalized.Contains("нажми play"))
            {
                var result = await connector.SendBridgeCommandAsync("play");
                return FormatFlStudioResult(result);
            }

            if (normalized.Contains("открой выбор инструментов") ||
                normalized.Contains("открой список инструментов") ||
                normalized.Contains("добавь инструмент"))
            {
                var result = await connector.SendBridgeCommandAsync("open_plugin_picker");
                if (result.ResponseReceived && result.Succeeded)
                    return "Окно выбора инструментов открыто. Выбери плагин в FL Studio; ASTER не будет считать инструмент добавленным до подтверждения его появления в Channel Rack. " + result.Message;
                return FormatFlStudioResult(result);
            }

            if (Regex.IsMatch(normalized, @"\b(установи|поставь|измени|задай)\b") &&
                Regex.Match(normalized,
                    @"(?:темп(?:а)?\s*(?:на|=|:)?\s*(?<tempo>\d{2,3})|(?<tempo>\d{2,3})\s*bpm)",
                    RegexOptions.IgnoreCase) is { Success: true } tempoMatch)
            {
                var tempo = int.Parse(tempoMatch.Groups["tempo"].Value);
                var result = await connector.SendBridgeCommandAsync("set_tempo", new { tempo });
                return FormatFlStudioResult(result);
            }

            if (normalized.Contains("громкость") &&
                Regex.Match(normalized, @"(?<percent>\d{1,3})\s*(?:%|процент(?:ов|а)?)") is { Success: true } volumeMatch)
            {
                var percent = int.Parse(volumeMatch.Groups["percent"].Value);
                if (percent < 0 || percent > 100)
                    return "Громкость должна быть от 0 до 100 процентов.";
                var approved = MessageBox.Show(
                    Window.GetWindow(this),
                    $"Установить громкость выбранного канала на {percent}%? Текущее значение будет заменено.",
                    "ASTER Music — громкость канала",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
                if (!approved) return "Изменение громкости отменено. Проект не изменён.";
                var result = await connector.SendBridgeCommandAsync("set_channel_volume", new { volume = percent / 100.0 });
                return FormatFlStudioResult(result);
            }

            if (normalized.Contains("панорам") &&
                Regex.Match(normalized, @"(?<percent>-?\d{1,3})\s*%") is { Success: true } panMatch)
            {
                var percent = int.Parse(panMatch.Groups["percent"].Value);
                if (normalized.Contains("влево")) percent = -Math.Abs(percent);
                else if (normalized.Contains("вправо")) percent = Math.Abs(percent);
                if (percent < -100 || percent > 100)
                    return "Панорама должна быть от -100% (влево) до +100% (вправо).";
                var approved = MessageBox.Show(
                    Window.GetWindow(this),
                    $"Установить панораму выбранного канала на {percent}%? Текущее значение будет заменено.",
                    "ASTER Music — панорама канала",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
                if (!approved) return "Изменение панорамы отменено. Проект не изменён.";
                var result = await connector.SendBridgeCommandAsync("set_channel_pan", new { pan = percent / 100.0 });
                return FormatFlStudioResult(result);
            }

            if (normalized.Contains("заглуши выбранный канал") ||
                normalized.Contains("выключи звук канала"))
            {
                var approved = MessageBox.Show(
                    Window.GetWindow(this),
                    "Заглушить выбранный канал Channel Rack?",
                    "ASTER Music — Mute канала",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
                if (!approved) return "Отключение звука канала отменено.";
                var result = await connector.SendBridgeCommandAsync("set_channel_mute", new { muted = true });
                return FormatFlStudioResult(result);
            }

            if (normalized.Contains("включи звук канала"))
            {
                var approved = MessageBox.Show(
                    Window.GetWindow(this),
                    "Включить звук выбранного канала Channel Rack?",
                    "ASTER Music — включение канала",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
                if (!approved) return "Включение звука канала отменено.";
                var result = await connector.SendBridgeCommandAsync("set_channel_mute", new { muted = false });
                return FormatFlStudioResult(result);
            }

            if (normalized.Contains("создай басовую партию") ||
                normalized.Contains("создай midi-мотив") ||
                normalized.Contains("создай midi мотив"))
            {
                var approved = MessageBox.Show(
                    Window.GetWindow(this),
                    "ASTER создаст 8 MIDI-нот в текущем паттерне выбранного канала. Существующие шаги не будут очищаться. Продолжить?",
                    "ASTER Music — создание MIDI-партии",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question) == MessageBoxResult.Yes;
                if (!approved)
                    return "Создание MIDI-партии отменено. Проект не изменён.";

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
                var result = await connector.SendBridgeCommandAsync("add_notes", new { notes });
                return FormatFlStudioResult(result);
            }

            if (normalized.Contains("создай ритм") || normalized.Contains("добавь ударные"))
            {
                var approved = MessageBox.Show(
                    Window.GetWindow(this),
                    "ASTER добавит удары на шагах 1, 5, 9 и 13 в выбранный канал Channel Rack. Существующие шаги останутся. Продолжить?",
                    "ASTER Music — создание ритма",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question) == MessageBoxResult.Yes;
                if (!approved)
                    return "Создание ритма отменено. Проект не изменён.";

                var result = await connector.SendBridgeCommandAsync("add_steps", new { steps = new[] { 0, 4, 8, 12 } });
                return FormatFlStudioResult(result);
            }

            if (normalized.Contains("добавь маркер интро") ||
                normalized.Contains("поставь маркер интро"))
            {
                var approved = MessageBox.Show(
                    Window.GetWindow(this),
                    "ASTER добавит маркер INTRO в текущую позицию Playlist. Продолжить?",
                    "ASTER Music — маркер аранжировки",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question) == MessageBoxResult.Yes;
                if (!approved)
                    return "Создание маркера INTRO отменено. Проект не изменён.";

                var result = await connector.SendBridgeCommandAsync("add_marker_here", new { name = "INTRO" });
                return FormatFlStudioResult(result);
            }
        }
        catch (Exception ex)
        {
            return "Не удалось передать команду в FL Studio: " + ex.Message;
        }

        return null;
    }

    private static string FormatFlStudioResult(FlStudioCommandResult result)
    {
        if (!result.ResponseReceived)
            return "FL Studio не подтвердила получение команды. " + result.Message;
        if (!result.Succeeded)
            return "FL Studio вернула ошибку: " + result.Message;
        return "FL Studio подтвердила ответ скрипта ASTER: " + result.Message;
    }

    private async Task<string> SendWithOllamaRecoveryAsync(
        string endpoint,
        string model,
        IReadOnlyList<(string Role, string Content)> history,
        CancellationToken cancellationToken,
        bool? think = null,
        int? outputTokenBudget = null,
        bool allowAutomaticModelUnload = false)
    {
        var monitor = OllamaConnectionMonitor.Shared;
        var modelHub = new AiModelHub(new[]
        {
            new OllamaModelProvider(endpoint, allowAutomaticUnload: allowAutomaticModelUnload)
        });
        monitor.UpdateConfiguration(endpoint, model);

        for (var attempt = 1; attempt <= 3; attempt++)
        {
            await monitor.CheckNowAsync(cancellationToken);
            var snapshot = monitor.Current;
            if (snapshot.IsReady) break;

            StatusText.Text = $"Ollama пока недоступна. ASTER восстанавливает подключение ({attempt}/3)…";
            WorkspaceActivityLog.Write("OLLAMA_RECOVERY", $"Попытка проверки подключения {attempt}/3: {snapshot.Message}");
            if (attempt < 3)
                await Task.Delay(TimeSpan.FromSeconds(attempt * 3), cancellationToken);
        }

        if (!monitor.Current.IsReady)
            throw new InvalidOperationException(
                "Не удалось подключиться к локальной Ollama. " + monitor.Current.Message +
                " Текст сообщения сохранён в истории — можно отправить его повторно после восстановления.");

        try
        {
            var response = await modelHub.SendChatAsync(
                "ollama",
                new AiModelChatRequest(
                    model,
                    history.Select(item => new AiModelChatMessage(item.Role, item.Content)).ToArray(),
                    outputTokenBudget,
                    think),
                cancellationToken);
            return response.Content;
        }
        catch (InvalidOperationException ex) when (AsterAnswerCompletionGuard.IsRetryableEmptyResponse(ex))
        {
            WorkspaceActivityLog.Write(
                "ANSWER_COMPLETION",
                "Модель не вернула пользовательский текст. Выполняется одна ограниченная повторная попытка без внутреннего режима рассуждения.");
            var retryHistory = AsterAnswerCompletionGuard.BuildRetryHistory(history);
            var retryResponse = await modelHub.SendChatAsync(
                "ollama",
                new AiModelChatRequest(
                    model,
                    retryHistory.Select(item => new AiModelChatMessage(item.Role, item.Content)).ToArray(),
                    Math.Max(outputTokenBudget ?? 512, 768),
                    EnableReasoning: false),
                cancellationToken);
            var completedAnswer = retryResponse.Content;
            if (string.IsNullOrWhiteSpace(completedAnswer))
                throw new InvalidOperationException("Модель повторно не вернула итоговый ответ. Сообщение сохранено в истории; попробуй ещё раз.");
            return completedAnswer;
        }
        catch (HttpRequestException ex)
        {
            WorkspaceActivityLog.Write("OLLAMA_RECOVERY", "Соединение прервалось во время запроса. Выполняется восстановление перед единственным повтором: " + ex.Message);
            for (var attempt = 1; attempt <= 3; attempt++)
            {
                await monitor.CheckNowAsync(cancellationToken);
                if (monitor.Current.IsReady) break;
                StatusText.Text = $"Соединение потеряно. Восстанавливаем его ({attempt}/3)…";
                if (attempt < 3)
                    await Task.Delay(TimeSpan.FromSeconds(attempt * 3), cancellationToken);
            }
            if (!monitor.Current.IsReady)
                throw new InvalidOperationException("Соединение с Ollama не восстановлено. Сообщение сохранено в истории; попробуй отправить его ещё раз.");
            StatusText.Text = "Соединение восстановлено. Повторяем запрос один раз…";
            var retryResponse = await modelHub.SendChatAsync(
                "ollama",
                new AiModelChatRequest(
                    model,
                    history.Select(item => new AiModelChatMessage(item.Role, item.Content)).ToArray(),
                    outputTokenBudget,
                    think),
                cancellationToken);
            return retryResponse.Content;
        }
    }

    private static List<McpServerEntry> ReadConfiguredMcpServers(string? requiredNameToken = null)
    {
        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ASTER", "Catalogs", "mcp-servers.json");
        if (!File.Exists(path)) return new();
        try
        {
            var servers = JsonSerializer.Deserialize<List<McpServerEntry>>(File.ReadAllText(path)) ?? new();
            var filtered = McpServerSelection.FilterByName(servers, requiredNameToken);
            if (!string.IsNullOrWhiteSpace(requiredNameToken))
                WorkspaceActivityLog.Write("MCP",
                    $"Workspace filter '{requiredNameToken}' selected {filtered.Count} of {servers.Count} configured servers.");
            return filtered.ToList();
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

    private void CopyMessage_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string content } || string.IsNullOrEmpty(content))
            return;

        try
        {
            Clipboard.SetText(content);
            StatusText.Text = "Сообщение скопировано в буфер обмена.";
            WorkspaceActivityLog.Write("CHAT", $"Скопировано сообщение из раздела «{_sectionTitle}».");
        }
        catch (Exception ex)
        {
            StatusText.Text = "Не удалось скопировать сообщение: " + ex.Message;
        }
    }

    private void ScrollToEnd()
    {
        if (_messages.Count > 0) MessagesList.ScrollIntoView(_messages[^1]);
    }
}