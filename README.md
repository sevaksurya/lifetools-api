# LifeTools API

LifeTools connects a signed-in user to a single profile across multiple sign-in methods. It resolves Microsoft Entra object IDs to a canonical KeepSake account, serves cached profiles from Azure Cosmos DB and accepts profile changes from KeepSake.

Built with **.NET 10** and **ASP.NET Core Minimal APIs**. Azure Pipelines publishes the container to GitHub Container Registry (GHCR) and deploys it to Azure Container Apps.

## Run the tests

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and run these commands from the repository root.

```sh
dotnet build
dotnet test
```

The xUnit suite uses in-process HTTP requests, locally signed test tokens, simulated Cosmos operations and stubbed KeepSake responses. It runs without Azure credentials or a Docker daemon.

## Start the API

Follow [Local configuration](docs/DEPLOYMENT.md#local-configuration) to set the 12 development values in .NET user secrets. Leave the checked-in placeholders unchanged.

```sh
dotnet run --project LifeTools.Api --launch-profile http
```

Open [Scalar](http://localhost:5028/scalar/v1) to explore the API or call [the health endpoint](http://localhost:5028/api/health). HTTP 200 confirms the API can answer. Check `cosmosConnected` for database availability.

## Request flow

| Route | Authorization | Behavior |
| --- | --- | --- |
| `GET /api/health` | Anonymous | Checks Cosmos container metadata |
| `GET /api/me` | `UserAccess` | Returns caller identity and delegated scopes |
| `POST /api/users/bootstrap` | `UserAccess` | Resolves the profile, refreshing from KeepSake on a miss or explicit refresh |
| `PATCH /api/users/me/username` | `UserAccess` | Saves the name in KeepSake and applies the returned snapshot |
| `POST /api/internal/users/sync` | `InternalSync` | Applies a complete, versioned profile and linked identities |

[Program.cs](LifeTools.Api/Program.cs) composes the [vertical slices](LifeTools.Api/Features). [Infrastructure](LifeTools.Api/Infrastructure) provides separate user and service authentication handlers, a typed KeepSake client and a shared Cosmos client. Azure Identity supplies credentials for outbound calls. Cosmos stores profile items under the canonical user ID and lookup items in a dedicated partition.

## Delivery

[Azure Pipelines](azure-pipelines.yml) builds and tests pushes to `main`. A successful run publishes build-ID and `latest` tags, deploys the build ID on port `8080` and verifies the new revision over HTTPS. Pull request triggers are disabled. Configure production access and the variable group before enabling deployment.

| Guide | Contents |
| --- | --- |
| [Architecture](docs/ARCHITECTURE.md) | Identity boundaries, caching, consistency and hosting |
| [HTTP contracts](docs/API_CONTRACTS.md) | Requests, responses, claims and error handling |
| [Deployment](docs/DEPLOYMENT.md) | User secrets, production variables, registry access and release checks |
| [Changelog](docs/CHANGELOG.md) | Changes by phase |
