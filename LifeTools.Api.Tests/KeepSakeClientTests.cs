using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Azure.Core;
using LifeTools.Api.Infrastructure.Authentication;
using LifeTools.Api.Infrastructure.KeepSake;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using static LifeTools.Api.Tests.UserTestHost;

namespace LifeTools.Api.Tests;

public class KeepSakeClientTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly Mock<TokenCredential> credential = new(MockBehavior.Strict);
    private readonly string key = Guid.NewGuid().ToString();

    [Theory]
    [InlineData("Production", true, ApiFactory.ProfileService)]
    [InlineData("Development", false, "https://localhost:7170")]
    [InlineData("Development", true, "https://localhost:7170")]
    public async Task TypedClientSendsExpectedAuthenticationAndPayload(string environment, bool hasKey, string origin)
    {
        var bearer = Guid.NewGuid().ToString();
        var useLocalKey = environment == "Development" && hasKey;
        if (!useLocalKey)
        {
            credential.Setup(c => c.GetTokenAsync(It.Is<TokenRequestContext>(t =>
                    t.Scopes.Single() == ApiFactory.ProfileScope), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new AccessToken(bearer, DateTimeOffset.UtcNow.AddHours(1)));
        }

        using var host = CreateHost(environment, hasKey, async (request, ct) =>
        {
            if (useLocalKey)
            {
                Assert.Null(request.Headers.Authorization);
                Assert.Equal(key, Assert.Single(request.Headers.GetValues(LocalDevInternalKey.Header)));
            }
            else
            {
                Assert.False(request.Headers.Contains(LocalDevInternalKey.Header));
                Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
                Assert.Equal(bearer, request.Headers.Authorization?.Parameter);
            }

            if (request.Method == HttpMethod.Get)
            {
                Assert.Equal($"{origin}/api/internal/users/by-oid/{Oid}", request.RequestUri!.AbsoluteUri);
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            Assert.Equal(HttpMethod.Patch, request.Method);
            Assert.Equal($"{origin}/api/internal/users/42/username", request.RequestUri!.AbsoluteUri);
            var body = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            Assert.Equal("Sam", body.GetProperty("userName").GetString());
            Assert.Single(body.EnumerateObject());
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { userId = 42, Snapshot.Oids, Snapshot.UserName, Snapshot.UpdatedAtUtc })
            };
        });
        var client = host.Services.GetRequiredService<IKeepSakeClient>();
        Assert.Null(await client.GetUserByOidAsync(Oid, CancellationToken.None));
        var result = await client.UpdateUsernameAsync("42", "Sam", CancellationToken.None);
        Assert.Equal("42", result.UserId);
        Assert.Equal(Snapshot.Oids, result.Oids);
        Assert.Equal("Sam", result.UserName);
    }

    [Fact]
    public async Task DevelopmentKeyCannotLeaveLoopback()
    {
        using var host = CreateHost("Development", true, (_, _) => throw new Xunit.Sdk.XunitException("Unexpected request."),
            "https://example.test");
        var client = host.Services.GetRequiredService<IKeepSakeClient>();
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetUserByOidAsync(Oid, CancellationToken.None));
        credential.VerifyNoOtherCalls();
    }

    private WebApplicationFactory<Program> CreateHost(string environment, bool hasKey,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send, string? baseUrl = null) =>
        factory.WithWebHostBuilder(builder => builder.UseEnvironment(environment).ConfigureTestServices(services =>
        {
            services.AddSingleton(credential.Object);
            services.AddSingleton(new LocalDevInternalKey(hasKey ? key : null));
            services.AddHttpClient(nameof(IKeepSakeClient), client =>
                {
                    if (environment == "Development")
                        client.BaseAddress = new Uri(baseUrl ?? "https://localhost:7170");
                })
                .ConfigurePrimaryHttpMessageHandler(() => new StubHandler(send));
        }));

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            send(request, ct);
    }
}
