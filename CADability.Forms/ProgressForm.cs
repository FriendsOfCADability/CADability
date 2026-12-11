using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CADability.Forms
{
    public class ProgressForm : Form
    {
        private ProgressBar progressBar;
        private Label label;
        public ProgressForm()
        {
            progressBar = new ProgressBar();
            this.Controls.Add(progressBar);
            progressBar.Minimum = 0;
            progressBar.Maximum = 1000;
            label = new Label();
            this.Controls.Add(label);
        }
        private void Init(string title)
        {
            this.ControlBox = false;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.ShowInTaskbar = false;
            this.FormBorderStyle = FormBorderStyle.FixedToolWindow;
            Rectangle bnd = RectangleToScreen(Owner.Bounds);
            int width = bnd.Width / 3;
            int height = 5 * FontHeight;
            Rectangle dbounds = new Rectangle(bnd.Left + width, bnd.Top + bnd.Height / 2, width, height);
            this.DesktopBounds = RectangleToClient(dbounds);
            System.Drawing.Rectangle clr = this.ClientRectangle;
            int sep = 2 * clr.Height / 3; 
            progressBar.Location = new System.Drawing.Point(FontHeight, sep + (clr.Height - sep - FontHeight) / 2);
            progressBar.Width = clr.Width - 2 * FontHeight;
            progressBar.Height = FontHeight;
            label.Location = new Point(0, 0);
            label.Width = clr.Width;
            label.Height = sep;
            label.Text = title;
            label.TextAlign = ContentAlignment.MiddleCenter;
            label.AutoEllipsis = true;
        }
        // The state last requested by ShowProgressBar. Calls from other threads do not post their own arguments to the
        // UI thread, but only a request to apply this state: a posted call could otherwise run after a later call made
        // directly on the UI thread and undo it. This happened with the multithreaded step import, where the faces are
        // reported from worker threads and the import itself hides the progress on the UI thread when it is done: the
        // posted progress updates were processed afterwards and showed the form again, without title, for good (#591).
        private readonly object requestLock = new object();
        private bool requestedShow;
        private double requestedPercent;
        private string requestedTitle; // a new title that has not been shown yet, null: keep the current one
        private bool applyPending; // a request to apply the state has been posted to the UI thread and has not run yet

        /// <summary>
        /// Shows, updates or hides the progress. May be called from any thread; the calls take effect in the order they were made.
        /// </summary>
        /// <param name="show">true: show the progress, false: hide it</param>
        /// <param name="percent">the progress in percent (0 to 100)</param>
        /// <param name="title">the text above the progress bar, null: keep the current text</param>
        public void ShowProgressBar(bool show, double percent, string title)
        {
            Form owner = Owner;
            if (owner == null || owner.IsDisposed) return; // has been killed
            bool post = false;
            lock (requestLock)
            {
                requestedShow = show;
                requestedPercent = percent;
                if (!show) requestedTitle = null;
                else if (title != null) requestedTitle = title;
                if (owner.InvokeRequired && !applyPending)
                {
                    applyPending = true;
                    post = true;
                }
            }
            if (!owner.InvokeRequired)
            {
                ApplyRequestedState();
            }
            else if (post)
            {
                try
                {
                    owner.BeginInvoke(new Action(ApplyRequestedState));
                }
                catch (InvalidOperationException)
                {
                    // the owner was closed after the check above: there is nothing left to show the progress on,
                    // and the caller (e.g. saving the project) must not fail because of the progress display
                    lock (requestLock) applyPending = false;
                }
            }
        }
        /// <summary>
        /// Brings the form to the state last requested by <see cref="ShowProgressBar"/>. Runs on the UI thread.
        /// </summary>
        private void ApplyRequestedState()
        {
            bool show;
            double percent;
            string title;
            lock (requestLock)
            {
                applyPending = false;
                show = requestedShow;
                percent = requestedPercent;
                title = requestedTitle;
                requestedTitle = null;
            }
            if (IsDisposed) return;
            if (show && !Visible)
            {
                // show it
                Init(title);
                this.Show();
                Cursor.Current = Cursors.WaitCursor;
            }
            else if (!show && Visible)
            {
                this.Hide();
                Cursor.Current = Cursors.Default;
            }
            if (show)
            {
                if (title != null)
                {
                    label.Text = title;
                    Update();
                }
                int val = Math.Max(0, Math.Min(1000, (int)(percent * 10))); // minimum, maximum = 0, 1000
                if (val != progressBar.Value)
                {
                    progressBar.Value = val;
                    Update();
                }
            }
        }
    }
}
