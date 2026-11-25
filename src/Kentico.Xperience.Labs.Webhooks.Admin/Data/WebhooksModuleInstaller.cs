using System.Security.Cryptography;
using System.Text;

using CMS.DataEngine;
using CMS.FormEngine;
using CMS.Modules;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Data;

/// <summary>
/// Creates or updates the module, its six classes (tables), and their indexes. Runs at application start;
/// safe to run again (only changed definitions are saved; indexes are created when missing).
/// </summary>
/// <remarks>
/// New columns must allow NULL or have a default value: tables may already hold rows.
/// </remarks>
internal sealed class WebhooksModuleInstaller(IInfoProvider<ResourceInfo> resourceProvider)
{
    /// <summary>
    /// Module code name. The <c>CMS.</c> prefix makes Xperience treat the module as a system module, so the code
    /// generator of consumer sites skips its classes (the package ships their Info classes) unless development mode is on.
    /// Keep it unchanged once released: the installer finds the existing module by it.
    /// </summary>
    public const string RESOURCE_NAME = "CMS.Labs.Webhooks";

    /// <summary>
    /// Namespace of the generated Info classes, stored in each class's code generation settings.
    /// </summary>
    internal const string INFO_NAMESPACE = "Kentico.Xperience.Labs.Webhooks.Admin.Data";

    // Fixed GUIDs so every environment creates the same module and classes, matching the CI repository.
    private static readonly Guid resourceGuid = new("6f1c2a77-5b0e-4f2b-9a51-8f6f2e1d0a01");

    internal static readonly ClassDefinition[] Classes =
    [
        new(IncomingWebhookInfo.CLASS_NAME, "Incoming webhook", nameof(IncomingWebhookInfo.IncomingWebhookID), WebhooksClassColumns.IncomingWebhook, new("6f1c2a77-5b0e-4f2b-9a51-8f6f2e1d0a11"),
            new(nameof(IncomingWebhookInfo.IncomingWebhookGUID), nameof(IncomingWebhookInfo.IncomingWebhookCodeName), nameof(IncomingWebhookInfo.IncomingWebhookName), nameof(IncomingWebhookInfo.IncomingWebhookLastModified), UseHashtables: true)),
        new(OutgoingWebhookInfo.CLASS_NAME, "Outgoing webhook", nameof(OutgoingWebhookInfo.OutgoingWebhookID), WebhooksClassColumns.OutgoingWebhook, new("6f1c2a77-5b0e-4f2b-9a51-8f6f2e1d0a12"),
            new(nameof(OutgoingWebhookInfo.OutgoingWebhookGUID), nameof(OutgoingWebhookInfo.OutgoingWebhookCodeName), nameof(OutgoingWebhookInfo.OutgoingWebhookName), nameof(OutgoingWebhookInfo.OutgoingWebhookLastModified), UseHashtables: true)),
        new(DeliveryInfo.CLASS_NAME, "Webhook delivery", nameof(DeliveryInfo.DeliveryID), WebhooksClassColumns.Delivery, new("6f1c2a77-5b0e-4f2b-9a51-8f6f2e1d0a13"),
            new(nameof(DeliveryInfo.DeliveryGUID), null, null, null, UseHashtables: false)),
        new(CallLogInfo.CLASS_NAME, "Webhook call log", nameof(CallLogInfo.CallLogID), WebhooksClassColumns.CallLog, new("6f1c2a77-5b0e-4f2b-9a51-8f6f2e1d0a14"),
            new(nameof(CallLogInfo.CallLogGUID), null, null, null, UseHashtables: false)),
        new(ChangeHistoryInfo.CLASS_NAME, "Webhook change history", nameof(ChangeHistoryInfo.ChangeHistoryID), WebhooksClassColumns.ChangeHistory, new("6f1c2a77-5b0e-4f2b-9a51-8f6f2e1d0a15"),
            new(nameof(ChangeHistoryInfo.ChangeHistoryGUID), null, null, null, UseHashtables: false)),
        new(QueueMessageInfo.CLASS_NAME, "Webhook queue message", nameof(QueueMessageInfo.QueueMessageID), WebhooksClassColumns.QueueMessage, new("6f1c2a77-5b0e-4f2b-9a51-8f6f2e1d0a16"),
            new(null, null, null, null, UseHashtables: false)),
    ];

    /// <summary>
    /// Unique filtered index that makes the incoming duplicate claim atomic across instances (see <c>IncomingWebhookStore.TryClaim</c>).
    /// </summary>
    internal const string INCOMING_CLAIM_INDEX = "IX_KenticoLabsWebhooks_CallLog_Incoming_Claim";

