using System;
using System.Collections.Concurrent;
using System.IO;
using DbStudio.Models;
using FreeSql;

namespace DbStudio.Services;

/// <summary>按 (连接配置, 数据库) 创建并缓存 FreeSql 实例</summary>
public sealed class DbSessionFactory : IDisposable
{
    private readonly ConcurrentDictionary<string, IFreeSql> _cache = new();

    public DataType MapDataType(DbServerType t) => t switch
    {
        DbServerType.MySql => DataType.MySql,
        DbServerType.SqlServer => DataType.SqlServer,
        DbServerType.PostgreSQL => DataType.PostgreSQL,
        DbServerType.Oracle => DataType.Oracle,
        DbServerType.Sqlite => DataType.Sqlite,
        DbServerType.Dameng => DataType.Dameng,
        DbServerType.ClickHouse => DataType.ClickHouse,
        _ => DataType.MySql,
    };

    /// <summary>解析最终连接字符串（高级模式优先；字段模式按类型拼装并可切换数据库）</summary>
    public string EffectiveConnStr(ConnectionProfile p, string? db)
    {
        if (!string.IsNullOrWhiteSpace(p.ConnectionString))
            return p.ConnectionString;

        var database = string.IsNullOrWhiteSpace(db) ? p.Database : db;
        return BuildConnStr(p, database);
    }

    public static string BuildConnStr(ConnectionProfile p, string? database)
    {
        var db = database ?? "";
        return p.Type switch
        {
            DbServerType.MySql =>
                $"Server={p.Host};Port={p.Port};Uid={p.UserName};Pwd={p.Password};Database={db};Charset=utf8mb4;AllowPublicKeyRetrieval=True;SslMode=None;Pooling=true;Min Pool Size=0;Max Pool Size=10;",
            DbServerType.PostgreSQL =>
                $"Host={p.Host};Port={p.Port};Username={p.UserName};Password={p.Password};Database={db};Pooling=true;Minimum Pool Size=0;Maximum Pool Size=10;",
            DbServerType.SqlServer =>
                $"Server={p.Host},{p.Port};Database={db};User Id={p.UserName};Password={p.Password};TrustServerCertificate=True;Encrypt=False;Pooling=true;Max Pool Size=10;",
            DbServerType.Oracle =>
                $"User Id={p.UserName};Password={p.Password};Data Source={p.Host}:{p.Port}/{db};Pooling=true;",
            DbServerType.Sqlite =>
                $"Data Source={(string.IsNullOrWhiteSpace(db) ? ":memory:" : db)};Cache=Shared;Pooling=true;",
            _ => p.ConnectionString,
        };
    }

    public IFreeSql Get(ConnectionProfile p, string? db)
    {
        var key = $"{p.Id}|{db ?? ""}";
        return _cache.GetOrAdd(key, _ => Build(p, EffectiveConnStr(p, db)));
    }

    public IFreeSql Build(ConnectionProfile p, string connStr)
    {
        var dt = MapDataType(p.Type);
        var fsql = new FreeSqlBuilder()
            .UseConnectionString(dt, connStr)
            .UseAutoSyncStructure(false)
            .UseExitAutoDisposePool(true)
            .Build();
        return fsql;
    }

    /// <summary>测试连接（不缓存，立即释放）</summary>
    public (bool ok, string message) Test(ConnectionProfile p)
    {
        IFreeSql? f = null;
        try
        {
            var connStr = EffectiveConnStr(p, p.Database);
            // SQLite 内存库每次都是新实例，测试时落盘路径
            f = Build(p, connStr);
            var ok = f.Ado.ExecuteConnectTest(8);
            return ok ? (true, "连接成功") : (false, "连接失败：服务器无响应");
        }
        catch (Exception ex)
        {
            return (false, Unwrap(ex));
        }
        finally
        {
            f?.Dispose();
        }
    }

    public void Evict(int profileId)
    {
        foreach (var kv in _cache)
            if (kv.Key.StartsWith(profileId + "|"))
            {
                _cache.TryRemove(kv.Key, out var f);
                f?.Dispose();
            }
    }

    public void EvictAll()
    {
        foreach (var kv in _cache)
        {
            _cache.TryRemove(kv.Key, out var f);
            f?.Dispose();
        }
    }

    public static string Unwrap(Exception ex)
    {
        var msg = ex.Message;
        var cur = ex;
        while (cur.InnerException != null) { cur = cur.InnerException; if (!string.IsNullOrEmpty(cur.Message)) msg = cur.Message; }
        return msg;
    }

    public void Dispose() => EvictAll();
}
