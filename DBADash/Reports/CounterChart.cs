using DBADashGUI.Charts;
using System;
using System.Collections.Generic;
using System.Linq;

namespace DBADash.Reports
{
    /// <summary>The chart of a performance counter over time, from dbo.PerformanceCounter_Get</summary>
    public static class CounterChart
    {
        public const string TimeColumn = "SnapshotDate";

        /// <summary>What there is to show, by column</summary>
        public static readonly IReadOnlyList<(string Column, string Name, bool IsDefault)> Measures = new[]
        {
            ("Value_Avg", "Average", true),
            ("Value_Max", "Maximum", false),
            ("Value_Min", "Minimum", false)
        };

        /// <param name="measures">Those to show, by column.  At least one</param>
        /// <param name="from">The period, in the time zone of the chart's dates</param>
        public static ChartConfiguration GetConfig(IEnumerable<string> measures, DateTime from, DateTime to, int dateGroupingMinutes)
        {
            var columns = measures.ToHashSet();
            var shown = Measures.Where(m => columns.Contains(m.Column)).ToList();
            return PeriodChart.New(TimeColumn, from, to, dateGroupingMinutes) with
            {
                MetricColumns = shown.Select(m => m.Column).ToArray(),
                ChartType = ChartTypes.Line,
                LineSmoothness = 0,
                SeriesNames = shown.ToDictionary(m => m.Column, m => m.Name),
                SeriesStyles = shown.Select((m, i) => (m.Column, Style: ChartSeriesStyle.FromColor(ChartSeriesPalette.ColourAt(i)) with { ThemeMarkerFill = true })).ToDictionary(s => s.Column, s => s.Style),
                YAxisFormat = "#,##0.######",
                YAxisMin = 0
            };
        }
    }
}
