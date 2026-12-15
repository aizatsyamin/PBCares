// In-memory implementations of the Core contracts so the Portal runs before PbCares.Core is available.
namespace PbCares.Core;

using PbCares.Portal.Presentation;

public sealed class SystemClock : IClock
{
    public DateTimeOffset Now => DateTimeOffset.UtcNow;
}

/// <summary>Shared in-memory data. Singleton, so registrations persist across circuits while the app runs.</summary>
public sealed class FakeStore
{
    private readonly object _lock = new();
    private long _nextRegistrationId;

    public static readonly IReadOnlyDictionary<string, StaffProfile> Staff = new Dictionary<string, StaffProfile>
    {
        ["abc12345"] = new("abc12345", "Aisha Rahman", "Central", "HOE Central", "KL Office",
            "Kuala Lumpur Main", "Consumer Banking", "PB Bank", "Selangor"),
        ["xyz67890"] = new("xyz67890", "Daniel Lee", "Sabah", "HOE Sabah", "Kota Kinabalu Office",
            "Kota Kinabalu Main", "Commercial", "PB Bank", "Sabah"),
        ["pqr11111"] = new("pqr11111", "Priya Nair", "Central", "HOE Central", "Penang Office",
            "Penang Main", "Operations", "PB Bank", "Penang"),
    };

    // DEV ONLY: sign-in passwords for the fake accounts (username = staff ID). Replace with bank SSO before go-live.
    public static readonly IReadOnlyDictionary<string, string> DevPasswords = new Dictionary<string, string>
    {
        ["abc12345"] = "Password123",
        ["xyz67890"] = "Password123",
        ["pqr11111"] = "Password123",
    };

    public static readonly IReadOnlyList<Category> Categories = new List<Category>
    {
        new(1, "Environment"), new(2, "Education"), new(3, "Health"), new(4, "Community"),
    };

    /// <summary>Toggle to simulate HR-core being down (eligibility Unknown).</summary>
    public static bool HrCoreAvailable { get; set; } = true;

    public List<FakeEvent> Events { get; } = new();
    public List<FakeRegistration> Registrations { get; } = new();
    public object Sync { get; } = new();

