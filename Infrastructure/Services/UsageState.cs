using VPS_Monitor_Desktop_App.Application.DTOs;
using VPS_Monitor_Desktop_App.Application.Interfaces;

namespace VPS_Monitor_Desktop_App.Infrastructure.Services;

/// <summary>
/// Singleton state untuk hasil pemindaian bukti pemakaian. Menggabungkan data journal
/// server dengan baseline lokal (aktivitas terakhir yang pernah diamati aplikasi ini).
/// </summary>
public sealed class UsageState : IUsageState
{
    private readonly IServerUsageService _usage;
    private readonly IUsageBaselineStore _baseline;
    private readonly object _lock = new();

    public UsageState(IServerUsageService usage, IUsageBaselineStore baseline)
    {
        _usage = usage;
        _baseline = baseline;
    }

    public UsageReport? Report { get; private set; }
    public bool IsScanning { get; private set; }

    public event Action? StateChanged;

    public async Task ScanAsync(SshConnectionConfig config, IReadOnlyList<string> units)
    {
        lock (_lock)
        {
            if (IsScanning) return;
            IsScanning = true;
        }
        RaiseStateChanged();

        try
        {
            var report = await _usage.GetUsageReportAsync(config, units);
            var baseline = await _baseline.GetLastActiveAsync();

            var merged = report.Services
                .Select(service =>
                {
                    var last = service.LastActivityUtc;
                    var source = service.Source;

                    if (baseline.TryGetValue(service.Name, out var localLast) && (last is null || localLast > last))
                    {
                        last = localLast;
                        source = "lokal";
                    }

                    return new ServiceUsage
                    {
                        Name = service.Name,
                        LastActivityUtc = last,
                        Source = last is null ? "-" : source,
                    };
                })
                .OrderByDescending(s => s.IdleDays ?? int.MaxValue)
                .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            Report = new UsageReport
            {
                ScannedAt = report.ScannedAt,
                AccountingAvailable = report.AccountingAvailable,
                Packages = report.Packages,
                Services = merged,
                ErrorMessage = report.ErrorMessage,
            };

            var updates = merged
                .Where(s => s.LastActivityUtc is not null)
                .ToDictionary(s => s.Name, s => s.LastActivityUtc!.Value);
            await _baseline.RecordAsync(updates);
        }
        catch (Exception ex)
        {
            Report = new UsageReport { ErrorMessage = ex.Message };
        }
        finally
        {
            lock (_lock) { IsScanning = false; }
            RaiseStateChanged();
        }
    }

    private void RaiseStateChanged()
    {
        try { StateChanged?.Invoke(); } catch { /* ignore subscriber errors */ }
    }
}
