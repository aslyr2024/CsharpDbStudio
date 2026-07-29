using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using DbStudio.Models;
using LiteDB;

namespace DbStudio.Services;

/// <summary>LiteDB 数据访问服务：集合（表）列表、分页查询、行编辑/删除、删集合</summary>
public sealed class LiteDbService : IDisposable
{
    private readonly ConcurrentDictionary<int, LiteDatabase> _cache = new();

    /// <summary>解析 LiteDB 连接字符串：高级模式优先；否则 Database 字段若含 = 视为完整连接串，否则当作文件路径</summary>
    private static string ResolveConnStr(ConnectionProfile p)
    {
        if (!string.IsNullOrWhiteSpace(p.ConnectionString))
            return p.ConnectionString;
        if (string.IsNullOrWhiteSpace(p.Database))
            return "Filename=:memory:;Connection=direct";
        // 如果 Database 字段本身就是连接字符串（包含 Filename= 或其他键值对）
        if (p.Database.Contains('='))
            return p.Database;
        // 纯文件路径，自动包装
        return $"Filename={p.Database};Connection=direct";
    }

    private LiteDatabase GetDb(ConnectionProfile p)
    {
        return _cache.GetOrAdd(p.Id, _ => new LiteDatabase(ResolveConnStr(p)));
    }

