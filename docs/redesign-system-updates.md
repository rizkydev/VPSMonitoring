# Redesign UI/UX — fokus System Updates

Catatan kerja untuk iterasi desain dashboard. Berisi referensi, keputusan desain,
alur baru tiap tab, dan daftar fitur yang direkomendasikan untuk iterasi berikutnya.

---

## 1. Referensi yang dipakai

Pola diambil dari tool yang sudah terbukti dipakai untuk operasi server, bukan dari
template dashboard generik:

| Sumber | Pola yang diadopsi |
|---|---|
| **Cockpit** (cockpit-project.org) | Banner di atas halaman berisi jumlah package yang butuh reboot + daftar package-nya, dengan aksi eksplisit (`Reboot system…` / tunda). Kami pakai sebagai *health banner* di kartu System Updates. |
| **CloudPanel / RunCloud** | Overview card per metrik (CPU, RAM, disk) dengan angka besar + label kecil; aksi server (restart, update) dikumpulkan dalam satu panel, bukan tersebar. |
| **Netdata** | Warna status semantik (ok/warn/crit) konsisten di seluruh halaman, dan metrik memakai angka tabular agar tidak "goyang" saat refresh. |
| **Uptime Kuma** | Status pill dengan dot, dipakai untuk service, firewall, dan status server di header. |
| **Portainer** | Daftar container ringkas: nama + image + port sebagai chip. |
| **KDE Discover / GNOME Software** | Alur update bertahap: lihat daftar → pilih → konfirmasi → progres → hasil, dengan progres yang tetap terlihat (bukan modal yang menutupi). |
| **unattended-upgrades / apt** | Istilah dan konsekuensi ditulis apa adanya: `apt-get upgrade` vs `apt full-upgrade`, `apt clean`, `shutdown -r +N`, supaya user tahu perintah yang jalan. |

Prinsip yang dipakai:

1. **Satu pertanyaan per layar**: "apa yang perlu saya lakukan sekarang?" — dijawab oleh daftar *attention* di atas metrik.
2. **Aksi destruktif butuh konfirmasi + pratinjau perintah**, tapi progresnya jangan memblokir UI.
3. **Angka dulu, hiasan belakangan**: angka besar, satuan jelas, `font-variant-numeric: tabular-nums`.
4. **Konsisten**: satu set token warna/radius/spacing untuk semua halaman.

---

## 2. Design system

Token di `wwwroot/app.css` (`--sx-*`), dipetakan ke variabel Bootstrap 5.3
(`--bs-body-bg`, `--bs-primary`, dst) supaya komponen Bootstrap ikut palet tanpa override per-komponen.

| Token | Nilai | Fungsi |
|---|---|---|
| `--sx-bg` | `#0a0e14` | latar halaman |
| `--sx-surface` / `--sx-surface-2` | `#121a25` / `#17202d` | kartu dan elemen di dalam kartu |
| `--sx-border` | `rgba(148,163,184,.14)` | garis tipis 1px |
| `--sx-accent` | `#38bdf8` | aksi utama, fokus |
| `--sx-ok` / `--sx-warn` / `--sx-danger` | `#34d399` / `#fbbf24` / `#f87171` | status |
| `--sx-radius-lg` | `18px` | kartu |

Primitif global: `.sx-page`, `.sx-card`, `.sx-pill`, `.sx-seg`, `.sx-option`,
`.sx-attention`, `.sx-metrics`, `.sx-empty`, `.sx-chip`, `.sx-term`, `.sx-danger-zone`.
Detail per komponen tetap di `*.razor.css`.

Ikon: komponen `SxIcon` (stroke SVG, 24×24 viewBox) — emoji hanya dipakai di teks
naratif, bukan di kontrol UI, supaya tinggi baris dan warna konsisten.

---

## 3. Yang berubah per area

### Shell
- Header sticky dengan blur, brand mark, nav pill, dan **status server langsung**
  (Online/Offline/Memeriksa + "x menit lalu") dari `ISnapshotCheckState` dan `IUpdateState`.
- Indikator "Proses update berjalan" muncul di header saat `IUpdateState.IsBusy`,
  jadi user tahu proses masih jalan walau sudah pindah halaman.

