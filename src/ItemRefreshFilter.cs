using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;

namespace Jellyfin.Plugin.Queue;

/// <summary>Notices "Refresh metadata" requests, the only sign of a single item being refreshed.</summary>
public sealed class ItemRefreshFilter : IAsyncActionFilter
{
    private readonly ActivityMonitor _monitor;

    public ItemRefreshFilter(ActivityMonitor monitor) => _monitor = monitor;

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var asked = DateTime.UtcNow;
        var executed = await next().ConfigureAwait(false);

        // Only a request Jellyfin accepted counts.
        if (context.ActionDescriptor is ControllerActionDescriptor { ControllerName: "ItemRefresh", ActionName: "RefreshItem" }
            && context.ActionArguments.TryGetValue("itemId", out var value)
            && value is Guid itemId
            && executed.Exception is null
            && executed.Result is IStatusCodeActionResult { StatusCode: >= 200 and < 300 })
        {
            _monitor.ItemRefreshRequested(itemId, asked);
        }
    }
}
