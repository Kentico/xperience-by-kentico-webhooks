using CMS.DataEngine;

using Kentico.Xperience.Labs.Webhooks.Admin.Data;

namespace Kentico.Xperience.Labs.Webhooks.Tests.Data;

public class WebhooksModuleInstallerTests
{
    [Test]
    public void Field_Guids_Are_Stable_And_Distinct()
    {
        var a = WebhooksModuleInstaller.FieldGuid(IncomingWebhookInfo.CLASS_NAME, "IncomingWebhookName");

        Assert.Multiple(() =>
        {
            Assert.That(WebhooksModuleInstaller.FieldGuid(IncomingWebhookInfo.CLASS_NAME, "IncomingWebhookName"), Is.EqualTo(a));
            Assert.That(WebhooksModuleInstaller.FieldGuid(IncomingWebhookInfo.CLASS_NAME, "IncomingWebhookCodeName"), Is.Not.EqualTo(a));
            Assert.That(WebhooksModuleInstaller.FieldGuid(OutgoingWebhookInfo.CLASS_NAME, "IncomingWebhookName"), Is.Not.EqualTo(a));
        });
    }

    [Test]
    public void Column_Specs_Match_Info_Properties()
    {
        // Every installed column has a typed property on its generated Info class (regenerate after changing the columns).
        var pairs = new (Type Info, WebhookColumn[] Columns)[]
        {
            (typeof(IncomingWebhookInfo), WebhooksClassColumns.IncomingWebhook),
            (typeof(OutgoingWebhookInfo), WebhooksClassColumns.OutgoingWebhook),
            (typeof(DeliveryInfo), WebhooksClassColumns.Delivery),
            (typeof(CallLogInfo), WebhooksClassColumns.CallLog),
            (typeof(ChangeHistoryInfo), WebhooksClassColumns.ChangeHistory),
            (typeof(QueueMessageInfo), WebhooksClassColumns.QueueMessage),
        };

        Assert.Multiple(() =>
        {
            foreach (var (info, columns) in pairs)
            {
                foreach (var column in columns)
                {
                    Assert.That(info.GetProperty(column.Name), Is.Not.Null, $"{info.Name}.{column.Name}");
                }
            }
        });
    }

    [Test]
    public void Required_Columns_Without_Defaults_Are_Set_By_Callers_Or_Generated()
    {
        var now = new DateTime(2026, 11, 24, 12, 0, 0, DateTimeKind.Local);

        Assert.Multiple(() =>
        {
            Assert.That(WebhookColumnDefaults.GetDefault(new("XEnabled", FieldDataType.Boolean, 0, true, "false", ""), now), Is.False);
            Assert.That(WebhookColumnDefaults.GetDefault(new("XBatching", FieldDataType.Boolean, 0, true, "true", ""), now), Is.True);
            Assert.That(WebhookColumnDefaults.GetDefault(new("XNext", FieldDataType.LongInteger, 0, true, "1", ""), now), Is.EqualTo(1L));
            Assert.That(WebhookColumnDefaults.GetDefault(new("XCount", FieldDataType.Integer, 0, true, "0", ""), now), Is.EqualTo(0));
            Assert.That(WebhookColumnDefaults.GetDefault(new("XStatus", FieldDataType.Text, 20, true, "Active", ""), now), Is.EqualTo("Active"));
            Assert.That(WebhookColumnDefaults.GetDefault(new("XGUID", FieldDataType.Guid, 0, true, null, ""), now), Is.TypeOf<Guid>().And.Not.EqualTo(Guid.Empty));
            Assert.That(WebhookColumnDefaults.GetDefault(new("XCreatedWhen", FieldDataType.DateTime, 0, true, null, ""), now), Is.EqualTo(now));
            Assert.That(WebhookColumnDefaults.GetDefault(new("XName", FieldDataType.Text, 200, true, null, ""), now), Is.Null);
            Assert.That(WebhookColumnDefaults.GetDefault(new("XOptional", FieldDataType.Guid, 0, false, null, ""), now), Is.Null);
        });
    }