### Dashboard
- Urutan baru: **ringkasan → yang butuh perhatian → metrik → System Updates → sisanya**.
- Daftar *attention* (klik untuk lompat ke tab terkait): reboot diperlukan, security update,
  service gagal, disk ≥90%, UFW nonaktif.
- Metrik memakai ring gauge 76px + meta (core, GB, load) dan bar load average 1/5/15.
- Kartu disk tambahan hanya muncul kalau mount > 1.

### Logs
- Timeline dengan filter (Semua/Update/Cache/Reboot/Cek), label aksi yang benar untuk
  `force-upgrade`, `install-by-name`, `cache`, `cancel-reboot`.
- Hapus semua pakai konfirmasi inline (tidak lagi memanggil dialog `confirm` browser).

### Settings
- Dua kolom: form di kiri, kartu penjelasan ("cara kerja", "yang dibutuhkan") di kanan.
- Pemilihan metode auth pakai kartu opsi (bukan tombol radio bergaya tombol).

---

## 4. System Updates — alur baru

Satu kartu, tiga tab. Header kartu selalu menampilkan waktu cek terakhir + tombol `Cek Ulang`.
Di bawah header ada **health banner** yang menyimpulkan keadaan:

| Kondisi | Tampilan | Aksi utama |
|---|---|---|
| belum ada data | netral | `Cek sekarang` |
| error | merah + pesan | `Cek sekarang` |
| reboot required | kuning | `Buka Reboot` |
| security update > 0 | kuning | `Update sekarang` |
| update biasa | biru | `Update sekarang` |
| up to date | hijau | — |

### Tab Update
1. **Pilih cara update** — tiga kartu opsi, masing-masing menampilkan perintah aslinya:
   - `Aman` → `apt-get upgrade -y` (disarankan, tidak menghapus package)
   - `Force full-upgrade` → `apt full-upgrade -y` (bisa menghapus package obsolete)
   - `Pilih package` → `apt install -y --only-upgrade <nama…>`
2. **Daftar package** — cari, filter "hanya security", badge `SEC`, versi `lama → baru`.
   Mode "Pilih package" mengaktifkan checkbox + `Pilih semua` / `Kosongkan`.
3. **Action bar** menampilkan perintah yang akan dijalankan + konsekuensinya, lalu tombol aksi
   dengan jumlah package. Konfirmasi memuat perintah, jumlah package, dan risiko force upgrade.

### Tab Cache
- Menjelaskan tiga langkah (`apt clean`, `apt update`, `apt list --upgradable`) dan kapan perlu dipakai.
- Tombol `Bersihkan & Refresh` menjalankan alur lama (`RefreshAptCacheAsync`) lalu otomatis
  menyegarkan daftar pembaruan.

### Tab Reboot
- Danger zone: daftar package yang menunggu restart, pilihan tunda **1 / 5 / 15 menit**,
  checklist dampak (website down ±30–60 detik, SSH putus, service restart, auto-detect online).
- Setelah perintah dikirim: **countdown `mm:ss`** dan tombol **Batalkan Reboot** yang benar-benar
  menjalankan `shutdown -c` (`IServerControlService.CancelRebootAsync`), bukan menyuruh user buka terminal.
- Status polling ditampilkan sebagai strip (info/ok/warn/danger) di bawah panel.

### Panel proses
- Menggantikan modal progres: panel terminal di sisi kanan kartu, log streaming, tombol copy,
  timer berjalan, dan ringkasan hasil (`N package di-upgrade`, badge reboot diperlukan, `Cek ulang`).
- Proses tetap berjalan saat user pindah halaman karena state ada di singleton `UpdateState`.

---

## 5. Perubahan kode pendukung

