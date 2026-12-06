# Performance

## Observed 1-million-record API runs

The following measurements were taken from completed import-job timestamps returned by the local API on 2026-12-05. They are observed application runs, not a controlled or independently reproduced benchmark.

| Scenario | Processed records | Successes | Validation errors | Duplicates | Elapsed time | Approx. throughput |
|---|---:|---:|---:|---:|---:|---:|
| Unique records | 1,000,000 | 1,000,000 | 0 | 0 | 12 min 7 sec | 1,375 records/sec |
| Existing duplicates | 1,000,000 | 0 | 0 | 1,000,000 | 20 min 42 sec | 805 records/sec |
| Resumed/retried run | 1,000,000 | 880,000 | 0 | 120,000 | 23 min 33 sec | 708 records/sec |

The resumed/retried job reported `attemptCount = 2`. The elapsed time is calculated from the job's `startedAt` and `completedAt` timestamps; it is not a wall-clock measurement of the entire test session.

The test environment's host CPU/RAM/OS, Docker resource limits, peak memory, CPU utilization, PostgreSQL CPU/memory/I/O, and GC metrics were not recorded. These results therefore describe observed end-to-end job durations only. They must not be used to claim bounded memory usage, CPU efficiency, or comparative performance across machines.

## Verification scope

The manual API checks recorded in `docs/API.md` also verified authentication/authorization responses, idempotency behavior, and the configured login/upload rate limits. They are separate from the performance runs and from automated xUnit test results.

## Implemented limits and processing approach

- CSV parsing uses `IAsyncEnumerable`; the complete file is not loaded into memory.
- Default batch size: 5,000 records (`Import:BatchSize`).
- Default concurrent jobs: 2 (`Import:MaxConcurrentJobs`).
- Upload SHA-256 is computed while streaming to disk.
- Batch inserts use PostgreSQL Npgsql binary COPY into a temporary staging table, followed by conflict-safe insertion.
- The batch customer insert, error rows, counters, and resume position commit in one transaction.

## Reproducible measurement procedure

Run each scenario on an otherwise idle machine and record the exact environment before testing:

1. Generate a file with `python scripts/generate_sample_csv.py --count 1000000 --output data/customers-1000000-benchmark.csv --start-index 5000000`.
2. Record CPU model/core count, installed RAM, OS, Docker version, PostgreSQL image, and Compose resource limits.
3. Record `docker stats --no-stream` immediately before and during the run; use a time-series sampler for peak CPU and memory rather than a single snapshot.
4. Upload the file and record UTC start/end timestamps and the job progress response.
5. Record PostgreSQL container CPU, memory, and disk I/O separately from the API container.
6. Repeat with 100,000 and 500,000 rows, then two concurrent 1,000,000-row jobs.
7. Repeat with controlled invalid/duplicate datasets and compare elapsed time.

Do not compare timings across machines or Docker resource limits as if they were equivalent. Store raw measurements with this document.

## Additional scenarios

- 1 million valid records: throughput, working set, and GC pressure.
- 1 million invalid records: error-table write and export cost.
- Two large files processed concurrently.
- Lease takeover, resume, and no double writes after process interruption.
