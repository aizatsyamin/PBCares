using System.DirectoryServices;
using System.Net;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using PbCares.Core;
using LdapAuthType = System.DirectoryServices.Protocols.AuthType;
using LdapConnection = System.DirectoryServices.Protocols.LdapConnection;
using LdapDirectoryIdentifier = System.DirectoryServices.Protocols.LdapDirectoryIdentifier;
using LdapException = System.DirectoryServices.Protocols.LdapException;
using LdapReferralChasing = System.DirectoryServices.Protocols.ReferralChasingOptions;

namespace PbCares.Portal.Services;

public enum DirectorySignInStatus { Success, InvalidCredentials, Unavailable }

public sealed record DirectorySignInResult(DirectorySignInStatus Status, string? StaffId = null, string? Name = null);

public interface IDirectoryCredentialValidator
{
    DirectorySignInStatus Validate(string host, int port, string domain, string username, string password);
}

internal static class ActiveDirectoryTransport
{
    private static bool UsesTls(int port) => port == 636;

    internal static AuthenticationTypes DirectoryEntryFlags(int port) =>
        AuthenticationTypes.Secure | (UsesTls(port)
            ? AuthenticationTypes.SecureSocketsLayer
            : AuthenticationTypes.Signing | AuthenticationTypes.Sealing);

    internal static void Configure(LdapConnection connection, int port)
    {
        connection.SessionOptions.ProtocolVersion = 3;
        if (UsesTls(port))
            connection.SessionOptions.SecureSocketLayer = true;
        else
        {
            connection.SessionOptions.Signing = true;
            connection.SessionOptions.Sealing = true;
        }
        connection.SessionOptions.ReferralChasing = LdapReferralChasing.None;
    }
}

public sealed class DirectoryCredentialValidator(ILogger<DirectoryCredentialValidator> logger) : IDirectoryCredentialValidator
{
    public DirectorySignInStatus Validate(string host, int port, string domain, string username, string password)
    {
        try
        {
            using var connection = new LdapConnection(new LdapDirectoryIdentifier(host, port))
            {
                AuthType = LdapAuthType.Negotiate,
                Timeout = TimeSpan.FromSeconds(10)
            };
            ActiveDirectoryTransport.Configure(connection, port);
            connection.Bind(new NetworkCredential(username, password, domain));
            return DirectorySignInStatus.Success;
        }
        catch (LdapException ex) when (ex.ErrorCode == 49)
        {
            return DirectorySignInStatus.InvalidCredentials;
        }
        catch (LdapException ex)
        {
            logger.LogError(ex, "Active Directory credential validation failed.");
            return DirectorySignInStatus.Unavailable;
        }
    }
}

