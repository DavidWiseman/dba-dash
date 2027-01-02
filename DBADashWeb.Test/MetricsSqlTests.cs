using DBADash.Reports;
using DBADashGUI;
using DBADashGUI.Performance;
using DBADashWeb.Data;
using DBADashWeb.Reports;
using DBADashWeb.Security;
using DBADashWeb.Tree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Data;

namespace DBADashWeb.Test;

/// <summary>The Metrics tab, and the views that are saved of it</summary>
public partial class RepositorySqlTests
{
    private const string Batches = @"Test\Batch Requests/sec";

    private static ReportRequest Metrics(ReportPage page, TreeNode node) => TabReports.For("Metrics", node, page.Catalogue)[0];

    private static DataRow CounterRow(ReportRun run, string name) => run.Results[0].Rows.Single(r => (string)r["FullName"] == name);

    private static PerformanceCounterMetric Chart(params string[] names) => new()
    {
        Counters = [.. names.Select(n => new Counter { ObjectName = n.Split('\\')[0], CounterName = n.Split('\\')[1], InstanceName = "", Avg = true })]
    };

    [TestMethod]
    public async Task Metrics_KeepsTheListUnderTheChartsOfTheCountersClicked()
    {
        var page = await OpenAsync(ByInstance("SQL1"));
        var node = page.Node("SQL1");
        var scope = page.Scope(node);
        var behaviour = MetricsReport.Report.Behaviour!;
        var list = await page.Runner.RunAsync(Metrics(page, node), scope, default);
        Assert.AreEqual(0, list.Charts.Count);
        Assert.IsTrue(behaviour.ShowsRows(list.Request));

        // A chart of each
        var one = await page.Runner.RunAsync(Follow(page, list, "counter_name", CounterRow(list, Batches))!, scope, default, list);
        Assert.AreSame(list.Results, one.Results, "Not loaded again");
        Assert.AreEqual(Batches, one.Charts.Single().Title);
        Assert.IsTrue(one.Charts[0].HasData && behaviour.IsCurrent(one.Request, CounterRow(one, Batches)) && !behaviour.IsCurrent(one.Request, CounterRow(one, ServerMemory)));
        var two = await page.Runner.RunAsync(Follow(page, one, "counter_name", CounterRow(one, ServerMemory))!, scope, default, one);
        CollectionAssert.AreEqual(new[] { Batches, ServerMemory }, two.Charts.Select(c => c.Title).ToArray());
        CollectionAssert.AreEqual(new int?[] { 0, 1 }, two.Charts.Select(c => c.Owner).ToArray());
        Assert.AreSame(one.Charts[0].Table, two.Charts[0].Table, "Only the new one is loaded");

        // Moved, what was loaded goes with it
        var moved = await page.Runner.RunAsync(MetricsReport.MoveUp(two.Request, 1), scope, default, two);
        CollectionAssert.AreEqual(new[] { ServerMemory, Batches }, moved.Charts.Select(c => c.Title).ToArray());
        Assert.AreSame(two.Charts[0].Table, moved.Charts[1].Table);

        // Added to the last chart, and taken off it
        var both = await page.Runner.RunAsync(Follow(page, one, "AddToChart", CounterRow(one, ServerMemory))!, scope, default, one);
        Assert.AreEqual($"{ServerMemory}, {Batches}", both.Charts.Single().Title);
        CollectionAssert.AreEquivalent(new[] { $"{Batches} - Avg", $"{ServerMemory} - Avg" }, both.Charts[0].Render(600, 320, withPoints: true).Points.Names.ToArray());
        Assert.AreEqual(1, ((PerformanceCounterMetric)MetricsReport.Charts(one.Request)[0]).Counters.Count, "What can be gone back to isn't changed");
        var off = Follow(page, both, "AddToChart", CounterRow(both, ServerMemory))!;
        Assert.AreEqual(Batches, ((PerformanceCounterMetric)MetricsReport.Charts(off).Single()).Counters.Single().FullName);

        // Clicked again to take it away
        Assert.AreEqual(0, MetricsReport.Charts(Follow(page, one, "counter_name", CounterRow(one, Batches))!).Count);

        var full = Enumerable.Range(0, MetricsReport.MaxCharts).Aggregate(list.Request, (r, _) => MetricsReport.Add(r, new CPUMetric())!);
        var run = list with { Request = full };
        Assert.IsInstanceOfType<LinkTarget.Message>(ReportLinks.Open(run.Results[0].Links["counter_name"], "counter_name", CounterRow(run, Batches), run, page.Catalogue));
    }

