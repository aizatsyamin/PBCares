namespace PbCares.Portal.Services;

public sealed record EventBanner(string Category, byte[]? Content, string? MimeType);

public interface IEventBannerService
{
    Task<EventBanner?> GetBannerAsync(long eventId, CancellationToken cancellationToken);
}
