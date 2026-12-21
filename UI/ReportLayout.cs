namespace Workbench;

/// <summary>What the Layout dialog returns: the report's columns, in order, and the field rows are grouped by ("" for none).</summary>
public sealed record ReportLayout(List<ReportColumn> Columns, string Group);
