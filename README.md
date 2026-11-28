# YMH219-ChatApp — İstemci-Sunucu Chat Uygulaması

[![Build](https://github.com/meeertysl/YMH219-ChatApp/actions/workflows/build.yml/badge.svg)](https://github.com/meeertysl/YMH219-ChatApp/actions/workflows/build.yml)

TCP/IP üzerinden çalışan, bir **sunucu** ve birden fazla **istemci** penceresinden oluşan sohbet uygulaması.
Aynı bilgisayarda veya aynı yerel ağdaki bilgisayarlar arasında mesajlaşılabilir.
Nesne Tabanlı Programlama (YMH 219) dersi ek uygulama ödevidir.

**Öğrenci:** İsmet Mert Uysal — **No:** 250542017

## Kullanılan Teknolojiler
- C# / .NET 8 (Windows Forms)
- `TcpListener` / `TcpClient`, `NetworkStream`, `StreamReader` / `StreamWriter`
- `async` / `await` ile eş zamanlı istemci yönetimi
- `System.Text.Json` (satır tabanlı mesaj protokolü)
- Harici NuGet paketi kullanılmamıştır.

## Kurulum ve Çalıştırma
Gereksinimler: Windows, Visual Studio 2022 (".NET masaüstü geliştirme" iş yükü) veya .NET 8 SDK.

```bash
git clone https://github.com/meeertysl/YMH219-ChatApp.git
cd YMH219-ChatApp
```

Üç ayrı terminal (veya Visual Studio'da birden fazla başlangıç projesi) kullanın:

```bash
# 1) Sunucu
dotnet run --project ChatApp.Server

# 2) İstemci (en az bir tane; ikinci kişi için tekrar çalıştırın)
dotnet run --project ChatApp.Client
```

1. Sunucuda portu (varsayılan 5000) kontrol edip **Sunucuyu Başlat**'a basın.
2. İstemcide sunucu adresini (aynı bilgisayarda `127.0.0.1`), portu ve bir kullanıcı adı girip **Bağlan**'a basın.
3. İkinci istemciyi farklı bir kullanıcı adıyla bağlayın ve mesajlaşın.

Başka bir bilgisayardan bağlanmak için istemciye sunucu bilgisayarın IP adresini girin (sunucu penceresinin altında listelenir). Gerekirse Windows Güvenlik Duvarı'nda ilgili porta izin verin.

## Özellikler
- Aynı bilgisayarda veya yerel ağda çalışan sunucu ve çoklu istemci
- Kullanıcı adıyla bağlanma (aynı ad iki kez kullanılamaz, boşluk içeremez)
- Gönderilen ve alınan mesajlar zaman bilgisiyle gösterilir
- **Bağlan**, **Gönder** ve **Bağlantıyı Kes** işlevleri
- Bağlantı hataları (sunucu kapalı, zaman aşımı, yanlış adres, bağlantı kopması) uygulama kapanmadan kullanıcıya bildirilir
- Sunucu tarafında bağlı istemcilerin adı, adresi ve bağlanma zamanı listelenir; sunucu günlüğü tutulur
- Kullanıcıların katılma/ayrılma bildirimleri ve istemcide çevrimiçi kullanıcı listesi
- **Özel mesaj:** `/w kullanıcı mesaj` yazarak tek kişiye mesaj gönderme (isteğe bağlı geliştirme)
- Birden fazla istemci aynı odada (herkese açık sohbet) bulunur (isteğe bağlı geliştirme)

## Proje Yapısı
```
ChatApp.Core/              # Ortak sınıf kütüphanesi (arayüzden bağımsız)
├── ChatMessage.cs         # Satır tabanlı JSON mesaj modeli
├── ChatProtocol.cs        # Kullanıcı adı kuralları, özel mesaj ayrıştırma
├── ChatServer.cs          # TcpListener, istemci oturumları, yayın
├── ChatClient.cs          # TcpClient, bağlan/gönder/al, hata yönetimi
└── ChatException.cs
ChatApp.Server/            # Sunucu Windows Forms uygulaması
ChatApp.Client/            # İstemci Windows Forms uygulaması
```
Ağ iletişimi ve sohbet kuralları `ChatApp.Core` içindedir; iki form uygulaması yalnızca arayüzü yönetir.
Her istemci için ayrı bir `async` döngü çalışır ve olaylar arayüze `BeginInvoke` ile aktarılır.

## Ekran Görüntüleri
![Sunucu ve istemciler](ChatApp/ekran1.png)
![Sohbet penceresi](ChatApp/ekran2.png)

## Bilinen Sınırlamalar / Geliştirme Notları
- İletişim şifreli değildir (düz TCP); yalnızca ders kapsamında, güvenilir yerel ağda kullanılmalıdır.
- Sunucu, istemciden gelen mesajları görür ve günlüğe yazar; bu bir sohbet sunucusunun doğal davranışıdır.
- Mesaj geçmişi dosyaya kaydedilmez (isteğe bağlı geliştirme olarak eklenebilir).
- Tek bir ortak oda vardır; birden fazla oda desteklenmez.