public sealed class ActiveDirectoryAuthenticator(
    IConfiguration configuration,
    IDirectoryCredentialValidator credentials,
    ILogger<ActiveDirectoryAuthenticator> logger)
{
    public DirectorySignInResult Authenticate(string username, string password)
    {
        var host = configuration["ActiveDirectory:Host"];
        var domain = configuration["ActiveDirectory:NetBiosDomain"];
        var searchBase = configuration["ActiveDirectory:SearchBase"];
        var port = configuration.GetValue<int?>("ActiveDirectory:Port");
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(domain) ||
            string.IsNullOrWhiteSpace(searchBase) || port is null or < 1 or > 65535)
        {
            logger.LogError("Active Directory connection settings are incomplete.");
            return new(DirectorySignInStatus.Unavailable);
        }

        username = username.Trim();
        if (username.Length is 0 or > 256 || password.Length is 0 or > 1024 ||
            username.Any(char.IsControl) || username.Count(c => c == '@') > 1)
            return new(DirectorySignInStatus.InvalidCredentials);
        if (username.Contains('\\'))
        {
            var parts = username.Split('\\');
            if (parts.Length != 2 || !string.Equals(parts[0], domain, StringComparison.OrdinalIgnoreCase) || parts[1].Contains('@'))
                return new(DirectorySignInStatus.InvalidCredentials);
            username = parts[1];
        }
        if (string.IsNullOrWhiteSpace(username) || username.StartsWith('@') || username.EndsWith('@'))
            return new(DirectorySignInStatus.InvalidCredentials);
        if (!OperatingSystem.IsWindows())
        {
            logger.LogError("Active Directory DirectoryEntry authentication requires Windows.");
            return new(DirectorySignInStatus.Unavailable);
        }

        return FindStaff(host, port.Value, domain, searchBase, username, password);
    }

    [SupportedOSPlatform("windows")]
    private DirectorySignInResult FindStaff(string host, int port, string domain, string searchBase, string username, string password)
    {
        try
        {
            var isUpn = username.Contains('@');
            var bindUser = isUpn ? username : $"{domain}\\{username}";
            using var root = new DirectoryEntry($"LDAP://{host}:{port}/{searchBase}", bindUser, password,
                ActiveDirectoryTransport.DirectoryEntryFlags(port));
            using var search = new DirectorySearcher(root)
            {
                Filter = $"(&(objectCategory=person)(objectClass=user)({(isUpn ? "userPrincipalName" : "sAMAccountName")}={EscapeFilter(username)}))",
                SearchScope = SearchScope.Subtree,
                ReferralChasing = ReferralChasingOption.None,
                SizeLimit = 2,
                ClientTimeout = TimeSpan.FromSeconds(10),
                ServerTimeLimit = TimeSpan.FromSeconds(10)
            };
            search.PropertiesToLoad.AddRange(["sAMAccountName", "employeeID", "displayName", "objectSid"]);
            using var users = search.FindAll();
            if (users.Count != 1)
            {
                logger.LogWarning("Active Directory did not return exactly one matching account.");
                return new(DirectorySignInStatus.Unavailable);
            }

            var entry = users[0];
            var accountNames = entry.Properties["sAMAccountName"];
            var ids = entry.Properties["employeeID"];
            var sids = entry.Properties["objectSid"];
            if (accountNames.Count != 1 || accountNames[0] is not string accountName ||
                string.IsNullOrWhiteSpace(accountName) ||
                ids.Count != 1 || ids[0] is not string staffId ||
                string.IsNullOrWhiteSpace(staffId) || staffId.Length > 20 ||
                staffId != staffId.Trim() || staffId.Any(char.IsControl) ||
                sids.Count != 1 || sids[0] is not byte[] sid)
            {
                logger.LogWarning("Active Directory account has no usable account name, employeeID or SID.");
                return new(DirectorySignInStatus.Unavailable);
            }

            var credentialStatus = credentials.Validate(host, port, domain, accountName, password);
            if (credentialStatus != DirectorySignInStatus.Success)
                return new(credentialStatus);

            using var duplicateSearch = new DirectorySearcher(root)
            {
                Filter = $"(&(objectCategory=person)(objectClass=user)(employeeID={EscapeFilter(staffId)}))",
                SearchScope = SearchScope.Subtree,
                ReferralChasing = ReferralChasingOption.None,
                SizeLimit = 2,
                ClientTimeout = TimeSpan.FromSeconds(10),
                ServerTimeLimit = TimeSpan.FromSeconds(10)
            };
            duplicateSearch.PropertiesToLoad.Add("objectSid");
            using var matches = duplicateSearch.FindAll();
            if (matches.Count != 1 || matches[0].Properties["objectSid"].Count != 1 ||
                matches[0].Properties["objectSid"][0] is not byte[] matchSid || !sid.SequenceEqual(matchSid))
            {
                logger.LogWarning("Active Directory employeeID is not uniquely visible.");
                return new(DirectorySignInStatus.Unavailable);
            }

            var names = entry.Properties["displayName"];
            var name = names.Count > 0 && names[0] is string displayName && !string.IsNullOrWhiteSpace(displayName)
                ? displayName : username;
            return new(DirectorySignInStatus.Success, staffId, name);
        }
        catch (COMException ex) when ((uint)ex.ErrorCode == 0x8007052E)
        {
            return new(DirectorySignInStatus.InvalidCredentials);
        }
        catch (COMException ex)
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
