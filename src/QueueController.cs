using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.Queue;

/// <summary>Read by the dashboard page. Administrators only.</summary>
[ApiController]
[Authorize(Policy = Policies.RequiresElevation)]
[Route("Queue")]
public class QueueController : ControllerBase
{
    private readonly ActivityMonitor _monitor;

    public QueueController(ActivityMonitor monitor) => _monitor = monitor;

    [HttpGet("Status")]
    public ActionResult<Status> GetStatus() => _monitor.GetStatus();
}
