using System;
using System.Collections.Generic;
using System.Linq;

namespace DBADash.Reports
{
    /// <summary>What the execution stats chart can show: of objects, or of the statements that query stats are collected for</summary>
    public static class ExecutionStatsMeasures
    {
        /// <param name="Key">The @Measure of dbo.ObjectExecutionStats_Get</param>
        public sealed record ObjectMeasure(string Key, string Name);

        /// <param name="Key">What it is saved as</param>
        /// <param name="Measure">@Measure of dbo.QueryStatsCharts_Get</param>
        /// <param name="Units">@Units of dbo.QueryStatsCharts_Get</param>
        /// <param name="Divisor">The procedure returns CPU and duration in ms.  Totals are shown in seconds, as those of objects are</param>
        public sealed record QueryMeasure(string Key, string Name, string Measure, string Units, double Divisor = 1);

        public static readonly IReadOnlyList<ObjectMeasure> Objects = new ObjectMeasure[]
        {
            new("TotalDuration", "Total Duration"),
            new("duration_ms_per_sec", "Duration (ms/sec)"),
            new("AvgDuration", "Avg Duration"),
            new("TotalCPU", "Total CPU"),
            new("cpu_ms_per_sec", "CPU (ms/sec)"),
            new("AvgCPU", "Avg CPU"),
            new("ExecutionCount", "Execution Count"),
            new("ExecutionsPerMin", "Executions Per Min"),
            new("MaxExecutionsPerMin", "Max Executions Per Min"),
            new("TotalLogicalReads", "Total Logical Reads"),
            new("AvgLogicalReads", "Avg Logical Reads"),
            new("TotalPhysicalReads", "Total Physical Reads"),
            new("AvgPhysicalReads", "Avg Physical Reads"),
            new("TotalWrites", "Total Writes"),
            new("AvgWrites", "Avg Writes")
        };

        public static readonly IReadOnlyList<QueryMeasure> Queries = new QueryMeasure[]
        {
            new("CPU_PerSecond", "CPU (ms/sec)", "CPU", "PerSecond"),
            new("Duration_PerSecond", "Duration (ms/sec)", "Duration", "PerSecond"),
            new("Executions_PerSecond", "Executions/sec", "Executions", "PerSecond"),
            new("Reads_PerSecond", "Logical Reads/sec", "Reads", "PerSecond"),
            new("Writes_PerSecond", "Logical Writes/sec", "Writes", "PerSecond"),
            new("CPU_Total", "Total CPU", "CPU", "Total", 1000),
            new("Duration_Total", "Total Duration", "Duration", "Total", 1000),
            new("Executions_Total", "Execution Count", "Executions", "Total"),
            new("Reads_Total", "Total Logical Reads", "Reads", "Total"),
            new("Writes_Total", "Total Logical Writes", "Writes", "Total")
        };

        /// <summary>The first of them if it isn't one</summary>
        public static ObjectMeasure FindObject(string key) => Objects.FirstOrDefault(m => m.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) ?? Objects[0];

        /// <inheritdoc cref="FindObject"/>
        public static QueryMeasure FindQuery(string key) => Queries.FirstOrDefault(m => m.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) ?? Queries[0];
    }
}
