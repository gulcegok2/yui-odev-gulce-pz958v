# YUI Teknoloji — Yüksek Hacimli CSV Aktarım Mimarisi

Bu belge, değerlendirme ödevinin mimari kararıdır. Uygulama kodu, solution, paket ve migration bu belgenin kapsamında değildir.

Tasarım hedefi **.NET 10 LTS** ve **PostgreSQL 17** idi. Bu makinede kurulu SDK yalnızca **8.0.403** olduğu için solution **net8.0** hedefler. Davranış kararı değişmez. SDK 10 kurulunca hedef çerçeve yükseltilir. .NET 8’in destek penceresi Kasım 2026’da kapanmıştır. Bu, açık bir ortam riskidir.

Teknolojiler: ASP.NET Core Web API, C#, EF Core, PostgreSQL, Npgsql, CsvHelper, FluentValidation, Serilog, Swagger, `BackgroundService`, xUnit, Testcontainers, Docker Compose.

MediatR, Hangfire, RabbitMQ, Redis ve SignalR kullanılmaz. Kuyruk `import_jobs` tablosudur. Worker, API ile aynı süreçtedir.

## 1. Katmanlar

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

- **Domain:** `Customer`, `ImportJob`, `ImportError`, durumlar, hata kodları, durum geçişleri ve duplicate kazanan fonksiyonu. EF, CSV ve HTTP bilmez. Kazanan seçimi burada saf fonksiyon olarak durur. Böylece 5.000 satırlık bir batch veritabanı olmadan test edilir.
- **Application:** yükleme, iptal, retry, müşteri sorguları, raporlar ve dosya temizliği use-case’leri. `IImportJobStore`, `ICustomerBulkWriter`, `IImportFileStore`, `ICsvRecordStream` arayüzleri. FluentValidation satır kuralları bu katmandadır.
- **Infrastructure:** EF Core eşlemesi ve migration, Npgsql binary COPY, `FOR UPDATE SKIP LOCKED`, diskteki dosya, `BackgroundService`, temizlik taraması.
- **Api:** controller, Swagger, Serilog, gövde boyutu limiti, DI.

EF Core job oluşturma, listeleme, müşteri sorguları, hata sayfalama ve migration içindir. Claim, COPY, merge ve batch commit ham Npgsql kullanır. Change tracker 1 milyon satırda hem bellek hem hız için uygun değildir. COPY ve `SKIP LOCKED` EF’nin yazma API’sine bırakılmaz.

## 2. Solution düzeni

```
YuiImport.sln
src/YuiImport.Domain
src/YuiImport.Application
src/YuiImport.Infrastructure
src/YuiImport.Api
tests/YuiImport.UnitTests
tests/YuiImport.IntegrationTests
docs/architecture.md
Dockerfile
docker-compose.yml
```

Domain başka projeye bakmaz. Application yalnızca Domain’e bakar. Infrastructure, Application ve Domain’e bakar. Api, Application ve Infrastructure’a bakar.

## 3. Varsayımlar

Brifte açık olmayan kurallar:

- Kabul edilen müşteri hem `NationalId` hem `CustomerId` ile tektir. Alanlardan biri dolu bir müşteriyle çakışırsa satır duplicate’tir.
- Aynı dosyada kazanan, aşağıdaki açgözlü algoritmayla belirlenir. Daha küçük kayıt numarası, her iki anahtarı da hâlâ boşsa kazanır. Kaybeden satır anahtar tutmaz.
- `NationalId` 11 haneli rakam dizisidir ve string saklanır. Baştaki sıfır korunur. TC kimlik checksum’u uygulanmaz.
- `Phone` ve `Email` tekillik anahtarı değildir. `Phone` string saklanır.
- Kimlik doğrulama bu aşamada yoktur.
- Arayüz bu aşamada yoktur.

Bu dört maddenin ilk ikisi şema ve hata kodunu değiştirir. İncelemede daraltılırsa algoritmanın dış kabuğu aynı kalır, unique index ve çakışma alanı azalır.

## 4. Tablolar

Kalıcı tablolar: `customers`, `import_jobs`, `import_errors`. Batch’lik ara veri kalıcı tabloda tutulmaz.

### customers

- `id bigint` identity, birincil anahtar
- `customer_id varchar(64)` NOT NULL, unique
- `first_name varchar(100)` NOT NULL
- `last_name varchar(100)` NOT NULL
- `national_id varchar(11)` NOT NULL, unique
- `email varchar(254)` NOT NULL
- `phone varchar(20)` NOT NULL
- `birth_date date` NOT NULL
- `created_date timestamptz` NOT NULL
- `import_job_id uuid` NOT NULL, `import_jobs` referansı
- `source_record_number int` NOT NULL
- `imported_at timestamptz` NOT NULL

`source_record_number`, bu müşteriyi yazan CSV kaydıdır. Aynı dosyanın sonraki batch’i çakışınca “veritabanında vardı” ile “bu dosyanın önceki kaydıydı” ayrımı `import_job_id` ile yapılır. Çakışan dosya içi kaydın numarası da bu sütundan okunur. Ayrı bir “görülen anahtarlar” tablosu açılmaz. 1 milyon anahtarı bellekte tutmamak için kaynak zaten bu tablodur.

Indexler:

- `customer_id` ve `national_id` unique indexleri duplicate’in son kapısıdır.
- `import_job_id` indexi, bir dosyadan gelen müşterileri listelemek içindir.

E-posta ve telefon için index yoktur. Liste filtreleri de bu iki alanı kullanmaz. Yazma yoluna, brifin istemediği bir tekillik için index eklenmez.

### import_jobs

