using System;
using Avalonia;

namespace DbStudio;

internal class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        AppHost.Start();
        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            System.IO.File.AppendAllText(
                System.IO.Path.Combine(AppHost.DataDir, "crash.log"),
                $"[{DateTime.Now}] {ex}\n\n");
            throw;
        }
        finally
        {
            AppHost.Stop();
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
