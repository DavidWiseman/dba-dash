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
            view.Metrics = (view.Metrics ?? new List<IMetric>()).Where(m => m != null).ToList();
            return view;
        }

        /// <summary>A copy to change, where what is shown has to stay as it is</summary>
        public static T Copy<T>(T metric) where T : IMetric => (T)Deserialize(new MetricsView { Metrics = { metric } }.Serialize()).Metrics[0];
    }
}
