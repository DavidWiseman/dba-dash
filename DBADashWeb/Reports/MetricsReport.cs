using DBADash.Reports;
using DBADashGUI;
using DBADashGUI.Charts;
using DBADashGUI.CustomReports;
using DBADashGUI.Performance;
using DBADashWeb.Data;
using Microsoft.Data.SqlClient;
using Newtonsoft.Json;
using System.Data;

namespace DBADashWeb.Reports;

/// <summary>A saved view that is open, of the person's own or for everyone</summary>
public sealed record ViewName(string Name, bool IsGlobal);

/// <summary>
/// The Metrics tab: an instance's performance counters, under the charts that were added of them and of other metrics.  The charts are what the
/// Windows app saves with a view, so its views open here and the other way round.
/// </summary>
public sealed class MetricsReport : ReportBehaviour
{
    /// <summary>As in the Windows app</summary>
    public const int MaxCharts = 10;

    private const string ChartList = "@Charts";
    private const string OpenView = "@View";
    private const string ShowList = "@ShowList";
    private const string CollectionMetrics = "@ShowCollectionMetrics";
    private const string FullName = "FullName";
    private const string AddTo = "AddToChart";

    public static WebReport Report { get; } = new()
    {
        ReportName = "Metrics", SchemaName = "dbo", ProcedureName = "PerformanceCounterSummary_Get", QualifiedProcedureName = "dbo.PerformanceCounterSummary_Get",
        Behaviour = new MetricsReport(),
        Params = TabReports.Parameters($"@InstanceID INT,@FromDate DATETIME2,@ToDate DATETIME2,@Search NVARCHAR,{CollectionMetrics} BIT"),
        PointLinks = [new BlockingLink(), new ObjectPointLink()],
        Pickers =
        [
            new Picker
            {
                ParameterName = CollectionMetrics, Name = "Collection metrics", Description = "Counters of how DBA Dash's own collections ran", MenuBar = true, DefaultValue = false,
                PickerItems = new() { [false] = "Hidden", [true] = "Shown" }
            }
        ],
        CustomReportResults = TabReports.Results("Metrics", [.. TabReports.CounterColumns(new MetricLink(false), TabReports.Column(AddTo, "Add to chart", new MetricLink(true))), TabReports.Hidden(FullName)])
    };

    // None of them are parameters of the procedure
    public override IReadOnlySet<string> ChartOptions { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ChartList, OpenView, ShowList };
    public override IReadOnlySet<string> Options => ChartOptions;
    public override IReadOnlySet<string> Remembered { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ChartList, OpenView, ShowList, CollectionMetrics };

    #region What is chosen

    public static IReadOnlyList<IMetric> Charts(ReportRequest request) => request.Values.GetValueOrDefault(ChartList) as IReadOnlyList<IMetric> ?? [];

    /// <summary>The view that is open, until something in it is changed</summary>
    public static ViewName? View(ReportRequest request) => request.Values.GetValueOrDefault(OpenView) as ViewName;

    /// <summary>The list is always there without any charts, as there would be nothing else</summary>
    public static bool ShowsList(ReportRequest request) => Charts(request).Count == 0 || request.Values.GetValueOrDefault(ShowList) is not false;

    public static ReportRequest WithList(ReportRequest request, bool show) => (show ? request.Without(ShowList) : request.With(ShowList, false)).Without(OpenView);

    private static ReportRequest WithCharts(ReportRequest request, List<IMetric> charts) => request.With(ChartList, charts.AsReadOnly()).Without(OpenView);

    /// <summary>Null if there are as many as there can be</summary>
    public static ReportRequest? Add(ReportRequest request, IMetric chart) => Charts(request).Count >= MaxCharts ? null : WithCharts(request, [.. Charts(request), chart]);

    public static ReportRequest Remove(ReportRequest request, int chart) => WithCharts(request, [.. Charts(request).Where((_, i) => i != chart)]);

    public static ReportRequest Replace(ReportRequest request, int chart, IMetric with) => WithCharts(request, [.. Charts(request).Select((c, i) => i == chart ? with : c)]);

    public static ReportRequest MoveUp(ReportRequest request, int chart)
    {
        var charts = Charts(request).ToList();
        if (chart > 0 && chart < charts.Count) charts.Reverse(chart - 1, 2);
        return WithCharts(request, charts);
    }

    public const string TooMany = "There can be up to 10 charts.  Close one to add another, or use Add to chart to have more than one counter in a chart.";

    /// <summary>The same charts, now that they are saved as a view or no longer are</summary>
    public static ReportRequest Saved(ReportRequest request, ViewName? name) => name == null ? request.Without(OpenView) : request.With(OpenView, name);

