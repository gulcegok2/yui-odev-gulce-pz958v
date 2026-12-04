# Kararlar ve kapanmayan riskler

Ayrıntılı akış `docs/architecture.md` dosyasındadır. Bu dosya, uygulanan davranışı ve açık kalan varsayımları özetler.

## Korunan kararlar

- Clean Architecture ve PostgreSQL tabanlı kalıcı kuyruk.
- `NationalId` ile `CustomerId` ayrı unique kümelerdir. Aynı metin farklı alanlarda çakışma oluşturmaz.
- Duplicate seçimi kayıt numarasına göre açgözlüdür. Kaybeden satır, diğer anahtarını rezerve etmez.
- Ön sorgu yalnızca adayları planlamak içindir; unique index nihai yarış kontrolüdür.
- Idempotency anahtarı ham dosyanın SHA-256 özetiyle birlikte değerlendirilir.
- Retry yalnızca sınıflandırılmış geçici PostgreSQL/IO hatalarında açıktır. Otomatik ve manuel retry deneme sayısını artırmaz.
- .NET 8 (`net8.0`) hedefi, mevcut geliştirme ortamındaki SDK uyumluluğu nedeniyle korunmuştur. .NET 8 destek süresi Kasım 2026'da sona erdiği için .NET 10'a geçiş açık teknik borçtur.

## CSV sözleşmesi

- UTF-8 (BOM destekli), virgülle ayrılmış ve başlık satırlı CSV.
- Zorunlu başlıklar: `Customer ID`, `First Name`, `Last Name`, `National ID`, `Email`, `Phone`, `Birth Date`, `Created Date`.
- Başlık eşleştirmesi büyük/küçük harf ve noktalama/boşluk farklarını normalize eder.
- `Birth Date` biçimi `yyyy-MM-dd`; `Created Date` saat dilimi içeren ISO-8601 olmalıdır.
- Parser `IAsyncEnumerable` ile kayıt üretir; tüm dosyayı belleğe almaz.
- `NationalId` 11 rakam ve checksum kurallarını sağlar. `Email` ve `Phone` duplicate anahtarı değildir.

## Kodda olan

- Akışlı CSV upload, SHA-256 ve idempotency kontrolü.
- Background worker ile PostgreSQL job claim, lease, heartbeat, fencing, retry ve cancellation.
- Batch seviyesinde duplicate occupancy sorgusu ve açgözlü kazanan planı.
- Kazananların Npgsql binary COPY ile geçici staging tablosuna yazılması; merge sırasında `ON CONFLICT DO NOTHING RETURNING` kullanılması.
- Müşteri yazımı, duplicate/validation hata kayıtları ve progress sayaçlarının batch transaction'ında tutulması.
- Hata listeleme ve filtreli CSV export.
- Süreli dosya retention, stale partial ve orphan dosya temizliği.

## Çalıştırma davranışı

- `Import:WorkerEnabled` varsayılan olarak `false`'tur; yerel API çalıştırırken `Import__WorkerEnabled=true` verilmelidir.
- Docker Compose worker'ı etkinleştirir.
- Dosya temizleme worker'ı da aynı ayarı izler.

## Kapanmayan riskler

1. 1 milyon kayıtlık throughput, bellek ve GC benchmark'ı henüz çalıştırılmadı.
2. Dosyalar yerel `StoragePath` üzerinde tutulur. Birden fazla API replikası aynı dosyalara erişecekse paylaşımlı volume veya ortak object storage gerekir.
3. SHA-256 ham bayt özeti kullanır. Satır sonu dönüşümü veya yeniden kaydetme idempotency hash'ini değiştirir.
4. Kimlik doğrulama bu uygulama kapsamına eklenmedi.
5. `Email` ve `Phone` için unique kuralı yoktur; iş kuralı farklıysa ayrıca kararlaştırılmalıdır.
6. .NET 8 destek süresi sona ermiştir. SDK 10 ve bağımlılık uyumluluğu doğrulandıktan sonra `net10.0` hedeflenmelidir.
