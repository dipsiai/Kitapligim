# Dosya Araçları

Windows için iki küçük, ücretsiz ve açık kaynak program. İkisi de kurulum istemez, internete hiçbir veri göndermez.

| Kopya Bulucu | Kitaplığım |
| --- | --- |
| ![Kopya Bulucu](ekran-goruntuleri/kopya-bulucu.png) | ![Kitaplığım](ekran-goruntuleri/kitapligim-arama.png) |

## İndirme

Hazır `.exe` dosyaları [Sürümler](https://github.com/dipsiai/DosyaAraclari/releases) sayfasındadır.
Çalışmaları için bilgisayarda **[.NET 11 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/11.0)** kurulu olmalıdır.

## Kopya Bulucu (`KopyaBulucu.exe`)

Açılınca seçili yerleri tarar ve içeriği birebir aynı olan dosyaları gruplar hâlinde gösterir.

- **Taranacak yerler:** bütün sabit diskler işaretli gelir; klasör eklenip çıkarılabilir.
- **Atlanacaklar:** sistem klasörleri (`Windows`, `Program Files`, `AppData`…), gizli dosyalar ve program
  önbellekleri (`node_modules`, `.git`, Unity `Library`…) varsayılan olarak atlanır.
- Dosyalar önce boyuta, sonra içeriğin başına ve sonuna, en son tamamına bakılarak karşılaştırılır;
  adları farklı olsa da içeriği aynı olanlar bulunur.
- İlk tarama uzun sürebilir. Hesaplanan özetler saklandığı için sonraki taramalar çok daha hızlıdır.
- Silme her zaman **Geri Dönüşüm Kutusu**'na taşır ve bir grubun bütün kopyalarını silmeye izin vermez.

## Kitaplığım (`Kitapligim.exe`)

Bilgisayardaki belgeleri bulur, içlerini okur ve aranabilir bir kitaplık oluşturur.

- **Okunacak türler:** başlangıçta yalnızca PDF. Ayarlar'dan Word (`.docx`), Excel (`.xlsx`),
  PowerPoint (`.pptx`) ve düz metin (`.txt`, `.md`) eklenebilir. Eski `.doc`, `.xls`, `.ppt` dosyaları okunmaz.
- **Arama:** üstteki kutuya yazılan kelimelerin geçtiği belgeler, geçtiği yerlerle birlikte listelenir.
  Büyük/küçük harf ve Türkçe karakter farkı gözetilmez (`isik` yazınca `ışık` da bulunur);
  tırnak içine alınan sözler birebir aranır.
- **Benzer içerikler:** adı farklı olup içeriği aynı ya da benzer olan belgeler kümeler hâlinde gösterilir.
- **Gruplar:** belgeler yerlerinden oynatılmadan adlandırılmış gruplara konabilir.
- **Taşı…:** seçili belgeler (ya da bir grubun tamamı) verilen klasöre taşınır; klasör yoksa oluşturulur.
  Son taşıma geri alınabilir.
- Taranmış (yalnızca resimden oluşan) PDF'lerin içinde arama yapılamaz; bunlar "Sorunlu dosyalar" altında görünür.

## Veriler nerede durur?

| Program | Klasör | İçinde |
| --- | --- | --- |
| Kopya Bulucu | `%LOCALAPPDATA%\KopyaBulucu` | ayarlar, dosya özetleri önbelleği |
| Kitaplığım | `%LOCALAPPDATA%\Kitapligim` | ayarlar, arama dizini, gruplar |

Programlar ilk açılışta bu klasörü gösterir. Kapladığı yer programın içinden görülür ve temizlenir:
Kopya Bulucu'da sağ üstteki **Veriler**, Kitaplığım'da **Ayarlar › Program verileri**.
Kitaplığım'ın arama dizini belgelerin metnini de sakladığı için büyüyebilir
(yaklaşık 9 bin PDF, 20 GB için 1,4 GB). Temizlemek dosyalarınıza dokunmaz.

Programı tamamen kaldırmak için bu klasörü ve `.exe` dosyasını silmek yeterlidir.

## Kaynaktan derleme

.NET 11 SDK ile, Windows'ta:

```
dotnet run --project tests\Testler -c Release
dotnet publish src\KopyaBulucu -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o cikti
dotnet publish src\Kitapligim -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o cikti
```

| Klasör | İçinde |
| --- | --- |
| `src/Ortak` | iki programın ortak kodu: dosya gezme, tarama süzgeci, kopya bulma, arayüz denetimleri |
| `src/PdfCekirdek` | belge okuma, arama dizini (SQLite FTS5), benzerlik hesabı |
| `src/KopyaBulucu`, `src/Kitapligim` | programların pencereleri |
| `tests/Testler` | denemeler |

## Kullanılan kütüphaneler

- [PdfPig](https://github.com/UglyToad/PdfPig) (Apache-2.0): PDF'ten metin çıkarma
- [Microsoft.Data.Sqlite](https://learn.microsoft.com/dotnet/standard/data/sqlite/) (MIT) ve SQLite (kamu malı): arama dizini

## Lisans

[MIT](LICENSE) · © 2026 [Dipsi9 Studio](https://dipsiai.github.io)
