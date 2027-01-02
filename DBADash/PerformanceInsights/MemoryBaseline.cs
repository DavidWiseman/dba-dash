using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;

namespace DBADash.PerformanceInsights
{
    /// <summary>What the memory clerks of dbo.MemoryUsage_Get had in the periods they are compared to</summary>
    public static class MemoryBaseline
    {
        public const string AvgPages = "avg_pages_kb";
        public const string ComparePrefix = "compare_";
        public const string DiffPrefix = "diff_";

        private const string Clerk = "MemoryClerkType";
        private static readonly string[] Aggregates = { "avg_", "max_", "min_" };

        /// <summary>
        /// Adds compare_ and diff_ columns for the average pages: the median of the periods that the clerk is in, and the change from it as a
        /// fraction.  The procedure has the clerks of a period's last snapshot, and their averages are of the snapshots that they are in.  A clerk
        /// that isn't there could have been earlier in the period, so it isn't taken to have had none.
        /// A clerk that is only in those periods is added to the end, with nothing in the latest snapshot.
        /// </summary>
        /// <param name="periods">The summary for each of the periods</param>
        public static void Add(DataTable summary, IReadOnlyList<DataTable> periods)
        {
            summary.Columns.Add(ComparePrefix + AvgPages, typeof(double));
            summary.Columns.Add(DiffPrefix + AvgPages, typeof(double));
            var before = periods.SelectMany(p => p.Rows.Cast<DataRow>()).ToLookup(r => (string)r[Clerk]);

            // With nothing at all now, it wasn't collected
            if (summary.Rows.Count > 0) AddMissing(summary, before);
            foreach (DataRow row in summary.Rows)
            {
                var values = before[(string)row[Clerk]].Select(r => Convert.ToDouble(r[AvgPages])).ToList();
                if (values.Count == 0) continue;
                var compare = BaselinePeriods.Median(values);
                row[ComparePrefix + AvgPages] = compare;
                if (compare > 0 && row[AvgPages] != DBNull.Value) row[DiffPrefix + AvgPages] = (Convert.ToDouble(row[AvgPages]) - compare) / compare;
            }
        }

        private static void AddMissing(DataTable summary, ILookup<string, DataRow> before)
        {
            var there = summary.Rows.Cast<DataRow>().Select(r => (string)r[Clerk]).ToHashSet();
            var latest = summary.Rows[0];
            foreach (var clerk in before.Where(b => !there.Contains(b.Key)))
            {
                var row = summary.NewRow();
                foreach (var column in clerk.First().Table.Columns.Cast<DataColumn>().Select(c => c.ColumnName).Where(summary.Columns.Contains))
                {
                    row[column] = Aggregates.Any(a => column.StartsWith(a, StringComparison.Ordinal)) ? DBNull.Value
                        : column.EndsWith("_kb", StringComparison.Ordinal) || column == "Pct" ? 0
                        : column == "SnapshotDate" ? latest[column]
                        : clerk.First()[column];
                }
                summary.Rows.Add(row);
            }
        }
    }
}
