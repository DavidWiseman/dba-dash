using DBADash.PerformanceInsights;
using DBADash.Reports;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Data;
using System.Linq;

namespace DBADash.Test
{
    /// <summary>What the Memory tab of the web app compares memory clerks to, and its charts</summary>
    [TestClass]
    public class MemoryBaselineTests
    {
        private static readonly DateTime From = new(2026, 7, 1, 12, 0, 0);

        private static DataTable Summary(params (string Clerk, long Pages, long Avg)[] rows)
        {
            var table = new DataTable();
            foreach (var (name, type) in new[] { ("MemoryClerkType", typeof(string)), ("MemoryClerkDescription", typeof(string)), ("pages_kb", typeof(long)), ("avg_pages_kb", typeof(long)), ("max_pages_kb", typeof(long)), ("awe_allocated_kb", typeof(long)), ("Pct", typeof(decimal)), ("SnapshotDate", typeof(DateTime)) })
            {
                table.Columns.Add(name, type);
            }
            foreach (var (clerk, pages, avg) in rows) table.Rows.Add(clerk, "About " + clerk, pages, avg, pages, 7L, 0.5m, From);
            return table;
        }

        private static DataRow Row(DataTable table, string clerk) => table.Rows.Cast<DataRow>().Single(r => (string)r["MemoryClerkType"] == clerk);

        [TestMethod]
        public void Baseline_IsTheMedianOfThePeriodsTheClerkIsIn()
        {
            var summary = Summary(("A", 300, 300), ("New", 5, 5));
            MemoryBaseline.Add(summary, new[] { Summary(("A", 1, 100)), Summary(("A", 1, 200)), Summary(("A", 1, 600)), Summary() });

            Assert.AreEqual(200d, Row(summary, "A")["compare_avg_pages_kb"]);
            Assert.AreEqual(0.5, (double)Row(summary, "A")["diff_avg_pages_kb"], 1e-9);
            Assert.AreEqual(DBNull.Value, Row(summary, "New")["compare_avg_pages_kb"], "It could have been there before the last snapshot");
            Assert.AreEqual(DBNull.Value, Row(summary, "New")["diff_avg_pages_kb"]);
        }

        [TestMethod]
        public void Baseline_HasTheClerksThatAreGone()
        {
            var summary = Summary(("A", 300, 300));
            var before = Summary(("A", 300, 300), ("Gone", 80, 90));
            before.Rows[1]["SnapshotDate"] = From.AddDays(-1);
            MemoryBaseline.Add(summary, new[] { before });

            CollectionAssert.AreEqual(new[] { "A", "Gone" }, summary.Rows.Cast<DataRow>().Select(r => (string)r["MemoryClerkType"]).ToArray());
            var gone = Row(summary, "Gone");
            Assert.AreEqual(0L, gone["pages_kb"]);
            Assert.AreEqual(0L, gone["awe_allocated_kb"]);
            Assert.AreEqual(0m, gone["Pct"]);
            Assert.AreEqual(DBNull.Value, gone["avg_pages_kb"], "It isn't known that there was none earlier in the period");
            Assert.AreEqual(DBNull.Value, gone["max_pages_kb"]);
            Assert.AreEqual(90d, gone["compare_avg_pages_kb"]);
            Assert.AreEqual(DBNull.Value, gone["diff_avg_pages_kb"]);
            Assert.AreEqual("About Gone", gone["MemoryClerkDescription"]);
            Assert.AreEqual(From, gone["SnapshotDate"]);

            var nothing = Summary();
            MemoryBaseline.Add(nothing, new[] { before });
            Assert.AreEqual(0, nothing.Rows.Count, "Not collected");
        }

        private static DataTable Clerks()
        {
            var clerks = new DataTable();
            clerks.Columns.Add("MemoryClerkType", typeof(string));
            clerks.Columns.Add("SnapshotDate", typeof(DateTime));
            clerks.Columns.Add("pages_kb", typeof(long));
            for (var i = 0; i < 6; i++)
            {
                clerks.Rows.Add("A", From.AddMinutes(i * 10), 1000L + i);
                if (i % 2 == 0) clerks.Rows.Add("Grants", From.AddMinutes(i * 10), 500L);
            }
            return clerks;
        }

