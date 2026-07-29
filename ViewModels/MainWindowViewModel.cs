using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DbStudio.Models;
using DbStudio.Services;

namespace DbStudio.ViewModels;

/// <summary>主窗口 ViewModel：管理连接树、查询标签页</summary>
public partial class MainWindowViewModel : ViewModelBase
{
    private readonly ProfileStore _profiles;
    private readonly SchemaService _schema;

    [ObservableProperty] private ObservableCollection<TreeNode> _nodes = new();
    [ObservableProperty] private TreeNode? _selectedNode;
    [ObservableProperty] private ObservableCollection<QueryTabViewModel> _tabs = new();
    [ObservableProperty] private QueryTabViewModel? _activeTab;
    [ObservableProperty] private string _statusText = "就绪";
    [ObservableProperty] private bool _hasTabs;

    /// <summary>由 View 设置的回调：请求打开连接对话框</summary>
    public Action? RequestAddConnection { get; set; }
    public Action<ConnectionProfile>? RequestEditConnection { get; set; }

    public MainWindowViewModel()
    {
        _profiles = AppHost.Profiles;
        _schema = AppHost.Schema;
        LoadConnections();
    }

    /// <summary>从本地 SQLite 加载所有连接配置到树</summary>
    public void LoadConnections()
    {
        Nodes.Clear();
        foreach (var p in _profiles.GetAll())
        {
            Nodes.Add(new TreeNode(_schema)
            {
                Title = p.Name,
                Icon = "🔌",
                Kind = NodeKind.Connection,
                Profile = p,
            });
        }
        StatusText = Nodes.Count > 0
            ? $"共 {Nodes.Count} 个连接 · 双击连接展开库表"
            : "暂无连接 · 点击「新建连接」开始";
    }

    [RelayCommand]
    private void AddConnection() => RequestAddConnection?.Invoke();

    [RelayCommand]
    private void EditConnection()
    {
        if (SelectedNode?.Profile != null)
            RequestEditConnection?.Invoke(SelectedNode.Profile);
    }

    [RelayCommand]
    private void DeleteConnection()
    {
        var p = SelectedNode?.Profile;
        if (p == null) return;
        _profiles.Delete(p.Id);
        AppHost.Sessions.Evict(p.Id);
        AppHost.LiteDb.Evict(p.Id);
        _schema.EvictConnection(p.Id);
        // 关闭与此连接相关的标签页
        var toClose = Tabs.Where(t => t.ConnId == p.Id).ToList();
        foreach (var t in toClose)
            Tabs.Remove(t);
        if (ActiveTab != null && toClose.Contains(ActiveTab))
            ActiveTab = Tabs.FirstOrDefault();
        LoadConnections();
        StatusText = $"已删除连接「{p.Name}」";
    }

    [RelayCommand]
    private void RefreshTree()
    {
        if (SelectedNode != null && SelectedNode.Profile != null)
        {
            if (SelectedNode.Kind == NodeKind.Connection)
            {
                _schema.EvictConnection(SelectedNode.Profile.Id);
                AppHost.Sessions.Evict(SelectedNode.Profile.Id);
                AppHost.LiteDb.Evict(SelectedNode.Profile.Id);
            }
            SelectedNode.Refresh();
            StatusText = "已刷新";
        }
        else
        {
            LoadConnections();
        }
    }

    [RelayCommand]
    private void OpenQuery()
    {
        // 沿树向上找到 Connection 节点
        var (profile, db) = ResolveContext(SelectedNode);
        if (profile == null)
        {
            StatusText = "请先选择一个连接";
            return;
        }
        var tab = new QueryTabViewModel(profile, db, $"查询 - {profile.Name}");
        Tabs.Add(tab);
        ActiveTab = tab;
        HasTabs = Tabs.Count > 0;
        StatusText = $"已打开查询标签页";
    }

