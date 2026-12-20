# Azure Cloud Resume

A personal resume site with a visitor counter. A Cloudflare Worker serves the static site and a
public counter API. The Worker forwards counter requests to an Azure Function (.NET 8 isolated),
which stores the count in Azure Cosmos DB and counts each visitor at most once per throttle window.

```text
Browser
  │  GET https://<RESUME_HOST>/            → static files from frontend/
  │  GET https://<RESUME_HOST>/api/getResumeCounter
  ▼
Cloudflare Worker (cloudflare/worker.mjs)
  │  adds X-Origin-Secret, forwards the visitorId cookie and CF-Connecting-IP
  │  GET https://<FUNCTION_APP>.azurewebsites.net/api/GetResumeCounter
  ▼
Azure Function (backend/api/api)
  │  checks the origin secret, applies the per-visitor throttle
  ▼
Azure Cosmos DB, database AzureResume
     Counter                 one document holding the count
     resumeCounterThrottle   short-lived "already counted" markers (TTL)
```

## Repository layout

| Path | What it is |
|---|---|
| `frontend/` | Static resume site (HTML, CSS, `main.js` calls the counter API). Published as Workers Static Assets. |
| `cloudflare/worker.mjs` | Worker that serves the assets and proxies the counter API. Tests in `worker.test.mjs`. |
| `wrangler.jsonc` | Worker configuration, with `production` and `staging` environments. |
| `backend/api/api/` | Azure Function app (.NET 8 isolated worker). |
| `backend/tests/` | xUnit tests for the Function. |
| `.github/workflows/` | `cloudflare-deploy.yml` (Worker) and `backend.main.yml` (Function). |
| `docs/` | Migration notes and history. See [docs/README.md](docs/README.md). |

## The counter API

The site calls one endpoint on its own hostname:

```http
GET /api/getResumeCounter
```

```json
{ "id": "1", "partitionKey": "1", "count": 420 }
```

Responses are sent with `Cache-Control: no-store`. The Worker returns:

- `200` with the JSON above.
- `404` for any other path under `/api`.
- `405` for any method other than `GET`.
- `502` with `{"error":"Counter unavailable"}` if the Function fails, times out (5 seconds),
  redirects, returns malformed data, or the Worker is not configured.

### How the Worker calls the Function

The Worker forwards the request to the Function's `GET /api/GetResumeCounter` route. It sends:

- `X-Origin-Secret`: the shared secret `RESUME_COUNTER_ORIGIN_SECRET`.
- `Cookie`: only the `visitorId` cookie, if the browser sent one.
- `X-Resume-Visitor-Ip`: the value of Cloudflare's `CF-Connecting-IP`, if present. Any
  caller-supplied `X-Forwarded-For` or similar header is ignored.

The Worker only accepts an `AZURE_FUNCTION_ORIGIN` of the form `https://<name>.azurewebsites.net/`.
Any other value is treated as misconfiguration and the API returns `502`.

### How the Function counts a visit

1. **Origin check.** The Function compares `X-Origin-Secret` with its `RESUME_COUNTER_ORIGIN_SECRET`
   setting in constant time. A missing, wrong or repeated header returns `403` before any Cosmos DB call.
2. **Work out the visitor key.** It uses the `visitorId` cookie if present, otherwise the IP from
   `X-Resume-Visitor-Ip`, otherwise the literal `unknown`. The key is hashed as
   `SHA256(HASH_SALT + ":" + key)`; only the hash is stored.
3. **Throttle.** It creates `{ id: <hash>, pk: <hash>, ttl: THROTTLE_WINDOW_SECONDS }` in
   `resumeCounterThrottle`. A `409 Conflict` means the visitor was already counted in this window.
   Any other Cosmos DB error is logged and treated the same way, so the page still gets a count.
4. **Count.** For a new visitor it increments `count` on document `id = "1"` in `Counter` with a
   single Cosmos DB patch operation, so simultaneous visits are never lost. If the document does not
   exist yet, it is created with `count: 1`. For a visitor already counted, it just reads the
   document (a missing document reads as `0`).

> The site does not set a `visitorId` cookie today, so in practice visitors are keyed by IP.

## Cosmos DB setup

Database `AzureResume`:

| Container | Partition key | TTL | Contents |
|---|---|---|---|
| `Counter` | `/partitionKey` | off | `{ "id": "1", "partitionKey": "1", "count": 420 }` |
| `resumeCounterThrottle` | `/pk` | **on** (no default; each item sets `ttl`) | `{ "id": "<hash>", "pk": "<hash>", "createdUtc": "...", "ttl": 600 }` |

TTL must be enabled on `resumeCounterThrottle`, or markers never expire and each visitor is
counted only once, ever.

## Configuration

### Azure Function App settings

| Name | Purpose | Example |
|---|---|---|
| `AzureResumeConnectionString` | Cosmos DB connection string. Required. | *(secret, never commit)* |
| `RESUME_COUNTER_ORIGIN_SECRET` | Secret the Function expects in `X-Origin-Secret` | *(secret)* |
| `THROTTLE_WINDOW_SECONDS` | Throttle window in seconds. Optional, defaults to `600`. Must be a positive whole number. | `600` |
| `HASH_SALT` | Salt for hashing visitor keys. Required. | a long random string |

