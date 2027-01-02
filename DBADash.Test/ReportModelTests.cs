using DBADashGUI;
using DBADashGUI.CustomReports;
using DBADashGUI.Performance;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;

namespace DBADash.Test
{
    /// <summary>
    /// The report definitions shared by the front ends.  What's saved in the repository has to go on loading, and to be saved in a way
    /// the versions of the GUI already using the repository can load.
    /// </summary>
    [TestClass]
    public class ReportModelTests
    {
        private static readonly JsonSerializerSettings LoadSettings = new() { SerializationBinder = new SimpleBinder(), TypeNameHandling = TypeNameHandling.Auto };

        /// <summary>A customized report as GUI versions before the shared project saved it</summary>
        private const string SavedReport = """
            {
              "AppliesTo": "RegularOnly",
              "ReportName": "Test",
              "CustomReportResults": {
                "0": {
                  "Columns": {
                    "Url": { "Link": { "$type": "UrlLinkColumnInfo", "TargetColumn": "Url" }, "Width": 50, "Visible": true, "DisplayIndex": 1 },
                    "Text": { "Link": { "$type": "TextLinkColumnInfo", "TargetColumn": "Text", "TextHandling": "SQL" } },
                    "Plan": { "Link": { "$type": "QueryPlanLinkColumnInfo", "TargetColumn": "Plan" } },
                    "Drill": { "Link": { "$type": "DrillDownLinkColumnInfo", "ReportProcedureName": "Other", "ColumnToParameterMap": { "@A": "Drill" }, "DrillDownMode": "ExistingWindow" } },
                    "Instance": { "Link": { "$type": "NavigateTreeLinkColumnInfo", "InstanceColumn": "Instance", "DatabaseColumn": "DB", "Tab": "SlowQueries" } },
                    "Value": {
                      "Highlighting": {
                        "Rules": [
                          { "BackColor": "Red", "ForeColor": "", "Font": "Segoe UI, 9pt, style=Bold", "RelativeFontStyle": "Bold, Italic", "Status": "Warning", "Value1": "1", "ConditionType": "Equals" }
                        ],
                        "TargetColumn": "Value"
                      }
                    }
                  }
                }
              },
              "Charts": [
                { "Config": { "$type": "PieChartConfiguration" }, "TableIndex": 0 },
                { "Metric": { "$type": "CPUMetric", "AggregateType": "Max" } },
                { "Metric": { "$type": "WaitMetric", "WaitType": "LCK%" } }
              ],
              "Pickers": [
                { "ParameterName": "@A", "Name": "A", "PickerItems": { "1": "One" } },
                { "$type": "DBPicker", "StoredProcedureName": "dbo.List", "ValueColumn": "V", "ParameterName": "@B", "Name": "B" }
              ]
            }
            """;

        [TestMethod]
        public void SavedReport_StillLoads()
        {
            var report = JsonConvert.DeserializeObject<CustomReport>(SavedReport, LoadSettings)!;

            Assert.AreEqual(CustomReport.InstanceApplicability.RegularOnly, report.AppliesTo);
            var columns = report.CustomReportResults[0].Columns;
            Assert.AreEqual("Url", ((UrlLinkColumnInfo)columns["Url"].Link).TargetColumn);
            Assert.AreEqual(DBADashGUI.SchemaCompare.CodeEditorModes.SQL, ((TextLinkColumnInfo)columns["Text"].Link).TextHandling);
            Assert.IsInstanceOfType<QueryPlanLinkColumnInfo>(columns["Plan"].Link);
            Assert.AreEqual(DrillDownMode.ExistingWindow, ((DrillDownLinkColumnInfo)columns["Drill"].Link).DrillDownMode);
            Assert.AreEqual(Tabs.SlowQueries, ((NavigateTreeLinkColumnInfo)columns["Instance"].Link).Tab);
            var rule = columns["Value"].Highlighting.Rules.Single();
            Assert.AreEqual("Segoe UI, 9pt, style=Bold", rule.Font);
            Assert.AreEqual(ReportFontStyle.Bold | ReportFontStyle.Italic, rule.RelativeFontStyle);
            Assert.AreEqual(DBADashStatus.DBADashStatusEnum.Warning, rule.Status);
            Assert.IsInstanceOfType<DBADashGUI.Charts.PieChartConfiguration>(report.Charts[0].Config);
            Assert.AreEqual(IMetric.AggregateTypes.Max, ((CPUMetric)report.Charts[1].Metric).AggregateType);
            Assert.AreEqual("LCK%", ((WaitMetric)report.Charts[2].Metric).WaitType);
            Assert.AreEqual("dbo.List", ((DBPicker)report.Pickers[1]).StoredProcedureName);
        }

