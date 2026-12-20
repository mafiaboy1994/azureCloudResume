## Summary

<!-- What does this change and why? Link any related issue, e.g. "Closes #123". -->

## Type of change

- [ ] Bug fix
- [ ] New feature or improvement
- [ ] Documentation
- [ ] CI/CD or infrastructure
- [ ] Refactor or maintenance

## Area

- [ ] Resume site (`frontend/`)
- [ ] Cloudflare Worker (`cloudflare/`, `wrangler.jsonc`)
- [ ] Azure Function (`backend/`)
- [ ] Workflows (`.github/workflows/`)
- [ ] Docs (`README.md`, `docs/`)

## Testing

<!-- Tick what you ran and add anything else you checked by hand. -->

- [ ] `npm test`
- [ ] `npx --no-install wrangler deploy --env staging --dry-run`
- [ ] `dotnet test backend/tests/tests.csproj`
- [ ] Tested locally with `wrangler dev` or `func start`
- [ ] Not applicable (docs only)

## Checklist

- [ ] No secrets, connection strings, `.dev.vars` or `local.settings.json` are included.
- [ ] Tests are added or updated for changed behaviour.
- [ ] The README or `docs/` are updated if configuration or behaviour changed.
- [ ] Any new app settings or Worker secrets are documented, and I have noted below if they need setting before deploy.

## Deployment notes

<!-- Anything needed before or after merging: new settings, Cosmos DB changes, manual deploy steps. Delete if none. -->
