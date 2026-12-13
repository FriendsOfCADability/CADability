namespace CADability
{
    /// <summary>
    /// The arrangement of the drawing area in panes, each of which shows its own view of the model (menu "View" → "Split window",
    /// see <see cref="FrameImpl.SplitLayout"/>). The position of the panes is given by the order of the canvases that
    /// <see cref="ISplitViewHost.ArrangePanes"/> returns; pane 0 is always the main canvas of the frame.
    /// </summary>
    public enum SplitViewLayout
    {
        /// <summary>
        /// One pane: the main canvas fills the drawing area (the default)
        /// </summary>
        Single,
        /// <summary>
        /// Two panes one above the other, divided by a horizontal line: pane 0 on top, pane 1 below
        /// </summary>
        DoubleHorizontal,
        /// <summary>
        /// Two panes side by side, divided by a vertical line: pane 0 on the left, pane 1 on the right
        /// </summary>
        DoubleVertical,
        /// <summary>
        /// Three panes: pane 0 over the full width on top, panes 1 (left) and 2 (right) side by side below it
        /// </summary>
        TripleHorizontal,
        /// <summary>
        /// Three panes: pane 0 over the full height on the left, panes 1 (top) and 2 (bottom) one above the other on the right
        /// </summary>
        TripleVertical,
        /// <summary>
        /// Four panes: pane 0 top left, pane 1 top right, pane 2 bottom left, pane 3 bottom right
        /// </summary>
        Quadruple
    }

    /// <summary>
    /// Implemented by the application (e.g. CADability.Forms) to split the drawing area into several panes for
    /// <see cref="FrameImpl.SetSplitLayout(SplitViewLayout)"/>. The host only provides and arranges the canvases; the frame
    /// creates the views that are shown in the additional panes and decides which pane is active. Assign the host to
    /// <see cref="FrameImpl.SplitViewHost"/>; without a host the frame shows only one view.
    /// </summary>
    public interface ISplitViewHost
    {
        /// <summary>
        /// Arranges the drawing area for the provided layout and returns the canvases of its panes in the order described in
        /// <see cref="SplitViewLayout"/>. The first entry is the main canvas of the frame, which keeps the view it is showing.
        /// The other canvases are new, have the frame as their <see cref="ICanvas.Frame"/>, already have their final size and do
        /// not show a view yet; the frame calls <see cref="ICanvas.ShowView(IView)"/> for them. The additional canvases of the
        /// previous arrangement are removed and disposed by the host. For <see cref="SplitViewLayout.Single"/> the result only
        /// contains the main canvas, which fills the drawing area again.
        /// </summary>
        /// <param name="layout">The requested arrangement</param>
        /// <returns>The canvases of the panes, or null if the host cannot arrange the panes now (the layout stays unchanged)</returns>
        ICanvas[] ArrangePanes(SplitViewLayout layout);
        /// <summary>
        /// Called when the pane that receives the commands changes, so that the host can mark it, e.g. with a colored border.
        /// Only called while more than one pane is shown.
        /// </summary>
        /// <param name="canvas">The canvas of the active pane</param>
        void MarkActivePane(ICanvas canvas);
    }
}
