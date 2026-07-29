using System;
using System.Collections.Generic;
using System.IO;
using DbStudio.Models;
using FreeSql;

namespace DbStudio.Services;

/// <summary>连接配置仓储：用 FreeSql 持久化到本地 SQLite（AutoSyncStructure 自动建表）</summary>
public sealed class ProfileStore : IDisposable
{
    private readonly IFreeSql _fsql;

    public ProfileStore(string dbPath)
    {
        var dir = Path.GetDirectoryName(dbPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={dbPath};Cache=Shared;")
            .UseAutoSyncStructure(true)
            .Build();
        // 触发同步
        _fsql.CodeFirst.SyncStructure(typeof(ConnectionProfile));
    }

    public List<ConnectionProfile> GetAll() =>
        _fsql.Select<ConnectionProfile>().OrderBy(a => a.Name).ToList();

    public ConnectionProfile? Get(int id) =>
        _fsql.Select<ConnectionProfile>().Where(a => a.Id == id).First();

    public int Add(ConnectionProfile p)
    {
        p.CreatedAt = DateTime.Now;
        if (p.Port == 0) p.Port = p.Type.DefaultPort();
        var id = _fsql.Insert(p).ExecuteIdentity();
        p.Id = (int)id;
        return p.Id;
    }

    public int Update(ConnectionProfile p)
    {
        if (p.Port == 0) p.Port = p.Type.DefaultPort();
        return _fsql.Update<ConnectionProfile>().SetSource(p).ExecuteAffrows();
    }

    public int Delete(int id) =>
        _fsql.Delete<ConnectionProfile>().Where(a => a.Id == id).ExecuteAffrows();

    public void Dispose() => _fsql.Dispose();
}
