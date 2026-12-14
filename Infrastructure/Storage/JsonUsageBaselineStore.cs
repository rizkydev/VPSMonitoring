using System.Text.Json;
using VPS_Monitor_Desktop_App.Application.Interfaces;

namespace VPS_Monitor_Desktop_App.Infrastructure.Storage;

/// <summary>
/// Baseline aktivitas terakhir per service, disimpan sebagai JSON di
/// <c>FileSystem.AppDataDirectory</c>. Dipakai ketika journal di server dirotasi
/// sehingga riwayat server lebih pendek dari jendela pemantauan yang diinginkan.
/// </summary>
public sealed class JsonUsageBaselineStore : IUsageBaselineStore
{
    private const string FileName = "usage_baseline.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly string _filePath;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public JsonUsageBaselineStore()
    {
        _filePath = Path.Combine(FileSystem.AppDataDirectory, FileName);
    }

    public async Task<IReadOnlyDictionary<string, DateTime>> GetLastActiveAsync()
    {
        if (!File.Exists(_filePath)) return new Dictionary<string, DateTime>();

        try
        {
            await using var stream = File.OpenRead(_filePath);
            var map = await JsonSerializer.DeserializeAsync<Dictionary<string, DateTime>>(stream, JsonOptions);
            return map ?? new Dictionary<string, DateTime>();
        }
        catch
        {
            // File corrupt — jangan crash, anggap belum ada baseline.
            return new Dictionary<string, DateTime>();
        }
    }

    public async Task RecordAsync(IReadOnlyDictionary<string, DateTime> lastActiveUtc)
    {
        if (lastActiveUtc.Count == 0) return;

        await _gate.WaitAsync();
        try
        {
            var existing = (await GetLastActiveAsync()).ToDictionary(pair => pair.Key, pair => pair.Value);

            foreach (var (name, timestamp) in lastActiveUtc)
            {
                if (existing.TryGetValue(name, out var current))
                {
                    if (timestamp > current) existing[name] = timestamp;
                }
                else
                {
                    existing[name] = timestamp;
                }
            }

            var tempPath = _filePath + ".tmp";
            await using (var stream = File.Create(tempPath))
            {
                await JsonSerializer.SerializeAsync(stream, existing, JsonOptions);
            }
            File.Move(tempPath, _filePath, overwrite: true);
        }
        finally
        {
            _gate.Release();
        }
    }
}
