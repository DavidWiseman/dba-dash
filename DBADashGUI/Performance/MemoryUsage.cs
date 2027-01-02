using DBADash.PerformanceInsights;
using DBADash.Reports;
using DBADashGUI.Charts;
using DBADashGUI.Theme;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using Microsoft.Data.SqlClient;
using SkiaSharp.Views.Desktop;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using LiveChartsCore.Measure;

namespace DBADashGUI.Performance
{
    public partial class MemoryUsage : UserControl, ISetContext, IRefreshData
    {
        public MemoryUsage()
        {
            InitializeComponent();
            pieChart1.EnableCustomTooltips();
            tsCompare = new CompareButton(this, () => InstanceID);
            tsCompare.SelectionChanged += (_, _) => RefreshData();
            tsCompare.AverageChanged += (_, _) => RefreshClerkLineChart();
            toolStrip1.Items.Add(tsCompare);
            // Separate chart from chartClerk so the two views don't share axes/legend/context menu state
            chartStacked = new LiveChartsCore.SkiaSharpView.WinForms.CartesianChart { Dock = DockStyle.Fill, Visible = false };
            splitContainer1.Panel1.Controls.Add(chartStacked);
            chartStacked.BringToFront();
            loading = new LoadingOverlay(splitContainer1.Panel1);
            foreach (var (measure, alias) in StackedMeasures)
            {
                tsStacked.DropDownItems.Add(new ToolStripMenuItem(alias, null, TsStackedMeasure_Click) { Tag = measure });
            }
            // Stacked column is the default view.  Max/Min per clerk summed into a stack doesn't represent total memory at any point in time - Avg does
            SetAggregation(avgToolStripMenuItem);
            ChartView = ChartViews.Stacked; // Update control visibility.  Date grouping is applied for the stacked view on first RefreshData
        }

        private static readonly (string Measure, string Alias)[] StackedMeasures =
        {
            ("pages_kb", "Pages KB"),
            ("virtual_memory_committed_kb", "Virtual Memory Committed KB"),
            ("awe_allocated_kb", "AWE Allocated KB"),
            ("shared_memory_reserved_kb", "Shared Memory Reserved KB"),
            ("shared_memory_committed_kb", "Shared Memory Committed KB")
        };

        private readonly LiveChartsCore.SkiaSharpView.WinForms.CartesianChart chartStacked;
        private readonly CompareButton tsCompare;
        private readonly LoadingOverlay loading;
        private DataGridViewColumn[] compareColumns;

        /// <summary>Counts the loads, so that one overtaken by a newer one isn't shown</summary>
        private int chartVersion;

        private int clerksVersion;
        private string stackedMeasure = "pages_kb";
        private const int StackedTopClerks = 10;
        private const int StackedMaxColumns = 65;

        private int InstanceID;

        private bool isClerksRefreshed;
        private bool isConfigRefreshed;
        private bool isCountersRefreshed;
        private List<int> MemoryCounters;
        private int dateGrouping;
        private bool isStackedDateGrouping; // Whether dateGrouping was set for the stacked chart.  Survives switching to the pie chart and back so the line chart doesn't inherit the coarser stacked grouping
        private static readonly int MaxChartPoints = 1000;
        private string selectedClerk;
        private string selectedCounter;
        private string selectedCounterAlias;
        private readonly ToolTip dgvToolTip = new() { AutomaticDelay = 100, AutoPopDelay = 60000, ReshowDelay = 100 };
        private int previousDurationMins;

        private enum ChartViews
        {
            Pie,
            PerformanceCounter,
            MemoryClerk,
            Stacked
        }

        private ChartViews ChartView
        {
            get
            {
                if (pieChart1.Visible)
                {
                    return ChartViews.Pie;
                }
                else if (performanceCounters1.Visible)
                {
                    return ChartViews.PerformanceCounter;
                }
                else if (chartStacked.Visible)
                {
                    return ChartViews.Stacked;
                }
                else
                {
                    return ChartViews.MemoryClerk;
                }
            }
            set
            {
                pieChart1.Visible = value == ChartViews.Pie;
                performanceCounters1.Visible = value == ChartViews.PerformanceCounter;
                chartClerk.Visible = value == ChartViews.MemoryClerk;
                chartStacked.Visible = value == ChartViews.Stacked;
                tsDateGroup.Visible = value is ChartViews.MemoryClerk or ChartViews.Stacked;
                tsAgg.Visible = value is ChartViews.MemoryClerk or ChartViews.Stacked;
                tsPieChart.Enabled = value != ChartViews.Pie;
                tsCompare.Visible = value != ChartViews.PerformanceCounter; // It has its own
                // To be docked first: a chart is put behind it when it's first shown, which would have the performance counter's own toolbar under it
                toolStrip1.SendToBack();
            }
        }

