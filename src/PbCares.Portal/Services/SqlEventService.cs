using System.Data;
using Microsoft.Data.SqlClient;
using PbCares.Core;
using PbCares.Portal.Presentation;

namespace PbCares.Portal.Services;

public sealed class SqlEventService(IConfiguration configuration, ICurrentUser user, IClock clock, ILogger<SqlEventService> logger) : IEventService, IRegistrationService, IEventBannerService
{
    private SqlConnection Connection() => new(configuration.GetConnectionString("Events")
        ?? throw new InvalidOperationException("The Events connection string is not configured."));

    private sealed record EventRow(EventCard Card, int CategoryId, string Description, DateTimeOffset WithdrawBy,
        long? RegistrationId, DateTimeOffset? RegisteredAt);

    public async Task<Result<IReadOnlyList<Category>>> GetCategoriesAsync()
    {
        await using var connection = Connection();
        await connection.OpenAsync();
        await using var command = new SqlCommand("SELECT category_id, name FROM dbo.Cares_EVENT_CATEGORY WHERE is_active = 1 ORDER BY name", connection);
        await using var reader = await command.ExecuteReaderAsync();
        var categories = new List<Category>();
        while (await reader.ReadAsync()) categories.Add(new(reader.GetInt32(0), reader.GetString(1)));
        return Result<IReadOnlyList<Category>>.Ok(categories);
    }

    private async Task<List<EventRow>> ReadEventsAsync(SqlConnection connection, SqlTransaction? transaction = null, long? eventId = null, bool lockEvent = false)
    {
        var rows = new List<EventRow>();
        var rules = new Dictionary<long, List<(string Field, string Value)>>();
        var sql = $"""
            SELECT e.event_id, e.title, e.category_id, c.name, e.start_at, e.end_at, e.state, e.venue,
                   e.frequency_label, e.capacity, e.confirmed_count, e.registration_open_at, e.registration_close_at,
                   e.contact, e.description, e.withdrawal_cutoff_hours, r.registration_id, r.status, r.registered_at
            FROM dbo.Cares_EVENT e {(lockEvent ? "WITH (UPDLOCK, ROWLOCK)" : "")}
            JOIN dbo.Cares_EVENT_CATEGORY c ON c.category_id = e.category_id
            OUTER APPLY (SELECT TOP (1) registration_id, status, registered_at FROM dbo.Cares_REGISTRATION
                         WHERE event_id = e.event_id AND staff_id = @staff AND status IN ('CONFIRMED','WAITLISTED','REMOVED')
                         ORDER BY CASE status WHEN 'REMOVED' THEN 0 ELSE 1 END, registration_id DESC) r
            WHERE e.status = 'PUBLISHED' AND (@eventId IS NULL OR e.event_id = @eventId);
            SELECT event_id, field, value FROM dbo.Cares_EVENT_ELIGIBILITY_RULE
            WHERE is_active = 1 AND (@eventId IS NULL OR event_id = @eventId);
            """;
        await using var command = new SqlCommand(sql, connection, transaction);
        command.Parameters.Add("@staff", SqlDbType.VarChar, 20).Value = user.IsAuthenticated ? user.StaffId : DBNull.Value;
        command.Parameters.Add("@eventId", SqlDbType.BigInt).Value = eventId is long selectedId ? selectedId : DBNull.Value;
        await using var reader = await command.ExecuteReaderAsync();
        var raw = new List<(long Id, string Title, int CategoryId, string Category, DateTimeOffset Start, DateTimeOffset End,
            string State, string Venue, string Frequency, int Capacity, int Count, DateTimeOffset Open, DateTimeOffset Close,
            string Contact, string Description, int Cutoff, long? RegistrationId, RegistrationStatus? Status, DateTimeOffset? RegisteredAt)>();
        while (await reader.ReadAsync())
        {
            if (reader.IsDBNull(11) || reader.IsDBNull(12))
                throw new InvalidOperationException($"Published event {reader.GetInt64(0)} has no registration window.");
            raw.Add((reader.GetInt64(0), reader.GetString(1), reader.GetInt32(2), reader.GetString(3),
                reader.GetFieldValue<DateTimeOffset>(4), reader.GetFieldValue<DateTimeOffset>(5),
                reader.IsDBNull(6) ? "" : reader.GetString(6), reader.IsDBNull(7) ? "" : reader.GetString(7),
                reader.GetString(8), reader.GetInt32(9), reader.GetInt32(10),
                reader.GetFieldValue<DateTimeOffset>(11), reader.GetFieldValue<DateTimeOffset>(12),
                reader.IsDBNull(13) ? "" : reader.GetString(13), reader.IsDBNull(14) ? "" : reader.GetString(14),
                reader.GetInt32(15), reader.IsDBNull(16) ? null : reader.GetInt64(16),
                reader.IsDBNull(17) ? null : ParseStatus(reader.GetString(17)),
                reader.IsDBNull(18) ? null : reader.GetFieldValue<DateTimeOffset>(18)));
        }
        await reader.NextResultAsync();
        while (await reader.ReadAsync())
        {
            var id = reader.GetInt64(0);
            if (!rules.TryGetValue(id, out var list)) rules[id] = list = new();
            list.Add((reader.GetString(1), reader.GetString(2)));
        }
        foreach (var e in raw)
        {
            rules.TryGetValue(e.Id, out var eventRules);
            var eligibility = Eligibility(eventRules ?? [], user.Profile, user.IsAuthenticated);
            var display = clock.Now > e.End ? "Completed" : clock.Now >= e.Start ? "InProgress" : "Scheduled";
            var card = new EventCard(e.Id, e.Title, e.Category, e.Start, e.End, e.State, e.Venue,
                e.Frequency == "ONE_OFF" ? "One-off" : "Recurring", e.Capacity, e.Count, eligibility,
                eventRules is { Count: > 0 } ? string.Join(", ", eventRules.Select(r => r.Value).Distinct()) : null,
                display, e.Status, e.Open, e.Close, e.Contact, $"/event-banners/{e.Id}");
            rows.Add(new(card, e.CategoryId, e.Description, e.Start.AddHours(-e.Cutoff), e.RegistrationId, e.RegisteredAt));
        }
        return rows;
    }

