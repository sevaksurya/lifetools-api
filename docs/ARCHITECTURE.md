# LifeTools API architecture

LifeTools is a .NET 10 Minimal API. It uses Microsoft Entra for authentication, KeepSake as the source of user profiles and Azure Cosmos DB for profile and identity lookups.

## Phase 4 delivery

`azure-pipelines.yml` runs the Release build and offline tests on pushes to `main`. The production stage requires a successful build on `refs/heads/main`. It publishes one image to GHCR under a build ID and `latest`, then configures Azure Container Apps with the build ID, HTTP port `8080` and the runtime settings. It waits for the new revision to be ready and checks `GET /api/health` over HTTPS.

Tracked settings contain placeholders. At startup, the API checks the merged configuration before registering authentication. Development uses .NET user secrets. Production reads the environment supplied by Container Apps. Only the deployment stage references the production variable group. See [Deployment](DEPLOYMENT.md) for configuration, identity and registry prerequisites.

## Request handling

`LifeTools.Api/Program.cs` registers services and maps vertical slices. Development CORS runs before JWT authentication and authorization so browser preflights can complete without a token.

| Slice | Route | Dependencies |
| --- | --- | --- |
| `Features/Health` | `GET /api/health` | Anonymous, reads container metadata through `ICosmosContext` |
| `Features/Me` | `GET /api/me` | `UserAccess` policy, reads `HttpContext.User` |
| `Features/Users` | `POST /api/users/bootstrap` | `UserAccess`, current user, Cosmos profile and KeepSake on refresh or miss |
| `Features/Users` | `PATCH /api/users/me/username` | `UserAccess`, current user, KeepSake write followed by Cosmos synchronization |
| `Features/Users` | `POST /api/internal/users/sync` | `InternalSync`, applies the complete KeepSake snapshot to Cosmos |

See [API contracts](API_CONTRACTS.md) for response shapes and failure behavior.

## Identity

`Infrastructure/Authentication/AuthenticationExtensions.cs` registers Microsoft.Identity.Web through `AddMicrosoftIdentityWebApi` using the `EntraExternalId` configuration section.

| Setting | Value |
| --- | --- |
| Authority derived from `Instance` and `TenantId` | `<instance>/<external-tenant-id>/v2.0` |
| API client ID and v2 audience | `EntraExternalId:ClientId` |
| Delegated scope | `access_as_user` |

Each policy selects one authentication handler. `UserAccess` selects `Bearer`, requires an authenticated External ID principal and checks the delegated scope. `InternalSync` selects `WorkforceM2M` and requires an exact `roles` value. Development OpenAPI describes the two schemes separately. The PII flag is set after registering both handlers.

| Workforce setting | Value |
| --- | --- |
| Authority derived from `WorkforceM2M:TenantId` | `https://login.microsoftonline.com/<workforce-tenant-id>/v2.0` |
| `WorkforceM2M:Audience` | `api://<application-id>` or the bare application GUID |
| `WorkforceM2M:RequiredRole` | Defaults to `Internal.UserProfile.Sync` in the authentication policy |

The named handler validates signature, issuer, audience and lifetime. It rejects delegated `scp` claims, a non-application `idtyp` and a conflicting `tid`. Assign the application role to the KeepSake service identity and request `api://<lifetools-workforce-application-id>/.default` for the webhook. See Microsoft's [access token claims reference](https://learn.microsoft.com/en-us/entra/identity-platform/access-token-claims-reference).

## KeepSake integration

KeepSake owns profile fields and account links. `Infrastructure/KeepSake` registers `IKeepSakeClient` through `IHttpClientFactory`. The delegating handler uses the singleton `DefaultAzureCredential` shared with Cosmos and lets Azure.Identity cache tokens by scope. Grant the LifeTools identity KeepSake's `Internal.UserDetails.ReadWrite` application role. The client uses a 15-second timeout and disables redirects, cookies and default request logging because URLs contain identifiers.

The Users endpoint filter logs an upstream HTTP status when available or the HTTP transport error category when no response arrived. It omits exception messages, request URLs, headers and response bodies.

| Setting | Purpose |
| --- | --- |
| `KeepSake:BaseUrl` | Server origin for internal profile requests |
| `KeepSake:Scope` | The pipeline appends `/.default` to `KEEPSAKE_INTERNAL_APP_ID` for the outbound application token |
| `KeepSake:ProfileUrl` | Browser destination for profiles and onboarding |
| `KeepSake:AccountLinkingUrl` | Browser destination for linked accounts |

LifeTools calls `GET /api/internal/users/by-oid/{oid}` for a fresh profile and `PATCH /api/internal/users/{userId}/username` with the trimmed name. Both return the same snapshot as the inbound webhook. A webhook never triggers an outbound call. The browser management links are independent of the server base URL.

Verify the Workforce issuer, both API registrations and the two browser routes against the target KeepSake deployment. The inbound webhook audience identifies LifeTools. The outbound scope identifies KeepSake.

### Local service authentication

Use the KeepSake HTTPS launch profile and point its `LifeToolsSync:BaseUrl` at the local LifeTools server. For local testing without Workforce credentials, set the same random `LocalDevInternalKey` in both backends' user-secrets stores. From the LifeTools API root, the command template is

```sh
dotnet user-secrets set "LocalDevInternalKey" "<shared-random-local-value>" --project LifeTools.Api
```

