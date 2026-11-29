using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ASTER.Workstation.App;

internal sealed class GitHubWorkspaceControl : UserControl
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly ListBox _repositories = new();
    private readonly ListBox _branches = new();
    private readonly ListBox _files = new();
    private readonly TextBox _editor = new();
    private readonly TextBlock _status = new();
    private readonly TextBlock _repoInfo = new();
    private readonly Button _refresh = new() { Content = "Обновить репозитории" };
    private readonly Button _createBranch = new() { Content = "Создать ветку" };
    private readonly Button _save = new() { Content = "Сохранить файл в GitHub" };
    private readonly Button _newFile = new() { Content = "Новый файл" };
    private RepoItem? _repo;
    private BranchItem? _branch;
    private FileItem? _file;
    private string _currentPath = "";
    private bool _loading;

    public GitHubWorkspaceControl()
    {
        BuildUi();
        Loaded += async (_, _) => await LoadRepositoriesAsync();
    }

    private void BuildUi()
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var heading = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
        heading.Children.Add(new TextBlock { Text = "GITHUB WORKSPACE", FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = Brush("#16C8F5") });
        heading.Children.Add(new TextBlock { Text = "Управление репозиториями", FontSize = 25, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 5, 0, 2) });
        heading.Children.Add(new TextBlock { Text = "Просматривай репозитории и ветки, открывай файлы, создавай ветки и сохраняй изменения прямо из ASTER.", Foreground = Brush("#9BB2C3"), TextWrapping = TextWrapping.Wrap });
        root.Children.Add(heading);

        var toolbar = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        _refresh.Margin = new Thickness(0, 0, 8, 0);
        _createBranch.Margin = new Thickness(0, 0, 8, 0);
        _newFile.Margin = new Thickness(0, 0, 8, 0);
        _save.Background = Brush("#16C8F5");
        _save.Foreground = Brush("#08131B");
        _save.FontWeight = FontWeights.SemiBold;
        foreach (var button in new[] { _refresh, _createBranch, _newFile, _save })
        {
            button.Padding = new Thickness(12, 7, 12, 7);
            button.BorderBrush = Brush("#31516A");
            button.Click += ToolbarButton_Click;
            toolbar.Children.Add(button);
        }
        Grid.SetRow(toolbar, 1);
        root.Children.Add(toolbar);

        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.05, GridUnitType.Star), MinWidth = 180 });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.9, GridUnitType.Star), MinWidth = 170 });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star), MinWidth = 190 });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.2, GridUnitType.Star), MinWidth = 260 });
        AddPanel(columns, "РЕПОЗИТОРИИ", _repositories, 0);
        AddPanel(columns, "ВЕТКИ", _branches, 1);
        AddPanel(columns, "ФАЙЛЫ ВЕТКИ", _files, 2);

        var editorPanel = new Border
        {
            Background = Brush("#101F2D"),
            BorderBrush = Brush("#24465D"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10),
            Margin = new Thickness(5, 0, 0, 0)
        };
        var editorGrid = new Grid();
        editorGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        editorGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _repoInfo.Text = "Выбери репозиторий, ветку и файл.";
        _repoInfo.Foreground = Brush("#9BB2C3");
        _repoInfo.TextWrapping = TextWrapping.Wrap;
        _repoInfo.Margin = new Thickness(0, 0, 0, 8);
        editorGrid.Children.Add(_repoInfo);
        _editor.AcceptsReturn = true;
        _editor.AcceptsTab = true;
        _editor.TextWrapping = TextWrapping.NoWrap;
        _editor.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _editor.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        _editor.FontFamily = new FontFamily("Consolas");
        _editor.FontSize = 12;
        _editor.Padding = new Thickness(10);
        _editor.Background = Brush("#080F18");
        _editor.Foreground = Brush("#D8F3FF");
        _editor.BorderBrush = Brush("#29465B");
        Grid.SetRow(_editor, 1);
        editorGrid.Children.Add(_editor);
        editorPanel.Child = editorGrid;
        Grid.SetColumn(editorPanel, 3);
        columns.Children.Add(editorPanel);
        Grid.SetRow(columns, 2);
        root.Children.Add(columns);

        _status.Text = "Подключаемся к GitHub…";
        _status.Foreground = Brush("#9BB2C3");
        _status.Margin = new Thickness(2, 12, 0, 0);
        Grid.SetRow(_status, 3);
        root.Children.Add(_status);
        Content = root;

        _repositories.SelectionChanged += async (_, _) => await RepositorySelectedAsync();
        _branches.SelectionChanged += async (_, _) => await BranchSelectedAsync();
        _files.MouseDoubleClick += async (_, _) => await FileDoubleClickedAsync();
        _files.SelectionChanged += async (_, _) => await FileSelectedAsync();
    }

    private void AddPanel(Grid grid, string title, ListBox list, int column)
    {
        var panel = new Border
        {
            Background = Brush("#101F2D"),
            BorderBrush = Brush("#24465D"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10),
            Margin = new Thickness(column == 0 ? 0 : 5, 0, 0, 0)
        };
        var stack = new DockPanel();
        var label = new TextBlock { Text = title, FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = Brush("#16C8F5"), Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(label, Dock.Top);
        stack.Children.Add(label);
        list.Background = Brush("#0A1520");
        list.Foreground = Brush("#EAF7FC");
        list.BorderBrush = Brush("#223B4D");
        list.Padding = new Thickness(3);
        stack.Children.Add(list);
        panel.Child = stack;
        Grid.SetColumn(panel, column);
        grid.Children.Add(panel);
    }

    private async void ToolbarButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender == _refresh) await LoadRepositoriesAsync();
        else if (sender == _createBranch) await CreateBranchAsync();
        else if (sender == _newFile) await CreateFileAsync();
        else if (sender == _save) await SaveFileAsync();
    }

    private async Task LoadRepositoriesAsync()
    {
        if (_loading) return;
        _loading = true;
        SetBusy(true);
        try
        {
            _status.Text = "Загружаем доступные репозитории…";
            var json = await SendAsync(HttpMethod.Get, "https://api.github.com/user/repos?per_page=100&sort=updated");
            using var doc = JsonDocument.Parse(json);
            var items = doc.RootElement.EnumerateArray().Select(x => new RepoItem(
                x.GetProperty("full_name").GetString() ?? "",
                x.GetProperty("name").GetString() ?? "",
                x.TryGetProperty("default_branch", out var d) ? d.GetString() ?? "main" : "main",
                x.TryGetProperty("private", out var p) && p.GetBoolean())).ToList();
            _repositories.ItemsSource = items;
            _branches.ItemsSource = null;
            _files.ItemsSource = null;
            _editor.Clear();
            _repoInfo.Text = "Выбери репозиторий, ветку и файл.";
            _status.Text = items.Count == 0 ? "GitHub не вернул репозитории. Проверь доступ GitHub App к репозиториям." : $"Найдено репозиториев: {items.Count}. Выбери нужный.";
        }
        catch (Exception ex) { ShowError(ex); }
        finally { _loading = false; SetBusy(false); }
    }

    private async Task RepositorySelectedAsync()
    {
        if (_repositories.SelectedItem is not RepoItem repo) return;
        _repo = repo;
        _branch = null;
        _currentPath = "";
        _files.ItemsSource = null;
        _editor.Clear();
        _repoInfo.Text = repo.FullName + (repo.IsPrivate ? " · private" : " · public");
        SetBusy(true);
        try
        {
            _status.Text = "Загружаем ветки " + repo.Name + "…";
            var json = await SendAsync(HttpMethod.Get, ApiRepo + "/branches?per_page=100");
            using var doc = JsonDocument.Parse(json);
            var branches = doc.RootElement.EnumerateArray().Select(x => new BranchItem(
                x.GetProperty("name").GetString() ?? "",
                x.GetProperty("commit").GetProperty("sha").GetString() ?? "")).ToList();
            _branches.ItemsSource = branches;
            var preferred = branches.FirstOrDefault(x => x.Name == repo.DefaultBranch);
            if (preferred is not null) _branches.SelectedItem = preferred;
            _status.Text = $"Ветки репозитория {repo.Name}: {branches.Count}.";
        }
        catch (Exception ex) { ShowError(ex); }
        finally { SetBusy(false); }
    }

    private async Task BranchSelectedAsync()
    {
        if (_branches.SelectedItem is not BranchItem branch || _repo is null) return;
        _branch = branch;
        _currentPath = "";
        _editor.Clear();
        _repoInfo.Text = $"{_repo.FullName}  /  {branch.Name}";
        await LoadDirectoryAsync();
    }

    private async Task LoadDirectoryAsync()
    {
        if (_repo is null || _branch is null) return;
        SetBusy(true);
        try
        {
            _status.Text = "Читаем файлы ветки…";
            var path = string.IsNullOrEmpty(_currentPath) ? "" : "/" + string.Join("/", _currentPath.Split('/').Select(Uri.EscapeDataString));
            var url = ApiRepo + "/contents" + path + "?ref=" + Uri.EscapeDataString(_branch.Name);
            var json = await SendAsync(HttpMethod.Get, url);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                throw new InvalidOperationException("GitHub вернул неожиданный формат списка файлов.");
            var items = doc.RootElement.EnumerateArray().Select(x => new FileItem(
                x.GetProperty("name").GetString() ?? "",
                x.GetProperty("path").GetString() ?? "",
                x.GetProperty("type").GetString() ?? "",
                x.TryGetProperty("sha", out var s) ? s.GetString() ?? "" : "")).ToList();
            if (!string.IsNullOrEmpty(_currentPath))
                items.Insert(0, new FileItem("..  (на уровень выше)", _currentPath.Contains('/') ? _currentPath[.._currentPath.LastIndexOf('/')] : "", "parent", ""));
            _files.ItemsSource = items;
            _status.Text = $"Элементов в «{(_currentPath.Length == 0 ? "/" : _currentPath)}»: {items.Count}. Дважды щёлкни папку или файл.";
        }
        catch (Exception ex) { ShowError(ex); }
        finally { SetBusy(false); }
    }

    private async Task FileDoubleClickedAsync()
    {
        if (_files.SelectedItem is not FileItem item || _branch is null) return;
        if (item.Type is "dir" or "parent")
        {
            _currentPath = item.Path;
            await LoadDirectoryAsync();
        }
        else await LoadFileAsync(item);
    }

    private async Task FileSelectedAsync()
    {
        if (_files.SelectedItem is FileItem item && item.Type == "file")
            _status.Text = "Дважды щёлкни «" + item.Name + "», чтобы открыть его в редакторе.";
    }

    private async Task LoadFileAsync(FileItem item)
    {
        if (_repo is null || _branch is null) return;
        SetBusy(true);
        try
        {
            _status.Text = "Открываем " + item.Path + "…";
            var url = ApiRepo + "/contents/" + string.Join("/", item.Path.Split('/').Select(Uri.EscapeDataString)) + "?ref=" + Uri.EscapeDataString(_branch.Name);
            var json = await SendAsync(HttpMethod.Get, url);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var encoding = root.TryGetProperty("encoding", out var enc) ? enc.GetString() : "";
            var content = root.TryGetProperty("content", out var c) ? c.GetString() ?? "" : "";
            if (encoding != "base64") throw new InvalidOperationException("Этот файл нельзя открыть как текстовый (или он больше 1 МБ).");
            var bytes = Convert.FromBase64String(content.Replace("\n", "").Replace("\r", ""));
            _editor.Text = new UTF8Encoding(false, true).GetString(bytes);
            _file = new FileItem(item.Name, item.Path, "file", root.GetProperty("sha").GetString() ?? "");
            _repoInfo.Text = $"{_repo.FullName}  /  {_branch.Name}  /  {_file.Path}";
            _status.Text = "Файл открыт. Внеси изменения и нажми «Сохранить файл в GitHub».";
        }
        catch (Exception ex) { ShowError(ex); }
        finally { SetBusy(false); }
    }

    private async Task CreateBranchAsync()
    {
        if (_repo is null) { _status.Text = "Сначала выбери репозиторий."; return; }
        var name = AskText("Создать ветку", "Название новой ветки:", "feature/aster-work");
        if (string.IsNullOrWhiteSpace(name)) return;
        if (name.Contains(' ') || name.StartsWith('/') || name.EndsWith('/'))
        {
            _status.Text = "Название ветки содержит недопустимые символы.";
            return;
        }
        SetBusy(true);
        try
        {
            _status.Text = "Создаём ветку…";
            var sourceBranch = _branch?.Name ?? _repo.DefaultBranch;
            var refJson = await SendAsync(HttpMethod.Get, ApiRepo + "/git/ref/heads/" + Uri.EscapeDataString(sourceBranch));
            using var refDoc = JsonDocument.Parse(refJson);
            var sha = refDoc.RootElement.GetProperty("object").GetProperty("sha").GetString();
            var payload = JsonSerializer.Serialize(new { @ref = "refs/heads/" + name, sha });
            await SendAsync(HttpMethod.Post, ApiRepo + "/git/refs", payload);
            _status.Text = "Ветка «" + name + "» создана от «" + sourceBranch + "».";
            await RepositorySelectedAsync();
            var created = (_branches.ItemsSource as IEnumerable<BranchItem>)?.FirstOrDefault(x => x.Name == name);
            if (created is not null) _branches.SelectedItem = created;
        }
        catch (Exception ex) { ShowError(ex); }
        finally { SetBusy(false); }
    }

    private async Task CreateFileAsync()
    {
        if (_repo is null || _branch is null) { _status.Text = "Сначала выбери репозиторий и ветку."; return; }
        var name = AskText("Новый файл", "Путь и имя файла (например docs/NOTES.md):", "");
        if (string.IsNullOrWhiteSpace(name)) return;
        var path = string.Join("/", (_currentPath.Length == 0 ? name : _currentPath + "/" + name).Split('/').Select(x => x.Trim()).Where(x => x.Length > 0));
        var payload = JsonSerializer.Serialize(new { message = "Add " + path, content = Convert.ToBase64String(Encoding.UTF8.GetBytes(_editor.Text)), branch = _branch.Name });
        SetBusy(true);
        try
        {
            await SendAsync(HttpMethod.Put, ApiRepo + "/contents/" + string.Join("/", path.Split('/').Select(Uri.EscapeDataString)), payload);
            _status.Text = "Файл «" + path + "» создан в ветке «" + _branch.Name + "».";
            await LoadDirectoryAsync();
        }
        catch (Exception ex) { ShowError(ex); }
        finally { SetBusy(false); }
    }

    private async Task SaveFileAsync()
    {
        if (_repo is null || _branch is null || _file is null) { _status.Text = "Сначала открой существующий файл двойным щелчком."; return; }
        var payload = JsonSerializer.Serialize(new
        {
            message = "Update " + _file.Path,
            content = Convert.ToBase64String(Encoding.UTF8.GetBytes(_editor.Text)),
            sha = _file.Sha,
            branch = _branch.Name
        });
        SetBusy(true);
        try
        {
            _status.Text = "Сохраняем изменения в GitHub…";
            await SendAsync(HttpMethod.Put, ApiRepo + "/contents/" + string.Join("/", _file.Path.Split('/').Select(Uri.EscapeDataString)), payload);
            _status.Text = "Изменения сохранены в ветке «" + _branch.Name + "».";
            await LoadFileAsync(_file);
        }
        catch (Exception ex) { ShowError(ex); }
        finally { SetBusy(false); }
    }

    private string ApiRepo => "https://api.github.com/repos/" + _repo!.FullName;

    private static async Task<string> SendAsync(HttpMethod method, string url, string? json = null)
    {
        var token = await GitHubOAuthClient.GetAccessTokenAsync();
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.UserAgent.ParseAdd("ASTER-AI-Workstation");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        if (json is not null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await Http.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
        {
            string detail = body;
            try
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("message", out var m)) detail = m.GetString() ?? body;
            }
            catch { }
            if ((int)response.StatusCode == 401) throw new InvalidOperationException("GitHub отклонил токен. Открой Настройки → GitHub и подключи аккаунт заново.");
            if ((int)response.StatusCode == 403) throw new InvalidOperationException("GitHub запретил действие. Проверь разрешения GitHub App (Metadata: read, Contents: read and write). " + detail);
            throw new InvalidOperationException($"GitHub API ({(int)response.StatusCode}): {detail}");
        }
        return body;
    }

    private void SetBusy(bool busy)
    {
        _refresh.IsEnabled = !busy;
        _createBranch.IsEnabled = !busy;
        _newFile.IsEnabled = !busy;
        _save.IsEnabled = !busy;
        _repositories.IsEnabled = !busy;
        _branches.IsEnabled = !busy;
        _files.IsEnabled = !busy;
    }

    private void ShowError(Exception ex)
    {
        _status.Text = ex.Message;
        WorkspaceActivityLog.Write("GITHUB", "Ошибка GitHub Workspace: " + ex.Message);
    }

    private static Brush Brush(string color) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));

    private static string? AskText(string title, string prompt, string initial)
    {
        var dialog = new Window
        {
            Title = title, Width = 430, Height = 165, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize, Background = Brush("#101F2D"), Foreground = Brush("#EAF7FC")
        };
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = prompt, Margin = new Thickness(0, 0, 0, 8) });
        var input = new TextBox { Text = initial, Padding = new Thickness(7), Background = Brush("#08131B"), Foreground = Brush("#EAF7FC"), BorderBrush = Brush("#31516A") };
        panel.Children.Add(input);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var ok = new Button { Content = "Создать", IsDefault = true, Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Отмена", IsCancel = true, Padding = new Thickness(14, 5, 14, 5) };
        string? value = null;
        ok.Click += (_, _) => { value = input.Text.Trim(); dialog.DialogResult = true; };
        buttons.Children.Add(ok); buttons.Children.Add(cancel); panel.Children.Add(buttons);
        dialog.Content = panel;
        return dialog.ShowDialog() == true ? value : null;
    }

    private sealed record RepoItem(string FullName, string Name, string DefaultBranch, bool IsPrivate)
    { public override string ToString() => FullName + (IsPrivate ? "  🔒" : ""); }
    private sealed record BranchItem(string Name, string Sha)
    { public override string ToString() => Name; }
    private sealed record FileItem(string Name, string Path, string Type, string Sha)
    { public override string ToString() => Type == "dir" ? "📁  " + Name : Type == "parent" ? "↰  " + Name : "📄  " + Name; }
}