    internal static EligibilityBadge Eligibility(IReadOnlyCollection<(string Field, string Value)> rules, StaffProfile? profile, bool isAuthenticated)
    {
        if (!isAuthenticated) return EligibilityBadge.Unknown;
        if (rules.Count == 0) return EligibilityBadge.Eligible;
        if (profile is null) return EligibilityBadge.Unknown;
        foreach (var group in rules.GroupBy(r => r.Field))
        {
            var value = group.Key switch
            {
                "REGION" => profile.Region, "HOE" => profile.Hoe, "RM_OFFICE" => profile.RmOffice,
                "BRANCH" => profile.Branch, "DIVISION" => profile.Division, "SUBSIDIARY" => profile.Subsidiary,
                _ => throw new InvalidOperationException($"Unknown eligibility field: {group.Key}")
            };
            if (!group.Any(r => string.Equals(r.Value, value, StringComparison.OrdinalIgnoreCase)))
                return EligibilityBadge.NotEligible;
        }
        return EligibilityBadge.Eligible;
    }

    private static RegistrationStatus ParseStatus(string status) => status switch
    {
        "CONFIRMED" => RegistrationStatus.Confirmed, "WAITLISTED" => RegistrationStatus.Waitlisted,
        "WITHDRAWN" => RegistrationStatus.Withdrawn, "REMOVED" => RegistrationStatus.Removed,
        "CANCELLED" => RegistrationStatus.Cancelled, _ => throw new InvalidOperationException($"Unknown registration status: {status}")
    };