        public void SetContext(DBADashContext _context)
        {
            InstanceID = _context.InstanceID;
            RefreshData();
        }

        public void RefreshData()
        {
            tsCompare.Refreshed();
            isClerksRefreshed = false;
            isCountersRefreshed = false;
            isConfigRefreshed = false;
            ResetDateGroupingIfDurationChanged();
            RefreshCurrentTab();
            RefreshClerkLineChart();
            RefreshPerformanceChart();
        }

        private void ResetDateGroupingIfDurationChanged()
        {
            if (Math.Abs(DateRange.DurationMins - previousDurationMins) > 5)
            {
                ApplyDefaultDateGrouping(ChartView);
            }
        }

        /// <summary>
        /// Line chart can show up to MaxChartPoints.  Stacked columns need fewer, wider columns to be readable so use the same grouping as other stacked column charts (Waits etc).
        /// </summary>
        private void ApplyDefaultDateGrouping(ChartViews view)
        {
            dateGrouping = view == ChartViews.Stacked
                ? DateHelper.DateGrouping(DateRange.DurationMins, StackedMaxColumns, 1)
                : DateHelper.DateGrouping(DateRange.DurationMins, MaxChartPoints);
            isStackedDateGrouping = view == ChartViews.Stacked;
            tsDateGroup.Text = DateHelper.DateGroupString(dateGrouping);
            previousDurationMins = DateRange.DurationMins;
        }

        private void RefreshCurrentTab()
        {
            if ((tab1.SelectedTab == tabClerks || ChartView == ChartViews.Pie) && !isClerksRefreshed)
            {
                RefreshClerks();
            }
            if (tab1.SelectedTab == tabConfig && !isConfigRefreshed)
            {
                RefreshConfig();
            }
            else if (tab1.SelectedTab == tabCounters && !isCountersRefreshed)
            {
                RefreshCounters();
            }
        }

        private void RefreshPerformanceChart()
        {
            if (ChartView == ChartViews.PerformanceCounter)
            {
                performanceCounters1.FromDate = DateRange.FromUTC;
                performanceCounters1.ToDate = DateRange.ToUTC;
                performanceCounters1.InstanceID = InstanceID;
                performanceCounters1.RefreshData();
            }
        }

        private void RefreshClerkLineChart()
        {
            if (ChartView == ChartViews.MemoryClerk)
            {
                ShowMemoryUsageForClerk();
            }
            else if (ChartView == ChartViews.Stacked)
            {
                ShowStackedMemoryUsage();
            }
        }

        private async void RefreshClerks()
        {
            var version = ++clerksVersion;
            isClerksRefreshed = true;
            DataTable dt;
            try
            {
                var (instanceId, from, to) = (InstanceID, DateRange.FromUTC, DateRange.ToUTC);
                var (source, windows) = GetCompareWindows(from, to);
                var fetch = Task.Run(() => GetMemoryUsage(instanceId, from, to));
                var periods = await Task.WhenAll(windows.Select(w => Task.Run(() => GetMemoryUsage(source.InstanceFor(instanceId), w.From, w.To))));
                dt = await fetch;
                if (version != clerksVersion || IsDisposed) return;
                if (windows.Count > 0) MemoryBaseline.Add(dt, periods);
            }
            catch (Exception ex)
            {
                if (version != clerksVersion || IsDisposed) return;
                isClerksRefreshed = false;
                CommonShared.ShowExceptionDialog(ex, "Error loading memory usage");
                return;
            }
            ShowClerks(dt);
        }

