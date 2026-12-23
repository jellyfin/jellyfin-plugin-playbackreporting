using System;
using System.Globalization;
using SQLitePCL.pretty;

namespace Jellyfin.Plugin.PlaybackReporting.Data;

/// <summary>
/// A range of whole calendar days in the viewer's time zone. PlaybackActivity
/// stores local server wall times, while ReadDateTime returns UTC instants.
/// Convert only at those boundaries; never adjust an instant for elapsed time.
/// </summary>
public sealed class ReportPeriod
{
    // The longest range exposed by the existing "All" filter is 50 years.
    public const int MaximumDays = 18250;
    private readonly TimeZoneInfo _zone;

    public ReportPeriod(int days, DateTime? endDate, float? timezoneOffset, string? timeZoneId)
    {
        // Prefer the browser's zone so the two boundaries can have different
        // offsets. Older clients supply hours east of UTC, including fractions.
        if (!string.IsNullOrEmpty(timeZoneId) && TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out var zone))
        {
            _zone = zone;
        }
        else if (timezoneOffset is >= -14 and <= 14)
        {
            var offset = TimeSpan.FromMinutes(Math.Round(timezoneOffset.Value * 60));
            _zone = TimeZoneInfo.CreateCustomTimeZone("Client", offset, "Client", "Client");
        }
        else
        {
            _zone = TimeZoneInfo.Local;
        }

        var lastDay = DateTime.SpecifyKind((endDate ?? ToReportTime(DateTime.UtcNow)).Date, DateTimeKind.Unspecified);
        int precedingDays = Math.Clamp(days, 1, MaximumDays) - 1;
        FirstDay = lastDay < DateTime.MinValue.AddDays(precedingDays) ? DateTime.MinValue : lastDay.AddDays(-precedingDays);
        EndExclusive = lastDay.AddDays(1);
    }

    public DateTime FirstDay { get; }

    public DateTime EndExclusive { get; }

    public DateTime ToReportTime(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(utc, _zone);

    internal void BindDates(IStatement statement)
    {
        statement.TryBind("@start_date", ServerBoundary(FirstDay));
        statement.TryBind("@end_date", ServerBoundary(EndExclusive));
    }

    private string ServerBoundary(DateTime midnight)
    {
        // In some zones the clocks advance at midnight. Use the first valid
        // local minute. The SQL upper bound is exclusive, including fractional
        // seconds of the final day without leaking into the next day.
        while (_zone.IsInvalidTime(midnight))
        {
            midnight = midnight.AddMinutes(1);
        }

        var serverTime = TimeZoneInfo.ConvertTime(midnight, _zone, TimeZoneInfo.Local);
        return serverTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    }
}
