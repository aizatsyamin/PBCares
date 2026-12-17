namespace PbCares.Portal.Presentation;

/// <summary>Display helpers. All timestamps are shown in Malaysia time (UTC+8), per FSD §1.</summary>
public static class Fmt
{
    public static readonly TimeSpan Myt = TimeSpan.FromHours(8);

    public static string Date(DateTimeOffset value) => value.ToOffset(Myt).ToString("d MMM yyyy");

    public static string Time(DateTimeOffset value) => value.ToOffset(Myt).ToString("h:mm tt");

    public static string DateTime(DateTimeOffset value) => $"{Date(value)}, {Time(value)}";

    public static string EventEnd(DateTimeOffset start, DateTimeOffset end) =>
        start.ToOffset(Myt).Date == end.ToOffset(Myt).Date
            ? Time(end)
            : $"{Date(end)} · {Time(end)}";

    public static string WithdrawConfirmation(string eventTitle) =>
        $"Withdraw from {eventTitle}? Your place will be released.";

    public static string EventImage(string? bannerUrl, string category) =>
        bannerUrl ?? CategoryImage(category);

    public static string CategoryImage(string category) => category.ToLowerInvariant() switch
    {
        "health" => "/img/categories/health.svg",
        "education" => "/img/categories/education.svg",
        "environment" => "/img/categories/environment.svg",
        _ => "/img/categories/community.svg"
    };
}
