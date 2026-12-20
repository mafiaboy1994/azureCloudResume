# Contributing

Thanks for taking an interest. This is a personal portfolio project: my own resume site and its
visitor counter, built as part of the Cloud Resume Challenge. It is not a general-purpose library,
so I keep the scope small, but bug reports, fixes and suggestions are welcome.

Please read the [Code of Conduct](CODE_OF_CONDUCT.md) before taking part.

## Ways to help

- **Report a bug.** Open an issue with the **Bug report** template. Say what you saw, what you
  expected, and how to reproduce it.
- **Suggest an improvement.** Open an issue with the **Feature or improvement** template. For
  anything bigger than a small fix, please open an issue before writing code, so we can agree it
  fits the project.
- **Fix something.** Small, focused pull requests are easiest to review.
- **Report a security issue.** Do **not** open a public issue. Follow [SECURITY.md](SECURITY.md).

Changes to the resume content itself (my work history, wording, photos) are not something I can
accept, but typo fixes are fine.

## Project layout

| Path | What it is |
|---|---|
| `frontend/` | Static resume site, served as Workers Static Assets |
| `cloudflare/worker.mjs` | Cloudflare Worker that serves the site and proxies the counter API |
| `backend/api/api/` | Azure Function (.NET 8 isolated) that stores the count in Cosmos DB |
| `backend/tests/` | xUnit tests for the Function |
| `.github/workflows/` | CI and deployment workflows |

The [README](README.md) explains the architecture, configuration and how the counter works.

## Setting up

### Worker and site

Requires Node.js 24.

```sh
npm ci
npm test                                          # Worker unit tests
npx --no-install wrangler dev                     # serves frontend/ and the Worker locally
```

For `wrangler dev`, put `AZURE_FUNCTION_ORIGIN` and `RESUME_COUNTER_ORIGIN_SECRET` in a
`.dev.vars` file. It is git-ignored.

### Function

Requires the .NET 8 SDK and Azure Functions Core Tools v4.

```sh
dotnet test backend/tests/tests.csproj
cd backend/api/api && func start
```

The tests mock Cosmos DB, so you do not need a database to run them. To run the Function locally,
create `backend/api/api/local.settings.json` as described in the README. It is git-ignored.

## Making a change

1. Fork the repository and create a branch from `main`.
2. Keep the change focused on one thing.
3. Run the tests for the part you touched:
   - Worker or site: `npm test` and `npx --no-install wrangler deploy --env staging --dry-run`
   - Function: `dotnet test backend/tests/tests.csproj`
4. Add or update tests when you change behaviour in `cloudflare/worker.mjs` or the Function.
5. Update the README or `docs/` if you change configuration, settings or how something works.
6. Open a pull request against `main` and fill in the template.

`main` is protected, so every change goes through a pull request. CI runs the Worker tests and
dry-run deploys for changes to `cloudflare/`, `frontend/`, `wrangler.jsonc` or `package*.json`, and
`dotnet test` for changes to `backend/`. Pull requests from forks do not deploy anything.

### Commit messages

Write a short summary line in the imperative mood, for example `Fix counter retry on timeout`.
Prefixes such as `docs:` or `fix:` are fine but not required.

## Secrets

Never commit real secrets, connection strings, keys or `.dev.vars` / `local.settings.json` files.
If you spot one in the history, report it privately as described in [SECURITY.md](SECURITY.md).

## License

By contributing, you agree that your contributions are licensed under the [MIT License](LICENSE)
that covers this project.
