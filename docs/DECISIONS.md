# Decisions and open risks

The detailed flow is in `docs/architecture.md`. This file summarizes the implemented behavior and the assumptions that remain open.

## Retained decisions

- Clean Architecture and a persistent queue backed by PostgreSQL.
- `NationalId` and `CustomerId` are separate unique sets. The same text in different fields does not create a conflict.
- Duplicate selection is greedy by record number. A losing row does not reserve its other key.
- The pre-query is only for planning candidates; the unique index is the final race check.
- The idempotency key is evaluated together with the SHA-256 digest of the raw file.
- Retry is enabled only for classified transient PostgreSQL/IO errors. Automatic and manual retry do not increase the attempt count.
- The .NET 8 (`net8.0`) target is kept because of SDK compatibility in the current development environment. Since .NET 8 support ends in November 2026, moving to .NET 10 is explicit technical debt.

## CSV contract

- UTF-8 (BOM supported), comma-separated CSV with a header row.
- Required headers: `Customer ID`, `First Name`, `Last Name`, `National ID`, `Email`, `Phone`, `Birth Date`, `Created Date`.
- Header matching normalizes case and punctuation/whitespace differences.
- `Birth Date` uses the format `yyyy-MM-dd`; `Created Date` must be ISO-8601 with a time zone.
- The parser yields records through `IAsyncEnumerable`; it does not load the whole file into memory.
- `NationalId` satisfies the 11-digit and checksum rules. `Email` and `Phone` are not duplicate keys.

## Implemented in code

- Streamed CSV upload, SHA-256, and idempotency check.
- PostgreSQL job claim, lease, heartbeat, fencing, retry, and cancellation through a background worker.
- Batch-level duplicate occupancy query and greedy winner plan.
- Winners are written into a temporary staging table with Npgsql binary COPY; `ON CONFLICT DO NOTHING RETURNING` is used during the merge.
- Customer writes, duplicate/validation error records, and progress counters are kept in the batch transaction.
- Error listing and filtered CSV export.
- JWT authentication with Admin, Importer, and Reader roles; owner-scoped import access; PBKDF2-SHA256 password verification; login/upload rate limits; and CSV formula-injection protection for exported error reports.
- Timed file retention, stale partial file cleanup, and orphan file cleanup.

## Runtime behavior

- `Import:WorkerEnabled` defaults to `false`; when running the API locally, `Import__WorkerEnabled=true` must be provided.
- Docker Compose enables the worker.
- The file cleanup worker follows the same setting.

## Open risks

1. Local 1-million-record API runs have been observed and are documented in `docs/PERFORMANCE.md`. A controlled benchmark with host, CPU, memory, GC, and PostgreSQL resource measurements remains outstanding.
2. Files are kept under the local `StoragePath`. If multiple API replicas will access the same files, a shared volume or common object storage is required.
3. SHA-256 is a digest of the raw bytes. Line-ending conversion or re-saving changes the idempotency hash.
4. JWT authentication, role-based authorization, import ownership, and login/upload rate limits are implemented. Manual API checks, including cross-Importer ownership isolation through the running API, are recorded in `docs/API.md` and `docs/VERIFICATION.md`. The verification covers the listed endpoints and does not claim exhaustive production or deployment testing.
5. There is no unique rule for `Email` and `Phone`; if the business rule differs, it must be decided separately.
6. .NET 8 support has ended. After SDK 10 and dependency compatibility are verified, `net10.0` should be targeted.