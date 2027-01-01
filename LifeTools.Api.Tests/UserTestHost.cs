using System.Net.Http.Headers;
using System.Security.Cryptography;
using LifeTools.Api.Infrastructure.Authentication;
using LifeTools.Api.Infrastructure.Cosmos;
using LifeTools.Api.Infrastructure.KeepSake;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Moq;

namespace LifeTools.Api.Tests;

internal sealed class UserTestHost : ApiFactory
{
    public static readonly string Oid = Guid.NewGuid().ToString();
    public static readonly string LinkedOid = Guid.NewGuid().ToString();
    public const string Role = "Internal.UserProfile.Sync";
    private readonly SymmetricSecurityKey key = new(RandomNumberGenerator.GetBytes(32)) { KeyId = "test" };

    public string EnvironmentName { get; init; } = Environments.Development;
    public string? LocalKey { get; init; }
    public Mock<IKeepSakeClient> KeepSake { get; } = new(MockBehavior.Strict);
    public UserCosmosStore Store { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(EnvironmentName).ConfigureTestServices(services =>
        {
            services.AddSingleton<ICosmosContext>(Store);
            services.AddSingleton(KeepSake.Object);
            services.AddSingleton(new LocalDevInternalKey(LocalKey));
            // Only replace discovery. Both real bearer handlers must enforce their configured issuer and audience.
            services.PostConfigure<JwtBearerOptions>("Bearer", UseLocalMetadata);
            services.PostConfigure<JwtBearerOptions>("WorkforceM2M", UseLocalMetadata);
        });
    }

    private void UseLocalMetadata(JwtBearerOptions options)
    {
        // Microsoft.Identity.Web would otherwise fetch External ID issuer metadata from Entra.
        options.TokenValidationParameters.ValidIssuer ??= options.Authority;
        options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(
            new OpenIdConnectConfiguration { Issuer = options.Authority, SigningKeys = { key } });
    }

    public AuthenticationHeaderValue User() => User(Oid);

    public AuthenticationHeaderValue User(string? oid)
    {
        var claims = new Dictionary<string, object> { ["scp"] = "access_as_user", ["roles"] = Role };
        if (oid is not null)
            claims["oid"] = oid;
        return Token(ExternalHost, ExternalTenant, ExternalAudience, claims);
    }

    public AuthenticationHeaderValue App(string? audience = null, string? tenant = null,
        string role = Role, bool delegated = false)
    {
        var claims = new Dictionary<string, object> { ["roles"] = new[] { "Another.Role", role } };
        if (delegated)
            claims["scp"] = "access_as_user";
        return Token("login.microsoftonline.com", tenant ?? WorkforceTenant, audience ?? $"api://{AppId}", claims);
    }

    private AuthenticationHeaderValue Token(string host, string tenant, string audience, Dictionary<string, object> claims)
    {
        claims["ver"] = "2.0";
        claims["tid"] = tenant;
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = $"https://{host}/{tenant}/v2.0",
            Audience = audience,
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256),
            Claims = claims
        });
        return new AuthenticationHeaderValue("Bearer", token);
    }

    public HttpClient UserClient() => UserClient(Oid);

    public HttpClient UserClient(string? oid)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = User(oid);
        return client;
    }

    private static readonly DateTimeOffset InitialVersion = DateTimeOffset.UtcNow.AddDays(-2);
    public static KeepSakeUserDto Snapshot => new("42", [Oid, LinkedOid], "Sam", "a.svg",
        "https://example.test/api/public/avatars/a.svg", InitialVersion);
}