    public FakeStore(IClock clock)
    {
        var now = clock.Now;
        var nowMyt = now.ToOffset(Fmt.Myt);
        DateTimeOffset At(int days, int hour) =>
            new(nowMyt.Date.AddDays(days).AddHours(hour), Fmt.Myt);

        Events.AddRange(new[]
        {
            new FakeEvent(1, "Beach clean-up at Teluk Kumbar", 1, "Penang", "Teluk Kumbar beach", "One-off",
                At(7, 9), At(7, 13), 20, At(-14, 0), At(6, 23), null, "Scheduled", "Ms Lim, ext 2231"),
            new FakeEvent(2, "Food bank packing", 4, "Selangor", "Community hub, Shah Alam", "One-off",
                At(5, 14), At(5, 17), 10, At(-10, 0), At(4, 23), null, "Scheduled", "Mr Tan, ext 2110"),
            new FakeEvent(3, "Sabah reading programme", 2, "Sabah", "Kota Kinabalu library", "Recurring",
                At(9, 9), At(9, 12), 15, At(-7, 0), At(8, 23), "Sabah", "Scheduled", "Ms Jane, ext 3005"),
            new FakeEvent(4, "Blood donation drive", 3, "Selangor", "Hospital blood bank", "One-off",
                At(2, 9), At(2, 12), 30, At(-20, 0), At(-1, 23), null, "Scheduled", "Dr Ong, ext 4410"),
            new FakeEvent(5, "Tree planting (in progress)", 1, "Penang", "Bukit Jambul", "One-off",
                now.AddHours(-1), now.AddHours(3), 25, now.AddDays(-5), now.AddHours(-2), null, "Scheduled", "Ms Lim, ext 2231"),
            new FakeEvent(6, "Charity run", 4, "Selangor", "Dataran Merdeka", "Recurring",
                At(20, 7), At(20, 10), 200, At(3, 8), At(19, 23), null, "Scheduled", "Mr Tan, ext 2110"),
            new FakeEvent(7, "Literacy camp", 2, "Penang", "Penang Community Centre", "One-off",
                At(-2, 9), At(-2, 13), 40, At(-20, 0), At(-3, 23), null, "Completed", "Ms Jane, ext 3005"),
        });

        // Extra open events so the list spans several pages (9 per page) for testing sort and pagination.
        string[] titles =
        {
            "Mangrove replanting", "Coding club for kids", "Health screening day", "Old folks home visit",
            "River clean-up", "Exam prep tutoring", "Mental health talk", "Soup kitchen shift",
            "Recycling drive", "Library book sorting", "First aid workshop", "Orphanage art day",
            "Park restoration", "English reading buddies", "Fun run marshals", "Flood relief packing",
            "Hill trail clean-up", "Financial literacy class",
        };
        string[] states = { "Selangor", "Penang", "Sabah" };
        for (var i = 0; i < titles.Length; i++)
        {
            var days = 3 + i * 2;
            var state = states[i % states.Length];
            Events.Add(new FakeEvent(8 + i, titles[i], i % 4 + 1, state, $"{state} community venue",
                i % 3 == 0 ? "Recurring" : "One-off", At(days, 8 + i % 4), At(days, 11 + i % 4), 10 + i * 5 % 45,
                At(-5, 0), At(days - 1, 23), null, "Scheduled", "Ms Lim, ext 2231"));
        }

        var phone = "+60123456789";
        Registrations.AddRange(new[]
        {
            // abc12345: confirmed for event 1, removed from event 4, attended event 7 (3.25 hrs recognised).
            new FakeRegistration(1, 1, "abc12345", RegistrationStatus.Confirmed, phone, now.AddDays(-1), null),
            new FakeRegistration(2, 4, "abc12345", RegistrationStatus.Removed, phone, now.AddDays(-10), null),
            new FakeRegistration(3, 7, "abc12345", RegistrationStatus.Confirmed, phone, now.AddDays(-20), 3.25m),
            // Event 2 is at capacity (10 confirmed) so it shows Full.
            new FakeRegistration(4, 2, "xyz67890", RegistrationStatus.Confirmed, "+60198765432", now.AddDays(-1), null),
            new FakeRegistration(5, 2, "pqr11111", RegistrationStatus.Confirmed, "+60111111111", now.AddDays(-1), null),
        });
        for (var i = 0; i < 8; i++)
            Registrations.Add(new FakeRegistration(6 + i, 2, $"fil{i:00000}", RegistrationStatus.Confirmed, "+60100000000", now.AddDays(-1), null));
        _nextRegistrationId = 100;
    }

    public long NextRegistrationId() => Interlocked.Increment(ref _nextRegistrationId);

    public object Lock => _lock;
}

public sealed record FakeEvent(
    long Id, string Title, int CategoryId, string State, string Venue, string Frequency,
    DateTimeOffset StartAt, DateTimeOffset EndAt, int Capacity,
    DateTimeOffset RegistrationOpenAt, DateTimeOffset RegistrationCloseAt,
    string? EligibleRegion, string DisplayState, string Contact)
{
    public const int WithdrawalCutoffHours = 24;
    public DateTimeOffset WithdrawByAt => StartAt.AddHours(-WithdrawalCutoffHours);
    public string CategoryName => FakeStore.Categories.First(c => c.CategoryId == CategoryId).Name;
    public string Description => $"{Title} at {Venue}. Please wear closed shoes and bring your own water bottle.";
}

public sealed record FakeRegistration(
    long Id, long EventId, string StaffId, RegistrationStatus Status, string ContactNo,
    DateTimeOffset RegisteredAt, decimal? RecognisedHours);

public sealed class FakeHrCoreClient : IHrCoreClient
{
    public Task<StaffProfile?> GetProfileAsync(string staffId) =>
        Task.FromResult(FakeStore.HrCoreAvailable ? FakeStore.Staff.GetValueOrDefault(staffId) : null);
}

public sealed class FakeEventService(FakeStore store, ICurrentUser user, IClock clock) : IEventService
{
    public Task<Result<IReadOnlyList<Category>>> GetCategoriesAsync() =>
        Task.FromResult(Result<IReadOnlyList<Category>>.Ok(FakeStore.Categories));

