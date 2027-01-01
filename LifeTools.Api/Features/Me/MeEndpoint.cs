using System.Security.Claims;
using LifeTools.Api.Infrastructure.Authentication;
using Microsoft.Identity.Web;

namespace LifeTools.Api.Features.Me;

internal static class MeEndpoint
{
    public static void MapMe(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/me", GetMe)
            .WithName("GetMe")
            .WithSummary("Get the signed-in user's identity and delegated scopes.")
            .RequireAuthorization(AuthenticationExtensions.UserAccess)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);
    }

    private static MeResponse GetMe(HttpContext context)
    {
        var user = context.User;
        var scopes = user.Claims
            .Where(claim => claim.Type is ClaimConstants.Scp or ClaimConstants.Scope)
            .SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        return new MeResponse(
            user.GetObjectId(),
            user.FindFirstValue("email") ?? user.FindFirstValue(ClaimTypes.Email) ?? user.FindFirstValue("emails"),
            user.FindFirstValue(ClaimConstants.Name) ?? user.FindFirstValue(ClaimTypes.Name),
            scopes,
            user.GetTenantId());
    }
}

internal sealed record MeResponse(string? Oid, string? Email, string? Name, string[] Scopes, string? TenantId);
