using System.Net;
using LifeTools.Api.Infrastructure.Cosmos;
using LifeTools.Api.Infrastructure.KeepSake;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Caching.Memory;

namespace LifeTools.Api.Features.Users;

public interface IUserIdentityRepository
{
    Task<OidLookupDocument?> GetLookupAsync(string oid, CancellationToken ct);
    Task<UserProfileDocument?> GetProfileAsync(string userId, CancellationToken ct);
    Task<UserProfileDocument> UpsertAsync(KeepSakeUserDto user, CancellationToken ct);
    Task RemoveLookupAsync(string oid, DateTimeOffset asOf, CancellationToken ct);
}

internal sealed class UserIdentityRepository(ICosmosContext cosmos, IMemoryCache cache) : IUserIdentityRepository
{
    public async Task<OidLookupDocument?> GetLookupAsync(string oid, CancellationToken ct) =>
        (await ReadAsync<OidLookupDocument>(oid, OidLookupDocument.Partition, ct))?.Resource;

    public async Task<UserProfileDocument?> GetProfileAsync(string userId, CancellationToken ct) =>
        (await ReadAsync<UserProfileDocument>(UserProfileDocument.ProfileId, userId, ct))?.Resource;

    public async Task<UserProfileDocument> UpsertAsync(KeepSakeUserDto user, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await ApplySnapshotAsync(user, ct);
            }
            catch (CosmosException ex) when (attempt < 2 &&
                ex.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed)
            {
                // A webhook and a user request can race. Re-read the winner before applying any changes.
            }
        }
    }

    private async Task<UserProfileDocument> ApplySnapshotAsync(KeepSakeUserDto user, CancellationToken ct)
    {
        var current = await ReadAsync<UserProfileDocument>(UserProfileDocument.ProfileId, user.UserId, ct);
        var previous = current?.Resource;
        if (previous is not null && previous.UpdatedAt > user.UpdatedAtUtc)
            return previous;

        var profile = UserProfileDocument.From(user, previous);
        // Remove obsolete links before replacing the old list so a failed delivery can be replayed.
        if (previous is not null)
        {
            foreach (var oid in previous.Oids.Except(profile.Oids))
                await DeleteLookupAsync(oid, profile.UserId, profile.UpdatedAt, ct);
        }

        await UpsertItemAsync(profile, current, ct);
        foreach (var oid in profile.Oids)
        {
            var existing = await ReadAsync<OidLookupDocument>(oid, OidLookupDocument.Partition, ct);
            if (existing?.Resource.UpdatedAt > profile.UpdatedAt)
            {
                cache.Remove(new OidCacheKey(oid));
                continue;
            }

            var lookup = new OidLookupDocument
            {
                Id = oid,
                UserId = OidLookupDocument.Partition,
                Type = "oidLookup",
                CanonicalUserId = user.UserId,
                CreatedAt = existing?.Resource.CreatedAt ?? profile.UpdatedAt,
                UpdatedAt = profile.UpdatedAt
            };
            await UpsertItemAsync(lookup, existing, ct);
            new OidCacheKey(oid).Remember(cache, user.UserId);
        }

        return profile;
    }

    public Task RemoveLookupAsync(string oid, DateTimeOffset asOf, CancellationToken ct) =>
        DeleteLookupAsync(oid, null, asOf, ct);

    private async Task DeleteLookupAsync(string oid, string? owner, DateTimeOffset version, CancellationToken ct)
    {
        cache.Remove(new OidCacheKey(oid));
        var existing = await ReadAsync<OidLookupDocument>(oid, OidLookupDocument.Partition, ct);
        if (existing is null || (owner is not null && existing.Resource.CanonicalUserId != owner) ||
            existing.Resource.UpdatedAt > version)
            return;

        try
        {
            await cosmos.Container.DeleteItemAsync<OidLookupDocument>(oid, new PartitionKey(OidLookupDocument.Partition),
                new ItemRequestOptions { IfMatchEtag = existing.ETag }, ct);
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            // Another delivery already removed it.
        }
        cache.Remove(new OidCacheKey(oid));
    }

    private async Task<ItemResponse<T>?> ReadAsync<T>(string id, string partition, CancellationToken ct)
        where T : CosmosDocument
    {
        try
        {
            return await cosmos.Container.ReadItemAsync<T>(id, new PartitionKey(partition), cancellationToken: ct);
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    // Conditional creation and replacement also protect the first write from competing snapshots.
    private async Task UpsertItemAsync<T>(T item, ItemResponse<T>? existing, CancellationToken ct) where T : CosmosDocument
    {
        var partition = new PartitionKey(item.UserId);
        var options = new ItemRequestOptions { EnableContentResponseOnWrite = false, IfMatchEtag = existing?.ETag };
        if (existing is null)
            await cosmos.Container.CreateItemAsync(item, partition, options, ct);
        else
            await cosmos.Container.ReplaceItemAsync(item, item.Id, partition, options, ct);
    }
}
