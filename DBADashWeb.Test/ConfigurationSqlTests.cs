using DBADash.Reports;
using DBADashSharedGUI;
using DBADashWeb.Components;
using DBADashWeb.Reports;
using DBADashWeb.Tree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Data;

namespace DBADashWeb.Test;

/// <summary>The Configuration tab</summary>
public partial class RepositorySqlTests
{
    private const string MaxDop = "max degree of parallelism";
    private const string Checksum = "backup checksum default";
    private const string Fill = "fill factor (%)";
    private const string Clr = "clr enabled";
    private const string Unknown = "something new";

    /// <summary>
    /// SQL1 has changed the fill factor, and has advice about the backup checksum.  CLR is the default for both, and there is no default for the
    /// new one, which only SQL2 has.  MAXDOP is there already, and changed for both.
    /// </summary>
    private static Cleanup AddSettings()
    {
        Execute($"""
            INSERT INTO dbo.SysConfigOptions(configuration_id,name,description,is_dynamic,is_advanced,default_value,minimum,maximum)
            SELECT V.id, V.name, '', 1, 1, V.d, 0, 100 FROM (VALUES(1584,'{Checksum}',0),(109,'{Fill}',0),(1562,'{Clr}',0),(99999,'{Unknown}',NULL)) V(id,name,d) WHERE NOT EXISTS(SELECT 1 FROM dbo.SysConfigOptions O WHERE O.configuration_id = V.id);
            INSERT INTO dbo.SysConfig(InstanceID,configuration_id,value,value_in_use)
            SELECT I.InstanceID, V.id, V.v, V.v FROM (VALUES('SQL1',1584,0),('SQL2',1584,1),('SQL1',109,80),('SQL2',109,0),('SQL1',1562,0),('SQL2',1562,0),('SQL2',99999,5)) V(name,id,v) JOIN dbo.Instances I ON I.ConnectionID = V.name;
            """);
        return Afterwards("DELETE dbo.SysConfig WHERE configuration_id IN(1584,109,1562,99999); DELETE dbo.SysConfigOptions WHERE configuration_id = 99999;");
    }

    private static ReportRequest Configuration(ReportPage page, TreeNode node) => TabReports.For("Configuration", node, page.Catalogue)[0];

    private static ReportColumn ColumnOf(RunResult result, string name) => result.Result.Columns.Single(c => c.Column.ColumnName == name);

    [TestMethod]
    public async Task Configuration_OfSeveralInstances_HasAColumnForEachSetting()
    {
        using var settings = AddSettings();
        var page = await OpenAsync(ByInstance("SQL1", "SQL2"));
        var node = page.Node("Configuration");
        var request = Configuration(page, node);
        var run = await page.RunAsync(request, node);
        var result = run.Results.Single();

        // The fill factor is only changed for one of them, and is there to compare.  There is nothing to say about the other two
        CollectionAssert.AreEqual(new[] { "Instance", Checksum, Fill, MaxDop }, result.Result.Columns.Select(c => c.Header).ToArray());
        Assert.AreEqual(2, result.Rows.Count);
        Assert.IsTrue(result.Links.ContainsKey("InstanceDisplayName"), "To open the instance");
        Assert.AreEqual(1, result.Frozen(GridState.Default));
        Assert.AreEqual(0, result.Frozen(new GridState { Layout = new GridLayout { FrozenTo = string.Empty } }), "Someone chose not to");
        StringAssert.EndsWith(GridLayouts.NameOf(run.Request, result), "/Pivot");
        StringAssert.Contains(run.Note, "advice");

        var (one, two) = (result.Rows.Single(r => (string)r[0] == "SQL1"), result.Rows.Single(r => (string)r[0] == "SQL1 looks like this"));
        var (fill, checksum) = (ColumnOf(result, Fill), ColumnOf(result, Checksum));
        Assert.AreEqual("80", result.Text(fill, one));
        Assert.IsTrue(fill.IsNumeric, "So that it sorts and filters as one");
        Assert.IsTrue(fill.GetStyle(one)!.Bold);
        Assert.IsNull(fill.GetStyle(two), "The default");
        Assert.AreEqual(DashColors.YellowPale, checksum.GetStyle(one)!.BackColor);
        Assert.IsFalse(checksum.GetStyle(one)!.Bold, "It is the default that the advice is about");
        StringAssert.Contains(checksum.GetTip(one), "Consider enabling this");
        StringAssert.Contains(checksum.GetTip(one), "Default: 0");
        Assert.AreEqual(DashColors.Success, checksum.GetStyle(two)!.BackColor);

        // The colours are in Excel, for the rows that are left
        var excel = result.ForExcel(run.Layout.Results[0], "looks like", GridState.Default);
        Assert.AreEqual(DashColors.Success, excel.Columns.Single(c => c.Header == Checksum).GetStyle(excel.Table.Rows.Cast<DataRow>().Single())!.BackColor);

        var all = (await page.RunAsync(request.With("@Show", "All"), node)).Results.Single();
        CollectionAssert.AreEqual(new[] { "Instance", Checksum, Clr, Fill, MaxDop, Unknown }, all.Result.Columns.Select(c => c.Header).ToArray());
        Assert.AreEqual(string.Empty, all.Text(ColumnOf(all, Unknown), all.Rows.Single(r => (string)r[0] == "SQL1")), "It doesn't have it");

        var changed = (await page.RunAsync(request.With("@Show", "Changed").With("@Highlight", "Changed"), node)).Results.Single();
        CollectionAssert.AreEqual(new[] { "Instance", Checksum, Fill, MaxDop }, changed.Result.Columns.Select(c => c.Header).ToArray());
        Assert.IsNull(ColumnOf(changed, Checksum).GetStyle(changed.Rows.Single(r => (string)r[0] == "SQL1")), "Only what was changed");
        Assert.AreEqual(DashColors.YellowPale, ColumnOf(changed, Checksum).GetStyle(changed.Rows.Single(r => (string)r[0] != "SQL1"))!.BackColor);
    }

