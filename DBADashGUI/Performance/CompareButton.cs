using DBADashGUI.Charts;
using System;
using System.ComponentModel;
using System.Linq;
using System.Windows.Forms;

namespace DBADashGUI.Performance
{
    /// <summary>
    /// The toolbar button for what to compare a chart to: one of the <see cref="ComparePeriods.Options"/>, drawn over the chart as a dashed line
    /// lined up with the period viewed, and whether that's over time or a straight line at its average.  The median baseline can come from another
    /// server or date - see <see cref="BaselineSources"/>.
    /// </summary>
    internal sealed class CompareButton : ToolStripDropDownButton
    {
        private readonly Func<int> getInstanceId;
        private readonly ToolStripMenuItem mnuSource = new("Another Server or Date...");
        private readonly ToolStripMenuItem mnuAverage = new("Show Baseline as Average") { CheckOnClick = true };
        private readonly RefreshWhenShown sourceRefresh;

        /// <summary>What to compare to was chosen, or its baseline now comes from somewhere else.  The periods have to be read</summary>
        public event EventHandler SelectionChanged;

        /// <summary>Only how the periods are drawn was changed</summary>
        public event EventHandler AverageChanged;

        /// <param name="owner">What the chart is in.  It isn't refreshed for a change made elsewhere until it's on screen</param>
        /// <param name="instanceId">The instance viewed</param>
        public CompareButton(Control owner, Func<int> instanceId)
        {
            getInstanceId = instanceId;
            Image = Properties.Resources.Baseline_16x;
            ImageTransparentColor = System.Drawing.Color.Magenta;
            DisplayStyle = ToolStripItemDisplayStyle.Image;
            ToolTipText = "Baseline: a dashed line for the period compared to, lined up with the period viewed";
            foreach (var (text, tag) in ComparePeriods.Options)
            {
                var item = new ToolStripMenuItem(text) { Tag = tag };
                item.Click += (_, _) => Select(tag);
                DropDownItems.Add(item);
            }
            DropDownItems.Add(mnuSource);
            mnuSource.Click += (_, _) =>
            {
                // A change of source refreshes the baseline if it's already selected
                var selected = Selection == ComparePeriods.Baseline;
                if (BaselineSources.Pick(owner.FindForm(), getInstanceId()) && !selected) Select(ComparePeriods.Baseline);
            };
            DropDownItems.Add(new ToolStripSeparator());
            mnuAverage.Click += (_, _) => AverageChanged?.Invoke(this, EventArgs.Empty);
            DropDownItems.Add(mnuAverage);
            // The baseline says where it comes from, which depends on the instance
            DropDownOpening += (_, _) =>
            {
                UpdateMenu();
                mnuSource.Enabled = getInstanceId() > 0;
            };
            sourceRefresh = new RefreshWhenShown(owner, () => SelectionChanged?.Invoke(this, EventArgs.Empty));
            BaselineSources.OnChanged(owner, changed =>
            {
                if (owner.IsDisposed || changed != getInstanceId() || Selection != ComparePeriods.Baseline) return;
                UpdateMenu();
                sourceRefresh.Request();
            });
            UpdateMenu();
        }

        /// <summary>The key of what to compare to - see <see cref="ComparePeriods"/></summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string Selection { get; private set; } = ComparePeriods.None;

        /// <summary>Draw it as a straight line at the average</summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool Average => mnuAverage.Checked;

        /// <summary>Shows a saved choice, without raising the events</summary>
        public void Set(string selection, bool average)
        {
            Selection = selection ?? ComparePeriods.None;
            mnuAverage.Checked = average;
            UpdateMenu();
        }

        /// <summary>Call when the chart is refreshed for any reason, as there's then nothing left to do for a change of source</summary>
        public void Refreshed() => sourceRefresh.Refreshed();

        private void Select(string selection)
        {
            Selection = selection;
            UpdateMenu();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }

        private void UpdateMenu()
        {
            foreach (var item in DropDownItems.OfType<ToolStripMenuItem>().Where(m => m.Tag is string))
            {
                item.Checked = (string)item.Tag == Selection;
                if ((string)item.Tag == ComparePeriods.Baseline) item.Text = BaselineSources.CompareMenuText(getInstanceId());
            }
            Text = Selection == ComparePeriods.None ? "Baseline" : "Baseline: " + DropDownItems.OfType<ToolStripMenuItem>().FirstOrDefault(m => m.Checked && m.Tag is string)?.Text;
        }
    }
}
