using DBADash.Reports;
using DBADashGUI.CustomReports;
using Microsoft.Data.SqlClient;
using System.Data;
using System.Globalization;

namespace DBADashWeb.Reports;

/// <summary>The Configuration tab: the settings of sp_configure, and the advice about them</summary>
public sealed class ConfigurationReport : SettingsReport
{
    private const string Highlight = "@Highlight";
    private const string Advice = "Advice";
    private const string Instance = "InstanceDisplayName";

    /// <summary>A status that isn't advice</summary>
    private const int Information = 7;

    public static WebReport Report { get; } = new()
    {
        ReportName = "Configuration", SchemaName = "dbo", ProcedureName = "Configuration_Get", QualifiedProcedureName = "dbo.Configuration_Get",
        AppliesTo = CustomReport.InstanceApplicability.RegularOnly, // They can't be changed in Azure SQL Database
        Behaviour = new ConfigurationReport(),
        HideParametersButton = true,
        Params = TabReports.Parameters($"@InstanceIDs VARCHAR,@ShowHidden BIT,{View} VARCHAR,{Show} VARCHAR,{Highlight} VARCHAR"),
        CustomReportResults = TabReports.Results("Configuration",
            TabReports.Column(Instance, "Instance"), TabReports.Column("name", "Setting"), TabReports.Column("value", "Value"), TabReports.Column("default_value", "Default"), TabReports.Column("IsDefault", "Is Default"),
            TabReports.Column("ConfigurationStatus", "Status"), TabReports.Column("ConfigurationNotice", "Advice", new TextLinkColumnInfo { TargetColumn = "ConfigurationNotice" }))
    };

    private const string ViewDescription = "A row for each instance with a column for each setting, or a row for each setting with the advice in words";

    // The list of what a picker has is kept by the picker, so there is one for each default
    private static readonly Picker[] ForOne = [ViewPicker(List, ViewDescription), ShowPicker, HighlightPicker];
    private static readonly Picker[] ForMany = [ViewPicker(Pivot, ViewDescription), .. ForOne[1..]];

    private static Picker ShowPicker => new()
    {
        ParameterName = Show, Name = "Show", MenuBar = true, DefaultValue = Advice, Description = "Which settings to show.  Pivoted, a setting is shown for every instance if it is to be shown for any of them",
        PickerItems = new() { [Advice] = "Changed or with advice", [Changed] = "Changed from default", [All] = "All settings" }
    };

    private static Picker HighlightPicker => new()
    {
        ParameterName = Highlight, Name = "Highlight", MenuBar = true, DefaultValue = Advice, Description = "What the colors are for.  A value that has been changed from the default is always bold",
        PickerItems = new() { [Advice] = "Advice", [Changed] = "Changed from default" }
    };

    public override IReadOnlySet<string> Options { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { View, Show, Highlight };

    protected override IReadOnlyList<string> Owner { get; } = [Instance];
    protected override string OwnerKey => "ConnectionID";
    protected override bool IsOne(ReportScope scope) => scope.InstanceID != null;

    public override IEnumerable<Picker> Pickers(CustomReport report, ReportScope scope) => IsOne(scope) ? ForOne : ForMany;

    private static string Chosen(ReportRequest request, string parameter) => request.Values.GetValueOrDefault(parameter) as string ?? Advice;

    /// <summary>The procedure leaves out the settings that no instance has changed, or that there is no advice about for any of them</summary>
    public override void AddParameters(List<SqlParameter> parameters, ReportRequest request, ReportScope scope)
    {
        parameters.Add(new SqlParameter("@ConfiguredOnly", Chosen(request, Show) == Changed));
        parameters.Add(new SqlParameter("@AdviceOnly", Chosen(request, Show) == Advice));
    }

    public override string? Note(ReportRequest request, ReportScope scope, int rows) => rows == 0 || !IsPivot(request, scope) ? null
        : Chosen(request, Highlight) == Advice ? "Bold: changed from the default.  Color: advice, which is shown when you point at the value." : "Bold and colored: changed from the default.";

    protected override bool IsShown(ReportRequest request, DataRow setting) => Chosen(request, Show) switch { All => true, Changed => IsChanged(setting), _ => IsChanged(setting) || HasAdvice(setting) };

    protected override SystemReportCell Cell(ReportRequest request, DataRow setting)
    {
        var isAdvice = Chosen(request, Highlight) == Advice;
        var (isChanged, status) = (IsChanged(setting), Status(setting));
        var notice = isAdvice ? setting["ConfigurationNotice"] as string : isChanged ? "Not using the default value." : setting["IsDefault"] is true ? "Using the default value" : "No default is known for this setting.";
        var normal = setting["default_value"] is DBNull ? null : $"\nDefault: {Text(setting["default_value"])}";
        // Without a colour where there is nothing to say, so that the rest can be seen
        return new SystemReportCell(isAdvice ? status == ReportStatusColors.NotApplicable ? null : status : isChanged ? ChangedStatus : null, null, isChanged, notice + normal);
    }

    private static int Status(DataRow setting) => Convert.ToInt32(setting["ConfigurationStatus"], CultureInfo.InvariantCulture);

    private static bool HasAdvice(DataRow setting) => Status(setting) is not (ReportStatusColors.NotApplicable or Information);
}
