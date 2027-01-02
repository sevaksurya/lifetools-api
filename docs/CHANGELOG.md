# Changelog

## Profile diagnostics · 2027-01-02

- The pipeline builds the KeepSake scope from `KEEPSAKE_INTERNAL_APP_ID` and `/.default`. Removed a reference to an undefined scope variable and aligned the deployment guide with the production variable group.
- Added upstream status and transport error logging for profile requests, regression coverage for failed forced refreshes and [KeepSake deployment checks](DEPLOYMENT.md#keepsake-checks). Public responses are unchanged.

## Phase 4 · 2027-01-01

- Replaced deployment values in public settings, documentation and test fixtures. Added a Development example and [user-secrets instructions](DEPLOYMENT.md#local-configuration). Excluded local settings and generated output from Git.
- Added startup checks for unconfigured placeholders and xUnit coverage for public settings. The test host supplies synthetic identifiers and service endpoints.
- Added a main-only Azure Pipelines build, Release tests, GHCR publishing and a Container Apps rollout on port 8080. The deployment checks revision readiness and HTTP 200 on [the health endpoint](API_CONTRACTS.md#get-apihealth).
- Documented [production variables and public repository controls](DEPLOYMENT.md) and updated the [architecture](ARCHITECTURE.md). No route or response shape changed.

## Phase 3 · 2027-01-01

- Added delegated profile bootstrap and username updates plus the Workforce-protected KeepSake sync webhook. The External ID `UserAccess` policy still guards delegated operations.
- Added the typed KeepSake client, shared `DefaultAzureCredential` and Development-only user-secrets authentication for local service calls.
- Added Cosmos OID and profile documents, point reads, ten-minute sliding OID caching, linked-account removal, source-version checks and conditional writes. Username changes are saved in KeepSake first.
- Added offline xUnit coverage for authentication boundaries, request formats, bootstrap cache behavior, write ordering and webhook replays. Updated the [architecture](ARCHITECTURE.md) and [HTTP contracts](API_CONTRACTS.md).

## Phase 2 · 2027-01-01

- Replaced the template endpoint with the Health and Me vertical slices on .NET 10.
- Added External ID JWT validation and the delegated `UserAccess` policy. Limited PII logging, local CORS, Scalar and OpenAPI to Development.
- Added a shared Cosmos client, typed settings and a base document contract for the configured container. Health reports degraded connectivity when the metadata read fails.
- Added a multi-stage Docker build for non-root execution on port 8080. Left production CORS to Azure Container Apps ingress.
- Added xUnit coverage for health, JWT authorization, claims, CORS, hosting environments and Cosmos serialization. Documented the [architecture](ARCHITECTURE.md) and [HTTP contracts](API_CONTRACTS.md).