    /// <summary>What there is to save</summary>
    public static MetricsView ToView(ReportRequest request) => new() { Metrics = [.. Charts(request)], ShowGrid = ShowsList(request) };

    /// <summary>Opens a view.  Without one, it is the list with no charts</summary>
    public static ReportRequest Open(ReportRequest request, ViewName? name, MetricsView? view)
    {
        request = WithCharts(request, view?.Metrics ?? []).Without(ShowList);
        if (view?.ShowGrid == false) request = request.With(ShowList, false);
        return name == null ? request : request.With(OpenView, name);
    }

    /// <summary>Opens a saved view.  It is still the one that is open if it can't be read, so that it can be deleted</summary>
    public static (ReportRequest Request, string? Note) Open(ReportRequest request, SavedView view)
    {
        var name = new ViewName(view.Name, view.IsGlobal);
        try
        {
            return (Open(request, name, MetricsView.Deserialize(view.Json)), null);
        }
        catch (JsonException)
        {
            return (Open(request, name, null), $"The view {view.Name} couldn't be opened.  It has something in it that this version of the web app doesn't know about, or it is damaged.");
        }
    }

    /// <summary>The person's own default view, or the one for everyone</summary>
    public override async Task<(ReportRequest Request, string? Note)?> StartAsync(Repository repository, ReportRequest request, CancellationToken token)
    {
        if (request.Values.ContainsKey(ChartList)) return null;
        var (views, _) = await repository.GetSavedViewsAsync(ViewTypes.Metric, token);
        return views.Where(v => v.Name.Equals(SavedView.DefaultName, StringComparison.OrdinalIgnoreCase)).OrderBy(v => v.IsGlobal).FirstOrDefault() is { } view ? Open(request, view) : (Open(request, null, null), null);
    }

    #endregion What is chosen

    #region The list

    public override Task CompleteAsync(PerformanceReportCharts.RunProcedure run, ReportRequest request, ReportScope scope, DataTable table)
    {
        CountersReport.AddFullName(table);
        return Task.CompletedTask;
    }

    public override bool ShowsRows(ReportRequest request) => ShowsList(request);

    public override bool IsCurrent(ReportRequest request, DataRow row) => Charts(request).OfType<PerformanceCounterMetric>().Any(c => Has(c, (string)row[FullName]));

    private static bool Has(PerformanceCounterMetric chart, string counter) => chart.Counters.Any(c => Is(c, counter));