    [TestMethod]
    public async Task Configuration_AsAList_OnlyHasTheSettingsThatAreChangedOnEachInstance()
    {
        using var settings = AddSettings();
        var page = await OpenAsync(ByInstance("SQL1", "SQL2"));
        var node = page.Node("Configuration");
        var request = Configuration(page, node).With("@View", "List");
        async Task<RunResult> Run(string show) => (await page.RunAsync(request.With("@Show", show), node)).Results.Single();
        static string[] Settings(RunResult result) => result.Rows.Select(r => $"{((string)r["InstanceDisplayName"]).Length} {r["name"]}").Order().ToArray();

        // SQL1 is the one with a name of 4 characters
        var changed = await Run("Changed");
        CollectionAssert.AreEqual(new[] { $"20 {Checksum}", $"20 {MaxDop}", $"4 {Fill}", $"4 {MaxDop}" }, Settings(changed));
        Assert.IsTrue(changed.Rows.All(r => r["IsDefault"] is false));

        var advice = await Run("Advice");
        CollectionAssert.AreEqual(new[] { $"20 {Checksum}", $"20 {MaxDop}", $"4 {Checksum}", $"4 {Fill}", $"4 {MaxDop}" }, Settings(advice));
        var row = advice.Rows.Single(r => (string)r["InstanceDisplayName"] == "SQL1" && (string)r["name"] == Checksum);
        Assert.AreEqual("Warning", advice.Text(ColumnOf(advice, "ConfigurationStatus"), row));
        StringAssert.Contains(advice.Text(advice.Result.Columns.Single(c => c.Header == "Advice"), row), "Consider enabling this");
        Assert.AreEqual(DashColors.YellowPale, ColumnOf(advice, "value").GetStyle(row)!.BackColor);
        Assert.AreEqual(0, advice.Frozen(GridState.Default));

        Assert.AreEqual(9, (await Run("All")).Rows.Count);
    }

    /// <summary>They are collected for it, but can't be changed.  The ones of a database can</summary>
    [TestMethod]
    public async Task Configuration_LeavesOutAzureDatabases_AndDatabaseConfigurationHasThem()
    {
        using var settings = AddSettings();
        using var databaseSettings = AddDatabaseSettings();
        Execute($"""
            INSERT INTO dbo.SysConfig(InstanceID,configuration_id,value,value_in_use) SELECT InstanceID, 109, 70, 70 FROM dbo.Instances WHERE ConnectionID = 'az|DB1';
            INSERT INTO dbo.SysConfigHistory(InstanceID,configuration_id,value,value_in_use,new_value,new_value_in_use,ValidFrom,ValidTo)
            SELECT InstanceID, 109, 0, 0, 70, 70, '20260101', '20260102' FROM dbo.Instances WHERE ConnectionID IN('SQL1','az|DB1');
            INSERT INTO dbo.DBConfig(DatabaseID,configuration_id,value,ValidFrom)
            SELECT D.DatabaseID, O.configuration_id, '2', '20260101' FROM dbo.Databases D JOIN dbo.Instances I ON I.InstanceID = D.InstanceID JOIN dbo.DBConfigOptions O ON O.name = 'MAXDOP' WHERE I.ConnectionID = 'az|DB1';
            """);
        using var history = Afterwards("DELETE dbo.SysConfigHistory WHERE configuration_id = 109;");
        var page = await OpenAsync(Everything("web_app"));
        var node = page.Node("Configuration");

        foreach (var view in new[] { "Pivot", "List" })
        {
            var rows = (await page.RunAsync(Configuration(page, node).With("@View", view).With("@Show", "All"), node)).Results[0].Rows;
            CollectionAssert.IsSubsetOf(new[] { "SQL1", "SQL1 looks like this" }, rows.Select(r => (string)r["InstanceDisplayName"]).ToArray());
            Assert.IsFalse(rows.Any(r => ((string)r["InstanceDisplayName"]).StartsWith("az", StringComparison.Ordinal)), view);
        }
        var changes = (await page.RunAsync(TabReports.For("Configuration", node, page.Catalogue)[1], node)).Results[0].Rows.Where(r => (string)r["name"] == Fill);
        Assert.AreEqual("SQL1", changes.Single()["InstanceDisplayName"]);

        var databases = (await page.RunAsync(DatabaseConfiguration(page, node), node)).Results[0].Rows;
        Assert.AreEqual(2L, databases.Single(r => (string)r["DB"] == "DB1")["MAXDOP"]);
    }

    [TestMethod]
    public async Task Configuration_OfOneInstance_IsAListUntilSomeoneChooses()
    {
        using var settings = AddSettings();
        var page = await OpenAsync(ByInstance("SQL1", "SQL2"));
        var node = page.Node("SQL1").Children.Single(c => c.Kind == NodeKind.Configuration);
        var request = Configuration(page, node);
        object View() => ReportParameters.Pickers(request.Report, page.Scope(node)).Single(p => p.ParameterName == "@View").DefaultValue;

        Assert.AreEqual("List", View());
        CollectionAssert.AreEquivalent(new[] { Checksum, Fill, MaxDop }, (await page.RunAsync(request, node)).Results[0].Rows.Select(r => r["name"]).ToArray());
        Assert.AreEqual(1, (await page.RunAsync(request.With("@View", "Pivot"), node)).Results[0].Rows.Count);
    }
}
