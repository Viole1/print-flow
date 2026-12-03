using Microsoft.AspNetCore.Components;
using PrintFlow.Services;

namespace PrintFlow.Components.Shared;

public abstract class PageBase : ComponentBase
{
    [Inject] protected ApiClient Api { get; set; } = default!;
    [Inject] protected AuthState Auth { get; set; } = default!;
    [Inject] protected CatalogLookup Catalog { get; set; } = default!;
    [Inject] protected FileDownloader Downloader { get; set; } = default!;
    [Inject] protected NavigationManager Nav { get; set; } = default!;

    protected string? Error { get; set; }
    protected string? Info { get; set; }
    protected bool Busy { get; set; }

    /// <summary>Redirects to the login page (or home on a role mismatch) and returns false when access is denied.</summary>
    protected async Task<bool> RequireAsync(string? role = null)
    {
        await Auth.EnsureLoadedAsync();
        if (Auth.User is null)
        {
            Nav.NavigateTo("login");
            return false;
        }

        if (role is not null && !Auth.User.Roles.Contains(role))
        {
            Nav.NavigateTo("");
            return false;
        }

        return true;
    }

    protected async Task<bool> RunAsync(Func<Task> action, string? success = null)
    {
        Error = null;
        Info = null;
        Busy = true;
        try
        {
            await action();
            Info = success;
            return true;
        }
        catch (ApiException ex)
        {
            Error = ex.Describe();
            return false;
        }
        finally
        {
            Busy = false;
        }
    }

    protected static string NewKey() => Guid.NewGuid().ToString("N");
}
