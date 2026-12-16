using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using PbCares.Portal.Services;
using Xunit;

namespace PbCares.Portal.Authentication.Tests;

public class ActiveDirectoryAuthenticatorTests
{
    private sealed class FakeCredentials : IDirectoryCredentialValidator
    {
        public bool Called { get; private set; }
        public DirectorySignInStatus Validate(string host, int port, string domain, string username, string password)
        {
            Called = true;
            return DirectorySignInStatus.Success;
        }
    }

    private static ActiveDirectoryAuthenticator Authenticator(FakeCredentials credentials)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ActiveDirectory:Host"] = "127.0.0.1",
            ["ActiveDirectory:Port"] = "389",
            ["ActiveDirectory:NetBiosDomain"] = "PBB",
            ["ActiveDirectory:SearchBase"] = "DC=example,DC=test"
        }).Build();
        return new(configuration, credentials, NullLogger<ActiveDirectoryAuthenticator>.Instance);
    }

    [Theory]
    [InlineData("", "password")]
    [InlineData("user", "")]
    [InlineData("one@two@three", "password")]
    [InlineData("OTHER\\user", "password")]
    [InlineData("PBB\\", "password")]
    public void Invalid_input_is_rejected(string username, string password)
    {
        var credentials = new FakeCredentials();
        Assert.Equal(DirectorySignInStatus.InvalidCredentials, Authenticator(credentials).Authenticate(username, password).Status);
        Assert.False(credentials.Called);
    }

    [Fact]
    public void Missing_configuration_fails_closed()
    {
        var credentials = new FakeCredentials();
        var configuration = new ConfigurationBuilder().Build();
        var authenticator = new ActiveDirectoryAuthenticator(configuration, credentials, NullLogger<ActiveDirectoryAuthenticator>.Instance);
        Assert.Equal(DirectorySignInStatus.Unavailable, authenticator.Authenticate("test-user", "test-only-password").Status);
        Assert.False(credentials.Called);
    }

    [Fact]
    public async Task Missing_hr_integration_never_returns_a_dummy_profile()
    {
        Assert.Null(await new UnavailableHrCoreClient().GetProfileAsync("abc12345"));
    }
}
