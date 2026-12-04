# API

Swagger uygulamanın kökünde açılır. Başarısız istekler ProblemDetails döner.

## Çalışan uçlar

- `POST /api/imports` — CSV dosyasını diske akıtır, SHA-256 hesaplar, Pending job yazar. `Idempotency-Key` aynı hash ile mevcut job’ı 202 döndürür. Farklı içerik 409 döner. Dosya işlenmez.
- `GET /api/imports`
- `GET /api/imports/{jobId}`
- `GET /api/imports/{jobId}/progress`
- `POST /api/imports/{jobId}/retry` — yalnızca Failed, retryable ve deneme hakkı varsa Pending yapar. Sayaç artmaz. Zaten Pending ise 200. Aksi halde 409.
- `POST /api/imports/{jobId}/cancel` — bitmiş işte 409.
- `GET /api/imports/{jobId}/errors`
- `GET /api/customers`
- `GET /api/customers/{id}`
- `GET /api/reports/summary`
- `GET /api/reports/imports`

Rapor uçları aynı özeti döner: status adetleri, toplam başarı ve hata. Sahte kayıt üretmez.

## Hata listeleme ve CSV export

- `GET /api/imports/{jobId}/errors` — hata kayıtlarını sayfalı döndürür.
- `GET /api/imports/{jobId}/errors/export` — hata kayıtlarını CSV olarak akışlı biçimde dışa aktarır.

Her iki endpoint de aşağıdaki filtreleri destekler:

- `errorCode`: Hata koduna göre filtreleme.
- `fieldName`: Hatanın oluştuğu alana göre filtreleme.

Örnekler:

- `/api/imports/{jobId}/errors?errorCode=INVALID_EMAIL`
- `/api/imports/{jobId}/errors?fieldName=Email`
- `/api/imports/{jobId}/errors/export?errorCode=INVALID_EMAIL`
- `/api/imports/{jobId}/errors/export?errorCode=INVALID_EMAIL&fieldName=Email`

CSV export:
- UTF-8 BOM ile çıktı üretir.
- CSV alanlarını çift tırnak kurallarına göre escape eder.
- Hata kayıtlarını belleğe toplamak yerine sıralı biçimde stream eder.
- Dosya adı `import-errors-{jobId}.csv` biçimindedir.
- Bulunmayan import işi için 404 döndürür.

## Bağlantı

`ConnectionStrings:Postgres` boşsa uygulama açılmaz. Parola dosyaya yazılmaz. Ortam değişkeni `ConnectionStrings__Postgres` kullanılır.

## CSV dosya sözleşmesi

CSV dosyası UTF-8 (BOM olabilir), virgülle ayrılmış ve başlık satırlı olmalıdır. Zorunlu başlıklar `Customer ID`, `First Name`, `Last Name`, `National ID`, `Email`, `Phone`, `Birth Date`, `Created Date` alanlarıdır. Başlıklar büyük/küçük harf ve boşluk/noktalama farkları normalize edilerek eşleştirilir. `Birth Date` için `yyyy-MM-dd`, `Created Date` için saat dilimi içeren ISO-8601 timestamp kullanılır. CSV okuyucu kayıtları `IAsyncEnumerable` ile üretir; tüm dosyayı belleğe yüklemez.
