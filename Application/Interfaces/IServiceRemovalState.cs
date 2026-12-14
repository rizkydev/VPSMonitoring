using VPS_Monitor_Desktop_App.Application.DTOs;

namespace VPS_Monitor_Desktop_App.Application.Interfaces;

/// <summary>
/// Operasi perawatan service: menonaktifkan (reversibel) dan menghapus package pemiliknya.
/// Semua aksi destruktif didahului pratinjau dry-run; tidak ada aksi tanpa pratinjau.
/// </summary>
public interface IServiceRemovalService
{
    /// <summary>
    /// Baca detail service: unit file, package pemilik, dependensi, dan daftar package
    /// yang akan ikut terhapus (simulasi <c>apt-get -s purge</c>). Tidak mengubah server.
    /// </summary>
    Task<ServiceRemovalPreview> PreviewAsync(
        SshConnectionConfig config,
        string serviceName,
        CancellationToken ct = default);

    /// <summary><c>systemctl disable --now</c> — service berhenti dan tidak autostart lagi.</summary>
    Task<ServiceRemovalResult> DisableAsync(
        SshConnectionConfig config,
        string serviceName,
        CancellationToken ct = default);

    /// <summary>
    /// <c>apt-get purge</c> package pemilik unit. Package di-resolve ulang di server saat
    /// eksekusi supaya tidak bergantung pada hasil pratinjau yang mungkin sudah basi.
    /// </summary>
    Task<ServiceRemovalResult> PurgeAsync(
        SshConnectionConfig config,
        string serviceName,
        CancellationToken ct = default);
}

/// <summary>
/// Singleton state untuk panel perawatan service: pratinjau terakhir, aksi yang sedang
/// berjalan, dan hasil terakhir. Aksi hanya boleh untuk kandidat yang tidak aktif dalam
/// <see cref="IdleThresholdDays"/> hari menurut jejak pemakaian.
/// </summary>
public interface IServiceRemovalState
{
    /// <summary>Batas idle (hari) sebelum package boleh dihapus.</summary>
    int IdleThresholdDays { get; }

    ServiceRemovalPreview? Preview { get; }
    ServiceRemovalResult? LastResult { get; }

    /// <summary>Nama service yang pratinjaunya sedang dimuat / aksinya sedang berjalan.</summary>
    string? BusyService { get; }

    bool IsPreviewing { get; }
    bool IsWorking { get; }

    event Action? StateChanged;

    Task LoadPreviewAsync(SshConnectionConfig config, string serviceName);

    /// <summary>True kalau package service ini boleh dihapus menurut jejak pemakaian.</summary>
    bool IsPurgeAllowed(string serviceName, out string reason);

    Task<ServiceRemovalResult> DisableAsync(SshConnectionConfig config, string serviceName);

    Task<ServiceRemovalResult> PurgeAsync(SshConnectionConfig config, string serviceName);

    void Clear();
}
