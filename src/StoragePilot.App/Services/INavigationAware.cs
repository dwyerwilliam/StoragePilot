namespace StoragePilot.App.Services;

/// <summary>Implemented by page view models that load data when they are shown (§18.4.1).</summary>
public interface INavigationAware
{
    Task OnNavigatedToAsync();
}
