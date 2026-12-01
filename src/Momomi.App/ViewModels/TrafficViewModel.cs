using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;
using Momomi.Core.Services;
using Momomi.Data;

namespace Momomi.App.ViewModels;

public sealed partial class TrafficBucketViewModel
{
    public string Label { get; }
    public string Up { get; }
    public string Down { get; }
    public string Memory { get; }

    /// <summary>本周期上传增量（相邻两条累计值之差）。</summary>
    public string UpDelta { get; }

    /// <summary>本周期下载增量。</summary>
    public string DownDelta { get; }

    public TrafficBucketViewModel(TrafficMinute record, long upDelta, long downDelta, bool restarted = false)
    {
        if (DateTimeOffset.TryParse(record.Bucket, out var ts))
        {
            var local = ts.LocalDateTime;
            var now = DateTime.Now;
            Label = local.Date == now.Date ? local.ToString("HH:mm") : local.ToString("MM-dd HH:mm");
        }
        else
        {
            Label = record.Bucket;
        }
        Up = Format.Bytes(record.Up);
        Down = Format.Bytes(record.Down);
        Memory = Format.Bytes(record.Memory);

        // 内核重启后累计值归零，这一分钟的用量无法还原，标成「—」而不是 0 B，
        // 否则会被误读成「这段时间没跑流量」。
        UpDelta = restarted ? "—" : Format.Bytes(upDelta);
        DownDelta = restarted ? "—" : Format.Bytes(downDelta);
    }
}

public sealed partial class TrafficViewModel : ObservableObject
{
    private readonly MomomiHost _host;
    private readonly DispatcherQueue _dispatcher;

    /// <summary>历史列表每页条数。</summary>
    private const int PageSize = 120;

    /// <summary>
    /// 相邻两条记录间隔超过这个秒数即视为「断档」（应用未运行、内核停止等）。
    /// 正常落库是每分钟一条，允许少量抖动，超过 3 分钟就认为中间有缺失。
    /// </summary>
    private const double GapSeconds = 180;

    private readonly List<TrafficMinute> _allRecords = new();

    public ObservableCollection<TrafficBucketViewModel> Items { get; } = new();

    [ObservableProperty]
    public partial IReadOnlyList<double> UpPoints { get; set; } = Array.Empty<double>();

    [ObservableProperty]
    public partial IReadOnlyList<double> DownPoints { get; set; } = Array.Empty<double>();

    [ObservableProperty]
    public partial IReadOnlyList<double> MemoryPoints { get; set; } = Array.Empty<double>();

    [ObservableProperty]
    public partial IReadOnlyList<string> RateLabels { get; set; } = Array.Empty<string>();

    [ObservableProperty]
    public partial IReadOnlyList<string> MemoryLabels { get; set; } = Array.Empty<string>();

    [ObservableProperty]
    public partial double MaxRate { get; set; }

    [ObservableProperty]
    public partial double MaxMemory { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; } = "";

    /// <summary>区间内实际上传用量（相邻分钟差值求和，不是内核累计值）。</summary>
    [ObservableProperty]
    public partial string RangeUpText { get; set; } = "0 B";

    /// <summary>区间内实际下载用量。</summary>
    [ObservableProperty]
    public partial string RangeDownText { get; set; } = "0 B";

    /// <summary>区间内上下行合计用量。</summary>
    [ObservableProperty]
    public partial string RangeTotalText { get; set; } = "0 B";

    /// <summary>区间日均用量（合计 / 实际覆盖天数）。</summary>
    [ObservableProperty]
    public partial string DailyAverageText { get; set; } = "—";

    /// <summary>区间标签，如「近 6 小时」。</summary>
    [ObservableProperty]
    public partial string RangeLabel { get; set; } = "";

    [ObservableProperty]
    public partial string PeakText { get; set; } = "0 B/s";

