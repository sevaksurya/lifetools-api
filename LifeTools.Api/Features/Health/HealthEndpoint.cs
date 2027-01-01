using System.Net;
using System.Text.Json.Serialization;
using Azure.Identity;
using LifeTools.Api.Infrastructure.Cosmos;
using Microsoft.Azure.Cosmos;

namespace LifeTools.Api.Features.Health;

internal static class HealthEndpoint
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(5);

    public static void MapHealth(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/health", GetHealthAsync)
            .WithName("GetHealth")
            .WithSummary("Check API availability and Cosmos container access.")
            .AllowAnonymous();
    }

    private static async Task<HealthResponse> GetHealthAsync(
        ICosmosContext cosmos, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ProbeTimeout);

        string? errorCategory = null;
        try
        {
            // Also bound the wait if credential discovery is slow to observe cancellation.
            await cosmos.Container.ReadContainerAsync(cancellationToken: timeout.Token).WaitAsync(timeout.Token);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            errorCategory = ex switch
            {
                AuthenticationFailedException or CosmosException { StatusCode: HttpStatusCode.Unauthorized } => "authentication",
                CosmosException { StatusCode: HttpStatusCode.Forbidden } => "authorization",
                CosmosException { StatusCode: HttpStatusCode.NotFound } => "not_found",
                CosmosException { StatusCode: HttpStatusCode.TooManyRequests } => "throttled",
                OperationCanceledException or TimeoutException or CosmosException { StatusCode: HttpStatusCode.RequestTimeout } => "timeout",
                _ => "unavailable"
            };
            loggerFactory.CreateLogger("Health").LogWarning("Cosmos container check failed ({Category})", errorCategory);
        }

        return new HealthResponse(
            errorCategory is null ? "ok" : "degraded",
            "lifetools-api",
            DateTimeOffset.UtcNow,
            errorCategory is null,
            errorCategory);
    }
}

internal sealed record HealthResponse(
    string Status,
    string Service,
    DateTimeOffset TimestampUtc,
    bool CosmosConnected,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ErrorCategory);
