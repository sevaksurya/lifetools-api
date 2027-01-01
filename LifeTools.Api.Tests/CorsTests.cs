using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;

namespace LifeTools.Api.Tests;

public class CorsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string LocalOrigin = "http://localhost:4200";
    private const string ProductionOrigin = "https://app.example.test";

    [Fact]
    public async Task DevelopmentAllowsLocalPreflightAndExposesETag()
    {
        using var client = CreateClient(Environments.Development, LocalOrigin);
        using var preflight = new HttpRequestMessage(HttpMethod.Options, "/api/me");
        preflight.Headers.Add("Access-Control-Request-Method", "GET");
        preflight.Headers.Add("Access-Control-Request-Headers", "authorization");
        using var response = await client.SendAsync(preflight);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(LocalOrigin, Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));
        Assert.Contains("GET", response.Headers.GetValues("Access-Control-Allow-Methods"));
        Assert.Contains("authorization", response.Headers.GetValues("Access-Control-Allow-Headers"));

        using var actual = await client.GetAsync("/api/me");
        Assert.Equal(LocalOrigin, Assert.Single(actual.Headers.GetValues("Access-Control-Allow-Origin")));
        Assert.Contains("ETag", actual.Headers.GetValues("Access-Control-Expose-Headers"));
    }

    [Theory]
    [InlineData("Development", ProductionOrigin)]
    [InlineData("Production", LocalOrigin)]
    [InlineData("Production", ProductionOrigin)]
    public async Task OtherOriginsOrEnvironmentsReceiveNoCorsHeaders(string environment, string origin)
    {
        using var client = CreateClient(environment, origin);
        using var response = await client.GetAsync("/api/me");

        Assert.DoesNotContain(response.Headers, header => header.Key.StartsWith("Access-Control-", StringComparison.OrdinalIgnoreCase));
    }

    private HttpClient CreateClient(string environment, string origin)
    {
        var client = factory.WithWebHostBuilder(builder => builder.UseEnvironment(environment)).CreateClient();
        client.DefaultRequestHeaders.Add("Origin", origin);
        return client;
    }
}
