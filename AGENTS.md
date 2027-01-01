# LifeTools API guardrails

- Build with .NET 10 and ASP.NET Core Minimal APIs. Organize each vertical slice under `LifeTools.Api/Features/<SliceName>/`. Keep its route, handler and request or response types together. Use `Program.cs` for composition and `Infrastructure/` for shared services.
- Every Cosmos DB item must inherit `CosmosDocument`. The serialized base fields are `id`, `userId`, `type`, `createdAt` and `updatedAt`. Preserve the case of the partition key path `/userId`. Use UTC timestamps.
- Use the shared `ICosmosContext` and singleton `CosmosClient` with `DefaultAzureCredential` from Azure.Identity. Never commit secrets, bearer tokens, account keys or connection strings.
- Declare each route's authorization explicitly. Use `UserAccess` for delegated user endpoints. Keep CORS, PII logging, OpenAPI and Scalar limited to Development. Azure Container Apps ingress owns production CORS.
- Add or update xUnit coverage under `LifeTools.Api.Tests/`. Tests should run without Azure credentials. Run `dotnet build` and `dotnet test` from this directory.
- After **every phase**, update [architecture](docs/ARCHITECTURE.md), [API contracts](docs/API_CONTRACTS.md) and the [changelog](docs/CHANGELOG.md) together.
