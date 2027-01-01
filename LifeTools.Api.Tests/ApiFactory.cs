using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace LifeTools.Api.Tests;

public class ApiFactory : WebApplicationFactory<Program>
{
    public static readonly string ExternalTenant = Guid.NewGuid().ToString();
    public static readonly string ExternalAudience = Guid.NewGuid().ToString();
    public static readonly string WorkforceTenant = Guid.NewGuid().ToString();
    public static readonly string AppId = Guid.NewGuid().ToString();
    public const string ExternalHost = "login.example.test";
    public const string ProfileService = "https://profiles.example.test";
    public const string ProfileScope = "api://profiles.example.test/.default";

    // Supply overrides before Program reads configuration, even with no local settings file.
    protected override IHost CreateHost(IHostBuilder builder)
    {
        builder.ConfigureHostConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["EntraExternalId:Instance"] = $"https://{ExternalHost}/",
            ["EntraExternalId:TenantId"] = ExternalTenant,
            ["EntraExternalId:ClientId"] = ExternalAudience,
            ["WorkforceM2M:TenantId"] = WorkforceTenant,
            ["WorkforceM2M:Audience"] = $"api://{AppId}",
            ["KeepSake:BaseUrl"] = ProfileService,
            ["KeepSake:Scope"] = ProfileScope,
            ["KeepSake:ProfileUrl"] = "https://accounts.example.test/profile",
            ["KeepSake:AccountLinkingUrl"] = "https://accounts.example.test/links",
            ["CosmosDb:Endpoint"] = "https://cosmos.example.test/",
            ["CosmosDb:DatabaseName"] = "test-db",
            ["CosmosDb:ContainerName"] = "test-items"
        }));
        return base.CreateHost(builder);
    }
}
