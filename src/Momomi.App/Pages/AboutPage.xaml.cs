using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Momomi.App.ViewModels;

namespace Momomi.App.Pages;

public sealed partial class AboutPage : Page, IPageLifecycle
{
    public SettingsViewModel ViewModel { get; }
    private bool _subscribed;

    public AboutPage()
    {
        NavigationCacheMode = NavigationCacheMode.Required;
        ViewModel = new SettingsViewModel(global::Momomi.App.AppHost.Host);
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (!_subscribed)
        {
            _subscribed = true;
            AppSignals.AppUpdateAvailableChanged += OnAppUpdateChanged;
        }
        await ViewModel.LoadAsync();
        ViewModel.SyncFromUpdateNotice();
        await ViewModel.LoadKernelVersionsCommand.ExecuteAsync(null);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        DetachFromHost();
    }

    private void OnAppUpdateChanged(object? sender, AppUpdateNotice? notice)
    {
        DispatcherQueue.TryEnqueue(() => ViewModel.SyncFromUpdateNotice());
    }

    /// <inheritdoc />
    public void DetachFromHost()
    {
        if (!_subscribed) return;
        _subscribed = false;
        AppSignals.AppUpdateAvailableChanged -= OnAppUpdateChanged;
    }
}