- `id uuid` birincil anahtar
- `original_file_name text` — yalnızca gösterim, yolu belirlemez
- `stored_file_name text` — `{jobId}.csv`
- `idempotency_key varchar(128)` NULL, unique
- `content_sha256 char(64)` NOT NULL — yüklenen dosyanın ham baytlarının SHA-256 değeri
- `status varchar(32)`
- `processed_records`, `success_count`, `error_count`, `last_processed_record` bigint, varsayılan 0
- `total_records` bigint NULL — dosya bitince yazılır
- `batch_size int`
- `created_at`, `started_at`, `completed_at`
- `locked_by text` NULL
- `fencing_token bigint` NOT NULL, varsayılan 0
- `lease_until timestamptz` NULL
- `attempt_count int` NOT NULL, varsayılan 0
- `cancel_requested boolean` NOT NULL, varsayılan false
- `failure_code varchar(64)` NULL
- `failure_reason text` NULL
- `retryable boolean` NOT NULL, varsayılan false
- `next_retry_at timestamptz` NULL
- `file_deleted_at timestamptz` NULL

Indexler:

- Claim için kısmi index: `(created_at)` WHERE `status IN ('Pending','Processing')`
- Rapor için `(created_at)`
- Otomatik yeniden deneme için kısmi index: `(next_retry_at)` WHERE `status = 'Failed' AND retryable = true`

`fencing_token` yalnızca job her alındığında bir artar. Heartbeat ve başarılı batch bu sayacı artırmaz. Eski worker’ın elindeki token, devralmadan sonra geçersiz kalır.

### import_errors

- `id bigint` identity, birincil anahtar
- `import_job_id uuid` NOT NULL, job silinirse cascade
- `record_number int` NULL
- `line_number int` NULL
- `error_code varchar(64)` NOT NULL
- `field_name varchar(64)` NULL
- `error_message text` NOT NULL
- `customer_id varchar(64)` NULL
- `national_id varchar(32)` NULL
- `details jsonb` NULL

Index: `(import_job_id, record_number)`.

Bir CSV kaydı için tek hata satırı yazılır. Birden fazla alan veya birden fazla çakışma `details` içindedir. 1 milyon hatalı kayıtta satır başına çoklu insert tabloyu gereksiz büyütür.

`details` çakışma öğesi: `code`, `field`, `origin` (`in_file` veya `database`), varsa `conflictingRecordNumber`, varsa `conflictingJobId`.

CSV içeriği `bytea` olarak yazılmaz. Dosya diskte durur.

## 5. Kayıt numarası ve fiziksel satır

İki numara bilinçli olarak ayrıdır.

- **Fiziksel satır (`line_number`):** dosyadaki yeni satır sayacı, 1 tabanlıdır. Başlık satırı 1’dir.
- **CSV kaydı (`record_number`):** CsvHelper’ın mantıksal kaydıdır. Başlık kayıt 1’dir. İlk müşteri kayıt 2’dir. Tırnak içindeki alan yeni satır içeriyorsa bir kayıt birden fazla fiziksel satıra yayılır.

Duplicate sırası, resume ve hata raporu **kayıt numarasını** kullanır. Fiziksel satıra göre atlamak, çok satırlı alanda bir sonraki müşteriyi yarım kayıttan başlatır. Resume, dosyayı baştan stream edip `last_processed_record` kadar **kaydı** atlar. Bayt ofsetine zıplanmaz. CSV’de kayıt hizalı bir seek yoktur.

Ayrıştırılamayan ve okuyucunun bir sonraki kayda geçemediği bozulmada `record_number` boş kalabilir, `line_number` dolu yazılır, kod `MALFORMED_ROW` olur. Okuyucu yeniden senkron olamıyorsa job `CSV_UNRECOVERABLE` ile kalıcı Failed olur. Aynı yerden tekrar denemek döngüye girer. Bu hata yeniden denenebilir değildir.

`last_processed_record`, başarıyla sonuçlandırılmış son veri kaydıdır. Sonuç, kabul veya satır hatası olabilir. Sayaç, müşteri insert’i ve hata insert’i ile aynı transaction’da ilerler.

## 6. Job yaşam döngüsü

```mermaid
stateDiagram-v2
  [*] --> Pending
  Pending --> Processing: claim
  Processing --> Completed: dosyaBitti ve errorCountSifir
  Processing --> PartiallyCompleted: dosyaBitti ve errorCountBuyukSifir
  Processing --> Failed: kaliciDosyaVeyaBaslikHatasi
  Processing --> Failed: denemeHakkiBitenGeciciHata
  Processing --> Failed: iptal ve hicBatchYok
  Processing --> PartiallyCompleted: iptal ve enAzBirBatchCommit
  Failed --> Pending: yalnizcaRetryableVeHakVarsa
```

- **Completed:** dosya sonuna kadar okundu ve `error_count = 0`. Yalnızca başlık varsa da Completed’dır. Sayaçlar sıfırdır.
- **PartiallyCompleted:** dosya sonuna kadar okundu ve en az bir satır hatası vardır. Hiç kayıt kabul edilmese de sonuç budur. Doğrulama ve duplicate, sistem arızası değildir.
- **Failed:** başlık uyuşmazlığı, kayıp dosya, onarılamaz CSV, deneme hakkı biten geçici hata, veya hiç batch commit edilmeden iptal.
- Lease’i dolmuş `Processing` iş, status değiştirilmeden yeniden alınabilir. `last_processed_record` ve sayaçlar korunur. Token ve `attempt_count` claim sırasında bir artar.
- Geçici DB/IO hataları `retryable = true` ve `next_retry_at` ile Failed olur. Worker, zamanı gelen retry işini doğrudan claim eder. Bekleme süresi `RetryCooldownSeconds` tabanlı üstel geri çekilme uygular. Deneme hakkı bittiğinde retry kapatılır. Kalıcı hatalar retry edilmez.
- Lease süresi dolan işin `attempt_count` değeri üst sınıra ulaşmışsa yeni worker'a verilmez; `MAX_ATTEMPTS_EXCEEDED` ile kalıcı Failed yapılır.
- Worker, `HeartbeatSeconds` aralığında ayrı bir DI scope üzerinden lease yeniler. Yenileme başarısızsa mevcut işleme iptal edilir; fencing token eski worker'ın durum yazmasını engeller.

İptal listede ayrı bir status değildir. Commit edilmiş batch varsa PartiallyCompleted, yoksa Failed yazılır. `failure_code = CANCELLED`, `retryable = false`.

## 7. CSV okuma

