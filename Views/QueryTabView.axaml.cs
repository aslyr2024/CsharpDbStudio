using System;
using Avalonia.Controls;
using DbStudio.ViewModels;

namespace DbStudio.Views;

public partial class QueryTabView : UserControl
{
    private NativeWebView? _webView;

    public QueryTabView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (DataContext is not QueryTabViewModel vm) return;
        var grid = this.FindControl<Grid>("HostGrid");
        if (grid == null) return;

        grid.Children.Clear();
        _webView = new NativeWebView();

        // Source 属性可能为 Uri? 或 string?，用反射安全赋值
        var prop = typeof(NativeWebView).GetProperty("Source");
        if (prop != null)
        {
            var uri = new Uri(vm.Url);
            if (prop.PropertyType == typeof(Uri))
                prop.SetValue(_webView, uri);
            else if (prop.PropertyType == typeof(string))
                prop.SetValue(_webView, vm.Url);
            else
                prop.SetValue(_webView, uri);
        }

        grid.Children.Add(_webView);
    }
}
