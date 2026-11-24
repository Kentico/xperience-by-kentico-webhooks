using System.Text.RegularExpressions;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Outgoing;

/// <summary>
/// Event types an outgoing webhook can subscribe to (Standard Webhooks <c>type</c> values).
/// </summary>
public static partial class WebhookEventTypes
{
    /// <summary>Object of an allowed object type created.</summary>
    public const string OBJECT_CREATED = "object.created";

    /// <summary>Object of an allowed object type updated.</summary>
    public const string OBJECT_UPDATED = "object.updated";

    /// <summary>Object of an allowed object type deleted.</summary>
    public const string OBJECT_DELETED = "object.deleted";

    /// <summary>Reusable content item published.</summary>
    public const string CONTENT_PUBLISHED = "content.published";

    /// <summary>Reusable content item unpublished.</summary>
    public const string CONTENT_UNPUBLISHED = "content.unpublished";

    /// <summary>Reusable content item deleted.</summary>
    public const string CONTENT_DELETED = "content.deleted";

    /// <summary>Web page published.</summary>
    public const string PAGE_PUBLISHED = "page.published";

    /// <summary>Web page unpublished.</summary>
    public const string PAGE_UNPUBLISHED = "page.unpublished";

    /// <summary>Web page deleted.</summary>
    public const string PAGE_DELETED = "page.deleted";

    /// <summary>Form submitted.</summary>
    public const string FORM_SUBMITTED = "form.submitted";

    /// <summary>Content item or page moved to another workflow step.</summary>
    public const string WORKFLOW_STEP_CHANGED = "workflow.step_changed";

    /// <summary>
    /// Prefix of events raised by code through <see cref="IWebhookEventPublisher"/>.
    /// </summary>
    public const string CUSTOM_PREFIX = "custom.";

    /// <summary>
    /// Built-in event types with display names, in display order.
    /// </summary>
    public static IReadOnlyList<(string Type, string DisplayName)> BuiltIn { get; } =
    [
        (CONTENT_PUBLISHED, "Content item published"),
        (CONTENT_UNPUBLISHED, "Content item unpublished"),
        (CONTENT_DELETED, "Content item deleted"),
        (PAGE_PUBLISHED, "Page published"),
        (PAGE_UNPUBLISHED, "Page unpublished"),
        (PAGE_DELETED, "Page deleted"),
        (FORM_SUBMITTED, "Form submitted"),
        (WORKFLOW_STEP_CHANGED, "Workflow step changed"),
        (OBJECT_CREATED, "Object created"),
        (OBJECT_UPDATED, "Object updated"),
        (OBJECT_DELETED, "Object deleted"),
    ];

    /// <summary>
    /// Whether <paramref name="eventType"/> is a built-in event type.
    /// </summary>
    public static bool IsBuiltIn(string? eventType) =>
        eventType is not null && BuiltIn.Any(e => string.Equals(e.Type, eventType, StringComparison.Ordinal));

    /// <summary>
    /// Whether <paramref name="name"/> is a valid custom event name (the part after <see cref="CUSTOM_PREFIX"/>):
    /// 1–100 lowercase letters, digits, '.', '-', or '_', starting with a letter or digit.
    /// </summary>
    public static bool IsValidCustomName(string? name) =>
        !string.IsNullOrEmpty(name) && name.Length <= 100 && CustomNameRegex().IsMatch(name);

    /// <summary>
    /// Splits a comma, semicolon, or new-line separated list of custom event names. Accepts names with or without
    /// the <see cref="CUSTOM_PREFIX"/>; returns the names without it, trimmed, lowercased, distinct.
    /// </summary>
    public static IReadOnlyList<string> ParseCustomNames(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? []
            : [.. text.Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(n => n.StartsWith(CUSTOM_PREFIX, StringComparison.OrdinalIgnoreCase) ? n[CUSTOM_PREFIX.Length..] : n)
                .Select(n => n.ToLowerInvariant())
                .Where(n => n.Length > 0)
                .Distinct(StringComparer.Ordinal)];

    [GeneratedRegex("^[a-z0-9][a-z0-9._-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex CustomNameRegex();
}