    public (bool ok, string message) Test(ConnectionProfile p)
    {
        try
        {
            using var db = new LiteDatabase(ResolveConnStr(p));
            _ = db.GetCollectionNames().Count();
            return (true, "连接成功");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public void Evict(int profileId)
    {
        if (_cache.TryRemove(profileId, out var db))
            db.Dispose();
    }

    // ── 集合列表（对应"表"）──

    public List<TableInfo> GetTables(ConnectionProfile p)
    {
        var db = GetDb(p);
        var names = db.GetCollectionNames().ToList();
        var list = new List<TableInfo>();
        foreach (var name in names)
        {
            var col = db.GetCollection(name);
            var info = new TableInfo
            {
                Name = name,
                Comment = "",
                Type = "TABLE",
            };
            // 从第一条文档推断列结构
            var firstDoc = col.FindAll().FirstOrDefault();
            if (firstDoc != null)
            {
                foreach (var kv in firstDoc)
                {
                    info.Columns.Add(new ColumnInfo
                    {
                        Name = kv.Key,
                        DbType = kv.Value?.GetType().Name ?? "String",
                        IsNullable = kv.Key != "_id",
                        IsPrimary = kv.Key == "_id",
                        Comment = "",
                    });
                }
            }
            else
            {
                // 空集合，至少有 _id
                info.Columns.Add(new ColumnInfo
                {
                    Name = "_id",
                    DbType = "ObjectId",
                    IsNullable = false,
                    IsPrimary = true,
                });
            }
            list.Add(info);
        }
        return list;
    }

    public void RefreshTables(ConnectionProfile p)
    {
        // LiteDB 不需要缓存失效，集合名实时获取
    }

    // ── 分页查询集合数据 ──

    public QueryResult ExecuteTable(ConnectionProfile p, string table, int page, int pageSize)
    {
        var sw = Stopwatch.StartNew();
        var result = new QueryResult
        {
            Page = page,
            PageSize = pageSize,
            TableName = table,
            PkColumn = "_id",
        };
        try
        {
            if (page < 1) page = 1;
            if (pageSize < 1) pageSize = 100;
            if (pageSize > 500) pageSize = 500;

            var db = GetDb(p);
            var col = db.GetCollection(table);

            result.TotalRows = col.Count();
            var skip = (page - 1) * pageSize;
            var docs = col.FindAll().Skip(skip).Take(pageSize).ToList();

            // 收集所有列名（合并所有文档的字段）
            var allKeys = new List<string> { "_id" };
            foreach (var doc in docs)
            {
                foreach (var key in doc.Keys)
                {
                    if (!allKeys.Contains(key))
                        allKeys.Add(key);
                }
            }
            result.Columns = allKeys;

            foreach (var doc in docs)
            {
                var row = new List<string?>();
                foreach (var key in allKeys)
                {
                    if (doc.TryGetValue(key, out var val))
                        row.Add(BsonValueToString(val));
                    else
                        row.Add(null);
                }
                result.Rows.Add(row);
            }

            result.Affected = result.Rows.Count;
            var totalPages = (int)((result.TotalRows + pageSize - 1) / pageSize);
            if (totalPages == 0) totalPages = 1;
            result.Message = $"第 {page}/{totalPages} 页 · 共 {result.TotalRows} 行";
        }
        catch (Exception ex)
        {
            result.IsError = true;
            result.Message = ex.Message;
        }
        finally
        {
            result.ElapsedMs = sw.ElapsedMilliseconds;
        }
        return result;
    }

    // ── 执行 SQL（LiteDB 的 SQL 语法）──

    public QueryResult ExecuteSql(ConnectionProfile p, string sql)
    {
        var sw = Stopwatch.StartNew();
        var result = new QueryResult();
        try
        {
            var db = GetDb(p);
            var reader = db.Execute(sql);
            var cols = new List<string>();
            var rows = new List<List<string?>>();

            while (reader.Read())
            {
                var val = reader.Current;
                if (val.IsDocument)
                {
                    var doc = val.AsDocument;
                    if (cols.Count == 0)
                    {
                        foreach (var key in doc.Keys)
                            cols.Add(key);
                    }
                    var row = new List<string?>();
                    foreach (var key in cols)
                    {
                        if (doc.TryGetValue(key, out var dv))
                            row.Add(BsonValueToString(dv));
                        else
                            row.Add(null);
                    }
                    rows.Add(row);
                }
                else
                {
                    if (cols.Count == 0)
                        cols.Add("value");
                    rows.Add(new List<string?> { BsonValueToString(val) });
                }
                if (rows.Count >= 1000) break;
            }
            reader.Dispose();

            if (cols.Count > 0)
            {
                result.Columns = cols;
                result.Rows = rows;
                result.TotalRows = rows.Count;
                result.Affected = rows.Count;
                result.Message = $"查询成功，返回 {rows.Count} 行";
            }
            else
            {
                result.Affected = 0;
                result.Message = "执行成功";
            }
        }
        catch (Exception ex)
        {
            result.IsError = true;
            result.Message = ex.Message;
        }
        finally
        {
            result.ElapsedMs = sw.ElapsedMilliseconds;
        }
        return result;
    }

    // ── 保存单元格 ──

    public QueryResult SaveCell(ConnectionProfile p, string table, string pkVal, string col, string? val)
    {
        var sw = Stopwatch.StartNew();
        var r = new QueryResult();
        try
        {
            var db = GetDb(p);
            var colObj = db.GetCollection(table);
            var id = ParseBsonValue(pkVal);
            var doc = colObj.FindById(id);
            if (doc == null)
            {
                r.Message = "未找到文档";
                return r;
            }
            doc[col] = val == null ? BsonValue.Null : new BsonValue(val);
            colObj.Update(doc);
            r.Affected = 1;
            r.Message = "已保存";
        }
        catch (Exception ex)
        {
            r.IsError = true;
            r.Message = ex.Message;
        }
        finally
        {
            r.ElapsedMs = sw.ElapsedMilliseconds;
        }
        return r;
    }

    // ── 删除行 ──

    public QueryResult DeleteRow(ConnectionProfile p, string table, string pkVal)
    {
        var sw = Stopwatch.StartNew();
        var r = new QueryResult();
        try
        {
            var db = GetDb(p);
            var colObj = db.GetCollection(table);
            var id = ParseBsonValue(pkVal);
            var ok = colObj.Delete(id);
            r.Affected = ok ? 1 : 0;
            r.Message = ok ? "已删除" : "未找到文档";
        }
        catch (Exception ex)
        {
            r.IsError = true;
            r.Message = ex.Message;
        }
        finally
        {
            r.ElapsedMs = sw.ElapsedMilliseconds;
        }
        return r;
    }

    // ── 删除集合（删表）──

    public QueryResult DropTable(ConnectionProfile p, string table)
    {
        var sw = Stopwatch.StartNew();
        var r = new QueryResult();
        try
        {
            var db = GetDb(p);
            db.DropCollection(table);
            r.Message = $"集合 {table} 已删除";
        }
        catch (Exception ex)
        {
            r.IsError = true;
            r.Message = ex.Message;
        }
        finally
        {
            r.ElapsedMs = sw.ElapsedMilliseconds;
        }
        return r;
    }

    // ── 创建集合（建表，插入一条空文档后删除以创建）──

    public QueryResult CreateTable(ConnectionProfile p, string tableName)
    {
        var sw = Stopwatch.StartNew();
        var r = new QueryResult();
        try
        {
            var db = GetDb(p);
            var col = db.GetCollection(tableName);
            // 插入一条空文档再删掉，使集合存在
            var doc = new BsonDocument();
            doc["_id"] = ObjectId.NewObjectId();
            col.Insert(doc);
            col.Delete(doc["_id"]);
            r.Message = $"集合 {tableName} 已创建";
        }
        catch (Exception ex)
        {
            r.IsError = true;
            r.Message = ex.Message;
        }
        finally
        {
            r.ElapsedMs = sw.ElapsedMilliseconds;
        }
        return r;
    }

    // ── 辅助方法 ──

    private static string? BsonValueToString(BsonValue val)
    {
        if (val.IsNull) return null;
        if (val.IsDocument)
            return val.AsDocument.ToString();
        if (val.IsArray)
            return val.AsArray.ToString();
        if (val.IsDateTime)
            return val.AsDateTime.ToString("yyyy-MM-dd HH:mm:ss");
        return val.ToString();
    }

    private static BsonValue ParseBsonValue(string s)
    {
        if (string.IsNullOrEmpty(s)) return BsonValue.Null;
        // 尝试解析为 ObjectId
        try { return new ObjectId(s); } catch { }
        // 尝试解析为 int
        if (int.TryParse(s, out var i)) return i;
        // 尝试解析为 long
        if (long.TryParse(s, out var l)) return l;
        // 尝试解析为 Guid
        if (Guid.TryParse(s, out var g)) return g;
        // 默认为 string
        return new BsonValue(s);
    }

    public void Dispose()
    {
        foreach (var kv in _cache)
            kv.Value.Dispose();
        _cache.Clear();
    }
}
