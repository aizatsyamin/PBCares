using System.Globalization;
using PbCares.Portal.Presentation;
using Xunit;

namespace PbCares.Portal.Authentication.Tests;

public class EventDateFormatTests
{
    [Theory]
    [InlineData("2026-12-17T01:00:00Z", "2026-12-17T09:00:00Z", false)]
    [InlineData("2026-12-17T15:00:00Z", "2026-12-17T16:00:00Z", true)]
    [InlineData("2026-12-17T16:00:00Z", "2026-12-18T02:00:00Z", false)]
    [InlineData("2026-12-17T01:00:00Z", "2027-12-17T01:00:00Z", true)]
    public void Event_end_includes_date_only_when_malaysia_dates_differ(string startValue, string endValue, bool includesDate)
    {
        var start = DateTimeOffset.Parse(startValue, CultureInfo.InvariantCulture);
        var end = DateTimeOffset.Parse(endValue, CultureInfo.InvariantCulture);

        var expected = includesDate ? $"{Fmt.Date(end)} · {Fmt.Time(end)}" : Fmt.Time(end);
        Assert.Equal(expected, Fmt.EventEnd(start, end));
    }
}
