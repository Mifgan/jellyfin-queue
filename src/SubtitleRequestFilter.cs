using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Jellyfin.Plugin.Queue;

/// <summary>Notices subtitle downloads that someone starts from Jellyfin's own screens.</summary>
public sealed class SubtitleRequestFilter : IAsyncActionFilter
{
    private readonly ActivityMonitor _monitor;

    public SubtitleRequestFilter(ActivityMonitor monitor) => _monitor = monitor;

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        // This sees every request to Jellyfin, and only this one is of interest.
        if (context.ActionDescriptor is not ControllerActionDescriptor { ControllerName: "Subtitle", ActionName: "DownloadRemoteSubtitles" }
            || !context.ActionArguments.TryGetValue("itemId", out var value)
            || value is not Guid itemId)
        {
            await next().ConfigureAwait(false);
            return;
        }

        var request = _monitor.BeginDownload(itemId);
        try
        {
            await next().ConfigureAwait(false);
        }
        finally
        {
            _monitor.EndDownload(request);
        }
    }
}
