using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace CADability.Forms
{
    /// <summary>
    /// Splits the drawing area of a <see cref="CadFrame"/> into several panes (menu "View" → "Split window"), see
    /// <see cref="ISplitViewHost"/>. The main <see cref="CadCanvas"/> stays in its parent control: while the area is split, an
    /// empty panel takes its place in the layout of the parent, and the main canvas and the additional canvases are placed over
    /// that panel side by side, with a small gap. The panel shows through the gaps and marks the active pane with a colored
    /// border. With a single pane the main canvas has its original docking and position again and the panel is removed.
    /// </summary>
    internal sealed class SplitCanvasHost : ISplitViewHost
    {
        private const int border = 2; // the band around each pane in which the active pane is marked; two bands make the gap between the panes
        private readonly CadCanvas mainCanvas;
        private readonly IFrame frame;
        private readonly List<CadCanvas> additionalCanvases = new List<CadCanvas>();
        private SplitViewLayout layout = SplitViewLayout.Single;
        private Panel area; // takes the place of the main canvas in the layout of its parent while the drawing area is split
        private DockStyle mainDock; // docking, anchors and z-order of the main canvas before it was split
        private AnchorStyles mainAnchor;
        private int mainChildIndex;
        private ICanvas activePane;

        public SplitCanvasHost(CadCanvas mainCanvas, IFrame frame)
        {
            this.mainCanvas = mainCanvas;
            this.frame = frame;
        }

        ICanvas[] ISplitViewHost.ArrangePanes(SplitViewLayout newLayout)
        {
            Control parent = mainCanvas.Parent;
            if (parent == null || mainCanvas.IsDisposed) return null;
            parent.SuspendLayout();
            try
            {
                foreach (CadCanvas additional in additionalCanvases)
                {
                    parent.Controls.Remove(additional);
                    additional.Dispose(); // disconnects its view
                }
                additionalCanvases.Clear();
                activePane = null;
                layout = newLayout;
                if (newLayout == SplitViewLayout.Single)
                {
                    if (area != null)
                    {   // the main canvas takes its original place again, which the panel has kept up to date
                        Rectangle bounds = area.Bounds;
                        parent.Controls.Remove(area);
                        area.Dispose();
                        area = null;
                        mainCanvas.Bounds = bounds;
                        mainCanvas.Anchor = mainAnchor; // setting the anchors resets the docking, so the docking comes second
                        mainCanvas.Dock = mainDock;
                        parent.Controls.SetChildIndex(mainCanvas, mainChildIndex);
                    }
                    return new ICanvas[] { mainCanvas };
                }
                if (area == null)
                {   // the panel takes over docking, anchors and position of the main canvas, so the parent lays it out in the same way
                    mainDock = mainCanvas.Dock;
                    mainAnchor = mainCanvas.Anchor;
                    mainChildIndex = parent.Controls.GetChildIndex(mainCanvas);
                    area = new Panel
                    {
                        Bounds = mainCanvas.Bounds,
                        Anchor = mainAnchor,
                        Dock = mainDock,
                        BackColor = SystemColors.ControlDark,
                        TabStop = false
                    };
                    area.Paint += OnAreaPaint;
                    area.SizeChanged += (sender, e) => ArrangeCanvases();
                    area.LocationChanged += (sender, e) => ArrangeCanvases();
                    mainCanvas.Dock = DockStyle.None;
                    mainCanvas.Anchor = AnchorStyles.Top | AnchorStyles.Left;
                    parent.Controls.Add(area);
                    // directly behind the main canvas: the same place among the docked controls, and the canvases are in front of it
                    parent.Controls.SetChildIndex(area, parent.Controls.GetChildIndex(mainCanvas) + 1);
                }
                for (int i = 1; i < PaneCount(newLayout); i++)
                {
                    CadCanvas additional = new CadCanvas
                    {
                        Frame = frame,
                        TabStop = false,
                        Name = mainCanvas.Name + i.ToString()
                    };
                    parent.Controls.Add(additional);
                    parent.Controls.SetChildIndex(additional, 0); // in front of the panel
                    additionalCanvases.Add(additional);
                }
            }
            finally
            {
                parent.ResumeLayout(true);
            }
            ArrangeCanvases(); // the canvases must have their size before they show a view
            ICanvas[] res = new ICanvas[additionalCanvases.Count + 1];
            res[0] = mainCanvas;
            for (int i = 0; i < additionalCanvases.Count; i++) res[i + 1] = additionalCanvases[i];
            return res;
        }

        void ISplitViewHost.MarkActivePane(ICanvas canvas)
        {
            activePane = canvas;
            area?.Invalidate();
        }

        private static int PaneCount(SplitViewLayout layout)
        {
            switch (layout)
            {
                case SplitViewLayout.DoubleHorizontal:
                case SplitViewLayout.DoubleVertical:
                    return 2;
                case SplitViewLayout.TripleHorizontal:
                case SplitViewLayout.TripleVertical:
                    return 3;
                case SplitViewLayout.Quadruple:
                    return 4;
                default:
                    return 1;
            }
        }

        /// <summary>
        /// The cells of the panes in the order described in <see cref="SplitViewLayout"/>
        /// </summary>
        private static Rectangle[] Cells(SplitViewLayout layout, Rectangle r)
        {
            int w1 = r.Width / 2, w2 = r.Width - w1;
            int h1 = r.Height / 2, h2 = r.Height - h1;
            Rectangle top = new Rectangle(r.Left, r.Top, r.Width, h1);
            Rectangle bottom = new Rectangle(r.Left, r.Top + h1, r.Width, h2);
            Rectangle left = new Rectangle(r.Left, r.Top, w1, r.Height);
            Rectangle right = new Rectangle(r.Left + w1, r.Top, w2, r.Height);
            Rectangle topLeft = new Rectangle(r.Left, r.Top, w1, h1);
            Rectangle topRight = new Rectangle(r.Left + w1, r.Top, w2, h1);
            Rectangle bottomLeft = new Rectangle(r.Left, r.Top + h1, w1, h2);
            Rectangle bottomRight = new Rectangle(r.Left + w1, r.Top + h1, w2, h2);
            switch (layout)
            {
                case SplitViewLayout.DoubleHorizontal: return new Rectangle[] { top, bottom };
                case SplitViewLayout.DoubleVertical: return new Rectangle[] { left, right };
                case SplitViewLayout.TripleHorizontal: return new Rectangle[] { top, bottomLeft, bottomRight };
                case SplitViewLayout.TripleVertical: return new Rectangle[] { left, topRight, bottomRight };
                case SplitViewLayout.Quadruple: return new Rectangle[] { topLeft, topRight, bottomLeft, bottomRight };
                default: return new Rectangle[] { r };
            }
        }

        private CadCanvas CanvasOfPane(int index)
        {
            return index == 0 ? mainCanvas : additionalCanvases[index - 1];
        }

        private void ArrangeCanvases()
        {
            if (area == null) return;
            Rectangle[] cells = Cells(layout, area.Bounds); // the canvases are siblings of the panel: same coordinates
            for (int i = 0; i < cells.Length && i <= additionalCanvases.Count; i++)
            {
                Rectangle bounds = Rectangle.Inflate(cells[i], -border, -border);
                if (bounds.Width < 1) bounds.Width = 1;
                if (bounds.Height < 1) bounds.Height = 1;
                CanvasOfPane(i).Bounds = bounds;
            }
            area.Invalidate();
        }

        private void OnAreaPaint(object sender, PaintEventArgs e)
        {
            CadCanvas active = activePane as CadCanvas;
            if (active == null || active.IsDisposed || (active != mainCanvas && !additionalCanvases.Contains(active))) return;
            Rectangle inner = active.Bounds;
            inner.Offset(-area.Left, -area.Top);
            Rectangle outer = Rectangle.Inflate(inner, border, border);
            using (Region band = new Region(outer))
            {
                band.Exclude(inner);
                e.Graphics.FillRegion(SystemBrushes.Highlight, band);
            }
        }
    }
}