    [TestMethod]
    public async Task Metrics_HasAChartOfEverythingThatCanBeAdded()
    {
        var page = await OpenAsync(ByInstance("SQL1"));
        var node = page.Node("SQL1");
        var request = MetricsReport.Others.Aggregate(Metrics(page, node), (r, other) => MetricsReport.Add(r, other.Create())!);
        var run = await page.RunAsync(request, node);
        CollectionAssert.AreEqual(Enumerable.Range(0, MetricsReport.Others.Count).ToArray(), run.Charts.Select(c => c.Owner!.Value).Distinct().ToArray());
        foreach (var chart in run.Charts.Where(c => c.HasData)) Assert.IsTrue(chart.Render(600, 320, withPoints: true).Png.Length > 0, chart.Title);
        Assert.IsTrue(run.Charts.Count(c => c.HasData) >= 4, string.Join(",", run.Charts.Where(c => c.HasData).Select(c => c.Title)));

        // As they can be set in the Windows app
        IMetric[] others =
        [
            new CPUMetric { AggregateType = IMetric.AggregateTypes.Max }, new WaitMetric { CriticalWaitsOnly = true }, new WaitMetric { WaitType = "LCK%" }, new IOMetric { Drive = "C" },
            new BlockingMetric { LockWaits = true }, new ObjectExecutionMetric { Source = ObjectExecutionMetric.ExecutionStatsSources.Queries, IncludeOther = true },
            new ResourceGovernorResourcePoolMetric { MetricsToDisplay = [.. ResourceGovernorResourcePoolMetric.AllMetrics] }, new ResourceGovernorWorkloadGroupsMetric { MetricsToDisplay = [.. ResourceGovernorWorkloadGroupsMetric.AllMetrics] }
        ];
        run = await page.RunAsync(others.Aggregate(Metrics(page, node), (r, other) => MetricsReport.Add(r, other)!), node);
        Assert.AreEqual(ResourceGovernorResourcePoolMetric.AllMetrics.Count, run.Charts.Count(c => c.Owner == 6), "One for each figure");
    }

    [TestMethod]
    public async Task Metrics_CounterChartsAreDrawnAsTheyAreSet()
    {
        var page = await OpenAsync(ByInstance("SQL1"));
        var node = page.Node("SQL1");
        var metric = Chart(Batches);
        metric.Counters[0].Max = true;
        metric.CompareSelection = "Previous";
        (metric.YAxisMin, metric.YAxisMax, metric.Title) = (50, 1000, "Mine");
        var run = await page.RunAsync(MetricsReport.Add(MetricsReport.Add(Metrics(page, node), metric)!, Chart(@"Gone\Counter", Batches))!, node);
        Assert.AreEqual("Mine", run.Charts[0].Title);
        Assert.AreEqual((50d, 1000d), (((DBADashGUI.Charts.ChartConfiguration)run.Charts[0].Config).YAxisMin!.Value, ((DBADashGUI.Charts.ChartConfiguration)run.Charts[0].Config).YAxisMax!.Value));
        CollectionAssert.IsSubsetOf(new[] { "Avg", "Max" }, run.Charts[0].Render(600, 320, withPoints: true).Points.Names.ToArray());
        Assert.AreEqual(1, run.Charts[1].Config.MetricColumns.Length, "Without the one that isn't collected here");
        Assert.IsFalse((await page.RunAsync(MetricsReport.Add(Metrics(page, node), Chart(@"Gone\Counter"))!, node)).Charts.Single().HasData);

        // A search doesn't take away what is charted
        var searched = await page.RunAsync(MetricsReport.Add(Metrics(page, node).With("@Search", "%Memory%"), Chart(Batches))!, node);
        Assert.IsTrue(searched.Charts[0].HasData && searched.Results[0].Rows.All(r => (string)r["FullName"] != Batches));
    }