1. İstek gövdesi diske akıtılır. Tüm dosya `byte[]` yapılmaz.
2. Dosya kalıcı adına geçtikten sonra job `Pending` yazılır. Ayrıntı 12. bölümde.
3. Worker dosyayı UTF-8 açar. BOM kabul edilir.
4. Başlıklar `Customer ID`, `First Name`, `Last Name`, `National ID`, `Email`, `Phone`, `Birth Date`, `Created Date` alanlarını karşılamalıdır. Büyük/küçük harf ve boşluk/noktalama farkları normalize edilir; eksik veya normalize edilmiş mükerrer başlık reddedilir.
5. Kayıtlar lazy okunur. Tüm dosya listeye alınmaz.
6. Alanlar trim edilir. `NationalId` ve `Phone` sayıya çevrilmez.
7. `Birth Date` kesin `yyyy-MM-dd`; `Created Date` saat dilimi içeren ISO-8601 timestamp olmalıdır. `BirthDate` takvim günüdür. `CreatedDate` `timestamptz` olarak saklanır.

Sıra: ayrıştırma, FluentValidation, duplicate. Geçersiz satır duplicate adayına girmez.

Satır hata kodları: `MALFORMED_ROW`, `VALIDATION_FAILED`, `DUPLICATE_IN_FILE`, `DUPLICATE_IN_DATABASE`.

Job hata kodları: `INVALID_HEADER`, `FILE_MISSING`, `CSV_UNRECOVERABLE`, `TRANSIENT_DATABASE`, `TRANSIENT_IO`, `CANCELLED`.

Doğrulama: zorunlu alan, uzunluk, e-posta biçimi, T.C. kimlik numarasının 11 hane/ilk hane/checksum kuralları, `Phone` için trim sonrası isteğe bağlı tek `+` ve 10–15 rakam. Gelecek doğum tarihi ve desteklenmeyen tarih biçimleri reddedilir. Birden fazla alan hatası tek satırda `VALIDATION_FAILED` olur, ayrıntı `details` içindedir. Mantıksal kayıt numaralandırmasında başlık 1, ilk veri kaydı 2'dir; fiziksel satır numarası ayrıca taşınır.

Yüzde için ikinci tam okuma yapılmaz. Yaklaşık ilerleme okunan bayt / dosya boyutudur. Kesin olan sayaçlar `processed_records`, `success_count` ve `error_count` değerleridir. `total_records` dosya bitince yazılır.

## 8. Batch ve bellek

Varsayılan batch **5000** kayıttır (`Import:BatchSize`). Eşzamanlı job sayısı varsayılan **2** (`Import:MaxConcurrentJobs`).

Bir batch’te tutulan bellek o batch ile sınırlıdır. Tüm dosyanın kimlik kümesi tutulmaz. Önceki batch’lerde kabul edilen anahtarlar `customers` içindedir. Sonraki batch yalnızca kendi anahtarlarını sorgular.

Sıcak yol:

1. En fazla 5.000 kayıt oku.
2. Doğrulama hatalarını bellekteki hata listesine ayır.
3. Kalan anahtarlar için `customers` sorgusu çalıştır: `national_id = ANY(...) OR customer_id = ANY(...)`. Dönen satırda `import_job_id` ve `source_record_number` vardır.
4. Açgözlü kazanan fonksiyonunu çalıştır.
5. Transaction aç. Job satırını fencing token ile kilitle. Sahip değilsen hiçbir yazma yapma.
6. Kazananları, job bağlantısında açık duran temp tabloya binary COPY ile yaz.
7. `INSERT INTO customers ... ON CONFLICT DO NOTHING RETURNING`.
8. Yarış nedeniyle dönmeyen kazananları aynı transaction içinde tekrar oku ve hata olarak sınıfla.
9. Hataları `import_errors` tablosuna yaz.
10. Sayaçları ve `lease_until` değerini aynı transaction’da, token hâlâ bizdeyse güncelle.
11. Koşul tutmazsa rollback. Tutarsa commit.

Dosya boyunca tek transaction açılmaz. 1 milyon satırlık tek transaction çöküşte tüm işi geri alır ve WAL’ı şişirir. Satır başına transaction da bu hacimde çok yavaştır.

Temp tablo kazanan seçmez. Seçim 4. adımda bitmiştir. Temp tablo, unique ihlalinin binary COPY’yi tüm batch için düşürmemesi içindir. COPY doğrudan `customers` tablosuna yapılırsa tek çakışma komutun tamamını başarısız eder. `ON CONFLICT` yalnızca `INSERT` tarafında vardır. PostgreSQL tek `ON CONFLICT` hedefinde iki unique index’i ayrı ayrı adlandıramaz. Hedef belirtilmeyen `DO NOTHING` ikisini de yakalar.

Npgsql havuzu, bağlantı iade edilince temp tabloyu düşürür. Batch bağlantısı job bitene kadar havuza dönmez. Heartbeat ve claim ayrı kısa bağlantılardadır.

## 9. Duplicate algoritması

Üç kaynak karıştırılmaz.

| Köken | Anlam | Kod |
| --- | --- | --- |
| Bu batch veya bu job’ın daha önce kabul ettiği kayıt | Aynı dosya | `DUPLICATE_IN_FILE` |
| Başka bir job’ın daha önce yazdığı müşteri | Veritabanında vardı | `DUPLICATE_IN_DATABASE` |
| Commit anında başka bir worker’ın yeni yazdığı müşteri | Yarış | `DUPLICATE_IN_DATABASE` |

Aynı dosyanın 2. batch’i, 1. batch’in yazdığı satırı “veritabanında önceden vardı” diye işaretlemez. Eşleşen `customers.import_job_id` bu job ise köken dosya içidir ve `source_record_number` rapora konur.

### Açgözlü kazanan

Girdi, kayıt numarasına göre artan geçerli satırlar ve veritabanından gelen dolu anahtarlardır. Dolu anahtarın üzerinde köken bilgisi vardır.

Her satır için, sırayla:

