using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LifeTools.Api.Features.Users;
using LifeTools.Api.Infrastructure.KeepSake;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Internal;
using Microsoft.Extensions.Logging;
using Moq;
using static LifeTools.Api.Tests.UserTestHost;

namespace LifeTools.Api.Tests;

public sealed class UserEndpointsTests : IDisposable
{
    private const string Bootstrap = "/api/users/bootstrap";
    private const string Rename = "/api/users/me/username";
    private const string Sync = "/api/internal/users/sync";
    private readonly UserTestHost host = new();

    public void Dispose() => host.Dispose();

    [Fact]
    public async Task OidLookupExpiresAfterTenMinutesOfInactivity()
    {
        SeedUser();
        var clock = new Mock<ISystemClock>();
        var now = DateTimeOffset.UtcNow;
        clock.SetupGet(c => c.UtcNow).Returns(() => now);
        using var timedHost = host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Configure<MemoryCacheOptions>(options => options.Clock = clock.Object)));
        using var client = timedHost.CreateClient();
        client.DefaultRequestHeaders.Authorization = host.User();

        foreach (var minutes in new[] { 0, 9, 9, 10 })
        {
            now = now.AddMinutes(minutes);
            using var response = await client.PostAsync(Bootstrap, null);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        Assert.Equal([$"read {Oid}", "read profile", "read profile", "read profile", $"read {Oid}", "read profile"],
            host.Store.Operations);
        host.KeepSake.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CachedBootstrapUsesTwoPointReadsThenOnlyReadsProfile()
    {
        SeedUser();
        using var client = host.UserClient();
        using var response = await client.PostAsync(Bootstrap, null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("42", body.GetProperty("userId").GetString());
        Assert.Equal("Sam", body.GetProperty("userName").GetString());
        Assert.Equal("a.svg", body.GetProperty("avatarName").GetString());
        Assert.Equal(Snapshot.AvatarUrl, body.GetProperty("avatarUrl").GetString());
        Assert.Equal(host.Store.Profile().SyncedAtUtc, body.GetProperty("syncedAtUtc").GetDateTimeOffset());
        Assert.Equal("https://accounts.example.test/profile", body.GetProperty("manageAvatarUrl").GetString());
        Assert.Equal("https://accounts.example.test/links", body.GetProperty("manageLinkedAccountsUrl").GetString());
        Assert.Equal(7, body.EnumerateObject().Count());
        Assert.Equal([$"read {Oid}", "read profile"], host.Store.Operations);

        using var again = await client.PostAsync(Bootstrap + "?forceRefresh=false", null);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal([$"read {Oid}", "read profile", "read profile"], host.Store.Operations);
        host.KeepSake.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CacheMissOrForceRefreshLoadsKeepSakeAndWarmsEachLinkedOid(bool hasLookup, bool force)
    {
        if (hasLookup)
            SeedUser(includeProfile: force);
        var refreshed = Snapshot with { UserName = "Jo", UpdatedAtUtc = Snapshot.UpdatedAtUtc.AddHours(1) };
        host.KeepSake.Setup(c => c.GetUserByOidAsync(Oid, It.IsAny<CancellationToken>())).ReturnsAsync(refreshed);
        using var client = host.UserClient();
        using var response = await client.PostAsync(force ? Bootstrap + "?forceRefresh=true" : Bootstrap, null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Jo", (await response.Content.ReadFromJsonAsync<UserProfileResponse>())!.UserName);
        var saved = host.Store.Profile();
        Assert.Equal("userProfile", saved.Type);
        Assert.Equal(new[] { Oid, LinkedOid }, saved.Oids);
        Assert.Equal(refreshed.UpdatedAtUtc, saved.UpdatedAt);
        Assert.Equal(TimeSpan.Zero, saved.SyncedAtUtc.Offset);
        foreach (var oid in saved.Oids)
        {
            var lookup = host.Store.Lookup(oid)!;
            Assert.Equal("oidLookup", lookup.Type);
            Assert.Equal("42", lookup.CanonicalUserId);
            Assert.Equal("OID_LOOKUP", lookup.UserId);
        }

        host.Store.Operations.Clear();
        client.DefaultRequestHeaders.Authorization = host.User(LinkedOid);
        using var linked = await client.PostAsync(Bootstrap, null);
        Assert.Equal(HttpStatusCode.OK, linked.StatusCode);
        Assert.Equal(["read profile"], host.Store.Operations);
        host.KeepSake.Verify(c => c.GetUserByOidAsync(Oid, It.IsAny<CancellationToken>()), Times.Once);
        host.KeepSake.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task NotFoundReturnsOnboardingAndInvalidatesPreviouslyCachedOid()
    {
        SeedUser();
        host.KeepSake.Setup(c => c.GetUserByOidAsync(Oid, It.IsAny<CancellationToken>())).ReturnsAsync((KeepSakeUserDto?)null);
        using var client = host.UserClient();
        using var warm = await client.PostAsync(Bootstrap, null);
        Assert.Equal(HttpStatusCode.OK, warm.StatusCode);
        using var response = await client.PostAsync(Bootstrap + "?forceRefresh=true", null);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<MissingUserResponse>();
        Assert.Equal("USER_NOT_IN_KEEPSAKE", body!.Code);
        Assert.Equal("https://accounts.example.test/profile", body.OnboardingUrl);
        Assert.Null(host.Store.Lookup(Oid));
        using var retry = await client.PostAsync(Bootstrap, null);
        Assert.Equal(HttpStatusCode.NotFound, retry.StatusCode);
    }

    [Fact]
    public async Task UsernameGoesToKeepSakeBeforeAnyCosmosWritesAndUsesSavedSnapshot()
    {
        SeedUser();
        var updated = Snapshot with { UserName = "Alex", UpdatedAtUtc = Snapshot.UpdatedAtUtc.AddMinutes(1) };
        host.KeepSake.Setup(c => c.UpdateUsernameAsync("42", "alex", It.IsAny<CancellationToken>()))
            .Callback(() => host.Store.Operations.Add("KeepSake PATCH"))
            .ReturnsAsync(updated);
        using var client = host.UserClient();
        using var response = await client.PatchAsJsonAsync(Rename, new { userName = "  alex  " });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Alex", (await response.Content.ReadFromJsonAsync<UserProfileResponse>())!.UserName);
        Assert.Equal("Alex", host.Store.Profile().UserName);
        Assert.Equal(Snapshot.UpdatedAtUtc, host.Store.Profile().CreatedAt);
        Assert.Equal(["KeepSake PATCH", "write profile", $"write {Oid}", $"write {LinkedOid}"],
            host.Store.Operations.Where(op => !op.StartsWith("read ")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData(" a ")]
    [InlineData("12345678901234567890123456789012345678901")]
    public async Task InvalidTrimmedUsernameIsRejectedBeforeAnyLookup(string? userName)
    {
        using var client = host.UserClient();
        using var response = await client.PatchAsJsonAsync(Rename, new { userName });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(host.Store.Operations);
        host.KeepSake.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task FailedForceRefreshLogsUpstreamStatusWithoutExposingProfileOrChangingCache()
    {
        SeedUser();
        host.KeepSake.Setup(c => c.GetUserByOidAsync(Oid, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException($"Private URL /by-oid/{Oid}", null, HttpStatusCode.ServiceUnavailable));
        var logger = new Mock<ILogger>();
        var provider = new Mock<ILoggerProvider>();
        provider.Setup(p => p.CreateLogger(It.IsAny<string>())).Returns(Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
        provider.Setup(p => p.CreateLogger("Users")).Returns(logger.Object);
        using var client = host.UserClient();
        host.Services.GetRequiredService<ILoggerFactory>().AddProvider(provider.Object);

        using var response = await client.PostAsync(Bootstrap + "?forceRefresh=true", null);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(Oid, body);
        Assert.DoesNotContain("503", body);
        var warning = Assert.Single(logger.Invocations, call => call.Method.Name == nameof(ILogger.Log));
        Assert.Contains("HTTP 503", warning.Arguments[2].ToString());
        Assert.DoesNotContain(Oid, warning.Arguments[2].ToString());
        Assert.Null(warning.Arguments[3]);
        Assert.Empty(host.Store.Operations);
        using var cached = await client.PostAsync(Bootstrap, null);
        Assert.Equal(HttpStatusCode.OK, cached.StatusCode);
    }

    [Fact]
    public async Task UpstreamFailureLeavesProfileUntouched()
    {
        SeedUser();
        host.KeepSake.Setup(c => c.UpdateUsernameAsync("42", "Alex", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("private diagnostics", null, HttpStatusCode.ServiceUnavailable));
        using var client = host.UserClient();
        using var response = await client.PatchAsJsonAsync(Rename, new { userName = "Alex" });
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.DoesNotContain("private diagnostics", await response.Content.ReadAsStringAsync());
        Assert.Equal("Sam", host.Store.Profile().UserName);
        Assert.Equal([$"read {Oid}"], host.Store.Operations);
    }

    [Fact]
    public async Task MissingOidCannotResolveAUser()
    {
        using var client = host.UserClient(null);
        using var response = await client.PostAsync(Bootstrap, null);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(host.Store.Operations);
    }

    [Fact]
    public async Task RemovingAnOldLinkDoesNotDeleteItsNewOwner()
    {
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = host.App();
        var reassigned = Snapshot with { UserId = "84", Oids = [Oid], UpdatedAtUtc = Snapshot.UpdatedAtUtc.AddMinutes(2) };
        var unlinked = Snapshot with { Oids = [], UpdatedAtUtc = Snapshot.UpdatedAtUtc.AddMinutes(1) };
        foreach (var user in new[] { Snapshot, reassigned, unlinked })
        {
            using var delivery = await client.PostAsJsonAsync(Sync, user);
            Assert.Equal(HttpStatusCode.OK, delivery.StatusCode);
        }
        Assert.Equal("84", host.Store.Lookup(Oid)!.CanonicalUserId);
        Assert.Null(host.Store.Lookup(LinkedOid));
        Assert.Empty(host.Store.Profile().Oids);
        client.DefaultRequestHeaders.Authorization = host.User();
        using var result = await client.PostAsync(Bootstrap, null);
        Assert.Equal("84", (await result.Content.ReadFromJsonAsync<UserProfileResponse>())!.UserId);
        host.KeepSake.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task WebhookReplacesLinkedIdentitiesAndRejectsStaleReplays()
    {
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = host.App();
        using var initial = await client.PostAsJsonAsync(Sync, Snapshot);
        Assert.Equal(HttpStatusCode.OK, initial.StatusCode);
        var latest = Snapshot with { UserName = "New", Oids = [LinkedOid], UpdatedAtUtc = Snapshot.UpdatedAtUtc.AddDays(1) };
        using var update = await client.PostAsJsonAsync(Sync, latest);
        using var replay = await client.PostAsJsonAsync(Sync, latest);
        using var stale = await client.PostAsJsonAsync(Sync, Snapshot);
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(HttpStatusCode.OK, stale.StatusCode);
        Assert.Null(host.Store.Lookup(Oid));
        Assert.Equal("42", host.Store.Lookup(LinkedOid)!.CanonicalUserId);
        Assert.Equal("New", host.Store.Profile().UserName);
        Assert.Equal([LinkedOid], host.Store.Profile().Oids);

        host.Store.Operations.Clear();
        client.DefaultRequestHeaders.Authorization = host.User(LinkedOid);
        using var active = await client.PostAsync(Bootstrap, null);
        Assert.Equal(HttpStatusCode.OK, active.StatusCode);
        Assert.Equal(["read profile"], host.Store.Operations);
        host.KeepSake.Setup(c => c.GetUserByOidAsync(Oid, It.IsAny<CancellationToken>())).ReturnsAsync((KeepSakeUserDto?)null);
        client.DefaultRequestHeaders.Authorization = host.User();
        using var unlinked = await client.PostAsync(Bootstrap, null);
        Assert.Equal(HttpStatusCode.NotFound, unlinked.StatusCode);
        Assert.Equal($"read {Oid}", host.Store.Operations[1]);
    }

    private void SeedUser(bool includeProfile = true)
    {
        host.Store.Seed(new OidLookupDocument
        {
            Id = Oid, UserId = "OID_LOOKUP", Type = "oidLookup", CanonicalUserId = "42",
            CreatedAt = Snapshot.UpdatedAtUtc, UpdatedAt = Snapshot.UpdatedAtUtc
        });
        if (includeProfile)
            host.Store.Seed(UserProfileDocument.From(Snapshot, null));
    }
}