| File | Perubahan |
|---|---|
| `Application/Interfaces/IServerControlService.cs` | tambah `CancelRebootAsync` |
| `Infrastructure/Ssh/SshServerControlService.cs` | implementasi `shutdown -c` |
| `Application/Interfaces/IUpdateState.cs` | tambah `RebootScheduledFor`, `CancelRebootAsync`, `RebootAsync(config, delayMinutes)`, rename `RebootStatusClass` → `RebootStatusTone` |
| `Infrastructure/Services/UpdateState.cs` | countdown/tunda reboot, pembatalan, status berbasis tone, log aksi `cache` & `cancel-reboot` |
| `Components/Shared/SxIcon.razor` | set ikon stroke baru |
| `wwwroot/app.js` | `sxScrollLog`, `sxCopy` (dua fungsi kecil, tanpa dependency) |
| `wwwroot/index.html` | splash loader, panel diagnostic dipindah jadi chip kecil kanan bawah |

---

## 6. Rekomendasi fitur lanjutan

Diurutkan berdasarkan nilai UX per usaha.

### P1 — langsung terasa
1. **`needrestart` / service yang perlu restart setelah update.** Setelah `libssl`/`glibc` naik,
   banyak service masih memakai library lama. Jalankan `needrestart -b` dan tampilkan daftar
   service yang perlu restart di panel hasil, dengan tombol `Restart service`.
2. **Riwayat `apt` dari server.** Baca `/var/log/apt/history.log` supaya tab Logs bisa
   membedakan "diubah dari aplikasi ini" vs "diubah manual via SSH".
3. **Pratinjau `autoremove` & ukuran cache.** `apt-get -s autoremove` dan `du -sh /var/cache/apt/archives`
   ditampilkan di tab Cache sebelum dibersihkan.
4. **Hold/unhold package.** Tandai package agar dikecualikan dari update (mis. kernel pinning),
   disimpan lokal per server.
5. **Maintenance window.** Jadwalkan update/reboot di jam tertentu (mis. 03:00) dengan konfirmasi,
   memakai `at`/`systemd-run` di server, bukan timer di aplikasi.
6. **Konfirmasi berbasis risiko.** Kalau package yang di-update mengandung `linux-image`,
   `systemd`, atau `openssh-server`, naikkan tingkat konfirmasi (ketik nama host).

### P2 — melengkapi monitoring
7. **SSL expiry checker** (sudah ada di backlog) — `openssl s_client` per domain di kartu Website,
   badge `SSL 12 hari lagi`.
8. **Multi-server profile** — dropdown server + perbandingan cepat, kredensial per profil di SecureStorage.
9. **Delta antar snapshot** — "RAM +1.2 GB sejak cek terakhir", "2 container baru".
10. **Health score ringkas** di header (mis. 92/100) dari disk, service gagal, update tertunda, firewall.
11. **Notifikasi keluar** (webhook/email/Telegram) setelah update atau reboot selesai — opsional, tetap on-demand.
12. **Export laporan** PDF/Markdown dari snapshot + log terakhir untuk arsip.

### P3 — nice to have
13. **Kernel/livepatch info**: tampilkan versi kernel berjalan vs terpasang (relevan untuk Canonical Livepatch).
14. **Search global** (package, service, domain) dengan `Ctrl+K`.
15. **Shortcut keyboard**: `Ctrl+R` cek sekarang, `Ctrl+1..3` pindah tab System Updates.
16. **Mode terang** opsional; saat ini dark-only dan itu konsisten dengan konteks operasi server.
17. **Dukungan RHEL/Arch** untuk tab Update (`dnf`, `pacman`) — enum `OsFamily` sudah ada,
    tinggal pemilihan perintah per family.

### Catatan keamanan
- Simpan aturan: tidak ada polling latar belakang; semua aksi berasal dari klik eksplisit.
- `Force full-upgrade` sebaiknya selalu menampilkan saran backup/snapshot provider sebelum lanjut.
- Jangan pernah menampilkan isi private key di UI setelah disimpan (saat ini textarea masih bisa
  dimuat ulang dari SecureStorage; pertimbangkan placeholder "•••• tersimpan" + tombol ganti).

---

## 7. Usulan: pembersihan service & package yang tidak terpakai

Ide: tampilkan service/package yang "sudah lama tidak dipakai" (mis. > 15 hari)
supaya bisa dihapus dari dashboard.

### Realitas data di Linux

Sistem tidak menyimpan "terakhir dipakai" untuk service maupun package:

