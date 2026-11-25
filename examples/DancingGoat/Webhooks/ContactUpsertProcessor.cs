#nullable enable

using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using CMS.ContactManagement;
using CMS.DataEngine;
using CMS.Helpers;

using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Labs.Webhooks.Admin.Incoming;

namespace DancingGoat.Webhooks;

/// <summary>
/// Sample incoming processor: creates or updates a contact from <c>{"email": "...", "firstName": "...", "lastName": "..."}</c>
/// (for example a CRM or a lead form in another system). Matches existing contacts by email.
/// Responds (inline mode) with <c>{"contactGuid": "...", "created": true|false}</c>.
/// </summary>
/// <remarks>
/// The sample trusts the authenticated sender: whoever holds the webhook's signing secret or API key can create contacts
/// (and, with <see cref="ContactUpsertProcessorSettings.UpdateExisting"/>, change their names). A real processor should
/// accept only the fields the sender owns and validate them for its own rules.
/// </remarks>
public sealed class ContactUpsertProcessor(IInfoProvider<ContactInfo> contacts) : IIncomingWebhookProcessor<ContactUpsertProcessorSettings>
{
    public const string CODE_NAME = "dancinggoat.contact-upsert";

    public const string DISPLAY_NAME = "Create or update contact (sample)";

    // Column sizes of OM_Contact.
    private const int MAX_EMAIL_LENGTH = 254;
    private const int MAX_NAME_LENGTH = 100;

    public async Task<IncomingWebhookResult> ProcessAsync(IncomingWebhookContext<ContactUpsertProcessorSettings> context, CancellationToken cancellationToken)
    {
        ContactPayload? payload;
        try
        {
            payload = context.DeserializeBody<ContactPayload>();
        }
        catch (JsonException)
        {
            return IncomingWebhookResult.Rejected(400, "The body is not JSON.");
        }

        string email = payload?.Email?.Trim() ?? string.Empty;
        if (email.Length > MAX_EMAIL_LENGTH || !ValidationHelper.IsEmail(email))
        {
            return IncomingWebhookResult.Rejected(422, "The body needs a valid 'email'.");
        }

        string? firstName = payload?.FirstName?.Trim();
        string? lastName = payload?.LastName?.Trim();
        if (firstName?.Length > MAX_NAME_LENGTH || lastName?.Length > MAX_NAME_LENGTH)
        {
            return IncomingWebhookResult.Rejected(422, $"'firstName' and 'lastName' can have at most {MAX_NAME_LENGTH} characters.");
        }

        var existing = (await contacts.Get()
            .WhereEquals(nameof(ContactInfo.ContactEmail), email)
            .TopN(1)
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken))
            .FirstOrDefault();

        if (existing is not null && !context.Settings.UpdateExisting)
        {
            return Response(existing, created: false);
        }

        var contact = existing ?? new ContactInfo { ContactEmail = email };
        if (!string.IsNullOrEmpty(firstName))
        {
            contact.ContactFirstName = firstName;
        }
        if (!string.IsNullOrEmpty(lastName))
        {
            contact.ContactLastName = lastName;
        }
        if (existing is null && !string.IsNullOrWhiteSpace(context.Settings.Notes))
        {
            contact.ContactNotes = context.Settings.Notes;
        }

        contacts.Set(contact);

        return Response(contact, created: existing is null);
    }

    private static IncomingWebhookResult Response(ContactInfo contact, bool created) =>
        IncomingWebhookResult.Success(200, JsonSerializer.Serialize(new { contactGuid = contact.ContactGUID, created }));

    private sealed record ContactPayload(string? Email, string? FirstName, string? LastName);
}

/// <summary>
/// Settings of <see cref="ContactUpsertProcessor"/>, shown on the incoming webhook's Settings tab.
/// </summary>
public sealed class ContactUpsertProcessorSettings
{
    [CheckBoxComponent(Label = "Update existing contacts", ExplanationText = "Off (default): a contact with the same email is left unchanged. Turn on only when the sender is the source of truth for contact names.", Order = 10)]
    public bool UpdateExisting { get; set; }

    [TextAreaComponent(Label = "Notes on new contacts", ExplanationText = "For example where the contacts come from.", Order = 20)]
    public string? Notes { get; set; }
}
