using DBADash.PerformanceInsights;
using DBADashGUI.Charts;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;

namespace DBADash.Reports
{
    /// <summary>The charts of an instance's memory over time, from dbo.MemoryClerkUsageStacked_Get: all of the memory clerks, and one of them</summary>
    public static class MemoryChart
    {
        public const string TimeColumn = "SnapshotDate";
        public const string ClerkColumn = "MemoryClerkType";
        /// <summary>The procedure's name for the clerks that aren't among the largest</summary>
        public const string Other = "{Other}";
        public const string Pages = "pages_kb";

        /// <summary>What there is to show, by column</summary>
        public static readonly IReadOnlyList<(string Column, string Name)> Measures = new[]
        {
            (Pages, "Pages"),
            ("virtual_memory_committed_kb", "Virtual Memory Committed"),
            ("awe_allocated_kb", "AWE Allocated"),
            ("shared_memory_reserved_kb", "Shared Memory Reserved"),
            ("shared_memory_committed_kb", "Shared Memory Committed")
        };

        /// <summary>How the snapshots of each time are put together, by what the procedure calls it</summary>
        public static readonly IReadOnlyList<(string Key, string Name)> Aggregates = new[] { ("AVG", "Average"), ("MAX", "Maximum"), ("MIN", "Minimum") };

        /// <summary>All of the clerks, stacked</summary>
        /// <param name="from">The period, in the time zone of the chart's dates</param>
        public static ChartConfiguration GetConfig(string measure, DateTime from, DateTime to, int dateGroupingMinutes) => PeriodChart.New(TimeColumn, from, to, dateGroupingMinutes) with
        {
            MetricColumn = measure,
            SeriesColumn = ClerkColumn,
            ChartType = ChartTypes.StackedColumn,
            YAxisLabel = "KB",
            YAxisFormat = "N0",
            YAxisMin = 0
        };

        /// <summary>One clerk</summary>
        /// <param name="from">The period, in the time zone of the chart's dates</param>
        public static ChartConfiguration GetClerkConfig(string measure, DateTime from, DateTime to, int dateGroupingMinutes) => PeriodChart.New(TimeColumn, from, to, dateGroupingMinutes) with
        {
            MetricColumns = new[] { measure },
            ChartType = ChartTypes.Line,
            LineSmoothness = 0, // A clerk can come and go, which a curve would go past
            SeriesNames = new Dictionary<string, string> { { measure, NameOf(measure) + " (KB)" } },
            SeriesStyles = new Dictionary<string, ChartSeriesStyle> { { measure, ChartSeriesStyle.FromColor(ChartSeriesPalette.ColourAt(0)) with { ThemeMarkerFill = true } } },
            YAxisLabel = "KB",
            YAxisFormat = "N0",
            YAxisMin = 0
        };

        public static string NameOf(string measure) => Measures.First(m => m.Column == measure).Name;

        /// <summary>
        /// One clerk at each time that there is anything for.  A clerk isn't collected while it has less than 1 MB, so it is zero where it isn't
        /// there, rather than a line from before to after.
        /// </summary>
        public static DataTable GetClerk(DataTable clerks, string measure, string clerk) => Sum(clerks, measure, r => (string)r[ClerkColumn] == clerk);

        /// <summary>What all of the clerks come to at each time</summary>
        public static DataTable GetTotal(DataTable clerks, string measure) => Sum(clerks, measure, _ => true);

        private static DataTable Sum(DataTable clerks, string measure, Func<DataRow, bool> include)
        {
            var result = new DataTable();
            result.Columns.Add(TimeColumn, typeof(DateTime));
            result.Columns.Add(measure, typeof(double));
            foreach (var time in clerks.Rows.Cast<DataRow>().GroupBy(r => (DateTime)r[TimeColumn]).OrderBy(g => g.Key))
            {
                result.Rows.Add(time.Key, time.Where(r => include(r) && r[measure] != DBNull.Value).Sum(r => Convert.ToDouble(r[measure])));
            }
            return result;
        }

        /// <summary>The periods compared to, as a line over the chart of all of the clerks at what they came to</summary>
        /// <param name="periods">The procedure's result for each period, with the dates moved to line up with the period viewed</param>
        /// <param name="average">Draw a straight line at the average instead</param>
        public static List<ChartOverlayData> GetTotalBaseline(ChartConfiguration config, IReadOnlyList<DataTable> periods, bool average) =>
            PeriodChart.GetTotalBaseline(config, config.MetricColumn, periods.Select(p => GetTotal(p, config.MetricColumn)).ToList(), average);
    }
}
