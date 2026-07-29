using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Linq;
using DbStudio.Models;

namespace DbStudio.Services;

public class QueryResult
{
    public List<string> Columns { get; set; } = new();
    public List<List<string?>> Rows { get; set; } = new();
    public int Affected { get; set; }
    public long ElapsedMs { get; set; }
    public string Message { get; set; } = "";
    public bool IsError { get; set; }
    public long TotalRows { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 100;
    public string? PkColumn { get; set; }
    public string? TableName { get; set; }
}

public sealed class QueryService
{
    private readonly DbSessionFactory _factory;
    private readonly SchemaService _schema;
    private readonly LiteDbService _liteDb;

    public QueryService(DbSessionFactory factory, SchemaService schema, LiteDbService liteDb)
    {
        _factory = factory;
        _schema = schema;
        _liteDb = liteDb;
    }

    private static readonly HashSet<string> QueryPrefixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "select", "with", "show", "describe", "desc", "explain", "pragma", "values", "table", "call", "exec"
    };

    private const int MaxResultRows = 1000;

    public QueryResult Execute(ConnectionProfile p, string? db, string sql)
    {
        if (p.Type == DbServerType.LiteDb)
            return _liteDb.ExecuteSql(p, sql);

        var sw = Stopwatch.StartNew();
        var result = new QueryResult();
        try
        {
            var f = _factory.Get(p, db);
            var trimmed = sql.Trim();
            var firstWord = FirstWord(trimmed);

            if (QueryPrefixes.Contains(firstWord))
            {
                var dt = f.Ado.ExecuteDataTable(sql);
                foreach (DataColumn c in dt.Columns)
                    result.Columns.Add(c.ColumnName);

                var rowCount = 0;
                var truncated = false;
                foreach (DataRow r in dt.Rows)
                {
                    if (rowCount >= MaxResultRows) { truncated = true; break; }
                    var row = new List<string?>();
                    foreach (var v in r.ItemArray)
                        row.Add(v == DBNull.Value ? null : v?.ToString());
                    result.Rows.Add(row);
                    rowCount++;
                }
                result.TotalRows = dt.Rows.Count;
                result.Affected = result.Rows.Count;
                result.Message = truncated
                    ? $"查询成功，共 {dt.Rows.Count} 行（已截断显示前 {MaxResultRows} 行，请添加 LIMIT 或使用表浏览分页）"
                    : $"查询成功，返回 {result.Rows.Count} 行";
            }
            else
            {
                int total = 0, n = 0;
                foreach (var stmt in SplitStatements(sql))
                {
                    total += f.Ado.ExecuteNonQuery(stmt);
                    n++;
                }
                result.Affected = total;
                result.Message = n <= 1 ? $"执行成功，受影响 {total} 行" : $"执行完成，{n} 条语句，共受影响 {total} 行";
            }
        }
        catch (Exception ex)
        {
            result.IsError = true;
            result.Message = DbSessionFactory.Unwrap(ex);
        }
        finally
        {
            result.ElapsedMs = sw.ElapsedMilliseconds;
        }
        return result;
    }