    internal static (byte[] Content, string MimeType)? ParseBanner(string? mime, string? base64)
    {
        var type = mime?.Trim().ToLowerInvariant();
        if (type is not ("image/jpeg" or "image/png" or "image/gif" or "image/webp" or
            "image/avif" or "image/bmp" or "image/apng" or "image/x-icon" or "image/vnd.microsoft.icon") ||
            string.IsNullOrWhiteSpace(base64))
            return null;

        try
        {
            var bytes = Convert.FromBase64String(base64);
            return bytes.Length == 0 ? null : (bytes, type);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public async Task<EventBanner?> GetBannerAsync(long eventId, CancellationToken cancellationToken)
    {
        await using var connection = Connection();
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand("""
            SELECT c.name, e.banner_mime, e.banner_base64
            FROM dbo.Cares_EVENT e
            JOIN dbo.Cares_EVENT_CATEGORY c ON c.category_id = e.category_id
            WHERE e.status = 'PUBLISHED' AND e.event_id = @eventId
            """, connection);
        command.Parameters.Add("@eventId", SqlDbType.BigInt).Value = eventId;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        var category = reader.GetString(0);
        var mime = reader.IsDBNull(1) ? null : reader.GetString(1);
        var base64 = reader.IsDBNull(2) ? null : reader.GetString(2);
        var banner = ParseBanner(mime, base64);
        if (banner is null && (!string.IsNullOrWhiteSpace(mime) || !string.IsNullOrWhiteSpace(base64)))
            logger.LogWarning("Event {EventId} has an invalid, incomplete, or unsupported banner.", eventId);
        return new EventBanner(category, banner?.Content, banner?.MimeType);
    }

    public async Task<Result<Paged<EventCard>>> ListPublishedAsync(EventFilter filter, int page, EventSort sort = EventSort.SoonestDate)
    {
        await using var connection = Connection();
        await connection.OpenAsync();
        var rows = await ReadEventsAsync(connection);
        var matched = rows.Where(r =>
            (string.IsNullOrWhiteSpace(filter.Search) || r.Card.Title.Contains(filter.Search, StringComparison.OrdinalIgnoreCase)) &&
            (filter.CategoryId is null || r.CategoryId == filter.CategoryId) &&
            (string.IsNullOrEmpty(filter.State) || string.Equals(r.Card.DisplayState, filter.State, StringComparison.OrdinalIgnoreCase)) &&
            (filter.From is null || DateOnly.FromDateTime(r.Card.StartAt.ToOffset(Fmt.Myt).DateTime) >= filter.From) &&
            (filter.To is null || DateOnly.FromDateTime(r.Card.StartAt.ToOffset(Fmt.Myt).DateTime) <= filter.To) &&
            (!filter.OnlyEligible || CardActionRules.Describe(r.Card, clock.Now).State == ActionState.Open));
        var sorted = sort switch
        {
            EventSort.LatestDate => matched.OrderByDescending(r => r.Card.StartAt),
            EventSort.TitleAz => matched.OrderBy(r => r.Card.Title, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Card.StartAt),
            EventSort.MostSpotsLeft => matched.OrderByDescending(r => r.Card.Capacity - r.Card.ConfirmedCount).ThenBy(r => r.Card.StartAt),
            _ => matched.OrderBy(r => r.Card.StartAt)
        };
        var cards = sorted.ThenBy(r => r.Card.EventId).Select(r => r.Card).ToList();
        const int pageSize = 9;
        page = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling(cards.Count / (double)pageSize)));
        return Result<Paged<EventCard>>.Ok(new(cards.Skip((page - 1) * pageSize).Take(pageSize).ToList(), page, pageSize, cards.Count));
    }

    public async Task<Result<EventDetail>> GetForStaffAsync(long eventId)
    {
        await using var connection = Connection();
        await connection.OpenAsync();
        var row = (await ReadEventsAsync(connection, eventId: eventId)).SingleOrDefault();
        return row is null ? Result<EventDetail>.Fail("NOT_FOUND", "Event not found.")
            : Result<EventDetail>.Ok(new(row.Card, row.Description, row.WithdrawBy, row.RegistrationId, row.RegisteredAt));
    }

