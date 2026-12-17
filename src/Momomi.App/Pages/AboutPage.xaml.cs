using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Momomi.App.ViewModels;

namespace Momomi.App.Pages;

public sealed partial class AboutPage : Page, IPageLifecycle
{
    public SettingsViewModel ViewModel { get; }

    public AboutPage()
    {
        NavigationCacheMode = NavigationCacheMode.Required;
        ViewModel = new SettingsViewModel(global::Momomi.App.AppHost.Host);
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await ViewModel.LoadAsync();
        await ViewModel.LoadKernelVersionsCommand.ExecuteAsync(null);
    }

    /// <inheritdoc />
    public void DetachFromHost()
    {
    }
}
