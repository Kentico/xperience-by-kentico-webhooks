using System.Text.Json;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Components;

/// <summary>
/// Reads and writes the settings JSON stored on a webhook for its processor or transformer.
/// </summary>
public static class WebhookSettingsSerializer
{
    /// <summary>
    /// JSON options used for settings (web defaults: camelCase, case-insensitive read).
    /// </summary>
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Deserializes <paramref name="settingsJson"/> to <paramref name="settingsType"/>; an empty value gives a new instance.
    /// </summary>
    /// <exception cref="JsonException">The JSON does not match the settings type.</exception>
    public static object Deserialize(string? settingsJson, Type settingsType)
    {
        ArgumentNullException.ThrowIfNull(settingsType);

        if (string.IsNullOrWhiteSpace(settingsJson))
        {
            return Activator.CreateInstance(settingsType)
                ?? throw new InvalidOperationException($"Cannot create settings of type '{settingsType}'.");
        }

        return JsonSerializer.Deserialize(settingsJson, settingsType, Options)
            ?? Activator.CreateInstance(settingsType)
            ?? throw new InvalidOperationException($"Cannot create settings of type '{settingsType}'.");
    }

    /// <summary>
    /// Deserializes <paramref name="settingsJson"/>; an empty value gives a new instance.
    /// </summary>
    public static TSettings Deserialize<TSettings>(string? settingsJson)
        where TSettings : class, new() =>
        string.IsNullOrWhiteSpace(settingsJson)
            ? new TSettings()
            : JsonSerializer.Deserialize<TSettings>(settingsJson, Options) ?? new TSettings();

    /// <summary>
    /// Serializes settings to JSON.
    /// </summary>
    public static string Serialize(object settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return JsonSerializer.Serialize(settings, settings.GetType(), Options);
    }
}