        private void ShowClerks(DataTable dt)
        {
            dgv.AutoGenerateColumns = false;
            if (dgv.Columns.Count == 0)
            {
                dgv.Columns.Add(new DataGridViewTextBoxColumn() { Name = "colMemoryClerkType", HeaderText = "Memory Clerk Type", DataPropertyName = "MemoryClerkType", ToolTipText = "Memory clerk type. Usage is captured from sys.dm_os_memory_clerks" });
                dgv.Columns.Add(new DataGridViewLinkColumn() { Name = "colPages", HeaderText = "Pages KB (Current)", DataPropertyName = "pages_kb", DefaultCellStyle = Common.DataGridViewNumericCellStyleNoDigits, LinkColor = DashColors.LinkColor, SortMode = DataGridViewColumnSortMode.Automatic, ToolTipText = "Memory usage in KB for each memory clerk from the latest snapshot within the selected date range" });
                dgv.Columns.Add(new DataGridViewTextBoxColumn() { Name = "colPagesPct", HeaderText = "Pages % (Current)", DataPropertyName = "Pct", DefaultCellStyle = new DataGridViewCellStyle() { Format = "P1" } });
                dgv.Columns.Add(new DataGridViewLinkColumn() { HeaderText = "Pages KB (Max)", DataPropertyName = "max_pages_kb", DefaultCellStyle = Common.DataGridViewNumericCellStyleNoDigits, LinkColor = DashColors.LinkColor, SortMode = DataGridViewColumnSortMode.Automatic, ToolTipText = "Max memory usage in KB for each memory clerk within the selected date range" });
                dgv.Columns.Add(new DataGridViewLinkColumn() { HeaderText = "Pages KB (Avg)", DataPropertyName = "avg_pages_kb", DefaultCellStyle = Common.DataGridViewNumericCellStyleNoDigits, LinkColor = DashColors.LinkColor, SortMode = DataGridViewColumnSortMode.Automatic, ToolTipText = "Average memory usage in KB for each memory clerk within the selected date range" });
                compareColumns = new DataGridViewColumn[]
                {
                    new DataGridViewTextBoxColumn() { HeaderText = "Pages KB (Baseline Avg)", DataPropertyName = MemoryBaseline.ComparePrefix + MemoryBaseline.AvgPages, DefaultCellStyle = Common.DataGridViewNumericCellStyleNoDigits, ToolTipText = "Average memory usage in KB for each memory clerk in the baseline.  The median, where the baseline is several weeks.  Blank if the clerk wasn't there at the end of the baseline period" },
                    new DataGridViewTextBoxColumn() { HeaderText = "Pages KB (Diff Avg %)", DataPropertyName = MemoryBaseline.DiffPrefix + MemoryBaseline.AvgPages, DefaultCellStyle = new DataGridViewCellStyle() { Format = "P1" }, ToolTipText = "How much the average has changed from the baseline" }
                };
                dgv.Columns.AddRange(compareColumns);
                dgv.Columns.Add(new DataGridViewLinkColumn() { HeaderText = "Pages KB (Min)", DataPropertyName = "min_pages_kb", DefaultCellStyle = Common.DataGridViewNumericCellStyleNoDigits, LinkColor = DashColors.LinkColor, SortMode = DataGridViewColumnSortMode.Automatic, ToolTipText = "Minimum memory usage in KB for each memory clerk within the selected date range" });
                dgv.Columns.Add(new DataGridViewLinkColumn() { Name = "colVirtualMemoryCommitted", HeaderText = "Virtual Memory Committed KB (Current)", DataPropertyName = "virtual_memory_committed_kb", DefaultCellStyle = Common.DataGridViewNumericCellStyleNoDigits, LinkColor = DashColors.LinkColor, SortMode = DataGridViewColumnSortMode.Automatic, ToolTipText = "Virtual memory committed in KB for each memory clerk from the latest snapshot within the selected date range" });
                dgv.Columns.Add(new DataGridViewLinkColumn() { HeaderText = "Virtual Memory Committed KB (Max)", DataPropertyName = "max_virtual_memory_committed_kb", DefaultCellStyle = Common.DataGridViewNumericCellStyleNoDigits, LinkColor = DashColors.LinkColor, Visible = false, SortMode = DataGridViewColumnSortMode.Automatic, ToolTipText = "Max virtual memory committed in KB for each memory clerk within the selected date range" });
                dgv.Columns.Add(new DataGridViewLinkColumn() { HeaderText = "Virtual Memory Committed KB (Avg)", DataPropertyName = "avg_virtual_memory_committed_kb", DefaultCellStyle = Common.DataGridViewNumericCellStyleNoDigits, LinkColor = DashColors.LinkColor, Visible = false, SortMode = DataGridViewColumnSortMode.Automatic, ToolTipText = "Avg virtual memory committed in KB for each memory clerk within the selected date range" });
                dgv.Columns.Add(new DataGridViewLinkColumn() { HeaderText = "Virtual Memory Committed KB (Min)", DataPropertyName = "min_virtual_memory_committed_kb", DefaultCellStyle = Common.DataGridViewNumericCellStyleNoDigits, LinkColor = DashColors.LinkColor, Visible = false, SortMode = DataGridViewColumnSortMode.Automatic, ToolTipText = "Min virtual memory committed in KB for each memory clerk within the selected date range" });
                dgv.Columns.Add(new DataGridViewLinkColumn() { Name = "colAWEAllocated", HeaderText = "AWE Allocated KB (Current)", DataPropertyName = "awe_allocated_kb", DefaultCellStyle = Common.DataGridViewNumericCellStyleNoDigits, LinkColor = DashColors.LinkColor, SortMode = DataGridViewColumnSortMode.Automatic, ToolTipText = "AWE memory allocated in KB for each memory clerk from the latest snapshot within the selected date range" });
                dgv.Columns.Add(new DataGridViewLinkColumn() { HeaderText = "AWE Allocated KB (Max)", DataPropertyName = "max_awe_allocated_kb", DefaultCellStyle = Common.DataGridViewNumericCellStyleNoDigits, LinkColor = DashColors.LinkColor, Visible = false, SortMode = DataGridViewColumnSortMode.Automatic, ToolTipText = "Max AWE memory allocated in KB for each memory clerk within the selected date range" });
                dgv.Columns.Add(new DataGridViewLinkColumn() { HeaderText = "AWE Allocated KB (Avg)", DataPropertyName = "avg_awe_allocated_kb", DefaultCellStyle = Common.DataGridViewNumericCellStyleNoDigits, LinkColor = DashColors.LinkColor, Visible = false, SortMode = DataGridViewColumnSortMode.Automatic, ToolTipText = "Average AWE memory allocated in KB for each memory clerk within the selected date range" });
                dgv.Columns.Add(new DataGridViewLinkColumn() { HeaderText = "AWE Allocated KB (Min)", DataPropertyName = "min_awe_allocated_kb", DefaultCellStyle = Common.DataGridViewNumericCellStyleNoDigits, LinkColor = DashColors.LinkColor, Visible = false, SortMode = DataGridViewColumnSortMode.Automatic, ToolTipText = "Minimum AWE memory allocated in KB for each memory clerk within the selected date range" });
                dgv.Columns.Add(new DataGridViewLinkColumn() { Name = "colSharedMemoryReserved", HeaderText = "Shared Memory Reserved KB (Current)", DataPropertyName = "shared_memory_reserved_kb", DefaultCellStyle = Common.DataGridViewNumericCellStyleNoDigits, LinkColor = DashColors.LinkColor, SortMode = DataGridViewColumnSortMode.Automatic, ToolTipText = "Shared memory reserved in KB for each memory clerk from the latest snapshot within the selected date range" });
                dgv.Columns.Add(new DataGridViewLinkColumn() { HeaderText = "Shared Memory Reserved KB (Max)", DataPropertyName = "max_shared_memory_reserved_kb", DefaultCellStyle = Common.DataGridViewNumericCellStyleNoDigits, LinkColor = DashColors.LinkColor, Visible = false, SortMode = DataGridViewColumnSortMode.Automatic, ToolTipText = "Max shared memory reserved in KB for each memory clerk within the selected date range" });
                dgv.Columns.Add(new DataGridViewLinkColumn() { HeaderText = "Shared Memory Reserved KB (Avg)", DataPropertyName = "avg_shared_memory_reserved_kb", DefaultCellStyle = Common.DataGridViewNumericCellStyleNoDigits, LinkColor = DashColors.LinkColor, Visible = false, SortMode = DataGridViewColumnSortMode.Automatic, ToolTipText = "Average shared memory reserved in KB for each memory clerk within the selected date range" });
                dgv.Columns.Add(new DataGridViewLinkColumn() { HeaderText = "Shared Memory Reserved KB (Min)", DataPropertyName = "min_shared_memory_reserved_kb", DefaultCellStyle = Common.DataGridViewNumericCellStyleNoDigits, LinkColor = DashColors.LinkColor, Visible = false, SortMode = DataGridViewColumnSortMode.Automatic, ToolTipText = "Minimum shared memory reserved in KB for each memory clerk within the selected date range" });
                dgv.Columns.Add(new DataGridViewLinkColumn() { Name = "colSharedMemoryCommitted", HeaderText = "Shared Memory Committed KB (Current)", DataPropertyName = "shared_memory_committed_kb", DefaultCellStyle = Common.DataGridViewNumericCellStyleNoDigits, LinkColor = DashColors.LinkColor, SortMode = DataGridViewColumnSortMode.Automatic, ToolTipText = "Shared memory committed in KB for each memory clerk from the latest snapshot within the selected date range" });
                dgv.Columns.Add(new DataGridViewLinkColumn() { HeaderText = "Shared Memory Committed KB (Max)", DataPropertyName = "max_shared_memory_committed_kb", DefaultCellStyle = Common.DataGridViewNumericCellStyleNoDigits, LinkColor = DashColors.LinkColor, Visible = false, SortMode = DataGridViewColumnSortMode.Automatic, ToolTipText = "Max shared memory committed in KB for each memory clerk within the selected date range" });
                dgv.Columns.Add(new DataGridViewLinkColumn() { HeaderText = "Shared Memory Committed KB (Avg)", DataPropertyName = "avg_shared_memory_committed_kb", DefaultCellStyle = Common.DataGridViewNumericCellStyleNoDigits, LinkColor = DashColors.LinkColor, Visible = false, SortMode = DataGridViewColumnSortMode.Automatic, ToolTipText = "Average shared memory committed in KB for each memory clerk within the selected date range" });
                dgv.Columns.Add(new DataGridViewLinkColumn() { HeaderText = "Shared Memory Committed KB (Min)", DataPropertyName = "min_shared_memory_committed_kb", DefaultCellStyle = Common.DataGridViewNumericCellStyleNoDigits, LinkColor = DashColors.LinkColor, Visible = false, SortMode = DataGridViewColumnSortMode.Automatic, ToolTipText = "Minimum shared memory committed in KB for each memory clerk within the selected date range" });
                dgv.Columns.Add(new DataGridViewTextBoxColumn() { HeaderText = "Snapshot Date", DataPropertyName = "SnapshotDate", ToolTipText = "Date/Time of the last memory usage collection (within the selected date range)" });
                dgv.Columns.Add(new DataGridViewTextBoxColumn() { Name = "colDescription", HeaderText = "Description", DataPropertyName = "MemoryClerkDescription", ToolTipText = "Description of the memory clerk" });
                dgv.ApplyTheme();
            }
            foreach (var column in compareColumns) column.Visible = dt.Columns.Contains(column.DataPropertyName);
            dgv.DataSource = new DataView(dt);

            dgv.AutoResizeColumns(DataGridViewAutoSizeColumnsMode.DisplayedCells);
            if (ChartView == ChartViews.Pie)
            {
                ShowPie(ref dt);
            }
        }

