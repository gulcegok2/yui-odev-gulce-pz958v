# YUI Teknoloji — High-Volume CSV Import Architecture

This document is the architectural decision record for the assessment assignment. Application code, the solution, packages, and migrations are outside its scope.

The solution currently targets **net8.0** and PostgreSQL 17. .NET 8 support ended in November 2026. This is a known security and maintenance risk; migrate to .NET 10 LTS together with EF Core/Npgsql 10 only after the .NET 10 SDK is available and the full build, migrations, unit tests, integration tests, and Docker smoke tests pass. This patch does not silently retarget an untestable runtime.

Technologies: ASP.NET Core Web API, C#, EF Core, PostgreSQL, Npgsql, CsvHelper, FluentValidation, Serilog, Swagger, `BackgroundService`, xUnit, Testcontainers, Docker Compose.

MediatR, Hangfire, RabbitMQ, Redis, and SignalR are not used. The queue is the `import_jobs` table. The worker runs in the same process as the API.

## Security

The API issues short-lived JWTs through `POST /api/auth/token`. User password hashes use PBKDF2-SHA256 (210,000 iterations); signing keys and hashes are supplied through environment variables and must not be committed. Admin can access all imports; Importer can access only jobs created by that identity; Reader can read customer and report endpoints. Customers and reports require `Admin` or `Reader`. Upload and token endpoints are rate-limited. Swagger is enabled only in Development. Production deployments must terminate TLS at a trusted reverse proxy and set `ReverseProxy:KnownProxies` to the exact proxy IP addresses; forwarded headers from untrusted proxies are not accepted. The application applies HSTS and HTTPS redirection outside Development.

Existing import jobs created before the owner migration have `owner_id = NULL`; only Admin can access them. New imports are assigned to the authenticated username.

## 1. Layers

```mermaid
flowchart LR
  api[Api]
  app[Application]
  domain[Domain]
  infra[Infrastructure]
  api --> app
  infra --> app
  app --> domain
  infra --> domain
```

- **Domain:** `Customer`, `ImportJob`, `ImportError`, statuses, error codes, state transitions, and the duplicate-winner function. It knows nothing about EF, CSV, or HTTP. Winner selection lives here as a pure function, so a 5,000-row batch can be tested without a database.
- **Application:** the use cases for upload, cancel, retry, customer queries, reports, and file cleanup. The `IImportJobStore`, `ICustomerBulkWriter`, `IImportFileStore`, and `ICsvRecordStream` interfaces. FluentValidation row rules live in this layer.
- **Infrastructure:** EF Core mapping and migrations, Npgsql binary COPY, `FOR UPDATE SKIP LOCKED`, files on disk, `BackgroundService`, the cleanup scanner.
- **Api:** controllers, Swagger, Serilog, request body size limit, DI.

EF Core is used for job creation, listing, customer queries, error pagination, and migrations. Claim, COPY, merge, and batch commit use raw Npgsql. The change tracker is unsuitable at 1 million rows, both for memory and for speed. COPY and `SKIP LOCKED` are not left to EF's write API.

## 2. Solution layout

```
YuiImport.sln
src/YuiImport.Domain
src/YuiImport.Application
src/YuiImport.Infrastructure
src/YuiImport.Api
tests/YuiImport.UnitTests
tests/YuiImport.IntegrationTests
frontend
docs/architecture.md
Dockerfile
docker-compose.yml
```

Domain references no other project. Application references only Domain. Infrastructure references Application and Domain. Api references Application and Infrastructure.

## 3. Assumptions

Rules the brief does not state explicitly:

- An accepted customer is unique by both `NationalId` and `CustomerId`. If a row collides with a customer that already holds either field, the row is a duplicate.
- Within the same file, the winner is determined by the greedy algorithm below. The row with the smaller record number wins if both of its keys are still free. A losing row holds no keys.
- `NationalId` is a string of 11 digits and is stored as a string. Leading zeros are preserved. The Turkish national ID checksum is validated by `CustomerCsvRowValidator`.
- `Phone` and `Email` are not uniqueness keys. `Phone` is stored as a string.
- JWT Bearer authentication is enabled. API roles are `Admin`, `Importer`, and `Reader`; import jobs are scoped to the authenticated owner.
- An optional React + TypeScript operations dashboard is provided in `frontend/`; it consumes the existing REST API and does not change the backend architecture.

The uniqueness assumptions above affect the schema and duplicate error codes. If the uniqueness rules are narrowed during review, only the corresponding unique indexes and conflict fields need to change.

## 4. Tables

Persistent tables: `customers`, `import_jobs`, `import_errors`. Per-batch intermediate data is not kept in a persistent table.

### customers

- `id bigint` identity, primary key
- `customer_id varchar(64)` NOT NULL, unique
- `first_name varchar(100)` NOT NULL
- `last_name varchar(100)` NOT NULL
- `national_id varchar(11)` NOT NULL, unique
- `email varchar(254)` NOT NULL
- `phone varchar(20)` NOT NULL
- `birth_date date` NOT NULL
- `created_date timestamptz` NOT NULL
- `import_job_id uuid` NOT NULL, references `import_jobs`
- `source_record_number int` NOT NULL
- `imported_at timestamptz` NOT NULL

