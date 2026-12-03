# Veritabanı

Şema EF Core yapılandırmasındadır: `src/YuiImport.Infrastructure/Persistence/Configurations`.

## customers

- `id` bigint identity, birincil anahtar
- `customer_id` varchar(64), unique
- `national_id` varchar(11), unique
- `import_job_id` uuid, `import_jobs` referansı
- `source_record_number` int

`national_id` ve `customer_id` ayrı unique indexlerdir. Aynı metin iki alanda birden durabilir. Biri diğerini çakıştırmaz.

## import_jobs

Kalıcı kuyruk bu tablodur.

- `status`: Pending, Processing, Completed, Failed, PartiallyCompleted
- `content_sha256`: ham dosya özeti
- `idempotency_key`: doluysa unique
- `fencing_token`, `lease_until`, `locked_by`
- `attempt_count`, `retryable`, `next_retry_at`
- `last_processed_record`

Claim indexi: `created_at` WHERE `status IN ('Pending','Processing')`.

Retry indexi: `next_retry_at` WHERE `status = 'Failed' AND retryable = true`.

## import_errors

- `record_number`: mantıksal CSV kaydı
- `line_number`: fiziksel satır
- `details` jsonb

Index: `(import_job_id, record_number)`.

## Henüz uygulanmayan SQL

`FOR UPDATE SKIP LOCKED` alma cümlesi `docs/architecture.md` içindedir. Worker bu cümleyi çalıştırmaz. Binary COPY de yazma yolunda değildir. Kazanan yazma, test edilen `INSERT ... ON CONFLICT DO NOTHING RETURNING` cümlesidir.
