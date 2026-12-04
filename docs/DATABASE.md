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

## Batch yazma

Worker, geçerli batch kayıtlarını önce bağlantı-özel geçici staging tablosuna Npgsql binary COPY ile aktarır. Ardından `INSERT INTO customers ... ON CONFLICT DO NOTHING RETURNING source_record_number` ile müşterileri yazar.

Staging tablosu batch transaction'ı içinde oluşturulur ve commit/rollback sonunda kaldırılır. Unique indexler son yarış kontrolüdür. Yazılamayan kayıt numaraları duplicate coordinator tarafından aynı transaction içinde yeniden okunup sınıflandırılır; hata satırları ve import sayaçları da aynı transaction'da kaydedilir.
