// Core service contracts used by the Staff Portal (FSD 02 §2). PbCares.Core does not exist yet,
// so these mirror its public shapes; the in-memory implementations live in Core/Fakes.cs.
namespace PbCares.Core;

public sealed record Error(string Code, string Message, IDictionary<string, string>? Fields = null);

public sealed record Result<T>(bool Success, T? Data, Error? Error)
{
    public static Result<T> Ok(T data) => new(true, data, null);
    public static Result<T> Fail(string code, string message, IDictionary<string, string>? fields = null) =>
        new(false, default, new Error(code, message, fields));
}

public sealed record Paged<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

public enum RegistrationStatus { Confirmed, Waitlisted, Withdrawn, Removed, Cancelled }

public enum EligibilityBadge { Eligible, NotEligible, Unknown }

public sealed record StaffProfile(
    string StaffId, string Name, string Region, string Hoe, string RmOffice,
    string Branch, string Division, string Subsidiary, string State);

public sealed record Category(int CategoryId, string Name);

public sealed record EventFilter(
    string? Search, int? CategoryId, string? State, DateOnly? From, DateOnly? To, bool OnlyEligible);

public enum EventSort { SoonestDate, LatestDate, TitleAz, MostSpotsLeft }

public sealed record EventCard(
    long EventId, string Title, string Category, DateTimeOffset StartAt, DateTimeOffset EndAt,
    string State, string Venue, string FrequencyLabel, int Capacity, int ConfirmedCount,
    EligibilityBadge Eligibility, string? IneligibleReason, string DisplayState,
    RegistrationStatus? MyStatus, DateTimeOffset RegistrationOpenAt, DateTimeOffset RegistrationCloseAt,
    string Contact, string? BannerUrl = null);

public sealed record EventDetail(
    EventCard Card, string Description, DateTimeOffset WithdrawByAt,
    long? MyRegistrationId, DateTimeOffset? RegisteredAt);

public sealed record RegistrationResult(long RegistrationId, RegistrationStatus Status, int? WaitlistPosition);

public sealed record MyRegistration(
    long RegistrationId, long EventId, string Title, DateTimeOffset StartAt, DateTimeOffset EndAt,
    string Venue, RegistrationStatus Status, DateTimeOffset WithdrawByAt, bool CanWithdraw,
    decimal? RecognisedHours);

public interface ICurrentUser
{
    bool IsAuthenticated { get; }
    string StaffId { get; }
    string? DisplayName { get; }
    bool IsCrAdmin { get; }
    StaffProfile? Profile { get; }
    Task InitialiseAsync();
}

public interface IClock
{
    DateTimeOffset Now { get; }
}

public interface IHrCoreClient
{
    Task<StaffProfile?> GetProfileAsync(string staffId);
}

public interface IEventService
{
    Task<Result<Paged<EventCard>>> ListPublishedAsync(EventFilter filter, int page, EventSort sort = EventSort.SoonestDate);
    Task<Result<EventDetail>> GetForStaffAsync(long eventId);
    Task<Result<IReadOnlyList<Category>>> GetCategoriesAsync();
}

public interface IRegistrationService
{
    Task<Result<RegistrationResult>> RegisterAsync(long eventId, string contactNo);
    Task<Result<bool>> WithdrawAsync(long registrationId);
    Task<Result<IReadOnlyList<MyRegistration>>> GetMineAsync(bool upcoming);
}