    /// <summary>新建表：打开一个空白查询标签页，CREATE TABLE 模板；LiteDB 直接创建集合</summary>
    [RelayCommand]
    private void NewTable()
    {
        var (profile, db) = ResolveContext(SelectedNode);
        if (profile == null)
        {
            StatusText = "请先选择一个连接";
            return;
        }

        // LiteDB：直接创建集合，无需 SQL 模板
        if (profile.Type == DbServerType.LiteDb)
        {
            var tableName = $"collection_{DateTime.Now:HHmmss}";
            var result = AppHost.Query.CreateTable(profile, db, tableName, new List<CreateColumnInfo>());
            if (result.IsError)
            {
                StatusText = $"创建失败：{result.Message}";
                return;
            }
            // 刷新树
            _schema.EvictConnection(profile.Id);
            var node = SelectedNode;
            while (node?.Parent != null) node = node.Parent;
            node?.Refresh();
            StatusText = result.Message;
            return;
        }

        var (lq, rq) = profile.Type switch
        {
            DbServerType.MySql => ("`", "`"),
            DbServerType.SqlServer => ("[", "]"),
            _ => ("\"", "\""),
        };
        var template = $"CREATE TABLE {lq}new_table{rq} (\n  id INTEGER PRIMARY KEY AUTOINCREMENT,\n  name VARCHAR(255) NOT NULL,\n  created_at DATETIME DEFAULT CURRENT_TIMESTAMP\n);";
        if (profile.Type == DbServerType.MySql)
            template = $"CREATE TABLE {lq}new_table{rq} (\n  id INT PRIMARY KEY AUTO_INCREMENT,\n  name VARCHAR(255) NOT NULL,\n  created_at DATETIME DEFAULT CURRENT_TIMESTAMP\n);";
        else if (profile.Type == DbServerType.SqlServer)
            template = $"CREATE TABLE {lq}new_table{rq} (\n  id INT PRIMARY KEY IDENTITY(1,1),\n  name NVARCHAR(255) NOT NULL,\n  created_at DATETIME DEFAULT GETDATE()\n);";

        var tab = new QueryTabViewModel(profile, db, $"新建表 - {profile.Name}", template);
        Tabs.Add(tab);
        ActiveTab = tab;
        HasTabs = Tabs.Count > 0;
        StatusText = "已生成建表模板，编辑后点击运行";
    }

    /// <summary>删除表：确认后执行 DROP TABLE</summary>
    [RelayCommand]
    private void DeleteTable()
    {
        var node = SelectedNode;
        if (node?.Profile == null || node.Table == null)
        {
            StatusText = "请先选择一个表";
            return;
        }
        var tableName = node.Table.Name;
        var profile = node.Profile;
        var db = node.Database;
        try
        {
            var result = AppHost.Query.DropTable(profile, db, tableName);
            if (result.IsError)
            {
                StatusText = $"删除失败：{result.Message}";
            }
            else
            {
                // 刷新树
                _schema.EvictConnection(profile.Id);
                AppHost.Sessions.Evict(profile.Id);
                AppHost.LiteDb.Evict(profile.Id);
                // 刷新父节点
                var parent = node.Parent;
                if (parent != null)
                {
                    parent.Refresh();
                }
                StatusText = result.Message;
            }
        }
        catch (Exception ex)
        {
            StatusText = $"删除失败：{DbSessionFactory.Unwrap(ex)}";
        }
    }

    /// <summary>双击表节点：打开数据浏览标签页（分页模式）</summary>
    public void OpenTableData(TreeNode node)
    {
        if (node.Profile == null || node.Table == null) return;
        var tabTitle = node.Table.Name;
        var tab = new QueryTabViewModel(node.Profile, node.Database, tabTitle, autorun: true, tableName: node.Table.Name);
        Tabs.Add(tab);
        ActiveTab = tab;
        HasTabs = Tabs.Count > 0;
        StatusText = $"正在浏览 {node.Table.Name}";
    }

    /// <summary>双击视图节点：打开视图数据</summary>
    public void OpenViewData(TreeNode node)
    {
        if (node.Profile == null || node.Table == null) return;
        var sql = QueryTabViewModel.BuildSelectSql(node.Profile, node.Table.Name);
        var tab = new QueryTabViewModel(node.Profile, node.Database, node.Table.Name, sql, autorun: true);
        Tabs.Add(tab);
        ActiveTab = tab;
        HasTabs = Tabs.Count > 0;
    }

    [RelayCommand]
    private void CloseTab(QueryTabViewModel? tab)
    {
        if (tab == null) return;
        Tabs.Remove(tab);
        if (ActiveTab == tab)
            ActiveTab = Tabs.FirstOrDefault();
        HasTabs = Tabs.Count > 0;
    }

    /// <summary>从当前选中节点向上查找所属 ConnectionProfile 和 Database</summary>
    private static (ConnectionProfile? profile, string? db) ResolveContext(TreeNode? node)
    {
        while (node != null)
        {
            if (node.Profile != null)
                return (node.Profile, node.Database);
            node = node.Parent;
        }
        return (null, null);
    }

    // ── 树右键菜单辅助 ──

    public bool CanEditOrDelete => SelectedNode?.Profile != null
        && SelectedNode.Kind == NodeKind.Connection;

    partial void OnSelectedNodeChanged(TreeNode? value)
    {
        EditConnectionCommand.NotifyCanExecuteChanged();
        DeleteConnectionCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanEditOrDelete));
    }
}