    /// <summary>
    /// Endpoint rows (method <c>POST</c>; queued processing runs log <c>QUEUE</c>) of incoming calls that are being handled or were accepted.
    /// </summary>
    internal const string INCOMING_CLAIM_FILTER =
        "[CallLogDirection] = N'Incoming' AND [CallLogRequestMethod] = N'POST' AND [CallLogMessageID] IS NOT NULL AND [CallLogStatus] IN (N'Processing', N'Succeeded')";

    /// <summary>
    /// Indexes: name, table class name, column list, unique, optional filter (<c>WHERE</c> predicate).
    /// </summary>
    internal static readonly IndexDefinition[] Indexes =
    [
        new("IX_KenticoLabsWebhooks_IncomingWebhook_CodeName", IncomingWebhookInfo.CLASS_NAME, "[IncomingWebhookCodeName]", true),
        new("IX_KenticoLabsWebhooks_IncomingWebhook_GUID", IncomingWebhookInfo.CLASS_NAME, "[IncomingWebhookGUID]", true),
        new("IX_KenticoLabsWebhooks_OutgoingWebhook_CodeName", OutgoingWebhookInfo.CLASS_NAME, "[OutgoingWebhookCodeName]", true),
        new("IX_KenticoLabsWebhooks_OutgoingWebhook_GUID", OutgoingWebhookInfo.CLASS_NAME, "[OutgoingWebhookGUID]", true),
        // Ordering claim: oldest unfinished delivery per webhook.
        new("IX_KenticoLabsWebhooks_Delivery_Webhook_Status_Sequence", DeliveryInfo.CLASS_NAME, "[DeliveryOutgoingWebhookID], [DeliveryStatus], [DeliverySequenceNumber]", false),
        new("IX_KenticoLabsWebhooks_Delivery_Status_NextAttempt", DeliveryInfo.CLASS_NAME, "[DeliveryStatus], [DeliveryNextAttemptWhen]", false),
        new("IX_KenticoLabsWebhooks_Delivery_CreatedWhen", DeliveryInfo.CLASS_NAME, "[DeliveryCreatedWhen]", false),
        // Call log listing per webhook, incoming idempotency, retention purge.
        new("IX_KenticoLabsWebhooks_CallLog_Webhook_CreatedWhen", CallLogInfo.CLASS_NAME, "[CallLogDirection], [CallLogWebhookID], [CallLogCreatedWhen]", false),
        new("IX_KenticoLabsWebhooks_CallLog_Webhook_MessageID", CallLogInfo.CLASS_NAME, "[CallLogDirection], [CallLogWebhookID], [CallLogMessageID]", false),
        new("IX_KenticoLabsWebhooks_CallLog_CreatedWhen", CallLogInfo.CLASS_NAME, "[CallLogCreatedWhen]", false),
        new(INCOMING_CLAIM_INDEX, CallLogInfo.CLASS_NAME, "[CallLogWebhookID], [CallLogMessageID]", true, INCOMING_CLAIM_FILTER),
        new("IX_KenticoLabsWebhooks_ChangeHistory_Webhook_CreatedWhen", ChangeHistoryInfo.CLASS_NAME, "[ChangeHistoryWebhookType], [ChangeHistoryWebhookID], [ChangeHistoryCreatedWhen]", false),
        new("IX_KenticoLabsWebhooks_ChangeHistory_CreatedWhen", ChangeHistoryInfo.CLASS_NAME, "[ChangeHistoryCreatedWhen]", false),
        new("IX_KenticoLabsWebhooks_QueueMessage_Queue_VisibleAfter", QueueMessageInfo.CLASS_NAME, "[QueueMessageQueueName], [QueueMessageVisibleAfter]", false),
    ];

    /// <summary>
    /// Installs or updates the module, classes, and indexes.
    /// </summary>
    public void Install()
    {
        var resource = InstallResource();

        foreach (var definition in Classes)
        {
            InstallClass(resource, definition);
        }

        foreach (var index in Indexes)
        {
            ConnectionHelper.ExecuteNonQuery(BuildCreateIndexSql(index), null, QueryTypeEnum.SQLQuery, false);
        }
    }

    private ResourceInfo InstallResource()
    {
        var resource = resourceProvider.Get(RESOURCE_NAME) ?? new ResourceInfo { ResourceGUID = resourceGuid };

        resource.ResourceName = RESOURCE_NAME;
        resource.ResourceDisplayName = "Kentico Labs - Webhooks";
        resource.ResourceDescription = "Webhook definitions, deliveries, call log, and change history of Xperience by Kentico Labs: Webhooks.";
        resource.ResourceIsInDevelopment = false;

        if (resource.HasChanged)
        {
            resourceProvider.Set(resource);
        }

        return resource;
    }

