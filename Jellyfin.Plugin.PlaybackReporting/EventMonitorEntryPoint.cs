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
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.PlaybackReporting.Data;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.IO;
using MediaBrowser.Model.Session;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.PlaybackReporting
{
    public class EventMonitorEntryPoint : IHostedService, IDisposable
    {
        private readonly ISessionManager _sessionManager;
        private readonly StreamDiagnostics _diagnostics;
        private readonly IServerConfigurationManager _config;
        private readonly ILogger<EventMonitorEntryPoint> _logger;
        private readonly ILoggerFactory _loggerFactory;
        private readonly IFileSystem _fileSystem;
        private readonly Dictionary<string, PlaybackTracker> _trackers = new();
        private readonly CancellationTokenSource _shutdown = new();
        private IActivityRepository? _repository;

        public EventMonitorEntryPoint(
            ISessionManager sessionManager,
            IServerConfigurationManager config,
            ILoggerFactory loggerFactory,
            IFileSystem fileSystem,
            StreamDiagnostics diagnostics)
        {
            _diagnostics = diagnostics;
            _loggerFactory = loggerFactory;
            _logger = loggerFactory.CreateLogger<EventMonitorEntryPoint>();
            _sessionManager = sessionManager;
            _config = config;
            _fileSystem = fileSystem;
        }

        private static string TrackerKey(PlaybackProgressEventArgs e)
            => $"{e.DeviceId}-{e.Users[0].Id:N}-{e.Item.Id:N}";

        private void SessionManager_PlaybackProgress(object? sender, PlaybackProgressEventArgs e)
        {
            if (e.Users.Count == 0 || e.Item is null)
            {
                return;
            }

            _diagnostics.Observe(e);
            var key = TrackerKey(e);
            lock (_trackers)
            {
                if (_trackers.TryGetValue(key, out var tracker) && tracker.Matches(e.PlaySessionId) && tracker.Update(e.IsPaused))
                {
                    _repository?.UpdatePlaybackAction(tracker.TrackedPlaybackInfo!);
                }
            }
        }

        private void SessionManager_PlaybackStop(object? sender, PlaybackStopEventArgs e)
        {
            if (e.Users.Count == 0 || e.Item is null)
            {
                return;
            }

            _diagnostics.Observe(e);
            var key = TrackerKey(e);
            lock (_trackers)
            {
                if (_trackers.TryGetValue(key, out var tracker) && tracker.Matches(e.PlaySessionId))
                {
                    FinishTracking(key);
                }
            }
        }

        private void FinishTracking(string key)
        {
            if (_trackers.Remove(key, out var tracker) && tracker.Update(paused: true, force: true))
            {
                _repository?.UpdatePlaybackAction(tracker.TrackedPlaybackInfo!);
            }
        }

        private void SessionManager_PlaybackStart(object? sender, PlaybackProgressEventArgs e)
        {
            if (e.MediaInfo is null || e.Item is null || e.Item.IsThemeMedia || e.Users.Count == 0)
            {
                return;
            }

            _diagnostics.Observe(e, start: true);
            var key = TrackerKey(e);
            var tracker = new PlaybackTracker(e.IsPaused, playSessionId: e.PlaySessionId);
            lock (_trackers)
            {
                FinishTracking(key);
                _trackers.Add(key, tracker);
            }

            // Keep the 20-second qualification rule for short plays. A timer
            // for an earlier start must not claim a later replay of the item.
            _ = RegisterPlaybackAsync(e, key, tracker, _shutdown.Token);
        }

        private async Task RegisterPlaybackAsync(
            PlaybackProgressEventArgs e,
            string key,
            PlaybackTracker tracker,
            CancellationToken cancellationToken)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(20), cancellationToken).ConfigureAwait(false);
                var session = _sessionManager.GetSession(e.DeviceId, e.ClientName, string.Empty);
                if (session?.NowPlayingItem?.Id != e.Item.Id || session.UserId != e.Users[0].Id)
                {
                    return;
                }

                var method = session.PlayState?.PlayMethod;
                var description = method?.ToString() ?? "na";
                if (method == PlayMethod.Transcode && session.TranscodingInfo is { } transcode)
                {
                    var video = transcode.IsVideoDirect ? "direct" : transcode.VideoCodec;
                    var audio = transcode.IsAudioDirect ? "direct" : transcode.AudioCodec;
                    description += $" (v:{video} a:{audio})";
                }

                var info = new PlaybackInfo(
                    id: Guid.NewGuid().ToString("N"),
                    date: tracker.Started,
                    clientName: e.ClientName,
                    deviceName: e.DeviceName,
                    playbackMethod: description,
                    userId: session.UserId.ToString("N"),
                    itemId: e.Item.Id.ToString("N"),
                    itemName: GetItemName(e.Item),
                    itemType: e.MediaInfo.Type.ToString());

                lock (_trackers)
                {
                    if (_trackers.TryGetValue(key, out var current) && ReferenceEquals(current, tracker))
                    {
                        tracker.Register(info);
                        _repository?.AddPlaybackAction(info);
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The service stopped during the qualification period.
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not register playback");
            }
        }

        private static string GetItemName(BaseItem item)
        {
            string item_name = "Not Known";

            if (item == null)
            {
                return item_name;
            }

            if (typeof(Episode) == item.GetType())
            {
                if (item is Episode epp_item)
                {
                    string season_no = "00";
                    if (epp_item.Season != null && epp_item.Season.IndexNumber != null)
                    {
                        season_no = $"{epp_item.Season.IndexNumber:D2}";
                    }
                    string epp_no = "00";
                    if (epp_item.IndexNumber != null)
                    {
                        epp_no = $"{epp_item.IndexNumber:D2}";
                    }
                    item_name = epp_item.Series.Name + " - s" + season_no + "e" + epp_no + " - " + epp_item.Name;
                }
            }
            else if (typeof(Audio) == item.GetType())
            {
                Audio? audio_item = item as Audio;
                string artist = "Not Known";
                var albumArtists = audio_item?.AlbumArtists;
                if (albumArtists != null && albumArtists.Count > 0)
                {
                    artist = string.Join(", ", albumArtists);
                }
                string album = "Not Known";
                if(string.IsNullOrEmpty(audio_item?.Album) == false)
                {
                    album = audio_item.Album;
                }
                item_name = artist + " - " + audio_item?.Name + " (" + album + ")";
            }
            else
            {
                item_name = item.Name;
            }

            return item_name;
        }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            _logger.LogInformation("EventMonitorEntryPoint Running");
            var repo = new ActivityRepository(_loggerFactory.CreateLogger<ActivityRepository>(), _config.ApplicationPaths, _fileSystem);
            repo.Initialize();
            _repository = repo;

            _sessionManager.SessionEnded += _diagnostics.EndSession;
            _sessionManager.PlaybackStart += SessionManager_PlaybackStart;
            _sessionManager.PlaybackStopped += SessionManager_PlaybackStop;
            _sessionManager.PlaybackProgress += SessionManager_PlaybackProgress;

            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            _sessionManager.SessionEnded -= _diagnostics.EndSession;
            _sessionManager.PlaybackStart -= SessionManager_PlaybackStart;
            _sessionManager.PlaybackStopped -= SessionManager_PlaybackStop;
            _sessionManager.PlaybackProgress -= SessionManager_PlaybackProgress;
            _shutdown.Cancel();
            lock (_trackers)
            {
                _trackers.Clear();
            }

            return Task.CompletedTask;
        }

        public void Dispose()
        {
            _shutdown.Dispose();
            _repository?.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