        private void ShowPie(ref DataTable dt)
        {
            var series = new List<ISeries>();
            double other = 0d;

            foreach (DataRow r in dt.Rows)
            {
                var pages = Convert.ToDouble(r["pages_kb"]);
                var pct = Convert.ToDouble(r["Pct"]);
                var name = (string)r["MemoryClerkType"];
                var showDataLabels = pct > 0.05;

                if (pct > 0.02)
                {
                    var s = new PieSeries<double>
                    {
                        Name = name,
                        Values = new[] { pages },
                        DataLabelsPaint = showDataLabels
                            ? new SolidColorPaint(DashColors.White.ToSKColor()) { StrokeThickness = 2 }
                            : null,
                        DataLabelsFormatter = point =>
                            showDataLabels
                                ? $"{point.Context.Series.Name} ({point.StackedValue?.Share:P2})"
                                : string.Empty,
                        DataLabelsPosition = LiveChartsCore.Measure.PolarLabelsPosition.Middle,
                        ToolTipLabelFormatter = point => $"{point.StackedValue?.Share:P2}"
                    };
                    series.Add(s);
                }
                else
                {
                    other += pages;
                }
            }

            if (other > 0)
            {
                var s = new PieSeries<double>
                {
                    Name = "{Other}",
                    Values = new[] { other },
                    DataLabelsPaint = new SolidColorPaint(DashColors.White.ToSKColor()) { StrokeThickness = 2 },
                    DataLabelsFormatter = point => $"{point.Context.Series.Name} ({point.StackedValue?.Share:P2})",
                    DataLabelsPosition = LiveChartsCore.Measure.PolarLabelsPosition.Middle,
                    ToolTipLabelFormatter = point => $"{point.StackedValue?.Share:P2}"
                };
                series.Add(s);
            }

            pieChart1.Series = series;
            pieChart1.LegendTextPaint = new SolidColorPaint(DBADashUser.SelectedTheme.ForegroundColor.ToSKColor());
            DBADashGUI.Charts.ChartLegends.SetConfigured(pieChart1, LiveChartsCore.Measure.LegendPosition.Bottom);
        }

