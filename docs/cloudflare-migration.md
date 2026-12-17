# Cloudflare migration (completed)

> **Status:** complete. The site moved from Azure Storage and Front Door to Cloudflare Workers
> Static Assets in December 2026, and the Front Door fallback was retired on 16 December 2026
> (commit `29236c1`). This page records what changed and how to roll back today. For how the
> system works now, see the [root README](../README.md).

## What changed

| Before | After |
|---|---|
| Static site in an Azure Storage account behind Azure Front Door | Static site served by a Cloudflare Worker as Workers Static Assets (`frontend/`) |
| Front Door rewrote `/api/getResumeCounter` to `/api/GetResumeCounter/<token>`, putting the secret in the URL path | The Worker calls `/api/GetResumeCounter` with the secret in the `X-Origin-Secret` header |
| The Function returned `401` for a bad token | The Function returns `403` for a missing or wrong header; the token route was removed |
| Visitor IP taken from forwarded headers | Visitor IP taken from Cloudflare's `CF-Connecting-IP`, sent as `X-Resume-Visitor-Ip` |
| `frontend.main.yml` uploaded to Storage and purged Front Door | `cloudflare-deploy.yml` tests on PRs and deploys the Worker by manual dispatch |

Azure Functions and Cosmos DB were unchanged apart from the authentication route.

## Pull requests

| PR | Branch | Change |
|---|---|---|
| #3 | `feature/function-origin-auth` | Added the header-authenticated Function route alongside the token route |
| #4 | `feature/cloudflare-worker-migration` | Added the Worker, Wrangler config, frontend API path and Cloudflare workflow |
| #5 | `chore/gate-f-retire-front-door` | Removed the token route, the Front Door workflow and Front Door docs |

The last Azure-hosted frontend is commit `698e3860594a0aee8e7aa3a1be170efb82566877`. The planned
tag `pre-cloudflare-cutover-2026-12-13` was not pushed to GitHub.

## Rollback today

Front Door is retired, so DNS rollback to Azure is no longer available.

- **Bad Worker or site release.** In the Cloudflare dashboard, open the Worker's Deployments and
  roll back to the last good version, or revert the commit on `main` and re-run the
  **Cloudflare Worker** workflow for `production`. Smoke-test the site and `GET /api/getResumeCounter`.
- **Bad Function release.** Revert the commit on `main` under `backend/`; the push redeploys the
  Function. If the change touched `RESUME_COUNTER_ORIGIN_SECRET`, set the matching value in both
  the Function App and the Worker.
- **Rotating the origin secret.** The Function accepts exactly one secret, so the counter returns
  `502` between updating the Function App setting and the Worker secret. Update both back to back.

## Smoke checks after any change

1. `https://<RESUME_HOST>/` loads with styles and images.
2. `curl -si https://<RESUME_HOST>/api/getResumeCounter` returns `200`, JSON with a `count`, and
   `Cache-Control: no-store`.
3. A second call returns the same count (throttle).
4. `curl -si https://<FUNCTION_APP>.azurewebsites.net/api/GetResumeCounter` without the header
   returns `403`.
5. `workers_dev` and `preview_urls` are still off for both environments in the Cloudflare dashboard.
