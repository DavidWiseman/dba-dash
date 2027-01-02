using DBADashGUI.CustomReports;
using DBADashWeb.Reports;
using DBADashWeb.Security;
using DBADashWeb.Tree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Data;

namespace DBADashWeb.Test;

/// <summary>The Memory tab</summary>
public partial class RepositorySqlTests
{
    private const string BufferPool = "MEMORYCLERK_SQLBUFFERPOOL";
    private const string PlanCache = "CACHESTORE_SQLCP";

    private static ReportRequest Memory(ReportPage page, TreeNode node) => TabReports.For("Memory", node, page.Catalogue)[0];

    private static IEnumerable<double> Values(DataTable table, string column = "pages_kb") => table.Rows.Cast<DataRow>().Select(r => Convert.ToDouble(r[column]));

    [TestMethod]
    public async Task Memory_HasARowForEachClerkAndAChartOfTheOneClicked()
    {
        var page = await OpenAsync(ByInstance("SQL1"));
        var node = page.Node("SQL1");
        var scope = page.Scope(node);
        var behaviour = MemoryReport.Report.Behaviour!;
        var list = await page.Runner.RunAsync(Memory(page, node), scope, default);
        CollectionAssert.AreEquivalent(new[] { BufferPool, PlanCache }, list.Results.Single().Rows.Select(r => r["MemoryClerkType"]).ToArray());
        CollectionAssert.AreEqual(new[] { "Memory Clerk", "Pages (KB)", "Pages %", "Avg Pages (KB)", "Max Pages (KB)", "Min Pages (KB)", "Virtual Memory Committed (KB)", "AWE Allocated (KB)", "Shared Memory Reserved (KB)", "Shared Memory Committed (KB)", "Snapshot Date", "Description" },
            list.Results[0].Result.Columns.Select(c => c.Header).ToArray());
        Assert.IsTrue(list.Results[0].Result.HiddenColumns.Any(c => c.Column.ColumnName == "max_awe_allocated_kb"), "To be chosen");
        Assert.AreEqual("Pages (average KB)", list.Charts.Single().Title);
        Assert.IsNull(behaviour.WithoutChart(list));

        var row = list.Results[0].Rows.Single(r => (string)r["MemoryClerkType"] == PlanCache);
        var open = await page.Runner.RunAsync(Follow(page, list, "MemoryClerkType", row)!, scope, default, list);
        Assert.AreSame(list.Results, open.Results, "Not loaded again");
        CollectionAssert.AreEqual(new[] { PlanCache, "Pages (average KB)" }, open.Charts.Select(c => c.Title).ToArray());
        CollectionAssert.AreEqual(Values(open.Charts[1].Table.Select($"MemoryClerkType = '{PlanCache}'", "SnapshotDate").CopyToDataTable()).ToArray(), Values(open.Charts[0].Table).ToArray());
        Assert.IsTrue(behaviour.IsCurrent(open.Request, row));
        Assert.AreEqual(0, Follow(page, open, "MemoryClerkType", row)!.Values.Count, "Again to take it away");
        Assert.AreEqual(0, behaviour.WithoutChart(open)!.Values.Count);

        // From the chart of all of them, other than the one that is there
        var points = Points(page, open);
        Assert.IsTrue(points.Count > 0 && points.All(p => p.Chart == "Pages (average KB)" && (string)p.Row["MemoryClerkType"] == BufferPool));
        Assert.AreEqual(BufferPool, ((LinkTarget.Report)points[0].Target).Request.Values["@ChartClerk"]);

        // One that there is none of here
        var none = await page.Runner.RunAsync(list.Request.With("@ChartClerk", "MEMORYCLERK_XTP"), scope, default);
        Assert.IsTrue(none.Charts[0].HasData && Values(none.Charts[0].Table).All(v => v == 0));
    }

