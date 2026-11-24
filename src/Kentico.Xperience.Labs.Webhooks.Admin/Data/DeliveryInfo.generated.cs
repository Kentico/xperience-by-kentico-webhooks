using System;
using System.Data;

using CMS;
using CMS.DataEngine;
using CMS.Helpers;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;

[assembly: RegisterObjectType(typeof(DeliveryInfo), DeliveryInfo.OBJECT_TYPE)]

namespace Kentico.Xperience.Labs.Webhooks.Admin.Data
{
    /// <summary>
    /// Data container class for <see cref="DeliveryInfo"/>.
    /// </summary>
    public partial class DeliveryInfo : AbstractInfo<DeliveryInfo, IInfoProvider<DeliveryInfo>>, IInfoWithId, IInfoWithGuid
    {
        /// <summary>
        /// Object type.
        /// </summary>
        public const string OBJECT_TYPE = "kenticolabswebhooks.delivery";


        /// <summary>
        /// Type information.
        /// </summary>
        public static readonly ObjectTypeInfo TYPEINFO = new ObjectTypeInfo(typeof(IInfoProvider<DeliveryInfo>), OBJECT_TYPE, "KenticoLabsWebhooks.Delivery", "DeliveryID", null, "DeliveryGUID", null, null, null, null, null)
        {
            TouchCacheDependencies = true,
        };


        /// <summary>
        /// Delivery ID.
        /// </summary>
        [DatabaseField]
        public virtual int DeliveryID
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(DeliveryID)), 0);
            set => SetValue(nameof(DeliveryID), value);
        }


        /// <summary>
        /// Delivery GUID.
        /// </summary>
        [DatabaseField]
        public virtual Guid DeliveryGUID
        {
            get => ValidationHelper.GetGuid(GetValue(nameof(DeliveryGUID)), Guid.Empty);
            set => SetValue(nameof(DeliveryGUID), value);
        }


        /// <summary>
        /// Outgoing webhook ID.
        /// </summary>
        [DatabaseField]
        public virtual int DeliveryOutgoingWebhookID
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(DeliveryOutgoingWebhookID)), 0);
            set => SetValue(nameof(DeliveryOutgoingWebhookID), value);
        }


        /// <summary>
        /// Standard Webhooks message ID (webhook-id).
        /// </summary>
        [DatabaseField]
        public virtual string DeliveryMessageID
        {
            get => ValidationHelper.GetString(GetValue(nameof(DeliveryMessageID)), String.Empty);
            set => SetValue(nameof(DeliveryMessageID), value);
        }


        /// <summary>
        /// Event type.
        /// </summary>
        [DatabaseField]
        public virtual string DeliveryEventType
        {
            get => ValidationHelper.GetString(GetValue(nameof(DeliveryEventType)), String.Empty);
            set => SetValue(nameof(DeliveryEventType), value);
        }


        /// <summary>
        /// Envelope JSON (WebhookEnvelope.ToStorageJson).
        /// </summary>
        [DatabaseField]
        public virtual string DeliveryEnvelopeJson
        {
            get => ValidationHelper.GetString(GetValue(nameof(DeliveryEnvelopeJson)), String.Empty);
            set => SetValue(nameof(DeliveryEnvelopeJson), value);
        }


        /// <summary>
        /// Per-webhook sequence number.
        /// </summary>
        [DatabaseField]
        public virtual long DeliverySequenceNumber
        {
            get => ValidationHelper.GetLong(GetValue(nameof(DeliverySequenceNumber)), 0);
            set => SetValue(nameof(DeliverySequenceNumber), value);
        }


        /// <summary>
        /// Ordering key (source object).
        /// </summary>
        [DatabaseField]
        public virtual string DeliveryOrderingKey
        {
            get => ValidationHelper.GetString(GetValue(nameof(DeliveryOrderingKey)), String.Empty);
            set => SetValue(nameof(DeliveryOrderingKey), value, String.Empty);
        }


        /// <summary>
        /// WebhookDeliveryStatus name.
        /// </summary>
        [DatabaseField]
        public virtual string DeliveryStatus
        {
            get => ValidationHelper.GetString(GetValue(nameof(DeliveryStatus)), "Pending");
            set => SetValue(nameof(DeliveryStatus), value);
        }


        /// <summary>
        /// Attempts made.
        /// </summary>
        [DatabaseField]
        public virtual int DeliveryAttemptCount
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(DeliveryAttemptCount)), 0);
            set => SetValue(nameof(DeliveryAttemptCount), value);
        }


        /// <summary>
        /// When the next attempt may start.
        /// </summary>
        [DatabaseField]
        public virtual DateTime DeliveryNextAttemptWhen
        {
            get => ValidationHelper.GetDateTime(GetValue(nameof(DeliveryNextAttemptWhen)), DateTimeHelper.ZERO_TIME);
            set => SetValue(nameof(DeliveryNextAttemptWhen), value, DateTimeHelper.ZERO_TIME);
        }


        /// <summary>
        /// Sender instance that claimed the delivery.
        /// </summary>
        [DatabaseField]
        public virtual string DeliveryClaimedBy
        {
            get => ValidationHelper.GetString(GetValue(nameof(DeliveryClaimedBy)), String.Empty);
            set => SetValue(nameof(DeliveryClaimedBy), value, String.Empty);
        }


        /// <summary>
        /// When the claim expires.
        /// </summary>
        [DatabaseField]
        public virtual DateTime DeliveryClaimedUntil
        {
            get => ValidationHelper.GetDateTime(GetValue(nameof(DeliveryClaimedUntil)), DateTimeHelper.ZERO_TIME);
            set => SetValue(nameof(DeliveryClaimedUntil), value, DateTimeHelper.ZERO_TIME);
        }


        /// <summary>
        /// Last error message.
        /// </summary>
        [DatabaseField]
        public virtual string DeliveryLastError
        {
            get => ValidationHelper.GetString(GetValue(nameof(DeliveryLastError)), String.Empty);
            set => SetValue(nameof(DeliveryLastError), value, String.Empty);
        }


        /// <summary>
        /// Last HTTP status code.
        /// </summary>
        [DatabaseField]
        public virtual int DeliveryLastStatusCode
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(DeliveryLastStatusCode)), 0);
            set => SetValue(nameof(DeliveryLastStatusCode), value, 0);
        }


        /// <summary>
        /// When the delivery was created.
        /// </summary>
        [DatabaseField]
        public virtual DateTime DeliveryCreatedWhen
        {
            get => ValidationHelper.GetDateTime(GetValue(nameof(DeliveryCreatedWhen)), DateTimeHelper.ZERO_TIME);
            set => SetValue(nameof(DeliveryCreatedWhen), value);
        }


        /// <summary>
        /// When the delivery succeeded, failed, or was skipped or dropped.
        /// </summary>
        [DatabaseField]
        public virtual DateTime DeliveryCompletedWhen
        {
            get => ValidationHelper.GetDateTime(GetValue(nameof(DeliveryCompletedWhen)), DateTimeHelper.ZERO_TIME);
            set => SetValue(nameof(DeliveryCompletedWhen), value, DateTimeHelper.ZERO_TIME);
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
        /// Creates an empty instance of the <see cref="DeliveryInfo"/> class.
        /// </summary>
        public DeliveryInfo()
            : base(TYPEINFO)
        {
        }


        /// <summary>
        /// Creates a new instances of the <see cref="DeliveryInfo"/> class from the given <see cref="DataRow"/>.
        /// </summary>
        /// <param name="dr">DataRow with the object data.</param>
        public DeliveryInfo(DataRow dr)
            : base(TYPEINFO, dr)
        {
        }
    }
}