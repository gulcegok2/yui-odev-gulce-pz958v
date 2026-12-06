# API

Swagger is available at `/swagger` in Development only. Failed requests return ProblemDetails. Business endpoints require JWT authentication; health checks and token issuance are anonymous.

## Working endpoints

- `POST /api/auth/token` — Exchanges a configured username/password for a short-lived JWT.

- `POST /api/imports` — Streams the CSV file to disk, computes its SHA-256, and writes a Pending job. An `Idempotency-Key` with the same hash returns the existing job with 202. Different content returns 409. The file is not processed in the request.
- `GET /api/imports`
- `GET /api/imports/{jobId}`
- `GET /api/imports/{jobId}/progress`
- `POST /api/imports/{jobId}/retry` — Sets the job to Pending only if it is Failed, retryable, and has attempts left. The attempt counter is not incremented. Returns 200 if the job is already Pending. Otherwise 409.
- `POST /api/imports/{jobId}/cancel` — Returns 409 for a finished job.
- `GET /api/imports/{jobId}/errors`
- `GET /api/customers`
- `GET /api/customers/{id}`
- `GET /api/reports/summary`
- `GET /api/reports/imports`

The report endpoints return the same summary: status counts, total successes, validation errors, and duplicate records. They do not fabricate records.

The import job and progress responses carry `successCount`, `errorCount`, and `duplicateCount` as separate counters. `errorCount` covers validation errors; `duplicateCount` covers duplicates within the file or against the database. Duplicate rows are still available in detail through the error listing/export endpoints. A finished job with `errorCount` or `duplicateCount` greater than zero has the status `PartiallyCompleted`.

## Error listing and CSV export

- `GET /api/imports/{jobId}/errors` — Returns error records, paginated.
- `GET /api/imports/{jobId}/errors/export` — Exports error records as a streamed CSV.

Both endpoints support the following filters:

- `errorCode`: Filter by error code.
- `fieldName`: Filter by the field in which the error occurred.

Examples:

- `/api/imports/{jobId}/errors?errorCode=INVALID_EMAIL`
- `/api/imports/{jobId}/errors?fieldName=Email`
- `/api/imports/{jobId}/errors/export?errorCode=INVALID_EMAIL`
- `/api/imports/{jobId}/errors/export?errorCode=INVALID_EMAIL&fieldName=Email`

CSV export:
- Produces output with a UTF-8 BOM.
- Escapes CSV fields according to double-quote rules and prefixes spreadsheet formula-leading cells with an apostrophe.
- Streams error records in order instead of collecting them in memory.
- The file name has the form `import-errors-{jobId}.csv`.
- Returns 404 for an import job that does not exist.

## Connection

The application does not start if `ConnectionStrings:Postgres` is empty. The password is supplied through environment variables (`ConnectionStrings__Postgres` in direct API runs or `POSTGRES_PASSWORD` in Compose). Keep local values in the ignored `.env` file and never commit it.

## CSV file contract

The CSV file must be UTF-8 (a BOM is allowed), comma-separated, and have a header row. The required headers are `Customer ID`, `First Name`, `Last Name`, `National ID`, `Email`, `Phone`, `Birth Date`, and `Created Date`. Headers are matched after normalizing case and whitespace/punctuation differences. `Birth Date` uses `yyyy-MM-dd`; `Created Date` uses an ISO-8601 timestamp that includes a time zone. The CSV reader yields records through `IAsyncEnumerable`; it does not load the whole file into memory.

## Authentication and authorization

Except for `/api/auth/token` and health checks, endpoints require `Authorization: Bearer <JWT>`. Tokens expire after 15 minutes. Obtain a token with:

```http
POST /api/auth/token
Content-Type: application/json

{"username":"admin","password":"<configured-password>"}
```

Roles:

| Role | Access |
|---|---|
| Admin | All imports, customers, and reports |
| Importer | Upload and manage only imports created by the same username |
| Reader | Read customers and aggregate reports |

An import owned by another Importer returns `404` to avoid disclosing whether that job exists. Historical jobs with no `owner_id` are accessible only to Admin. Swagger is enabled only in Development.

### Rate limits

- `POST /api/auth/token`: 10 requests per minute per client IP.
- `POST /api/imports`: 5 requests per minute per authenticated username (or client IP when no username is available).
- Requests rejected by the limiter return **429 Too Many Requests**.

## Manual verification (2026-12-06)

The following results were observed against the running local API:

| Check | Observed result |
|---|---|
| `GET /api/imports` without a token | 401 Unauthorized |
| `GET /api/imports` with a Reader token | 403 Forbidden |
| `GET /api/imports` with an Admin token | 200 OK |
| Same idempotency key and same file content, sent twice | Same `jobId`; second response had `existing: true` |
| Same idempotency key with different file content | 409 Conflict with an idempotency conflict ProblemDetails response |
| 11th login request in the rate-limit window | 429 Too Many Requests |
| 6th upload request in the rate-limit window | 429 Too Many Requests |

These are manual endpoint checks. They do not replace the automated unit and integration test suites.

### Cross-Importer ownership verification

On 2026-12-06, two distinct Importer accounts were tested against the same import job through the running API. The owner received `200 OK`; the other Importer received `404 Not Found` for job detail, progress, errors, error export, retry, and cancel. The list endpoint returned `200 OK` for both accounts while showing the owner's seven jobs to Importer A and an empty list (`items: []`, `total: 0`) to Importer B. This confirms owner-scoped access for the tested endpoints. See [`VERIFICATION.md`](VERIFICATION.md) for the observed results and scope.

### Automated test run

The latest Release test run completed successfully:

| Suite | Passed | Failed | Skipped |
|---|---:|---:|---:|
| Unit tests | 16 | 0 | 0 |
| Integration tests | 29 | 0 | 0 |
| **Total** | **45** | **0** | **0** |

The run used `dotnet test YuiImport.sln --configuration Release --logger "trx;LogFileName=final-tests.trx"`. TRX result files were generated under each test project's `TestResults` directory. These results describe this run and do not imply production-environment verification.
