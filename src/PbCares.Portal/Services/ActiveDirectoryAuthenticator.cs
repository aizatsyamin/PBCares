using System.DirectoryServices.Protocols;
using System.Net;
using PbCares.Core;

namespace PbCares.Portal.Services;

public enum DirectorySignInStatus { Success, InvalidCredentials, Unavailable }

public sealed record DirectorySignInResult(DirectorySignInStatus Status, string? StaffId = null, string? Name = null);

public sealed class ActiveDirectoryAuthenticator(IConfiguration configuration, ILogger<ActiveDirectoryAuthenticator> logger)
{
    public DirectorySignInResult Authenticate(string username, string password)
    {
        var host = configuration["ActiveDirectory:Host"];
        var suffix = configuration["ActiveDirectory:UserPrincipalNameSuffix"];
        var searchBase = configuration["ActiveDirectory:SearchBase"];
        var port = configuration.GetValue<int?>("ActiveDirectory:Port");
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(suffix) ||
            string.IsNullOrWhiteSpace(searchBase) || port is null or < 1 or > 65535)
        {
            logger.LogError("Active Directory connection settings are incomplete.");
            return new(DirectorySignInStatus.Unavailable);
        }

        username = username.Trim();
        if (username.Length is 0 or > 256 || password.Length is 0 or > 1024 ||
            username.Any(char.IsControl) || username.Count(c => c == '@') > 1)
            return new(DirectorySignInStatus.InvalidCredentials);
        var upn = username.Contains('@') ? username : $"{username}@{suffix}";
        if (upn.StartsWith('@') || upn.EndsWith('@'))
            return new(DirectorySignInStatus.InvalidCredentials);

        try
        {
            using var connection = new LdapConnection(new LdapDirectoryIdentifier(host, port.Value))
            {
                AuthType = AuthType.Basic,
                Timeout = TimeSpan.FromSeconds(10)
            };
            connection.SessionOptions.ProtocolVersion = 3;
            connection.SessionOptions.ReferralChasing = ReferralChasingOptions.None;
            connection.SessionOptions.StartTransportLayerSecurity(null);
            connection.Bind(new NetworkCredential(upn, password));

            var search = new SearchRequest(searchBase,
                $"(&(objectCategory=person)(objectClass=user)(userPrincipalName={EscapeFilter(upn)}))",
                SearchScope.Subtree, "employeeID", "displayName");
            search.SizeLimit = 2;
            var response = (SearchResponse)connection.SendRequest(search);
            if (response.Entries.Count != 1)
            {
                logger.LogWarning("Active Directory did not return exactly one matching UPN.");
                return new(DirectorySignInStatus.Unavailable);
            }

            var entry = response.Entries[0];
            var idValues = entry.Attributes["employeeID"]?.GetValues(typeof(string));
            if (idValues is not { Length: 1 } || idValues[0] is not string staffId ||
                string.IsNullOrWhiteSpace(staffId) || staffId.Length > 20 ||
                staffId != staffId.Trim() || staffId.Any(char.IsControl))
            {
                logger.LogWarning("Active Directory account has no usable employeeID.");
                return new(DirectorySignInStatus.Unavailable);
            }

            // Verify that the credentials also authenticate as the exact directory entry returned.
            connection.Bind(new NetworkCredential(entry.DistinguishedName, password));
            var duplicateSearch = new SearchRequest(searchBase,
                $"(&(objectCategory=person)(objectClass=user)(employeeID={EscapeFilter(staffId)}))",
                SearchScope.Subtree, "distinguishedName");
            duplicateSearch.SizeLimit = 2;
            var matches = (SearchResponse)connection.SendRequest(duplicateSearch);
            if (matches.Entries.Count != 1 ||
                !string.Equals(matches.Entries[0].DistinguishedName, entry.DistinguishedName, StringComparison.OrdinalIgnoreCase))
            {
                logger.LogWarning("Active Directory employeeID is not uniquely visible.");
                return new(DirectorySignInStatus.Unavailable);
            }

            var nameValues = entry.Attributes["displayName"]?.GetValues(typeof(string));
            var name = nameValues is { Length: > 0 } && nameValues[0] is string displayName && !string.IsNullOrWhiteSpace(displayName)
                ? displayName : upn;
            return new(DirectorySignInStatus.Success, staffId, name);
        }
        catch (LdapException ex) when (ex.ErrorCode == 49)
        {
            return new(DirectorySignInStatus.InvalidCredentials);
        }
        catch (LdapException ex)
        {
            logger.LogError(ex, "Active Directory sign-in failed.");
            return new(DirectorySignInStatus.Unavailable);
        }
        catch (DirectoryOperationException ex)
        {
            logger.LogError(ex, "Active Directory lookup failed.");
            return new(DirectorySignInStatus.Unavailable);
        }
    }

    private static string EscapeFilter(string value) => value
        .Replace("\\", "\\5c", StringComparison.Ordinal)
        .Replace("*", "\\2a", StringComparison.Ordinal)
        .Replace("(", "\\28", StringComparison.Ordinal)
        .Replace(")", "\\29", StringComparison.Ordinal)
        .Replace("\0", "\\00", StringComparison.Ordinal);
}

public sealed class UnavailableHrCoreClient : IHrCoreClient
{
    public Task<StaffProfile?> GetProfileAsync(string staffId) => Task.FromResult<StaffProfile?>(null);
}
