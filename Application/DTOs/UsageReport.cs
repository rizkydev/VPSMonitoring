namespace VPS_Monitor_Desktop_App.Application.DTOs;

/// <summary>
/// Bukti pemakaian: kapan terakhir sebuah service menunjukkan aktivitas, dan apakah
/// binary milik sebuah package pernah tercatat dieksekusi (lewat process accounting).
/// Ini bukti, bukan vonis — package bisa saja dipakai lewat library, bukan binary.
/// </summary>
public sealed class UsageReport
{
    public DateTime ScannedAt { get; init; } = DateTime.UtcNow;

    /// <summary>True kalau server punya <c>acct</c>/<c>psacct</c> sehingga bukti paket tersedia.</summary>
    public bool AccountingAvailable { get; init; }

    public IReadOnlyList<ServiceUsage> Services { get; init; } = Array.Empty<ServiceUsage>();
    public IReadOnlyList<PackageUsage> Packages { get; init; } = Array.Empty<PackageUsage>();
    public string? ErrorMessage { get; init; }
}

public sealed class ServiceUsage
{
    public string Name { get; init; } = string.Empty;

    /// <summary>Aktivitas terakhir (UTC). Null kalau tidak ada catatan sama sekali.</summary>
    public DateTime? LastActivityUtc { get; init; }

    /// <summary>"journal", "lokal", atau "-" (tidak diketahui).</summary>
    public string Source { get; init; } = "-";

    public int? IdleDays => LastActivityUtc is { } t
        ? (int)Math.Max(0, (DateTime.UtcNow - t).TotalDays)
        : null;

    public bool IsIdleOver(int days) => IdleDays is { } d && d >= days;
}

public sealed class PackageUsage
{
    public string Package { get; init; } = string.Empty;

    /// <summary>Ukuran terpasang (KB) — dipakai untuk mengurutkan kandidat terbesar.</summary>
    public int InstalledSizeKb { get; init; }

    /// <summary>Binary utama yang diperiksa (dari /usr/bin atau /usr/sbin).</summary>
    public IReadOnlyList<string> Binaries { get; init; } = Array.Empty<string>();

    /// <summary>Binary yang punya catatan eksekusi. Null kalau tidak ada yang tercatat.</summary>
    public string? UsedBinary { get; init; }

    public bool HasExecutionRecord => !string.IsNullOrEmpty(UsedBinary);
}