    [ObservableProperty]
    public partial int SelectedRangeIndex { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial int CurrentPage { get; set; } = 1;

    [ObservableProperty]
    public partial int PageCount { get; set; } = 1;

    public bool CanGoPrev => CurrentPage > 1;
    public bool CanGoNext => CurrentPage < PageCount;
    public string PageText => $"第 {CurrentPage} / {PageCount} 页";

    public TrafficViewModel(MomomiHost host, DispatcherQueue dispatcher)
    {
        _host = host;
        _dispatcher = dispatcher;
    }

    private int _loadVersion;

    public async Task LoadAsync(bool force = false)
    {
        if (_loaded && !force) return;

        // 并发加载(快速切区间/刷新)时,旧请求的结果可能后到并覆盖新结果,用版本号丢弃过期结果。
        var version = ++_loadVersion;
        IsBusy = true;
        StatusText = "正在加载…";
        try
        {
            var from = SelectedRangeIndex switch
            {
                1 => DateTimeOffset.Now.AddDays(-1),
                2 => DateTimeOffset.Now.AddDays(-7),
                3 => DateTimeOffset.Now.AddDays(-30),
                _ => DateTimeOffset.Now.AddHours(-6),
            };
            var limit = SelectedRangeIndex switch
            {
                1 => 1440,
                2 => 10080,
                3 => 43200,
                _ => 360,
            };

            var records = (await _host.Traffic.QueryAsync(from, limit)).ToList();

            var computed = await Task.Run(() => Compute(records));

            _dispatcher.TryEnqueue(() =>
            {
                // 图表与汇总基于全量数据（时间正序：旧→新）。
                if (version != _loadVersion) return;
                _allRecords.Clear();
                _allRecords.AddRange(records);
                BuildDeltas(records);

                UpPoints = computed.UpPoints;
                DownPoints = computed.DownPoints;
                MemoryPoints = computed.MemoryPoints;
                RateLabels = computed.RateLabels;
                MemoryLabels = computed.RateLabels;

                MaxRate = computed.MaxRate;
                MaxMemory = computed.MaxMemory;

                RangeUpText = Format.Bytes(computed.SumUp);
                RangeDownText = Format.Bytes(computed.SumDown);
                RangeTotalText = Format.Bytes(computed.SumUp + computed.SumDown);
                DailyAverageText = computed.SpanHours > 0
                    ? Format.Bytes((long)((computed.SumUp + computed.SumDown) / (computed.SpanHours / 24)))
                    : "—";
                RangeLabel = SelectedRangeIndex switch
                {
                    1 => "近 24 小时",
                    2 => "近 7 天",
                    3 => "近 30 天",
                    _ => "近 6 小时",
                };
                PeakText = $"{Format.Rate((long)computed.MaxRate)}";
                PageCount = Math.Max(1, (int)Math.Ceiling(records.Count / (double)PageSize));
                CurrentPage = 1;

                StatusText = records.Count == 0
                    ? "暂无历史数据（内核运行后每分钟记录一次）"
                    : $"共 {records.Count} 条分钟记录";

                ApplyPage();
                _loaded = true;
            });
        }
        catch (Exception ex)
        {
            StatusText = $"加载失败：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    partial void OnCurrentPageChanged(int value) => ApplyPage();

    private long[] _upDeltas = Array.Empty<long>();
    private long[] _downDeltas = Array.Empty<long>();

    /// <summary>该记录是否处在内核重启点（累计值归零，增量无法还原）。</summary>
    private bool[] _restarted = Array.Empty<bool>();

    /// <summary>
    /// 预计算每条记录的周期增量。
    ///
    /// 表里存的是内核自启动以来的累计值，「这一分钟用了多少」= 相邻两条之差。
    /// records 是降序（索引 0 最新），所以第 i 条的增量 = records[i] − records[i+1]：
    /// 用较新那条减去较旧那条，差额归属于**较新**的那个时间点。
    /// 最后一条（时间最早）没有更早的参照，增量记 0。
    ///
    /// 差值为负说明内核重启过（累计值从 0 重新累加），这段真实用量已无法还原，
    /// 按 0 处理并把该点标为重启，避免出现负数或被误当成"这一分钟用了 0 字节"。
    /// </summary>
    private void BuildDeltas(IReadOnlyList<TrafficMinute> records)
    {
        var n = records.Count;
        _upDeltas = new long[n];
        _downDeltas = new long[n];
        _restarted = new bool[n];
        for (var i = 0; i < n; i++)
        {
            if (i + 1 >= n) continue;
            var newer = records[i];
            var older = records[i + 1];

            var up = newer.Up - older.Up;
            var down = newer.Down - older.Down;

            // 任一为负即视为内核重启后的重新计数。
            if (up < 0 || down < 0)
            {
                _restarted[i] = true;
                _upDeltas[i] = Math.Max(0, up);
                _downDeltas[i] = Math.Max(0, down);
                continue;
            }

            _upDeltas[i] = up;
            _downDeltas[i] = down;
        }
    }

    /// <summary>
    /// 把当前页的数据填充进 Items。
    ///
    /// 按时间**升序**排列（早→晚）：累计值自上而下递增，符合「累计」的直觉。
    /// 第 1 页取数据最旧的一批，翻页向后看更近的时间。
    /// </summary>
    private void ApplyPage()
    {
        Items.Clear();

        // 增量数组与 _allRecords 必须等长：加载中途（或清空后）被调用时直接跳过，
        // 否则按索引取增量会越界，异常抛到 UI 线程就是一次崩溃。
        if (_upDeltas.Length != _allRecords.Count || _downDeltas.Length != _allRecords.Count
            || _restarted.Length != _allRecords.Count)
        {
            return;
        }

        // _allRecords 是降序（新→旧），倒着取就得到升序（旧→新）。
        var total = _allRecords.Count;
        var start = (CurrentPage - 1) * PageSize;
        var end = Math.Min(total, start + PageSize);
        for (var k = start; k < end; k++)
        {
            var i = total - 1 - k;
            Items.Add(new TrafficBucketViewModel(_allRecords[i], _upDeltas[i], _downDeltas[i], _restarted[i]));
        }

        OnPropertyChanged(nameof(CanGoPrev));
        OnPropertyChanged(nameof(CanGoNext));
        OnPropertyChanged(nameof(PageText));
    }

    private static TrafficComputation Compute(IReadOnlyList<TrafficMinute> records)
    {
        var upSeries = new List<double>(records.Count);
        var downSeries = new List<double>(records.Count);
        var memorySeries = new List<double>(records.Count);
        var times = new List<DateTimeOffset>(records.Count);

        long prevUp = 0, prevDown = 0;
        var first = true;
        long sumUp = 0, sumDown = 0;
        DateTimeOffset prevTime = default;

        for (var i = records.Count - 1; i >= 0; i--)
        {
            var r = records[i];
            var time = DateTimeOffset.TryParse(r.Bucket, out var ts) ? ts : DateTimeOffset.Now;

            // 历史表存的是累计总量，相邻两条之差才是这段区间的用量。
            var upDeltaBytes = first ? 0 : Math.Max(0, r.Up - prevUp);
            var downDeltaBytes = first ? 0 : Math.Max(0, r.Down - prevDown);

            // 折算成每秒时必须用「真实间隔」，不能写死 60 秒：
            // 应用没运行的那些分钟不会落库，两条记录之间可能隔了几小时，
            // 差值是几小时的流量。按 60 秒折算会把它们压成一分钟，
            // 于是图上炸出一个几百 MB/s 的假峰值（区间峰值也被它带偏）。
            // 注意：同一分钟可能有重复 bucket，间隔会是 0，除零得到 NaN，
            // 而 NaN 进入 Polyline.Points 会让 XAML 原生渲染崩溃，必须挡住。
            var isFirst = first;
            var seconds = isFirst ? 0d : Math.Max(1d, (time - prevTime).TotalSeconds);

            // 超过 GapSeconds 视为断档：这段流量仍计入总量，但不进速率曲线，
            // 否则断档处会出现一根与真实速率无关的尖峰。
            var isGap = !isFirst && seconds > GapSeconds;

            prevUp = r.Up;
            prevDown = r.Down;
            prevTime = time;
            first = false;

            sumUp += upDeltaBytes;
            sumDown += downDeltaBytes;

            // 首条没有参照，速率直接记 0（不能走除法，否则 0/0 = NaN）。
            upSeries.Add(isFirst || isGap ? 0 : upDeltaBytes / seconds);
            downSeries.Add(isFirst || isGap ? 0 : downDeltaBytes / seconds);
            memorySeries.Add(r.Memory);
            times.Add(time);
        }

        var seriesPoints = Math.Min(upSeries.Count, 180);
        var upPoints = Downsample(upSeries, seriesPoints);
        var downPoints = Downsample(downSeries, seriesPoints);
        var memoryPoints = Downsample(memorySeries, seriesPoints);
        var rateLabels = DownsampleLabels(times, seriesPoints);

        var maxRate = Math.Max(upPoints.DefaultIfEmpty(0).Max(), downPoints.DefaultIfEmpty(0).Max());
        var maxMemory = memoryPoints.DefaultIfEmpty(0).Max();

        // 实际覆盖时长：首末记录的时间差。用于把区间总用量换算成日均，
        // 避免刚运行几十分钟就按整天摊薄。
        var spanHours = times.Count >= 2
            ? Math.Max(1.0 / 60, (times[^1] - times[0]).TotalHours)
            : 0;

        return new TrafficComputation(
            upPoints, downPoints, memoryPoints, rateLabels, maxRate, maxMemory, sumUp, sumDown, spanHours);
    }

    private sealed record TrafficComputation(
        IReadOnlyList<double> UpPoints,
        IReadOnlyList<double> DownPoints,
        IReadOnlyList<double> MemoryPoints,
        IReadOnlyList<string> RateLabels,
        double MaxRate,
        double MaxMemory,
        long SumUp,
        long SumDown,
        double SpanHours);

    [RelayCommand]
    private void NextPage()
    {
        if (CurrentPage < PageCount) CurrentPage++;
    }

    [RelayCommand]
    private void PrevPage()
    {
        if (CurrentPage > 1) CurrentPage--;
    }

    private static IReadOnlyList<double> Downsample(IReadOnlyList<double> source, int target)
    {
        if (source.Count == 0) return Array.Empty<double>();
        if (source.Count <= target) return source.ToList();

        var step = (double)source.Count / target;
        var result = new List<double>(target);
        for (var i = 0; i < target; i++)
        {
            var start = (int)(i * step);
            var end = Math.Min(source.Count, (int)((i + 1) * step));
            double peak = 0;
            for (var j = start; j < end; j++) peak = Math.Max(peak, source[j]);
            result.Add(peak);
        }
        return result;
    }

    private static IReadOnlyList<string> DownsampleLabels(IReadOnlyList<DateTimeOffset> times, int target)
    {
        if (times.Count == 0) return Array.Empty<string>();

        var labels = new List<string>(Math.Min(times.Count, target));
        if (times.Count <= target)
        {
            foreach (var t in times) labels.Add(FormatAxisTime(t));
            return labels;
        }

        var step = (double)times.Count / target;
        for (var i = 0; i < target; i++)
        {
            var index = Math.Min(times.Count - 1, (int)(i * step));
            labels.Add(FormatAxisTime(times[index]));
        }
        return labels;
    }

    private static string FormatAxisTime(DateTimeOffset time)
    {
        var local = time.LocalDateTime;
        return local.Date == DateTime.Now.Date ? local.ToString("HH:mm") : local.ToString("MM-dd HH:mm");
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync(force: true);

    [RelayCommand]
    private async Task ClearHistoryAsync()
    {
        try
        {
            await _host.Traffic.PruneAsync(DateTimeOffset.Now.AddYears(10));
            StatusText = "历史数据已清空";
            await LoadAsync(force: true);
        }
        catch (Exception ex)
        {
            StatusText = $"清空失败：{ex.Message}";
        }
    }

    private bool _loaded;

    partial void OnSelectedRangeIndexChanged(int value)
    {
        _loaded = false;
        _ = LoadAsync(force: true);
    }
}
