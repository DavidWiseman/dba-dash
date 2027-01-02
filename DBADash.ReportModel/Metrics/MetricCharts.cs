using DBADash.PerformanceInsights;
using DBADashGUI;
using DBADashGUI.Charts;
using DBADashGUI.Performance;
using Microsoft.Data.SqlClient;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;

namespace DBADash.Reports
{
    /// <summary>The charts of an instance's metrics, drawn as the Windows app's Metrics tab has them, from what is saved with a view</summary>
    /// <param name="findCounters">Finds the IDs of counters by their full name.  Any that the instance doesn't have are left out</param>
    public sealed class MetricCharts(PerformanceReportCharts.RunProcedure run, MetricCharts.FindCounters findCounters, int instanceID, int? databaseID, DateTime fromUtc, DateTime toUtc, TimeZoneInfo timeZone)
    {
        public delegate Task<IReadOnlyDictionary<string, int>> FindCounters(IReadOnlyCollection<string> names);

        private const string TimeColumn = "SnapshotDate";

        /// <summary>A point for each snapshot is only worth drawing while there is space between them</summary>
        private const int MaxPointsShown = 500;

        private readonly PerformanceReportCharts performance = new(run, instanceID, databaseID, fromUtc, toUtc, timeZone);

        /// <summary>Resource governor has a chart for each of its figures.  The rest have one</summary>
        public async Task<List<ReportChart>> GetAsync(IMetric metric) => metric switch
        {
            PerformanceCounterMetric counters => [await GetCountersAsync(counters)],
            CPUMetric cpu => [await performance.GetCPUAsync(cpu.AggregateType == IMetric.AggregateTypes.Max)],
            WaitMetric waits => [await performance.GetWaitsAsync(waits.WaitType, waits.CriticalWaitsOnly)],
            IOMetric io => [await performance.GetIOAsync(io.Drive)],
            BlockingMetric blocking => [await performance.GetBlockingAsync(blocking.LockWaits, blocking.BlockingSnapshots, blocking.Deadlocks, blocking.DeadlockCountsFromCounter)],
            ObjectExecutionMetric { Source: ObjectExecutionMetric.ExecutionStatsSources.Queries } queries => [await performance.GetQueryStatsAsync(queries.QueryMeasure, queries.TopRows, queries.IncludeOther)],
            ObjectExecutionMetric objects => [await performance.GetExecutionStatsAsync(objects.Measure, objects.TopRows, objects.IncludeOther)],
            ResourceGovernorResourcePoolMetric pools => await performance.GetResourceGovernorAsync(true, pools.MetricsToDisplay, pools.ChartType),
            ResourceGovernorWorkloadGroupsMetric groups => await performance.GetResourceGovernorAsync(false, groups.MetricsToDisplay, groups.ChartType),
            _ => throw new NotSupportedException($"There is no chart of {metric.MetricType}.")
        };

        private sealed record Series(string Column, string Name, int CounterID, string Value);

