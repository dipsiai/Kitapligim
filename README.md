# Kitaplığım

Windows için ücretsiz ve açık kaynak bir araç: bilgisayarınızdaki belgeleri bulur, içlerini okur ve aranabilir
bir kitaplık oluşturur. Kurulum istemez, internete hiçbir veri göndermez.

![Kitaplığım](ekran-goruntuleri/kitapligim-arama.png)

## İndirme

Hazır `Kitapligim.exe` dosyası [Sürümler](https://github.com/dipsiai/Kitapligim/releases) sayfasındadır.
Çalışması için bilgisayarda **[.NET 11 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/11.0)** kurulu olmalıdır.

## Neler yapar?

- **Okunacak türler:** başlangıçta yalnızca PDF. Ayarlar'dan Word (`.docx`), Excel (`.xlsx`),
  PowerPoint (`.pptx`) ve düz metin (`.txt`, `.md`) eklenebilir. Eski `.doc`, `.xls`, `.ppt` dosyaları okunmaz.
- **Arama:** üstteki kutuya yazılan kelimelerin geçtiği belgeler, geçtiği yerlerle birlikte listelenir.
  Büyük/küçük harf ve Türkçe karakter farkı gözetilmez (`isik` yazınca `ışık` da bulunur);
  tırnak içine alınan sözler birebir aranır.
- **Benzer içerikler:** adı farklı olup içeriği aynı ya da benzer olan belgeler kümeler hâlinde gösterilir.
- **Gruplar:** belgeler yerlerinden oynatılmadan adlandırılmış gruplara konabilir.
- **Taşı…:** seçili belgeler (ya da bir grubun tamamı) verilen klasöre taşınır; klasör yoksa oluşturulur.
  Son taşıma geri alınabilir.
- Sistem klasörleri, gizli dosyalar ve program önbellekleri varsayılan olarak taranmaz.
- Taranmış (yalnızca resimden oluşan) PDF'lerin içinde arama yapılamaz; bunlar "Sorunlu dosyalar" altında görünür.

| Benzer içerikler | Ayarlar |
| --- | --- |
| ![Benzer içerikler](ekran-goruntuleri/kitapligim-benzer.png) | ![Ayarlar](ekran-goruntuleri/kitapligim-ayarlar.png) |

## Veriler nerede durur?

Ayarlar, arama dizini ve gruplar `%LOCALAPPDATA%\Kitapligim` klasöründedir. Program ilk açılışta bu klasörü
gösterir; kapladığı yer **Ayarlar › Program verileri** altında görülür ve temizlenir. Dizin belgelerin metnini de
sakladığı için büyüyebilir (yaklaşık 9 bin PDF, 20 GB için 1,4 GB). Temizlemek dosyalarınıza dokunmaz.

Programı tamamen kaldırmak için bu klasörü ve `.exe` dosyasını silmek yeterlidir.

## Kaynaktan derleme

.NET 11 SDK ile, Windows'ta:

```
dotnet run --project tests\Testler -c Release
dotnet publish src\Kitapligim -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o cikti
```

| Klasör | İçinde |
| --- | --- |
| `src/Ortak` | dosya gezme, tarama süzgeci, arayüz denetimleri ([Kopya Bulucu](https://github.com/dipsiai/KopyaBulucu) ile ortak) |
| `src/PdfCekirdek` | belge okuma, arama dizini (SQLite FTS5), benzerlik hesabı |
| `src/Kitapligim` | programın pencereleri |
| `tests/Testler` | denemeler |

## Kullanılan kütüphaneler

- [PdfPig](https://github.com/UglyToad/PdfPig) (Apache-2.0): PDF'ten metin çıkarma
- [Microsoft.Data.Sqlite](https://learn.microsoft.com/dotnet/standard/data/sqlite/) (MIT) ve SQLite (kamu malı): arama dizini

## Lisans

[MIT](LICENSE) · © 2026 [Dipsi9 Studio](https://dipsiai.github.io) · Kardeş program: [Kopya Bulucu](https://github.com/dipsiai/KopyaBulucu)
