using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;

namespace Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Shared;

/// <summary>
/// Cell values shared by the webhook listings.
/// </summary>
internal static class WebhookListingCells
{
    /// <summary>
    /// Shown for an empty value.
    /// </summary>
    public const string NONE = "—";

    /// <summary>
    /// Enabled state in this environment: an enabled webhook whose environment differs counts as disabled here (D10).
    /// </summary>
    public static string Enabled(bool enabled, string? enabledEnvironment, string currentEnvironment)
    {
        if (!enabled)
        {
            return "No";
        }

        if (string.Equals(enabledEnvironment, currentEnvironment, StringComparison.OrdinalIgnoreCase))
        {
            return "Yes";
        }

        return string.IsNullOrEmpty(enabledEnvironment) ? "No (not enabled in this environment)" : $"No (enabled in {enabledEnvironment})";
    }

    /// <summary>
    /// Whether the webhook is enabled in <paramref name="currentEnvironment"/> (D10): enabled, and enabled in this environment.
    /// A webhook restored from another environment has no stored environment (not serialized), so it counts as disabled.
    /// </summary>
    public static bool IsEnabledHere(bool enabled, string? enabledEnvironment, string currentEnvironment) =>
        enabled && !string.IsNullOrEmpty(enabledEnvironment) && string.Equals(enabledEnvironment, currentEnvironment, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Label of the listing action that enables a webhook here.
    /// </summary>
    public const string ENABLE_HERE_LABEL = "Enable in this environment";

    /// <summary>
    /// Enabled, but in another environment (or restored without one): treated as disabled here until enabled again (D10).
    /// </summary>
    public static bool IsDisabledHere(bool enabled, string? enabledEnvironment, string currentEnvironment) =>
        enabled && !IsEnabledHere(enabled, enabledEnvironment, currentEnvironment);

    /// <summary>
    /// Status of an outgoing webhook: Blocked, Disabled in this environment, Disabled, or Active (with a failure note).
    /// </summary>
    public static SimpleStatusNamedComponentCellProps OutgoingStatus(string? state, bool enabled, string? enabledEnvironment, string currentEnvironment, int failureCount)
    {
        if (!enabled)
        {
            return Status("Disabled", Icons.MinusCircle, Color.IconLowEmphasis, Color.TextLowEmphasis);
        }

        if (!IsEnabledHere(enabled, enabledEnvironment, currentEnvironment))
        {
            return DisabledHere(enabledEnvironment);
        }

        if (string.Equals(state, nameof(OutgoingWebhookState.Blocked), StringComparison.OrdinalIgnoreCase))
        {
            return State(state);
        }

        return failureCount > 0
            ? Status("Active", Icons.CheckCircle, Color.SuccessIcon, Color.SuccessText, $"{failureCount} failed attempts since the last successful delivery; retries continue.")
            : State(state);
    }

    /// <summary>
    /// Status of an incoming webhook: Enabled, Disabled in this environment, or Disabled.
    /// </summary>
    public static SimpleStatusNamedComponentCellProps IncomingStatus(bool enabled, string? enabledEnvironment, string currentEnvironment)
    {
        if (!enabled)
        {
            return Status("Disabled", Icons.MinusCircle, Color.IconLowEmphasis, Color.TextLowEmphasis);
        }

        return IsEnabledHere(enabled, enabledEnvironment, currentEnvironment)
            ? Status("Enabled", Icons.CheckCircle, Color.SuccessIcon, Color.SuccessText)
            : DisabledHere(enabledEnvironment);
    }

    /// <summary>
    /// Subscribed events for a narrow column: the first name, then "+N more".
    /// </summary>
    public static string EventTypesShort(string? json)
    {
        var types = WebhookCodeNameList.Parse(json);
        return types.Count switch
        {
            0 => NONE,
            1 => types[0],
            _ => $"{types[0]} +{types.Count - 1} more",
        };
    }

    private static SimpleStatusNamedComponentCellProps DisabledHere(string? enabledEnvironment) =>
        Status("Disabled here", Icons.ExclamationTriangle, Color.WarningIcon, Color.WarningText,
            string.IsNullOrEmpty(enabledEnvironment)
                ? "Enabled in another environment (restored through CI/CD). Nothing is sent or accepted until it is enabled in this environment."
                : $"Enabled in the '{enabledEnvironment}' environment. Nothing is sent or accepted until it is enabled in this environment.");

    /// <summary>
    /// Host (and port, when not default) of a target URL.
    /// </summary>
    public static string TargetHost(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return url ?? string.Empty;
        }

        return uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port}";
    }

    /// <summary>
    /// Subscribed event types, comma separated.
    /// </summary>
    public static string EventTypes(string? json)
    {
        var types = WebhookCodeNameList.Parse(json);
        return types.Count == 0 ? NONE : string.Join(", ", types);
    }

    /// <summary>
    /// Active (success) or Blocked (alert) status.
    /// </summary>
    public static SimpleStatusNamedComponentCellProps State(string? state) =>
        string.Equals(state, nameof(OutgoingWebhookState.Blocked), StringComparison.OrdinalIgnoreCase)
            ? Status("Blocked", Icons.TimesCircle, Color.AlertIcon, Color.AlertText, "A delivery failed its last attempt. Sending is paused until it is replayed or skipped.")
            : Status("Active", Icons.CheckCircle, Color.SuccessIcon, Color.SuccessText);

    /// <summary>
    /// Status of a call (<see cref="WebhookCallStatus"/>); <see langword="null"/> when there was no call.
    /// </summary>
    public static SimpleStatusNamedComponentCellProps? CallStatus(string? status) => status switch
    {
        null or "" => null,
        nameof(WebhookCallStatus.Succeeded) => Status("Succeeded", Icons.CheckCircle, Color.SuccessIcon, Color.SuccessText),
        nameof(WebhookCallStatus.Duplicate) => Status("Duplicate", Icons.DocCopy, Color.IconLowEmphasis, Color.TextLowEmphasis),
        nameof(WebhookCallStatus.RateLimited) => Status("Rate limited", Icons.ExclamationTriangle, Color.WarningIcon, Color.WarningText),
        nameof(WebhookCallStatus.Rejected) => Status("Rejected", Icons.BanSign, Color.WarningIcon, Color.WarningText),
        nameof(WebhookCallStatus.Processing) => Status("Processing", Icons.Clock, Color.IconLowEmphasis, Color.TextLowEmphasis),
        _ => Status(status, Icons.TimesCircle, Color.AlertIcon, Color.AlertText),
    };

    private static SimpleStatusNamedComponentCellProps Status(string label, string icon, Color iconColor, Color labelColor, string? tooltip = null) => new()
    {
        Label = label,
        IconName = icon,
        IconColor = iconColor,
        LabelColor = labelColor,
        TooltipText = tooltip,
    };
}
