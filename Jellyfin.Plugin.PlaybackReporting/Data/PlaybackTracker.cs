/*
Copyright(C) 2018

This program is free software: you can redistribute it and/or modify
it under the terms of the GNU General Public License as published by
the Free Software Foundation, either version 3 of the License.

This program is distributed in the hope that it will be useful,
but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
GNU General Public License for more details.

You should have received a copy of the GNU General Public License
along with this program. If not, see<http://www.gnu.org/licenses/>.
*/

using System;

namespace Jellyfin.Plugin.PlaybackReporting.Data;

/// <summary>
/// Counts played time, not wall time or seek position. Keep the existing
/// write throttle for ordinary heartbeats but never delay a pause or resume.
/// Access is serialized by the event monitor.
/// </summary>
public sealed class PlaybackTracker
{
    private static readonly TimeSpan SaveInterval = TimeSpan.FromSeconds(20);
    private readonly TimeProvider _clock;
    private readonly string? _playSessionId;
    private long _lastEvent;
    private long _lastSaved;
    private TimeSpan _played;
    private bool _paused;

    public PlaybackTracker(bool paused, TimeProvider? clock = null, string? playSessionId = null)
    {
        _clock = clock ?? TimeProvider.System;
        _playSessionId = playSessionId;
        Started = _clock.GetLocalNow().LocalDateTime;
        _lastSaved = _lastEvent = _clock.GetTimestamp();
        _paused = paused;
    }

    public DateTime Started { get; }

    public PlaybackInfo? TrackedPlaybackInfo { get; private set; }

    // Older clients and automatic progress events may not carry a play ID.
    public bool Matches(string? playSessionId)
        => string.IsNullOrEmpty(playSessionId) || string.IsNullOrEmpty(_playSessionId) || playSessionId == _playSessionId;

    public void Register(PlaybackInfo info)
    {
        TrackedPlaybackInfo = info;
        Update(_paused, force: true);
    }

    public bool Update(bool paused, bool force = false)
    {
        long now = _clock.GetTimestamp();
        if (!_paused)
        {
            _played += _clock.GetElapsedTime(_lastEvent, now);
        }

        bool changed = paused != _paused;
        _paused = paused;
        _lastEvent = now;
        if (TrackedPlaybackInfo is null || (!force && !changed && _clock.GetElapsedTime(_lastSaved, now) < SaveInterval))
        {
            return false;
        }

        _lastSaved = now;
        TrackedPlaybackInfo.PlaybackDuration = (int)_played.TotalSeconds;
        return true;
    }
}
