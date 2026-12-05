# API

Swagger is served at the application root. Failed requests return ProblemDetails.

## Working endpoints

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
- Escapes CSV fields according to double-quote rules.
- Streams error records in order instead of collecting them in memory.
- The file name has the form `import-errors-{jobId}.csv`.
- Returns 404 for an import job that does not exist.

## Connection

The application does not start if `ConnectionStrings:Postgres` is empty. The password is not written to a file. Use the environment variable `ConnectionStrings__Postgres`.

## CSV file contract

The CSV file must be UTF-8 (a BOM is allowed), comma-separated, and have a header row. The required headers are `Customer ID`, `First Name`, `Last Name`, `National ID`, `Email`, `Phone`, `Birth Date`, and `Created Date`. Headers are matched after normalizing case and whitespace/punctuation differences. `Birth Date` uses `yyyy-MM-dd`; `Created Date` uses an ISO-8601 timestamp that includes a time zone. The CSV reader yields records through `IAsyncEnumerable`; it does not load the whole file into memory.