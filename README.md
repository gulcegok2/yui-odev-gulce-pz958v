# YUI Import

ASP.NET Core API für hochvolumigen CSV-Kundenimport. Uploads werden gestreamt auf dem Datenträger gespeichert; PostgreSQL verwaltet Import-Jobs und Status. Ein Background Worker verarbeitet die CSV-Dateien in begrenzten Batches und schreibt Kunden über PostgreSQL Binary COPY in eine temporäre Staging-Tabelle.

## Technologien

- .NET 8 (`net8.0`), ASP.NET Core, EF Core 8, Npgsql
- PostgreSQL 17, CsvHelper, FluentValidation
- Serilog, Swagger
- xUnit, Testcontainers

## Architektur

`docs/architecture.md` beschreibt den Datenfluss und die technischen Entscheidungen. `docs/DECISIONS.md` dokumentiert die getroffenen Annahmen und verbleibenden Risiken.

```text
src/YuiImport.Api
src/YuiImport.Application
src/YuiImport.Domain
src/YuiImport.Infrastructure
tests/YuiImport.UnitTests
tests/YuiImport.IntegrationTests
```

## Çalıştırma

Gerekli ortam değişkenlerini ayarla:

```powershell
$env:POSTGRES_PASSWORD = "<parola>"
```

Ardından:

```powershell
docker compose up --build
```

Docker Compose PostgreSQL ve API'yi başlatır; `Import__WorkerEnabled=true` ile import ve dosya temizleme worker'larını etkinleştirir. API `http://localhost:8080` adresindedir ve Swagger kök yoldadır.

Şema migration'ı veritabanı ilk kez kullanılmadan önce uygulanmalıdır. Migration komutları `scripts/README.md` içindedir.

### Yerel API çalıştırma

API'yi Docker dışında çalıştırırken PostgreSQL bağlantısını ve worker ayarını ver:

```powershell
$env:ConnectionStrings__Postgres = "Host=localhost;Port=5432;Database=yui_import;Username=yui;Password=<parola>"
$env:Import__WorkerEnabled = "true"
dotnet run --project src/YuiImport.Api
```

`appsettings.json` içinde parola bulunmaz. `Import:WorkerEnabled` varsayılan olarak `false` olduğundan yerel çalıştırmada worker ayrıca etkinleştirilmelidir.

## Test

```powershell
dotnet test tests/YuiImport.UnitTests
dotnet test tests/YuiImport.IntegrationTests
```

Integration testleri Docker ve `postgres:17-alpine` imajını kullanır. Docker yoksa integration testleri çalışmaz.

## Performans notu

CSV okuma ve batch yazma akışı streaming olarak uygulanmıştır. 1 milyon kayıtlık benchmark henüz çalıştırılmadı; bellek ve throughput hakkında ölçülmemiş değer iddia edilmez.
