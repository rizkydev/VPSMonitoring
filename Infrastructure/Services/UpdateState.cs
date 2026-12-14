using System.Text;
using VPS_Monitor_Desktop_App.Application.DTOs;
using VPS_Monitor_Desktop_App.Application.Interfaces;

namespace VPS_Monitor_Desktop_App.Infrastructure.Services;

/// <summary>
/// Implementasi <see cref="IUpdateState"/>. Hold CancellationToken di level service
/// supaya long-running process (update, reboot) gak ke-cancel waktu navigate.
/// </summary>
public sealed class UpdateState : IUpdateState, IDisposable
{
    private readonly IUpdateService _update;
    private readonly IServerControlService _server;
    private readonly IUpdateLogService _logService;
    private readonly object _lock = new();
    private CancellationTokenSource? _cts;
    private bool _rebootCancelled;

    public UpdateState(IUpdateService update, IServerControlService server, IUpdateLogService logService)
    {
        _update = update;
        _server = server;
        _logService = logService;
    }

    public UpdateSummary? Summary { get; private set; }
    public UpdateResult? Result { get; private set; }
    public string ProgressLog { get; private set; } = string.Empty;
    public string? RebootStatus { get; private set; }
    public string RebootStatusTone { get; private set; } = "info";
    public DateTime? RebootScheduledFor { get; private set; }
    public CleanupPreview? Cleanup { get; private set; }

    public bool IsApplying { get; private set; }
    public bool IsRebooting { get; private set; }
    public bool IsRebootPolling { get; private set; }
    // CheckAsync pakai flag yang sama dengan apply, jadi IsChecking proxy ke IsApplying.
    public bool IsChecking => IsApplying;
    public bool IsBusy => IsApplying || IsRebooting || IsRebootPolling;

    public event Action? StateChanged;

