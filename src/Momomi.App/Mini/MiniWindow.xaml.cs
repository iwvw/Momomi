using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Momomi.Core.Services;
using WinRT.Interop;

namespace Momomi.App.Mini;

public sealed partial class MiniWindow : Window
{
    private const int DesignWidth = 380;
    private const int DesignHeight = 540;
    private const int MarginRight = 12;
    private const int MarginBottom = 12;

    /// <summary>
    /// 展开/收起时长。
    ///
    /// 260ms 是能看清整段位移的长度：180ms 在 200Hz 屏上只有十几帧，
    /// 眼睛跟不上，观感就是"闪一下出现"。再长（300ms 以上）连续点几次
    /// 会觉得拖沓，因为每次都得等动画跑完才有完整反馈。
    ///
    /// 收起比展开略快：收起时用户已经做出了"关掉"的决定，
    /// 拖太久会让人想再点一次。
    /// </summary>
    private const int ShowDurationMs = 260;
    private const int HideDurationMs = 220;
    private const int ResizeDurationMs = 240;
    private const int SnapBackDurationMs = 160;
    private const int DismissDurationMs = 220;

    private readonly IntPtr _hwnd;
    private readonly AppWindow _appWindow;
    private readonly WindowSlider _slider;
    private readonly DispatcherTimer _statsTimer;
    private bool _forceClose;

    /// <summary>目标状态：true = 应该展开，false = 应该收起。</summary>
    private bool _wantVisible;

    /// <summary>窗口当前是否真的在屏幕上（含动画中）。</summary>
    private bool _windowShown;

    private Windows.Graphics.RectInt32 _targetRect;

    // 首帧就绪门控：Show() 之后等 XAML/DWM 真正提交完首帧再开滑，
    // 吸收冷启动或长时间静止后缺页/交换链唤醒的延迟，防止动画前段被吃掉变成跳变。
    private int _showGeneration;
    private EventHandler<object>? _pendingFirstFrame;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _firstFrameFallback;

    /// <summary>展开或收起动画完全落位后触发，供宿主延后刷新托盘菜单状态。</summary>
    public event EventHandler? VisibilitySettled;

    // ---- 鼠标离开后自动收起 ----
    //
    // 只在「鼠标已经移出面板」时计时：鼠标停在面板上时不收起，否则用户正在选节点
    // 会被打断。移到面板外才开始倒计时，移回来立即取消。
    private DispatcherTimer? _autoHideTimer;
    private int _autoHideSeconds;
    private bool _pointerInside;

    public MiniWindow()
    {
        InitializeComponent();

        Title = "Momomi";
        _hwnd = WindowNative.GetWindowHandle(this);
        _appWindow = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(_hwnd));
        _slider = new WindowSlider(_hwnd, DispatcherQueue);

        var presenter = OverlappedPresenter.Create();
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        _appWindow.SetPresenter(presenter);
        _appWindow.IsShownInSwitchers = false;

        WindowChrome.SetToolWindow(_hwnd);
        WindowChrome.SetRoundCorner(_hwnd);
        WindowChrome.RemoveNonClientFrame(_hwnd);
        WindowChrome.SetTopmost(_hwnd);

        // 初始位置只用于创建窗口，真正呼出时会按托盘图标所在屏幕重算。
        _targetRect = DpiLayout.ComputeBottomRight(
            _appWindow, DesignWidth, DesignHeight, MarginRight, MarginBottom,
            DpiLayout.MonitorForTrayTaskbar());
        _appWindow.MoveAndResize(_targetRect);

        // 窗口创建后默认可见：立即移到屏幕外并隐藏，避免预热/首次构造时闪出。
        _appWindow.MoveAndResize(SlideMath.Hidden(_targetRect, SlideDirection.BottomUp));
        _appWindow.Hide();

        _appWindow.Closing += OnClosing;

        Panel.OpenFullRequested += (_, _) => OpenFullPanel();
        Panel.UpdateRequested += (_, _) => OnUpdateRequested();
        Panel.CollapseRequested += (_, _) => Hide();
        Panel.DragGestureStarted += (_, _) => OnDragStarted();
        Panel.DragGestureMoved += (_, _) => OnDragMoved();
        Panel.DragGestureEnded += (_, _) => OnDragEnded();

