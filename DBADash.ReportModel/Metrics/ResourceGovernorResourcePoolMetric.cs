using DBADashGUI.Charts;
using DBADashGUI.Performance;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using System.Collections.Generic;

namespace DBADashGUI
{
    /// <summary>
    /// Used by ResourceGovernorResourcePools to store the state of the user control for serialization
    /// </summary>
    public class ResourceGovernorResourcePoolMetric : IMetric
    {
        public static readonly List<string> DefaultMetrics = ["cpu_percent", "cpu_cap_utilization_percent", "read_mb_per_sec"];

        /// <summary>What there is to choose from: columns of the procedure</summary>
        public static readonly IReadOnlyList<string> AllMetrics =
        [
            "cpu_usage_ms", "cpu_cores", "cpu_percent", "cpu_share_percent", "cpu_cap_utilization_percent",
            "cpu_cap_near_threshold_percent", "memgrant_count_per_min", "memgrant_timeout_count_per_min", "out_of_memory_count_per_min", "read_io_queued_per_min",
            "read_io_issued_per_min", "read_io_completed_per_min", "read_io_throttled_per_min", "read_mb_per_sec", "read_io_stall_ms_per_min",
            "read_io_stall_queued_ms_per_min", "write_io_queued_per_min", "write_io_issued_per_min", "write_io_completed_per_min", "write_io_throttled_per_min",
            "write_mb_per_sec", "write_io_stall_ms_per_min", "write_io_stall_queued_ms_per_min", "io_issue_delay_ms_per_min", "io_issue_delay_non_throttled_ms_per_min",
            "cpu_delayed_ms_per_min", "cpu_active_ms_per_min", "cpu_violation_delay_ms_per_min", "cpu_violation_sec_per_min", "cpu_usage_preemptive_ms_per_min"
        ];

        public IMetric.MetricTypes MetricType => IMetric.MetricTypes.ResourceGovernorResourcePools;

        public bool ShowTable { get; set; } = true;

        [JsonConverter(typeof(StringEnumConverter))]
        public ChartTypes ChartType { get; set; } = ChartTypes.StackedArea;

        public List<string> MetricsToDisplay { get; set; } = [.. DefaultMetrics];

        public Dictionary<string, float> RowPercentages { get; set; } = new();
    }
}