        private async Task<ReportChart> GetCountersAsync(PerformanceCounterMetric metric)
        {
            var counters = metric.Counters ?? [];
            var ids = counters.Count == 0 ? new Dictionary<string, int>() : await findCounters(counters.Select(c => c.FullName).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
            var series = counters.Where(c => ids.ContainsKey(c.FullName))
                .SelectMany(c => metric.GetAggregates(c).Select(a => (c.FullName, ID: ids[c.FullName], Aggregate: a)))
                .DistinctBy(s => (s.ID, s.Aggregate))
                .Select((s, i) => new Series($"Series{i}", counters.Count == 1 ? s.Aggregate : $"{s.FullName} - {s.Aggregate}", s.ID, "Value_" + s.Aggregate)).ToList();

            // At least a minute, as two snapshots of different counters or days aren't at the same second
            var group = Math.Max(1, ChartDateGroups.GetGrouping((int)(toUtc - fromUtc).TotalMinutes, 200));
            var windows = series.Count == 0 ? [] : BaselinePeriods.Windows(metric.CompareSelection, fromUtc, toUtc, timeZone).Prepend((From: fromUtc, To: toUtc));
            var periods = await Task.WhenAll(windows.Select(w => LoadAsync(series, w, group)));
            var table = periods.Length > 0 ? periods[0] : NewTable(series);

            var type = metric.ChartType == ChartTypes.Pie ? ChartTypes.Line : metric.ChartType;
            var points = table.Rows.Count * series.Count;
            var config = PeriodChart.New(TimeColumn, PeriodChart.First(table, TimeColumn, Local(fromUtc)), Local(toUtc), group) with
            {
                MetricColumns = series.Select(s => s.Column).ToArray(),
                SeriesNames = series.ToDictionary(s => s.Column, s => s.Name),
                SeriesStyles = series.Select((s, i) => (s.Column, Style: ChartSeriesStyle.FromColor(ChartSeriesPalette.ColourAt(i)) with { TranslucentFill = true, ThemeMarkerFill = true })).ToDictionary(s => s.Column, s => s.Style),
                ChartType = type,
                LineFill = metric.LineFill,
                LineSmoothness = metric.SmoothLines ? null : 0, // Null is the usual for the type of chart
                GeometrySize = type == ChartTypes.Scatter ? points > MaxPointsShown ? 4 : ChartConfiguration.DefaultGeometrySize
                    : metric.ShowPoints && points <= MaxPointsShown ? ChartConfiguration.DefaultGeometrySize : 0,
                YAxisFormat = "#,##0.######"
            };
            var overlays = table.Rows.Count == 0 ? null : PeriodChart.GetBaseline(config, periods[1..], metric.CompareAverage);
            var (min, max) = GetYAxis(metric, type, table, config.MetricColumns, overlays);
            return new ReportChart(metric.GetTitle(), table, config with { YAxisMin = min, YAxisMax = max }, overlays);
        }

        private static DataTable NewTable(IEnumerable<Series> series)
        {
            var table = new DataTable();
            table.Columns.Add(TimeColumn, typeof(DateTime));
            foreach (var s in series) table.Columns.Add(s.Column, typeof(double));
            return table;
        }

        /// <summary>A row for each time with a column for each series, at the times of the period viewed</summary>
        private async Task<DataTable> LoadAsync(IReadOnlyCollection<Series> series, (DateTime From, DateTime To) period, int group)
        {
            var ids = new DataTable();
            ids.Columns.Add("ID", typeof(int));
            foreach (var id in series.Select(s => s.CounterID).Distinct()) ids.Rows.Add(id);
            var found = await run("dbo.PerformanceCounter_Get", new[]
            {
                new SqlParameter("@InstanceID", instanceID), new SqlParameter("@CounterIDs", SqlDbType.Structured) { TypeName = "dbo.IDs", Value = ids },
                new SqlParameter("@FromDate", SqlDbType.DateTime2) { Value = period.From }, new SqlParameter("@ToDate", SqlDbType.DateTime2) { Value = period.To }, new SqlParameter("@DateGroupingMin", group)
            });
            var table = NewTable(series);
            var ofCounter = series.ToLookup(s => s.CounterID);
            foreach (var time in found.Rows.Cast<DataRow>().GroupBy(r => (DateTime)r[TimeColumn]).OrderBy(g => g.Key))
            {
                var row = table.NewRow();
                row[TimeColumn] = time.Key;
                foreach (var from in time)
                {
                    foreach (var s in ofCounter[(int)from["CounterID"]]) row[s.Column] = from[s.Value] is DBNull ? DBNull.Value : Convert.ToDouble(from[s.Value]);
                }
                table.Rows.Add(row);
            }
            PeriodChart.LineUp(table, TimeColumn, fromUtc - period.From, group, Local);
            return table;
        }

        /// <summary>From zero, or the lowest if that is below it, to a little over the highest.  Either can be fixed by the chart</summary>
        private static (double Min, double Max) GetYAxis(PerformanceCounterMetric metric, ChartTypes type, DataTable table, string[] columns, IEnumerable<ChartOverlayData> overlays)
        {
            static IEnumerable<double> Values(DataRow row, IEnumerable<string> of) => of.Where(c => row[c] != DBNull.Value).Select(c => (double)row[c]);
            var rows = table.Rows.Cast<DataRow>();
            // What is stacked is as high as what it comes to.  Those below zero are stacked the other way
            var values = type is ChartTypes.StackedArea or ChartTypes.StackedColumn
                ? rows.SelectMany(r => new[] { Values(r, columns).Where(v => v > 0).Sum(), Values(r, columns).Where(v => v < 0).Sum() })
                : rows.SelectMany(r => Values(r, columns));
            var all = values.Concat((overlays ?? []).SelectMany(o => o.Table.Rows.Cast<DataRow>().SelectMany(r => Values(r, o.Overlay.MetricColumns)))).Append(0).ToList();
            var (min, max) = (all.Min(), all.Max());
            if (min == 0 && max == 0) max = 1;
            min = metric.YAxisMin ?? min;
            max = metric.YAxisMax ?? max * 1.1;
            // One that is fixed can be past the other
            return (min, max > min ? max : min + (min == 0 ? 1 : Math.Abs(min) * 0.1));
        }

        private DateTime Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), timeZone);
    }
}
