using System.Globalization;
using System.Text.RegularExpressions;
using Renci.SshNet;
using VPS_Monitor_Desktop_App.Application.DTOs;
using VPS_Monitor_Desktop_App.Application.Interfaces;

namespace VPS_Monitor_Desktop_App.Infrastructure.Ssh;

/// <summary>
/// Membaca bukti pemakaian lewat SSH:
/// 1. Aktivitas terakhir per unit dari journal (<c>journalctl -o short-unix</c>) — epoch,
///    jadi tidak bergantung locale.
/// 2. Binary package manual yang pernah tercatat dieksekusi (<c>lastcomm</c>), kalau
///    process accounting aktif di server.
/// Semua perintah hanya membaca.
/// </summary>
public sealed class SshServerUsageService : IServerUsageService
{
    private const int CommandTimeoutSeconds = 120;

    public async Task<UsageReport> GetUsageReportAsync(
        SshConnectionConfig config,
        IReadOnlyList<string> units,
        CancellationToken ct = default)
    {
        var safeUnits = (units ?? Array.Empty<string>())
            .Select(u => u.Trim())
            .Where(u => u.Length > 0 && Regex.IsMatch(u, @"^[a-zA-Z0-9_@\.\-]+$"))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        try
        {
            var output = await ExecuteAsync(config, BuildCommand(safeUnits), ct);
            return Parse(output, safeUnits);
        }
        catch (OperationCanceledException)
        {
            return new UsageReport { ErrorMessage = "Pemindaian dibatalkan." };
        }
        catch (Exception ex)
        {
            return new UsageReport { ErrorMessage = $"Gagal memindai pemakaian: {ex.Message}" };
        }
    }

    private static string BuildCommand(IReadOnlyList<string> units)
    {
        var unitList = units.Count > 0 ? string.Join(" ", units) : "__none__";

        return
            "echo @@ACCT@@$(command -v lastcomm >/dev/null 2>&1 && echo yes || echo no)\n" +
            "echo @@UNITS@@\n" +
            "for u in " + unitList + "; do\n" +
            "  ts=$(journalctl -u \"$u\" -n 1 -o short-unix --no-pager 2>/dev/null | tail -1 | awk '{print $1}')\n" +
            "  echo \"$u|$ts\"\n" +
            "done\n" +
            "echo @@CMDS@@\n" +
            "lastcomm 2>/dev/null | head -5000 | awk '{print $1}' | sort -u\n" +
            "echo @@PKGS@@\n" +
            "if command -v lastcomm >/dev/null 2>&1; then\n" +
            "  dpkg-query -W -f='${Installed-Size} ${Package}\\n' 2>/dev/null | sort -rn | head -60 | while read -r size pkg; do\n" +
            "    apt-mark showmanual 2>/dev/null | grep -qx \"$pkg\" || continue\n" +
            "    bins=$(dpkg -L \"$pkg\" 2>/dev/null | grep -E '^/usr/(s?bin|games)/' | xargs -r -n1 basename 2>/dev/null | sort -u | head -3 | tr '\\n' ',')\n" +
            "    [ -z \"$bins\" ] && continue\n" +
            "    echo \"$pkg|$size|$bins\"\n" +
            "  done\n" +
            "fi\n";
    }