`source_record_number` is the CSV record that wrote this customer. When a later batch of the same file collides, the distinction between "it was already in the database" and "it was an earlier record of this file" is made via `import_job_id`. The record number of the colliding in-file record is also read from this column. No separate "seen keys" table is created. To avoid holding 1 million keys in memory, this table is already the source.

Indexes:

- The `customer_id` and `national_id` unique indexes are the last gate against duplicates.
- The `import_job_id` index is for listing the customers that came from one file.

There are no indexes for email and phone. The list filters do not use these two fields either. No index is added to the write path for a uniqueness the brief does not ask for.

### import_jobs

- `id uuid` primary key
- `original_file_name text` — display only, does not determine the path
- `stored_file_name text` — `{jobId}.csv`
- `idempotency_key varchar(128)` NULL, unique
- `content_sha256 char(64)` NOT NULL — SHA-256 of the raw bytes of the uploaded file
- `status varchar(32)`
- `processed_records`, `success_count`, `error_count`, `last_processed_record` bigint, default 0
- `total_records` bigint NULL — written when the file ends
- `batch_size int`
- `created_at`, `started_at`, `completed_at`
- `locked_by text` NULL
- `fencing_token bigint` NOT NULL, default 0
- `lease_until timestamptz` NULL
- `attempt_count int` NOT NULL, default 0
- `cancel_requested boolean` NOT NULL, default false
- `failure_code varchar(64)` NULL
- `failure_reason text` NULL
- `retryable boolean` NOT NULL, default false
- `next_retry_at timestamptz` NULL
- `file_deleted_at timestamptz` NULL

Indexes:

- Partial index for claim: `(created_at)` WHERE `status IN ('Pending','Processing')`
- `(created_at)` for reports
- Partial index for automatic retry: `(next_retry_at)` WHERE `status = 'Failed' AND retryable = true`

`fencing_token` is incremented by one only each time the job is claimed. Heartbeats and successful batches do not increment this counter. The token held by an old worker becomes invalid after takeover.

### import_errors

- `id bigint` identity, primary key
- `import_job_id uuid` NOT NULL, cascade if the job is deleted
- `record_number int` NULL
- `line_number int` NULL
- `error_code varchar(64)` NOT NULL
- `field_name varchar(64)` NULL
- `error_message text` NOT NULL
- `customer_id varchar(64)` NULL
- `national_id varchar(32)` NULL
- `details jsonb` NULL

Index: `(import_job_id, record_number)`.

A single error row is written per CSV record. Multiple fields or multiple conflicts are placed in `details`. With 1 million bad records, multiple inserts per row would grow the table unnecessarily.

A `details` conflict item holds: `code`, `field`, `origin` (`in_file` or `database`), `conflictingRecordNumber` if any, and `conflictingJobId` if any.

CSV content is not written as `bytea`. The file stays on disk.

## 5. Record number and physical line

The two numbers are deliberately separate.

- **Physical line (`line_number`):** the newline counter in the file, 1-based. The header row is 1.
- **CSV record (`record_number`):** CsvHelper's logical record. The header is record 1. The first customer is record 2. If a quoted field contains a newline, one record spans multiple physical lines.

Duplicate ordering, resume, and the error report use the **record number**. Skipping by physical line would start the next customer in the middle of a record when a field spans multiple lines. Resume streams the file from the beginning and skips `last_processed_record` **records**. It does not jump to a byte offset. There is no record-aligned seek in CSV.

When a corruption cannot be parsed and the reader cannot advance to the next record, `record_number` may stay empty, `line_number` is written, and the code is `MALFORMED_ROW`. If the reader cannot resynchronize, the job ends as permanently Failed with `CSV_UNRECOVERABLE`. Retrying from the same place would loop. This error is not retryable.

`last_processed_record` is the last data record that was successfully resolved. The result may be an acceptance or a row error. The counter advances in the same transaction as the customer insert and the error insert.

## 6. Job lifecycle

```mermaid
stateDiagram-v2
  [*] --> Pending
  Pending --> Processing: claim
  Processing --> Completed: error_count=0 and duplicate_count=0
  Processing --> PartiallyCompleted: error_count>0 or duplicate_count>0
  Processing --> Failed: permanentFileOrHeaderError
  Processing --> Failed: transientErrorWithAttemptsExhausted
  Processing --> Failed: cancelledWithNoBatch
  Processing --> PartiallyCompleted: cancelledWithAtLeastOneBatchCommitted
  Failed --> Pending: onlyIfRetryableAndAttemptsRemain
```

