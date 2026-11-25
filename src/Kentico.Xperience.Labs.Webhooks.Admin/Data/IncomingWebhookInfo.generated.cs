using System;
using System.Data;

using CMS;
using CMS.DataEngine;
using CMS.Helpers;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;

[assembly: RegisterObjectType(typeof(IncomingWebhookInfo), IncomingWebhookInfo.OBJECT_TYPE)]

namespace Kentico.Xperience.Labs.Webhooks.Admin.Data
{
    /// <summary>
    /// Data container class for <see cref="IncomingWebhookInfo"/>.
    /// </summary>
    [InfoCache(InfoCacheBy.ID | InfoCacheBy.Name | InfoCacheBy.Guid)]
    public partial class IncomingWebhookInfo : AbstractInfo<IncomingWebhookInfo, IInfoProvider<IncomingWebhookInfo>>, IInfoWithId, IInfoWithName, IInfoWithGuid
    {
        /// <summary>
        /// Object type.
        /// </summary>
        public const string OBJECT_TYPE = "kenticolabswebhooks.incomingwebhook";


        /// <summary>
        /// Type information.
        /// </summary>
        public static readonly ObjectTypeInfo TYPEINFO = new ObjectTypeInfo(typeof(IInfoProvider<IncomingWebhookInfo>), OBJECT_TYPE, "KenticoLabsWebhooks.IncomingWebhook", "IncomingWebhookID", "IncomingWebhookLastModified", "IncomingWebhookGUID", "IncomingWebhookCodeName", "IncomingWebhookName", null, null, null)
        {
            TouchCacheDependencies = true,
        };