1. `NationalId` dolu kümedeyse çakışma ekle.
2. `CustomerId` dolu kümedeyse çakışma ekle.
3. Çakışma yoksa satır kazanır. İki anahtar da bu kaydın numarası ve bu job ile kümeye girer.
4. Çakışma varsa satır kaybeder. Anahtarları kümeye girmez.

Kaybedenin anahtar tutmaması deterministik sonucu değiştiren kuraldır. Aksi halde kaybeden bir `CustomerId`, onunla aslında çakışmayan sonraki bir `NationalId` çiftini de düşürür.

Örnek, aynı batch:

- Kayıt 10: `A / X` kazanır. `A` ve `X` dolar.
- Kayıt 20: `A / Y` kaybeder. Yalnızca `A` çakışır. `Y` dolmaz.
- Kayıt 30: `B / Y` kazanır. İki anahtar da boştur.

Çift `MIN(record_number)` penceresi kayıt 30’u düşürürdü. `Y` için ilk görülen kayıt 20 olduğu için “her iki anahtarın da ilk satırı ol” şartı tutmaz. O kural kullanılmaz. Kazananı SQL penceresi ikinci kez seçmez. Aksi halde iki algoritma aynı batch’te farklı kazanan üretir.

İkinci örnek, veritabanında `A` başka bir job’da kayıtlı:

- Kayıt 10: `A / X` kaybeder, kod `DUPLICATE_IN_DATABASE`, alan `NationalId`. `X` dolmaz.
- Kayıt 20: `C / X` kazanır.

Üçüncü örnek, bu job’ın önceki batch’i `A / X` yazmış, veritabanında başka job’dan `Y` var:

- Kayıt 90: `A / Y`
- Ayrıntıda iki çakışma vardır: `NationalId` dosya içi (önceki kayıt numarasıyla), `CustomerId` veritabanı.
- Birincil kod `DUPLICATE_IN_FILE` olur.

Birincil kod, dosya içi çakışma varsa odur. İki köken birden varsa veritabanı çakışması `details` içinde durur, kaybolmaz. Dosya içi köken, bu import’un kendi verisindeki tekrarı gösterdiği için birincil seçilir. Operatör raporda her iki kökeni de görür.

Dördüncü örnek, iki kazananla çapraz çakışma:

- Kayıt 10: `A / X` kazanır.
- Kayıt 20: `B / Y` kazanır.
- Kayıt 30: `A / Y` kaybeder. `details` iki `DUPLICATE_IN_FILE` içerir. `field` sırasıyla `NationalId` ve `CustomerId` olur. Birincil `field_name`, kayıt numarası küçük olan kazananın alanıdır. Burada `NationalId`.

Fonksiyon aynı girdide her zaman aynı kazanan kümesini üretir. Sıra kayıt numarasıdır. Eşit kayıt numarası yoktur. Okuyucu numarayı art arda verir.

### Batch’ler arası dosya içi duplicate

Batch 1 kayıt 2’yi yazdıktan sonra commit olur: `import_job_id = J`, `source_record_number = 2`, `national_id = A`.

Batch 2 kayıt 5002, yine `A`:

- Sorgu bu müşteriyi getirir.
- `import_job_id` bu job olduğu için kod `DUPLICATE_IN_FILE` olur.
- `conflictingRecordNumber = 2` yazılır.
- Kayıt 5002 insert edilmez.

Restart sonrası bellek kümesi boştur. Kayıt 2 zaten commit edildiği için aynı sorgu aynı sınıflandırmayı üretir. Sonuç restart’a bağlı değildir.

### Önceden veritabanında olan duplicate

Eşleşen satırın `import_job_id` değeri bu job değilse kod `DUPLICATE_IN_DATABASE` olur. `conflictingJobId` yazılır. Karşı tarafın `source_record_number` değeri başka dosyaya aittir. Bu dosyanın kayıt numarası gibi gösterilmez.

### İki kimlik kümesi birbirine karışmaz

`NationalId` ve `CustomerId` ayrı sözlüklerdir. Karşılaştırma ordinal ve büyük/küçük harf duyarlıdır. Bir kümedeki metin diğer kümede aranmaz.

Bu yüzden `NationalId = "X"` ile `CustomerId = "X"` çakışma değildir. Aynı batch’te `(NationalId=X, CustomerId=1)` ve `(NationalId=1, CustomerId=X)` ikisi de kazanabilir. Tek bir satırda iki alanın değeri aynı olsa bile satır kendisiyle çakışmaz.

### Ön sorgu ile yazma arasındaki yarış

Ön sorgu, transaction dışında çalışırsa bayat bir görüntü verir. Bu görüntü eleme kaynağı değildir. Kayıtları kalıcı olarak düşüren plan, yazma transaction’ının içinde, her denemede yeniden okunan dolu anahtarlarla kurulur.

`A/X` ve `B/X` örneği:

- Job 1 batch’i: kayıt 10 `A/X`, kayıt 20 `B/X`.
- Transaction dışındaki ön sorgu ikisini de boş görür. Açgözlü plan kayıt 10’u kazanan yapar ve `X`’i tutar. Kayıt 20’yi dosya içi duplicate sayar.
- Bu plan uygulanmaz. Yazma transaction’ında, insert’ten hemen önce başka bir job `NationalId=A`, `CustomerId=Q` satırını commit etmiştir.
- İlk insert denemesi kayıt 10’u `ON CONFLICT DO NOTHING` ile yazamaz.
- Kayıt 10’un tuttuğu `X` serbest bırakılır. Kayıt 20, bayat plan yüzünden elenmiş sayılmaz.
- Aynı transaction anahtarları yeniden okur. `A` başka job’dadır, `X` boştur.
- Yeni plan: kayıt 10 `DUPLICATE_IN_DATABASE` (`NationalId`). `X` dolmaz. Kayıt 20 kazanır ve yazılır.

Döngü, yazma transaction’ının içindedir. Bir turda en az bir kazanan yazılırsa tur sürer. Hiç kazanan yazılmazsa güncel planın kaybedenleri kesindir. Aynı kayıtlar yeniden kazanan görünür ve ikinci turda da hiçbiri yazılmazsa döngü kesilir. Bu kayıtlar `DUPLICATE_IN_DATABASE` olur. Çakışan satır yeniden okunamadıysa `conflictingJobId` boş kalır. Bu durum başarı sayılmaz.