- **Completed:** the file was read to the end and `error_count = 0`, `duplicate_count = 0`. A file with only a header is also Completed. The counters are zero.
- **Counters:** `success_count` shows records added to the database, `error_count` shows validation errors, and `duplicate_count` shows duplicate records. Duplicate rows continue to be listed in the error detail API; however, in the summary counters they are kept separate from validation errors.
- **PartiallyCompleted:** the file was read to the end and there is at least one row error. This is the result even if no record was accepted. Validation and duplicates are not system failures.
- **Failed:** header mismatch, missing file, unrecoverable CSV, a transient error whose attempts are exhausted, or cancellation before any batch was committed.
- A `Processing` job whose lease has expired can be reclaimed without changing its status. `last_processed_record` and the counters are preserved. The token and `attempt_count` are incremented by one at claim time.
- Transient DB/IO errors produce Failed with `retryable = true` and `next_retry_at`. The worker directly claims a retry job whose time has come. The wait applies exponential backoff based on `RetryCooldownSeconds`. When attempts run out, retry is turned off. Permanent errors are not retried.
- A job whose lease has expired and whose `attempt_count` has reached the upper limit is not given to a new worker; it is made permanently Failed with `MAX_ATTEMPTS_EXCEEDED`.
- The worker renews the lease every `HeartbeatSeconds` through a separate DI scope. If the renewal fails, the current processing is cancelled; the fencing token prevents the old worker from writing status.

Cancellation is not a separate status in the list. If a batch has been committed, PartiallyCompleted is written; otherwise Failed. `failure_code = CANCELLED`, `retryable = false`.

## 7. CSV reading

1. The request body is streamed to disk. The whole file is never made into a `byte[]`.
2. After the file moves to its permanent name, the job is written as `Pending`. Details in section 12.
3. The worker opens the file as UTF-8. A BOM is accepted.
4. The headers must cover the fields `Customer ID`, `First Name`, `Last Name`, `National ID`, `Email`, `Phone`, `Birth Date`, `Created Date`. Case and whitespace/punctuation differences are normalized; missing headers or headers that become duplicates after normalization are rejected.
5. Records are read lazily. The whole file is never put into a list.
6. Fields are trimmed. `NationalId` and `Phone` are not converted to numbers.
7. `Birth Date` must be strictly `yyyy-MM-dd`; `Created Date` must be an ISO-8601 timestamp that includes a time zone. `BirthDate` is a calendar day. `CreatedDate` is stored as `timestamptz`.

Order: parsing, FluentValidation, duplicate. An invalid row does not become a duplicate candidate.

Row error codes: `MALFORMED_ROW`, `VALIDATION_FAILED`, `DUPLICATE_IN_FILE`, `DUPLICATE_IN_DATABASE`.

Job error codes: `INVALID_HEADER`, `FILE_MISSING`, `CSV_UNRECOVERABLE`, `TRANSIENT_DATABASE`, `TRANSIENT_IO`, `CANCELLED`.

Validation: required fields, length, email format, the 11-digit/first-digit/checksum rules of the Turkish national ID number, and for `Phone` an optional single `+` after trimming followed by 10–15 digits. Future birth dates and unsupported date formats are rejected. Errors in multiple fields become a single `VALIDATION_FAILED` row, with the details in `details`. In logical record numbering, the header is 1 and the first data record is 2; the physical line number is carried separately.

No second full read is made for the percentage. Approximate progress is bytes read / file size. The exact counters are `processed_records`, `success_count`, and `error_count`. `total_records` is written when the file ends.

## 8. Batch and memory

The default batch is **5000** records (`Import:BatchSize`). The default number of concurrent jobs is **2** (`Import:MaxConcurrentJobs`).

The memory held in one batch is bounded by that batch. The identity set of the whole file is not kept. Keys accepted in earlier batches are in `customers`. The next batch queries only its own keys.

Hot path:

1. Read at most 5,000 records.
2. Separate validation errors into the in-memory error list.
3. Run a `customers` query for the remaining keys: `national_id = ANY(...) OR customer_id = ANY(...)`. The returned rows carry `import_job_id` and `source_record_number`.
4. Run the greedy winner function.
5. Open a transaction. Lock the job row with the fencing token. If you are not the owner, perform no writes.
6. Write the winners with binary COPY into a temp table that stays open on the job connection.
7. `INSERT INTO customers ... ON CONFLICT DO NOTHING RETURNING`.
8. Re-read the winners that did not return because of a race, within the same transaction, and classify them as errors.
9. Write the errors to the `import_errors` table.
10. Update the counters and `lease_until` in the same transaction, provided the token is still ours.
11. If the condition does not hold, roll back. If it holds, commit.

No single transaction is opened for the whole file. A single transaction of 1 million rows would roll back all the work on a crash and bloat the WAL. A transaction per row is also too slow at this volume.

The temp table does not choose winners. Selection finished in step 4. The temp table exists so that a unique violation does not make binary COPY fail for the whole batch. If COPY is done directly into `customers`, a single conflict fails the entire command. `ON CONFLICT` exists only on the `INSERT` side. PostgreSQL cannot name two unique indexes separately in a single `ON CONFLICT` target. A `DO NOTHING` with no target catches both.

The Npgsql pool drops the temp table when the connection is returned. The batch connection does not go back to the pool until the job ends. Heartbeat and claim use separate short connections.

## 9. Duplicate algorithm

The three sources are not mixed.