    private static UsageReport Parse(string output, IReadOnlyList<string> requestedUnits)
    {
        var accounting = false;
        var services = new List<ServiceUsage>();
        var commands = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var packages = new List<PackageUsage>();

        var section = string.Empty;
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;

            if (line.StartsWith("@@ACCT@@", StringComparison.Ordinal))
            {
                accounting = line["@@ACCT@@".Length..].Trim().Equals("yes", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (line.StartsWith("@@UNITS@@", StringComparison.Ordinal)) { section = "units"; continue; }
            if (line.StartsWith("@@CMDS@@", StringComparison.Ordinal)) { section = "cmds"; continue; }
            if (line.StartsWith("@@PKGS@@", StringComparison.Ordinal)) { section = "pkgs"; continue; }

            switch (section)
            {
                case "units":
                {
                    var parts = line.Split('|', 2);
                    var name = parts[0].Trim();
                    if (name.Length == 0) break;
                    DateTime? last = null;
                    if (parts.Length > 1 && parts[1].Trim().Length > 0
                        && double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var epoch)
                        && epoch > 0)
                    {
                        last = DateTimeOffset.FromUnixTimeSeconds((long)epoch).UtcDateTime;
                    }
                    services.Add(new ServiceUsage { Name = name, LastActivityUtc = last, Source = last is null ? "-" : "journal" });
                    break;
                }
                case "cmds":
                    commands.Add(line);
                    break;
                case "pkgs":
                {
                    var parts = line.Split('|', 3);
                    if (parts.Length < 3) break;
                    var binaries = parts[2]
                        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .ToList();
                    if (binaries.Count == 0) break;

                    _ = int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sizeKb);
                    var usedBinary = binaries.FirstOrDefault(b => HasExecutionRecord(b, commands));

                    packages.Add(new PackageUsage
                    {
                        Package = parts[0].Trim(),
                        InstalledSizeKb = sizeKb,
                        Binaries = binaries,
                        UsedBinary = usedBinary,
                    });
                    break;
                }
            }
        }

        // Unit yang diminta tapi tidak muncul di output tetap dilaporkan sebagai "tidak diketahui".
        foreach (var unit in requestedUnits)
        {
            if (services.All(s => !string.Equals(s.Name, unit, StringComparison.OrdinalIgnoreCase)))
            {
                services.Add(new ServiceUsage { Name = unit, LastActivityUtc = null, Source = "-" });
            }
        }

        return new UsageReport
        {
            AccountingAvailable = accounting,
            Services = services
                .OrderByDescending(s => s.IdleDays ?? int.MaxValue)
                .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            Packages = packages
                .OrderBy(p => p.HasExecutionRecord)
                .ThenByDescending(p => p.InstalledSizeKb)
                .ToList(),
        };
    }

    /// <summary>
    /// Nama command di pacct lama dipotong (~15 karakter), jadi cocokkan juga secara prefix.
    /// </summary>
    private static bool HasExecutionRecord(string binary, HashSet<string> commands)
    {
        if (commands.Contains(binary)) return true;
        if (binary.Length < 8) return false;

        foreach (var command in commands)
        {
            if (command.Length < 8) continue;
            if (binary.StartsWith(command, StringComparison.OrdinalIgnoreCase)
                || command.StartsWith(binary, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static async Task<string> ExecuteAsync(
        SshConnectionConfig config,
        string command,
        CancellationToken ct)
    {
        var authMethod = config.AuthMethod switch
        {
            SshAuthMethod.Password => (AuthenticationMethod)
                new PasswordAuthenticationMethod(config.Username, config.Password ?? string.Empty),
            SshAuthMethod.PrivateKey => new PrivateKeyAuthenticationMethod(
                config.Username,
                new PrivateKeyFile(ResolveKeyStream(config.PrivateKey!))),
            _ => throw new InvalidOperationException($"Metode autentikasi tidak dikenal: {config.AuthMethod}"),
        };

        var connectionInfo = new ConnectionInfo(config.Host, config.Port, config.Username, authMethod)
        {
            Timeout = TimeSpan.FromSeconds(15),
        };

        using var client = new SshClient(connectionInfo);
        await Task.Run(() => client.Connect(), ct);
        if (!client.IsConnected)
            throw new InvalidOperationException("Gagal terhubung ke server.");

        try
        {
            using var cmd = client.CreateCommand(command);
            cmd.CommandTimeout = TimeSpan.FromSeconds(CommandTimeoutSeconds);
            return cmd.Execute() ?? string.Empty;
        }
        finally
        {
            try { client.Disconnect(); } catch { /* ignore */ }
        }
    }

    private static Stream ResolveKeyStream(string privateKey)
    {
        if (File.Exists(privateKey))
            return new FileStream(privateKey, FileMode.Open, FileAccess.Read, FileShare.Read);
        return new MemoryStream(System.Text.Encoding.UTF8.GetBytes(privateKey));
    }
}
