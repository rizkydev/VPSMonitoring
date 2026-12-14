using VPS_Monitor_Desktop_App.Application.DTOs;
using VPS_Monitor_Desktop_App.Application.Interfaces;
using VPS_Monitor_Desktop_App.Application.Services;

namespace VPS_Monitor_Desktop_App.Infrastructure.Services;

/// <summary>
/// State untuk panel perawatan service. Menjaga satu pratinjau/pratinjau ulang dalam satu
/// waktu, dan menolak purge kalau jejak pemakaian belum menunjukkan service idle cukup lama.
/// Aksi ada di sini (bukan di component) supaya tidak ter-cancel saat pindah halaman.
/// </summary>
public sealed class ServiceRemovalState : IServiceRemovalState
{
    private readonly IServiceRemovalService _service;
    private readonly IUsageState _usage;
    private readonly IUpdateLogService _log;
    private readonly object _lock = new();

    public ServiceRemovalState(IServiceRemovalService service, IUsageState usage, IUpdateLogService log)
    {
        _service = service;
        _usage = usage;
        _log = log;
    }

    public int IdleThresholdDays => 15;

    public ServiceRemovalPreview? Preview { get; private set; }
    public ServiceRemovalResult? LastResult { get; private set; }
    public string? BusyService { get; private set; }
    public bool IsPreviewing { get; private set; }
    public bool IsWorking { get; private set; }

    public event Action? StateChanged;

    public async Task LoadPreviewAsync(SshConnectionConfig config, string serviceName)
    {
        lock (_lock)
        {
            if (IsPreviewing || IsWorking) return;
            IsPreviewing = true;
            BusyService = serviceName;
            LastResult = null;
        }
        RaiseStateChanged();

        try
        {
            Preview = await _service.PreviewAsync(config, serviceName);
        }
        catch (Exception ex)
        {
            Preview = new ServiceRemovalPreview
            {
                ServiceName = serviceName,
                ErrorMessage = $"Gagal memuat pratinjau: {ex.Message}",
            };
        }
        finally
        {
            lock (_lock) { IsPreviewing = false; }
            RaiseStateChanged();
        }
    }

    public bool IsPurgeAllowed(string serviceName, out string reason)
    {
        if (ProtectedServices.BlockReason(serviceName) is { } blocked)
        {
            reason = blocked;
            return false;
        }

        var report = _usage.Report;
        if (report is null)
        {
            reason = "Pindai jejak pemakaian dulu — hapus hanya diizinkan untuk service dengan bukti idle.";
            return false;
        }

        var usage = report.Services.FirstOrDefault(
            s => string.Equals(s.Name, serviceName, StringComparison.OrdinalIgnoreCase));

        if (usage is null)
        {
            reason = "Service ini tidak ada di hasil pemindaian terakhir. Pindai ulang jejak pemakaian.";
            return false;
        }

        // Tanpa catatan sama sekali (journal kosong/rotasi) tidak ada bukti pemakaian aktif.
        if (usage.IdleDays is not { } days)
        {
            reason = string.Empty;
            return true;
        }

        if (days < IdleThresholdDays)
        {
            reason = $"Service masih aktif {days} hari lalu — minimal {IdleThresholdDays} hari idle.";
            return false;
        }

        reason = string.Empty;
        return true;
    }

    public Task<ServiceRemovalResult> DisableAsync(SshConnectionConfig config, string serviceName) =>
        RunGuardedAsync(
            () => _service.DisableAsync(config, serviceName),
            clearPreviewOnSuccess: false,
            logAction: "service-disable",
            summary: $"Nonaktifkan {serviceName}");

    public Task<ServiceRemovalResult> PurgeAsync(SshConnectionConfig config, string serviceName) =>
        IsPurgeAllowed(serviceName, out var reason)
            ? RunGuardedAsync(
                () => _service.PurgeAsync(config, serviceName),
                clearPreviewOnSuccess: true,
                logAction: "service-purge",
                summary: $"Hapus {serviceName}")
            : Task.FromResult(new ServiceRemovalResult { Success = false, Message = reason });

    public void Clear()
    {
        lock (_lock)
        {
            Preview = null;
            LastResult = null;
            BusyService = null;
        }
        RaiseStateChanged();
    }

    private async Task<ServiceRemovalResult> RunGuardedAsync(
        Func<Task<ServiceRemovalResult>> action,
        bool clearPreviewOnSuccess,
        string logAction,
        string summary)
    {
        lock (_lock)
        {
            if (IsWorking) return new ServiceRemovalResult { Success = false, Message = "Aksi lain masih berjalan." };
            IsWorking = true;
        }
        RaiseStateChanged();

        try
        {
            var result = await action();
            lock (_lock)
            {
                LastResult = result;
                // Setelah purge unit-nya hilang, jadi pratinjau lama tidak boleh dipakai lagi.
                if (result.Success && clearPreviewOnSuccess) Preview = null;
            }
            await RecordAsync(logAction, summary, result);
            return result;
        }
        catch (Exception ex)
        {
            var result = new ServiceRemovalResult { Success = false, Message = ex.Message };
            lock (_lock) { LastResult = result; }
            return result;
        }
        finally
        {
            lock (_lock) { IsWorking = false; }
            RaiseStateChanged();
        }
    }

    /// <summary>
    /// Aksi destruktif harus meninggalkan jejak di halaman Logs, tidak hanya di panel sesi.
    /// Kegagalan menulis log tidak boleh menggagalkan aksi yang sudah berhasil.
    /// </summary>
    private async Task RecordAsync(string action, string summary, ServiceRemovalResult result)
    {
        try
        {
            await _log.AddAsync(new UpdateLogEntry
            {
                Action = action,
                Success = result.Success,
                Summary = summary,
                FullLog = result.Output ?? string.Empty,
                FinishedAt = DateTime.UtcNow,
                ErrorMessage = result.Success ? null : result.Message,
            });
        }
        catch
        {
            // Diabaikan: audit log bersifat best-effort.
        }
    }

    private void RaiseStateChanged()
    {
        try { StateChanged?.Invoke(); } catch { /* ignore subscriber errors */ }
    }
}
