using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Renci.SshNet;
using VPS_Monitor_Desktop_App.Application.DTOs;
using VPS_Monitor_Desktop_App.Application.Interfaces;

namespace VPS_Monitor_Desktop_App.Infrastructure.Ssh;

/// <summary>
/// Bagian dari <see cref="SshUpdateService"/> untuk operasi lanjutan: pratinjau
/// pembersihan, autoremove, hold/unhold package, restart service, dan riwayat apt.
/// Semua operasi pembacaan memakai perintah dry-run (tidak mengubah server).
/// </summary>
public sealed partial class SshUpdateService
{
    // Perintah pengumpul data preview. Semua hanya membaca atau memakai mode simulasi (-s).
    private const string CleanupProbeCommand =
        "echo @@CACHE@@; du -sm /var/cache/apt/archives 2>/dev/null | cut -f1; " +
        "echo @@AUTOREMOVE@@; DEBIAN_FRONTEND=noninteractive apt-get -s autoremove 2>/dev/null " +
        "| sed -n -e 's/^Remv \\([^ ]*\\).*/\\1/p' -e 's/^Purg \\([^ ]*\\).*/\\1/p'; " +
        @"echo @@KERNELS@@; uname -r; dpkg-query -W -f='${Package}\n' 'linux-image-[0-9]*' 2>/dev/null";

    public async Task<CleanupPreview> GetCleanupPreviewAsync(
        SshConnectionConfig config,
        CancellationToken ct = default)
    {
        try
        {
            var output = await ExecuteAsync(config, CleanupProbeCommand, 90, ct);
            return ParseCleanupPreview(output);
        }
        catch (Exception ex)
        {
            return new CleanupPreview { ErrorMessage = $"Gagal membaca pratinjau: {ex.Message}" };
        }
    }

    public Task<UpdateResult> RunAutoremoveAsync(
        SshConnectionConfig config,
        IProgress<string>? progress = null,
        CancellationToken ct = default) =>
        RunUpgradeInternalAsync(
            config,
            "DEBIAN_FRONTEND=noninteractive apt-get autoremove --purge -y 2>&1",
            "apt-get autoremove --purge",
            progress,
            ct);

    public async Task<bool> SetHoldAsync(
        SshConnectionConfig config,
        string packageName,
        bool hold,
        CancellationToken ct = default)
    {
        var name = Regex.Replace(packageName.Trim(), @"[^a-zA-Z0-9\.\+\-:]", string.Empty);
        if (name.Length == 0) return false;

        var command = $"apt-mark {(hold ? "hold" : "unhold")} {name} 2>&1; echo EXIT:$?";
        try
        {
            var output = await ExecuteAsync(config, command, 30, ct);
            return Regex.IsMatch(output, @"EXIT:0\b");
        }
        catch
        {
            return false;
        }
    }

    public async Task<UpdateResult> RestartServicesAsync(
        SshConnectionConfig config,
        IReadOnlyList<string> units,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        // Hanya nama unit yang aman (huruf, angka, . @ _ -).
        var safe = units
            .Select(u => u.Trim())
            .Where(u => u.Length > 0 && Regex.IsMatch(u, @"^[a-zA-Z0-9_@\.\-]+$"))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (safe.Count == 0)
            return new UpdateResult { Success = false, ErrorMessage = "Tidak ada unit valid untuk di-restart." };

        var list = string.Join(" ", safe);
        return await RunUpgradeInternalAsync(
            config,
            $"systemctl restart {list} 2>&1; echo EXIT:$?",
            $"systemctl restart {list}",
            progress,
            ct);
    }

    public async Task<IReadOnlyList<AptHistoryEntry>> GetAptHistoryAsync(
        SshConnectionConfig config,
        int maxEntries = 40,
        CancellationToken ct = default)
    {
        try
        {
            // Ambil ekor file supaya tidak membaca seluruh history di server besar.
            var output = await ExecuteAsync(
                config,
                "tail -n 600 /var/log/apt/history.log 2>/dev/null",
                60,
                ct);
            return ParseAptHistory(output, maxEntries);
        }
        catch
        {
            return Array.Empty<AptHistoryEntry>();
        }
    }

    // -------- Helpers --------

    private static async Task<string> ExecuteAsync(
        SshConnectionConfig config,
        string command,
        int timeoutSeconds,
        CancellationToken ct)
    {
        using var client = CreateClient(config);
        await Task.Run(() => client.Connect(), ct);
        if (!client.IsConnected)
            throw new InvalidOperationException("Gagal terhubung ke server.");

        try
        {
            using var cmd = client.CreateCommand(command);
            cmd.CommandTimeout = TimeSpan.FromSeconds(timeoutSeconds);
            var result = cmd.Execute();
            return result ?? string.Empty;
        }
        finally
        {
            try { client.Disconnect(); } catch { /* ignore */ }
        }
    }