        [TestMethod]
        public void SavedReport_IsSavedAsItWas()
        {
            var saved = JObject.Parse(JsonConvert.DeserializeObject<CustomReport>(SavedReport, LoadSettings)!.Serialize());

            // Everything that was there is there still, and as it was.  Saving adds the settings the older report didn't have.
            foreach (var value in JObject.Parse(SavedReport).Descendants().OfType<JValue>())
            {
                Assert.IsTrue(JToken.DeepEquals(value, saved.SelectToken(value.Path)), $"{value.Path}: {saved.SelectToken(value.Path)}, was {value}");
            }
        }

        [TestMethod]
        public void SystemReports_LoadAsTheyWereSaved()
        {
            var reports = new SystemReports();
            Assert.AreNotEqual(0, reports.Count);
            foreach (var report in reports)
            {
                var loaded = (CustomReport)JsonConvert.DeserializeObject(report.Serialize(), report.GetType(), LoadSettings)!;

                // Compared from the first load on: a null isn't saved, so it comes back as the property's default
                var json = loaded.Serialize();
                Assert.AreEqual(json, ((CustomReport)JsonConvert.DeserializeObject(json, report.GetType(), LoadSettings)!).Serialize(), report.ReportName);
                CollectionAssert.AreEqual(LinkTypes(report), LinkTypes(loaded), report.ReportName);
            }
        }

        private static List<string> LinkTypes(CustomReport report) =>
            report.CustomReportResults.SelectMany(r => r.Value.Columns).Where(c => c.Value.Link != null).Select(c => c.Key + ": " + c.Value.Link.GetType()).ToList();

