using Microsoft.Extensions.Caching.Memory;
using Microsoft.Identity.Web;

namespace LifeTools.Api.Features.Users;

public interface ICurrentUserContext
{
    string? Oid { get; }
    Task<string?> GetUserIdAsync(CancellationToken ct, bool refresh = false);
}

internal sealed class CurrentUserContext(
    IHttpContextAccessor accessor, IMemoryCache cache, IUserIdentityRepository identities) : ICurrentUserContext
{
    public string? Oid { get; } = UserIdentity.NormalizeOid(accessor.HttpContext?.User.GetObjectId());

    public async Task<string?> GetUserIdAsync(CancellationToken ct, bool refresh = false)
    {
        if (Oid is null)
            return null;

        var key = new OidCacheKey(Oid);
        if (!refresh && cache.TryGetValue(key, out string? cached))
            return cached;

        var lookup = await identities.GetLookupAsync(Oid, ct);
        if (lookup is null)
        {
            cache.Remove(key);
            return null;
        }

        key.Remember(cache, lookup.CanonicalUserId);
        return lookup.CanonicalUserId;
    }
}

internal readonly record struct OidCacheKey(string Oid)
{
    public void Remember(IMemoryCache cache, string userId) =>
        cache.Set(this, userId, new MemoryCacheEntryOptions
        {
            SlidingExpiration = TimeSpan.FromMinutes(10)
        });
}