        _statsTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _statsTimer.Tick += async (_, _) =>
        {
            // 面板不可见时不要轮询：既浪费网络请求，也会让工作集反复被碰回来。
            if (!_wantVisible) return;
            await Panel.ViewModel.LoadAsync();
        };

        // 鼠标进出面板：用于「离开后自动收起」的计时。
        // 用隧道事件在根元素上监听，子控件（ComboBox 弹出层等）不会漏掉。
        Panel.PointerEntered += (_, _) => OnPointerEntered();
        Panel.PointerExited += (_, _) => OnPointerExited();

        _preloadTask = InitializeAsync();
    }

    /// <summary>构造时启动的预加载任务；预热要等它完成后再离屏渲染。</summary>
    private Task? _preloadTask;

    private void OnPointerEntered()
    {
        _pointerInside = true;
        _autoHideTimer?.Stop();
    }

    private void OnPointerExited()
    {
        _pointerInside = false;
        RestartAutoHideTimer();
    }

    /// <summary>
    /// 是否有弹出层正在显示（ComboBox 下拉、Flyout 等）。
    ///
    /// 鼠标移进 Popup 时 Panel 会收到 PointerExited，但用户其实还在操作面板。
    /// 不做这个判断的话，点开节点下拉框选节点时面板会被自动收起。
    /// </summary>
    private bool IsPopupOpen()
    {
        try
        {
            return Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(Panel.XamlRoot).Count > 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 设置「鼠标离开后自动收起」的秒数。0 表示关闭。
    /// 由设置页在用户改动后调用，立即生效，不需要重启。
    /// </summary>
    public void SetAutoHideSeconds(int seconds)
    {
        _autoHideSeconds = Math.Max(0, seconds);
        _autoHideTimer?.Stop();
        RestartAutoHideTimer();
    }

    private void RestartAutoHideTimer()
    {
        if (_autoHideSeconds <= 0) return;
        if (!_wantVisible) return;

        // 鼠标还在面板里，不计时。
        if (_pointerInside) return;

        if (_autoHideTimer is null)
        {
            _autoHideTimer = new DispatcherTimer();
            _autoHideTimer.Tick += OnAutoHideTick;
        }

        _autoHideTimer.Stop();
        _autoHideTimer.Interval = TimeSpan.FromSeconds(_autoHideSeconds);
        _autoHideTimer.Start();
    }

    private void OnAutoHideTick(object? sender, object e)
    {
        _autoHideTimer?.Stop();

        // 倒计时期间鼠标又回来了：不收起。
        if (_pointerInside) return;
        if (!_wantVisible) return;

        // 用户正在下拉框里选节点：等他选完再算。
        if (IsPopupOpen())
        {
            RestartAutoHideTimer();
            return;
        }

        Hide();
    }

    private async Task InitializeAsync()
    {
        try
        {
            ApplyBackdropStyle(await ReadBackdropStyleAsync());
            SetAutoHideSeconds(await ReadAutoHideSecondsAsync());
            // 预热期就把模式/开关/订阅/代理组拉齐并完成一次布局：首次滑入时面板已是
            // 完整内容，而不是滑完再"长"出来，也不会有构建列表的排版压在动画上。
            await Panel.RefreshOnShowAsync();
            Panel.UpdateLayout();
        }
        catch (Exception ex)
        {
            global::Momomi.App.App.WriteLog($"迷你面板预加载失败：{ex}");
        }
    }

    /// <summary>读取「鼠标离开后自动收起」的秒数，0 表示关闭。</summary>
    private static async Task<int> ReadAutoHideSecondsAsync()
    {
        try
        {
            var v = await global::Momomi.App.AppHost.Host.Settings
                .GetIntAsync("ui.miniAutoHideSeconds", 0);
            return v is < 0 or > 3600 ? 0 : v;
        }
        catch
        {
            return 0;
        }
    }

    private static async Task<int> ReadBackdropStyleAsync()
    {
        try
        {
            return await global::Momomi.App.AppHost.Host.Settings.GetIntAsync("ui.backdropStyle", 0);
        }
        catch
        {
            return 0;
        }
    }

    public void ApplyTheme(string theme)
    {
        Panel.RequestedTheme = theme switch
        {
            "dark" => ElementTheme.Dark,
            "light" => ElementTheme.Light,
            _ => ElementTheme.Default,
        };
    }

    /// <summary>背景材质：0=亚克力(透出下方窗口)，1=Mica，2=纯色。与主窗口保持一致。</summary>
    public void ApplyBackdropStyle(int style)
    {
        try
        {
            switch (style)
            {
                case 1 when MicaController.IsSupported():
                    SetBackdrop(new MicaBackdrop { Kind = MicaKind.Base });
                    Panel.SetSolidBackground(false);
                    break;
                case 2:
                    SetBackdrop(null);
                    Panel.SetSolidBackground(true);
                    break;
                default:
                    if (global::Microsoft.UI.Composition.SystemBackdrops.DesktopAcrylicController.IsSupported())
                    {
                        SetBackdrop(new global::Microsoft.UI.Xaml.Media.DesktopAcrylicBackdrop());
                        Panel.SetSolidBackground(false);
                    }
                    else if (MicaController.IsSupported())
                    {
                        SetBackdrop(new MicaBackdrop { Kind = MicaKind.Base });
                        Panel.SetSolidBackground(false);
                    }
                    else
                    {
                        SetBackdrop(null);
                        Panel.SetSolidBackground(true);
                    }
                    break;
            }
        }
        catch
        {
        }
    }

    /// <summary>
    /// 替换背景材质并释放旧实例，避免切换材质时泄漏控制器。
    ///
    /// 与主窗口同理：Window.SystemBackdrop 赋值时框架会内部订阅
    /// Content.ActualThemeChanged，Content 未就绪时会 E_INVALIDARG → RoFailFast
    /// （0xc000027b，托管侧接不到）。所以先确认 Panel 已加载再赋值。
    /// </summary>
    private void SetBackdrop(SystemBackdrop? next)
    {
        if (!Panel.IsLoaded)
        {
            // 面板还没 Loaded：记下目标材质，Loaded 后补上（MiniWindow.InitializeAsync
            // 是在构造后异步跑的，正常会先走到这里）。
            _pendingBackdrop = next;
            _hasPendingBackdrop = true;
            if (!_backdropHookInstalled)
            {
                _backdropHookInstalled = true;
                void OnPanelLoaded(object? sender, RoutedEventArgs e)
                {
                    Panel.Loaded -= OnPanelLoaded;
                    _backdropHookInstalled = false;
                    if (!_hasPendingBackdrop) return;
                    var pending = _pendingBackdrop;
                    _pendingBackdrop = null;
                    _hasPendingBackdrop = false;
                    ApplyBackdropNow(pending);
                }
                Panel.Loaded += OnPanelLoaded;
            }
            return;
        }

        ApplyBackdropNow(next);
    }

    private bool _backdropHookInstalled;
    private bool _hasPendingBackdrop;
    private SystemBackdrop? _pendingBackdrop;

    private void ApplyBackdropNow(SystemBackdrop? next)
    {
        var previous = SystemBackdrop;
        try
        {
            SystemBackdrop = next;
        }
        catch (Exception ex)
        {
            global::Momomi.App.App.WriteLog($"迷你面板设置背景材质失败：{ex}");
            return;
        }

        if (!ReferenceEquals(previous, next) && previous is IDisposable disposable)
        {
            try
            {
                disposable.Dispose();
            }
            catch
            {
            }
        }
    }

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_forceClose) return;
        args.Cancel = true;
        Hide();
    }

    public void ForceClose()
    {
        _forceClose = true;
        CancelPendingFirstFrame();
        _statsTimer.Stop();
        // 定时器不停的话，窗口销毁后它仍会触发，调用 Hide() 操作已关闭的窗口。
        _autoHideTimer?.Stop();

        // 窗口即将销毁，必须摘掉活动标记：
        // 如果它是在显示状态下被销毁的（退出程序、渲染出错后重建），
        // 标记就会永远留着，导致工作集回收彻底失效。
        WorkingSetTrimmer.EndActivity(ActivitySources.MiniWindow);

        Panel.DetachSignals();
        Panel.ViewModel.Dispose();
        _slider.Dispose();
        // 解挂子类化，避免窗口销毁后仍留着指向托管委托的原生入口。
        try { WindowChrome.RemoveSubclass(_hwnd); } catch { }
        Close();
    }

    public bool IsVisible => _wantVisible;

    /// <summary>
    /// 预热：等预加载完成后再离屏渲染一帧。
    ///
    /// 必须排在预加载之后：预加载把代理组填进列表，预热那一帧才会连节点名一起
    /// 光栅化进字形缓存。反过来先预热则渲染的是一棵空树，首次滑入时节点名仍要现排。
    /// </summary>
    public async Task WarmUpAfterPreloadAsync()
    {
        if (_preloadTask is not null)
        {
            try { await _preloadTask.ConfigureAwait(true); } catch { }
        }

        if (_windowShown || _forceClose) return;
        try { WarmUp(); } catch { }
    }

    /// <summary>
    /// 预热：在屏幕外把面板渲染一帧，让 D3D 管线、字形缓存、
    /// 材质采样都提前建好。
    ///
    /// 工作集被回收后第一次展开会明显卡一下——那不是代码慢，
    /// 而是几十兆原生页要重新从页文件读回来，加上首帧要建交换链、
    /// 编译着色器、光栅化全部字形。在"用户还没点"的空闲时刻
    /// 先付这笔代价，展开时就是热的。
    ///
    /// 摆到工作区外而不是 Hide：隐藏状态的窗口不提交帧，
    /// XAML 也就不会真正生成渲染目标和字形缓存，预热等于没做。
    /// </summary>
    public void WarmUp()
    {
        if (_windowShown || _forceClose) return;

        var restore = _targetRect;
        try
        {
            var offscreen = _targetRect;
            offscreen.X = -32000;
            offscreen.Y = -32000;

            // 记录当前前台窗口：预热会 Show 一个窗口，万一系统把它激活了，
            // 用户正在打字的窗口就会失焦。这里事后还原。
            var foreground = WindowChrome.GetForegroundWindow();

            _appWindow.MoveAndResize(offscreen);
            _appWindow.Show(false);

            if (foreground != IntPtr.Zero && WindowChrome.GetForegroundWindow() == _hwnd)
                WindowChrome.SetForegroundWindow(foreground);

            Panel.UpdateLayout();

            _ = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (_windowShown || _forceClose) return;

                _appWindow.Hide();
                _appWindow.MoveAndResize(_targetRect);

                // 预热也会让窗口真正渲染一帧，但它是「屏幕外的一次性渲染」，
                // 不是用户打开的面板。必须把活动标记摘掉，
                // 否则 IsUiActive 会永远为 true，主窗口隐藏时的工作集回收
                // 会被 CompactAndTrim 里的判断整个跳过。
                WorkingSetTrimmer.EndActivity(ActivitySources.MiniWindow);

                global::Momomi.App.App.WriteLog("迷你面板预热完成");
            });
        }
        catch (Exception ex)
        {
            // 异常时窗口可能还停在 -32000。那个坐标离哪块屏最近就归哪块屏，
            // 之后再按窗口位置解析锚点就会永久锁定在错误的屏上。
            // 这里立刻挪回安全位置，不让它污染后续定位。
            try
            {
                _appWindow.Hide();
                _appWindow.MoveAndResize(restore);
            }
            catch
            {
            }
            global::Momomi.App.App.WriteLog($"迷你面板预热失败：{ex}");
        }
    }

    public void ToggleVisible() => ToggleVisible(DpiLayout.MonitorForAnchor(_appWindow));

    /// <summary>
    /// 切换显示。显示时按 <paramref name="monitor"/> 指定的屏幕定位。
    ///
    /// 只翻转"意图"，实际动作由 <see cref="ApplyIntent"/> 落地。
    /// 动画跑到一半也照样翻转——反向由 <see cref="WindowSlider"/>
    /// 从窗口真实位置接着走，所以连点不会丢，也不会跳。
    /// </summary>
    public void ToggleVisible(IntPtr monitor)
    {
        _wantVisible = !_wantVisible;
        ApplyIntent(monitor);
    }

    /// <summary>
    /// 重算迷你面板的右下角位置。
    /// </summary>
    /// <param name="monitor">
    /// 目标显示器。呼出时传托盘图标所在屏幕，收起时传 IntPtr.Zero（跟随窗口自身）。
    /// </param>
    private void UpdateTargetRect(IntPtr monitor)
    {
        _targetRect = DpiLayout.ComputeBottomRight(
            _appWindow, DesignWidth, DesignHeight, MarginRight, MarginBottom, monitor);
    }

    /// <summary>
    /// 呼出专用：按用户交互点重算落点。
    ///
    /// 不能用窗口当前位置当锚点：预热会把窗口临时挪到 -32000 做离屏渲染，
    /// 那个坐标离哪块屏最近就归哪块屏（副屏在主屏左侧或上方时就是副屏），
    /// 一旦拿它当锚点，落点会被固化并自我强化——用户点主屏托盘，面板却一直在副屏。
    /// </summary>
    private void UpdateTargetRectFromAnchor(IntPtr monitor)
    {
        if (monitor == IntPtr.Zero) monitor = DpiLayout.MonitorForAnchor(_appWindow);
        UpdateTargetRect(monitor);
    }

    public void Show() => Show(DpiLayout.MonitorForAnchor(_appWindow));

    /// <summary>
    /// 显示面板。<paramref name="monitor"/> 为目标显示器（托盘图标所在屏幕）。
    /// </summary>
    public void Show(IntPtr monitor)
    {
        _wantVisible = true;
        ApplyIntent(monitor);
    }

    public void Hide()
    {
        _wantVisible = false;
        ApplyIntent(IntPtr.Zero);
    }

    /// <summary>
    /// 按当前意图推进到目标状态。
    ///
    /// 无论窗口此刻在做什么（静止、正在展开、正在收起），
    /// 都从它<b>真实</b>所在的位置继续，因此反向点击是平滑折返，
    /// 不会先跳到某个中间点再开始。
    /// </summary>
    private void ApplyIntent(IntPtr monitor)
    {
        if (_forceClose) return;

        if (_wantVisible)
        {
            if (_windowShown) AnimateToShown(monitor);
            else ShowFromHidden(monitor);
        }
        else
        {
            if (_windowShown) AnimateToHidden();
        }
    }

    /// <summary>
    /// 从隐藏状态展开。
    ///
    /// 关键在于<b>点击路径上不做重活</b>：网络加载（模式、开关、订阅、代理列表）
    /// 全部排到动画之后，否则冷页换入与网络突发会叠加在动画起步上。
    /// </summary>
    private void ShowFromHidden(IntPtr monitor)
    {
        // 每次呼出都当作鼠标不在面板上：计时从「显示完成」开始，
        // 用户把鼠标移进来时 PointerEntered 会立刻取消。
        _pointerInside = false;
        _autoHideTimer?.Stop();

        // 马上要开始渲染动画，登记活动来源，避免这时被清工作集。
        WorkingSetTrimmer.BeginActivity(ActivitySources.MiniWindow);

        // 每次呼出都重新定位：托盘图标可能已经换到另一块屏幕（改缩放后同样需要）。
        // 必须按交互点算，不能按窗口当前位置——预热把窗口挪到过 -32000。
        UpdateTargetRectFromAnchor(monitor);

        // 先按隐藏位置摆好再显示：否则会先在目标位置闪一帧，
        // 再开始动画，看起来像"闪一下才滑进来"。
        _appWindow.MoveAndResize(SlideMath.Hidden(_targetRect, SlideDirection.BottomUp));

        _appWindow.Show();
        _windowShown = true;

        WindowChrome.BringToForeground(_hwnd);
        // 必须最后插到任务栏下方：任务栏遮住窗口，滑动时才有"从任务栏后钻出"的观感。
        WindowChrome.PlaceBelowTaskbar(_hwnd);

        // 等 XAML/DWM 完成首帧提交再启动滑动计时：冷启动或长时间静止后
        // Show() 可能触发缺页、D3D 交换链唤醒、亚克力首帧采样（50-200ms），
        // 立刻起表会让这段耗时直接吃掉 EaseOut 前段，表现为一卡一卡或瞬移。
        StartSlideAfterFirstFrame();

        _statsTimer.Start();
    }

    private void StartSlideAfterFirstFrame()
    {
        CancelPendingFirstFrame();
        var gen = ++_showGeneration;

        void BeginSlide()
        {
            if (gen != _showGeneration || _forceClose || !_wantVisible || !_windowShown) return;
            CancelPendingFirstFrame();
            WindowChrome.PlaceBelowTaskbar(_hwnd);
            _slider.Animate(_targetRect, 255, 255, AnimationSettings.Scale(ShowDurationMs), SlideEasing.EaseOut, OnShownSettled);
        }

        _pendingFirstFrame = (_, _) => BeginSlide();
        CompositionTarget.Rendering += _pendingFirstFrame;

        // 兜底定时器：极端情况（窗口被遮挡/锁屏）Rendering 未按时触发时仍保证滑出。
        _firstFrameFallback ??= CreateFirstFrameFallback();
        _firstFrameFallback.Stop();
        _firstFrameFallback.Interval = TimeSpan.FromMilliseconds(120);
        _firstFrameFallback.Start();
    }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer CreateFirstFrameFallback()
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (_pendingFirstFrame is null) return;
            if (_forceClose || !_wantVisible || !_windowShown)
            {
                CancelPendingFirstFrame();
                return;
            }

            CancelPendingFirstFrame();
            WindowChrome.PlaceBelowTaskbar(_hwnd);
            _slider.Animate(_targetRect, 255, 255, AnimationSettings.Scale(ShowDurationMs), SlideEasing.EaseOut, OnShownSettled);
        };
        return timer;
    }

    private void CancelPendingFirstFrame()
    {
        _showGeneration++;
        if (_pendingFirstFrame is not null)
        {
            CompositionTarget.Rendering -= _pendingFirstFrame;
            _pendingFirstFrame = null;
        }
        _firstFrameFallback?.Stop();
    }

    /// <summary>已经在屏幕上（可能正在收起）：直接反向滑回去。</summary>
    private void AnimateToShown(IntPtr monitor)
    {
        CancelPendingFirstFrame();
        WorkingSetTrimmer.BeginActivity(ActivitySources.MiniWindow);

        // 反向时重新定位：托盘图标可能在另一块屏幕上。
        // 不管调用方有没有传锚点都要算：面板正在收起时窗口已经往屏幕外滑，
        // 按窗口位置解析会落到错误的屏。
        UpdateTargetRectFromAnchor(monitor);

        WindowChrome.PlaceBelowTaskbar(_hwnd);
        _slider.Animate(_targetRect, 255, 255, AnimationSettings.Scale(ShowDurationMs), SlideEasing.EaseOut, OnShownSettled);
        _statsTimer.Start();
    }

    private void OnShownSettled()
    {
        if (!_wantVisible) return;

        // 滑出动画结束后再拉取模式/开关/订阅/代理：避免冷页换入与网络加载突发
        // 叠加在动画起步上造成卡顿。
        _ = Panel.RefreshOnShowAsync();

        // 动画期间鼠标可能在面板外，此时才开始计时；在面板内则等它离开。
        // 不直接读 IsPointerOver：MiniPanelView 是 UserControl，该属性在
        // WinUI 的 UserControl 上不可靠（构造后常为 false），交给 Pointer 事件驱动。
        RestartAutoHideTimer();
        VisibilitySettled?.Invoke(this, EventArgs.Empty);
    }

    private void AnimateToHidden()
    {
        CancelPendingFirstFrame();
        _statsTimer.Stop();
        _autoHideTimer?.Stop();

        // 收起跟随窗口自身所在屏幕：此时光标可能已经移走，动画不该跨屏跳。
        UpdateTargetRect(IntPtr.Zero);

        // 收起前把窗口插回任务栏下方：向下滑时被任务栏遮住，
        // 产生"从任务栏后藏入"的观感（与拖拽收起一致）。
        WindowChrome.PlaceBelowTaskbar(_hwnd);

        _slider.Animate(SlideMath.Hidden(_targetRect, SlideDirection.BottomUp),
            255, 255, AnimationSettings.Scale(HideDurationMs), SlideEasing.EaseIn, OnHiddenSettled);
    }

    private void OnHiddenSettled()
    {
        if (_wantVisible) return;

        _appWindow.Hide();
        _windowShown = false;
        _appWindow.MoveAndResize(_targetRect);

        // 面板已收起、不再渲染,摘掉活动标记。
        //
        // 迷你面板就是托盘入口:收起往往只是临时看一眼、几秒后又要打开。
        // 清掉它的热页正是「每次唤起都卡」的来源,只要托盘入口存活,
        // WorkingSetTrimmer 整体不回收工作集,这里也就不再安排回收。
        WorkingSetTrimmer.EndActivity(ActivitySources.MiniWindow);
        VisibilitySettled?.Invoke(this, EventArgs.Empty);
    }

    private void OpenFullPanel()
    {
        Hide();
        global::Momomi.App.App.Main?.ShowAndActivate();
    }

    private void OnUpdateRequested()
    {
        var notice = ViewModels.AppSignals.AppUpdateAvailable;
        if (notice is null) return;

        Hide();
        if (notice.IsReadyToInstall)
        {
            global::Momomi.App.App.Main?.ExitForUpdate();
            return;
        }

        var main = global::Momomi.App.App.Main;
        if (main is null) return;
        main.ShowAndActivate();
        _ = main.ShowUpdateDialogAsync();
    }

    // ---- 下拉关闭手势：按住空白处往下拖，跟手移动；超阈值下滑收起并关闭，否则回弹 ----

    private const double DragDismissThresholdRatio = 0.28;

    private bool _dragging;
    private Windows.Graphics.RectInt32 _dragStartRect;
    private int _dragStartCursorY;

    private void OnDragStarted()
    {
        if (!_windowShown) return;
        CancelPendingFirstFrame();
        _slider.Cancel();
        // 拖拽全程让任务栏盖住窗口：插到任务栏在 topmost 组内的正下方，避免盖在任务栏上方。
        WindowChrome.PlaceBelowTaskbar(_hwnd);
        _dragging = true;
        _dragStartRect = DpiLayout.GetCurrentRect(_hwnd);
        GetCursorPos(out var p);
        _dragStartCursorY = p.Y;
    }

    private void OnDragMoved()
    {
        if (!_dragging) return;
        GetCursorPos(out var p);
        var dy = p.Y - _dragStartCursorY;
        // 跟手：窗口随鼠标移动；钳制在起始位置之下，避免拖出屏幕顶部（可往回拖到原位取消）。
        var y = Math.Max(_dragStartRect.Y, _dragStartRect.Y + dy);
        _appWindow.MoveAndResize(new Windows.Graphics.RectInt32(
            _dragStartRect.X, y, _dragStartRect.Width, _dragStartRect.Height));
    }

    private void OnDragEnded()
    {
        if (!_dragging) return;
        _dragging = false;
        GetCursorPos(out var p);
        var dy = p.Y - _dragStartCursorY;
        var current = DpiLayout.GetCurrentRect(_hwnd);

        if (dy >= _dragStartRect.Height * DragDismissThresholdRatio)
            DismissFromDrag(current);
        else
            SnapBackFromDrag(current);
    }

    /// <summary>拖拽收起（下滑到底后隐藏复用，不再销毁重建窗口，避免下次呼出重新冷启动）。</summary>
    private void DismissFromDrag(Windows.Graphics.RectInt32 current)
    {
        CancelPendingFirstFrame();
        _statsTimer.Stop();
        _autoHideTimer?.Stop();
        _wantVisible = false;

        // 下滑前把窗口插到任务栏下层，与自然收起一致：被任务栏遮住、从底部藏入。
        WindowChrome.PlaceBelowTaskbar(_hwnd);
        var hidden = SlideMath.Hidden(current, SlideDirection.BottomUp);
        _slider.Animate(hidden, 255, 255, AnimationSettings.Scale(DismissDurationMs), SlideEasing.EaseIn, OnHiddenSettled);
    }

    /// <summary>未过阈值：平滑弹回右下角原位（不关闭）。</summary>
    private void SnapBackFromDrag(Windows.Graphics.RectInt32 current)
    {
        _wantVisible = true;
        _slider.Animate(_targetRect, 255, 255, AnimationSettings.Scale(SnapBackDurationMs), SlideEasing.EaseOut, OnShownSettled);
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);
}