    [TestMethod]
    public async Task Metrics_OneChartThatFailsLeavesTheOthers()
    {
        var page = await OpenAsync(ByInstance("SQL1"));
        var node = page.Node("SQL1");
        var scope = page.Scope(node);
        var request = new IMetric[] { new CPUMetric(), new WaitMetric() }.Aggregate(Metrics(page, node), (r, metric) => MetricsReport.Add(r, metric)!);
        var list = await page.RunAsync(request, node);
        var calls = new List<string>();
        Exception problem = new TimeoutException("Too slow");
        Task<List<ReportChart>> Load(ReportRun? shown) => request.Report is WebReport { Behaviour: { } behaviour } ? behaviour.LoadChartsAsync((procedure, _) =>
        {
            lock (calls) calls.Add(procedure);
            return procedure == "dbo.Waits_Get" ? Task.FromException<DataTable>(problem) : Task.FromResult(new DataTable());
        }, request, scope, list.Results[0].Rows, shown) : throw new InvalidOperationException();

        var charts = await Load(null);
        CollectionAssert.AreEqual(new int?[] { 0, 1 }, charts.Select(c => c.Owner).ToArray(), "Both are there to be closed");
        Assert.IsNull(charts[0].Error);
        Assert.IsTrue(charts[1] is { Title: "Waits", HasData: false } && charts[1].Error == problem);

        // Only the one that failed is tried again
        calls.Clear();
        await Load(list with { Request = request, Charts = charts });
        CollectionAssert.AreEqual(new[] { "dbo.Waits_Get" }, calls);

        // Not for what has to stop the page
        problem = new InstanceAccessException("No access");
        await Assert.ThrowsAsync<InstanceAccessException>(() => Load(null));
    }

    [TestMethod]
    public async Task Metrics_CountersThatArentInTheListAreLookedUpOnce()
    {
        var page = await OpenAsync(ByInstance("SQL1"));
        var node = page.Node("SQL1");
        var request = new[] { Chart(@"Gone\One"), Chart(@"Gone\Two"), Chart(Batches) }.Aggregate(Metrics(page, node), (r, metric) => MetricsReport.Add(r, metric)!);
        var calls = new List<string>();
        var charts = await MetricsReport.Report.Behaviour!.LoadChartsAsync(async (procedure, parameters) =>
        {
            lock (calls) calls.Add(procedure);
            await Task.Yield();
            return await page.Repository.QueryAsync(procedure, parameters);
        }, request, page.Scope(node), [], null);
        Assert.AreEqual(1, calls.Count(c => c == "dbo.PerformanceCounterSummary_Get"));
        CollectionAssert.AreEqual(new[] { false, false, true }, charts.Select(c => c.HasData).ToArray());
    }

    [TestMethod]
    public async Task Metrics_AChartWithoutCountersHasATitle()
    {
        var page = await OpenAsync(ByInstance("SQL1"));
        var node = page.Node("SQL1");
        var run = await page.RunAsync(MetricsReport.Add(Metrics(page, node), new PerformanceCounterMetric())!, node);
        Assert.IsTrue(run.Charts.Single() is { Title: "Counters", Owner: 0, HasData: false, Message.Length: > 0 });
    }