    public Task<Result<Paged<EventCard>>> ListPublishedAsync(EventFilter filter, int page, EventSort sort = EventSort.SoonestDate)
    {
        const int pageSize = 9;
        var matched = Cards().Where(c => Matches(c, filter, clock.Now));
        var cards = (sort switch
        {
            EventSort.LatestDate => matched.OrderByDescending(c => c.StartAt),
            EventSort.TitleAz => matched.OrderBy(c => c.Title, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.StartAt),
            EventSort.MostSpotsLeft => matched.OrderByDescending(c => c.Capacity - c.ConfirmedCount).ThenBy(c => c.StartAt),
            _ => matched.OrderBy(c => c.StartAt),
        }).ThenBy(c => c.EventId).ToList();
        var totalPages = Math.Max(1, (int)Math.Ceiling(cards.Count / (double)pageSize));
        page = Math.Clamp(page, 1, totalPages);
        var items = cards.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        return Task.FromResult(Result<Paged<EventCard>>.Ok(new Paged<EventCard>(items, page, pageSize, cards.Count)));
    }

    public Task<Result<EventDetail>> GetForStaffAsync(long eventId)
    {
        var card = Cards().FirstOrDefault(c => c.EventId == eventId);
        if (card is null)
            return Task.FromResult(Result<EventDetail>.Fail("NOT_FOUND", "Event not found."));

        var ev = store.Events.First(e => e.Id == eventId);
        var reg = ActiveRegistrations(eventId).FirstOrDefault();
        return Task.FromResult(Result<EventDetail>.Ok(new EventDetail(card, ev.Description, ev.WithdrawByAt,
            reg?.Id, reg?.RegisteredAt)));
    }

    internal List<EventCard> Cards()
    {
        var now = clock.Now;
        var cards = new List<EventCard>();
        lock (store.Lock)
        {
            foreach (var ev in store.Events)
            {
                var confirmed = store.Registrations.Count(r => r.EventId == ev.Id && r.Status == RegistrationStatus.Confirmed);
                var mine = ActiveRegistrations(ev.Id).FirstOrDefault();
                cards.Add(new EventCard(
                    ev.Id, ev.Title, ev.CategoryName, ev.StartAt, ev.EndAt, ev.State, ev.Venue, ev.Frequency,
                    ev.Capacity, confirmed, Eligibility(ev), IneligibleReason(ev), DisplayStateFor(ev, now),
                    mine?.Status, ev.RegistrationOpenAt, ev.RegistrationCloseAt, ev.Contact));
            }
        }
        return cards;
    }

    /// <summary>Registrations for the current staff member on an event, excluding withdrawn rows.</summary>
    internal List<FakeRegistration> ActiveRegistrations(long eventId)
    {
        if (!user.IsAuthenticated) return new();
        lock (store.Lock)
        {
            return store.Registrations
                .Where(r => r.EventId == eventId && r.StaffId == user.StaffId && r.Status != RegistrationStatus.Withdrawn)
                .ToList();
        }
    }

    private EligibilityBadge Eligibility(FakeEvent ev)
    {
        if (!user.IsAuthenticated || !FakeStore.HrCoreAvailable) return EligibilityBadge.Unknown;
        if (ev.EligibleRegion is null) return EligibilityBadge.Eligible;
        return user.Profile?.Region == ev.EligibleRegion ? EligibilityBadge.Eligible : EligibilityBadge.NotEligible;
    }

    private static string? IneligibleReason(FakeEvent ev) =>
        ev.EligibleRegion is null ? null : $"{ev.EligibleRegion} staff";

    private static string DisplayStateFor(FakeEvent ev, DateTimeOffset now) =>
        now >= ev.StartAt && now <= ev.EndAt ? "InProgress" : ev.DisplayState;

    private static bool Matches(EventCard c, EventFilter f, DateTimeOffset now)
    {
        if (!string.IsNullOrWhiteSpace(f.Search) &&
            !c.Title.Contains(f.Search, StringComparison.OrdinalIgnoreCase)) return false;
        if (f.CategoryId is int cat && !string.Equals(c.Category, FakeStore.Categories.First(x => x.CategoryId == cat).Name, StringComparison.Ordinal)) return false;
        if (!string.IsNullOrEmpty(f.State) && !string.Equals(c.State, f.State, StringComparison.OrdinalIgnoreCase)) return false;
        var startDay = DateOnly.FromDateTime(c.StartAt.ToOffset(Fmt.Myt).DateTime);
        if (f.From is DateOnly from && startDay < from) return false;
        if (f.To is DateOnly to && startDay > to) return false;
        // "Can join" = the card would show an enabled Register now (§6.1.4): eligible, open, not full, not already registered.
        if (f.OnlyEligible && CardActionRules.Describe(c, now).State != ActionState.Open) return false;
        return true;
    }
}

