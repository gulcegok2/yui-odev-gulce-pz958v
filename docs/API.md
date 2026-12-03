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

## Bilinçli olarak 501

- `GET /api/imports/{jobId}/errors/export` — akışlı CSV export yazılmadı.

## Bağlantı

`ConnectionStrings:Postgres` boşsa uygulama açılmaz. Parola dosyaya yazılmaz. Ortam değişkeni `ConnectionStrings__Postgres` kullanılır.

## CSV dosya sözleşmesi

CSV dosyası UTF-8 (BOM olabilir), virgülle ayrılmış ve başlık satırlı olmalıdır. Zorunlu başlıklar `Customer ID`, `First Name`, `Last Name`, `National ID`, `Email`, `Phone`, `Birth Date`, `Created Date` alanlarıdır. Başlıklar büyük/küçük harf ve boşluk/noktalama farkları normalize edilerek eşleştirilir. `Birth Date` için `yyyy-MM-dd`, `Created Date` için saat dilimi içeren ISO-8601 timestamp kullanılır. CSV okuyucu kayıtları `IAsyncEnumerable` ile üretir; tüm dosyayı belleğe yüklemez.
