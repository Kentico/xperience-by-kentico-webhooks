using System;
using System.Data;

using CMS;
using CMS.DataEngine;
using CMS.Helpers;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;

[assembly: RegisterObjectType(typeof(ChangeHistoryInfo), ChangeHistoryInfo.OBJECT_TYPE)]

namespace Kentico.Xperience.Labs.Webhooks.Admin.Data
{
    /// <summary>
    /// Data container class for <see cref="ChangeHistoryInfo"/>.
    /// </summary>
    public partial class ChangeHistoryInfo : AbstractInfo<ChangeHistoryInfo, IInfoProvider<ChangeHistoryInfo>>, IInfoWithId, IInfoWithGuid
    {
        /// <summary>
        /// Object type.
        /// </summary>
        public const string OBJECT_TYPE = "kenticolabswebhooks.changehistory";


        /// <summary>
        /// Type information.
        /// </summary>
        public static readonly ObjectTypeInfo TYPEINFO = new ObjectTypeInfo(typeof(IInfoProvider<ChangeHistoryInfo>), OBJECT_TYPE, "KenticoLabsWebhooks.ChangeHistory", "ChangeHistoryID", null, "ChangeHistoryGUID", null, null, null, null, null)
        {
            TouchCacheDependencies = true,
        };


        /// <summary>
        /// Change history ID.
        /// </summary>
        [DatabaseField]
        public virtual int ChangeHistoryID
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(ChangeHistoryID)), 0);
            set => SetValue(nameof(ChangeHistoryID), value);
        }


        /// <summary>
        /// Change history GUID.
        /// </summary>
        [DatabaseField]
        public virtual Guid ChangeHistoryGUID
        {
            get => ValidationHelper.GetGuid(GetValue(nameof(ChangeHistoryGUID)), Guid.Empty);
            set => SetValue(nameof(ChangeHistoryGUID), value);
        }


        /// <summary>
        /// WebhookKind name.
        /// </summary>
        [DatabaseField]
        public virtual string ChangeHistoryWebhookType
        {
            get => ValidationHelper.GetString(GetValue(nameof(ChangeHistoryWebhookType)), String.Empty);
            set => SetValue(nameof(ChangeHistoryWebhookType), value);
        }


        /// <summary>
        /// Webhook ID.
        /// </summary>
        [DatabaseField]
        public virtual int ChangeHistoryWebhookID
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(ChangeHistoryWebhookID)), 0);
            set => SetValue(nameof(ChangeHistoryWebhookID), value);
        }


        /// <summary>
        /// Webhook GUID.
        /// </summary>
        [DatabaseField]
        public virtual Guid ChangeHistoryWebhookGUID
        {
            get => ValidationHelper.GetGuid(GetValue(nameof(ChangeHistoryWebhookGUID)), Guid.Empty);
            set => SetValue(nameof(ChangeHistoryWebhookGUID), value);
        }


        /// <summary>
        /// Webhook display name at the time of the change.
        /// </summary>
        [DatabaseField]
        public virtual string ChangeHistoryWebhookName
        {
            get => ValidationHelper.GetString(GetValue(nameof(ChangeHistoryWebhookName)), String.Empty);
            set => SetValue(nameof(ChangeHistoryWebhookName), value);
        }


        /// <summary>
        /// User who made the change. 0 for system or API changes.
        /// </summary>
        [DatabaseField]
        public virtual int ChangeHistoryUserID
        {
            get => ValidationHelper.GetInteger(GetValue(nameof(ChangeHistoryUserID)), 0);
            set => SetValue(nameof(ChangeHistoryUserID), value, 0);
        }


        /// <summary>
        /// User name, or system.
        /// </summary>
        [DatabaseField]
        public virtual string ChangeHistoryUserName
        {
            get => ValidationHelper.GetString(GetValue(nameof(ChangeHistoryUserName)), String.Empty);
            set => SetValue(nameof(ChangeHistoryUserName), value);
        }


        /// <summary>
        /// WebhookChangeAction name.
        /// </summary>
        [DatabaseField]
        public virtual string ChangeHistoryAction
        {
            get => ValidationHelper.GetString(GetValue(nameof(ChangeHistoryAction)), String.Empty);
            set => SetValue(nameof(ChangeHistoryAction), value);
        }


        /// <summary>
        /// Field changes, JSON (secret values removed).
        /// </summary>
        [DatabaseField]
        public virtual string ChangeHistoryChangesJson
        {
            get => ValidationHelper.GetString(GetValue(nameof(ChangeHistoryChangesJson)), String.Empty);
            set => SetValue(nameof(ChangeHistoryChangesJson), value, String.Empty);
        }


        /// <summary>
        /// When the change happened.
        /// </summary>
        [DatabaseField]
        public virtual DateTime ChangeHistoryCreatedWhen
        {
            get => ValidationHelper.GetDateTime(GetValue(nameof(ChangeHistoryCreatedWhen)), DateTimeHelper.ZERO_TIME);
            set => SetValue(nameof(ChangeHistoryCreatedWhen), value);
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
        /// Creates an empty instance of the <see cref="ChangeHistoryInfo"/> class.
        /// </summary>
        public ChangeHistoryInfo()
            : base(TYPEINFO)
        {
        }


        /// <summary>
        /// Creates a new instances of the <see cref="ChangeHistoryInfo"/> class from the given <see cref="DataRow"/>.
        /// </summary>
        /// <param name="dr">DataRow with the object data.</param>
        public ChangeHistoryInfo(DataRow dr)
            : base(TYPEINFO, dr)
        {
        }
    }
}