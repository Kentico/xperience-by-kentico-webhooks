using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Admin.Base.Forms;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages.FormComponents;

[assembly: RegisterFormComponent(CopyableTextComponent.IDENTIFIER, typeof(CopyableTextComponent), "Copyable text")]

namespace Kentico.Xperience.Labs.Webhooks.Admin.UIPages.FormComponents;

/// <summary>
/// Read-only text with a copy button (for example the endpoint URL of an incoming webhook). Its value is not submitted.
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false)]
internal sealed class CopyableTextComponentAttribute : FormComponentAttribute
{
}

internal sealed class CopyableTextClientProperties : FormComponentClientProperties<string>
{
}

[ComponentAttribute(typeof(CopyableTextComponentAttribute))]
internal sealed class CopyableTextComponent : FormComponent<FormComponentProperties, CopyableTextClientProperties, string>
{
    public const string IDENTIFIER = "Kentico.Xperience.Labs.Webhooks.CopyableText";

    public override string ClientComponentName => "@kentico/xperience-labs-webhooks-admin/CopyableText";
}
