using System.Text.RegularExpressions;
using PbCares.Portal.Presentation;

namespace PbCares.Core;

/// <summary>Action state for a card or register page (FSD 6.1.4). Evaluated in order; first match wins.</summary>
public enum ActionState { Confirmed, Waitlisted, Removed, Cancelled, NotEligible, EligibilityUnknown, Opens, Closed, Full, Open }

public sealed record CardAction(ActionState State, string? Label, bool Enabled, string? Message)
{
    /// <summary>States that block registration on the register page.</summary>
    public bool Blocks => State is not (ActionState.Open or ActionState.Confirmed or ActionState.EligibilityUnknown);
}

public static class CardActionRules
{
    public static CardAction Describe(EventCard card, DateTimeOffset now)
    {
        if (card.MyStatus == RegistrationStatus.Confirmed)
            return new(ActionState.Confirmed, "Registered ✓", true, null);

        if (card.MyStatus == RegistrationStatus.Waitlisted)
            return new(ActionState.Waitlisted, "Waitlisted", false, "You are already on the waitlist.");

        if (card.MyStatus == RegistrationStatus.Removed)
            return new(ActionState.Removed, "Removed", false,
                $"Removed by organiser. Contact {card.Contact}.");

        if (string.Equals(card.DisplayState, "Cancelled", StringComparison.OrdinalIgnoreCase))
            return new(ActionState.Cancelled, null, false, "This event has been cancelled.");

        if (card.Eligibility == EligibilityBadge.NotEligible)
            return new(ActionState.NotEligible, "Not eligible", false,
                $"Open to {card.IneligibleReason} only");

        // HR-core is down: the button stays enabled, and the register page shows the blocking message.
        if (card.Eligibility == EligibilityBadge.Unknown)
            return new(ActionState.EligibilityUnknown, "Register now", true,
                "Eligibility can't be checked right now");

        if (now < card.RegistrationOpenAt)
            return new(ActionState.Opens, $"Opens {Fmt.Date(card.RegistrationOpenAt)}", false, null);

        if (now > card.RegistrationCloseAt || now >= card.EndAt)
            return new(ActionState.Closed, "Registration closed", false, null);

        if (card.ConfirmedCount >= card.Capacity)
            return new(ActionState.Full, "Full", false, null);

        return new(ActionState.Open, "Register now", true, null);
    }
}

/// <summary>Malaysian mobile validation for Contact No. (FSD 6.1.3 P2+P3).</summary>
public static class MalaysianMobile
{
    private static readonly Regex Pattern = new(@"^0?1[0-9]{8,9}$", RegexOptions.CultureInvariant);

    /// <summary>Validates and returns +60 format (for example 012-345 6789 becomes +60123456789).</summary>
    public static bool TryNormalise(string? input, out string e164)
    {
        var digits = new string((input ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
        if (input is null || input.Any(c => !char.IsAsciiDigit(c) && c is not (' ' or '-')) ||
            !Pattern.IsMatch(digits))
        {
            e164 = string.Empty;
            return false;
        }

        e164 = "+60" + digits.TrimStart('0');
        return true;
    }
}