Set these under **Settings → Environment variables → App settings**, not under **Connection strings**: the
code reads plain environment variables, and a Connection strings entry is exposed as
`CUSTOMCONNSTR_<name>` instead. Secret values live in Key Vault and the app settings
hold references of the form
`@Microsoft.KeyVault(SecretUri=https://<vault>.vault.azure.net/secrets/<secret-name>/)`, resolved by the
Function App's system-assigned identity, which has **Key Vault Secrets User** on the vault. Leave the version off the
URI so a new secret version is picked up on restart (or within 24 hours).

The Function checks `AzureResumeConnectionString`, `THROTTLE_WINDOW_SECONDS` and `HASH_SALT` at
startup and refuses to start if one is missing or invalid, so a bad setting shows up as a failed
start rather than wrong counts.

### Rotating the Cosmos DB key

Rotate one key at a time so the counter never goes down:

1. Point `AzureResumeConnectionString` (in Key Vault, or the app setting) at the **secondary**
   connection string and restart the Function App. Check the counter still works.
2. Regenerate the **primary** key. Wait until **Rotate keys** shows *Succeeded* in the Cosmos DB
   account's Activity log; a regeneration can take from seconds to much longer on large accounts.
3. Point the setting at the new primary connection string, restart, and check again.
4. Regenerate the secondary.

A Cosmos `401 Unauthorized` with "The input authorization token can't serve the request" after a
rotation means the app is still using an old key; check the Function App's Advanced Tools →
Environment page for the value it actually sees.

### Cloudflare Worker secrets

Set these per environment with `npx wrangler secret put <NAME> --env <production|staging>`:

| Name | Purpose |
|---|---|
| `AZURE_FUNCTION_ORIGIN` | The Function App's HTTPS origin, for example `https://<name>.azurewebsites.net` |
| `RESUME_COUNTER_ORIGIN_SECRET` | Same value as the Function App setting |

### GitHub Actions

| Workflow | Needs |
|---|---|
| `cloudflare-deploy.yml` | GitHub environments `cloudflare-staging` and `cloudflare-production`, each with a `CLOUDFLARE_ACCOUNT_ID` variable and a `CLOUDFLARE_API_TOKEN` secret |
| `backend.main.yml` | Repository secret `AZURE_CREDENTIALS` (service principal JSON) for the Function App `getAzureResumeCounterEW-isolated` |

> Never commit real secrets. `local.settings.json` is git-ignored; keep local connection strings there.

## Local development

### Worker and site

Requires Node.js 24.

```sh
npm ci
npm test                                          # Worker unit tests
npx --no-install wrangler deploy --env staging --dry-run
npx --no-install wrangler dev                     # serves frontend/ and the Worker locally
```

For `wrangler dev`, put `AZURE_FUNCTION_ORIGIN` and `RESUME_COUNTER_ORIGIN_SECRET` in a
`.dev.vars` file (git-ignored and excluded from published assets).

### Function

Requires the .NET 8 SDK and Azure Functions Core Tools v4.

```sh
dotnet test backend/tests/tests.csproj
cd backend/api/api && func start
```

Create `backend/api/api/local.settings.json` with the four Function settings above plus
`"FUNCTIONS_WORKER_RUNTIME": "dotnet-isolated"`. Call the local Function with the header:

```sh
curl -H "X-Origin-Secret: <your local secret>" http://localhost:7071/api/GetResumeCounter
```

## Deployment

- **Worker and site.** Pull requests that touch `cloudflare/`, `frontend/`, `wrangler.jsonc` or
  `package*.json` run the Worker tests and dry-run deploys. Deploys are manual: run the
  **Cloudflare Worker** workflow and pick `staging` (from `main`) or `production` (from `main` only).
- **Function.** Pull requests that touch `backend/` run `dotnet test`. A push to `main` that
  touches `backend/` runs the tests again, publishes the app and deploys it to the Function App.

To roll back the Worker, redeploy a known-good version from the Cloudflare dashboard (Workers,
Deployments) or revert the commit and redeploy.

## Testing the throttle

```sh
curl -s https://<RESUME_HOST>/api/getResumeCounter
curl -s https://<RESUME_HOST>/api/getResumeCounter   # same count as the first call
```

With a fixed cookie, the count goes up once and then holds for the window:

```sh
curl -s -H "Cookie: visitorId=test-visitor-123" https://<RESUME_HOST>/api/getResumeCounter
curl -s -H "Cookie: visitorId=test-visitor-123" https://<RESUME_HOST>/api/getResumeCounter
```

A different cookie value counts once more. Calling the Function directly without the secret should
return `403`.

## Troubleshooting

| Symptom | Check |
|---|---|
| The page shows no count | Browser console and network tab. A `502` means the Worker could not get a valid answer from the Function. |
| `502` on every call | Worker secrets set for the right environment; `AZURE_FUNCTION_ORIGIN` matches `https://<name>.azurewebsites.net`; the secret matches the Function App setting. |
| Count never goes up | `resumeCounterThrottle` has TTL enabled; `THROTTLE_WINDOW_SECONDS` is not huge; the Function can write to both containers. |
| Count goes up on every request | `resumeCounterThrottle` partition key is `/pk`; requests carry a stable cookie or IP. |
| `404` on the counter | The hostname is bound to the production Worker, and the browser calls `/api/getResumeCounter` (lower-case `g`). |

## Security notes

The counter endpoint is public. Abuse is limited by the origin secret (the Function is not useful
without it), the per-visitor throttle, and `no-store` caching. For stronger limits, add a
Cloudflare rate-limiting rule on `/api/*`.

## License

Personal project. Feel free to use or adapt it.
