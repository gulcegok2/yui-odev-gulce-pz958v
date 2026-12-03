# YUI Import

Yüksek hacimli CSV müşteri aktarımı için ASP.NET Core API. Dosya diske yazılır, bir import job oluşur ve durum PostgreSQL’de tutulur. CSV’yi okuyup müşteri yazan worker bu turda kapalıdır.

## Teknolojiler

- .NET 8 (`net8.0`). Bu makinede kurulu SDK 8.0.403. Tasarım hedefi .NET 10 LTS idi.
- ASP.NET Core, EF Core 8, Npgsql, PostgreSQL 17
- FluentValidation, Serilog, Swagger
- xUnit, Testcontainers

## Mimari

`docs/architecture.md` akışı anlatır. `docs/DECISIONS.md` kodun nerede durduğunu ve kapanmayan riskleri yazar.

```text
src/YuiImport.Api
src/YuiImport.Application
src/YuiImport.Domain
src/YuiImport.Infrastructure
tests/YuiImport.UnitTests
tests/YuiImport.IntegrationTests
```

## Kurulum

```powershell
dotnet restore YuiImport.sln
dotnet build YuiImport.sln
```

PostgreSQL bağlantısı:

```powershell
$env:ConnectionStrings__Postgres = "Host=localhost;Port=5432;Database=yui_import;Username=yui;Password=<parola>"
$env:POSTGRES_PASSWORD = "<parola>"
docker compose up --build
```

`appsettings.json` içinde parola yoktur. `.env.example` yalnızca yer tutucudur.

API `http://localhost:8080` adresindedir. Swagger kök yoldadır. Migration, veritabanı ayağa kalktıktan sonra `scripts/README.md` içindeki komutla üretilir veya uygulanır.

## Test

```powershell
dotnet test tests/YuiImport.UnitTests
dotnet test tests/YuiImport.IntegrationTests
```

Integration testleri Docker ve `postgres:17-alpine` imajını kullanır. Docker yoksa bu proje çalışmaz. Çalıştırılmayan test başarılı sayılmaz.

## Bu turda tamam olmayanlar

- Streaming CSV okuma
- Background worker’ın job alması ve batch işlemesi
- `FOR UPDATE SKIP LOCKED`, lease ve fencing’in çalışır hali
- Hata CSV export
- Dosya saklama temizliği
- Binary COPY
