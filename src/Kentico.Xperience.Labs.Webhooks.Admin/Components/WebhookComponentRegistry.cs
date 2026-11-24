using System.Text.RegularExpressions;

using Kentico.Xperience.Labs.Webhooks.Admin.Incoming;
using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing;

using Microsoft.Extensions.DependencyInjection;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Components;

/// <summary>
/// Kind of a registered webhook component.
/// </summary>
public enum WebhookComponentKind
{
    /// <summary>
    /// <see cref="IIncomingWebhookProcessor"/>.
    /// </summary>
    IncomingProcessor = 0,

    /// <summary>
    /// <see cref="IOutgoingWebhookTransformer"/>.
    /// </summary>
    OutgoingTransformer = 1,
}

/// <summary>
/// A registered processor or transformer.
/// </summary>
/// <param name="Kind">Processor or transformer.</param>
/// <param name="CodeName">Code name stored on webhooks.</param>
/// <param name="DisplayName">Name shown in the administration.</param>
/// <param name="ImplementationType">Implementing class.</param>
/// <param name="SettingsType">Settings model, or <see langword="null"/> when the component has no settings.</param>
public sealed record WebhookComponentDescriptor(
    WebhookComponentKind Kind,
    string CodeName,
    string DisplayName,
    Type ImplementationType,
    Type? SettingsType);

/// <summary>
/// Lists registered processors and transformers (for administration dropdowns) and creates them by code name.
/// </summary>
public interface IWebhookComponentRegistry
{
    /// <summary>
    /// Registered incoming processors, ordered by display name.
    /// </summary>
    public IReadOnlyList<WebhookComponentDescriptor> IncomingProcessors { get; }

    /// <summary>
    /// Registered outgoing transformers, ordered by display name.
    /// </summary>
    public IReadOnlyList<WebhookComponentDescriptor> OutgoingTransformers { get; }

    /// <summary>
    /// Finds a registered processor by code name (case insensitive).
    /// </summary>
    public WebhookComponentDescriptor? FindIncomingProcessor(string codeName);

    /// <summary>
    /// Finds a registered transformer by code name (case insensitive).
    /// </summary>
    public WebhookComponentDescriptor? FindOutgoingTransformer(string codeName);

    /// <summary>
    /// Creates the processor with the code name from <paramref name="services"/> (use a scoped provider).
    /// </summary>
    /// <exception cref="KeyNotFoundException">No processor has the code name.</exception>
    public IIncomingWebhookProcessor CreateIncomingProcessor(string codeName, IServiceProvider services);

    /// <summary>
    /// Creates the transformer with the code name from <paramref name="services"/> (use a scoped provider).
    /// </summary>
    /// <exception cref="KeyNotFoundException">No transformer has the code name.</exception>
    public IOutgoingWebhookTransformer CreateOutgoingTransformer(string codeName, IServiceProvider services);
}

/// <summary>
/// Default <see cref="IWebhookComponentRegistry"/> built from the <see cref="WebhookComponentDescriptor"/>
/// singletons registered in DI.
/// </summary>
internal sealed partial class WebhookComponentRegistry : IWebhookComponentRegistry
{
    internal const int MAX_CODE_NAME_LENGTH = 100;

    private readonly Dictionary<string, WebhookComponentDescriptor> processors;
    private readonly Dictionary<string, WebhookComponentDescriptor> transformers;

    public WebhookComponentRegistry(IEnumerable<WebhookComponentDescriptor> descriptors)
    {
        processors = new(StringComparer.OrdinalIgnoreCase);
        transformers = new(StringComparer.OrdinalIgnoreCase);

        foreach (var descriptor in descriptors)
        {
            var target = descriptor.Kind == WebhookComponentKind.IncomingProcessor ? processors : transformers;
            if (!target.TryAdd(descriptor.CodeName, descriptor))
            {
                throw new InvalidOperationException(DuplicateMessage(descriptor.Kind, descriptor.CodeName));
            }
        }

        IncomingProcessors = [.. processors.Values.OrderBy(d => d.DisplayName, StringComparer.CurrentCultureIgnoreCase)];
        OutgoingTransformers = [.. transformers.Values.OrderBy(d => d.DisplayName, StringComparer.CurrentCultureIgnoreCase)];
    }

