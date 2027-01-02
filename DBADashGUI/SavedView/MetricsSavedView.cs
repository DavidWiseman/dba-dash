using DBADashGUI.Performance;
using System.Collections.Generic;

namespace DBADashGUI
{
    /// <summary>
    /// A saved view that combines multiple IMetric charts to display.  Saved as <see cref="MetricsView"/>, which the web app shares
    /// </summary>
    internal class MetricsSavedView : SavedView
    {
        public List<IMetric> Metrics { get; set; }

        public bool ShowGrid { get; set; }

        public override ViewTypes Type => ViewTypes.Metric;

        public override string Serialize()
        {
            return new MetricsView { Metrics = Metrics, ShowGrid = ShowGrid }.Serialize();
        }

        public static MetricsSavedView Deserialize(string json)
        {
            var view = MetricsView.Deserialize(json);
            return new MetricsSavedView { Metrics = view.Metrics, ShowGrid = view.ShowGrid };
        }

        public static Dictionary<string, string> GetSavedViews(int UserID)
        {
            return SavedView.GetSavedViews(ViewTypes.Metric, UserID);
        }
    }
}