    public async Task<Result<RegistrationResult>> RegisterAsync(long eventId, string contactNo)
    {
        if (!user.IsAuthenticated) return Result<RegistrationResult>.Fail("UNAUTHENTICATED", "Please sign in.");
        if (!MalaysianMobile.TryNormalise(contactNo, out var phone))
            return Result<RegistrationResult>.Fail("VALIDATION_FAILED", "Enter a valid Malaysian mobile number.",
                new Dictionary<string, string> { ["contactNo"] = "Enter a valid Malaysian mobile number." });
        await using var connection = Connection();
        await connection.OpenAsync();
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        var row = (await ReadEventsAsync(connection, transaction, eventId, true)).SingleOrDefault();
        if (row is null) return Result<RegistrationResult>.Fail("NOT_FOUND", "Event not found.");
        if (row.Card.MyStatus == RegistrationStatus.Waitlisted)
            return Result<RegistrationResult>.Fail("ALREADY_REGISTERED", "You are already registered for this event.");
        var action = CardActionRules.Describe(row.Card, clock.Now);
        if (action.State != ActionState.Open)
        {
            var code = action.State switch
            {
                ActionState.Confirmed => "ALREADY_REGISTERED",
                ActionState.Removed => "REMOVED_BY_ORGANISER",
                ActionState.NotEligible => "NOT_ELIGIBLE",
                ActionState.EligibilityUnknown => "HCMS_UNAVAILABLE",
                ActionState.Opens => "REGISTRATION_NOT_OPEN",
                ActionState.Closed => "REGISTRATION_CLOSED",
                ActionState.Full => "EVENT_FULL",
                _ => "VALIDATION_FAILED"
            };
            return Result<RegistrationResult>.Fail(code, action.Message ?? "Registration is not available.");
        }
        var profile = user.Profile;
        var name = profile?.Name ?? user.DisplayName;
        if (new[] { name, profile?.Division, profile?.Branch, profile?.RmOffice, profile?.Region,
            profile?.Hoe, profile?.Subsidiary, profile?.State }.Any(value => value?.Length > 150))
            return Result<RegistrationResult>.Fail("VALIDATION_FAILED", "Your staff details exceed the allowed length. Please contact support.");
        var now = clock.Now;
        const string sql = """
            UPDATE dbo.Cares_EVENT SET confirmed_count = confirmed_count + 1 WHERE event_id = @eventId AND confirmed_count < capacity AND status = 'PUBLISHED';
            IF @@ROWCOUNT <> 1 THROW 50000, 'Event capacity or status changed.', 1;
            INSERT dbo.Cares_REGISTRATION (event_id, staff_id, staff_name, division, branch, rm_office, region, hoe, subsidiary,
                staff_state, contact_no, status, registered_at, confirmed_at, created_by, created_at)
            OUTPUT INSERTED.registration_id
            VALUES (@eventId, @staff, @name, @division, @branch, @office, @region, @hoe, @subsidiary,
                @state, @phone, 'CONFIRMED', @now, @now, @staff, @now);
            """;
        await using var command = new SqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("@eventId", eventId);
        command.Parameters.AddWithValue("@staff", user.StaffId);
        command.Parameters.Add("@name", SqlDbType.NVarChar, 150).Value = (object?)name ?? DBNull.Value;
        command.Parameters.Add("@division", SqlDbType.NVarChar, 150).Value = (object?)profile?.Division ?? DBNull.Value;
        command.Parameters.Add("@branch", SqlDbType.NVarChar, 150).Value = (object?)profile?.Branch ?? DBNull.Value;
        command.Parameters.Add("@office", SqlDbType.NVarChar, 150).Value = (object?)profile?.RmOffice ?? DBNull.Value;
        command.Parameters.Add("@region", SqlDbType.NVarChar, 150).Value = (object?)profile?.Region ?? DBNull.Value;
        command.Parameters.Add("@hoe", SqlDbType.NVarChar, 150).Value = (object?)profile?.Hoe ?? DBNull.Value;
        command.Parameters.Add("@subsidiary", SqlDbType.NVarChar, 150).Value = (object?)profile?.Subsidiary ?? DBNull.Value;
        command.Parameters.Add("@state", SqlDbType.NVarChar, 150).Value = (object?)profile?.State ?? DBNull.Value;
        command.Parameters.AddWithValue("@phone", phone);
        command.Parameters.AddWithValue("@now", now);
        var registrationId = (long)(await command.ExecuteScalarAsync())!;
        await AuditAsync(connection, transaction, registrationId, "REGISTER", now);
        await transaction.CommitAsync();
        return Result<RegistrationResult>.Ok(new(registrationId, RegistrationStatus.Confirmed, null));
    }

    private async Task AuditAsync(SqlConnection connection, SqlTransaction transaction, long registrationId, string action, DateTimeOffset now)
    {
        await using var command = new SqlCommand("INSERT dbo.Cares_AUDIT_LOG (entity, entity_id, action, changed_by, changed_at) VALUES ('REGISTRATION', @id, @action, @staff, @now)", connection, transaction);
        command.Parameters.AddWithValue("@id", registrationId.ToString());
        command.Parameters.AddWithValue("@action", action);
        command.Parameters.AddWithValue("@staff", user.StaffId);
        command.Parameters.AddWithValue("@now", now);
        await command.ExecuteNonQueryAsync();
    }

