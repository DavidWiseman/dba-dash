using DBADashWeb.Reports;
using DBADashWeb.Tree;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DBADashWeb.Test;

/// <summary>The Trace Flags tab</summary>
public partial class RepositorySqlTests
{
    /// <summary>SQL1 has two, one of them from the start, and SQL3 has none</summary>
    private static Cleanup AddTraceFlags()
    {
        Execute("""
            DELETE dbo.TraceFlags; DELETE dbo.TraceFlagHistory;
            INSERT INTO dbo.TraceFlags(InstanceID,TraceFlag,ValidFrom) SELECT I.InstanceID, V.f, V.d
            FROM (VALUES('SQL1',3226,'19000101'),('SQL1',834,'20260110 20:00'),('SQL2',3226,'20260105'),('az|DB1',4199,'20260105')) V(n,f,d) JOIN dbo.Instances I ON I.ConnectionID = V.n;
            INSERT INTO dbo.TraceFlagHistory(InstanceID,TraceFlag,ValidFrom,ValidTo) SELECT InstanceID, 1118, '19000101', '20260103' FROM dbo.Instances WHERE ConnectionID IN('SQL1','az|DB1');
            """);
        return Afterwards("DELETE dbo.TraceFlags; DELETE dbo.TraceFlagHistory;");
    }

    [TestMethod]
    public async Task TraceFlags_OfSeveralInstances_HaveAColumnEach()
    {
        using var flags = AddTraceFlags();
        var page = await OpenAsync(Everything("web_app"));
        var node = page.Node("Configuration");
        var reports = TabReports.For("Trace Flags", node, page.Catalogue);
        var result = (await page.RunAsync(reports[0], node)).Results.Single();

        // In order of number, and not the one that only Azure has
        CollectionAssert.AreEqual(new[] { "Instance", "T834", "T3226" }, result.Result.Columns.Select(c => c.Header).ToArray());
        Assert.AreEqual(1, result.Frozen(GridState.Default));
        Assert.IsTrue(result.Links.ContainsKey("InstanceDisplayName"), "To open the instance");
        string Text(string instance, string flag) => result.Text(ColumnOf(result, flag), result.Rows.Single(r => (string)r[0] == instance));
        Assert.AreEqual("Y", Text("SQL1", "T3226"));
        Assert.AreEqual("Y (2026-01-11)", Text("SQL1", "T834"), "The next day in Tokyo");
        Assert.AreEqual("Y (2026-01-05)", Text("SQL1 looks like this", "T3226"));
        Assert.AreEqual(string.Empty, Text("SQL1 looks like this", "T834"));
        Assert.AreEqual(string.Empty, Text("SQL3", "T3226"), "It is there, with none");
        StringAssert.Contains(ColumnOf(result, "T834").GetTip(result.Rows.Single(r => (string)r[0] == "SQL1")), "2026-01-11 05:00:00");

        var changes = (await page.RunAsync(reports[1], node)).Results[0].Rows.Where(r => (string)r["Change"] == "Removed");
        Assert.AreEqual("SQL1 1118", string.Join(", ", changes.Select(r => $"{r["InstanceDisplayName"]} {r["TraceFlag"]}")), "Without Azure");
    }

    [TestMethod]
    public async Task TraceFlags_OfOneInstance_AreAListUntilSomeoneChooses()
    {
        using var flags = AddTraceFlags();
        var page = await OpenAsync(ByInstance("SQL1", "SQL2"));
        var node = page.Node("SQL1").Children.Single(c => c.Kind == NodeKind.Configuration);
        var request = TabReports.For("Trace Flags", node, page.Catalogue)[0];
        var list = (await page.RunAsync(request, node)).Results[0];
        CollectionAssert.AreEqual(new[] { "834", "3226" }, list.Rows.Select(r => list.Text(ColumnOf(list, "TraceFlag"), r)).ToArray());
        Assert.AreEqual(DBNull.Value, list.Rows[1]["ValidFrom"], "Not 1900");
        Assert.AreEqual(1, (await page.RunAsync(request.With("@View", "Pivot"), node)).Results[0].Rows.Count);
    }

    [TestMethod]
    public async Task TraceFlags_InAList_LeaveOutAnInstanceWithNone()
    {
        using var flags = AddTraceFlags();
        var page = await OpenAsync(Everything("web_app"));
        var node = page.Node("SQL3").Children.Single(c => c.Kind == NodeKind.Configuration);
        var request = TabReports.For("Trace Flags", node, page.Catalogue)[0];
        Assert.AreEqual(0, (await page.RunAsync(request, node)).Results[0].Rows.Count);
        Assert.AreEqual(1, (await page.RunAsync(request.With("@View", "Pivot"), node)).Results[0].Rows.Count, "The pivot still has it");

        node = page.Node("Configuration");
        request = TabReports.For("Trace Flags", node, page.Catalogue)[0].With("@View", "List");
        var list = (await page.RunAsync(request, node)).Results[0];
        CollectionAssert.AreEquivalent(new[] { "SQL1", "SQL1", "SQL1 looks like this" }, list.Rows.Select(r => (string)r["InstanceDisplayName"]).ToArray());
    }
}
