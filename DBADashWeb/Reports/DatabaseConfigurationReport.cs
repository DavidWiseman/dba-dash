using DBADash.Reports;
using DBADashGUI.CustomReports;
using Microsoft.Data.SqlClient;
using System.Data;

namespace DBADashWeb.Reports;

/// <summary>The DB Configuration tab: the database scoped configurations.  There isn't any advice about them, only whether they have been changed</summary>
public sealed class DatabaseConfigurationReport : SettingsReport
{
    public static WebReport Report { get; } = new()
    {
        ReportName = "Database Configuration", SchemaName = "dbo", ProcedureName = "DBConfiguration_Get", QualifiedProcedureName = "dbo.DBConfiguration_Get",
        Behaviour = new DatabaseConfigurationReport(),
        HideParametersButton = true,
        Params = TabReports.Parameters($"@InstanceIDs VARCHAR,@ShowHidden BIT,@DatabaseID INT,{View} VARCHAR,{Show} VARCHAR"),
        CustomReportResults = TabReports.Results("Database Configuration",
            TabReports.Column("InstanceGroupName", "Instance"), TabReports.Column("DB", "Database"), TabReports.Column("name", "Setting"), TabReports.Column("value", "Value"), TabReports.Column("value_for_secondary", "Value for Secondary"),
            TabReports.Column("IsDefault", "Is Default"), TabReports.Column("ValidFrom", "Since"))
    };

    private const string ViewDescription = "A row for each database with a column for each setting, or a row for each setting";

    // The list of what a picker has is kept by the picker, so there is one for each default
    private static readonly Picker[] ForOne = [ViewPicker(List, ViewDescription), ShowPicker];
    private static readonly Picker[] ForMany = [ViewPicker(Pivot, ViewDescription), ForOne[1]];

    private static Picker ShowPicker => new()
    {
        ParameterName = Show, Name = "Show", MenuBar = true, DefaultValue = Changed, Description = "Which settings to show.  Pivoted, a setting is shown for every database that has changed any, if it is changed for one of them",
        PickerItems = new() { [Changed] = "Changed from default", [All] = "All settings" }
    };

    protected override IReadOnlyList<string> Owner { get; } = ["InstanceGroupName", "DB"];
    protected override string OwnerKey => "DatabaseID";
    protected override bool IsOne(ReportScope scope) => scope.DatabaseID != null;

    public override IEnumerable<Picker> Pickers(CustomReport report, ReportScope scope) => IsOne(scope) ? ForOne : ForMany;

    private static bool IsAll(ReportRequest request) => request.Values.GetValueOrDefault(Show) as string == All;

    public override void AddParameters(List<SqlParameter> parameters, ReportRequest request, ReportScope scope) => parameters.Add(new SqlParameter("@ConfiguredOnly", !IsAll(request)));

    public override string? Note(ReportRequest request, ReportScope scope, int rows) => rows == 0 || !IsPivot(request, scope) ? null
        : $"Bold and colored: changed from the default.{(IsAll(request) ? null : "  Databases that haven't changed any aren't shown.")}";

    protected override bool IsShown(ReportRequest request, DataRow setting) => IsAll(request) || IsChanged(setting);

    protected override SystemReportCell Cell(ReportRequest request, DataRow setting)
    {
        var isChanged = IsChanged(setting);
        var secondary = setting["value_for_secondary"] is DBNull ? null : $"\nValue for secondary: {Text(setting["value_for_secondary"])}";
        return new SystemReportCell(isChanged ? ChangedStatus : null, null, isChanged, (isChanged ? "Not using the default value" : "Using the default value") + secondary);
    }
}
