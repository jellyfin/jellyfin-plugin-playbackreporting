using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jellyfin.Plugin.PlaybackReporting.Api;
using Jellyfin.Plugin.PlaybackReporting.Data;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.IO;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Jellyfin.Plugin.PlaybackReporting.Tests;

public sealed class ReportPeriodTests : IDisposable
{
    private const string Pacific = "America/Los_Angeles";
    private readonly string _user = Guid.NewGuid().ToString("N");
    private readonly string[] _types = ["Movie", "Episode"];
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("reporting-");
    private readonly IServerApplicationPaths _paths = Substitute.For<IServerApplicationPaths>();
    private readonly ActivityRepository _repository;

    static ReportPeriodTests() => SQLitePCL.Batteries_V2.Init();

    public ReportPeriodTests()
    {
        _paths.DataPath.Returns(_directory.FullName);
        _repository = new ActivityRepository(NullLogger<ActivityRepository>.Instance, _paths, Substitute.For<IFileSystem>());
        _repository.Initialize();
    }

    public void Dispose()
    {
        _repository.Dispose();
        _directory.Delete(recursive: true);
    }

    private void Add(DateTime utc, int seconds = 60, string type = "Movie", string? user = null)
    {
        var name = type == "Episode" ? "Test - s01e01 - Pilot" : "Sample";
        _repository.AddPlaybackAction(new PlaybackInfo(Guid.NewGuid().ToString("N"), utc.ToLocalTime(), "Web", "Phone", "DirectPlay", user ?? _user, Guid.NewGuid().ToString("N"), name, type)
        {
            PlaybackDuration = seconds
        });
    }

    [Fact]
    public void AllReportsIncludeTheFinalEveningAndExcludeBothAdjacentDays()
    {
        var period = new ReportPeriod(28, new DateTime(2026, 12, 21), -8, Pacific);
        var midnight = new DateTime(2026, 12, 22, 8, 0, 0, DateTimeKind.Utc);
        Add(midnight.AddDays(-28).AddTicks(-1));
        Add(midnight.AddDays(-28));
        Add(midnight.AddHours(-4), 600, "Episode");
        Add(midnight.AddTicks(-1));
        Add(midnight);
        var ignored = Guid.NewGuid().ToString("N");
        _repository.ManageUserList("add", ignored);
        Add(midnight.AddHours(-1), user: ignored);

        var user = Assert.Single(_repository.GetUserReport(period));
        Assert.Equal(3, user["total_count"]);
        Assert.Equal(720L, user["total_time"]);
        Assert.Equal(midnight.AddTicks(-1), user["latest_date"]);
        Assert.Equal(DateTimeKind.Utc, ((DateTime)user["latest_date"]).Kind);
        var plays = Assert.Single(_repository.GetUsageForDays(period, _types, "count")).Value;
        Assert.Equal(1, plays["2026-11-24"]);
        Assert.Equal(2, plays["2026-12-21"]);
        Assert.Equal(720, _repository.GetHourlyUsageReport(period, _types).Values.Sum());
        Assert.Equal(3, _repository.GetDurationHistogram(period, _types).Values.Sum());
        Assert.Equal(3, Assert.Single(_repository.GetBreakdownReport(period, BreakdownColumn.UserId))["count"]);
        Assert.Equal(1, Assert.Single(_repository.GetTvShowReport(period))["count"]);
        Assert.Equal(2, Assert.Single(_repository.GetMoviesReport(period))["count"]);
        var last = new ReportPeriod(1, period.EndExclusive.AddDays(-1), -8, Pacific);
        var details = _repository.GetUsageForUser(last, _user, _types);
        Assert.Equal(new[] { "8:00 PM", "11:59 PM" }, details.Select(d => d["Time"]));
    }

    [Fact]
    public void MediaTypeFiltersUseTheSameValuesAcrossReports()
    {
        const string type = "Director's cut";
        var start = new DateTime(2026, 11, 24, 12, 0, 0, DateTimeKind.Utc);
        Add(start, 615, type);
        Add(start.AddHours(1));
        var day = new ReportPeriod(1, start, 0, "UTC");
        Assert.Equal(type, Assert.Single(_repository.GetUsageForUser(day, _user, [type]))["Type"]);
        Assert.Equal(1, Assert.Single(_repository.GetUsageForDays(day, [type], "count")).Value["2026-11-24"]);
        Assert.Equal(615, _repository.GetHourlyUsageReport(day, [type]).Values.Sum());
        Assert.Equal(1, _repository.GetDurationHistogram(day, [type])[2]);
        Assert.Empty(_repository.GetUsageForDays(day, [], "count"));
    }

