using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace LifeTools.Api.Tests;

public class MeTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly string ObjectId = Guid.NewGuid().ToString();

    [Fact]
    public async Task MissingTokenReturnsBearerChallenge()
    {
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(response.Headers.WwwAuthenticate, challenge => challenge.Scheme == "Bearer");
    }

    [Theory]
    [InlineData("scp", "access_as_user_extra")]
    [InlineData("roles", "access_as_user")]
    public async Task SimilarScopesAndApplicationRolesDoNotGrantAccess(string claimType, string value)
    {
        using var client = CreateAuthenticatedClient(value, claimType: claimType);
        using var response = await client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task TokenIssuedForAnotherApiIsRejected()
    {
        using var client = CreateAuthenticatedClient("access_as_user", audience: "another-api");
        using var response = await client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReturnsCallerWithShortOrMappedClaims(bool mapInboundClaims)
    {
        using var client = CreateAuthenticatedClient("read access_as_user", mapInboundClaims);
        var user = await client.GetFromJsonAsync<JsonElement>("/api/me");

        Assert.Equal(ObjectId, user.GetProperty("oid").GetString());
        Assert.Equal(ApiFactory.ExternalTenant, user.GetProperty("tenantId").GetString());
        Assert.Equal("alex@example.test", user.GetProperty("email").GetString());
        Assert.Equal("Alex", user.GetProperty("name").GetString());
        Assert.Equal(new[] { "read", "access_as_user" }, user.GetProperty("scopes").Deserialize<string[]>());
    }

    private HttpClient CreateAuthenticatedClient(
        string permission, bool mapInboundClaims = false, string claimType = "scp", string? audience = null)
    {
        var key = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32)) { KeyId = "test" };

        // Keep the real bearer handler and policy, replacing network discovery with local metadata.
        void ConfigureTokenValidation(JwtBearerOptions options)
        {
            options.MapInboundClaims = mapInboundClaims;
            options.TokenValidationParameters.ValidIssuer = options.Authority;
            options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(
                new OpenIdConnectConfiguration { Issuer = options.Authority, SigningKeys = { key } });
        }

        var client = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, ConfigureTokenValidation)))
            .CreateClient();

        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = $"https://{ApiFactory.ExternalHost}/{ApiFactory.ExternalTenant}/v2.0",
            Audience = audience ?? ApiFactory.ExternalAudience,
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256),
            Claims = new Dictionary<string, object>
            {
                ["ver"] = "2.0",
                ["tid"] = ApiFactory.ExternalTenant,
                ["oid"] = ObjectId,
                ["email"] = "alex@example.test",
                ["name"] = "Alex",
                [claimType] = permission
            }
        });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}