public sealed class FakeRegistrationService(FakeStore store, ICurrentUser user, IClock clock, FakeEventService events)
    : IRegistrationService
{
    public Task<Result<RegistrationResult>> RegisterAsync(long eventId, string contactNo)
    {
        if (!MalaysianMobile.TryNormalise(contactNo, out var e164))
            return Task.FromResult(Result<RegistrationResult>.Fail("VALIDATION_FAILED",
                "Enter a valid Malaysian mobile number.",
                new Dictionary<string, string> { ["contactNo"] = "Enter a valid Malaysian mobile number." }));

        var card = events.Cards().FirstOrDefault(c => c.EventId == eventId);
        if (card is null)
            return Task.FromResult(Result<RegistrationResult>.Fail("NOT_FOUND", "Event not found."));

        var action = CardActionRules.Describe(card, clock.Now);
        if (action.Blocks)
        {
            var (code, message) = action.State switch
            {
                ActionState.Confirmed => ("ALREADY_REGISTERED", "You are already registered for this event."),
                ActionState.Removed => ("REMOVED_BY_ORGANISER", action.Message!),
                ActionState.Cancelled => ("EVENT_CANCELLED", "This event has been cancelled."),
                ActionState.NotEligible => ("NOT_ELIGIBLE", action.Message!),
                ActionState.Opens => ("REGISTRATION_NOT_OPEN", action.Message!),
                ActionState.Closed => ("REGISTRATION_CLOSED", "Registration for this event has closed."),
                ActionState.Full => ("EVENT_FULL", "This event is full."),
                _ => ("VALIDATION_FAILED", "Registration is not available."),
            };
            return Task.FromResult(Result<RegistrationResult>.Fail(code, message));
        }

        // The eligibility-unknown case is blocked here, because we cannot confirm eligibility without HR-core.
        if (action.State == ActionState.EligibilityUnknown)
            return Task.FromResult(Result<RegistrationResult>.Fail("HCMS_UNAVAILABLE",
                "We can't check your eligibility right now. Please try again later."));

        lock (store.Lock)
        {
            var id = store.NextRegistrationId();
            store.Registrations.Add(new FakeRegistration(id, eventId, user.StaffId,
                RegistrationStatus.Confirmed, e164, clock.Now, null));
            return Task.FromResult(Result<RegistrationResult>.Ok(
                new RegistrationResult(id, RegistrationStatus.Confirmed, null)));
        }
    }

    public Task<Result<bool>> WithdrawAsync(long registrationId)
    {
        lock (store.Lock)
        {
            var index = store.Registrations.FindIndex(r => r.Id == registrationId && r.StaffId == user.StaffId);
            if (index < 0 || store.Registrations[index].Status != RegistrationStatus.Confirmed)
                return Task.FromResult(Result<bool>.Fail("NOT_FOUND", "Registration not found."));

            var reg = store.Registrations[index];
            var ev = store.Events.First(e => e.Id == reg.EventId);
            if (clock.Now >= ev.WithdrawByAt)
                return Task.FromResult(Result<bool>.Fail("WITHDRAWAL_CUTOFF_PASSED",
                    $"Withdrawal closed on {Fmt.Date(ev.WithdrawByAt)}. Please contact {ev.Contact}."));

            store.Registrations[index] = reg with { Status = RegistrationStatus.Withdrawn };
            return Task.FromResult(Result<bool>.Ok(true));
        }
    }

    public Task<Result<IReadOnlyList<MyRegistration>>> GetMineAsync(bool upcoming)
    {
        var now = clock.Now;
        var rows = new List<MyRegistration>();
        lock (store.Lock)
        {
            foreach (var reg in store.Registrations.Where(r => r.StaffId == user.StaffId))
            {
                var ev = store.Events.First(e => e.Id == reg.EventId);
                if ((ev.EndAt > now) != upcoming) continue;
                var canWithdraw = reg.Status == RegistrationStatus.Confirmed && now < ev.WithdrawByAt;
                rows.Add(new MyRegistration(reg.Id, ev.Id, ev.Title, ev.StartAt, ev.EndAt, ev.Venue,
                    reg.Status, ev.WithdrawByAt, canWithdraw, reg.RecognisedHours));
            }
        }
        IReadOnlyList<MyRegistration> ordered = upcoming
            ? rows.OrderBy(r => r.StartAt).ToList()
            : rows.OrderByDescending(r => r.StartAt).ToList();
        return Task.FromResult(Result<IReadOnlyList<MyRegistration>>.Ok(ordered));
    }
}
