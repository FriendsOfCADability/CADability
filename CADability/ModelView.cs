using CADability.Actions;
using CADability.Attribute;
using CADability.GeoObject;
using CADability.Substitutes;
using CADability.UserInterface;
using System;
using System.Collections.Generic;
using System.IO;
using MouseEventArgs = CADability.Substitutes.MouseEventArgs;
using DragEventArgs = CADability.Substitutes.DragEventArgs;
using MouseButtons = CADability.Substitutes.MouseButtons;
using DragDropEffects = CADability.Substitutes.DragDropEffects;
using Keys = CADability.Substitutes.Keys;
using PaintEventArgs = CADability.Substitutes.PaintEventArgs;
using CheckState = CADability.Substitutes.CheckState;
using static CADability.Projection;
using System.Drawing;
using Point = System.Drawing.Point;

namespace CADability
{
    /// <summary>
    /// Handler for <see cref="IView.ScrollPositionChangedEvent"/>: tells the host (typically the control that owns the scroll bars)
    /// which part of the total display extent of a view is currently visible. The view raises the event after zooming, scrolling or resizing.
    /// </summary>
    /// <param name="hRatio">Visible width divided by the width of the total display extent; 1.0 or more means everything is visible and no horizontal scrolling is possible</param>
    /// <param name="hPosition">Horizontal scroll position from 0.0 (leftmost) to 1.0 (rightmost)</param>
    /// <param name="vRatio">Visible height divided by the height of the total display extent; 1.0 or more means everything is visible</param>
    /// <param name="vPosition">Vertical scroll position from 0.0 (bottom) to 1.0 (top)</param>
    public delegate void ScrollPositionChanged(double hRatio, double hPosition, double vRatio, double vPosition);
    /// <summary>
    /// Handler for the paint events of a view (e.g. <see cref="ModelView.PaintBackgroundEvent"/> or <see cref="GDI2DView.PaintSelectEvent"/>),
    /// registered via <see cref="IView.SetPaintHandler(PaintBuffer.DrawingAspect, PaintView)"/>. The view calls it during its paint cycle after the
    /// model has been drawn, so that actions can draw additional objects (selection, feedback, active objects) with the paint engine of the view.
    /// </summary>
    /// <param name="Extent">The clip rectangle of the paint event in client coordinates of the canvas</param>
    /// <param name="View">The view that is being painted</param>
    /// <param name="PaintTo3D">The paint engine of the view, already set up with the projection of the view</param>
    public delegate void PaintView(Rectangle Extent, IView View, IPaintTo3D PaintTo3D);
    /// <summary>
    /// Filter mouse messages to the ModelView. return true, if you want to prevent further processing of the mouse message.
    /// </summary>
    /// <param name="sender">Object which issued the event</param>
    /// <param name="e">Event parameters forwarded</param>
    /// <returns>true: prevent further processing, false: let the sender process this event</returns>
    public delegate bool MouseFilterDelegate(Object sender, ref MouseEventArgs e);

    /// <summary>
    /// Interface must be implemented by a view, which is hosted in a CadCanvas
    /// </summary>

    public interface ICanvas
    {
        /// <summary>
        /// Requests a repaint of the whole canvas. The repaint happens asynchronously: the canvas calls <see cref="IView.OnPaint(PaintEventArgs)"/>
        /// of the connected view when the framework processes the paint message.
        /// </summary>
        void Invalidate();
        /// <summary>
        /// The area of the canvas that the view paints on, in pixels (the upper left corner is (0, 0)). The views use it to place their
        /// projection, see <see cref="IView.DisplayRectangle"/>.
        /// </summary>
        Rectangle ClientRectangle { get; } // yes, rectangle is part of .NET Core 1.0
        /// <summary>
        /// The <see cref="IFrame"/> that hosts this canvas. The views use it to reach the project, the action stack, the settings and the
        /// <see cref="IUIService"/>.
        /// </summary>
        IFrame Frame { get; }
        /// <summary>
        /// Sets the cursor defined by the provided id
        /// </summary>
        string Cursor { get; set; }
        /// <summary>
        /// Gets the paint interface to paint the canvas
        /// </summary>
        IPaintTo3D PaintTo3D { get; }

        /// <summary>
        /// Raised after the canvas has been painted, i.e. after <see cref="IView.OnPaint(PaintEventArgs)"/> of the view has returned. The handler gets
        /// the canvas. <see cref="Projection.SetDirectionAnimated(GeoVector, GeoVector, Model, bool, ICanvas, GeoPoint)"/> uses it to drive the animated
        /// change of the view direction: each completed paint triggers the next step.
        /// </summary>
        event Action<ICanvas> OnPaintDone;
        /// <summary>
        /// Show the provided view in this canvas.
        /// </summary>
        /// <param name="toShow"></param>
        void ShowView(IView toShow);
        /// <summary>
        /// Returns the view, which is connected with this canvas
        /// </summary>
        /// <returns></returns>
        IView GetView();
        /// <summary>
        /// Converts a position given in screen coordinates to the client coordinates of this canvas (pixels relative to the
        /// upper left corner of the canvas).
        /// </summary>
        /// <param name="mousePosition">Position in screen coordinates</param>
        /// <returns>The same position in client coordinates of the canvas</returns>
        Point PointToClient(Point mousePosition);
        /// <summary>
        /// Shows the provided <paramref name="contextMenu"/> at the provided <paramref name="viewPosition"/> on this canvas
        /// </summary>
        /// <param name="contextMenu"></param>
        /// <param name="viewPosition"></param>
        /// <param name="collapsed">Optional callback which is invoked when the context menu is closed (its int parameter is not used)</param>
        void ShowContextMenu(MenuWithHandler[] contextMenu, Point viewPosition, System.Action<int> collapsed = null);
        /// <summary>
        /// Starts a drag and drop operation of the framework with the provided objects as the data (the counterpart of the drop handling in
        /// <see cref="IView.OnDragDrop(DragEventArgs)"/>). The call returns when the operation has finished.
        /// </summary>
        /// <param name="dragList">The objects to drag</param>
        /// <param name="all">The effects (copy, move, link) the source allows</param>
        /// <returns>The effect that was performed by the drop target, <see cref="DragDropEffects.None"/> if nothing was dropped</returns>
        DragDropEffects DoDragDrop(GeoObjectList dragList, DragDropEffects all);
        /// <summary>
        /// Show a tooltip with the provided text.
        /// </summary>
        /// <param name="toDisplay">the text to show or null to hide the tooltip</param>
        void ShowToolTip(string toDisplay);
    }


    /// <summary>
    /// Interface of a view that shows a <see cref="Model"/> (or, in case of the <see cref="LayoutView"/>, a <see cref="Layout"/>) and is hosted in
    /// an <see cref="ICanvas"/>. The canvas forwards the paint, mouse, scroll and drag and drop messages of the framework to the view, and the view
    /// uses the canvas to invalidate the display and to set the cursor. The actions (<see cref="CADability.Actions.Action"/>) use the view to
    /// pick and snap objects, to register paint handlers for their feedback and to convert between screen and world coordinates via its
    /// <see cref="Projection"/>. The implementations are <see cref="ModelView"/> (the normal 3d view), <see cref="GDI2DView"/>,
    /// <see cref="LayoutView"/> and <see cref="AnimatedView"/>; the view that currently receives the input is <see cref="IFrame.ActiveView"/>.
    /// </summary>
    public interface IView
    {
        /// <summary>
        /// The <see cref="CADability.ProjectedModel"/> of this view: the model together with its projection, display lists and visible layers.
        /// Only the <see cref="ModelView"/> has one; the <see cref="LayoutView"/> and the <see cref="GDI2DView"/> return null, the
        /// <see cref="AnimatedView"/> throws an exception.
        /// </summary>
        ProjectedModel ProjectedModel { get; }
        /// <summary>
        /// The <see cref="CADability.Model"/> displayed by this view. The <see cref="LayoutView"/>, which may show several models, returns the
        /// active model of the project.
        /// </summary>
        Model Model { get; }
        /// <summary>
        /// The <see cref="CADability.Projection"/> of this view, which defines the view direction, the scaling and placement of the model on the
        /// canvas and the drawing plane. Setting it replaces the projection of the view (the views keep a clone); the view does not repaint by
        /// itself, call <see cref="InvalidateAll"/>. The <see cref="LayoutView"/> has no projection of its own and returns a projection from the top.
        /// </summary>
        Projection Projection { get; set; }
        /// <summary>
        /// The <see cref="ICanvas"/> this view is currently connected to (see <see cref="Connect(ICanvas)"/>), null while the view is not displayed.
        /// </summary>
        ICanvas Canvas { get; }
        /// <summary>
        /// Sets the mouse cursor of the canvas. The cursor is identified by a name, e.g. "Arrow", "Hand", "SizeAll", "WaitCursor" or the names of
        /// the cursor resources of CADability; the canvas maps it to a cursor of the framework (see <see cref="ICanvas.Cursor"/>).
        /// </summary>
        /// <param name="cursor">Name of the cursor</param>
        void SetCursor(string cursor);
        /// <summary>
        /// Starts a drag and drop operation with the provided objects as the data, see <see cref="ICanvas.DoDragDrop(GeoObjectList, DragDropEffects)"/>.
        /// Views that do not support dragging return <see cref="DragDropEffects.None"/> without doing anything.
        /// </summary>
        /// <param name="dragList">The objects to drag</param>
        /// <param name="all">The effects (copy, move, link) the source allows</param>
        /// <returns>The effect that was performed by the drop target</returns>
        DragDropEffects DoDragDrop(GeoObjectList dragList, Substitutes.DragDropEffects all);
        /// <summary>
        /// Requests a repaint. The parameters are a remnant of the former bitmap based display, where each <see cref="PaintBuffer.DrawingAspect"/>
        /// had its own bitmap; all current views ignore them and repaint the whole canvas.
        /// </summary>
        /// <param name="aspect">The aspect (background, drawing, selection, active objects) that needs repainting</param>
        /// <param name="ToInvalidate">The rectangle to repaint in client coordinates of the canvas</param>
        void Invalidate(PaintBuffer.DrawingAspect aspect, Rectangle ToInvalidate);
        /// <summary>
        /// Requests a complete repaint of the view. The <see cref="AnimatedView"/> and the <see cref="GDI2DView"/> also discard their display
        /// lists so that the model is rebuilt on the next paint.
        /// </summary>
        void InvalidateAll();
        /// <summary>
        /// Registers a <see cref="PaintView"/> handler that is called at the end of each paint cycle of the view, so that the caller can draw additional
        /// objects on top of the model with the paint engine of the view. Actions use it to show their feedback and the selection
        /// (<see cref="PaintBuffer.DrawingAspect.Active"/> and <see cref="PaintBuffer.DrawingAspect.Select"/>). Remove the handler with
        /// <see cref="RemovePaintHandler(PaintBuffer.DrawingAspect, PaintView)"/> when it is no longer needed. The <see cref="LayoutView"/> ignores the call.
        /// </summary>
        /// <param name="aspect">The aspect the handler draws: <see cref="PaintBuffer.DrawingAspect.Background"/>, <see cref="PaintBuffer.DrawingAspect.Select"/> or <see cref="PaintBuffer.DrawingAspect.Active"/>; this determines the order in which the handlers are called</param>
        /// <param name="PaintHandler">The handler to add</param>
        void SetPaintHandler(PaintBuffer.DrawingAspect aspect, PaintView PaintHandler);
        /// <summary>
        /// Removes a handler that was registered with <see cref="SetPaintHandler(PaintBuffer.DrawingAspect, PaintView)"/>.
        /// </summary>
        /// <param name="aspect">The aspect the handler was registered for</param>
        /// <param name="PaintHandler">The handler to remove</param>
        void RemovePaintHandler(PaintBuffer.DrawingAspect aspect, PaintView PaintHandler);
        /// <summary>
        /// The rectangle of the canvas in pixels in which the view is displayed (the <see cref="ICanvas.ClientRectangle"/>). Actions use it e.g.
        /// as the default area for a pick space. The <see cref="LayoutView"/> returns an empty rectangle while it is not connected to a canvas.
        /// </summary>
        Rectangle DisplayRectangle { get; }
        /// <summary>
        /// Changes the scaling and placement of the <see cref="Projection"/> so that the provided rectangle fills the <see cref="DisplayRectangle"/>
        /// (the aspect ratio is kept, so the rectangle is centered in the longer direction) and repaints the view. The view direction is not changed.
        /// </summary>
        /// <param name="World2D">The rectangle to show, in the 2d coordinate system of the projection (world coordinates projected into the view plane)</param>
        void ZoomToRect(BoundingRect World2D);
        /// <summary>
        /// Snaps the mouse position to the objects of the model according to the current snap settings of the frame (<see cref="IFrame.SnapMode"/>:
        /// end points, intersections, the grid etc.) and returns the resulting point in world coordinates. If nothing was snapped, the point on the
        /// drawing plane under the mouse is returned and the result is <see cref="SnapPointFinder.DidSnapModes.DidNotSnap"/>. The snapped object and the
        /// snap mode are available afterwards as <see cref="LastSnapObject"/> and <see cref="LastSnapMode"/>. Views that do not support snapping
        /// (the <see cref="LayoutView"/>) always return DidNotSnap.
        /// </summary>
        /// <param name="MousePoint">Mouse position in client coordinates of the canvas</param>
        /// <param name="WorldPoint">The snapped point (or the point on the drawing plane) in world coordinates</param>
        /// <param name="ToIgnore">Objects that are excluded from snapping (e.g. the object currently being constructed), may be null</param>
        /// <returns>The kind of snapping that took place</returns>
        SnapPointFinder.DidSnapModes AdjustPoint(Point MousePoint, out GeoPoint WorldPoint, GeoObjectList ToIgnore);
        /// <summary>
        /// Same as <see cref="AdjustPoint(Point, out GeoPoint, GeoObjectList)"/>, but with a base point that enables the snap modes relative to a
        /// point (see <see cref="SnapPointFinder"/>): snapping to the horizontal, vertical, 30° or 45° directions from <paramref name="BasePoint"/>.
        /// Used by constructions that already know the previous point.
        /// </summary>
        /// <param name="BasePoint">The reference point in world coordinates, typically the previous point of the construction</param>
        /// <param name="MousePoint">Mouse position in client coordinates of the canvas</param>
        /// <param name="WorldPoint">The snapped point (or the point on the drawing plane) in world coordinates</param>
        /// <param name="ToIgnore">Objects that are excluded from snapping, may be null</param>
        /// <returns>The kind of snapping that took place</returns>
        SnapPointFinder.DidSnapModes AdjustPoint(GeoPoint BasePoint, Point MousePoint, out GeoPoint WorldPoint, GeoObjectList ToIgnore);
        /// <summary>
        /// Returns the objects of the model that are hit by a small square (about 10 pixels) around the mouse position, taking only the visible layers
        /// of the view into account. Which objects are returned (the frontmost object only, all objects, only faces, only edges...) depends on
        /// <paramref name="pickMode"/>. The result is empty when nothing was hit; the <see cref="LayoutView"/> (and the <see cref="AnimatedView"/>
        /// while the animation is running) return null.
        /// </summary>
        /// <param name="MousePoint">Mouse position in client coordinates of the canvas</param>
        /// <param name="pickMode">How to pick, see <see cref="PickMode"/></param>
        /// <returns>The picked objects</returns>
        GeoObjectList PickObjects(Point MousePoint, PickMode pickMode);
        /// <summary>
        /// The object that was snapped to by the last call to <see cref="AdjustPoint(Point, out GeoPoint, GeoObjectList)"/>, null if the last
        /// call did not snap to an object.
        /// </summary>
        IGeoObject LastSnapObject { get; }
        /// <summary>
        /// The kind of snapping that took place in the last call to <see cref="AdjustPoint(Point, out GeoPoint, GeoObjectList)"/>.
        /// </summary>
        SnapPointFinder.DidSnapModes LastSnapMode { get; }

        /// <summary>
        /// Returns the entry that represents this view in the property page (the control center), through which the user changes the settings of
        /// the view (projection, visible layers, paper size etc.). The views implement <see cref="IShowProperty"/> themselves and return this.
        /// </summary>
        /// <param name="Frame">The frame that will display the properties</param>
        /// <returns>The property entry of the view</returns>
        IShowProperty GetShowProperties(IFrame Frame);
        /// <summary>
        /// The name of the view. It is shown as the label of the view in the property page and used by the frame and the project to identify
        /// the view (e.g. in the menu that switches between the views), so it should be unique among the views of a project.
        /// </summary>
        string Name { get; }
        /// <summary>
        /// Raised when the visible part of the display extent changes (zoom, scroll, resize), so that the host can update its scroll bars.
        /// See <see cref="ScrollPositionChanged"/> for the meaning of the parameters. Only the <see cref="ModelView"/> and the <see cref="GDI2DView"/>
        /// raise it; the <see cref="LayoutView"/> does not implement it.
        /// </summary>
        event ScrollPositionChanged ScrollPositionChangedEvent;
        /// <summary>
        /// Called by the canvas when it starts to show this view (<see cref="ICanvas.ShowView(IView)"/>). The view keeps the canvas and connects its
        /// display lists to the paint engine of the canvas (<see cref="ICanvas.PaintTo3D"/>).
        /// </summary>
        /// <param name="canvas">The canvas that displays the view from now on</param>
        void Connect(ICanvas canvas);
        /// <summary>
        /// Called by the canvas when it stops showing this view or is disposed. The view releases the display lists it created for the paint engine
        /// of this canvas.
        /// </summary>
        /// <param name="canvas">The canvas that no longer displays the view</param>
        void Disconnect(ICanvas canvas);
        /// <summary>
        /// Called by the canvas when it has to be repainted. The view clears the canvas with its background color, paints the model with
        /// <see cref="ICanvas.PaintTo3D"/> and then calls the registered paint handlers (see <see cref="SetPaintHandler(PaintBuffer.DrawingAspect, PaintView)"/>).
        /// </summary>
        /// <param name="e">The paint event with the clip rectangle</param>
        void OnPaint(PaintEventArgs e);
        /// <summary>
        /// Called by the canvas when its size has changed. The <see cref="ModelView"/> adapts the projection so that the area that was visible
        /// before stays visible, the other views just repaint.
        /// </summary>
        /// <param name="oldClientRectangle">The client rectangle of the canvas before the change</param>
        void OnSizeChanged(Rectangle oldClientRectangle);
        /// <summary>
        /// Scrolls the view horizontally to an absolute position, typically in reaction to a scroll bar. The position refers to the total display
        /// extent as reported by <see cref="ScrollPositionChangedEvent"/>; nothing happens when the whole extent is visible. The <see cref="LayoutView"/>
        /// and the <see cref="AnimatedView"/> do not scroll this way.
        /// </summary>
        /// <param name="Position">Scroll position from 0.0 (leftmost) to 1.0 (rightmost)</param>
        void HScroll(double Position);
        /// <summary>
        /// Scrolls the view vertically to an absolute position, typically in reaction to a scroll bar. The position refers to the total display
        /// extent as reported by <see cref="ScrollPositionChangedEvent"/>; nothing happens when the whole extent is visible. The <see cref="LayoutView"/>
        /// and the <see cref="AnimatedView"/> do not scroll this way.
        /// </summary>
        /// <param name="Position">Scroll position from 0.0 (bottom) to 1.0 (top)</param>
        void VScroll(double Position);
        /// <summary>
        /// Zooms by the provided factor around the center of the display rectangle: factors smaller than 1.0 zoom in, factors greater than 1.0
        /// zoom out. The frame calls it for the zoom in and zoom out menu commands.
        /// </summary>
        /// <param name="f">Factor by which the visible area is scaled</param>
        void ZoomDelta(double f);
        /// <summary>
        /// Zooms so that the whole model (for the <see cref="LayoutView"/>: the whole paper) is visible. The view direction is not changed.
        /// </summary>
        /// <param name="f">Factor by which the extent is enlarged before it is fitted into the display rectangle: 1.1 leaves a small margin, 1.0 fits exactly</param>
        void ZoomTotal(double f);

