using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using DbStudio.ViewModels;
using System.Linq;
using System.Threading.Tasks;

namespace DbStudio.Views;

public partial class ConnectionDialog : Window
{
    public ConnectionDialog()
    {
        InitializeComponent();
        DataContextChanged += (s, e) =>
        {
            if (DataContext is ConnectionDialogViewModel vm)
                vm.CloseRequested += Close;
        };
    }

    private async void OnBrowseSqliteFile(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "选择数据库文件",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("SQLite 数据库")
                {
                    Patterns = new[] { "*.db", "*.sqlite", "*.sqlite3", "*.db3" },
                },
                new FilePickerFileType("LiteDB 数据库")
                {
                    Patterns = new[] { "*.db", "*.lite", "*.litedb" },
                },
                new FilePickerFileType("所有文件")
                {
                    Patterns = new[] { "*.*" },
                },
            },
        });

        if (files.Count > 0 && DataContext is ConnectionDialogViewModel vm)
        {
            vm.Database = files[0].Path.LocalPath;
        }
    }
}