    public IReadOnlyList<WebhookComponentDescriptor> IncomingProcessors { get; }

    public IReadOnlyList<WebhookComponentDescriptor> OutgoingTransformers { get; }

    public WebhookComponentDescriptor? FindIncomingProcessor(string codeName) =>
        codeName is not null && processors.TryGetValue(codeName, out var d) ? d : null;

    public WebhookComponentDescriptor? FindOutgoingTransformer(string codeName) =>
        codeName is not null && transformers.TryGetValue(codeName, out var d) ? d : null;

    public IIncomingWebhookProcessor CreateIncomingProcessor(string codeName, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);

        var descriptor = FindIncomingProcessor(codeName)
            ?? throw new KeyNotFoundException($"No incoming webhook processor is registered with code name '{codeName}'.");

        return services.GetRequiredService(descriptor.ImplementationType) as IIncomingWebhookProcessor
            ?? throw new InvalidOperationException($"'{descriptor.ImplementationType}' is not an incoming webhook processor.");
    }

    public IOutgoingWebhookTransformer CreateOutgoingTransformer(string codeName, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);

        var descriptor = FindOutgoingTransformer(codeName)
            ?? throw new KeyNotFoundException($"No outgoing webhook transformer is registered with code name '{codeName}'.");

        return services.GetRequiredService(descriptor.ImplementationType) as IOutgoingWebhookTransformer
            ?? throw new InvalidOperationException($"'{descriptor.ImplementationType}' is not an outgoing webhook transformer.");
    }

    /// <summary>
    /// Builds a descriptor, validating the code name and discovering the settings type.
    /// </summary>
    internal static WebhookComponentDescriptor CreateDescriptor(WebhookComponentKind kind, Type implementationType, string codeName, string? displayName)
    {
        ArgumentNullException.ThrowIfNull(implementationType);
        ValidateCodeName(codeName);

        if (implementationType.IsAbstract || implementationType.IsInterface)
        {
            throw new ArgumentException($"'{implementationType}' must be a concrete class.", nameof(implementationType));
        }

        var (baseInterface, genericInterface) = kind == WebhookComponentKind.IncomingProcessor
            ? (typeof(IIncomingWebhookProcessor), typeof(IIncomingWebhookProcessor<>))
            : (typeof(IOutgoingWebhookTransformer), typeof(IOutgoingWebhookTransformer<>));

        if (!baseInterface.IsAssignableFrom(implementationType))
        {
            throw new ArgumentException($"'{implementationType}' does not implement {baseInterface.Name}.", nameof(implementationType));
        }

        var settingsTypes = implementationType.GetInterfaces()
            .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == genericInterface)
            .Select(i => i.GetGenericArguments()[0])
            .Distinct()
            .ToList();

        if (settingsTypes.Count > 1)
        {
            throw new ArgumentException(
                $"'{implementationType}' implements {genericInterface.Name} for more than one settings type ({string.Join(", ", settingsTypes.Select(t => t.Name))}).",
                nameof(implementationType));
        }

        return new WebhookComponentDescriptor(
            kind,
            codeName,
            string.IsNullOrWhiteSpace(displayName) ? codeName : displayName,
            implementationType,
            settingsTypes.FirstOrDefault());
    }

    internal static void ValidateCodeName(string codeName)
    {
        if (string.IsNullOrWhiteSpace(codeName) || codeName.Length > MAX_CODE_NAME_LENGTH || !CodeNameRegex().IsMatch(codeName))
        {
            throw new ArgumentException(
                $"Code name '{codeName}' is not valid. Use 1–{MAX_CODE_NAME_LENGTH} letters, digits, '.', '-', or '_', for example 'acme.crm-lead'.",
                nameof(codeName));
        }
    }

    internal static string DuplicateMessage(WebhookComponentKind kind, string codeName) =>
        kind == WebhookComponentKind.IncomingProcessor
            ? $"An incoming webhook processor with code name '{codeName}' is already registered."
            : $"An outgoing webhook transformer with code name '{codeName}' is already registered.";

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex CodeNameRegex();
}
