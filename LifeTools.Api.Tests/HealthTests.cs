using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LifeTools.Api.Infrastructure.Cosmos;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace LifeTools.Api.Tests;

public class HealthTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Theory]
    [InlineData(HttpStatusCode.OK, null)]
    [InlineData(HttpStatusCode.Unauthorized, "authentication")]
    [InlineData(HttpStatusCode.Forbidden, "authorization")]
    [InlineData(HttpStatusCode.NotFound, "not_found")]
    [InlineData(HttpStatusCode.TooManyRequests, "throttled")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "unavailable")]
    [InlineData(HttpStatusCode.RequestTimeout, "timeout")]
    public async Task AnonymousCheckReportsContainerStatus(HttpStatusCode cosmosStatus, string? errorCategory)
    {
        var container = new Mock<Container>(MockBehavior.Strict);
        var read = container.Setup(c => c.ReadContainerAsync(null, It.IsAny<CancellationToken>()));
        if (cosmosStatus == HttpStatusCode.OK)
        {
            read.ReturnsAsync(Mock.Of<ContainerResponse>());
        }
        else
        {
            read.ThrowsAsync(new CosmosException("Private diagnostic", cosmosStatus, 0, "test", 0));
        }

        using var client = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton(Mock.Of<ICosmosContext>(db => db.Container == container.Object)))).CreateClient();
        using var response = await client.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var health = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("lifetools-api", health.GetProperty("service").GetString());
        Assert.Equal(TimeSpan.Zero, health.GetProperty("timestampUtc").GetDateTimeOffset().Offset);
        Assert.Equal(errorCategory is null ? "ok" : "degraded", health.GetProperty("status").GetString());
        Assert.Equal(errorCategory is null, health.GetProperty("cosmosConnected").GetBoolean());
        Assert.Equal(errorCategory is not null, health.TryGetProperty("errorCategory", out var error));
        if (errorCategory is not null)
        {
            Assert.Equal(errorCategory, error.GetString());
        }
        Assert.DoesNotContain("Private diagnostic", health.GetRawText());
        container.Verify(c => c.ReadContainerAsync(null, It.IsAny<CancellationToken>()), Times.Once);
    }
}