        /// <summary>
        /// Called by the canvas on a mouse down message. The view makes itself the <see cref="IFrame.ActiveView"/>, prepares panning (middle button or
        /// Ctrl+left button) and forwards the message to the <see cref="ActionStack"/> of the frame, which hands it to the current action.
        /// </summary>
        /// <param name="e">The mouse event, position in client coordinates of the canvas</param>
        void OnMouseDown(MouseEventArgs e);
        /// <summary>
        /// Called by the canvas when the mouse enters its client area. The message is forwarded to the <see cref="ActionStack"/> of the frame.
        /// </summary>
        /// <param name="e">Empty event arguments</param>
        void OnMouseEnter(System.EventArgs e);
        /// <summary>
        /// Called by the canvas when the mouse rests on it for a moment. The message is forwarded to the <see cref="ActionStack"/> of the frame.
        /// </summary>
        /// <param name="e">Empty event arguments</param>
        void OnMouseHover(System.EventArgs e);
        /// <summary>
        /// Called by the canvas when the mouse leaves its client area. The message is forwarded to the <see cref="ActionStack"/> of the frame.
        /// </summary>
        /// <param name="e">Empty event arguments</param>
        void OnMouseLeave(System.EventArgs e);
        /// <summary>
        /// Called by the canvas on a mouse move message. With the middle button pressed the view pans (with Ctrl: rotates the view direction),
        /// otherwise the message is forwarded to the <see cref="ActionStack"/> of the frame, which hands it to the current action.
        /// </summary>
        /// <param name="e">The mouse event, position in client coordinates of the canvas</param>
        void OnMouseMove(MouseEventArgs e);
        /// <summary>
        /// Called by the canvas on a mouse up message. The message is forwarded to the <see cref="ActionStack"/> of the frame. The
        /// <see cref="ModelView"/> and the <see cref="AnimatedView"/> additionally set the fix point of the view rotation when Ctrl+Shift and the
        /// middle button are used, and the <see cref="ModelView"/> recalculates its display lists after a rotation.
        /// </summary>
        /// <param name="e">The mouse event, position in client coordinates of the canvas</param>
        void OnMouseUp(MouseEventArgs e);
        /// <summary>
        /// Called by the canvas on a mouse wheel message. The views zoom in or out around the mouse position by the factor given by the global
        /// setting "MouseWheelZoomFactor".
        /// </summary>
        /// <param name="e">The mouse event with the wheel delta</param>
        void OnMouseWheel(MouseEventArgs e);
        /// <summary>
        /// Called by the canvas on a double click. The views only offer the message to their mouse filter events (e.g. <see cref="ModelView.MouseDoubleClick"/>).
        /// </summary>
        /// <param name="e">The mouse event, position in client coordinates of the canvas</param>
        void OnMouseDoubleClick(MouseEventArgs e);

        /// <summary>
        /// Called by the canvas when data is dropped on it. The <see cref="ModelView"/> and the <see cref="GDI2DView"/> add the dropped objects
        /// (see <see cref="GetDataPresent(object)"/>) to their model at the drop position on the drawing plane; the other views ignore the drop.
        /// </summary>
        /// <param name="drgevent">The drag event with the data, the screen position and the allowed effects</param>
        void OnDragDrop(DragEventArgs drgevent);
        /// <summary>
        /// Called by the canvas when a drag and drop operation enters its client area. The <see cref="ModelView"/> and the <see cref="GDI2DView"/>
        /// extract the dragged objects and show them following the mouse until they are dropped or the drag leaves the view; the other views ignore it.
        /// </summary>
        /// <param name="drgevent">The drag event with the data, the screen position and the allowed effects</param>
        void OnDragEnter(DragEventArgs drgevent);
        /// <summary>
        /// Called by the canvas when a drag and drop operation leaves its client area without dropping. The preview of the dragged objects is removed.
        /// </summary>
        /// <param name="e">Empty event arguments</param>
        void OnDragLeave(EventArgs e);
        /// <summary>
        /// Called by the canvas while a drag and drop operation moves over its client area. The preview of the dragged objects is moved to the
        /// current mouse position and the effect (move or copy) is set according to the allowed effects and the modifier keys.
        /// </summary>
        /// <param name="drgevent">The drag event with the screen position and the allowed effects</param>
        void OnDragOver(DragEventArgs drgevent);

        /// <summary>
        /// Whether objects may be dropped on this view. The canvas reports this to the framework. The <see cref="ModelView"/> and the
        /// <see cref="GDI2DView"/> take the initial value from the global setting "AllowDrop"; the other views return false.
        /// </summary>
        bool AllowDrop { get; }
        /// <summary>
        /// Whether objects may be dragged out of this view, e.g. to another view or application. The <see cref="ModelView"/> and the
        /// <see cref="GDI2DView"/> take the initial value from the global setting "AllowDrag"; the other views return false.
        /// </summary>
        bool AllowDrag { get; }
        /// <summary>
        /// Whether a right click in this view opens the context menu of the current action. The <see cref="ModelView"/> and the
        /// <see cref="GDI2DView"/> take the initial value from the global setting "AllowContextMenu".
        /// </summary>
        bool AllowContextMenu { get; }
        /// <summary>
        /// Currently we support two types "GDI" and "3D"
        /// </summary>
        string PaintType { get; }

        /// <summary>
        /// Extracts the objects from the data of a drag and drop (or clipboard) operation, see <see cref="IUIService.GetDataPresent(object)"/>.
        /// </summary>
        /// <param name="data">The data object of the framework, e.g. the data of a drag event</param>
        /// <returns>The objects contained in the data, null if the data does not contain CADability objects</returns>
        GeoObjectList GetDataPresent(object data);
    }

    internal class VisibleLayers : IShowPropertyImpl, ICommandHandler
    {
        LayerList layerList;
        public delegate void LayerVisibilityChangedDelegate(Layer l, bool isVisible);
        public event LayerVisibilityChangedDelegate LayerVisibilityChangedEvent;
        public delegate bool IsLayerVisibleDelegate(Layer l);
        public event IsLayerVisibleDelegate IsLayerVisibleEvent;
        public VisibleLayers(string resourceId, LayerList layerList)
        {
            base.resourceIdInternal = resourceId;
            this.layerList = layerList;
            layerList.LayerAddedEvent += OnLayerAdded;
            layerList.LayerRemovedEvent += OnLayerRemoved;
        }
        void OnLayerRemoved(LayerList sender, Layer removed)
        {
        }
        void OnLayerAdded(LayerList sender, Layer added)
        {
        }
        #region IShowProperty Members
        /// <summary>
        /// Overrides <see cref="IShowPropertyImpl.EntryType"/>, 
        /// returns <see cref="ShowPropertyEntryType.GroupTitle"/>.
        /// </summary>
        public override ShowPropertyEntryType EntryType
        {
            get
            {
                return ShowPropertyEntryType.GroupTitle;
            }
        }
        /// <inheritdoc/>
        public override ShowPropertyLabelFlags LabelType
        {
            get
            {
                return ShowPropertyLabelFlags.ContextMenu | ShowPropertyLabelFlags.ContextMenu | ShowPropertyLabelFlags.Selectable;
            }
        }
        /// <inheritdoc/>
        public override int SubEntriesCount
        {
            get
            {
                return SubEntries.Length;
            }
        }
        IShowProperty[] subEntries;
        /// <inheritdoc/>
        public override IShowProperty[] SubEntries
        {
            get
            {
                if (subEntries == null)
                {
                    subEntries = new IShowProperty[layerList.Count];
                    for (int i = 0; i < layerList.Count; ++i)
                    {
                        CheckState checkState;
                        if (IsLayerVisibleEvent != null && IsLayerVisibleEvent(layerList[i]))
                            checkState = CheckState.Checked;
                        else
                            checkState = CheckState.Unchecked;
                        CheckProperty cp = new CheckProperty("VisibleLayer.Entry", checkState);
                        cp.CheckStateChangedEvent += OnCheckStateChanged;
                        cp.LabelText = layerList[i].Name;
                        subEntries[i] = cp;
                    }
                }
                return subEntries;
            }
        }
        public override MenuWithHandler[] ContextMenu
        {
            get
            {
                Frame.ContextMenuSource = this;
                return MenuResource.LoadMenuDefinition("MenuId.VisibleLayer", false, this);

            }
        }
        #endregion
        private void OnCheckStateChanged(string label, CheckState state)
        {
            if (LayerVisibilityChangedEvent != null)
                LayerVisibilityChangedEvent(layerList.Find(label), state == CheckState.Checked);
        }
        #region ICommandHandler Members
        /// <inheritdoc/>
        virtual public bool OnCommand(string MenuId)
        {
            switch (MenuId)
            {
                case "MenuId.VisibleLayer.SelectAll":
                    if (LayerVisibilityChangedEvent != null)
                    {
                        for (int i = 0; i < layerList.Count; ++i)
                        {
                            LayerVisibilityChangedEvent(layerList[i], true);
                        }
                    }
                    subEntries = null;
                    if (propertyTreeView != null)
                    {
                        propertyTreeView.Refresh(this);
                        propertyTreeView.OpenSubEntries(this, true);
                    }
                    return true;
                case "MenuId.VisibleLayer.SelectNone":
                    if (LayerVisibilityChangedEvent != null)
                    {
                        for (int i = 0; i < layerList.Count; ++i)
                        {
                            LayerVisibilityChangedEvent(layerList[i], false);
                        }
                    }
                    subEntries = null;
                    if (propertyTreeView != null)
                    {
                        propertyTreeView.Refresh(this);
                        propertyTreeView.OpenSubEntries(this, true);
                    }
                    return true;
            }
            return false;
        }

        /// <inheritdoc/>
        virtual public bool OnUpdateCommand(string MenuId, CommandState CommandState)
        {
            // TODO:  Add CheckedAttributes.OnUpdateCommand implementation
            return false;
        }
        void ICommandHandler.OnSelected(MenuWithHandler selectedMenuItem, bool selected) { }

        #endregion
        /// <inheritdoc/>
        public override void Refresh()
        {
            subEntries = null;
            if (propertyTreeView != null) propertyTreeView.Refresh(this);
        }
    }

    /// <summary>
    /// The ModelView is the three-dimensional presentation of a single <see cref="Model"/>.
    /// </summary>

    public class ModelView : IShowPropertyImpl, ICommandHandler, IView, IActionInputView
    {
        //public event RepaintView RepaintDrawingEvent;
        //public event RepaintView RepaintSelectEvent;
        //public event RepaintView RepaintActiveEvent;
        //public event RepaintView RepaintBackgroundEvent;

        //internal event PaintView PaintDrawingEvent;
        internal event PaintView PaintSelectEvent;
        internal event PaintView PaintActiveEvent;
        /// <summary>
        /// Raised during each paint cycle after the model and the background (grid, drawing plane, coordinate cross) have been painted and before
        /// the selection and feedback handlers are called. The z-buffer is switched off at this point, so whatever the handler draws appears in front of
        /// the model. Handlers are registered with <see cref="IView.SetPaintHandler(PaintBuffer.DrawingAspect, PaintView)"/> for
        /// <see cref="PaintBuffer.DrawingAspect.Background"/>.
        /// </summary>
        public event PaintView PaintBackgroundEvent;
        /// <summary>
        /// Raised at the very beginning of each paint cycle, right after the canvas has been cleared with the <see cref="BackgroundColor"/> and before
        /// the projection is set and the model is painted. Use it to draw a custom background (e.g. a gradient or an image) behind the model.
        /// </summary>
        public event PaintView PaintClearEvent;
        /// <summary>
        /// Which background paint tasks were handled by the PrePaintBackground event (flags, combine with "|")
        /// </summary>
        public enum BackgroungTaskHandled
        {
            /// <summary>
            /// Nothing handled
            /// </summary>
            Nothing = 0x00,
            /// <summary>
            /// Grid was painted
            /// </summary>
            Grid = 0x01,
            /// <summary>
            /// Drawingplane was painted
            /// </summary>
            DrawingPlane = 0x02,
            /// <summary>
            /// Coordinate cross and arrows were painted
            /// </summary>
            CoordCross = 0x04
        }
        /// <summary>
        /// Delegate definition for background painting event. The painting of the coordinate cross and arrows, the grid and the DrawingPlane
        /// can be modified using this event
        /// </summary>
        /// <param name="paintToBackground">Painting engine</param>
        /// <param name="modelView">ModelView issuing the event</param>
        /// <param name="handled">Set flags to indicate which tasks were handled</param>
        public delegate void PaintBackgroundDelegate(IPaintTo3D paintToBackground, ModelView modelView, out BackgroungTaskHandled handled);
        /// <summary>
        /// Event to modify backgroung painting
        /// </summary>
        public event PaintBackgroundDelegate PrePaintBackground;
        /// <summary>
        /// Delegate definition for notification of changes of the view position or direction
        /// </summary>
        /// <param name="modelView">Issuing ModelView</param>
        /// <param name="projection">the new projection</param>
        public delegate void ProjectionChangedDelegate(ModelView modelView, Projection projection);
        /// <summary>
        /// Event for notification of view position and direction changes
        /// </summary>
        public event ProjectionChangedDelegate ProjectionChangedEvent;

        /// <summary>
        /// Provide an event handler for the mouse move message here if you want to manipulate the mouse input to this ModelView
        /// </summary>
        public event MouseFilterDelegate MouseMove;
        /// <summary>
        /// Provide an event handler for the mouse down message here if you want to manipulate the mouse input to this ModelView
        /// </summary>
        public event MouseFilterDelegate MouseDown;
        /// <summary>
        /// Provide an event handler for the mouse up message here if you want to manipulate the mouse input to this ModelView
        /// </summary>
        public event MouseFilterDelegate MouseUp;
        /// <summary>
        /// Provide an event handler for the mouse wheel message here if you want to manipulate the mouse input to this ModelView
        /// </summary>
        public event MouseFilterDelegate MouseWheel;
        /// <summary>
        /// Provide an event handler for the mouse double click message here if you want to manipulate the mouse input to this ModelView
        /// </summary>
        public event MouseFilterDelegate MouseDoubleClick;

        private ProjectedModel projectedModel;
        private Project project;
        private bool zAxisUp;
        internal bool projectedModelNeedsRecalc; // the view has been rotated with the mouse, the scroll position must be updated when the rotation ends
        private GeoPoint? rotationCenter; // the point the view rotates around while the mouse rotates it and no fix point is set, found once per rotation
        private static bool UseOpenGl = Settings.GlobalSettings.GetBoolValue("UseOpenGl", true);
        private static double mouseWheelZoomFactor = Settings.GlobalSettings.GetDoubleValue("MouseWheelZoomFactor", 1.1);
        private GeoPoint fixPoint;
        private bool fixPointValid;
        private double distance; // Entfernung vom fixPoint bei perspektivischer Ansicht
        private bool allowDrag;
        private bool allowDrop;
        private bool allowContextMenu;
        private Color? backgroundColor;
        private IGeoObject lastSnapObject;
        private SnapPointFinder.DidSnapModes lastSnapMode;
        private Plane lastSnapPlane;
        private double displayPrecision;
        private BoundingCube additionalExtent;

        private BlockRef dragBlock; // ein Symbol wird aus der Bibliothek per DragDrop plaziert
        /// <summary>
        /// Handler for <see cref="DisplayChangedEvent"/>.
        /// </summary>
        /// <param name="sender">The <see cref="ModelView"/> whose display changed</param>
        /// <param name="displayChangeArg">The reason of the change (zoom, scroll direction or unknown)</param>
        public delegate void DisplayChangedDelegate(object sender, DisplayChangeArg displayChangeArg);
        /// <summary>
        /// Raised when the visible part of the model changes by scrolling, zooming with the mouse wheel or rotating the view with the mouse.
        /// The <see cref="DisplayChangeArg"/> tells the reason. Actions use it to update feedback that depends on the current view.
        /// </summary>
        public event DisplayChangedDelegate DisplayChangedEvent;
        private Point lastPanPosition;
        static int dbg = 0; // nur debug!
        private int dbgcnt;
        private bool painting = false; //True during OnPaint. To avoid reentrancy.
        /// <summary>
        /// Creates a view for the provided project. The view is not usable until its <see cref="ProjectedModel"/> has been set, which determines the
        /// model and the projection; <see cref="Project.GetStandardModelView(Model)"/> does both. To show the view, add it to the frame
        /// (<see cref="FrameImpl.AddView(IView)"/>) and make it the <see cref="IFrame.ActiveView"/>. The flags <see cref="AllowDrag"/>,
        /// <see cref="AllowDrop"/> and <see cref="AllowContextMenu"/> are initialized from the global settings.
        /// </summary>
        /// <param name="project">The project that contains the model and the layer list</param>
        public ModelView(Project project)
        {
            this.project = project;
            base.resourceIdInternal = "ModelView";
            project.LayerList.LayerAddedEvent += OnLayerListLayerAdded;
            project.LayerList.LayerRemovedEvent += OnLayerListLayerRemoved;
            project.LayerList.DidModifyEvent += OnLayerListDidModify;
            // ist wohl fest mit diesem projekt verbunden, wird nie gelöst, also auch keine events abmelden
            // bzw. das loslösen noch implementieren
            projectedModelNeedsRecalc = false;
            dbgcnt = ++dbg;
            zAxisUp = true;
            allowDrag = Settings.GlobalSettings.GetBoolValue("AllowDrag", true);
            allowDrop = Settings.GlobalSettings.GetBoolValue("AllowDrop", true);
            allowContextMenu = Settings.GlobalSettings.GetBoolValue("AllowContextMenu", true);
            displayPrecision = -1.0; // automatisch
            additionalExtent = BoundingCube.EmptyBoundingCube;
        }

