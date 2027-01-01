using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Logging;

namespace LifeTools.Api.Tests;

// IdentityModel's PII setting is shared across all test hosts in this process.
[CollectionDefinition(nameof(HostingTests), DisableParallelization = true)]
[Collection(nameof(HostingTests))]
public class HostingTests : IDisposable
{
    // Each test must run startup again to set the process-wide PII flag for its environment.
    private readonly ApiFactory factory = new();

    public void Dispose() => factory.Dispose();

    [Fact]
    public void PublicSettingsAndDevelopmentExampleUseOnlyPlaceholders()
    {
        var root = factory.Services.GetRequiredService<IWebHostEnvironment>().ContentRootPath;
        using var defaults = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "appsettings.json")));
        using var example = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "appsettings.Development.example.json")));

        foreach (var section in new[] { "CosmosDb", "EntraExternalId", "WorkforceM2M", "KeepSake" })
        {
            var settings = defaults.RootElement.GetProperty(section);
            Assert.True(JsonElement.DeepEquals(settings, example.RootElement.GetProperty(section)), $"Check {section}.");
            foreach (var setting in settings.EnumerateObject())
            {
                // Never include a leaked value in the test output.
                Assert.True(setting.Value.ValueEquals("<PLACEHOLDER>"), $"Check {section}:{setting.Name}.");
            }
        }
    }

    [Fact]
    public async Task DevelopmentProvidesInteractiveDocsForTheConfiguredAuthority()
    {
        using var client = factory.CreateClient();
        var options = factory.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);
        Assert.Equal($"https://{ApiFactory.ExternalHost}/{ApiFactory.ExternalTenant}/v2.0", options.Authority);
        var document = await client.GetFromJsonAsync<JsonElement>("/openapi/v1.json");
        Assert.Equal("bearer", document.GetProperty("components").GetProperty("securitySchemes")
            .GetProperty("Bearer").GetProperty("scheme").GetString());
        var paths = document.GetProperty("paths");
        Assert.True(paths.GetProperty("/api/me").GetProperty("get").GetProperty("security")[0].TryGetProperty("Bearer", out _));
        Assert.True(paths.GetProperty("/api/users/bootstrap").GetProperty("post").GetProperty("security")[0].TryGetProperty("Bearer", out _));
        Assert.True(paths.GetProperty("/api/internal/users/sync").GetProperty("post").GetProperty("security")[0].TryGetProperty("WorkforceM2M", out _));
        Assert.False(paths.GetProperty("/api/health").GetProperty("get").TryGetProperty("security", out _));
        using var ui = await client.GetAsync("/scalar/v1");
        Assert.Equal(HttpStatusCode.OK, ui.StatusCode);
        Assert.True(IdentityModelEventSource.ShowPII);
    }

    [Fact]
    public async Task ProductionDisablesDocsAndPiiLogging()
    {
        using var client = factory.WithWebHostBuilder(builder => builder.UseEnvironment(Environments.Production))
            .CreateClient();
        using var document = await client.GetAsync("/openapi/v1.json");
        using var ui = await client.GetAsync("/scalar/v1");
        Assert.Equal(HttpStatusCode.NotFound, document.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, ui.StatusCode);
        Assert.False(IdentityModelEventSource.ShowPII);
    }
}
