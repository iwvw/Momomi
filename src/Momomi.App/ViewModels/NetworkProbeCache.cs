using System.Collections.Concurrent;

namespace Momomi.App.ViewModels;

/// <summary>
/// 概览页与网络页共享的轻量探测缓存（30 秒有效期，切换节点/模式时自动失效），
/// 避免两页来回切换时重复查询出口 IP 与四站点延迟。
/// </summary>
internal static class NetworkProbeCache
{
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(30);
    private static readonly object Gate = new();
    private static long _exitStampMs;
    private static string _exitIp = "";
    private static string _exitCountry = "";
    private static string _exitFlag = "";

    private static readonly ConcurrentDictionary<string, (long? Ms, long StampMs)> TargetDelays = new(StringComparer.OrdinalIgnoreCase);

    static NetworkProbeCache()
    {
        AppSignals.ProxiesChanged += (_, _) => Invalidate();
    }

    public static void Invalidate()
    {
        lock (Gate)
        {
            _exitStampMs = 0;
        }
        TargetDelays.Clear();
    }

    public static bool TryGetExit(out string ip, out string country, out string flag)
    {
        lock (Gate)
        {
            if (_exitStampMs > 0 && Environment.TickCount64 - _exitStampMs < Ttl.TotalMilliseconds && !string.IsNullOrEmpty(_exitIp))
            {
                ip = _exitIp;
                country = _exitCountry;
                flag = _exitFlag;
                return true;
            }
        }
        ip = "";
        country = "";
        flag = "";
        return false;
    }

    public static void SetExit(string ip, string country, string flag)
    {
        if (string.IsNullOrEmpty(ip)) return;
        lock (Gate)
        {
            _exitIp = ip;
            _exitCountry = country;
            _exitFlag = flag;
            _exitStampMs = Environment.TickCount64;
        }
    }

    public static bool TryGetTarget(string url, out long? ms)
    {
        if (TargetDelays.TryGetValue(url, out var entry)
            && Environment.TickCount64 - entry.StampMs < Ttl.TotalMilliseconds)
        {
            ms = entry.Ms;
            return true;
        }
        ms = null;
        return false;
    }

    public static void SetTarget(string url, long? ms)
    {
        TargetDelays[url] = (ms, Environment.TickCount64);
    }
}
