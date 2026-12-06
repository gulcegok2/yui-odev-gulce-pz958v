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

### Quick start with demo accounts

For a fresh local evaluation, run `python scripts/setup_demo.py` from the repository root. It creates `.env` with random PostgreSQL/JWT secrets and three demo accounts. It refuses to overwrite an existing `.env`.

If you already have a working `.env` and PostgreSQL database, run `python scripts/setup_demo.py --update-existing` instead. This updates the JWT signing key and the three demo account settings while preserving your existing `POSTGRES_PASSWORD` and unrelated `.env` settings. Existing JWTs become invalid, so sign in again after restarting the stack.

These credentials are intentionally public and are for local development/evaluation only. Never use them in production or expose this Compose setup to the internet.

| Role | Username | Password |
|---|---|---|
| Admin | `demo-admin` | `YuiDemoAdmin-2026!` |
| Importer | `demo-importer` | `YuiDemoImporter-2026!` |
| Reader | `demo-reader` | `YuiDemoReader-2026!` |

After generating/updating `.env`, run `docker compose up --build`. Start the frontend in another terminal with `cd frontend`, `npm install`, and `npm run dev`; open `http://localhost:5173`.

### Custom credentials

For non-demo/custom credentials, prepare local secrets before starting the stack:

1. Copy `.env.example` to `.env` (do not overwrite an existing `.env`).
2. Run `python scripts/generate_auth_secrets.py` and copy the generated signing key and three password hashes into `.env`.
3. Set strong, unique usernames/passwords and a strong `POSTGRES_PASSWORD` in `.env`.
4. Start with `docker compose up --build`.

Docker Compose starts PostgreSQL and the API; `Import__WorkerEnabled=true` enables the background workers. The API is available at `http://localhost:8080`; Swagger is available at `/swagger` in Development only. The Compose ports are bound to localhost.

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

## Web dashboard

A React + TypeScript dashboard is available in [`frontend/`](frontend/README.md). Start the API stack with `docker compose up --build`, then run `cd frontend`, `npm install`, and `npm run dev`. Open `http://localhost:5173`. The development server proxies API requests to `http://localhost:8080`. The dashboard supports role-aware sign-in, CSV uploads, import monitoring, error inspection/export, retry/cancel actions, and customer search for permitted roles.

For production, build with `npm run build` inside `frontend/` and serve `frontend/dist` behind a reverse proxy that forwards `/api` to the ASP.NET Core API. The Vite proxy is for local development only.

## Tests

```powershell
dotnet test tests/YuiImport.UnitTests
dotnet test tests/YuiImport.IntegrationTests
```

The integration tests use Docker and the `postgres:17-alpine` image. Without Docker, the integration tests do not run.

## Performance observations

A local API run processed 1,000,000 unique records in approximately **12 minutes 7 seconds** (about **1,375 records/second**). Additional duplicate-heavy and resumed/retried runs are recorded in [`docs/PERFORMANCE.md`](docs/PERFORMANCE.md). These are observed local results, not independently reproduced benchmark results. CPU, peak memory, PostgreSQL resource usage, and host specifications were not captured, so no resource-efficiency claim is made.

## Verification status

Manual HTTP/API verification was performed on **2026-12-06**. The recorded checks include:

- Unauthenticated request to `GET /api/imports`: **401 Unauthorized**.
- Reader request to `GET /api/imports`: **403 Forbidden**.
- Admin request to `GET /api/imports`: **200 OK**.
- Repeating an upload with the same `Idempotency-Key` and identical file content returned the same `jobId` with `existing: true`.
- Reusing that key with different file content returned **409 Conflict**.
- The 11th login request within the rate-limit window returned **429 Too Many Requests**.
- The 6th upload request within the rate-limit window returned **429 Too Many Requests**.
- Two distinct Importer accounts were tested against the same import job: the owner received **200 OK**, while the other Importer received **404 Not Found** for the job detail, progress, errors, error export, retry, and cancel endpoints.
- Import listing was isolated by owner: Importer A received **200 OK** and saw its seven jobs, including the test job; Importer B received **200 OK** with `items: []` and `total: 0`.

See [`docs/VERIFICATION.md`](docs/VERIFICATION.md) for the ownership test details and observed responses. These manual HTTP/API checks are separate from the automated test suites. The latest Release test run completed with **45/45 tests passing** (16 unit tests and 29 integration tests; 0 failed, 0 skipped).

## Sample CSV

The file `samples/customer-10000.csv` contains 10,000 synthetic records and conforms to the API's CSV contract. Larger test files can be generated into a Git-ignored directory such as `data/` with the `scripts/generate_sample_csv.py` script, which does not accumulate rows in memory. See `samples/README.md` and `scripts/README.md` for usage details.

## Import counters

The import job and progress responses report successful records (`successCount`), validation errors (`errorCount`), and duplicate records (`duplicateCount`) separately. Duplicate rows are also available in the detailed error list and in the CSV export.

## API authentication

All business endpoints require a JWT Bearer token. `POST /api/auth/token` accepts a configured username and password. Configure three accounts (Admin, Importer, Reader) using environment variables; generate a random JWT signing key and PBKDF2 password hashes with `python scripts/generate_auth_secrets.py`, then place the values in your local, untracked `.env` file. Never commit `.env`, signing keys, or passwords.

Roles: Admin has full access; Importer can upload and manage only its own imports; Reader can read customers and reports. Swagger is available only in Development. The supplied Compose file is for local development and binds ports to `127.0.0.1`; do not expose it publicly. Production must set `ASPNETCORE_ENVIRONMENT=Production`, use HTTPS behind a trusted TLS-terminating proxy, and configure `ReverseProxy:KnownProxies` with the proxy IP. See `docs/architecture.md` for the access model.

To generate the mixed 10,000-row validation/duplicate sample: `python scripts/generate_mixed_sample_csv.py`.
