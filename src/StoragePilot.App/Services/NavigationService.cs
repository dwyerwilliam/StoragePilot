using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.DependencyInjection;

namespace StoragePilot.App.Services;

/// <summary>Resolves page view models from DI and shows them (§18.4).</summary>
public sealed partial class NavigationService : ObservableObject
{
    private readonly IServiceProvider _services;

    public NavigationService(IServiceProvider services)
    {
        _services = services;
    }

    [ObservableProperty] private object? _currentPage;

    /// <summary>Shows the page first, then awaits its OnNavigatedToAsync. Nested navigation from inside that call is allowed.</summary>
    public async Task NavigateTo<TViewModel>() where TViewModel : class
    {
        TViewModel page = _services.GetRequiredService<TViewModel>();
        CurrentPage = page;
        if (page is INavigationAware aware)
        {
            await aware.OnNavigatedToAsync().ConfigureAwait(true);
        }
    }
}