    /// <summary>分页浏览表数据</summary>
    public QueryResult ExecuteTable(ConnectionProfile p, string? db, string table, int page, int pageSize)
    {
        if (p.Type == DbServerType.LiteDb)
            return _liteDb.ExecuteTable(p, table, page, pageSize);

        var sw = Stopwatch.StartNew();
        var result = new QueryResult
        {
            Page = page,
            PageSize = pageSize,
            TableName = table,
        };
        try
        {
            if (page < 1) page = 1;
            if (pageSize < 1) pageSize = 100;
            if (pageSize > 500) pageSize = 500;

            var f = _factory.Get(p, db);
            var (lq, rq) = GetQuoters(p.Type);
            var quoted = $"{lq}{table}{rq}";
            var offset = (page - 1) * pageSize;

            // Get total count
            var countSql = $"SELECT COUNT(*) FROM {quoted}";
            result.TotalRows = Convert.ToInt64(f.Ado.ExecuteScalar(countSql));

            // Get paged data
            string pagedSql = p.Type switch
            {
                DbServerType.SqlServer => $"SELECT * FROM {quoted} ORDER BY (SELECT NULL) OFFSET {offset} ROWS FETCH NEXT {pageSize} ROWS ONLY",
                DbServerType.Oracle => $"SELECT * FROM {quoted} OFFSET {offset} ROWS FETCH NEXT {pageSize} ROWS ONLY",
                _ => $"SELECT * FROM {quoted} LIMIT {pageSize} OFFSET {offset}",
            };
            var dt = f.Ado.ExecuteDataTable(pagedSql);
            foreach (DataColumn c in dt.Columns)
                result.Columns.Add(c.ColumnName);
            foreach (DataRow r in dt.Rows)
            {
                var row = new List<string?>();
                foreach (var v in r.ItemArray)
                    row.Add(v == DBNull.Value ? null : v?.ToString());
                result.Rows.Add(row);
            }

            // Detect PK for editing
            var tables = _schema.GetTables(p, db);
            var t = tables.Find(x => x.Name == table);
            if (t != null)
            {
                var pk = t.Columns.FirstOrDefault(c => c.IsPrimary);
                result.PkColumn = pk?.Name;
            }

            result.Affected = result.Rows.Count;
            var totalPages = (int)((result.TotalRows + pageSize - 1) / pageSize);
            if (totalPages == 0) totalPages = 1;
            result.Message = $"第 {page}/{totalPages} 页 · 共 {result.TotalRows} 行";
        }
        catch (Exception ex)
        {
            result.IsError = true;
            result.Message = DbSessionFactory.Unwrap(ex);
        }
        finally
        {
            result.ElapsedMs = sw.ElapsedMilliseconds;
        }
        return result;
    }

    public QueryResult SaveCell(ConnectionProfile p, string? db, string table, string pkCol, string pkVal, string col, string? val)
    {
        if (p.Type == DbServerType.LiteDb)
            return _liteDb.SaveCell(p, table, pkVal, col, val);

        var sw = Stopwatch.StartNew();
        var r = new QueryResult();
        try
        {
            var f = _factory.Get(p, db);
            var (lq, rq) = GetQuoters(p.Type);
            var sql = $"UPDATE {lq}{table}{rq} SET {lq}{col}{rq}=@val WHERE {lq}{pkCol}{rq}=@pk";
            var affected = f.Ado.ExecuteNonQuery(sql, new { val, pk = pkVal });
            r.Affected = affected;
            r.Message = affected > 0 ? "已保存" : "未匹配到行";
        }
        catch (Exception ex)
        {
            r.IsError = true;
            r.Message = DbSessionFactory.Unwrap(ex);
        }
        finally
        {
            r.ElapsedMs = sw.ElapsedMilliseconds;
        }
        return r;
    }

    public QueryResult DeleteRow(ConnectionProfile p, string? db, string table, string pkCol, string pkVal)
    {
        if (p.Type == DbServerType.LiteDb)
            return _liteDb.DeleteRow(p, table, pkVal);

        var sw = Stopwatch.StartNew();
        var r = new QueryResult();
        try
        {
            var f = _factory.Get(p, db);
            var (lq, rq) = GetQuoters(p.Type);
            var sql = $"DELETE FROM {lq}{table}{rq} WHERE {lq}{pkCol}{rq}=@pk";
            var affected = f.Ado.ExecuteNonQuery(sql, new { pk = pkVal });
            r.Affected = affected;
            r.Message = affected > 0 ? "已删除该行" : "未匹配到行";
        }
        catch (Exception ex)
        {
            r.IsError = true;
            r.Message = DbSessionFactory.Unwrap(ex);
        }
        finally
        {
            r.ElapsedMs = sw.ElapsedMilliseconds;
        }
        return r;
    }

    public QueryResult DropTable(ConnectionProfile p, string? db, string table)
    {
        if (p.Type == DbServerType.LiteDb)
            return _liteDb.DropTable(p, table);

        var sw = Stopwatch.StartNew();
        var r = new QueryResult();
        try
        {
            var f = _factory.Get(p, db);
            var (lq, rq) = GetQuoters(p.Type);
            var sql = $"DROP TABLE {lq}{table}{rq}";
            f.Ado.ExecuteNonQuery(sql);
            r.Message = $"表 {table} 已删除";
            _schema.RefreshTables(p, db);
        }
        catch (Exception ex)
        {
            r.IsError = true;
            r.Message = DbSessionFactory.Unwrap(ex);
        }
        finally
        {
            r.ElapsedMs = sw.ElapsedMilliseconds;
        }
        return r;
    }