| Origin | Meaning | Code |
| --- | --- | --- |
| A record accepted earlier by this batch or this job | Same file | `DUPLICATE_IN_FILE` |
| A customer written earlier by another job | It was already in the database | `DUPLICATE_IN_DATABASE` |
| A customer newly written by another worker at commit time | Race | `DUPLICATE_IN_DATABASE` |

The 2nd batch of the same file does not flag the rows written by the 1st batch as "already existed in the database." If the matching `customers.import_job_id` is this job, the origin is in-file and the `source_record_number` is put in the report.

### Greedy winner

The input is the valid rows in ascending record number order and the occupied keys that came from the database. Each occupied key carries origin information.

For each row, in order:

1. If `NationalId` is in the occupied set, add a conflict.
2. If `CustomerId` is in the occupied set, add a conflict.
3. If there is no conflict, the row wins. Both keys enter the set with this record's number and this job.
4. If there is a conflict, the row loses. Its keys do not enter the set.

The losing row not holding keys is the rule that makes the result deterministic. Otherwise a losing `CustomerId` would also drop a later `NationalId` pair that does not actually conflict with it.

Example, same batch:

- Record 10: `A / X` wins. `A` and `X` become occupied.
- Record 20: `A / Y` loses. Only `A` conflicts. `Y` does not become occupied.
- Record 30: `B / Y` wins. Both keys are free.

A double `MIN(record_number)` window would have dropped record 30. Because the first record seen for `Y` is 20, the condition "be the first row of both keys" does not hold. That rule is not used. The SQL window does not select the winner a second time. Otherwise two algorithms would produce different winners in the same batch.

Second example, `A` is registered in another job in the database:

- Record 10: `A / X` loses, code `DUPLICATE_IN_DATABASE`, field `NationalId`. `X` does not become occupied.
- Record 20: `C / X` wins.

Third example, this job's earlier batch wrote `A / X`, and `Y` exists in the database from another job:

- Record 90: `A / Y`
- The detail has two conflicts: `NationalId` in-file (with the earlier record number), `CustomerId` database.
- The primary code is `DUPLICATE_IN_FILE`.

The primary code is the in-file one if an in-file conflict exists. If both origins are present, the database conflict stays in `details`; it is not lost. The in-file origin is chosen as primary because it shows repetition within this import's own data. The operator sees both origins in the report.

Fourth example, cross-conflict with two winners:

- Record 10: `A / X` wins.
- Record 20: `B / Y` wins.
- Record 30: `A / Y` loses. `details` contains two `DUPLICATE_IN_FILE` items. The `field` values are `NationalId` and `CustomerId` respectively. The primary `field_name` is the field of the winner with the smaller record number. Here, `NationalId`.

The function always produces the same winner set for the same input. The order is the record number. There is no equal record number. The reader yields numbers consecutively.

### In-file duplicate across batches

Batch 1 commits after writing record 2: `import_job_id = J`, `source_record_number = 2`, `national_id = A`.

Batch 2 record 5002, again `A`:

- The query returns this customer.
- Because `import_job_id` is this job, the code is `DUPLICATE_IN_FILE`.
- `conflictingRecordNumber = 2` is written.
- Record 5002 is not inserted.

After a restart, the in-memory set is empty. Because record 2 is already committed, the same query yields the same classification. The result does not depend on the restart.

### Duplicate that was already in the database

If the matching row's `import_job_id` is not this job, the code is `DUPLICATE_IN_DATABASE`. `conflictingJobId` is written. The other side's `source_record_number` belongs to another file. It is not shown as if it were a record number of this file.

### The two identity sets do not mix

`NationalId` and `CustomerId` are separate dictionaries. Comparison is ordinal and case-sensitive. Text in one set is not looked up in the other.

So `NationalId = "X"` and `CustomerId = "X"` do not conflict. In the same batch, `(NationalId=X, CustomerId=1)` and `(NationalId=1, CustomerId=X)` can both win. Even if both fields of a single row have the same value, the row does not conflict with itself.

### Race between the pre-query and the write

If the pre-query runs outside the transaction, it gives a stale view. This view is not the source of elimination. The plan that permanently drops records is built inside the write transaction, with occupied keys re-read on every attempt.

The `A/X` and `B/X` example:

- Job 1 batch: record 10 `A/X`, record 20 `B/X`.
- The pre-query outside the transaction sees both as empty. The greedy plan makes record 10 the winner and holds `X`. It counts record 20 as an in-file duplicate.
- This plan is not applied. In the write transaction, just before the insert, another job has committed a row with `NationalId=A`, `CustomerId=Q`.
- The first insert attempt cannot write record 10 because of `ON CONFLICT DO NOTHING`.
- The `X` held by record 10 is released. Record 20 is not considered eliminated because of the stale plan.
- The same transaction re-reads the keys. `A` belongs to the other job, `X` is free.
- New plan: record 10 `DUPLICATE_IN_DATABASE` (`NationalId`). `X` does not become occupied. Record 20 wins and is written.

The loop is inside the write transaction. If at least one winner is written in a round, the rounds continue. If no winner is written, the losers of the current plan are final. If the same records appear as winners again and none is written in the second round either, the loop is cut. These records become `DUPLICATE_IN_DATABASE`. If the conflicting row could not be re-read, `conflictingJobId` stays empty. This case is not counted as success.

