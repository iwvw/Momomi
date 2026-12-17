using System.Collections.ObjectModel;
using System.Net.Http;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;
using Momomi.Core.Services;

namespace Momomi.App.ViewModels;

/// <summary>拓扑里的一个节点：一个选择器组及其当前选中的节点。</summary>
public sealed partial class TopologyNodeViewModel : ObservableObject
{
    public string GroupName { get; }

    /// <summary>组类型：selector / url-test / fallback / load-balance 等。</summary>
    public string GroupType { get; }

    /// <summary>组类型的中文短标签。</summary>
    public string TypeLabel => GroupType.ToLowerInvariant() switch
    {
        "selector" => "手动选择",
        "url-test" => "自动测速",
        "fallback" => "故障转移",
        "load-balance" => "负载均衡",
        "relay" => "链式代理",
        _ => GroupType,
    };

    /// <summary>当前选中的节点名。</summary>
    [ObservableProperty]
    public partial string Current { get; set; } = "";

    /// <summary>当前节点的延迟文本。</summary>
    [ObservableProperty]
    public partial string DelayText { get; set; } = "";

    /// <summary>当前节点延迟档位，用于上色。</summary>
    [ObservableProperty]
    public partial string DelayKey { get; set; } = "none";

    /// <summary>成员总数。</summary>
    public int MemberCount { get; }

    /// <summary>是否为嵌套组（当前节点本身又是一个组）。</summary>
    [ObservableProperty]
    public partial bool IsNested { get; set; }

    public TopologyNodeViewModel(string groupName, string groupType, int memberCount)
    {
        GroupName = groupName;
        GroupType = groupType;
        MemberCount = memberCount;
    }

    public void Apply(string current, int? delayMs, bool nested)
    {
        Current = string.IsNullOrEmpty(current) ? "—" : current;
        IsNested = nested;
        DelayText = delayMs switch
        {
            null or < 0 => "",
            0 => "超时",
            _ => $"{delayMs} ms",
        };
        DelayKey = delayMs switch
        {
            null or < 0 => "none",
            0 => "timeout",
            <= 150 => "good",
            <= 350 => "medium",
            _ => "bad",
        };
    }
}

public sealed partial class LatencyTargetViewModel : ObservableObject
{
    public string Name { get; }
    public string Url { get; }

    /// <summary>用户自定义添加的目标（可从列表移除）。</summary>
    public bool IsCustom { get; }

    [ObservableProperty]
    public partial string LatencyText { get; set; } = "—";

    [ObservableProperty]
    public partial bool IsTesting { get; set; }

    /// <summary>延迟毫秒；-1=超时/失败，null=未测。</summary>
    public long? LatencyMs { get; private set; }

    /// <summary>域名（用于卡片副标题）。</summary>
    public string Host => Uri.TryCreate(Url, UriKind.Absolute, out var uri) ? uri.Host : Url;

    /// <summary>延迟档位，用于状态圆点与数值着色。</summary>
    public string DelayKey => LatencyMs switch
    {
        null or < 0 => "none",
        0 => "timeout",
        <= 150 => "good",
        <= 350 => "medium",
        _ => "bad",
    };

    public LatencyTargetViewModel(string name, string url, bool isCustom = false)
    {
        Name = name;
        Url = url;
        IsCustom = isCustom;
    }

    public void SetResult(long? ms)
    {
        LatencyMs = ms;
        LatencyText = ms is null ? "超时" : $"{ms} ms";
        OnPropertyChanged(nameof(DelayKey));
    }
}

public sealed partial class NetworkViewModel : ObservableObject
{
    private readonly MomomiHost _host;
    private readonly DispatcherQueue _dispatcher;

    public ObservableCollection<LatencyTargetViewModel> Targets { get; } = new();

    /// <summary>代理链路拓扑：每个选择器组一行，展示「组 → 当前节点」。</summary>
    public ObservableCollection<TopologyNodeViewModel> Topology { get; } = new();

    [ObservableProperty]
    public partial string StatusText { get; set; } = "未检测";

    [ObservableProperty]
    public partial string ExitIp { get; set; } = "—";

    [ObservableProperty]
    public partial string ExitCountry { get; set; } = "";

    /// <summary>出口 IP 归属地的国旗 emoji（空表示无）。</summary>
    [ObservableProperty]
    public partial string ExitFlag { get; set; } = "";

    [ObservableProperty]
    public partial bool HasExitIp { get; set; }

    [ObservableProperty]
    public partial bool IsCheckingExit { get; set; }

    [ObservableProperty]
    public partial bool IsTestingAll { get; set; }

    /// <summary>自定义站点输入框内容。</summary>
    [ObservableProperty]
    public partial string CustomSiteInput { get; set; } = "";

