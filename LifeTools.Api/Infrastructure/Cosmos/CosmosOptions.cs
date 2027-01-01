using System.ComponentModel.DataAnnotations;

namespace LifeTools.Api.Infrastructure.Cosmos;

public sealed class CosmosOptions
{
    public const string SectionName = "CosmosDb";

    [Required, Url]
    public required string Endpoint { get; init; }

    [Required]
    public required string DatabaseName { get; init; }

    [Required]
    public required string ContainerName { get; init; }
}
