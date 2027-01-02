using DBADash.PerformanceInsights;
using DBADash.Reports;
using DBADashGUI.CustomReports;
using Microsoft.Data.SqlClient;
using System.Data;

namespace DBADashWeb.Reports;

/// <summary>The Waits tab: a row for each type of wait, under a chart of all of them over time</summary>
public sealed class WaitsReport : ChosenChartReport
{
    private const string ChartWait = "@ChartWaitType";
    private const string Measures = "@Measures";

    public static WebReport Report { get; } = new()
    {
        ReportName = "Waits", SchemaName = "dbo", ProcedureName = "WaitsSummary_Get", QualifiedProcedureName = "dbo.WaitsSummary_Get",
        Behaviour = new WaitsReport(),
        HideParametersButton = true,
        PointLinks = [new ChosenPointLink("WaitType", "IsCriticalWait")],
        Params = TabReports.Parameters($"@InstanceID INT,@FromDate DATETIME2,@ToDate DATETIME2,{Compare} VARCHAR,{Measures} VARCHAR,{BaselineLine} VARCHAR,{ChartWait} NVARCHAR"),
        Pickers =
        [
            BaselinePicker("waits"),
            BaselineLinePicker,
            new Picker
            {
                ParameterName = Measures, Name = "Measures", MenuBar = true, MultiSelect = true, DefaultValue = string.Join(",", WaitsChart.Measures.Where(m => m.IsDefault).Select(m => m.Column)),
                PickerItems = WaitsChart.Measures.ToDictionary(m => (object)m.Column, m => m.Name)
            }
        ],
        CustomReportResults = TabReports.Results("Waits",
            TabReports.Column("WaitType", "Wait Type", new ChosenChartLink("WaitType")),
            TabReports.Column("TotalWaitSec", "Total Wait (sec)", format: "N3"), TabReports.Column("SignalWaitSec", "Signal Wait (sec)", format: "N3"), TabReports.Column("SignalWaitPct", "Signal Wait %", format: "P1"),
            TabReports.Column(WaitsBaseline.WaitTime, "Wait (ms/sec)", format: "N2"), BaselineColumn(WaitsBaseline.ComparePrefix + WaitsBaseline.WaitTime, "Baseline Wait (ms/sec)", "N2"), Diff(WaitsBaseline.WaitTime, "Diff Wait (%)"),
            TabReports.Column("WaitTimeMsPerCorePerSec", "Wait (ms/sec/core)", format: "N2"), TabReports.Column("WaitingTasksCount", "Waiting Tasks"),
            TabReports.Column(WaitsBaseline.AvgWait, "Avg Wait (ms)", format: "N3"), BaselineColumn(WaitsBaseline.ComparePrefix + WaitsBaseline.AvgWait, "Baseline Avg Wait (ms)", "N3"), Diff(WaitsBaseline.AvgWait, "Diff Avg Wait (%)"),
            TabReports.Column("Help", "Help", new WaitHelpLink()), TabReports.Column("Description"),
            TabReports.Hidden("SampleDurationSec"), TabReports.Hidden("CriticalWait"), TabReports.Hidden("scheduler_count"))
    };

    private static (string, ColumnMetadata) Diff(string measure, string alias)
    {
        var name = WaitsBaseline.DiffPrefix + measure;
        return (name, new ColumnMetadata { Alias = alias, FormatString = "P2", Highlighting = new CellHighlightingRuleSet(name) { Rules = ObjectExecutionReport.DiffRules() } });
    }

    public override IReadOnlySet<string> Options { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Compare, Measures, BaselineLine, ChartWait };
    public override IReadOnlySet<string> ChartOptions { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Measures, BaselineLine, ChartWait };
    protected override string ChosenParameter => ChartWait;
    protected override string NameColumn => "WaitType";
    protected override string? FromChart(string? name) => WaitsChart.GetWaitType(name);
    protected override void AddBaseline(DataTable table, IReadOnlyList<DataTable> periods) => WaitsBaseline.Add(table, periods);

    /// <summary>The chart of all of them has only the one measure</summary>
    public override bool Offers(ReportRequest request, ReportScope scope, string parameter) => parameter == Measures ? Chosen(request) != null : base.Offers(request, scope, parameter);

    public override async Task<List<ReportChart>> LoadChartsAsync(PerformanceReportCharts.RunProcedure run, ReportRequest request, ReportScope scope, IReadOnlyList<DataRow> rows)
    {
        if (scope.InstanceID == null) return [];
        var group = Math.Max(1, scope.DateGroupingMinutes());
        var windows = Windows(request, scope);
        // The one chosen is first, as in the Windows app: under the other it could be out of view
        return [.. await Task.WhenAll(Chosen(request) is { } wait ? [OneAsync(wait), AllAsync()] : new[] { AllAsync() })];

        async Task<ReportChart> AllAsync()
        {
            var loading = LoadPeriodAsync((scope.FromUtc, scope.ToUtc));
            var totals = await Task.WhenAll(windows.Select(w => LoadPeriodAsync(w, new SqlParameter("@TotalOnly", true))));
            var table = await loading;
            var config = WaitsChart.GetConfig(First(table, WaitsChart.TimeColumn, scope), Local(scope.ToUtc, scope), group);
            return new ReportChart("Waits (ms/sec)", table, config, WaitsChart.GetTotalBaseline(config, totals, IsAverage(request)));
        }

        async Task<ReportChart> OneAsync(string wait)
        {
            var periods = await Task.WhenAll(windows.Prepend((From: scope.FromUtc, To: scope.ToUtc)).Select(w => LoadPeriodAsync(w, new SqlParameter("@WaitType", wait))));
            var config = WaitsChart.GetWaitConfig(Shown(request), First(periods[0], WaitsChart.TimeColumn, scope), Local(scope.ToUtc, scope), group);
            return new ReportChart(wait, periods[0], config, PeriodChart.GetBaseline(config, periods[1..], IsAverage(request)));
        }

        Task<DataTable> LoadPeriodAsync((DateTime From, DateTime To) period, params SqlParameter[] what) =>
            LoadAsync(run, scope, "dbo.Waits_Get", WaitsChart.TimeColumn, group, period, [new SqlParameter("@DateGroupingMin", group), .. what]);
    }

    private static IEnumerable<string> Shown(ReportRequest request)
    {
        var chosen = (request.Values.GetValueOrDefault(Measures) as string ?? string.Empty).Split(',').ToHashSet(StringComparer.OrdinalIgnoreCase);
        var shown = WaitsChart.Measures.Where(m => chosen.Contains(m.Column)).ToList();
        return (shown.Count > 0 ? shown : WaitsChart.Measures.Where(m => m.IsDefault)).Select(m => m.Column);
    }
}

/// <summary>Opens a page about the row's wait</summary>
public sealed class WaitHelpLink : LinkColumnInfo;