        /// <summary>
        /// Sets the precision for the display of non linear entities (e.g. arcs). Choose a small value for high precision.
        /// </summary>
        /// <param name="precision">Maximum deviation from exact position</param>
        public void SetDisplayPrecision(double precision)
        {
            displayPrecision = precision;
            if (precision == 0.0)
            {   // einmalig fest setzen
                double precisionFactor = Settings.GlobalSettings.GetDoubleValue("HighestDisplayPrecision", 1e5);
                displayPrecision = Math.Max(1.0 / Projection.WorldToDeviceFactor, Model.Extent.MaxSide / precisionFactor);
            }
            {
                Invalidate();
            }
        }
        /// <summary>
        /// Finalizer without effect; the view does not own unmanaged resources.
        /// </summary>
        ~ModelView()
        {
        }
        void OnLayerListDidModify(object sender, EventArgs args)
        {   // Name eines Layer geändert (z.B.)
            subEntries = null; // alle Properties wegmachen
            if (propertyTreeView != null)
            {
                propertyTreeView.Refresh(this);
            }
        }
        void OnLayerListLayerRemoved(LayerList sender, Layer removed)
        {
            if (projectedModel != null) projectedModel.RemoveVisibleLayer(removed);
            subEntries = null; // alle Properties wegmachen
            if (propertyTreeView != null)
            {
                propertyTreeView.Refresh(this);
            }
        }
        void OnLayerListLayerAdded(LayerList sender, Layer added)
        {
            if (projectedModel != null) projectedModel.AddVisibleLayer(added);
            subEntries = null; // alle Properties wegmachen
            if (propertyTreeView != null)
            {
                propertyTreeView.Refresh(this);
            }
        }
        /// <summary>
        /// The <see cref="CADability.ProjectedModel"/> shown by this view, which holds the model, the projection, the visible layers and the display
        /// lists. Setting it replaces the previous one: the view disconnects from the old projected model, registers for the repaint and projection
        /// changed events of the new one, applies the grid settings of the global settings to its projection, makes all layers of the project visible
        /// if the projected model has no visible layers yet, takes over its fix point and distance and refreshes the property page. The entry with the
        /// same name in the list of projected models of the project is replaced as well.
        /// </summary>
        public ProjectedModel ProjectedModel
        {
            get { return projectedModel; }
            set
            {
                project.SetModelView(value);
                if (projectedModel != null)
                {
                    if (canvas != null) projectedModel.Disconnect(canvas.PaintTo3D);
                    projectedModel.NeedsRepaintEvent -= ProjectedModelNeedsRepaint;
                    projectedModel.Projection.ProjectionChangedEvent -= OnProjectionChanged;
                }
                projectedModel = value;
                int griddisplaymode = Settings.GlobalSettings.GetIntValue("Grid.DisplayMode", 1);
                if (griddisplaymode > 0)
                {
                    projectedModel.Projection.Grid.DisplayMode = (Grid.Appearance)(griddisplaymode - 1);
                    projectedModel.Projection.Grid.Show = true;
                }
                else
                {
                    projectedModel.Projection.Grid.Show = false;
                }
                projectedModel.Projection.Grid.XDistance = Settings.GlobalSettings.GetDoubleValue("Grid.XDistance", 10.0);
                projectedModel.Projection.Grid.YDistance = Settings.GlobalSettings.GetDoubleValue("Grid.YDistance", 10.0);
                if (canvas != null) projectedModel.Connect(canvas.PaintTo3D);
                projectedModel.NeedsRepaintEvent += ProjectedModelNeedsRepaint;
                projectedModel.Projection.ProjectionChangedEvent += OnProjectionChanged;
                if (projectedModel.GetVisibleLayers().Length == 0)
                {   // bei neuen ProjektedModels ist kein Layer sichtbar. Dann alle sichtbar machen
                    foreach (Layer l in project.LayerList)
                    {
                        projectedModel.AddVisibleLayer(l);
                    }
                }
                fixPoint = projectedModel.fixPoint;
                distance = projectedModel.distance;
                subEntries = null; // alle Properties wegmachen
                if (propertyTreeView != null)
                {
                    propertyTreeView.Refresh(this);
                }
            }
        }

        void OnProjectionChanged(Projection sender, EventArgs args)
        {
            viewDirection = sender.Direction;
            if (projectionDirection != null) projectionDirection.Refresh();
            Model.InvalidateProjectionCache(Projection);
            if (ProjectionChangedEvent != null) ProjectionChangedEvent(this, Projection);
        }

