using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using DbStudio.Models;
using FreeSql;
using FreeSql.DatabaseModel;

namespace DbStudio.Services;

public class TableInfo
{
    public string Name { get; set; } = "";
    public string Comment { get; set; } = "";
    public string Type { get; set; } = "TABLE";
    public List<ColumnInfo> Columns { get; set; } = new();
}

public class ColumnInfo
{
    public string Name { get; set; } = "";
    public string DbType { get; set; } = "";
    public bool IsNullable { get; set; }
    public bool IsPrimary { get; set; }
    public string Comment { get; set; } = "";
}

/// <summary>库表结构探查：数据库列表走原生 SQL；表/列走 FreeSql DbFirst（跨库统一）</summary>
public sealed class SchemaService
{
    private readonly DbSessionFactory _factory;
    private readonly LiteDbService _liteDb;
    private readonly ConcurrentDictionary<string, List<TableInfo>> _tableCache = new();

    public SchemaService(DbSessionFactory factory, LiteDbService liteDb)
    {
        _factory = factory;
        _liteDb = liteDb;
    }

    public List<string> GetDatabases(ConnectionProfile p)
    {
        // 文件型数据库（SQLite / LiteDB）无库概念，返回空列表 → 直接展示表
        if (p.Type.IsFileBased())
            return new List<string>();

        try
        {
            var f = _factory.Get(p, null);
            string sql = p.Type switch
            {
                DbServerType.MySql => "select schema_name from information_schema.schemata where schema_name not in ('information_schema','mysql','performance_schema','sys') order by 1",
                DbServerType.SqlServer => "select name from sys.databases where database_id > 4 order by name",
                DbServerType.PostgreSQL => "select datname from pg_database where datistemplate = false order by 1",
                DbServerType.Oracle => "select username from all_users order by username",
                _ => $"select '{p.Database}'",
            };
            var dt = f.Ado.ExecuteDataTable(sql);
            var list = new List<string>();
            foreach (DataRow r in dt.Rows)
                list.Add(r[0]?.ToString() ?? "");
            return list;
        }
        catch (Exception ex)
        {
            throw new Exception("读取数据库列表失败：" + DbSessionFactory.Unwrap(ex));
        }
    }

    public List<TableInfo> GetTables(ConnectionProfile p, string? db)
    {
        if (p.Type == DbServerType.LiteDb)
            return _liteDb.GetTables(p);

        var key = $"{p.Id}|{db ?? ""}";
        return _tableCache.GetOrAdd(key, _ => LoadTables(p, db));
    }

    public void RefreshTables(ConnectionProfile p, string? db)
    {
        if (p.Type == DbServerType.LiteDb)
        {
            _liteDb.RefreshTables(p);
            return;
        }
        _tableCache.TryRemove($"{p.Id}|{db ?? ""}", out _);
    }

    public void EvictConnection(int profileId)
    {
        foreach (var kv in _tableCache)
            if (kv.Key.StartsWith(profileId + "|"))
                _tableCache.TryRemove(kv.Key, out _);
    }

    private List<TableInfo> LoadTables(ConnectionProfile p, string? db)
    {
        var f = _factory.Get(p, db);
        var tables = string.IsNullOrEmpty(db)
            ? f.DbFirst.GetTablesByDatabase()
            : f.DbFirst.GetTablesByDatabase(db);
        return tables
            .Select(t => new TableInfo
            {
                Name = t.Name,
                Comment = t.Comment ?? "",
                Type = (t.Type.ToString() ?? "TABLE").ToUpper(),
                Columns = t.Columns.Select(c => new ColumnInfo
                {
                    Name = c.Name,
                    DbType = string.IsNullOrEmpty(c.DbTypeText) ? c.DbType.ToString() : c.DbTypeText,
                    IsNullable = c.IsNullable,
                    IsPrimary = c.IsPrimary,
                    Comment = c.Comment ?? "",
                }).ToList()
            })
            .OrderBy(x => x.Name)
            .ToList();
    }
}
