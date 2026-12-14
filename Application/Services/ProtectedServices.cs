namespace VPS_Monitor_Desktop_App.Application.Services;

/// <summary>
/// Service/package inti yang tidak boleh dinonaktifkan atau dihapus lewat aplikasi.
/// Menonaktifkan salah satunya bisa memutus akses SSH, mematikan firewall, atau merusak
/// manajemen paket — kerusakan yang tidak bisa diperbaiki dari aplikasi ini.
/// </summary>
public static class ProtectedServices
{
    private static readonly string[] ProtectedPrefixes =
    {
        "ssh", "openssh", "systemd", "journald", "dbus", "udev", "polkit",
        "cron", "atd", "sudo", "apt", "dpkg", "unattended-upgrades",
        "netplan", "networking", "ifupdown", "resolvconf", "networkd",
        "grub", "linux-image", "linux-headers", "init", "libc6",
        "ufw", "fail2ban", "rsyslog", "apparmor", "snapd",
    };

    /// <summary>Alasan penolakan, atau null kalau service boleh diubah.</summary>
    public static string? BlockReason(string serviceOrPackage)
    {
        var name = (serviceOrPackage ?? string.Empty).Trim();
        if (name.Length == 0) return "Nama service kosong.";

        var lowered = name.ToLowerInvariant();
        foreach (var prefix in ProtectedPrefixes)
        {
            if (lowered.StartsWith(prefix, StringComparison.Ordinal))
            {
                return $"\"{name}\" termasuk komponen inti sistem ({prefix}: akses SSH, "
                     + "manajemen paket, atau keamanan). Ubah manual lewat SSH kalau memang perlu.";
            }
        }

        return null;
    }

    public static bool IsProtected(string serviceOrPackage) => BlockReason(serviceOrPackage) is not null;
}
