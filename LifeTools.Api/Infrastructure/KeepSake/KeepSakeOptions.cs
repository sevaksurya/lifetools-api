using System.ComponentModel.DataAnnotations;

namespace LifeTools.Api.Infrastructure.KeepSake;

internal sealed class KeepSakeOptions
{
    [Required, Url]
    public required string BaseUrl { get; init; }

    [Required]
    public required string Scope { get; init; }

    [Required, Url]
    public required string ProfileUrl { get; init; }

    [Required, Url]
    public required string AccountLinkingUrl { get; init; }
}
