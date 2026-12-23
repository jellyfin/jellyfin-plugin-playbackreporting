using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text.Json.Serialization;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Session;
using Microsoft.AspNetCore.Http;

namespace Jellyfin.Plugin.PlaybackReporting.Data;

/// <summary>
/// Tie a Jellyfin session to its exact play session. No polling or process
/// enumeration: only inspect an active job when an administrator asks for it.
/// </summary>
public sealed class StreamDiagnostics(IHttpContextAccessor http, ITranscodeManager transcodes)
{
    private sealed record Playback(Guid Item, string? PlaySession, string? Connection, string? Protocol);
    private readonly ConcurrentDictionary<string, Playback> _playing = new();

    public void Observe(PlaybackProgressEventArgs e, bool start = false)
    {
        var sessionId = e.Session?.Id;
        var itemId = e.Item?.Id ?? e.MediaInfo?.Id;
        if (string.IsNullOrEmpty(sessionId) || itemId is null || itemId == Guid.Empty)
        {
            return;
        }

        if (e is PlaybackStopEventArgs)
        {
            if (_playing.TryGetValue(sessionId, out var old) && old.Item == itemId &&
                (string.IsNullOrEmpty(e.PlaySessionId) || e.PlaySessionId == old.PlaySession))
            {
                _playing.TryRemove(new KeyValuePair<string, Playback>(sessionId, old));
            }

            return;
        }

        _playing.TryGetValue(sessionId, out var previous);
        if (start || previous?.Item != itemId)
        {
            previous = null;
        }
        else if (!string.IsNullOrEmpty(previous.PlaySession) && !string.IsNullOrEmpty(e.PlaySessionId) &&
                 e.PlaySessionId != previous.PlaySession)
        {
            // Delayed progress from a previous play must not reassign the new job.
            return;
        }

        if (e.IsAutomated && (previous is null || !string.IsNullOrEmpty(previous.PlaySession)))
        {
            return;
        }

        // Only consume the network category of this player's own HTTP request.
        // A session update may also be automated or arrive via a WebSocket.
        var context = e.IsAutomated ? null : http.HttpContext;
        string? connection = null;
        string? protocol = null;
        if (context?.Request.Path.Value?.Contains("/Sessions/Playing", StringComparison.OrdinalIgnoreCase) == true)
        {
            var peer = context.Connection.RemoteIpAddress;
            if (peer?.IsIPv4MappedToIPv6 == true)
            {
                peer = peer.MapToIPv4();
            }

            bool loopback = peer != null && IPAddress.IsLoopback(peer);
            // Display hints only, never used as a trust decision. Accept just a
            // single forwarded address from a local proxy, not a client chain.
            if (loopback && IPAddress.TryParse(context.Request.Headers["X-Forwarded-For"].ToString(), out var forwarded))
            {
                connection = NetworkLabel(forwarded) + " via proxy";
                protocol = context.Request.Headers["X-Forwarded-Proto"].ToString() switch
                {
                    "https" => "HTTPS",
                    "http" => "HTTP",
                    _ => null
                };
            }
            else if (peer != null && !loopback)
            {
                connection = NetworkLabel(peer);
                protocol = context.Request.IsHttps ? "HTTPS" : "HTTP";
            }
        }

        var update = new Playback(
            itemId.Value,
            string.IsNullOrEmpty(e.PlaySessionId) ? previous?.PlaySession : e.PlaySessionId,
            connection ?? previous?.Connection,
            protocol ?? previous?.Protocol);
        if (start)
        {
            _playing[sessionId] = update;
        }
        else if (previous is null)
        {
            _playing.TryAdd(sessionId, update);
        }
        else if (update != previous)
        {
            _playing.TryUpdate(sessionId, update, previous);
        }
    }

    public void EndSession(object? sender, SessionEventArgs e)
    {
        if (!string.IsNullOrEmpty(e.SessionInfo?.Id))
        {
            _playing.TryRemove(e.SessionInfo.Id, out _);
        }
    }

    public static string NetworkLabel(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address))
        {
            return "Loopback";
        }

        byte[] bytes = address.GetAddressBytes();
        if (bytes.Length == 4)
        {
            bool local = bytes is [10, ..] or [172, >= 16 and <= 31, ..] or [192, 168, ..] or [169, 254, ..];
            return local ? "Private IPv4" : "Remote IPv4";
        }

        return address.IsIPv6LinkLocal || (bytes[0] & 0xfe) == 0xfc ? "Private IPv6" : "Remote IPv6";
    }

    public StreamDetails? Describe(SessionInfo session)
    {
        var item = session.NowPlayingItem;
        if (item == null || string.IsNullOrEmpty(session.Id) ||
            !_playing.TryGetValue(session.Id, out var play) || play.Item != item.Id)
        {
            return null;
        }

        var result = new StreamDetails(session.Id, item.Id, play.Connection, play.Protocol);
        if (string.IsNullOrEmpty(play.PlaySession) || session.TranscodingInfo == null)
        {
            return result;
        }

        try
        {
            var job = transcodes.GetTranscodingJob(play.PlaySession);
            if (job == null || job.PlaySessionId != play.PlaySession || string.IsNullOrEmpty(job.DeviceId) ||
                job.DeviceId != session.DeviceId || job.HasExited || job.Process is not { HasExited: false } process)
            {
                return result;
            }

            if (!string.IsNullOrEmpty(job.MediaSource?.Id) && !string.IsNullOrEmpty(session.PlayState?.MediaSourceId) &&
                !string.Equals(job.MediaSource.Id, session.PlayState.MediaSourceId, StringComparison.OrdinalIgnoreCase))
            {
                return result;
            }

            var details = EncoderDetails.Read(process, job.Type);
            if (!process.HasExited && !job.HasExited && ReferenceEquals(job.Process, process) &&
                _playing.TryGetValue(session.Id, out var current) && current == play)
            {
                return result with { Encoder = details };
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or
            System.ComponentModel.Win32Exception or NotSupportedException or ArgumentException)
        {
            // A job can finish between lookup and inspection, or procfs may be
            // unavailable. Never substitute a GPU based on system utilization.
        }

        return result;
    }
}

public sealed record StreamDetails(
    [property: JsonPropertyName("sessionId")] string SessionId,
    [property: JsonPropertyName("itemId")] Guid ItemId,
    [property: JsonPropertyName("connection")] string? Connection,
    [property: JsonPropertyName("protocol")] string? Protocol,
    [property: JsonPropertyName("encoder")] EncoderDetails? Encoder = null);
