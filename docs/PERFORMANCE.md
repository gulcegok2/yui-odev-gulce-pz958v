# Performans

1 milyon satırlık ölçüm bu turda çalıştırılmadı. Bellek için sayı uydurulmaz.

Tasarlanan sınırlar:

- CSV tek seferde listeye alınmaz. Okuyucu henüz yazılmadı.
- Batch varsayılanı 5000 kayıttır.
- Eşzamanlı job varsayılanı 2’dir.
- Dosya diske akarken SHA-256 hesaplanır. Gövde ikinci bir `byte[]` olmaz.
- Kazanan yazma, çakışan satırın numarasını döndüren insert’tir. Binary COPY, tek unique ihlalinde komutun tamamını düşürdüğü için müşteri tablosuna doğrudan uygulanmaz. Temp tabloya COPY ayrıca ölçülecektir.

Çalıştırılacak senaryolar worker bağlanınca:

- 1 milyon geçerli kayıt, working set batch ile sınırlı mı
- Sonraki batch’te aynı dosyanın önceki kaydı
- `A/X` yarışında `B/X` kaybı olmaması
- İki büyük dosyanın aynı anda işlenmesi
- Süreç öldükten sonra resume ve çift kayıt olmaması