    /// <summary>添加自定义站点（输入域名或 URL 均可）。</summary>
    [RelayCommand]
    private void AddCustomSite()
    {
        var raw = (CustomSiteInput ?? "").Trim();
        if (raw.Length == 0) return;

        var url = raw.Contains("://", StringComparison.Ordinal) ? raw : $"https://{raw}";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return;

        var name = uri.Host;
        if (Targets.Any(t => string.Equals(t.Url, url, StringComparison.OrdinalIgnoreCase))) return;

        Targets.Add(new LatencyTargetViewModel(name, url, isCustom: true));
        CustomSiteInput = "";
        _ = TestOneAsync(Targets[^1]);
    }

    /// <summary>移除自定义站点。</summary>
    [RelayCommand]
    private void RemoveCustomSite(LatencyTargetViewModel? target)
    {
        if (target is null || !target.IsCustom) return;
        Targets.Remove(target);
    }

    /// <summary>测单个目标（新增自定义站点后立即测一次）。</summary>
    private async Task TestOneAsync(LatencyTargetViewModel target)
    {
        _dispatcher.TryEnqueue(() => target.IsTesting = true);
        try
        {
            await DelayTester.MeasureAllHttpAsync(
                new[] { target },
                t => t.Url,
                MakeLatencyClient,
                concurrency: 1,
                timeoutMs: 6000,
                (t, ms) =>
                {
                    _dispatcher.TryEnqueue(() =>
                    {
                        t.SetResult(ms);
                        t.IsTesting = false;
                    });
                    return Task.CompletedTask;
                }).ConfigureAwait(false);
        }
        finally
        {
            _dispatcher.TryEnqueue(() => target.IsTesting = false);
        }
    }

    public NetworkViewModel(MomomiHost host, DispatcherQueue dispatcher)
    {
        _host = host;
        _dispatcher = dispatcher;
        Targets.Add(new LatencyTargetViewModel("Google", "https://www.gstatic.com/generate_204"));
        Targets.Add(new LatencyTargetViewModel("Cloudflare", "https://cloudflare.com/cdn-cgi/trace"));
        Targets.Add(new LatencyTargetViewModel("GitHub", "https://github.com"));
        Targets.Add(new LatencyTargetViewModel("YouTube", "https://www.youtube.com"));
    }

    public async Task RefreshAsync()
    {
        StatusText = "正在检测…";
        await Task.WhenAll(LoadTopologyAsync(), CheckExitIpCachedAsync(), TestAllCachedAsync());
    }

    private async Task CheckExitIpCachedAsync()
    {
        if (NetworkProbeCache.TryGetExit(out var ip, out var country, out var flag))
        {
            _dispatcher.TryEnqueue(() =>
            {
                ExitIp = ip;
                ExitCountry = country;
                ExitFlag = flag;
                HasExitIp = true;
                StatusText = "检测完成";
            });
            return;
        }
        await CheckExitIpAsync();
    }

    private async Task TestAllCachedAsync()
    {
        if (Targets.All(t => NetworkProbeCache.TryGetTarget(t.Url, out _)))
        {
            _dispatcher.TryEnqueue(() =>
            {
                foreach (var target in Targets)
                {
                    if (NetworkProbeCache.TryGetTarget(target.Url, out var ms))
                        target.SetResult(ms);
                }
                StatusText = "检测完成";
            });
            return;
        }
        await TestAllAsync();
    }

    /// <summary>
    /// 读取当前代理组并构建「组 → 当前节点」的拓扑。
    /// 只取带成员的组（即内核里的选择器组），排除 GLOBAL 与隐藏组。
    /// </summary>
    [RelayCommand]
    public async Task LoadTopologyAsync()
    {
        var core = _host.Core;
        if (core.Api is null || core.State != Momomi.Core.Services.CoreState.Running)
        {
            _dispatcher.TryEnqueue(() =>
            {
                Topology.Clear();
                HasTopology = false;
            });
            return;
        }

        try
        {
            var proxies = await core.Api.GetProxiesAsync().ConfigureAwait(false);
            var items = proxies.Values
                .Where(p => p.All is { Count: > 0 })
                .Where(p => !string.Equals(p.Name, "GLOBAL", StringComparison.OrdinalIgnoreCase))
                .ToList();

            _dispatcher.TryEnqueue(() =>
            {
                Topology.Clear();
                foreach (var item in items)
                {
                    var node = new TopologyNodeViewModel(item.Name, item.Type, item.All!.Count);
                    var current = item.Now ?? "";
                    var nested = current.Length > 0
                        && proxies.TryGetValue(current, out var inner)
                        && inner.All is { Count: > 0 };
                    int? delay = item.Delay;
                    node.Apply(current, delay, nested);
                    Topology.Add(node);
                }
                HasTopology = Topology.Count > 0;
            });
        }
        catch (Exception ex)
        {
            _dispatcher.TryEnqueue(() => StatusText = $"读取代理组失败：{ex.Message}");
        }
    }

