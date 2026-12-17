# Function tests

xUnit tests for `GetResumeCounter`. Cosmos DB containers are mocked with Moq, so no database or
connection string is needed.

```sh
dotnet test backend/tests/tests.csproj
```

All tests are in `TestCounter.cs`.
