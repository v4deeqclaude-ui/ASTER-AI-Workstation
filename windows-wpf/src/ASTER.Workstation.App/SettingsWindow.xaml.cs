using System.Windows;
using System.Diagnostics;
using System.Windows.Controls;
using ASTER.Workstation.Core.Services;

namespace ASTER.Workstation.App;

public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
        WorkspaceActivityLog.Write("SETTINGS", "Открыты настройки ASTER.");
        var settings = AiProviderSettings.Load();
        OllamaEndpointBox.Text = settings.OllamaEndpoint;
        OllamaModelBox.Text = settings.OllamaModel;
        OllamaCodingModelBox.Text = settings.OllamaCodingModel;
        AutomaticModelRoutingCheckBox.IsChecked = settings.EnableAutomaticModelRouting;
        AutomaticModelUnloadCheckBox.IsChecked = settings.EnableAutomaticModelUnload;
        OllamaFastModelBox.Text = settings.OllamaFastModel;
        OllamaDeepModelBox.Text = settings.OllamaDeepModel;
        LocalAiStatusText.Text = OllamaConnectionMonitor.Shared.Current.Message;
        OllamaConnectionMonitor.Shared.StatusChanged += OllamaMonitor_StatusChanged;
        Closed += (_, _) => OllamaConnectionMonitor.Shared.StatusChanged -= OllamaMonitor_StatusChanged;
        ConnectStatusText.Text = "Нажми «Проверить» или запусти встроенный коннектор.";
        AddConsoleLine("Открыты настройки локальной модели Qwen и ASTER Connect.");
        Loaded += SettingsWindow_Loaded;
    }

    private async void SettingsWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var login = await GitHubOAuthClient.GetUserLoginAsync();
            GitHubAuthStatusText.Text = "GitHub подключён: " + login;
            AddConsoleLine("Найдена сохранённая авторизация GitHub: " + login);
        }
        catch { GitHubAuthStatusText.Text = GitHubOAuthClient.HasClientSecret() ? "GitHub не подключён. Можно выполнить вход." : "Добавь Client Secret GitHub App, затем нажми «Войти через GitHub»."; }
    }

    private void OllamaMonitor_StatusChanged(OllamaConnectionSnapshot snapshot)
    {
        Dispatcher.BeginInvoke(() =>
        {
            LocalAiStatusText.Text = snapshot.Message +
                (snapshot.LastError is null ? "" : Environment.NewLine + "Диагностика: " + snapshot.LastError) +
                (snapshot.LastSuccessfulCheck is null ? "" : Environment.NewLine + "Последняя успешная проверка: " + snapshot.LastSuccessfulCheck.Value.ToString("HH:mm:ss"));
            AddConsoleLine(snapshot.Message);
        });
    }

    private CancellationTokenSource? _githubAuthCancellation;

    private void SaveGitHubSecret_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            GitHubOAuthClient.SaveClientSecret(GitHubClientSecretBox.Password);
            GitHubClientSecretBox.Clear();
            GitHubAuthStatusText.Text = "Client Secret сохранён в защищённом хранилище Windows.";
            AddConsoleLine("Client Secret GitHub App сохранён с шифрованием DPAPI.");
        }
        catch (Exception ex)
        {
            GitHubAuthStatusText.Text = "Не удалось сохранить Client Secret: " + ex.Message;
            AddConsoleLine("Ошибка сохранения Client Secret: " + ex.Message);
        }
    }

    private async void ConnectGitHub_Click(object sender, RoutedEventArgs e)
    {
        ConnectGitHubButton.IsEnabled = false;
        _githubAuthCancellation?.Cancel();
        _githubAuthCancellation?.Dispose();
        _githubAuthCancellation = new CancellationTokenSource();
        var cancellationToken = _githubAuthCancellation.Token;
        try
        {
            if (!GitHubOAuthClient.HasClientSecret() && !string.IsNullOrWhiteSpace(GitHubClientSecretBox.Password))
            {
                GitHubOAuthClient.SaveClientSecret(GitHubClientSecretBox.Password);
                GitHubClientSecretBox.Clear();
            }
            GitHubAuthStatusText.Text = "Подготавливаем безопасный вход…";
            var login = await GitHubOAuthClient.ConnectAsync(message => Dispatcher.Invoke(() => GitHubAuthStatusText.Text = message), cancellationToken);
            GitHubAuthStatusText.Text = "GitHub успешно подключён: " + login;
            AddConsoleLine("GitHub авторизован через браузер OAuth + PKCE: " + login);
            WorkspaceActivityLog.Write("GITHUB", "Успешная браузерная OAuth-авторизация GitHub.");
        }
        catch (OperationCanceledException) { GitHubAuthStatusText.Text = "Подключение GitHub отменено."; }
        catch (Exception ex)
        {
            GitHubAuthStatusText.Text = "Не удалось подключить GitHub: " + ex.Message;
            AddConsoleLine("Ошибка авторизации GitHub: " + ex.Message);
        }
        finally { ConnectGitHubButton.IsEnabled = true; }
    }

    private void DisconnectGitHub_Click(object sender, RoutedEventArgs e)
    {
        _githubAuthCancellation?.Cancel();
        GitHubOAuthClient.Disconnect();
        GitHubAuthStatusText.Text = "GitHub отключён на этом компьютере.";
        AddConsoleLine("Локальная авторизация GitHub удалена.");
        WorkspaceActivityLog.Write("GITHUB", "Пользователь отключил GitHub.");
    }

    private void AddConsoleLine(string line)
    {
        DiagnosticConsole.AppendText($"[{DateTime.Now:HH:mm:ss}] {line}{Environment.NewLine}");
        DiagnosticConsole.ScrollToEnd();
    }

    private void ClearConsole_Click(object sender, RoutedEventArgs e)
    {
        DiagnosticConsole.Clear();
        AddConsoleLine("Журнал очищен.");
    }

    private void SaveAiSettings_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var endpoint = OllamaEndpointBox.Text.Trim().TrimEnd('/');
            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                StatusText.Text = "Укажи корректный адрес Ollama, например http://localhost:11434.";
                return;
            }

            var model = OllamaModelBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(model))
            {
                StatusText.Text = "Укажи название локальной модели, например qwen3:1.7b.";
                return;
            }

            var settings = AiProviderSettings.Load();
            settings.OllamaEndpoint = endpoint;
            settings.OllamaModel = model;
            settings.OllamaCodingModel = OllamaCodingModelBox.Text.Trim();
            settings.EnableAutomaticModelRouting = AutomaticModelRoutingCheckBox.IsChecked == true;
            settings.EnableAutomaticModelUnload = AutomaticModelUnloadCheckBox.IsChecked == true;
            settings.OllamaFastModel = OllamaFastModelBox.Text.Trim();
            settings.OllamaDeepModel = OllamaDeepModelBox.Text.Trim();
            settings.Save();
            OllamaConnectionMonitor.Shared.UpdateConfiguration(endpoint, model);
            _ = OllamaConnectionMonitor.Shared.CheckNowAsync();

            StatusText.Text = "Настройки локального ИИ сохранены. ASTER автоматически проверяет подключение.";
            AddConsoleLine($"Сохранены настройки Ollama: {endpoint}, модель {model}.");
            WorkspaceActivityLog.Write("SETTINGS", "Сохранены настройки локальной модели Ollama.");
        }
        catch (Exception ex)
        {
            StatusText.Text = "Не удалось сохранить настройки ИИ: " + ex.Message;
            AddConsoleLine("Ошибка сохранения: " + ex.Message);
        }
    }

    private async void CheckOllama_Click(object sender, RoutedEventArgs e)
    {
        CheckOllamaButton.IsEnabled = false;
        LocalAiStatusText.Text = "Выполняется внеочередная проверка Ollama…";
        try
        {
            OllamaConnectionMonitor.Shared.UpdateConfiguration(
                OllamaEndpointBox.Text.Trim().TrimEnd('/'), OllamaModelBox.Text.Trim());
            await OllamaConnectionMonitor.Shared.CheckNowAsync();
            LocalAiStatusText.Text = OllamaConnectionMonitor.Shared.Current.Message;
            AddConsoleLine(LocalAiStatusText.Text);

            var modelSnapshot = await AsterModelLifecycleService.Shared.GetSnapshotAsync(
                OllamaEndpointBox.Text.Trim().TrimEnd('/'));
            if (!modelSnapshot.IsReachable)
            {
                AddConsoleLine("Мониторинг моделей Ollama недоступен: " + modelSnapshot.Warning);
            }
            else
            {
                var installedCount = modelSnapshot.Models.Count(model => model.IsInstalled);
                var loadedCount = modelSnapshot.Models.Count(model => model.IsLoaded == true);
                AddConsoleLine($"Модели Ollama: установлено {installedCount}; загружено в память {loadedCount}.");
                foreach (var model in modelSnapshot.Models)
                    AddConsoleLine($"  {model.Name}: {model.Description}" +
                        (model.LoadedSizeBytes > 0 ? $" Размер в памяти: {model.LoadedSizeBytes / 1024d / 1024d / 1024d:F2} ГиБ." : ""));
                if (!modelSnapshot.RunningStateKnown)
                    AddConsoleLine("Внимание: состояние загрузки неизвестно. ASTER не будет считать такие модели выгруженными.");
            }
        }
        catch (Exception ex)
        {
            LocalAiStatusText.Text = "Проверка не выполнена: " + ex.Message;
            AddConsoleLine(LocalAiStatusText.Text);
        }
        finally { CheckOllamaButton.IsEnabled = true; }
    }

    private async void StartConnect_Click(object sender, RoutedEventArgs e)
    {
        StartConnectButton.IsEnabled = false;
        ConnectStatusText.Text = "Запускаем встроенный ASTER Connect…";
        try
        {
            ConnectStatusText.Text = await AsterConnectServiceManager.StartAsync();
            AddConsoleLine(ConnectStatusText.Text);
            WorkspaceActivityLog.Write("CONNECT", "Локальный ASTER Connect запущен.");
        }
        catch (Exception ex)
        {
            ConnectStatusText.Text = "Не удалось запустить ASTER Connect: " + ex.Message;
            AddConsoleLine(ConnectStatusText.Text);
            WorkspaceActivityLog.Write("ERROR", "Ошибка запуска ASTER Connect: " + ex.Message);
        }
        finally
        {
            StartConnectButton.IsEnabled = true;
        }
    }

    private async void CheckConnect_Click(object sender, RoutedEventArgs e)
    {
        CheckConnectButton.IsEnabled = false;
        ConnectStatusText.Text = "Проверяем локальный коннектор…";
        try
        {
            ConnectStatusText.Text = await AsterConnectServiceManager.CheckAsync();
            AddConsoleLine(ConnectStatusText.Text);
        }
        catch (Exception ex)
        {
            ConnectStatusText.Text = "Проверка ASTER Connect не выполнена: " + ex.Message;
            AddConsoleLine(ConnectStatusText.Text);
        }
        finally
        {
            CheckConnectButton.IsEnabled = true;
        }
    }

    private void StopConnect_Click(object sender, RoutedEventArgs e)
    {
        AsterConnectServiceManager.Stop();
        ConnectStatusText.Text = "Локальный ASTER Connect остановлен.";
        AddConsoleLine(ConnectStatusText.Text);
        WorkspaceActivityLog.Write("CONNECT", "Локальный ASTER Connect остановлен из настроек.");
    }

    private void OpenTerminal_Click(object sender, RoutedEventArgs e)
    {
        WorkspaceActivityLog.Write("SETTINGS", "Командная строка открыта из раздела настроек.");
        var terminal = new TerminalWindow { Owner = this };
        terminal.Show();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}