        /// <summary>
        /// The name of the view, which is the name of its <see cref="ProjectedModel"/>. It is shown as the label of the view in the property page and
        /// must be unique among the model views of the project. Setting it does not check for duplicates; the property page renames a view through the project.
        /// </summary>
        public string Name
        {
            get
            {
                return projectedModel.Name;
            }
            set
            {
                projectedModel.Name = value;
            }
        }
        /// <summary>
        /// If true (the default), the view is kept upright when it is rotated with the mouse: the z-axis of the world always points up or down on the
        /// screen, never sideways. Setting it to true immediately turns a parallel projection into that orientation, rotating around the point in the
        /// center of the view. For a perspective projection (<see cref="Distance"/> greater than 0) the z-axis is always vertical.
        /// </summary>
        public bool ZAxisUp
        {
            get
            {
                return zAxisUp;
            }
            set
            {
                zAxisUp = value;
                if (ZAxisUp && distance == 0.0) // bei Zentral ist Z-Axis immer senkrecht
                {
                    ModOp pr = Projection.UnscaledProjection;
                    // jetzt noch die Z-Achse einrichten. Die kann senkrecht nach oben oder unten
                    // zeigen. Wenn die Z-Achse genau auf den Betrachter zeigt oder genau von ihm weg,
                    // dann wird keine Anpassung vorgenommen, weils sonst zu sehr wackelt
                    GeoVector haxis = Projection.InverseProjection * GeoVector.XAxis;
                    GeoVector vaxis = Projection.InverseProjection * GeoVector.YAxis;
                    GeoVector z = pr * GeoVector.ZAxis;
                    if (z.x == 0.0 && z.y == 0.0) return;
                    if (z.y < 0.0)
                    {   // Z-Achse soll nach unten zeigen
                        Angle a = new Angle(-GeoVector2D.YAxis, new GeoVector2D(z.x, z.y));
                        if (z.x < 0)
                        {
                            pr = pr * ModOp.Rotate(vaxis ^ haxis, -a.Radian);
                        }
                        else
                        {
                            pr = pr * ModOp.Rotate(vaxis ^ haxis, a.Radian);
                        }
                    }
                    else
                    {
                        Angle a = new Angle(GeoVector2D.YAxis, new GeoVector2D(z.x, z.y));
                        if (z.x < 0)
                        {
                            pr = pr * ModOp.Rotate(vaxis ^ haxis, a.Radian);
                        }
                        else
                        {
                            pr = pr * ModOp.Rotate(vaxis ^ haxis, -a.Radian);
                        }
                    }
                    // Fixpunkt bestimmen
                    Rectangle clientRect = canvas.ClientRectangle;
                    Point clcenter = clientRect.Location;
                    clcenter.X += clientRect.Width / 2;
                    clcenter.Y += clientRect.Height / 2;
                    SetViewDirection(pr, Projection.UnProject(clcenter), false);
                }
            }
        }
        /// <summary>
        /// The color with which the canvas is cleared before the model is painted. Unless set explicitly, it is the color setting "Colors.Background"
        /// of the frame (or of the global settings), and it follows changes of that setting. Setting it does not repaint; call <see cref="Invalidate"/>.
        /// </summary>
        public Color BackgroundColor
        {
            get
            {
                if (!backgroundColor.HasValue)
                {
                    backgroundColor = Color.AliceBlue;
                    if (Frame != null)
                    {
                        backgroundColor = Frame.GetColorSetting("Colors.Background", Color.AliceBlue);
                    }
                    else
                    {
                        object s = Settings.GlobalSettings.GetValue("Colors.Background");
                        if (s != null)
                        {
                            if (s.GetType() == typeof(Color)) backgroundColor = (Color)s;
                            if (s is ColorSetting) backgroundColor = (s as ColorSetting).Color;
                        }
                    }
                }
                return backgroundColor.Value;
            }
            set
            {
                backgroundColor = value;
            }
        }
        /// <summary>
        /// Repaints the view (the same as <see cref="Invalidate"/>). The name stems from the former display, where the background was kept in its own bitmap.
        /// </summary>
        public void RefreshBackground()
        {
            canvas?.Invalidate();
        }
        #region Scroll und Zoom
        /// <summary>
        /// Computes the visible fraction and the scroll position of the current display extent (the extent of the projected model, enlarged by 10%)
        /// and raises <see cref="ScrollPositionChangedEvent"/> with these values, so that the host can update its scroll bars. Nothing happens when
        /// the extent or the display rectangle is empty.
        /// </summary>
        public void RecalcScrollPosition()
        {
            Rectangle d = DisplayRectangle;
            BoundingRect e = projectedModel.GetDisplayExtent();
            if (e.IsEmpty() || d.IsEmpty) return;
            e = e * 1.1; // etwas Rand drum rum lassen, Konfigurierbar!!!
            double hPart = d.Width / e.Width; // dieser Anteil wird dargestellt: 1.0: Alles, >1.0 mehr als alles, <1.0 der Anteil
            double hPos;
            if (hPart >= 1.0) hPos = 0.0;
            else hPos = (d.Left - e.Left) / (e.Width - d.Width); // 0.0: ganz links, 1.0 ganz rechts
            double vPart = d.Height / e.Height; // dieser Anteil wird dargestellt: 1.0: Alles, >1.0 mehr als alles, <1.0 der Anteil
            double vPos;
            if (vPart >= 1.0) vPos = 0.0;
            else vPos = 1.0 - (d.Top - e.Bottom) / (e.Height - d.Height); // 0.0: ganz unten, , 1.0 ganz oben
            if (ScrollPositionChangedEvent != null) ScrollPositionChangedEvent(hPart, hPos, vPart, vPos);
        }
        /// <inheritdoc/>
        public void ZoomToRect(BoundingRect visibleRect)
        {
            if (canvas != null)
            {
                Rectangle clientRect = canvas.ClientRectangle;
                projectedModel.ZoomToRect(clientRect, visibleRect);
                canvas.Invalidate();
            }
        }
        /// <summary>
        /// Marks the display lists of the <see cref="ProjectedModel"/> as dirty and recalculates them. Call it when the projection or the display mode
        /// changed in a way that invalidates the cached display lists. The canvas is not invalidated, call <see cref="Invalidate"/> as well.
        /// To only record the display lists again, e.g. after the graphics device was lost, <see cref="CADability.ProjectedModel.InvalidateDisplayLists"/> is enough.
        /// </summary>
        public void ForceInvalidateAll()
        {
            projectedModel.ForceRecalc();
        }
        /// <summary>
        /// Starts a drag and drop operation with the provided objects as the data on the canvas of this view, see
        /// <see cref="ICanvas.DoDragDrop(GeoObjectList, DragDropEffects)"/>. The view must be connected to a canvas.
        /// </summary>
        /// <param name="dragList">The objects to drag</param>
        /// <param name="all">The effects (copy, move, link) the source allows</param>
        /// <returns>The effect that was performed by the drop target</returns>
        public DragDropEffects DoDragDrop(GeoObjectList dragList, DragDropEffects all)
        {
            return canvas.DoDragDrop(dragList, all);
        }
        /// <summary>
        /// Requests a repaint of the whole view. Nothing happens while the view is not connected to a canvas.
        /// </summary>
        public void Invalidate()
        {
            canvas?.Invalidate();
        }
        /// <summary>
        /// DEPRECATED, use <see cref="ZoomTotal(double)"/> instead.
        /// </summary>
        /// <param name="ClientRect"></param>
        /// <param name="Factor"></param>
        public void ZoomToModelExtent(Rectangle ClientRect, double Factor)
        {
            Rectangle clientRect = canvas.ClientRectangle;
            projectedModel.ZoomToModelExtent(ClientRect, Factor);
            canvas?.Invalidate();
            RecalcScrollPosition();
        }
        /// <summary>
        /// DEPRECATED, use <see cref="ZoomTotal(double)"/> instead.
        /// </summary>
        /// <param name="ClientRect"></param>
        /// <param name="Factor"></param>
        public void ZoomTotal(Rectangle ClientRect, double Factor)
        {
            Rectangle clientRect = canvas.ClientRectangle;
            if (clientRect.Width == 0 && clientRect.Height == 0) return;
            projectedModel.ZoomToModelExtent(ClientRect, Factor);
            canvas.Invalidate();
            RecalcScrollPosition();
        }
        /// <summary>
        /// Zoom to the extent of the displayed model. Use 1.1 as a factor to leave some small amound of border
        /// area blank. Use 1.0 to exactely fit into the window
        /// </summary>
        /// <param name="Factor">Additional scaling factor</param>
        public void ZoomTotal(double Factor)
        {
            ZoomToRect(Model.GetExtentForZoomTotal(Projection) * Factor);
        }
        /// <summary>
        /// Returns the area of the view plane that is currently visible in the canvas.
        /// </summary>
        /// <returns>The visible rectangle in the 2d coordinate system of the projection (the same system <see cref="ZoomToRect(BoundingRect)"/> expects)</returns>
        public BoundingRect GetVisibleBoundingRect()
        {
            Rectangle clr = canvas.ClientRectangle;
            return this.Projection.BoundingRectWorld2d(clr.Left, clr.Right, clr.Bottom, clr.Top);
        }
        #endregion
        #region ICommandHandler Members
        bool ICommandHandler.OnCommand(string MenuId)
        {
            switch (MenuId)
            {
                case "MenuId.Zoom.Total":
                    {
                        ZoomTotal(1.1);
                        return true;
                    }
                case "MenuId.Repaint":
                    {
                        projectedModel.ForceRecalc();
                        ForceInvalidateAll();
                        canvas?.Invalidate();
                        return true;
                    }
                case "MenuId.ModelView.Show":
                    if (Frame.ActiveView != this) base.Frame.ActiveView = this;
                    return true;
                case "MenuId.ModelView.Rename":
                    propertyTreeView.StartEditLabel(this);
                    return true;
                case "MenuId.ModelView.Remove":
                    project.RemoveModelView(this);
                    if (propertyTreeView != null)
                    {
                        propertyTreeView.Refresh(propertyTreeView.GetParent(this));
                    }
                    return true;
            }
            return false;
        }
        bool ICommandHandler.OnUpdateCommand(string MenuId, CommandState CommandState)
        {
            switch (MenuId)
            {
                case "MenuId.ModelView.Show":
                    {
                        CommandState.Checked = Frame.ActiveView == this;
                    }
                    return true;
            }
            return false;
        }
        void ICommandHandler.OnSelected(MenuWithHandler selectedMenuItem, bool selected) { }
        #endregion
        #region IView Members
        /// <inheritdoc/>
        public event ScrollPositionChanged ScrollPositionChangedEvent; // ist explizit schwierig
        void IView.OnPaint(PaintEventArgs e)
        {
            if (!painting)
            {
                painting = true;
                try
                {
                    Paint(e);
                }
                finally
                {   // an exception in Paint (e.g. from the IPaintTo3D implementation) still goes to the caller,
                    // but must not leave the flag set: the view would never paint again
                    painting = false;
                }
            }
        }
        private void Paint(PaintEventArgs e)
        {
            if (projectedModel == null || Projection == null) return; // should never happen
            IPaintTo3D paintTo3D = canvas.PaintTo3D;
            if (paintTo3D != null)
            {
                paintTo3D.MakeCurrent();
                paintTo3D.Clear(BackgroundColor);
                PaintClearEvent?.Invoke(e.ClipRectangle, this, paintTo3D);
                paintTo3D.UseZBuffer(true);
                BoundingCube bc = Model.Extent;
                bc.MinMax(Model.MinExtend);
                // sicherstellen, dass die komplette Rasterebene auch mit angezeigt wird
                BoundingRect ext = BoundingRect.EmptyBoundingRect;
                ext.MinMax(Projection.DrawingPlane.Project(new GeoPoint(bc.Xmin, bc.Ymin, bc.Zmin)));
                ext.MinMax(Projection.DrawingPlane.Project(new GeoPoint(bc.Xmin, bc.Ymin, bc.Zmax)));
                ext.MinMax(Projection.DrawingPlane.Project(new GeoPoint(bc.Xmin, bc.Ymax, bc.Zmin)));
                ext.MinMax(Projection.DrawingPlane.Project(new GeoPoint(bc.Xmin, bc.Ymax, bc.Zmax)));
                ext.MinMax(Projection.DrawingPlane.Project(new GeoPoint(bc.Xmax, bc.Ymin, bc.Zmin)));
                ext.MinMax(Projection.DrawingPlane.Project(new GeoPoint(bc.Xmax, bc.Ymin, bc.Zmax)));
                ext.MinMax(Projection.DrawingPlane.Project(new GeoPoint(bc.Xmax, bc.Ymax, bc.Zmin)));
                ext.MinMax(Projection.DrawingPlane.Project(new GeoPoint(bc.Xmax, bc.Ymax, bc.Zmax)));
                ext.Inflate(ext.Width, ext.Height);
                bc.MinMax(Projection.DrawingPlane.ToGlobal(new GeoPoint2D(ext.Left, ext.Bottom)));
                bc.MinMax(Projection.DrawingPlane.ToGlobal(new GeoPoint2D(ext.Left, ext.Top)));
                bc.MinMax(Projection.DrawingPlane.ToGlobal(new GeoPoint2D(ext.Right, ext.Bottom)));
                bc.MinMax(Projection.DrawingPlane.ToGlobal(new GeoPoint2D(ext.Right, ext.Top)));

                if (!additionalExtent.IsEmpty) bc.MinMax(additionalExtent);

                paintTo3D.SetProjection(Projection, bc);

                double precisionFactor = Settings.GlobalSettings.GetDoubleValue("HighestDisplayPrecision", 1e5);
                // HighestDisplayPrecision ist nicht interaktiv einstellbar, nur mit Programmcode
                // Wenn man weiter hineinzoomt, wird keine weitere Displayliste mehr berechnet
                // Sollte man dokumentieren
                if (displayPrecision > 0) paintTo3D.Precision = Math.Min(displayPrecision, Math.Max(1.0 / Projection.WorldToDeviceFactor, Model.Extent.MaxSide / precisionFactor));
                else paintTo3D.Precision = Math.Max(1.0 / Projection.WorldToDeviceFactor, Model.Extent.MaxSide / precisionFactor);

                try
                {
                    if (projectedModel.supressAutoRegeneration) (paintTo3D).DontRecalcTriangulation = true;
                    projectedModel.Paint(paintTo3D);
                    displayPrecision = paintTo3D.Precision; // keep this precision, even when zooming out
                    PaintBackground(paintTo3D);
                    paintTo3D.UseZBuffer(false);
                    PaintBackgroundEvent?.Invoke(e.ClipRectangle, this, paintTo3D);
                    paintTo3D.PaintFaces(PaintTo3D.PaintMode.All);
                    if (dragBlock != null)
                    {
                        dragBlock.PrePaintTo3D(paintTo3D);
                        dragBlock.PaintTo3D(paintTo3D);
                    }
                    if (Settings.GlobalSettings.GetBoolValue("ActionActiveObject.UseZBuffer", true)) paintTo3D.UseZBuffer(true);
                    if (PaintActiveEvent != null) PaintActiveEvent(e.ClipRectangle, this, paintTo3D);
                    if (PaintSelectEvent != null) PaintSelectEvent(e.ClipRectangle, this, paintTo3D);
                    paintTo3D.DontRecalcTriangulation = false;
                }
                catch (PaintTo3DOutOfMemory)
                {
                    // hier wirklich Collect aufrufen, damit die OpenGL Listen freigegeben werden
                    System.GC.Collect();
                    System.GC.WaitForPendingFinalizers(); // nicht entfernen! kein Debug
                    paintTo3D.FreeUnusedLists();
                }
                paintTo3D.FinishPaint();
            }
        }
        private void PaintBackground(IPaintTo3D PaintToBackground)
        {
            BackgroungTaskHandled bth = BackgroungTaskHandled.Nothing;
            if (PrePaintBackground != null) PrePaintBackground(PaintToBackground, this, out bth);
            Projection pr = this.Projection;
            bool displayGrid = (bth & BackgroungTaskHandled.Grid) == 0;
            bool displayDrawingPlane = (bth & BackgroungTaskHandled.DrawingPlane) == 0;
            bool displayCoordCross = (bth & BackgroungTaskHandled.CoordCross) == 0;
            ShowGrid(PaintToBackground, displayGrid, displayDrawingPlane);
            Color bckgnd = Color.AliceBlue;
            if (Frame != null)
                bckgnd = Frame.GetColorSetting("Colors.Background", Color.AliceBlue);
            Color infocolor;
            if (bckgnd.GetBrightness() > 0.5) infocolor = Color.Black;
            else infocolor = Color.White;
            if (displayCoordCross)
            {
                PaintCoordCross(PaintToBackground, pr, infocolor, Plane.XYPlane, false);
                if (!Precision.IsEqual(pr.DrawingPlane.Location, GeoPoint.Origin))
                {
                    if (bckgnd.GetBrightness() > 0.5) infocolor = Color.DarkGray;
                    else infocolor = Color.LightGray;
                    PaintCoordCross(PaintToBackground, pr, infocolor, pr.DrawingPlane, true);
                }
            }
        }
        void IView.OnSizeChanged(Rectangle oldRectangle)
        {
            Size newSize = Size.Empty;
            newSize = canvas.ClientRectangle.Size;
            if (newSize.Width > 0 && newSize.Height > 0)
            {
                if (canvas.PaintTo3D != null) canvas.PaintTo3D.Resize(newSize.Width, newSize.Height);
                // On the first sizing oldRectangle is empty (e.g. (0,0,0,0)): there is no previously visible area to keep.
                // Without this guard BoundingRectWorld2d returns a degenerate rectangle (width/height 0) and SetPlacement
                // divides by 0, the placement factor becomes infinity.
                if (oldRectangle.Width > 0 && oldRectangle.Height > 0)
                {
                    BoundingRect oldVisibleRect = this.Projection.BoundingRectWorld2d(oldRectangle.Left, oldRectangle.Right, oldRectangle.Bottom, oldRectangle.Top); // aus GetVisibleBoundingRect()
                    if (newSize.Height > 0 && oldVisibleRect.Height > 0.0)
                    {
                        if (oldVisibleRect.Width / oldVisibleRect.Height != newSize.Width / (double)newSize.Height)
                        {
                            double w = newSize.Width / (double)newSize.Height * oldVisibleRect.Height;
                            double center = oldVisibleRect.GetCenter().x;
                            oldVisibleRect.Left = center - w / 2.0;
                            oldVisibleRect.Right = center + w / 2.0;
                        }
                    }
                    ZoomToRect(oldVisibleRect);
                }
            }

        }
        void IView.HScroll(double Position)
        {
            Rectangle d = DisplayRectangle;
            BoundingRect e = projectedModel.GetDisplayExtent();
            if (e.IsEmpty() || d.IsEmpty) return;
            e = e * 1.1; // kommt mehrfach vor, konfigurierbar machen!
            double hPart = d.Width / e.Width; // dieser Anteil wird dargestellt: 1.0: Alles, >1.0 mehr als alles, <1.0 der Anteil
            if (hPart >= 1.0) return; // kein Scrollbereich frei, alles abgedeckt
            double NewLeftPos = d.Left - (e.Width - d.Width) * Position;
            int HScrollOffset = (int)(NewLeftPos - e.Left); // Betrag in Pixel
            if (HScrollOffset == 0) return;
            canvas?.Invalidate();
            projectedModel.Scroll(HScrollOffset, 0.0);
            if (HScrollOffset > 0)
            {
                if (DisplayChangedEvent != null) DisplayChangedEvent(this, new DisplayChangeArg(DisplayChangeArg.Reasons.ScrollLeft));
            }
            else
            {
                if (DisplayChangedEvent != null) DisplayChangedEvent(this, new DisplayChangeArg(DisplayChangeArg.Reasons.ScrollRight));
            }
        }
        void IView.VScroll(double Position)
        {
            Rectangle d = DisplayRectangle;
            BoundingRect e = projectedModel.GetDisplayExtent();
            if (e.IsEmpty() || d.IsEmpty) return;
            e = e * 1.1; // kommt mehrfach vor, konfigurierbar machen!
            double vPart = d.Height / e.Height;
            if (vPart >= 1.0) return; // kein Scrollbereich frei, alles abgedeckt
            double NewBottomPos = d.Bottom - (d.Height - e.Height) * Position;
            int VScrollOffset = (int)(NewBottomPos - e.Top); // Betrag in Pixel
            if (VScrollOffset == 0) return;
            canvas?.Invalidate();
            projectedModel.Scroll(0.0, VScrollOffset);
            if (VScrollOffset > 0)
            {
                if (DisplayChangedEvent != null) DisplayChangedEvent(this, new DisplayChangeArg(DisplayChangeArg.Reasons.ScrollUp));
            }
            else
            {
                if (DisplayChangedEvent != null) DisplayChangedEvent(this, new DisplayChangeArg(DisplayChangeArg.Reasons.ScrollDown));
            }
        }
        void IView.OnMouseDown(MouseEventArgs eIn)
        {
            MouseEventArgs e = eIn;
            if (MouseDown != null) if (MouseDown(this, ref e)) return;
            bool doScroll = e.Button == MouseButtons.Middle;
            if (e.Button == MouseButtons.Left && (Frame.UIService.ModifierKeys & Keys.Control) != 0)
                doScroll = true;
            if (doScroll)
            {
                canvas.Cursor = "SizeAll";
                lastPanPosition = new Point(e.X, e.Y);
            }
            rotationCenter = null; // a rotation with the mouse starts with this button press
            canvas.Frame.ActiveView = this;
            canvas.Frame.ActionStack.OnMouseDown(e, this);
        }
        void IView.OnMouseEnter(System.EventArgs e)
        {
            MouseOver(true);
            canvas.Frame.ActionStack.OnMouseEnter(e, this);
        }
        void IView.OnMouseHover(System.EventArgs e)
        {
            MouseOver(true);
            canvas.Frame.ActionStack.OnMouseHover(e, this);
        }
        void IView.OnMouseLeave(System.EventArgs e)
        {
            MouseOver(false);
            canvas.Frame.ActionStack.OnMouseLeave(e, this);
        }
        /// <summary>
        /// The mouse entered or left this view: it becomes the active view (see <see cref="FrameImpl.OnMouseOverView"/>, which only
        /// treats a split drawing area differently)
        /// </summary>
        private void MouseOver(bool entering)
        {
            if (canvas.Frame is FrameImpl frameImpl) frameImpl.OnMouseOverView(this, entering);
            else canvas.Frame.ActiveView = this;
        }
        /// <summary>
        /// Registers the paint handlers and the display change handlers, which the actions have registered with
        /// <paramref name="source"/>, with this view as well. Used for a view that is shown in an additional pane of a split
        /// drawing area while actions are running, so that the feedback and the selection of the actions show in it.
        /// Handlers of other objects, e.g. of a context menu that is shown in <paramref name="source"/> only, are not copied.
        /// </summary>
        internal void CopyActionHandlers(ModelView source)
        {
            if (source.PaintActiveEvent != null)
            {
                foreach (Delegate d in source.PaintActiveEvent.GetInvocationList())
                {
                    if (d.Target is CADability.Actions.Action) PaintActiveEvent += (PaintView)d;
                }
            }
            if (source.PaintSelectEvent != null)
            {
                foreach (Delegate d in source.PaintSelectEvent.GetInvocationList())
                {
                    if (d.Target is CADability.Actions.Action) PaintSelectEvent += (PaintView)d;
                }
            }
            if (source.DisplayChangedEvent != null)
            {
                foreach (Delegate d in source.DisplayChangedEvent.GetInvocationList())
                {
                    if (d.Target is CADability.Actions.Action) DisplayChangedEvent += (DisplayChangedDelegate)d;
                }
            }
        }
        /// <summary>
        /// Releases a view that the frame created for an additional pane of a split drawing area and no longer shows: the
        /// view stops following the changes of the project, the model and the projection, and drops the handlers of the actions,
        /// so that it can be garbage collected.
        /// </summary>
        internal void ReleasePaneView()
        {
            project.LayerList.LayerAddedEvent -= OnLayerListLayerAdded;
            project.LayerList.LayerRemovedEvent -= OnLayerListLayerRemoved;
            project.LayerList.DidModifyEvent -= OnLayerListDidModify;
            if (projectedModel != null)
            {
                projectedModel.NeedsRepaintEvent -= ProjectedModelNeedsRepaint;
                projectedModel.Projection.ProjectionChangedEvent -= OnProjectionChanged;
                projectedModel.DisconnectEvents();
            }
            PaintActiveEvent = null;
            PaintSelectEvent = null;
            DisplayChangedEvent = null;
        }
        void IView.OnMouseMove(MouseEventArgs eIn)
        {
            MouseEventArgs e = eIn;
            if (MouseMove != null) if (MouseMove(this, ref e)) return;
            bool doScroll = e.Button == MouseButtons.Middle;
            bool doDirection = false;
            if (e.Button == MouseButtons.Middle && (Frame.UIService.ModifierKeys & Keys.Control) != 0)
            {
                doScroll = false;
                doDirection = true;
            }
            if (doScroll) // && paintToOpenGl != null)
            {
                int HScrollOffset = e.X - lastPanPosition.X;
                int VScrollOffset = e.Y - lastPanPosition.Y;
                canvas?.Invalidate();
                projectedModel.Scroll(HScrollOffset, VScrollOffset);
                rotationCenter = null; // scrolling moves another point into the center of the view
                if (HScrollOffset > 0)
                {
                    if (DisplayChangedEvent != null) DisplayChangedEvent(this, new DisplayChangeArg(DisplayChangeArg.Reasons.ScrollLeft));
                }
                else
                {
                    if (DisplayChangedEvent != null) DisplayChangedEvent(this, new DisplayChangeArg(DisplayChangeArg.Reasons.ScrollRight));
                }
                if (VScrollOffset > 0)
                {
                    if (DisplayChangedEvent != null) DisplayChangedEvent(this, new DisplayChangeArg(DisplayChangeArg.Reasons.ScrollUp));
                }
                else
                {
                    if (DisplayChangedEvent != null) DisplayChangedEvent(this, new DisplayChangeArg(DisplayChangeArg.Reasons.ScrollDown));
                }
                lastPanPosition = new Point(e.X, e.Y);
            }
            if (doDirection) // && paintToOpenGl != null)
            {
                int HOffset = e.X - lastPanPosition.X;
                int VOffset = e.Y - lastPanPosition.Y;
                if (VOffset != 0 || HOffset != 0)
                {
                    //if (Math.Abs(VOffset) > Math.Abs(HOffset)) HOffset = 0;
                    //else VOffset = 0;
                    // bringt keine Vorteile
                    lastPanPosition = new Point(e.X, e.Y);
                    if (distance == 0.0)
                    {
                        GeoVector haxis = Projection.InverseProjection * GeoVector.XAxis;
                        GeoVector vaxis = Projection.InverseProjection * GeoVector.YAxis;
                        ModOp mh = ModOp.Rotate(vaxis, SweepAngle.Deg(HOffset / 5.0));
                        ModOp mv = ModOp.Rotate(haxis, SweepAngle.Deg(VOffset / 5.0));

                        ModOp project = Projection.UnscaledProjection * mv * mh;
                        // jetzt noch die Z-Achse einrichten. Die kann senkrecht nach oben oder unten
                        // zeigen. Wenn die Z-Achse genau auf den Betrachter zeigt oder genau von ihm weg,
                        // dann wird keine Anpassung vorgenommen, weils sonst zu sehr wackelt
                        GeoVector z = project * GeoVector.ZAxis;
                        if (ZAxisUp)
                        {
                            const double mindeg = 0.05; // nur etwas aufrichten, aber in jedem Durchlauf
                            if (z.y < -0.1)
                            {   // Z-Achse soll nach unten zeigen
                                Angle a = new Angle(-GeoVector2D.YAxis, new GeoVector2D(z.x, z.y));
                                if (a.Radian > mindeg) a.Radian = mindeg;
                                if (a.Radian < -mindeg) a.Radian = -mindeg;
                                if (z.x < 0)
                                {
                                    project = project * ModOp.Rotate(vaxis ^ haxis, -a.Radian);
                                }
                                else
                                {
                                    project = project * ModOp.Rotate(vaxis ^ haxis, a.Radian);
                                }
                                z = project * GeoVector.ZAxis;
                            }
                            else if (z.y > 0.1)
                            {
                                Angle a = new Angle(GeoVector2D.YAxis, new GeoVector2D(z.x, z.y));
                                if (a.Radian > mindeg) a.Radian = mindeg;
                                if (a.Radian < -mindeg) a.Radian = -mindeg;
                                if (z.x < 0)
                                {
                                    project = project * ModOp.Rotate(vaxis ^ haxis, a.Radian);
                                }
                                else
                                {
                                    project = project * ModOp.Rotate(vaxis ^ haxis, -a.Radian);
                                }
                                z = project * GeoVector.ZAxis;
                            }
                        }
                        // Fixpunkt bestimmen
                        Point clcenter = canvas.ClientRectangle.Location;
                        clcenter.X += canvas.ClientRectangle.Width / 2;
                        clcenter.Y += canvas.ClientRectangle.Height / 2;
                        // ium Folgenden ist Temporary auf true zu setzen und ein Mechanismus zu finden
                        // wie der QuadTree von ProjektedModel berechnet werden soll
                        //GeoVector newDirection = mv * mh * Projection.Direction;
                        //GeoVector oldDirection = Projection.Direction;
                        //GeoVector perp = oldDirection ^ newDirection;
                        if (fixPointValid)
                            SetViewDirection(project, fixPoint, true);
                        else
                        {
                            // The point in the center of the view is found once when the rotation starts and kept until it ends:
                            // picking it on every mouse move costs time with large models and lets the center of the rotation
                            // wander in depth.
                            if (!rotationCenter.HasValue) rotationCenter = FindRotationCenter(clcenter);
                            SetViewDirection(project, rotationCenter.Value, true);
                        }
                    }
                    else
                    {
                        GeoVector haxis = Projection.horizontalAxis;
                        GeoVector vaxis = Projection.verticalAxis;
                        ModOp mh = ModOp.Rotate(vaxis, SweepAngle.Deg(-HOffset / 5.0));
                        ModOp mv = ModOp.Rotate(haxis, SweepAngle.Deg(-VOffset / 5.0));
                        if (Precision.SameDirection(Projection.Direction, GeoVector.ZAxis, false))
                        {
                            mh = ModOp.Identity;
                            mv = ModOp.Rotate(GeoVector.XAxis, SweepAngle.Deg(-VOffset / 5.0));
                        }
                        GeoVector viewDirection = mv * mh * Projection.Direction;
                        //System.Diagnostics.Trace.WriteLine("viewDirection: " + viewDirection.ToString());
                        GeoPoint fromHere;
                        if (fixPointValid) fromHere = fixPoint - distance * viewDirection;
                        else fromHere = GeoPoint.Origin - distance * viewDirection;
                        // the scroll position is updated once when the rotation ends (projectedModelNeedsRecalc), the display lists do not
                        // depend on the view direction
                        ProjectedModel.SetViewDirection(fromHere, viewDirection, fixPoint, true);
                        canvas?.Invalidate();
                    }
                    if (Math.Abs(HOffset) > Math.Abs(VOffset))
                    {
                        if (HOffset > 0) canvas.Cursor = "PanEast";
                        else canvas.Cursor = "PanWest";
                    }
                    else
                    {
                        if (VOffset > 0) canvas.Cursor = "PanSouth";
                        else canvas.Cursor = "PanNorth";
                    }
                    projectedModelNeedsRecalc = true;
                }
                if (DisplayChangedEvent != null) DisplayChangedEvent(this, new DisplayChangeArg(DisplayChangeArg.Reasons.Unknown));

            }
            else
            {
                rotationCenter = null; // the rotation has ended, the next one finds its center again
                if (projectedModelNeedsRecalc)
                {
                    projectedModelNeedsRecalc = false;
                    RecalcScrollPosition();
                    if (DisplayChangedEvent != null) DisplayChangedEvent(this, new DisplayChangeArg(DisplayChangeArg.Reasons.Unknown));
                }
            }
            if (!doScroll && !doDirection)
            {
                // condorCtrl.Frame.ActiveView = this; // activeview soll sich nur bei Klick ändern
                canvas.Frame.ActionStack.OnMouseMove(e, this);
            }
        }
        void IView.OnMouseUp(MouseEventArgs eIn)
        {
            MouseEventArgs e = eIn;
            if (MouseUp != null) if (MouseUp(this, ref e)) return;
            IFrame frame = canvas.Frame;
            if (e.Button == MouseButtons.Middle && (Frame.UIService.ModifierKeys & Keys.Control) != 0 && (Frame.UIService.ModifierKeys & Keys.Shift) != 0)
            {
                GeoPoint wp;
                SnapPointFinder.SnapModes oldSnapMode = frame.SnapMode;
                frame.SnapMode = SnapPointFinder.SnapModes.SnapToObjectPoint;
                SnapPointFinder.DidSnapModes dsm = (this as IView).AdjustPoint(e.Location, out wp, null);
                frame.SnapMode = oldSnapMode;
                if (dsm != SnapPointFinder.DidSnapModes.DidNotSnap)
                {
                    fixPoint = wp;
                    fixPointValid = true;
                }
                else
                {
                    fixPointValid = false;
                }
                projectedModel.fixPoint = fixPoint;
            }
            frame.ActiveView = this;
            Frame.ActionStack.OnMouseUp(e, this);

            // folgenden Block habe ich hinten angestellt wg. ViewPointAction
            if (projectedModelNeedsRecalc)
            {
                projectedModelNeedsRecalc = false;
                RecalcScrollPosition();
            }
        }
        void IView.OnMouseWheel(MouseEventArgs eIn)
        {
            MouseEventArgs e = eIn;
            if (MouseWheel != null) if (MouseWheel(this, ref e)) return;

            double Factor;
            if (e.Delta > 0) Factor = 1.0 / mouseWheelZoomFactor;
            else if (e.Delta < 0) Factor = mouseWheelZoomFactor;
            else return;
            BoundingRect rct = GetVisibleBoundingRect();
            Point p = new Point(e.X, e.Y);
            p = canvas.PointToClient(Frame.UIService.CurrentMousePosition);
            GeoPoint2D p2 = this.Projection.PointWorld2D(p);
            rct.Right = p2.x + (rct.Right - p2.x) * Factor;
            rct.Left = p2.x + (rct.Left - p2.x) * Factor;
            rct.Bottom = p2.y + (rct.Bottom - p2.y) * Factor;
            rct.Top = p2.y + (rct.Top - p2.y) * Factor;
            this.ZoomToRect(rct);
            if (DisplayChangedEvent != null) DisplayChangedEvent(this, new DisplayChangeArg(DisplayChangeArg.Reasons.ZoomIn));
        }
        void IView.OnMouseDoubleClick(MouseEventArgs eIn)
        {
            MouseEventArgs e = eIn;
            if (MouseDoubleClick != null) if (MouseDoubleClick(this, ref e)) return;
        }
        void IView.ZoomDelta(double f)
        {
            double Factor = f;
            BoundingRect rct = GetVisibleBoundingRect();
            Rectangle clr = canvas.ClientRectangle;
            Point p = new Point((clr.Left + clr.Right) / 2, (clr.Bottom + clr.Top) / 2);
            GeoPoint2D p2 = this.Projection.PointWorld2D(p);
            rct.Right = p2.x + (rct.Right - p2.x) * Factor;
            rct.Left = p2.x + (rct.Left - p2.x) * Factor;
            rct.Bottom = p2.y + (rct.Bottom - p2.y) * Factor;
            rct.Top = p2.y + (rct.Top - p2.y) * Factor;
            this.ZoomToRect(rct);
        }
        void IView.OnDragDrop(DragEventArgs drgevent)
        {
            IFrame Frame = canvas.Frame;
            //IFrameInternal FrameInternal = canvas.Frame as IFrameInternal;
            //if (FrameInternal.FilterDragDrop(drgevent)) return;
            if (dragBlock != null)
            {
                if ((drgevent.AllowedEffect & DragDropEffects.Move) > 0 && (drgevent.KeyState & 8) == 0)
                    drgevent.Effect = DragDropEffects.Move;
                else
                    drgevent.Effect = DragDropEffects.Copy;
                Point p = canvas.PointToClient(new Point(drgevent.X, drgevent.Y));
                GeoPoint newRefGP = projectedModel.Projection.DrawingPlanePoint(p);
                Block toDrop = dragBlock.ReferencedBlock;
                ModOp mop = ModOp.Translate(newRefGP - toDrop.RefPoint);
                toDrop.Modify(mop);
                for (int i = toDrop.Count - 1; i >= 0; i--)
                {
                    IGeoObject go = toDrop.Child(i);
                    if (go.Style != null && go.Style.Name == "CADability.EdgeStyle")
                    {
                        Layer l = go.Layer;
                        go.Style = Frame.Project.StyleList.Current;
                        // Layer wieder setzen? Ich denke nicht!
                    }
                    AttributeListContainer.UpdateObjectAttrinutes(Frame.Project, go);
                }
                bool move = false;
                if (drgevent.Effect == DragDropEffects.Move)
                {
                    if (toDrop.UserData.Contains("DragGuid") && Model.UserData.Contains("DragGuid"))
                    {
                        Guid g1 = (Guid)toDrop.UserData.GetData("DragGuid");
                        Guid g2 = (Guid)Model.UserData.GetData("DragGuid");
                        if (g1 == g2)
                        {
                            move = true;
                            Model.UserData.Add("DragGuid:" + g1.ToString(), mop); // modop an SelectObjectsAction weitergeben
                        }
                    }
                }
                if (!move)
                {

                    Model.Add(toDrop.Children);
                }
                dragBlock = null;
                canvas?.Invalidate();

            }

        }
        void IView.OnDragLeave(EventArgs e)
        {
            IFrame Frame = canvas.Frame;
            //IFrameInternal FrameInternal = canvas.Frame as IFrameInternal;
            //if (FrameInternal.FilterDragLeave(null)) return;
            dragBlock = null;
            canvas?.Invalidate();


        }
        /// <inheritdoc/>
        public void OnDragEnter(DragEventArgs drgevent)
        {
            IFrame Frame = canvas.Frame;
            //IFrameInternal FrameInternal = canvas.Frame as IFrameInternal;
            //FrameInternal.FilterDragEnter(drgevent); // das bolsche Ergebnis wird nicht verwendet. Ist das OK?
            //GeoObjectList importedData = FrameInternal.FilterDragGetData(drgevent);
            //if (importedData == null)
            //{
            GeoObjectList importedData = Frame.UIService.GetDataPresent(drgevent.Data);
            //}
            if (importedData != null)
            {
                Block bl = Block.Construct();

                for (int i = 0; i < importedData.Count; i++)
                    bl.Add(importedData[i]);
                if (importedData.UserData.Contains("DragDownPoint"))
                    bl.RefPoint = (GeoPoint)importedData.UserData.GetData("DragDownPoint");
                else
                {
                    BoundingRect br = importedData.GetExtent(Projection, false, false);
                    GeoPoint2D gp = br.GetCenter();
                    bl.RefPoint = new GeoPoint(gp.x, gp.y);
                }
                if (importedData.UserData.Contains("DragGuid"))
                {
                    bl.UserData.Add("DragGuid", importedData.UserData.GetData("DragGuid"));
                }
                dragBlock = BlockRef.Construct(bl);
                // neue Position ausrechnen
                Point p = canvas.PointToClient(new Point(drgevent.X, drgevent.Y));
                GeoPoint newRefGP = projectedModel.Projection.DrawingPlanePoint(p);

                ModOp mop = ModOp.Translate(newRefGP - dragBlock.RefPoint);
                dragBlock.Modify(mop);
                canvas?.Invalidate();
                if ((drgevent.AllowedEffect & DragDropEffects.Move) > 0 && (drgevent.KeyState & 8) == 0)
                    drgevent.Effect = DragDropEffects.Move;
                else
                    drgevent.Effect = DragDropEffects.Copy;
            }
        }
        /// <inheritdoc/>
        public void OnDragOver(DragEventArgs drgevent)
        {
            IFrame Frame = canvas.Frame;
            //IFrameInternal FrameInternal = canvas.Frame as IFrameInternal;
            //if (FrameInternal.FilterDragOver(drgevent)) return;
            if (dragBlock != null)
            {
                Point p = canvas.PointToClient(new Point(drgevent.X, drgevent.Y));
                GeoPoint newRefGP = projectedModel.Projection.DrawingPlanePoint(p);
                ModOp mop = ModOp.Translate(newRefGP - dragBlock.RefPoint);
                dragBlock.Modify(mop);
                canvas?.Invalidate();
                if ((drgevent.AllowedEffect & DragDropEffects.Move) > 0 && (drgevent.KeyState & 8) == 0)
                    drgevent.Effect = DragDropEffects.Move;
                else
                    drgevent.Effect = DragDropEffects.Copy;
            }
        }
        private ICanvas canvas;
        void IView.Connect(ICanvas canvas)
        {
            this.canvas = canvas;
            projectedModel?.Connect(canvas.PaintTo3D);
        }
        void IView.Disconnect(ICanvas canvas)
        {
            projectedModel?.Disconnect(canvas.PaintTo3D);
        }
        GeoObjectList IView.GetDataPresent(object data)
        {
            return Frame.UIService.GetDataPresent(data);
        }
        DragDropEffects IView.DoDragDrop(GeoObjectList dragList, DragDropEffects all)
        {
            return canvas.DoDragDrop(dragList, all);
        }
        ProjectedModel IView.ProjectedModel
        {
            get
            {
                return projectedModel;
            }
        }
        ICanvas IView.Canvas
        {
            get { return canvas; }
        }
        string IView.PaintType => "3D";
        void IView.SetCursor(string cursor)
        {

            canvas.Cursor = cursor;
        }
        void IView.Invalidate(PaintBuffer.DrawingAspect aspect, Rectangle ToInvalidate)
        {
            canvas?.Invalidate();
        }
        void IView.InvalidateAll()
        {
            // ForceInvalidateAll(); // das ist definitiv zuviel, bei FeedbackObjekten wird das aufgerufen und es bräuchte nur ein 
            // neuzeichnen der Feedback Objekte
            canvas?.Invalidate();
        }
        void IView.SetPaintHandler(PaintBuffer.DrawingAspect aspect, PaintView paintHandler)
        {
            switch (aspect)
            {
                case PaintBuffer.DrawingAspect.Background: PaintBackgroundEvent += paintHandler; break;
                //case PaintBuffer.DrawingAspect.Drawing: PaintDrawingEvent += paintHandler; break;
                case PaintBuffer.DrawingAspect.Select: PaintSelectEvent += paintHandler; break;
                case PaintBuffer.DrawingAspect.Active: PaintActiveEvent += paintHandler; break;
            }
        }
        void IView.RemovePaintHandler(PaintBuffer.DrawingAspect aspect, PaintView paintHandler)
        {
            switch (aspect)
            {
                case PaintBuffer.DrawingAspect.Background: PaintBackgroundEvent -= paintHandler; break;
                //case PaintBuffer.DrawingAspect.Drawing: PaintDrawingEvent -= paintHandler; break;
                case PaintBuffer.DrawingAspect.Select: PaintSelectEvent -= paintHandler; break;
                case PaintBuffer.DrawingAspect.Active: PaintActiveEvent -= paintHandler; break;
            }
        }
        /// <inheritdoc/>
        public Rectangle DisplayRectangle
        {
            get
            {
                return canvas.ClientRectangle;
            }
        }
        /// <summary>
        /// The <see cref="CADability.Model"/> shown by this view. Setting a different model creates a new <see cref="ProjectedModel"/> for it, keeping
        /// the projection and the name of the current one (a view without projected model gets a projection from the top), rebuilds the display lists
        /// and repaints.
        /// </summary>
        public Model Model
        {
            get
            {
                return projectedModel.Model;
            }
            set
            {
                Model m = value;
                Projection pr = null;
                string name = "";
                if (projectedModel != null)
                {
                    if (projectedModel.Model == m) return; // nix zu tun
                    pr = projectedModel.Projection;
                    name = projectedModel.Name;
                }
                else
                {
                    pr = new Projection(Projection.StandardProjection.FromTop);
                }
                this.ProjectedModel = new ProjectedModel(m, pr); // setzen der Property regelt den Rest
                this.ProjectedModel.Name = name;

                ForceInvalidateAll();
                canvas?.Invalidate();
            }
        }
        /// <summary>
        /// The <see cref="CADability.Projection"/> of the view: view direction, scaling, placement and drawing plane. It is the projection of the
        /// <see cref="ProjectedModel"/> and null as long as no projected model is set. Setting it replaces the projection of the projected model
        /// (which keeps a clone); the view is not repainted by itself.
        /// </summary>
        public Projection Projection
        {
            get
            {
                if (projectedModel == null) return null;
                return projectedModel.Projection;
            }
            set
            {
                if (projectedModel != null) projectedModel.Projection = value;
            }
        }
        void IView.ZoomToRect(BoundingRect World2D)
        {
            if (World2D.Width + World2D.Height < 1e-6) return;
            Projection.SetPlacement(DisplayRectangle, World2D);
            (this as IView).Invalidate(PaintBuffer.DrawingAspect.All, DisplayRectangle);
            RecalcScrollPosition();
        }
        SnapPointFinder.DidSnapModes IView.AdjustPoint(Point MousePoint, out GeoPoint WorldPoint, GeoObjectList ToIgnore)
        {
            SnapPointFinder spf = new SnapPointFinder();
            spf.FilterList = this.Frame.Project.FilterList;
            IFrame frame = canvas.Frame;
            spf.Init(MousePoint, projectedModel.Projection, frame.SnapMode, 5);
            spf.SnapMode = frame.SnapMode;
            spf.Snap30 = frame.GetBooleanSetting("Snap.Circle30", false);
            spf.Snap45 = frame.GetBooleanSetting("Snap.Circle45", false);
            spf.SnapLocalOrigin = frame.GetBooleanSetting("Snap.SnapLocalOrigin", false);
            spf.SnapGlobalOrigin = frame.GetBooleanSetting("Snap.SnapGlobalOrigin", false);
            spf.IgnoreList = ToIgnore;
            projectedModel.AdjustPoint(spf);
            WorldPoint = spf.SnapPoint; // ist auch gesetzt, wenn nicht gefangen (gemäß DrawingPlane)
            lastSnapObject = spf.BestObject;
            lastSnapMode = spf.DidSnap;
            if (spf.planeOnSurfaceValid) lastSnapPlane = spf.planeOnSurface;
            else lastSnapPlane = Plane.Invalid;
            return spf.DidSnap;
        }
        SnapPointFinder.DidSnapModes IView.AdjustPoint(GeoPoint BasePoint, Point MousePoint, out GeoPoint WorldPoint, GeoObjectList ToIgnore)
        {
            SnapPointFinder spf = new SnapPointFinder();
            spf.FilterList = this.Frame.Project.FilterList;
            IFrame frame = canvas.Frame;
            spf.Init(MousePoint, projectedModel.Projection, frame.SnapMode, 5, BasePoint);
            spf.SnapMode = frame.SnapMode;
            spf.Snap30 = frame.GetBooleanSetting("Snap.Circle30", false);
            spf.Snap45 = frame.GetBooleanSetting("Snap.Circle45", false);
            spf.SnapLocalOrigin = frame.GetBooleanSetting("Snap.SnapLocalOrigin", false);
            spf.SnapGlobalOrigin = frame.GetBooleanSetting("Snap.SnapGlobalOrigin", false);
            spf.IgnoreList = ToIgnore;
            projectedModel.AdjustPoint(spf);
            WorldPoint = spf.SnapPoint;
            lastSnapObject = spf.BestObject;
            lastSnapMode = spf.DidSnap;
            if (spf.planeOnSurfaceValid) lastSnapPlane = spf.planeOnSurface;
            else lastSnapPlane = Plane.Invalid;
            return spf.DidSnap;
        }
        GeoObjectList IView.PickObjects(Point MousePoint, PickMode pickMode)
        {
            Projection.PickArea pa = Projection.GetPickSpace(new Rectangle(MousePoint.X - 5, MousePoint.Y - 5, 10, 10));
            return Model.GetObjectsFromRect(pa, new HashSet<Layer>(projectedModel.GetVisibleLayers()), pickMode, null);
        }
        IShowProperty IView.GetShowProperties(IFrame Frame)
        {
            return this;
        }
        IGeoObject IView.LastSnapObject
        {
            get
            {
                return lastSnapObject;
            }
        }
        SnapPointFinder.DidSnapModes IView.LastSnapMode
        {
            get
            {
                return lastSnapMode;
            }
        }
        /// <summary>
        /// The plane of the face surface the last call to <see cref="IView.AdjustPoint(Point, out GeoPoint, GeoObjectList)"/>
        /// snapped to, or an invalid plane (<see cref="Plane.IsValid"/>). Not part of <see cref="IView"/>, so that
        /// implementations of that interface outside CADability need not provide it; other views never snap to a face surface.
        /// </summary>
        internal Plane LastSnapPlane => lastSnapPlane;
        #endregion
        #region IShowProperty
        private bool viewDirectionModified;
        private GeoVector viewDirection;
        private GeoVectorProperty projectionDirection;
        private LengthProperty projectionDistance;
        /// <inheritdoc/>
        public override string LabelText
        {
            get
            {
                // return StringTable.GetFormattedString("ModelView",name);
                return projectedModel.Name;
            }
        }
        /// <summary>
        /// Overrides <see cref="IShowPropertyImpl.EntryType"/>, 
        /// returns <see cref="ShowPropertyEntryType.GroupTitle"/>.
        /// </summary>
        public override ShowPropertyEntryType EntryType
        {
            get
            {
                return ShowPropertyEntryType.GroupTitle;
            }
        }
        /// <inheritdoc/>
        public override ShowPropertyLabelFlags LabelType
        {
            get
            {
                ShowPropertyLabelFlags res = ShowPropertyLabelFlags.Selectable | ShowPropertyLabelFlags.Editable | ShowPropertyLabelFlags.ContextMenu;
                if (Frame != null && Frame.ActiveView == this)
                {
                    res |= ShowPropertyLabelFlags.Bold;
                }
                return res;
            }
        }
        /// <inheritdoc/>
        public override void LabelChanged(string NewText)
        {
            if (NewText == this.Name) return;
            if (!Frame.Project.RenameModelView(this, NewText))
            {
                // Messagebox oder nicht?
            }
        }
        /// <inheritdoc/>
        public override void EndEdit(bool aborted, bool modified, string newValue)
        {
            if (newValue == this.Name) return;
            if (!Frame.Project.RenameModelView(this, newValue))
            {
                // display a Message-box?
            }
        }
        /// <summary>
        /// Overrides <see cref="PropertyEntryImpl.ContextMenu"/>, 
        /// returns the context menu with the id "MenuId.ModelView".
        /// (see <see cref="MenuResource.LoadMenuDefinition(string, bool, ICommandHandler)"/>)
        /// </summary>
        public override MenuWithHandler[] ContextMenu
        {
            get
            {
                Frame.ContextMenuSource = this;
                return MenuResource.LoadMenuDefinition("MenuId.ModelView", false, this);

            }
        }

