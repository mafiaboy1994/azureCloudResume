# Cloudflare migration and rollback

`resume.elijah-wright.com` will serve static files from Workers Static Assets. The site calls
`GET /api/getResumeCounter` on the same hostname. The Worker forwards that request to the
header-authenticated Azure Function. Azure Functions and Cosmos DB continue to run the counter.

## Review and validate locally

```sh
npm ci
npm test
npx --no-install wrangler deploy --env production --dry-run
npx --no-install wrangler deploy --env staging --dry-run
dotnet test backend/tests/tests.csproj
```

The Function changes are on `feature/function-origin-auth`. The Worker, frontend and workflows
are on `feature/cloudflare-worker-migration`.

## Stage and cut over after approval

1. Configure a staging Worker and attach `resume-test.elijah-wright.com` behind Cloudflare Access.
   Configure the staging Function's native HTTPS origin in the Worker's `AZURE_FUNCTION_ORIGIN`
   secret. Set a fresh `RESUME_COUNTER_ORIGIN_SECRET` in the Worker and the corresponding Azure
   Function settings. Use an isolated Function and counter for staging where available.
2. For the first staging deployment from the feature branch, use
   `npx --no-install wrangler deploy --env staging` after staging is approved. GitHub can dispatch
   the new workflow once it exists on the default branch. Configure the `cloudflare-staging` and
   `cloudflare-production` GitHub environments with a `CLOUDFLARE_ACCOUNT_ID` variable and a scoped
   `CLOUDFLARE_API_TOKEN` secret. Restrict the production environment to `main` and enable the agreed
   approval control. Worker secrets are configured in Cloudflare.
3. Test the website, the counter and same-visitor throttling. Check that the Azure header route
   returns 403 without the secret, the API is uncached, and the legacy Front Door site and API work.
   Check the staging and production `workers.dev` and preview URL settings after deployments.
4. Record the existing Cloudflare `resume` DNS record (target, proxy status and TTL). Save the
   Front Door configuration securely, with secret-bearing rewrites excluded from review artifacts.
   Verify that the Front Door custom-domain binding and HTTPS certificate will remain usable for rollback.
5. After the production approvals, deploy the additive Function update and validate both routes.
   Merge the Worker changes and dispatch the production Worker deployment from `main`.
   Configure the production Worker secrets separately and record the deployed version ID.
6. At DNS cutover, replace the existing `resume` DNS record with the Worker Custom Domain.
   Custom Domains are managed from the Cloudflare dashboard. Smoke-test HTTPS, assets, and
   the counter immediately. Retain Front Door, Storage and the token route for the agreed
   72-hour observation window. Decommissioning is a separate approval.

## Rollback

- **First Cloudflare release or custom-domain issue.** Detach `resume.elijah-wright.com` from the
  Worker, restore the saved Cloudflare DNS record pointing to Front Door, and verify the site
  and the legacy counter endpoint. Use the migration's DNS rollback for the initial release.
- **Later Worker release issue.** Restore the known-good Worker version in Cloudflare and run
  the smoke checks. If the restored version depends on a changed Function secret, restore the
  matching origin configuration or use the Front Door fallback while it is available.
- **Azure frontend needs restoring.** Run **Restore Azure frontend fallback** from `main`.
  That manual workflow always checks out `698e3860594a0aee8e7aa3a1be170efb82566877` before
  uploading `frontend/` and purging Front Door. Restore from this revision only if the frozen
  Azure assets need replacing. The workflow requires the original Storage account and Front
  Door profile to still exist.

The fallback tag is `pre-cloudflare-cutover-2026-12-13`. Once Front Door is deleted, the DNS rollback
ends. Worker version rollback and a Git revert remain available.