    private static IReadOnlyList<string> ParsePlainLines(string output) =>
        output.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();

    private static IReadOnlyList<string> ParseNeedrestartServices(string output) =>
        output.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.StartsWith("NEEDRESTART-SVC:", StringComparison.Ordinal))
            .Select(l => l["NEEDRESTART-SVC:".Length..].Trim())
            .Where(l => l.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(l => l, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static CleanupPreview ParseCleanupPreview(string output)
    {
        var cacheMb = 0;
        var autoremove = new List<string>();
        var installedKernels = new List<string>();
        var runningKernel = string.Empty;

        var section = string.Empty;
        var kernelLines = new List<string>();

        foreach (var raw in output.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("@@CACHE@@", StringComparison.Ordinal)) { section = "cache"; continue; }
            if (line.StartsWith("@@AUTOREMOVE@@", StringComparison.Ordinal)) { section = "autoremove"; continue; }
            if (line.StartsWith("@@KERNELS@@", StringComparison.Ordinal)) { section = "kernels"; continue; }
            if (line.Length == 0) continue;

            switch (section)
            {
                case "cache":
                    if (int.TryParse(line, NumberStyles.Integer, CultureInfo.InvariantCulture, out var mb))
                        cacheMb = mb;
                    break;
                case "autoremove":
                    autoremove.Add(line);
                    break;
                case "kernels":
                    kernelLines.Add(line);
                    break;
            }
        }

        if (kernelLines.Count > 0)
        {
            runningKernel = kernelLines[0];
            installedKernels.AddRange(kernelLines.Skip(1));
        }

        return new CleanupPreview
        {
            CacheSizeMb = cacheMb,
            AutoremovePackages = autoremove.Distinct(StringComparer.Ordinal).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList(),
            InstalledKernels = installedKernels.Distinct(StringComparer.Ordinal).OrderByDescending(k => k, StringComparer.OrdinalIgnoreCase).ToList(),
            RunningKernel = runningKernel,
        };
    }

    private static IReadOnlyList<AptHistoryEntry> ParseAptHistory(string output, int maxEntries)
    {
        var entries = new List<AptHistoryEntry>();
        var block = new List<string>();

        foreach (var raw in output.Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.Trim().Length == 0)
            {
                AddBlock(block, entries);
                block.Clear();
                continue;
            }
            block.Add(line);
        }
        AddBlock(block, entries);

        return entries
            .OrderByDescending(e => e.StartDate ?? DateTime.MinValue)
            .Take(maxEntries)
            .ToList();

        static void AddBlock(List<string> lines, List<AptHistoryEntry> target)
        {
            if (lines.Count == 0) return;

            DateTime? start = null, end = null;
            var commandLine = string.Empty;
            var upgraded = new List<string>();
            var installed = new List<string>();
            var removed = new List<string>();

            foreach (var line in lines)
            {
                var idx = line.IndexOf(':');
                if (idx <= 0) continue;

                var key = line[..idx].Trim();
                var value = line[(idx + 1)..].Trim();

                switch (key)
                {
                    case "Start-Date":
                        start = TryParseAptDate(value);
                        break;
                    case "End-Date":
                        end = TryParseAptDate(value);
                        break;
                    case "Commandline":
                        commandLine = value;
                        break;
                    case "Upgrade":
                        upgraded.AddRange(ParsePackageList(value));
                        break;
                    case "Install":
                        installed.AddRange(ParsePackageList(value));
                        break;
                    case "Remove":
                    case "Purge":
                        removed.AddRange(ParsePackageList(value));
                        break;
                }
            }

            if (start is null && upgraded.Count == 0 && installed.Count == 0 && removed.Count == 0) return;

            target.Add(new AptHistoryEntry
            {
                StartDate = start,
                EndDate = end,
                CommandLine = commandLine,
                Upgraded = upgraded,
                Installed = installed,
                Removed = removed,
            });
        }

        static DateTime? TryParseAptDate(string value)
        {
            // Format apt: "2026-09-11  03:00:01" (dua spasi). Parse sebagai waktu server
            // (Kind Unspecified) — jangan dikonversi ke zona waktu mesin ini.
            var normalized = Regex.Replace(value, @"\s+", " ").Trim();
            return DateTime.TryParse(normalized, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)
                ? dt
                : null;
        }

        static IEnumerable<string> ParsePackageList(string value) =>
            value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(item =>
                {
                    // "nama:arch (versi lama, versi baru, automatic)"
                    var name = item;
                    var paren = name.IndexOf('(');
                    if (paren > 0) name = name[..paren];
                    var colon = name.IndexOf(':');
                    if (colon > 0) name = name[..colon];
                    return name.Trim();
                })
                .Where(name => name.Length > 0);
    }
}