Isolation `READ COMMITTED` kalır. Son kapı unique index’tir. Kazanan seçimi SQL penceresine bırakılmaz.

## 10. Worker, lease ve sahiplik

Kuyruk tablodur. Bellek içi kanal kaynak değildir. Süreç açılışında `Pending` işler ve lease’i dolmuş `Processing` işler durur.

`locked_by` teşhistir. Yetki `fencing_token` değerindedir. Worker kimliği süreç başlangıcında `{makine}:{pid}:{guid}` olarak üretilir. Sabit bir makine adı kullanılmaz. Restart aynı adı taşısaydı, token olmadan eski sahip gibi commit edebilirdi.

### Alma

Kısa transaction:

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

`SKIP LOCKED`, satırı o an batch transaction’ında tutan worker’ı atlar. Lease dolmuş olsa bile, açık batch transaction’ı olan iş devralınamaz. O worker commit ederken hâlâ meşru sahiptir. Devralma, ancak iş iki batch arasında kilit tutmuyorken ve lease dolmuşken olur.

Varsayılan lease 120 saniye. Batch commit’i lease’i yeniler. Batch’ler arasında, ayrı bağlantıda heartbeat de yeniler: `UPDATE ... WHERE id = @id AND fencing_token = @token`. Heartbeat batch transaction’ının içinde çalışmaz. Aksi halde kendi `FOR UPDATE` kilidini bekler.

Token heartbeat’te artmaz.

### Eski worker’ın commit’i

Yasak olan durum: B işi devraldıktan sonra A’nın yazmayı commit etmesi.

Bunu kapatan sıra:

1. A batch transaction’ına yazmadan önce job satırını kilitler: `WHERE id = @id AND fencing_token = @token AND locked_by = @workerId AND lease_until > NOW() FOR UPDATE`.
2. Satır yoksa A rollback yapar ve bu job’ın döngüsünden çıkar. Insert başlamaz.
3. A bu kilidi commit’e kadar tutar. B’nin `SKIP LOCKED` ifadesi bu satırı alamaz. B, A commit etmeden sahibi olamaz.
4. A sayaçları aynı transaction’da `fencing_token = @token` şartıyla günceller. Koşul tutmazsa tüm transaction rollback edilir. Müşteri ve hata satırları da geri alınır.
5. A commit edince lease ileri alınmış olur. B’nin lease şartı tutmaz.

B, A iki batch arasındayken lease dolduğu için devralırsa token artar. A’nın bir sonraki batch’i 1. adımdaki şartı sağlayamaz. A yazmaz.

Ölü süreç: açık transaction PostgreSQL tarafından rollback edilir, satır kilidi kalkar. Lease dolunca başka worker aynı `last_processed_record` değerinden devam eder. Yarım batch tekrar işlenir. Unique index, o batch daha önce commit edilmediyse ikinci müşteriyi de engeller.

## 11. Retry

Retry yalnızca yeniden denenebilir sistem hatalarında çalışır.

Yeniden denenebilir:

- Veritabanı bağlantı kopması, deadlock, serialization hatası, timeout (`TRANSIENT_DATABASE`)
- Dosya dururken oluşan geçici okuma hatası (`TRANSIENT_IO`)

Yeniden denenebilir olmayan:

- `VALIDATION_FAILED`, `DUPLICATE_IN_FILE`, `DUPLICATE_IN_DATABASE` — bunlar satır sonucudur, job’ı Failed yapmaz
- `INVALID_HEADER`, `FILE_MISSING`, `CSV_UNRECOVERABLE`, `CANCELLED`

Batch, geçici hatada kendi içinde en fazla 3 kez tekrarlanır. Bekleme 1, 2 ve 4 saniyedir. Önceki deneme rollback olduğu için tekrar ikinci insert üretmez. Bu iç denemeler `attempt_count` artırmaz.

İç denemeler biterse job Failed olur: `retryable = true`, `next_retry_at = now + 60 saniye`, `attempt_count` bir artar. `last_processed_record` yerinde kalır.

`attempt_count` yalnızca job geçici sistem hatasıyla Failed yazılırken bir artar. Otomatik retry ve `POST /api/imports/{id}/retry` bu sayacı artırmaz, sıfırlamaz. `last_processed_record`, başarı ve hata sayaçları da korunur. `MaxJobAttempts` varsayılan 3’tür. Hak bitince `retryable = false` olur ve saklama süresi başlar. Hata kodu son geçici kod olarak kalır.

İki tetikleyici aynı geçişi kullanır: `Failed` ve `retryable` ve `attempt_count < MaxJobAttempts` ise status `Pending` olur.

- Otomatik tetik ayrıca `next_retry_at <= now` şartını arar. Bekleme dolmadan job’ı almaz.
- Manuel endpoint bekleme anını beklemez. Hak ve `retryable` şartı aynıdır.
- `retryable = false`, status Failed değil veya hak bitmişse manuel çağrı **409** döner.
- Job zaten `Pending` ise ikinci çağrı **200** ile mevcut job’ı döner. Yeni iş açılmaz.

Eşzamanlı manuel çağrılar ve manuel ile otomatik çakışması tek bir koşullu güncellemeyle çözülür:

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

Güncelleme 1 satırsa geçiş olmuştur. 0 satırsa job yeniden okunur. Status `Pending` ise çağrı mevcut kuyruk kaydını döner. Aksi halde 409. İki istekten yalnızca biri geçişi yapar.

Satır doğrulama ve duplicate, job retry’sine girmez.

## 12. Dosyayı yazmak ve job oluşturmak

Disk ve PostgreSQL tek transaction’a girmez. Tutarlılık sıra ve uzlaştırma iledir.

Sıra:

