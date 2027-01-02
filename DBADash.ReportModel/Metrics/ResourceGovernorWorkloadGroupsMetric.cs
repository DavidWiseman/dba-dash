using DBADashGUI.Charts;
using DBADashGUI.Performance;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using System.Collections.Generic;

namespace DBADashGUI
{
    /// <summary>
    /// Used by ResourceGovernorWorkloadGroupsMetrics to store the state of the user control for serialization
    /// </summary>
    public class ResourceGovernorWorkloadGroupsMetric : IMetric
    {
        public static readonly List<string> DefaultMetrics = ["cpu_cores", "requests_per_min"];

        /// <summary>What there is to choose from: columns of the procedure</summary>
        public static readonly IReadOnlyList<string> AllMetrics =
        [
            "cpu_cores", "cpu_percent", "cpu_share_percent", "requests_per_min", "queued_request_count_per_min",
            "cpu_limit_violations_per_min", "lock_waits_per_min", "lock_wait_time_ms_per_sec", "query_optimizations_per_min", "suboptimal_plan_generation_count_per_min",
            "reduced_memgrant_count_per_min", "cpu_usage_preemptive_ms_per_min", "tempdb_data_limit_violations_per_min", "avg_active_request_count", "avg_queued_request_count",
            "avg_blocked_task_count", "avg_active_parallel_thread_count", "avg_tempdb_data_space_kb"
        ];

        public IMetric.MetricTypes MetricType => IMetric.MetricTypes.ResourceGovernorWorkloadGroups;

        public bool ShowTable { get; set; } = true;

        [JsonConverter(typeof(StringEnumConverter))]
        public ChartTypes ChartType { get; set; } = ChartTypes.StackedArea;

        public List<string> MetricsToDisplay { get; set; } = [.. DefaultMetrics];

        public Dictionary<string, float> RowPercentages { get; set; } = new();
    }
}