| Yang ingin diketahui | Yang benar-benar tersedia di server |
|---|---|
| Service terakhir dipakai | `systemctl show -p ActiveEnterTimestamp,ExecMainStartTimestamp,CPUUsageNSec` (kapan **start**, bukan kapan dipakai); `journalctl -u <unit> -n1 -o short-iso` (log terakhir); untuk web service: timestamp terakhir di access log nginx/apache |
| Package terakhir dipakai | mtime `/var/lib/dpkg/info/<pkg>.list` ≈ tanggal install; `atime` binary di `/usr/bin` **tidak reliable** (`relatime`/`noatime`) |
| Installer/sampah disk | `du -sh /var/cache/apt/archives`, `journalctl --disk-usage`, `docker system df`, `snap list --all` (revisi lama) |

Kesimpulan: fitur ini harus diposisikan sebagai **bukti pemakaian (evidence)**, bukan
klaim "tidak terpakai". Untuk jendela 15 hari yang akurat, aplikasi perlu **baseline
lokal**: simpan `firstSeen` / `lastSeen` per service & package di JSON lokal, lalu
gabungkan dengan bukti dari server.

### Rancangan: tab "Cleanup" di kartu System Updates

Empat kelompok, dari paling aman ke paling berisiko:

| Kelompok | Deteksi | Aksi | Risiko |
|---|---|---|---|
| Cache apt | `du -sh /var/cache/apt/archives` | `apt clean` | nihil (sudah ada di tab Cache) |
| Log & Docker | `journalctl --disk-usage`, `docker system df` | `journalctl --vacuum-time=15d`, `docker image prune -a --filter until=336h` | rendah |
| Kernel lama & autoremove | `uname -r`, `dpkg -l 'linux-image-*'`, `apt-get -s autoremove` | `apt-get autoremove --purge` (kecuali kernel berjalan) | sedang |
| Service / package tak terpakai | baseline lokal + `ActiveEnterTimestamp`, last journal entry, access log, `apt-mark showmanual` | `systemctl disable --now` lalu `apt-get purge` | tinggi |

### Guardrail wajib

- **Dry run dulu**: tampilkan perintah + perkiraan ruang yang dibebaskan sebelum eksekusi.
- **Allowlist keras**: `ssh`, `ssh.socket`, `systemd-*`, `networking`, `dbus`, `cron`,
  `ufw`, dan web server yang masih punya site aktif tidak boleh dihapus.
- **Konfirmasi ketik nama**: untuk purge package, user mengetik nama package/host.
- **Satu per satu**: tidak ada bulk delete; setiap aksi masuk log yang sama dengan update.
- **Bisa dipulihkan**: simpan nama package + versi sebelum purge supaya bisa `apt install <pkg>=<versi>`.
- **Kernel berjalan** dan package `linux-image-generic` yang sedang dipakai selalu ditandai hold.

### Urutan implementasi yang disarankan

1. Grup 1–2 (cache, journald, docker prune) — aman, langsung menghemat disk, tanpa baseline.
2. Grup 3 (kernel lama + autoremove) — butuh parsing `dpkg -l` dan proteksi kernel aktif.
3. Grup 4 (service/package) — butuh `ICleanupState` + penyimpanan baseline lokal
   (`firstSeen`/`lastSeen`) yang menumpang di `JsonUpdateLogService` atau file JSON baru.

Estimasi: grup 1–2 sekitar satu iterasi; grup 3 satu iterasi; grup 4 dua iterasi
(karena butuh baseline + UI review per item).

### Status implementasi (rekomendasi P1)

| # | Fitur | Status |
|---|---|---|
| 1 | `needrestart` → daftar service yang perlu restart + tombol restart | ✅ `SshUpdateService.GetPendingRestartsAsync` (dibaca saat check) + `RestartServicesAsync` |
| 2 | Riwayat apt dari server | ✅ kartu "Riwayat apt di server" di halaman Logs (`/var/log/apt/history.log`) |
| 3 | Pratinjau autoremove + ukuran cache | ✅ blok "Pratinjau pembersihan" di tab Cache (dry run) + aksi autoremove dengan konfirmasi dua langkah |
| 4 | Hold / unhold package | ✅ chip "Ditahan" (klik untuk lepas) + tombol shield per package untuk menahan |
| 5 | Maintenance window | ⏸ belum — butuh `systemd-run`/`at` + sudo, dan bentrok dengan prinsip on-demand; dijadwalkan terpisah |
| 6 | Konfirmasi berbasis risiko | ✅ package `linux-image*`, `systemd`, `libc6`, `openssh-server`, `grub*`, `docker-ce`, `containerd`, `sudo` memaksa user mengetik nama host |