    [Fact]
    public void ConcurrentPlaysCountOnceEachWithoutDuplicatingTheUser()
    {
        var instant = new DateTime(2026, 12, 21, 18, 0, 0, DateTimeKind.Utc);
        var period = new ReportPeriod(1, instant, 0, "UTC");
        Add(instant, 60);
        Add(instant, 900, "Episode");
        var user = Assert.Single(_repository.GetUserReport(period));
        Assert.Equal(2, user["total_count"]);
        Assert.Equal(960L, user["total_time"]);
        Assert.Equal("Test - s01e01 - Pilot", user["item_name"]);
    }

    [Theory]
    [InlineData(3, 8, 8, 23)]
    [InlineData(11, 1, 7, 25)]
    public void ZoneIdHonorsEachMidnightAcrossDst(int month, int day, int hourUtc, int length)
    {
        var start = new DateTime(2026, month, day, hourUtc, 0, 0, DateTimeKind.Utc);
        var period = new ReportPeriod(1, start.Date, 0, Pacific);
        Add(start.AddTicks(-1));
        Add(start);
        Add(start.AddHours(length).AddTicks(-1));
        Add(start.AddHours(length));
        Assert.Equal(2, Assert.Single(_repository.GetUserReport(period))["total_count"]);
    }

    [Fact]
    public void SpringForwardSkipsTheMissingHour()
    {
        var utc = new DateTime(2026, 3, 8, 9, 55, 0, DateTimeKind.Utc);
        Add(utc, 600);
        var usage = _repository.GetHourlyUsageReport(new ReportPeriod(1, utc.Date, 0, Pacific), _types);
        Assert.Equal(300, usage["0-01"]);
        Assert.Equal(300, usage["0-03"]);
        Assert.False(usage.ContainsKey("0-02"));
    }

    [Fact]
    public void MissingOffsetUsesTheServerAndLegacyClientsCanSupplyFractionalOffsets()
    {
        var date = new DateTime(2026, 12, 21);
        var late = date.AddHours(22).ToUniversalTime();
        Add(late);
        var user = Assert.Single(_repository.GetUserReport(new ReportPeriod(1, date, null, null)));
        Assert.Equal(late, user["latest_date"]);
        var instant = new DateTime(2026, 12, 21, 20, 0, 0, DateTimeKind.Utc);
        Assert.Equal(new DateTime(2026, 12, 22, 1, 45, 0), new ReportPeriod(1, date, 5.75f, null).ToReportTime(instant));
        Assert.Equal(instant.AddHours(-8), new ReportPeriod(1, date, -8, "Unknown/Zone").ToReportTime(instant));
    }

    [Fact]
    public void RemovalRequiresTheExactSelectedPlay()
    {
        var start = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        Add(start);
        var period = new ReportPeriod(1, start, 0, "UTC");
        var row = Assert.Single(_repository.GetUsageForUser(period, _user, _types));
        var rowId = long.Parse(row["RowId"], System.Globalization.CultureInfo.InvariantCulture);
        var user = Guid.Parse(_user);
        var item = Guid.Parse(row["Id"]);
        var recorded = row["RecordedAt"];
        Assert.False(_repository.RemovePlay(rowId, user, Guid.NewGuid(), recorded));
        Assert.False(_repository.RemovePlay(rowId, Guid.NewGuid(), item, recorded));
        Assert.False(_repository.RemovePlay(rowId, user, item, "another time"));
        Assert.True(_repository.RemovePlay(rowId, user, item, recorded));
        Assert.False(_repository.RemovePlay(rowId, user, item, recorded));
        Assert.Empty(_repository.GetUserReport(period));
    }

    [Fact]
    public void InvalidDatesAndUnknownBreakdownsAreRejected()
    {
        var config = Substitute.For<IServerConfigurationManager>();
        config.ApplicationPaths.Returns(_paths);
        using var api = new PlaybackReportingActivityController(NullLoggerFactory.Instance, Substitute.For<IFileSystem>(), config, Substitute.For<IUserManager>());
        Assert.IsType<BadRequestObjectResult>(api.GetUserReportData(_user, "2026-02-30", "Movie", 0));
        Assert.IsType<BadRequestObjectResult>(api.GetBreakdownReport("not-a-column", 1, null, 0));
        Assert.IsType<BadRequestObjectResult>(api.GetBreakdownReport("1", 1, null, 0));
    }

    [Fact]
    public void RelativeActivityUsesTheInstantNotTheViewersOffset()
    {
        var then = DateTime.UtcNow.AddMinutes(-32);
        Add(then);
        var config = Substitute.For<IServerConfigurationManager>();
        config.ApplicationPaths.Returns(_paths);
        using var api = new PlaybackReportingActivityController(NullLoggerFactory.Instance, Substitute.For<IFileSystem>(), config, Substitute.For<IUserManager>());
        foreach (var offset in new float[] { -8, 0, 5.5f })
        {
            var result = Assert.IsType<OkObjectResult>(api.GetUserReport(2, null, offset));
            var user = Assert.Single(Assert.IsType<List<Dictionary<string, object>>>(result.Value));
            Assert.Equal("32 minutes", ((string)user["last_seen"]).Trim());
        }
    }
}