    [TestMethod]
    public async Task Metrics_ResourceGovernorWithoutMetricsCanStillBeClosed()
    {
        var page = await OpenAsync(ByInstance("SQL1"));
        var node = page.Node("SQL1");
        IMetric[] metrics = [new ResourceGovernorResourcePoolMetric { MetricsToDisplay = [] }, new ResourceGovernorWorkloadGroupsMetric { MetricsToDisplay = ["gone"] }];
        var run = await page.RunAsync(metrics.Aggregate(Metrics(page, node), (r, metric) => MetricsReport.Add(r, metric)!), node);
        CollectionAssert.AreEqual(new int?[] { 0, 1 }, run.Charts.Select(c => c.Owner).ToArray());
        CollectionAssert.AreEqual(new[] { "Resource Pools", "Workload Groups" }, run.Charts.Select(c => c.Title).ToArray());
        Assert.IsTrue(run.Charts.All(c => c is { HasData: false, Error: null, Message.Length: > 0 }));
    }

    [TestMethod]
    public async Task Metrics_OnlyForInstancesTheyCanSee()
    {
        var page = await OpenAsync(ByInstance("SQL1"));
        var node = page.Node("SQL1");
        await Assert.ThrowsAsync<InstanceAccessException>(() => page.RunAsync(MetricsReport.Add(Metrics(page, node), Chart(Batches))!.With("@InstanceID", ids["SQL2"]), node));
    }

    [TestMethod]
    public async Task SavedViews_AreTheirOwnOrForEveryone()
    {
        Execute("DELETE DBADash.SavedViews");
        try
        {
            var mine = RepositoryFor(ByInstance("SQL1"), user: "view_one");
            var other = RepositoryFor(ByInstance("SQL1"), user: "view_two");
            var page = await OpenAsync(ByInstance("SQL1"));
            var request = Metrics(page, page.Node("SQL1"));
            var (start, note) = (await MetricsReport.Report.Behaviour!.StartAsync(mine, request, default))!.Value;
            Assert.AreEqual(0, MetricsReport.Charts(start).Count);
            Assert.IsNull(note);

            var shown = MetricsReport.WithList(MetricsReport.Add(request, Chart(Batches))!, false);
            await mine.SaveViewAsync(ViewTypes.Metric, new SavedView(" Default ", false, MetricsReport.ToView(shown).Serialize()));
            var (views, canManageGlobal) = await mine.GetSavedViewsAsync(ViewTypes.Metric);
            Assert.AreEqual("Default", views.Single().Name);
            Assert.IsFalse(canManageGlobal);
            Assert.AreEqual(0, (await other.GetSavedViewsAsync(ViewTypes.Metric)).Views.Count, "Only theirs");

            // Opened first, unless there is something there already
            var opened = (await MetricsReport.Report.Behaviour!.StartAsync(mine, request, default))!.Value.Request;
            Assert.AreEqual(Batches, ((PerformanceCounterMetric)MetricsReport.Charts(opened).Single()).Counters.Single().FullName);
            Assert.AreEqual(new ViewName("Default", false), MetricsReport.View(opened));
            Assert.IsFalse(MetricsReport.ShowsList(opened));
            Assert.IsNull(MetricsReport.View(MetricsReport.Remove(opened, 0)), "It isn't the view once it is changed");
            Assert.IsNull(await MetricsReport.Report.Behaviour!.StartAsync(mine, shown, default));

            Assert.AreEqual(50000, (await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => other.QueryAsync("DBADash.SavedViews_Upd", [new("@UserID", -1), new("@Name", "x"), new("@ViewType", (object)(byte)0), new("@SavedObject", "{}")]))).Number, "The repository doesn't only rely on the app");
            Assert.AreEqual(50000, (await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => other.QueryAsync("DBADash.SavedViews_Del", [new("@UserID", -1), new("@Name", "x"), new("@ViewType", (object)(byte)0)]))).Number);

