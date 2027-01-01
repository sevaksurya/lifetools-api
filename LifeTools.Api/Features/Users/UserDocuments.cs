using LifeTools.Api.Infrastructure.Cosmos;
using LifeTools.Api.Infrastructure.KeepSake;

namespace LifeTools.Api.Features.Users;

public sealed record OidLookupDocument : CosmosDocument
{
    public const string Partition = "OID_LOOKUP";
    public required string CanonicalUserId { get; init; }
}

public sealed record UserProfileDocument : CosmosDocument
{
    public const string ProfileId = "profile";
    public required List<string> Oids { get; init; }
    public string? UserName { get; init; }
    public string? AvatarName { get; init; }
    public string? AvatarUrl { get; init; }
    public required DateTimeOffset SyncedAtUtc { get; init; }

    internal static UserProfileDocument From(KeepSakeUserDto user, UserProfileDocument? previous)
    {
        var version = user.UpdatedAtUtc.ToUniversalTime();
        return new UserProfileDocument
        {
            Id = ProfileId,
            UserId = user.UserId,
            Type = "userProfile",
            Oids = user.Oids.Distinct(StringComparer.Ordinal).ToList(),
            UserName = user.UserName,
            AvatarName = user.AvatarName,
            AvatarUrl = user.AvatarUrl,
            CreatedAt = previous?.CreatedAt ?? version,
            UpdatedAt = version,
            SyncedAtUtc = DateTimeOffset.UtcNow
        };
    }
}
