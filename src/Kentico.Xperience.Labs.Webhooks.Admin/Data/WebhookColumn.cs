namespace Kentico.Xperience.Labs.Webhooks.Admin.Data;

/// <summary>
/// A column the installer creates on a module class.
/// </summary>
/// <param name="Name">Column name.</param>
/// <param name="DataType"><c>CMS.DataEngine.FieldDataType</c> value.</param>
/// <param name="Size">Text size; 0 for other types.</param>
/// <param name="Required">Whether the column is NOT NULL.</param>
/// <param name="DefaultValue">Database default value, or <see langword="null"/>.</param>
/// <param name="Description">Field description; the code generator writes it as the property's doc comment.</param>
internal sealed record WebhookColumn(string Name, string DataType, int Size, bool Required, string? DefaultValue, string Description);
