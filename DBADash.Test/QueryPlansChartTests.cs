using DBADash.Reports;
using DBADashGUI.Charts;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Data;
using System.Linq;

namespace DBADash.Test
{
    /// <summary>The plans of a query over time, from what Query Store returns</summary>
    [TestClass]
    public class QueryPlansChartTests
    {
        private static readonly DateTime From = new(2026, 7, 1, 12, 0, 0);

        private static DataTable Plans()
        {
            var table = new DataTable();
            table.Columns.Add("plan_id", typeof(long));
            table.Columns.Add("plan_forcing_type_desc", typeof(string));
            table.Columns.Add("bucket_start", typeof(DateTime));
            table.Columns.Add("bucket_end", typeof(DateTime));
            foreach (var (name, _) in QueryPlansChart.Measures) table.Columns.Add(name, typeof(double));
            table.Columns.Add("abort_count", typeof(long));
            table.Columns.Add("exception_count", typeof(long));
            // Not in the order of the plans
            Add(2, "MANUAL", 20, 30, 500);
            Add(1, "NONE", 0, 10, 1000);
            Add(1, "NONE", 20, 20, 1);
            return table;

            void Add(long plan, string forcing, int minutes, double cpu, double executions)
            {
                var row = table.NewRow();
                foreach (var (name, _) in QueryPlansChart.Measures) row[name] = 0;
                (row["plan_id"], row["plan_forcing_type_desc"], row["bucket_start"], row["bucket_end"]) = (plan, forcing, From.AddMinutes(minutes), From.AddMinutes(minutes + 10));
                (row["avg_cpu_time_ms"], row["count_executions"], row["abort_count"], row["exception_count"]) = (cpu, executions, 0, 7);
                table.Rows.Add(row);
            }
        }

        private static ReportChart Chart(string measure = QueryPlansChart.DefaultMeasure) => QueryPlansChart.Create(QueryPlansChart.Prepare(Plans(), d => d.AddHours(1)), 42, measure, From.AddHours(1), From.AddHours(2));

        [TestMethod]
        public void Plans_AreSeriesInTheMiddleOfTheirTime()
        {
            var chart = Chart();
            var image = chart.Render(800, 320, withPoints: true, canOpen: _ => true);
            var points = image.Points;
            CollectionAssert.AreEqual(new[] { "Plan 1", "Plan 2 (Forced)" }, points.Names);
            CollectionAssert.AreEqual(new[] { "2026-07-01 13:05:00", "2026-07-01 13:25:00" }, points.Groups.Select(g => g.Label).ToList());
            Assert.AreEqual(2, points.Groups[1].Points.Count);

            // Each says what it is, and opens its own plan
            var forced = points.Groups[1].Points.Single(p => p.Series == 1);
            Assert.AreEqual(2L, image.Rows[forced.Id!.Value]["plan_id"]);
            string Detail(string name) => forced.Details[points.DetailNames.IndexOf(name)];
            Assert.AreEqual("500", Detail("Executions"));
            Assert.AreEqual("7", Detail("Exceptions"));
            Assert.AreEqual("MANUAL", Detail("Plan Forcing"));
            Assert.AreEqual("2026-07-01 13:20:00", Detail("Start"));
        }

        [TestMethod]
        public void Points_AreLargerTheMoreThePlanRan()
        {
            var image = Chart().Render(800, 320, withPoints: true);
            using var drawn = SkiaSharp.SKBitmap.Decode(image.Png);
            var (most, fewest) = (image.Points.Groups[0], image.Points.Groups[1]);
            Assert.IsTrue(IsDrawn(most, 10), "1000 executions");
            Assert.IsTrue(IsDrawn(fewest, 0), "1 execution");
            Assert.IsFalse(IsDrawn(fewest, 6), "1 execution");

            // Across and down from the middle, so it isn't one of the chart's lines.  The image is twice the size
            bool IsDrawn(ReportChartPointGroup at, int from)
            {
                var point = at.Points.Single(p => p.Series == 0);
                return drawn.GetPixel((int)((at.X + from) * 2), (int)((point.Top + Math.Min(from, 3)) * 2)) != SkiaSharp.SKColors.White;
            }
        }

        [TestMethod]
        public void PointAtTheEnd_IsAllThere()
        {
            var table = Plans();
            (table.Rows[0]["bucket_start"], table.Rows[0]["bucket_end"]) = (From.AddMinutes(59), From.AddMinutes(61));
            var points = QueryPlansChart.Create(QueryPlansChart.Prepare(table, d => d), 42, QueryPlansChart.DefaultMeasure, From, From.AddHours(1)).Render(800, 320, withPoints: true).Points;
            // Half of the largest point
            Assert.IsTrue(points.Groups.Max(g => g.X) <= 800 - 15, $"{points.Groups.Max(g => g.X)}");
        }

        [TestMethod]
        public void Measure_IsOneOfThoseThereAre()
        {
            StringAssert.Contains(Chart("count_executions").Title, "Execution Count");
            Assert.AreEqual(QueryPlansChart.DefaultMeasure, ((ChartConfiguration)Chart("x]").Config).MetricColumn);
        }

        [TestMethod]
        public void NoPlans_IsAnEmptyChart()
        {
            var table = Plans();
            table.Rows.Clear();
            Assert.IsFalse(QueryPlansChart.Create(QueryPlansChart.Prepare(table, d => d), 42, QueryPlansChart.DefaultMeasure, From, From.AddHours(1)).HasData);
        }
    }
}