    public async Task CheckAsync(SshConnectionConfig config)
    {
        if (IsBusy) return;
        var token = AcquireToken();
        IsApplying = true; // pakai IsApplying sebagai "in-progress" umum saat cek
        ProgressLog = string.Empty;
        RaiseStateChanged();
        try
        {
            Summary = await _update.GetAvailableUpdatesAsync(config, token);
            if (Summary.ErrorMessage is not null)
            {
                ProgressLog = "❌ " + Summary.ErrorMessage + "\n";
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            ProgressLog = "❌ Gagal cek update: " + ex.Message + "\n";
        }
        finally
        {
            IsApplying = false;
            RaiseStateChanged();
        }
    }

    public async Task RefreshCacheAsync(SshConnectionConfig config)
    {
        if (IsBusy) return;
        var token = AcquireToken();
        IsApplying = true;
        ProgressLog = string.Empty;
        Result = null;
        var logBuilder = new StringBuilder();
        var progress = new Progress<string>(line =>
        {
            ProgressLog += line + "\n";
            lock (logBuilder) logBuilder.AppendLine(line);
            RaiseStateChanged();
        });

        try
        {
            Result = await _update.RefreshAptCacheAsync(config, progress);
            await _logService.AddAsync(new UpdateLogEntry
            {
                StartedAt = DateTime.UtcNow,
                FinishedAt = DateTime.UtcNow,
                Action = "cache",
                Success = Result.Success,
                Summary = "Refresh apt cache (apt clean + apt update).",
                FullLog = logBuilder.ToString(),
                ErrorMessage = Result.ErrorMessage,
            });
            // Re-check setelah refresh
            Summary = await _update.GetAvailableUpdatesAsync(config, token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            ProgressLog += "❌ Gagal refresh cache: " + ex.Message + "\n";
        }
        finally
        {
            IsApplying = false;
            RaiseStateChanged();
        }
    }

    public async Task<UpdateResult> ApplyUpgradeAsync(SshConnectionConfig config) =>
        await RunApplyAsync(config, (cfg, prog) => _update.ApplyUpdatesAsync(cfg, prog), "update",
            r => $"Update selesai. {r.PackagesUpgraded} package di-upgrade." + (r.RebootRequired ? " Reboot diperlukan." : ""));

    public async Task<UpdateResult> ApplyFullUpgradeAsync(SshConnectionConfig config) =>
        await RunApplyAsync(config, (cfg, prog) => _update.ApplyFullUpgradeAsync(cfg, prog), "force-upgrade",
            r => $"Force upgrade selesai. {r.PackagesUpgraded} package di-upgrade." + (r.RebootRequired ? " Reboot diperlukan." : ""));

    public async Task<UpdateResult> InstallPackagesAsync(SshConnectionConfig config, IReadOnlyList<string> packageNames)
    {
        if (IsBusy) return new UpdateResult { Success = false, ErrorMessage = "Proses lain sedang jalan." };
        return await RunApplyAsync(config,
            (cfg, prog) => _update.InstallPackagesAsync(cfg, packageNames, prog),
            "install-by-name",
            r => $"Install by name selesai: {string.Join(", ", packageNames)}. {r.PackagesUpgraded} package di-upgrade." + (r.RebootRequired ? " Reboot diperlukan." : ""));
    }

    private async Task<UpdateResult> RunApplyAsync(
        SshConnectionConfig config,
        Func<SshConnectionConfig, IProgress<string>, Task<UpdateResult>> runner,
        string action,
        Func<UpdateResult, string> summaryOk)
    {
        if (IsBusy) return new UpdateResult { Success = false, ErrorMessage = "Proses lain sedang jalan." };
        var token = AcquireToken();
        IsApplying = true;
        ProgressLog = string.Empty;
        Result = null;
        RaiseStateChanged();
        var startedAt = DateTime.UtcNow;
        var logBuilder = new StringBuilder();
        var progress = new Progress<string>(line =>
        {
            ProgressLog += line + "\n";
            lock (logBuilder) logBuilder.AppendLine(line);
            RaiseStateChanged();
        });

        try
        {
            Result = await runner(config, progress);
            await _logService.AddAsync(new UpdateLogEntry
            {
                StartedAt = startedAt,
                FinishedAt = DateTime.UtcNow,
                Action = action,
                Success = Result.Success,
                PackagesUpgraded = Result.PackagesUpgraded,
                RebootRequired = Result.RebootRequired,
                Summary = Result.Success ? summaryOk(Result) : $"{action} gagal.",
                FullLog = logBuilder.ToString(),
                ErrorMessage = Result.ErrorMessage,
            });
            // Re-check summary setelah apply
            try { Summary = await _update.GetAvailableUpdatesAsync(config, token); }
            catch { /* summary refresh best-effort */ }
            return Result;
        }
        catch (OperationCanceledException)
        {
            return new UpdateResult { Success = false, ErrorMessage = "Update dibatalkan." };
        }
        catch (Exception ex)
        {
            ProgressLog += "❌ Gagal: " + ex.Message + "\n";
            return new UpdateResult { Success = false, ErrorMessage = ex.Message };
        }
        finally
        {
            IsApplying = false;
            RaiseStateChanged();
        }
    }

    public async Task RebootAsync(SshConnectionConfig config, int delayMinutes = 1)
    {
        if (IsBusy) return;

        var token = AcquireToken();
        _rebootCancelled = false;
        IsRebooting = true;
        RebootScheduledFor = DateTime.UtcNow.AddMinutes(delayMinutes);
        SetRebootStatus($"Perintah reboot dikirim. Server restart dalam {delayMinutes} menit.", "info");

        var startedAt = DateTime.UtcNow;
        var rebootSuccess = false;
        var rebootError = (string?)null;

        try
        {
            await _server.RebootAsync(config, delayMinutes);
            rebootSuccess = true;
        }
        catch (Exception ex)
        {
            rebootError = ex.Message;
            RebootScheduledFor = null;
        }

        await _logService.AddAsync(new UpdateLogEntry
        {
            StartedAt = startedAt,
            FinishedAt = DateTime.UtcNow,
            Action = "reboot",
            Success = rebootSuccess,
            RebootPerformed = rebootSuccess,
            Summary = rebootSuccess
                ? $"Perintah reboot dikirim (delay {delayMinutes} menit)."
                : $"Gagal kirim reboot: {rebootError}",
            ErrorMessage = rebootError,
        });

        if (!rebootSuccess)
        {
            IsRebooting = false;
            SetRebootStatus($"Gagal mengirim perintah reboot: {rebootError}", "danger");
            RaiseStateChanged();
            return;
        }

        SetRebootStatus($"Menunggu server restart (jeda {delayMinutes} menit)…", "info");

        // Tunggu masa tenggang + waktu boot, tetap bisa dibatalkan lewat CancelRebootAsync.
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(delayMinutes) + TimeSpan.FromSeconds(20), token);
        }
        catch (OperationCanceledException)
        {
            IsRebooting = false;
            if (!_rebootCancelled)
            {
                RebootScheduledFor = null;
                SetRebootStatus("Proses reboot dihentikan.", "warn");
            }
            RaiseStateChanged();
            return;
        }

        RebootScheduledFor = null;
        var pollingResult = await PollServerOnline(config);

        await _logService.AddAsync(new UpdateLogEntry
        {
            StartedAt = DateTime.UtcNow.AddMinutes(-1),
            FinishedAt = DateTime.UtcNow,
            Action = "check",
            Success = pollingResult.online,
            RebootRequired = pollingResult.stillRebootRequired,
            Summary = pollingResult.online ? "Server kembali online setelah reboot." : (pollingResult.error ?? "Server masih offline."),
            ErrorMessage = pollingResult.online ? null : pollingResult.error,
        });

        // Reboot selesai → bersihkan state yang trigger "Reboot diperlukan" warning
        // dan panel hasil dari Apply step. Server baru saja reboot, jadi flag
        // reboot-required dari summary sebelumnya sudah tidak relevan.
        if (pollingResult.online)
        {
            Result = null;
            ProgressLog = string.Empty;
            if (Summary is not null)
            {
                Summary.RebootRequired = false;
            }
            SetRebootStatus("Reboot selesai. Server siap digunakan.", "ok");
            RaiseStateChanged();
        }
    }

