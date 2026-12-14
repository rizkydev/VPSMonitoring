using VPS_Monitor_Desktop_App.Application.DTOs;

namespace VPS_Monitor_Desktop_App.Application.Interfaces;

/// <summary>
/// Service untuk operasi update server via SSH (apt). Hanya jalan untuk Debian/Ubuntu family.
/// Untuk OS upgrade (do-release-upgrade) tidak di-handle di sini — terlalu berisiko.
/// </summary>
public interface IUpdateService
{
    /// <summary>
    /// Cek daftar package yang bisa di-update. Termasuk deteksi security update &amp;
    /// apakah reboot diperlukan (cek <c>/var/run/reboot-required</c>).
    /// </summary>
    Task<UpdateSummary> GetAvailableUpdatesAsync(SshConnectionConfig config, CancellationToken ct = default);

    /// <summary>
    /// Jalankan <c>apt-get upgrade -y</c>. Output di-stream via <paramref name="progress"/>.
    /// TIDAK melakukan OS upgrade (do-release-upgrade) — itu terlalu berbahaya untuk automasi.
    /// </summary>
    Task<UpdateResult> ApplyUpdatesAsync(
        SshConnectionConfig config,
        IProgress<string>? progress = null,
        CancellationToken ct = default);

    /// <summary>
    /// Jalankan <c>apt full-upgrade -y</c> (lebih agresif dari <see cref="ApplyUpdatesAsync"/>).
    /// Bisa bypass Ubuntu phased updates &amp; held-back package, tapi MUNGKIN remove package
    /// yang dianggap obsolete. Hanya dipakai kalau <see cref="ApplyUpdatesAsync"/> tidak apply.
    /// </summary>
    Task<UpdateResult> ApplyFullUpgradeAsync(
        SshConnectionConfig config,
        IProgress<string>? progress = null,
        CancellationToken ct = default);

    /// <summary>
    /// Force install package tertentu dengan <c>apt install -y --only-upgrade &lt;names&gt;</c>.
    /// Paling granular — bypass phased, held, dan cache issue sekaligus.
    /// </summary>
    Task<UpdateResult> InstallPackagesAsync(
        SshConnectionConfig config,
        IReadOnlyList<string> packageNames,
        IProgress<string>? progress = null,
        CancellationToken ct = default);

    /// <summary>
    /// Clean apt cache + re-fetch index. Fix untuk stale cache yang bikin package "stuck".
    /// </summary>
    Task<UpdateResult> RefreshAptCacheAsync(
        SshConnectionConfig config,
        IProgress<string>? progress = null,
        CancellationToken ct = default);

    /// <summary>
    /// Pratinjau pembersihan (dry run, tidak mengubah apa pun): ukuran cache apt,
    /// package yang bisa di-autoremove, dan kernel lama yang masih terpasang.
    /// </summary>
    Task<CleanupPreview> GetCleanupPreviewAsync(SshConnectionConfig config, CancellationToken ct = default);

    /// <summary>Jalankan <c>apt-get autoremove --purge -y</c> (hapus package yatim).</summary>
    Task<UpdateResult> RunAutoremoveAsync(
        SshConnectionConfig config,
        IProgress<string>? progress = null,
        CancellationToken ct = default);

    /// <summary>Tahan atau lepaskan package dari update (<c>apt-mark hold</c> / <c>unhold</c>).</summary>
    Task<bool> SetHoldAsync(SshConnectionConfig config, string packageName, bool hold, CancellationToken ct = default);

    /// <summary>Restart service yang masih memakai library lama (<c>systemctl restart</c>).</summary>
    Task<UpdateResult> RestartServicesAsync(
        SshConnectionConfig config,
        IReadOnlyList<string> units,
        IProgress<string>? progress = null,
        CancellationToken ct = default);

    /// <summary>Baca riwayat apt dari server (<c>/var/log/apt/history.log</c>).</summary>
    Task<IReadOnlyList<AptHistoryEntry>> GetAptHistoryAsync(
        SshConnectionConfig config,
        int maxEntries = 40,
        CancellationToken ct = default);
}
