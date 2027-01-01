using System.Net;
using System.Net.Http.Json;
using LifeTools.Api.Infrastructure.Authentication;
using static LifeTools.Api.Tests.UserTestHost;

namespace LifeTools.Api.Tests;

public class InternalSyncTests
{
    private const string Sync = "/api/internal/users/sync";

    [Fact]
    public async Task MissingCredentialsChallengeBeforeReadingBody()
    {
        using var host = new UserTestHost();
        using var client = host.CreateClient();
        using var response = await client.PostAsync(Sync, null);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(response.Headers.WwwAuthenticate, c => c.Scheme == "Bearer");
        Assert.Empty(host.Store.Operations);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WorkforceApplicationCanSyncNumericKeepSakeIdWithEitherAudience(bool usePrefix)
    {
        using var host = new UserTestHost();
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = host.App(usePrefix ? $"api://{ApiFactory.AppId}" : ApiFactory.AppId);
        using var response = await client.PostAsJsonAsync(Sync, new
        {
            userId = 42,
            oids = new[] { Oid.ToUpperInvariant(), Oid, LinkedOid },
            userName = (string?)null,
            avatarName = (string?)null,
            avatarUrl = (string?)null,
            updatedAtUtc = Snapshot.UpdatedAtUtc.ToOffset(TimeSpan.FromHours(5.5))
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsStringAsync());
        Assert.Equal("42", host.Store.Lookup(Oid)!.CanonicalUserId);
        Assert.Equal("42", host.Store.Lookup(LinkedOid)!.CanonicalUserId);
        var profile = host.Store.Profile();
        Assert.Null(profile.UserName);
        Assert.Equal(new[] { Oid, LinkedOid }, profile.Oids);
        Assert.Equal(TimeSpan.Zero, profile.UpdatedAt.Offset);
        host.KeepSake.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("ExternalId", HttpStatusCode.Unauthorized)]
    [InlineData("OtherTenant", HttpStatusCode.Unauthorized)]
    [InlineData("OtherAudience", HttpStatusCode.Unauthorized)]
    [InlineData("Delegated", HttpStatusCode.Unauthorized)]
    [InlineData("OtherRole", HttpStatusCode.Forbidden)]
    public async Task WebhookRequiresItsOwnIssuerAudienceAndApplicationRole(string invalid, HttpStatusCode expected)
    {
        using var host = new UserTestHost();
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = invalid switch
        {
            "ExternalId" => host.User(),
            "OtherTenant" => host.App(tenant: Guid.NewGuid().ToString()),
            "OtherAudience" => host.App(audience: "api://" + ApiFactory.AppId + "/"),
            "Delegated" => host.App(delegated: true),
            "OtherRole" => host.App(role: Role + ".Extra"),
            _ => throw new ArgumentException(invalid)
        };
        using var response = await client.PostAsJsonAsync(Sync, Snapshot);
        Assert.Equal(expected, response.StatusCode);
        Assert.Empty(host.Store.Operations);
    }

    [Theory]
    [InlineData("Development", true, true, HttpStatusCode.OK)]
    [InlineData("Development", false, true, HttpStatusCode.Unauthorized)]
    [InlineData("Development", true, false, HttpStatusCode.Unauthorized)]
    [InlineData("Production", true, true, HttpStatusCode.Unauthorized)]
    public async Task LocalKeyOnlyAuthenticatesDevelopmentWebhook(
        string environment, bool configured, bool matches, HttpStatusCode expected)
    {
        var key = Guid.NewGuid().ToString();
        using var host = new UserTestHost { EnvironmentName = environment, LocalKey = configured ? key : null };
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Add(LocalDevInternalKey.Header, matches ? key : "wrong");
        using var sync = await client.PostAsJsonAsync(Sync, Snapshot);
        Assert.Equal(expected, sync.StatusCode);
        using var bootstrap = await client.PostAsync("/api/users/bootstrap", null);
        Assert.Equal(HttpStatusCode.Unauthorized, bootstrap.StatusCode);
    }

    [Fact]
    public async Task WorkforceCredentialCannotAuthorizeDelegatedRoutes()
    {
        using var host = new UserTestHost();
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = host.App();
        using var bootstrap = await client.PostAsync("/api/users/bootstrap", null);
        using var patch = await client.PatchAsJsonAsync("/api/users/me/username", new { userName = "Alex" });
        Assert.Equal(HttpStatusCode.Unauthorized, bootstrap.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, patch.StatusCode);
        Assert.Empty(host.Store.Operations);
    }

    [Fact]
    public async Task BadSnapshotIsRejectedWithoutWritingAnyLinks()
    {
        using var host = new UserTestHost();
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = host.App();
        using var response = await client.PostAsJsonAsync(Sync, Snapshot with { Oids = [Oid, ""] });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(host.Store.Operations);
    }
}
