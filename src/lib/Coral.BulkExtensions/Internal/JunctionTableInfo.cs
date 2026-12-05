namespace Coral.BulkExtensions.Internal;

internal record JunctionTableInfo(
    string TableName,
    string? Schema,
    string LeftColumnName,
    string RightColumnName,
    Type LeftType,
    Type RightType,
    // Column name of every property on the join entity, for extra values such as an order
    IReadOnlyDictionary<string, string> ColumnNames);
