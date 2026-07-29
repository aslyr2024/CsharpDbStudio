using System;
using System.IO;
using DbStudio.Services;

namespace DbStudio;

public static class AppHost
{
    public static string DataDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DbStudio");

    public static ProfileStore Profiles { get; private set; } = null!;
    public static DbSessionFactory Sessions { get; private set; } = null!;
    public static SchemaService Schema { get; private set; } = null!;
    public static QueryService Query { get; private set; } = null!;
    public static LiteDbService LiteDb { get; private set; } = null!;
    public static WebServer Server { get; private set; } = null!;
    public static string BaseUrl { get; private set; } = "";

    public static void Start()
    {
        Directory.CreateDirectory(DataDir);
        Profiles = new ProfileStore(Path.Combine(DataDir, "profiles.db"));
        Sessions = new DbSessionFactory();
        LiteDb = new LiteDbService();
        Schema = new SchemaService(Sessions, LiteDb);
        Query = new QueryService(Sessions, Schema, LiteDb);
        Server = new WebServer(Profiles, Sessions, Schema, Query, LiteDb);
        Server.Start();
        BaseUrl = $"http://127.0.0.1:{Server.Port}/";
    }

    public static void Stop()
    {
        try { Server?.Stop(); } catch { }
        try { Sessions?.Dispose(); } catch { }
        try { LiteDb?.Dispose(); } catch { }
        try { Profiles?.Dispose(); } catch { }
    }
}
