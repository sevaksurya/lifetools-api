using LifeTools.Api.Infrastructure.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace LifeTools.Api.Infrastructure.OpenApi;

internal static class OpenApiExtensions
{
    public static void AddBearerAuthentication(this OpenApiOptions options)
    {
        const string scheme = JwtBearerDefaults.AuthenticationScheme;
        options.AddDocumentTransformer((document, _, _) =>
        {
            document.AddComponent(scheme, new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Description = "Entra External ID access token with the access_as_user scope."
            });
            document.AddComponent(AuthenticationExtensions.WorkforceScheme, new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Description = "Workforce application token with the internal user profile sync role."
            });
            return Task.CompletedTask;
        });

        options.AddOperationTransformer((operation, context, _) =>
        {
            var metadata = context.Description.ActionDescriptor.EndpointMetadata;
            if (metadata.OfType<IAuthorizeData>().Any() && !metadata.OfType<IAllowAnonymous>().Any())
            {
                var selectedScheme = metadata.OfType<IAuthorizeData>().Any(a => a.Policy == AuthenticationExtensions.InternalSync)
                    ? AuthenticationExtensions.WorkforceScheme
                    : scheme;
                operation.Security =
                [
                    new OpenApiSecurityRequirement
                    {
                        [new OpenApiSecuritySchemeReference(selectedScheme, context.Document)] = []
                    }
                ];
            }

            return Task.CompletedTask;
        });
    }
}