            // For everyone, only by those who manage them
            var json = MetricsReport.ToView(shown).Serialize();
            await Assert.ThrowsAsync<ReportException>(() => mine.SaveViewAsync(ViewTypes.Metric, new SavedView("All", true, json)));
            Execute("INSERT INTO DBADash.SavedViews(UserID,Name,ViewType,SavedObject) VALUES(-1,'Default',0,'{\"$type\":\"System.IO.FileInfo, System.IO\"}')");
            await Assert.ThrowsAsync<ReportException>(() => mine.DeleteViewAsync(ViewTypes.Metric, "Default", true));
            Assert.AreEqual(2, (await mine.GetSavedViewsAsync(ViewTypes.Metric)).Views.Count);
            Assert.IsFalse(MetricsReport.View((await MetricsReport.Report.Behaviour!.StartAsync(mine, request, default))!.Value.Request)!.IsGlobal, "Their own first");

            // One that can't be read is still the one that is open
            var (broken, problem) = (await MetricsReport.Report.Behaviour!.StartAsync(other, request, default))!.Value;
            Assert.AreEqual(new ViewName("Default", true), MetricsReport.View(broken));
            StringAssert.Contains(problem, "couldn't be opened");

            await Assert.ThrowsAsync<ReportException>(() => mine.SaveViewAsync(ViewTypes.Metric, new SavedView(new string('x', 51), false, json)));
            await mine.DeleteViewAsync(ViewTypes.Metric, "Default", false);
            Assert.IsTrue((await mine.GetSavedViewsAsync(ViewTypes.Metric)).Views.Single().IsGlobal);
        }
        finally
        {
            Execute("DELETE DBADash.SavedViews");
        }
    }

    [TestMethod]
    [DataRow("WebReadOnly")]
    [DataRow("WebCustomReports")]
    [DataRow("WebSecurityReports")]
    public async Task SavedViews_CanBeSavedWithTheUsualPermissionLevels(string level)
    {
        var view = new SavedView("Mine", false, "{}");
        var profile = ByInstance("SQL1");
        profile.DatabaseUser = level;
        var repository = RepositoryFor(profile, user: "view_" + level);
        await repository.SaveViewAsync(ViewTypes.Metric, view);
        Assert.AreEqual(view, (await repository.GetSavedViewsAsync(ViewTypes.Metric)).Views.Single(v => !v.IsGlobal));
        await repository.DeleteViewAsync(ViewTypes.Metric, "Mine", false);
        Assert.IsFalse((await repository.GetSavedViewsAsync(ViewTypes.Metric)).Views.Any(v => !v.IsGlobal));
        await Assert.ThrowsAsync<ReportException>(() => repository.SaveViewAsync(ViewTypes.Metric, view with { IsGlobal = true }));

        // An administrator of the web app can, without the role in the repository
        var admin = RepositoryFor(new Person("view_admin", Person.Set(["view_admin"]), Person.Set(["admins"]), DateTimeOffset.UtcNow), new TestAccess());
        await admin.SaveViewAsync(ViewTypes.Metric, view with { IsGlobal = true });
        var (views, canManageGlobal) = await admin.GetSavedViewsAsync(ViewTypes.Metric);
        Assert.IsTrue(canManageGlobal && views.Any(v => v.IsGlobal && v.Name == "Mine"));
        await admin.DeleteViewAsync(ViewTypes.Metric, "Mine", true);
    }

    [TestMethod]
    public async Task SavedViews_ForEveryoneAreSavedByThoseWhoManageThem()
    {
        var manager = RepositoryFor(Everything("web_app"), user: "view_manager");
        Execute("ALTER ROLE ManageGlobalViews ADD MEMBER web_app");
        try
        {
            await manager.SaveViewAsync(ViewTypes.Metric, new SavedView("All", true, "{}"));
            var (views, canManageGlobal) = await manager.GetSavedViewsAsync(ViewTypes.Metric);
            Assert.IsTrue(canManageGlobal && views.Single() is { Name: "All", IsGlobal: true });
            await manager.DeleteViewAsync(ViewTypes.Metric, "All", true);
            Assert.AreEqual(0, (await manager.GetSavedViewsAsync(ViewTypes.Metric)).Views.Count);
        }
        finally
        {
            Execute("ALTER ROLE ManageGlobalViews DROP MEMBER web_app; DELETE DBADash.SavedViews");
        }
    }
}
