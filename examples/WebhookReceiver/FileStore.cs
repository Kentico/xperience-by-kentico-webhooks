using System.Text.Json;
using System.Text.RegularExpressions;

namespace WebhookReceiver;

/// <summary>
/// File storage: one JSON file per endpoint config and per recorded request, under <c>Receiver:DataPath</c>.
/// Writes take one lock (state changes such as the <c>failNext</c> countdown must not interleave) and
/// go through a temp file, so readers never see a partial file. Record IDs are sortable timestamps,
/// so file name order is arrival order.
/// </summary>
public sealed partial class FileStore
{
    private static readonly JsonSerializerOptions jsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly Lock writeLock = new();
    private readonly string endpointsPath;
    private readonly string hooksPath;
    private readonly string sentPath;

    // webhook-id values seen per endpoint, loaded from disk on first use
    private readonly Dictionary<string, HashSet<string>> seenMessageIds = new(StringComparer.Ordinal);
    private long lastIdTicks;

    public FileStore(IConfiguration configuration, IHostEnvironment environment)
    {
        DataPath = Path.GetFullPath(Path.Combine(environment.ContentRootPath, configuration["Receiver:DataPath"] ?? Path.Combine("App_Data", "receiver")));
        endpointsPath = Path.Combine(DataPath, "endpoints");
        hooksPath = Path.Combine(DataPath, "hooks");
        sentPath = Path.Combine(DataPath, "sent");
        Directory.CreateDirectory(endpointsPath);
        Directory.CreateDirectory(hooksPath);
        Directory.CreateDirectory(sentPath);
    }

    public string DataPath { get; }

    /// <summary>Endpoint names become file and folder names: letters, digits, '.', '_', '-'.</summary>
    public static bool IsValidName(string name) => NamePattern().IsMatch(name);

    public EndpointConfig SaveEndpoint(string name, EndpointConfig config)
    {
        config.Name = name;
        config.UpdatedAt = DateTimeOffset.UtcNow;
        lock (writeLock)
        {
            WriteJson(EndpointFile(name), config);
        }

        return config;
    }

    public EndpointConfig? GetEndpoint(string name) => ReadJson<EndpointConfig>(EndpointFile(name));

    public bool DeleteEndpoint(string name)
    {
        lock (writeLock)
        {
            string file = EndpointFile(name);
            if (!File.Exists(file))
            {
                return false;
            }

            File.Delete(file);
            return true;
        }
    }

    /// <summary>
    /// Records a request to <c>/hooks/{name}</c> and decides the response from the endpoint config
    /// (consuming one <c>failNext</c>).
    /// </summary>
    public RecordedRequest RecordHook(string name, DateTimeOffset receivedAt, string method, string path, string query, Dictionary<string, string> headers, byte[] body)
    {
        lock (writeLock)
        {
            var config = GetEndpoint(name);
            var signature = StandardWebhooks.Verify(config?.Secret, headers, body, receivedAt);

            RecordedResponse response;
            if (config is { FailNext: > 0 })
            {
                config.FailNext--;
                WriteJson(EndpointFile(name), config);
                response = new(config.FailStatus, config.ResponseBody ?? """{"error":"Simulated failure"}""", config.DelayMs);
            }
            else
            {
                response = new(config?.ResponseStatus ?? 200, config?.ResponseBody ?? """{"received":true}""", config?.DelayMs ?? 0);
            }

            headers.TryGetValue(StandardWebhooks.IdHeader, out string? webhookId);
            bool duplicate = !string.IsNullOrEmpty(webhookId) && !SeenMessageIds(name).Add(webhookId);

            var record = new RecordedRequest(
                NextId(receivedAt),
                name,
                receivedAt,
                method,
                path,
                query,
                headers,
                Convert.ToBase64String(body),
                Utf8.TryDecode(body),
                body.Length,
                webhookId,
                duplicate,
                signature,
                response);

            string folder = Path.Combine(hooksPath, name);
            Directory.CreateDirectory(folder);
            WriteJson(Path.Combine(folder, $"{record.Id}.json"), record);

            return record;
        }
    }

    public IReadOnlyList<RecordedRequest> ListHookRequests(string name, string? since) =>
        ReadAll<RecordedRequest>(Path.Combine(hooksPath, name), since);

    public void ClearHookRequests(string name)
    {
        lock (writeLock)
        {
            string folder = Path.Combine(hooksPath, name);
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }

            seenMessageIds.Remove(name);
        }
    }

    public string NewId(DateTimeOffset at)
    {
        lock (writeLock)
        {
            return NextId(at);
        }
    }

    public void RecordSent(SendResult result)
    {
        lock (writeLock)
        {
            WriteJson(Path.Combine(sentPath, $"{result.Id}.json"), result);
        }
    }

    public IReadOnlyList<SendResult> ListSent(string? since) => ReadAll<SendResult>(sentPath, since);

    public void ClearSent()
    {
        lock (writeLock)
        {
            foreach (string file in Directory.EnumerateFiles(sentPath, "*.json"))
            {
                File.Delete(file);
            }
        }
    }

    // Caller holds writeLock. Monotonic ticks, so IDs stay unique and ordered under load.
    private string NextId(DateTimeOffset at)
    {
        long ticks = Math.Max(at.UtcTicks, lastIdTicks + 1);
        lastIdTicks = ticks;
        return new DateTime(ticks, DateTimeKind.Utc).ToString("yyyyMMdd'T'HHmmssfffffff'Z'", System.Globalization.CultureInfo.InvariantCulture);
    }

    // Caller holds writeLock
    private HashSet<string> SeenMessageIds(string name)
    {
        if (!seenMessageIds.TryGetValue(name, out var ids))
        {
            ids = ListHookRequests(name, null)
                .Select(r => r.WebhookId)
                .OfType<string>()
                .ToHashSet(StringComparer.Ordinal);
            seenMessageIds[name] = ids;
        }

        return ids;
    }

    private string EndpointFile(string name) => Path.Combine(endpointsPath, $"{name}.json");

    private static List<T> ReadAll<T>(string folder, string? since)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        return Directory.EnumerateFiles(folder, "*.json")
            .Select(Path.GetFileNameWithoutExtension)
            .OfType<string>()
            .Where(id => since is null || string.CompareOrdinal(id, since) > 0)
            .Order(StringComparer.Ordinal)
            .Select(id => ReadJson<T>(Path.Combine(folder, $"{id}.json")))
            .OfType<T>()
            .ToList();
    }

    private static T? ReadJson<T>(string file)
    {
        try
        {
            using var stream = File.OpenRead(file);
            return JsonSerializer.Deserialize<T>(stream, jsonOptions);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // Missing, or deleted by a concurrent clear
            return default;
        }
    }

    private static void WriteJson<T>(string file, T value)
    {
        string temp = $"{file}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, jsonOptions));
        File.Move(temp, file, overwrite: true);
    }

    // Not "." or "..", which would point outside the endpoint folders
    [GeneratedRegex(@"^(?!\.+$)[A-Za-z0-9._-]{1,100}$")]
    private static partial Regex NamePattern();
}