    [Test]
    public void Code_Generation_Settings_Match_Generated_Type_Info()
    {
        // The generated TYPEINFO comes from these settings; a mismatch means the classes were not regenerated.
        var typeInfos = new[]
        {
            IncomingWebhookInfo.TYPEINFO,
            OutgoingWebhookInfo.TYPEINFO,
            DeliveryInfo.TYPEINFO,
            CallLogInfo.TYPEINFO,
            ChangeHistoryInfo.TYPEINFO,
            QueueMessageInfo.TYPEINFO,
        };

        Assert.Multiple(() =>
        {
            foreach (var definition in WebhooksModuleInstaller.Classes)
            {
                var typeInfo = typeInfos.Single(t => t.ObjectClassName == definition.ClassName);
                var settings = WebhooksModuleInstaller.BuildCodeGenerationSettings(definition);

                Assert.That(settings.NameSpace, Is.EqualTo(typeof(IncomingWebhookInfo).Namespace), definition.ClassName);
                Assert.That(settings.ObjectType, Is.EqualTo(typeInfo.ObjectType), definition.ClassName);
                Assert.That(typeInfo.IDColumn, Is.EqualTo(definition.IdColumn), definition.ClassName);
                Assert.That(NullIfMissing(typeInfo.GUIDColumn), Is.EqualTo(settings.GuidColumn), definition.ClassName);
                Assert.That(NullIfMissing(typeInfo.CodeNameColumn), Is.EqualTo(settings.CodeNameColumn), definition.ClassName);
                Assert.That(NullIfMissing(typeInfo.DisplayNameColumn), Is.EqualTo(settings.DisplayNameColumn), definition.ClassName);
                Assert.That(NullIfMissing(typeInfo.TimeStampColumn), Is.EqualTo(settings.LastModifiedColumn), definition.ClassName);
            }
        });
    }

    [Test]
    public void Partial_Classes_Configure_Type_Info() => Assert.Multiple(() =>
                                                              {
                                                                  foreach (var typeInfo in new[] { IncomingWebhookInfo.TYPEINFO, OutgoingWebhookInfo.TYPEINFO })
                                                                  {
                                                                      Assert.That(typeInfo.ContinuousIntegrationSettings.Enabled, Is.True, typeInfo.ObjectType);
                                                                      Assert.That(typeInfo.TouchCacheDependencies, Is.True, typeInfo.ObjectType);
                                                                  }

                                                                  Assert.That(IncomingWebhookInfo.TYPEINFO.SensitiveColumns, Is.EquivalentTo(IncomingWebhookInfo.SecretColumns));
                                                                  Assert.That(OutgoingWebhookInfo.TYPEINFO.SensitiveColumns, Is.EquivalentTo(OutgoingWebhookInfo.SecretColumns));
                                                                  Assert.That(IncomingWebhookInfo.TYPEINFO.SerializationSettings.ExcludedFieldNames, Is.SupersetOf(IncomingWebhookInfo.SerializationExcludedColumns));
                                                                  Assert.That(OutgoingWebhookInfo.TYPEINFO.SerializationSettings.ExcludedFieldNames, Is.SupersetOf(OutgoingWebhookInfo.SerializationExcludedColumns));

                                                                  foreach (var typeInfo in new[] { DeliveryInfo.TYPEINFO, CallLogInfo.TYPEINFO, ChangeHistoryInfo.TYPEINFO, QueueMessageInfo.TYPEINFO })
                                                                  {
                                                                      Assert.That(typeInfo.ContinuousIntegrationSettings.Enabled, Is.False, typeInfo.ObjectType);
                                                                      Assert.That(typeInfo.TouchCacheDependencies, Is.False, typeInfo.ObjectType);
                                                                      Assert.That(typeInfo.SupportsCloning, Is.False, typeInfo.ObjectType);
                                                                      // LogEvents is not checked: its getter needs the Xperience service container.
                                                                  }
                                                              });

    [Test]
    public void Column_Descriptions_Fit_Generated_Doc_Comments()
    {
        // The generator writes the description into a /// comment and appends a period.
        var all = WebhookColumnDefaults.Types.SelectMany(t => t.Columns);

        Assert.Multiple(() =>
        {
            foreach (var column in all)
            {
                Assert.That(column.Description, Is.Not.Empty, column.Name);
                Assert.That(column.Description, Does.Not.EndWith("."), column.Name);
                Assert.That(column.Description.IndexOfAny(['<', '>', '&', '\n']), Is.EqualTo(-1), column.Name);
            }
        });
    }

    private static string? NullIfMissing(string column) => column is null or ObjectTypeInfo.COLUMN_NAME_UNKNOWN ? null : column;

    [Test]
    public void Every_Default_Value_Parses()
    {
        var all = WebhookColumnDefaults.Types.SelectMany(t => t.Columns).Where(c => c.DefaultValue is not null);

        Assert.That(() => all.Select(c => WebhookColumnDefaults.GetDefault(c, DateTime.Now)).ToList(), Throws.Nothing);
    }
}
