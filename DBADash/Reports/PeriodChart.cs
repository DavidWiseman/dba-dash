using DBADash.PerformanceInsights;
using DBADashGUI.Charts;
using DBADashSharedGUI;
using LiveChartsCore.Measure;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;

namespace DBADash.Reports
{
    /// <summary>What the charts of a tab that has one of everything over time, and one of what is chosen in it, have in common</summary>
    public static class PeriodChart
    {
        /// <param name="from">The period, in the time zone of the chart's dates</param>
        /// <param name="dateGroupingMinutes">Zero for each snapshot</param>
        public static ChartConfiguration New(string xColumn, DateTime from, DateTime to, int dateGroupingMinutes) => new()
        {
            XColumn = xColumn,
            LegendPosition = LegendPosition.Bottom,
            XAxisMin = from,
            XAxisMax = to,
            FixXAxisToRange = true,
            GeometrySize = 0,
            DateUnit = dateGroupingMinutes > 0 ? TimeSpan.FromMinutes(dateGroupingMinutes) : null
        };

        /// <summary>
        /// The periods compared to, as dashed lines over a line chart.  One line has its baseline in grey: in its own colour it can't be seen where
        /// there is little change, as the line is over it.  With more than one, they have to be told apart.
        /// </summary>
        /// <param name="periods">With the dates moved to line up with the period viewed</param>
        /// <param name="average">Draw a straight line at the average instead</param>
        public static List<ChartOverlayData> GetBaseline(ChartConfiguration config, IReadOnlyList<DataTable> periods, bool average) => ChartBaseline.GetOverlays(
            config.MetricColumns.Length == 1 ? config with { SeriesStyles = new Dictionary<string, ChartSeriesStyle> { { config.MetricColumns[0], ChartSeriesStyle.FromColor(DashColors.Gray6) } } } : config, periods, average);

        /// <summary>Where a chart starts.  A group of dates has the time that it starts, which can be before the period</summary>
        public static DateTime First(DataTable table, string column, DateTime from) => table.Rows.Cast<DataRow>().Select(r => (DateTime)r[column]).Append(from).Min();

        /// <summary>
        /// Moves the dates of a period so that it lines up with the one viewed, in whole groups: they can be part of a group apart, which would put
        /// its points between those of the period viewed
        /// </summary>
        /// <param name="column">The dates, in UTC</param>
        /// <param name="by">How long the period is before the one viewed.  Zero for that one</param>
        /// <param name="toLocal">Changes a date to the time zone of the chart</param>
        public static void LineUp(DataTable table, string column, TimeSpan by, int dateGroupingMinutes, Func<DateTime, DateTime> toLocal)
        {
            var size = TimeSpan.FromMinutes(dateGroupingMinutes).Ticks;
            var shift = TimeSpan.FromTicks((long)Math.Round((double)by.Ticks / size) * size);
            var date = table.Columns[column]!;
            date.ReadOnly = false;
            foreach (DataRow row in table.Rows) row[date] = toLocal((DateTime)row[date] + shift);
        }

        /// <summary>The periods compared to, as a line over a stacked chart at what it came to</summary>
        /// <param name="column">The total, in each of the periods</param>
        /// <param name="periods">With the dates moved to line up with the period viewed</param>
        /// <param name="average">Draw a straight line at the average instead</param>
        public static List<ChartOverlayData> GetTotalBaseline(ChartConfiguration config, string column, IReadOnlyList<DataTable> periods, bool average) => ChartBaseline.GetOverlays(config with
        {
            MetricColumn = null,
            SeriesColumn = null,
            MetricColumns = new[] { column },
            SeriesNames = new Dictionary<string, string> { { column, "Total" } },
            SeriesStyles = new Dictionary<string, ChartSeriesStyle> { { column, ChartSeriesStyle.FromColor(DashColors.Gray4) } }
        }, periods, average);
    }
}
