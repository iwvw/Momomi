using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Momomi.App.ViewModels;
using Windows.Foundation;
using Windows.System;

namespace Momomi.App.Mini;

public sealed partial class MiniPanelView : UserControl
{
    public MiniPanelViewModel ViewModel { get; }

    public event EventHandler? OpenFullRequested;
    public event EventHandler? UpdateRequested;
    public event EventHandler? CollapseRequested;

    private bool _modeLoading;
    private MiniProxyGroupViewModel? _activeGroup;
    private Storyboard? _viewTransition;
    private RectangleGeometry? _nodeHostClip;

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

        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MiniPanelViewModel.HasGroups) && !ViewModel.HasGroups)
            {
                CloseGroupDetail(animate: false);
            }
        };

        NodeHostGrid.SizeChanged += (_, e) =>
        {
            _nodeHostClip ??= new RectangleGeometry();
            _nodeHostClip.Rect = new Rect(0, 0, e.NewSize.Width, e.NewSize.Height);
            NodeHostGrid.Clip = _nodeHostClip;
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

        RootGrid.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Escape && _activeGroup is not null)
            {
                if (!string.IsNullOrEmpty(DetailSearchBox.Text))
                {
                    DetailSearchBox.Text = "";
                    e.Handled = true;
                    return;
                }
                CloseGroupDetail();
                e.Handled = true;
            }
        };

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
        CloseGroupDetail(animate: false);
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
        if (_activeGroup is not null && !ViewModel.Groups.Contains(_activeGroup))
        {
            CloseGroupDetail();
        }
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
            SystemProxyButton.IsChecked = selector.SystemProxyOn;
            TunButton.IsChecked = selector.TunOn;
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

    private void SystemProxyButton_Click(object sender, RoutedEventArgs e)
    {
        if (_modeLoading) return;
        if (sender is not ToggleButton button) return;
        bool target = button.IsChecked == true;
        if (target == ViewModel.ModeSelector.SystemProxyOn) return;
        _ = ViewModel.SetSystemProxyAsync(target);
    }

    private void TunButton_Click(object sender, RoutedEventArgs e)
    {
        if (_modeLoading) return;
        if (sender is not ToggleButton button) return;
        bool target = button.IsChecked == true;
        if (target == ViewModel.ModeSelector.TunOn) return;
        _ = ViewModel.SetTunAsync(target);
    }

    // ---- 同面板内联钻取（策略组列表 <-> 节点详情列表）----

    private void GroupCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: MiniProxyGroupViewModel group }) return;
        OpenGroupDetail(group);
    }

    private void OpenGroupDetail(MiniProxyGroupViewModel group)
    {
        StopViewTransition();

        if (_activeGroup is not null)
        {
            _activeGroup.PropertyChanged -= OnActiveGroupPropertyChanged;
        }

        _activeGroup = group;
        _activeGroup.PropertyChanged += OnActiveGroupPropertyChanged;

        DetailGroupName.NameText = group.Name;
        SyncActiveGroupHeader();
        DetailSearchBox.Text = "";
        DetailSearchBox.Visibility = group.Nodes.Count > 8 ? Visibility.Visible : Visibility.Collapsed;
        DetailNodesList.ItemsSource = group.Nodes;

        NodeDetailView.Visibility = Visibility.Visible;
        NodeDetailView.Opacity = 0;
        DetailTranslate.X = 28;

        if (group.Selected is { } sel)
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (DetailNodesList.ContainerFromItem(sel) is FrameworkElement item)
                {
                    item.StartBringIntoView();
                }
            });
        }
        else
        {
            DetailNodesScroll.ChangeView(null, 0, null, disableAnimation: true);
        }

        PlayDrillAnimation(enteringDetail: true);
    }

    private void CloseGroupDetail(bool animate = true)
    {
        StopViewTransition();

        if (_activeGroup is not null)
        {
            _activeGroup.PropertyChanged -= OnActiveGroupPropertyChanged;
            _activeGroup = null;
        }

        if (!animate || NodeDetailView.Visibility != Visibility.Visible)
        {
            DetailNodesList.ItemsSource = null;
            NodeDetailView.Visibility = Visibility.Collapsed;
            NodeDetailView.Opacity = 1;
            DetailTranslate.X = 0;
            GroupsListView.Visibility = Visibility.Visible;
            GroupsListView.Opacity = 1;
            GroupsTranslate.X = 0;
            return;
        }

        GroupsListView.Visibility = Visibility.Visible;
        GroupsListView.Opacity = 0;
        GroupsTranslate.X = -20;

        PlayDrillAnimation(enteringDetail: false);
    }

    private void StopViewTransition()
    {
        if (_viewTransition is null) return;
        _viewTransition.Stop();
        _viewTransition = null;
    }

    private void PlayDrillAnimation(bool enteringDetail)
    {
        var sb = new Storyboard();
        var easeOut = new CubicEase { EasingMode = EasingMode.EaseOut };
        var inDuration = new Duration(TimeSpan.FromMilliseconds(200));
        var outDuration = new Duration(TimeSpan.FromMilliseconds(130));

        if (enteringDetail)
        {
            AddDoubleAnim(sb, GroupsListView, "Opacity", GroupsListView.Opacity, 0, outDuration, easeOut);
            AddDoubleAnim(sb, GroupsTranslate, "X", GroupsTranslate.X, -20, outDuration, easeOut);
            AddDoubleAnim(sb, NodeDetailView, "Opacity", 0, 1, inDuration, easeOut);
            AddDoubleAnim(sb, DetailTranslate, "X", 28, 0, inDuration, easeOut);

            sb.Completed += (_, _) =>
            {
                if (!ReferenceEquals(_viewTransition, sb)) return;
                GroupsListView.Visibility = Visibility.Collapsed;
                GroupsListView.Opacity = 1;
                GroupsTranslate.X = 0;
                NodeDetailView.Opacity = 1;
                DetailTranslate.X = 0;
                _viewTransition = null;
            };
        }
        else
        {
            AddDoubleAnim(sb, NodeDetailView, "Opacity", NodeDetailView.Opacity, 0, outDuration, easeOut);
            AddDoubleAnim(sb, DetailTranslate, "X", DetailTranslate.X, 24, outDuration, easeOut);
            AddDoubleAnim(sb, GroupsListView, "Opacity", 0, 1, inDuration, easeOut);
            AddDoubleAnim(sb, GroupsTranslate, "X", -20, 0, inDuration, easeOut);

            sb.Completed += (_, _) =>
            {
                if (!ReferenceEquals(_viewTransition, sb)) return;
                NodeDetailView.Visibility = Visibility.Collapsed;
                DetailNodesList.ItemsSource = null;
                NodeDetailView.Opacity = 1;
                DetailTranslate.X = 0;
                GroupsListView.Opacity = 1;
                GroupsTranslate.X = 0;
                _viewTransition = null;
            };
        }

        _viewTransition = sb;
        sb.Begin();
    }

    private static void AddDoubleAnim(
        Storyboard sb,
        DependencyObject target,
        string property,
        double from,
        double to,
        Duration duration,
        EasingFunctionBase easing)
    {
        var anim = new DoubleAnimation
        {
            From = from,
            To = to,
            Duration = duration,
            EasingFunction = easing,
        };
        Storyboard.SetTarget(anim, target);
        Storyboard.SetTargetProperty(anim, property);
        sb.Children.Add(anim);
    }

    private void OnActiveGroupPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MiniProxyGroupViewModel.IsTesting)
            or nameof(MiniProxyGroupViewModel.NodeCountText))
        {
            DispatcherQueue.TryEnqueue(SyncActiveGroupHeader);
        }
    }

    private void SyncActiveGroupHeader()
    {
        if (_activeGroup is null) return;
        DetailGroupSubtitle.Text = _activeGroup.NodeCountText;
        bool testing = _activeGroup.IsTesting;
        DetailTestRing.IsActive = testing;
        DetailTestRing.Visibility = testing ? Visibility.Visible : Visibility.Collapsed;
        DetailTestButton.Visibility = testing ? Visibility.Collapsed : Visibility.Visible;
    }

    private void DetailSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_activeGroup is null) return;
        var q = DetailSearchBox.Text?.Trim() ?? "";
        DetailNodesList.ItemsSource = q.Length == 0
            ? _activeGroup.Nodes
            : _activeGroup.Nodes.Where(n => n.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private void BackToGroups_Click(object sender, RoutedEventArgs e)
        => CloseGroupDetail();

    private void TestActiveGroup_Click(object sender, RoutedEventArgs e)
    {
        if (_activeGroup is { } group)
        {
            _ = ViewModel.TestGroupAsync(group);
        }
    }

    private void NodeItem_Click(object sender, RoutedEventArgs e)
    {
        if (_activeGroup is not { } group) return;
        if (sender is not FrameworkElement { Tag: MiniProxyNodeViewModel node }) return;
        if (ReferenceEquals(group.Selected, node)) return;

        var previous = group.Selected;
        group.Selected = node;
        _ = ApplyNodeSelectionAsync(group, previous, node);
    }

    private async Task ApplyNodeSelectionAsync(
        MiniProxyGroupViewModel group, MiniProxyNodeViewModel? previous, MiniProxyNodeViewModel node)
    {
        if (!await ViewModel.SelectNodeAsync(group, node))
            group.Selected = previous;   // 切换失败：回滚选中态，避免显示未生效的选择
    }

    private void TestAll_Click(object sender, RoutedEventArgs e)
        => _ = ViewModel.TestAllGroupsAsync();

    private void OpenFull_Click(object sender, RoutedEventArgs e)
        => OpenFullRequested?.Invoke(this, EventArgs.Empty);

    private void Collapse_Click(object sender, RoutedEventArgs e)
        => CollapseRequested?.Invoke(this, EventArgs.Empty);
}
