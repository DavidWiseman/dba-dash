using DBADash.PerformanceInsights;
using DBADash.Reports;
using DBADashGUI.CustomReports;
using Microsoft.Data.SqlClient;
using System.Data;

namespace DBADashWeb.Reports;

/// <summary>
/// A tab with a row for each of something, such as a type of wait, under a chart of all of them over time.  Choosing one adds a chart of it, and
/// there is a baseline to compare the rows and the charts to.
/// </summary>
public abstract class ChosenChartReport : ReportBehaviour
{
    protected const string Compare = "@Baseline";
    protected const string BaselineLine = "@BaselineLine";
    private const string Average = "Average";

    /// <summary>The parameter with the one that is chosen</summary>
    protected abstract string ChosenParameter { get; }

    /// <summary>The column with its name, in the rows and in the chart of all of them</summary>
    protected abstract string NameColumn { get; }

    /// <summary>The name from what it is called in the chart of all of them.  Null for the rest added together</summary>
    protected virtual string? FromChart(string? name) => name;

    protected static Picker BaselinePicker(string what) => new() { ParameterName = Compare, Name = "Baseline", Description = $"What to compare the {what} and the charts to", MenuBar = true, DefaultValue = BaselinePeriods.None, PickerItems = BaselinePeriods.Options.ToDictionary(o => (object)o.Key, o => o.Text) };

    protected static Picker BaselineLinePicker => new() { ParameterName = BaselineLine, Name = "Baseline line", MenuBar = true, DefaultValue = "Time", PickerItems = new() { ["Time"] = "Over time", [Average] = "Average" } };

    protected static (string, ColumnMetadata) BaselineColumn(string name, string alias, string format) =>
        (name, new ColumnMetadata { Alias = alias, FormatString = format, Highlighting = ObjectExecutionReport.BaselineHighlighting(name) });

    public override IReadOnlySet<string> Remembered => Options;

    public override bool Offers(ReportRequest request, ReportScope scope, string parameter) => parameter != BaselineLine || Key(request) != BaselinePeriods.None;

    private static string Key(ReportRequest request) => request.Values.GetValueOrDefault(Compare) as string ?? BaselinePeriods.None;

    protected string? Chosen(ReportRequest request) => request.Values.GetValueOrDefault(ChosenParameter) as string;

    protected static bool IsAverage(ReportRequest request) => request.Values.GetValueOrDefault(BaselineLine) as string == Average;

    protected static List<(DateTime From, DateTime To)> Windows(ReportRequest request, ReportScope scope) => BaselinePeriods.Windows(Key(request), scope.FromUtc, scope.ToUtc, scope.Zone);

    /// <summary>Adds what the rows are compared to</summary>
    /// <param name="periods">The procedure's result for each of the periods</param>
    protected virtual void AddBaseline(DataTable table, IReadOnlyList<DataTable> periods)
    {
    }

    public override async Task CompleteAsync(PerformanceReportCharts.RunProcedure run, ReportRequest request, ReportScope scope, DataTable table)
    {
        var windows = Windows(request, scope);
        if (windows.Count == 0) return;
        AddBaseline(table, await Task.WhenAll(windows.Select(w => run(request.Report.QualifiedProcedureName, ReportParameters.Get(request, scope with { FromUtc = w.From, ToUtc = w.To })))));
    }

    public override string? Note(ReportRequest request, ReportScope scope, int rows) => ObjectExecutionReport.DescribeBaseline(Key(request), scope);

    public override bool IsCurrent(ReportRequest request, DataRow row) => Chosen(request) is { } chosen && chosen.Equals(row[NameColumn]);

    /// <summary>It can be for one that isn't in the list, as there was none of it on this instance or at this time</summary>
    public override ReportRequest? WithoutChart(ReportRun run) => Chosen(run.Request) == null ? null : run.Request.Without(ChosenParameter);

    /// <summary>What clicking a row opens: the same list with a chart of it, or without one if it is there already</summary>
    internal static ReportRequest? ForRow(ReportRun run, DataRow row) =>
        Of(run) is not { } report ? null : report.IsCurrent(run.Request, row) ? report.WithoutChart(run) : run.Request.With(report.ChosenParameter, (string)row[report.NameColumn]);

    /// <summary>What clicking one in the chart of all of them opens.  Null if its chart is there already, or for the rest added together</summary>
    internal static ReportRequest? ForPoint(ReportRun run, DataRow row) =>
        Of(run) is { } report && report.FromChart(row[report.NameColumn] as string) is { } name && name != report.Chosen(run.Request) ? run.Request.With(report.ChosenParameter, name) : null;

    private static ChosenChartReport? Of(ReportRun run) => (run.Request.Report as WebReport)?.Behaviour as ChosenChartReport;

    /// <summary>Runs a chart's procedure for a period</summary>
    /// <param name="timeColumn">The time of each group, which is changed to the time zone, and to that of the period viewed for one it is compared to</param>
    protected static async Task<DataTable> LoadAsync(PerformanceReportCharts.RunProcedure run, ReportScope scope, string procedure, string timeColumn, int group, (DateTime From, DateTime To) period, params SqlParameter[] parameters)
    {
        var table = await run(procedure,
        [
            new SqlParameter("@InstanceID", scope.InstanceID), new SqlParameter("@FromDate", SqlDbType.DateTime2) { Value = period.From }, new SqlParameter("@ToDate", SqlDbType.DateTime2) { Value = period.To }, .. parameters
        ]);
        PeriodChart.LineUp(table, timeColumn, scope.FromUtc - period.From, group, date => Local(date, scope));
        return table;
    }

    /// <inheritdoc cref="PeriodChart.First"/>
    protected static DateTime First(DataTable table, string timeColumn, ReportScope scope) => PeriodChart.First(table, timeColumn, Local(scope.FromUtc, scope));

    protected static DateTime Local(DateTime utc, ReportScope scope) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), scope.Zone);
}

/// <summary>Shows a chart of the row above the list, or takes it away if it is there</summary>
public sealed class ChosenChartLink(string nameColumn) : LinkColumnInfo
{
    public string NameColumn => nameColumn;
}

/// <summary>Shows a chart of what a point of the chart of all of them is of</summary>
/// <param name="columns">That the chart of all of them has, and no other</param>
public sealed class ChosenPointLink(params string[] columns) : LinkColumnInfo
{
    public IReadOnlyList<string> Columns => columns;
}
