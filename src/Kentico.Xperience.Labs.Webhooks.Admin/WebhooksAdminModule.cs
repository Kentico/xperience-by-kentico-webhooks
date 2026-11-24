using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Labs.Webhooks.Admin;

[assembly: CMS.RegisterModule(typeof(WebhooksAdminModule))]

namespace Kentico.Xperience.Labs.Webhooks.Admin;

/// <summary>
/// Admin module: registers the client module with the React form components of the Webhooks (Labs) application.
/// </summary>
internal class WebhooksAdminModule : AdminModule
{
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
