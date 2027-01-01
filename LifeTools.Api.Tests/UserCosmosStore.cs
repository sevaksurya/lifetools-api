using System.Net;
using LifeTools.Api.Features.Users;
using LifeTools.Api.Infrastructure.Cosmos;
using Microsoft.Azure.Cosmos;
using Moq;

namespace LifeTools.Api.Tests;

// Exercise the production repository and verify each Cosmos (partition, id) pair without Azure.
internal sealed class UserCosmosStore : ICosmosContext
{
    private readonly Mock<Container> container = new(MockBehavior.Strict);
    private readonly Dictionary<(PartitionKey, string), (CosmosDocument Document, string ETag)> items = [];
    public Container Container => container.Object;
    public List<string> Operations { get; } = [];

    public UserCosmosStore()
    {
        Configure<OidLookupDocument>();
        Configure<UserProfileDocument>();
        container.Setup(c => c.DeleteItemAsync<OidLookupDocument>(It.IsAny<string>(), It.IsAny<PartitionKey>(),
            It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string oid, PartitionKey pk, ItemRequestOptions options, CancellationToken _) =>
            {
                Assert.Equal(new PartitionKey("OID_LOOKUP"), pk);
                Assert.Equal(items[(pk, oid)].ETag, options.IfMatchEtag);
                Operations.Add($"delete {oid}");
                items.Remove((pk, oid));
                return Mock.Of<ItemResponse<OidLookupDocument>>();
            });
    }

    public void Seed(CosmosDocument item) =>
        items[(new PartitionKey(item.UserId), item.Id)] = (item, Guid.NewGuid().ToString());

    public UserProfileDocument Profile(string id = "42") =>
        (UserProfileDocument)items[(new PartitionKey(id), "profile")].Document;

    public OidLookupDocument? Lookup(string oid) =>
        (OidLookupDocument?)items.GetValueOrDefault((new PartitionKey("OID_LOOKUP"), oid)).Document;

    private void Configure<T>() where T : CosmosDocument
    {
        container.Setup(c => c.ReadItemAsync<T>(It.IsAny<string>(), It.IsAny<PartitionKey>(), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync((string id, PartitionKey pk, ItemRequestOptions? _, CancellationToken _) =>
            {
                Operations.Add($"read {id}");
                if (!items.TryGetValue((pk, id), out var item))
                    throw new CosmosException("Missing item", HttpStatusCode.NotFound, 0, "test", 0);
                return Mock.Of<ItemResponse<T>>(r => r.Resource == (T)item.Document && r.ETag == item.ETag);
            });
        container.Setup(c => c.CreateItemAsync(It.IsAny<T>(), It.IsAny<PartitionKey?>(),
            It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((T item, PartitionKey? pk, ItemRequestOptions _, CancellationToken _) =>
            {
                Assert.False(items.ContainsKey((pk!.Value, item.Id)));
                return Save(item, pk);
            });
        container.Setup(c => c.ReplaceItemAsync(It.IsAny<T>(), It.IsAny<string>(), It.IsAny<PartitionKey?>(),
            It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((T item, string id, PartitionKey? pk, ItemRequestOptions options, CancellationToken _) =>
            {
                Assert.Equal(item.Id, id);
                Assert.Equal(items[(pk!.Value, id)].ETag, options.IfMatchEtag);
                return Save(item, pk);
            });
    }

    private ItemResponse<T> Save<T>(T item, PartitionKey? pk) where T : CosmosDocument
    {
        Assert.Equal(new PartitionKey(item.UserId), pk);
        Operations.Add($"write {item.Id}");
        Seed(item);
        return Mock.Of<ItemResponse<T>>();
    }
}