        private static DataTable GetMemoryUsage(int instanceId, DateTime from, DateTime to)
        {
            using var cn = new SqlConnection(Common.ConnectionString);
            using var cmd = new SqlCommand("dbo.MemoryUsage_Get", cn) { CommandType = CommandType.StoredProcedure };
            using var da = new SqlDataAdapter(cmd);
            cmd.Parameters.AddWithValue("InstanceID", instanceId);
            cmd.Parameters.AddWithValue("FromDate", from);
            cmd.Parameters.AddWithValue("ToDate", to);
            var dt = new DataTable();
            da.Fill(dt);
            DateHelper.ConvertUTCToAppTimeZone(ref dt);
            return dt;
        }

        private void Dgv_CellContentClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;
            var row = (DataRowView)dgv.Rows[e.RowIndex].DataBoundItem;
            selectedClerk = (string)row["MemoryClerkType"];
            var dataProperty = dgv.Columns[e.ColumnIndex].DataPropertyName.ToLower();
            switch (dataProperty)
            {
                case "pages_kb":
                case "max_pages_kb":
                case "avg_pages_kb":
                case "min_pages_kb":
                    selectedCounter = "pages_kb";
                    selectedCounterAlias = selectedClerk + " - Pages KB";
                    break;

                case "virtual_memory_committed_kb":
                case "max_virtual_memory_committed_kb":
                case "avg_virtual_memory_committed_kb":
                case "min_virtual_memory_committed_kb":
                    selectedCounter = "virtual_memory_committed_kb";
                    selectedCounterAlias = selectedClerk + " - Virtual Memory Committed KB";
                    break;

                case "awe_allocated_kb":
                case "max_awe_allocated_kb":
                case "avg_awe_allocated_kb":
                case "min_awe_allocated_kb":
                    selectedCounter = "awe_allocated_kb";
                    selectedCounterAlias = selectedClerk + " - AWE Allocated KB";
                    break;

                case "shared_memory_reserved_kb":
                case "max_shared_memory_reserved_kb":
                case "avg_shared_memory_reserved_kb":
                case "min_shared_memory_reserved_kb":
                    selectedCounter = "shared_memory_reserved_kb";
                    selectedCounterAlias = selectedClerk + " - Shared Memory Reserved KB";
                    break;

                case "shared_memory_committed_kb":
                case "max_shared_memory_committed_kb":
                case "avg_shared_memory_committed_kb":
                case "min_shared_memory_committed_kb":
                    selectedCounter = "shared_memory_committed_kb";
                    selectedCounterAlias = selectedClerk + " - Shared Memory Committed KB";
                    break;

                default:
                    return;
            }
            switch (dataProperty)
            {
                case var _ when dataProperty.StartsWith("avg_"):
                    SetAggregation(avgToolStripMenuItem);
                    break;

                case var _ when dataProperty.StartsWith("min_"):
                    SetAggregation(minToolStripMenuItem);
                    break;

                default:
                    SetAggregation(maxToolStripMenuItem);
                    break;
            }
            if (isStackedDateGrouping)
            {
                ApplyDefaultDateGrouping(ChartViews.MemoryClerk);
            }
            ShowMemoryUsageForClerk();
        }

