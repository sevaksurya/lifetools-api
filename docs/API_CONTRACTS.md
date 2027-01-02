# LifeTools HTTP API

Use `http://localhost:5028` with the HTTP development profile. Send JSON bodies with `Content-Type: application/json`. JSON responses use camel-case field names. See the [architecture](ARCHITECTURE.md) for authorization schemes and environment overrides.

## Phase 4 deployment checks

The HTTP contract is unchanged. The [deployment pipeline](DEPLOYMENT.md#deployment-and-verification) checks for exactly `200 OK` on the anonymous health route after the new revision is ready. A degraded Cosmos result still passes this availability check. Inspect `cosmosConnected` separately to verify data access.

Examples use placeholder identifiers and reserved test domains. Substitute the IDs and links for your environment.

## `GET /api/health`

Anonymous. Returns `200 OK` when the API can answer, including when Cosmos is offline. Each request reads the configured container's metadata with a five-second timeout. It never reads user items or writes data.

A successful check returns

```json
{
  "status": "ok",
  "service": "lifetools-api",
  "timestampUtc": "2027-01-01T10:00:00+00:00",
  "cosmosConnected": true
}
```

If the check fails, the response includes a coarse `errorCategory` and omits diagnostic details.

```json
{
  "status": "degraded",
  "service": "lifetools-api",
  "timestampUtc": "2027-01-01T10:00:05+00:00",
  "cosmosConnected": false,
  "errorCategory": "timeout"
}
```

| Category | Meaning |
| --- | --- |
| `authentication` | Azure credential acquisition failed or Cosmos returned 401 |
| `authorization` | Cosmos returned 403 |
| `not_found` | Cosmos returned 404 for the configured resource |
| `throttled` | Cosmos returned 429 |
| `timeout` | The probe timed out or Cosmos returned 408 |
| `unavailable` | Another failure prevented the metadata read |

Use `cosmosConnected` to determine database availability. The HTTP status alone indicates API availability.

## `GET /api/me`

Send `Authorization: Bearer <access-token>` with a Microsoft Entra External ID access token for the configured `EntraExternalId:ClientId`. The space-separated `scp` claim must include the exact delegated scope `access_as_user`.

A successful request returns `200 OK` with the caller's claims. For example, a token with two scopes could yield

```json
{
  "oid": "<user-object-id>",
  "email": "alex@example.test",
  "name": "Alex",
  "scopes": ["read", "access_as_user"],
  "tenantId": "<external-tenant-id>"
}
```

The API accepts short and URI-mapped claim names. `oid`, `email`, `name` and `tenantId` are nullable when absent. Email uses `email`, its mapped form or the first `emails` value. `scopes` is an array of distinct delegated scopes. The API returns only these five fields and makes no database or directory lookup for profile data.

| Status | Meaning |
| --- | --- |
| `401 Unauthorized` | Missing or rejected bearer token. The response includes a bearer challenge. |
| `403 Forbidden` | The principal authenticated but lacks the required delegated scope. An application role alone cannot satisfy `UserAccess`. |

## `POST /api/users/bootstrap`

Requires the same `UserAccess` token as `GET /api/me` with a valid `oid`. Send no body. The optional boolean query parameter `forceRefresh` defaults to `false`.

- `POST /api/users/bootstrap` resolves the caller's OID and reads the Cosmos profile. A cache hit makes zero KeepSake calls.
- `POST /api/users/bootstrap?forceRefresh=true` bypasses the cached profile. A refresh or cache miss fetches the current KeepSake snapshot and updates Cosmos and the local OID cache.

A successful bootstrap or username change returns `200 OK` with this shape

```json
{
  "userId": "42",
  "userName": "Sam",
  "avatarName": "avatar-01.svg",
  "avatarUrl": "https://profiles.example.test/api/public/avatars/avatar-01.svg",
  "syncedAtUtc": "2027-01-01T08:30:05+00:00",
  "manageAvatarUrl": "https://accounts.example.test/home",
  "manageLinkedAccountsUrl": "https://accounts.example.test/account/settings"
}
```

`userId` is the canonical string ID. `userName`, `avatarName` and `avatarUrl` may be null. `syncedAtUtc` is the last local synchronization time. Use the returned management URLs as configured. The public response omits linked OIDs.

When KeepSake cannot find the caller, LifeTools returns `404 Not Found` and invalidates an obsolete mapping. The response is

```json
{
  "code": "USER_NOT_IN_KEEPSAKE",
  "message": "Create or link your profile in KeepSake to continue.",
  "onboardingUrl": "https://accounts.example.test/home"
}
```

## `PATCH /api/users/me/username`

Requires `UserAccess` and a valid caller `oid`. Send only the desired username.

```json
{ "userName": "  Sam  " }
```

LifeTools trims whitespace and requires 2–40 characters without control characters. Invalid input returns `400 Bad Request` with a validation error for `userName`. The API resolves the canonical ID from Cosmos or looks it up in KeepSake if missing. It saves `Sam` in KeepSake first, persists the returned snapshot and responds with the bootstrap profile. A failed KeepSake update leaves the stored profile unchanged. An unknown user receives the same `404` response as bootstrap.

## `POST /api/internal/users/sync`

Requires `InternalSync`. Send a Workforce application bearer token issued by `https://login.microsoftonline.com/<workforce-tenant-id>/v2.0` with the configured `WorkforceM2M:Audience` or its bare application GUID. The `roles` array must contain `Internal.UserProfile.Sync`. A delegated token cannot authorize this operation. The [Development key option](ARCHITECTURE.md#local-service-authentication) applies only to this incoming route.

KeepSake sends a complete `KeepSakeUserDto`. For example

```json
{
  "userId": 42,
  "oids": ["<user-object-id>", "<linked-object-id>"],
  "userName": "Sam",
  "avatarName": "avatar-01.svg",
  "avatarUrl": "https://profiles.example.test/api/public/avatars/avatar-01.svg",
  "updatedAtUtc": "2027-01-01T08:30:00Z"
}
```

LifeTools accepts the positive integer emitted by KeepSake or a string ID. `oids` must contain the complete set of active External ID GUIDs. Duplicates collapse and an empty array removes all links. `updatedAtUtc` identifies the source version. A valid delivery returns `200 OK` with an empty body, including duplicate and older versions. Older versions do not overwrite newer data. Each active OID receives a lookup entry. No callback is sent.

### Phase 3 errors

| Status | Meaning |
| --- | --- |
| `400 Bad Request` | Invalid boolean, name, JSON or sync snapshot |
| `401 Unauthorized` | Missing or invalid credentials for the selected scheme |
| `403 Forbidden` | Missing required scope, valid user OID or application role |
| `404 Not Found` | No matching KeepSake profile on a delegated request |
| `502 Bad Gateway` | KeepSake failed or returned an invalid or mismatched profile |
| `503 Service Unavailable` | Cosmos or service credential failure |
| `504 Gateway Timeout` | A dependency timed out |

If KeepSake returns HTTP 503 during a forced refresh, LifeTools returns 502 and leaves the existing cached profile untouched. The upstream status is available in the server log only. See [KeepSake checks](DEPLOYMENT.md#keepsake-checks).

If a username save may have completed before an error, call bootstrap with `forceRefresh=true` to retrieve the authoritative state. A failed webhook can be retried with the full snapshot.