Isolation stays `READ COMMITTED`. The last gate is the unique index. Winner selection is not left to a SQL window.

## 10. Worker, lease, and ownership

The queue is the table. An in-memory channel is not the source. When the process starts, `Pending` jobs and `Processing` jobs with an expired lease are waiting.

`locked_by` is for diagnostics. Authority lies in `fencing_token`. The worker identity is generated at process start as `{machine}:{pid}:{guid}`. A fixed machine name is not used. If a restart carried the same name, without the token the old owner could commit as if it were still the owner.

### Claim

A short transaction:

```sql
WITH next_job AS (
  SELECT id
  FROM import_jobs
  WHERE status = 'Pending'
     OR (status = 'Processing' AND lease_until < NOW())
  ORDER BY created_at
  FOR UPDATE SKIP LOCKED
  LIMIT 1
)
UPDATE import_jobs j
SET status = 'Processing',
    locked_by = @workerId,
    fencing_token = j.fencing_token + 1,
    lease_until = NOW() + make_interval(secs => @leaseSeconds),
    started_at = COALESCE(j.started_at, NOW())
FROM next_job
WHERE j.id = next_job.id
RETURNING j.*;
```

`SKIP LOCKED` skips the worker that is holding the row in its batch transaction at that moment. Even if the lease has expired, a job with an open batch transaction cannot be taken over. That worker is still the legitimate owner when it commits. Takeover happens only when the job is holding no lock between two batches and the lease has expired.

The default lease is 120 seconds. A batch commit renews the lease. Between batches, a heartbeat on a separate connection also renews it: `UPDATE ... WHERE id = @id AND fencing_token = @token`. The heartbeat does not run inside the batch transaction. Otherwise it would wait on its own `FOR UPDATE` lock.

The token does not increase on a heartbeat.

### Commit by an old worker

The forbidden case: A committing a write after B has taken over the job.

The sequence that closes it:

1. Before writing into the batch transaction, A locks the job row: `WHERE id = @id AND fencing_token = @token AND locked_by = @workerId AND lease_until > NOW() FOR UPDATE`.
2. If there is no row, A rolls back and leaves this job's loop. The insert does not start.
3. A holds this lock until commit. B's `SKIP LOCKED` statement cannot take this row. B cannot become the owner until A commits.
4. A updates the counters in the same transaction with the condition `fencing_token = @token`. If the condition does not hold, the entire transaction is rolled back. The customer and error rows are rolled back too.
5. When A commits, the lease has been moved forward. B's lease condition does not hold.

If B takes over because the lease expired while A was between two batches, the token increases. A's next batch cannot satisfy the condition in step 1. A does not write.

Dead process: PostgreSQL rolls back the open transaction and the row lock is released. When the lease expires, another worker continues from the same `last_processed_record`. The half-finished batch is processed again. If that batch was not committed earlier, the unique index also blocks a second customer.

## 11. Retry

Retry works only for retryable system errors.

Retryable:

- Database connection loss, deadlock, serialization error, timeout (`TRANSIENT_DATABASE`)
- Transient read error while the file is at rest (`TRANSIENT_IO`)

Not retryable:

- `VALIDATION_FAILED`, `DUPLICATE_IN_FILE`, `DUPLICATE_IN_DATABASE` — these are row results and do not make the job Failed
- `INVALID_HEADER`, `FILE_MISSING`, `CSV_UNRECOVERABLE`, `CANCELLED`

On a transient error, a batch is repeated within itself at most 3 times. The waits are 1, 2, and 4 seconds. Because the previous attempt was rolled back, the repetition does not produce a second insert. These inner attempts do not increase `attempt_count`.

If the inner attempts run out, the job becomes Failed: `retryable = true`, `next_retry_at = now + 60 seconds`, and `attempt_count` increases by one. `last_processed_record` stays in place.

`attempt_count` increases by one only when a job is written as Failed because of a transient system error. Automatic retry and `POST /api/imports/{id}/retry` neither increase nor reset this counter. `last_processed_record` and the success and error counters are also preserved. `MaxJobAttempts` defaults to 3. When the attempts run out, `retryable = false` and the retention period starts. The error code remains the last transient code.

The two triggers use the same transition: if the job is `Failed`, `retryable`, and `attempt_count < MaxJobAttempts`, the status becomes `Pending`.

- The automatic trigger additionally requires `next_retry_at <= now`. It does not take the job before the wait is over.
- The manual endpoint does not wait for that moment. The attempts and `retryable` conditions are the same.
- If `retryable = false`, the status is not Failed, or the attempts are exhausted, a manual call returns **409**.
- If the job is already `Pending`, a second call returns the existing job with **200**. No new job is opened.

Concurrent manual calls and a manual call colliding with an automatic one are resolved by a single conditional update:

```sql
UPDATE import_jobs
SET status = 'Pending', next_retry_at = NULL
WHERE id = @id
  AND status = 'Failed'
  AND retryable = true
  AND attempt_count < @maxAttempts
  AND (@manual OR next_retry_at <= NOW())
RETURNING id;
```

