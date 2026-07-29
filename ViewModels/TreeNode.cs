using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using DbStudio.Models;
using DbStudio.Services;

namespace DbStudio.ViewModels;

public enum NodeKind
{
    Connection,
    Database,
    TablesFolder,
    Table,
    ViewsFolder,
    View,
}

/// <summary>左侧连接树节点，支持懒加载子节点</summary>
public partial class TreeNode : ObservableObject
{
    private readonly SchemaService? _schema;
    private bool _childrenLoaded;

    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _icon = "";
    [ObservableProperty] private bool _isExpanded;
    [ObservableProperty] private bool _isLoading;

    public NodeKind Kind { get; set; }
    public ConnectionProfile? Profile { get; set; }
    public string? Database { get; set; }
    public TableInfo? Table { get; set; }
    public TreeNode? Parent { get; set; }
    public ObservableCollection<TreeNode> Children { get; } = new();

    public bool HasChildren => Kind is NodeKind.Connection or NodeKind.Database
        or NodeKind.TablesFolder or NodeKind.ViewsFolder;

    public TreeNode(SchemaService? schema = null) => _schema = schema;

    partial void OnIsExpandedChanged(bool value)
    {
        if (value && !_childrenLoaded)
            _ = LoadChildrenAsync();
    }

    public async Task LoadChildrenAsync()
    {
        if (_childrenLoaded || _schema == null || Profile == null) return;
        // TablesFolder / ViewsFolder 的子节点在创建时已预填充，无需懒加载
        if (Kind is NodeKind.TablesFolder or NodeKind.ViewsFolder)
        {
            _childrenLoaded = true;
            return;
        }
        IsLoading = true;
        try
        {
            Children.Clear();
            switch (Kind)
            {
                case NodeKind.Connection:
                    await LoadDatabasesForConnection();
                    break;
                case NodeKind.Database:
                    await LoadTablesForDatabase();
                    break;
            }
            _childrenLoaded = true;
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task LoadDatabasesForConnection()
    {
        if (Profile is null || _schema is null) return;
        var dbs = await Task.Run(() => _schema.GetDatabases(Profile));
        if (dbs.Count == 0)
        {
            // 文件型数据库（SQLite）或无库概念：直接展示表
            var tables = await Task.Run(() => _schema.GetTables(Profile, null));
            AddTableNodes(tables, null);
        }
        else
        {
            foreach (var db in dbs)
            {
                Children.Add(new TreeNode(_schema)
                {
                    Title = db,
                    Icon = "🗄️",
                    Kind = NodeKind.Database,
                    Profile = Profile,
                    Database = db,
                    Parent = this,
                });
            }
        }
    }

    private async Task LoadTablesForDatabase()
    {
        if (Profile is null || _schema is null) return;
        var tables = await Task.Run(() => _schema.GetTables(Profile, Database));
        AddTableNodes(tables, Database);
    }

    private void AddTableNodes(System.Collections.Generic.List<TableInfo> tables, string? db)
    {
        var tableList = tables
            .Where(t => t.Type is "TABLE" or "BASE TABLE")
            .ToList();
        var viewList = tables.Where(t => t.Type == "VIEW").ToList();

        if (tableList.Count > 0)
        {
            var folder = new TreeNode(_schema)
            {
                Title = $"表 ({tableList.Count})",
                Icon = "📁",
                Kind = NodeKind.TablesFolder,
                Profile = Profile,
                Database = db,
                Parent = this,
            };
            foreach (var t in tableList)
                folder.Children.Add(new TreeNode(_schema)
                {
                    Title = t.Name,
                    Icon = "📋",
                    Kind = NodeKind.Table,
                    Profile = Profile,
                    Database = db,
                    Table = t,
                    Parent = folder,
                });
            Children.Add(folder);
        }

        if (viewList.Count > 0)
        {
            var folder = new TreeNode(_schema)
            {
                Title = $"视图 ({viewList.Count})",
                Icon = "📁",
                Kind = NodeKind.ViewsFolder,
                Profile = Profile,
                Database = db,
                Parent = this,
            };
            foreach (var v in viewList)
                folder.Children.Add(new TreeNode(_schema)
                {
                    Title = v.Name,
                    Icon = "👁️",
                    Kind = NodeKind.View,
                    Profile = Profile,
                    Database = db,
                    Table = v,
                    Parent = folder,
                });
            Children.Add(folder);
        }

        if (tableList.Count == 0 && viewList.Count == 0)
        {
            Children.Add(new TreeNode(null)
            {
                Title = "(空)",
                Icon = "—",
                Kind = NodeKind.Table,
                Parent = this,
            });
        }
    }

    /// <summary>刷新节点（清除缓存并重新加载）</summary>
    public void Refresh()
    {
        _childrenLoaded = false;
        Children.Clear();
        if (IsExpanded)
            _ = LoadChildrenAsync();
    }
}
