using System;
using System.Data;

using CMS;
using CMS.DataEngine;
using CMS.Helpers;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;

[assembly: RegisterObjectType(typeof(CallLogInfo), CallLogInfo.OBJECT_TYPE)]

namespace Kentico.Xperience.Labs.Webhooks.Admin.Data
{
    /// <summary>
    /// Data container class for <see cref="CallLogInfo"/>.
    /// </summary>
    public partial class CallLogInfo : AbstractInfo<CallLogInfo, IInfoProvider<CallLogInfo>>, IInfoWithId, IInfoWithGuid
    {
        /// <summary>
        /// Object type.
        /// </summary>
        public const string OBJECT_TYPE = "kenticolabswebhooks.calllog";


        /// <summary>
        /// Type information.
        /// </summary>
        public static readonly ObjectTypeInfo TYPEINFO = new ObjectTypeInfo(typeof(IInfoProvider<CallLogInfo>), OBJECT_TYPE, "KenticoLabsWebhooks.CallLog", "CallLogID", null, "CallLogGUID", null, null, null, null, null)
        {
            TouchCacheDependencies = true,
        };


        /// <summary>
        /// Call log ID.
        /// </summary>
        [DatabaseField]
        public virtual int CallLogID
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(CallLogID)), 0);
            set => SetValue(nameof(CallLogID), value);
        }


        /// <summary>
        /// Call log GUID.
        /// </summary>
        [DatabaseField]
        public virtual Guid CallLogGUID
        {
            get => ValidationHelper.GetGuid(GetValue(nameof(CallLogGUID)), Guid.Empty);
            set => SetValue(nameof(CallLogGUID), value);
        }


        /// <summary>
        /// WebhookCallDirection name.
        /// </summary>
        [DatabaseField]
        public virtual string CallLogDirection
        {
            get => ValidationHelper.GetString(GetValue(nameof(CallLogDirection)), String.Empty);
            set => SetValue(nameof(CallLogDirection), value);
        }


        /// <summary>
        /// Incoming or outgoing webhook ID (see CallLogDirection).
        /// </summary>
        [DatabaseField]
        public virtual int CallLogWebhookID
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(CallLogWebhookID)), 0);
            set => SetValue(nameof(CallLogWebhookID), value);
        }


        /// <summary>
        /// Incoming or outgoing webhook GUID.
        /// </summary>
        [DatabaseField]
        public virtual Guid CallLogWebhookGUID
        {
            get => ValidationHelper.GetGuid(GetValue(nameof(CallLogWebhookGUID)), Guid.Empty);
            set => SetValue(nameof(CallLogWebhookGUID), value);
        }


        /// <summary>
        /// Outgoing delivery ID.
        /// </summary>
        [DatabaseField]
        public virtual int CallLogDeliveryID
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(CallLogDeliveryID)), 0);
            set => SetValue(nameof(CallLogDeliveryID), value, 0);
        }


        /// <summary>
        /// Standard Webhooks message ID.
        /// </summary>
        [DatabaseField]
        public virtual string CallLogMessageID
        {
            get => ValidationHelper.GetString(GetValue(nameof(CallLogMessageID)), String.Empty);
            set => SetValue(nameof(CallLogMessageID), value, String.Empty);
        }


        /// <summary>
        /// Attempt number (outgoing) or processing attempt (incoming).
        /// </summary>
        [DatabaseField]
        public virtual int CallLogAttemptNumber
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(CallLogAttemptNumber)), 0);
            set => SetValue(nameof(CallLogAttemptNumber), value, 0);
        }


        /// <summary>
        /// WebhookCallStatus name.
        /// </summary>
        [DatabaseField]
        public virtual string CallLogStatus
        {
            get => ValidationHelper.GetString(GetValue(nameof(CallLogStatus)), String.Empty);
            set => SetValue(nameof(CallLogStatus), value);
        }


        /// <summary>
        /// HTTP status code.
        /// </summary>
        [DatabaseField]
        public virtual int CallLogHttpStatusCode
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(CallLogHttpStatusCode)), 0);
            set => SetValue(nameof(CallLogHttpStatusCode), value, 0);
        }


        /// <summary>
        /// Duration in milliseconds.
        /// </summary>
        [DatabaseField]
        public virtual int CallLogDurationMs
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(CallLogDurationMs)), 0);
            set => SetValue(nameof(CallLogDurationMs), value, 0);
        }


        /// <summary>
        /// HTTP method.
        /// </summary>
        [DatabaseField]
        public virtual string CallLogRequestMethod
        {
            get => ValidationHelper.GetString(GetValue(nameof(CallLogRequestMethod)), String.Empty);
            set => SetValue(nameof(CallLogRequestMethod), value, String.Empty);
        }


        /// <summary>
        /// Request URL.
        /// </summary>
        [DatabaseField]
        public virtual string CallLogRequestUrl
        {
            get => ValidationHelper.GetString(GetValue(nameof(CallLogRequestUrl)), String.Empty);
            set => SetValue(nameof(CallLogRequestUrl), value, String.Empty);
        }


        /// <summary>
        /// Request headers, redacted. Empty for successful summary rows.
        /// </summary>
        [DatabaseField]
        public virtual string CallLogRequestHeaders
        {
            get => ValidationHelper.GetString(GetValue(nameof(CallLogRequestHeaders)), String.Empty);
            set => SetValue(nameof(CallLogRequestHeaders), value, String.Empty);
        }


        /// <summary>
        /// Request body, redacted and truncated. Empty for successful summary rows.
        /// </summary>
        [DatabaseField]
        public virtual string CallLogRequestBody
        {
            get => ValidationHelper.GetString(GetValue(nameof(CallLogRequestBody)), String.Empty);
            set => SetValue(nameof(CallLogRequestBody), value, String.Empty);
        }


        /// <summary>
        /// Response headers, redacted.
        /// </summary>
        [DatabaseField]
        public virtual string CallLogResponseHeaders
        {
            get => ValidationHelper.GetString(GetValue(nameof(CallLogResponseHeaders)), String.Empty);
            set => SetValue(nameof(CallLogResponseHeaders), value, String.Empty);
        }


        /// <summary>
        /// Response body, redacted and truncated.
        /// </summary>
        [DatabaseField]
        public virtual string CallLogResponseBody
        {
            get => ValidationHelper.GetString(GetValue(nameof(CallLogResponseBody)), String.Empty);
            set => SetValue(nameof(CallLogResponseBody), value, String.Empty);
        }


        /// <summary>
        /// Error message.
        /// </summary>
        [DatabaseField]
        public virtual string CallLogError
        {
            get => ValidationHelper.GetString(GetValue(nameof(CallLogError)), String.Empty);
            set => SetValue(nameof(CallLogError), value, String.Empty);
        }


        /// <summary>
        /// When the call happened.
        /// </summary>
        [DatabaseField]
        public virtual DateTime CallLogCreatedWhen
        {
            get => ValidationHelper.GetDateTime(GetValue(nameof(CallLogCreatedWhen)), DateTimeHelper.ZERO_TIME);
            set => SetValue(nameof(CallLogCreatedWhen), value);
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
        /// Creates an empty instance of the <see cref="CallLogInfo"/> class.
        /// </summary>
        public CallLogInfo()
            : base(TYPEINFO)
        {
        }


        /// <summary>
        /// Creates a new instances of the <see cref="CallLogInfo"/> class from the given <see cref="DataRow"/>.
        /// </summary>
        /// <param name="dr">DataRow with the object data.</param>
        public CallLogInfo(DataRow dr)
            : base(TYPEINFO, dr)
        {
        }
    }
}