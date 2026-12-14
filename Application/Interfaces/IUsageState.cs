using VPS_Monitor_Desktop_App.Application.DTOs;

namespace VPS_Monitor_Desktop_App.Application.Interfaces;

/// <summary>
/// Membaca bukti pemakaian dari server: aktivitas terakhir per service (journal) dan
/// apakah binary milik package manual pernah tercatat dieksekusi (process accounting).
/// Read-only — tidak mengubah apa pun di server.
/// </summary>
public interface IServerUsageService
{
    /// <summary>
    /// Pindai bukti pemakaian untuk unit yang diberikan. Satu sesi SSH.
    /// </summary>
    Task<UsageReport> GetUsageReportAsync(
        SshConnectionConfig config,
        IReadOnlyList<string> units,
        CancellationToken ct = default);
}

/// <summary>
/// Menyimpan aktivitas terakhir yang pernah diamati aplikasi ini (baseline lokal).
/// Berguna ketika journal di server dirotasi sehingga riwayatnya lebih pendek dari
/// jendela pemantauan yang diinginkan.
/// </summary>
public interface IUsageBaselineStore
{
    Task<IReadOnlyDictionary<string, DateTime>> GetLastActiveAsync();

    /// <summary>Simpan/merge aktivitas terakhir per service (nilai yang lebih baru menang).</summary>
    Task RecordAsync(IReadOnlyDictionary<string, DateTime> lastActiveUtc);
}

/// <summary>
/// Singleton state untuk hasil pemindaian pemakaian supaya tidak perlu scan ulang
/// setiap kali halaman dirender.
/// </summary>
public interface IUsageState
{
    UsageReport? Report { get; }
    bool IsScanning { get; }
    event Action? StateChanged;

    /// <summary>Pindai bukti pemakaian. Skip kalau sedang berjalan.</summary>
    Task ScanAsync(SshConnectionConfig config, IReadOnlyList<string> units);
}
