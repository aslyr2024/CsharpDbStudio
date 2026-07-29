using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DbStudio.Models;

namespace DbStudio.Services;

/// <summary>轻量内嵌 HTTP 服务（TcpListener，免管理员权限），供 WebView 中的编辑器页面与后端通信</summary>
public sealed class WebServer
{
    private readonly ProfileStore _profiles;
    private readonly DbSessionFactory _factory;
    private readonly SchemaService _schema;
    private readonly QueryService _query;
    private readonly LiteDbService _liteDb;

    private TcpListener? _listener;
    private CancellationTokenSource _cts = new();
    private Task? _loop;

    public int Port { get; private set; }

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
    };

    public WebServer(ProfileStore profiles, DbSessionFactory factory, SchemaService schema, QueryService query, LiteDbService liteDb)
    {
        _profiles = profiles;
        _factory = factory;
        _schema = schema;
        _query = query;
        _liteDb = liteDb;
    }

    public void Start()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _loop = Task.Run(AcceptLoop);
    }

    public void Stop()
    {
        try { _cts.Cancel(); _listener?.Stop(); } catch { }
        try { _loop?.Wait(2000); } catch { }
    }

    private async Task AcceptLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener!.AcceptTcpClientAsync(_cts.Token); }
            catch { break; }
            _ = Task.Run(() => HandleClient(client, _cts.Token));
        }
    }

    private async Task HandleClient(TcpClient client, CancellationToken ct)
    {
        try
        {
            using (client)
            using (var stream = client.GetStream())
            {
                client.ReceiveTimeout = 20000;
                client.SendTimeout = 20000;
                var headerText = await ReadHeaders(stream, ct);
                if (string.IsNullOrEmpty(headerText)) return;
                var lines = headerText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length == 0) return;
                var parts = lines[0].Split(' ');
                if (parts.Length < 3) return;
                var method = parts[0];
                var pathQuery = parts[1];

                var qIdx = pathQuery.IndexOf('?');
                var path = qIdx < 0 ? pathQuery : pathQuery[..qIdx];
                var query = qIdx < 0
                    ? new Dictionary<string, string>()
                    : ParseQuery(pathQuery[(qIdx + 1)..]);

                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 1; i < lines.Length; i++)
                {
                    var ci = lines[i].IndexOf(':');
                    if (ci > 0)
                        headers[lines[i][..ci].Trim()] = lines[i][(ci + 1)..].Trim();
                }

                int contentLength = 0;
                if (headers.TryGetValue("Content-Length", out var cl) && int.TryParse(cl, out var n))
                    contentLength = n;
                var body = contentLength > 0 ? await ReadExact(stream, contentLength, ct) : Array.Empty<byte>();

                if (method == "OPTIONS")
                {
                    await WriteResponse(stream, 200, "text/plain", Array.Empty<byte>());
                    return;
                }

                var (status, contentType, respBody) = Dispatch(method, path, query, body);
                await WriteResponse(stream, status, contentType, respBody);
            }
        }
        catch { }
    }

    private (int status, string contentType, byte[] body) Dispatch(string method, string path,
        Dictionary<string, string> query, byte[] body)
    {
        try
        {
            switch (path)
            {
                case "/health":
                    return Text("ok");
                case "/":
                case "/editor":
                    return ServeEditor(query);
                case "/api/databases":
                    return Json(_schema.GetDatabases(RequireProfile(query)));
                case "/api/tables":
                    return Json(_schema.GetTables(RequireProfile(query), query.GetValueOrDefault("db")));
                case "/api/columns":
                    return Json(GetColumns(RequireProfile(query), query));
                case "/api/execute" when method == "POST":
                    return Json(Execute(body));
                case "/api/query-table" when method == "POST":
                    return Json(QueryTable(body));
                case "/api/test" when method == "POST":
                    return Json(Test(body));
                case "/api/save-cell" when method == "POST":
                    return Json(SaveCell(body));
                case "/api/delete-row" when method == "POST":
                    return Json(DeleteRow(body));
                case "/api/drop-table" when method == "POST":
                    return Json(DropTable(body));
                case "/api/create-table" when method == "POST":
                    return Json(CreateTable(body));
                default:
                    return Text("Not Found", 404);
            }
        }
        catch (Exception ex)
        {
            return Json(new { ok = false, error = DbSessionFactory.Unwrap(ex) }, 500);
        }
    }

    private object GetColumns(ConnectionProfile p, Dictionary<string, string> q)
    {
        var db = q.GetValueOrDefault("db");
        var table = q.GetValueOrDefault("table");
        var tables = _schema.GetTables(p, db);
        var t = tables.Find(x => x.Name == table);
        return t?.Columns ?? new List<ColumnInfo>();
    }

    private QueryResult Execute(byte[] body)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var p = _profiles.Get(root.GetProperty("conn").GetInt32());
        var db = root.TryGetProperty("db", out var dbe) && dbe.ValueKind == JsonValueKind.String ? dbe.GetString() : null;
        var sql = root.GetProperty("sql").GetString() ?? "";
        return _query.Execute(p!, db, sql);
    }

    private object Test(byte[] body)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var p = new ConnectionProfile
        {
            Name = "test",
            ServerType = root.GetProperty("type").GetInt32(),
            Host = root.TryGetProperty("host", out var h) ? h.GetString() ?? "" : "",
            Port = root.TryGetProperty("port", out var pt) ? pt.GetInt32() : 0,
            UserName = root.TryGetProperty("user", out var u) ? u.GetString() ?? "" : "",
            Password = root.TryGetProperty("pwd", out var pw) ? pw.GetString() ?? "" : "",
            Database = root.TryGetProperty("db", out var db) ? db.GetString() ?? "" : "",
            ConnectionString = root.TryGetProperty("connStr", out var cs) ? cs.GetString() ?? "" : "",
        };
        if (p.Port == 0) p.Port = p.Type.DefaultPort();

        // LiteDB 走独立服务测试
        if (p.Type == DbServerType.LiteDb)
        {
            var (ok, message) = _liteDb.Test(p);
            return new { ok, message };
        }

        var (ok2, message2) = _factory.Test(p);
        return new { ok = ok2, message = message2 };
    }

    private QueryResult SaveCell(byte[] body)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var p = _profiles.Get(root.GetProperty("conn").GetInt32());
        var db = root.TryGetProperty("db", out var dbe) && dbe.ValueKind == JsonValueKind.String ? dbe.GetString() : null;
        return _query.SaveCell(p!, db,
            root.GetProperty("table").GetString() ?? "",
            root.GetProperty("pkCol").GetString() ?? "",
            root.GetProperty("pkVal").GetString() ?? "",
            root.GetProperty("col").GetString() ?? "",
            root.TryGetProperty("val", out var ve) && ve.ValueKind == JsonValueKind.String ? ve.GetString() : null);
    }

    private QueryResult QueryTable(byte[] body)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var p = _profiles.Get(root.GetProperty("conn").GetInt32());
        var db = root.TryGetProperty("db", out var dbe) && dbe.ValueKind == JsonValueKind.String ? dbe.GetString() : null;
        var table = root.GetProperty("table").GetString() ?? "";
        var page = root.TryGetProperty("page", out var pe) && pe.TryGetInt32(out var pv) ? pv : 1;
        var pageSize = root.TryGetProperty("pageSize", out var pse) && pse.TryGetInt32(out var psv) ? psv : 100;
        return _query.ExecuteTable(p!, db, table, page, pageSize);
    }

    private QueryResult DeleteRow(byte[] body)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var p = _profiles.Get(root.GetProperty("conn").GetInt32());
        var db = root.TryGetProperty("db", out var dbe) && dbe.ValueKind == JsonValueKind.String ? dbe.GetString() : null;
        return _query.DeleteRow(p!, db,
            root.GetProperty("table").GetString() ?? "",
            root.GetProperty("pkCol").GetString() ?? "",
            root.GetProperty("pkVal").GetString() ?? "");
    }

    private QueryResult DropTable(byte[] body)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var p = _profiles.Get(root.GetProperty("conn").GetInt32());
        var db = root.TryGetProperty("db", out var dbe) && dbe.ValueKind == JsonValueKind.String ? dbe.GetString() : null;
        var table = root.GetProperty("table").GetString() ?? "";
        return _query.DropTable(p!, db, table);
    }

    private QueryResult CreateTable(byte[] body)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var p = _profiles.Get(root.GetProperty("conn").GetInt32());
        var db = root.TryGetProperty("db", out var dbe) && dbe.ValueKind == JsonValueKind.String ? dbe.GetString() : null;
        var tableName = root.GetProperty("table").GetString() ?? "";
        var columns = new List<CreateColumnInfo>();
        if (root.TryGetProperty("columns", out var colsEl) && colsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var c in colsEl.EnumerateArray())
            {
                columns.Add(new CreateColumnInfo
                {
                    Name = c.GetProperty("name").GetString() ?? "",
                    DbType = c.TryGetProperty("type", out var t) ? t.GetString() ?? "VARCHAR(255)" : "VARCHAR(255)",
                    IsNullable = c.TryGetProperty("nullable", out var n) && n.GetBoolean(),
                    IsPrimary = c.TryGetProperty("pk", out var pk) && pk.GetBoolean(),
                });
            }
        }
        return _query.CreateTable(p!, db, tableName, columns);
    }

    private ConnectionProfile RequireProfile(Dictionary<string, string> q)
    {
        if (!q.TryGetValue("conn", out var s) || !int.TryParse(s, out var id))
            throw new Exception("缺少 conn 参数");
        return _profiles.Get(id) ?? throw new Exception("连接不存在");
    }

    private (int, string, byte[]) ServeEditor(Dictionary<string, string> q)
    {
        var conn = q.GetValueOrDefault("conn", "0");
        var db = q.GetValueOrDefault("db", "");
        var sql = q.GetValueOrDefault("sql", "");
        var table = q.GetValueOrDefault("table", "");
        var autorun = q.GetValueOrDefault("autorun", "0") == "1";
        var html = EditorAssets.EditorHtml
            .Replace("__CONN_ID__", conn)
            .Replace("__DB_JSON__", JsonSerializer.Serialize(db))
            .Replace("__SQL_JSON__", JsonSerializer.Serialize(sql))
            .Replace("__TABLE_JSON__", JsonSerializer.Serialize(table))
            .Replace("__AUTORUN__", autorun ? "true" : "false");
        return (200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(html));
    }

    private static (int, string, byte[]) Text(string s, int status = 200)
        => (status, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(s));

    private (int, string, byte[]) Json(object obj, int status = 200)
        => (status, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(JsonSerializer.Serialize(obj, obj.GetType(), JsonOpts)));

    private static async Task<string> ReadHeaders(Stream s, CancellationToken ct)
    {
        var sb = new StringBuilder();
        var buf = new byte[1];
        while (!ct.IsCancellationRequested)
        {
            int r = await s.ReadAsync(buf, ct);
            if (r <= 0) break;
            sb.Append((char)buf[0]);
            if (sb.Length >= 4)
            {
                var tail = sb.ToString(sb.Length - 4, 4);
                if (tail == "\r\n\r\n") break;
            }
            if (sb.Length > 65536) break;
        }
        return sb.ToString();
    }

    private static async Task<byte[]> ReadExact(Stream s, int count, CancellationToken ct)
    {
        var data = new byte[count];
        int offset = 0;
        while (offset < count)
        {
            int r = await s.ReadAsync(data.AsMemory(offset, count - offset), ct);
            if (r <= 0) break;
            offset += r;
        }
        return data;
    }

    private static async Task WriteResponse(Stream s, int status, string contentType, byte[] body)
    {
        var reason = status switch { 200 => "OK", 404 => "Not Found", 500 => "Internal Server Error", _ => "OK" };
        var header = $"HTTP/1.1 {status} {reason}\r\nContent-Type: {contentType}\r\nContent-Length: {body.Length}\r\nAccess-Control-Allow-Origin: *\r\nAccess-Control-Allow-Methods: GET,POST,OPTIONS\r\nAccess-Control-Allow-Headers: *\r\nConnection: close\r\n\r\n";
        var hb = Encoding.UTF8.GetBytes(header);
        await s.WriteAsync(hb);
        await s.WriteAsync(body);
    }

    private static Dictionary<string, string> ParseQuery(string qs)
    {
        var dict = new Dictionary<string, string>();
        foreach (var pair in qs.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var ei = pair.IndexOf('=');
            var k = ei < 0 ? pair : pair[..ei];
            var v = ei < 0 ? "" : pair[(ei + 1)..];
            dict[Uri.UnescapeDataString(k)] = Uri.UnescapeDataString(v);
        }
        return dict;
    }
}
