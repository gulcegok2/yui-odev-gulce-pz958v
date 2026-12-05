# Performance

The 1-million-row measurement was not run in this round. No unmeasured numbers are given for memory or throughput.

## Implemented limits

- The CSV parser yields records through `IAsyncEnumerable`; the whole file is not loaded into memory.
- The default batch size is 5000 records (`Import:BatchSize`).
- The default number of concurrent jobs is 2 (`Import:MaxConcurrentJobs`).
- SHA-256 is computed while the upload streams to disk; no second `byte[]` copy of the body is held.
- For each batch, the worker runs a duplicate occupancy query and greedy planning.
- Winning records are transferred into a temporary staging table with Npgsql binary COPY. `INSERT ... ON CONFLICT DO NOTHING RETURNING` safely catches unique races.
- The batch customer insert, error rows, counters, and the resume record advance in a single transaction.

## Scenarios to measure

- 1 million valid records: throughput, working set, and GC pressure
- 1 million invalid records: cost of the error table and the CSV export
- A record of the same file from an earlier batch appearing in a later batch
- The `B/X` record not being lost in the `A/X` race
- Two large files processed at the same time
- Lease takeover, resume, and no double records after a process dies
- Difference between binary COPY into a temporary table and an array/unnest approach

Without real benchmark results measured, the performance target is not considered met.