        [TestMethod]
        public void AClerk_IsZeroWhereItIsNotCollected()
        {
            var one = MemoryChart.GetClerk(Clerks(), "pages_kb", "Grants");
            CollectionAssert.AreEqual(new[] { 500d, 0, 500, 0, 500, 0 }, one.Rows.Cast<DataRow>().Select(r => r["pages_kb"]).ToArray());
            Assert.IsTrue(MemoryChart.GetClerk(Clerks(), "pages_kb", "None").Rows.Cast<DataRow>().All(r => (double)r["pages_kb"] == 0));
            CollectionAssert.AreEqual(new[] { 1500d, 1001, 1502, 1003, 1504, 1005 }, MemoryChart.GetTotal(Clerks(), "pages_kb").Rows.Cast<DataRow>().Select(r => r["pages_kb"]).ToArray());
        }

        [TestMethod]
        public void Charts_DrawTheBaselineOverThem()
        {
            var all = MemoryChart.GetConfig("pages_kb", From, From.AddHours(1), 10);
            var points = new ReportChart("All", Clerks(), all, MemoryChart.GetTotalBaseline(all, new[] { Clerks() }, false)).Render(800, 320, withPoints: true).Points;
            CollectionAssert.AreEqual(new[] { "A", "Grants", "Total (baseline)" }, points.Names.ToArray());
            Assert.IsNull(MemoryChart.GetTotalBaseline(all, Array.Empty<DataTable>(), false));

            var config = MemoryChart.GetClerkConfig("pages_kb", From, From.AddHours(1), 10);
            var clerk = MemoryChart.GetClerk(Clerks(), "pages_kb", "A");
            points = new ReportChart("A", clerk, config, PeriodChart.GetBaseline(config, new[] { clerk }, true)).Render(800, 320, withPoints: true).Points;
            CollectionAssert.AreEqual(new[] { "Pages (KB)", "Pages (KB) (baseline)" }, points.Names.ToArray());
            Assert.AreNotEqual(points.Colors[0], points.Colors[1], "It can't be seen over a line that is the same, in the same colour");
        }

        [TestMethod]
        public void LineUp_MovesWholeGroups()
        {
            var table = new DataTable();
            table.Columns.Add("SnapshotDate", typeof(DateTime));
            table.Rows.Add(From.AddDays(-1));
            table.Rows.Add(From.AddDays(-1).AddMinutes(10));
            // The period viewed starts part of the way through a group
            PeriodChart.LineUp(table, "SnapshotDate", TimeSpan.FromDays(1) + TimeSpan.FromMinutes(3), 10, d => d.AddHours(1));
            CollectionAssert.AreEqual(new[] { From.AddHours(1), From.AddHours(1).AddMinutes(10) }, table.Rows.Cast<DataRow>().Select(r => r["SnapshotDate"]).ToArray());
        }

        [TestMethod]
        public void EachSnapshot_HasNoDateGroup()
        {
            Assert.IsNull(MemoryChart.GetConfig("pages_kb", From, From.AddHours(1), 0).DateUnit);
            var config = MemoryChart.GetClerkConfig("pages_kb", From, From.AddHours(1), 0);
            var clerk = MemoryChart.GetClerk(Clerks(), "pages_kb", "A");
            Assert.AreEqual(2, new ReportChart("A", clerk, config, PeriodChart.GetBaseline(config, new[] { clerk }, true)).Render(800, 320, withPoints: true).Points.Names.Count());
        }

        [TestMethod]
        public void Counter_HasItsBaseline()
        {
            var counter = new DataTable();
            counter.Columns.Add("SnapshotDate", typeof(DateTime));
            foreach (var column in new[] { "Value_Avg", "Value_Max", "Value_Min" }) counter.Columns.Add(column, typeof(decimal));
            for (var i = 0; i < 6; i++) counter.Rows.Add(From.AddMinutes(i * 10), 10m, 12m, 8m);

            var one = CounterChart.GetConfig(new[] { "Value_Avg" }, From, From.AddHours(1), 10);
            var points = new ReportChart("Counter", counter, one, PeriodChart.GetBaseline(one, new[] { counter }, false)).Render(800, 320, withPoints: true).Points;
            CollectionAssert.AreEqual(new[] { "Average", "Average (baseline)" }, points.Names.ToArray());
            Assert.AreNotEqual(points.Colors[0], points.Colors[1]);

            // With more than one they have to be told apart
            var two = CounterChart.GetConfig(new[] { "Value_Max", "Value_Avg" }, From, From.AddHours(1), 10);
            points = new ReportChart("Counter", counter, two, PeriodChart.GetBaseline(two, new[] { counter }, false)).Render(800, 320, withPoints: true).Points;
            CollectionAssert.AreEqual(new[] { "Average", "Maximum", "Average (baseline)", "Maximum (baseline)" }, points.Names.ToArray());
            Assert.AreEqual(points.Colors[0], points.Colors[2]);
            Assert.AreEqual(points.Colors[1], points.Colors[3]);
        }
    }
}
