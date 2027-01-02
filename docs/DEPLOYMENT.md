# Deploying LifeTools API

The [pipeline](../azure-pipelines.yml) builds a .NET 10 image, publishes it to GitHub Container Registry (GHCR) and updates an existing Azure Container App. It does not provision cloud resources. The same image runs in each environment with settings supplied at startup.

## Local configuration

`dotnet build` and `dotnet test` work without local credentials. To start the API, install the .NET 10 SDK and use the commands below from the repository root. The project already has a `UserSecretsId`. This is a local storage identifier, unrelated to either Entra registration.

Replace each angle-bracketed value in your terminal. Use your **development** resources. The [example](../LifeTools.Api/appsettings.Development.example.json) shows the key structure. Leave both tracked JSON files unchanged.

```sh
dotnet user-secrets set "CosmosDb:Endpoint" "<cosmos-https-endpoint>" --project LifeTools.Api
dotnet user-secrets set "CosmosDb:DatabaseName" "<database-name>" --project LifeTools.Api
dotnet user-secrets set "CosmosDb:ContainerName" "<container-name>" --project LifeTools.Api
dotnet user-secrets set "EntraExternalId:Instance" "<external-id-https-instance-with-trailing-slash>" --project LifeTools.Api
dotnet user-secrets set "EntraExternalId:TenantId" "<external-tenant-guid>" --project LifeTools.Api
dotnet user-secrets set "EntraExternalId:ClientId" "<external-api-client-guid>" --project LifeTools.Api
dotnet user-secrets set "WorkforceM2M:TenantId" "<workforce-tenant-guid>" --project LifeTools.Api
dotnet user-secrets set "WorkforceM2M:Audience" "api://<lifetools-workforce-application-guid>" --project LifeTools.Api
dotnet user-secrets set "KeepSake:BaseUrl" "<keepsake-api-https-origin>" --project LifeTools.Api
dotnet user-secrets set "KeepSake:Scope" "<keepsake-workforce-app-guid>/.default" --project LifeTools.Api
dotnet user-secrets set "KeepSake:ProfileUrl" "<profile-https-url>" --project LifeTools.Api
dotnet user-secrets set "KeepSake:AccountLinkingUrl" "<linked-accounts-https-url>" --project LifeTools.Api
```