        private void ShowMemoryUsageForClerk()
        {
            if (string.IsNullOrEmpty(selectedClerk))
            {
                MessageBox.Show("Please select a memory clerk to view.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            ChartView = ChartViews.MemoryClerk;
            var (clerk, measure, name) = (selectedClerk, selectedCounter, selectedCounterAlias);
            // The clerk can be one that isn't among the largest
            DrawChart(chartClerk, measure, int.MaxValue, (table, periods, from, to, grouping) =>
            {
                var config = MemoryChart.GetClerkConfig(measure, from, to, grouping) with { SeriesNames = new Dictionary<string, string> { { measure, name } } };
                return (MemoryChart.GetClerk(table, measure, clerk), config, PeriodChart.GetBaseline(config, periods.Select(p => MemoryChart.GetClerk(p, measure, clerk)).ToList(), tsCompare.Average));
            });
        }

        private void ShowStackedMemoryUsage()
        {
            ChartView = ChartViews.Stacked;
            foreach (ToolStripMenuItem item in tsStacked.DropDownItems)
            {
                item.Checked = (string)item.Tag == stackedMeasure;
            }

            var measure = stackedMeasure;
            var alias = StackedMeasures.First(m => m.Measure == measure).Alias;
            var agg = tsAgg.Text;
            DrawChart(chartStacked, measure, StackedTopClerks, (table, periods, from, to, grouping) =>
            {
                var config = MemoryChart.GetConfig(measure, from, to, grouping) with { LegendPosition = LegendPosition.Right, YAxisLabel = grouping > 0 ? $"{alias} ({agg})" : alias };
                return (table, config, MemoryChart.GetTotalBaseline(config, periods, tsCompare.Average));
            });
        }

        /// <summary>The periods compared to, in UTC, and where they come from</summary>
        private (BaselineSource Source, List<(DateTime From, DateTime To)> Windows) GetCompareWindows(DateTime from, DateTime to)
        {
            // Only the median baseline can come from another instance or date
            var source = tsCompare.Selection == ComparePeriods.Baseline ? BaselineSources.For(InstanceID) : BaselineSource.Default;
            return (source, ComparePeriods.Windows(tsCompare.Selection, from, to, source));
        }

        /// <summary>Loads the memory clerks over time and in the periods compared to, and draws them</summary>
        /// <param name="top">How many clerks to have apart from the rest</param>
        /// <param name="build">Gets the chart from the clerks, those of each period, the dates it's for and the date grouping</param>
        private async void DrawChart(LiveChartsCore.SkiaSharpView.WinForms.CartesianChart chart, string measure, int top,
            Func<DataTable, IReadOnlyList<DataTable>, DateTime, DateTime, int, (DataTable Table, ChartConfiguration Config, List<ChartOverlayData> Baseline)> build)
        {
            tsAgg.Enabled = dateGrouping > 0;
            var version = ++chartVersion;
            try
            {
                loading.Show();
                var (instanceId, grouping, agg, from, to) = (InstanceID, dateGrouping, tsAgg.Text, DateRange.FromUTC, DateRange.ToUTC);
                var (source, windows) = GetCompareWindows(from, to);
                var fetch = Task.Run(() => GetMemoryClerkUsageStacked(instanceId, from, to, TimeSpan.Zero, grouping, agg, measure, top));
                // All of the clerks for the periods compared to, as it's their total that's drawn.  Snapshots aren't at the same second in each, so they are by the minute at least
                var periods = await Task.WhenAll(windows.Select(w => Task.Run(() => GetMemoryClerkUsageStacked(source.InstanceFor(instanceId), w.From, w.To, from - w.From, Math.Max(1, grouping), agg, measure, int.MaxValue))));
                var dt = await fetch;
                if (version != chartVersion || IsDisposed) return;
                if (dt.AsEnumerable().Select(r => r[MemoryChart.TimeColumn]).Distinct().Count() > MaxChartPoints)
                {
                    MessageBox.Show("Max Chart points exceeded.  Please select a narrower date range or increase the date grouping.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                var (table, config, baseline) = build(dt, periods, PeriodChart.First(dt, MemoryChart.TimeColumn, from.ToAppTimeZone()), to.ToAppTimeZone(), grouping);
                ChartHelper.UpdateChart(chart, table, config, baseline);
            }
            catch (Exception ex)
            {
                if (version == chartVersion && !IsDisposed) CommonShared.ShowExceptionDialog(ex, "Error loading memory usage");
            }
            finally
            {
                if (version == chartVersion && !IsDisposed) loading.Hide();
            }
        }

        /// <param name="shift">What to move the dates by, for a period compared to</param>
        private static DataTable GetMemoryClerkUsageStacked(int instanceId, DateTime from, DateTime to, TimeSpan shift, int dateGrouping, string agg, string measure, int top)
        {
            using var cn = new SqlConnection(Common.ConnectionString);
            using var cmd = new SqlCommand("dbo.MemoryClerkUsageStacked_Get", cn) { CommandType = CommandType.StoredProcedure };
            using var da = new SqlDataAdapter(cmd);
            cmd.Parameters.AddWithValue("InstanceID", instanceId);
            cmd.Parameters.AddWithValue("FromDate", from);
            cmd.Parameters.AddWithValue("ToDate", to);
            cmd.Parameters.AddWithValue("Mins", dateGrouping);
            cmd.Parameters.AddWithValue("Agg", agg);
            cmd.Parameters.AddWithValue("Measure", measure);
            cmd.Parameters.AddWithValue("Top", top);
            var dt = new DataTable();
            da.Fill(dt);
            PeriodChart.LineUp(dt, MemoryChart.TimeColumn, shift, Math.Max(1, dateGrouping), date => date.ToAppTimeZone());
            return dt;
        }

        private void TsStackedMeasure_Click(object sender, EventArgs e)
        {
            stackedMeasure = (string)((ToolStripMenuItem)sender).Tag;
            if (!isStackedDateGrouping)
            {
                // Max/Min per clerk summed into a stack doesn't represent total memory at any point in time - Avg does
                SetAggregation(avgToolStripMenuItem);
                ApplyDefaultDateGrouping(ChartViews.Stacked);
            }
            ShowStackedMemoryUsage();
        }

        private void TsExcel_Click(object sender, EventArgs e)
        {
            dgv.ExportToExcel();
        }

        private void TsCopy_Click(object sender, EventArgs e)
        {
            dgv.CopyGrid();
        }

        private void TsRefresh_Click(object sender, EventArgs e)
        {
            RefreshData();
        }

        private void RefreshConfig()
        {
            var dt = GetMemoryConfig();
            dgvConfig.DataSource = new DataView(dt);
            dgvConfig.Columns[0].Width = 400;
            dgvConfig.Columns[1].Width = 150;
            isConfigRefreshed = true;
        }

        private void RefreshCounters()
        {
            if (MemoryCounters == null || MemoryCounters.Count == 0)
            {
                MemoryCounters = GetMemoryCounters();
            }
            performanceCounterSummaryGrid1.Counters = MemoryCounters;
            performanceCounterSummaryGrid1.InstanceID = InstanceID;
            performanceCounterSummaryGrid1.RefreshData();
        }

        private DataTable GetMemoryConfig()
        {
            using var cn = new SqlConnection(Common.ConnectionString);
            using var cmd = new SqlCommand("dbo.MemoryConfig_Get", cn) { CommandType = CommandType.StoredProcedure };
            using var da = new SqlDataAdapter(cmd);
            cmd.Parameters.AddWithValue("InstanceID", InstanceID);
            var dt = new DataTable();
            da.Fill(dt);
            return dt;
        }

        private List<int> GetMemoryCounters()
        {
            var Counters = new List<int>();
            using var cn = new SqlConnection(Common.ConnectionString);
            using var cmd = new SqlCommand("dbo.MemoryCounters_Get", cn) { CommandType = CommandType.StoredProcedure };
            cn.Open();
            cmd.Parameters.AddWithValue("InstanceID", InstanceID);
            using var rdr = cmd.ExecuteReader();

            while (rdr.Read())
            {
                Counters.Add(rdr.GetInt32(0));
            }

            return Counters;
        }

        private void Tab1_SelectedIndexChanged(object sender, EventArgs e)
        {
            RefreshCurrentTab();
        }

        private void Dgv_CellMouseEnter(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex >= 0)
            {
                var toolTip = (string)((DataRowView)dgv.Rows[e.RowIndex].DataBoundItem)["MemoryClerkDescription"];
                dgvToolTip.SetToolTip(dgv, toolTip);
            }
        }

        private void MemoryUsage_Load(object sender, EventArgs e)
        {
            performanceCounterSummaryGrid1.ObjectLink = false;
            performanceCounterSummaryGrid1.InstanceLink = false;
            performanceCounterSummaryGrid1.CounterLink = false;
            performanceCounterSummaryGrid1.AddLink = false;
            performanceCounterSummaryGrid1.CounterSelected += PerformanceCounterSummaryGrid1_CounterSelected;
            DateHelper.AddDateGroups(tsDateGroup, TsDateGroup_Click);
        }

        private void TsDateGroup_Click(object sender, EventArgs e)
        {
            var ts = (ToolStripMenuItem)sender;
            dateGrouping = Convert.ToInt32(ts.Tag);
            isStackedDateGrouping = ChartView == ChartViews.Stacked;
            tsDateGroup.Text = DateHelper.DateGroupString(dateGrouping);
            previousDurationMins = DateRange.DurationMins;
            RefreshClerkLineChart();
        }

        private void PerformanceCounterSummaryGrid1_CounterSelected(object sender, PerformanceCounterSummaryGrid.CounterSelectedEventArgs e)
        {
            performanceCounters1.SetCounters(new[]
            {
                new Counter
                {
                    CounterID = e.CounterID,
                    CounterName = e.CounterName,
                    ObjectName = e.ObjectName,
                    InstanceName = e.InstanceName
                }
            });
            ChartView = ChartViews.PerformanceCounter;
            RefreshPerformanceChart();
        }

        private void TsAGG_Click(object sender, EventArgs e)
        {
            SetAggregation(sender as ToolStripMenuItem);
            RefreshClerkLineChart();
        }

        private void SetAggregation(ToolStripMenuItem menuItem)
        {
            avgToolStripMenuItem.Checked = avgToolStripMenuItem == menuItem;
            maxToolStripMenuItem.Checked = maxToolStripMenuItem == menuItem;
            minToolStripMenuItem.Checked = minToolStripMenuItem == menuItem;
            tsAgg.Text = menuItem.Text;
        }

        private void TsPieChart_Click(object sender, EventArgs e)
        {
            ChartView = ChartViews.Pie;
            // The pie is only drawn by RefreshClerks when it's the current view.  If clerks were already loaded while another view was active, draw it from the grid's data
            if (isClerksRefreshed && dgv.DataSource is DataView { Table: not null } dv)
            {
                var dt = dv.Table;
                ShowPie(ref dt);
            }
            else
            {
                RefreshCurrentTab();
            }
        }
    }
}