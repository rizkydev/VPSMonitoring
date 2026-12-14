# VPS Monitoring Desktop

Desktop app untuk memantau dan merawat VPS Linux lewat SSH — tanpa membuka web console provider.
Semua data diambil **on-demand**: tidak ada polling, tidak ada background loop, tidak ada agent yang
dipasang di server.

[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](./LICENSE)
[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4.svg)](https://dotnet.microsoft.com/)
[![.NET MAUI](https://img.shields.io/badge/.NET%20MAUI-Hybrid-7C3AED.svg)](https://learn.microsoft.com/dotnet/maui/)
[![Platform](https://img.shields.io/badge/platform-Windows%20%7C%20macOS-0A7EA4.svg)](#requirements)

---

## Kenapa aplikasi ini

Login SSH hanya untuk melihat CPU, mengecek service mati, atau memperbarui package itu merepotkan.
Aplikasi ini menyatukan pekerjaan harian tersebut dalam satu jendela:

- **Satu tombol** mengumpulkan semua metrik dalam satu sesi SSH.
- **Aman secara default**: aksi destruktif (update, autoremove, reboot) selalu lewat konfirmasi,
  dengan perintah aslinya ditampilkan sebelum dijalankan.
- **Tanpa agen**: cukup SSH yang memang sudah aktif di VPS.

---

## Fitur

### Dashboard
- Metrik CPU, memory, storage, uptime + load average (ring gauge, ambang warna 70/90%).
- Daftar **butuh perhatian**: reboot tertunda, security update, service gagal, disk ≥ 90%, UFW nonaktif.
- Multi-disk dengan urutan `% tertinggi/terendah` dan `nama A–Z/Z–A`.
- Website yang di-hosting (badge SSL, klik untuk membuka browser), status 14 service umum
  (aktif dulu, lalu nama A–Z), UFW + port terbuka, container Docker, daftar package
  (cari + filter kategori).

### System Updates
- **Health banner** yang menyimpulkan keadaan: belum dicek, gagal, reboot diperlukan,
  security update, pembaruan biasa, atau sudah terbaru.
- **Update** — tiga metode dengan perintah yang terlihat: `apt-get upgrade`,
  `apt full-upgrade`, atau pilih package sendiri (`apt install --only-upgrade`).
  Daftar package urut nama, filter security, tombol *hold* per package, dan chip package
  yang sedang ditahan.
- **Cache** — penjelasan `apt clean` + `apt update`, plus pratinjau pembersihan (dry run):
  ukuran cache, package yatim (`autoremove`), dan kernel lama vs kernel aktif.
- **Reboot** — pilihan tunda 1/5/15 menit, checklist dampak, countdown, dan **Batalkan Reboot**
  yang benar-benar menjalankan `shutdown -c`.
- **Service perlu restart** — deteksi `needrestart` setelah update library, dengan aksi restart.
- **Konfirmasi berbasis risiko** — menyentuh `linux-image*`, `systemd`, `libc6`,
  `openssh-server`, atau `grub*` mewajibkan Anda mengetik nama host.
- Progres tampil sebagai log streaming di panel samping (bukan modal yang memblokir),
  dan proses tetap berjalan walau Anda pindah halaman.

### Jejak pemakaian
- Aktivitas terakhir tiap service dari `journalctl` + baseline lokal aplikasi,
  dengan ambang **idle 15 hari**.
- Bila process accounting aktif (`acct`/`psacct`), aplikasi juga menunjukkan package manual
  yang binary-nya **tidak pernah tercatat dieksekusi**.
- Disajikan sebagai *bukti*, bukan vonis — batasannya ditulis di UI.

### Riwayat
- Timeline operasi lokal: update, cache, autoremove, hold/unhold, restart service, reboot.
- **Riwayat apt dari server** (`/var/log/apt/history.log`), termasuk update yang dijalankan
  manual lewat SSH.

### Pertama kali jalan
- Form koneksi SSH dengan test sebelum simpan (host, port, password atau private key).
- Kredensial disimpan lewat **SecureStorage** (Windows Credential Manager / macOS Keychain).
- Private key diburamkan saat field tidak fokus.

---

## Tech stack

| Lapisan | Teknologi |
|---|---|
| UI | .NET MAUI Hybrid — Blazor WebView + Bootstrap 5.3.3, CSS token `--sx-*` |
| Runtime | .NET 10 |
| SSH | [SSH.NET](https://github.com/sshnet/SSH.NET) 2026.0.0 |
| Penyimpanan | MAUI SecureStorage + JSON lokal (log & baseline pemakaian) |
| Packaging | Inno Setup 6 |

---

## Requirements

- Windows 10/11 (target utama, teruji) atau macOS 14+ (target tersedia, belum diuji)
- [.NET 10 SDK](https://dotnet.microsoft.com/download) + workload MAUI
  (`dotnet workload install maui-windows`)
- VPS Linux dengan SSH aktif dan akses `root`/`sudo`
- Fitur update/cleanup memakai `apt` → Debian/Ubuntu (RHEL/Arch belum didukung)

---

## Build & run

```powershell
# restore + build target Windows
dotnet build "VPS Monitor Desktop App.csproj" -f net10.0-windows10.0.19041.0
```

Jalankan dari Visual Studio/Rider (profil `Windows Machine`) atau langsung:

```powershell
& ".\bin\Debug\net10.0-windows10.0.19041.0\win-x64\VPS Monitor Desktop App.exe"
```

### Membuat installer

```powershell
# 1. publish (framework-dependent)
dotnet publish -f net10.0-windows10.0.19041.0 -c Release -r win-x64 `
  --self-contained false -p:PublishSingleFile=false -p:WindowsOnly=true

# 2. compile installer (butuh Inno Setup 6)
& "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" installer.iss
```

Hasil: `installer-output\VPSMonitoringDesktop-Setup-1.0.0.exe`.

> Catatan: installer menaruh aplikasi di `Program Files`, sehingga WebView2 dipaksa memakai
> user data folder di `%LOCALAPPDATA%\VPSMonitoringDesktop\WebView2Data` (lihat `MauiProgram.cs`).
> Tanpa itu, WebView2 gagal menulis cache dan jendela tampil hitam.

---

## Arsitektur

Satu project, tiga folder logis (clean architecture ringan):

```
VPS Monitor Desktop App/
├── Application/           # kontrak & DTO — tanpa dependency eksternal
│   ├── DTOs/              # SystemSnapshot, UpdateSummary, UsageReport, ...
│   ├── Interfaces/        # ISshService, IUpdateService, IUsageState, ...
│   └── Services/          # PackageCategorizer (pure logic)
├── Infrastructure/        # implementasi
│   ├── Ssh/               # SshNetService, SshMonitorService, SshUpdateService, ...
│   ├── Services/          # state singleton (snapshot, update, usage)
│   └── Storage/           # SecureStorage, JSON log & baseline
├── Components/            # presentasi (Blazor)
│   ├── Layout/            # MainLayout, NavMenu
│   ├── Pages/             # Home, Logs, Settings
│   └── Shared/            # UpdateCard, UsageEvidence, SxIcon, Gauge, ...
├── Platforms/             # kode platform MAUI
├── wwwroot/               # app.css (design system), index.html, app.js
└── MauiProgram.cs         # registrasi DI
```

Aturan dependency: `Components → Application + Infrastructure`,
`Infrastructure → Application`, `Application → nothing`.

State proses (cek snapshot, update, pemakaian) hidup di singleton service, sehingga
operasi panjang tidak ikut ter-cancel saat berpindah halaman.

---

## Apa yang dijalankan di server

Satu sesi SSH per aksi, lalu koneksi ditutup.

| Aksi | Perintah |
|---|---|
| Cek sekarang | `top`, `nproc`, `free`, `df`, `uptime`, `/etc/os-release`, `dpkg-query`, `systemctl is-active`, grep config nginx/apache, `docker ps`, `ufw status`, `ss` |
| Cek update | `apt-get update`, `apt list --upgradable`, cek `/var/run/reboot-required`, `apt-mark showhold`, `needrestart -b` |
| Update | `apt-get upgrade -y` / `apt full-upgrade -y` / `apt install -y --only-upgrade <pkg>` |
| Cache & cleanup | `apt clean`, `apt update`, `apt-get -s autoremove` (dry run), `apt-get autoremove --purge -y` |
| Reboot | `shutdown -r +N` dan `shutdown -c` untuk membatalkan |
| Jejak pemakaian | `journalctl -u <unit> -n1 -o short-unix`, `lastcomm`, `dpkg-query`, `dpkg -L` |

Tidak ada perintah yang berjalan otomatis atau terjadwal.

---

## Keamanan

- Kredensial tidak pernah ditulis ke file konfigurasi aplikasi — disimpan di OS keychain.
- Password/private key tidak di-log.
- Semua aksi destruktif butuh konfirmasi; sebagian butuh mengetik nama host.
- Aplikasi tidak membuka port, tidak menjalankan server lokal, dan tidak mengirim data ke mana pun.

Yang perlu Anda sadari:

- Siapa pun yang bisa membuka sesi Windows/macOS Anda bisa memakai kredensial tersimpan.
- `apt full-upgrade` dan `autoremove --purge` bisa menghapus package. Baca daftar yang ditampilkan
  sebelum menekan konfirmasi, dan pastikan backup/snapshot provider tersedia.
- Update kernel/systemd/openssh dapat memutus sesi SSH yang sedang berjalan.

---

## Batasan saat ini

- Update & cleanup hanya untuk Debian/Ubuntu (`apt`). RHEL/Arch belum.
- Satu profil server (belum multi-server).
- Bukti pemakaian bergantung pada riwayat journal server dan, untuk package, pada `acct`/`psacct`.
- Target macOS tersedia di `csproj` tetapi belum diuji runtime.

Rencana lanjutan (detail di [`docs/redesign-system-updates.md`](docs/redesign-system-updates.md)):
maintenance window, SSL expiry checker, multi-server profile, delta antar snapshot,
health score, notifikasi webhook, export laporan, dukungan RHEL/Arch.

---

## Lisensi

[MIT](./LICENSE).

Proyek ini alat bantu operasional, bukan layanan monitoring 24/7. Gunakan dengan pemahaman
penuh atas perintah yang dijalankan di server Anda.
