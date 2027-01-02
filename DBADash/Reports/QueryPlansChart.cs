using DBADashGUI.Charts;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;

namespace DBADash.Reports
{
    /// <summary>
    /// The plans of a query over time, from Query Store: a point for each plan and group of time, larger the more it ran, and a star if the plan is
    /// forced.  As the chart in the Windows app.
    /// </summary>
    public static class QueryPlansChart
    {
        public const string DefaultMeasure = "avg_cpu_time_ms";

        private const string Time = "bucket_midpoint", Plan = "plan", Executions = "count_executions", Start = "bucket_start", End = "bucket_end", Forcing = "plan_forcing_type_desc";

        /// <summary>What there is to show, by column</summary>
        public static readonly IReadOnlyList<(string Column, string Name)> Measures = new[]
        {
            ("total_cpu_time_ms", "Total CPU (ms)"), (DefaultMeasure, "Avg CPU (ms)"), ("total_duration_ms", "Total Duration (ms)"), ("avg_duration_ms", "Avg Duration (ms)"), (Executions, "Execution Count"),
            ("max_memory_grant_kb", "Max Memory Grant (KB)"), ("total_physical_io_reads_kb", "Total Physical Reads (KB)"), ("avg_physical_io_reads_kb", "Avg Physical Reads (KB)")
        };

        private static readonly IReadOnlyList<ChartPointDetail> Details = new ChartPointDetail[]
        {
            new("Executions", Executions, "N0"), new("Avg CPU (ms)", "avg_cpu_time_ms", "N1"), new("Total CPU (ms)", "total_cpu_time_ms", "N0"), new("Avg Duration (ms)", "avg_duration_ms", "N1"), new("Total Duration (ms)", "total_duration_ms", "N0"),
            new("Avg Physical Reads (KB)", "avg_physical_io_reads_kb", "N1"), new("Total Physical Reads (KB)", "total_physical_io_reads_kb", "N0"), new("Max Memory Grant (KB)", "max_memory_grant_kb", "N0"),
            new("Aborts", "abort_count", "N0"), new("Exceptions", "exception_count", "N0"), new("Plan Forcing", Forcing, null), new("Start", Start, "yyyy-MM-dd HH:mm:ss"), new("End", End, "yyyy-MM-dd HH:mm:ss")
        };

        /// <summary>Adds what the chart is drawn from to what was read, and changes its dates to the time zone of the chart</summary>
        /// <param name="table">Query Store's top queries for one query, by date_bucket</param>
        /// <param name="toLocal">From UTC</param>
        public static DataTable Prepare(DataTable table, Func<DateTime, DateTime> toLocal)
        {
            table.Columns.Add(Time, typeof(DateTime));
            table.Columns.Add(Plan, typeof(string));
            foreach (var name in new[] { Start, End }) table.Columns[name]!.ReadOnly = false;
            foreach (DataRow row in table.Rows)
            {
                var (start, end) = ((DateTime)row[Start], (DateTime)row[End]);
                row[Time] = toLocal(start + (end - start) / 2);
                row[Start] = toLocal(start);
                row[End] = toLocal(end);
                row[Plan] = $"Plan {row["plan_id"]}{(IsForced(row) ? " (Forced)" : null)}";
            }
            // So a plan keeps its colour when the chart is refreshed.  They come in the order of how much they ran
            table.DefaultView.Sort = "plan_id, " + Start;
            return table.DefaultView.ToTable();
        }

        /// <param name="table">From <see cref="Prepare"/></param>
        /// <param name="from">The period, in the time zone of the chart</param>
        public static ReportChart Create(DataTable table, long queryID, string measure, DateTime from, DateTime to)
        {
            var (column, name) = Measures.FirstOrDefault(m => m.Column == measure);
            if (column == null) (column, name) = Measures.First(m => m.Column == DefaultMeasure);
            // A group of time can start before the period and end after it.  There is space at each end, so that a point there isn't cut off
            var times = table.Rows.Cast<DataRow>().Select(r => (DateTime)r[Time]).Append(from).Append(to).ToList();
            var (first, last) = (times.Min(), times.Max());
            var space = (last - first) / 40;
            return new ReportChart($"Query {queryID}: {name} by plan", table, new ChartConfiguration
            {
                XColumn = Time,
                MetricColumn = column,
                SeriesColumn = Plan,
                SizeColumn = Executions,
                GeometrySize = 30,
                ChartType = ChartTypes.Scatter,
                YAxisLabel = name,
                YAxisFormat = "#,##0.###",
                YAxisMin = 0,
                XAxisMin = first - space,
                XAxisMax = last + space,
                FixXAxisToRange = true,
                SeriesStyles = table.Rows.Cast<DataRow>().Where(IsForced).Select(r => (string)r[Plan]).Distinct().ToDictionary(p => p, _ => new ChartSeriesStyle { Marker = ChartMarkers.Star })
            }) { Details = Details };
        }

        private static bool IsForced(DataRow row) => row[Forcing] is string forcing && forcing != "NONE";
    }
}
