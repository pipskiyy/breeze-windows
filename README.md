# Breeze for Windows — Panasonic AC Controller (`CS-HU10CKJ`)

Aplikasi desktop Windows yang ringan, ultra-clean (bergaya editorial teknis terinspirasi **Baseten** dengan permukaan putih/sage `#F5F8F4`, border hairline tajam, dan aksen emerald `#19E76E`), dan responsif untuk mengontrol AC **Panasonic Comfort Cloud** (termasuk seri **CS/CU-HU10CKJ** dengan Nanoe X, AI ECO, iAUTO-X, AEROWINGS, & Inside Cleaning).

Dibangun menggunakan **.NET 8 (WinForms + Native System Tray + Microsoft Edge WebView2)** sehingga sangat ringan (~35–45 MB RAM, tanpa bundel Chromium terpisah seperti Electron) dengan animasi micro-interaction 60fps.

## Fitur Utama

- **System Tray Popover Minimalis** (klik kiri ikon Breeze di pojok kanan bawah taskbar):
  - Kontrol Power On/Off, suhu ruangan (Indoor) & luar (Outdoor)
  - Ilustrasi AC Panasonic beranimasi dengan aliran udara dinamis sesuai kecepatan kipas, swing, dan partikel `nanoe X`
  - Slider target suhu presisi `0,5 °C` (16°–30°C) dengan tombol `-` / `+`
  - Kontrol cepat: Mode (`Cool`, `iAUTO-X`, `Auto`, `Dry`, `Fan`), Kipas (`Auto`, `Level 1–5`), `Quiet / Powerful`, `AEROWINGS Swing`
  - Toggle `AI ECO`, `nanoe X`, `Inside Cleaning`, dan **Preset Cepat** (`Tidur Nyaman`, `Kerja Fokus`, `Cepat Dingin`, `Hemat Daya`, `Murni Udara`)
- **Jendela Dashboard Reguler (`Breeze · Suhu & Energi`)** (klik `Dashboard` di popover atau double-click ikon tray):
  - Tab **Ringkasan** (kontrol langsung + ringkasan harian) dan tab **Panasonic** (analitik penuh)
  - Filter periode **Per jam** & **Per hari**, pemilih tanggal, dan input **Tarif estimasi PLN (`Rp/kWh`)**
  - Grafik interaktif **Suhu rata-rata** (Indoor / Outdoor / Target dengan celah data kosong & filter seri)
  - Grafik batang interaktif **Energi per periode** (`kWh` / `IDR`)
  - Tabel **Detail per jam / per hari** lengkap dengan catatan lokal Breeze untuk status `Quiet` dan `ECO`
- **Autentikasi Panasonic Comfort Cloud App 5.x Asli**:
  - Login resmi via **Auth0 OAuth2 PKCE** di jendela WebView2 (mendukung 2FA/MFA, Guardian, dan reCAPTCHA tanpa scraping rapuh)
  - Penandatanganan header `X-CFC-API-KEY` dinamis (`initialize_android.json` + RSA-OAEP SHA-256)
  - Penyimpanan token terenkripsi dengan **Windows DPAPI** (`%APPDATA%\Breeze\session.dat`)
  - **Mode Demo** aktif secara default sehingga UI bisa langsung dicoba sebelum login Panasonic ID

## Cara Menjalankan di Windows

### Opsi 1: Langsung jalankan hasil build (`dist/Breeze-win-x64`)
1. Pastikan Windows 10/11 memiliki **Microsoft Edge WebView2** (sudah terpasang bawaan di Windows 11 & sebagian besar Windows 10) dan **.NET 8 Desktop Runtime**.
2. Jalankan `Breeze.exe` (klik ganda).
3. Ikon **Breeze** akan muncul di System Tray; klik ikon untuk membuka kontrol cepat, lalu klik ikon **Settings (⚙) → Login dengan Panasonic ID** untuk menghubungkan akun Comfort Cloud kamu.

### Opsi 2: Build sendiri dari source code di Windows
```powershell
# Jalankan langsung (dev)
dotnet run

# Build versi ringan (.exe + folder)
.\build.ps1

# Build versi standalone (tanpa perlu install .NET 8 Runtime)
.\build.ps1 -SelfContained
```
