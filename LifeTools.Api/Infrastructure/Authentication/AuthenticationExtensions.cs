using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Identity.Web;
using Microsoft.IdentityModel.Logging;
using Microsoft.IdentityModel.Tokens;

namespace LifeTools.Api.Infrastructure.Authentication;

internal static class AuthenticationExtensions
{
    public const string UserAccess = "UserAccess";
    public const string InternalSync = "InternalSync";
    public const string WorkforceScheme = "WorkforceM2M";
    private const string UserScheme = JwtBearerDefaults.AuthenticationScheme;

    public static void AddApiAuthentication(this WebApplicationBuilder builder)
    {
        // Each policy selects its own handler. Avoid sending Workforce JWTs through External ID discovery.
        var authentication = builder.Services.AddAuthentication();
        authentication.AddMicrosoftIdentityWebApi(
            builder.Configuration.GetRequiredSection("EntraExternalId"),
            jwtBearerScheme: UserScheme);

        var workforce = builder.Configuration.GetRequiredSection(WorkforceScheme);
        var tenant = Guid.Parse(workforce["TenantId"]!);
        var authority = $"https://login.microsoftonline.com/{tenant}/v2.0";
        var audience = workforce["Audience"]!;
        var appId = Guid.Parse(audience.StartsWith("api://", StringComparison.Ordinal) ? audience[6..] : audience);
        var role = workforce["RequiredRole"] ?? "Internal.UserProfile.Sync";
        ArgumentException.ThrowIfNullOrWhiteSpace(role);

        builder.Services.AddSingleton(_ => LocalDevInternalKey.Load(builder.Environment));
        authentication.AddJwtBearer(WorkforceScheme, options =>
        {
            options.Authority = authority;
            options.MapInboundClaims = false;
            options.IncludeErrorDetails = false;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                ValidateIssuer = true,
                ValidIssuer = authority,
                ValidateAudience = true,
                ValidAudiences = [audience, appId.ToString()],
                IgnoreTrailingSlashWhenValidatingAudience = false,
                ValidateLifetime = true,
                RoleClaimType = "roles"
            };
            options.Events.OnTokenValidated = context =>
            {
                var principal = context.Principal!;
                if (principal.HasClaim(c => c.Type == "scp" || (c.Type == "idtyp" && c.Value != "app")) ||
                    (principal.FindFirstValue("tid") is { } tid && (!Guid.TryParse(tid, out var id) || id != tenant)))
                {
                    context.Fail("Expected a Workforce application token.");
                }

                return Task.CompletedTask;
            };

            if (builder.Environment.IsDevelopment())
            {
                options.Events.OnMessageReceived = context =>
                {
                    var key = context.HttpContext.RequestServices.GetRequiredService<LocalDevInternalKey>();
                    if (key.Matches(context.Request.Headers))
                    {
                        context.Principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("roles", role)], WorkforceScheme));
                        context.Success();
                    }

                    return Task.CompletedTask;
                };
            }
        });

        // Microsoft.Identity.Web sets this global flag while registering each scheme.
        IdentityModelEventSource.ShowPII = builder.Environment.IsDevelopment();

        builder.Services.AddAuthorizationBuilder()
            .AddPolicy(UserAccess, policy => policy
                .AddAuthenticationSchemes(UserScheme)
                .RequireAuthenticatedUser()
                .RequireScope("access_as_user"))
            .AddPolicy(InternalSync, policy => policy
                .AddAuthenticationSchemes(WorkforceScheme)
                .RequireAuthenticatedUser()
                .RequireClaim("roles", role));
    }
}