    [ObservableProperty]
    public partial bool HasTopology { get; set; }

    /// <summary>经当前代理获取出口 IP 与归属地（多源回退）。仅内核运行时检测，保证是代理出口。</summary>
    [RelayCommand]
    public async Task CheckExitIpAsync()
    {
        var core = global::Momomi.App.AppHost.Host.Core;
        if (IsCheckingExit || core.Api is null || core.State != Momomi.Core.Services.CoreState.Running) return;
        IsCheckingExit = true;
        try
        {
            var ip = await QueryExitIpAsync();
            var code = await QueryCountryCodeAsync(ip);
            var country = CountryNames.GetName(code);
            var flag = CountryNames.GetFlag(code);
            NetworkProbeCache.SetExit(ip, country, flag);
            _dispatcher.TryEnqueue(() =>
            {
                ExitIp = ip;
                ExitCountry = country.Length == 0 ? "" : country;
                ExitFlag = flag;
                HasExitIp = true;
                StatusText = "检测完成";
            });
        }
        catch (Exception ex)
        {
            _dispatcher.TryEnqueue(() => StatusText = $"出口检测失败：{ex.Message}");
        }
        finally
        {
            // 可能在后台线程，必须调度回 UI 线程修改绑定属性。
            _dispatcher.TryEnqueue(() => IsCheckingExit = false);
        }
    }

    /// <summary>查国家码：直接走外部 geo 服务（内核 geoip 接口不可用，避免白等 404）。</summary>
    private async Task<string> QueryCountryCodeAsync(string ip)
    {
        var (_, _, externalCode) = await QueryGeoAsync(ip).ConfigureAwait(false);
        return externalCode;
    }

    private async Task<string> QueryExitIpAsync()
    {
        var client = MakeClient();
        foreach (var url in new[] { "https://api.ipify.org", "https://ipv4.icanhazip.com", "https://ifconfig.me/ip" })
        {
            try
            {
                var text = (await client.GetStringAsync(url).ConfigureAwait(false)).Trim();
                if (!string.IsNullOrEmpty(text)) return text;
            }
            catch
            {
            }
        }
        throw new InvalidOperationException("所有 IP 源均不可达");
    }

    private async Task<(string Country, string Region, string CountryCode)> QueryGeoAsync(string ip)
    {
        try
        {
            var client = MakeClient();
            var json = await client.GetStringAsync($"https://ipwho.is/{ip}").ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("success", out var ok) && ok.GetBoolean() == false) return ("", "", "");
            var country = root.TryGetProperty("country", out var c) ? c.GetString() : null;
            var region = root.TryGetProperty("region", out var r) ? r.GetString() : null;
            var code = root.TryGetProperty("country_code", out var cc) ? cc.GetString() : null;
            return (country ?? "", region ?? "", code ?? "");
        }
        catch
        {
            return ("", "", "");
        }
    }

    /// <summary>并发测试所有目标延迟，与节点测速同策略。</summary>
    [RelayCommand]
    public async Task TestAllAsync()
    {
        if (IsTestingAll) return;
        IsTestingAll = true;
        try
        {
            foreach (var target in Targets)
                target.IsTesting = true;

            // 与节点测速同策略：并发受控 + 每目标单次测量。
            // 目标只有几个，直接全部并发，不必排队等前一个。
            await DelayTester.MeasureAllHttpAsync(
                Targets,
                t => t.Url,
                MakeLatencyClient,
                concurrency: Math.Max(1, Targets.Count),
                timeoutMs: 6000,
                (target, ms) =>
                {
                    NetworkProbeCache.SetTarget(target.Url, ms);
                    _dispatcher.TryEnqueue(() =>
                    {
                        target.SetResult(ms);
                        target.IsTesting = false;
                    });
                    return Task.CompletedTask;
                }).ConfigureAwait(false);

            _dispatcher.TryEnqueue(() => StatusText = "检测完成");
        }
        finally
        {
            // 可能在后台线程（ConfigureAwait(false) 后），必须调度回 UI 线程修改绑定属性。
            _dispatcher.TryEnqueue(() => IsTestingAll = false);
        }
    }

    // 静态共享客户端：DownloadProxy 动态读端口，复用可避免频繁新建的 socket 压力。
    private static readonly HttpClient SharedProxyClient = CreateProxyClient();

    private static HttpClient CreateProxyClient()
    {
        var handler = new HttpClientHandler { Proxy = DownloadProxy.Create() };
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8) };
    }

    private static HttpClient MakeClient() => SharedProxyClient;

    /// <summary>延迟测量客户端：经当前代理（与出口 IP 检测同一链路），量的是端到端真实延迟。</summary>
    private static HttpClient MakeLatencyClient() => SharedProxyClient;
}
