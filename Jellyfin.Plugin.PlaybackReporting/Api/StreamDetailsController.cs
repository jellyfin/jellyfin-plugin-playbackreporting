using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.PlaybackReporting.Data;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.IO;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.PlaybackReporting.Api;

[ApiController]
[Authorize(Policy = Policies.RequiresElevation)]
[Route("user_usage_stats")]
public sealed class StreamDetailsController(
    ISessionManager sessions,
    StreamDiagnostics diagnostics,
    IServerConfigurationManager config,
    IFileSystem fileSystem,
    ILogger<ActivityRepository> logger) : ControllerBase
{
    [HttpGet("stream_details")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public ActionResult<IReadOnlyList<StreamDetails>> GetStreamDetails()
    {
        using var repository = new ActivityRepository(logger, config.ApplicationPaths, fileSystem);
        var ignored = repository.GetUserList().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var since = DateTime.UtcNow.AddMinutes(-1);
        var results = new List<StreamDetails>();
        foreach (var session in sessions.Sessions)
        {
            if (session.UserId == Guid.Empty || ignored.Contains(session.UserId.ToString("N")) ||
                session.NowPlayingItem == null || session.LastPlaybackCheckIn < since)
            {
                continue;
            }

            if (diagnostics.Describe(session) is { } detail)
            {
                results.Add(detail);
            }
        }

        return Ok(results);
    }
}