If the update affects 1 row, the transition happened. If 0 rows, the job is re-read. If the status is `Pending`, the call returns the existing queue record. Otherwise 409. Only one of two requests performs the transition.

Row validation and duplicates do not enter job retry.

## 12. Writing the file and creating the job

Disk and PostgreSQL do not share a single transaction. Consistency comes from ordering and reconciliation.

Sequence:

1. `jobId` is generated in the application.
2. The body is streamed to the `{store}/{jobId}.csv.partial` file and closed.
3. On the same disk partition, `File.Move` renames it to `{jobId}.csv`. On the same partition this replacement is atomic.
4. Only after that, the `import_jobs` row is inserted as `Pending`.
5. If the insert succeeds, 202 is returned.
6. If the insert fails, an attempt is made to delete the permanent file. If it cannot be deleted, the scanner cleans it up.

The job is not inserted before the file. Otherwise the worker would mistake a file that has not been named yet for `FILE_MISSING`.

Crash windows:

- Crash while the partial is being written: there is no job. The partial is an orphan.
- The move completed, the insert did not: the permanent file is an orphan, there is no job.
- The insert completed, the response was not delivered: the job and file are consistent. If the client repeats the request, a second job may be opened.

SHA-256 is computed while the file streams to disk. The whole body is not loaded into memory a second time. The digest is written to the `content_sha256` column.

Without an `Idempotency-Key`, every upload is a new job. If the header is present:

- Key not found: new job.
- Key found and the hash is the same: the existing job is returned with **202**. The new file is not stored.
- Key found and the hash differs: **409**. The old job and the old file remain.

If the same key arrives in two requests at the same time, both may write their own file. The request that gets a unique violation on insert reads the hash of the winning row. If the hash is the same, it deletes its own file and returns the existing job. If the hash differs, it deletes its own file and returns 409. If the deletion fails, the orphan file scanner removes the file that has no job.

At startup and every hour, the scanner:

- Deletes `.partial` files older than 24 hours that have no job.
- Deletes `{jobId}.csv` files older than 1 hour that have no job. One hour is so that it does not delete the file of an upload still in progress.
- Marks a `Pending` or `Processing` job whose file is missing as `FILE_MISSING`, `retryable = false`.

202 is returned only after both the move and the insert are complete.

## 13. Retention and cleanup

Resume and retry read the file. For this reason the file is not deleted until the job is terminal and non-retryable.

Eligible for deletion:

- status `Completed`, `PartiallyCompleted`, or `Failed`
- `retryable = false`
- `file_deleted_at` empty
- `now > coalesce(completed_at, started_at) + FileRetentionDays`

`FileRetentionDays` defaults to **7** days. The period starts when the job finishes. For a retryable Failed job the period does not start. It starts when the attempts run out and `retryable` becomes false.

Deletion does not touch customer and error rows. After the file is gone, `file_deleted_at` is written. If a second replica tries to delete the same file, the deletion is ignored. The flag is set with `WHERE file_deleted_at IS NULL`.

Under disk pressure, the scanner starts from the oldest finish date among deletable files. A file needed for resume does not fall into this set.

The store is on a Docker volume (`data/imports`). Without a volume, a restart breaks both resume and the retention period.

## 14. Concurrency

Each job has its own stream, its own Npgsql connection, and its own batch transaction. Multiple API replicas can consume the same table.

The batch transaction writes the following together: winning customers, error rows, counters, and the extended lease. If one fails, all three are rolled back. A "customer written, counter not written" state cannot occur.

The cancel flag is read at the batch boundary. A rollback is not performed in the middle of an open transaction. That batch either stops entirely or finishes entirely.

## 15. API

Import:

- `POST /api/imports` — multipart CSV. After the permanent file and the Pending job, **202** `{ jobId, status }`. Optional `Idempotency-Key`.
- `GET /api/imports` — paginated list, with status and date filters.
- `GET /api/imports/{id}` — status, counters, approximate percentage, `failureCode`, `retryable`, `fileDeletedAt`. There is no store path and no `locked_by`.
- `POST /api/imports/{id}/cancel`
- `POST /api/imports/{id}/retry` — only if `retryable` and attempts remain. Otherwise 409.

Errors and reports:

- `GET /api/imports/{id}/errors` — paginated, at most 100. `recordNumber`, `lineNumber`, code, field, message, details.
- `GET /api/imports/{id}/errors/export` — writes the error CSV to the response stream. All errors are not loaded into memory. Columns: `RecordNumber`, `LineNumber`, `ErrorCode`, `FieldName`, `ErrorMessage`, `CustomerId`, `NationalId`.
- `GET /api/imports/{id}/error-summary` — count per code. A lightweight body for polling.
- `GET /api/imports/{id}/report` — duration, records/second, successes, errors, in-file duplicate count, database duplicate count, code distribution, whether the file has been deleted.
- `GET /api/reports/imports?from&to` — number of jobs in the range by status, total successes, total errors.

`error-summary` is for polling. `report` is the closing summary of a single file. The two give the same counters in different detail.

