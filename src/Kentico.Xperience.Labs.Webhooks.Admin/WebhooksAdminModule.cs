using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Labs.Webhooks.Admin;

[assembly: CMS.RegisterModule(typeof(WebhooksAdminModule))]

// Adds a new application category
[assembly: UICategory(WebhooksAdminModule.CUSTOM_CATEGORY, "Webhooks", Icons.CustomElement, 100)]

namespace Kentico.Xperience.Labs.Webhooks.Admin;

internal class WebhooksAdminModule : AdminModule
{
    public const string CUSTOM_CATEGORY = "Kentico.Xperience.Labs.Webhooks.Admin.Category";

    public WebhooksAdminModule()
        : base("Kentico.Xperience.Labs.Webhooks.Admin")
    {
    }

    protected override void OnInit()
    {
        base.OnInit();

        // Makes the module accessible to the admin UI
        // Must match AdminOrgName/ProjectName in the .csproj and orgName/projectName in Client/webpack.config.js
        RegisterClientModule("kentico", "xperience-labs-webhooks-admin");
    }
}
