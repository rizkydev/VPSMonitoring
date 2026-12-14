namespace VPS_Monitor_Desktop_App.Application.DTOs;

/// <summary>
/// Hasil pratinjau sebelum service dinonaktifkan atau dihapus. Semua isinya berasal dari
/// perintah baca / simulasi (<c>apt-get -s purge</c>) — tidak ada perubahan di server.
/// </summary>
public sealed class ServiceRemovalPreview
{
    public string ServiceName { get; init; } = string.Empty;

    /// <summary>False kalau unit file-nya tidak ada (tidak terpasang).</summary>
    public bool IsInstalled { get; init; }

    /// <summary>Path unit file hasil <c>systemctl show -p FragmentPath</c>.</summary>
    public string UnitPath { get; init; } = string.Empty;

    /// <summary>Package pemilik unit file. Null kalau tidak bisa ditentukan.</summary>
    public string? PackageName { get; init; }

    public string ActiveState { get; init; } = string.Empty;
    public string EnabledState { get; init; } = string.Empty;

    /// <summary>Unit lain yang bergantung pada service ini (<c>systemctl list-dependencies --reverse</c>).</summary>
    public IReadOnlyList<string> DependentUnits { get; init; } = Array.Empty<string>();

    /// <summary>Package yang bergantung pada package ini (<c>apt-cache rdepends --installed</c>).</summary>
    public IReadOnlyList<string> PackageDependents { get; init; } = Array.Empty<string>();

    /// <summary>Package yang ikut terhapus menurut simulasi <c>apt-get -s purge</c>.</summary>
    public IReadOnlyList<string> AffectedPackages { get; init; } = Array.Empty<string>();

    /// <summary>Total ukuran terpasang dari package yang akan terhapus.</summary>
    public long TotalSizeKb { get; init; }

    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();

    /// <summary>Alasan aksi dikunci (service inti sistem). Null kalau boleh dilakukan.</summary>
    public string? BlockedReason { get; init; }

    public string? ErrorMessage { get; init; }

    public bool IsEnabled =>
        EnabledState.StartsWith("enabled", StringComparison.Ordinal);

    public bool IsRunning => ActiveState == "active";

    /// <summary>Nonaktifkan = stop + disable; hanya berguna kalau sedang jalan atau autostart.</summary>
    public bool CanDisable =>
        ErrorMessage is null && BlockedReason is null && IsInstalled && (IsRunning || IsEnabled);

    /// <summary>Hapus paket hanya kalau package-nya jelas dan ada yang akan terhapus.</summary>
    public bool CanPurge =>
        ErrorMessage is null && BlockedReason is null && IsInstalled
        && !string.IsNullOrWhiteSpace(PackageName) && AffectedPackages.Count > 0;
}

public sealed class ServiceRemovalResult
{
    public bool Success { get; init; }
    public string? Message { get; init; }

    /// <summary>Output perintah untuk ditampilkan apa adanya (audit).</summary>
    public string? Output { get; init; }
}
