using Renci.SshNet;
using VPS_Monitor_Desktop_App.Application.DTOs;

namespace VPS_Monitor_Desktop_App.Infrastructure.Ssh;

/// <summary>
/// Membuat <see cref="SshClient"/> dari <see cref="SshConnectionConfig"/>. Dipakai fitur
/// yang butuh satu sesi pendek (pratinjau/aksi perawatan service).
/// </summary>
internal static class SshClientFactory
{
    public static SshClient Create(SshConnectionConfig config, TimeSpan connectTimeout)
    {
        AuthenticationMethod authMethod = config.AuthMethod switch
        {
            SshAuthMethod.Password => new PasswordAuthenticationMethod(
                config.Username, config.Password ?? string.Empty),
            SshAuthMethod.PrivateKey => new PrivateKeyAuthenticationMethod(
                config.Username,
                new PrivateKeyFile(ResolveKeyStream(config.PrivateKey!))),
            _ => throw new InvalidOperationException(
                $"Metode autentikasi tidak dikenal: {config.AuthMethod}"),
        };

        var connectionInfo = new ConnectionInfo(config.Host, config.Port, config.Username, authMethod)
        {
            Timeout = connectTimeout,
        };

        return new SshClient(connectionInfo);
    }

    /// <summary>Kunci bisa berupa path file atau isi kunci itu sendiri (dari SecureStorage).</summary>
    public static Stream ResolveKeyStream(string privateKey)
    {
        if (File.Exists(privateKey))
            return new FileStream(privateKey, FileMode.Open, FileAccess.Read, FileShare.Read);
        return new MemoryStream(System.Text.Encoding.UTF8.GetBytes(privateKey));
    }
}