    public async Task CancelRebootAsync(SshConnectionConfig config)
    {
        if (RebootScheduledFor is null) return;

        var success = await _server.CancelRebootAsync(config);

        await _logService.AddAsync(new UpdateLogEntry
        {
            StartedAt = DateTime.UtcNow,
            FinishedAt = DateTime.UtcNow,
            Action = "cancel-reboot",
            Success = success,
            Summary = success
                ? "Perintah reboot dibatalkan (shutdown -c)."
                : "Gagal membatalkan reboot — server mungkin sudah mulai restart.",
            ErrorMessage = success ? null : "shutdown -c ditolak atau koneksi gagal.",
        });

        if (success)
        {
            _rebootCancelled = true;
            RebootScheduledFor = null;
            lock (_lock) { _cts?.Cancel(); }
            IsRebooting = false;
            SetRebootStatus("Reboot dibatalkan. Server tetap berjalan.", "ok");
        }
        else
        {
            SetRebootStatus("Gagal membatalkan reboot. Cek status server secara manual.", "danger");
        }
        RaiseStateChanged();
    }

    private async Task<(bool online, bool stillRebootRequired, string? error)> PollServerOnline(SshConnectionConfig config)
    {
        IsRebootPolling = true;
        SetRebootStatus("Menunggu server online kembali…", "info");
        var startedAt = DateTime.UtcNow;
        // Deadline nyata 5 menit — bukan jumlah percobaan, karena tiap ping bisa
        // memakan waktu sampai timeout koneksi.
        var deadline = startedAt.AddMinutes(5);
        var attempt = 0;
        while (DateTime.UtcNow < deadline)
        {
            attempt++;
            if (await _server.PingAsync(config))
            {
                SetRebootStatus("Server kembali online. Menyegarkan data…", "ok");
                IsRebootPolling = false;
                IsRebooting = false;
                try { Summary = await _update.GetAvailableUpdatesAsync(config); }
                catch { }
                RaiseStateChanged();
                return (true, Summary?.RebootRequired ?? false, null);
            }
            var elapsed = (int)(DateTime.UtcNow - startedAt).TotalSeconds;
            SetRebootStatus($"Menunggu server online… (percobaan {attempt}, {elapsed}s)", "info");
            try { await Task.Delay(TimeSpan.FromSeconds(5)); } catch { }
        }
        var errMsg = "Server masih offline setelah 5 menit. Cek manual via console provider VPS Anda.";
        SetRebootStatus(errMsg, "danger");
        IsRebootPolling = false;
        IsRebooting = false;
        return (false, false, errMsg);
    }