    [TestMethod]
    public async Task Memory_ChartsTheMeasureAndAggregateChosen()
    {
        Execute($"UPDATE dbo.MemoryUsage SET awe_allocated_kb = pages_kb * 2 WHERE InstanceID = {ids["SQL1"]}");
        try
        {
            var page = await OpenAsync(ByInstance("SQL1"));
            var node = page.Node("SQL1");
            var request = Memory(page, node).With("@ChartClerk", BufferPool);
            var pages = await page.RunAsync(request, node);
            var awe = await page.RunAsync(request.With("@Measure", "awe_allocated_kb"), node);
            CollectionAssert.AreEqual(new[] { BufferPool, "AWE Allocated (average KB)" }, awe.Charts.Select(c => c.Title).ToArray());
            Assert.AreEqual(Values(pages.Charts[0].Table).Sum() * 2, Values(awe.Charts[0].Table, "awe_allocated_kb").Sum(), 100);

            var most = await page.RunAsync(request.With("@Aggregate", "MAX"), node);
            var least = await page.RunAsync(request.With("@Aggregate", "MIN"), node);
            Assert.AreEqual("Pages (maximum KB)", most.Charts[1].Title);
            Assert.IsTrue(Values(most.Charts[0].Table).Sum() >= Values(least.Charts[0].Table).Sum());
            foreach (var chart in awe.Charts.Concat(most.Charts)) Assert.IsTrue(chart.Render(600, 320, withPoints: true).Points.Groups.Count > 0);
        }
        finally
        {
            Execute("UPDATE dbo.MemoryUsage SET awe_allocated_kb = 0");
        }
    }

    [TestMethod]
    public async Task Memory_IsComparedToAnEarlierPeriod()
    {
        // A day before: half as much, and a clerk that there is none of now
        Execute($"""
            INSERT INTO dbo.MemoryClerkType(MemoryClerkType) SELECT 'MEMORYCLERK_XTP' WHERE NOT EXISTS(SELECT 1 FROM dbo.MemoryClerkType WHERE MemoryClerkType = 'MEMORYCLERK_XTP');
            INSERT INTO dbo.MemoryUsage(InstanceID,SnapshotDate,MemoryClerkTypeID,pages_kb,virtual_memory_reserved_kb,virtual_memory_committed_kb,awe_allocated_kb,shared_memory_reserved_kb,shared_memory_committed_kb)
            SELECT InstanceID, DATEADD(d,-1,SnapshotDate), MemoryClerkTypeID, pages_kb / 2, 0, 0, 0, 0, 0 FROM dbo.MemoryUsage WHERE InstanceID = {ids["SQL1"]} AND SnapshotDate > DATEADD(hh,-2,GETUTCDATE());
            INSERT INTO dbo.MemoryUsage(InstanceID,SnapshotDate,MemoryClerkTypeID,pages_kb,virtual_memory_reserved_kb,virtual_memory_committed_kb,awe_allocated_kb,shared_memory_reserved_kb,shared_memory_committed_kb)
            SELECT DISTINCT InstanceID, SnapshotDate, (SELECT MemoryClerkTypeID FROM dbo.MemoryClerkType WHERE MemoryClerkType = 'MEMORYCLERK_XTP'), 5000, 0, 0, 0, 0, 0 FROM dbo.MemoryUsage WHERE InstanceID = {ids["SQL1"]} AND SnapshotDate < DATEADD(hh,-20,GETUTCDATE());
            """);
        try
        {
            var page = await OpenAsync(ByInstance("SQL1"));
            var node = page.Node("SQL1");
            var request = Memory(page, node).With("@ChartClerk", BufferPool);
            var day = await page.RunAsync(request.With("@Baseline", "1440"), node);
            DataRow Row(string clerk) => day.Results[0].Rows.Single(r => (string)r["MemoryClerkType"] == clerk);
            StringAssert.StartsWith(day.Note, "Baseline: ");
            Assert.AreEqual(1, Convert.ToDouble(Row(BufferPool)["diff_avg_pages_kb"]), 0.02);
            Assert.AreEqual("MEMORYCLERK_XTP", day.Results[0].Rows[^1]["MemoryClerkType"], "After those there are now");
            Assert.AreEqual(5000d, Row("MEMORYCLERK_XTP")["compare_avg_pages_kb"]);
            var headers = day.Results[0].Result.Columns.Select(c => c.Header).ToList();
            Assert.AreEqual(headers.IndexOf("Avg Pages (KB)") + 1, headers.IndexOf("Baseline Avg Pages (KB)"));
            Assert.AreEqual(headers.IndexOf("Avg Pages (KB)") + 2, headers.IndexOf("Diff Avg Pages (%)"));

            // At the times that they are compared to
            foreach (var chart in day.Charts)
            {
                CollectionAssert.IsSubsetOf(Times(chart.Overlays!.Single().Table).ToArray(), Times(chart.Table).ToArray());
                Assert.IsTrue(chart.Render(600, 320, withPoints: true).Points.Groups.Count > 0);
            }
            static IEnumerable<DateTime> Times(DataTable table) => table.Rows.Cast<DataRow>().Select(r => (DateTime)r["SnapshotDate"]).Distinct();
        }
        finally
        {
            Execute("DELETE dbo.MemoryUsage WHERE SnapshotDate < DATEADD(hh,-20,GETUTCDATE()); DELETE dbo.MemoryClerkType WHERE MemoryClerkType = 'MEMORYCLERK_XTP' AND NOT EXISTS(SELECT 1 FROM dbo.MemoryUsage U WHERE U.MemoryClerkTypeID = dbo.MemoryClerkType.MemoryClerkTypeID)");
        }
    }