1. `jobId` uygulamada üretilir.
2. Gövde `{depo}/{jobId}.csv.partial` dosyasına akıtılır, kapatılır.
3. Aynı disk bölümünde `File.Move` ile ad `{jobId}.csv` olur. Aynı bölümde bu değiştirme atomiktir.
4. Ancak bundan sonra `import_jobs` satırı `Pending` olarak insert edilir.
5. Insert başarılıysa 202 döner.
6. Insert başarısızsa kalıcı dosya silinmeye çalışılır. Silinemezse tarayıcı temizler.

Job, dosyadan önce insert edilmez. Aksi halde worker henüz adı konmamış dosyayı `FILE_MISSING` sanır.

Çökme pencereleri:

- Partial yazılırken çökme: job yoktur. Partial yetimdir.
- Taşıma bitti, insert olmadı: kalıcı dosya yetimdir, job yoktur.
- Insert bitti, yanıt gitmedi: job ve dosya tutarlıdır. İstemci isteği tekrarlarsa ikinci job açılabilir.

Dosya diske akarken SHA-256 hesaplanır. Tüm gövde ikinci kez belleğe alınmaz. Özet `content_sha256` sütununa yazılır.

`Idempotency-Key` yoksa her yükleme yeni job’dur. Başlık varsa:

- Anahtar yok: yeni job.
- Anahtar var ve hash aynı: mevcut job **202** ile döner. Yeni dosya saklanmaz.
- Anahtar var ve hash farklı: **409**. Eski job ve eski dosya durur.

Aynı anahtar iki istekte aynı anda gelirse ikisi de kendi dosyasını yazabilir. Insert’te unique ihlali alan istek kazanan satırın hash’ini okur. Hash aynıysa kendi dosyasını siler ve mevcut job’ı döner. Hash farklıysa kendi dosyasını siler ve 409 döner. Silme başarısız olursa yetim dosya tarayıcısı job’sız dosyayı kaldırır.

Başlangıçta ve saatte bir tarayıcı:

- Job’ı olmayan, 24 saatten eski `.partial` dosyalarını siler.
- Job’ı olmayan, 1 saatten eski `{jobId}.csv` dosyalarını siler. Bir saat, sürmekte olan yüklemenin dosyasını silmemek içindir.
- Dosyası olmayan `Pending` veya `Processing` job’ı `FILE_MISSING`, `retryable = false` yapar.

202, yalnızca taşıma ve insert ikisi de bittikten sonra döner.

## 13. Saklama ve temizleme

Resume ve yeniden deneme dosyayı okur. Bu yüzden dosya, iş terminal ve yeniden denenemez olana kadar silinmez.

Silinebilir olma:

- status `Completed`, `PartiallyCompleted` veya `Failed`
- `retryable = false`
- `file_deleted_at` boş
- `now > coalesce(completed_at, started_at) + FileRetentionDays`

`FileRetentionDays` varsayılan **7** gündür. Süre, iş bittiğinde başlar. Yeniden denenebilir Failed işte süre başlamaz. Hak bitip `retryable` false olunca başlar.

Silme, müşteri ve hata satırlarına dokunmaz. Dosya gittikten sonra `file_deleted_at` yazılır. İkinci replika aynı dosyayı silmeye çalışırsa silme yok sayılır. Bayrak `WHERE file_deleted_at IS NULL` ile konur.

Disk baskısında tarayıcı, silinebilir dosyalar arasında en eski bitiş tarihinden başlar. Resume’a gerekli dosya bu kümeye girmez.

Depo, Docker volume üzerindedir (`data/imports`). Volume yoksa restart hem resume’u hem saklama süresini bozar.

## 14. Eşzamanlılık

Her job’ın kendi stream’i, kendi Npgsql bağlantısı ve kendi batch transaction’ı vardır. Birden fazla API replikası aynı tabloyu tüketebilir.

Batch transaction şunları birlikte yazar: kazanan müşteriler, hata satırları, sayaçlar, uzatılmış lease. Biri olmazsa üçü de geri alınır. “Müşteri yazıldı, sayaç yazılmadı” durumu oluşmaz.

İptal bayrağı batch sınırında okunur. Açık transaction’ın ortasında rollback yapılmaz. O batch ya tamamen durur ya tamamen biter.

## 15. API

İçe aktarma:

- `POST /api/imports` — multipart CSV. Kalıcı dosya ve Pending job sonrası **202** `{ jobId, status }`. İsteğe bağlı `Idempotency-Key`.
- `GET /api/imports` — sayfalı liste, status ve tarih filtresi.
- `GET /api/imports/{id}` — durum, sayaçlar, yaklaşık yüzde, `failureCode`, `retryable`, `fileDeletedAt`. Depo yolu ve `locked_by` yoktur.
- `POST /api/imports/{id}/cancel`
- `POST /api/imports/{id}/retry` — yalnızca `retryable` ve hak varsa. Aksi halde 409.

Hatalar ve rapor:

- `GET /api/imports/{id}/errors` — sayfalı, en fazla 100. `recordNumber`, `lineNumber`, kod, alan, mesaj, ayrıntı.
- `GET /api/imports/{id}/errors/export` — hata CSV’sini yanıt akışına yazar. Tüm hatalar belleğe alınmaz. Sütunlar: `RecordNumber`, `LineNumber`, `ErrorCode`, `FieldName`, `ErrorMessage`, `CustomerId`, `NationalId`.
- `GET /api/imports/{id}/error-summary` — kod başına adet. Polling için hafif gövde.
- `GET /api/imports/{id}/report` — süre, kayıt/saniye, başarı, hata, dosya içi duplicate adedi, veritabanı duplicate adedi, kod dağılımı, dosyanın silinip silinmediği.
- `GET /api/reports/imports?from&to` — aralıktaki job sayısı status’e göre, toplam başarı, toplam hata.

`error-summary` polling içindir. `report` tek dosyanın kapanış özetidir. İkisi aynı sayaçları farklı ayrıntıda verir.

Müşteriler:

- `GET /api/customers` — sayfalı. Filtreler: `importJobId`, `customerId`, `nationalId`. Hepsi indexlidir. E-posta ve telefon filtresi yoktur.
- `GET /api/customers/{id}` — iç `bigint` kimlik. Alanlar, `importJobId`, `sourceRecordNumber`, `importedAt`. Ulusal kimlik URL yoluna konmaz. Erişim kaydına gereksiz yere düşmesin diye.

