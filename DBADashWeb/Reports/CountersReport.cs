using DBADash.PerformanceInsights;
using DBADash.Reports;
using DBADashGUI.CustomReports;
using DBADashGUI.Performance;
using Microsoft.Data.SqlClient;
using System.Data;

namespace DBADashWeb.Reports;

/// <summary>Some of an instance's performance counters, with a chart of the one that is chosen</summary>
/// <param name="counters">The procedure that returns their IDs</param>
public sealed class CountersReport(string counters) : ChosenChartReport
{
    private const string ChartCounter = "@ChartCounter";
    private const string Measures = "@Measures";
    private const string FullName = "FullName";

    /// <summary>The counters to do with memory, for the Memory tab</summary>
    public static WebReport Memory { get; } = new()
    {
        ReportName = "Memory Counters", SchemaName = "dbo", ProcedureName = "PerformanceCounterSummary_Get", QualifiedProcedureName = "dbo.PerformanceCounterSummary_Get",
        Behaviour = new CountersReport("dbo.MemoryCounters_Get"),
        HideParametersButton = true,
        Params = TabReports.Parameters($"@InstanceID INT,@FromDate DATETIME2,@ToDate DATETIME2,{Compare} VARCHAR,{BaselineLine} VARCHAR,{Measures} VARCHAR,{ChartCounter} NVARCHAR"),
        Pickers =
        [
            BaselinePicker("chart"),
            BaselineLinePicker,
            new Picker
            {
                ParameterName = Measures, Name = "Show", MenuBar = true, MultiSelect = true, DefaultValue = string.Join(",", CounterChart.Measures.Where(m => m.IsDefault).Select(m => m.Column)),
                PickerItems = CounterChart.Measures.ToDictionary(m => (object)m.Column, m => m.Name)
            }
        ],
        CustomReportResults = TabReports.Results("Memory Counters", [.. TabReports.CounterColumns(new ChosenChartLink(FullName)), TabReports.Hidden(FullName)])
    };

    // The baseline is only for the chart, as on the Metrics tab in the Windows app
    public override IReadOnlySet<string> Options { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Compare, BaselineLine, Measures, ChartCounter };
    public override IReadOnlySet<string> ChartOptions => Options;
    protected override string ChosenParameter => ChartCounter;
    protected override string NameColumn => FullName;

    public override async Task AddParametersAsync(PerformanceReportCharts.RunProcedure run, List<SqlParameter> parameters, ReportRequest request, ReportScope scope)
    {
        var ids = await run(counters, [new SqlParameter("@InstanceID", scope.InstanceID)]);
        // With none of them it is empty rather than left out, which would be all of the instance's counters
        parameters.Add(new SqlParameter("@Counters", string.Join(",", ids.Rows.Cast<DataRow>().Select(r => r["CounterID"]))));
    }

    public override Task CompleteAsync(PerformanceReportCharts.RunProcedure run, ReportRequest request, ReportScope scope, DataTable table)
    {
        AddFullName(table);
        return Task.CompletedTask;
    }

    /// <summary>Adds the whole of each counter's name, which is how charts have them</summary>
    internal static void AddFullName(DataTable table)
    {
        table.Columns.Add(FullName, typeof(string));
        foreach (DataRow row in table.Rows)
        {
            row[FullName] = new BaseCounter { ObjectName = row["object_name"] as string, CounterName = row["counter_name"] as string, InstanceName = row["instance_name"] as string }.FullName;
        }
    }

    /// <summary>There is nothing to say about the baseline without a chart</summary>
    public override string? Note(ReportRequest request, ReportScope scope, int rows) => Chosen(request) == null ? null : base.Note(request, scope, rows);

    public override async Task<List<ReportChart>> LoadChartsAsync(PerformanceReportCharts.RunProcedure run, ReportRequest request, ReportScope scope, IReadOnlyList<DataRow> rows)
    {
        if (scope.InstanceID == null || Chosen(request) is not { } counter) return [];
        var group = Math.Max(1, scope.DateGroupingMinutes());
        // One chosen on another instance can be one that isn't collected on this one
        var id = rows.FirstOrDefault(r => counter.Equals(r[FullName]))?["CounterID"] as int? ?? 0;
        var periods = await Task.WhenAll(Windows(request, scope).Prepend((From: scope.FromUtc, To: scope.ToUtc)).Select(w =>
            LoadAsync(run, scope, "dbo.PerformanceCounter_Get", CounterChart.TimeColumn, group, w, new SqlParameter("@CounterID", id), new SqlParameter("@DateGroupingMin", group))));
        var config = CounterChart.GetConfig(Shown(request), First(periods[0], CounterChart.TimeColumn, scope), Local(scope.ToUtc, scope), group);
        return [new ReportChart(counter, periods[0], config, PeriodChart.GetBaseline(config, periods[1..], IsAverage(request)))];
    }

    private static IEnumerable<string> Shown(ReportRequest request)
    {
        var chosen = (request.Values.GetValueOrDefault(Measures) as string ?? string.Empty).Split(',').ToHashSet(StringComparer.OrdinalIgnoreCase);
        var shown = CounterChart.Measures.Where(m => chosen.Contains(m.Column)).ToList();
        return (shown.Count > 0 ? shown : CounterChart.Measures.Where(m => m.IsDefault)).Select(m => m.Column);
    }
}