Customers:

- `GET /api/customers` — paginated. Filters: `importJobId`, `customerId`, `nationalId`. All are indexed. There is no email or phone filter.
- `GET /api/customers/{id}` — internal `bigint` identity. Fields, `importJobId`, `sourceRecordNumber`, `importedAt`. The national ID is not placed in the URL path, so that it does not needlessly land in access logs.

The page size upper limit is 100.

## 16. Error report

A report row carries the record number, physical line, code, field, description, and both identities if present. The raw CSV row is not stored. For an unrepairable row, the message may contain a raw fragment limited to 500 characters.

Job-level header and file errors are in `failure_code` / `failure_reason`.

Serilog does not write every record. It writes the job start, the range of each batch, successes, errors, duration, and the release of ownership.

The export leaves cells that Excel would read as formulas as text. If an exported value starts with `=`, `+`, `-`, or `@`, a single quote is prepended. This is so that no formula runs if the error CSV is opened in a spreadsheet.

## 17. Tests

Unit, without Docker:

- Validation rules and leading zeros staying as a string
- State transitions, especially the retry gate
- Greedy function: the loser not holding keys, cross `CustomerId` / `NationalId`, both origins combining in the same row, the primary code being in-file
- The resume counter being a record number

Integration, Testcontainers PostgreSQL 17:

- Two claims getting different jobs
- The same `NationalId` not being written twice
- In the second batch, a previous record of the same file being `DUPLICATE_IN_FILE`
- A record in an old job being `DUPLICATE_IN_DATABASE`
- An old worker, whose token is stale, being unable to commit an insert after takeover
- Resume not duplicating the counter after a batch rollback
- Retry returning 409 for a permanent error, and being able to return to Pending for a transient error
- A small CSV getting 202 through `WebApplicationFactory` and reaching a terminal state
- The error export streaming without collecting the whole list in memory

The performance test does not run in the default CI.

## 18. Docker

A multi-stage Dockerfile: build with the SDK, run with the aspnet runtime. In Compose, `postgres:17` with a healthcheck and `api`. The API starts after the database is healthy. The volumes are for PostgreSQL data and `data/imports`. The connection string and limits are in environment variables.

There is no separate worker image. A second Compose service can run the same image with only the worker role. `SKIP LOCKED` is ready for this.

## 19. Performance scenarios

To be measured: duration, records/second, working set, counters, unique customer count. The working set threshold is measured during implementation. This document contains no made-up MB limit.

- 1 million valid records, a single job. Memory must stay bounded by the batch.
- Some in-file duplicates within the first 5,000, some in later batches.
- A second file with keys that already exist in the database. The codes must be `DUPLICATE_IN_DATABASE`.
- A conflict in the same row both from this file and from an old customer.
- Two large files processed at the same time, with overlapping identities.
- Killing the process in the middle of a batch. The customer count must equal the committed successes.
- An old worker with an expired lease being unable to write while the new worker continues.
- A file without a header and an unrepairable CSV. The process must stay up and retry must be off.

The synthetic file is also generated by streaming.

## 20. Security

- The body upper limit is 256 MB by default. A request over the limit does not enter the queue.
- The extension must be `.csv`. The header is still validated.
- The stored name is a server-generated GUID. A client path is not used.
- SQL is parameterized. The COPY column list is fixed.
- Error text length is limited.
- The response contains no store path, connection string, or `locked_by`.
- An unexpected error is a 500 with a `traceId`. The stack trace does not go to the client.
- A job error does not bring down the process. The worker loop continues.
- JWT Bearer authentication validates issuer, audience, signing key, and token lifetime. Access tokens expire after 15 minutes.
- Password hashes use PBKDF2-SHA256 with 210,000 iterations and fixed-time comparison.
- Roles are Admin, Importer, and Reader. New import jobs store the authenticated username as `owner_id`; Importers can access only their own jobs, while Admin can access all jobs. Historical jobs with a null owner are Admin-only.
- Login is limited to 10 requests per minute per client IP; upload is limited to 5 requests per minute per authenticated username (or client IP fallback).
- Swagger is enabled only in Development. Production deployments must use HTTPS behind a trusted TLS-terminating proxy and configure known proxies.

## 21. Deliberately absent

- MediatR, Hangfire, an external queue, SignalR, Redis, an identity system, a React UI
- Loading the whole file into memory
- A single transaction of 1 million rows
- Keeping the identity set of the whole file in memory
- Selecting the winner with both C# and a SQL window
- Putting row validation errors into job retry
- A unique index on email or phone

## 22. Decisions corrected during review

The following points of the first plan that was examined have been changed in this document.

**The double window function was removed.** The `MIN(record_number)` rule "be the first row of both keys" also locked the other key of a losing row. The winner is now a single greedy function. The temp table is only the merge area for COPY.

**The next batch of the same file was not counted as a database duplicate.** In the first plan, every row dropped after `ON CONFLICT` became `DUPLICATE_IN_DATABASE`. The origin is now separated by `import_job_id`. `source_record_number` was added.

**`row_number` had two meanings.** It was replaced by `record_number` and `line_number`. Resume skips logical records.

