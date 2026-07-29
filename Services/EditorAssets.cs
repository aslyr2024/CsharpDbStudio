using System;
using System.IO;
using System.Linq;
using System.Reflection;

namespace DbStudio.Services;

/// <summary>加载嵌入资源的编辑器 HTML</summary>
public static class EditorAssets
{
    public static string EditorHtml { get; } = LoadEmbedded();

    private static string LoadEmbedded()
    {
        var asm = typeof(EditorAssets).Assembly;
        var name = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("editor.html", StringComparison.OrdinalIgnoreCase))
            ?? throw new FileNotFoundException("未找到嵌入资源 editor.html");
        using var s = asm.GetManifestResourceStream(name)!;
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }
}
