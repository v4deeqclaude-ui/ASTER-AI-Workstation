using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using ASTER.Workstation.Data.Database;

namespace ASTER.Workstation.App;

public partial class MemoryWindow : Window
{
    private readonly SqliteDatabase _database;
    private readonly ObservableCollection<AsterMemoryEntry> _items = new();

    public MemoryWindow(SqliteDatabase database)
    {
        InitializeComponent();
        _database = database;
        MemoriesList.ItemsSource = _items;
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync(string query = "")
    {
        var results = string.IsNullOrWhiteSpace(query)
            ? await AsterMemoryService.GetAllAsync(_database)
            : await AsterMemoryService.SearchAsync(_database, query, 100);
        _items.Clear();
        foreach (var item in results) _items.Add(item);
        StatusText.Text = $"Воспоминаний: {_items.Count}. Хранятся локально.";
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync(SearchBox.Text);

    private async void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded) await LoadAsync(SearchBox.Text);
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (MemoriesList.SelectedItem is not AsterMemoryEntry selected) return;
        if (MessageBox.Show(this, "Удалить выбранное воспоминание?", "ASTER Memory", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        await AsterMemoryService.DeleteAsync(_database, selected.Id);
        await LoadAsync(SearchBox.Text);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