Sayfa boyutu üst sınırı 100’dür.

## 16. Hata raporu

Rapor satırı kayıt numarası, fiziksel satır, kod, alan, açıklama ve varsa iki kimliği taşır. Ham CSV satırı saklanmaz. Onarılamayan satırda mesaj 500 karakterle sınırlı ham parçayı içerebilir.

Job düzeyindeki başlık ve dosya hataları `failure_code` / `failure_reason` içindedir.

Serilog her kaydı yazmaz. Job başlangıcı, her batch’in aralığı, başarı, hata, süre ve sahiplik bırakma yazılır.

Dışa aktarma, Excel’in formül diye okuyacağı hücreleri metin olarak bırakır. Dışa aktarılan değer `=`, `+`, `-` veya `@` ile başlıyorsa önüne tek tırnak konur. Bu, hata CSV’si spreadsheet’te açılırsa formül çalışmasın diyedir.

## 17. Test

Unit, Docker olmadan:

- Doğrulama kuralları ve baştaki sıfırın string kalması
- Durum geçişleri, özellikle retry kapısı
- Açgözlü fonksiyon: kaybedenin anahtar tutmaması, çapraz `CustomerId` / `NationalId`, her iki kökenin aynı satırda birleşmesi, birincil kodun dosya içi olması
- Resume sayacının kayıt numarası olması

Integration, Testcontainers PostgreSQL 17:

- İki claim’in farklı job alması
- Aynı `NationalId`’nin iki kez yazılmaması
- İkinci batch’te aynı dosyanın önceki kaydının `DUPLICATE_IN_FILE` olması
- Eski job’daki kaydın `DUPLICATE_IN_DATABASE` olması
- Token’ı eski worker’ın, devralma sonrası insert commit edememesi
- Batch rollback sonrası resume’un sayacı çiftlememesi
- Kalıcı hatada retry’nin 409 vermesi, geçici hatada Pending’e dönebilmesi
- Küçük CSV’nin `WebApplicationFactory` ile 202 alıp terminal duruma gelmesi
- Hata export’unun tüm listeyi belleğe toplamadan akması

Performans testi varsayılan CI’da çalışmaz.

## 18. Docker

Multi-stage Dockerfile: SDK ile derleme, aspnet runtime ile çalışma. Compose’ta `postgres:17` healthcheck ve `api`. API, veritabanı sağlıklı olduktan sonra açılır. Volume’lar PostgreSQL verisi ve `data/imports` içindir. Bağlantı cümlesi ve limitler ortam değişkenindedir.

Ayrı worker imajı yoktur. İkinci bir compose servisi aynı imajı yalnızca worker rolüyle çalıştırabilir. `SKIP LOCKED` buna hazırdır.

## 19. Performans senaryoları

Ölçülecekler: süre, kayıt/saniye, working set, sayaçlar, unique müşteri sayısı. Working set eşiği uygulama sırasında ölçülür. Bu belgede uydurma bir MB sınırı yoktur.

- 1 milyon geçerli kayıt, tek job. Bellek batch ile sınırlı kalmalıdır.
- Dosya içi duplicate’lerin bir kısmı ilk 5.000’de, bir kısmı sonraki batch’lerde.
- Veritabanında zaten duran anahtarlarla ikinci dosya. Kodlar `DUPLICATE_IN_DATABASE` olmalıdır.
- Aynı satırda hem bu dosyadan hem eski müşteriden çakışma.
- İki büyük dosyanın aynı anda işlenmesi ve kesişen kimlikler.
- Batch ortasında sürecin öldürülmesi. Müşteri sayısı, commit edilmiş başarıyla aynı olmalıdır.
- Lease dolmuş eski worker’ın, yeni worker devam ederken yazamaması.
- Başlıksız dosya ve onarılamaz CSV. Süreç ayakta kalmalı, retry kapalı olmalıdır.

Sentetik dosya da stream edilerek üretilir.

## 20. Güvenlik

- Gövde üst sınırı varsayılan 256 MB. Aşan istek kuyruğa girmez.
- Uzantı `.csv` olmalıdır. Başlık yine doğrulanır.
- Saklanan ad sunucunun ürettiği GUID’dir. İstemci yolu kullanılmaz.
- SQL parametrelidir. COPY sütun listesi sabittir.
- Hata metni uzunluğu sınırlıdır.
- Yanıt depo yolu, connection string ve `locked_by` içermez.
- Beklenmeyen hata 500 ve `traceId` olur. Stack trace istemciye gitmez.
- Job hatası süreci düşürmez. Worker döngüsü sürer.

## 21. Bilinçli olarak olmayanlar

- MediatR, Hangfire, harici kuyruk, SignalR, Redis, kimlik sistemi, React arayüzü
- Dosyanın tamamını belleğe almak
- 1 milyon satırlık tek transaction
- Tüm dosyanın kimlik kümesini bellekte tutmak
- Kazananı hem C# hem SQL penceresiyle seçmek
- Satır doğrulama hatalarını job retry’sine sokmak
- E-posta veya telefon unique index’i

## 22. Gözden geçirmede düzeltilen kararlar

İncelenen ilk plandaki şu noktalar bu belgede değiştirildi.

**Çift pencere fonksiyonu kaldırıldı.** `MIN(record_number)` ile “iki anahtarın da ilk satırı ol” kuralı, kaybeden satırın diğer anahtarını da kilitliyordu. Kazanan artık tek bir açgözlü fonksiyondur. Temp tablo yalnızca COPY birleştirme alanıdır.

**Aynı dosyanın sonraki batch’i veritabanı duplicate’i sayılmıyordu.** İlk planda `ON CONFLICT` sonrası her düşen satır `DUPLICATE_IN_DATABASE` oluyordu. Köken artık `import_job_id` ile ayrılır. `source_record_number` eklendi.

**`row_number` iki anlama geliyordu.** Yerine `record_number` ve `line_number` kondu. Resume mantıksal kaydı atlar.

