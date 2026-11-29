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
        CloudModelBox.Text = settings.CloudModel;
        CloudProxyBox.Text = settings.CloudProxy;
        RoutingModeBox.SelectedIndex = settings.RoutingMode switch { "Local" => 1, "Cloud" => 2, _ => 0 };
        CloudKeyStatusText.Text = string.IsNullOrWhiteSpace(WindowsCredentialStore.ReadApiKey())
            ? "Облачный API-ключ пока не сохранён."
            : "Облачный API-ключ уже сохранён в защищённом хранилище Windows.";
        LocalAiStatusText.Text = "Локальный ИИ ещё не проверен.";
        ConnectStatusText.Text = "Нажми «Проверить» или запусти встроенный коннектор.";
        AddConsoleLine("Открыты настройки Ollama и ASTER Connect.");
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
            settings.Save();

            StatusText.Text = "Настройки локального ИИ сохранены.";
            AddConsoleLine($"Сохранены настройки Ollama: {endpoint}, модель {model}.");
            WorkspaceActivityLog.Write("SETTINGS", "Сохранены настройки локальной модели Ollama.");
        }
        catch (Exception ex)
        {
            StatusText.Text = "Не удалось сохранить настройки ИИ: " + ex.Message;
            AddConsoleLine("Ошибка сохранения: " + ex.Message);
        }
    }

    private void SaveHybridSettings_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var model = CloudModelBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(model))
            {
                StatusText.Text = "Укажи название облачной модели, например gpt-4.1-mini.";
                return;
            }

            var proxy = CloudProxyBox.Text.Trim();
            if (!string.IsNullOrWhiteSpace(proxy) &&
                (!Uri.TryCreate(proxy, UriKind.Absolute, out var proxyUri) ||
                 (proxyUri.Scheme != Uri.UriSchemeHttp && proxyUri.Scheme != Uri.UriSchemeHttps)))
            {
                StatusText.Text = "Адрес прокси должен начинаться с http:// или https://. Если прокси не нужен, оставь поле пустым.";
                return;
            }

            var settings = AiProviderSettings.Load();
            settings.CloudModel = model;
            settings.CloudProxy = proxy;
            settings.RoutingMode = (RoutingModeBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Auto";
            settings.Save();

            if (!string.IsNullOrWhiteSpace(CloudApiKeyBox.Password))
            {
                WindowsCredentialStore.SaveApiKey(CloudApiKeyBox.Password);
                CloudApiKeyBox.Clear();
            }

            var hasKey = !string.IsNullOrWhiteSpace(WindowsCredentialStore.ReadApiKey());
            CloudKeyStatusText.Text = hasKey
                ? "Облачный API-ключ сохранён в защищённом хранилище Windows."
                : "Ключ не сохранён. В автоматическом режиме ASTER продолжит использовать локальную модель.";
            StatusText.Text = hasKey
                ? "Гибридные настройки сохранены. Автоматический выбор модели включён."
                : "Настройки сохранены. Для облачных ответов добавь API-ключ.";
            AddConsoleLine($"Сохранены гибридные настройки: режим {settings.RoutingMode}, модель {settings.CloudModel}.");
            WorkspaceActivityLog.Write("SETTINGS", "Сохранены настройки гибридного интеллекта ASTER.");
        }
        catch (Exception ex)
        {
            StatusText.Text = "Не удалось сохранить гибридные настройки: " + ex.Message;
            AddConsoleLine("Ошибка сохранения гибридных настроек: " + ex.Message);
        }
    }

    private async void CheckOllama_Click(object sender, RoutedEventArgs e)
    {
        CheckOllamaButton.IsEnabled = false;
        LocalAiStatusText.Text = "Проверяем Ollama и список моделей…";
        try
        {
            var endpoint = OllamaEndpointBox.Text.Trim().TrimEnd('/');
            var models = await OllamaChatClient.GetInstalledModelsAsync(endpoint);
            var model = OllamaModelBox.Text.Trim();
            if (models.Contains(model, StringComparer.OrdinalIgnoreCase))
            {
                LocalAiStatusText.Text = "Ollama доступен. Модель " + model + " установлена.";
                AddConsoleLine("Проверка Ollama успешна; выбранная модель найдена.");
            }
            else
            {
                LocalAiStatusText.Text = models.Count == 0
                    ? "Ollama отвечает, но установленных моделей не найдено."
                    : "Ollama доступен, но модель " + model + " не найдена. Установленные: " + string.Join(", ", models);
                AddConsoleLine("Ollama доступен; выбранная модель отсутствует.");
            }
        }
        catch (Exception ex)
        {
            LocalAiStatusText.Text = "Ollama недоступен: " + ex.Message;
            AddConsoleLine("Проверка Ollama завершилась ошибкой: " + ex.Message);
        }
        finally
        {
            CheckOllamaButton.IsEnabled = true;
        }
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