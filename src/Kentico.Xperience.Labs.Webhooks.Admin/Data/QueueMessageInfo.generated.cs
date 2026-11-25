using System;
using System.Data;

using CMS;
using CMS.DataEngine;
using CMS.Helpers;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;

[assembly: RegisterObjectType(typeof(QueueMessageInfo), QueueMessageInfo.OBJECT_TYPE)]

namespace Kentico.Xperience.Labs.Webhooks.Admin.Data
{
    /// <summary>
    /// Data container class for <see cref="QueueMessageInfo"/>.
    /// </summary>
    public partial class QueueMessageInfo : AbstractInfo<QueueMessageInfo, IInfoProvider<QueueMessageInfo>>, IInfoWithId
    {
        /// <summary>
        /// Object type.
        /// </summary>
        public const string OBJECT_TYPE = "kenticolabswebhooks.queuemessage";


        /// <summary>
        /// Type information.
        /// </summary>
        public static readonly ObjectTypeInfo TYPEINFO = new ObjectTypeInfo(typeof(IInfoProvider<QueueMessageInfo>), OBJECT_TYPE, "KenticoLabsWebhooks.QueueMessage", "QueueMessageID", null, null, null, null, null, null, null)
        {
            TouchCacheDependencies = true,
        };


        /// <summary>
        /// Queue message ID.
        /// </summary>
        [DatabaseField]
        public virtual int QueueMessageID
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(QueueMessageID)), 0);
            set => SetValue(nameof(QueueMessageID), value);
        }


        /// <summary>
        /// Queue name.
        /// </summary>
        [DatabaseField]
        public virtual string QueueMessageQueueName
        {
            get => ValidationHelper.GetString(GetValue(nameof(QueueMessageQueueName)), String.Empty);
            set => SetValue(nameof(QueueMessageQueueName), value);
        }


        /// <summary>
        /// Message body.
        /// </summary>
        [DatabaseField]
        public virtual string QueueMessageBody
        {
            get => ValidationHelper.GetString(GetValue(nameof(QueueMessageBody)), String.Empty);
            set => SetValue(nameof(QueueMessageBody), value);
        }


        /// <summary>
        /// When the message can be received.
        /// </summary>
        [DatabaseField]
        public virtual DateTime QueueMessageVisibleAfter
        {
            get => ValidationHelper.GetDateTime(GetValue(nameof(QueueMessageVisibleAfter)), DateTimeHelper.ZERO_TIME);
            set => SetValue(nameof(QueueMessageVisibleAfter), value);
        }


        /// <summary>
        /// How many times the message was received.
        /// </summary>
        [DatabaseField]
        public virtual int QueueMessageDequeueCount
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(QueueMessageDequeueCount)), 0);
            set => SetValue(nameof(QueueMessageDequeueCount), value);
        }


        /// <summary>
        /// Lease of the current receive.
        /// </summary>
        [DatabaseField]
        public virtual Guid QueueMessagePopReceipt
        {
            get => ValidationHelper.GetGuid(GetValue(nameof(QueueMessagePopReceipt)), Guid.Empty);
            set => SetValue(nameof(QueueMessagePopReceipt), value, Guid.Empty);
        }


        /// <summary>
        /// When the message was enqueued.
        /// </summary>
        [DatabaseField]
        public virtual DateTime QueueMessageCreatedWhen
        {
            get => ValidationHelper.GetDateTime(GetValue(nameof(QueueMessageCreatedWhen)), DateTimeHelper.ZERO_TIME);
            set => SetValue(nameof(QueueMessageCreatedWhen), value);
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
        /// Creates an empty instance of the <see cref="QueueMessageInfo"/> class.
        /// </summary>
        public QueueMessageInfo()
            : base(TYPEINFO)
        {
        }


        /// <summary>
        /// Creates a new instances of the <see cref="QueueMessageInfo"/> class from the given <see cref="DataRow"/>.
        /// </summary>
        /// <param name="dr">DataRow with the object data.</param>
        public QueueMessageInfo(DataRow dr)
            : base(TYPEINFO, dr)
        {
        }
    }
}