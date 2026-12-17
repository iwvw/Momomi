using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Navigation;
using Momomi.App.Controls;
using Momomi.App.ViewModels;

namespace Momomi.App.Pages;

public sealed partial class ConnectionsPage : Page, IPageLifecycle
{
    public ConnectionsViewModel ViewModel { get; }
    private bool _syncingSort;

    public ConnectionsPage()
    {
        ViewModel = new ConnectionsViewModel(
            global::Momomi.App.AppHost.Host.Core,
            DispatcherQueue);
        DataContext = ViewModel;
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel.Attach();
        ViewModel.RenderNow();
        SyncSortBox();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        ViewModel.Detach();
    }

    /// <inheritdoc />
    public void DetachFromHost() => ViewModel.Detach();

    public void FocusSearch()
    {
        SearchBox.Focus(FocusState.Programmatic);
        SearchBox.SelectAll();
    }

    private void SyncSortBox()
    {
        _syncingSort = true;
        try
        {
            SortBox.SelectedIndex = ViewModel.SortBy switch
            {
                "upload" => 1,
                "download" => 2,
                "speed" => 3,
                "process" => 4,
                "host" => 5,
                _ => 0,
            };
        }
        finally
        {
            _syncingSort = false;
        }
    }

    private void Sort_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSort) return;
        ViewModel.SortBy = SortBox.SelectedIndex switch
        {
            1 => "upload",
            2 => "download",
            3 => "speed",
            4 => "process",
            5 => "host",
            _ => "duration",
        };
    }

    private void SortDirection_Click(object sender, RoutedEventArgs e)
        => ViewModel.SortDescending = !ViewModel.SortDescending;

    private void HeaderSort_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not string field) return;
        ViewModel.ToggleSortCommand.Execute(field);
    }

    private void Row_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not ConnectionRowViewModel row) return;
        _ = ShowDetailsAsync(row);
    }

    private void Details_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not ConnectionRowViewModel row) return;
        _ = ShowDetailsAsync(row);
    }

    private async Task ShowDetailsAsync(ConnectionRowViewModel row)
    {
        var content = new StackPanel { Spacing = 8, MinWidth = 360 };
        AddDetailRow(content, "进程", row.Process);
        AddDetailRow(content, "主机", row.Host);
        AddDetailRow(content, "网络", row.Network);
        AddDetailNameRow(content, "链路", row.Chain);
        AddDetailRow(content, "规则", row.Rule);
        AddDetailRow(content, "来源", row.Source);
        AddDetailRow(content, "目标", row.Destination);
        AddDetailRow(content, "上传", row.Upload);
        AddDetailRow(content, "下载", row.Download);
        AddDetailRow(content, "时长", row.Duration);

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"连接详情 · {row.Host}",
            Content = content,
            PrimaryButtonText = "复制为规则",
            CloseButtonText = "关闭",
            DefaultButton = ContentDialogButton.Primary,
        };
        var result = await DialogGuard.ShowAsync(dialog);
        if (result == ContentDialogResult.Primary)
            CopyRule(row);
    }

    private static void AddDetailRow(StackPanel panel, string label, string value)
    {
        var text = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
        };
        text.Inlines.Add(new Run { Text = label + "：", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        text.Inlines.Add(new Run { Text = string.IsNullOrEmpty(value) ? "—" : value });
        panel.Children.Add(text);
    }

    private static void AddDetailNameRow(StackPanel panel, string label, string value)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
        };
        row.Children.Add(new TextBlock
        {
            Text = label + "：",
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        });
        row.Children.Add(new ProxyNameView
        {
            NameText = string.IsNullOrEmpty(value) ? "—" : value,
            ChainMode = true,
            TextSize = 14,
            MaxWidth = 420,
            VerticalAlignment = VerticalAlignment.Center,
        });
        panel.Children.Add(row);
    }

    private void CopyRule_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not ConnectionRowViewModel row) return;
        CopyRule(row);
    }

    private static void CopyRule(ConnectionRowViewModel row)
    {
        var text = RuleTextBuilder.Build(row);
        var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
        package.SetText(text);
        Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
    }

    private void CloseAllCancel_Click(object sender, RoutedEventArgs e) => CloseAllFlyout.Hide();

    private void CloseAllConfirm_Click(object sender, RoutedEventArgs e) => CloseAllFlyout.Hide();
}

