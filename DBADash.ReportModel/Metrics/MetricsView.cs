using DBADashGUI.Performance;
using Newtonsoft.Json;
using System.Collections.Generic;
using System.Linq;

namespace DBADashGUI
{
    /// <summary>
    /// What is saved for a view of the Metrics tab: its charts, and whether the list of counters is shown.  The JSON is the same whichever front
    /// end saves it, so a view saved in one opens in the other.
    /// </summary>
    public sealed class MetricsView
    {
        public List<IMetric> Metrics { get; set; } = new();

        public bool ShowGrid { get; set; } = true;

        /// <summary>The type of view.  Only written, as it always has been</summary>
        public string Type => "Metric";

        private static readonly MetricsViewBinder Binder = new();

        public string Serialize() => JsonConvert.SerializeObject(this, Formatting.Indented, new JsonSerializerSettings
        {
            TypeNameHandling = TypeNameHandling.Objects,
            SerializationBinder = Binder,
            TypeNameAssemblyFormatHandling = TypeNameAssemblyFormatHandling.Simple
        });

        /// <summary>Fails with a <see cref="JsonException"/> if it isn't a view, or has something in it that views don't</summary>
        public static MetricsView Deserialize(string json)
        {
            var view = JsonConvert.DeserializeObject<MetricsView>(json, new JsonSerializerSettings
            {
                TypeNameHandling = TypeNameHandling.Objects,
                SerializationBinder = Binder,
                ObjectCreationHandling = ObjectCreationHandling.Replace
            }) ?? throw new JsonSerializationException("The saved view is empty.");
            view.Metrics = WithoutNulls(view.Metrics);
            // Neither app saves these as null, but anyone can write a view
            foreach (var metric in view.Metrics)
            {
                switch (metric)
                {
                    case PerformanceCounterMetric counters:
                        counters.Counters = WithoutNulls(counters.Counters);
                        break;
                    case ResourceGovernorResourcePoolMetric pools:
                        pools.MetricsToDisplay = WithoutNulls(pools.MetricsToDisplay);
                        pools.RowPercentages ??= new Dictionary<string, float>();
                        break;
                    case ResourceGovernorWorkloadGroupsMetric groups:
                        groups.MetricsToDisplay = WithoutNulls(groups.MetricsToDisplay);
                        groups.RowPercentages ??= new Dictionary<string, float>();
                        break;
                }
            }
            return view;
        }

        private static List<T> WithoutNulls<T>(List<T> list) where T : class => (list ?? new List<T>()).Where(i => i != null).ToList();

        /// <summary>A copy to change, where what is shown has to stay as it is</summary>
        public static T Copy<T>(T metric) where T : IMetric => (T)Deserialize(new MetricsView { Metrics = { metric } }.Serialize()).Metrics[0];
    }
}
