using Azure.Core;
using Azure.Identity;
using LifeTools.Api.Features.Health;
using LifeTools.Api.Features.Me;
using LifeTools.Api.Features.Users;
using LifeTools.Api.Infrastructure.Authentication;
using LifeTools.Api.Infrastructure.Cosmos;
using LifeTools.Api.Infrastructure.KeepSake;
using LifeTools.Api.Infrastructure.OpenApi;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

// Check the merged settings before authentication parses identifiers or clients use URLs.
var missing = new[] { "CosmosDb", "EntraExternalId", "WorkforceM2M", "KeepSake" }
    .SelectMany(section => builder.Configuration.GetRequiredSection(section).GetChildren())
    .Where(setting => string.IsNullOrWhiteSpace(setting.Value) || setting.Value == "<PLACEHOLDER>")
    .Select(setting => setting.Path)
    .ToArray();
if (missing.Length > 0)
    throw new InvalidOperationException($"Configure {string.Join(", ", missing)}. See docs/DEPLOYMENT.md.");

builder.AddApiAuthentication();
builder.Services.AddSingleton<TokenCredential>(_ => new DefaultAzureCredential());
builder.Services.AddCosmos();
builder.Services.AddKeepSake();
builder.Services.AddHttpContextAccessor();
builder.Services.AddMemoryCache();
builder.Services.AddScoped<IUserIdentityRepository, UserIdentityRepository>();
builder.Services.AddScoped<ICurrentUserContext, CurrentUserContext>();

if (builder.Environment.IsDevelopment())
{
    builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
        .WithOrigins("http://localhost:4200")
        .AllowAnyMethod()
        .AllowAnyHeader()
        .WithExposedHeaders("ETag")));
    builder.Services.AddOpenApi(options => options.AddBearerAuthentication());
}

var app = builder.Build();

// Azure Container Apps ingress handles TLS and CORS in production.
if (app.Environment.IsDevelopment())
{
    app.UseCors();
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.UseAuthentication();
app.UseAuthorization();

app.MapHealth();
app.MapMe();
app.MapUsers();

app.Run();

public partial class Program;
