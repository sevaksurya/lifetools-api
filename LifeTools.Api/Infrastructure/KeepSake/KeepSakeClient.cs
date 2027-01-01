using System.Net;
using System.Text.Json;

namespace LifeTools.Api.Infrastructure.KeepSake;

public interface IKeepSakeClient
{
    Task<KeepSakeUserDto?> GetUserByOidAsync(string oid, CancellationToken ct);
    Task<KeepSakeUserDto> UpdateUsernameAsync(string userId, string userName, CancellationToken ct);
}

internal sealed class KeepSakeClient(HttpClient client) : IKeepSakeClient
{
    public async Task<KeepSakeUserDto?> GetUserByOidAsync(string oid, CancellationToken ct)
    {
        using var response = await client.GetAsync($"/api/internal/users/by-oid/{Uri.EscapeDataString(oid)}", ct);
        return response.StatusCode == HttpStatusCode.NotFound ? null : await ReadUserAsync(response, ct);
    }

    public async Task<KeepSakeUserDto> UpdateUsernameAsync(string userId, string userName, CancellationToken ct)
    {
        using var response = await client.PatchAsJsonAsync(
            $"/api/internal/users/{Uri.EscapeDataString(userId)}/username", new { userName }, ct);
        return await ReadUserAsync(response, ct);
    }

    private static async Task<KeepSakeUserDto> ReadUserAsync(HttpResponseMessage response, CancellationToken ct)
    {
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<KeepSakeUserDto>(ct)
            ?? throw new JsonException("Expected a KeepSake profile.");
    }
}