        IShowProperty[] subEntries;
        /// <inheritdoc/>
        public override int SubEntriesCount
        {
            get
            {
                return SubEntries.Length;
            }
        }
        /// <inheritdoc/>
        public override IShowProperty[] SubEntries
        {
            get
            {
                if (subEntries == null)
                {   // man könnte auch die Events bei Added setzen und bei Removed wieder entfernen ...
                    List<IShowProperty> se = new List<IShowProperty>();
                    string[] modelNames = new string[Frame.Project.GetModelCount()];
                    for (int i = 0; i < Frame.Project.GetModelCount(); ++i)
                    {
                        modelNames[i] = Frame.Project.GetModel(i).Name;
                    }
                    string modelName;
                    if (Model != null) modelName = Model.Name;
                    else modelName = Frame.Project.GetActiveModel().Name;
                    MultipleChoiceProperty modelSelection = new MultipleChoiceProperty("ModelSelection", modelNames, modelName);
                    modelSelection.ValueChangedEvent += ModelSelectionChanged;
                    se.Add(modelSelection);
                    projectionDirection = new GeoVectorProperty(Frame, "ModelView.Projection.Direction");
                    projectionDirection.OnGetValue = () => viewDirection;
                    projectionDirection.OnSetValue = (v) => 
                    {
                        viewDirection = v;  // wird nur aufgehoben
                        viewDirectionModified = true;
                    };
                    projectionDirection.IsAngle = false;
                    projectionDirection.IsNormedVector = false;
                    projectionDirection.FilterCommandEvent += FilterProjectionDirectionCommand;
                    projectionDirection.ContextMenuId = "MenuId.Projection.Direction";
                    se.Add(projectionDirection);
                    projectionDistance = new LengthProperty(this, "Distance", "ModelView.Projection.Distance", Frame, false);
                    se.Add(projectionDistance);
                    se.Add(new DrawingPlaneProperty(Projection, Frame));
                    BooleanProperty lineWidthMode = new BooleanProperty("ModelView.LineWidthMode", "ModelView.LineWidthMode.Values");
                    lineWidthMode.GetBooleanEvent += GetLineWidthMode;
                    lineWidthMode.SetBooleanEvent += SetLineWidthMode;
                    lineWidthMode.BooleanValue = !projectedModel.UseLineWidth;
                    se.Add(lineWidthMode);
                    se.Add(Projection.Grid); // Achtung, projection kann sich ändern, dann stimmt diese Property nicht mehr
                    VisibleLayers vl = new VisibleLayers("ModelView.VisibleLayers", Frame.Project.LayerList);
                    vl.IsLayerVisibleEvent += IsLayerVisible;
                    vl.LayerVisibilityChangedEvent += OnLayerVisibilityChanged;
                    se.Add(vl);
                    BooleanProperty showHiddenLines = new BooleanProperty("ModelView.ShowHiddenLines", "ModelView.ShowHiddenLines.Values");
                    showHiddenLines.BooleanValue = Projection.ShowFaces;
                    showHiddenLines.BooleanChangedEvent += OnShowHiddenLinesChanged;
                    se.Add(showHiddenLines);
                    subEntries = se.ToArray();
                }
                return subEntries;
            }
        }
        void OnShowHiddenLinesChanged(object sender, bool newValue)
        {
            Projection.ShowFaces = newValue;
            propertyTreeView.Refresh(this);
            projectedModel.ForceRecalc();
            canvas?.Invalidate();
        }
        /// <inheritdoc/>
        public override void Added(IPropertyPage page)
        {
            if (propertyPage != null) propertyPage.OnSelectionChanged -= OnSelectionChanged;
            base.Added(page);
            page.OnSelectionChanged += OnSelectionChanged;
            viewDirectionModified = false;
            viewDirection = Projection.Direction;
            Projection.Grid.GridChangedEvent += OnGridChanged;
            Frame.SettingChangedEvent += OnSettingChanged;
            project.ModelsChangedEvent += OnModelsChanged;
        }
        /// <summary>
        /// Overrides <see cref="IShowPropertyImpl.Removed(IPropertyPage)"/>
        /// </summary>
        /// <param name="page">the IPropertyTreeView from which it was removed</param>
        public override void Removed(IPropertyPage page)
        {
            if (propertyPage != null) propertyPage.OnSelectionChanged -= OnSelectionChanged;
            // the selection will not leave the projection direction any more, so apply a pending change now
            if (viewDirectionModified) ApplyViewDirection(false); // no refresh: the page is just updating its list of entries
            Projection.Grid.GridChangedEvent -= OnGridChanged;
            Frame.SettingChangedEvent -= OnSettingChanged;
            project.ModelsChangedEvent -= OnModelsChanged;
            base.Removed(page);
            subEntries = null;
        }

