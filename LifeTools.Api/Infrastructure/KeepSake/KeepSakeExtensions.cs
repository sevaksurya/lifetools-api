using Microsoft.Extensions.Options;

namespace LifeTools.Api.Infrastructure.KeepSake;

internal static class KeepSakeExtensions
{
    public static void AddKeepSake(this IServiceCollection services)
    {
        services.AddOptions<KeepSakeOptions>()
            .BindConfiguration("KeepSake")
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddTransient<KeepSakeAuthHandler>();
        services.AddHttpClient<IKeepSakeClient, KeepSakeClient>((provider, client) =>
            {
                var settings = provider.GetRequiredService<IOptions<KeepSakeOptions>>().Value;
                client.BaseAddress = new Uri(settings.BaseUrl);
                client.Timeout = TimeSpan.FromSeconds(15);
            })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            .AddHttpMessageHandler<KeepSakeAuthHandler>()
            // The built-in HTTP logs include the OID or canonical user ID in the request path.
            .RemoveAllLoggers();
    }
}
