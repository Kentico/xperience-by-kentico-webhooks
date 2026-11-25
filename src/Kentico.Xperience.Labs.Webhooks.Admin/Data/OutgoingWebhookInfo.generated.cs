using System;
using System.Data;

using CMS;
using CMS.DataEngine;
using CMS.Helpers;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;

[assembly: RegisterObjectType(typeof(OutgoingWebhookInfo), OutgoingWebhookInfo.OBJECT_TYPE)]

namespace Kentico.Xperience.Labs.Webhooks.Admin.Data
{
    /// <summary>
    /// Data container class for <see cref="OutgoingWebhookInfo"/>.
    /// </summary>
    [InfoCache(InfoCacheBy.ID | InfoCacheBy.Name | InfoCacheBy.Guid)]
    public partial class OutgoingWebhookInfo : AbstractInfo<OutgoingWebhookInfo, IInfoProvider<OutgoingWebhookInfo>>, IInfoWithId, IInfoWithName, IInfoWithGuid
    {
        /// <summary>
        /// Object type.
        /// </summary>
        public const string OBJECT_TYPE = "kenticolabswebhooks.outgoingwebhook";


        /// <summary>
        /// Type information.
        /// </summary>
        public static readonly ObjectTypeInfo TYPEINFO = new ObjectTypeInfo(typeof(IInfoProvider<OutgoingWebhookInfo>), OBJECT_TYPE, "KenticoLabsWebhooks.OutgoingWebhook", "OutgoingWebhookID", "OutgoingWebhookLastModified", "OutgoingWebhookGUID", "OutgoingWebhookCodeName", "OutgoingWebhookName", null, null, null)
        {
            TouchCacheDependencies = true,
        };