Catatan teknis: `UpdateSummary` sekarang membawa `HeldPackages` dan `PendingRestarts`, jadi keduanya ikut terisi pada setiap "Cek Ulang" tanpa sesi SSH tambahan. Pratinjau pembersihan dimuat terpisah (lazy saat tab Cache dibuka) karena `apt-get -s autoremove` lebih berat.

P2/P3 (SSL expiry, multi-server, delta snapshot, health score, notifikasi, export, kernel info, search, shortcut, light mode, RHEL/Arch) belum dikerjakan.

---

## 8. Jejak pemakaian (terimplementasi)

Fitur "berapa lama tidak dipakai" diimplementasikan sebagai **bukti pemakaian**, bukan vonis.
Kartu **Jejak Pemakaian** di dashboard (di bawah Service Status), dipindai on-demand.

### Sumber bukti

| Bukti | Perintah server | Catatan |
|---|---|---|
| Aktivitas terakhir service | `journalctl -u <unit> -n1 -o short-unix` | Epoch (tidak tergantung locale). Unit tanpa entri → "tidak diketahui". |
| Baseline lokal | file `usage_baseline.json` di `AppDataDirectory` | Aktivitas terakhir yang pernah diamati aplikasi; menutup celah saat journal server dirotasi. Label "lokal" muncul di UI. |
| Binary package pernah dieksekusi | `lastcomm` (process accounting) | Butuh `acct`/`psacct` di server. Nama command di pacct lama dipotong ~15 karakter → pencocokan juga pakai prefix. |
| Kandidat package | `dpkg-query -W -f='${Installed-Size} ${Package}'` + `apt-mark showmanual` + `dpkg -L` | Diambil 60 package manual terbesar, maksimal 3 binary per package. |

Ambang "tidak aktif" = **15 hari** (`IdleThresholdDays` di `UsageEvidence.razor`).
Satu sesi SSH untuk seluruh pemindaian (`SshServerUsageService`), batas waktu 120 detik.

### Batasan yang ditampilkan ke user

- Package bisa dipakai lewat library, bukan binary → "tidak tercatat" bukan berarti aman dihapus.
- Service tanpa log tetap bisa melayani request (mis. socket activation).
- Tanpa `acct`, bukti package tidak tersedia; UI menampilkan cara memasangnya, bukan menyembunyikan.

### File

| File | Isi |
|---|---|
| `Application/DTOs/UsageReport.cs` | `UsageReport`, `ServiceUsage`, `PackageUsage` |
| `Application/Interfaces/IUsageState.cs` | `IServerUsageService`, `IUsageBaselineStore`, `IUsageState` |
| `Infrastructure/Ssh/SshServerUsageService.cs` | skrip pengumpul + parser |
| `Infrastructure/Storage/JsonUsageBaselineStore.cs` | baseline JSON (atomic write) |
| `Infrastructure/Services/UsageState.cs` | merge journal + baseline, simpan baseline |
| `Components/Shared/UsageEvidence.razor` | kartu UI |

### Langkah berikutnya (kalau mau lebih dalam)

- Pakai `psacct` untuk **tanggal** eksekusi terakhir (bukan hanya ada/tidak), dengan membaca
  `lastcomm` per binary dan menyimpan `lastSeen` di baseline.
- Access log nginx/apache per domain → "website tanpa request 15 hari".
- Gabungkan dengan grup 4 pada bagian 7 (aksi `systemctl disable --now` + `apt purge`)
  memakai data bukti ini, dengan allowlist dan konfirmasi ketik nama.

---

## 9. Perawatan service + deteksi "tidak terpasang" (terimplementasi)

Menjawab pertanyaan "service mana yang boleh dihapus": aplikasi menyediakan aksinya, tetapi
dengan pratinjau dan guardrail — bukan tombol bebas.