        /// <summary>
        /// Incoming webhook ID.
        /// </summary>
        [DatabaseField]
        public virtual int IncomingWebhookID
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(IncomingWebhookID)), 0);
            set => SetValue(nameof(IncomingWebhookID), value);
        }


        /// <summary>
        /// Incoming webhook GUID. Part of the endpoint URL.
        /// </summary>
        [DatabaseField]
        public virtual Guid IncomingWebhookGUID
        {
            get => ValidationHelper.GetGuid(GetValue(nameof(IncomingWebhookGUID)), Guid.Empty);
            set => SetValue(nameof(IncomingWebhookGUID), value);
        }


        /// <summary>
        /// Display name.
        /// </summary>
        [DatabaseField]
        public virtual string IncomingWebhookName
        {
            get => ValidationHelper.GetString(GetValue(nameof(IncomingWebhookName)), String.Empty);
            set => SetValue(nameof(IncomingWebhookName), value);
        }


        /// <summary>
        /// Code name (unique).
        /// </summary>
        [DatabaseField]
        public virtual string IncomingWebhookCodeName
        {
            get => ValidationHelper.GetString(GetValue(nameof(IncomingWebhookCodeName)), String.Empty);
            set => SetValue(nameof(IncomingWebhookCodeName), value);
        }


        /// <summary>
        /// Description.
        /// </summary>
        [DatabaseField]
        public virtual string IncomingWebhookDescription
        {
            get => ValidationHelper.GetString(GetValue(nameof(IncomingWebhookDescription)), String.Empty);
            set => SetValue(nameof(IncomingWebhookDescription), value, String.Empty);
        }


        /// <summary>
        /// Whether the webhook accepts calls (in the enabled environment only).
        /// </summary>
        [DatabaseField]
        public virtual bool IncomingWebhookEnabled
        {
            get => ValidationHelper.GetBoolean(GetValue(nameof(IncomingWebhookEnabled)), false);
            set => SetValue(nameof(IncomingWebhookEnabled), value);
        }


        /// <summary>
        /// Environment the webhook was enabled in. In another environment it is treated as disabled.
        /// </summary>
        [DatabaseField]
        public virtual string IncomingWebhookEnabledEnvironment
        {
            get => ValidationHelper.GetString(GetValue(nameof(IncomingWebhookEnabledEnvironment)), String.Empty);
            set => SetValue(nameof(IncomingWebhookEnabledEnvironment), value, String.Empty);
        }


        /// <summary>
        /// Code name of the registered processor.
        /// </summary>
        [DatabaseField]
        public virtual string IncomingWebhookProcessorCodeName
        {
            get => ValidationHelper.GetString(GetValue(nameof(IncomingWebhookProcessorCodeName)), String.Empty);
            set => SetValue(nameof(IncomingWebhookProcessorCodeName), value);
        }


        /// <summary>
        /// WebhookProcessingMode name.
        /// </summary>
        [DatabaseField]
        public virtual string IncomingWebhookProcessingMode
        {
            get => ValidationHelper.GetString(GetValue(nameof(IncomingWebhookProcessingMode)), "Queued");
            set => SetValue(nameof(IncomingWebhookProcessingMode), value);
        }


        /// <summary>
        /// WebhookAuthType name.
        /// </summary>
        [DatabaseField]
        public virtual string IncomingWebhookAuthType
        {
            get => ValidationHelper.GetString(GetValue(nameof(IncomingWebhookAuthType)), "StandardWebhooks");
            set => SetValue(nameof(IncomingWebhookAuthType), value);
        }


        /// <summary>
        /// Current signing secret, encrypted with IWebhookSecretProtector.
        /// </summary>
        [DatabaseField]
        public virtual string IncomingWebhookSigningSecret
        {
            get => ValidationHelper.GetString(GetValue(nameof(IncomingWebhookSigningSecret)), String.Empty);
            set => SetValue(nameof(IncomingWebhookSigningSecret), value, String.Empty);
        }


        /// <summary>
        /// Previous signing secret during rotation, encrypted.
        /// </summary>
        [DatabaseField]
        public virtual string IncomingWebhookSigningSecretPrevious
        {
            get => ValidationHelper.GetString(GetValue(nameof(IncomingWebhookSigningSecretPrevious)), String.Empty);
            set => SetValue(nameof(IncomingWebhookSigningSecretPrevious), value, String.Empty);
        }


        /// <summary>
        /// When the previous signing secret stops being accepted.
        /// </summary>
        [DatabaseField]
        public virtual DateTime IncomingWebhookSigningSecretPreviousExpiresWhen
        {
            get => ValidationHelper.GetDateTime(GetValue(nameof(IncomingWebhookSigningSecretPreviousExpiresWhen)), DateTimeHelper.ZERO_TIME);
            set => SetValue(nameof(IncomingWebhookSigningSecretPreviousExpiresWhen), value, DateTimeHelper.ZERO_TIME);
        }


        /// <summary>
        /// Hash of the current API key (ApiKeyHasher.Hash).
        /// </summary>
        [DatabaseField]
        public virtual string IncomingWebhookApiKeyHash
        {
            get => ValidationHelper.GetString(GetValue(nameof(IncomingWebhookApiKeyHash)), String.Empty);
            set => SetValue(nameof(IncomingWebhookApiKeyHash), value, String.Empty);
        }


        /// <summary>
        /// Hash of the previous API key during rotation.
        /// </summary>
        [DatabaseField]
        public virtual string IncomingWebhookApiKeyHashPrevious
        {
            get => ValidationHelper.GetString(GetValue(nameof(IncomingWebhookApiKeyHashPrevious)), String.Empty);
            set => SetValue(nameof(IncomingWebhookApiKeyHashPrevious), value, String.Empty);
        }


        /// <summary>
        /// When the previous API key stops being accepted.
        /// </summary>
        [DatabaseField]
        public virtual DateTime IncomingWebhookApiKeyPreviousExpiresWhen
        {
            get => ValidationHelper.GetDateTime(GetValue(nameof(IncomingWebhookApiKeyPreviousExpiresWhen)), DateTimeHelper.ZERO_TIME);
            set => SetValue(nameof(IncomingWebhookApiKeyPreviousExpiresWhen), value, DateTimeHelper.ZERO_TIME);
        }


        /// <summary>
        /// Header that carries the API key. X-Api-Key when empty.
        /// </summary>
        [DatabaseField]
        public virtual string IncomingWebhookApiKeyHeaderName
        {
            get => ValidationHelper.GetString(GetValue(nameof(IncomingWebhookApiKeyHeaderName)), String.Empty);
            set => SetValue(nameof(IncomingWebhookApiKeyHeaderName), value, String.Empty);
        }


        /// <summary>
        /// Allowed client IP addresses or CIDR ranges, one per line. Empty allows all.
        /// </summary>
        [DatabaseField]
        public virtual string IncomingWebhookIpAllowlist
        {
            get => ValidationHelper.GetString(GetValue(nameof(IncomingWebhookIpAllowlist)), String.Empty);
            set => SetValue(nameof(IncomingWebhookIpAllowlist), value, String.Empty);
        }


        /// <summary>
        /// Requests per minute. 0 uses the configured default.
        /// </summary>
        [DatabaseField]
        public virtual int IncomingWebhookRateLimitPerMinute
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(IncomingWebhookRateLimitPerMinute)), 0);
            set => SetValue(nameof(IncomingWebhookRateLimitPerMinute), value, 0);
        }


        /// <summary>
        /// Largest accepted body in bytes. 0 uses the configured default.
        /// </summary>
        [DatabaseField]
        public virtual int IncomingWebhookMaxPayloadBytes
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(IncomingWebhookMaxPayloadBytes)), 0);
            set => SetValue(nameof(IncomingWebhookMaxPayloadBytes), value, 0);
        }


        /// <summary>
        /// Processor settings JSON.
        /// </summary>
        [DatabaseField]
        public virtual string IncomingWebhookSettingsJson
        {
            get => ValidationHelper.GetString(GetValue(nameof(IncomingWebhookSettingsJson)), String.Empty);
            set => SetValue(nameof(IncomingWebhookSettingsJson), value, String.Empty);
        }


        /// <summary>
        /// When the last call was received.
        /// </summary>
        [DatabaseField]
        public virtual DateTime IncomingWebhookLastCallWhen
        {
            get => ValidationHelper.GetDateTime(GetValue(nameof(IncomingWebhookLastCallWhen)), DateTimeHelper.ZERO_TIME);
            set => SetValue(nameof(IncomingWebhookLastCallWhen), value, DateTimeHelper.ZERO_TIME);
        }


        /// <summary>
        /// WebhookCallStatus name of the last call.
        /// </summary>
        [DatabaseField]
        public virtual string IncomingWebhookLastCallStatus
        {
            get => ValidationHelper.GetString(GetValue(nameof(IncomingWebhookLastCallStatus)), String.Empty);
            set => SetValue(nameof(IncomingWebhookLastCallStatus), value, String.Empty);
        }


        /// <summary>
        /// User who created the webhook.
        /// </summary>
        [DatabaseField]
        public virtual int IncomingWebhookCreatedByUserID
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(IncomingWebhookCreatedByUserID)), 0);
            set => SetValue(nameof(IncomingWebhookCreatedByUserID), value, 0);
        }


        /// <summary>
        /// When the webhook was created.
        /// </summary>
        [DatabaseField]
        public virtual DateTime IncomingWebhookCreatedWhen
        {
            get => ValidationHelper.GetDateTime(GetValue(nameof(IncomingWebhookCreatedWhen)), DateTimeHelper.ZERO_TIME);
            set => SetValue(nameof(IncomingWebhookCreatedWhen), value);
        }


        /// <summary>
        /// User who last changed the webhook.
        /// </summary>
        [DatabaseField]
        public virtual int IncomingWebhookLastModifiedByUserID
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(IncomingWebhookLastModifiedByUserID)), 0);
            set => SetValue(nameof(IncomingWebhookLastModifiedByUserID), value, 0);
        }


        /// <summary>
        /// When the webhook was last changed (object time stamp).
        /// </summary>
        [DatabaseField]
        public virtual DateTime IncomingWebhookLastModified
        {
            get => ValidationHelper.GetDateTime(GetValue(nameof(IncomingWebhookLastModified)), DateTimeHelper.ZERO_TIME);
            set => SetValue(nameof(IncomingWebhookLastModified), value);
        }


        /// <summary>
        /// Last characters of the current signing secret, shown in the administration.
        /// </summary>
        [DatabaseField]
        public virtual string IncomingWebhookSigningSecretHint
        {
            get => ValidationHelper.GetString(GetValue(nameof(IncomingWebhookSigningSecretHint)), String.Empty);
            set => SetValue(nameof(IncomingWebhookSigningSecretHint), value, String.Empty);
        }


        /// <summary>
        /// When the current signing secret was generated.
        /// </summary>
        [DatabaseField]
        public virtual DateTime IncomingWebhookSigningSecretCreatedWhen
        {
            get => ValidationHelper.GetDateTime(GetValue(nameof(IncomingWebhookSigningSecretCreatedWhen)), DateTimeHelper.ZERO_TIME);
            set => SetValue(nameof(IncomingWebhookSigningSecretCreatedWhen), value, DateTimeHelper.ZERO_TIME);
        }


        /// <summary>
        /// Last characters of the current API key, shown in the administration.
        /// </summary>
        [DatabaseField]
        public virtual string IncomingWebhookApiKeyHint
        {
            get => ValidationHelper.GetString(GetValue(nameof(IncomingWebhookApiKeyHint)), String.Empty);
            set => SetValue(nameof(IncomingWebhookApiKeyHint), value, String.Empty);
        }


        /// <summary>
        /// When the current API key was generated.
        /// </summary>
        [DatabaseField]
        public virtual DateTime IncomingWebhookApiKeyCreatedWhen
        {
            get => ValidationHelper.GetDateTime(GetValue(nameof(IncomingWebhookApiKeyCreatedWhen)), DateTimeHelper.ZERO_TIME);
            set => SetValue(nameof(IncomingWebhookApiKeyCreatedWhen), value, DateTimeHelper.ZERO_TIME);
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
        /// Creates an empty instance of the <see cref="IncomingWebhookInfo"/> class.
        /// </summary>
        public IncomingWebhookInfo()
            : base(TYPEINFO)
        {
        }


        /// <summary>
        /// Creates a new instances of the <see cref="IncomingWebhookInfo"/> class from the given <see cref="DataRow"/>.
        /// </summary>
        /// <param name="dr">DataRow with the object data.</param>
        public IncomingWebhookInfo(DataRow dr)
            : base(TYPEINFO, dr)
        {
        }
    }
}