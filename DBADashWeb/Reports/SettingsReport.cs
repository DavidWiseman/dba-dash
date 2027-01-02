using DBADash.Reports;
using DBADashGUI.CustomReports;
using System.Data;
using System.Globalization;

namespace DBADashWeb.Reports;

/// <summary>
/// A tab of settings.  As in the Windows app there can be a row for each of what they are the settings of, with a column for each setting, to
/// compare them.  Or there can be a row for each setting.
/// </summary>
public abstract class SettingsReport : ReportBehaviour
{
    internal const string View = "@View";
    protected const string Show = "@Show";
    internal const string Pivot = "Pivot";
    internal const string List = "List";
    protected const string Changed = "Changed";
    protected const string All = "All";

    /// <summary>The colour of a value that has been changed: the lowest warning</summary>
    protected const int ChangedStatus = 6;

    /// <summary>The columns that say what the settings are of, which are the first ones when it is pivoted</summary>
    protected abstract IReadOnlyList<string> Owner { get; }

    /// <summary>The column that is different for each of them, as two can have the same name</summary>
    protected abstract string OwnerKey { get; }

    /// <summary>Is it for only one of them, so there is nothing to compare it to?</summary>
    protected abstract bool IsOne(ReportScope scope);

    /// <summary>Is the setting to be in the list?  Pivoted, the procedure decides: it has the ones that are to be shown for any of them</summary>
    protected abstract bool IsShown(ReportRequest request, DataRow setting);

    protected abstract SystemReportCell Cell(ReportRequest request, DataRow setting);

    public override IReadOnlySet<string> Options { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { View, Show };
    public override IReadOnlySet<string> Remembered => Options;

    /// <summary>There are many for each of them, and only a row for all of those when it is pivoted</summary>
    public override bool ReadsMore => true;

    internal static Picker ViewPicker(string usual, string description, string by = "setting") => new()
    {
        ParameterName = View, Name = "View", MenuBar = true, DefaultValue = usual, Description = description,
        PickerItems = new() { [Pivot] = $"Pivoted by {by}", [List] = "List" }
    };

    protected bool IsPivot(ReportRequest request, ReportScope scope) => (request.Values.GetValueOrDefault(View) as string ?? (IsOne(scope) ? List : Pivot)) == Pivot;

    /// <summary>Not for one that there is no default for</summary>
    protected static bool IsChanged(DataRow setting) => setting["IsDefault"] is false;

    public override ReportShape Arrange(ReportRequest request, ReportScope scope, DataTable table, ReportResultLayout layout) =>
        IsPivot(request, scope) ? PivotBySetting(request, table, layout) : ListOf(request, table);

    private ReportShape ListOf(ReportRequest request, DataTable table)
    {
        var shown = table.Rows.Cast<DataRow>().Where(r => IsShown(request, r)).ToList();
        var list = table.Clone();
        foreach (var row in shown.Take(ReportRunner.MaxRows)) list.ImportRow(row);
        if (shown.Count > ReportRunner.MaxRows || IsTruncated(table)) list.ExtendedProperties[ReportResult.TruncatedProperty] = true;
        return new ReportShape(list, list.Rows.Cast<DataRow>().ToDictionary(r => r, r => new Dictionary<string, SystemReportCell> { ["value"] = Cell(request, r) }));
    }

    private ReportShape PivotBySetting(ReportRequest request, DataTable table, ReportResultLayout layout)
    {
        var owners = table.Rows.Cast<DataRow>().GroupBy(r => r[OwnerKey]).Select(g => g.ToList()).ToList();
        // The last one doesn't have all of its settings if that is where reading stopped
        if (IsTruncated(table) && owners.Count > 1) owners.RemoveAt(owners.Count - 1);
        var isTruncated = IsTruncated(table) || owners.Count > ReportRunner.MaxRows;
        owners = owners.Take(ReportRunner.MaxRows).ToList();

        var pivot = new DataTable();
        foreach (var name in Owner) pivot.Columns.Add(name, typeof(string));
        var columns = new Dictionary<string, DataColumn>(StringComparer.OrdinalIgnoreCase);
        foreach (var setting in owners.SelectMany(o => o).GroupBy(r => (string)r["name"], StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            // They aren't numbers in the repository, but most are, and they should sort and filter as they do
            columns[setting.Key] = pivot.Columns.Add(setting.Key, setting.All(r => r["value"] is DBNull || Number(r["value"]) != null) ? typeof(long) : typeof(string));
            layout.Columns[setting.Key] = new ReportColumnLayout { Alias = setting.Key, FormatString = "0" };
        }

        var cells = new Dictionary<DataRow, Dictionary<string, SystemReportCell>>();
        foreach (var settings in owners)
        {
            var row = pivot.NewRow();
            foreach (var name in Owner) row[name] = settings[0][name];
            var of = new Dictionary<string, SystemReportCell>();
            foreach (var setting in settings)
            {
                var column = columns[(string)setting["name"]];
                row[column] = setting["value"] is DBNull ? DBNull.Value : column.DataType == typeof(long) ? Number(setting["value"])!.Value : Text(setting["value"]);
                of[column.ColumnName] = Cell(request, setting);
            }
            pivot.Rows.Add(row);
            cells[row] = of;
        }
        if (isTruncated) pivot.ExtendedProperties[ReportResult.TruncatedProperty] = true;
        return new ReportShape(pivot, cells, Pivot, Owner[^1]);
    }

    private static bool IsTruncated(DataTable table) => table.ExtendedProperties[ReportResult.TruncatedProperty] is true;

    /// <summary>Null if it isn't a whole number, or wouldn't look the same as one</summary>
    private static long? Number(object value) => Text(value) is var text && long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) && number.ToString(CultureInfo.InvariantCulture) == text ? number : null;

    protected static string Text(object value) => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
}