**Every Failed job could be retried.** The retry gate became the `retryable` flag, the error class, and `attempt_count`. Row errors are outside this gate.

**Ownership was weak with `locked_by`.** `fencing_token` was added. The write transaction first locks the row with this token. Takeover cannot complete during an open transaction because of `SKIP LOCKED`. If the token condition does not hold, it is a rollback, not a commit.

**The order of file and job was ambiguous.** First atomic naming, then insert, with 202 last. An orphan file and missing-file scanner was added. An optional `Idempotency-Key` prevents a double job.

**Customer reading, error CSV, and period report were missing.** They were added to section 15.

**The file stayed forever.** For terminal and non-retryable jobs, the file is deleted after 7 days by default. The database rows stay.

## 23. Configuration defaults

- `Import:BatchSize` = 5000
- `Import:MaxConcurrentJobs` = 2
- `Import:LeaseSeconds` = 120
- `Import:HeartbeatSeconds` = 30
- `Import:BatchRetryCount` = 3
- `Import:MaxJobAttempts` = 3
- `Import:RetryCooldownSeconds` = 60
- `Import:MaxUploadBytes` = 268435456
- `Import:FileRetentionDays` = 7
- `Import:PartialFileMaxAgeHours` = 24
- `Import:OrphanFinalFileMaxAgeHours` = 1
- `Import:FileCleanupIntervalMinutes` = 60
- `Import:FileCleanupBatchSize` = 500
- `Import:StoragePath` = `data/imports`

## 24. Open decisions

The implementation can proceed treating these as the defaults. If they change as a product decision, the schema or the filters are affected.

1. Uniqueness holds on both identities. If only `NationalId` or only `CustomerId` is wanted, the other unique index is dropped. The greedy function reduces to a single set.
2. The `NationalId` format is 11 digits and the Turkish checksum is validated by `CustomerCsvRowValidator`. The storage type stays string.
3. When there is both an in-file and a database conflict, the primary code is in-file. If the primary code is wanted to be the database one, only the code selection order changes. `details` continues to carry both origins.
4. The file retention period is 7 days.
5. The customer list is not filtered by email and phone. If these filters are wanted, the relevant indexes are added separately. The bulk insert cost is then re-measured.
6. JWT authentication and role-based authorization are implemented; see the Security section above.

## 25. Technical risks that remain open

The following points were not closed with an assumption in this round.

1. If the re-read cannot see the row that owns the unique conflict, the record is written as `DUPLICATE_IN_DATABASE` and `conflictingJobId` stays empty. This document does not distinguish whether that is a real duplicate or a visibility gap.
2. If two jobs write `B/X` at the same time, the unique index drops one. The dropped side is a database duplicate. This is correct. However, if the error row and the counter update are split into separate transactions in the future, running the same batch a second time can produce duplicate error rows. The current rule is that the two are a single transaction.
3. The batch customer insert, the error insert, the counters, and `last_processed_record` advance in the same transaction. Because of this, a committed batch is not replayed; a batch that was not committed may be processed again during resume.
4. SHA-256 is a digest of the raw bytes. Line-ending conversion or re-saving changes the digest. If the same logical CSV arrives at the same key with a different byte sequence, the result is 409.
5. The `FOR UPDATE SKIP LOCKED` claim SQL is used by the worker. Lease renewal and the block on writes with an old fencing token are verified by PostgreSQL integration tests.
6. Binary COPY is applied to a temporary staging table in the worker's real batch write path. It is merged from staging with `INSERT ... ON CONFLICT DO NOTHING RETURNING`. A 1-million-row run was reported by the project owner as taking 12 minutes; host, CPU, and peak-memory measurements were not recorded. See `docs/PERFORMANCE.md`.


## 26. File retention and cleanup

Files are kept under the local `StoragePath`. The cleanup service is run by a separate hosted worker, by default once an hour, when `WorkerEnabled` is on. Database candidates and orphan checks are queried in groups of `FileCleanupBatchSize`; the file system scan does not load the whole file list into memory.

- Files of `Completed`, `PartiallyCompleted`, and non-retryable `Failed` jobs are deleted when their `CompletedAt` is older than the `FileRetentionDays` threshold.
- Files of retryable `Failed` jobs are kept; the source CSV is needed for automatic or manual retry.
- `.csv.partial` files older than `PartialFileMaxAgeHours` are deleted.
- `.csv` files older than `OrphanFinalFileMaxAgeHours` are deleted only when no matching job exists in the database.
- The retention query processes `FileCleanupBatchSize` jobs; orphan files are asked about in the database in groups of the same size. Later scans continue processing the remaining retention candidates.
- After a terminal job's file is deleted, `import_jobs.file_deleted_at` is marked. Deletion is idempotent: deleting a missing file is treated as a successful no-op.
- File deletion errors are logged; the relevant job is not marked and is retried in the next scan.

This approach keeps the job record longer than the file on the file system. As a result, status, error reports, and past import information remain accessible through the API after the file is deleted. Local disk storage requires a shared volume across multiple API replicas; local disks on different machines do not replace a common file store.