    [TestMethod]
    public async Task Memory_IsOnlyForInstancesTheyCanSee()
    {
        var page = await OpenAsync(ByInstance("SQL1"));
        var node = page.Node("SQL1");
        await Assert.ThrowsAsync<InstanceAccessException>(() => page.RunAsync(Memory(page, node).With("@InstanceID", ids["SQL2"]), node));
    }

    private const string ServerMemory = @"Memory Manager\Total Server Memory (KB)";

    private static ReportRequest Counters(ReportPage page, TreeNode node) => TabReports.For("Memory", node, page.Catalogue)[1];

    [TestMethod]
    public async Task MemoryCounters_HaveAChartOfTheOneClicked()
    {
        var page = await OpenAsync(ByInstance("SQL1"));
        var node = page.Node("SQL1");
        var scope = page.Scope(node);
        var list = await page.Runner.RunAsync(Counters(page, node), scope, default);
        var row = list.Results.Single().Rows.Single();
        Assert.AreEqual("Total Server Memory (KB)", row["counter_name"], "Not the counters that aren't to do with memory");
        Assert.AreEqual(0, list.Charts.Count);
        Assert.IsFalse(list.Results[0].Result.Columns.Any(c => c.Column.ColumnName == "FullName"));

        var open = await page.Runner.RunAsync(Follow(page, list, "counter_name", row)!, scope, default, list);
        Assert.AreSame(list.Results, open.Results, "Not loaded again");
        Assert.AreEqual(ServerMemory, open.Charts.Single().Title);
        Assert.IsTrue(open.Charts[0].HasData && Values(open.Charts[0].Table, "Value_Avg").All(v => v >= 8000000));
        Assert.IsNull(open.Note);
        Assert.AreEqual(0, CountersReport.Memory.Behaviour!.WithoutChart(open)!.Values.Count);
        Assert.AreEqual(0, Follow(page, open, "counter_name", row)!.Values.Count, "Again to take it away");

        // The baseline is only for the chart, and is described without loading the list again
        var compared = await page.Runner.RunAsync(open.Request.With("@Baseline", "Previous").With("@Measures", "Value_Avg,Value_Max"), scope, default, open);
        Assert.AreSame(list.Results, compared.Results);
        StringAssert.StartsWith(compared.Note, "Baseline: ");
        CollectionAssert.IsSubsetOf(new[] { "Average", "Maximum" }, compared.Charts[0].Render(600, 320, withPoints: true).Points.Names.ToArray());

        // One that isn't collected here
        var none = await page.Runner.RunAsync(list.Request.With("@ChartCounter", "Plan Cache\\Cache Hit Ratio"), scope, default);
        Assert.IsFalse(none.Charts.Single().HasData);
    }

    [TestMethod]
    public async Task MemoryCounters_AreNoneRatherThanAllOfThem()
    {
        Execute("UPDATE dbo.Counters SET object_name = 'Not memory' WHERE object_name = 'Memory Manager'");
        try
        {
            var page = await OpenAsync(ByInstance("SQL1"));
            var node = page.Node("SQL1");
            Assert.AreEqual(0, (await page.RunAsync(Counters(page, node), node)).Results.Single().Rows.Count);
        }
        finally
        {
            Execute("UPDATE dbo.Counters SET object_name = 'Memory Manager' WHERE object_name = 'Not memory'");
        }
    }
}
