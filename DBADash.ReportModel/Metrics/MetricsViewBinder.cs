using DBADashGUI.Performance;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace DBADashGUI
{
    /// <summary>
    /// Saves the types in a saved view as though they were still in the Windows app's own assembly, and finds them where they are now.
    /// A saved view names the assembly of each type, so without this the views already in the repository wouldn't load, and one
    /// saved here wouldn't load in an older version of the app sharing the repository.
    /// Anyone who can save a view chooses the names in it, so only the types that views are made of are ever created.
    /// </summary>
    public sealed partial class MetricsViewBinder : DefaultSerializationBinder
    {
        /// <summary>The Windows app's assembly (DBADash.exe), where the types were</summary>
        private const string AppAssemblyName = "DBADash";

        /// <summary>The Windows app's name for <see cref="MetricsView"/></summary>
        private const string ViewTypeName = "DBADashGUI.MetricsSavedView";

        private static readonly Dictionary<string, Type> Types = new[]
        {
            typeof(PerformanceCounterMetric), typeof(Counter), typeof(CPUMetric), typeof(IOMetric), typeof(WaitMetric), typeof(BlockingMetric), typeof(ObjectExecutionMetric),
            typeof(ResourceGovernorResourcePoolMetric), typeof(ResourceGovernorWorkloadGroupsMetric)
        }.ToDictionary(t => t.FullName).Append(KeyValuePair.Create(ViewTypeName, typeof(MetricsView))).ToDictionary();

        public override void BindToName(Type serializedType, out string assemblyName, out string typeName)
        {
            base.BindToName(serializedType, out assemblyName, out typeName);
            if (serializedType == typeof(MetricsView)) typeName = ViewTypeName;
            if (serializedType.Assembly == typeof(MetricsView).Assembly) assemblyName = AppAssemblyName;
        }

        public override Type BindToType(string assemblyName, string typeName) =>
            assemblyName == AppAssemblyName && Types.TryGetValue(typeName, out var type) ? type
            : RowPercentages().IsMatch(typeName) ? typeof(Dictionary<string, float>)
            : throw new JsonSerializationException($"{typeName} isn't part of a saved view.");

        /// <summary>The heights of the resource governor charts.  The assembly it names depends on the version of .NET</summary>
        [GeneratedRegex(@"^System\.Collections\.Generic\.Dictionary`2\[\[System\.String, [^\[\]]+\],\[System\.Single, [^\[\]]+\]\]\z")]
        private static partial Regex RowPercentages();
    }
}
