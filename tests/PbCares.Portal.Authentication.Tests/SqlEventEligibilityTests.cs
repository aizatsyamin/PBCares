using PbCares.Core;
using PbCares.Portal.Services;
using Xunit;

namespace PbCares.Portal.Authentication.Tests;

public class SqlEventEligibilityTests
{
    [Fact]
    public void Authenticated_user_without_hr_profile_is_eligible_for_unrestricted_event()
    {
        var result = SqlEventService.Eligibility([], null, isAuthenticated: true);
        Assert.Equal(EligibilityBadge.Eligible, result);
    }

    [Fact]
    public void User_without_hr_profile_cannot_verify_restricted_event()
    {
        var rules = new[] { (Field: "REGION", Value: "Central") };
        var result = SqlEventService.Eligibility(rules, null, isAuthenticated: true);
        Assert.Equal(EligibilityBadge.Unknown, result);
    }

    [Fact]
    public void Anonymous_visitor_does_not_get_eligibility()
    {
        var result = SqlEventService.Eligibility([], null, isAuthenticated: false);
        Assert.Equal(EligibilityBadge.Unknown, result);
    }
}