    public async Task LoadCleanupPreviewAsync(SshConnectionConfig config)
    {
        if (IsBusy) return;
        var token = AcquireToken();
        IsApplying = true;
        RaiseStateChanged();
        try
        {
            Cleanup = await _update.GetCleanupPreviewAsync(config, token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Cleanup = new CleanupPreview { ErrorMessage = ex.Message };
        }
        finally
        {
            IsApplying = false;
            RaiseStateChanged();
        }
    }

    public async Task<UpdateResult> RunAutoremoveAsync(SshConnectionConfig config)
    {
        var result = await RunApplyAsync(
            config,
            (cfg, prog) => _update.RunAutoremoveAsync(cfg, prog),
            "cleanup",
            r => $"Autoremove selesai. {r.PackagesUpgraded} package dihapus.");

        // Pratinjau lama sudah tidak relevan setelah pembersihan.
        try { Cleanup = await _update.GetCleanupPreviewAsync(config); } catch { }
        RaiseStateChanged();
        return result;
    }

    public async Task<bool> SetHoldAsync(SshConnectionConfig config, string packageName, bool hold)
    {
        if (IsBusy) return false;
        var token = AcquireToken();
        IsApplying = true;
        RaiseStateChanged();
        var success = false;
        try
        {
            success = await _update.SetHoldAsync(config, packageName, hold, token);
            await _logService.AddAsync(new UpdateLogEntry
            {
                StartedAt = DateTime.UtcNow,
                FinishedAt = DateTime.UtcNow,
                Action = hold ? "hold" : "unhold",
                Success = success,
                Summary = $"{(hold ? "Menahan" : "Melepas hold")} package {packageName}.",
                ErrorMessage = success ? null : "apt-mark menolak perintah.",
            });
            if (success)
            {
                Summary = await _update.GetAvailableUpdatesAsync(config, token);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            ProgressLog += "❌ Gagal hold/unhold: " + ex.Message + "\n";
        }
        finally
        {
            IsApplying = false;
            RaiseStateChanged();
        }
        return success;
    }

    public async Task RestartServicesAsync(SshConnectionConfig config, IReadOnlyList<string> units)
    {
        if (units.Count == 0) return;
        await RunApplyAsync(
            config,
            (cfg, prog) => _update.RestartServicesAsync(cfg, units, prog),
            "restart-service",
            _ => $"Service di-restart: {string.Join(", ", units)}.");
        RaiseStateChanged();
    }

    public void ClearResult()
    {
        Result = null;
        ProgressLog = string.Empty;
        RaiseStateChanged();
    }

    private CancellationToken AcquireToken()
    {
        lock (_lock)
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            return _cts.Token;
        }
    }

    private void SetRebootStatus(string message, string tone)
    {
        RebootStatus = message;
        RebootStatusTone = tone;
        RaiseStateChanged();
    }

    private void RaiseStateChanged()
    {
        try { StateChanged?.Invoke(); } catch { }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;
        }
    }
}
