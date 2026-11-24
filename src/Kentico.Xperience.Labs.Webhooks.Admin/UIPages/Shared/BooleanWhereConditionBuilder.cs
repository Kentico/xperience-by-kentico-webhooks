using CMS.DataEngine;

using Kentico.Xperience.Admin.Base.Filters;

namespace Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Shared;

/// <summary>
/// Listing filter condition for a boolean column from a "true"/"false" drop-down value; any other value adds no condition.
/// </summary>
internal sealed class BooleanWhereConditionBuilder : IWhereConditionBuilder
{
    public Task<IWhereCondition> Build(string columnName, object value)
    {
        ArgumentException.ThrowIfNullOrEmpty(columnName);

        var condition = new WhereCondition();
        if (value is string text && bool.TryParse(text, out bool flag))
        {
            if (flag)
            {
                condition.WhereTrue(columnName);
            }
            else
            {
                condition.WhereFalse(columnName);
            }
        }

        return Task.FromResult<IWhereCondition>(condition);
    }
}
