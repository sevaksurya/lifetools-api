using LifeTools.Api.Infrastructure.KeepSake;

namespace LifeTools.Api.Features.Users;

internal static class UserIdentity
{
    public static string? NormalizeOid(string? oid)
    {
        if (!Guid.TryParse(oid, out var id) || id == Guid.Empty)
            return null;
        return id.ToString();
    }

    public static KeepSakeUserDto? Normalize(KeepSakeUserDto user)
    {
        if (string.IsNullOrWhiteSpace(user.UserId) || user.UserId is OidLookupDocument.Partition or "." or ".." ||
            user.UserId.IndexOfAny(['/', '\\', '?', '#']) >= 0 || user.Oids is null || user.UpdatedAtUtc == default)
            return null;

        var oids = new List<string>(user.Oids.Count);
        foreach (var value in user.Oids)
        {
            if (NormalizeOid(value) is not { } oid)
                return null;
            oids.Add(oid);
        }
        return user with { Oids = oids };
    }
}
