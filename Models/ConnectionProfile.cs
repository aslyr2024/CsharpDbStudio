using System;
using FreeSql.DataAnnotations;

namespace DbStudio.Models;

/// <summary>数据库连接配置（由 FreeSql 持久化到本地 SQLite）</summary>
[Table(Name = "connection_profile")]
[Index("uk_name", "Name", true)]
public class ConnectionProfile
{
    [Column(IsPrimary = true, IsIdentity = true)]
    public int Id { get; set; }

    public string Name { get; set; } = "";

    /// <summary>对应 <see cref="DbServerType"/></summary>
    public int ServerType { get; set; }

    public string Host { get; set; } = "";

    public int Port { get; set; }

    public string UserName { get; set; } = "";

    public string Password { get; set; } = "";

    public string Database { get; set; } = "";

    /// <summary>高级模式：非空时直接作为连接字符串，忽略上面字段（SQLite 也走这里或 Database 字段）</summary>
    [Column(StringLength = -2)]
    public string ConnectionString { get; set; } = "";

    /// <summary>显示颜色（hex），用于连接节点标识</summary>
    public string Color { get; set; } = "#3b82f6";

    public DateTime CreatedAt { get; set; } = DateTime.Now;

    public DbServerType Type => (DbServerType)ServerType;

    public string Summary
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(ConnectionString))
                return ConnectionString;
            if (Type.IsFileBased()) return Database;
            return $"{Host}:{Port}/{Database}";
        }
    }
}
