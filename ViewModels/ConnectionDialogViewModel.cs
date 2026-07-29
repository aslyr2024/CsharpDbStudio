using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DbStudio.Models;
using DbStudio.Services;

namespace DbStudio.ViewModels;

/// <summary>连接配置对话框 ViewModel</summary>
public partial class ConnectionDialogViewModel : ViewModelBase
{
    private int? _editingId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFileBased))]
    [NotifyPropertyChangedFor(nameof(IsNetworkBased))]
    [NotifyPropertyChangedFor(nameof(SelectedTypeOption))]
    private int _serverType = (int)DbServerType.MySql;

    /// <summary>ComboBox 选中项（解决 SelectedIndex 与枚举值不匹配问题）</summary>
    public DbServerTypeOption SelectedTypeOption
    {
        get
        {
            var match = ServerTypeOptions.FirstOrDefault(o => o.Value == ServerType);
            return match.Value == 0 ? ServerTypeOptions[0] : match;
        }
        set { if (value.Value != ServerType) { ServerType = value.Value; } }
    }

    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _host = "localhost";
    [ObservableProperty] private int _port = 3306;
    [ObservableProperty] private string _userName = "root";
    [ObservableProperty] private string _password = "";
    [ObservableProperty] private string _database = "";
    [ObservableProperty] private string _connectionString = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBasicMode))]
    private bool _useAdvanced;

    [ObservableProperty] private string _testResult = "";
    [ObservableProperty] private bool _testOk;
    [ObservableProperty] private bool _isTesting;

    public bool Saved { get; private set; }
    public event Action? CloseRequested;

    /// <summary>可选数据库类型列表</summary>
    public IReadOnlyList<DbServerTypeOption> ServerTypeOptions { get; } = new List<DbServerTypeOption>
    {
        new(DbServerType.MySql, "MySQL / MariaDB"),
        new(DbServerType.SqlServer, "SQL Server"),
        new(DbServerType.PostgreSQL, "PostgreSQL"),
        new(DbServerType.Oracle, "Oracle"),
        new(DbServerType.Sqlite, "SQLite"),
        new(DbServerType.LiteDb, "LiteDB"),
    };

    public bool IsFileBased => ((DbServerType)ServerType).IsFileBased();
    public bool IsNetworkBased => !IsFileBased;
    public bool IsBasicMode => !UseAdvanced;

    public ConnectionDialogViewModel()
    {
    }

    public ConnectionDialogViewModel(ConnectionProfile existing)
    {
        _editingId = existing.Id;
        Name = existing.Name;
        ServerType = existing.ServerType;
        Host = existing.Host;
        Port = existing.Port;
        UserName = existing.UserName;
        Password = existing.Password;
        Database = existing.Database;
        ConnectionString = existing.ConnectionString;
        Color = existing.Color;
        if (!string.IsNullOrWhiteSpace(existing.ConnectionString))
            UseAdvanced = true;
    }

    [ObservableProperty] private string _color = "#3b82f6";

    partial void OnServerTypeChanged(int value)
    {
        var t = (DbServerType)value;
        Port = t.DefaultPort();
        if (t.IsFileBased())
        {
            if (string.IsNullOrWhiteSpace(Host)) Host = "";
            if (string.IsNullOrWhiteSpace(UserName)) UserName = "";
        }
        else
        {
            if (string.IsNullOrWhiteSpace(Host)) Host = "localhost";
        }
    }

    private ConnectionProfile BuildProfile()
    {
        var p = new ConnectionProfile
        {
            Name = Name.Trim(),
            ServerType = ServerType,
            Host = Host.Trim(),
            Port = Port,
            UserName = UserName.Trim(),
            Password = Password,
            Database = Database.Trim(),
            ConnectionString = UseAdvanced ? ConnectionString.Trim() : "",
            Color = Color,
        };
        if (_editingId.HasValue)
            p.Id = _editingId.Value;
        return p;
    }

    [RelayCommand]
    private async Task TestAsync()
    {
        IsTesting = true;
        TestResult = "测试中…";
        TestOk = false;
        try
        {
            var p = BuildProfile();
            // LiteDB 走独立服务测试
            var (ok, msg) = p.Type == DbServerType.LiteDb
                ? await Task.Run(() => AppHost.LiteDb.Test(p))
                : await Task.Run(() => AppHost.Sessions.Test(p));
            TestOk = ok;
            TestResult = (ok ? "✓ " : "✗ ") + msg;
        }
        catch (Exception ex)
        {
            TestOk = false;
            TestResult = "✗ " + DbSessionFactory.Unwrap(ex);
        }
        finally
        {
            IsTesting = false;
        }
    }

    [RelayCommand]
    private void Save()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            TestResult = "✗ 请填写连接名称";
            return;
        }

        var p = BuildProfile();
        if (p.Id == 0)
            AppHost.Profiles.Add(p);
        else
        {
            AppHost.Profiles.Update(p);
            AppHost.Sessions.Evict(p.Id);
            AppHost.LiteDb.Evict(p.Id);
            AppHost.Schema.EvictConnection(p.Id);
        }
        Saved = true;
        CloseRequested?.Invoke();
    }

    [RelayCommand]
    private void Cancel()
    {
        Saved = false;
        CloseRequested?.Invoke();
    }
}

public readonly record struct DbServerTypeOption(DbServerType Type, string Label)
{
    public int Value => (int)Type;
}