        private bool GetLineWidthMode()
        {
            return !this.Projection.UseLineWidth;
        }
        private void SetLineWidthMode(bool val)
        {
            projectedModel.UseLineWidth = !val;
            this.Projection.UseLineWidth = !val;
            projectedModel.ForceRecalc(); // setzt das dirty Flag
            this.Model.ClearDisplayLists();
            canvas?.Invalidate();
        }
        /// <summary>
        /// If true, all curves are displayed with thin lines regardless of their line width attribute; if false (the default, from the global setting
        /// "View.UseLineWidth") the line widths are shown. Setting it rebuilds the display lists and refreshes the property page, but does not repaint
        /// by itself.
        /// </summary>
        public bool LineWidthMode
        {
            get
            {
                return !projectedModel.UseLineWidth;
            }
            set
            {
                projectedModel.UseLineWidth = !value;
                this.Projection.UseLineWidth = !value;
                projectedModel.ForceRecalc(); // setzt das dirty Flag
                this.Model.ClearDisplayLists();
                if (base.propertyTreeView != null && subEntries != null)
                {
                    for (int i = 0; i < subEntries.Length; ++i)
                    {
                        if (subEntries[i].HelpLink == "ModelView.LineWidthMode")
                        {
                            BooleanProperty lwprop = subEntries[i] as BooleanProperty;
                            if (lwprop != null) lwprop.Refresh();
                            break;
                        }
                    }
                    propertyTreeView.Refresh(this);
                }
            }
        }

        /// <summary>
        /// If true, the faces of the model are displayed shaded (filled and lit); if false only the edges and curves are drawn (wire frame). This is
        /// <see cref="CADability.Projection.ShowFaces"/> of the projection of this view. Setting it rebuilds the display lists and repaints.
        /// </summary>
        public bool IsShading
        {
            get
            {
                return Projection.ShowFaces;
            }
            set
            {
                Projection.ShowFaces = value;
                projectedModel.ForceRecalc();
                canvas?.Invalidate();
            }
        }

        /// <summary>
        /// Typing in the projection direction (or in one of its x, y, z sub entries) or in the distance only stores the new
        /// values (<see cref="viewDirectionModified"/>). They are applied when the selection in the control center moves
        /// to an entry outside the projection direction, so the view does not turn with every keystroke or with the
        /// intermediate vector while the components are typed one after the other.
        /// </summary>
        private void OnSelectionChanged(IPropertyEntry unselected, IPropertyEntry selected)
        {
            if (viewDirectionModified && !PropertyEntryTree.IsWithin(selected, projectionDirection))
            {
                ApplyViewDirection(true);
            }
        }
        /// <summary>
        /// Applies the stored <see cref="viewDirection"/> and <see cref="distance"/> to the projection and repaints.
        /// </summary>
        /// <param name="refreshEntry">true to show the direction in the control center again when it was rejected</param>
        private void ApplyViewDirection(bool refreshEntry)
        {
            viewDirectionModified = false;
            if (viewDirection.IsNullVector())
            {   // (0, 0, 0) is no direction: keep the current one and show it again
                viewDirection = Projection.Direction;
                if (refreshEntry) projectionDirection?.Refresh();
                return;
            }
            if (distance > 0)
            {
                GeoPoint fromHere;
                if (fixPointValid) fromHere = fixPoint - distance * viewDirection;
                else fromHere = GeoPoint.Origin - distance * viewDirection;
                ProjectedModel.SetViewDirection(fromHere, viewDirection, fixPoint, false);
            }
            else
            {
                ProjectedModel.SetViewDirection(viewDirection, false);
            }
            // repaint, because the projection direction changed
            ForceInvalidateAll();
            canvas?.Invalidate();
            RecalcScrollPosition();
        }
        #endregion
        /// <summary>
        /// Whether <see cref="FixPoint"/> holds a valid point. If true, rotating the view with the mouse turns the model around the fix point; otherwise
        /// the rotation takes place around the point in the center of the view (the object there, or else the point on the drawing plane).
        /// </summary>
        public bool FixPointValid
        {
            get
            {
                return fixPointValid;
            }
            set
            {
                fixPointValid = value;
            }
        }
        /// <summary>
        /// The point in world coordinates around which the view is rotated when the view direction is changed with the mouse, and the point the viewer
        /// looks at in a perspective projection (see <see cref="Distance"/>). The user sets it with Ctrl+Shift+middle mouse button on an object; setting
        /// it here also sets <see cref="FixPointValid"/>. The value is stored with the <see cref="ProjectedModel"/>.
        /// </summary>
        public GeoPoint FixPoint
        {
            get
            {
                return fixPoint;
            }
            set
            {
                fixPoint = value;
                fixPointValid = true;
                projectedModel.fixPoint = fixPoint; // weitergeben
            }
        }
        /// <summary>
        /// The distance of the viewer from the <see cref="FixPoint"/> for a perspective projection; 0.0 (the default) means parallel projection.
        /// Setting a value greater than 0 marks the view direction as modified, so that the perspective projection is applied when the projection
        /// properties in the property page lose the focus. The value is stored with the <see cref="ProjectedModel"/>.
        /// </summary>
        public double Distance
        {
            get
            {
                return distance;
            }
            set
            {
                distance = value;
                // hier muss man reagieren mit einer Änderung des Views
                if (distance > 0)
                {   // beim Focuswechsel ist das ausschlaggebend
                    viewDirectionModified = true;
                }
                projectedModel.distance = distance;
            }
        }
        /// <summary>
        /// Gets or sets a flag which controls the dragging from this view, whether this view may be a source to DragAndDrop.
        /// </summary>
        public bool AllowDrag
        {
            get
            {
                return allowDrag;
            }
            set
            {
                allowDrag = value;
            }
        }
        /// <summary>
        /// Gets or sets a flag which controls whether a dragged object may be dropped on this view.
        /// </summary>
        public bool AllowDrop
        {
            get
            {
                return allowDrop;
            }
            set
            {
                allowDrop = value;
            }
        }
        /// <summary>
        /// Gets or sets a flag which controls the context menu when a right mouse click in this view happens.
        /// </summary>
        public bool AllowContextMenu
        {
            get
            {
                return allowContextMenu;
            }
            set
            {
                allowContextMenu = value;
            }
        }

        /// <summary>
        /// Sets the unscaled projection (the rotation part of the view, see <see cref="CADability.Projection.UnscaledProjection"/>) and scrolls the
        /// view so that <paramref name="fixPoint"/> keeps its position on the screen, then the view is repainted. Used by
        /// the interactive rotation of the view with the mouse and by the view point action.
        /// </summary>
        /// <param name="project">The new unscaled projection: the rotation (and mirroring) of the world coordinate system into the view coordinate system</param>
        /// <param name="fixPoint">The point in world coordinates that keeps its position on the screen</param>
        /// <param name="mouseIsDown">True while the mouse is still rotating: only the view is repainted, which is all a new view direction needs,
        /// because the display lists do not depend on it. When false, the projected model collects its display lists again and the scroll
        /// position is updated. A caller that passes true must make sure that the scroll position is updated when the rotation ends, as the
        /// view itself does with the next mouse move after it.</param>
        public void SetViewDirection(ModOp project, GeoPoint fixPoint, bool mouseIsDown)
        {
            PointF before = projectedModel.Projection.ProjectF(fixPoint);
            projectedModel.SetViewDirection(project, true);
            PointF after = projectedModel.Projection.ProjectF(fixPoint);
            projectedModel.Scroll(before.X - after.X, before.Y - after.Y);

            // ForceInvalidateAll on every step of a rotation made the rotation slower the more objects the model has (issue #568)
            if (!mouseIsDown)
            {
                ForceInvalidateAll();
                RecalcScrollPosition();
            }
            canvas?.Invalidate();
#if DEBUG
            //BoundingRect br = GetVisibleBoundingRect();
            //GeoVector dir = this.Projection.Direction;

            //this.Projection.Direction = dir;
            //this.ZoomToRect(br);
#endif
        }
        /// <summary>
        /// Set the direction of the view, the center and the scaling factor
        /// </summary>
        /// <param name="direction">The direction</param>
        /// <param name="center">The center in worldcoordinates</param>
        /// <param name="scalingFactor">World units to pixel</param>
        public void SetProjection(GeoVector direction, GeoPoint center, double scalingFactor)
        {
            projectedModel.SetViewDirection(direction, false);
            if (scalingFactor == 0.0)
            {
                ZoomToRect(Model.GetExtentForZoomTotal(Projection) * 1.1);
            }
            else
            {
                Rectangle clr = canvas.ClientRectangle;
                double w = clr.Width * scalingFactor / 2.0;
                double h = clr.Height * scalingFactor / 2.0;
                projectedModel.ZoomToRect(clr, new BoundingRect(GeoPoint2D.Origin, w, h));
                PointF after = projectedModel.Projection.ProjectF(center);
                projectedModel.Scroll(clr.Width / 2 - after.X, clr.Height / 2 - after.Y);

                ForceInvalidateAll();
                canvas?.Invalidate();
                RecalcScrollPosition();
            }
        }
        /// <summary>
        /// If true, the display lists are not regenerated automatically when the user zooms in and a finer triangulation would be needed; the model
        /// is displayed with the precision of the existing display lists. Use it to keep the display responsive with large models. Setting it repaints the view.
        /// </summary>
        public bool SupressAutoRegeneration
        {
            get
            {
                return projectedModel.supressAutoRegeneration;
            }
            set
            {
                projectedModel.supressAutoRegeneration = value;
                canvas?.Invalidate();
            }
        }

