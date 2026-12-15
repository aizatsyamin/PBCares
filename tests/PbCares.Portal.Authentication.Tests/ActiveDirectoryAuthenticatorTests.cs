using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using PbCares.Portal.Services;
using Xunit;

namespace PbCares.Portal.Authentication.Tests;

public class ActiveDirectoryAuthenticatorTests
{
    private static ActiveDirectoryAuthenticator Authenticator(int port)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ActiveDirectory:Host"] = "127.0.0.1",
            ["ActiveDirectory:Port"] = port.ToString(),
            ["ActiveDirectory:UserPrincipalNameSuffix"] = "example.test",
            ["ActiveDirectory:SearchBase"] = "DC=example,DC=test"
        }).Build();
        return new(configuration, NullLogger<ActiveDirectoryAuthenticator>.Instance);
    }

    [Theory]
    [InlineData("", "password")]
    [InlineData("user", "")]
    [InlineData("one@two@three", "password")]
    public void Invalid_input_is_rejected(string username, string password)
    {
        Assert.Equal(DirectorySignInStatus.InvalidCredentials, Authenticator(1).Authenticate(username, password).Status);
    }

    [Fact]
    public async Task Credentials_are_not_sent_before_starttls_succeeds()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var authentication = Task.Run(() => Authenticator(port).Authenticate("test-user", "test-only-password"));
        using var client = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(15));
        var buffer = new byte[4096];
        var count = await client.GetStream().ReadAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(15));
        var firstRequest = Encoding.ASCII.GetString(buffer, 0, count);
        Assert.Contains("1.3.6.1.4.1.1466.20037", firstRequest);
        Assert.DoesNotContain("test-only-password", firstRequest);
        client.Close();
        listener.Stop();
        Assert.Equal(DirectorySignInStatus.Unavailable, (await authentication.WaitAsync(TimeSpan.FromSeconds(15))).Status);
    }

    [Fact]
    public async Task Missing_hr_integration_never_returns_a_dummy_profile()
    {
        Assert.Null(await new UnavailableHrCoreClient().GetProfileAsync("abc12345"));
    }
}
