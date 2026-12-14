using VPS_Monitor_Desktop_App.Application.DTOs;

namespace VPS_Monitor_Desktop_App.Application.Interfaces;

/// <summary>
/// Singleton state holder untuk proses System Updates (Cek, Update, Force, Refresh, Reboot).
/// CancellationToken hidup di service (bukan component), supaya proses TIDAK ke-cancel
/// saat user navigate ke page lain.
/// </summary>
public interface IUpdateState
{
    /// <summary>Summary update terakhir. Null kalau belum pernah cek.</summary>
    UpdateSummary? Summary { get; }

    /// <summary>Hasil dari update terakhir (setelah Apply*). Null kalau belum apply.</summary>
    UpdateResult? Result { get; }

    /// <summary>Log streaming dari proses yang sedang jalan (atau terakhir selesai).</summary>
    string ProgressLog { get; }

    /// <summary>Status dari proses reboot (untuk banner). Null kalau gak ada reboot in-flight.</summary>
    string? RebootStatus { get; }

    /// <summary>Semantic tone untuk <see cref="RebootStatus"/>: "info", "ok", "warn", atau "danger".</summary>
    string RebootStatusTone { get; }

    /// <summary>Waktu (UTC) reboot dijadwalkan. Null kalau tidak ada reboot terjadwal.</summary>
    DateTime? RebootScheduledFor { get; }

    /// <summary>True kalau proses Cek (Cek Packages) sedang jalan.</summary>
    bool IsChecking { get; }

    /// <summary>True kalau proses Cek/Refresh/Apply masih jalan.</summary>
    bool IsBusy { get; }

    /// <summary>True kalau Apply masih jalan.</summary>
    bool IsApplying { get; }

    /// <summary>True kalau Reboot command sudah dikirim / sedang polling.</summary>
    bool IsRebooting { get; }

    /// <summary>True kalau sedang polling server untuk detect online setelah reboot.</summary>
    bool IsRebootPolling { get; }

    /// <summary>Triggered setiap kali state berubah. Subscribe dari component untuk re-render.</summary>
    event Action? StateChanged;

    /// <summary>Cek update available di server. Skip kalau IsBusy.</summary>
    Task CheckAsync(SshConnectionConfig config);

    /// <summary>Refresh apt cache (clean + update index).</summary>
    Task RefreshCacheAsync(SshConnectionConfig config);

    /// <summary>Apply standard upgrade (apt-get upgrade -y).</summary>
    Task<UpdateResult> ApplyUpgradeAsync(SshConnectionConfig config);

    /// <summary>Apply full upgrade (apt full-upgrade -y) — lebih agresif.</summary>
    Task<UpdateResult> ApplyFullUpgradeAsync(SshConnectionConfig config);

    /// <summary>Install specific packages (apt install -y --only-upgrade &lt;names&gt;).</summary>
    Task<UpdateResult> InstallPackagesAsync(SshConnectionConfig config, IReadOnlyList<string> packageNames);

    /// <summary>
    /// Reboot server dengan delay supaya masih bisa dibatalkan. Auto-poll sampai online,
    /// lalu re-check summary. Delay 0 = reboot langsung.
    /// </summary>
    Task RebootAsync(SshConnectionConfig config, int delayMinutes = 1);

    /// <summary>
    /// Batalkan reboot yang masih dalam masa tenggang (<c>shutdown -c</c>).
    /// Setelah berhasil, polling yang sedang menunggu dihentikan.
    /// </summary>
    Task CancelRebootAsync(SshConnectionConfig config);

    /// <summary>Pratinjau pembersihan terakhir (cache apt, autoremove, kernel lama).</summary>
    CleanupPreview? Cleanup { get; }

    /// <summary>Muat pratinjau pembersihan (dry run, tidak mengubah server).</summary>
    Task LoadCleanupPreviewAsync(SshConnectionConfig config);

    /// <summary>Jalankan <c>apt-get autoremove --purge -y</c>, lalu muat ulang pratinjau.</summary>
    Task<UpdateResult> RunAutoremoveAsync(SshConnectionConfig config);

    /// <summary>Tahan/lepaskan package dari update, lalu segarkan summary.</summary>
    Task<bool> SetHoldAsync(SshConnectionConfig config, string packageName, bool hold);

    /// <summary>Restart service yang masih memakai library lama, lalu segarkan summary.</summary>
    Task RestartServicesAsync(SshConnectionConfig config, IReadOnlyList<string> units);

    /// <summary>Clear Result dan ProgressLog (dipanggil saat close panel hasil).</summary>
    void ClearResult();
}