    private static bool Is(Counter counter, string name) => name.Equals(counter.FullName, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// What clicking a row opens: a chart of the counter, or the last counter chart with it added.  If it is there already it is taken away.
    /// Null if there are as many charts as there can be
    /// </summary>
    internal static ReportRequest? ForRow(ReportRequest request, DataRow row, bool toLast)
    {
        var name = (string)row[FullName];
        var counter = new Counter { ObjectName = row["object_name"] as string, CounterName = row["counter_name"] as string, InstanceName = row["instance_name"] as string, Avg = true };
        var charts = Charts(request);
        if (toLast && charts.LastOrDefault(c => c is PerformanceCounterMetric) is PerformanceCounterMetric last)
        {
            var at = charts.ToList().LastIndexOf(last);
            if (last.Counters.Count == 1 && Has(last, name)) return Remove(request, at);
            var changed = MetricsView.Copy(last);
            if (changed.Counters.RemoveAll(c => Is(c, name)) == 0) changed.Counters.Add(counter);
            return Replace(request, at, changed);
        }
        for (var i = 0; i < charts.Count; i++)
        {
            if (charts[i] is PerformanceCounterMetric { Counters.Count: 1 } only && Has(only, name)) return Remove(request, i);
        }
        return Add(request, new PerformanceCounterMetric { Counters = [counter] });
    }

    #endregion The list

    #region The charts

    /// <summary>Each has the number of what it is of.  One that hasn't changed isn't loaded again</summary>
    public override async Task<List<ReportChart>> LoadChartsAsync(PerformanceReportCharts.RunProcedure run, ReportRequest request, ReportScope scope, IReadOnlyList<DataRow> rows, ReportRun? shown)
    {
        if (scope.InstanceID is not { } instanceID) return [];
        // The list doesn't have those that are left out of it or that weren't searched for.  Read once, for all of the charts that need it
        var listed = new Lazy<Dictionary<string, int>>(() => Find(rows));
        var all = new Lazy<Task<Dictionary<string, int>>>(FindAllAsync);
        var charts = new MetricCharts(run, async names => names.All(listed.Value.ContainsKey) ? listed.Value : await all.Value, instanceID, scope.InstanceDatabaseID, scope.FromUtc, scope.ToUtc, scope.Zone);
        var before = shown == null ? [] : Charts(shown.Request).ToList();
        var loaded = await Task.WhenAll(Charts(request).Select(async (metric, i) =>
        {
            var was = before.FindIndex(b => ReferenceEquals(b, metric));
            var of = was < 0 ? [] : shown!.Charts.Where(c => c.Owner == was).ToList();
            if (of.Count == 0 || of.Any(c => c.Error != null)) of = await GetAsync(metric);
            return of.Select(c => c with { Owner = i });
        }));
        return loaded.SelectMany(c => c).ToList();

        // Each has at least one, as that is where it is closed or set up.  The others are shown if it can't be loaded
        async Task<List<ReportChart>> GetAsync(IMetric metric)
        {
            if (metric is PerformanceCounterMetric { Counters.Count: 0 }) return [Empty(metric) with { Message = "There are no counters in this chart." }];
            try
            {
                var of = await charts.GetAsync(metric);
                return of.Count > 0 ? of : [Empty(metric) with { Message = "No metrics are chosen for this chart.  Choose some in its settings.  The table that the Windows app can show isn't available here." }];
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or SessionEndedException or Security.InstanceAccessException))
            {
                return [Empty(metric) with { Error = ex }];
            }
        }

        async Task<Dictionary<string, int>> FindAllAsync()
        {
            var table = await run("dbo.PerformanceCounterSummary_Get",
            [
                new SqlParameter("@InstanceID", instanceID), new SqlParameter("@FromDate", SqlDbType.DateTime2) { Value = scope.FromUtc }, new SqlParameter("@ToDate", SqlDbType.DateTime2) { Value = scope.ToUtc },
                new SqlParameter("@IncludeCurrentValue", false)
            ]);
            CountersReport.AddFullName(table);
            return Find(table.Rows.Cast<DataRow>());
        }

        static Dictionary<string, int> Find(IEnumerable<DataRow> rows)
        {
            var found = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows) found.TryAdd((string)row[FullName], (int)row["CounterID"]);
            return found;
        }
    }

    private static ReportChart Empty(IMetric metric) => new(metric switch
    {
        PerformanceCounterMetric counters => counters.GetTitle() is { Length: > 0 } title ? title : "Counters", // The title is where its buttons are
        ResourceGovernorResourcePoolMetric => "Resource Pools",
        ResourceGovernorWorkloadGroupsMetric => "Workload Groups",
        ObjectExecutionMetric { Source: ObjectExecutionMetric.ExecutionStatsSources.Queries } => "Query Stats",
        ObjectExecutionMetric => "Object Execution",
        _ => metric.MetricType.ToString()
    }, new DataTable(), new ChartConfiguration { XColumn = "Time" });

    /// <summary>The baselines of the charts that are also on Performance</summary>
    public override Task<ReportExtras> GetExtrasAsync(Repository repository, ReportRequest request, ReportScope scope, ILogger log, CancellationToken token) =>
        Charts(request).Any(c => c is CPUMetric or WaitMetric or IOMetric or BlockingMetric) ? InsightCards.BaselinesAsync(repository, scope, log, token) : base.GetExtrasAsync(repository, request, scope, log, token);

    /// <summary>What can be added besides a counter, as the Windows app adds them</summary>
    public static readonly IReadOnlyList<(string Name, Func<IMetric> Create)> Others =
    [
        ("CPU", () => new CPUMetric()),
        ("IO", () => new IOMetric()),
        ("Waits", () => new WaitMetric()),
        ("Object Execution", () => new ObjectExecutionMetric()),
        ("Blocking", () => new BlockingMetric()),
        ("Resource Governor - Resource Pools", () => new ResourceGovernorResourcePoolMetric { ShowTable = false, MetricsToDisplay = [ResourceGovernorResourcePoolMetric.DefaultMetrics[0]] }),
        ("Resource Governor - Workload Groups", () => new ResourceGovernorWorkloadGroupsMetric { ShowTable = false, MetricsToDisplay = [ResourceGovernorWorkloadGroupsMetric.DefaultMetrics[0]] })
    ];

    #endregion The charts
}

/// <summary>Adds a chart of a counter, or adds it to the last one</summary>
public sealed class MetricLink(bool toLast) : LinkColumnInfo
{
    public static readonly string[] Columns = ["CounterID", "FullName", "object_name", "counter_name", "instance_name"];

    public bool ToLast => toLast;
}