### Deteksi status yang benar

`systemctl is-active` mengembalikan `inactive` **juga** untuk unit yang tidak terpasang, jadi
sebelumnya "mati" dan "tidak ada" tampak sama. Probe snapshot sekarang mengecek keberadaan
unit (`systemctl list-unit-files` + file `/etc|/lib|/usr/lib/systemd/system/<unit>.service`)
dan mengirim `nama=state|installed`. UI membedakan **mati** vs **tidak terpasang**
(`ServiceStatus.IsInstalled`, badge putus-putus).

### Aksi

| Aksi | Perintah | Sifat |
|---|---|---|
| Nonaktifkan | `systemctl disable --now <unit>` | reversibel (`enable --now` untuk kembali) |
| Hapus permanen | `apt-get purge -y <package pemilik unit>` | destruktif — binary + config di `/etc` hilang |

Package pemilik di-resolve **saat eksekusi** (`systemctl show -p FragmentPath` → `dpkg -S`),
jadi purge tidak bergantung pada pratinjau yang mungkin sudah basi.

### Pratinjau (dry run, tidak mengubah server)

Satu sesi SSH: `systemctl show` (unit path, state, autostart), `dpkg -S` (package pemilik),
`systemctl list-dependencies --reverse`, `apt-cache rdepends --installed`, dan
`apt-get -s purge` (baris `Remv`/`Purg`) + `dpkg-query -W` untuk ukuran package.

### Guardrail

1. **Blocklist komponen inti** (`Application/Services/ProtectedServices.cs`): ssh/openssh,
   systemd, apt/dpkg, cron, sudo, dbus/udev, networkd/netplan, grub, kernel, ufw/fail2ban,
   snapd, dst. Ditolak dua kali: di state (UI) dan di service layer (SSH).
2. **Purge hanya untuk idle ≥ 15 hari** menurut jejak pemakaian; kalau belum pernah dipindai,
   purge diblokir dengan alasan yang terlihat di UI.
3. Hanya service **terpasang dan tidak aktif** yang muncul sebagai kandidat.
4. **Konfirmasi ketik nama host** sebelum purge.
5. Satu aksi dalam satu waktu; output perintah ditampilkan apa adanya.
6. **Audit trail**: setiap aksi masuk halaman Logs (`service-disable`, `service-purge`) dengan
   output lengkap dan filter "Service".

### Batasan yang perlu diketahui

- Aplikasi tidak memakai `sudo` interaktif: user SSH harus root (atau NOPASSWD).
- `apt-get purge` bisa menarik package lain lewat dependensi — semuanya terlihat di pratinjau
  sebelum konfirmasi.
- Service tanpa catatan journal dianggap "tidak ada bukti aktif"; purge tetap diizinkan tetapi
  tetap butuh konfirmasi ketik host.

### File

| File | Isi |
|---|---|
| `Application/DTOs/ServiceRemovalPreview.cs` | `ServiceRemovalPreview`, `ServiceRemovalResult` |
| `Application/Services/ProtectedServices.cs` | blocklist komponen inti (pure logic) |
| `Application/Interfaces/IServiceRemovalState.cs` | `IServiceRemovalService`, `IServiceRemovalState` |
| `Infrastructure/Ssh/SshServiceRemovalService.cs` | skrip pratinjau/aksi + parser |
| `Infrastructure/Ssh/SshClientFactory.cs` | pembuatan `SshClient` untuk sesi pendek |
| `Infrastructure/Services/ServiceRemovalState.cs` | guard, state, audit log |
| `Components/Shared/ServiceMaintenance.razor` | kartu + modal konfirmasi |

### Verifikasi

- Build bersih (0 warning, 0 error).
- Skrip shell pratinjau & purge diuji dengan stub `systemctl`/`dpkg`/`apt-get` di Git Bash:
  `bash -n` lolos, marker terbaca, package + daftar terhapus + ukuran + dependensi keluar benar.
- Komponen diuji render (kartu dan modal) dan aplikasi dijalankan: dashboard tampil tanpa error.
- **Belum** dijalankan terhadap VPS sungguhan — butuh server Ubuntu dengan akses root.
