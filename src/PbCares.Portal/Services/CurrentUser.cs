using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using PbCares.Core;

namespace PbCares.Portal.Services;

/// <summary>
/// Staff identity for the circuit. The staff ID comes from the authenticated principal, never from a form (FSD §1).
/// Call <see cref="InitialiseAsync"/> once from the layout, before pages render.
/// </summary>
public sealed class CurrentUser(AuthenticationStateProvider auth, IHrCoreClient hr) : ICurrentUser
{
    private string? _staffId;
    private string? _displayName;
    private bool _isCrAdmin;
    private StaffProfile? _profile;
    private bool _initialised;

    public bool IsAuthenticated => _staffId is not null;
    public string? DisplayName => _displayName;

    public string StaffId =>
        _staffId ?? throw new InvalidOperationException("No authenticated staff member.");

    public bool IsCrAdmin => _isCrAdmin;

    public StaffProfile? Profile => _profile;

    /// <summary>Anonymous visitors are allowed; they simply have no staff identity.</summary>
    public async Task InitialiseAsync()
    {
        if (_initialised) return;
        _initialised = true;

        var state = await auth.GetAuthenticationStateAsync();
        var staffId = state.User.FindFirst("staff_id")?.Value;
        if (staffId is null) return;

        _staffId = staffId;
        _displayName = state.User.Identity?.Name;
        _isCrAdmin = state.User.HasClaim(ClaimTypes.Role, "CrAdmin");
        _profile = await hr.GetProfileAsync(_staffId);
    }
}
