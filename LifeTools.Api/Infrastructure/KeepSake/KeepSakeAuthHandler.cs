using System.Net.Http.Headers;
using Azure.Core;
using LifeTools.Api.Infrastructure.Authentication;
using Microsoft.Extensions.Options;

namespace LifeTools.Api.Infrastructure.KeepSake;

internal sealed class KeepSakeAuthHandler(
    TokenCredential credential, IOptions<KeepSakeOptions> options, IHostEnvironment environment, LocalDevInternalKey key)
    : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var destination = request.RequestUri!;
        if (environment.IsDevelopment() && key.Value is { } localKey)
        {
            if (!destination.IsLoopback || destination.Scheme is not ("http" or "https"))
                throw new InvalidOperationException("A local development key requires a loopback KeepSake URL.");

            request.Headers.Add(LocalDevInternalKey.Header, localKey);
        }
        else
        {
            if (destination.Scheme != Uri.UriSchemeHttps)
                throw new InvalidOperationException("KeepSake bearer authentication requires HTTPS.");

            var token = await credential.GetTokenAsync(new TokenRequestContext([options.Value.Scope]), ct);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        }

        return await base.SendAsync(request, ct);
    }
}
