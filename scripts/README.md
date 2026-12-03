# Betikler

Şema `dotnet ef` migration ile üretilir. Ayrı SQL bakım betiği yoktur.

Migration, araç kuruluysa:

```powershell
dotnet ef migrations add InitialCreate --project src/YuiImport.Infrastructure --startup-project src/YuiImport.Api --output-dir Persistence/Migrations
```

Bağlantı dizesi ortam değişkeninden okunur. Parola betiğe yazılmaz.
