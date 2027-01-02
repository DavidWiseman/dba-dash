using DBADash.Reports;
using DBADashGUI.CustomReports;
using System.Data;
using System.Globalization;

namespace DBADashWeb.Reports;

/// <summary>The Trace Flags tab: a row for each instance with a column for each trace flag that is on for any of them, as in the Windows app, or a row for each that is on</summary>
public sealed class TraceFlagsReport : ReportBehaviour
{
    private const string Instance = "InstanceDisplayName";

    public static WebReport Report { get; } = new()
    {
        ReportName = "Trace Flags", SchemaName = "dbo", ProcedureName = "TraceFlags_Get", QualifiedProcedureName = "dbo.TraceFlags_Get",
        Behaviour = new TraceFlagsReport(),
        HideParametersButton = true,
        Params = TabReports.Parameters($"@InstanceIDs VARCHAR,@ShowHidden BIT,{SettingsReport.View} VARCHAR"),
        CustomReportResults = TabReports.Results("Trace Flags",
            TabReports.Column(Instance, "Instance"), TabReports.Column("TraceFlag", "Trace Flag", format: "0"), TabReports.Column("ValidFrom", "Since"))
    };

    // The list of what a picker has is kept by the picker, so there is one for each default
    private static readonly Picker[] ForOne = [ViewPicker(SettingsReport.List)];
    private static readonly Picker[] ForMany = [ViewPicker(SettingsReport.Pivot)];

    private static Picker ViewPicker(string usual) => SettingsReport.ViewPicker(usual, "A row for each instance with a column for each trace flag, or a row for each trace flag that is on", "trace flag");

    public override IReadOnlySet<string> Options { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { SettingsReport.View };
    public override IReadOnlySet<string> Remembered => Options;
    public override bool ReadsMore => true;

    public override IEnumerable<Picker> Pickers(CustomReport report, ReportScope scope) => scope.InstanceID != null ? ForOne : ForMany;

    private static bool IsPivot(ReportRequest request, ReportScope scope) =>
        (request.Values.GetValueOrDefault(SettingsReport.View) as string ?? (scope.InstanceID != null ? SettingsReport.List : SettingsReport.Pivot)) == SettingsReport.Pivot;

    public override string? Note(ReportRequest request, ReportScope scope, int rows) => rows == 0 || !IsPivot(request, scope) ? null
        : "Y: the trace flag is on, with the date it was first seen if it wasn't on from the start.";

    public override ReportShape Arrange(ReportRequest request, ReportScope scope, DataTable table, ReportResultLayout layout)
    {
        var rows = table.Rows.Cast<DataRow>().ToList();
        var isTruncated = table.ExtendedProperties[ReportResult.TruncatedProperty] is true;
        if (!IsPivot(request, scope))
        {
            // An instance that has none has a row without a trace flag, which is only for the pivot
            rows = rows.Where(IsOn).ToList();
            var list = table.Clone();
            foreach (var row in rows.Take(ReportRunner.MaxRows))
            {
                list.ImportRow(row);
                if (Since(row) == null) list.Rows[^1]["ValidFrom"] = DBNull.Value;
            }
            if (isTruncated || rows.Count > ReportRunner.MaxRows) list.ExtendedProperties[ReportResult.TruncatedProperty] = true;
            return new ReportShape(list, new Dictionary<DataRow, Dictionary<string, SystemReportCell>>());
        }

        var instances = rows.GroupBy(r => (string)r["ConnectionID"]).Select(g => g.ToList()).ToList();
        // The last one doesn't have all of its trace flags if that is where reading stopped
        if (isTruncated && instances.Count > 1) instances.RemoveAt(instances.Count - 1);
        isTruncated |= instances.Count > ReportRunner.MaxRows;

        var pivot = new DataTable();
        pivot.Columns.Add(Instance, typeof(string));
        foreach (var flag in instances.SelectMany(i => i).Where(IsOn).Select(r => (short)r["TraceFlag"]).Distinct().Order())
        {
            pivot.Columns.Add(Name(flag), typeof(string));
            layout.Columns[Name(flag)] = new ReportColumnLayout { Alias = Name(flag) };
        }
        var cells = new Dictionary<DataRow, Dictionary<string, SystemReportCell>>();
        foreach (var flags in instances.Take(ReportRunner.MaxRows))
        {
            // There is a row without a trace flag for an instance that has none
            var row = pivot.Rows.Add(flags[0][Instance]);
            cells[row] = [];
            foreach (var flag in flags.Where(IsOn))
            {
                var name = Name((short)flag["TraceFlag"]);
                DateTime? since = Since(flag) is { } utc ? TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), scope.Zone) : null;
                row[name] = since == null ? "Y" : $"Y ({since.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)})";
                cells[row][name] = new SystemReportCell(null, Tip: since == null ? "On since before DBA Dash first collected it" : $"First seen {since.Value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}");
            }
        }
        if (isTruncated) pivot.ExtendedProperties[ReportResult.TruncatedProperty] = true;
        return new ReportShape(pivot, cells, SettingsReport.Pivot, Instance);
    }

    private static string Name(short flag) => "T" + flag.ToString(CultureInfo.InvariantCulture);

    private static bool IsOn(DataRow row) => row["TraceFlag"] is not DBNull;

    /// <summary>When it was first seen, in UTC.  The first time they are collected there is no telling, and they have a date of 1900</summary>
    private static DateTime? Since(DataRow row) => row["ValidFrom"] is DateTime from && from > new DateTime(1900, 1, 1) ? from : null;
}