        [TestMethod]
        public void EveryLinkType_IsFoundByName()
        {
            var types = typeof(LinkColumnInfo).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(LinkColumnInfo)) && !t.IsAbstract).ToList();
            Assert.AreNotEqual(0, types.Count);
            var binder = new SimpleBinder();
            foreach (var type in types)
            {
                binder.BindToName(type, out var assemblyName, out var typeName);
                Assert.IsNull(assemblyName);
                Assert.AreEqual(type, binder.BindToType(assemblyName, typeName));
            }
        }

        /// <summary>A saved view of metric charts names the assembly its types were in - the Windows app's</summary>
        [TestMethod]
        public void MetricsInSavedView_KeepTheirAssembly()
        {
            const string saved = """[{"$type":"DBADashGUI.PerformanceCounterMetric, DBADash","Counters":[{"$type":"DBADashGUI.Performance.Counter, DBADash","CounterName":"Batch Requests/sec","Avg":true}]},{"$type":"DBADashGUI.IOMetric, DBADash","Drive":"C:"}]""";
            var settings = new JsonSerializerSettings
            {
                TypeNameHandling = TypeNameHandling.Objects,
                SerializationBinder = new MetricsViewBinder(),
                ObjectCreationHandling = ObjectCreationHandling.Replace
            };

            var metrics = JsonConvert.DeserializeObject<List<IMetric>>(saved, settings)!;

            Assert.AreEqual("Batch Requests/sec", ((PerformanceCounterMetric)metrics[0]).Counters.Single().CounterName);
            Assert.AreEqual("C:", ((IOMetric)metrics[1]).Drive);
            var types = JArray.Parse(JsonConvert.SerializeObject(metrics, settings)).SelectTokens("$..$type").Select(t => (string)t!).ToList();
            CollectionAssert.AreEquivalent(new[] { "DBADashGUI.PerformanceCounterMetric, DBADash", "DBADashGUI.Performance.Counter, DBADash", "DBADashGUI.IOMetric, DBADash" }, types);
        }

        /// <summary>As the Windows app saved it before the web app had views</summary>
        private const string SavedView = """
            {
              "$type": "DBADashGUI.MetricsSavedView, DBADash",
              "Metrics": [
                {
                  "$type": "DBADashGUI.PerformanceCounterMetric, DBADash", "CounterName": "Batch Requests/sec", "Title": "Mine",
                  "Counters": [
                    { "$type": "DBADashGUI.Performance.Counter, DBADash", "Avg": true, "Max": true, "Min": false, "Total": false, "SampleCount": false, "Current": false, "ObjectName": "SQL Statistics", "CounterName": "Batch Requests/sec", "InstanceName": "" },
                    { "$type": "DBADashGUI.Performance.Counter, DBADash", "Min": true, "ObjectName": "Memory Manager", "CounterName": "Total Server Memory (KB)", "InstanceName": "" }
                  ],
                  "LegendPosition": 2, "ChartType": 1, "AggregateType": 1, "MetricType": 0
                },
                { "$type": "DBADashGUI.ResourceGovernorResourcePoolMetric, DBADash", "MetricsToDisplay": [ "cpu_percent" ], "ShowTable": true }
              ],
              "ShowGrid": false,
              "Type": "Metric"
            }
            """;

        [TestMethod]
        public void SavedView_OpensAndSavesAsItWas()
        {
            var view = MetricsView.Deserialize(MetricsView.Deserialize(SavedView).Serialize());
            Assert.IsFalse(view.ShowGrid);
            var counters = (PerformanceCounterMetric)view.Metrics[0];
            Assert.AreEqual("Mine", counters.Title);
            CollectionAssert.AreEqual(new[] { "Avg", "Max" }, counters.GetAggregates(counters.Counters[0]).ToArray(), "All that were chosen of the first");
            CollectionAssert.AreEqual(new[] { "Min" }, counters.GetAggregates(counters.Counters[1]).ToArray());
            CollectionAssert.AreEqual(new[] { "cpu_percent" }, ((ResourceGovernorResourcePoolMetric)view.Metrics[1]).MetricsToDisplay);
            StringAssert.Contains(view.Serialize(), "\"$type\": \"DBADashGUI.MetricsSavedView, DBADash\"");
        }

        [TestMethod]
        public void SavedView_OfOneCounterStillOpens()
        {
            var view = MetricsView.Deserialize("""{"$type":"DBADashGUI.MetricsSavedView, DBADash","Metrics":[{"$type":"DBADashGUI.PerformanceCounterMetric, DBADash","CounterName":"SQL Statistics\\Batch Requests/sec","AggregateType":"Max"}]}""");
            var counters = (PerformanceCounterMetric)view.Metrics.Single();
            Assert.AreEqual(@"SQL Statistics\Batch Requests/sec", counters.Counters.Single().FullName);
            CollectionAssert.AreEqual(new[] { "Max" }, counters.GetAggregates(counters.Counters[0]).ToArray());
        }

        [TestMethod]
        public void SavedView_NullsAreLeftOut()
        {
            var view = MetricsView.Deserialize("""
                {"$type":"DBADashGUI.MetricsSavedView, DBADash","Metrics":[null,
                {"$type":"DBADashGUI.PerformanceCounterMetric, DBADash","Counters":null},
                {"$type":"DBADashGUI.PerformanceCounterMetric, DBADash","Title":" ","Counters":[null,{"$type":"DBADashGUI.Performance.Counter, DBADash","ObjectName":"A","CounterName":"B","InstanceName":""}]},
                {"$type":"DBADashGUI.ResourceGovernorResourcePoolMetric, DBADash","MetricsToDisplay":null,"RowPercentages":null},
                {"$type":"DBADashGUI.ResourceGovernorWorkloadGroupsMetric, DBADash","MetricsToDisplay":[null,"cpu_cores"],"RowPercentages":null}]}
                """);
            Assert.AreEqual(4, view.Metrics.Count);
            Assert.AreEqual(0, ((PerformanceCounterMetric)view.Metrics[0]).Counters.Count);
            Assert.AreEqual(@"A\B", ((PerformanceCounterMetric)view.Metrics[1]).Counters.Single().FullName);
            Assert.AreEqual(@"A\B", ((PerformanceCounterMetric)view.Metrics[1]).GetTitle(), "A blank title is as good as none");
            Assert.IsTrue(view.Metrics[2] is ResourceGovernorResourcePoolMetric { MetricsToDisplay.Count: 0, RowPercentages: not null });
            CollectionAssert.AreEqual(new[] { "cpu_cores" }, ((ResourceGovernorWorkloadGroupsMetric)view.Metrics[3]).MetricsToDisplay);
        }

        [TestMethod]
        public void SavedView_OnlyHasWhatViewsAreMadeOf()
        {
            foreach (var type in new[] { "System.IO.FileInfo, System.IO.FileSystem", "DBADashGUI.CustomReports.CustomReport, DBADash", "System.Collections.Generic.Dictionary`2[[System.String, mscorlib],[System.Object, mscorlib]], mscorlib" })
            {
                Assert.ThrowsExactly<JsonSerializationException>(() => MetricsView.Deserialize($$"""{"$type":"DBADashGUI.MetricsSavedView, DBADash","Metrics":[{"$type":"{{type}}"}]}"""), type);
            }
        }

        [TestMethod]
        public void ResourceGovernorRowHeights_AreKept()
        {
            var heights = new Dictionary<string, float> { ["cpu_percent"] = 40 };
            CollectionAssert.AreEqual(heights, MetricsView.Copy(new ResourceGovernorResourcePoolMetric { RowPercentages = heights }).RowPercentages);
        }

        /// <summary>The definitions are for any front end, including ones that run where there is no desktop</summary>
        [TestMethod]
        public void Model_HasNoUserInterfaceReferences()
        {
            string[] ui = { "System.Windows.Forms", "PresentationFramework", "PresentationCore", "WindowsBase", "System.Drawing.Common", "DBADashSharedGUI", "DBADash.Viewers.GUI" };
            var references = typeof(CustomReport).Assembly.GetReferencedAssemblies().Select(a => a.Name).Intersect(ui, StringComparer.OrdinalIgnoreCase).ToList();
            Assert.AreEqual(0, references.Count, string.Join(", ", references));
        }
    }
}
