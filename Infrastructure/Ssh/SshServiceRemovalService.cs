using System.Globalization;
using System.Text.RegularExpressions;
using VPS_Monitor_Desktop_App.Application.DTOs;
using VPS_Monitor_Desktop_App.Application.Interfaces;
using VPS_Monitor_Desktop_App.Application.Services;

namespace VPS_Monitor_Desktop_App.Infrastructure.Ssh;

/// <summary>
/// Perawatan service lewat SSH: menonaktifkan unit dan menghapus package pemiliknya.
/// Pratinjau memakai perintah baca + simulasi <c>apt-get -s purge</c>, jadi tidak ada
/// perubahan sebelum user mengonfirmasi.
/// </summary>
public sealed class SshServiceRemovalService : IServiceRemovalService
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);
    private const int PreviewTimeoutSeconds = 90;
    private const int ActionTimeoutSeconds = 240;

    public async Task<ServiceRemovalPreview> PreviewAsync(
        SshConnectionConfig config,
        string serviceName,
        CancellationToken ct = default)
    {
        if (!TryNormalize(serviceName, out var service))
            return Failed(serviceName, "Nama service tidak valid.");

        try
        {
            var output = await ExecuteAsync(config, BuildPreviewCommand(service), PreviewTimeoutSeconds, ct);
            return ParsePreview(service, output);
        }
        catch (OperationCanceledException)
        {
            return Failed(service, "Pratinjau dibatalkan.");
        }
        catch (Exception ex)
        {
            return Failed(service, $"Gagal membaca pratinjau: {ex.Message}");
        }
    }

    public async Task<ServiceRemovalResult> DisableAsync(
        SshConnectionConfig config,
        string serviceName,
        CancellationToken ct = default)
    {
        if (!TryNormalize(serviceName, out var service))
            return new ServiceRemovalResult { Success = false, Message = "Nama service tidak valid." };

        if (ProtectedServices.BlockReason(service) is { } blocked)
            return new ServiceRemovalResult { Success = false, Message = blocked };

        var command =
            "svc='" + service + "'\n" +
            "systemctl disable --now \"$svc\" 2>&1\n" +
            "rc=$?\n" +
            "echo \"ACTIVE:$(systemctl is-active \"$svc\" 2>/dev/null)\"\n" +
            "echo \"ENABLED:$(systemctl is-enabled \"$svc\" 2>/dev/null)\"\n" +
            "echo EXIT:$rc\n";

        try
        {
            var output = await ExecuteAsync(config, command, ActionTimeoutSeconds, ct);
            var success = Regex.IsMatch(output, @"EXIT:0\b");
            return new ServiceRemovalResult
            {
                Success = success,
                Message = success
                    ? $"{service} dihentikan dan dinonaktifkan. Nyalakan lagi dengan systemctl enable --now {service}."
                    : $"Perintah disable gagal dijalankan untuk {service}.",
                Output = output.Trim(),
            };
        }
        catch (Exception ex)
        {
            return new ServiceRemovalResult { Success = false, Message = $"Gagal menonaktifkan: {ex.Message}" };
        }
    }

    public async Task<ServiceRemovalResult> PurgeAsync(
        SshConnectionConfig config,
        string serviceName,
        CancellationToken ct = default)
    {
        if (!TryNormalize(serviceName, out var service))
            return new ServiceRemovalResult { Success = false, Message = "Nama service tidak valid." };

        if (ProtectedServices.BlockReason(service) is { } blocked)
            return new ServiceRemovalResult { Success = false, Message = blocked };

        // Package di-resolve ulang di server: hasil pratinjau bisa sudah basi.
        var command = $$"""
            set +e
            {{PackageResolver(service)}}
            if [ -z "$pkg" ]; then
              echo "ERR:Tidak bisa menentukan package untuk $svc"
              echo EXIT:1
              exit 0
            fi
            echo "PACKAGE:$pkg"
            systemctl disable --now "$svc" 2>&1
            DEBIAN_FRONTEND=noninteractive apt-get purge -y "$pkg" 2>&1
            echo EXIT:$?
            echo "ACTIVE:$(systemctl is-active "$svc" 2>/dev/null)"
            """;

        try
        {
            var output = await ExecuteAsync(config, command, ActionTimeoutSeconds, ct);
            var package = Regex.Match(output, @"PACKAGE:(.+)").Groups[1].Value.Trim();
            var success = Regex.IsMatch(output, @"EXIT:0\b");

            return new ServiceRemovalResult
            {
                Success = success,
                Message = success
                    ? $"{service} dan paket {package} sudah dihapus."
                    : $"Purge {service} gagal. Baca output untuk detail (biasanya butuh root atau package terkunci).",
                Output = output.Trim(),
            };
        }
        catch (Exception ex)
        {
            return new ServiceRemovalResult { Success = false, Message = $"Gagal menghapus: {ex.Message}" };
        }
    }

    // -------- Command --------

    /// <summary>
    /// Potongan shell untuk menentukan package pemilik unit. <c>dpkg -S</c> mengeluarkan
    /// "paket: /path" (bisa beberapa paket dipisah koma), jadi ambil nama paketnya saja dan
    /// utamakan yang namanya cocok dengan nama service. Hasilnya di <c>$unit</c> dan <c>$pkg</c>.
    /// </summary>
    private static string PackageResolver(string service) => $$"""
        svc='{{service}}'
        unit=$(systemctl show -p FragmentPath --value "$svc" 2>/dev/null)
        pkg=""
        if [ -n "$unit" ] && [ -f "$unit" ]; then
          cands=$(dpkg -S "$unit" 2>/dev/null | grep -v '^diversion' | head -1 | sed 's/:.*//' | tr ',' '\n' | tr -d ' ')
          pkg=$(printf '%s\n' "$cands" | grep -m1 -x -F "$svc" || printf '%s\n' "$cands" | grep -m1 -F "$svc" || printf '%s\n' "$cands" | head -1)
        fi
        if [ -z "$pkg" ]; then
          pkg=$(dpkg-query -W -f='${Package}\n' "$svc" 2>/dev/null | head -1)
        fi
        """;

    private static string BuildPreviewCommand(string service) => $$"""
        set +e
        {{PackageResolver(service)}}
        echo @@UNIT@@
        echo "$unit"
        echo @@ACTIVE@@
        systemctl is-active "$svc" 2>/dev/null
        echo @@ENABLED@@
        systemctl is-enabled "$svc" 2>/dev/null
        echo @@PKG@@
        echo "$pkg"
        echo @@CANDS@@
        if [ -n "$cands" ]; then printf '%s\n' "$cands"; fi
        echo @@REVERSE@@
        systemctl list-dependencies --reverse --plain --no-pager "$svc" 2>/dev/null | tail -n +2 | sed 's/^[^a-zA-Z0-9]*//'
        echo @@RDEPENDS@@
        if [ -n "$pkg" ]; then
          apt-cache rdepends --installed --no-recommends --no-suggests "$pkg" 2>/dev/null | grep -v 'Reverse Depends:' | tail -n +2
        fi
        echo @@PURGE@@
        if [ -n "$pkg" ]; then
          dry=$(DEBIAN_FRONTEND=noninteractive apt-get -s purge "$pkg" 2>&1)
          echo "$dry" | sed -n -e 's/^Remv \([^ ]*\).*/\1/p' -e 's/^Purg \([^ ]*\).*/\1/p' | sort -u
          echo @@PURGEERR@@
          echo "$dry" | grep '^E:' | head -3
          echo @@SIZES@@
          for p in $(echo "$dry" | sed -n -e 's/^Remv \([^ ]*\).*/\1/p' -e 's/^Purg \([^ ]*\).*/\1/p' | sort -u); do
            dpkg-query -W -f='${Package}\t${Installed-Size}\n' "$p" 2>/dev/null
          done
        fi
        echo @@END@@
        """;

    // -------- Parsing --------

    private static ServiceRemovalPreview ParsePreview(string service, string output)
    {
        var sections = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var current = string.Empty;
        var buffer = new List<string>();

        foreach (var raw in output.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("@@", StringComparison.Ordinal) && line.EndsWith("@@", StringComparison.Ordinal))
            {
                if (current.Length > 0) sections[current] = buffer;
                current = line.Trim('@');
                buffer = new List<string>();
                continue;
            }
            buffer.Add(line);
        }
        if (current.Length > 0) sections[current] = buffer;

        var unitPath = FirstValue(sections, "UNIT");
        var activeState = FirstValue(sections, "ACTIVE") is { Length: > 0 } a ? a : "unknown";
        var enabledState = FirstValue(sections, "ENABLED") is { Length: > 0 } e ? e : "unknown";
        var packageName = FirstValue(sections, "PKG");

        var affected = CleanLines(sections, "PURGE")
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var sizes = ParseSizes(sections.GetValueOrDefault("SIZES"));
        var totalSizeKb = sizes
            .Where(s => affected.Contains(s.Key, StringComparer.OrdinalIgnoreCase))
            .Sum(s => s.Value);

        var dependents = CleanLines(sections, "REVERSE")
            .Where(u => u.Contains('.', StringComparison.Ordinal) && u != service + ".service")
            .Distinct(StringComparer.Ordinal)
            .OrderBy(u => u, StringComparer.OrdinalIgnoreCase)
            .Take(12)
            .ToList();

        var packageDependents = CleanLines(sections, "RDEPENDS")
            .Where(p => !p.EndsWith(':'))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var packageCandidates = CleanLines(sections, "CANDS");

        var warnings = new List<string>();
        if (activeState == "active")
            warnings.Add("Service sedang aktif — purge akan menghentikannya sekarang.");
        if (dependents.Count > 0)
            warnings.Add($"Unit lain bergantung pada service ini: {string.Join(", ", dependents.Take(5))}.");
        if (packageDependents.Count > 0)
            warnings.Add($"Paket lain bergantung pada paket ini: {string.Join(", ", packageDependents.Take(5))}.");
        if (packageCandidates.Count > 1)
            warnings.Add($"Unit file disediakan beberapa paket ({string.Join(", ", packageCandidates)}); "
                       + $"purge memakai {packageName}.");
        if (affected.Count > 1)
            warnings.Add($"Purge ikut menghapus {affected.Count - 1} package lain (lihat daftar di atas).");
        warnings.AddRange(CleanLines(sections, "PURGEERR"));

        var blocked =
            ProtectedServices.BlockReason(service)
            ?? (packageName is { Length: > 0 } ? ProtectedServices.BlockReason(packageName) : null)
            ?? affected.Select(ProtectedServices.BlockReason).FirstOrDefault(r => r is not null);

        return new ServiceRemovalPreview
        {
            ServiceName = service,
            IsInstalled = unitPath.Length > 0,
            UnitPath = unitPath,
            PackageName = packageName is { Length: > 0 } ? packageName : null,
            ActiveState = activeState,
            EnabledState = enabledState,
            DependentUnits = dependents,
            PackageDependents = packageDependents,
            AffectedPackages = affected,
            TotalSizeKb = totalSizeKb,
            Warnings = warnings,
            BlockedReason = blocked,
        };
    }

    private static ServiceRemovalPreview Failed(string service, string error) => new()
    {
        ServiceName = (service ?? string.Empty).Trim(),
        ErrorMessage = error,
    };

    private static string FirstValue(Dictionary<string, List<string>> sections, string key) =>
        sections.TryGetValue(key, out var lines)
            ? lines.Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? string.Empty
            : string.Empty;

    private static List<string> CleanLines(Dictionary<string, List<string>> sections, string key)
    {
        if (!sections.TryGetValue(key, out var lines)) return new List<string>();

        return lines
            .Select(l => l.Trim().Trim('|').Trim())
            .Where(l => l.Length > 0)
            .ToList();
    }

    private static Dictionary<string, long> ParseSizes(List<string>? lines)
    {
        var result = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        if (lines is null) return result;

        foreach (var raw in lines)
        {
            var parts = raw.Trim().Split('\t');
            if (parts.Length < 2) continue;
            if (!long.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var kb))
                continue;
            result[parts[0].Trim()] = kb;
        }
        return result;
    }

    private static bool TryNormalize(string serviceName, out string service)
    {
        service = (serviceName ?? string.Empty).Trim();
        if (service.EndsWith(".service", StringComparison.Ordinal))
            service = service[..^".service".Length];

        return service.Length > 0 && Regex.IsMatch(service, @"^[a-zA-Z0-9_@\.\-]+$");
    }

    // -------- SSH --------

    private static async Task<string> ExecuteAsync(
        SshConnectionConfig config,
        string command,
        int timeoutSeconds,
        CancellationToken ct)
    {
        using var client = SshClientFactory.Create(config, ConnectTimeout);
        await Task.Run(() => client.Connect(), ct);
        if (!client.IsConnected)
            throw new InvalidOperationException("Gagal terhubung ke server.");

        try
        {
            using var cmd = client.CreateCommand(command);
            cmd.CommandTimeout = TimeSpan.FromSeconds(timeoutSeconds);
            return cmd.Execute() ?? string.Empty;
        }
        finally
        {
            try { client.Disconnect(); } catch { /* ignore */ }
        }
    }
}
