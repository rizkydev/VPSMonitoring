namespace VPS_Monitor_Desktop_App.Application.DTOs;

/// <summary>
/// Pratinjau pembersihan (dry run) sebelum user memutuskan menghapus sesuatu.
/// Semua nilai berasal dari perintah yang tidak mengubah apa pun di server.
/// </summary>
public sealed class CleanupPreview
{
    public DateTime ScannedAt { get; init; } = DateTime.UtcNow;

    /// <summary>Ukuran cache apt (/var/cache/apt/archives) dalam MB.</summary>
    public int CacheSizeMb { get; init; }

    /// <summary>Package yang akan dihapus oleh <c>apt-get autoremove</c>.</summary>
    public IReadOnlyList<string> AutoremovePackages { get; init; } = Array.Empty<string>();

    /// <summary>Kernel yang terpasang, terbaru dulu.</summary>
    public IReadOnlyList<string> InstalledKernels { get; init; } = Array.Empty<string>();

    /// <summary>Kernel yang sedang berjalan (tidak boleh dihapus).</summary>
    public string RunningKernel { get; init; } = string.Empty;

    public string? ErrorMessage { get; init; }

    public IReadOnlyList<string> OldKernels =>
        InstalledKernels
            .Where(k => RunningKernel.Length > 0 && !k.Contains(RunningKernel, StringComparison.OrdinalIgnoreCase))
            .ToList();
}

/// <summary>
/// Satu blok dari <c>/var/log/apt/history.log</c> — update yang dijalankan di server,
/// baik dari aplikasi ini maupun manual lewat SSH.
/// </summary>
public sealed class AptHistoryEntry
{
    public DateTime? StartDate { get; init; }
    public DateTime? EndDate { get; init; }
    public string CommandLine { get; init; } = string.Empty;
    public IReadOnlyList<string> Upgraded { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Installed { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Removed { get; init; } = Array.Empty<string>();

    public int PackageCount => Upgraded.Count + Installed.Count + Removed.Count;
}