        /// <summary>
        /// Rotates the view direction according to a mouse movement, as the view does itself when the mouse is moved with Ctrl and the middle button:
        /// 5 pixels of horizontal or vertical movement rotate by one degree around the vertical or horizontal axis of the screen. <see cref="ZAxisUp"/>
        /// is respected, the rotation takes place around the <see cref="FixPoint"/> (if valid) or the point in the center of the view, and the cursor
        /// shows the direction of the movement. Use it to implement a custom view rotation, e.g. from a mouse filter.
        /// </summary>
        /// <param name="lastMousePosition">Previous mouse position in client coordinates of the canvas</param>
        /// <param name="currentMousePosition">Current mouse position in client coordinates of the canvas</param>
        public void SetViewPosition(Point lastMousePosition, Point currentMousePosition)
        {
            int HOffset = currentMousePosition.X - lastMousePosition.X;
            int VOffset = currentMousePosition.Y - lastMousePosition.Y;
            if (VOffset != 0 || HOffset != 0)
            {

                lastMousePosition = new Point(currentMousePosition.X, currentMousePosition.Y);
                GeoVector haxis = Projection.InverseProjection * GeoVector.XAxis;
                GeoVector vaxis = Projection.InverseProjection * GeoVector.YAxis;
                ModOp mh = ModOp.Rotate(vaxis, SweepAngle.Deg(HOffset / 5.0));
                ModOp mv = ModOp.Rotate(haxis, SweepAngle.Deg(VOffset / 5.0));

                ModOp project = Projection.UnscaledProjection * mv * mh;
                // jetzt noch die Z-Achse einrichten. Die kann senkrecht nach oben oder unten
                // zeigen. Wenn die Z-Achse genau auf den Betrachter zeigt oder genau von ihm weg,
                // dann wird keine Anpassung vorgenommen, weils sonst zu sehr wackelt
                GeoVector z = project * GeoVector.ZAxis;
                if (ZAxisUp)
                {
                    const double mindeg = 0.05; // nur etwas aufrichten, aber in jedem Durchlauf
                    if (z.y < -0.1)
                    {   // Z-Achse soll nach unten zeigen
                        Angle a = new Angle(-GeoVector2D.YAxis, new GeoVector2D(z.x, z.y));
                        if (a.Radian > mindeg) a.Radian = mindeg;
                        if (a.Radian < -mindeg) a.Radian = -mindeg;
                        if (z.x < 0)
                        {
                            project = project * ModOp.Rotate(vaxis ^ haxis, -a.Radian);
                        }
                        else
                        {
                            project = project * ModOp.Rotate(vaxis ^ haxis, a.Radian);
                        }
                        z = project * GeoVector.ZAxis;
                    }
                    else if (z.y > 0.1)
                    {
                        Angle a = new Angle(GeoVector2D.YAxis, new GeoVector2D(z.x, z.y));
                        if (a.Radian > mindeg) a.Radian = mindeg;
                        if (a.Radian < -mindeg) a.Radian = -mindeg;
                        if (z.x < 0)
                        {
                            project = project * ModOp.Rotate(vaxis ^ haxis, a.Radian);
                        }
                        else
                        {
                            project = project * ModOp.Rotate(vaxis ^ haxis, -a.Radian);
                        }
                        z = project * GeoVector.ZAxis;
                    }
                }
                // Fixpunkt bestimmen
                Point clcenter = canvas.ClientRectangle.Location;
                clcenter.X += canvas.ClientRectangle.Width / 2;
                clcenter.Y += canvas.ClientRectangle.Height / 2;
                // ium Folgenden ist Temporary auf true zu setzen und ein Mechanismus zu finden
                // wie der QuadTree von ProjektedModel berechnet werden soll
                //GeoVector newDirection = mv * mh * Projection.Direction;
                //GeoVector oldDirection = Projection.Direction;
                //GeoVector perp = oldDirection ^ newDirection;

                GeoPoint fp;
                if (fixPointValid)
                {
                    fp = fixPoint;
                }
                else
                {
                    fp = Projection.UnProject(clcenter);
                }
                SetViewDirection(project, fp, true);
                if (Math.Abs(HOffset) > Math.Abs(VOffset))
                {
                    if (HOffset > 0) canvas.Cursor = "PanEast";
                    else canvas.Cursor = "PanWest";
                }
                else
                {
                    if (VOffset > 0) canvas.Cursor = "PanSouth";
                    else canvas.Cursor = "PanNorth";
                }
                projectedModelNeedsRecalc = true; // the scroll position is updated with the next mouse move that does not rotate
            }
        }
        /// <summary>
        /// Finds the point the view rotates around when no <see cref="FixPoint"/> is set: the nearest visible object under
        /// <paramref name="center"/>, or the point of the drawing plane there when no object is under it.
        /// </summary>
        /// <param name="center">The center of the view in client coordinates of the canvas</param>
        /// <returns>The center of the rotation in world coordinates</returns>
        private GeoPoint FindRotationCenter(Point center)
        {
            GeoPoint fp = Projection.UnProject(center);
            PickArea pa = Projection.GetPickSpace(new Rectangle(center.X - 5, center.Y - 5, 10, 10));
            double pd = Model.GetPickDistance(pa, new HashSet<Layer>(projectedModel.GetVisibleLayers()));
            if (pd != double.MaxValue) fp = pa.FrontCenter + pd * pa.Direction;
            else
            {
                Axis pb = Projection.PointBeam(center);
                try
                {
                    GeoPoint2D dpp = Projection.DrawingPlane.Intersect(pb);
                    fp = Projection.DrawingPlane.ToGlobal(dpp);
                }
                catch (PlaneException) { }
            }
            return fp;
        }
        /// <summary>
        /// Shows or hides the objects of a layer in this view. The visibility of layers is a property of the view (its <see cref="ProjectedModel"/>),
        /// not of the model; see also <see cref="IsLayerVisible(Layer)"/> and <see cref="GetVisibleLayers"/>.
        /// </summary>
        /// <param name="l">The layer</param>
        /// <param name="visible">True to show, false to hide the objects of the layer</param>
        public void SetLayerVisibility(Layer l, bool visible)
        {
            if (visible)
                projectedModel.AddVisibleLayer(l);
            else
                projectedModel.RemoveVisibleLayer(l);
        }
        /// <summary>
        /// Updates the scroll position after the view direction has been changed. The frame calls it after a menu command has changed
        /// the view direction. The projected model has no quadtree of its own any more which it would have to recalculate here.
        /// </summary>
        public void Recalc()
        {
            RecalcScrollPosition();
        }
        private void RepaintSynchronized()
        {   // wird aufgerufen wenn ein backgroundthread in projectedmodel ein besseres Bild
            // berechnet hat
            canvas?.Invalidate();
        }
        private void ProjectedModelNeedsRepaint(object Sender, NeedsRepaintEventArg Arg)
        {
            canvas?.Invalidate();
        }
        private void ShowGrid(IPaintTo3D PaintToBackground, bool displayGrid, bool displayDrawingPlane)
        {
            if (Frame == null) return;
            Color bckgnd = Frame.GetColorSetting("Colors.Background", Color.AliceBlue);
            Color clrgrd = Frame.GetColorSetting("Colors.Grid", Color.LightGoldenrodYellow);
            clrgrd = Color.FromArgb(128, clrgrd.R, clrgrd.G, clrgrd.B);
            // Raster darstellen
            Projection pr = this.Projection;
            double factor, ddx, ddy;
            pr.GetPlacement(out factor, out ddx, out ddy);
            BoundingCube bc = Model.Extent;
            bc.MinMax(Model.MinExtend);
            BoundingRect ext = BoundingRect.EmptyBoundingRect;
            ext.MinMax(pr.DrawingPlane.Project(new GeoPoint(bc.Xmin, bc.Ymin, bc.Zmin)));
            ext.MinMax(pr.DrawingPlane.Project(new GeoPoint(bc.Xmin, bc.Ymin, bc.Zmax)));
            ext.MinMax(pr.DrawingPlane.Project(new GeoPoint(bc.Xmin, bc.Ymax, bc.Zmin)));
            ext.MinMax(pr.DrawingPlane.Project(new GeoPoint(bc.Xmin, bc.Ymax, bc.Zmax)));
            ext.MinMax(pr.DrawingPlane.Project(new GeoPoint(bc.Xmax, bc.Ymin, bc.Zmin)));
            ext.MinMax(pr.DrawingPlane.Project(new GeoPoint(bc.Xmax, bc.Ymin, bc.Zmax)));
            ext.MinMax(pr.DrawingPlane.Project(new GeoPoint(bc.Xmax, bc.Ymax, bc.Zmin)));
            ext.MinMax(pr.DrawingPlane.Project(new GeoPoint(bc.Xmax, bc.Ymax, bc.Zmax)));
            ext.Inflate(ext.Width, ext.Height);

            // höchstens 200 Einheiten in der jeweiligen Richtung
            double dx = pr.Grid.XDistance;
            double dy = pr.Grid.YDistance;
            // A distance of 0 (e.g. while typing "0.5" in the grid entry) would never leave the loops below: the grid is not
            // shown then, but the drawing plane still needs a finite raster to compute its rectangle.
            bool validDistances = dx > 0.0 && dy > 0.0;
            if (!(dx > 0.0)) dx = 1.0;
            if (!(dy > 0.0)) dy = 1.0;
            while (ext.Width / dx > 200) dx = dx * 2.0;
            while (ext.Height / dy > 200) dy = dy * 2.0;
            int xstart = (int)(ext.Left / dx - 1);
            int xend = (int)(ext.Right / dx + 1);
            int ystart = (int)(ext.Bottom / dy - 1);
            int yend = (int)(ext.Top / dy + 1);
            if (validDistances && xend - xstart < 250 && yend - ystart < 250 && pr.Grid.Show && displayGrid)
            {
                switch (pr.Grid.DisplayMode)
                {
                    case Grid.Appearance.marks:
                        PaintToBackground.SetColor(clrgrd);
                        PaintToBackground.SetLineWidth(null); // 1.0 würde mit dem faktor multipliziert
                        PaintToBackground.SetLinePattern(null);
                        GeoPoint[] line1 = new GeoPoint[2];
                        GeoPoint[] line2 = new GeoPoint[2];
                        for (int x = xstart; x <= xend; ++x)
                        {
                            for (int y = ystart; y <= yend; ++y)
                            {
                                line1[0] = pr.DrawingPlane.ToGlobal(new GeoPoint2D(x * dx - 3.0 / factor, y * dy));
                                line1[1] = pr.DrawingPlane.ToGlobal(new GeoPoint2D(x * dx + 3.0 / factor, y * dy));
                                line2[0] = pr.DrawingPlane.ToGlobal(new GeoPoint2D(x * dx, y * dy - 3.0 / factor));
                                line2[1] = pr.DrawingPlane.ToGlobal(new GeoPoint2D(x * dx, y * dy + 3.0 / factor));
                                PaintToBackground.Polyline(line1);
                                PaintToBackground.Polyline(line2);
                            }
                        }
                        break;
                    case Grid.Appearance.dots:
                        // das ist nicht sehr optimal, man könnte zunächst auf das Pixelsystem
                        // runterrechnen und dann zeichnen
                        GeoPoint[] points = new GeoPoint[(xend - xstart + 1) * (yend - ystart + 1)];
                        for (int x = xstart; x <= xend; ++x)
                        {
                            for (int y = ystart; y <= yend; ++y)
                            {
                                GeoPoint2D p = new GeoPoint2D(x * dx, y * dy);
                                points[(x - xstart) * (yend - ystart + 1) + y - ystart] = pr.DrawingPlane.ToGlobal(p);
                            }
                        }
                        PaintToBackground.SetColor(clrgrd);
                        if (pr.Grid.DisplayMode == Grid.Appearance.dots)
                        {
                            PaintToBackground.Points(points, 1.0f, PointSymbol.Dot);
                        }
                        else
                        {
                            PaintToBackground.Points(points, 2.0f, PointSymbol.Dot);
                        }
                        break;
                    case Grid.Appearance.lines:
                        PaintToBackground.SetColor(clrgrd);
                        PaintToBackground.SetLineWidth(null); // 1.0 würde mit dem faktor multipliziert
                        PaintToBackground.SetLinePattern(null);
                        GeoPoint[] line = new GeoPoint[2];
                        for (int i = xstart; i <= xend; ++i)
                        {
                            line[0] = pr.DrawingPlane.ToGlobal(new GeoPoint2D(i * dx, ystart * dy));
                            line[1] = pr.DrawingPlane.ToGlobal(new GeoPoint2D(i * dx, yend * dy));
                            PaintToBackground.Polyline(line);
                        }

                        for (int i = ystart; i <= yend; ++i)
                        {
                            line[0] = pr.DrawingPlane.ToGlobal(new GeoPoint2D(xstart * dx, i * dy));
                            line[1] = pr.DrawingPlane.ToGlobal(new GeoPoint2D(xend * dx, i * dy));
                            PaintToBackground.Polyline(line);
                        }
                        break;
                    case Grid.Appearance.fields:
                        // der Hintergrund ist ja bereits gefüllt, die komische
                        // Anfangsbedingung bei y dient dem Versatz der ungeraden Reihen
                        // und dass es in allen Zoomstufen gleich bleibt.
                        PaintToBackground.PushState();
                        PaintToBackground.Blending(true);
                        PaintToBackground.SetColor(clrgrd);
                        for (int x = xstart; x <= xend; ++x)
                        {
                            for (int y = ystart + ((ystart + x) % 2); y <= yend; y += 2)
                            {
                                GeoPoint2D pp1 = new GeoPoint2D(x * dx, y * dy);
                                GeoPoint2D pp2 = new GeoPoint2D((x + 1) * dx, y * dy);
                                GeoPoint2D pp3 = new GeoPoint2D((x + 1) * dx, (y + 1) * dy);
                                GeoPoint2D pp4 = new GeoPoint2D(x * dx, (y + 1) * dy);
                                GeoPoint[] pf = new GeoPoint[4];
                                pf[0] = pr.DrawingPlane.ToGlobal(pp1);
                                pf[1] = pr.DrawingPlane.ToGlobal(pp2);
                                pf[2] = pr.DrawingPlane.ToGlobal(pp3);
                                pf[3] = pr.DrawingPlane.ToGlobal(pp4);
                                GeoVector[] normals = new GeoVector[4];
                                normals[0] = pr.DrawingPlane.Normal;
                                normals[1] = pr.DrawingPlane.Normal;
                                normals[2] = pr.DrawingPlane.Normal;
                                normals[3] = pr.DrawingPlane.Normal;
                                PaintToBackground.Triangle(pf, normals, new int[] { 0, 1, 2, 0, 2, 3 });
                            }
                        }
                        PaintToBackground.PopState();
                        break;
                }
            }
            else
            {   // raster in dieser Ansicht zu fein
            }
            if (pr.ShowDrawingPlane && displayDrawingPlane)
            {
                Color clrdrwpln = Frame.GetColorSetting("Colors.Drawingplane", Color.LightSkyBlue);
                PaintToBackground.PushState();
                PaintToBackground.Blending(true);
                PaintToBackground.SetColor(clrdrwpln);
                GeoPoint2D pp1 = new GeoPoint2D(xstart * dx, ystart * dy);
                GeoPoint2D pp2 = new GeoPoint2D(xend * dx, ystart * dy);
                GeoPoint2D pp3 = new GeoPoint2D(xend * dx, yend * dy);
                GeoPoint2D pp4 = new GeoPoint2D(xstart * dx, yend * dy);
                GeoPoint[] pf = new GeoPoint[4];
                pf[0] = pr.DrawingPlane.ToGlobal(pp1);
                pf[1] = pr.DrawingPlane.ToGlobal(pp2);
                pf[2] = pr.DrawingPlane.ToGlobal(pp3);
                pf[3] = pr.DrawingPlane.ToGlobal(pp4);
                GeoVector[] normals = new GeoVector[4];
                normals[0] = pr.DrawingPlane.Normal;
                normals[1] = pr.DrawingPlane.Normal;
                normals[2] = pr.DrawingPlane.Normal;
                normals[3] = pr.DrawingPlane.Normal;
                PaintToBackground.Triangle(pf, normals, new int[] { 0, 1, 2, 0, 2, 3 });
                PaintToBackground.PopState();
            }
        }
        private void PaintCoordCross(IPaintTo3D PaintToBackground, Projection pr, Color infocolor, Plane plane, bool local)
        {

            GeoPoint2D scr0 = pr.WorldToWindow(GeoPoint.Origin);
            GeoPoint2D scrx = pr.WorldToWindow(GeoPoint.Origin + GeoVector.XAxis);
            GeoPoint2D scry = pr.WorldToWindow(GeoPoint.Origin + GeoVector.YAxis);
            GeoPoint2D scrz = pr.WorldToWindow(GeoPoint.Origin + GeoVector.ZAxis);
            double scale = Math.Max(Math.Max(scrx | scr0, scry | scr0), scrz | scr0);
            double size;
            if (local) size = 13 / scale;
            else size = 20 / scale;
            GeoPoint org = plane.Location;

            PaintToBackground.UseZBuffer(false);
            PaintToBackground.SetColor(infocolor);
            PaintToBackground.SetLineWidth(null);
            PaintToBackground.SetLinePattern(null);
            PaintToBackground.Polyline(new GeoPoint[] { org, org + size * plane.DirectionX });
            PaintToBackground.Polyline(new GeoPoint[] { org, org + size * plane.DirectionY });
            PaintToBackground.Polyline(new GeoPoint[] { org, org + size * plane.Normal });
            GeoPoint p = org + size * plane.DirectionX;
            GeoVector v = plane.DirectionX ^ pr.Direction;
            if (!v.IsNullVector())
            {
                v.Norm();
                PaintTo3D.Arrow1(PaintToBackground, p + size / 4 * v, p - size / 4 * v, p + size / 2 * plane.DirectionX);
            }
            p = org + size * plane.DirectionY;
            v = plane.DirectionY ^ pr.Direction;
            if (!v.IsNullVector())
            {
                v.Norm();
                PaintTo3D.Arrow1(PaintToBackground, p + size / 4 * v, p - size / 4 * v, p + size / 2 * plane.DirectionY);
            }
            p = org + size * plane.Normal;
            v = plane.Normal ^ pr.Direction;
            if (!v.IsNullVector())
            {
                v.Norm();
                PaintTo3D.Arrow1(PaintToBackground, p + size / 4 * v, p - size / 4 * v, p + size / 2 * plane.Normal);
            }
            // if (!local && !pr.IsPerspective)
            {
                double d = size;
                PaintToBackground.PrepareText("Arial", "xyz0123456789+-°.,", FontStyle.Regular); // wg. einem komischen Fehler in PFOCAD:
                                                                                                 // dort kommen manchmal die Sortiernummern nicht, da wglUseFontOutlines nicht funktioniert. Wenn hier gleich alle Ziffern
                                                                                                 // erzeugt werden, dann passiert das nicht, denn hier geht es immer
                PaintToBackground.SetColor(infocolor);
                // die Buchstaben x,y,z am Ende der Achsen in Richtung der ProjectionPlane
                if (!Precision.SameDirection(pr.ProjectionPlane.Normal, plane.DirectionX, true))
                    PaintToBackground.Text(d * pr.ProjectionPlane.DirectionX, d * pr.ProjectionPlane.DirectionY, org + 2 * size * plane.DirectionX, "Arial", "x", FontStyle.Regular, Text.AlignMode.Center, Text.LineAlignMode.Center);
                if (!Precision.SameDirection(pr.ProjectionPlane.Normal, plane.DirectionY, true))
                    PaintToBackground.Text(d * pr.ProjectionPlane.DirectionX, d * pr.ProjectionPlane.DirectionY, org + 2 * size * plane.DirectionY, "Arial", "y", FontStyle.Regular, Text.AlignMode.Center, Text.LineAlignMode.Center);
                if (!Precision.SameDirection(pr.ProjectionPlane.Normal, plane.Normal, true))
                    PaintToBackground.Text(d * pr.ProjectionPlane.DirectionX, d * pr.ProjectionPlane.DirectionY, org + 2 * size * plane.Normal, "Arial", "z", FontStyle.Regular, Text.AlignMode.Center, Text.LineAlignMode.Center);
            }
            return;

            // alter Text:
            //double size;
            //if (local) size = 13;
            //else size = 20;
            //double factor, dx, dy;
            //pr.GetPlacement(out factor, out dx, out dy);
            //double d = size / factor;
            //// 9 Punkte für die beiden Pfeile, zunächst im DrawingPlane System, dann
            //// ins projizierte 2D System gewandelt
            //GeoPoint2D p1 = new GeoPoint2D(0.0, 0.0); // Ursprung
            //GeoPoint2D p2 = new GeoPoint2D(d, 0.0); // X-Pfeil Basis
            //GeoPoint2D p3 = new GeoPoint2D(d, -d / 4.0);
            //GeoPoint2D p4 = new GeoPoint2D(1.5 * d, 0.0);
            //GeoPoint2D p5 = new GeoPoint2D(d, d / 4.0);
            //GeoPoint2D p6 = new GeoPoint2D(0.0, d);
            //GeoPoint2D p7 = new GeoPoint2D(-d / 4.0, d);
            //GeoPoint2D p8 = new GeoPoint2D(0.0, 1.5 * d);
            //GeoPoint2D p9 = new GeoPoint2D(d / 4.0, d);
            //GeoPoint pz3 = new GeoPoint(0.0, 0.0, d);
            //PointF pp1 = pr.Project(plane.ToGlobal(p1));
            //PointF pp2 = pr.Project(plane.ToGlobal(p2));
            //PointF pp3 = pr.Project(plane.ToGlobal(p3));
            //PointF pp4 = pr.Project(plane.ToGlobal(p4));
            //PointF pp5 = pr.Project(plane.ToGlobal(p5));
            //PointF pp6 = pr.Project(plane.ToGlobal(p6));
            //PointF pp7 = pr.Project(plane.ToGlobal(p7));
            //PointF pp8 = pr.Project(plane.ToGlobal(p8));
            //PointF pp9 = pr.Project(plane.ToGlobal(p9));
            //PointF pz2 = pr.Project(plane.ToGlobal(pz3));
            //// 1. Pfeil in X-Richtung (geschlossener Pfeil)
            //PaintToBackground.UseZBuffer(false);
            //PaintToBackground.SetColor(infocolor);
            //PaintToBackground.SetLineWidth(1.0);
            //PaintToBackground.SetLinePattern(null);
            //PaintToBackground.Line2D(pp1, pp2); // die Achse selbst
            //if (local)
            //{   // der geschlossene Pfeil
            //    PaintToBackground.Line2D(pp3, pp4);
            //    PaintToBackground.Line2D(pp4, pp5);
            //    PaintToBackground.Line2D(pp5, pp3);
            //}
            //else
            //{
            //    PaintToBackground.Blending(true);
            //    PaintToBackground.SetColor(Color.FromArgb(128, infocolor));
            //    GeoPoint[] vertex = new GeoPoint[6];
            //    vertex[0] = new GeoPoint(1.5 * d, 0, 0); // Spitze
            //    vertex[1] = new GeoPoint(d, d / 4, 0);
            //    vertex[2] = new GeoPoint(d, -d / 4, 0);
            //    vertex[3] = new GeoPoint(1.5 * d, 0, 0); // Spitze
            //    vertex[4] = new GeoPoint(d, 0, d / 4);
            //    vertex[5] = new GeoPoint(d, 0, -d / 4);
            //    GeoVector[] normal = new GeoVector[6];
            //    normal[0] = GeoVector.ZAxis;
            //    normal[1] = GeoVector.ZAxis;
            //    normal[2] = GeoVector.ZAxis;
            //    normal[3] = GeoVector.YAxis;
            //    normal[4] = GeoVector.YAxis;
            //    normal[5] = GeoVector.YAxis;
            //    int[] ind = new int[6];
            //    ind[0] = 0;
            //    ind[1] = 1;
            //    ind[2] = 2;
            //    ind[3] = 3;
            //    ind[4] = 4;
            //    ind[5] = 5;
            //    PaintToBackground.Triangle(vertex, normal, ind);
            //}
            //// 2. Pfeil in Y-Richtung (offener Pfeil)
            //PaintToBackground.Blending(false);
            //PaintToBackground.SetColor(infocolor);
            //PaintToBackground.Line2D(pp1, pp6);
            //if (local)
            //{   // der offene Pfeil
            //    PaintToBackground.Line2D(pp7, pp8);
            //    PaintToBackground.Line2D(pp8, pp9);
            //}
            //else
            //{
            //    PaintToBackground.Blending(true);
            //    PaintToBackground.SetColor(Color.FromArgb(128, infocolor));
            //    GeoPoint[] vertex = new GeoPoint[6];
            //    vertex[0] = new GeoPoint(0, 1.5 * d, 0); // Spitze
            //    vertex[1] = new GeoPoint(0, d, d / 4);
            //    vertex[2] = new GeoPoint(0, d, -d / 4);
            //    vertex[3] = new GeoPoint(0, 1.5 * d, 0); // Spitze
            //    vertex[4] = new GeoPoint(d / 4, d, 0);
            //    vertex[5] = new GeoPoint(-d / 4, d, 0);
            //    GeoVector[] normal = new GeoVector[6];
            //    normal[0] = GeoVector.XAxis;
            //    normal[1] = GeoVector.XAxis;
            //    normal[2] = GeoVector.XAxis;
            //    normal[3] = GeoVector.ZAxis;
            //    normal[4] = GeoVector.ZAxis;
            //    normal[5] = GeoVector.ZAxis;
            //    int[] ind = new int[6];
            //    ind[0] = 0;
            //    ind[1] = 1;
            //    ind[2] = 2;
            //    ind[3] = 3;
            //    ind[4] = 4;
            //    ind[5] = 5;
            //    PaintToBackground.Triangle(vertex, normal, ind);
            //}
            //// 3. Linie in Z-Richtung (nur Linie)
            //PaintToBackground.Blending(false);
            //PaintToBackground.SetColor(infocolor);
            //PaintToBackground.Line2D(pp1, pz2);
            //if (!local)
            //{
            //    PaintToBackground.Blending(true);
            //    PaintToBackground.SetColor(Color.FromArgb(128, infocolor));
            //    GeoPoint[] vertex = new GeoPoint[6];
            //    vertex[0] = new GeoPoint(0, 0, 1.5 * d); // Spitze
            //    vertex[1] = new GeoPoint(d / 4, 0, d);
            //    vertex[2] = new GeoPoint(-d / 4, 0, d);
            //    vertex[3] = new GeoPoint(0, 0, 1.5 * d); // Spitze
            //    vertex[4] = new GeoPoint(0, d / 4, d);
            //    vertex[5] = new GeoPoint(0, -d / 4, d);
            //    GeoVector[] normal = new GeoVector[6];
            //    normal[0] = GeoVector.YAxis;
            //    normal[1] = GeoVector.YAxis;
            //    normal[2] = GeoVector.YAxis;
            //    normal[3] = GeoVector.XAxis;
            //    normal[4] = GeoVector.XAxis;
            //    normal[5] = GeoVector.XAxis;
            //    int[] ind = new int[6];
            //    ind[0] = 0;
            //    ind[1] = 1;
            //    ind[2] = 2;
            //    ind[3] = 3;
            //    ind[4] = 4;
            //    ind[5] = 5;
            //    PaintToBackground.Triangle(vertex, normal, ind);
            //}
            //if (!local)
            //{
            //    PaintToBackground.PrepareText("Arial", "xyz", FontStyle.Regular);
            //    PaintToBackground.SetColor(infocolor);
            //    // die Buchstaben x,y,z am Ende der Achsen in Richtung der ProjectionPlane
            //    if (!Precision.SameDirection(pr.ProjectionPlane.Normal, GeoVector.XAxis, true))
            //        PaintToBackground.Text(d * pr.ProjectionPlane.DirectionX, d * pr.ProjectionPlane.DirectionY, new GeoPoint(2 * d, 0, 0), "Arial", "x", FontStyle.Regular, Text.AlignMode.Center, Text.LineAlignMode.Center);
            //    if (!Precision.SameDirection(pr.ProjectionPlane.Normal, GeoVector.YAxis, true))
            //        PaintToBackground.Text(d * pr.ProjectionPlane.DirectionX, d * pr.ProjectionPlane.DirectionY, new GeoPoint(0, 2 * d, 0), "Arial", "y", FontStyle.Regular, Text.AlignMode.Center, Text.LineAlignMode.Center);
            //    if (!Precision.SameDirection(pr.ProjectionPlane.Normal, GeoVector.ZAxis, true))
            //        PaintToBackground.Text(d * pr.ProjectionPlane.DirectionX, d * pr.ProjectionPlane.DirectionY, new GeoPoint(0, 0, 2 * d), "Arial", "z", FontStyle.Regular, Text.AlignMode.Center, Text.LineAlignMode.Center);
            //}
        }
        private void OnGridChanged(Grid sender)
        {
            RefreshBackground();
        }
        private void FilterProjectionDirectionCommand(GeoVectorProperty sender, string menuId, CommandState commandState, ref bool handled)
        {
            bool zoomTotal = Settings.GlobalSettings.GetBoolValue("ModelView.AutoZoomTotal", true);
            if (commandState != null)
            {
                switch (menuId)
                {
                    case "MenuId.Projection.Direction.FromTop":
                        commandState.Checked = Precision.SameNotOppositeDirection(Projection.Direction, -GeoVector.ZAxis);
                        break;
                    case "MenuId.Projection.Direction.FromFront":
                        commandState.Checked = Precision.SameNotOppositeDirection(Projection.Direction, GeoVector.YAxis);
                        break;
                    case "MenuId.Projection.Direction.FromBack":
                        commandState.Checked = Precision.SameNotOppositeDirection(Projection.Direction, -GeoVector.YAxis);
                        break;
                    case "MenuId.Projection.Direction.FromLeft":
                        commandState.Checked = Precision.SameNotOppositeDirection(Projection.Direction, GeoVector.XAxis);
                        break;
                    case "MenuId.Projection.Direction.FromRight":
                        commandState.Checked = Precision.SameNotOppositeDirection(Projection.Direction, -GeoVector.XAxis);
                        break;
                    case "MenuId.Projection.Direction.FromBottom":
                        commandState.Checked = Precision.SameNotOppositeDirection(Projection.Direction, GeoVector.ZAxis);
                        break;
                    case "MenuId.Projection.Direction.Isometric":
                        {
                            GeoVector iso = new GeoVector(-1, -1, -1);
                            iso.Norm();
                            commandState.Checked = Precision.SameNotOppositeDirection(Projection.Direction, iso);
                        }
                        break;
                    case "MenuId.Projection.Direction.Perspective":
                        {
                            commandState.Checked = distance > 0;
                        }
                        break;
                }
            }
            else
            {
                switch (menuId)
                {
                    case "MenuId.Projection.Direction.FromTop":
                        viewDirection = -GeoVector.ZAxis;
                        viewDirectionModified = true;
                        handled = true;
                        break;
                    case "MenuId.Projection.Direction.FromFront":
                        viewDirection = GeoVector.YAxis;
                        viewDirectionModified = true;
                        handled = true;
                        break;
                    case "MenuId.Projection.Direction.FromBack":
                        viewDirection = -GeoVector.YAxis;
                        viewDirectionModified = true;
                        handled = true;
                        break;
                    case "MenuId.Projection.Direction.FromLeft":
                        viewDirection = GeoVector.XAxis;
                        viewDirectionModified = true;
                        handled = true;
                        break;
                    case "MenuId.Projection.Direction.FromRight":
                        viewDirection = -GeoVector.XAxis;
                        viewDirectionModified = true;
                        handled = true;
                        break;
                    case "MenuId.Projection.Direction.FromBottom":
                        viewDirection = GeoVector.ZAxis;
                        viewDirectionModified = true;
                        handled = true;
                        break;
                    case "MenuId.Projection.Direction.Isometric":
                        viewDirection = new GeoVector(-1, -1, -1);
                        viewDirection.Norm();
                        viewDirectionModified = true;
                        handled = true;
                        break;
                    case "MenuId.Projection.Direction.Orthogonal":
                        viewDirection = -Projection.DrawingPlane.Normal;
                        viewDirection.Norm();
                        viewDirectionModified = true;
                        handled = true;
                        break;
                    case "MenuId.Projection.Direction.Perspective":
                        {   // Umschalten zentral<>parallel
                            if (distance == 0.0)
                            {   // wir behalten die Richtung bei, stellen nur perspektivisch ein
                                distance = Model.Extent.Size / 2.0; // mal sehen, ob alle mit dem Wert zufrieden sind...
                                zoomTotal = true; // bei Änderung des Modus ZoomTotal, wo sollte sonst der Fixpunkt sein?
                            }
                            else
                            {
                                distance = 0.0;
                                zoomTotal = true; // bei Änderung des Modus ZoomTotal, wo sollte sonst der Fixpunkt sein?
                            }
                            if (projectionDistance != null) projectionDistance.Refresh();
                            projectedModel.distance = distance;
                            viewDirectionModified = true;
                            handled = true;
                        }
                        break;
                }
                if (handled)
                {
                    projectionDirection.Refresh();
                    if (viewDirectionModified) // sofort updaten bei Menueauswahl
                    {
                        if (false) // hier nicht, und wenn, dann auf Projection.SetDirectionAnimated beziehen (Settings.GlobalSettings.GetBoolValue("AnimateViewChange", true) && condorCtrl != null)
                        {
                            // ... Projection.SetDirectionAnimated  ...
                        }
                        else
                        {
                            if (distance == 0.0)
                            {
                                ProjectedModel.SetViewDirection(viewDirection, false);
                            }
                            else
                            {
                                GeoPoint fromHere;
                                if (fixPointValid) fromHere = fixPoint - distance * viewDirection;
                                else fromHere = GeoPoint.Origin - distance * viewDirection;
                                ProjectedModel.SetViewDirection(fromHere, viewDirection, fixPoint, false);
                            }

                            viewDirectionModified = false;
                            if (zoomTotal)
                            {
                                ZoomToRect(Model.GetExtentForZoomTotal(Projection) * 1.1);
                            }
                            // Repaint, wenn Projektionsrichtung sich ändert
                            ForceInvalidateAll();
                            canvas?.Invalidate();
                            RecalcScrollPosition();
                        }
                    }
                }
            }
        }