Restart the APIs after changing the key. LifeTools reads the key only from its user-secrets store in Development. A matching `X-Local-Dev-Internal-Key` header authenticates only `InternalSync`. Outbound requests use this header only for loopback destinations. With no key or outside Development, the client requires HTTPS and requests a Workforce access token. Keep the key out of browser code, URLs, tracked settings and production. External ID and Cosmos access are still required for their respective operations.

## Cosmos DB for NoSQL

The `CosmosDb` section binds to `CosmosOptions`. Supply the endpoint, database name and container name for each environment.

- Startup validates the settings locally. The API uses an existing database and container. It performs no provisioning or startup connectivity check.
- A singleton `CosmosClient` uses `DefaultAzureCredential`. Grant the Container App's managed identity and any local development identity the required Cosmos data-plane access, including permission to read metadata. The caller's JWT is used only for API access.
- `ICosmosContext.Container` exposes the shared container. Every item derives from `CosmosDocument` and includes `id`, `userId`, `type`, `createdAt` and `updatedAt`. Use the exact partition key path `/userId` and UTC timestamps.
- The SDK uses System.Text.Json with camel-case names and omits null properties on writes. The [Cosmos SDK also requires Newtonsoft.Json](https://learn.microsoft.com/en-us/azure/cosmos-db/best-practice-dotnet#managing-newtonsoftjson-dependencies) for internal operations.

### Profile storage and resolution

| Document | `id` | `userId` partition | `type` | Additional fields |
| --- | --- | --- | --- | --- |
| `OidLookupDocument` | Normalized External ID OID | `OID_LOOKUP` | `oidLookup` | `canonicalUserId` |
| `UserProfileDocument` | `profile` | Canonical KeepSake ID as a string | `userProfile` | `oids`, `userName`, `avatarName`, `avatarUrl`, `syncedAtUtc` |

- Inject the scoped `ICurrentUserContext` in future delegated slices. `GetUserIdAsync(ct)` resolves the caller's `oid` through a per-process `IMemoryCache` with ten-minute sliding expiration, then an `OID_LOOKUP` point read. Missing mappings are not cached. The canonical ID is the partition key for user data. Use `refresh: true` to recheck Cosmos before sensitive writes.
- `IUserIdentityRepository` uses `ReadItemAsync` with both keys. A cold bootstrap hit takes two point reads. A warm mapping needs only the profile read. Both paths check membership in `oids`. The profile itself stays in Cosmos.
- The first observed KeepSake version initializes `createdAt`. `updatedAt` tracks the source's UTC `updatedAtUtc` for ordering. `syncedAtUtc` records when LifeTools accepted the profile. Older deliveries are ignored. Equal versions may be replayed to repair interrupted writes.
- A complete snapshot removes obsolete lookups still owned by the user, replaces the profile and writes each distinct active lookup. Each successful lookup write refreshes local memory. Conditional creates and [ETag-checked changes](https://learn.microsoft.com/en-us/azure/cosmos-db/database-transactions-optimistic-concurrency) protect individual items, with up to two retries on a write conflict. Grant the API identity permission to read, create, replace and delete these items.
- Profile and lookup items span partitions. A failed sync can leave partial writes, and memory invalidation is local to a replica. Retry the complete snapshot or bootstrap with `forceRefresh=true` to reconcile. An upstream username save can succeed before Cosmos becomes unavailable.

## Environment boundaries

| Setting | Development | Production |
| --- | --- | --- |
| Browser origin | `http://localhost:4200` | Deployed web client origin |
| CORS owner | ASP.NET Core allows any method and header, exposes `ETag` | [Azure Container Apps ingress](https://learn.microsoft.com/en-us/azure/container-apps/cors) |
| API reference | [Scalar](http://localhost:5028/scalar/v1) and [OpenAPI](http://localhost:5028/openapi/v1.json) | Both routes disabled |
| IdentityModel PII logging | Enabled for local JWT debugging. Keep logs private. | Disabled |

Configure the production origin, allowed request methods and headers (including `Authorization`), and exposed `ETag` header at ingress. Ingress terminates TLS. The app emits no production CORS headers, avoiding duplicate `Access-Control-Allow-Origin` values.

## Build and run

Install the .NET 10 SDK and follow [Local configuration](DEPLOYMENT.md#local-configuration) before starting the API. The build and tests work without local settings.

```sh
dotnet build
dotnet test
dotnet run --project LifeTools.Api --launch-profile http
```

The local profile listens on `http://localhost:5028`. Tests use an in-memory ASP.NET Core host, local JWT signing keys, simulated Cosmos operations and stubbed KeepSake HTTP responses. No Azure credentials are needed for the tests.

To run the production image locally, put the 12 runtime settings from the [deployment table](DEPLOYMENT.md#production-variables) in an ignored `.env.container` file using `Section__Key=value` syntax. Then run

```sh
docker build -t lifetools-api .
docker run --rm --env-file .env.container -p 127.0.0.1:8080:8080 lifetools-api
```

The build stage restores and publishes the API. The runtime stage uses the ASP.NET 10 image and runs as `app`. The Docker build context includes the API project, C# files and `appsettings.json`. Update `.dockerignore` when adding other required build inputs. A local container without Azure credentials reports degraded Cosmos connectivity.
