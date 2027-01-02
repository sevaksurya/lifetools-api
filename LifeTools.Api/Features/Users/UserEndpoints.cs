using System.Net;
using System.Text.Json;
using Azure.Identity;
using LifeTools.Api.Infrastructure.Authentication;
using LifeTools.Api.Infrastructure.KeepSake;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Options;

namespace LifeTools.Api.Features.Users;

internal static class UserEndpoints
{
    public static void MapUsers(this IEndpointRouteBuilder endpoints)
    {
        var api = endpoints.MapGroup("/api").AddEndpointFilter(HandleDependencyErrorsAsync);
        api.MapPost("/users/bootstrap", BootstrapAsync)
            .WithName("BootstrapUser")
            .WithSummary("Load the current profile, optionally refreshing it from KeepSake.")
            .RequireAuthorization(AuthenticationExtensions.UserAccess)
            .Produces<UserProfileResponse>()
            .Produces<MissingUserResponse>(StatusCodes.Status404NotFound);

        api.MapPatch("/users/me/username", UpdateUsernameAsync)
            .WithName("UpdateUsername")
            .WithSummary("Save a username in KeepSake and refresh the local profile.")
            .RequireAuthorization(AuthenticationExtensions.UserAccess)
            .Produces<UserProfileResponse>()
            .ProducesValidationProblem()
            .Produces<MissingUserResponse>(StatusCodes.Status404NotFound);

        api.MapPost("/internal/users/sync", SyncAsync)
            .WithName("SyncUser")
            .WithSummary("Apply a complete KeepSake profile and its active sign-in methods.")
            .RequireAuthorization(AuthenticationExtensions.InternalSync)
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);
    }

    private static async Task<IResult> BootstrapAsync(
        ICurrentUserContext current, IUserIdentityRepository identities, IKeepSakeClient keepSake,
        IOptions<KeepSakeOptions> options, CancellationToken ct, bool forceRefresh = false)
    {
        if (current.Oid is not { } oid)
            return Results.StatusCode(StatusCodes.Status403Forbidden);

        var id = forceRefresh ? null : await current.GetUserIdAsync(ct);
        if (id is not null &&
            await identities.GetProfileAsync(id, ct) is { } cached && cached.Oids.Contains(oid))
            return Profile(cached, options.Value);

        var requestedAt = DateTimeOffset.UtcNow;
        var user = await keepSake.GetUserByOidAsync(oid, ct);
        if (user is null)
        {
            if (forceRefresh || id is not null)
                await identities.RemoveLookupAsync(oid, requestedAt, ct);
            return MissingUser(options.Value);
        }

        return await StoreProfileAsync(user, oid, identities, options.Value, ct);
    }

    private static async Task<IResult> UpdateUsernameAsync(
        UpdateUsernameRequest request, ICurrentUserContext current, IUserIdentityRepository identities,
        IKeepSakeClient keepSake, IOptions<KeepSakeOptions> options, CancellationToken ct)
    {
        if (current.Oid is not { } oid)
            return Results.StatusCode(StatusCodes.Status403Forbidden);

        var name = request.UserName?.Trim();
        if (name is null || name.Length is < 2 or > 40 || name.Any(char.IsControl))
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["userName"] = ["Use 2 to 40 characters without control characters."]
            });

        // Recheck the durable mapping before a write, even when this replica has a hot cache entry.
        var userId = await current.GetUserIdAsync(ct, refresh: true);
        if (userId is null)
        {
            var user = await keepSake.GetUserByOidAsync(oid, ct);
            if (user is null)
                return MissingUser(options.Value);
            if (UserIdentity.Normalize(user) is not { } verified || !verified.Oids.Contains(oid))
                return Results.StatusCode(StatusCodes.Status502BadGateway);
            userId = verified.UserId;
        }

        KeepSakeUserDto updated;
        try
        {
            updated = await keepSake.UpdateUsernameAsync(userId, name, ct);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return MissingUser(options.Value);
        }
        if (updated.UserId != userId)
            return Results.StatusCode(StatusCodes.Status502BadGateway);
        return await StoreProfileAsync(updated, oid, identities, options.Value, ct);
    }

    private static async Task<IResult> StoreProfileAsync(KeepSakeUserDto user, string oid,
        IUserIdentityRepository identities, KeepSakeOptions options, CancellationToken ct)
    {
        if (UserIdentity.Normalize(user) is not { } verified || !verified.Oids.Contains(oid))
            return Results.StatusCode(StatusCodes.Status502BadGateway);

        var profile = await identities.UpsertAsync(verified, ct);
        return profile.Oids.Contains(oid) ? Profile(profile, options) : MissingUser(options);
    }

    private static async Task<IResult> SyncAsync(
        KeepSakeUserDto user, IUserIdentityRepository identities, CancellationToken ct)
    {
        if (UserIdentity.Normalize(user) is not { } verified)
            return Results.BadRequest();

        await identities.UpsertAsync(verified, ct);
        return Results.Ok();
    }

    private static IResult Profile(UserProfileDocument profile, KeepSakeOptions options) =>
        Results.Ok(new UserProfileResponse(profile.UserId, profile.UserName, profile.AvatarName,
            profile.AvatarUrl, profile.SyncedAtUtc, options.ProfileUrl, options.AccountLinkingUrl));

    private static IResult MissingUser(KeepSakeOptions options) =>
        Results.NotFound(new MissingUserResponse("USER_NOT_IN_KEEPSAKE",
            "Create or link your profile in KeepSake to continue.", options.ProfileUrl));

    private static async ValueTask<object?> HandleDependencyErrorsAsync(
        EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try
        {
            return await next(context);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or CosmosException or AuthenticationFailedException
                                   || ex is OperationCanceledException && !context.HttpContext.RequestAborted.IsCancellationRequested)
        {
            var status = ex switch
            {
                OperationCanceledException => StatusCodes.Status504GatewayTimeout,
                CosmosException or AuthenticationFailedException => StatusCodes.Status503ServiceUnavailable,
                _ => StatusCodes.Status502BadGateway
            };
            var logger = context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Users");
            if (ex is HttpRequestException { StatusCode: { } upstream })
                logger.LogWarning("Profile dependency returned HTTP {UpstreamStatusCode}, returning {StatusCode}",
                    (int)upstream, status);
            else if (ex is HttpRequestException http)
                logger.LogWarning("Profile HTTP request failed ({HttpRequestError}), returning {StatusCode}",
                    http.HttpRequestError, status);
            else
                logger.LogWarning("Profile dependency failed ({Failure}), returning {StatusCode}", ex.GetType().Name, status);
            return Results.Problem(statusCode: status);
        }
    }
}

internal sealed record UpdateUsernameRequest(string? UserName);
internal sealed record MissingUserResponse(string Code, string Message, string OnboardingUrl);
internal sealed record UserProfileResponse(string UserId, string? UserName, string? AvatarName, string? AvatarUrl,
    DateTimeOffset SyncedAtUtc, string ManageAvatarUrl, string ManageLinkedAccountsUrl);