        private void OnSettingChanged(string Name, object NewValue)
        {
            if (Name == "Colors.Background" || Name == "Colors.Grid")
            {
                if (Name == "Colors.Background")
                {
                    if (NewValue is ColorSetting)
                    {
                        BackgroundColor = (NewValue as ColorSetting).Color;
                    }
                    if (NewValue is Color)
                    {
                        BackgroundColor = (Color)NewValue;
                    }
                }
                ForceInvalidateAll();
                canvas?.Invalidate();
            }
        }
        /// <summary>
        /// Checks whether the objects of the provided layer are shown in this view.
        /// </summary>
        /// <param name="l">The layer</param>
        /// <returns>True if the layer is visible in this view</returns>
        public bool IsLayerVisible(Layer l)
        {
            return projectedModel.IsLayerVisible(l);
        }
        /// <summary>
        /// Returns the layers whose objects are shown in this view.
        /// </summary>
        /// <returns>The visible layers</returns>
        public Layer[] GetVisibleLayers()
        {
            return projectedModel.GetVisibleLayers();
        }
        private void OnLayerVisibilityChanged(Layer l, bool isVisible)
        {
            if (isVisible) projectedModel.AddVisibleLayer(l);
            else projectedModel.RemoveVisibleLayer(l);
        }
        private void ModelSelectionChanged(object sender, object NewValue)
        {
            Model m = project.FindModel(NewValue as String);
            if (m == null) return;
            Projection pr = null;
            string viewname = "";
            if (projectedModel != null)
            {
                if (projectedModel.Model == m) return; // nix zu tun
                pr = projectedModel.Projection;
                viewname = projectedModel.Name;
            }
            else
            {
                pr = new Projection(Projection.StandardProjection.FromTop);
            }
            ProjectedModel pm = new ProjectedModel(m, pr);
            pm.Name = viewname;
            this.ProjectedModel = pm; // setzen der Property regelt den Rest

            ForceInvalidateAll();
            canvas?.Invalidate();
        }
        private void OnModelsChanged(Project sender, Model model, bool added)
        {
            subEntries = null;
            if (propertyTreeView != null)
            {
                propertyTreeView.Refresh(this);
            }
        }
        /// <summary>
        /// Scrolls the view by the provided number of pixels (as panning with the middle mouse button does), shows the "SizeAll" cursor, repaints
        /// and raises <see cref="DisplayChangedEvent"/>.
        /// </summary>
        /// <param name="HScrollOffset">Horizontal offset in pixels, positive moves the model to the right</param>
        /// <param name="VScrollOffset">Vertical offset in pixels, positive moves the model down</param>
        public void Scroll(int HScrollOffset, int VScrollOffset)
        {
            canvas.Cursor = "SizeAll";
            canvas?.Invalidate();
            projectedModel.Scroll(HScrollOffset, VScrollOffset);
            if (HScrollOffset > 0)
            {
                if (DisplayChangedEvent != null) DisplayChangedEvent(this, new DisplayChangeArg(DisplayChangeArg.Reasons.ScrollLeft));
            }
            else
            {
                if (DisplayChangedEvent != null) DisplayChangedEvent(this, new DisplayChangeArg(DisplayChangeArg.Reasons.ScrollRight));
            }
            if (VScrollOffset > 0)
            {
                if (DisplayChangedEvent != null) DisplayChangedEvent(this, new DisplayChangeArg(DisplayChangeArg.Reasons.ScrollUp));
            }
            else
            {
                if (DisplayChangedEvent != null) DisplayChangedEvent(this, new DisplayChangeArg(DisplayChangeArg.Reasons.ScrollDown));
            }
        }
        /// <summary>
        /// Not implemented: always returns null. Kept for compatibility with earlier versions.
        /// </summary>
        /// <returns>null</returns>
        [Obsolete("Removed in CADability 2.0: it returns null.")]
        public Bitmap GetContentsAsBitmap()
        {
            {
                return null;
            }
        }

        /// <summary>
        /// Enlarges the extent that is used to set up the depth range (near and far clipping planes) of the projection by the provided cube. Actions
        /// call it with the extent of the object they are constructing, so that feedback objects outside the model are not clipped. Passing an empty
        /// cube clears the additional extent.
        /// </summary>
        /// <param name="bc">The cube to include, or <see cref="BoundingCube.EmptyBoundingCube"/> to reset</param>
        public void SetAdditionalExtent(BoundingCube bc)
        {
            if (bc.IsEmpty) additionalExtent = bc; // this is the way to clear the additional extent
            else additionalExtent.MinMax(bc);
        }
        /// <summary>
        /// Intended to display the model transparent while an action shows its feedback inside the model; currently it only repaints the view.
        /// </summary>
        /// <param name="transparent">Not evaluated</param>
        public void MakeEverythingTranparent(bool transparent)
        {
            Invalidate();
        }
    }
}
