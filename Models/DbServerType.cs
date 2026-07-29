namespace DbStudio.Models;

public enum DbServerType
{
    MySql = 0,
    SqlServer = 1,
    PostgreSQL = 2,
    Oracle = 3,
    Sqlite = 4,

    Dameng = 12,
    ClickHouse = 18,

    LiteDb = 20,
}

public static class DbServerTypeExtensions
{
    public static string DisplayName(this DbServerType t) => t switch
    {
        DbServerType.MySql => "MySQL / MariaDB",
        DbServerType.SqlServer => "SQL Server",
        DbServerType.PostgreSQL => "PostgreSQL",
        DbServerType.Oracle => "Oracle",
        DbServerType.Sqlite => "SQLite",
        DbServerType.Dameng => "达梦 Dameng",
        DbServerType.ClickHouse => "ClickHouse",
        DbServerType.LiteDb => "LiteDB",
        _ => t.ToString(),
    };

    public static int DefaultPort(this DbServerType t) => t switch
    {
        DbServerType.MySql => 3306,
        DbServerType.SqlServer => 1433,
        DbServerType.PostgreSQL => 5432,
        DbServerType.Oracle => 1521,
        _ => 0,
    };

    public static bool IsFileBased(this DbServerType t) => t == DbServerType.Sqlite || t == DbServerType.LiteDb;
}
