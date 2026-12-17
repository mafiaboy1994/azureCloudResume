# Function tests

xUnit tests for `GetResumeCounter`. Cosmos DB containers are mocked with Moq, so no database or
connection string is needed.

```sh
dotnet test backend/tests/tests.csproj
```

`TestCounter.cs` holds the real tests. `UnitTest1.cs` is an empty template and can be deleted.
