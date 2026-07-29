using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using DbStudio.Models;
using DbStudio.ViewModels;

namespace DbStudio.Views;

public partial class MainWindow : Window
{
    private MainWindowViewModel _vm = null!;

    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        _vm = vm;
        vm.RequestAddConnection = () => _ = OpenConnectionDialogAsync(null);
        vm.RequestEditConnection = p => _ = OpenConnectionDialogAsync(p);
    }

    private async Task OpenConnectionDialogAsync(ConnectionProfile? existing)
    {
        var dvm = existing != null
            ? new ConnectionDialogViewModel(existing)
            : new ConnectionDialogViewModel();
        var dialog = new ConnectionDialog { DataContext = dvm };
        await dialog.ShowDialog(this);
        if (dvm.Saved)
            _vm.LoadConnections();
    }

    // ── 树双击 ──

    private void OnTreeDoubleTapped(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        if (ConnectionTree.SelectedItem is not TreeNode node) return;

        switch (node.Kind)
        {
            case NodeKind.Table:
                vm.OpenTableData(node);
                break;
            case NodeKind.View:
                vm.OpenViewData(node);
                break;
            case NodeKind.Connection:
            case NodeKind.Database:
                node.IsExpanded = !node.IsExpanded;
                break;
        }
    }

    // ── 标签页关闭 ──

    private void OnCloseTab(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is QueryTabViewModel tab
            && DataContext is MainWindowViewModel vm)
        {
            vm.CloseTabCommand.Execute(tab);
        }
    }

    // ── 右键菜单 ──

    private void OnMenuNewQuery(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && ConnectionTree.SelectedItem is TreeNode node)
        {
            vm.SelectedNode = node;
            vm.OpenQueryCommand.Execute(null);
        }
    }

    private void OnMenuNewTable(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && ConnectionTree.SelectedItem is TreeNode node)
        {
            vm.SelectedNode = node;
            vm.NewTableCommand.Execute(null);
        }
    }

    private void OnMenuDeleteTable(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && ConnectionTree.SelectedItem is TreeNode node)
        {
            vm.SelectedNode = node;
            vm.DeleteTableCommand.Execute(null);
        }
    }

    private void OnMenuRefresh(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && ConnectionTree.SelectedItem is TreeNode node)
        {
            vm.SelectedNode = node;
            vm.RefreshTreeCommand.Execute(null);
        }
    }

    private void OnMenuEdit(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && ConnectionTree.SelectedItem is TreeNode node)
        {
            vm.SelectedNode = node;
            vm.EditConnectionCommand.Execute(null);
        }
    }

    private void OnMenuDelete(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && ConnectionTree.SelectedItem is TreeNode node)
        {
            vm.SelectedNode = node;
            vm.DeleteConnectionCommand.Execute(null);
        }
    }
}
