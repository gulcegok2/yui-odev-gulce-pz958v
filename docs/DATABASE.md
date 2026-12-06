# Database

The schema lives in the EF Core configuration: `src/YuiImport.Infrastructure/Persistence/Configurations`.

## customers

- `id` bigint identity, primary key
- `customer_id` varchar(64), unique
- `national_id` varchar(11), unique
- `import_job_id` uuid, references `import_jobs`
- `source_record_number` int

`national_id` and `customer_id` are separate unique indexes. The same text can appear in both fields; neither conflicts with the other.

## import_jobs

This table is the persistent queue.

- `status`: Pending, Processing, Completed, Failed, PartiallyCompleted
- `content_sha256`: digest of the raw file
- `idempotency_key`: unique when set
- `fencing_token`, `lease_until`, `locked_by`
- `attempt_count`, `retryable`, `next_retry_at`
- `last_processed_record`
- `processed_records`, `success_count`, `error_count`, `duplicate_count` counters. `error_count` tracks validation errors; `duplicate_count` tracks in-file/database duplicates separately.

Claim index: `created_at` WHERE `status IN ('Pending','Processing')`.

Retry index: `next_retry_at` WHERE `status = 'Failed' AND retryable = true`.

## import_errors

- `record_number`: logical CSV record
- `line_number`: physical line
- `details` jsonb

Index: `(import_job_id, record_number)`.

## Batch writing

The worker first transfers the valid batch records into a connection-specific temporary staging table using Npgsql binary COPY. It then writes the customers with `INSERT INTO customers ... ON CONFLICT DO NOTHING RETURNING source_record_number`.

## Import ownership security migration

`import_jobs.owner_id` stores the authenticated username that created a new job. It is nullable only for backward compatibility with historical jobs created before the ownership migration; those jobs are visible only to Admin. An index on `(owner_id, created_at)` supports owner-scoped import history.
