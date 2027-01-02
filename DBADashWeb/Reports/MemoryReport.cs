using DBADash.PerformanceInsights;
using DBADash.Reports;
using DBADashGUI.CustomReports;
using Microsoft.Data.SqlClient;
using System.Data;

namespace DBADashWeb.Reports;

/// <summary>The Memory tab: a row for each memory clerk, under a chart of all of them over time</summary>
public sealed class MemoryReport : ChosenChartReport
{
    private const string ChartClerk = "@ChartClerk";
    private const string Measure = "@Measure";
    private const string Aggregate = "@Aggregate";

    public static WebReport Report { get; } = new()
    {
        ReportName = "Memory Usage", SchemaName = "dbo", ProcedureName = "MemoryUsage_Get", QualifiedProcedureName = "dbo.MemoryUsage_Get",
        Behaviour = new MemoryReport(),
        HideParametersButton = true,
        OnlyDescribed = true, // The others are there to be chosen
        PointLinks = [new ChosenPointLink(MemoryChart.ClerkColumn)],
        Params = TabReports.Parameters($"@InstanceID INT,@FromDate DATETIME2,@ToDate DATETIME2,{Compare} VARCHAR,{BaselineLine} VARCHAR,{Measure} VARCHAR,{Aggregate} VARCHAR,{ChartClerk} NVARCHAR"),
        Pickers =
        [
            BaselinePicker("memory clerks"),
            BaselineLinePicker,
            new Picker { ParameterName = Measure, Name = "Measure", Description = "What the charts are of", MenuBar = true, DefaultValue = MemoryChart.Pages, PickerItems = MemoryChart.Measures.ToDictionary(m => (object)m.Column, m => m.Name) },
            new Picker { ParameterName = Aggregate, Name = "Show", Description = "How the charts put together the snapshots of each time.  The most or least that each clerk had can be at different times, so only the averages add up to what there was in total", MenuBar = true, DefaultValue = MemoryChart.Aggregates[0].Key, PickerItems = MemoryChart.Aggregates.ToDictionary(a => (object)a.Key, a => a.Name) }
        ],
        CustomReportResults = TabReports.Results("Memory Usage",
            TabReports.Column(MemoryChart.ClerkColumn, "Memory Clerk", new ChosenChartLink(MemoryChart.ClerkColumn)),
            TabReports.Column(MemoryChart.Pages, "Pages (KB)"), TabReports.Column("Pct", "Pages %", format: "P1"),
            TabReports.Column(MemoryBaseline.AvgPages, "Avg Pages (KB)"), BaselineColumn(MemoryBaseline.ComparePrefix + MemoryBaseline.AvgPages, "Baseline Avg Pages (KB)", "N0"),
            BaselineColumn(MemoryBaseline.DiffPrefix + MemoryBaseline.AvgPages, "Diff Avg Pages (%)", "P1"), // Not in red or green, as more isn't worse
            TabReports.Column("max_pages_kb", "Max Pages (KB)"), TabReports.Column("min_pages_kb", "Min Pages (KB)"),
            TabReports.Column("virtual_memory_committed_kb", "Virtual Memory Committed (KB)"), TabReports.Column("awe_allocated_kb", "AWE Allocated (KB)"),
            TabReports.Column("shared_memory_reserved_kb", "Shared Memory Reserved (KB)"), TabReports.Column("shared_memory_committed_kb", "Shared Memory Committed (KB)"),
            TabReports.Column("SnapshotDate", "Snapshot Date"), TabReports.Column("MemoryClerkDescription", "Description"))
    };

    public override IReadOnlySet<string> Options { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Compare, BaselineLine, Measure, Aggregate, ChartClerk };
    public override IReadOnlySet<string> ChartOptions { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { BaselineLine, Measure, Aggregate, ChartClerk };
    protected override string ChosenParameter => ChartClerk;
    protected override string NameColumn => MemoryChart.ClerkColumn;
    protected override string? FromChart(string? name) => name == MemoryChart.Other ? null : name;
    protected override void AddBaseline(DataTable table, IReadOnlyList<DataTable> periods) => MemoryBaseline.Add(table, periods);

    public override async Task<List<ReportChart>> LoadChartsAsync(PerformanceReportCharts.RunProcedure run, ReportRequest request, ReportScope scope, IReadOnlyList<DataRow> rows)
    {
        if (scope.InstanceID == null) return [];
        var group = Math.Max(1, scope.DateGroupingMinutes());
        var windows = Windows(request, scope);
        var measure = MemoryChart.Measures.Select(m => m.Column).FirstOrDefault(m => m == request.Values.GetValueOrDefault(Measure) as string) ?? MemoryChart.Pages;
        var aggregate = MemoryChart.Aggregates.FirstOrDefault(a => a.Key == request.Values.GetValueOrDefault(Aggregate) as string, MemoryChart.Aggregates[0]);
        var clerk = Chosen(request);
        // The clerk chosen can be one of those that aren't among the largest
        var largest = LoadPeriodAsync((scope.FromUtc, scope.ToUtc), 10);
        var all = clerk == null ? null : LoadPeriodAsync((scope.FromUtc, scope.ToUtc), int.MaxValue);
        var periods = await Task.WhenAll(windows.Select(w => LoadPeriodAsync(w, int.MaxValue)));
        var table = await largest;
        var (from, to) = (First(table, MemoryChart.TimeColumn, scope), Local(scope.ToUtc, scope));

        var stacked = MemoryChart.GetConfig(measure, from, to, group);
        List<ReportChart> charts = [new ReportChart($"{MemoryChart.NameOf(measure)} ({aggregate.Name.ToLowerInvariant()} KB)", table, stacked, MemoryChart.GetTotalBaseline(stacked, periods, IsAverage(request)))];
        if (all != null)
        {
            var config = MemoryChart.GetClerkConfig(measure, from, to, group);
            charts.Insert(0, new ReportChart(clerk, MemoryChart.GetClerk(await all, measure, clerk), config, PeriodChart.GetBaseline(config, periods.Select(p => MemoryChart.GetClerk(p, measure, clerk)).ToList(), IsAverage(request))));
        }
        return charts;

        Task<DataTable> LoadPeriodAsync((DateTime From, DateTime To) period, int top) => LoadAsync(run, scope, "dbo.MemoryClerkUsageStacked_Get", MemoryChart.TimeColumn, group, period,
            new SqlParameter("@Mins", group), new SqlParameter("@Agg", aggregate.Key), new SqlParameter("@Measure", measure), new SqlParameter("@Top", top));
    }
}