For live Cosmos access, sign in with an authorized development identity, for example with `az login`. The API uses `DefaultAzureCredential`. Start it with `dotnet run --project LifeTools.Api --launch-profile http` and open [Scalar](http://localhost:5028/scalar/v1). Restart after changing settings. The startup check lists unresolved setting names.

For two local backends only, point `KeepSake:BaseUrl` at the companion API's loopback origin. To use the [Development-only service key](ARCHITECTURE.md#local-service-authentication), configure the same random value in both projects' user secrets. The LifeTools command is

```sh
dotnet user-secrets set "LocalDevInternalKey" "<shared-random-local-value>" --project LifeTools.Api
```

Remove it with `dotnet user-secrets remove "LocalDevInternalKey" --project LifeTools.Api` before switching back to a remote service. Never set this key in Azure. Keep terminal history and Development logs private. [.NET Secret Manager](https://learn.microsoft.com/en-us/aspnet/core/security/app-secrets?view=aspnetcore-10.0) stores values unencrypted in the developer profile.

## Production prerequisites

1. Create a Container App with external HTTPS ingress reachable from the hosted agent. Use [single revision mode](https://learn.microsoft.com/en-us/azure/container-apps/revisions) so traffic switches to the ready revision. Configure the browser origin, request headers and methods, and exposed `ETag` header at ingress. The pipeline sets target port `8080`.
2. Enable a managed identity for the app. Give it data-plane permissions for Cosmos metadata reads and item reads, creates, replacements and deletes. Use an existing NoSQL container partitioned by `/userId`. Grant the identity the KeepSake `Internal.UserDetails.ReadWrite` role.
3. Configure the External ID API registration with the delegated `access_as_user` scope. Configure the LifeTools Workforce registration with the `Internal.UserProfile.Sync` application role and assign it to the KeepSake caller. Verify both token audiences against the [identity model](ARCHITECTURE.md#identity).
4. Confirm the app can pull the GHCR package. A public source repository can have a private package. For a private image, configure `ghcr.io` registry access on the app with a separate pull-only credential (`read:packages`) stored as an app secret. Keep the push credential in Azure DevOps. See [GHCR authentication and scopes](https://docs.github.com/en/packages/working-with-a-github-packages-registry/working-with-the-container-registry).
5. In Azure DevOps create an Azure Resource Manager service connection named `azure-lifetools-prod`. Prefer workload identity federation and restrict it to reading and updating the target app and ingress. Create the variable group below. Connect the GitHub repository to Azure Pipelines using the existing root `azure-pipelines.yml` and grant only this pipeline access to both resources.

## KeepSake checks

On the KeepSake App Service, set `WorkforceM2M__RequiredRole=Internal.UserDetails.ReadWrite` alongside the Workforce tenant and audience. A blank role stops KeepSake at startup even if the managed identity has the role assignment. Set `api.requestedAccessTokenVersion` to `2` on the KeepSake Workforce API registration to match its v2 issuer. See [Microsoft's token version guidance](https://learn.microsoft.com/en-us/entra/identity-platform/access-tokens).

For a bootstrap 502, check the `Users` warning for the upstream HTTP status. A healthy KeepSake host returns 200 at `GET /api/health` and 401 for an anonymous `GET /api/internal/users/by-oid/00000000-0000-0000-0000-000000000000`. If both return 503, inspect App Service startup logs. If only the authenticated call returns 401, check the issued token version, issuer and audience. For 403 check the application role assignment. Verify the fix with a signed-in forced refresh. LifeTools health checks Cosmos independently.

Use `<keepsake-workforce-app-guid>/.default` for the outbound scope. The pipeline also accepts `api://<guid>/.default` from older variable groups and strips that prefix for GUIDs only. Custom application ID URIs pass through unchanged. Azure [caches managed identity tokens per resource URI](https://learn.microsoft.com/en-us/entra/identity/managed-identities-azure-resources/managed-identities-faq). A token for the previous resource can still carry a v1 issuer after a registration switches to v2. Verify authentication with a signed-in forced refresh.

## Production variables

Create `lifetools-api-prod` under **Pipelines → Library → Variable groups**. The deployment stage imports it. Mark `GHCR_PUSH_TOKEN` **secret**. Keep all environment-specific values in the group. The pipeline explicitly maps them into the tasks that use them.

| Group key | Destination | Value |
| --- | --- | --- |
| `GHCR_USERNAME` | Docker login and image namespace | Lowercase GitHub username with package write access |
| `GHCR_PUSH_TOKEN` | Docker login via standard input only | **Secret** GitHub PAT (classic) with `write:packages` |
| `ACA_APP_NAME` | Azure CLI | Existing Container App name |
| `ACA_RESOURCE_GROUP` | Azure CLI | Resource group containing the app |
| `COSMOSDB_ENDPOINT` | `CosmosDb__Endpoint` | HTTPS account endpoint |
| `COSMOSDB_DATABASE_NAME` | `CosmosDb__DatabaseName` | Database name |
| `COSMOSDB_CONTAINER_NAME` | `CosmosDb__ContainerName` | Container name |
| `ENTRA_EXTERNAL_ID_INSTANCE` | `EntraExternalId__Instance` | External ID HTTPS authority root ending in `/` |
| `ENTRA_EXTERNAL_ID_TENANT_ID` | `EntraExternalId__TenantId` | External tenant GUID |
| `ENTRA_EXTERNAL_ID_CLIENT_ID` | `EntraExternalId__ClientId` | External API application GUID |
| `WORKFORCE_M2M_TENANT_ID` | `WorkforceM2M__TenantId` | Workforce issuing tenant GUID |
| `WORKFORCE_M2M_AUDIENCE` | `WorkforceM2M__Audience` | `api://<lifetools-workforce-application-guid>` |
| `KEEPSAKE_BASE_URL` | `KeepSake__BaseUrl` | KeepSake server HTTPS origin |
| `KEEPSAKE_SCOPE` | `KeepSake__Scope` | `<keepsake-workforce-app-guid>/.default` |
| `KEEPSAKE_PROFILE_URL` | `KeepSake__ProfileUrl` | Profile and onboarding page URL |
| `KEEPSAKE_ACCOUNT_LINKING_URL` | `KeepSake__AccountLinkingUrl` | Linked accounts page URL |

The pipeline also sets `ASPNETCORE_ENVIRONMENT=Production`. Double underscores map to .NET configuration sections. The webhook role defaults to `Internal.UserProfile.Sync` in code. The app needs no account key, client secret or database connection string. Treat the 12 app settings as runtime configuration visible to operators with app read access. Never put credentials or signed URLs into these fields.

## Deployment and verification

1. A push to `main` starts the .NET 10 restore, Release build and xUnit run on `ubuntu-latest`. Pull request triggers are disabled.
2. A successful build on `refs/heads/main` enables the deployment stage. Docker builds once and pushes `ghcr.io/<username>/lifetools-api:<build-id>` and `:latest`. Use a unique build ID for each release and never overwrite a published build ID.
3. Azure CLI sets the ingress target port and updates the image and environment together. The app references the build ID. Existing unrelated environment variables are preserved.
4. The pipeline reads the ingress FQDN and checks the ready revision before probing `https://<aca-fqdn>/api/health`. It allows 18 attempts with 10 seconds between attempts. Only HTTP 200 passes. Redirects, other statuses and connection failures are retried.

The [health contract](API_CONTRACTS.md#get-apihealth) returns HTTP 200 even when Cosmos is degraded. Check `cosmosConnected` separately to confirm metadata access. If the release fails, inspect revision status, image pull access, app settings and logs. A failed smoke test does not automatically roll back. To recover, redeploy a known-good build-ID tag with its compatible settings and repeat the health check.

## Public repository safeguards

- Git ignores local settings, `.env*`, IDE folders and generated output. The Docker context allows only production build inputs. Publish excludes environment-specific settings files. xUnit checks that the two public settings templates agree and use placeholders.
- The GHCR token is [mapped as a task environment variable](https://learn.microsoft.com/en-us/azure/devops/pipelines/process/variables?view=azure-devops#set-secret-variables) only during push. Docker reads it through `--password-stdin`. Keep shell tracing off. The token never goes into the application image or app environment.
- Protect `main` in GitHub and require review of changes to code, Docker inputs and pipeline YAML. Enable [secret scanning and push protection](https://docs.github.com/en/code-security/concepts/secret-security/push-protection). Keep Azure DevOps trigger overrides and fork access to secrets disabled. Use [pipeline permissions](https://learn.microsoft.com/en-us/azure/devops/pipelines/library/variable-groups?view=azure-devops) and [branch control checks](https://learn.microsoft.com/en-us/azure/devops/pipelines/process/approvals?view=azure-devops#branch-control) on production resources to restrict use to `refs/heads/main` even if someone edits the YAML.
- Before making a repository public, review the staged files and scan all history being published. Ignoring a file does not remove past commits. Revoke or rotate any exposed credential before cleaning history. Never upload local artifacts, development logs or user-secrets files.

Run these checks from the root before pushing. The last two commands should print no file names. A clean search is one check alongside review of the diff and history.

```sh
dotnet build
dotnet test
git diff --cached --check
git ls-files --cached --ignored --exclude-standard
git grep --cached -IlEi -e '([g]ithub_pat_[[:alnum:]_]{20,}|gh[pousr]_[[:alnum:]]{20,}|[-]{5}BEGIN .*PRIVATE KEY[-]{5}|AccountKey[=]|SharedAccessSignature[=]|[.]documents[.]azure[.]com|[.]ciamlogin[.]com|[[:xdigit:]]{8}(-[[:xdigit:]]{4}){3}-[[:xdigit:]]{12})' --and --not -e '<UserSecretsId>'
```
