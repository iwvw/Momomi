using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Momomi.App.ViewModels;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace Momomi.App.Pages;

public sealed partial class LogsPage : Page, IPageLifecycle
{
    public LogsViewModel ViewModel { get; }

    public LogsPage()
    {
        ViewModel = new LogsViewModel(
            global::Momomi.App.AppHost.Host.Core,
            DispatcherQueue);
        InitializeComponent();
        LevelBox.SelectedIndex = ViewModel.Level switch
        {
            "debug" => 0,
            "warning" => 2,
            "error" => 3,
            _ => 1,
        };
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel.Attach();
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

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.Desktop,
                SuggestedFileName = $"momomi-logs-{DateTime.Now:yyyyMMdd-HHmmss}",
            };
            picker.FileTypeChoices.Add("日志文件", new List<string> { ".log", ".txt" });
            if (global::Momomi.App.App.Main is { } main)
            {
                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(main));
            }

            var file = await picker.PickSaveFileAsync();
            if (file is null) return;
            await File.WriteAllTextAsync(file.Path, ViewModel.FormatForExport());
        }
        catch (Exception ex)
        {
            global::Momomi.App.App.WriteLog($"导出日志失败：{ex.Message}");
        }
    }

    private void Level_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LevelBox.SelectedValue is string level)
            ViewModel.Level = level;
    }

    private void Realtime_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not CommunityToolkit.WinUI.Controls.Segmented segmented) return;
        ViewModel.IsPaused = segmented.SelectedIndex == 1;
    }
}
