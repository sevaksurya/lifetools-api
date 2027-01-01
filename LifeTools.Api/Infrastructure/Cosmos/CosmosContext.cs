using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Options;

namespace LifeTools.Api.Infrastructure.Cosmos;

public interface ICosmosContext
{
    Container Container { get; }
}

internal sealed class CosmosContext(CosmosClient client, IOptions<CosmosOptions> options) : ICosmosContext
{
    public Container Container { get; } = client.GetContainer(options.Value.DatabaseName, options.Value.ContainerName);
}