    public async Task<Result<bool>> WithdrawAsync(long registrationId)
    {
        if (!user.IsAuthenticated) return Result<bool>.Fail("UNAUTHENTICATED", "Please sign in.");
        await using var connection = Connection();
        await connection.OpenAsync();
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        const string sql = """
            DECLARE @eventId bigint = (SELECT event_id FROM dbo.Cares_REGISTRATION WHERE registration_id = @id AND staff_id = @staff);
            SELECT e.event_id, e.start_at, e.withdrawal_cutoff_hours, e.contact, r.status
            FROM dbo.Cares_EVENT e WITH (UPDLOCK, ROWLOCK)
            JOIN dbo.Cares_REGISTRATION r ON r.event_id = e.event_id
            WHERE e.event_id = @eventId AND r.registration_id = @id AND r.staff_id = @staff;
            """;
        await using var command = new SqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("@id", registrationId);
        command.Parameters.AddWithValue("@staff", user.StaffId);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync() || reader.GetString(4) != "CONFIRMED")
            return Result<bool>.Fail("NOT_FOUND", "Registration not found.");
        var eventId = reader.GetInt64(0);
        var cutoff = reader.GetFieldValue<DateTimeOffset>(1).AddHours(-reader.GetInt32(2));
        var contact = reader.IsDBNull(3) ? "" : reader.GetString(3);
        await reader.DisposeAsync();
        var now = clock.Now;
        if (now >= cutoff) return Result<bool>.Fail("WITHDRAWAL_CUTOFF_PASSED", $"Withdrawal closed on {Fmt.Date(cutoff)}. Please contact {contact}.");
        await using var update = new SqlCommand("""
            UPDATE dbo.Cares_REGISTRATION SET status='WITHDRAWN', withdrawn_at=@now, updated_by=@staff, updated_at=@now
            WHERE registration_id=@id AND staff_id=@staff AND status='CONFIRMED';
            IF @@ROWCOUNT <> 1 THROW 50001, 'Registration status changed.', 1;
            UPDATE dbo.Cares_EVENT SET confirmed_count=confirmed_count-1 WHERE event_id=@eventId AND confirmed_count > 0;
            IF @@ROWCOUNT <> 1 THROW 50002, 'Event registration count is inconsistent.', 1;
            """, connection, transaction);
        update.Parameters.AddWithValue("@id", registrationId);
        update.Parameters.AddWithValue("@staff", user.StaffId);
        update.Parameters.AddWithValue("@eventId", eventId);
        update.Parameters.AddWithValue("@now", now);
        await update.ExecuteNonQueryAsync();
        await AuditAsync(connection, transaction, registrationId, "WITHDRAW", now);
        await transaction.CommitAsync();
        return Result<bool>.Ok(true);
    }

    public async Task<Result<IReadOnlyList<MyRegistration>>> GetMineAsync(bool upcoming)
    {
        if (!user.IsAuthenticated) return Result<IReadOnlyList<MyRegistration>>.Fail("UNAUTHENTICATED", "Please sign in.");
        await using var connection = Connection();
        await connection.OpenAsync();
        await using var command = new SqlCommand("""
            SELECT r.registration_id,e.event_id,e.title,e.start_at,e.end_at,e.venue,r.status,e.withdrawal_cutoff_hours,a.recognised_hours
            FROM dbo.Cares_REGISTRATION r JOIN dbo.Cares_EVENT e ON e.event_id=r.event_id
            LEFT JOIN dbo.Cares_ATTENDANCE a ON a.registration_id=r.registration_id
            WHERE r.staff_id=@staff AND ((@upcoming=1 AND e.end_at>@now) OR (@upcoming=0 AND e.end_at<=@now))
            """, connection);
        command.Parameters.AddWithValue("@staff", user.StaffId);
        command.Parameters.AddWithValue("@upcoming", upcoming);
        command.Parameters.AddWithValue("@now", clock.Now);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<MyRegistration>();
        while (await reader.ReadAsync())
        {
            var start = reader.GetFieldValue<DateTimeOffset>(3);
            var cutoff = start.AddHours(-reader.GetInt32(7));
            var status = ParseStatus(reader.GetString(6));
            rows.Add(new(reader.GetInt64(0), reader.GetInt64(1), reader.GetString(2), start,
                reader.GetFieldValue<DateTimeOffset>(4), reader.IsDBNull(5) ? "" : reader.GetString(5),
                status, cutoff, status == RegistrationStatus.Confirmed && clock.Now < cutoff,
                reader.IsDBNull(8) ? null : reader.GetDecimal(8)));
        }
        IReadOnlyList<MyRegistration> ordered = upcoming ? rows.OrderBy(r => r.StartAt).ToList() : rows.OrderByDescending(r => r.StartAt).ToList();
        return Result<IReadOnlyList<MyRegistration>>.Ok(ordered);
    }
}
