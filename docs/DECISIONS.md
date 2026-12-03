# Kararlar ve kapanmayan riskler

Ayrıntılı akış `docs/architecture.md` dosyasındadır. Bu dosya, kodun şu an uyduğu kararları ve henüz kapanmayan riskleri tutar.

## Korunan kararlar

- Clean Architecture ve PostgreSQL kuyruğu.
- `NationalId` ile `CustomerId` ayrı kümelerdir. Aynı metin iki alanı çakıştırmaz.
- Kazanan seçimi açgözlüdür. Kaybeden satır anahtar tutmaz.
- Transaction dışındaki ön sorgu eleme kaynağı değildir. Unique çakışması olan geçici kazanan, aynı batch’te yalnızca onun tuttuğu anahtarla elenen satırı kalıcı olarak düşürmez. `A/X` yazılamazsa `B/X` yeniden planlanır.
- Idempotency anahtarı dosya SHA-256 özeti ile birlikte değerlendirilir.
- Retry yalnızca `TRANSIENT_DATABASE` ve `TRANSIENT_IO` sonrası açıktır. Otomatik ve manuel geçiş deneme sayısını artırmaz. Eşzamanlı geçiş tek koşullu `UPDATE` ile yapılır.
- Bu makinede SDK 8.0.403 olduğu için hedef `net8.0` dur. Tasarım hedefi .NET 10 LTS idi.

## CSV sözleşmesi

- CSV UTF-8 (BOM destekli), virgülle ayrılmış ve başlık satırlı olmalıdır.
- Zorunlu başlıklar: `Customer ID`, `First Name`, `Last Name`, `National ID`, `Email`, `Phone`, `Birth Date`, `Created Date`. Başlık karşılaştırması büyük/küçük harf ve boşluk/noktalama farklarını yok sayar.
- `Birth Date` biçimi `yyyy-MM-dd`; `Created Date` biçimi saat dilimi içeren ISO-8601 (`yyyy-MM-ddTHH:mm:ssZ` veya offsetli eşdeğeri) olmalıdır.
- CSV parser satırları `IAsyncEnumerable` ile verir; dosyanın tamamını belleğe almaz. Her kayıtta mantıksal kayıt numarası, fiziksel satır numarası ve ham kayıt metni taşınır.
- T.C. kimlik numarası 11 haneli olmalı, sıfırla başlamamalı ve 10./11. hane kontrol algoritmasını sağlamalıdır.
- Dosya içi ve veritabanı kaynaklı Customer ID/National ID çakışmaları mevcut duplicate planlayıcısında ele alınır. Email alanı şu an UNIQUE değildir ve duplicate planına dahil değildir. Email’in zorunlu benzersizlik kuralı olup olmadığı netleştirilip staging/veritabanı aşamasında uygulanmalıdır.

## Kodda olan

- Domain kuralları, doğrulama, yükleme, sorgular, retry/cancel kapısı.
- PostgreSQL üzerinde batch kazanan yazma ve yarış integration testi.
- Worker kayıtlıdır ve varsayılan olarak kapalıdır.

## Kodda olmayan

- CSV parser/streaming altyapısı eklendi; parser henüz worker akışına bağlanmadı. Worker döngüsü hâlâ eksik.
- `FOR UPDATE SKIP LOCKED` ile job alma.
- Lease yenileme ve fencing ile batch commit.
- Hata satırlarının batch transaction’ına yazılması.
- Dosya temizlik taraması.
- Hata CSV export.
- Binary COPY.

## Kapanmayan riskler

1. Çakışan satır ikinci okumada görünmezse kayıt `DUPLICATE_IN_DATABASE` olur ve `conflictingJobId` boş kalabilir. Bunun görünürlük boşluğu mu olduğu ayırt edilmez.
2. Müşteri insert’i ile hata/sayaç güncellemesi worker’da henüz tek transaction değildir. Bu bağ yazılmadan batch’in yeniden çalışması güvenli sayılmaz.
3. İki job aynı anda aynı `B/X` değerini yazarsa unique index birini düşürür. Bu doğrudur. Sayaçlar aynı transaction’da olmadığı sürece çift hata satırı riski durur.
4. SHA-256 ham bayt özetidir. Satır sonu değişirse aynı anahtar 409 döner.
5. Lease, fencing ve ölü worker’dan devam integration testiyle doğrulanmamıştır.
6. .NET 8 destek penceresi Kasım 2026’da kapanmıştır. SDK 10 kurulunca hedef çerçeve yükseltilmelidir.
