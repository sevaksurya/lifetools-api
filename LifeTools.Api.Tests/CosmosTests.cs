using System.Text.Json;
using LifeTools.Api.Infrastructure.Cosmos;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.DependencyInjection;

namespace LifeTools.Api.Tests;

public class CosmosTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public void ClientUsesConfiguredContainerAndPreservesThePartitionKey()
    {
        var client = factory.Services.GetRequiredService<CosmosClient>();
        var container = factory.Services.GetRequiredService<ICosmosContext>().Container;
        Assert.Same(client, factory.Services.GetRequiredService<CosmosClient>());
        Assert.Equal(new Uri("https://cosmos.example.test/"), client.Endpoint);
        Assert.Equal("test-db", container.Database.Id);
        Assert.Equal("test-items", container.Id);

        var item = new TestDocument
        {
            Id = "item-1",
            UserId = "user-1",
            Type = "test",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        var json = JsonSerializer.SerializeToElement(item, client.ClientOptions.UseSystemTextJsonSerializerWithOptions);
        Assert.Equal(item.Id, json.GetProperty("id").GetString());
        Assert.Equal(item.UserId, json.GetProperty("userId").GetString());
        Assert.Equal(item.Type, json.GetProperty("type").GetString());
        Assert.Equal(item.CreatedAt, json.GetProperty("createdAt").GetDateTimeOffset());
        Assert.Equal(item.UpdatedAt, json.GetProperty("updatedAt").GetDateTimeOffset());
        Assert.False(json.TryGetProperty("optionalValue", out _));
    }

    private sealed record TestDocument : CosmosDocument
    {
        public string? OptionalValue { get; init; }
    }
}
