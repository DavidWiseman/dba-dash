using DBADashSharedGUI;
using DBADashWeb.Reports;
using DBADashWeb.Tree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Data;

namespace DBADashWeb.Test;

/// <summary>The DB Configuration tab</summary>
public partial class RepositorySqlTests
{
    /// <summary>Sales of SQL1 has changed MAXDOP and of SQL2 ELEVATE_ONLINE, and CRM of SQL1 nothing.  PARAMETER_SNIFFING is the default for all of them</summary>
    private static Cleanup AddDatabaseSettings()
    {
        Execute("""
            INSERT INTO dbo.Databases(InstanceID,name,database_id,create_date,IsActive,compatibility_level,is_auto_close_on,is_master_key_encrypted_by_server,is_published,is_subscribed,is_merge_published,is_distributor,is_sync_with_backup,is_broker_enabled,is_date_correlation_on)
            SELECT InstanceID,'CRM',6,GETUTCDATE(),1,0,0,0,0,0,0,0,0,0,0 FROM dbo.Instances WHERE ConnectionID = 'SQL1';
            INSERT INTO dbo.DBConfig(DatabaseID,configuration_id,value,value_for_secondary,ValidFrom)
            SELECT D.DatabaseID, O.configuration_id, COALESCE(V.v, O.default_value), V.s, '20260101'
            FROM dbo.Databases D JOIN dbo.Instances I ON I.InstanceID = D.InstanceID JOIN dbo.DBConfigOptions O ON O.name IN('MAXDOP','ELEVATE_ONLINE','PARAMETER_SNIFFING')
            LEFT JOIN (VALUES('SQL1','MAXDOP','8','4'),('SQL2','ELEVATE_ONLINE','WHEN_SUPPORTED',NULL)) V(i,o,v,s) ON V.i = I.ConnectionID AND V.o = O.name AND D.name = 'Sales'
            WHERE I.ConnectionID IN('SQL1','SQL2') AND D.name IN('Sales','CRM');
            """);
        return Afterwards("DELETE dbo.DBConfig; DELETE dbo.Databases WHERE name = 'CRM';");
    }

    private static ReportRequest DatabaseConfiguration(ReportPage page, TreeNode node) => TabReports.For("DB Configuration", node, page.Catalogue)[0];

    [TestMethod]
    public async Task DatabaseConfiguration_OfSeveralDatabases_HasAColumnForEachSetting()
    {
        using var settings = AddDatabaseSettings();
        var page = await OpenAsync(ByInstance("SQL1", "SQL2"));
        var node = page.Node("Configuration");
        var request = DatabaseConfiguration(page, node);
        var result = (await page.RunAsync(request, node)).Results.Single();

        CollectionAssert.AreEqual(new[] { "Instance", "Database", "ELEVATE_ONLINE", "MAXDOP" }, result.Result.Columns.Select(c => c.Header).ToArray());
        CollectionAssert.AreEqual(new[] { "Sales", "Sales" }, result.Rows.Select(r => r["DB"]).ToArray());
        Assert.AreEqual(2, result.Frozen(GridState.Default));
        Assert.IsTrue(result.Links.ContainsKey("InstanceGroupName"), "To open the instance");
        var (one, two) = (result.Rows.Single(r => (string)r[0] == "SQL1"), result.Rows.Single(r => (string)r[0] != "SQL1"));
        var (maxdop, online) = (ColumnOf(result, "MAXDOP"), ColumnOf(result, "ELEVATE_ONLINE"));
        Assert.IsTrue(maxdop.IsNumeric);
        Assert.IsFalse(online.IsNumeric);
        Assert.AreEqual("8", result.Text(maxdop, one));
        Assert.AreEqual("WHEN_SUPPORTED", result.Text(online, two));
        Assert.AreEqual(DashColors.YellowPale, maxdop.GetStyle(one)!.BackColor);
        Assert.IsTrue(maxdop.GetStyle(one)!.Bold);
        Assert.IsNull(maxdop.GetStyle(two));
        StringAssert.Contains(maxdop.GetTip(one), "secondary: 4");

        var all = (await page.RunAsync(request.With("@Show", "All"), node)).Results.Single();
        CollectionAssert.AreEqual(new[] { "Instance", "Database", "ELEVATE_ONLINE", "MAXDOP", "PARAMETER_SNIFFING" }, all.Result.Columns.Select(c => c.Header).ToArray());
        Assert.AreEqual(3, all.Rows.Count, "With the one that hasn't changed any");
    }

    [TestMethod]
    public async Task DatabaseConfiguration_AsAList_OnlyHasTheSettingsThatAreChangedOnEachDatabase()
    {
        using var settings = AddDatabaseSettings();
        var page = await OpenAsync(ByInstance("SQL1", "SQL2"));
        var node = page.Node("Configuration");
        var list = DatabaseConfiguration(page, node).With("@View", "List");
        var changed = (await page.RunAsync(list, node)).Results.Single();
        CollectionAssert.AreEquivalent(new[] { "MAXDOP 8", "ELEVATE_ONLINE WHEN_SUPPORTED" }, changed.Rows.Select(r => $"{r["name"]} {r["value"]}").ToArray());
        Assert.AreEqual(9, (await page.RunAsync(list.With("@Show", "All"), node)).Results[0].Rows.Count);

        // One database has nothing to compare it to, so it starts as a list
        var database = All(page.Node("SQL1")).First(n => n.Kind == NodeKind.Database && n.DatabaseName == "Sales");
        var one = (await page.RunAsync(DatabaseConfiguration(page, database), database)).Results.Single();
        Assert.AreEqual("MAXDOP", one.Rows.Single()["name"]);
        Assert.AreEqual(3, (await page.RunAsync(DatabaseConfiguration(page, database).With("@Show", "All"), database)).Results[0].Rows.Count);
    }

    [TestMethod]
    public void Settings_OfTheLastDatabaseRead_AreLeftOutIfThereWereMore()
    {
        var table = new DataTable { Columns = { { "InstanceGroupName", typeof(string) }, { "DB", typeof(string) }, { "DatabaseID", typeof(int) }, { "name", typeof(string) }, { "value", typeof(string) }, { "value_for_secondary", typeof(string) }, { "IsDefault", typeof(bool) } } };
        foreach (var (id, name) in new[] { (1, "A"), (1, "B"), (2, "A") }) table.Rows.Add("SQL1", $"DB{id}", id, name, "1", null, true);
        table.ExtendedProperties[DBADash.Reports.ReportResult.TruncatedProperty] = true;
        var report = DatabaseConfigurationReport.Report;

        var shape = report.Behaviour!.Arrange(new ReportRequest(report).With("@View", "Pivot").With("@Show", "All"), null!, table, new DBADash.Reports.ReportResultLayout { Columns = [] })!;
        Assert.AreEqual("DB1", shape.Table.Rows.Cast<DataRow>().Single()["DB"]);
        Assert.IsTrue(shape.Table.ExtendedProperties[DBADash.Reports.ReportResult.TruncatedProperty] is true, "To say so");
    }
}
