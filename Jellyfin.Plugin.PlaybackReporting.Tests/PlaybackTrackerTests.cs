using System;
using Jellyfin.Plugin.PlaybackReporting.Data;
using Xunit;

namespace Jellyfin.Plugin.PlaybackReporting.Tests;

public sealed class PlaybackTrackerTests
{
    private sealed class Clock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddTicks(_ticks);
        public void Advance(double seconds) => _ticks += TimeSpan.FromSeconds(seconds).Ticks;
    }

    private static PlaybackInfo Play(PlaybackTracker t) => new("play", t.Started, "Web", "Phone", "DirectPlay", "user", "item", "Movie", "Movie");

    [Fact]
    public void PauseAndResumeTakeEffectInsideTheWriteThrottle()
    {
        var time = new Clock();
        var tracker = new PlaybackTracker(false, time);
        var info = Play(tracker);
        time.Advance(20);
        tracker.Register(info);
        Assert.Equal(20, info.PlaybackDuration);
        time.Advance(5);
        Assert.False(tracker.Update(false));
        time.Advance(5);
        Assert.True(tracker.Update(true));
        Assert.Equal(30, info.PlaybackDuration);
        time.Advance(40);
        Assert.True(tracker.Update(false));
        Assert.Equal(30, info.PlaybackDuration);
        time.Advance(40);
        Assert.True(tracker.Update(true, force: true));
        Assert.Equal(70, info.PlaybackDuration);
        Assert.Equal(DateTimeOffset.UnixEpoch.LocalDateTime, info.Date);
    }

    [Fact]
    public void StartingPausedAndPausingDuringQualificationDoNotCountAsWatchTime()
    {
        var time = new Clock();
        var tracker = new PlaybackTracker(true, time);
        time.Advance(4.25);
        Assert.False(tracker.Update(false));
        time.Advance(1.5);
        Assert.False(tracker.Update(true));
        time.Advance(14.25);
        var info = Play(tracker);
        tracker.Register(info);
        Assert.Equal(1, info.PlaybackDuration);
        time.Advance(12);
        Assert.True(tracker.Update(false));
        time.Advance(1.5);
        Assert.True(tracker.Update(true, force: true));
        Assert.Equal(3, info.PlaybackDuration);
    }

    [Fact]
    public void OldStopAndProgressEventsDoNotBelongToAReplay()
    {
        var replay = new PlaybackTracker(false, new Clock(), "new");
        Assert.False(replay.Matches("previous"));
        Assert.True(replay.Matches("new"));
        Assert.True(replay.Matches(null));
        Assert.True(new PlaybackTracker(false, new Clock()).Matches("client"));
    }

    [Fact]
    public void ShortPlayDoesNotRequestAnUpdateBeforeRegistration()
    {
        var time = new Clock();
        var tracker = new PlaybackTracker(false, time);
        time.Advance(8);
        Assert.False(tracker.Update(true, force: true));
        Assert.Null(tracker.TrackedPlaybackInfo);
    }
}
