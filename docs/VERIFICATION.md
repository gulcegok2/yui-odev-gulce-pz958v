# Manual API Verification

**Verification date:** 2026-12-06  
**Environment:** Local Docker Compose stack; ASP.NET Core API and PostgreSQL 17  
**Scope:** Authentication, authorization, idempotency, rate limits, and cross-user import ownership

This document records manual HTTP checks observed during local verification. It is not a substitute for the automated unit and integration test suites.

## Authentication and role checks

| Scenario | Expected | Observed |
|---|---:|---:|
| Unauthenticated `GET /api/imports` | 401 | 401 |
| Reader `GET /api/imports` | 403 | 403 |
| Admin `GET /api/imports` | 200 | 200 |

## Idempotency and rate limiting

| Scenario | Observed |
|---|---:|
| Same `Idempotency-Key` and same file content | Existing job returned with same `jobId` and `existing: true` |
| Same key with different file content | 409 Conflict |
| 11th login request in the rate-limit window | 429 Too Many Requests |
| 6th upload request in the rate-limit window | 429 Too Many Requests |

## Cross-user ownership isolation

Two distinct accounts with the `Importer` role were used. Importer A uploaded `samples/customer-10000.csv`; the API returned job ID `dc0208f3-c776-44ea-8f7f-6abac330ade0`. The import completed before the access checks were made.

### Job detail

| Request | Observed response |
|---|---:|
| Importer A: `GET /api/imports/{jobId}` | 200 OK |
| Importer B: `GET /api/imports/{jobId}` | 404 Not Found |

### Owner-scoped endpoints

The following requests were made using Importer B's token against Importer A's job:

| Endpoint | Observed response |
|---|---:|
| `GET /api/imports/{jobId}/progress` | 404 Not Found |
| `GET /api/imports/{jobId}/errors` | 404 Not Found |
| `GET /api/imports/{jobId}/errors/export` | 404 Not Found |
| `POST /api/imports/{jobId}/retry` | 404 Not Found |
| `POST /api/imports/{jobId}/cancel` | 404 Not Found |

### Import listing

| Request | Observed response | Observed content |
|---|---:|---|
| Importer A: `GET /api/imports` | 200 OK | `total: 7`; included the test job |
| Importer B: `GET /api/imports` | 200 OK | `items: []`, `total: 0`; did not expose Importer A's jobs |

The list endpoint correctly returns success for both authorized Importer accounts while filtering records by owner. The empty list for Importer B is the expected isolation behavior, not an authorization failure.

## Observed test import

For the test job, the detail response reported:

- `processedRecords`: 10,000
- `successCount`: 0
- `errorCount`: 0
- `duplicateCount`: 10,000
- `totalRecords`: 10,000

The sample file had already been imported in the same database, so this run was duplicate-only. This import outcome does not change the ownership test results.

## Result and limitations

The manual ownership checks passed for job detail, progress, errors, error export, retry, cancel, and list filtering. For non-owner access, the API returned 404 rather than revealing whether another user's job exists.

These observations cover the requests listed above only. They do not claim that every endpoint, automated test, production deployment configuration, or concurrency scenario has been independently verified.
