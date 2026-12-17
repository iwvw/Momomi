using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Momomi.App.Services;
using Momomi.Core.Services;

namespace Momomi.App.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly MomomiHost _host;
    private bool _loading;
    private bool _applyingSwitch;

    [ObservableProperty]
    public partial bool AutoStartCore { get; set; }

    [ObservableProperty]
    public partial bool StartupWithWindows { get; set; }

    [ObservableProperty]
    public partial bool SystemProxyEnabled { get; set; }

    [ObservableProperty]
    public partial string SystemProxyMode { get; set; } = "manual";

    [ObservableProperty]
    public partial bool TunEnabled { get; set; }

    [ObservableProperty]
    public partial string Theme { get; set; } = "default";

    [ObservableProperty]
    public partial int NavigationStyle { get; set; }

    /// <summary>背景材质：0=Mica，1=亚克力(Mica Alt)，2=纯色。</summary>
    [ObservableProperty]
    public partial int BackdropStyle { get; set; }

    [ObservableProperty]
    public partial string MixedPort { get; set; } = "7890";

    [ObservableProperty]
    public partial string ControllerPort { get; set; } = "9090";

    [ObservableProperty]
    public partial string Mode { get; set; } = "rule";

    [ObservableProperty]
    public partial string LogLevel { get; set; } = "info";

    [ObservableProperty]
    public partial bool AllowLan { get; set; }

    [ObservableProperty]
    public partial bool Ipv6 { get; set; } = true;

    [ObservableProperty]
    public partial string CorePath { get; set; } = "";

    [ObservableProperty]
    public partial string DataDirectory { get; set; } = "";

    [ObservableProperty]
    public partial string StatusText { get; set; } = "";

    [ObservableProperty]
    public partial string KernelVersion { get; set; } = "未知";

    [ObservableProperty]
    public partial string LatestKernelVersion { get; set; } = "—";

    [ObservableProperty]
    public partial bool KernelHasUpdate { get; set; }

    [ObservableProperty]
    public partial bool IsKernelBusy { get; set; }

    [ObservableProperty]
    public partial string KernelStatusText { get; set; } = "尚未检查";

    [ObservableProperty]
    public partial double KernelProgress { get; set; }

    [ObservableProperty]
    public partial bool KernelProgressVisible { get; set; }

    [ObservableProperty]
    public partial ObservableCollection<string> KernelVersions { get; set; } = new();

    [ObservableProperty]
    public partial string? SelectedKernelVersion { get; set; }

    partial void OnKernelHasUpdateChanged(bool value) => OnPropertyChanged(nameof(UpdateButtonText));

    [ObservableProperty]
    public partial string ElevatedHostStatus { get; set; } = "未运行";

    [ObservableProperty]
    public partial bool AutoCheckAppUpdate { get; set; } = true;

    /// <summary>启动后立即检查一次（关掉则只在后台按间隔检查）。</summary>
    [ObservableProperty]
    public partial bool UpdateCheckOnStartup { get; set; } = true;

    /// <summary>发现新版本后直接下载安装并重启，不再询问。</summary>
    [ObservableProperty]
    public partial bool UpdateAutoInstall { get; set; }

    /// <summary>不弹托盘通知，只在顶栏胶囊与设置页显示。</summary>
    [ObservableProperty]
    public partial bool UpdateSuppressNotifications { get; set; }

    /// <summary>检查间隔的可选项（小时）。0 表示不排期。</summary>
    public IReadOnlyList<int> UpdateIntervalOptions { get; } = new[] { 1, 3, 6, 12, 24, 72 };

    [ObservableProperty]
    public partial int UpdateIntervalHours { get; set; } = 6;

    /// <summary>被用户跳过、暂时不再提示的版本；空表示没有。</summary>
    [ObservableProperty]
    public partial string SkippedAppVersion { get; set; } = "";

    [ObservableProperty]
    public partial bool HasSkippedVersion { get; set; }

    [ObservableProperty]
    public partial string AppVersion { get; set; } = "未知";

    [ObservableProperty]
    public partial string LatestAppVersion { get; set; } = "—";

    [ObservableProperty]
    public partial bool AppHasUpdate { get; set; }

    [ObservableProperty]
    public partial bool IsAppBusy { get; set; }

    [ObservableProperty]
    public partial string AppStatusText { get; set; } = "尚未检查";

    [ObservableProperty]
    public partial double AppProgress { get; set; }

    [ObservableProperty]
    public partial bool AppProgressVisible { get; set; }

    partial void OnAppHasUpdateChanged(bool value) => OnPropertyChanged(nameof(UpdateAppButtonText));

    public string UpdateAppButtonText =>
        AppSignals.AppUpdateAvailable?.IsReadyToInstall == true
            ? "重启以更新"
            : (AppHasUpdate ? "立即更新" : "更新");

    [ObservableProperty]
    public partial bool SilentStart { get; set; }

    [ObservableProperty]
    public partial bool StartMinimized { get; set; }

    /// <summary>
    /// 迷你面板「鼠标离开后自动收起」的秒数。0 表示不自动收起。
    /// </summary>
    [ObservableProperty]
    public partial int MiniAutoHideSeconds { get; set; }

    /// <summary>可选值，供下拉框绑定。0 单独显示为「不自动收起」。</summary>
    public IReadOnlyList<int> MiniAutoHideOptions { get; } = new[] { 0, 5, 10, 15, 30, 60 };

    /// <summary>下拉框显示的文本，与 <see cref="MiniAutoHideOptions"/> 一一对应。</summary>
    public IReadOnlyList<string> MiniAutoHideLabels { get; } = new[]
    {
        "不自动收起", "5 秒", "10 秒", "15 秒", "30 秒", "60 秒",
    };

    /// <summary>下拉框选中索引，和秒数双向换算。</summary>
    public int MiniAutoHideIndex
    {
        get
        {
            var i = MiniAutoHideOptions.ToList().IndexOf(MiniAutoHideSeconds);
            return i < 0 ? 0 : i;
        }
        set
        {
            if (value < 0 || value >= MiniAutoHideOptions.Count) return;
            MiniAutoHideSeconds = MiniAutoHideOptions[value];
        }
    }

    [ObservableProperty]
    public partial bool AutoQuitWithoutCore { get; set; }

    [ObservableProperty]
    public partial int AutoQuitWithoutCoreDelay { get; set; } = 30;

    [ObservableProperty]
    public partial bool AutoUpdateProfileOnStart { get; set; } = true;

    [ObservableProperty]
    public partial string DelayTestUrl { get; set; } = DelayTestSettings.DefaultUrl;

    [ObservableProperty]
    public partial string DelayTestTimeout { get; set; } = DelayTestSettings.DefaultTimeoutMs.ToString();

    [ObservableProperty]
    public partial string DelayTestConcurrency { get; set; } = DelayTestSettings.DefaultConcurrency.ToString();

    /// <summary>只测 TCP 握手，而不是走内核发 HTTP 请求。</summary>
    [ObservableProperty]
    public partial bool DelayTestTcpOnly { get; set; } = DelayTestSettings.DefaultTcpOnly;

    [ObservableProperty]
    public partial string SubscriptionUserAgent { get; set; } = "";

    [ObservableProperty]
    public partial string SubscriptionTimeout { get; set; } = "60";

    /// <summary>拉取订阅时是否经代理（默认开启）。</summary>
    [ObservableProperty]
    public partial bool SubscriptionUseProxy { get; set; } = true;

    /// <summary>下载内核/geodata 时使用的代理端口（内核未运行时）；空表示不使用。</summary>
    [ObservableProperty]
    public partial string DownloadProxyPort { get; set; } = "";

    [ObservableProperty]
    public partial string HotkeyShowWindow { get; set; } = "";

    [ObservableProperty]
    public partial string HotkeyToggleSystemProxy { get; set; } = "";

    [ObservableProperty]
    public partial string HotkeyToggleTun { get; set; } = "";

    [ObservableProperty]
    public partial string HotkeyToggleMiniPanel { get; set; } = "";

    [ObservableProperty]
    public partial string HotkeyModeRule { get; set; } = "";

    [ObservableProperty]
    public partial string HotkeyModeGlobal { get; set; } = "";

    [ObservableProperty]
    public partial string HotkeyModeDirect { get; set; } = "";

    /// <summary>
    /// 尝试绑定快捷键，返回结果供页面决定是否提示冲突：
    /// 与应用内其它动作冲突时返回冲突动作，且不做任何修改；被其它程序占用则返回失败。
    /// </summary>
    public async Task<HotkeyApplyResult> TryBindHotkeyAsync(string action, string text)
    {
        if (!Enum.TryParse<Momomi.App.Services.HotkeyAction>(action, out var hotkeyAction))
            return new HotkeyApplyResult(HotkeyApplyStatus.Invalid, null);

        var window = global::Momomi.App.App.Main;
        if (window is null) return new HotkeyApplyResult(HotkeyApplyStatus.Invalid, null);

        if (string.IsNullOrWhiteSpace(text))
        {
            await window.Hotkeys.UnbindAsync(hotkeyAction);
            await ReloadHotkeysAsync();
            StatusText = "已清除快捷键";
            return new HotkeyApplyResult(HotkeyApplyStatus.Cleared, null);
        }

        if (!Momomi.App.Services.HotkeyParser.TryParse(text, out _, out _))
            return new HotkeyApplyResult(HotkeyApplyStatus.Invalid, null);

        var normalized = text.Trim();
        var conflict = await window.Hotkeys.FindConflictActionAsync(hotkeyAction, normalized);
        if (conflict is not null)
            return new HotkeyApplyResult(HotkeyApplyStatus.InternalConflict, conflict.Value);

        var ok = await window.Hotkeys.SetAsync(hotkeyAction, normalized);
        if (!ok) return new HotkeyApplyResult(HotkeyApplyStatus.Occupied, null);

        await ReloadHotkeysAsync();
        StatusText = $"快捷键已设为 {normalized}";
        return new HotkeyApplyResult(HotkeyApplyStatus.Ok, null);
    }

    /// <summary>用户确认覆盖后：解除冲突动作的绑定，再把该快捷键绑到当前动作。</summary>
    public async Task<bool> ResolveHotkeyConflictAsync(string action, string text, string conflictAction)
    {
        if (!Enum.TryParse<Momomi.App.Services.HotkeyAction>(action, out var target)) return false;
        if (!Enum.TryParse<Momomi.App.Services.HotkeyAction>(conflictAction, out var conflict)) return false;
        var window = global::Momomi.App.App.Main;
        if (window is null) return false;

        var normalized = text.Trim();
        await window.Hotkeys.UnbindAsync(conflict);
        var ok = await window.Hotkeys.SetAsync(target, normalized);
        await ReloadHotkeysAsync();
        StatusText = ok
            ? $"已从「{Momomi.App.Services.HotkeyManager.DisplayName(conflict)}」移除并设为 {normalized}"
            : "快捷键注册失败：可能已被其他程序占用";
        return ok;
    }

    private async Task ReloadHotkeysAsync()
    {
        HotkeyShowWindow = await _host.Settings.GetAsync("hotkey.ShowWindow") ?? "";
        HotkeyToggleSystemProxy = await _host.Settings.GetAsync("hotkey.ToggleSystemProxy") ?? "";
        HotkeyToggleTun = await _host.Settings.GetAsync("hotkey.ToggleTun") ?? "";
        HotkeyToggleMiniPanel = await _host.Settings.GetAsync("hotkey.ToggleMiniPanel") ?? "";
        HotkeyModeRule = await _host.Settings.GetAsync("hotkey.ModeRule") ?? "";
        HotkeyModeGlobal = await _host.Settings.GetAsync("hotkey.ModeGlobal") ?? "";
        HotkeyModeDirect = await _host.Settings.GetAsync("hotkey.ModeDirect") ?? "";
    }

    /// <summary>动作的中文显示名（供冲突提示）。</summary>
    public static string HotkeyDisplayName(Momomi.App.Services.HotkeyAction action)
        => Momomi.App.Services.HotkeyManager.DisplayName(action);

    [ObservableProperty]
    public partial int GithubProxyIndex { get; set; }

    [ObservableProperty]
    public partial string GithubProxyCustom { get; set; } = "";

    [ObservableProperty]
    public partial bool AutoCloseConnection { get; set; } = true;

    [ObservableProperty]
    public partial string TunStack { get; set; } = "mixed";

    [ObservableProperty]
    public partial bool TunAutoRoute { get; set; } = true;

    [ObservableProperty]
    public partial bool TunAutoRedirect { get; set; }

    [ObservableProperty]
    public partial bool TunAutoDetectInterface { get; set; } = true;

    [ObservableProperty]
    public partial bool TunStrictRoute { get; set; }

    [ObservableProperty]
    public partial string TunMtu { get; set; } = "";

    [ObservableProperty]
    public partial string TunDnsHijack { get; set; } = "";

    [ObservableProperty]
    public partial string TunRouteExcludeAddress { get; set; } = "";

    [ObservableProperty]
    public partial string PauseSsids { get; set; } = "";

    [ObservableProperty]
    public partial string SsidProfileMap { get; set; } = "";

    /// <summary>GitHub 代理内置选项，与 ComboBox 顺序一致。</summary>
    public static readonly string[] GithubProxyBuiltins =
    {
        "auto", "direct",
        "https://gh-proxy.org", "https://ghfast.top",
        "https://down.clashparty.org", "https://download.mihomo.party",
    };

    public string UpdateButtonText => KernelHasUpdate ? "更新内核" : "重新下载";

    public SettingsViewModel(MomomiHost host)
    {
        _host = host;
        CorePath = host.Core.Paths.BinaryPath;
        DataDirectory = global::Momomi.Data.MomomiAppData.ResolveDirectory();
    }

    public async Task LoadAsync()
    {
        _loading = true;
        try
        {
            AutoStartCore = await _host.Settings.GetBoolAsync("core.autoStart", true);            Theme = await _host.Settings.GetAsync("theme") ?? "default";
            NavigationStyle = await _host.Settings.GetIntAsync("ui.navigationStyle", 0);
            BackdropStyle = await _host.Settings.GetIntAsync("ui.backdropStyle", 0);
            MixedPort = (await _host.Settings.GetIntAsync("core.mixedPort", 7890)).ToString();
            ControllerPort = (await _host.Settings.GetIntAsync("core.controllerPort", 9090)).ToString();
            Mode = await _host.Settings.GetAsync("core.mode") ?? "rule";
            LogLevel = await _host.Settings.GetAsync("core.logLevel") ?? "info";
            AllowLan = await _host.Settings.GetBoolAsync("core.allowLan");
            Ipv6 = await _host.Settings.GetBoolAsync("core.ipv6", true);
            TunEnabled = await _host.Settings.GetBoolAsync("core.tun");
            StartupWithWindows = _host.Startup.IsEnabled();
            SystemProxyEnabled = _host.SystemProxy.IsEnabled();
            SystemProxyMode = await _host.Settings.GetAsync("ui.systemProxyMode") ?? "manual";
            KernelVersion = _host.KernelUpdate.GetInstalledVersion() ?? "未安装";
            ElevatedHostStatus = _host.Elevated.IsElevatedHostRunning ? "运行中" : "未运行";

            SilentStart = await _host.Settings.GetBoolAsync("ui.silentStart");
            StartMinimized = await _host.Settings.GetBoolAsync("ui.startMinimized");

            var miniAutoHide = await _host.Settings.GetIntAsync("ui.miniAutoHideSeconds", 0);
            MiniAutoHideSeconds = MiniAutoHideOptions.Contains(miniAutoHide) ? miniAutoHide : 0;
            AutoQuitWithoutCore = await _host.Settings.GetBoolAsync("ui.autoQuitWithoutCore");
            AutoQuitWithoutCoreDelay = await _host.Settings.GetIntAsync("ui.autoQuitWithoutCoreDelay", 30);
            AutoUpdateProfileOnStart = await _host.Settings.GetBoolAsync("profile.autoUpdate", true);

            AutoCheckAppUpdate = await _host.Settings.GetBoolAsync("ui.autoCheckAppUpdate", true);
            UpdateCheckOnStartup = await _host.Settings.GetBoolAsync("ui.updateCheckOnStartup", true);
            UpdateAutoInstall = await _host.Settings.GetBoolAsync("ui.updateAutoInstall");
            UpdateSuppressNotifications = await _host.Settings.GetBoolAsync("ui.updateSuppressNotifications");

            var interval = await _host.Settings.GetIntAsync("ui.checkAppUpdateIntervalHours", 6);
            UpdateIntervalHours = UpdateIntervalOptions.Contains(interval) ? interval : 6;

            var skipped = await _host.AppUpdate.GetSkippedVersionAsync();
            SkippedAppVersion = skipped ?? "";
            HasSkippedVersion = !string.IsNullOrEmpty(skipped);

            AppVersion = global::Momomi.Core.Services.AppUpdateService.GetCurrentVersion() + (
                _host.AppUpdate.IsInstalled ? "" : "（便携版）");
            ApplyCachedAppUpdate();

            var (dtUrl, dtTimeout, dtConc, dtTcpOnly) = await DelayTestSettings.ReadAsync(_host.Settings);
            DelayTestUrl = dtUrl;
            DelayTestTimeout = dtTimeout.ToString();
            DelayTestConcurrency = dtConc.ToString();
            DelayTestTcpOnly = dtTcpOnly;

            SubscriptionUserAgent = await _host.Settings.GetAsync("core.subscriptionUserAgent") ?? "";
            SubscriptionTimeout = (await _host.Settings.GetIntAsync("core.subscriptionTimeout", 60)).ToString();
            SubscriptionUseProxy = await _host.Settings.GetBoolAsync("core.subscriptionUseProxy", true);

            var dpp = await _host.Settings.GetIntAsync("core.downloadProxyPort", 0);
            DownloadProxyPort = dpp > 0 ? dpp.ToString() : "";

            HotkeyShowWindow = await _host.Settings.GetAsync("hotkey.ShowWindow") ?? "";
            HotkeyToggleSystemProxy = await _host.Settings.GetAsync("hotkey.ToggleSystemProxy") ?? "";
            HotkeyToggleTun = await _host.Settings.GetAsync("hotkey.ToggleTun") ?? "";
            HotkeyToggleMiniPanel = await _host.Settings.GetAsync("hotkey.ToggleMiniPanel") ?? "";
            HotkeyModeRule = await _host.Settings.GetAsync("hotkey.ModeRule") ?? "";
            HotkeyModeGlobal = await _host.Settings.GetAsync("hotkey.ModeGlobal") ?? "";
            HotkeyModeDirect = await _host.Settings.GetAsync("hotkey.ModeDirect") ?? "";

            var githubProxy = await _host.Settings.GetAsync("core.githubProxy") ?? "auto";
            var builtinIndex = Array.IndexOf(GithubProxyBuiltins, githubProxy);
            GithubProxyIndex = builtinIndex >= 0 ? builtinIndex : GithubProxyBuiltins.Length;
            GithubProxyCustom = builtinIndex >= 0 ? "" : githubProxy;

            AutoCloseConnection = await _host.Settings.GetBoolAsync("core.autoCloseConnection", true);

            TunStack = await _host.Settings.GetAsync("core.tunStack") ?? "mixed";
            TunAutoRoute = await _host.Settings.GetBoolAsync("core.tunAutoRoute", true);
            TunAutoRedirect = await _host.Settings.GetBoolAsync("core.tunAutoRedirect");
            TunAutoDetectInterface = await _host.Settings.GetBoolAsync("core.tunAutoDetectInterface", true);
            TunStrictRoute = await _host.Settings.GetBoolAsync("core.tunStrictRoute");
            TunMtu = await _host.Settings.GetAsync("core.tunMtuText") ?? "";
            TunDnsHijack = await _host.Settings.GetAsync("core.tunDnsHijack") ?? "";
            TunRouteExcludeAddress = await _host.Settings.GetAsync("core.tunRouteExcludeAddress") ?? "";
            PauseSsids = await _host.Settings.GetAsync("ui.pauseSsids") ?? "";
            SsidProfileMap = await _host.Settings.GetAsync("ui.ssidProfileMap") ?? "";

            await RefreshLoopbackStatusAsync();
        }
        catch (Exception ex)
        {
            // 这里必须吞掉异常：调用方 SettingsPage.OnNavigatedTo 是 async void，
            // 异常逃出去就是进程级崩溃（数据库被占用、磁盘满、注册表读取失败都会走到）。
            // 状态栏给出可读原因，其余项保留默认值，页面仍然可用。
            StatusText = $"读取设置失败：{ex.Message}";
            global::Momomi.App.App.WriteLog($"读取设置失败：{ex}");
        }
        finally
        {
            _loading = false;
        }
    }

    partial void OnThemeChanged(string value)
    {
        if (_loading) return;
        global::Momomi.App.App.ApplyTheme(value);
        _ = PersistAsync("theme", value, "主题已切换");
    }

    partial void OnNavigationStyleChanged(int value)
    {
        if (_loading) return;
        _ = _host.Settings.SetIntAsync("ui.navigationStyle", value);
        global::Momomi.App.App.Main?.ApplyNavigationStyle(value);
        StatusText = value == 1 ? "导航已切换为顶部" : "导航已切换为左侧";
    }

    partial void OnBackdropStyleChanged(int value)
    {
        if (_loading) return;
        _ = _host.Settings.SetIntAsync("ui.backdropStyle", value);
        global::Momomi.App.App.Main?.ApplyBackdropStyle(value);
        StatusText = value switch
        {
            0 => "背景已切换为亚克力（透出下方窗口）",
            1 => "背景已切换为 Mica",
            2 => "背景已切换为纯色",
            _ => "背景材质已更新",
        };
    }

    partial void OnAutoStartCoreChanged(bool value)
    {
        if (_loading) return;
        _ = _host.Settings.SetBoolAsync("core.autoStart", value);
    }

    partial void OnStartupWithWindowsChanged(bool value)
    {
        if (_loading) return;
        _host.Startup.SetEnabled(value);
        StatusText = value ? "已设为开机自启" : "已取消开机自启";
    }

    partial void OnSystemProxyEnabledChanged(bool value)
    {
        if (_loading || _applyingSwitch) return;
        _ = ApplySystemProxyAsync(value);
    }

    partial void OnSystemProxyModeChanged(string value)
    {
        if (_loading) return;
        var mode = string.Equals(value, "pac", StringComparison.OrdinalIgnoreCase) ? "pac" : "manual";
        _ = _host.Settings.SetAsync("ui.systemProxyMode", mode);
        StatusText = mode == "pac" ? "已切换为 PAC 模式，重新开关系统代理后生效" : "已切换为手动代理模式";
    }

    partial void OnTunEnabledChanged(bool value)
    {
        if (_loading || _applyingSwitch) return;
        _ = ApplyTunAsync(value);
    }

    partial void OnAllowLanChanged(bool value)
    {
        if (_loading) return;
        _ = _host.Settings.SetBoolAsync("core.allowLan", value);
        StatusText = "已保存，重启内核后生效";
    }

    partial void OnIpv6Changed(bool value)
    {
        if (_loading) return;
        _ = _host.Settings.SetBoolAsync("core.ipv6", value);
        StatusText = "已保存，重启内核后生效";
    }

    partial void OnLogLevelChanged(string value)
    {
        if (_loading) return;
        _ = ApplyLogLevelAsync(value);
    }

    partial void OnSilentStartChanged(bool value)
    {
        if (_loading) return;
        _ = _host.Settings.SetBoolAsync("ui.silentStart", value);
    }

    partial void OnStartMinimizedChanged(bool value)
    {
        if (_loading) return;
        _ = _host.Settings.SetBoolAsync("ui.startMinimized", value);
    }

    partial void OnMiniAutoHideSecondsChanged(int value)
    {
        // 下拉框绑的是索引，秒数变化时通知它重读。
        OnPropertyChanged(nameof(MiniAutoHideIndex));

        if (_loading) return;
        _ = _host.Settings.SetIntAsync("ui.miniAutoHideSeconds", value);

        // 立即生效：不用重启，下次迷你面板显示时按新值计时。
        global::Momomi.App.App.Main?.ApplyMiniAutoHide(value);
    }

    partial void OnAutoQuitWithoutCoreChanged(bool value)
    {
        if (_loading) return;
        _ = _host.Settings.SetBoolAsync("ui.autoQuitWithoutCore", value);
    }

    partial void OnAutoQuitWithoutCoreDelayChanged(int value)
    {
        if (_loading || _reverting) return;
        if (value < 0)
        {
            // 非法值:回退到已保存值并提示,避免「界面已改、值未存、无反馈」。
            StatusText = "该值不能为负数";
            var saved = _host.Settings.GetIntAsync("ui.autoQuitWithoutCoreDelay", 30).GetAwaiter().GetResult();
            _reverting = true;
            try { AutoQuitWithoutCoreDelay = saved; } finally { _reverting = false; }
            return;
        }
        _ = _host.Settings.SetIntAsync("ui.autoQuitWithoutCoreDelay", value);
    }

    partial void OnAutoUpdateProfileOnStartChanged(bool value)
    {
        if (_loading) return;
        _ = _host.Settings.SetBoolAsync("profile.autoUpdate", value);
    }

    partial void OnDelayTestUrlChanged(string value)
    {
        if (_loading) return;
        _ = _host.Settings.SetAsync("core.delayTestUrl", value ?? "");
    }

    partial void OnDelayTestTimeoutChanged(string value)
    {
        if (_loading) return;
        if (int.TryParse(value, out var ms) && ms > 0)
            _ = _host.Settings.SetIntAsync("core.delayTestTimeout", ms);
    }

    partial void OnDelayTestConcurrencyChanged(string value)
    {
        if (_loading) return;
        if (!int.TryParse(value, out var n) || n <= 0) return;
        n = Math.Min(n, DelayTestSettings.MaxConcurrency);
        _ = _host.Settings.SetIntAsync("core.delayTestConcurrency", n);

        // 超出上限时把输入框改回钳制后的值；赋值会再进一次本方法，
        // 那一轮 n.ToString() 与 value 相等，不会继续递归。
        if (n.ToString() != value) DelayTestConcurrency = n.ToString();
    }

    partial void OnDelayTestTcpOnlyChanged(bool value)
    {
        if (_loading) return;
        _ = _host.Settings.SetBoolAsync("core.delayTestTcpOnly", value);
        StatusText = value
            ? "已开启只测 TCP：延迟为到节点入口的握手耗时"
            : "已关闭只测 TCP：延迟为经节点访问测试地址的耗时";
    }

    partial void OnSubscriptionUserAgentChanged(string value)
    {
        if (_loading) return;
        _ = _host.Settings.SetAsync("core.subscriptionUserAgent", value ?? "");
    }

    partial void OnSubscriptionTimeoutChanged(string value)
    {
        if (_loading) return;
        if (int.TryParse(value, out var s) && s > 0)
            _ = _host.Settings.SetIntAsync("core.subscriptionTimeout", s);
    }

    partial void OnSubscriptionUseProxyChanged(bool value)
    {
        if (_loading) return;
        _ = _host.Settings.SetBoolAsync("core.subscriptionUseProxy", value);
        // 立即生效：ProfileService 会在下次取 HttpClient 时按新开关重建实例。
        Momomi.Core.Services.DownloadProxy.SetSubscriptionUseProxy(value);
        StatusText = value
            ? "订阅拉取将经代理（内核端口优先）"
            : "订阅拉取将直连，不经代理";
    }

    partial void OnDownloadProxyPortChanged(string value)
    {
        if (_loading) return;
        var port = int.TryParse(value, out var p) && p is > 0 and < 65536 ? p : 0;
        _ = _host.Settings.SetIntAsync("core.downloadProxyPort", port);
        Momomi.Core.Services.DownloadProxy.SetManualPort(port);
        StatusText = port > 0 ? $"下载代理已设为 127.0.0.1:{port}" : "下载代理已关闭（用内核端口或直连）";
    }

    partial void OnGithubProxyIndexChanged(int value)
    {
        if (_loading) return;
        PersistGithubProxy();
    }

    partial void OnGithubProxyCustomChanged(string value)
    {
        if (_loading) return;
        if (GithubProxyIndex != GithubProxyBuiltins.Length) return;
        PersistGithubProxy();
    }

    private void PersistGithubProxy()
    {
        var key = GithubProxyIndex >= 0 && GithubProxyIndex < GithubProxyBuiltins.Length
            ? GithubProxyBuiltins[GithubProxyIndex]
            : (string.IsNullOrWhiteSpace(GithubProxyCustom) ? "auto" : GithubProxyCustom.Trim());
        _ = _host.Settings.SetAsync("core.githubProxy", key);
    }

    partial void OnAutoCloseConnectionChanged(bool value)
    {
        if (_loading) return;
        _ = _host.Settings.SetBoolAsync("core.autoCloseConnection", value);
    }

    partial void OnTunStackChanged(string value)
    {
        if (_loading) return;
        _ = _host.Settings.SetAsync("core.tunStack", value);
        StatusText = "已保存，重启内核后生效";
    }

    partial void OnTunAutoRouteChanged(bool value) => PersistTunBool("core.tunAutoRoute", value);
    partial void OnTunAutoRedirectChanged(bool value) => PersistTunBool("core.tunAutoRedirect", value);
    partial void OnTunAutoDetectInterfaceChanged(bool value) => PersistTunBool("core.tunAutoDetectInterface", value);
    partial void OnTunStrictRouteChanged(bool value) => PersistTunBool("core.tunStrictRoute", value);

    private void PersistTunBool(string key, bool value)
    {
        if (_loading) return;
        _ = _host.Settings.SetBoolAsync(key, value);
        StatusText = "已保存，重启内核后生效";
    }

    partial void OnTunMtuChanged(string value)
    {
        if (_loading) return;
        _ = _host.Settings.SetAsync("core.tunMtuText", value ?? "");
        // 0 表示交给内核默认（1500）。过小会让每个包都被分片、实际不可用，
        // 过大则超出链路 MTU 后被丢弃，两者都会表现为 TUN 开了但上不了网。
        // 576 是 IPv4 最小重组缓冲，9000 是常见巨帧上限。
        var mtu = int.TryParse(value, out var m) && m is >= 576 and <= 9000 ? m : 0;
        _ = _host.Settings.SetIntAsync("core.tunMtu", mtu);
        StatusText = mtu == 0 && !string.IsNullOrWhiteSpace(value)
            ? "MTU 超出 576-9000，已改用默认值"
            : "已保存，重启内核后生效";
    }

    partial void OnTunDnsHijackChanged(string value)
    {
        if (_loading) return;
        _ = _host.Settings.SetAsync("core.tunDnsHijack", value ?? "");
        StatusText = "已保存，重启内核后生效";
    }

    partial void OnTunRouteExcludeAddressChanged(string value)
    {
        if (_loading) return;
        _ = _host.Settings.SetAsync("core.tunRouteExcludeAddress", value ?? "");
        StatusText = "已保存，重启内核后生效";
    }

    partial void OnPauseSsidsChanged(string value)
    {
        if (_loading) return;
        _ = _host.Settings.SetAsync("ui.pauseSsids", value ?? "");
        StatusText = "SSID 暂停规则已保存";
    }

    partial void OnSsidProfileMapChanged(string value)
    {
        if (_loading) return;
        _ = _host.Settings.SetAsync("ui.ssidProfileMap", value ?? "");
        StatusText = "SSID 订阅切换规则已保存";
    }

    partial void OnMixedPortChanged(string value)
    {
        if (_loading || _reverting) return;
        if (!int.TryParse(value, out var mp) || mp is <= 0 or >= 65536)
        {
            StatusText = "端口必须是 1-65535 之间的整数";
            RevertPort(nameof(MixedPort), "core.mixedPort", 7890);
            return;
        }
        if (mp is > 0 and < 65536)
        {
            // 与控制器端口相同时，内核会先占用它给 RESTful API，
            // 混合端口绑定失败 → 系统代理指向一个不代理的端口，表现为完全断网。
            if (int.TryParse(ControllerPort, out var cp) && cp == mp)
            {
                StatusText = "混合端口不能与控制器端口相同";
                RevertPort(nameof(MixedPort), "core.mixedPort", 7890);
                return;
            }
            _ = _host.Settings.SetIntAsync("core.mixedPort", mp);
            StatusText = "端口已保存，重启内核后生效";
        }
    }

    partial void OnControllerPortChanged(string value)
    {
        if (_loading || _reverting) return;
        if (!int.TryParse(value, out var cp) || cp is <= 0 or >= 65536)
        {
            StatusText = "端口必须是 1-65535 之间的整数";
            RevertPort(nameof(ControllerPort), "core.controllerPort", 9090);
            return;
        }
        if (cp is > 0 and < 65536)
        {
            if (int.TryParse(MixedPort, out var mp) && mp == cp)
            {
                StatusText = "控制器端口不能与混合端口相同";
                RevertPort(nameof(ControllerPort), "core.controllerPort", 9090);
                return;
            }
            _ = _host.Settings.SetIntAsync("core.controllerPort", cp);
            StatusText = "端口已保存，重启内核后生效";
        }
    }

    private bool _reverting;

    private void RevertPort(string propertyName, string settingKey, int fallback)
    {
        var saved = _host.Settings.GetIntAsync(settingKey, fallback).GetAwaiter().GetResult();
        _reverting = true;
        try
        {
            switch (propertyName)
            {
                case nameof(MixedPort): MixedPort = saved.ToString(); break;
                case nameof(ControllerPort): ControllerPort = saved.ToString(); break;
            }
        }
        finally
        {
            _reverting = false;
        }
    }

    private async Task PersistAsync(string key, string value, string message)
    {
        try
        {
            await _host.Settings.SetAsync(key, value);
            StatusText = message;
        }
        catch (Exception ex)
        {
            StatusText = $"保存失败：{ex.Message}";
        }
    }

    private async Task ApplySystemProxyAsync(bool enabled)
    {
        // 统一走 ModeSelector：广播同步到主/迷你面板，并支持快速连续操作收敛。
        var selector = global::Momomi.App.App.Main?.ModeSelector;
        if (selector is not null)
        {
            await selector.SetSystemProxyAsync(enabled);
            // 不能读 selector.SystemProxyOn：它是经 DispatcherQueue 异步回写的，
            // 此处可能仍是旧值，会把刚切换的状态覆盖回去。直接读注册表真实状态。
            _applyingSwitch = true;
            try
            {
                var on = _host.SystemProxy.IsEnabled();
                SystemProxyEnabled = on;
                StatusText = on ? "系统代理已开启" : "系统代理已关闭";
            }
            finally
            {
                _applyingSwitch = false;
            }
            return;
        }

        try
        {
            if (enabled)
            {
                var port = await _host.Settings.GetIntAsync("core.mixedPort", 7890);
                _host.SystemProxy.Enable($"127.0.0.1:{port}", SystemProxyState.Bypass);
                StatusText = $"系统代理已开启（127.0.0.1:{port}）";
            }
            else
            {
                _host.SystemProxy.Disable();
                StatusText = "系统代理已关闭";
            }

            // 与 ModeSelector 路径一致：记录意图，供下次启动恢复。
            await SystemProxyState.SetDesiredAsync(_host.Settings, enabled);
        }
        catch (Exception ex)
        {
            StatusText = $"系统代理设置失败：{ex.Message}";
        }

        AppSignals.RaiseSwitchesChanged();
    }

    private async Task ApplyTunAsync(bool enabled)
    {
        // 统一走 ModeSelector：热切换 TUN 不重启内核、不动系统代理，并广播同步到各面板。
        var selector = global::Momomi.App.App.Main?.ModeSelector;
        if (selector is not null)
        {
            await selector.SetTunAsync(enabled);
            // 同系统代理：selector.TunOn 异步回写，此处读真实设置值。
            _applyingSwitch = true;
            try
            {
                var on = await _host.Settings.GetBoolAsync("core.tun");
                TunEnabled = on;
                StatusText = on ? "TUN 已开启" : "TUN 已关闭";
            }
            finally
            {
                _applyingSwitch = false;
            }
            return;
        }

        try
        {
            await _host.Settings.SetBoolAsync("core.tun", enabled);
            if (enabled)
            {
                try
                {
                    await _host.KernelUpdate.EnsureWintunAsync();
                }
                catch
                {
                }
            }

            // 必须先重新生成 runtime.yaml，否则 tun 段不会写入。
            await _host.ApplyActiveProfileAsync();

            if (_host.Core.State is CoreState.Running or CoreState.Error)
            {
                StatusText = enabled ? "正在以 TUN 模式重启内核…" : "正在重启内核…";
                await _host.Core.RestartAsync();
                StatusText = _host.Core.State == CoreState.Running ? "TUN 设置已生效" : "内核重启失败";
            }
            else
            {
                StatusText = "已保存，重启内核后生效";
            }
        }
        catch (Exception ex)
        {
            StatusText = $"TUN 设置失败：{ex.Message}";
        }

        AppSignals.RaiseSwitchesChanged();
    }

    private async Task ApplyLogLevelAsync(string value)
    {
        await _host.Settings.SetAsync("core.logLevel", value);
        if (_host.Core.Api is not null && _host.Core.State == CoreState.Running)
        {
            try
            {
                await _host.Core.Api.PatchConfigsAsync(new Dictionary<string, object>
                {
                    ["log-level"] = value,
                });
                StatusText = "日志级别已生效";
                return;
            }
            catch
            {
            }
        }
        StatusText = "已保存，重启内核后生效";
    }

    [RelayCommand]
    private async Task FlushCachesAsync()
    {
        if (_host.Core.Api is null)
        {
            StatusText = "内核未运行";
            return;
        }
        try
        {
            await _host.Core.Api.FlushDnsAsync();
            await _host.Core.Api.FlushFakeIpAsync();
            StatusText = "DNS 与 FakeIP 缓存已清除";
        }
        catch (Exception ex)
        {
            StatusText = $"清除失败：{ex.Message}";
        }
    }

    [RelayCommand]
    private async Task RestartCoreAsync()
    {
        StatusText = "正在重启内核…";
        await _host.Core.RestartAsync();
        StatusText = _host.Core.State == CoreState.Running ? "内核已重启" : "内核重启失败";
    }

    [RelayCommand]
    private void OpenDataDirectory()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = DataDirectory,
                UseShellExecute = true,
            });
        }
        catch
        {
        }
    }

    [RelayCommand]
    private async Task CheckKernelAsync()
    {
        IsKernelBusy = true;
        KernelStatusText = "正在检查更新…";
        try
        {
            var info = await _host.KernelUpdate.CheckAsync();
            KernelVersion = info.CurrentVersion ?? "未安装";
            LatestKernelVersion = info.LatestVersion ?? "—";
            KernelHasUpdate = info.HasUpdate;
            KernelStatusText = info.Error is not null
                ? $"检查失败：{info.Error}"
                : info.HasUpdate ? "发现新版本" : "已是最新";
        }
        catch (Exception ex)
        {
            KernelStatusText = $"检查失败：{ex.Message}";
        }
        finally
        {
            IsKernelBusy = false;
        }
    }

    [RelayCommand]
    private async Task UpdateKernelAsync()
    {
        if (IsKernelBusy) return;
        IsKernelBusy = true;
        KernelProgressVisible = true;
        KernelProgress = 0;
        KernelStatusText = "正在下载内核…";

        var stoppedForReplace = false;
        try
        {
            var target = LatestKernelVersion;
            if (string.IsNullOrEmpty(target) || target == "—")
            {
                var info = await _host.KernelUpdate.CheckAsync();
                target = info.LatestVersion;
            }
            if (string.IsNullOrEmpty(target))
            {
                KernelStatusText = "无法确定目标版本";
                return;
            }

            var progress = new Progress<double>(p =>
            {
                KernelProgress = p * 100;
                KernelStatusText = $"正在下载内核… {p * 100:0}%";
            });

            // 保持当前内核与代理运行完成所有下载，仅在替换文件瞬间停止并在之后立即拉起。
            var ok = await _host.KernelUpdate.DownloadAndInstallAsync(
                target,
                progress,
                beforeReplace: async () =>
                {
                    if (_host.Core.State == CoreState.Running)
                    {
                        await _host.Core.StopAsync().ConfigureAwait(false);
                        stoppedForReplace = true;
                    }
                });
            if (ok)
            {
                KernelVersion = _host.KernelUpdate.GetInstalledVersion() ?? target;
                KernelHasUpdate = false;

                if (stoppedForReplace)
                {
                    await _host.Core.StartAsync();
                    stoppedForReplace = false;
                }

                KernelStatusText = $"内核已更新到 {target}，正在准备地理数据…";
                var geodataProgress = new Progress<double>(p =>
                    KernelStatusText = $"正在下载地理数据… {p * 100:0}%");
                await _host.KernelUpdate.EnsureGeodataAsync(geodataProgress);

                if (await _host.Settings.GetBoolAsync("core.tun"))
                    await _host.KernelUpdate.EnsureWintunAsync();

                KernelStatusText = $"内核已更新到 {target}";
            }
            else
            {
                KernelStatusText = "内核更新失败";
            }
        }
        catch (Exception ex)
        {
            KernelStatusText = $"更新失败：{ex.Message}";
        }
        finally
        {
            KernelProgressVisible = false;
            IsKernelBusy = false;
            if (stoppedForReplace)
            {
                try { await _host.Core.StartAsync(); } catch { }
            }
        }
    }

    [RelayCommand]
    private async Task LoadKernelVersionsAsync()
    {
        if (KernelVersions.Count > 0) return;
        try
        {
            var versions = await _host.KernelUpdate.ListVersionsAsync();
            KernelVersions.Clear();
            foreach (var v in versions) KernelVersions.Add(v);
            if (KernelVersions.Count > 0)
                SelectedKernelVersion = KernelVersions.FirstOrDefault(v =>
                    string.Equals(v, LatestKernelVersion, StringComparison.OrdinalIgnoreCase)) ?? KernelVersions[0];
        }
        catch
        {
        }
    }

    [RelayCommand]
    private async Task UpgradeToSelectedAsync()
    {
        var target = SelectedKernelVersion;
        if (string.IsNullOrEmpty(target)) return;

        if (IsKernelBusy) return;
        IsKernelBusy = true;
        KernelProgressVisible = true;
        KernelProgress = 0;
        KernelStatusText = $"正在下载内核 {target}…";

        var stoppedForReplace = false;
        try
        {
            var progress = new Progress<double>(p =>
            {
                KernelProgress = p * 100;
                KernelStatusText = $"正在下载内核… {p * 100:0}%";
            });

            var ok = await _host.KernelUpdate.DownloadAndInstallAsync(
                target,
                progress,
                beforeReplace: async () =>
                {
                    if (_host.Core.State == CoreState.Running)
                    {
                        await _host.Core.StopAsync().ConfigureAwait(false);
                        stoppedForReplace = true;
                    }
                });
            if (ok)
            {
                KernelVersion = _host.KernelUpdate.GetInstalledVersion() ?? target;
                LatestKernelVersion = target;
                KernelHasUpdate = false;

                if (stoppedForReplace)
                {
                    await _host.Core.StartAsync();
                    stoppedForReplace = false;
                }

                KernelStatusText = $"内核已更新到 {target}，正在准备地理数据…";
                var geodataProgress = new Progress<double>(p =>
                    KernelStatusText = $"正在下载地理数据… {p * 100:0}%");
                await _host.KernelUpdate.EnsureGeodataAsync(geodataProgress);

                if (await _host.Settings.GetBoolAsync("core.tun"))
                    await _host.KernelUpdate.EnsureWintunAsync();

                KernelStatusText = $"内核已更新到 {target}";
            }
            else
            {
                KernelStatusText = "内核更新失败";
            }
        }
        catch (Exception ex)
        {
            KernelStatusText = $"更新失败：{ex.Message}";
        }
        finally
        {
            KernelProgressVisible = false;
            IsKernelBusy = false;
            if (stoppedForReplace)
            {
                try { await _host.Core.StartAsync(); } catch { }
            }
        }
    }

    [RelayCommand]
    private async Task LaunchElevatedHostAsync()
    {
        try
        {
            var ok = await Task.Run(() => _host.Elevated.LaunchElevatedHost());
            // 提权宿主创建管道需要时间,轮询等待就绪而非固定延时。
            var deadline = DateTime.UtcNow.AddSeconds(6);
            while (DateTime.UtcNow < deadline && !_host.Elevated.IsElevatedHostRunning)
                await Task.Delay(200);
            ElevatedHostStatus = _host.Elevated.IsElevatedHostRunning ? "运行中" : "未运行";
            StatusText = ok ? "已请求管理员权限启动提权宿主" : "提权宿主启动失败";
        }
        catch (Exception ex)
        {
            StatusText = $"启动提权宿主失败：{ex.Message}";
        }
    }

    [RelayCommand]
    private async Task ShutdownElevatedHostAsync()
    {
        try
        {
            await _host.Elevated.ShutdownAsync();
            ElevatedHostStatus = "未运行";
            StatusText = "提权宿主已退出";
        }
        catch (Exception ex)
        {
            StatusText = $"退出提权宿主失败：{ex.Message}";
        }
    }

    partial void OnAutoCheckAppUpdateChanged(bool value)
    {
        if (_loading) return;
        _ = _host.Settings.SetBoolAsync("ui.autoCheckAppUpdate", value);
        StatusText = value ? "已开启自动检查更新" : "已关闭自动检查更新";

        // 关掉自动检查时清掉顶栏胶囊：否则会一直挂着一个不再复查的旧结果。
        if (!value) AppSignals.RaiseAppUpdateNotice(null);

        global::Momomi.App.App.Updates?.Refresh();
    }

    partial void OnUpdateCheckOnStartupChanged(bool value)
    {
        if (_loading) return;
        _ = _host.Settings.SetBoolAsync("ui.updateCheckOnStartup", value);
    }

    partial void OnUpdateAutoInstallChanged(bool value)
    {
        if (_loading) return;
        _ = _host.Settings.SetBoolAsync("ui.updateAutoInstall", value);
    }

    partial void OnUpdateSuppressNotificationsChanged(bool value)
    {
        if (_loading) return;
        _ = _host.Settings.SetBoolAsync("ui.updateSuppressNotifications", value);
    }

    partial void OnUpdateIntervalHoursChanged(int value)
    {
        if (_loading) return;
        _ = _host.Settings.SetIntAsync("ui.checkAppUpdateIntervalHours", value);
        global::Momomi.App.App.Updates?.Refresh();
    }

    partial void OnHasSkippedVersionChanged(bool value)
        => OnPropertyChanged(nameof(SkippedAppVersionText));

    partial void OnSkippedAppVersionChanged(string value)
        => OnPropertyChanged(nameof(SkippedAppVersionText));

    public string SkippedAppVersionText
        => HasSkippedVersion ? $"已跳过 v{SkippedAppVersion}" : "没有跳过任何版本";

    /// <summary>清除「跳过此版本」，下次检查会重新提示。</summary>
    [RelayCommand]
    private async Task ClearSkippedVersionAsync()
    {
        try
        {
            await _host.AppUpdate.SetSkippedVersionAsync(null);
            SkippedAppVersion = "";
            HasSkippedVersion = false;
            AppStatusText = "已恢复对已跳过版本的提示";
        }
        catch (Exception ex)
        {
            AppStatusText = $"操作失败：{ex.Message}";
        }
    }

    /// <summary>跳过当前查到的新版本，不再提示（手动检查仍会显示）。</summary>
    [RelayCommand]
    private async Task SkipCurrentVersionAsync()
    {
        var info = global::Momomi.Core.Services.AppUpdateService.LastResult;
        if (info?.LatestVersion is null || !info.HasUpdate) return;

        try
        {
            await _host.AppUpdate.SetSkippedVersionAsync(info.LatestVersion);
            SkippedAppVersion = info.LatestVersion;
            HasSkippedVersion = true;
            AppStatusText = $"已跳过 v{info.LatestVersion}";
            // 顶栏胶囊一并收起，否则用户以为还能点。
            AppSignals.RaiseAppUpdateNotice(null);
        }
        catch (Exception ex)
        {
            AppStatusText = $"操作失败：{ex.Message}";
        }
    }

    [RelayCommand]
    private async Task CheckAppAsync()
    {
        IsAppBusy = true;
        AppStatusText = "正在检查更新…";
        try
        {
            // 手动检查走调度器：它会忽略检查间隔与「跳过此版本」。
            // 结果不需要等事件回调——CheckAsync 返回时 LastResult 已经写好，
            // 直接读它比「订阅事件 + 等一个超时」可靠得多。
            var coordinator = global::Momomi.App.App.Updates;
            if (coordinator is null)
            {
                AppStatusText = "检查失败：更新服务未就绪";
                return;
            }

            await coordinator.CheckAsync(manual: true).ConfigureAwait(true);

            var currentNotice = AppSignals.AppUpdateAvailable;
            if (currentNotice is { IsReadyToInstall: true } || currentNotice?.DownloadProgress is not null)
            {
                // UpdateCoordinator 已进入下载或已下载就绪，严禁覆盖掉其进度与就绪态。
                ApplyCachedAppUpdate();
                return;
            }

            var info = global::Momomi.Core.Services.AppUpdateService.LastResult;
            if (info?.Error is not null)
            {
                AppStatusText = $"检查失败：{info.Error}";
                return;
            }

            if (info is { HasUpdate: true } && !string.IsNullOrEmpty(info.LatestVersion))
            {
                AppSignals.RaiseAppUpdateNotice(new AppUpdateNotice(info.LatestVersion, info.Notes, info.ReleaseUrl));
                ApplyCachedAppUpdate();
            }
            else
            {
                AppSignals.RaiseAppUpdateNotice(null);
                AppHasUpdate = false;
                AppProgressVisible = false;
                AppStatusText = "已是最新版本";
                OnPropertyChanged(nameof(UpdateAppButtonText));
            }
        }
        catch (Exception ex)
        {
            AppStatusText = $"检查失败：{ex.Message}";
        }
        finally
        {
            if (global::Momomi.App.App.Updates?.IsDownloading != true)
                IsAppBusy = false;
        }
    }

    [RelayCommand]
    private async Task UpdateAppAsync()
    {
        var main = global::Momomi.App.App.Main;
        if (main is null) return;

        if (AppSignals.AppUpdateAvailable?.IsReadyToInstall == true)
        {
            AppStatusText = "正在重启更新…";
            main.ExitForUpdate();
            return;
        }

        var coordinator = global::Momomi.App.App.Updates;
        if (coordinator is not null && coordinator.IsDownloading)
        {
            SyncFromUpdateNotice();
            return;
        }

        IsAppBusy = true;
        AppProgress = 0;
        AppProgressVisible = true;
        AppHasUpdate = false;
        AppStatusText = "正在下载更新…";
        try
        {
            AppUpdateInfo info;
            if (coordinator is not null)
            {
                info = await coordinator.EnsurePreparedAsync();
            }
            else
            {
                var progress = new Progress<double>(p => AppProgress = p * 100);
                info = await _host.AppUpdate.PrepareUpdateAsync(progress);
            }

            if (info.Error is not null)
            {
                AppStatusText = $"更新失败：{info.Error}";
                AppHasUpdate = true;
                OnPropertyChanged(nameof(UpdateAppButtonText));
                return;
            }

            AppStatusText = "正在应用更新…";
            // 退出前先停内核/TUN/系统代理，再启动更新脚本并退出；脚本完成后自动重启并拉启内核。
            global::Momomi.App.App.Main?.ExitForUpdate();
        }
        catch (Exception ex)
        {
            AppStatusText = $"更新失败：{ex.Message}";
        }
        finally
        {
            IsAppBusy = false;
            AppProgressVisible = false;
        }
    }

    public void SyncFromUpdateNotice() => ApplyCachedAppUpdate();

    private void ApplyCachedAppUpdate()
    {
        var notice = AppSignals.AppUpdateAvailable;
        var info = global::Momomi.Core.Services.AppUpdateService.LastResult;
        if (notice is not null)
        {
            LatestAppVersion = notice.Version;
            if (notice.IsReadyToInstall)
            {
                IsAppBusy = false;
                AppHasUpdate = true;
                AppStatusText = $"v{notice.Version} 已下载并校验完成，随时可重启安装";
                AppProgressVisible = false;
                OnPropertyChanged(nameof(UpdateAppButtonText));
                return;
            }
            if (notice.DownloadProgress is { } p)
            {
                IsAppBusy = true;
                AppHasUpdate = false;
                AppStatusText = $"正在下载 v{notice.Version}… {p * 100:0}%";
                AppProgress = p * 100;
                AppProgressVisible = true;
                OnPropertyChanged(nameof(UpdateAppButtonText));
                return;
            }
            IsAppBusy = false;
            AppHasUpdate = true;
            AppStatusText = $"发现新版本 v{notice.Version}";
            AppProgressVisible = false;
            OnPropertyChanged(nameof(UpdateAppButtonText));
            return;
        }

        if (info is null) return;
        LatestAppVersion = info.LatestVersion ?? "—";
        AppHasUpdate = info.HasUpdate;
        OnPropertyChanged(nameof(UpdateAppButtonText));
        if (info.Error is not null) AppStatusText = $"检查失败：{info.Error}";
        else if (info.HasUpdate && !string.IsNullOrEmpty(info.LatestVersion)) AppStatusText = $"发现新版本 v{info.LatestVersion}";
        else AppStatusText = "已是最新版本";
    }

    [ObservableProperty]
    public partial bool IsLoopbackBusy { get; set; }

    [ObservableProperty]
    public partial string LoopbackStatusText { get; set; } = "尚未处理";

    public async Task RefreshLoopbackStatusAsync()
    {
        try
        {
            var count = await Task.Run(() => _host.Loopback.GetExemptedCount());
            LoopbackStatusText = $"当前已豁免 {count} 个应用";
        }
        catch (Exception ex)
        {
            LoopbackStatusText = $"读取失败：{ex.Message}";
        }
    }

    [RelayCommand]
    private async Task ExemptLoopbackAsync()
    {
        if (IsLoopbackBusy) return;
        IsLoopbackBusy = true;
        LoopbackStatusText = "正在解除限制…";
        try
        {
            var result = await Task.Run(() => _host.Loopback.ExemptAll());
            if (!result.Success)
            {
                LoopbackStatusText = $"解除失败：{result.Error}";
                return;
            }
            LoopbackStatusText = result.Added > 0
                ? $"已解除限制：新增 {result.Added} 个，共 {result.Total} 个应用"
                : $"全部 {result.Total} 个应用均已解除限制";
        }
        catch (Exception ex)
        {
            LoopbackStatusText = $"解除失败：{ex.Message}";
        }
        finally
        {
            IsLoopbackBusy = false;
        }
    }

    [RelayCommand]
    private async Task ClearLoopbackAsync()
    {
        if (IsLoopbackBusy) return;
        IsLoopbackBusy = true;
        LoopbackStatusText = "正在清除…";
        try
        {
            var before = await Task.Run(() => _host.Loopback.Clear());
            LoopbackStatusText = before < 0
                ? "清除失败：需要管理员权限"
                : $"已清除全部回环豁免（原有 {before} 个）";
        }
        catch (Exception ex)
        {
            LoopbackStatusText = $"清除失败：{ex.Message}";
        }
        finally
        {
            IsLoopbackBusy = false;
        }
    }

    [RelayCommand]
    private Task RefreshLoopback() => RefreshLoopbackStatusAsync();
}
