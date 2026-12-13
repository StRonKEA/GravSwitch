# GravSwitch

Google Antigravity IDE'de hesap değiştirirken her seferinde çıkış yapıp mail, şifre ve doğrulama koduyla uğraşmamak için küçük bir Windows aracı. Kayıtlı hesapların oturum bilgisini değiştirip IDE'yi doğrudan yeni hesapla yeniden açar.

Harici bir kurulum gerektirmez; Windows'taki yerleşik .NET Framework 4.8 ile derlenen tek bir `.exe` dosyasıdır.

## Kullanım

1. [Releases](../../releases) sayfasından `GravSwitch.exe` dosyasını indirip bir klasöre koy.
2. Antigravity'de kullanmak istediğin ilk hesaba giriş yap.
3. `GravSwitch.exe` uygulamasını aç ve **Mevcut hesabı kaydet** butonuna bas.
4. Diğer hesapların için de birer kez aynı işlemi tekrarla.
5. Geçiş yapmak istediğinde listeden hesabı seçip **Seçili hesaba geç** de (veya üzerine çift tıkla).

## Nasıl çalışır?

Bir hesaba geçerken şu sırayı izler:

1. Seçilen profil dosyasının bozuk olmadığını ve hedef hesaba ait olduğunu doğrular.
2. Açık olan `Antigravity.exe` penceresini nazikçe kapatır, kalan `language_server*` süreçlerini temizler.
3. Kapanan aktif hesabın güncel oturumunu kendi profiline yedekler.
4. Windows Credential Manager (`gemini:antigravity*`) kaydını ve varsa `.gemini` JSON dosyalarını güncelleyip geri okuyarak doğrular.
5. Antigravity'yi yeni hesapla hemen yeniden başlatır.

Kapatma, yazma veya yeniden başlatma adımlarından biri başarısız olursa önceki oturum otomatik olarak geri yüklenir.

## Dosyalar nerede tutulur?

| Veri | Konum |
|---|---|
| Kayıtlı profiller (`wincred.bin`, `wincred.bin.bak`, `profile.json`) | `auth_profiles\` (exe'nin yanında) |
| Aktif oturum | Windows Credential Manager (`gemini:antigravity*`) |
| Oturum JSON dosyaları (varsa) | `%USERPROFILE%\.gemini\` |

Profiller exe'nin yanında durduğu için klasörü başka bir yere taşıdığında kayıtlı hesapların da taşınır.

> **Not:** `wincred.bin` dosyaları OAuth yenileme token'larını düz metin olarak tutar. `auth_profiles\` klasörünü kimseyle paylaşma, sıkıştırıp gönderme veya git deposuna ekleme.

## Kendin derlemek için

Windows 10 veya 11 üzerinde yerleşik `csc.exe` ile derlenir:

```bat
build.cmd
```

Çıktı `dist\GravSwitch.exe` olarak oluşur. Testleri çalıştırmak için:

```bat
tests\run-tests.cmd
```

## Notlar

- Sadece Windows içindir.
- Kota takibi yapmaz; ne zaman geçeceğine sen karar verirsin.
- Geçiş sırasında IDE yeniden başlatıldığı için devam eden üretim durur.

## Lisans

[MIT](LICENSE)
