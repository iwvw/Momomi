using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;
using Momomi.Core.Models;
using Momomi.Core.Services;

namespace Momomi.App.ViewModels;

public sealed partial class LogsViewModel : ObservableObject
{
    private const int MaxLines = 1000;

    private readonly ICoreManager _core;
    private readonly DispatcherQueue _dispatcher;
    private readonly EventHandler<LogEntry> _onLogReceived;
    private readonly List<LogEntry> _pending = new();
    private readonly List<LogEntry> _allItems = new();
    private readonly object _pendingGate = new();
    private bool _flushScheduled;

    public ObservableCollection<LogEntry> Items { get; } = new();

    [ObservableProperty]
    public partial string Level { get; set; } = "info";

    [ObservableProperty]
    public partial bool IsPaused { get; set; }

    [ObservableProperty]
    public partial string SearchQuery { get; set; } = "";

    partial void OnSearchQueryChanged(string value) => RebuildFiltered();
    partial void OnLevelChanged(string value) => RebuildFiltered();

    public LogsViewModel(ICoreManager core, DispatcherQueue dispatcher)
    {
        _core = core;
        _dispatcher = dispatcher;
        _onLogReceived = (_, entry) => OnLog(entry);
    }

    private bool _attached;

    public void Attach()
    {
        if (_attached) return;
        _attached = true;
        _core.LogReceived += _onLogReceived;
    }

    public void Detach()
    {
        if (!_attached) return;
        _attached = false;
        _core.LogReceived -= _onLogReceived;
    }

    private void OnLog(LogEntry entry)
    {
        if (!ShouldShow(entry.Type)) return;

        var schedule = false;
        lock (_pendingGate)
        {
            _pending.Add(entry);
            // 暂停期间继续缓冲(有上限),恢复时补齐,避免暂停区间日志永久丢失。
            var overflow = _pending.Count - MaxLines * 2;
            if (overflow > 0) _pending.RemoveRange(0, overflow);
            if (!_flushScheduled && !IsPaused)
            {
                _flushScheduled = true;
                schedule = true;
            }
        }
        if (schedule) _ = FlushLaterAsync();
    }

    partial void OnIsPausedChanged(bool value)
    {
        if (!value) Flush();
    }

    private async Task FlushLaterAsync()
    {
        await Task.Delay(150).ConfigureAwait(false);
        Flush();
    }

    private void Flush()
    {
        List<LogEntry> batch;
        lock (_pendingGate)
        {
            _flushScheduled = false;
            if (_pending.Count == 0) return;
            // 暂停期间保留缓冲,恢复时由 OnIsPausedChanged 补上。
            if (IsPaused) return;
            batch = new List<LogEntry>(_pending);
            _pending.Clear();
        }

        _dispatcher.TryEnqueue(() =>
        {
            var query = SearchQuery?.Trim() ?? "";
            foreach (var entry in batch)
            {
                _allItems.Add(entry);
                if (MatchesFilter(entry, query)) Items.Add(entry);
            }

            var allOverflow = _allItems.Count - MaxLines;
            if (allOverflow > 0) _allItems.RemoveRange(0, allOverflow);

            var overflow = Items.Count - MaxLines;
            for (var i = 0; i < overflow; i++) Items.RemoveAt(0);
        });
    }

    private void RebuildFiltered()
    {
        var query = SearchQuery?.Trim() ?? "";
        Items.Clear();
        foreach (var entry in _allItems)
        {
            if (MatchesFilter(entry, query)) Items.Add(entry);
        }
    }

    private bool MatchesFilter(LogEntry entry, string query)
    {
        if (!ShouldShow(entry.Type)) return false;
        if (query.Length == 0) return true;
        return entry.Payload.Contains(query, StringComparison.OrdinalIgnoreCase)
            || entry.Type.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    public string FormatForExport()
        => string.Join(Environment.NewLine, Items.Select(i => $"[{i.Type}] {i.Payload}"));

    private bool ShouldShow(string type)
    {
        static int Rank(string t) => t.ToLowerInvariant() switch
        {
            "debug" => 0,
            "info" => 1,
            "warning" => 2,
            "error" => 3,
            _ => 1,
        };
        return Rank(type) >= Rank(Level);
    }

    [RelayCommand]
    private void Clear()
    {
        lock (_pendingGate) _pending.Clear();
        _allItems.Clear();
        Items.Clear();
    }

    [RelayCommand]
    private void CopyAll()
    {
        try
        {
            var text = string.Join(Environment.NewLine, Items.Select(i => $"[{i.Type}] {i.Payload}"));
            var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
            package.SetText(text);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
        }
        catch (Exception ex)
        {
            global::Momomi.App.App.WriteLog($"复制日志失败:{ex.Message}");
        }
    }
}