**Her Failed iş retry alabiliyordu.** Retry kapısı `retryable` bayrağı, hata sınıfı ve `attempt_count` oldu. Satır hataları bu kapının dışındadır.

**Sahiplik `locked_by` ile zayıftı.** `fencing_token` eklendi. Yazma transaction’ı önce bu token ile satırı kilitler. Devralma `SKIP LOCKED` yüzünden açık transaction sırasında tamamlanamaz. Token şartı tutmazsa commit değil rollback olur.

**Dosya ve job sırası belirsizdi.** Önce atomik adlandırma, sonra insert, 202 en sonda. Yetim dosya ve kayıp dosya tarayıcısı eklendi. İsteğe bağlı `Idempotency-Key` çift job’ı engeller.

**Müşteri okuma, hata CSV’si ve dönem raporu yoktu.** Bölüm 15’e eklendi.

**Dosya sonsuza kadar duruyordu.** Terminal ve yeniden denenemez işlerde varsayılan 7 gün sonra dosya silinir. Veritabanı satırları kalır.

## 23. Yapılandırma varsayılanları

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

## 24. Açık kalan kararlar

Uygulama bunları varsayılan kabul ederek ilerleyebilir. Ürün kararı olarak değişirse şema veya filtreler etkilenir.

1. Tekillik her iki kimlikte de duruyor. Yalnızca `NationalId` veya yalnızca `CustomerId` istenirse diğer unique index kalkar. Açgözlü fonksiyon tek kümeye iner.
2. `NationalId` biçimi 11 rakam ve checksum kapalı. Gerçek TC checksum’u istenirse kural doğrulamaya eklenir. Saklama tipi string kalır.
3. Hem dosya içi hem veritabanı çakışmasında birincil kod dosya içidir. Birincil kodun veritabanı olması istenirse yalnız kod seçim sırası değişir. `details` her iki kökeni taşımaya devam eder.
4. Dosya saklama süresi 7 gündür.
5. Müşteri listesi e-posta ve telefonla filtrelenmez. Bu filtreler istenirse ilgili indexler ayrıca eklenir. Bulk insert maliyeti o zaman yeniden ölçülür.
6. Kimlik doğrulama yok. Değerlendirme bunu isterse endpoint’ler değişmeden bir katman eklenebilir.

## 25. Kapanmayan teknik riskler

Aşağıdaki noktalar bu turda varsayımla kapatılmadı.

1. Yeniden okuma, unique çakışmanın sahibi olan satırı göremezse kayıt `DUPLICATE_IN_DATABASE` yazılır ve `conflictingJobId` boş kalır. Bunun gerçek bir duplicate mı yoksa görünürlük boşluğu mu olduğu bu belgede ayırt edilmez.
2. İki job aynı anda `B/X` yazarsa unique index birini düşürür. Düşen taraf veritabanı duplicate’idir. Bu doğrudur. Ancak hata satırı ile sayaç güncellemesi ileride ayrı transaction’lara bölünürse aynı batch ikinci kez çalışınca çift hata satırı oluşabilir. Şu anki kural ikisinin tek transaction olmasıdır.
3. Batch müşteri insert’i, hata insert’i, sayaçlar ve `last_processed_record` aynı transaction’da ilerler. Bu sayede commit edilen batch yeniden oynatılmaz; commit edilmeyen batch resume sırasında tekrar işlenebilir.
4. SHA-256 ham bayt özetidir. Satır sonu dönüşümü veya yeniden kaydetme özeti değiştirir. Aynı mantıksal CSV, farklı bayt dizisiyle aynı anahtara gelirse 409 olur.
5. `FOR UPDATE SKIP LOCKED` ile alma SQL’i worker tarafından kullanılır. Lease yenileme ve eski fencing token ile yazma engeli PostgreSQL integration testleriyle doğrulanır.
6. Binary COPY tasarımda duruyor. Test edilen yazma yolu, çakışmayı gözleyebilen insert’tir. COPY’nin unique ihlalinde tüm komutu düşürmesi nedeniyle kazanan yazma, çakışma dönüşü veren insert ile yapılır. COPY’ye geçiş ayrı ölçüm ister.


## 26. Dosya saklama ve temizlik

Dosyalar yerel `StoragePath` altında tutulur. Temizlik servisi `WorkerEnabled` açıkken
ayrı bir hosted worker tarafından, varsayılan olarak saatte bir çalıştırılır. Veritabanı
adayları ve orphan kontrolleri `FileCleanupBatchSize` büyüklüğünde gruplar halinde
sorgulanır; dosya sistemi taraması tüm dosya listesini belleğe almaz.

- `Completed`, `PartiallyCompleted` ve retry edilemeyen `Failed` job dosyaları,
  `CompletedAt` değerleri `FileRetentionDays` eşiğinden eskiyse silinir.
- Retry edilebilir `Failed` job dosyaları korunur; otomatik veya manuel retry için
  kaynak CSV gereklidir.
- `PartialFileMaxAgeHours` değerinden eski `.csv.partial` dosyaları silinir.
- `OrphanFinalFileMaxAgeHours` değerinden eski `.csv` dosyaları yalnızca veritabanında
  karşılık gelen job bulunmadığında silinir.
- Retention sorgusu `FileCleanupBatchSize` kadar job işler; orphan dosyalar aynı boyutta
  gruplarla veritabanına sorulur. Sonraki taramalar kalan retention adaylarını işlemeye devam eder.
- Terminal job dosyası silindikten sonra `import_jobs.file_deleted_at` işaretlenir.
  Silme işlemi idempotenttir: eksik dosyanın silinmesi başarılı no-op kabul edilir.
- Dosya silme hataları loglanır; ilgili job işaretlenmez ve sonraki taramada yeniden denenir.

Bu yaklaşım, job kaydını dosya sistemindeki dosyadan daha uzun süre saklar. Böylece durum,
hata raporları ve geçmiş import bilgileri dosya silindikten sonra da API üzerinden
erişilebilir kalır. Yerel disk depolama çoklu API replikalarında paylaşılan bir volume
gerektirir; farklı makinelerdeki yerel diskler ortak dosya deposu yerine geçmez.
