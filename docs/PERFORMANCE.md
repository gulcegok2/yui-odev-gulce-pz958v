# Performans

1 milyon satırlık ölçüm bu turda çalıştırılmadı. Bellek veya throughput için ölçülmemiş sayı verilmez.

## Uygulanan sınırlar

- CSV parser kayıtları `IAsyncEnumerable` ile üretir; dosyanın tamamı belleğe alınmaz.
- Varsayılan batch boyutu 5000 kayıttır (`Import:BatchSize`).
- Varsayılan eşzamanlı job sayısı 2'dir (`Import:MaxConcurrentJobs`).
- Upload diske akarken SHA-256 hesaplanır; gövdenin ikinci bir `byte[]` kopyası tutulmaz.
- Worker, her batch için duplicate occupancy sorgusu ve açgözlü planlama yapar.
- Kazanan kayıtlar Npgsql binary COPY ile geçici staging tablosuna aktarılır. `INSERT ... ON CONFLICT DO NOTHING RETURNING` unique yarışlarını güvenli biçimde yakalar.
- Batch müşteri insert'i, hata satırları, sayaçlar ve resume kaydı tek transaction'da ilerler.

## Ölçülmesi gereken senaryolar

- 1 milyon geçerli kayıt: throughput, working set ve GC basıncı
- 1 milyon hatalı kayıt: hata tablosu ve CSV export maliyeti
- Sonraki batch'te aynı dosyanın önceki kaydı
- `A/X` yarışında `B/X` kaydının kaybolmaması
- İki büyük dosyanın aynı anda işlenmesi
- Süreç öldükten sonra lease devri, resume ve çift kayıt olmaması
- Binary COPY ile geçici tablo yazımının array/unnest yaklaşımına göre farkı

Gerçek benchmark sonuçları ölçülmeden performans hedefi karşılandı kabul edilmez.
