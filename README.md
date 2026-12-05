# YUI Import

An ASP.NET Core API for high-volume CSV customer import. Uploads are streamed to disk; PostgreSQL manages import jobs and their status. A background worker processes the CSV files in bounded batches and writes customers into a temporary staging table through PostgreSQL binary COPY.

## Technologies

- .NET 8 (`net8.0`), ASP.NET Core, EF Core 8, Npgsql
- PostgreSQL 17, CsvHelper, FluentValidation
- Serilog, Swagger
- xUnit, Testcontainers

## Architecture

`docs/architecture.md` describes the data flow and the technical decisions. `docs/DECISIONS.md` documents the assumptions made and the remaining risks.

```text
src/YuiImport.Api
src/YuiImport.Application
src/YuiImport.Domain
src/YuiImport.Infrastructure
tests/YuiImport.UnitTests
tests/YuiImport.IntegrationTests
```

## Running

Set the required environment variables:

```powershell
$env:POSTGRES_PASSWORD = "<password>"
```

Then:

```powershell
docker compose up --build
```

Docker Compose starts PostgreSQL and the API; `Import__WorkerEnabled=true` enables the import and file cleanup workers. The API is available at `http://localhost:8080` and Swagger is served at the root path.

### Database migrations

When Docker Compose is used, the API starts after PostgreSQL is healthy and, depending on configuration, applies the EF Core migrations automatically.

If the API is run locally outside Docker, the migrations must be applied before the API is started. The migration commands are described in `scripts/README.md`.

### Running the API locally

When running the API outside Docker, provide the PostgreSQL connection and the worker setting:

```powershell
$env:ConnectionStrings__Postgres = "Host=localhost;Port=5432;Database=yui_import;Username=yui;Password=<password>"
$env:Import__WorkerEnabled = "true"
dotnet run --project src/YuiImport.Api
```

`appsettings.json` contains no password. Because `Import:WorkerEnabled` defaults to `false`, the worker must be enabled separately for local runs.

## Tests

```powershell
dotnet test tests/YuiImport.UnitTests
dotnet test tests/YuiImport.IntegrationTests
```

The integration tests use Docker and the `postgres:17-alpine` image. Without Docker, the integration tests do not run.

## Performance note

CSV reading and batch writing are implemented as streaming. The 1-million-record benchmark has not been run yet; no unmeasured claims are made about memory or throughput.

## Sample CSV

The file `samples/customer-10000.csv` contains 10,000 synthetic records and conforms to the API's CSV contract. Larger test files can be generated into a Git-ignored directory such as `data/` with the `scripts/generate_sample_csv.py` script, which does not accumulate rows in memory. See `samples/README.md` and `scripts/README.md` for usage details.

## Import counters

The import job and progress responses report successful records (`successCount`), validation errors (`errorCount`), and duplicate records (`duplicateCount`) separately. Duplicate rows are also available in the detailed error list and in the CSV export.