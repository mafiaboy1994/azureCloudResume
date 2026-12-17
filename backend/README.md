# Backend

The resume counter API: an Azure Function on the .NET 8 isolated worker, backed by Cosmos DB.

| Path | Contents |
|---|---|
| `api/api/` | The Function app. `GetResumeCounter.cs` holds the HTTP function, `Counter.cs` the Cosmos document, `program.cs` the host and the `CosmosClient`. |
| `tests/` | xUnit tests (`TestCounter.cs`) that mock Cosmos DB and cover the origin secret check and throttle. |

```sh
dotnet test backend/tests/tests.csproj   # from the repository root
cd backend/api/api && func start         # run locally; needs local.settings.json
```

Pull requests that touch `backend/` run the tests; a push to `main` also deploys, through
`.github/workflows/backend.main.yml`. Settings, Cosmos containers and the request flow are in the
[root README](../README.md).