    public QueryResult CreateTable(ConnectionProfile p, string? db, string tableName, List<CreateColumnInfo> columns)
    {
        if (p.Type == DbServerType.LiteDb)
            return _liteDb.CreateTable(p, tableName);

        var sw = Stopwatch.StartNew();
        var r = new QueryResult();
        try
        {
            var f = _factory.Get(p, db);
            var (lq, rq) = GetQuoters(p.Type);
            var colDefs = columns.Select(c =>
            {
                var def = $"{lq}{c.Name}{rq} {c.DbType}";
                if (!c.IsNullable) def += " NOT NULL";
                if (c.IsPrimary) def += " PRIMARY KEY";
                return def;
            });
            var pkCols = columns.Where(c => c.IsPrimary).Select(c => $"{lq}{c.Name}{rq}").ToList();
            var sql = pkCols.Count > 1
                ? $"CREATE TABLE {lq}{tableName}{rq} ({string.Join(", ", colDefs)}, PRIMARY KEY ({string.Join(", ", pkCols)}))"
                : $"CREATE TABLE {lq}{tableName}{rq} ({string.Join(", ", colDefs)})";
            f.Ado.ExecuteNonQuery(sql);
            r.Message = $"表 {tableName} 已创建";
            _schema.RefreshTables(p, db);
        }
        catch (Exception ex)
        {
            r.IsError = true;
            r.Message = DbSessionFactory.Unwrap(ex);
        }
        finally
        {
            r.ElapsedMs = sw.ElapsedMilliseconds;
        }
        return r;
    }

    private static (string lq, string rq) GetQuoters(DbServerType type) => type switch
    {
        DbServerType.MySql => ("`", "`"),
        DbServerType.SqlServer => ("[", "]"),
        _ => ("\"", "\""),
    };

    private static string FirstWord(string s)
    {
        var span = s.AsSpan().TrimStart();
        var sb = new System.Text.StringBuilder();
        foreach (var ch in span)
        {
            if (char.IsLetterOrDigit(ch) || ch == '_') sb.Append(ch);
            else break;
        }
        return sb.ToString();
    }

    public static IEnumerable<string> SplitStatements(string sql)
    {
        var sb = new System.Text.StringBuilder();
        bool inSingle = false, inDouble = false, inLineComment = false, inBlockComment = false;
        for (int i = 0; i < sql.Length; i++)
        {
            char c = sql[i], n = i + 1 < sql.Length ? sql[i + 1] : '\0';
            if (inLineComment) { sb.Append(c); if (c == '\n') inLineComment = false; continue; }
            if (inBlockComment) { sb.Append(c); if (c == '*' && n == '/') { sb.Append(n); i++; inBlockComment = false; } continue; }
            if (inSingle) { sb.Append(c); if (c == '\'') inSingle = false; continue; }
            if (inDouble) { sb.Append(c); if (c == '"') inDouble = false; continue; }
            if (c == '-' && n == '-') { inLineComment = true; sb.Append(c); sb.Append(n); i++; continue; }
            if (c == '/' && n == '*') { inBlockComment = true; sb.Append(c); sb.Append(n); i++; continue; }
            if (c == '\'') { inSingle = true; sb.Append(c); continue; }
            if (c == '"') { inDouble = true; sb.Append(c); continue; }
            if (c == ';') { var s = sb.ToString().Trim(); if (!string.IsNullOrEmpty(s)) yield return s; sb.Clear(); continue; }
            sb.Append(c);
        }
        var last = sb.ToString().Trim();
        if (!string.IsNullOrEmpty(last)) yield return last;
    }
}

public class CreateColumnInfo
{
    public string Name { get; set; } = "";
    public string DbType { get; set; } = "VARCHAR(255)";
    public bool IsNullable { get; set; } = true;
    public bool IsPrimary { get; set; }
}
