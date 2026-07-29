using CommunityToolkit.Mvvm.ComponentModel;
using DbStudio.Models;

namespace DbStudio.ViewModels;

/// <summary>一个查询标签页：内嵌 WebView 加载 Monaco 编辑器页面</summary>
public partial class QueryTabViewModel : ViewModelBase
{
    [ObservableProperty] private string _title = "";

    /// <summary>WebView 要加载的完整 URL（指向内嵌 HTTP 服务）</summary>
    public string Url { get; }

    public int ConnId { get; }
    public string? Database { get; }
    public ConnectionProfile Profile { get; }
    public string? TableName { get; }

    public QueryTabViewModel(ConnectionProfile profile, string? db, string title,
        string? initialSql = null, bool autorun = false, string? tableName = null)
    {
        Profile = profile;
        ConnId = profile.Id;
        Database = db;
        Title = title;
        TableName = tableName;

        var sql = initialSql ?? "";
        var encodedDb = System.Uri.EscapeDataString(db ?? "");
        var encodedSql = System.Uri.EscapeDataString(sql);
        var encodedTable = System.Uri.EscapeDataString(tableName ?? "");
        Url = $"{AppHost.BaseUrl}editor?conn={profile.Id}&db={encodedDb}&sql={encodedSql}&autorun={(autorun ? "1" : "0")}&table={encodedTable}";
    }

    /// <summary>根据数据库类型生成浏览数据的前 100 行 SQL</summary>
    public static string BuildSelectSql(ConnectionProfile p, string table)
    {
        var (lq, rq) = p.Type switch
        {
            DbServerType.MySql => ("`", "`"),
            DbServerType.SqlServer => ("[", "]"),
            _ => ("\"", "\""),
        };
        var quoted = $"{lq}{table}{rq}";
        return p.Type switch
        {
            DbServerType.SqlServer => $"SELECT TOP 100 * FROM {quoted}",
            DbServerType.Oracle => $"SELECT * FROM {quoted} FETCH FIRST 100 ROWS ONLY",
            _ => $"SELECT * FROM {quoted} LIMIT 100",
        };
    }
}