        /// <summary>
        /// Outgoing webhook ID.
        /// </summary>
        [DatabaseField]
        public virtual int OutgoingWebhookID
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(OutgoingWebhookID)), 0);
            set => SetValue(nameof(OutgoingWebhookID), value);
        }


        /// <summary>
        /// Outgoing webhook GUID.
        /// </summary>
        [DatabaseField]
        public virtual Guid OutgoingWebhookGUID
        {
            get => ValidationHelper.GetGuid(GetValue(nameof(OutgoingWebhookGUID)), Guid.Empty);
            set => SetValue(nameof(OutgoingWebhookGUID), value);
        }


        /// <summary>
        /// Display name.
        /// </summary>
        [DatabaseField]
        public virtual string OutgoingWebhookName
        {
            get => ValidationHelper.GetString(GetValue(nameof(OutgoingWebhookName)), String.Empty);
            set => SetValue(nameof(OutgoingWebhookName), value);
        }


        /// <summary>
        /// Code name (unique).
        /// </summary>
        [DatabaseField]
        public virtual string OutgoingWebhookCodeName
        {
            get => ValidationHelper.GetString(GetValue(nameof(OutgoingWebhookCodeName)), String.Empty);
            set => SetValue(nameof(OutgoingWebhookCodeName), value);
        }


        /// <summary>
        /// Description.
        /// </summary>
        [DatabaseField]
        public virtual string OutgoingWebhookDescription
        {
            get => ValidationHelper.GetString(GetValue(nameof(OutgoingWebhookDescription)), String.Empty);
            set => SetValue(nameof(OutgoingWebhookDescription), value, String.Empty);
        }


        /// <summary>
        /// Whether the webhook sends events (in the enabled environment only).
        /// </summary>
        [DatabaseField]
        public virtual bool OutgoingWebhookEnabled
        {
            get => ValidationHelper.GetBoolean(GetValue(nameof(OutgoingWebhookEnabled)), false);
            set => SetValue(nameof(OutgoingWebhookEnabled), value);
        }


        /// <summary>
        /// Environment the webhook was enabled in. In another environment it is treated as disabled.
        /// </summary>
        [DatabaseField]
        public virtual string OutgoingWebhookEnabledEnvironment
        {
            get => ValidationHelper.GetString(GetValue(nameof(OutgoingWebhookEnabledEnvironment)), String.Empty);
            set => SetValue(nameof(OutgoingWebhookEnabledEnvironment), value, String.Empty);
        }


        /// <summary>
        /// Target URL.
        /// </summary>
        [DatabaseField]
        public virtual string OutgoingWebhookTargetUrl
        {
            get => ValidationHelper.GetString(GetValue(nameof(OutgoingWebhookTargetUrl)), String.Empty);
            set => SetValue(nameof(OutgoingWebhookTargetUrl), value);
        }


        /// <summary>
        /// Subscribed event types, JSON array of event type names (for example content.published or custom.order-shipped).
        /// </summary>
        [DatabaseField]
        public virtual string OutgoingWebhookEventTypes
        {
            get => ValidationHelper.GetString(GetValue(nameof(OutgoingWebhookEventTypes)), String.Empty);
            set => SetValue(nameof(OutgoingWebhookEventTypes), value, String.Empty);
        }


        /// <summary>
        /// Content type filter, JSON array of code names. Empty matches all.
        /// </summary>
        [DatabaseField]
        public virtual string OutgoingWebhookContentTypes
        {
            get => ValidationHelper.GetString(GetValue(nameof(OutgoingWebhookContentTypes)), String.Empty);
            set => SetValue(nameof(OutgoingWebhookContentTypes), value, String.Empty);
        }


        /// <summary>
        /// Channel filter, JSON array of code names. Empty matches all.
        /// </summary>
        [DatabaseField]
        public virtual string OutgoingWebhookChannels
        {
            get => ValidationHelper.GetString(GetValue(nameof(OutgoingWebhookChannels)), String.Empty);
            set => SetValue(nameof(OutgoingWebhookChannels), value, String.Empty);
        }


        /// <summary>
        /// Workspace filter, JSON array of code names. Empty matches all.
        /// </summary>
        [DatabaseField]
        public virtual string OutgoingWebhookWorkspaces
        {
            get => ValidationHelper.GetString(GetValue(nameof(OutgoingWebhookWorkspaces)), String.Empty);
            set => SetValue(nameof(OutgoingWebhookWorkspaces), value, String.Empty);
        }


        /// <summary>
        /// Object type filter, JSON array of object types.
        /// </summary>
        [DatabaseField]
        public virtual string OutgoingWebhookObjectTypes
        {
            get => ValidationHelper.GetString(GetValue(nameof(OutgoingWebhookObjectTypes)), String.Empty);
            set => SetValue(nameof(OutgoingWebhookObjectTypes), value, String.Empty);
        }


        /// <summary>
        /// Form filter, JSON array of form code names. Empty matches all.
        /// </summary>
        [DatabaseField]
        public virtual string OutgoingWebhookForms
        {
            get => ValidationHelper.GetString(GetValue(nameof(OutgoingWebhookForms)), String.Empty);
            set => SetValue(nameof(OutgoingWebhookForms), value, String.Empty);
        }


        /// <summary>
        /// Code name of the registered transformer.
        /// </summary>
        [DatabaseField]
        public virtual string OutgoingWebhookTransformerCodeName
        {
            get => ValidationHelper.GetString(GetValue(nameof(OutgoingWebhookTransformerCodeName)), "kentico.passthrough");
            set => SetValue(nameof(OutgoingWebhookTransformerCodeName), value);
        }


        /// <summary>
        /// Transformer settings JSON.
        /// </summary>
        [DatabaseField]
        public virtual string OutgoingWebhookSettingsJson
        {
            get => ValidationHelper.GetString(GetValue(nameof(OutgoingWebhookSettingsJson)), String.Empty);
            set => SetValue(nameof(OutgoingWebhookSettingsJson), value, String.Empty);
        }


        /// <summary>
        /// Current signing secret, encrypted with IWebhookSecretProtector.
        /// </summary>
        [DatabaseField]
        public virtual string OutgoingWebhookSigningSecret
        {
            get => ValidationHelper.GetString(GetValue(nameof(OutgoingWebhookSigningSecret)), String.Empty);
            set => SetValue(nameof(OutgoingWebhookSigningSecret), value, String.Empty);
        }


        /// <summary>
        /// Previous signing secret during rotation, encrypted. Requests are signed with both.
        /// </summary>
        [DatabaseField]
        public virtual string OutgoingWebhookSigningSecretPrevious
        {
            get => ValidationHelper.GetString(GetValue(nameof(OutgoingWebhookSigningSecretPrevious)), String.Empty);
            set => SetValue(nameof(OutgoingWebhookSigningSecretPrevious), value, String.Empty);
        }


        /// <summary>
        /// When the previous signing secret stops being used.
        /// </summary>
        [DatabaseField]
        public virtual DateTime OutgoingWebhookSigningSecretPreviousExpiresWhen
        {
            get => ValidationHelper.GetDateTime(GetValue(nameof(OutgoingWebhookSigningSecretPreviousExpiresWhen)), DateTimeHelper.ZERO_TIME);
            set => SetValue(nameof(OutgoingWebhookSigningSecretPreviousExpiresWhen), value, DateTimeHelper.ZERO_TIME);
        }


        /// <summary>
        /// WebhookTargetAuthType name.
        /// </summary>
        [DatabaseField]
        public virtual string OutgoingWebhookTargetAuthType
        {
            get => ValidationHelper.GetString(GetValue(nameof(OutgoingWebhookTargetAuthType)), "None");
            set => SetValue(nameof(OutgoingWebhookTargetAuthType), value);
        }


        /// <summary>
        /// Header name for WebhookTargetAuthType.Header.
        /// </summary>
        [DatabaseField]
        public virtual string OutgoingWebhookTargetAuthHeaderName
        {
            get => ValidationHelper.GetString(GetValue(nameof(OutgoingWebhookTargetAuthHeaderName)), String.Empty);
            set => SetValue(nameof(OutgoingWebhookTargetAuthHeaderName), value, String.Empty);
        }


        /// <summary>
        /// Target credential, encrypted.
        /// </summary>
        [DatabaseField]
        public virtual string OutgoingWebhookTargetCredential
        {
            get => ValidationHelper.GetString(GetValue(nameof(OutgoingWebhookTargetCredential)), String.Empty);
            set => SetValue(nameof(OutgoingWebhookTargetCredential), value, String.Empty);
        }


        /// <summary>
        /// WebhookOrderingMode name.
        /// </summary>
        [DatabaseField]
        public virtual string OutgoingWebhookOrderingMode
        {
            get => ValidationHelper.GetString(GetValue(nameof(OutgoingWebhookOrderingMode)), "StrictPerWebhook");
            set => SetValue(nameof(OutgoingWebhookOrderingMode), value);
        }


        /// <summary>
        /// Attempts per delivery. 0 uses the configured default.
        /// </summary>
        [DatabaseField]
        public virtual int OutgoingWebhookMaxAttempts
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(OutgoingWebhookMaxAttempts)), 0);
            set => SetValue(nameof(OutgoingWebhookMaxAttempts), value, 0);
        }


        /// <summary>
        /// Request timeout in seconds. 0 uses the configured default.
        /// </summary>
        [DatabaseField]
        public virtual int OutgoingWebhookTimeoutSeconds
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(OutgoingWebhookTimeoutSeconds)), 0);
            set => SetValue(nameof(OutgoingWebhookTimeoutSeconds), value, 0);
        }


        /// <summary>
        /// Whether ready deliveries are sent together when the transformer supports batching.
        /// </summary>
        [DatabaseField]
        public virtual bool OutgoingWebhookBatchingEnabled
        {
            get => ValidationHelper.GetBoolean(GetValue(nameof(OutgoingWebhookBatchingEnabled)), true);
            set => SetValue(nameof(OutgoingWebhookBatchingEnabled), value);
        }


        /// <summary>
        /// OutgoingWebhookState name.
        /// </summary>
        [DatabaseField]
        public virtual string OutgoingWebhookStatus
        {
            get => ValidationHelper.GetString(GetValue(nameof(OutgoingWebhookStatus)), "Active");
            set => SetValue(nameof(OutgoingWebhookStatus), value);
        }


        /// <summary>
        /// Delivery that blocked the webhook.
        /// </summary>
        [DatabaseField]
        public virtual int OutgoingWebhookBlockedDeliveryID
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(OutgoingWebhookBlockedDeliveryID)), 0);
            set => SetValue(nameof(OutgoingWebhookBlockedDeliveryID), value, 0);
        }


        /// <summary>
        /// Users notified when the webhook is blocked, JSON array of user GUIDs.
        /// </summary>
        [DatabaseField]
        public virtual string OutgoingWebhookNotifyUserGuids
        {
            get => ValidationHelper.GetString(GetValue(nameof(OutgoingWebhookNotifyUserGuids)), String.Empty);
            set => SetValue(nameof(OutgoingWebhookNotifyUserGuids), value, String.Empty);
        }


        /// <summary>
        /// Next delivery sequence number.
        /// </summary>
        [DatabaseField]
        public virtual long OutgoingWebhookNextSequenceNumber
        {
            get => ValidationHelper.GetLong(GetValue(nameof(OutgoingWebhookNextSequenceNumber)), 1);
            set => SetValue(nameof(OutgoingWebhookNextSequenceNumber), value);
        }


        /// <summary>
        /// Consecutive failed attempts.
        /// </summary>
        [DatabaseField]
        public virtual int OutgoingWebhookFailureCount
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(OutgoingWebhookFailureCount)), 0);
            set => SetValue(nameof(OutgoingWebhookFailureCount), value);
        }


        /// <summary>
        /// When the last delivery attempt finished.
        /// </summary>
        [DatabaseField]
        public virtual DateTime OutgoingWebhookLastDeliveryWhen
        {
            get => ValidationHelper.GetDateTime(GetValue(nameof(OutgoingWebhookLastDeliveryWhen)), DateTimeHelper.ZERO_TIME);
            set => SetValue(nameof(OutgoingWebhookLastDeliveryWhen), value, DateTimeHelper.ZERO_TIME);
        }


        /// <summary>
        /// WebhookCallStatus name of the last delivery attempt.
        /// </summary>
        [DatabaseField]
        public virtual string OutgoingWebhookLastDeliveryStatus
        {
            get => ValidationHelper.GetString(GetValue(nameof(OutgoingWebhookLastDeliveryStatus)), String.Empty);
            set => SetValue(nameof(OutgoingWebhookLastDeliveryStatus), value, String.Empty);
        }


        /// <summary>
        /// User who created the webhook.
        /// </summary>
        [DatabaseField]
        public virtual int OutgoingWebhookCreatedByUserID
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(OutgoingWebhookCreatedByUserID)), 0);
            set => SetValue(nameof(OutgoingWebhookCreatedByUserID), value, 0);
        }


        /// <summary>
        /// When the webhook was created.
        /// </summary>
        [DatabaseField]
        public virtual DateTime OutgoingWebhookCreatedWhen
        {
            get => ValidationHelper.GetDateTime(GetValue(nameof(OutgoingWebhookCreatedWhen)), DateTimeHelper.ZERO_TIME);
            set => SetValue(nameof(OutgoingWebhookCreatedWhen), value);
        }


        /// <summary>
        /// User who last changed the webhook.
        /// </summary>
        [DatabaseField]
        public virtual int OutgoingWebhookLastModifiedByUserID
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(OutgoingWebhookLastModifiedByUserID)), 0);
            set => SetValue(nameof(OutgoingWebhookLastModifiedByUserID), value, 0);
        }


        /// <summary>
        /// When the webhook was last changed (object time stamp).
        /// </summary>
        [DatabaseField]
        public virtual DateTime OutgoingWebhookLastModified
        {
            get => ValidationHelper.GetDateTime(GetValue(nameof(OutgoingWebhookLastModified)), DateTimeHelper.ZERO_TIME);
            set => SetValue(nameof(OutgoingWebhookLastModified), value);
        }


        /// <summary>
        /// Last characters of the current signing secret, shown in the administration.
        /// </summary>
        [DatabaseField]
        public virtual string OutgoingWebhookSigningSecretHint
        {
            get => ValidationHelper.GetString(GetValue(nameof(OutgoingWebhookSigningSecretHint)), String.Empty);
            set => SetValue(nameof(OutgoingWebhookSigningSecretHint), value, String.Empty);
        }


        /// <summary>
        /// When the current signing secret was generated.
        /// </summary>
        [DatabaseField]
        public virtual DateTime OutgoingWebhookSigningSecretCreatedWhen
        {
            get => ValidationHelper.GetDateTime(GetValue(nameof(OutgoingWebhookSigningSecretCreatedWhen)), DateTimeHelper.ZERO_TIME);
            set => SetValue(nameof(OutgoingWebhookSigningSecretCreatedWhen), value, DateTimeHelper.ZERO_TIME);
        }


        /// <summary>
        /// When the target credential was last set.
        /// </summary>
        [DatabaseField]
        public virtual DateTime OutgoingWebhookTargetCredentialSetWhen
        {
            get => ValidationHelper.GetDateTime(GetValue(nameof(OutgoingWebhookTargetCredentialSetWhen)), DateTimeHelper.ZERO_TIME);
            set => SetValue(nameof(OutgoingWebhookTargetCredentialSetWhen), value, DateTimeHelper.ZERO_TIME);
        }


        /// <summary>
        /// Deletes the object using appropriate provider.
        /// </summary>
        protected override void DeleteObject()
        {
            Provider.Delete(this);
        }


        /// <summary>
        /// Updates the object using appropriate provider.
        /// </summary>
        protected override void SetObject()
        {
            Provider.Set(this);
        }


        /// <summary>
        /// Creates an empty instance of the <see cref="OutgoingWebhookInfo"/> class.
        /// </summary>
        public OutgoingWebhookInfo()
            : base(TYPEINFO)
        {
        }


        /// <summary>
        /// Creates a new instances of the <see cref="OutgoingWebhookInfo"/> class from the given <see cref="DataRow"/>.
        /// </summary>
        /// <param name="dr">DataRow with the object data.</param>
        public OutgoingWebhookInfo(DataRow dr)
            : base(TYPEINFO, dr)
        {
        }
    }
}