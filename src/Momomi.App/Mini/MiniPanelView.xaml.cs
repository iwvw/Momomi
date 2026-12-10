using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Momomi.App.ViewModels;

namespace Momomi.App.Mini;

public sealed partial class MiniPanelView : UserControl
{
    public MiniPanelViewModel ViewModel { get; }

    public event EventHandler? OpenFullRequested;
    public event EventHandler? UpdateRequested;
    public event EventHandler? CollapseRequested;

    private bool _modeLoading;
    private FlyoutBase? _openNodeFlyout;

    public MiniPanelView()
    {
        ViewModel = new MiniPanelViewModel(
            global::Momomi.App.AppHost.Host,
            DispatcherQueue);
        InitializeComponent();
        ViewModel.ModeSelector.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ModeSelectorViewModel.SelectedIndex)
                or nameof(ModeSelectorViewModel.SystemProxyOn)
                or nameof(ModeSelectorViewModel.TunOn))
            {
                SyncModeBar();
            }
        };

        // 拖拽收起手势：整面板可拖，但落在交互控件上时让控件优先处理点击。
        RootGrid.AddHandler(
            PointerPressedEvent,
            new PointerEventHandler(OnRootPointerPressed),
            handledEventsToo: true);
        RootGrid.AddHandler(
            PointerMovedEvent,
            new PointerEventHandler(OnRootPointerMoved),
            handledEventsToo: true);
        RootGrid.AddHandler(
            PointerReleasedEvent,
            new PointerEventHandler(OnRootPointerReleased),
            handledEventsToo: true);
        RootGrid.AddHandler(
            PointerCanceledEvent,
            new PointerEventHandler(OnRootPointerCanceled),
            handledEventsToo: true);

        AppSignals.AppUpdateAvailableChanged += OnAppUpdateChanged;
        ApplyUpdateNotice(AppSignals.AppUpdateAvailable);
    }

    private static readonly Microsoft.UI.Xaml.Media.SolidColorBrush ReadyPillBrush =
        new(Windows.UI.Color.FromArgb(0xFF, 0x10, 0x7C, 0x10));

    private static readonly Microsoft.UI.Xaml.Media.SolidColorBrush ReadyPillForeground =
        new(Windows.UI.Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF));

    private void SetMiniPillAccentTheme()
    {
        MiniUpdatePillSurface.ClearValue(Panel.BackgroundProperty);
        MiniUpdatePillDot.ClearValue(Microsoft.UI.Xaml.Shapes.Shape.FillProperty);
        MiniUpdatePillText.ClearValue(TextBlock.ForegroundProperty);
    }

    private void SetMiniPillReadyTheme()
    {
        MiniUpdatePillSurface.Background = ReadyPillBrush;
        MiniUpdatePillDot.Fill = ReadyPillForeground;
        MiniUpdatePillText.Foreground = ReadyPillForeground;
    }

    private void OnAppUpdateChanged(object? sender, AppUpdateNotice? notice)
        => DispatcherQueue.TryEnqueue(() => ApplyUpdateNotice(notice));

    private void ApplyUpdateNotice(AppUpdateNotice? notice)
    {
        if (notice is null)
        {
            MiniUpdatePill.Visibility = Visibility.Collapsed;
            return;
        }

        if (notice.IsReadyToInstall)
        {
            SetMiniPillReadyTheme();
            MiniUpdatePillText.Text = "重启更新";
            ToolTipService.SetToolTip(MiniUpdatePill, $"v{notice.Version} 已下载就绪，点击重启更新");
        }
        else if (notice.DownloadProgress is { } p)
        {
            SetMiniPillAccentTheme();
            MiniUpdatePillText.Text = $"{p * 100:0}%";
            ToolTipService.SetToolTip(MiniUpdatePill, $"正在下载 v{notice.Version}");
        }
        else
        {
            SetMiniPillAccentTheme();
            MiniUpdatePillText.Text = $"v{notice.Version}";
            ToolTipService.SetToolTip(MiniUpdatePill, $"发现新版本 v{notice.Version}，点击更新");
        }

        MiniUpdatePill.Visibility = Visibility.Visible;
    }

    public void DetachSignals()
    {
        AppSignals.AppUpdateAvailableChanged -= OnAppUpdateChanged;
    }

    private void MiniUpdatePill_Click(object sender, RoutedEventArgs e)
        => UpdateRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>拖拽手势开始（位移已超过阈值，进入拖拽）。</summary>
    public event EventHandler? DragGestureStarted;

    /// <summary>拖拽手势移动（鼠标位置变化即触发）。</summary>
    public event EventHandler? DragGestureMoved;

    /// <summary>拖拽手势结束（松开/取消），由宿主决定收起或回弹。</summary>
    public event EventHandler? DragGestureEnded;

    /// <summary>按下后位移超过该阈值才视为拖拽；阈值内的轻点交由控件正常处理（点击）。</summary>
    private const double DragThresholdDip = 8;

    private bool _dragArmed;
    private bool _dragActive;
    private uint? _dragPointerId;
    private Windows.Foundation.Point _pressPoint;

    private void OnRootPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_dragArmed || _dragActive) return;
        if (!e.GetCurrentPoint(RootGrid).Properties.IsLeftButtonPressed) return;
        _dragArmed = true;
        _dragPointerId = e.Pointer.PointerId;
        _pressPoint = e.GetCurrentPoint(RootGrid).Position;
    }

    private void OnRootPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerId != _dragPointerId) return;
        if (_dragActive)
        {
            DragGestureMoved?.Invoke(this, EventArgs.Empty);
            return;
        }
        if (!_dragArmed) return;

        var pos = e.GetCurrentPoint(RootGrid).Position;
        double dx = pos.X - _pressPoint.X;
        double dy = pos.Y - _pressPoint.Y;
        if (Math.Abs(dx) <= DragThresholdDip && Math.Abs(dy) <= DragThresholdDip) return;

        // 位移超阈值：从"轻点"转为"拖拽"，接管指针，后续事件只发给本控件。
        _dragArmed = false;
        _dragActive = true;
        RootGrid.CapturePointer(e.Pointer);
        DragGestureStarted?.Invoke(this, EventArgs.Empty);
        DragGestureMoved?.Invoke(this, EventArgs.Empty);
    }

    private void OnRootPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerId != _dragPointerId) return;
        if (_dragActive)
        {
            _dragActive = false;
            _dragArmed = false;
            _dragPointerId = null;
            RootGrid.ReleasePointerCapture(e.Pointer);
            DragGestureEnded?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            // 未进入拖拽即视为轻点：不接管，让控件（按钮等）正常收到 Click。
            _dragArmed = false;
            _dragPointerId = null;
        }
    }

    private void OnRootPointerCanceled(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerId != _dragPointerId) return;
        bool wasActive = _dragActive;
        _dragActive = false;
        _dragArmed = false;
        _dragPointerId = null;
        if (wasActive) DragGestureEnded?.Invoke(this, EventArgs.Empty);
    }

    public void SetSolidBackground(bool solid)
    {
        SolidBackdrop.Visibility = solid ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>面板每次显示时重新拉取模式与开关状态，保证与主窗口一致。</summary>
    public async Task RefreshOnShowAsync()
    {
        await ViewModel.RefreshOnShowAsync();
        SyncModeBar();
    }

    private void SyncModeBar()
    {
        _modeLoading = true;
        try
        {
            var index = ViewModel.ModeSelector.SelectedIndex;
            ModeRuleButton.IsChecked = index == 0;
            ModeGlobalButton.IsChecked = index == 1;
            ModeDirectButton.IsChecked = index == 2;

            var selector = ViewModel.ModeSelector;
            if (SystemProxySwitch.IsOn != selector.SystemProxyOn)
                SystemProxySwitch.IsOn = selector.SystemProxyOn;
            if (TunSwitch.IsOn != selector.TunOn)
                TunSwitch.IsOn = selector.TunOn;
        }
        finally
        {
            _modeLoading = false;
        }
    }

    private async void ModeButton_Click(object sender, RoutedEventArgs e)
    {
        if (_modeLoading) return;
        if (sender is not ToggleButton button) return;
        if (button.Tag is not string tag || !int.TryParse(tag, out var index)) return;

        if (ViewModel.ModeSelector.SelectedIndex == index)
        {
            SyncModeBar();
            return;
        }

        await ViewModel.SelectModeAsync(index);
        SyncModeBar();
    }

    private void SystemProxy_Toggled(object sender, RoutedEventArgs e)
    {
        if (_modeLoading) return;
        if (sender is not ToggleSwitch toggle) return;
        if (toggle.IsOn == ViewModel.ModeSelector.SystemProxyOn) return;
        _ = ViewModel.SetSystemProxyAsync(toggle.IsOn);
    }

    private void Tun_Toggled(object sender, RoutedEventArgs e)
    {
        if (_modeLoading) return;
        if (sender is not ToggleSwitch toggle) return;
        if (toggle.IsOn == ViewModel.ModeSelector.TunOn) return;
        _ = ViewModel.SetTunAsync(toggle.IsOn);
    }

    private void Node_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ListView list) return;
        if (list.Tag is not MiniProxyGroupViewModel group) return;
        if (list.SelectedItem is not MiniProxyNodeViewModel node) return;

        // 程序化改集合/重推 Selected 时 ListView 会自行触发 SelectionChanged;
        // 这类事件不是用户操作,不能被当成切换节点回写内核。否则重启或刷新订阅后
        // 组会被选到排序后的相邻节点,并被持久化成用户选择。
        if (group.IsSyncingSelection) return;

        if (ReferenceEquals(group.Selected, node)) return;
        var previous = group.Selected;
        group.Selected = node;
        _openNodeFlyout?.Hide();
        _ = ApplyNodeSelectionAsync(group, previous, node);
    }

    private void OpenNodeList_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe) return;
        if (fe.Parent is not FrameworkElement host) return;
        var flyout = FlyoutBase.GetAttachedFlyout(host);
        _openNodeFlyout = flyout;
        flyout?.ShowAt(host);
    }

    private async Task ApplyNodeSelectionAsync(
        MiniProxyGroupViewModel group, MiniProxyNodeViewModel? previous, MiniProxyNodeViewModel node)
    {
        if (!await ViewModel.SelectNodeAsync(group, node))
            group.Selected = previous;   // 切换失败:回滚下拉框,避免显示未生效的选择
    }

    private void TestAll_Click(object sender, RoutedEventArgs e)
        => _ = ViewModel.TestAllGroupsAsync();

    private void OpenFull_Click(object sender, RoutedEventArgs e)
        => OpenFullRequested?.Invoke(this, EventArgs.Empty);

    private void Collapse_Click(object sender, RoutedEventArgs e)
        => CollapseRequested?.Invoke(this, EventArgs.Empty);
}