    private static void InstallClass(ResourceInfo resource, ClassDefinition definition)
    {
        var info = DataClassInfoProvider.GetDataClassInfo(definition.ClassName) ?? DataClassInfo.New(definition.ClassName);
        if (info.ClassID == 0)
        {
            info.ClassGUID = definition.Guid;
        }

        info.ClassName = definition.ClassName;
        info.ClassTableName = definition.ClassName.Replace('.', '_');
        info.ClassDisplayName = definition.DisplayName;
        info.ClassType = ClassType.OTHER;
        info.ClassResourceID = resource.ResourceID;
        info.ClassCodeGenerationSettings = BuildCodeGenerationSettings(definition).ToString();

        var form = BuildForm(definition);
        if (info.ClassID > 0)
        {
            var existing = new FormInfo(info.ClassFormDefinition);
            existing.CombineWithForm(form, new CombineWithFormSettings { OverwriteExisting = true });
            info.ClassFormDefinition = existing.GetXmlDefinition();
        }
        else
        {
            info.ClassFormDefinition = form.GetXmlDefinition();
        }

        if (info.HasChanged)
        {
            DataClassInfoProvider.SetDataClassInfo(info);
        }
    }

    internal static FormInfo BuildForm(ClassDefinition definition)
    {
        var form = FormHelper.GetBasicFormDefinition(definition.IdColumn);

        // Field GUIDs derive from the class and column names: random ones would change the definition on every start.
        var idField = form.GetFormField(definition.IdColumn);
        idField.Guid = FieldGuid(definition.ClassName, definition.IdColumn);

        foreach (var column in definition.Columns)
        {
            var field = new FormFieldInfo
            {
                Guid = FieldGuid(definition.ClassName, column.Name),
                Name = column.Name,
                DataType = column.DataType,
                AllowEmpty = !column.Required,
                Visible = true,
                Enabled = true,
                System = false,
            };

            if (column.Size > 0)
            {
                field.Size = column.Size;
            }

            if (column.DataType == FieldDataType.DateTime)
            {
                field.Precision = 7;
            }

            if (column.DefaultValue is not null)
            {
                field.SetPropertyValue(FormFieldPropertyEnum.DefaultValue, column.DefaultValue);
            }

            field.SetPropertyValue(FormFieldPropertyEnum.FieldDescription, column.Description);

            form.AddFormItem(field);
        }

        return form;
    }

    /// <summary>
    /// The class's Code tab: what the Xperience code generator reads to create the Info class. Columns left
    /// <see langword="null"/> are not used (the generator guesses only when the whole setting is empty).
    /// </summary>
    internal static ClassCodeGenerationSettings BuildCodeGenerationSettings(ClassDefinition definition)
    {
        var code = definition.CodeGeneration;

        return new ClassCodeGenerationSettings
        {
            NameSpace = INFO_NAMESPACE,
            ObjectType = definition.ClassName.ToLowerInvariant(),
            GuidColumn = code.GuidColumn,
            CodeNameColumn = code.CodeNameColumn,
            DisplayNameColumn = code.DisplayNameColumn,
            LastModifiedColumn = code.LastModifiedColumn,
            UseIdHashtable = code.UseHashtables,
            UseNameHashtable = code.UseHashtables,
            UseGuidHashtable = code.UseHashtables,
        };
    }

    /// <summary>
    /// Stable GUID for a form field: the first 16 bytes of SHA-256("KenticoLabsWebhooks|class|column") with version 8 bits.
    /// </summary>
    internal static Guid FieldGuid(string className, string columnName)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"KenticoLabsWebhooks|{className}|{columnName}".ToLowerInvariant()));
        var bytes = hash.AsSpan(0, 16);
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x80);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);

        return new Guid(bytes, bigEndian: true);
    }

    internal static string BuildCreateIndexSql(IndexDefinition index)
    {
        string table = index.ClassName.Replace('.', '_');

        return $"""
            IF OBJECT_ID(N'[{table}]') IS NOT NULL
                AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE [name] = N'{index.Name}' AND [object_id] = OBJECT_ID(N'[{table}]'))
                CREATE {(index.Unique ? "UNIQUE " : string.Empty)}NONCLUSTERED INDEX [{index.Name}] ON [{table}] ({index.Columns}){(index.Filter is null ? string.Empty : $" WHERE {index.Filter}")};
            """;
    }

    internal sealed record ClassDefinition(string ClassName, string DisplayName, string IdColumn, WebhookColumn[] Columns, Guid Guid, CodeGenerationColumns CodeGeneration);

    /// <summary>
    /// Code generation columns of a class (<see langword="null"/> = none). <paramref name="UseHashtables"/> caches
    /// objects by ID, code name, and GUID (only for the two webhook definition types).
    /// </summary>
    internal sealed record CodeGenerationColumns(string? GuidColumn, string? CodeNameColumn, string? DisplayNameColumn, string? LastModifiedColumn, bool UseHashtables);

    internal sealed record IndexDefinition(string Name, string ClassName, string Columns, bool Unique, string? Filter = null);
}
