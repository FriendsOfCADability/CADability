using CADability;
using CADability.Actions;
using CADability.Attribute;
using CADability.Curve2D;
using CADability.GeoObject;
using CADability.Shapes;
using CADability.Substitutes;
using CADability.UserInterface;
using MathNet.Numerics.LinearAlgebra.Factorization;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using IOPath = System.IO.Path;
using System.Xml.Linq;
using static CADability.Projection;
using Path = CADability.GeoObject.Path;
using Point = CADability.Substitutes.Point;

namespace ShapeIt
{
    /// <summary>
    /// Class to enable Edges to reside in an <see cref="OctTree{T}"/>
    /// </summary>
    internal partial class ModellingPropertyEntries : PropertyEntryImpl, ICommandHandler
    {
        private List<IPropertyEntry> subEntries = new List<IPropertyEntry>(); // the list of property entries in this property page
        private IFrame cadFrame; // the frame (root object of cadability)
        private SelectObjectsAction selectAction; // the select action, which runs parallel to the modelling property page
        private bool modelligIsActive; // if true, there is no normal or "old" CADability selection, but every mouseclick of the SelectObjectsAction is handled here
        private bool selectionTabForced;
        private Feedback feedback;
        private PickArea lastPickArea; // for ComposeModellingEntries to avoid passing it to all methods
        private Point mouseDownPosition; // to check whether the user is dragging a selection rectangle
        private int dragWidth = 5; // Delta to to check for start dragging the selection rectangle
        private Point mouseCurrentPosition; // when dragging a selection rectangle, the second point
        private bool isDragging = false; // the user is dragging a selection rectangle
        private bool isMoving = false; // the user is moving the selected objects
        private bool isHotspotMoving = false; // the user is movind a hotspot
        private HashSet<IGeoObject> selectedObjects = new HashSet<IGeoObject>(); // the currently selected root objects 
        private GeoObjectList movingObjects = new GeoObjectList(); // a copy of the selected objects, used for moving
        private GeoPoint moveObjectsDownPoint;
        private bool downOnSelectedObjects;
        private ModOp accumulatedMovement; // when dragging objects this is the accumulation movement in respect to the original objects
        private HashSet<IGeoObject> currentlySelected = new HashSet<IGeoObject>(); // all curves, edges, faces which are currently shown in the subentries

        /// <summary>True while modelling mode is on (every click is handled by this page).</summary>
        public bool IsModellingActive => modelligIsActive;
        /// <summary>True when the modelling pick currently has something selected (curves/edges/faces shown as sub-entries).
        /// Lets the browser touch head tell a successful modelling pick from a miss (the action's own
        /// SelectedObjects list is always empty in modelling mode).</summary>
        public bool HasModellingSelection => currentlySelected.Count > 0;

        // Read access to the selection for the MCP server (document.get_selection, selector uiSelection).
        private int selectionVersion; // incremented whenever the selection changes
        private PickArea? lastClickPickArea; // pick area of the last single click (mouse or touch), null after a rectangle or programmatic selection
        private List<IGeoObject> lastClickObjects = new List<IGeoObject>(); // the objects found under the cursor by that click
        /// <summary>Monotonic counter, incremented whenever the selection is composed anew or cleared.</summary>
        internal int SelectionVersion => selectionVersion;
        /// <summary>The currently selected objects as picked: faces, curves of edges, curves, texts, solids.</summary>
        internal IReadOnlyCollection<IGeoObject> CurrentSelection => currentlySelected;
        /// <summary>Pick area of the click that made the current selection, or null when it was not made by a single click.</summary>
        internal PickArea? LastClickPickArea => lastClickPickArea;
        /// <summary>The objects found under the cursor by the last single click (see <see cref="LastClickPickArea"/>).</summary>
        internal IReadOnlyList<IGeoObject> LastClickObjects => lastClickObjects;
        /// <summary>ResourceId of the first level entry of this page that contains the current selection of the property page
        /// (e.g. "MenuId.Face", "MultipleEdges.Properties"), i.e. the category the user is focused on. Null when nothing is focused.</summary>
        internal string? FocusedCategoryResourceId
        {
            get
            {
                IPropertyEntry? pe = propertyPage?.GetCurrentSelection();
                while (pe != null && FindParent(this, pe) != this)
                {
                    pe = FindParent(this, pe);
                }
                return pe?.ResourceId;
            }
        }

        private Dictionary<IGeoObject, IGeoObject> selectedSameSurfaceBudies = new Dictionary<IGeoObject, IGeoObject>();

        private GeoObjectList selectedChildObjects = new GeoObjectList(); // when a face or feature is selected, it is listed here to maybe move it later
        private bool movingChildObject; // the current move operation is on a feature or a face, which is not in the model
        private HashSet<IHotSpot> activeHotspots = new HashSet<IHotSpot>();
        private IHotSpot selectedHotspot;
        private IHotSpot hotspotUnderCursor;
        private IGeoObject selectedObjectUnderCursor;
        MCPServer mcpServer;
#if !AVALONIA
        MCPServerForm? mcpServerForm = null;
#else
        MCPServerWindow? mcpServerWindow = null;
#endif
        MCPHttpServer? mcpHttpServer;
        SynchronizationContext uiContext = SynchronizationContext.Current ?? new SynchronizationContext();

        public ModellingPropertyEntries(IFrame cadFrame) : base("Modelling.Properties")
        {
            this.cadFrame = cadFrame;
            selectAction = cadFrame.ActiveAction as SelectObjectsAction;
            if (selectAction != null)
            {
                selectAction.SelectedObjectListChangedEvent += SelectedObjectListChanged;
                selectAction.ShowSelectedObjects = false; // we do the selection display with this class not with the SelectObjectsAction
            }
            cadFrame.ActionTerminatedEvent += ActionTerminated;
            cadFrame.ActionStartedEvent += ActionStarted;

            cadFrame.ViewsChangedEvent += ViewsChanged;
            modelligIsActive = true;
            selectionTabForced = false;

            cadFrame.ProjectOpenedEvent += OnProjectOpened;
            cadFrame.ProjectClosedEvent += OnProjectClosed;

            cadFrame.ProcessContextMenuEvent += ProcessContextMenu;

            feedback = new Feedback();
            feedback.Attach(cadFrame.ActiveView);
            FeedbackArrow.SetNumberFormat(cadFrame);
            ViewsChanged(cadFrame); // first initialisation

            mcpServer = new MCPServer(cadFrame, cadFrame.Project, this);
            mcpServer.TemplatesChanged += RefreshTemplateCommands;
            TemplateLibrary.EnsureSetting();
            uiContext = SynchronizationContext.Current ?? new SynchronizationContext();

            LayerProperties.EnsureExists(cadFrame.Project); // for the project that is already open at startup

#if AVALONIA
            // In Avalonia, post at Background priority so the main window is fully shown first.
            Avalonia.Threading.Dispatcher.UIThread.Post(
                () => { LoadTemplateLibrary(); StartMcpHttpServer(); },
                Avalonia.Threading.DispatcherPriority.Background);
#else
            // Defer startup until after the main window is visible.
            // Application.Idle fires once all pending startup messages have been processed.
            System.Windows.Forms.Application.Idle += OnFirstIdle;
#endif
        }

#if !AVALONIA
        private void OnFirstIdle(object? sender, EventArgs e)
        {
            System.Windows.Forms.Application.Idle -= OnFirstIdle;
            LoadTemplateLibrary();
            StartMcpHttpServer();
        }
#endif

        /// <summary>
        /// Loads the shipped and the user's templates (see <see cref="TemplateLibrary"/>) once the main window is
        /// shown: the front ends have subscribed to <see cref="TemplatesChanged"/> by then and build the toolbar, and
        /// files that could not be read are reported in one message.
        /// </summary>
        private void LoadTemplateLibrary()
        {
            List<string> problems = TemplateLibrary.LoadAll(mcpServer.templates, templateFiles, mcpServer.templateTranslations);
            RememberLoaded(templateFiles.SelectMany(file => file.Names));
            if (mcpServer.templates.Count > 0) mcpServer.OnTemplatesChanged();
            if (problems.Count > 0)
                cadFrame.UIService.ShowMessageBox(string.Join(Environment.NewLine, problems), StringTable.GetString("RpcTemplate.LoadProblems"), MessageBoxButtons.OK);
        }

        private void StartMcpHttpServer()
        {
            mcpHttpServer?.Dispose();
            mcpHttpServer = null;

            int preferredPort = Settings.GlobalSettings.GetIntValue("ShapeIt.ClaudeCode.Port", 3001);
            try
            {
                int port = FindFreePort(preferredPort);
                if (port != preferredPort)
                    Settings.GlobalSettings.SetValue("ShapeIt.ClaudeCode.Port", port);

                mcpHttpServer = new MCPHttpServer(mcpServer, uiContext, port);
                mcpHttpServer.RpcCallLogger = rpcJson =>
                {
#if !AVALONIA
                    var form = mcpServerForm;
                    if (form != null && !form.IsDisposed)
                        form.AppendRpcCall(rpcJson);
#else
                    // RpcCallLogger is already posted to the UI thread via uiContext (see MCPHttpServer).
                    mcpServerWindow?.AppendRpcCall(rpcJson);
#endif
                };
                mcpHttpServer.Start();

                // The MCP server always runs so that any AI client can connect. Only when Claude
                // Code is installed do we additionally register ShapeIt in its configuration.
                if (IsClaudeCodeInstalled())
                    RegisterInClaudeCode(port);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine($"[MCPHttpServer] Could not start: {ex.Message}");
                mcpHttpServer = null;
            }
        }

        // Detects Claude Code by looking for its well-known files and the CLI on PATH.
        private static bool IsClaudeCodeInstalled()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (File.Exists(IOPath.Combine(home, ".claude.json"))) return true;
            if (File.Exists(IOPath.Combine(home, ".claude", "settings.json"))) return true;

            string? pathVar = Environment.GetEnvironmentVariable("PATH");
            if (pathVar != null)
                foreach (string dir in pathVar.Split(IOPath.PathSeparator))
                    if (File.Exists(IOPath.Combine(dir, "claude.exe")) ||
                        File.Exists(IOPath.Combine(dir, "claude")))
                        return true;

            return false;
        }

        // Returns the lowest available TCP port starting from preferred.
        // Falls back to an OS-assigned port if the search range is exhausted.
        private static int FindFreePort(int preferred)
        {
            for (int port = preferred; port < preferred + 20; port++)
            {
                try
                {
                    var probe = new TcpListener(IPAddress.Loopback, port);
                    probe.Start();
                    probe.Stop();
                    return port;
                }
                catch (SocketException) { }
            }
            // Let the OS assign any free ephemeral port
            var fallback = new TcpListener(IPAddress.Loopback, 0);
            fallback.Start();
            int assigned = ((IPEndPoint)fallback.LocalEndpoint).Port;
            fallback.Stop();
            return assigned;
        }

        // Writes the ShapeIt MCP server entry into both Claude Code config files.
        private static void RegisterInClaudeCode(int port)
        {
            try
            {
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string url = $"http://localhost:{port}/";

                RegisterInSettingsJson(IOPath.Combine(home, ".claude", "settings.json"), url);
                RegisterInClaudeJson(IOPath.Combine(home, ".claude.json"), home, url);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine($"[MCPHttpServer] Could not update Claude Code config: {ex.Message}");
            }
        }

        // Updates ~/.claude/settings.json (used by the Claude Code CLI).
        private static void RegisterInSettingsJson(string path, string url)
        {
            JsonObject root;
            if (File.Exists(path))
                root = JsonNode.Parse(File.ReadAllText(path))?.AsObject() ?? new JsonObject();
            else
            {
                Directory.CreateDirectory(IOPath.GetDirectoryName(path)!);
                root = new JsonObject();
            }

            if (root["mcpServers"] is not JsonObject servers)
            {
                servers = new JsonObject();
                root["mcpServers"] = servers;
            }

            servers["shapeit"] = new JsonObject { ["type"] = "http", ["url"] = url };

            File.WriteAllText(path, root.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        }

        // Updates ~/.claude.json (used by Claude Code Desktop).
        // The home-directory entry uses forward slashes as key, matching the format written by `claude mcp add`.
        private static void RegisterInClaudeJson(string path, string home, string url)
        {
            if (!File.Exists(path)) return;

            var root = JsonNode.Parse(File.ReadAllText(path))?.AsObject();
            if (root == null) return;

            // The key may exist with either slash style depending on how it was originally created
            string keyFwd = home.Replace('\\', '/');
            string keyBack = home.Replace('/', '\\');
            JsonObject? entryFwd = root[keyFwd]?.AsObject();
            JsonObject? entryBack = root[keyBack]?.AsObject();
            JsonObject entry = entryFwd ?? entryBack ?? new JsonObject();
            if (entryFwd == null && entryBack == null)
                root[keyFwd] = entry;

            if (entry["mcpServers"] is not JsonObject servers)
            {
                servers = new JsonObject();
                entry["mcpServers"] = servers;
            }

            servers["shapeit"] = new JsonObject { ["type"] = "http", ["url"] = url };

            File.WriteAllText(path, root.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        }

        private void OnProjectClosed(Project theProject, IFrame theFrame)
        {
            theProject.GetModel(0).RemovingGeoObjectEvent -= OnObjectRemoved;
        }

        private void OnProjectOpened(Project theProject, IFrame theFrame)
        {
            LayerProperties.EnsureExists(theProject);
            theProject.GetModel(0).RemovingGeoObjectEvent += OnObjectRemoved;
            MCPServer previous = mcpServer;
            mcpServer = new MCPServer(theFrame, theProject, this);
            // templates belong to the application (add-ons with their toolbar), not to the project: they stay
            foreach (KeyValuePair<string, List<JsonElement>> template in previous.templates) mcpServer.templates[template.Key] = template.Value;
            previous.TemplatesChanged -= RefreshTemplateCommands;
            mcpServer.TemplatesChanged += RefreshTemplateCommands;
            if (mcpHttpServer != null)
                mcpHttpServer.Server = mcpServer;
        }

        private void OnObjectRemoved(IGeoObject go, ref bool cancel)
        {
            Clear();
        }

        private void ProcessContextMenu(ICommandHandler target, string MenuId, ref bool Processed)
        {
            if (MenuId == "MenuId.Object.Delete")
            {
                if (propertyPage.GetCurrentSelection() is IHandleKey handleKey)
                {    // so we don't have to implement it twice
                    if (handleKey.HandleKeyCommand(new KeyEventArgs(Keys.Delete))) Processed = true;
                }
            }
        }

        private void SelectedObjectListChanged(SelectObjectsAction sender, GeoObjectList selectedObjects)
        {
            // the user is in "old" selection mode and has changed the selction. Clear all selections in modelling mode
            // The selection has been modified by some other event, like exploding a path.
            // Here we need to reset the SelectObjectsAction and set the selection in this class
            if (modelligIsActive && selectedObjects.Count > 0)
            {
                cadFrame.ControlCenter.ShowPropertyPage("Modelling");
                GeoObjectList toSelect = new GeoObjectList(selectedObjects);
                sender.SetSelectedObjects(new GeoObjectList()); // nothing selected
                ComposeModellingEntries(toSelect, sender.Frame.ActiveView, null);
                cadFrame.ControlCenter.ShowPropertyPage("Modelling");
            }
            return; // do we need this at all? selection here happens with filter mouse messages, this makes things complicated

        }
        #region CADability events
        private void ViewsChanged(IFrame theFrame)
        {
            cadFrame = theFrame;
            selectAction = cadFrame.ActiveAction as SelectObjectsAction; // which should always be the case, and it is maybe new one
            if (selectAction != null)
            {
                selectAction.FilterMouseMessagesEvent -= FilterSelectMouseMessages; // no problem, if it wasn't set
                selectAction.FilterMouseMessagesEvent += FilterSelectMouseMessages;
                selectAction.SelectedObjectListChangedEvent += SelectedObjectListChanged;
            }
            feedback.Attach(theFrame.ActiveView);
            if (modelligIsActive)
            {
                propertyPage?.BringToFront();
                cadFrame.SetControlCenterFocus("Modelling", "Modelling.Properties", true, false);
            }
        }
        private void ActionStarted(CADability.Actions.Action action)
        {
            if (modelligIsActive && !isHotspotMoving)
            {
                Select(); // selects this entry, which is the top entry for the page. By this, the current selected entry is beeing unselected and the display
                          // of feedback objects is removed
                activeHotspots.Clear();
                feedback.hotSpots.Clear();
                feedback.Clear(); // additionally, but probably not necessary, because unselect of the current entry did the same
                cadFrame.ActiveView.Invalidate(PaintBuffer.DrawingAspect.Select, cadFrame.ActiveView.DisplayRectangle);
                subEntries.Clear();
                IPropertyPage pp = propertyPage;
                if (pp != null)
                {
                    pp.Remove(this); // to reflect this newly composed entry
                    pp.Add(this, true);
                }
                if (action.GetID() != "SelectObjects") cadFrame.ControlCenter.ShowPropertyPage("Action");
            }
        }
        private void ActionTerminated(CADability.Actions.Action action)
        {
            if (modelligIsActive)
            {
                cadFrame.ControlCenter.ShowPropertyPage("Modelling");
            }
        }
        /// <summary>
        /// Returns the point on the drawing plane of the current mouse position
        /// </summary>
        /// <param name="e"></param>
        /// <param name="vw"></param>
        /// <returns></returns>
        private GeoPoint PointOnDrawingPlane(MouseEventArgs e, IView vw)
        {
            Axis mouseBeam = vw.Projection.PointBeam(e.Location);
            return vw.Projection.DrawingPlanePoint(vw.Projection.ProjectionPlane.Intersect(mouseBeam));
        }
        private enum CursorPosition { EmptySpace, OverObject, OverSelectedObject, OverHotSpot }
        private CursorPosition GetCursorPosition(MouseEventArgs e, IView vw)
        {
            int pickRadius = selectAction.Frame.GetIntSetting("Select.PickRadius", 5);
            PickArea pickArea = vw.Projection.GetPickSpace(new Rectangle(e.Location.X - pickRadius, e.Location.Y - pickRadius, pickRadius * 2, pickRadius * 2));
            foreach (IHotSpot hotspot in activeHotspots)
            {
                GeoPoint hp = hotspot.GetHotspotPosition();
                if (BoundingCube.UnitBoundingCube.Contains(pickArea.ToUnitBox * hp))
                {
                    hotspotUnderCursor = hotspot;
                    return CursorPosition.OverHotSpot;
                }
            }
            foreach (IGeoObject go in selectedObjects)
            {
                if (go.HitTest(pickArea, false))
                {
                    selectedObjectUnderCursor = go;
                    return CursorPosition.OverSelectedObject;
                }
            }
            foreach (IGeoObject go in selectedChildObjects)
            {
                if (go.HitTest(pickArea, false))
                {
                    selectedObjectUnderCursor = go;
                    return CursorPosition.OverSelectedObject;
                }
            }
            IEnumerable<Layer> visiblaLayers = new List<Layer>();
            if (vw is ModelView mv) visiblaLayers = mv.GetVisibleLayers();
            if (vw.Model.GetObjectsFromRect(pickArea, new HashSet<Layer>(visiblaLayers), PickMode.singleFaceAndCurve, null).Count > 0) return CursorPosition.OverObject;
            else return CursorPosition.EmptySpace;
        }

        private void FilterSelectMouseMessages(SelectObjectsAction.MouseAction mouseAction, CADability.Substitutes.MouseEventArgs e, IView vw, ref bool handled)
        {
            if (modelligIsActive && cadFrame.ControlCenter.GetPropertyPage("Modelling").IsOnTop())
            {
                CursorPosition cp = GetCursorPosition(e, vw);
                if (mouseAction == SelectObjectsAction.MouseAction.MouseDown && e.Button == CADability.Substitutes.MouseButtons.Left)
                {
                    downOnSelectedObjects = false;
                    isHotspotMoving = false;
                    if (cp == CursorPosition.OverSelectedObject)
                    {
                        downOnSelectedObjects = true;
                        accumulatedMovement = ModOp.Identity;
                        moveObjectsDownPoint = PointOnDrawingPlane(e, vw);
                    }
                    if (cp == CursorPosition.OverHotSpot)
                    {
                        isHotspotMoving = true;
                        hotspotUnderCursor.StartDrag(cadFrame);
                    }
                    mouseDownPosition = e.Location;
                }
                else if (mouseAction == SelectObjectsAction.MouseAction.MouseMove && e.Button == CADability.Substitutes.MouseButtons.Left)
                {
                    if (isDragging)
                    {
                        vw.SetCursor("SmallMove");
                        mouseCurrentPosition = e.Location;
                        feedback.selectionRectangle = Rectangle.FromLTRB(Math.Min(mouseCurrentPosition.X, mouseDownPosition.X),
                            Math.Min(mouseCurrentPosition.Y, mouseDownPosition.Y),
                            Math.Max(mouseCurrentPosition.X, mouseDownPosition.X),
                            Math.Max(mouseCurrentPosition.Y, mouseDownPosition.Y));
                        feedback.Refresh();
                    }
                    else if (isMoving)
                    {
                        if (downOnSelectedObjects)
                        {
                            if ((cadFrame.UIService.ModifierKeys & Keys.Control) == Keys.Control || movingChildObject) vw.SetCursor("MoveAndCopy");
                            else vw.SetCursor("Move");
                            MoveSelectedObjects(e, vw, false);
                        }
                    }
                    else
                    {
                        // get the cursor from the current mouse position
                        vw.SetCursor("Arrow"); // TODO: change to CursorFromMousePosition (depending on edge, face)
                    }
                    // left button is pressed and the mouse is moving. Check the distance to the last mouseDownPosition to switch on
                    // dragging mode
                    if (Math.Abs(e.X - mouseDownPosition.X) > dragWidth || Math.Abs(e.Y - mouseDownPosition.Y) > dragWidth)
                    {
                        if (downOnSelectedObjects)
                        {
                            if (!isMoving)
                            {
                                isMoving = true;
                                vw.SetCursor("Move");
                                movingObjects.Clear();
                                // prefer the selectedChildObject, which is maybe a feature or a face
                                foreach (IGeoObject go in selectedChildObjects)
                                {
                                    movingObjects.Add(go.Clone());
                                    movingChildObject = true;
                                }
                                if (movingObjects.Count == 0)
                                {
                                    movingChildObject = false;
                                    foreach (IGeoObject go in selectedObjects)
                                    {
                                        movingObjects.Add(go.Clone());
                                    }
                                }
                            }
                        }
                        else
                        {
                            isDragging = true;
                            vw.SetCursor("SmallMove");
                        }
                    }
                }
                else if (mouseAction == SelectObjectsAction.MouseAction.MouseMove && e.Button == CADability.Substitutes.MouseButtons.None)
                {
                    vw.SetCursor(GetCursor(e.Location, vw));
                }
                else if (mouseAction == SelectObjectsAction.MouseAction.MouseUp && e.Button == CADability.Substitutes.MouseButtons.Left)
                {
                    if (isMoving)
                    {
                        MoveSelectedObjects(e, vw, true);
                        handled = true;
                        return;
                    }
                    PickArea pickArea;
                    bool multiple;
                    bool onlyInside;
                    if (isDragging)
                    {
                        feedback.selectionRectangle = Rectangle.Empty;
                        feedback.Refresh();
                        isDragging = false;
                        Rectangle winrect = new Rectangle(Math.Min(mouseDownPosition.X, e.Location.X), Math.Min(mouseDownPosition.Y, e.Location.Y),
                            Math.Abs(mouseDownPosition.X - e.Location.X), Math.Abs(mouseDownPosition.Y - e.Location.Y));
                        if (winrect.Width == 0) winrect.Inflate(1, 0);
                        if (winrect.Height == 0) winrect.Inflate(0, 1);
                        pickArea = vw.Projection.GetPickSpace(winrect);
                        multiple = true;
                        onlyInside = mouseDownPosition.X < e.Location.X;
                    }
                    else
                    {
                        int pickRadius = selectAction.Frame.GetIntSetting("Select.PickRadius", 5);
                        pickArea = vw.Projection.GetPickSpace(new Rectangle(e.Location.X - pickRadius, e.Location.Y - pickRadius, pickRadius * 2, pickRadius * 2));
                        multiple = false;
                        onlyInside = false;
                    }
                    GeoObjectList objectsUnderCursor = GetObjectsUnderCursor(e.Location, vw, pickArea, multiple, onlyInside);
                    // when only a single click (not dragging a selections rectangle) then we also want to show the parent objects (i.e. the solid)
                    // when the control key is pressed, we want to add or remove from the current selection
                    bool addOrRemove = (cadFrame.UIService.ModifierKeys & Keys.Control) == Keys.Control;
                    ComposeModellingEntries(objectsUnderCursor, vw, pickArea, !onlyInside, addOrRemove, singlePick: !multiple); // when should we use alsoParent==false?
                    IsOpen = true;
                    Refresh();
                }
                handled = true;
            }
        }

        private void MoveSelectedObjects(MouseEventArgs e, IView vw, bool mouseUp)
        {
            if (movingObjects.Count > 0)
            {
                feedback.Clear();
                GeoPoint currentPoint = PointOnDrawingPlane(e, vw);
                ModOp translate = ModOp.Translate(currentPoint - moveObjectsDownPoint);
                accumulatedMovement = translate * accumulatedMovement;
                moveObjectsDownPoint = currentPoint;
                foreach (IGeoObject go in movingObjects)
                {
                    go.Modify(translate);
                }
                feedback.ShadowFaces.AddRange(movingObjects);
                feedback.Refresh();
                if (mouseUp)
                {
                    if ((cadFrame.UIService.ModifierKeys & Keys.Control) == Keys.Control || movingChildObject)
                    {
                        cadFrame.Project.GetActiveModel().Add(movingObjects);
                        Clear();
                        ComposeModellingEntries(movingObjects, vw, null);
                    }
                    else
                    {
                        foreach (IGeoObject go in selectedObjects)
                        {
                            go.Modify(accumulatedMovement);
                        }
                        GeoObjectList l = new GeoObjectList(selectedObjects);
                        Clear();
                        ComposeModellingEntries(l, vw, null);
                    }
                    movingObjects.Clear();
                    downOnSelectedObjects = false;
                    isMoving = false;
                }
            }
        }

        internal bool OnEscape()
        {
            // the following was commented out, because the shortcuts on the direct menu do the same jab
            //if (accumulatedObjects.Count > 1 && isAccumulating)
            //{
            //    StopAccumulating();
            //    IPropertyPage pp = propertyPage;
            //    if (pp != null)
            //    {
            //        pp.SelectEntry(this); // to unselect the currently selected entry and clear feedback objects
            //        subEntries.Clear();
            //        pp.Remove(this); // to reflect this newly composed entry
            //        pp.Add(this, true);
            //    }
            //    return true;
            //}
            return false;
        }

        #endregion
        #region PropertyEntry implementation
        public override PropertyEntryType Flags => PropertyEntryType.Selectable | PropertyEntryType.GroupTitle | PropertyEntryType.Checkable | PropertyEntryType.HasSubEntries; // PropertyEntryType.ContextMenu | 
        public override IPropertyEntry[] SubItems => subEntries.ToArray();
        public override string Value
        {
            get
            {
                // Value == "0"(not checked), "1"(checked), "2" (indetermined or disabled)
                return modelligIsActive ? "1" : "0";
            }
        }
        public override void ButtonClicked(PropertyEntryButton button)
        {
            if (button == PropertyEntryButton.check)
            {
                modelligIsActive = !modelligIsActive;
                propertyPage?.Refresh(this);
                cadFrame.ActionStack.FindAction(typeof(SelectObjectsAction));
                if (cadFrame.ActiveAction is SelectObjectsAction selectAction) selectAction.ShowSelectedObjects = !modelligIsActive;
            }
        }
        public override void Selected(IPropertyEntry previousSelected)
        {
            feedback.Clear();
            cadFrame.ActiveView.Invalidate(PaintBuffer.DrawingAspect.Select, cadFrame.ActiveView.DisplayRectangle);
            base.Selected(previousSelected);
        }
        public override void Added(IPropertyPage pp)
        {
            pp.OnPreProcessKeyDown += OnPreProcessKeyDown;
            pp.OnSelectionChanged += OnSelectionChanged;
            base.Added(pp);
        }
        /// <summary>
        /// We need this, because IPropertyEntry.Parent is not correct implemented
        /// </summary>
        /// <param name="fromHere"></param>
        /// <param name="findThis"></param>
        /// <returns></returns>
        private IPropertyEntry FindParent(IPropertyEntry fromHere, IPropertyEntry findThis)
        {
            if (fromHere.Flags.HasFlag(PropertyEntryType.HasSubEntries))
            {
                for (int i = 0; i < fromHere.SubItems.Length; i++)
                {
                    if (fromHere.SubItems[i] == findThis) return fromHere;
                    IPropertyEntry found = FindParent(fromHere.SubItems[i], findThis);
                    if (found != null) return found;
                }
            }
            return null;
        }

        private void OnSelectionChanged(IPropertyEntry unselected, IPropertyEntry selected)
        {
            // the selection of property entries has changed. Is there a single IGeoObject selected, which could show hotspots?
            bool canShowHotspots = false;
            if (selected != null)
            {
                IPropertyEntry current = selected;
                while (current != null)
                {
                    if (current is IDisplayHotSpots)
                    {
                        canShowHotspots = true;
                        break;
                    }
                    current = FindParent(this, current);
                }
            }
            // IGeoObjectShowProperty is the parent class of all geo objects property entries
            if (!canShowHotspots && feedback.hotSpots.Count > 0)
            {
                activeHotspots.Clear();
                feedback.hotSpots.Clear();
                feedback.Refresh();
            }
        }

        public override void Removed(IPropertyPage pp)
        {
            pp.OnPreProcessKeyDown -= OnPreProcessKeyDown;
            pp.OnSelectionChanged -= OnSelectionChanged;
            base.Removed(pp);
        }
        #endregion
        private GeoObjectList GetObjectsUnderCursor(Point mousePoint, IView vw, PickArea pickArea, bool multiple, bool onlyInside)
        {
            GeoObjectList objectsUnderCursor = new GeoObjectList();
            IEnumerable<Layer> visiblaLayers = new List<Layer>();
            if (vw is ModelView mv) visiblaLayers = mv.GetVisibleLayers();
            HashSet<IGeoObject> objects = new HashSet<IGeoObject>();
            PickMode pm = multiple ? PickMode.onlyEdges : PickMode.singleEdge; // first edges, they should have a higher priority in resourceIdOfEntryToSelect (see below)
            GeoObjectList edges = vw.Model.GetObjectsFromRect(pickArea, new HashSet<Layer>(visiblaLayers), pm, null); // returns all edges under the cursor
            pm = multiple ? PickMode.children : PickMode.singleChild;
            GeoObjectList facesAndCurves = vw.Model.GetObjectsFromRect(pickArea, new HashSet<Layer>(visiblaLayers), pm, null); // returns all the faces curves or text objects under the cursor
            // now an edge may be behind a face. In this case we don't want to select this edge, except when multiple picking is on, i.e. a rectangle selection
            if (multiple)
            {
                objects.UnionWith(facesAndCurves);
                objects.UnionWith(edges);
            }
            else
            {
                double zMin = double.MaxValue;
                double delta = 1e-2 / pickArea.ToUnitBox.Determinant; // the accepted offset when an edge is not behind a face
                foreach (IGeoObject go in facesAndCurves)
                {
                    double z = go.Position(pickArea.FrontCenter, pickArea.Direction, pickArea.ToUnitBox.Determinant * 0.01);
                    if (z < zMin) zMin = z;
                }
                foreach (IGeoObject go in edges)
                {
                    double z = go.Position(pickArea.FrontCenter, pickArea.Direction, pickArea.ToUnitBox.Determinant * 0.01);
                    if (z < zMin + delta) objects.Add(go); // only add those edges which are in front of the faces
                }
                foreach (IGeoObject go in facesAndCurves)
                {
                    if (go is Face) objects.Add(go); // the face which was hit is already checked in its z position and cannot be hidden by an edge
                    else
                    {
                        double z = go.Position(pickArea.FrontCenter, pickArea.Direction, pickArea.ToUnitBox.Determinant * 0.01);
                        if (z < zMin + delta) objects.Add(go);
                    }
                }
            }
            if (onlyInside)
            {
                objects = new HashSet<IGeoObject>(objects.Where(go => go.HitTest(pickArea, true)));
            }
            return new GeoObjectList(objects);
        }
        private string GetCursor(Point location, IView vw)
        {
            int pickRadius = selectAction.Frame.GetIntSetting("Select.PickRadius", 5);
            PickArea pickArea = vw.Projection.GetPickSpace(new Rectangle(location.X - pickRadius, location.Y - pickRadius, pickRadius * 2, pickRadius * 2));
            foreach (IHotSpot hotspot in activeHotspots)
            {
                GeoPoint hp = hotspot.GetHotspotPosition();
                if (BoundingCube.UnitBoundingCube.Contains(pickArea.ToUnitBox * hp))
                {
                    hotspotUnderCursor = hotspot;
                    return "Pen";
                }
            }
            foreach (IGeoObject go in selectedObjects)
            {
                if (go.HitTest(pickArea, false))
                {
                    selectedObjectUnderCursor = go;
                    return "Move";
                }
            }
            foreach (IGeoObject go in selectedChildObjects)
            {
                if (go.HitTest(pickArea, false))
                {
                    selectedObjectUnderCursor = go;
                    return "Move";
                }
            }
            IEnumerable<Layer> visiblaLayers = new List<Layer>();
            if (vw is ModelView mv) visiblaLayers = mv.GetVisibleLayers();
            if (vw.Model.GetObjectsFromRect(pickArea, new HashSet<Layer>(visiblaLayers), PickMode.singleFaceAndCurve, null).Count > 0) return "Hand";
            else return "Arrow";
        }

        private string resourceIdOfLastSelectedCategory = String.Empty; // what was selected last time? edge, face, solid etc.
        private void ComposeModellingEntries(GeoObjectList objectsUnderCursor, IView vw, PickArea? pickArea, bool alsoParent = true, bool addRemove = false, bool preferMostSpecific = false, bool singlePick = false)
        {   // a mouse left button up took place. Compose all the entries for objects, which can be handled by
            // the object(s) under the mouse cursor
            // preferMostSpecific (touch picking): pre-select strictly by the edge->curve->face->solid
            // priority instead of sticking to the last selected category — a finger that lands near an
            // edge means the edge, even if a face was selected before.
            // singlePick: the objects were picked by a single click (not a rectangle, not programmatically),
            // pickArea is then the click position, which the MCP server reports as the picked point.
            ++selectionVersion;
            if (singlePick && pickArea != null)
            {
                lastClickPickArea = pickArea;
                lastClickObjects = new List<IGeoObject>(objectsUnderCursor);
            }
            else
            {
                lastClickPickArea = null;
                lastClickObjects = new List<IGeoObject>();
            }
            // what to focus after the selection changed?
            IPropertyEntry pe = propertyPage.GetCurrentSelection();
            while (pe != null && FindParent(this, pe) != this)
            {
                pe = FindParent(this, pe);
            }
            if (pe != null) resourceIdOfLastSelectedCategory = pe.ResourceId; // resource id of what is currently selected, if objectsUnderCursor was removed


            Axis clickBeam = Axis.InvalidAxis;
            if (pickArea != null)
            {
                lastPickArea = pickArea;
                clickBeam = new Axis(pickArea.FrontCenter, pickArea.Direction);
            }
            subEntries.Clear(); // build a new list of modelling properties
            activeHotspots.Clear(); // something in the selection of objects has changed. Remove all hotspots
            feedback.hotSpots.Clear();
            feedback.Refresh();

            // complete the same surface faces and edges in objectsUnderCursor
            Dictionary<IGeoObject, IGeoObject> sameSurfaceBudies = new Dictionary<IGeoObject, IGeoObject>();
            for (int i = objectsUnderCursor.Count - 1; i >= 0; --i)
            {
                if (objectsUnderCursor[i] is ICurve crv)
                {
                    if ((crv as IGeoObject).Owner is Edge edg)
                    {
                        HashSet<Edge> connectedSameGeometryEdges = Shell.ConnectedSameGeometryEdges(new Edge[] { edg });
                        connectedSameGeometryEdges.ExceptWith(new Edge[] { edg });
                        foreach (Edge ec in connectedSameGeometryEdges)
                        {
                            sameSurfaceBudies[objectsUnderCursor[i]] = ec.Curve3D as IGeoObject; // there could be multiple, this is not implemented yet
                        }
                    }
                }
                if (objectsUnderCursor[i] is Face fc)
                {
                    foreach (Face fs in fc.GetSameSurfaceConnected())
                    {
                        sameSurfaceBudies[objectsUnderCursor[i]] = fc; // there could be multiple, this is not implemented yet
                    }
                }
            }
            if (addRemove)
            {   // remove those objects, which are already selected and add the objectsUnderCursor
                HashSet<IGeoObject> common = new HashSet<IGeoObject>(currentlySelected.Intersect(objectsUnderCursor));
                currentlySelected.UnionWith(objectsUnderCursor);
                currentlySelected.ExceptWith(common);
                foreach (var kvp in sameSurfaceBudies)
                {
                    selectedSameSurfaceBudies[kvp.Key] = kvp.Value;
                }
            }
            else
            {   // the old selection is replaced by the new selection
                currentlySelected.Clear();
                currentlySelected.UnionWith(objectsUnderCursor);
                selectedSameSurfaceBudies = sameSurfaceBudies;
            }

            {   // test, whethere there are hidden objects and if so, make a menu to show them
                bool thereAreHiddenObjects = false;
                Model m = Frame.Project.GetActiveModel();
                foreach (IGeoObject go in m.AllObjects)
                {   // hidden objects are in a layer named "CADability.Hidden" and contain a reference to their original layer
                    if (go.Layer != null && go.Layer.Name == "CADability.Hidden")
                    {
                        thereAreHiddenObjects = true;
                        break;
                    }
                }
                if (thereAreHiddenObjects)
                {
                    DirectMenuEntry showHiddenObjects = new DirectMenuEntry("MenuId.ShowHidden");
                    showHiddenObjects.ExecuteMenu = (frame) =>
                    {
                        foreach (IGeoObject go in m.AllObjects)
                        {   // restore the original layer and remove the reference to it in the user data
                            if (go.Layer != null && go.Layer.Name == "CADability.Hidden")
                            {
                                Layer layer = null;
                                if (go.UserData.ContainsData("CADability.OriginalLayer")) layer = go.UserData.GetData("CADability.OriginalLayer") as Layer;
                                else layer = frame.Project.StyleList.GetDefault(Style.EDefaultFor.Solids).Layer;
                                if (layer == null) layer = frame.Project.LayerList.Current;
                                go.Layer = layer;
                                go.UserData.Remove("CADability.OriginalLayer");
                            }
                        }
                        Clear();
                        return true;
                    };
                    showHiddenObjects.IsSelected = (selected, frame) =>
                    {
                        feedback.Clear();
                        if (selected)
                        {
                            foreach (IGeoObject go in m.AllObjects)
                            {   // restore the original layer and remove the reference to it in the user data
                                if (go.Layer != null && go.Layer.Name == "CADability.Hidden" && go.UserData.ContainsData("CADability.OriginalLayer"))
                                {
                                    feedback.ShadowFaces.Add(go);
                                }
                            }
                        }
                        feedback.Refresh();
                        return true;
                    };
                    subEntries.Add(showHiddenObjects);
                }
            }

            // show actions for all vertices, edges, faces and curves in 
            // distibute objects into their categories
            List<Face> faces = new List<Face>();
            List<Shell> shells = new List<Shell>(); // only Shells, which are not part of a Solid
            HashSet<Solid> solids = new HashSet<Solid>();
            List<Face> axis = new List<Face>(); // the axis of these faces, which may be cylindrical, conical or toroidal
            List<Line> axisLines = new List<Line>(); // the selected axis lines (see Shell.FeatureAxis)
            List<Edge> edges = new List<Edge>();
            List<ICurve> curves = new List<ICurve>(); // curves, but not axis
            List<Text> texts = new List<Text>(); // Text objects, to extrude
            Dictionary<Solid, List<Face>> solidToFaces = new Dictionary<Solid, List<Face>>();

            // A selected axis is equivalent to the selection of all its faces: the axis is replaced by its faces,
            // which are then categorized like any other selected face. The faces are also kept in "axis" for menus
            // that refer to the axis itself.
            HashSet<IGeoObject> toCategorize = new HashSet<IGeoObject>();
            foreach (IGeoObject go in currentlySelected)
            {
                if (go is ICurve && !(go.Owner is Edge) && go.UserData.GetData("CADability.AxisOf") is Face[] facesWithAxis)
                {
                    axis.AddRange(facesWithAxis);
                    if (go is Line axisLine) axisLines.Add(axisLine);
                    toCategorize.UnionWith(facesWithAxis);
                }
                else toCategorize.Add(go);
            }

            selectedObjects.Clear();
            selectedChildObjects.Clear();
            foreach (IGeoObject go in toCategorize)
            {
                {   // add top level objects to selectedObjects to be able to copy to clipboard.
                    // it would be better to use the object of the current selection, but it is not easily available
                    IGeoObjectOwner owner = go.Owner;
                    IGeoObject current = go;
                    while (owner != null && !(owner is Model))
                    {
                        if (owner is Edge edge) owner = edge.Owner.Owner;
                        else if (owner is IGeoObject goo) owner = goo.Owner;
                        else owner = null;
                        if (owner is IGeoObject g) current = g;
                    }
                    if (owner is Model) selectedObjects.Add(current);
                }
                if (go is Solid sld)
                {
                    solids.Add(sld);
                }
                else if (go is Face fc)
                {
                    faces.Add(fc);
                    if (fc.Owner is Shell sh)
                    {
                        if (sh.Owner is Solid solid)
                        {
                            if (alsoParent || solid.HitTest(pickArea, true))
                            {
                                solids.Add(solid);
                                if (!solidToFaces.TryGetValue(solid, out List<Face>? fcs)) solidToFaces[solid] = fcs = new List<Face>();
                                fcs.Add(fc);
                            }
                        }
                        else shells.Add(sh);
                    }
                }
                else if (go is ICurve crv)
                {
                    if (go.Owner is Edge edge)
                    {
                        if (!edge.ConnectsSameSurfaces()) edges.Add(edge);
                    }
                    else
                    {
                        curves.Add(crv);
                    }
                }
                else if (go is Text text)
                {
                    texts.Add(text);
                }
            }

            // What would we select
            string possibleSelectionId = string.Empty;
            if (edges.Count > 0) possibleSelectionId = "MultipleEdges.Properties" + "|" + "MenuId.Edge";
            else if (curves.Count > 0) possibleSelectionId = "MultipleCurves.Properties" + "|" + "MenuId.CurveMenus";
            else if (faces.Count > 0) possibleSelectionId = "MultipleFaces.Properties" + "|" + "MenuId.Face";
            else if (solids.Count > 0) possibleSelectionId = "MultipleSolids.Properties" + "|" + "MenuId.Solid";
            if (texts.Count > 0) possibleSelectionId = "MenuId.TextMenus";


            // find features from either edges or faces
            if (edges.Count > 0) // are there features defined by the selected edges?
            {
                Shell edgesShell = (edges.First().Owner as Face).Owner as Shell;
                HashSet<Edge> connectedEdges = Shell.ConnectedSameGeometryEdges(edges); // add all faces which have the same surface and are connected
                if (edgesShell != null)
                {
                    try
                    {
                        if (edgesShell.FeatureFromLoops(connectedEdges, out IEnumerable<Face> featureFaces, out List<Face> connection, out bool isGap))
                        {
                            // there is a feature
                            IPropertyEntry fp = GetFeatureProperties(vw, featureFaces, connection, isGap, axisLines);
                            if (fp != null && fp.SubItems.Length > 0) subEntries.Add(fp);
                        }
                    }
                    catch (Exception ex) { }
                    ;
                }
            }
            if (faces.Count > 0) // are there features defined by the selected faces?
            {
                // a selected face that belongs to a named feature (e.g. one made by a template) shows that feature
                HashSet<string> shownFeatures = new HashSet<string>();
                foreach (Face face in faces)
                {
                    if (!(face.Owner is Shell featureShell)) continue;
                    try
                    {
                        if (featureShell.FeatureOfFace(face, out string featureName, out List<Face> featureFaces, out List<Face> caps, out bool isGap)
                            && shownFeatures.Add(featureName))
                        {
                            IPropertyEntry fp = GetFeatureProperties(vw, featureFaces, caps, isGap, axisLines);
                            if (fp != null && fp.SubItems.Length > 0)
                            {
                                subEntries.Add(fp);
                                axisLines.RemoveAll(l => AxisBelongsTo(l, featureFaces)); // this axis already has its feature menu
                            }
                        }
                    }
                    catch (Exception) { } // like the features found from edges: a feature that cannot be made is not offered
                }
                // a selected axis, which doesn't belong to a named feature: the feature made by the faces of the axis
                foreach (Line axisLine in axisLines.ToArray())
                {
                    if (!(axisLine.UserData.GetData("CADability.AxisOf") is Face[] axisFaces) || axisFaces.Length == 0) continue;
                    if (!(axisFaces[0].Owner is Shell axisShell)) continue;
                    try
                    {
                        if (axisShell.FeatureFromFaces(axisFaces, out IEnumerable<Face> featureFaces, out List<Face> connection, out bool isGap)
                            && AxisBelongsTo(axisLine, featureFaces))
                        {
                            IPropertyEntry fp = GetFeatureProperties(vw, featureFaces, connection, isGap, new Line[] { axisLine });
                            if (fp != null && fp.SubItems.Length > 0) subEntries.Add(fp);
                        }
                    }
                    catch (Exception) { }
                }
                Shell facesShell = faces.First().Owner as Shell;
                //if (facesShell != null)
                //{
                //    HashSet<Face> connectedFaces = Shell.ConnectedSameGeometryFaces(faces); // add all faces which have the same surface and are connected
                //    try
                //    {
                //        if (facesShell.FeatureFromFaces(connectedFaces, out IEnumerable<Face> featureFaces, out List<Face> connection, out bool isGap))
                //        {
                //            // there is a feature. Multiple different features are not considered, we would need FeaturesFromFaces
                //            // which would return more than one feature
                //            IPropertyEntry fp = GetFeatureProperties(vw, featureFaces, connection, isGap);
                //            if (fp != null && fp.SubItems.Length > 0) subEntries.Add(fp);
                //        }
                //    }
                //    catch (Exception ex) { }
                //    ;
                //}
            }
            // Add the menus for Faces.
            // Connected faces with the same surface (e.g. the two halves of a cylinder, typically both selected by an axis)
            // get a single entry: GetFaceProperties handles the whole group anyway. A directly selected face is preferred
            // as the representative of its group.
            List<Face> faceRepresentatives = new List<Face>();
            HashSet<Face> represented = new HashSet<Face>();
            foreach (Face face in faces.OrderBy(f => currentlySelected.Contains(f) ? 0 : 1))
            {
                if (represented.Contains(face)) continue;
                faceRepresentatives.Add(face);
                represented.UnionWith(Shell.ConnectedSameGeometryFaces(new Face[] { face }));
            }
            if (faceRepresentatives.Count > 1)
            {
                SelectEntry multipleFaces = new SelectEntry("MultipleFaces.Properties", true);
                multipleFaces.Label = StringTable.GetFormattedString("MultipleFaces.Properties", faceRepresentatives.Count);
                multipleFaces.IsSelected = (selected, frame) =>
                {
                    feedback.Clear();
                    if (selected)
                    {
                        feedback.FrontFaces.AddRange(faces);
                    }
                    feedback.Refresh();
                    return true;
                };
                multipleFaces.Add(GetFacesProperties(faces, vw));
                if (faceRepresentatives.Count < 5)
                {   // it takes too long when many faces are selected
                    foreach (Face face in faceRepresentatives)
                    {
                        multipleFaces.Add(GetFaceProperties(vw, face, clickBeam));
                    }
                }
                subEntries.Add(multipleFaces);
            }
            else if (faceRepresentatives.Any()) subEntries.Add(GetFaceProperties(vw, faceRepresentatives[0], clickBeam));
            // add the menus for Edges
            if (edges.Count > 1)
            {
                SelectEntry multipleEdges = new SelectEntry("MultipleEdges.Properties", true);
                multipleEdges.Label = StringTable.GetFormattedString("MultipleEdges.Properties", edges.Count);
                GeoObjectList select = Helper.ThickCurvesFromEdges(edges);
                multipleEdges.IsSelected = (selected, frame) =>
                {
                    feedback.Clear();
                    if (selected)
                    {
                        feedback.ShadowFaces.AddRange(select);
                    }
                    feedback.Refresh();
                    return true;
                };
                multipleEdges.Add(GetEdgesProperties(edges.Select(e => e.Curve3D).ToList()));
                foreach (Edge edg in edges)
                {
                    multipleEdges.Add(GetEdgeProperties(vw, edg, clickBeam));
                }
                subEntries.Add(multipleEdges);
            }
            else if (edges.Any()) subEntries.AddIfNotNull(GetEdgeProperties(vw, edges.First(), clickBeam));

            // add the menus for Solids 
            if (solids.Count > 1)
            {
                SelectEntry multipleSolids = new SelectEntry("MultipleSolids.Properties", true);
                multipleSolids.Label = StringTable.GetFormattedString("MultipleSolids.Properties", solids.Count);
                multipleSolids.IsSelected = (selected, frame) =>
                {
                    feedback.Clear();
                    if (selected)
                    {
                        feedback.FrontFaces.AddRange(solids);
                    }
                    feedback.Refresh();
                    return true;
                };
                multipleSolids.Add(GetSolidsProperties(solids.ToList(), vw));
                foreach (Solid sld in solids)
                {
                    multipleSolids.Add(GetSolidProperties(vw, sld, solidToFaces.TryGetValue(sld, out List<Face> found) ? found : null));
                }
                subEntries.Add(multipleSolids);
            }
            else if (solids.Any()) subEntries.Add(GetSolidProperties(vw, solids.First(), solidToFaces.TryGetValue(solids.First(), out List<Face> found) ? found : null));

            bool suppresRuledSolid = false;
            switch (curves.Count)
            {
                case 0: break;
                case 1:
                    subEntries.Add(GetCurveProperties(vw, curves[0], suppresRuledSolid));
                    break;
                default: // which is >1, but only in C# Version 9
                    SelectEntry multipleCurves = new SelectEntry("MultipleCurves.Properties", true);
                    multipleCurves.Label = StringTable.GetFormattedString("MultipleCurves.Properties", curves.Count);
                    GeoObjectList select = Helper.ThickCurvesFromCurves(curves);
                    GeoObjectList capturedCurves = new GeoObjectList(curves);
                    multipleCurves.IsSelected = (selected, frame) =>
                    {
                        feedback.Clear();
                        if (selected)
                        {
                            feedback.ShadowFaces.AddRange(select);
                        }
                        feedback.Refresh();
                        return true;
                    };
                    multipleCurves.TestShortcut = (shortcut) =>
                    {
                        if (shortcut == Keys.Delete)
                        {
                            feedback.Clear();
                            cadFrame.ActiveView.Model.Remove(capturedCurves);
                            Clear();
                            return true;
                        }
                        return false;
                    };
                    multipleCurves.Add(GetCurvesProperties(curves.ToList(), vw));
                    foreach (ICurve crv in curves)
                    {
                        multipleCurves.Add(GetCurveProperties(vw, crv, true));
                    }
                    subEntries.Add(multipleCurves);
                    break;
            }
            for (int i = 0; i < texts.Count; i++)
            {
                AddTextProperties(vw, texts[i]);
            }



            IPropertyPage pp = propertyPage;
            if (pp != null)
            {
                // pp.Refresh(this); // doesn't do the job, so we must remove and add
                pp.Remove(this); // to reflect this newly composed entry
                subEntries.RemoveAll(entry => entry == null);
                pp.Add(this, true);
                // close all first level entries
                for (int i = 0; i < subEntries.Count; ++i)
                {
                    pp.OpenSubEntries(subEntries[i], false);
                }
                bool found = false;
                // first try with resourceIdOfEntryToSelect, which was the last selected category, if not possible then try with possibleSelectionId, which is the edge->face->solid priority
                foreach (String resIdToSearchFor in preferMostSpecific
                    ? new string[] { possibleSelectionId }
                    : new string[] { resourceIdOfLastSelectedCategory, possibleSelectionId })
                {
                    for (int i = 0; i < subEntries.Count; i++)
                    {
                        if (resIdToSearchFor.Contains(subEntries[i].ResourceId))
                        {
                            pp.OpenSubEntries(subEntries[i], true);
                            if (subEntries[i].ResourceId == "MenuId.CurveMenus")
                            {   // there is only a single curve selected: also open the curve properties to show the hotspots
                                for (int j = 0; j < subEntries[i].SubItems.Length; j++)
                                {
                                    if (subEntries[i].SubItems[j] is IDisplayHotSpots)
                                    {
                                        pp.OpenSubEntries(subEntries[i].SubItems[j], true);
                                    }
                                }
                            }
                            pp.SelectEntry(subEntries[i]);
                            found = true;
                            break;
                        }
                    }
                    if (found) break;
                }
                CollapseTooLongSubentries(pp, this);
            }
        }

        const int maxNumSubentries = 10;
        private void CollapseTooLongSubentries(IPropertyPage pp, IPropertyEntry entry)
        {
            if (entry.IsOpen)
            {
                if (entry.SubItems.Length > maxNumSubentries)
                {
                    pp.OpenSubEntries(entry, false);
                }
                else
                {
                    for (int i = 0; i < entry.SubItems.Length; i++)
                    {
                        CollapseTooLongSubentries(pp, entry.SubItems[i]);
                    }
                }
            }
        }

        private IPropertyEntry[] GetFacesProperties(List<Face> faces, IView vw)
        {
            List<IPropertyEntry> res = new List<IPropertyEntry>();
            Shell facesShell = faces.First().Owner as Shell;
            if (facesShell != null)
            {
                HashSet<Face> connectedFaces = Shell.ConnectedSameGeometryFaces(faces); // add all faces which have the same surface and are connected
                //if (facesShell.FeatureFromFaces(connectedFaces, out IEnumerable<Face> featureFaces, out List<Face> connection, out bool isGap))
                //{
                //    // there is a feature. Multiple different features are not considered, we would need FeaturesFromFaces
                //    // which would return more than one feature
                //    try
                //    {
                //        IPropertyEntry fp = GetFeatureProperties(vw, featureFaces, connection, isGap);
                //        if (fp != null && fp.SubItems.Length > 0) res.Add(fp);
                //    }
                //    catch (Exception ex) { } // TODO: there should be no exceptions, but sometimes are: check!
                //}
            }
            return res.ToArray();
        }
        private IPropertyEntry[] GetSolidsProperties(List<Solid> solids, IView vw)
        {
            List<IPropertyEntry> res = new List<IPropertyEntry>();

            res.Add(ModifyMenu(solids));

            DirectMenuEntry uniteAll = new DirectMenuEntry("MenuId.Solid.UniteAll"); // unite all solids
            uniteAll.IsSelected = (selected, frame) =>
            {   // this is the standard selection behaviour for BRep operations
                feedback.Clear();
                if (selected)
                {
                    feedback.ShadowFaces.AddRange(solids);
                }
                feedback.Refresh();
                return true;
            };
            uniteAll.ExecuteMenu = (frame) =>
            {
                using (cadFrame.Project.Undo.UndoFrame)
                {
                    List<Solid> originalSolids = new List<Solid>(solids);
                    bool found = true;
                    while (found)
                    {
                        found = false;
                        for (int i = 0; i < solids.Count - 1; i++)
                        {
                            for (int j = i + 1; j < solids.Count; j++)
                            {
                                BooleanOperation bo = new BooleanOperation();
                                bo.SetShells(solids[i].Shells[0], solids[j].Shells[0], BooleanOperation.Operation.testonly);
                                if (bo.GetCollision(out _))
                                {
                                    Solid union = NewBooleanOperation.Unite(solids[i], solids[j]);
                                    if (union != null && union.Shells.Length > 0 && !union.Shells[0].HasOpenEdgesExceptPoles())
                                    {
                                        solids.RemoveAt(j);
                                        solids.RemoveAt(i);
                                        solids.Add(union);
                                        found = true;
                                        break;
                                    }
                                }
                            }
                            if (found) break;
                        }
                    }
                    if (solids.Count < originalSolids.Count)
                    {
                        Clear(); // clear the control center menu
                        var owner = originalSolids[0].Owner; // usually the model
                        for (int i = 0; i < originalSolids.Count; ++i) owner.Remove(originalSolids[i]); // remove the originals from the model
                        for (int i = 0; i < solids.Count; i++) owner.Add(solids[i]); // add the united solids to the model
                        ComposeModellingEntries(new GeoObjectList(solids), frame.ActiveView, null, false, false); // show the resulting solids in the controlcenter
                    }
                }
                return true;
            };
            res.Add(uniteAll);

            DirectMenuEntry mapToCurve = new DirectMenuEntry("MenuId.Solids.MapToCurve"); // unite all solids
            mapToCurve.IsSelected = (selected, frame) =>
            {   // this is the standard selection behaviour for BRep operations
                feedback.Clear();
                if (selected)
                {
                    feedback.ShadowFaces.AddRange(solids);
                }
                feedback.Refresh();
                return true;
            };
            mapToCurve.ExecuteMenu = (frame) =>
            {
                cadFrame.ControlCenter.ShowPropertyPage("Action");
                frame.SetAction(new MapToCurveAction(solids));
                return true;
            };
            res.Add(mapToCurve);

            DirectMenuEntry exportSTL = new DirectMenuEntry("MenuId.Export.Solid"); // export this solids to a stl or step file
            exportSTL.ExecuteMenu = (frame) =>
            {   // show open file dialog
                string filter = StringTable.GetString("File.STEP.Filter") + "|" + StringTable.GetString("File.STL.Filter");

                int filterIndex = 1;
                string filename = frame.Project.FileName;
                while (!string.IsNullOrEmpty(System.IO.Path.GetExtension(filename))) filename = System.IO.Path.GetFileNameWithoutExtension(filename);

                if (cadFrame.UIService.ShowSaveFileDlg("MenuId.Export", StringTable.GetString("MenuId.Export"), filter, ref filterIndex, ref filename) == DialogResult.OK
                    && filename != null)
                {
                    switch (filterIndex)
                    {
                        case 1:
                            {
                                Project stepProject = Project.CreateSimpleProject();
                                Model model = stepProject.GetActiveModel();
                                foreach (Solid sld in solids)
                                {
                                    model.Add(sld.Clone()); // add a clone, otherwise sld will be removed from the current model
                                }
                                ExportStep exportStep = new ExportStep();
                                exportStep.WriteToFile(filename, stepProject);
                            }
                            break;
                        case 2:
                            using (PaintToSTL pstl = new PaintToSTL(filename, Settings.GlobalSettings.GetDoubleValue("Export.STL.Precision", 0.005)))
                            {
                                pstl.Init();
                                foreach (Solid sld in solids)
                                {
                                    sld.PaintTo3D(pstl);
                                }
                            }
                            break;
                    }
                }
                return true;
            };
            exportSTL.IsSelected = (selected, frame) =>
            {   // this is the standard selection behaviour for BRep operations
                feedback.Clear();
                if (selected)
                {
                    feedback.ShadowFaces.AddRange(solids);
                }
                feedback.Refresh();
                return true;
            };
            res.Add(exportSTL);

            DirectMenuEntry mhhide = new DirectMenuEntry("MenuId.Solid.Hide"); // hide this solid
            mhhide.ExecuteMenu = (frame) =>
            {
                foreach (Solid sld in solids)
                {
                    if (!sld.UserData.ContainsData("CADability.OriginalLayer"))
                    {
                        if (sld.Layer == null)
                        {
                            Style sldstl = frame.Project.StyleList.GetDefault(Style.EDefaultFor.Solids);
                            if (sldstl != null && sldstl.Layer != null) sld.Layer = sldstl.Layer;
                        }
                        sld.UserData.Add("CADability.OriginalLayer", sld.Layer);
                    }
                    Layer layer = frame.Project.LayerList.CreateOrFind("CADability.Hidden");
                    sld.Layer = layer;
                    if (frame.ActiveView is ModelView mv) mv.SetLayerVisibility(layer, false);
                }
                ComposeModellingEntries(new GeoObjectList(), vw, null);
                return true;
            };
            res.Add(mhhide);


            return res.ToArray();
        }

        private IPropertyEntry[] GetEdgesProperties(List<ICurve> curves)
        {
            List<IPropertyEntry> res = new List<IPropertyEntry>();
            List<Edge> edges = new List<Edge>(curves.Select(c => (c as IGeoObject).Owner as Edge));
            DirectMenuEntry makeCurves = new DirectMenuEntry("MenuId.EdgesToCurves"); // too bad, no icon yet, 
            makeCurves.ExecuteMenu = (frame) =>
            {
                GeoObjectList allEdgesAsCurves = new GeoObjectList(curves.Select(c => (c as IGeoObject).Clone())); // need to clone, since the curves ARE the actual edges!
                Style stl = frame.Project.StyleList.GetDefault(Style.EDefaultFor.Curves);
                if (stl != null)
                {
                    foreach (IGeoObject go in allEdgesAsCurves) go.SetNamedAttribute("Style", stl);
                }
                frame.Project.GetActiveModel().Add(allEdgesAsCurves);
                ComposeModellingEntries(allEdgesAsCurves, frame.ActiveView, null, false, false); // no parents, replace selection
                return true;
            };
            makeCurves.IsSelected = (selected, frame) =>
            {
                feedback.Clear();
                if (selected) feedback.FrontFaces.AddRange(curves.OfType<IGeoObject>());
                feedback.Refresh();
                return true;
            };
            res.Add(makeCurves);
            res.AddIfNotNull(GetExtendTangentiallyEntry(edges));
            DirectMenuEntry makeFillet = new DirectMenuEntry("MenuId.Fillet"); // too bad, no icon yet,
            makeFillet.ExecuteMenu = (frame) =>
            {
                cadFrame.ControlCenter.ShowPropertyPage("Action");
                frame.SetAction(new RoundEdgesAction(edges));
                return true;
            };
            makeFillet.IsSelected = (selected, frame) =>
            {
                feedback.Clear();
                if (selected) feedback.FrontFaces.AddRange(curves.OfType<IGeoObject>());
                feedback.Refresh();
                return true;
            };
            res.Add(makeFillet);


            DirectMenuEntry makeChamfer = new DirectMenuEntry("MenuId.Chamfer");
            makeChamfer.ExecuteMenu = (frame) =>
            {
                cadFrame.ControlCenter.ShowPropertyPage("Action");
                cadFrame.SetAction(new ChamferEdgesAction(edges));
                return true;
            };
            makeChamfer.IsSelected = (selected, frame) =>
            {
                feedback.Clear();
                if (selected) feedback.ShadowFaces.AddRange(curves.OfType<IGeoObject>());
                feedback.Refresh();
                return true;
            };
            res.Add(makeChamfer);

            return res.ToArray();
        }

        private IPropertyEntry[] GetCurvesProperties(List<ICurve> curves, IView vw)
        {
            List<IPropertyEntry> res = new List<IPropertyEntry>();
            if (curves.Count > 1)
            {   // here we work with the original curves. MakePath in GetMakepath needs them to remove them properly from the model, when a path is created
                if (CanMakePath(curves)) res.Add(GetMakePath(vw, curves));
            }

            res.Add(ModifyMenu(curves.OfType<IGeoObject>()));

            MultiObjectsProperties mop = new MultiObjectsProperties(cadFrame, new GeoObjectList(curves.OfType<IGeoObject>()));
            res.Add(mop.attributeProperties);
            // check the condition to make a ruled solid:
            // two closed curves not in the same plane
            // we may not use the curves direct, because adding them to a path would remove them from the model
            for (int i = 0; i < curves.Count; i++) curves[i] = curves[i].Clone();
            if (curves.Count < 100) // Path.FromSegments is quite slow for many curves
            {
                List<Path> paths = [];
                try
                {
                    paths = Path.FromSegments(curves);
                }
                catch (Exception ex)
                {   // sometimes throws an exception, because some curves cannot be modified (set startpoint) 

                }
                // if we have two paths which are flat but not in the same plane, we could make a ruled solid directly
                // if we need more user control, e.g. specifying synchronous points on each path, we woould need a more
                // sophisticated action
                if (paths.Count == 2 && paths[0].GetPlanarState() == PlanarState.Planar && paths[1].GetPlanarState() == PlanarState.Planar)
                {
                    if (!Precision.IsEqual(paths[0].GetPlane(), paths[1].GetPlane()) && paths[0].IsClosed && paths[1].IsClosed)
                    {
                        try
                        {
                            DirectMenuEntry makeRuledSolid = new DirectMenuEntry("MenuId.Constr.Solid.RuledSolid");
                            makeRuledSolid.IsSelected = (selected, frame) =>
                            {
                                feedback.Clear();
                                Solid sld = Make3D.MakeRuledSolid(paths[0], paths[1], cadFrame.Project);
                                if (selected && sld != null) feedback.FrontFaces.Add(sld);
                                feedback.Refresh();
                                return true;
                            };
                            makeRuledSolid.ExecuteMenu = (frame) =>
                            {
                                Solid sld = Make3D.MakeRuledSolid(paths[0], paths[1], cadFrame.Project);
                                if (sld != null)
                                {
                                    frame.Project.GetActiveModel().Add(sld);
                                    Clear(); // clear the control center menu
                                    ComposeModellingEntries(new GeoObjectList(sld), frame.ActiveView, null, false, false); // show the resulting solid in the controlcenter

                                }
                                return true;
                            };
                            res.Add(makeRuledSolid);
                        }
                        catch (NotImplementedException) { }
                    }
                }
                if (paths.Count == 1 && paths[0].IsClosed && paths[0].GetPlanarState() == PlanarState.Planar)
                {
                    res.AddRange(GetPlanarPathProperties(paths[0], vw, true));
                }
                if (paths.Count > 1 && Curves.GetCommonPlane(paths.Cast<ICurve>().ToList(), out Plane plane))
                {
                    if (Precision.SameNotOppositeDirection(vw.Projection.DrawingPlane.Normal, -plane.Normal))
                    {   // when the plane is parallel and opposite oriented to the drawing plane, we want it to be reversed.
                        plane.Reverse();
                    }
                    List<Border> bdrs = paths.Where(p => p.IsClosed).Select(p => new Border(p.GetProjectedCurve(plane))).OrderBy(b => -b.Area).ToList();
                    for (int i = 0; i < bdrs.Count; ++i)
                    {
                        int capturedI = i;
                        {
                            DirectMenuEntry extrude = new DirectMenuEntry("MenuId.Constr.Solid.FaceExtrude"); // too bad, no icon yet, would be 159
                            extrude.IsSelected = (selected, frame) =>
                            {
                                feedback.Clear();
                                if (selected)
                                {
                                    Face fc = Face.MakeFace(new PlaneSurface(plane), new SimpleShape(bdrs[capturedI]));
                                    if (fc == null) return false;
                                    feedback.ShadowFaces.Add(fc);
                                }
                                feedback.Refresh();

                                return true;
                            };
                            extrude.ExecuteMenu = (frame) =>
                            {
                                cadFrame.ControlCenter.ShowPropertyPage("Action");
                                Face fc = Face.MakeFace(new PlaneSurface(plane), new SimpleShape(bdrs[capturedI]));
                                if (fc == null) return false;
                                frame.SetAction(new ExtrudeFacesAction([fc]));
                                return true;
                            };
                            res.Add(extrude);
                            DirectMenuEntry rotate = new DirectMenuEntry("MenuId.Constr.Solid.FaceRotate"); // too bad, no icon yet, would be 160
                            rotate.IsSelected = (selected, frame) =>
                            {
                                feedback.Clear();
                                if (selected)
                                {
                                    Face fc = Face.MakeFace(new PlaneSurface(plane), new SimpleShape(bdrs[capturedI]));
                                    if (fc == null) return false;
                                    feedback.ShadowFaces.Add(fc);
                                }
                                feedback.Refresh();

                                return true;
                            };
                            rotate.ExecuteMenu = (frame) =>
                            {
                                cadFrame.ControlCenter.ShowPropertyPage("Action");
                                Face fc = Face.MakeFace(new PlaneSurface(plane), new SimpleShape(bdrs[capturedI]));
                                if (fc == null) return false;
                                frame.SetAction(new RotateFacesAction([fc]));
                                return true;
                            };
                            res.Add(rotate);

                            DirectMenuEntry helixExtrudeFace = new DirectMenuEntry("MenuId.HelicalExtrude");
                            helixExtrudeFace.ExecuteMenu = (frame) =>
                            {
                                cadFrame.ControlCenter.ShowPropertyPage("Action");
                                Face fc = Face.MakeFace(new PlaneSurface(plane), new SimpleShape(bdrs[capturedI]));
                                if (fc == null) return false;
                                cadFrame.SetAction(new HelicalExtrudeAction(fc));
                                return true;
                            };
                            helixExtrudeFace.IsSelected = (selected, frame) =>
                            {
                                feedback.Clear();
                                if (selected)
                                {
                                    Face fc = Face.MakeFace(new PlaneSurface(plane), new SimpleShape(bdrs[capturedI]));
                                    if (fc == null) return false;
                                    feedback.ShadowFaces.Add(fc);
                                }
                                feedback.Refresh();
                                return true;
                            };
                            res.Add(helixExtrudeFace);

                        }
                        if (bdrs.Count > 0)
                        {
                            CompoundShape original = new CompoundShape(new SimpleShape(bdrs[i])); // the original, to check for differences
                            CompoundShape currentDiff = original.Clone();
                            CompoundShape currentInts = original.Clone();
                            for (int j = 0; j < bdrs.Count; j++)
                            {
                                if (i != j)
                                {
                                    currentDiff = CompoundShape.Difference(currentDiff, new CompoundShape(new SimpleShape(bdrs[j])));
                                    CompoundShape cs = CompoundShape.Intersection(currentInts, new CompoundShape(new SimpleShape(bdrs[j])));
                                    if (!cs.Empty) currentInts = cs;
                                }
                            }
                            if (original.Area > currentDiff.Area + Precision.eps)
                            {
                                foreach (SimpleShape simpleShape in currentDiff.SimpleShapes)
                                {
                                    SimpleShape forFace = simpleShape.Clone();
                                    DirectMenuEntry extrude = new DirectMenuEntry("MenuId.Constr.Solid.FaceExtrude"); // too bad, no icon yet, would be 159
                                    extrude.IsSelected = (selected, frame) =>
                                    {
                                        feedback.Clear();
                                        if (selected)
                                        {
                                            Face fc = Face.MakeFace(new PlaneSurface(plane), forFace);
                                            if (fc == null) return false;
                                            feedback.ShadowFaces.Add(fc);
                                        }
                                        feedback.Refresh();

                                        return true;
                                    };
                                    extrude.ExecuteMenu = (frame) =>
                                    {
                                        cadFrame.ControlCenter.ShowPropertyPage("Action");
                                        Face fc = Face.MakeFace(new PlaneSurface(plane), forFace);
                                        if (fc == null) return false;
                                        frame.SetAction(new ExtrudeFacesAction([fc]));
                                        return true;
                                    };
                                    res.Add(extrude);
                                    DirectMenuEntry rotate = new DirectMenuEntry("MenuId.Constr.Solid.FaceRotate"); // too bad, no icon yet, would be 160
                                    rotate.IsSelected = (selected, frame) =>
                                    {
                                        feedback.Clear();
                                        if (selected)
                                        {
                                            Face fc = Face.MakeFace(new PlaneSurface(plane), forFace);
                                            if (fc == null) return false;
                                            feedback.ShadowFaces.Add(fc);
                                        }
                                        feedback.Refresh();

                                        return true;
                                    };
                                    rotate.ExecuteMenu = (frame) =>
                                    {
                                        cadFrame.ControlCenter.ShowPropertyPage("Action");
                                        Face fc = Face.MakeFace(new PlaneSurface(plane), forFace);
                                        if (fc == null) return false;
                                        frame.SetAction(new RotateFacesAction([fc]));
                                        return true;
                                    };
                                    res.Add(rotate);

                                    DirectMenuEntry helixExtrudeFace = new DirectMenuEntry("MenuId.HelicalExtrude");
                                    helixExtrudeFace.ExecuteMenu = (frame) =>
                                    {
                                        cadFrame.ControlCenter.ShowPropertyPage("Action");
                                        Face fc = Face.MakeFace(new PlaneSurface(plane), new SimpleShape(bdrs[capturedI]));
                                        if (fc == null) return false;
                                        cadFrame.SetAction(new HelicalExtrudeAction(fc));
                                        return true;
                                    };
                                    helixExtrudeFace.IsSelected = (selected, frame) =>
                                    {
                                        feedback.Clear();
                                        if (selected)
                                        {
                                            Face fc = Face.MakeFace(new PlaneSurface(plane), new SimpleShape(bdrs[capturedI]));
                                            if (fc == null) return false;
                                            feedback.ShadowFaces.Add(fc);
                                        }
                                        feedback.Refresh();
                                        return true;
                                    };
                                    res.Add(helixExtrudeFace);


                                }
                            }
                        }
                    }
                }
            }
            return res.ToArray();
        }

        private List<IPropertyEntry> GetPlanarPathProperties(Path path, IView vw, bool addExtrude)
        {
            List<IPropertyEntry> res = new List<IPropertyEntry>();
            Plane pln = Plane.XYPlane;
            Path2D path2D = null;
            if (path.GetPlanarState() == PlanarState.Planar)
            {
                pln = path.GetPlane();
                if (Precision.SameNotOppositeDirection(vw.Projection.DrawingPlane.Normal, -pln.Normal))
                {   // when the plane is parallel and opposite oriented to the drawing plane, we want it to be reversed.
                    pln.Reverse();
                }
                path2D = path.GetProjectedCurve(pln) as Path2D;
            }
            Face fc = null;
            if (path2D != null && path2D.IsClosed)
            {
                Border bdr = new Border((path2D.Clone() as Path2D).SubCurves); // clonning, because Border may reverse the direction and path2D is used below
                fc = Face.MakeFace(new PlaneSurface(pln), new SimpleShape(bdr));
            }
            if (fc != null && addExtrude)
            {
                DirectMenuEntry extrude = new DirectMenuEntry("MenuId.Constr.Solid.FaceExtrude"); // too bad, no icon yet, would be 159
                extrude.ExecuteMenu = (frame) =>
                {
                    cadFrame.ControlCenter.ShowPropertyPage("Action");
                    frame.SetAction(new ExtrudeFacesAction([fc]));
                    return true;
                };
                res.Add(extrude);
                DirectMenuEntry rotate = new DirectMenuEntry("MenuId.Constr.Solid.FaceRotate"); // too bad, no icon yet, would be 160
                rotate.ExecuteMenu = (frame) =>
                {
                    cadFrame.ControlCenter.ShowPropertyPage("Action");
                    frame.SetAction(new RotateFacesAction([fc]));
                    return true;
                };
                res.Add(rotate);
                DirectMenuEntry helixExtrudeFace = new DirectMenuEntry("MenuId.HelicalExtrude");
                helixExtrudeFace.ExecuteMenu = (frame) =>
                {
                    cadFrame.ControlCenter.ShowPropertyPage("Action");
                    cadFrame.SetAction(new HelicalExtrudeAction(fc));
                    return true;
                };
                helixExtrudeFace.IsSelected = (selected, frame) =>
                {
                    feedback.Clear();
                    if (selected)
                    {
                        feedback.ShadowFaces.Add(fc);
                    }
                    feedback.Refresh();
                    return true;
                };
                res.Add(helixExtrudeFace);

            }

            if (path2D != null)
            {
                GeoPoint2D cnt = Symmetry2D.FindSymmetryAxes2D(path2D, out List<GeoVector2D> axes);
                BoundingRect ext = path2D.GetExtent();
                List<DirectMenuEntry> symmEntries = new List<DirectMenuEntry>();
                foreach (GeoVector2D axis in axes)
                {
                    GeoPoint2DWithParameter[] ips = path2D.Intersect(cnt - ext.Size * axis, cnt + ext.Size * axis);
                    List<GeoPoint2DWithParameter> lips = new List<GeoPoint2DWithParameter>();
                    for (int i = 0; i < ips.Length; i++)
                    {
                        if (ips[i].par1 < 0.0 || ips[i].par1 > 1.0 || ips[i].par2 < 0.0 || ips[i].par2 > 1.0) continue;
                        if (lips.Count > 0 && Precision.IsEqual(ips[i].p, lips.Last().p)) continue;
                        lips.Add(ips[i]);
                    }
                    if (lips.Count == 2)
                    {
                        Path2D part = path2D.Clone().Trim(lips[0].par1, lips[1].par1) as Path2D;
                        if (part != null)
                        {
                            part.Append(new Line2D(part.EndPoint, part.StartPoint));
                            IGeoObject part3D = part.MakeGeoObject(pln);
                            if (part3D is Path)
                            {
                                DirectMenuEntry symm = new DirectMenuEntry("MenuId.BodyOfRevolution");
                                symm.IsSelected = (selected, frame) =>
                                {
                                    feedback.Clear();
                                    if (selected)
                                    {
                                        IGeoObject revolution = Make3D.Rotate(part3D, new Axis(pln.ToGlobal(cnt), pln.ToGlobal(axis)), Math.PI * 2, 0.0, cadFrame.Project);
                                        if (revolution != null) feedback.ShadowFaces.Add(revolution);
                                    }
                                    feedback.Refresh();
                                    return true;
                                };
                                symm.ExecuteMenu = (frame) =>
                                {
                                    IGeoObject revolution = Make3D.Rotate(part3D, new Axis(pln.ToGlobal(cnt), pln.ToGlobal(axis)), Math.PI * 2, 0.0, cadFrame.Project);
                                    if (revolution is Solid sld)
                                    {
                                        vw.Model.Add(sld);
                                        ComposeModellingEntries(new GeoObjectList(sld), vw, null);
                                    }
                                    return true;
                                };
                                symmEntries.Add(symm);
                            }
                        }
                    }
                }
                if (symmEntries.Count > 0)
                {
                    if (symmEntries.Count < 5) res.AddRange(symmEntries);
                    else
                    {
                        SelectEntry rotationEntries = new SelectEntry("MenuId.BodyOfRevolution");
                        foreach (DirectMenuEntry de in symmEntries) rotationEntries.Add(de);
                        res.Add(rotationEntries);
                        rotationEntries.Label = StringTable.GetFormattedString("MenuId.BodyOfRevolution.Count", symmEntries.Count);
                        rotationEntries.IsSelected = (selected, frame) =>
                        {
                            feedback.Clear();
                            if (selected)
                            {
                                feedback.FrontFaces.Add(fc);
                            }
                            feedback.Refresh();

                            return true;
                        };
                    }
                }
            }
            return res;
        }
        /// <summary>
        /// Empty the modelling tab page, leave only the title
        /// </summary>
        private void Clear()
        {
            IPropertyEntry pe = propertyPage.GetCurrentSelection();
            while (pe != null && FindParent(this, pe) != this)
            {
                pe = FindParent(this, pe);
            }
            if (pe != null) resourceIdOfLastSelectedCategory = pe.ResourceId; // resource id of what is currently selected before clearing the selection

            IPropertyPage pp = propertyPage;
            if (pp != null)
            {
                IPropertyEntry selection = pp.GetCurrentSelection();
                if (selection != null)
                {
                    selection.UnSelected(selection); // to regenerate the feedback display
                                                     // and by passing selected as "previousSelected" parameter, they can only regenerate projection dependant feedback 
                }
                subEntries.Clear();
                pp.Remove(this); // to reflect this newly composed entry
                pp.Add(this, true);
            }
            selectedObjects.Clear();
            selectedChildObjects.Clear();
            // the selection is gone: without this, a later Ctrl+click would add to the stale objects, and the MCP server
            // would still report them (they may have been removed from the model, see OnObjectRemoved)
            currentlySelected.Clear();
            selectedSameSurfaceBudies.Clear();
            lastClickPickArea = null;
            lastClickObjects = new List<IGeoObject>();
            ++selectionVersion;
            activeHotspots.Clear();
            feedback.hotSpots.Clear();
            feedback.Clear();
            feedback.Refresh();
        }


        private IPropertyEntry GetCurveProperties(IView vw, ICurve curve, bool suppresRuledSolid)
        {
            SelectEntry curveMenus = new SelectEntry("MenuId.CurveMenus", true);
            curveMenus.LabelText = (curve as IGeoObject).Description;
            curveMenus.IsSelected = (selected, frame) =>
            {
                feedback.Clear();
                if (selected)
                {
                    feedback.ShadowFaces.Add(curve as IGeoObject);
                }
                feedback.Refresh();

                return true;
            };
            if ((curve as IGeoObject).Owner is Model)
            {
                SelectEntry modifyMenu = ModifyMenu(new IGeoObject[] { curve as IGeoObject });
                curveMenus.TestShortcut = (key) =>
                {
                    if (key == Keys.Delete)
                    {
                        cadFrame.ActiveView.Model.Remove(curve as IGeoObject);
                        Clear();
                        return true;
                    }
                    return false;
                };
                curveMenus.Add(modifyMenu);
                IPropertyEntry curveProperties = (curve as IGeoObject).GetShowProperties(cadFrame);
                curveProperties.Label = StringTable.GetString("Object.Properties", StringTable.Category.label);
                if (curveProperties is IDisplayHotSpots dh) dh.HotspotChangedEvent += HotspotChanged;
                curveMenus.Add(curveProperties);
            }
            if (curve.IsClosed && curve.GetPlanarState() == PlanarState.Planar)
            {
                Plane plane = curve.GetPlane(); // this is arbitrary, but often this is the drawing plane
                if (Precision.SameNotOppositeDirection(vw.Projection.DrawingPlane.Normal, -plane.Normal))
                {   // when the plane is parallel and opposite oriented to the drawing plane, we want it to be reversed.
                    plane.Reverse();
                }
                Face fc = null;
                ICurve2D curve2d = curve.GetProjectedCurve(plane);
                ICurve2D[] parts = curve2d.Split(0.5);
                fc = Face.MakeFace(new PlaneSurface(plane), new SimpleShape(new Border(parts)));
                if (fc != null)
                {
                    DirectMenuEntry extrude = new DirectMenuEntry("MenuId.Constr.Solid.FaceExtrude"); // too bad, no icon yet, would be 159
                    extrude.ExecuteMenu = (frame) =>
                    {
                        ExtrudeFacesAction action = new ExtrudeFacesAction([fc]);
                        action.ActionDoneEvent += (ConstructAction ca, bool success) =>
                        {   // remove the curve from which the extrusion was made
                            if (success)
                            {
                                cadFrame.ActiveView.Model.Remove(curve as IGeoObject);
                            }
                        };
                        cadFrame.ControlCenter.ShowPropertyPage("Action");
                        frame.SetAction(action);
                        return true;
                    };
                    extrude.IsSelected = (selected, frame) =>
                    {
                        feedback.Clear();
                        if (selected) feedback.ShadowFaces.Add(fc);
                        feedback.Refresh();
                        return true;
                    };
                    curveMenus.Add(extrude);
                    DirectMenuEntry rotate = new DirectMenuEntry("MenuId.Constr.Solid.FaceRotate"); // too bad, no icon yet, would be 160
                    rotate.ExecuteMenu = (frame) =>
                    {
                        RotateFacesAction action = new RotateFacesAction([fc]);
                        action.ActionDoneEvent += (ConstructAction ca, bool success) =>
                        {   // remove the curve from which the rotation was made
                            if (success)
                            {
                                cadFrame.ActiveView.Model.Remove(curve as IGeoObject);
                            }
                        };
                        cadFrame.ControlCenter.ShowPropertyPage("Action");
                        frame.SetAction(action);
                        return true;
                    };
                    rotate.IsSelected = (selected, frame) =>
                    {
                        feedback.Clear();
                        if (selected) feedback.ShadowFaces.Add(fc);
                        feedback.Refresh();
                        return true;
                    };
                    curveMenus.Add(rotate);

                    DirectMenuEntry helixExtrudeFace = new DirectMenuEntry("MenuId.HelicalExtrude");
                    helixExtrudeFace.ExecuteMenu = (frame) =>
                    {
                        cadFrame.ControlCenter.ShowPropertyPage("Action");
                        cadFrame.SetAction(new HelicalExtrudeAction(fc));
                        return true;
                    };
                    helixExtrudeFace.IsSelected = (selected, frame) =>
                    {
                        feedback.Clear();
                        if (selected)
                        {
                            feedback.ShadowFaces.Add(fc);
                        }
                        feedback.Refresh();
                        return true;
                    };
                    curveMenus.Add(helixExtrudeFace);

                }
                if (!suppresRuledSolid)
                {
                    DirectMenuEntry ruled = new DirectMenuEntry("MenuId.Constr.Solid.RuledSolid"); // too bad, no icon yet, would be 161
                    ruled.ExecuteMenu = (frame) =>
                    {
                        Constr3DRuledSolid action = new Constr3DRuledSolid(new GeoObjectList(curve as IGeoObject), frame);
                        action.ActionDoneEvent += (ConstructAction ca, bool success) =>
                        {   // remove the curve from which the extrusion was made
                            if (success)
                            {
                                cadFrame.ActiveView.Model.Remove(curve as IGeoObject);
                            }
                        };
                        cadFrame.ControlCenter.ShowPropertyPage("Action");
                        frame.SetAction(action);
                        return true;
                    };
                    curveMenus.Add(ruled);
                }
            }
            if (curve is Ellipse elli && elli.IsCircle)
            {
                DirectMenuEntry toSphere = new DirectMenuEntry("MenuId.CircleToSphere");
                toSphere.ExecuteMenu = (frame) =>
                {
                    Solid sphere = Make3D.MakeSphere(elli.Center, elli.MajorRadius);
                    if ((sphere != null))
                    {
                        cadFrame.Project.StyleList.GetDefault(Style.EDefaultFor.Solids)?.Apply(sphere);
                        vw.Model.Add(sphere); // add the sphere to the model 
                        ComposeModellingEntries(new GeoObjectList(sphere), frame.ActiveView, null); // and show it in the control center
                    }
                    return true;
                };
                toSphere.IsSelected = (selected, frame) =>
                {
                    feedback.Clear();
                    if (selected) feedback.ShadowFaces.Add(Make3D.MakeSphere(elli.Center, elli.MajorRadius));
                    feedback.Refresh();
                    return true;
                };
                curveMenus.Add(toSphere);
            }
            if (curve is Path path) curveMenus.Add(GetPlanarPathProperties(path, vw, false));
            return curveMenus;
        }

        private void HotspotChanged(IHotSpot sender, HotspotChangeMode mode)
        {
            switch (mode)
            {
                case HotspotChangeMode.Visible:
                    activeHotspots.Add(sender);
                    break;
                case HotspotChangeMode.Invisible:
                    activeHotspots.Remove(sender);
                    break;
                case HotspotChangeMode.Selected:
                    selectedHotspot = sender;
                    break;
                case HotspotChangeMode.Deselected:
                    if (selectedHotspot == sender) selectedHotspot = null;
                    break;
                case HotspotChangeMode.Moved:
                    break;
            }
            feedback.hotSpots = activeHotspots.ToList();
            feedback.Refresh();
        }

        private void AddTextProperties(IView vw, Text text)
        {
            SelectEntry textMenus = new SelectEntry("MenuId.TextMenus", true);
            textMenus.LabelText = (text as IGeoObject).Description;
            textMenus.IsSelected = (selected, frame) =>
            {
                feedback.Clear();
                if (selected)
                {
                    feedback.ShadowFaces.Add(text as IGeoObject);
                }
                feedback.Refresh();

                return true;
            };
            if ((text as IGeoObject).Owner is Model)
            {
                SelectEntry modifyMenu = ModifyMenu(new IGeoObject[] { text });
                textMenus.TestShortcut = (key) =>
                {
                    if (key == Keys.Delete)
                    {
                        cadFrame.ActiveView.Model.Remove(text as IGeoObject);
                        Clear();
                        return true;
                    }
                    return false;
                };
                textMenus.Add(modifyMenu);
                IPropertyEntry textProperties = (text as IGeoObject).GetShowProperties(cadFrame);
                textProperties.Label = StringTable.GetString("Object.Properties", StringTable.Category.label);
                textMenus.Add(textProperties);
            }
            DirectMenuEntry extrude = new DirectMenuEntry("MenuId.Constr.Solid.FaceExtrude"); // too bad, no icon yet, would be 159
            extrude.ExecuteMenu = (frame) =>
            {
                CompoundShape[] shapes = text.GetShapes();
                List<Face> textFaces = new List<Face>();
                for (int j = 0; j < shapes.Length; j++)
                {
                    for (int k = 0; k < shapes[j].SimpleShapes.Length; k++)
                    {
                        Face fc = Face.MakeFace(new PlaneSurface(Plane.XYPlane), shapes[j].SimpleShapes[k]);
                        fc.Modify(text.GlyphToWorld);
                        textFaces.Add(fc);
                    }
                }

                ExtrudeFacesAction action = new ExtrudeFacesAction(textFaces);
                action.ActionDoneEvent += (ConstructAction ca, bool success) =>
                {   // remove the curve from which the extrusion was made
                    if (success)
                    {
                        cadFrame.ActiveView.Model.Remove(text);
                    }
                };
                cadFrame.ControlCenter.ShowPropertyPage("Action");
                frame.SetAction(action);
                return true;
            };
            extrude.IsSelected = (selected, frame) =>
            {
                feedback.Clear();
                if (selected) feedback.ShadowFaces.Add(text);
                feedback.Refresh();
                return true;
            };
            textMenus.Add(extrude);
            DirectMenuEntry rotate = new DirectMenuEntry("MenuId.Constr.Solid.FaceRotate"); // too bad, no icon yet, would be 160
            rotate.ExecuteMenu = (frame) =>
            {
                CompoundShape[] shapes = text.GetShapes();
                List<Face> textFaces = new List<Face>();
                for (int j = 0; j < shapes.Length; j++)
                {
                    for (int k = 0; k < shapes[j].SimpleShapes.Length; k++)
                    {
                        Face fc = Face.MakeFace(new PlaneSurface(Plane.XYPlane), shapes[j].SimpleShapes[k]);
                        fc.Modify(text.GlyphToWorld);
                        textFaces.Add(fc);
                    }
                }

                RotateFacesAction action = new RotateFacesAction(textFaces);
                action.ActionDoneEvent += (ConstructAction ca, bool success) =>
                {   // remove the text from which the rotation was made
                    if (success)
                    {
                        cadFrame.ActiveView.Model.Remove(text);
                    }
                };
                cadFrame.ControlCenter.ShowPropertyPage("Action");
                frame.SetAction(action);
                return true;
            };
            rotate.IsSelected = (selected, frame) =>
            {
                feedback.Clear();
                if (selected) feedback.ShadowFaces.Add(text);
                feedback.Refresh();
                return true;
            };
            textMenus.Add(rotate);
            subEntries.Add(textMenus);
        }
        /// <summary>
        /// Creates an entry for general modification like move, rotat, reflect for all provided objects
        /// </summary>
        /// <param name="gos"></param>
        /// <returns></returns>
        private SelectEntry ModifyMenu(IEnumerable<IGeoObject> gos)
        {
            SelectEntry modifyMenu = new SelectEntry("MenuId.GeneralModifications");
            GeoObjectList capturedList = new GeoObjectList(gos);
            modifyMenu.IsSelected = (selected, frame) =>
            {
                feedback.Clear();
                if (selected)
                {
                    feedback.ShadowFaces.AddRange(capturedList);
                }
                feedback.Refresh();
                return true;
            };
            modifyMenu.TestShortcut = (key) =>
            {   // directly delete the selected object
                if (key == Keys.Delete)
                {
                    using (cadFrame.Project.Undo.UndoFrame)
                    {
                        foreach (IGeoObject go in capturedList)
                        {
                            cadFrame.ActiveView.Model.Remove(go);
                        }
                    }
                    Clear();
                    return true;
                }
                return false;
            };

            MenuWithHandler move = new MenuWithHandler("MenuId.Object.Move");
            move.OnCommand = (e) =>
            {
                Clear();
                cadFrame.ControlCenter.ShowPropertyPage("Action");
                cadFrame.SetAction(new MoveObjects(capturedList));
                return true;
            };
            MenuWithHandler rotate = new MenuWithHandler("MenuId.Object.Rotate");
            rotate.OnCommand = (e) =>
            {
                Clear();
                cadFrame.ControlCenter.ShowPropertyPage("Action");
                cadFrame.SetAction(new RotateObjectsAction(capturedList));
                return true;
            };
            MenuWithHandler scale = new MenuWithHandler("MenuId.Object.Scale");
            scale.OnCommand = (e) =>
            {
                Clear();
                cadFrame.ControlCenter.ShowPropertyPage("Action");
                cadFrame.SetAction(new ScaleObjects(capturedList));
                return true;
            };
            MenuWithHandler reflect = new MenuWithHandler("MenuId.Object.Reflect");
            reflect.OnCommand = (e) =>
            {
                Clear();
                cadFrame.ControlCenter.ShowPropertyPage("Action");
                cadFrame.SetAction(new ReflectObjectsAction(capturedList));
                return true;
            };
            MenuWithHandler copy = new MenuWithHandler("MenuId.Edit.Copy");
            copy.OnCommand = (e) =>
            {
                cadFrame.UIService.SetClipboardData(capturedList, true);
                return true;
            };
            MenuWithHandler delete = new MenuWithHandler("MenuId.Object.Delete");
            delete.OnCommand = (e) =>
            {
                cadFrame.ActiveView.Model.Remove(capturedList);
                Clear();
                return true;
            };
            modifyMenu.Menu = new MenuWithHandler[] { move, rotate, scale, reflect, MenuWithHandler.Separator, copy, delete };
            return modifyMenu;
        }

        private IPropertyEntry GetMakePath(IView vw, List<ICurve> curves)
        {
            List<ICurve> cc = new List<ICurve>(curves); // the captured list of curves for the following lambdas
            DirectMenuEntry mp = new DirectMenuEntry("MenuId.Object.MakePath");
            mp.IsSelected = (selected, frame) =>
            {   // show the selected curves as feedback
                feedback.Clear();
                if (selected)
                {
                    for (int i = 0; i < cc.Count; i++)
                    {
                        feedback.FrontFaces.Add(cc[i] as IGeoObject);
                    }
                }
                vw.Invalidate(PaintBuffer.DrawingAspect.Select, vw.DisplayRectangle);
                return true;
            };
            mp.ExecuteMenu = (frame) =>
            {
                using (frame.Project.Undo.UndoFrame)
                {
                    List<ICurve> useForPathCreation = new List<ICurve>(cc);
                    List<Path> created = Path.FromSegments(useForPathCreation); // all curves used for a path are removed from useForPathCreation
                    for (int i = 0; i < created.Count; i++)
                    {
                        created[i].RemoveShortSegments(0.1);
                    }
                    for (int i = 0; i < cc.Count; i++)
                    {   // rmeove all those curves, which have been used in the created paths
                        if (!useForPathCreation.Contains(cc[i])) vw.Model.Remove(cc[i] as IGeoObject);
                    }
                    vw.Model.Add(created.ToArray());
                    ComposeModellingEntries(new GeoObjectList(created as IEnumerable<IGeoObject>), vw, null);
                }
                return true;
            };
            return mp;
        }

        private IPropertyEntry GetSolidProperties(IView vw, Solid sld, List<Face> fromFaces)
        {
            SelectEntry solidMenus = new SelectEntry("MenuId.Solid", true); // the container for all menus or properties of the solid
            solidMenus.IsSelected = (selected, frame) =>
            {
                feedback.Clear();
                if (selected)
                {
                    feedback.ShadowFaces.Add(sld);
                    selectedObjects.Clear(); // selectedObjects will be used for cursor display and vor standard transformations
                    selectedObjects.Add(sld);
                }
                vw.Invalidate(PaintBuffer.DrawingAspect.Select, vw.DisplayRectangle);
                return true;
            };
            if (sld.Owner is Model)
            {   // switch to selection tab and use "old" modification functions like move and delete
                solidMenus.Add(ModifyMenu(new IGeoObject[] { sld }));
                // here we process the delete key!
                solidMenus.TestShortcut = (key) =>
                {
                    if (key == Keys.Delete)
                    {
                        cadFrame.ActiveView.Model.Remove(sld);
                        Clear();
                        return true;
                    }
                    return false;
                };
                IPropertyEntry solidProperties = sld.GetShowProperties(cadFrame);
                solidProperties.Label = StringTable.GetString("Object.Properties", StringTable.Category.label);
                solidMenus.Add(solidProperties);
            }

            if (fromFaces != null)
            {
                foreach (Face fc in fromFaces)
                {   // build the menu with extrusions and rotations
                    solidMenus.Add(GetExtensionProperties(fc, lastPickArea, vw).ToArray());
                }
            }
            DirectMenuEntry positionSolid = new DirectMenuEntry("MenuId.Solid.Position");
            positionSolid.ExecuteMenu = (frame) =>
            {
                cadFrame.ControlCenter.ShowPropertyPage("Action");
                cadFrame.SetAction(new CenterAction(sld.Shells[0]));
                this.Clear();
                return true;
            };
            positionSolid.IsSelected = (selected, frame) =>
            {
                feedback.Clear();
                if (selected) feedback.ShadowFaces.Add(sld);
                feedback.Refresh();
                return true;
            };
            solidMenus.Add(positionSolid);
            // Split by plane is always possible
            DirectMenuEntry splitByPlane = new DirectMenuEntry("MenuId.Solid.SplitByPlane");
            splitByPlane.ExecuteMenu = (frame) =>
            {
                cadFrame.ControlCenter.ShowPropertyPage("Action");
                cadFrame.SetAction(new SplitSolidByPlane(sld));
                this.Clear();
                return true;
            };
            splitByPlane.IsSelected = (selected, frame) =>
            {
                feedback.Clear();
                if (selected) feedback.ShadowFaces.Add(sld);
                feedback.Refresh();
                return true;
            };
            solidMenus.Add(splitByPlane);
            // Make intersection lines or path
            DirectMenuEntry planeIntersectionPath = new DirectMenuEntry("MenuId.Solid.PlaneIntersetionPath");
            planeIntersectionPath.ExecuteMenu = (frame) =>
            {
                cadFrame.ControlCenter.ShowPropertyPage("Action");
                cadFrame.SetAction(new SolidPlaneIntersectionPathAction(sld));
                this.Clear();
                return true;
            };
            planeIntersectionPath.IsSelected = (selected, frame) =>
            {
                feedback.Clear();
                if (selected) feedback.ShadowFaces.Add(sld);
                feedback.Refresh();
                return true;
            };
            solidMenus.Add(planeIntersectionPath);


            Model owner = sld.Owner as Model;
            if (owner != null)
            {
                GeoObjectList fromBox = owner.GetObjectsFromBox(sld.GetExtent(0.0));
                List<Solid> otherSolids = new List<Solid>();
                for (int i = 0; i < fromBox.Count; i++)
                {
                    if (fromBox[i] is Solid solid && sld != solid && solid.GetExtent(0.0).Interferes(sld.GetExtent(0.0))) otherSolids.Add(solid);
                }
                if (otherSolids.Count > 0)
                {   // there are other solids close to this solid, it is not guaranteed that these other solids interfere with this solid 
                    Func<bool, IFrame, bool> ShowThisAndAll = (selected, frame) =>
                    {   // this is the standard selection behaviour for BRep operations
                        feedback.Clear();
                        if (selected)
                        {
                            feedback.ShadowFaces.Add(sld);
                            feedback.BackFaces.AddRange(otherSolids);
                        }
                        feedback.Refresh();
                        return true;
                    };
                    Func<bool, IFrame, bool> ShowThis = (selected, frame) =>
                    {   // this is the standard selection behaviour for BRep operations
                        feedback.Clear();
                        if (selected)
                        {
                            feedback.ShadowFaces.Add(sld);
                        }
                        feedback.Refresh();
                        return true;
                    };
                    DirectMenuEntry mhSubtractFrom = new DirectMenuEntry("MenuId.Solid.RemoveFrom");
                    mhSubtractFrom.ExecuteMenu = (frame) =>
                    {
                        this.Clear();
                        cadFrame.ControlCenter.ShowPropertyPage("Action");
                        frame.SetAction(new SelectSecondSolidAction(sld, BooleanOperation.Operation.difference));
                        return true;
                    };
                    mhSubtractFrom.IsSelected = ShowThis;
                    solidMenus.Add(mhSubtractFrom);
                    DirectMenuEntry mhSubtractFromAll = new DirectMenuEntry("MenuId.Solid.RemoveFromAll");
                    mhSubtractFromAll.ExecuteMenu = (frame) =>
                    {
                        this.Clear();
                        NewBooleanOperation.OperateWithMany(sld, otherSolids, cadFrame, "MenuId.Solid.RemoveFromAll");
                        return true;
                    };
                    mhSubtractFromAll.IsSelected = ShowThisAndAll;
                    solidMenus.Add(mhSubtractFromAll);
                    DirectMenuEntry mhSubtractAllFromThis = new DirectMenuEntry("MenuId.Solid.RemoveAll");
                    mhSubtractAllFromThis.ExecuteMenu = (frame) =>
                    {
                        this.Clear();
                        NewBooleanOperation.OperateWithMany(sld, otherSolids, cadFrame, "MenuId.Solid.RemoveAll");
                        return true;
                    };
                    mhSubtractAllFromThis.IsSelected = ShowThisAndAll;
                    solidMenus.Add(mhSubtractAllFromThis);
                    DirectMenuEntry mhUniteWith = new DirectMenuEntry("MenuId.Solid.UniteWith");
                    mhUniteWith.ExecuteMenu = (frame) =>
                    {
                        this.Clear();
                        cadFrame.ControlCenter.ShowPropertyPage("Action");
                        frame.SetAction(new SelectSecondSolidAction(sld, BooleanOperation.Operation.union));
                        return true;
                    };
                    mhUniteWith.IsSelected = ShowThis;
                    solidMenus.Add(mhUniteWith);
                    DirectMenuEntry mhUniteWithAll = new DirectMenuEntry("MenuId.Solid.UniteWithAll");
                    mhUniteWithAll.ExecuteMenu = (frame) =>
                    {
                        this.Clear();
                        NewBooleanOperation.OperateWithMany(sld, otherSolids, cadFrame, "MenuId.Solid.UniteWithAll");
                        return true;
                    };
                    mhUniteWithAll.IsSelected = ShowThisAndAll;
                    solidMenus.Add(mhUniteWithAll);
                    DirectMenuEntry mhIntersectWith = new DirectMenuEntry("MenuId.Solid.IntersectWith");
                    mhIntersectWith.ExecuteMenu = (frame) =>
                    {
                        this.Clear();
                        cadFrame.ControlCenter.ShowPropertyPage("Action");
                        frame.SetAction(new SelectSecondSolidAction(sld, BooleanOperation.Operation.intersection));
                        return true;
                    };
                    mhIntersectWith.IsSelected = ShowThis;
                    solidMenus.Add(mhIntersectWith);
                    DirectMenuEntry mhIntersectWithAll = new DirectMenuEntry("MenuId.Solid.IntersectWithAll");
                    mhIntersectWithAll.ExecuteMenu = (frame) =>
                    {
                        this.Clear();
                        NewBooleanOperation.OperateWithMany(sld, otherSolids, cadFrame, "MenuId.Solid.IntersectWithAll");
                        return true;
                    };
                    mhIntersectWithAll.IsSelected = ShowThisAndAll;
                    solidMenus.Add(mhIntersectWithAll);
                    DirectMenuEntry mhSplitWith = new DirectMenuEntry("MenuId.Solid.SplitWith");
                    mhSplitWith.ExecuteMenu = (frame) =>
                    {
                        this.Clear();
                        cadFrame.ControlCenter.ShowPropertyPage("Action");
                        frame.SetAction(new SelectSecondSolidAction(sld, BooleanOperation.Operation.clip));
                        return true;
                    };
                    mhSplitWith.IsSelected = ShowThis;
                    solidMenus.Add(mhSplitWith);
                    DirectMenuEntry mhSplitWithAll = new DirectMenuEntry("MenuId.Solid.SplitWithAll");
                    mhSplitWithAll.ExecuteMenu = (frame) =>
                    {
                        this.Clear();
                        NewBooleanOperation.OperateWithMany(sld, otherSolids, cadFrame, "MenuId.Solid.SplitWithAll");
                        return true;
                    };
                    mhSplitWithAll.IsSelected = ShowThisAndAll;
                    solidMenus.Add(mhSplitWithAll);
                }
            }
            DirectMenuEntry offsetSolid = new DirectMenuEntry("MenuId.offsetSolid"); // replace this solid by the offset (expand or shrink)
            offsetSolid.IsSelected = (selected, frame) =>
            {   // this is the standard selection behaviour for BRep operations
                feedback.Clear();
                if (selected)
                {
                    feedback.ShadowFaces.Add(sld);
                }
                feedback.Refresh();
                return true;
            };
            offsetSolid.ExecuteMenu = (frame) =>
            {
                cadFrame.ControlCenter.ShowPropertyPage("Action");
                cadFrame.SetAction(new OffsetSolidAction(sld));
                this.Clear();
                return true;
            };
            solidMenus.Add(offsetSolid);

            DirectMenuEntry exportSTL = new DirectMenuEntry("MenuId.Export.Solid"); // export this solid to a stl file
            exportSTL.ExecuteMenu = (frame) =>
            {   // show open file dialog
                string filter = StringTable.GetString("File.STEP.Filter") + "|" + StringTable.GetString("File.STL.Filter");

                int filterIndex = 1;
                string filename = frame.Project.FileName;
                while (!string.IsNullOrEmpty(System.IO.Path.GetExtension(filename))) filename = System.IO.Path.GetFileNameWithoutExtension(filename);

                if (cadFrame.UIService.ShowSaveFileDlg("MenuId.Export", StringTable.GetString("MenuId.Export"), filter, ref filterIndex, ref filename) == DialogResult.OK
                    && filename != null)
                {
                    switch (filterIndex)
                    {
                        case 1:
                            {
                                Project stepProject = Project.CreateSimpleProject();
                                Model model = stepProject.GetActiveModel();
                                model.Add(sld.Clone()); // add a clone, otherwise sld will be removed from the current model
                                ExportStep exportStep = new ExportStep();
                                exportStep.WriteToFile(filename, stepProject);
                            }
                            break;
                        case 2:
                            using (PaintToSTL pstl = new PaintToSTL(filename, Settings.GlobalSettings.GetDoubleValue("Export.STL.Precision", 0.005)))
                            {
                                pstl.Init();
                                sld.PaintTo3D(pstl);
                            }
                            break;
                    }
                }
                return true;
            };
            exportSTL.IsSelected = (selected, frame) =>
            {   // this is the standard selection behaviour for BRep operations
                feedback.Clear();
                if (selected)
                {
                    feedback.ShadowFaces.Add(sld);
                }
                feedback.Refresh();
                return true;
            };
            solidMenus.Add(exportSTL);
            if (sld.Layer != null && sld.Layer.Name == "CADability.Transparent")
            {
                DirectMenuEntry mhtr = new DirectMenuEntry("MenuId.MakeOpaque");
                mhtr.ExecuteMenu = (frame) =>
                {   // reset the layer of this solid
                    Layer layer = sld.UserData.GetData("CADability.OriginalLayer") as Layer;
                    if (layer != null)
                    {
                        sld.Layer = layer;
                        sld.UserData.RemoveUserData("CADability.OriginalLayer");
                    }
                    else
                    {
                        Style sldstl = frame.Project.StyleList.GetDefault(Style.EDefaultFor.Solids);
                        if (sldstl != null && sldstl.Layer != null) sld.Layer = sldstl.Layer;
                    }
                    return true;
                };
                solidMenus.Add(mhtr);
            }
            else
            {
                DirectMenuEntry mhtr = new DirectMenuEntry("MenuId.MakeTransparent");
                mhtr.ExecuteMenu = (frame) =>
                {   // reset the layer of this solid
                    sld.UserData.Add("CADability.OriginalLayer", sld.Layer);
                    Layer layer = frame.Project.LayerList.CreateOrFind("CADability.Transparent");
                    layer.Transparency = 128; // should be configurable
                    sld.Layer = layer;
                    return true;
                };
                solidMenus.Add(mhtr);
            }
            DirectMenuEntry mhhide = new DirectMenuEntry("MenuId.Solid.Hide"); // hide this solid
            mhhide.ExecuteMenu = (frame) =>
            {
                if (!sld.UserData.ContainsData("CADability.OriginalLayer"))
                {
                    if (sld.Layer == null)
                    {
                        Style sldstl = frame.Project.StyleList.GetDefault(Style.EDefaultFor.Solids);
                        if (sldstl != null && sldstl.Layer != null) sld.Layer = sldstl.Layer;
                    }
                    sld.UserData.Add("CADability.OriginalLayer", sld.Layer);
                }
                Layer layer = frame.Project.LayerList.CreateOrFind("CADability.Hidden");
                sld.Layer = layer;
                if (frame.ActiveView is ModelView mv) mv.SetLayerVisibility(layer, false);
                ComposeModellingEntries(new GeoObjectList(), vw, null);
                return true;
            };
            solidMenus.Add(mhhide);

            DirectMenuEntry mhdbg = new DirectMenuEntry("MenuId.Solid.Debug"); // hide this solid
            mhdbg.ExecuteMenu = (frame) =>
            {
                List<Face> faces = new List<Face>();
                Shell shl = sld.Shells[0];
#if DEBUG
                if (!shl.CheckConsistency())
                {

                }
#endif
                return true;
                BoundingCube bc = shl.GetExtent(0.0);
                foreach (Face fc in shl.Faces)
                {
                    Face nurbsFace = Face.Construct();
                    NurbsSurface ns = fc.Surface.ToNurbs(2.0);
                    List<Edge[]> allEdges = [];
                    List<Edge> outlineEdges = [];
                    foreach (Edge edg in fc.OutlineEdges)
                    {
                        ICurve c3d = edg.Curve3D.Clone();
                        if (!edg.Forward(fc)) c3d.Reverse();
                        Edge edge = new Edge(nurbsFace, c3d, nurbsFace, ns.GetProjectedCurve(c3d, Precision.eps), true);
                        outlineEdges.Add(edge);
                    }
                    allEdges.Add(outlineEdges.ToArray());
                    for (int i = 0; i < fc.HoleCount; i++)
                    {
                        List<Edge> holeEdges = [];
                        for (int j = 0; j < fc.HoleEdges(i).Length; ++j)
                        {
                            Edge edg = fc.HoleEdges(i)[j];
                            ICurve c3d = edg.Curve3D.Clone();
                            if (!edg.Forward(fc)) c3d.Reverse();
                            Edge edge = new Edge(nurbsFace, c3d, nurbsFace, ns.GetProjectedCurve(c3d, Precision.eps), true);
                            holeEdges.Add(edge);
                        }
                        allEdges.Add(holeEdges.ToArray());
                    }
                    nurbsFace.Set(ns, allEdges.ToArray());
                    faces.Add(nurbsFace);
                }
                foreach (Face fc in faces)
                {
                    Twist(fc, new GeoPoint(bc.Xmin, bc.Ymin + bc.YDiff / 2, bc.Zmin + bc.ZDiff / 2), new GeoPoint(bc.Xmax, bc.Ymin + bc.YDiff / 2, bc.Zmin + bc.ZDiff / 2), Math.PI / 2);
                }
                Shell[] shls = Make3D.SewFaces(faces.ToArray());
                return true;
            };
            solidMenus.Add(mhdbg);
            return solidMenus;
        }
        private void Twist(Face fc, GeoPoint startPoint, GeoPoint endPoint, double angle)
        {
            if (fc == null) return;
            if (fc.Surface is NurbsSurface ns)
            {
                ns = ns.Clone() as NurbsSurface;
                Plane pln = new Plane(startPoint, endPoint - startPoint);
                for (int i = 0; i < ns.Poles.GetLength(0); i++)
                {
                    for (int j = 0; j < ns.Poles.GetLength(1); j++)
                    {
                        double d = pln.Distance(ns.Poles[i, j]);
                        double r = d / (endPoint - startPoint).Length;
                        ModOp rot = ModOp.Rotate(startPoint, endPoint - startPoint, angle * r);
                        ns.Poles[i, j] = rot * ns.Poles[i, j];
                    }
                }
            }
        }
        /// <summary>
        /// A menu entry, which adds all edges that are tangentially connected to the provided <paramref name="edges"/>
        /// to the current selection. Returns null, if there are no such edges.
        /// </summary>
        private DirectMenuEntry? GetExtendTangentiallyEntry(IEnumerable<Edge> edges)
        {
            HashSet<Edge> startEdges = new HashSet<Edge>(edges);
            HashSet<Edge> tangentialEdges = Shell.TangentiallyConnectedEdges(startEdges);
            tangentialEdges.UnionWith(Shell.ConnectedSameGeometryEdges(tangentialEdges)); // like a click on an edge selects the same geometry edges
            if (tangentialEdges.IsSubsetOf(startEdges)) return null; // nothing to extend
            GeoObjectList feedbackCurves = Helper.ThickCurvesFromEdges(tangentialEdges);
            DirectMenuEntry extendTangentially = new DirectMenuEntry("MenuId.Edge.ExtendTangentially");
            extendTangentially.ExecuteMenu = (frame) =>
            {   // keep the current selection (there may also be faces or curves selected) and add the tangential edges
                GeoObjectList newSelection = new GeoObjectList(currentlySelected);
                foreach (Edge edge in tangentialEdges)
                {
                    if (edge.Curve3D is IGeoObject go && !currentlySelected.Contains(go)) newSelection.Add(go);
                }
                ComposeModellingEntries(newSelection, frame.ActiveView, null);
                return true;
            };
            extendTangentially.IsSelected = (selected, frame) =>
            {
                feedback.Clear();
                if (selected) feedback.ShadowFaces.AddRange(feedbackCurves);
                feedback.Refresh();
                return true;
            };
            return extendTangentially;
        }

        private IPropertyEntry GetEdgeProperties(IView vw, Edge edg, Axis clickBeam)
        {
            if (edg.PrimaryFace == null || edg.SecondaryFace == null || !(edg.PrimaryFace.Owner is Shell)) return null;
            Shell? owningShell = edg.PrimaryFace.Owner as Shell;


            SelectEntry edgeMenus = new SelectEntry("MenuId.Edge", true); // the container for all edge related menus or properties
            HashSet<Edge> edges = Shell.ConnectedSameGeometryEdges(new Edge[] { edg });
            GeoObjectList selection = Helper.ThickCurvesFromEdges(edges);
            edgeMenus.IsSelected = (selected, frame) =>
            {   // show the provided edge and the "same geometry connected" edges as feedback
                feedback.Clear();
                if (selected)
                {
                    feedback.ShadowFaces.AddRange(selection);
                    selectedObjects.Clear(); // selectedObjects will be used for cursor display and vor standard transformations
                    selectedObjects.UnionWith(edges.Select(e => e.Curve3D as IGeoObject));
                }
                feedback.Refresh();
                return true;
            };

            DirectMenuEntry? extendTangentially = GetExtendTangentiallyEntry(edges);
            if (extendTangentially != null) edgeMenus.Add(extendTangentially);

            if (edg.Curve3D is Ellipse && (edg.PrimaryFace.Surface is CylindricalSurface || edg.SecondaryFace.Surface is CylindricalSurface
                || edg.PrimaryFace.Surface is ConicalSurface || edg.SecondaryFace.Surface is ConicalSurface))
            {   // lets try to change the radius of this edge
                HashSet<Face> affectedFaces = new HashSet<Face>();
                foreach (Edge edge in edges)
                {
                    affectedFaces.Add(edge.PrimaryFace);
                    affectedFaces.Add(edge.SecondaryFace);
                }
                for (int i = 0; i < 2; ++i)
                {
                    string resourceId = string.Empty;
                    switch (i)
                    {
                        case 0: resourceId = "MenuId.Edge.Radius"; break;
                        case 1: resourceId = "MenuId.Edge.Diameter"; break;
                    }
                    DirectMenuEntry edgeRadiusOrDiameter = new DirectMenuEntry(resourceId);
                    edgeRadiusOrDiameter.IsSelected = (selected, frame) =>
                    {
                        feedback.Clear();
                        if (selected)
                        {
                            feedback.ShadowFaces.AddRange(selection);
                            feedback.FrontFaces.AddRange(affectedFaces);
                        }
                        feedback.Refresh();
                        return true;
                    };
                    bool useDiameter = i == 1;
                    edgeRadiusOrDiameter.ExecuteMenu = (frame) =>
                    {
                        cadFrame.ControlCenter.ShowPropertyPage("Action");
                        cadFrame.SetAction(new ParametricsEdgeRadiusAction(edges, GeoPoint.Invalid, useDiameter));
                        return true;
                    };
                    edgeMenus.Add(edgeRadiusOrDiameter);
                }
            }
            DirectMenuEntry mhdist = new DirectMenuEntry("MenuId.Parametrics.DistanceTo");
            // mhdist.Target = new ParametricsDistanceActionOld(edg, selectAction.Frame); 
            // TODO!
            edgeMenus.Add(mhdist);

            if (!edg.IsTangentialEdge() && edg.SecondaryFace != null)
            {
                DirectMenuEntry makeFillet = new DirectMenuEntry("MenuId.Fillet");
                makeFillet.ExecuteMenu = (frame) =>
                {
                    cadFrame.ControlCenter.ShowPropertyPage("Action");
                    cadFrame.SetAction(new RoundEdgesAction(edges));
                    return true;
                };
                makeFillet.IsSelected = (selected, frame) =>
                {
                    feedback.Clear();
                    if (selected) feedback.ShadowFaces.AddRange(selection);
                    feedback.Refresh();
                    return true;
                };
                edgeMenus.Add(makeFillet);

                DirectMenuEntry makeChamfer = new DirectMenuEntry("MenuId.Chamfer");
                makeChamfer.ExecuteMenu = (frame) =>
                {
                    cadFrame.ControlCenter.ShowPropertyPage("Action");
                    cadFrame.SetAction(new ChamferEdgesAction(edges));
                    return true;
                };
                makeChamfer.IsSelected = (selected, frame) =>
                {
                    feedback.Clear();
                    if (selected) feedback.ShadowFaces.AddRange(selection);
                    feedback.Refresh();
                    return true;
                };
                edgeMenus.Add(makeChamfer);

                (Axis rotationAxis1, GeoVector fromHere1, GeoVector toHere1) = ParametricsAngleAction.GetRotationAxis(edg.PrimaryFace, edg.SecondaryFace, clickBeam);
                if (rotationAxis1.IsValid)
                {
                    DirectMenuEntry rotateMenu = new DirectMenuEntry("MenuId.FaceAngle");
                    rotateMenu.ExecuteMenu = (frame) =>
                    {
                        ParametricsAngleAction pa = new ParametricsAngleAction(edg.PrimaryFace, edg.SecondaryFace, rotationAxis1, fromHere1, toHere1, edg, selectAction.Frame);
                        cadFrame.ControlCenter.ShowPropertyPage("Action");
                        selectAction.Frame.SetAction(pa);
                        return true;
                    };
                    rotateMenu.IsSelected = (selected, frame) =>
                    {
                        feedback.Clear();
                        GeoObjectList feedbackArrow = FeedbackArrow.MakeArcArrow(owningShell, rotationAxis1, fromHere1, toHere1, vw, FeedbackArrow.ArrowFlags.secondRed);
                        if (selected) feedback.Arrows.AddRange(feedbackArrow);
                        feedback.Refresh();
                        return true;
                    };
                    edgeMenus.Add(rotateMenu);
                }
                (Axis rotationAxis2, GeoVector fromHere2, GeoVector toHere2) = ParametricsAngleAction.GetRotationAxis(edg.SecondaryFace, edg.PrimaryFace, clickBeam);
                if (rotationAxis1.IsValid)
                {
                    DirectMenuEntry rotateMenu = new DirectMenuEntry("MenuId.FaceAngle");
                    rotateMenu.ExecuteMenu = (frame) =>
                    {
                        ParametricsAngleAction pa = new ParametricsAngleAction(edg.SecondaryFace, edg.PrimaryFace, rotationAxis2, fromHere2, toHere2, edg, selectAction.Frame);
                        cadFrame.ControlCenter.ShowPropertyPage("Action");
                        selectAction.Frame.SetAction(pa);
                        return true;
                    };
                    rotateMenu.IsSelected = (selected, frame) =>
                    {
                        feedback.Clear();
                        GeoObjectList feedbackArrow = FeedbackArrow.MakeArcArrow(owningShell, rotationAxis2, fromHere2, toHere2, vw, FeedbackArrow.ArrowFlags.secondRed);
                        if (selected) feedback.Arrows.AddRange(feedbackArrow);
                        feedback.Refresh();
                        return true;
                    };
                    edgeMenus.Add(rotateMenu);
                }
            }
            return edgeMenus;
        }

        private IPropertyEntry GetFaceProperties(IView vw, Face fc, Axis clickBeam)
        {
            // if (!(fc.Owner is Shell)) return null; also handle faces which are not part of a shell
            HashSet<Face> faces = Shell.ConnectedSameGeometryFaces(new Face[] { fc }); // in case of half cylinders etc. use the whole cylinder

            // where did the user touch the face? We need this point for the display of the dimensioning arrow
            if (!clickBeam.Location.IsValid || clickBeam.Direction.IsNullVector()) return null; // face inserted by clipboard insert

            // check whether the clickBeam intersects the face
            GeoPoint2D[] ips2d = fc.Surface.GetLineIntersection(clickBeam.Location, clickBeam.Direction);
            if (ips2d.Length > 1)
            {
                double minPos = double.MaxValue;
                for (int i = 0; i < ips2d.Length; i++)
                {
                    bool isInside = false;
                    foreach (Face face in faces)
                    {
                        if (face.Contains(ref ips2d[i], true)) isInside = true;
                    }
                    if (isInside)
                    {
                        GeoPoint p = fc.Surface.PointAt(ips2d[i]);
                        double pos = Geometry.LinePar(clickBeam.Location, clickBeam.Direction, p);
                        if (pos < minPos)
                        {
                            minPos = pos;
                            ips2d[0] = ips2d[i];
                        }
                    }
                }
            }

            GeoPoint touchingPoint; // the point where to attach the dimension feedback
            if (ips2d.Length == 0) touchingPoint = fc.Surface.PointAt(fc.Area.GetSomeInnerPoint());
            else touchingPoint = fc.Surface.PointAt(ips2d[0]);

            // faceEntry: a simple group entry, which contains all face modelling menus
            SelectEntry faceEntries = new SelectEntry("MenuId.Face", true); // only handles selection
            IPropertyEntry faceProperties = fc.GetShowProperties(cadFrame);
            faceProperties.Label = StringTable.GetString("Object.Properties", StringTable.Category.label);
            faceEntries.Add(faceProperties);
            faceEntries.IsSelected = (selected, frame) =>
            {   // show the provided face and the "same geometry connected" faces as feedback
                feedback.Clear();
                if (selected)
                {
                    feedback.ShadowFaces.AddRange(faces.ToArray());
                    selectedChildObjects.Clear();
                    selectedChildObjects.AddRange(faces);
                }
                else selectedChildObjects.Clear();
                feedback.Refresh();
                return true;
            };

            faceEntries.TestShortcut = (key) =>
            {
                if (key == Keys.Delete)
                {
                    if (fc.Owner is Model)
                    {
                        fc.Owner.Remove(fc);
                        Clear();
                    }
                    else if (fc.Owner is Hatch hatch && hatch.Owner is Model)
                    {
                        hatch.Owner.Remove(hatch);
                        Clear();
                    }
                    else if (fc.Owner is Shell shell)
                    {
                        if (shell.Owner is Solid sld)
                        {
                            string ask = StringTable.GetString("Message.DestroySolid");
                            if (cadFrame.UIService.ShowMessageBox(ask, "ShapeIt", CADability.Substitutes.MessageBoxButtons.YesNo) == CADability.Substitutes.DialogResult.Yes)
                            {
                                IGeoObjectOwner owner = sld.Owner; // usually the model
                                owner.Remove(sld);
                                Shell sh = sld.Shells[0]; // use a clone to prevent ownership problems
                                Dictionary<Edge, Edge> clonedEdges = new Dictionary<Edge, Edge>();
                                Dictionary<Vertex, Vertex> clonedVertices = new Dictionary<Vertex, Vertex>();
                                Dictionary<Face, Face> clonedFaces = new Dictionary<Face, Face>();
                                Shell cloned = sh.Clone(clonedEdges, clonedVertices, clonedFaces);
                                List<Face> toRemove = new List<Face>();
                                foreach (Face f in faces) { toRemove.Add(clonedFaces[f]); }
                                cloned.AddAndRemoveFaces(new Face[0], toRemove);
                                owner.Add(cloned);
                                Clear();
                            }
                        }
                        else
                        {
                            shell.AddAndRemoveFaces(new Face[0], faces);
                            Clear();
                        }
                    }
                    return true;
                }
                return false;
            };

            if (fc.Owner is Model)
            {
                faceEntries.Add(ModifyMenu(new IGeoObject[] { fc }));
                // here we process the delete key!
            }


            // add more menus for faces with specific surfaces
            faceEntries.Add(GetSurfaceSpecificSubmenus(fc, vw, touchingPoint).ToArray());

            if (fc.Owner is Shell owningShell)
            {
                // check whether we can mate
                Model model = owningShell.Owner as Model;
                if (model == null && owningShell.Owner!=null) model = (owningShell.Owner as Solid).Owner as Model;
                bool canMate = false;
                if (model != null)
                {
                    foreach (IGeoObject geoObject in model)
                    {
                        if (geoObject is Solid && geoObject != owningShell.Owner) canMate = true;
                        if (geoObject is Shell && geoObject != owningShell) canMate = true;
                        if (canMate) break;
                    }
                }
                if (canMate)
                {
                    DirectMenuEntry mate = new DirectMenuEntry("MenuId.Mate");
                    mate.ExecuteMenu = (frame) =>
                    {
                        MateFacesAction po = new MateFacesAction(fc);
                        cadFrame.ControlCenter.ShowPropertyPage("Action");
                        cadFrame.SetAction(po);
                        return true;
                    };
                    mate.IsSelected = (selected, frame) =>
                    {
                        feedback.Clear();
                        if (selected)
                        {
                            feedback.FrontFaces.Add(fc);
                        }
                        feedback.Refresh();
                        return true;
                    };
                    faceEntries.Add(mate);
                }

                // hollow out the solid, the clicked face is the first opening
                if (owningShell.Owner is Solid)
                {
                    DirectMenuEntry makeHollow = new DirectMenuEntry("MenuId.MakeHollow");
                    makeHollow.ExecuteMenu = (frame) =>
                    {
                        MakeHollowAction mha = new MakeHollowAction(fc);
                        cadFrame.ControlCenter.ShowPropertyPage("Action");
                        frame.SetAction(mha);
                        return true;
                    };
                    makeHollow.IsSelected = (selected, frame) =>
                    {
                        feedback.Clear();
                        if (selected)
                        {
                            feedback.FrontFaces.Add(fc);
                        }
                        feedback.Refresh();
                        return true;
                    };
                    faceEntries.Add(makeHollow);
                }

                // can we find a thickness or gauge in the shell?
                double thickness = owningShell.GetGauge(fc, out HashSet<Face> frontSide, out HashSet<Face> backSide);
                if (thickness != double.MaxValue && thickness > 0.0 && frontSide.Count > 0)
                {
                    DirectMenuEntry gauge = new DirectMenuEntry("MenuId.Gauge");
                    gauge.ExecuteMenu = (frame) =>
                    {
                        ParametricsOffsetAction po = new ParametricsOffsetAction(frontSide, backSide, cadFrame, fc, touchingPoint, thickness);
                        cadFrame.ControlCenter.ShowPropertyPage("Action");
                        selectAction.Frame.SetAction(po);
                        return true;
                    };
                    gauge.IsSelected = (selected, frame) =>
                    {
                        feedback.Clear();
                        if (selected)
                        {
                            feedback.FrontFaces.AddRange(frontSide.ToArray());
                            feedback.FrontFaces.AddRange(backSide.ToArray());
                            feedback.Arrows.AddRange(FeedbackArrow.MakeLengthArrow(owningShell, fc, backSide.First(), fc, fc.Surface.GetNormal(fc.Surface.PositionOf(touchingPoint)), touchingPoint, vw, FeedbackArrow.ArrowFlags.secondRed));
                        }
                        feedback.Refresh();
                        return true;
                    };
                    faceEntries.Add(gauge);
                }
                // is there a way to center these faces in the shell?
                // betterprovide a test, whether this is possible at all
                {
                    DirectMenuEntry center = new DirectMenuEntry("MenuId.Center");
                    center.ExecuteMenu = (frame) =>
                    {
                        ParametricsCenterAction pca = new ParametricsCenterAction(faces);
                        cadFrame.ControlCenter.ShowPropertyPage("Action");
                        frame.SetAction(pca);
                        return true;
                    };
                    center.IsSelected = (selected, frame) =>
                    {
                        feedback.Clear();
                        if (selected)
                        {
                            feedback.ShadowFaces.AddRange(faces.ToArray());
                        }
                        feedback.Refresh();
                        return true;
                    };
                    faceEntries.Add(center);
                }
                // a menu to allow the distance to another face or edge be selected in the action
                DirectMenuEntry faceDistTo = new DirectMenuEntry("MenuId.FaceDistanceTo");
                faceDistTo.ExecuteMenu = (frame) =>
                {
                    ParametricPositionAction pp = new ParametricPositionAction(faces, fc, touchingPoint);
                    cadFrame.ControlCenter.ShowPropertyPage("Action");
                    frame.SetAction(pp);
                    return true;
                };
                faceDistTo.IsSelected = (selected, frame) =>
                {
                    feedback.Clear();
                    if (selected)
                    {
                        feedback.FrontFaces.Add(fc);
                    }
                    feedback.Refresh();
                    return true;
                };
                faceEntries.Add(faceDistTo);

                // what distances on the face can we find
                int n = owningShell.GetFaceDistances(fc, touchingPoint, out List<Face> distanceTo, out List<double> distance, out List<GeoPoint> pointsFrom, out List<GeoPoint> pointsTo);
                for (int j = 0; j < n; j++)
                {
                    if (backSide == null || !backSide.Contains(distanceTo[j])) // this is not already used as gauge
                    {
                        HashSet<Face> capturedFaceI = new HashSet<Face>(new Face[] { fc });
                        HashSet<Face> capturedDistTo = new HashSet<Face>(new Face[] { distanceTo[j] });
                        double capturedDistance = distance[j];
                        GeoPoint capturedPoint1 = pointsFrom[j];
                        GeoPoint capturedPoint2 = pointsTo[j];
                        DirectMenuEntry faceDist = new DirectMenuEntry("MenuId.FaceDistance");
                        faceDist.ExecuteMenu = (frame) =>
                        {
                            ParametricsDistanceAction pd = new ParametricsDistanceAction(capturedDistTo, capturedFaceI, capturedPoint2, capturedPoint1, touchingPoint, selectAction.Frame);
                            cadFrame.ControlCenter.ShowPropertyPage("Action");
                            frame.SetAction(pd);
                            return true;
                        };
                        faceDist.IsSelected = (selected, frame) =>
                        {
                            feedback.Clear();
                            if (selected)
                            {
                                feedback.FrontFaces.AddRange(capturedFaceI.ToArray());
                                feedback.BackFaces.AddRange(capturedDistTo.ToArray());
                                feedback.Arrows.AddRange(FeedbackArrow.MakeLengthArrow(owningShell, capturedFaceI.First(), capturedDistTo.First(), fc,
                                    capturedPoint2 - capturedPoint1, touchingPoint, vw, FeedbackArrow.ArrowFlags.secondRed));
                            }
                            feedback.Refresh();
                            return true;
                        };
                        faceEntries.Add(faceDist);
                    }
                }
                // Check for possibilities to rotate this face.
                List<DirectMenuEntry> rotateMenus = new List<DirectMenuEntry>();
                if (fc.Surface is PlaneSurface ps)
                {
                    foreach (Edge edge in fc.OutlineEdges)
                    {
                        if (!edge.IsTangentialEdge())
                        {
                            Face capturedFace = fc;
                            Face otherFace = edge.OtherFace(fc);
                            if (otherFace != null)
                            {
                                (Axis rotationAxis, GeoVector fromHere, GeoVector toHere) = ParametricsAngleAction.GetRotationAxis(fc, otherFace, clickBeam);
                                if (rotationAxis.IsValid)
                                {
                                    DirectMenuEntry rotateMenu = new DirectMenuEntry("MenuId.FaceAngle");
                                    rotateMenu.ExecuteMenu = (frame) =>
                                    {
                                        ParametricsAngleAction pa = new ParametricsAngleAction(capturedFace, otherFace, rotationAxis, fromHere, toHere, edge, selectAction.Frame);
                                        cadFrame.ControlCenter.ShowPropertyPage("Action");
                                        frame.SetAction(pa);
                                        return true;
                                    };
                                    rotateMenu.IsSelected = (selected, frame) =>
                                    {
                                        feedback.Clear();
                                        GeoObjectList feedbackArrow = FeedbackArrow.MakeArcArrow(owningShell, rotationAxis, fromHere, toHere, vw, FeedbackArrow.ArrowFlags.secondRed);
                                        if (selected)
                                        {
                                            feedback.Arrows.AddRange(feedbackArrow);
                                        }
                                        feedback.Refresh();
                                        return true;
                                    };
                                    rotateMenus.Add(rotateMenu);
                                    if (rotateMenus.Count > 10) break; // not meaningful, too many menus
                                }
                            }
                        }
                    }
                }
                if (rotateMenus.Count > 0)
                {
                    if (rotateMenus.Count == 1) faceEntries.Add(rotateMenus[0]);
                    else
                    {
                        SimplePropertyGroup rm = new SimplePropertyGroup("MenuId.FacesAngle");
                        rm.Add(rotateMenus.ToArray());
                        faceEntries.Add(rm);
                    }
                }
                // else: more to come!
            }
            return faceEntries;
        }
        private List<IPropertyEntry> GetExtensionProperties(Face fc, Projection.PickArea pa, IView vw)
        {
            List<IPropertyEntry> res = new List<IPropertyEntry>();
            if (!(fc.Owner is Shell)) return res;
            FindExtrusionLoops(fc, pa, out List<ICurve[]> loopCurves, out List<Face[]> loopFaces, out List<Edge[]> loopEdges, out List<Plane> loopPlanes, out List<SimpleShape> loopShapes, out GeoPoint pointOnFace);
            for (int i = 0; i < loopCurves.Count; i++)
            {
                Face extrFace = Face.MakeFace(new PlaneSurface(loopPlanes[i]), loopShapes[i]);
                // in order to show an arrow on menu selection, we use the maximum extent of the selected face in direction of the plane
                Face toGetExtent = fc.Clone() as Face;
                toGetExtent.Modify(loopPlanes[i].CoordSys.GlobalToLocal);
                BoundingCube ext = toGetExtent.GetBoundingCube();
                GeoPoint zmax = loopPlanes[i].CoordSys.LocalToGlobal * new GeoPoint(0, 0, ext.Zmax);
                GeoPoint zmin = loopPlanes[i].CoordSys.LocalToGlobal * new GeoPoint(0, 0, ext.Zmin);
                Plane arrowPlane = new Plane(loopPlanes[i].Location, fc.Surface.GetNormal(fc.PositionOf(loopPlanes[i].Location)));
                // GeoObjectList feedbackArrow = vw.Projection.MakeArrow(zmin, zmax, arrowPlane, Projection.ArrowMode.circleArrow);
                // which part of the face is used for meassurement? Try to fingd an edge or a vertex with the appropriate distance
                object maxObject = null, minObject = null;
                foreach (Edge edg in fc.Edges)
                {
                    if (Math.Abs(loopPlanes[i].Distance(edg.Vertex1.Position) - ext.Zmax) < Precision.eps && maxObject == null) maxObject = edg.Vertex1;
                    if (Math.Abs(loopPlanes[i].Distance(edg.Vertex1.Position) - ext.Zmin) < Precision.eps && minObject == null) minObject = edg.Vertex1;
                    if (Math.Abs(loopPlanes[i].Distance(edg.Vertex2.Position) - ext.Zmax) < Precision.eps && maxObject == null) maxObject = edg.Vertex2;
                    if (Math.Abs(loopPlanes[i].Distance(edg.Vertex2.Position) - ext.Zmin) < Precision.eps && minObject == null) minObject = edg.Vertex2;
                }
                if (minObject == null)
                {   // nothing found, maybe it is an edge like an arc, where we use the maximum or minimum distance
                    minObject = fc.Edges.MinBy(e => loopPlanes[i].Distance(e.Vertex1.Position)).Vertex1;
                }
                if (maxObject == null)
                {   // nothing found, maybe it is an edge like an arc, where we use the maximum or minimum distance
                    maxObject = fc.Edges.MinBy(e => -loopPlanes[i].Distance(e.Vertex1.Position)).Vertex1;
                }
                DirectMenuEntry extrudeMenu = new DirectMenuEntry("MenuId.ExtrusionLength");
                Face[] lfaces = loopFaces[i]; // captured values
                Edge[] ledges = loopEdges[i];
                Plane lplane = loopPlanes[i];
                extrudeMenu.IsSelected = (selected, frame) =>
                {
                    if (selected)
                    {
                        GeoObjectList feedbackArrow = FeedbackArrow.MakeLengthArrow(fc.Owner as Shell, minObject, maxObject, fc, lplane.Normal, pointOnFace, vw);
                        feedback.Clear();
                        feedback.SelectedObjects.Add(extrFace);
                        feedback.Arrows.AddRange(feedbackArrow);
                        feedback.Refresh();
                    }
                    return true;
                };
                extrudeMenu.ExecuteMenu = (menuId) =>
                {
                    GeoVector crossDir = lplane.Normal ^ fc.Surface.GetNormal(fc.PositionOf(pointOnFace));
                    Face arrow1 = FeedbackArrow.MakeSimpleTriangle(pointOnFace, lplane.Normal, crossDir, vw.Projection);
                    Face arrow2 = FeedbackArrow.MakeSimpleTriangle(pointOnFace, -lplane.Normal, -crossDir, vw.Projection);
                    ParametricsExtrudeAction? ppea = ParametricsExtrudeAction.Create(fc.Owner as Shell, extrFace, pointOnFace, [arrow1, arrow2], minObject, maxObject, cadFrame);
                    ParametricsExtrudeActionOld pea = new ParametricsExtrudeActionOld(minObject, maxObject, lfaces, ledges, lplane, extrFace,
                        pointOnFace, new Face[] { arrow1, arrow2 }, cadFrame);
                    cadFrame.ControlCenter.ShowPropertyPage("Action");
                    cadFrame.SetAction(pea);
                    return true;
                };
                res.Add(extrudeMenu);
            }
            return res;
        }

        /// <summary>
        /// True, if all faces of the axis line <paramref name="axis"/> (see <see cref="Shell.FeatureAxis"/>) belong to <paramref name="featureFaces"/>.
        /// </summary>
        private static bool AxisBelongsTo(Line axis, IEnumerable<Face> featureFaces)
        {
            if (!(axis.UserData.GetData("CADability.AxisOf") is Face[] axisFaces) || axisFaces.Length == 0) return false;
            HashSet<Face> inFeature = new HashSet<Face>(featureFaces);
            return axisFaces.All(f => inFeature.Contains(f));
        }

        /// <summary>
        /// Add the properties of a feature or detail of a solid to the list of modelling properties
        /// </summary>
        /// <param name="vw"></param>
        /// <param name="featureFaces">Faces of the shell, which belong to the feature</param>
        /// <param name="connection">Additional faces, which seperate the feature from the shell</param>
        /// <param name="isGap">Is a hole in the solid or part standing out</param>
        /// <param name="axisLines">selected axis lines; one which belongs to the feature is used as the reference on the moved part when positioning</param>
        private IPropertyEntry GetFeatureProperties(IView vw, IEnumerable<Face> featureFaces, List<Face> connection, bool isGap, IEnumerable<Line> axisLines = null)
        {
            // return null; // sometimes takes too long and messes up some objects
            if (featureFaces.Count() == 1 && connection.Count == 1)
            {
                if (featureFaces.First().Surface.SameGeometry(featureFaces.First().Domain, connection[0].Surface, connection[0].Domain, Precision.eps, out ModOp2D _))
                    return null;
            }

            Dictionary<Edge, Edge> clonedEdges = new Dictionary<Edge, Edge>();
            Dictionary<Vertex, Vertex> clonedVertices = new Dictionary<Vertex, Vertex>();
            List<Face> ff = new List<Face>(featureFaces.Select(fc => fc.Clone(clonedEdges, clonedVertices) as Face));
            GeoPoint2D uv = ff[0].Area.GetSomeInnerPoint(); // testpoint for orientation
            GeoPoint xyz = ff[0].Surface.PointAt(uv);
            GeoVector normal = ff[0].Surface.GetNormal(uv);
            foreach (Face fc in connection)
            {
                fc.ReverseOrientation();
            }
            ff.AddRange(connection.Select(fc => fc.Clone() as Face));
            BoundingCube ext = BoundingCube.EmptyBoundingCube;
            ext.MinMax(ff);
            Shell.ConnectFaces(ff.ToArray(), Math.Max(Precision.eps, ext.Size * 1e-6));
            Shell feature = Shell.FromFaces(ff.ToArray());
            feature.AssertOutwardOrientation();
            uv = ff[0].Surface.PositionOf(xyz);
            bool wasInverse = normal * ff[0].Surface.GetNormal(uv) < 0;
#if DEBUG
            //bool ok = feature.CheckConsistency();
#endif
            //double v = feature.Volume(ext.Size / 1000); // maybe it is totally flat
            //if (v < Precision.eps) return null; // Volume calculation is too slow
            Solid featureSolid = Solid.MakeSolid(feature.Clone() as Shell);
            Shell shell = featureFaces.First().Owner as Shell; // this is the original shell of the solid
            SelectEntry featureMenu = new SelectEntry("MenuId.Feature", true);
            featureMenu.IsSelected = (selected, frame) =>
            {
                feedback.Clear();
                if (selected)
                {
                    feedback.FrontFaces.Add(feature);
                    selectedChildObjects.Clear();
                    selectedChildObjects.Add(Solid.MakeSolid(feature)); // we want a solid to be moved around, when the user starts moving this feature
                }
                else selectedChildObjects.Clear();
                feedback.Refresh();
                return true;
            };

            DirectMenuEntry copyFeature = new DirectMenuEntry("MenuId.Feature.CopyToClipboard");
            DirectMenuEntry positionFeature = new DirectMenuEntry("MenuId.Feature.Position");
            DirectMenuEntry nameFeature = new DirectMenuEntry("MenuId.Feature.Name");
            DirectMenuEntry removeFeature = new DirectMenuEntry("MenuId.Feature.Remove");
            DirectMenuEntry splitFeature = new DirectMenuEntry("MenuId.Feature.Split");
            featureMenu.Add(new IPropertyEntry[] { copyFeature, positionFeature, nameFeature, removeFeature, splitFeature });
            // a selected axis of the feature is the preset reference on the moved part
            Line movingAxis = axisLines?.FirstOrDefault(l => AxisBelongsTo(l, featureFaces));
            copyFeature.ExecuteMenu = (menuId) =>
            {
                Solid sldToCopy = Solid.MakeSolid(feature.Clone() as Shell);
                selectAction.Frame.UIService.SetClipboardData(new GeoObjectList(sldToCopy), true);
                Clear();
                return true;
            };
            copyFeature.IsSelected = (selected, frame) =>
            {
                feedback.Clear();
                feedback.FrontFaces.Add(feature);
                feedback.Refresh();
                return true;
            };
            positionFeature.ExecuteMenu = (frame) =>
            {
                PositionAction pa = new PositionAction(new FeaturePart(shell, featureFaces, feature, isGap), movingAxis);
                cadFrame.ControlCenter.ShowPropertyPage("Action");
                frame.SetAction(pa);
                Clear();
                return true;
            };
            positionFeature.IsSelected = (selected, frame) =>
            {
                feedback.Clear();
                feedback.FrontFaces.Add(feature);
                feedback.Refresh();
                return true;
            };
            nameFeature.ExecuteMenu = (frame) =>
            {
                string name = shell.GetNewFeatureName();
                shell.AddFeature(name, featureFaces);
                if (shell.Owner is Solid sld)
                {
                    selectAction.SetSelectedObject(sld);
                    IPropertyEntry toEdit = selectAction.Frame.ControlCenter.FindItem(name);
                    if (toEdit != null)
                    {

                        List<IPropertyEntry> parents = new List<IPropertyEntry>();
                        if (toEdit != null)
                        {
                            IPropertyEntry p = toEdit;
                            while ((p = p.Parent as IPropertyEntry) != null)
                            {
                                parents.Add(p);
                            }
                            IPropertyPage propertyPage = parents[parents.Count - 1].Parent as IPropertyPage;
                            if (propertyPage != null)
                            {
                                for (int k = parents.Count - 1; k >= 0; --k)
                                {
                                    propertyPage.OpenSubEntries(parents[k], true);
                                }
                                toEdit.StartEdit(false);
                            }
                        }
                    }
                }
                return true;
            };
            nameFeature.IsSelected = (selected, frame) =>
            {
                feedback.Clear();
                feedback.FrontFaces.Add(feature);
                feedback.Refresh();
                return true;
            };
            removeFeature.ExecuteMenu = (frame) =>
            {
                bool addRemoveOk = shell.AddAndRemoveFaces(connection, featureFaces);
                feedback.Clear();
                feedback.Refresh();
                Clear();
                return true;
            };
            splitFeature.ExecuteMenu = (frame) =>
            {
                feedback.Clear();
                feedback.Refresh();
                Solid solid = shell.Owner as Solid;
                Solid[] remaining = Solid.Subtract(solid, featureSolid);
                if (remaining != null && remaining.Length > 0)
                {
                    IGeoObjectOwner owner = solid.Owner;
                    owner.Remove(solid);
                    for (int i = 0; i < remaining.Length; ++i) owner.Add(remaining[i]);
                    owner.Add(featureSolid);
                    ComposeModellingEntries(new GeoObjectList(featureSolid), vw, null);
                }
                else
                {
                    Clear();
                }
                return true;
            };
            return featureMenu;
        }
        /// <summary>
        /// There is a face <paramref name="fc"/> pointed at by <paramref name="pa"/>. We try to find a loop of curves on faces
        /// passing through pa. This loop msut be perpendicular to all edges it crosses, so that it could have been used 
        /// in an extrusion operation to build all faces, which are touched by the loop curves. To each loop curve there is a face,
        /// on which this curve resides. There may be several (or none) loops and sets of faces as a result. For each result there 
        /// is also a plane, in which all loop curves reside and which is the plane at which the shell can be split to extent or shrink 
        /// the shape along the edges.
        /// </summary>
        /// <param name="fc"></param>
        /// <param name="pa"></param>
        /// <param name="loopCurves"></param>
        /// <param name="loopFaces"></param>
        /// <param name="loopEdges"></param>
        /// <param name="loopPlanes"></param>
        /// <returns></returns>
        private void FindExtrusionLoops(Face fc, Projection.PickArea pa, out List<ICurve[]> loopCurves, out List<Face[]> loopFaces,
            out List<Edge[]> loopEdges, out List<Plane> loopPlanes, out List<SimpleShape> loopShapes, out GeoPoint pointOnFace)
        {
            loopCurves = new List<ICurve[]>();
            loopFaces = new List<Face[]>();
            loopEdges = new List<Edge[]>();
            loopPlanes = new List<Plane>();
            loopShapes = new List<SimpleShape>();
            pointOnFace = GeoPoint.Invalid;
            List<Plane> planeCandidates = new List<Plane>();
            List<Edge> edgeCandidates = new List<Edge>();
            // find the point, which was hit by the mouse
            GeoPoint[] ips = fc.GetLineIntersection(pa.FrontCenter, pa.Direction);
            if (ips.Length > 0)
            {
                pointOnFace = ips.MinBy(p => (p | pa.FrontCenter)); // this is the point on the face, defined by the mouse position (and closest to the viewer)
                Shell shell = fc.Owner as Shell;
                // now find edges on the outline of the face, which are candidates for extrusion, i.e. are lines and the direction is a extrusion direction of the face
                List<GeoVector> directions = new List<GeoVector>();
                foreach (Edge edge in fc.OutlineEdges)
                {
                    if (edge.Curve3D is Line line && fc.Surface.IsExtruded(line.StartDirection))
                    {
                        if (!directions.Exists(d => Precision.SameDirection(d, line.StartDirection, false)))
                        {
                            directions.Add(line.StartDirection);
                        }
                    }
                }
                // we create an octtree of the edges of the shell to have fast acces to the edges from a point
                BoundingCube ext = shell.GetExtent(0.0); // for symmetric objects this sometimes leads to problems, because we later try to find edges from a point
                OctTree<EdgeInOctTree> edgeOctTree = new OctTree<EdgeInOctTree>(ext, Precision.eps);
                edgeOctTree.AddMany(shell.Edges.Select(e => new EdgeInOctTree(e)));

                for (int i = 0; i < Math.Min(directions.Count, 10); i++) // all possible extrusion directions found for the face fc
                {
                    Plane plane = new Plane(pointOnFace, directions[i]); // the plane perpendicular to the possible extrusion direction
                    PlaneSurface planeSurface = new PlaneSurface(plane); // the same plane as a surface
                    ICurve[] intCrvs = shell.GetPlaneIntersection(planeSurface); // it would be better, if GetPlaneIntersection could return the faces and edges, which are intersected
                    ICurve2D[] intCrvs2D = new ICurve2D[intCrvs.Length];
                    for (int j = 0; j < intCrvs.Length; j++)
                    {
                        intCrvs2D[j] = planeSurface.GetProjectedCurve(intCrvs[j], 0.0);
                    }
                    CompoundShape cs = CompoundShape.CreateFromList(intCrvs2D, Precision.eps);
                    if (cs == null) continue;
                    for (int j = 0; j < cs.SimpleShapes.Length; ++j)
                    {
                        Border.Position pos = cs.SimpleShapes[j].GetPosition(GeoPoint2D.Origin, Precision.eps);
                        bool validShape = true;
                        if (pos == Border.Position.OnCurve)
                        {   // There must be a SimpleShape which passes through (0,0), since the plane's location is on the face
                            // The point (0,0) might also reside on a hole, which is no problem.
                            List<ICurve> crvs = new List<ICurve>();
                            List<Edge> edges = new List<Edge>();
                            foreach (ICurve2D curve2D in cs.SimpleShapes[j].Segments)
                            {
                                crvs.Add(planeSurface.Make3dCurve(curve2D));
                                GeoPoint pointOnEdge = planeSurface.PointAt(curve2D.EndPoint);
                                EdgeInOctTree[] eo = edgeOctTree.GetObjectsFromBox(new BoundingCube(pointOnEdge, ext.Size / 1000)); // search from point failed sometimes
                                Edge edgeFound = null;
                                foreach (Edge edg in eo.Select(e => e.Edge))
                                {
                                    if (edg.Curve3D is Line line)
                                    {
                                        if ((line as ICurve).DistanceTo(planeSurface.PointAt(curve2D.EndPoint)) < Precision.eps &&
                                            Precision.SameDirection(line.StartDirection, directions[i], false))
                                        {
                                            edgeFound = edg;
                                            break;
                                        }
                                    }
                                }
                                if (edgeFound != null) { edges.Add(edgeFound); }
                                else
                                {
                                    validShape = false;
                                    break;
                                }
                            }
                            if (validShape)
                            {   // all vertices of the simpleshape have a corresponding edge
                                HashSet<Face> hFaces = new HashSet<Face>();
                                foreach (Edge edg in edges)
                                {
                                    hFaces.Add(edg.PrimaryFace);
                                    hFaces.Add(edg.SecondaryFace);
                                }
                                loopCurves.Add(crvs.ToArray());
                                loopFaces.Add(hFaces.ToArray());
                                loopEdges.Add(edges.ToArray());
                                loopPlanes.Add(plane);
                                loopShapes.Add(cs.SimpleShapes[j]);
                            }
                        }
                        else
                        {
                            validShape = false;
                        }
                    }
                }
            }
        }
        private bool CanMakePath(List<ICurve> curves)
        {
            List<GeoPoint> points = new List<GeoPoint>();
            for (int i = 0; i < curves.Count; i++)
            {
                if (!curves[i].IsClosed)
                {
                    for (int j = 0; j < points.Count; j++)
                    {
                        if (Precision.IsEqual(curves[i].StartPoint, points[j])) return true;
                        if (Precision.IsEqual(curves[i].EndPoint, points[j])) return true;
                    }
                    points.Add(curves[i].StartPoint);
                    points.Add(curves[i].EndPoint);
                }
            }
            return false;
        }
        internal void OnProjectionChanged()
        {
            IPropertyEntry selection = propertyPage?.GetCurrentSelection();
            if (selection != null)
            {
                selection.Selected(selection); // to regenerate the feedback display
                                               // and by passing selected as "previousSelected" parameter, they can only regenerate projection dependant feedback 
            }
        }

        private List<IPropertyEntry> GetSurfaceSpecificSubmenus(Face face, IView vw, GeoPoint touchingPoint)
        {
            Shell shell = face.Owner as Shell;
            List<IPropertyEntry> res = new List<IPropertyEntry>();
            // if (shell == null) return res;
            if (face.IsFillet())
            {
                // handling of a fillet: change radius or remove fillet, composed to a group
                HashSet<Face> connectedFillets = new HashSet<Face>();
                CollectConnectedFillets(face, connectedFillets);
                SelectEntry fch = new SelectEntry("MenuId.Fillet", true);
                fch.IsSelected = (selected, frame) =>
                {
                    feedback.Clear();
                    if (selected) feedback.FrontFaces.AddRange(connectedFillets.ToArray());
                    vw.Invalidate(PaintBuffer.DrawingAspect.Select, vw.DisplayRectangle);
                    return true;
                };
                DirectMenuEntry fr = new DirectMenuEntry("MenuId.Fillet.ChangeRadius");
                fr.ExecuteMenu = (frame) =>
                {
                    ParametricsRadiusAction pr = new ParametricsRadiusAction(connectedFillets.ToArray(), selectAction.Frame, true, touchingPoint);
                    cadFrame.ControlCenter.ShowPropertyPage("Action");
                    frame.SetAction(pr);
                    return true;
                };
                fr.IsSelected = (selected, frame) =>
                {
                    feedback.Clear();
                    if (selected) feedback.FrontFaces.AddRange(connectedFillets.ToArray());
                    vw.Invalidate(PaintBuffer.DrawingAspect.Select, vw.DisplayRectangle);
                    return true;
                };
                DirectMenuEntry fd = new DirectMenuEntry("MenuId.Fillet.Remove");
                fd.ExecuteMenu = (frame) =>
                {
                    Face[] involvedFaces = connectedFillets.ToArray();
                    Shell orgShell = involvedFaces[0].Owner as Shell;
                    if (orgShell != null)
                    {
                        RemoveFillet rf = new RemoveFillet(involvedFaces[0].Owner as Shell, new HashSet<Face>(involvedFaces));
                        Shell sh = rf.Result();
                        if (sh != null)
                        {
                            using (selectAction.Frame.Project.Undo.UndoFrame)
                            {
                                sh.CopyAttributes(orgShell);
                                IGeoObjectOwner owner = orgShell.Owner;
                                owner.Remove(orgShell);
                                owner.Add(sh);
                            }
                        }
                    }
                    return true;
                };
                fd.IsSelected = (selected, frame) =>
                {
                    feedback.Clear();
                    if (selected) feedback.FrontFaces.AddRange(connectedFillets.ToArray());
                    vw.Invalidate(PaintBuffer.DrawingAspect.Select, vw.DisplayRectangle);
                    return true;
                };
                fch.Add(new IPropertyEntry[] { fr, fd });
                res.Add(fch);
            }
            IEnumerable<Face> connected = face.GetSameSurfaceConnected();
            if (shell != null)
            {
                List<Face> lconnected = new List<Face>(connected);
                lconnected.Add(face);
                BoundingCube ext = BoundingCube.EmptyBoundingCube;
                foreach (Face fc in connected)
                {
                    ext.MinMax(fc.GetExtent(0.0));
                }
                // maybe a full sphere, cone, cylinder or torus:
                // except for the sphere: position axis
                // except for the cone: change radius or diameter
                // for the cone: smaller and larger diameter
                // for cone and cylinder: total length
                if (face.Surface is CylindricalSurface || face.Surface is CylindricalSurfaceNP || face.Surface is ToroidalSurface)
                {
                    DirectMenuEntry mh = new DirectMenuEntry("MenuId.FeatureDiameter");
                    mh.ExecuteMenu = (frame) =>
                    {
                        ParametricsRadiusAction pr = new ParametricsRadiusAction(lconnected.ToArray(), selectAction.Frame, false, touchingPoint);
                        cadFrame.ControlCenter.ShowPropertyPage("Action");
                        frame.SetAction(pr);
                        return true;
                    };
                    mh.IsSelected = (selected, frame) =>
                    {
                        feedback.Clear();
                        if (selected)
                        {
                            feedback.ShadowFaces.AddRange(lconnected.ToArray());
                            GeoObjectList arrow = FeedbackArrow.MakeLengthArrow(shell, lconnected.First(), lconnected.Last(), null, GeoVector.NullVector, touchingPoint, vw, FeedbackArrow.ArrowFlags.firstRed | FeedbackArrow.ArrowFlags.secondRed);
                            feedback.Arrows.AddRange(arrow);
                        }
                        feedback.Refresh();
                        return true;
                    };
                    res.Add(mh);
                }
                if (face.Surface is CylindricalSurface || face.Surface is CylindricalSurfaceNP || face.Surface is ConicalSurface)
                {
                    Line axis = null;

                    // the axis of the shell (see Shell.FeatureAxis) which contains this face
                    axis = shell.FeatureAxis.OfType<Line>().FirstOrDefault(l => l.UserData.GetData("CADability.AxisOf") is Face[] af && af.Contains(face));
                    if (axis == null)
                    {
                        if (face.Surface is ICylinder cyl) axis = cyl.Axis.Clip(ext);
                        if (face.Surface is ConicalSurface cone) axis = cone.AxisLine(face.Domain.Bottom, face.Domain.Top);
                        axis?.UserData.Add("CADability.AxisOf", lconnected.ToArray());
                    }
                    DirectMenuEntry mh = new DirectMenuEntry("MenuId.AxisPosition");
                    mh.ExecuteMenu = (frame) =>
                    {   // position the feature made by the faces of this axis, the axis is the reference on the moved part
                        Face[] axisFaces = axis.UserData.GetData("CADability.AxisOf") as Face[];
                        FeaturePart part = null;
                        try
                        {
                            if (shell.FeatureFromFaces(axisFaces, out IEnumerable<Face> featureFaces, out List<Face> connection, out bool isGap)
                                && AxisBelongsTo(axis, featureFaces))
                            {
                                part = FeaturePart.FromFaces(featureFaces, connection, isGap);
                            }
                        }
                        catch (Exception) { }
                        if (part == null)
                        {
                            cadFrame.UIService.ShowMessageBox(StringTable.GetString("Position.NoFeature"), StringTable.GetString("Constr.Position"), MessageBoxButtons.OK);
                            return true;
                        }
                        PositionAction pa = new PositionAction(part, axis);
                        cadFrame.ControlCenter.ShowPropertyPage("Action");
                        frame.SetAction(pa);
                        return true;
                    };
                    mh.IsSelected = (selected, frame) =>
                    {
                        feedback.Clear();
                        if (selected)
                        {
                            feedback.FrontFaces.AddRange(lconnected.ToArray());
                            feedback.Arrows.Add(Helper.ThickLines(axis));
                        }
                        feedback.Refresh();
                        return true;
                    };
                    if (axis != null) res.Add(mh);
                }
            }
            if (face.Surface is PlaneSurface pls)
            {
                // set this planar face as drawing plane
                DirectMenuEntry dp = new DirectMenuEntry("MenuId.SetDrawingPlane");
                dp.ExecuteMenu = (frame) =>
                {
                    Plane drawingPlane = pls.Plane;
                    GeoPoint2D loc = pls.PositionOf(pls.Plane.Location);
                    if (!face.Contains(ref loc, true))
                    {
                        drawingPlane.Location = pls.PointAt(pls.PositionOf(touchingPoint));
                    }
                    vw.Projection.DrawingPlane = drawingPlane;
                    vw.Invalidate(PaintBuffer.DrawingAspect.Background, vw.DisplayRectangle);
                    return true;
                };
                dp.IsSelected = (selected, frame) =>
                    {
                        feedback.Clear();
                        if (selected) feedback.FrontFaces.Add(face);
                        feedback.Refresh();
                        return true;
                    };
                res.Add(dp);
                if (shell != null)
                {
                    // try to find parallel outline edges to modify the distance
                    Edge[] outline = face.OutlineEdges;
                    for (int j = 0; j < outline.Length - 1; j++)
                    {
                        for (int k = j + 1; k < outline.Length; k++)
                        {
                            if (outline[j].Curve3D is Line l1 && outline[k].Curve3D is Line l2)
                            {
                                if (Precision.SameDirection(l1.StartDirection, l2.StartDirection, false))
                                {
                                    // two parallel outline lines, we could parametrize the distance
                                    Edge o1 = outline[j]; // capture the two edges
                                    Edge o2 = outline[k];
                                    DistanceResult distanceResult = DistanceCalculator.Calculate(l1, l2, pls.Normal ^ l1.StartDirection, touchingPoint);
                                    GeoPoint p1 = distanceResult.StartPoint, p2 = distanceResult.EndPoint;
                                    if (distanceResult.IsValid && (p1 | p2) > Precision.eps)
                                    {
                                        DirectMenuEntry mh = new DirectMenuEntry("MenuId.EdgeDistance");
                                        mh.ExecuteMenu = (frame) =>
                                        {
                                            ParametricsDistanceAction pd = new ParametricsDistanceAction(new Face[] { o2.OtherFace(face) }, new Face[] { o1.OtherFace(face) }, p2, p1, touchingPoint, cadFrame);
                                            cadFrame.ControlCenter.ShowPropertyPage("Action");
                                            cadFrame.SetAction(pd);
                                            return true;
                                        };
                                        mh.IsSelected = (selected, frame) =>
                                        {
                                            feedback.Clear();
                                            if (selected)
                                            {
                                                GeoObjectList fb = FeedbackArrow.MakeLengthArrow(shell, o1.Curve3D, o2.Curve3D, face, pls.Normal ^ l1.StartDirection, touchingPoint, vw, FeedbackArrow.ArrowFlags.secondRed);
                                                feedback.Arrows.AddRange(fb);
                                                feedback.FrontFaces.Add(o1.OtherFace(face));
                                                feedback.BackFaces.Add(o2.OtherFace(face));
                                            }
                                            feedback.Refresh();
                                            return true;
                                        };
                                        res.Add(mh);
                                        if (res.Count > 10) break;
                                    }
                                }
                            }
                        }
                    }
                }
                // still plane surface: Extrude this face
                // we also could extrude non planar faces, but this is more complex
                DirectMenuEntry extrudeFace = new DirectMenuEntry("MenuId.ExtrudeFace");
                extrudeFace.ExecuteMenu = (frame) =>
                {
                    cadFrame.ControlCenter.ShowPropertyPage("Action");
                    cadFrame.SetAction(new ExtrudeFacesAction([face]));
                    return true;
                };
                extrudeFace.IsSelected = (selected, frame) =>
                {
                    feedback.Clear();
                    if (selected)
                    {
                        feedback.ShadowFaces.Add(face);
                    }
                    feedback.Refresh();
                    return true;
                };
                res.Add(extrudeFace);
                DirectMenuEntry rotateFace = new DirectMenuEntry("MenuId.Constr.Solid.FaceRotate"); // too bad, no icon yet, would be 160
                rotateFace.ExecuteMenu = (frame) =>
                {
                    cadFrame.ControlCenter.ShowPropertyPage("Action");
                    frame.SetAction(new RotateFacesAction([face]));
                    return true;
                };
                rotateFace.IsSelected = (selected, frame) =>
                {
                    feedback.Clear();
                    if (selected)
                    {
                        feedback.ShadowFaces.Add(face);
                    }
                    feedback.Refresh();
                    return true;
                };
                res.Add(rotateFace);


            }
            // why does the face have to be planar in order to extrude it?
            // for the helical extrusion, we can ectrude all kind of faces
            DirectMenuEntry helixExtrudeFace = new DirectMenuEntry("MenuId.HelicalExtrude");
            helixExtrudeFace.ExecuteMenu = (frame) =>
            {
                cadFrame.ControlCenter.ShowPropertyPage("Action");
                cadFrame.SetAction(new HelicalExtrudeAction(face));
                return true;
            };
            helixExtrudeFace.IsSelected = (selected, frame) =>
            {
                feedback.Clear();
                if (selected)
                {
                    feedback.ShadowFaces.Add(face);
                }
                feedback.Refresh();
                return true;
            };
            res.Add(helixExtrudeFace);

            if (res.Count > 6)
            {
                List<IPropertyEntry> lm = new List<IPropertyEntry>();
                for (int i = 4; i < res.Count; i++)
                {
                    lm.Add(res[i]);
                }
                res.RemoveRange(4, lm.Count);
                SimplePropertyGroup subMenu = new SimplePropertyGroup("MenuId.More");
                subMenu.Add(lm.ToArray());
                res.Add(subMenu);
            }
            return res;
        }
        private void CollectConnectedFillets(Face face, HashSet<Face> connectedFillets)
        {
            if (!connectedFillets.Contains(face))
            {
                connectedFillets.Add(face);
                if (face.Surface is ISurfaceOfArcExtrusion extrusion)
                {
                    foreach (Edge edge in face.OutlineEdges)
                    {
                        Face otherFace = edge.OtherFace(face);
                        if (otherFace.IsFillet() && otherFace.Surface is ISurfaceOfArcExtrusion otherExtrusion && Precision.IsEqual(extrusion.Radius, otherExtrusion.Radius))
                        {
                            // if (edge.Curve2D(face).DirectionAt(0.5).IsMoreHorizontal == extrusion.ExtrusionDirectionIsV && otherFace.Surface is ISurfaceOfArcExtrusion arcExtrusion)
                            {
                                CollectConnectedFillets(otherFace, connectedFillets);
                            }
                        }
                        else if (otherFace.Surface is SphericalSurface ss && Precision.IsEqual(ss.RadiusX, extrusion.Radius))
                        {
                            CollectConnectedFillets(otherFace, connectedFillets);
                        }
                    }
                }
                else if (face.Surface is SphericalSurface ss)
                {   // at a sphere a fillet might branch out
                    foreach (Edge edge in face.OutlineEdges)
                    {
                        Face otherFace = edge.OtherFace(face);
                        if (edge.IsTangentialEdge() && otherFace.IsFillet() && otherFace.Surface is ISurfaceOfArcExtrusion otherExtrusion && Precision.IsEqual(ss.RadiusX, otherExtrusion.Radius))
                        {
                            CollectConnectedFillets(otherFace, connectedFillets);
                        }

                    }
                }
            }
        }
        /// <summary>
        /// Handle keystrokes forwarded from propertyPage
        /// </summary>
        /// <param name="keyEventArgs"></param>
        private void OnPreProcessKeyDown(KeyEventArgs keyEventArgs)
        {
            if (propertyPage.GetCurrentSelection() is IHandleKey handleKey)
            {   // the selected item has priority to handle the keystroke
                if (handleKey.HandleKeyCommand(keyEventArgs)) keyEventArgs.SuppressKeyPress = true;
            }
            if (!keyEventArgs.SuppressKeyPress)
            {
                ProcessShortcut(this, keyEventArgs);
            }
        }

        private bool ProcessShortcut(IPropertyEntry propertyEntry, KeyEventArgs keyEventArgs)
        {
            if (propertyEntry is IHandleKey handleKey)
            {
                if (handleKey.HandleKeyCommand(keyEventArgs))
                {
                    keyEventArgs.Handled = true; // what about SuppressKeyPress?
                    return true;
                }
            }
            if (propertyEntry.Flags.HasFlag(PropertyEntryType.HasSubEntries) && propertyEntry.IsOpen)
            {
                for (int i = 0; i < propertyEntry.SubItems.Length; i++)
                {
                    if (ProcessShortcut(propertyEntry.SubItems[i], keyEventArgs)) return true;
                }
            }
            return false;
        }

        public bool OnCommand(string MenuId)
        {
            if ((cadFrame.UIService.ModifierKeys & Keys.Control) == Keys.Control)
            {
                Settings.GlobalSettings.SetValue("Action.RepeatConstruct", true);
            }
            else
            {
                Settings.GlobalSettings.SetValue("Action.RepeatConstruct", false);
            }

            if (MenuId.StartsWith(TemplateCommandPrefix) && mcpServer.templates.ContainsKey(MenuId.Substring(TemplateCommandPrefix.Length)))
            {   // a button of the "Templates" toolbar
                cadFrame.ControlCenter.ShowPropertyPage("Action");
                cadFrame.SetAction(new RpcTemplateAction(mcpServer, MenuId.Substring(TemplateCommandPrefix.Length)));
                return true;
            }
            switch (MenuId)
            {
                case "MenuId.Edit.Copy":
                    {
                        GeoObjectList toCopy;
                        if (selectedChildObjects != null && selectedChildObjects.Count > 0) toCopy = new GeoObjectList(selectedChildObjects);
                        else toCopy = new GeoObjectList(selectedObjects);
                        cadFrame.UIService.SetClipboardData(toCopy, true);
                    }
                    return true;
                case "MenuId.Edit.Paste":
                    Clear();
                    object data = Frame.UIService.GetClipboardData(typeof(GeoObjectList));
                    if (data is GeoObjectList l)
                    {
                        if (l != null && l.Count > 0)
                            using (Frame.Project.Undo.UndoFrame)
                            {
                                foreach (IGeoObject go in l)
                                {
                                    if (go.Style != null && go.Style.Name == "CADability.EdgeStyle")
                                    {
                                        go.Style = Frame.Project.StyleList.Current;
                                    }
                                    AttributeListContainer.UpdateObjectAttrinutes(Frame.Project, go);
                                    go.UpdateAttributes(Frame.Project);
                                    Frame.ActiveView.Model.Add(go);
                                }
                            }
                        if (l != null) ComposeModellingEntries(l, cadFrame.ActiveView, null);
                    }
                    else
                    {
                        data = Frame.UIService.GetClipboardData(typeof(string));
                        // check for RPC code
                        if (data is string jsonrpc && jsonrpc.Contains("\"params\"") && jsonrpc.Contains("{") && jsonrpc.Contains("}")
                            && jsonrpc.Contains("\"jsonrpc\"") && jsonrpc.Contains("\"id\"") && jsonrpc.Contains("\"method\""))
                        {   // this is a strong indicator of a rpc code in the clipboard
                            if (Frame.UIService.ShowMessageBox(StringTable.GetString("RpcCode.Execute"), "ShapeIt", MessageBoxButtons.YesNo) == DialogResult.Yes)
                            {
                                mcpServer.ProcessText(jsonrpc);
                            }
                        }
                    }
                    return true;
                case "MenuId.ShowHidden":
                    {
                        Model m = Frame.Project.GetActiveModel();
                        foreach (IGeoObject go in m.AllObjects)
                        {
                            if (go.UserData.ContainsData("CADability.OriginalLayer"))
                            {
                                Layer? layer = go.UserData.GetData("CADability.OriginalLayer") as Layer;
                                if (layer != null) go.Layer = layer;
                            }
                        }
                        // if (cadFrame.ActiveView is ModelView mv) mv.SetLayerVisibility(layer, true);
                    }
                    return true;
                case "MenuId.Object.Move":
                    cadFrame.ControlCenter.ShowPropertyPage("Action"); // to show the actions input fields, before setting the action, because else the focus gets lost
                    Frame.SetAction(new MoveObjects(new GeoObjectList(selectedObjects)));
                    Clear();
                    return true;
                case "MenuId.Object.Rotate":
                    cadFrame.ControlCenter.ShowPropertyPage("Action");
                    Frame.SetAction(new RotateObjectsAction(new GeoObjectList(selectedObjects)));
                    Clear();
                    return true;
                case "MenuId.Object.Scale":
                    cadFrame.ControlCenter.ShowPropertyPage("Action");
                    Frame.SetAction(new ScaleObjects(new GeoObjectList(selectedObjects)));
                    Clear();
                    return true;
                case "MenuId.Object.Reflect":
                    cadFrame.ControlCenter.ShowPropertyPage("Action");
                    Frame.SetAction(new ReflectObjectsAction(new GeoObjectList(selectedObjects)));
                    Clear();
                    return true;
                case "MenuId.Copy.Matrix":
                    cadFrame.ControlCenter.ShowPropertyPage("Action");
                    Frame.SetAction(new CopyMatrixObjects(new GeoObjectList(selectedObjects)));
                    Clear();
                    return true;
                case "MenuId.Copy.Circular":
                    cadFrame.ControlCenter.ShowPropertyPage("Action");
                    Frame.SetAction(new CopyCircularObjects(new GeoObjectList(selectedObjects)));
                    Clear();
                    return true;
                case "MenuId.Align.Left":
                    PositionObjects.AlignLeft(new GeoObjectList(selectedObjects), Frame.ActiveView.Projection, Frame.Project);
                    return true;
                case "MenuId.Align.Hcenter":
                    PositionObjects.AlignHcenter(new GeoObjectList(selectedObjects), Frame.ActiveView.Projection, Frame.Project);
                    return true;
                case "MenuId.Align.Right":
                    PositionObjects.AlignRight(new GeoObjectList(selectedObjects), Frame.ActiveView.Projection, Frame.Project);
                    return true;
                case "MenuId.Align.Top":
                    PositionObjects.AlignTop(new GeoObjectList(selectedObjects), Frame.ActiveView.Projection, Frame.Project);
                    return true;
                case "MenuId.Align.Vcenter":
                    PositionObjects.AlignVcenter(new GeoObjectList(selectedObjects), Frame.ActiveView.Projection, Frame.Project);
                    return true;
                case "MenuId.Align.Center":
                    PositionObjects.AlignCenter(new GeoObjectList(selectedObjects), Frame.ActiveView.Projection, Frame.Project);
                    return true;
                case "MenuId.Align.Bottom":
                    PositionObjects.AlignBottom(new GeoObjectList(selectedObjects), Frame.ActiveView.Projection, Frame.Project);
                    return true;
                case "MenuId.Space.Down":
                    PositionObjects.SpaceDown(new GeoObjectList(selectedObjects), Frame.ActiveView.Projection, Frame.Project);
                    return true;
                case "MenuId.Space.Across":
                    PositionObjects.SpaceAcross(new GeoObjectList(selectedObjects), Frame.ActiveView.Projection, Frame.Project);
                    return true;
                case "MenuId.Same.Width":
                    PositionObjects.SameWidth(new GeoObjectList(selectedObjects), Frame.ActiveView.Projection, Frame.Project);
                    return true;
                case "MenuId.Same.Height":
                    PositionObjects.SameHeight(new GeoObjectList(selectedObjects), Frame.ActiveView.Projection, Frame.Project);
                    return true;
                case "MenuId.RPCDialog":
#if !AVALONIA
                    if (mcpServerForm == null || mcpServerForm.IsDisposed)
                    {
                        mcpServerForm = new MCPServerForm(mcpServer);
                        mcpServerForm.Text = $"MCP Server — localhost:{mcpHttpServer?.Port ?? 0}";
                        mcpServerForm.FormClosed += (_, __) => mcpServerForm = null;
                        mcpServerForm.Show();
                    }
                    else
                    {
                        mcpServerForm.Show();
                        mcpServerForm.Activate();
                    }
#else
                    if (mcpServerWindow == null)
                    {
                        mcpServerWindow = new MCPServerWindow(mcpServer);
                        mcpServerWindow.Title = $"MCP Server — localhost:{mcpHttpServer?.Port ?? 0}";
                        mcpServerWindow.Closed += (_, __) => mcpServerWindow = null;
                        mcpServerWindow.Show();
                    }
                    else
                    {
                        mcpServerWindow.Show();
                        mcpServerWindow.Activate();
                    }
#endif
                    return true;
                case "MenuId.RPCTemplate":
                    Clear();
                    SetRpcTemplateEntries();
                    return true;
                default: return false;
            }
        }

        /// <summary>Prefix of the menu ids of the templates: "RpcTemplate.Run.&lt;template name&gt;" starts the template.</summary>
        internal const string TemplateCommandPrefix = "RpcTemplate.Run.";

        /// <summary>The menu id that starts a template, e.g. from the "Templates" toolbar.</summary>
        public static string TemplateMenuId(string templateName) => TemplateCommandPrefix + templateName;

        /// <summary>
        /// Raised when templates were added or replaced: the front ends set the buttons of their "Templates" toolbar
        /// to <see cref="TemplateToolbarIds"/>.
        /// </summary>
        public event System.Action? TemplatesChanged;

        // the template files read so far, in this order (startup and "Load templates"): they group the templates
        private readonly List<TemplateFile> templateFiles = new List<TemplateFile>();
        // the drop-down menus of the groups currently in the menu resource
        private readonly HashSet<string> templateGroupPopups = new HashSet<string>();
        private string[] templateToolbarIds = Array.Empty<string>();
        // the templates as they were read from a file: one that is not here, or was replaced by a recording of the
        // same name, was recorded in this session and is what "Save templates" writes
        private readonly Dictionary<string, List<JsonElement>> loadedTemplates = new Dictionary<string, List<JsonElement>>();

        private void RememberLoaded(IEnumerable<string> names)
        {
            foreach (string name in names)
            {
                if (mcpServer.templates.TryGetValue(name, out List<JsonElement>? items)) loadedTemplates[name] = items;
            }
        }

        /// <summary>The templates recorded in this session, i.e. not as they were read from a template file.</summary>
        private List<KeyValuePair<string, List<JsonElement>>> SessionTemplates()
            => mcpServer.templates.Where(t => !loadedTemplates.TryGetValue(t.Key, out List<JsonElement>? loaded) || !ReferenceEquals(loaded, t.Value)).ToList();

        /// <summary>
        /// The buttons of the "Templates" toolbar, ordered by label: the menu id of a template, or of the drop-down
        /// button of a file with several templates (see <see cref="TemplateLibrary.ToolbarEntries"/>).
        /// </summary>
        public string[] TemplateToolbarIds() => templateToolbarIds;

        /// <summary>
        /// Makes the templates known as commands: their icon (the template's own or a generic one) for toolbar and
        /// template list, their label and description for tooltips. Files with several templates become drop-down
        /// menus. Then the front ends rebuild the toolbar.
        /// </summary>
        private void RefreshTemplateCommands()
        {
            foreach (string name in mcpServer.templates.Keys)
            {
                string menuId = TemplateMenuId(name);
                SvgIconRegistry.Set(menuId, mcpServer.GetTemplateIcon(name) ?? TemplateIcon.Generic);
                StringTable.AddString(StringTable.ActiveLanguage, menuId, StringTable.Category.label, mcpServer.GetTemplateLabel(name) ?? name);
                string? description = mcpServer.GetTemplateDescription(name);
                if (description != null) StringTable.AddString(StringTable.ActiveLanguage, menuId, StringTable.Category.info, description);
            }
            string language = TemplateTranslations.CurrentLanguage;
            List<TemplateToolbarEntry> entries = TemplateLibrary.ToolbarEntries(mcpServer.templates.Keys, templateFiles,
                name => mcpServer.GetTemplateLabel(name) ?? name, file => mcpServer.templateTranslations.FileLabel(file.Id, language) ?? file.Label);
            HashSet<string> popups = new HashSet<string>();
            foreach (TemplateToolbarEntry entry in entries)
            {
                if (entry.GroupId == null) continue;
                popups.Add(entry.GroupId);
                MenuResource.SetDynamicPopup(entry.GroupId, entry.Templates.Select(TemplateMenuId).ToArray());
                // the drop-down button shows the file's icon until a template was chosen, then that template's
                SvgIconRegistry.Set(entry.GroupId, entry.GroupIcon ?? mcpServer.GetTemplateIcon(entry.Templates[0]) ?? TemplateIcon.Generic);
                StringTable.AddString(StringTable.ActiveLanguage, entry.GroupId, StringTable.Category.label, entry.Label);
            }
            foreach (string gone in templateGroupPopups.Where(id => !popups.Contains(id)).ToList()) MenuResource.SetDynamicPopup(gone, Array.Empty<string>());
            templateGroupPopups.Clear();
            templateGroupPopups.UnionWith(popups);
            templateToolbarIds = entries.Select(e => e.GroupId ?? TemplateMenuId(e.Templates[0])).ToArray();
            TemplatesChanged?.Invoke();
        }

        private void SetRpcTemplateEntries()
        {
            subEntries.Clear(); // build a new list of modelling properties
            activeHotspots.Clear(); // something in the selection of objects has changed. Remove all hotspots
            feedback.hotSpots.Clear();
            feedback.Refresh();

            DirectMenuEntry loadTemplatesFromFile = new DirectMenuEntry("RpcTemplate.LoadFromFile");
            loadTemplatesFromFile.ExecuteMenu = (frame) =>
            {
                int filterIndex = 1;
                if (frame.UIService.ShowOpenFileDlg("Templates", StringTable.GetString("MCPServer.OpenTemplateFile"), StringTable.GetString("MCPServer.Template.Filter"), ref filterIndex, out string fileName) == DialogResult.OK)
                {
                    try
                    {
                        TemplateFile read = TemplateLibrary.ReadFile(fileName, mcpServer.templates, mcpServer.templateTranslations);
                        templateFiles.Add(read);
                        RememberLoaded(read.Names);
                    }
                    catch (Exception ex)
                    {
                        frame.UIService.ShowMessageBox(fileName + ": " + ex.Message, StringTable.GetString("RpcTemplate.LoadProblems"), MessageBoxButtons.OK);
                        return true;
                    }
                    mcpServer.OnTemplatesChanged(); // icons, toolbar
                    SetRpcTemplateEntries(); // to refresh with new templates in the list
                }
                return true;
            };
            loadTemplatesFromFile.IsSelected = (selected, frame) =>
            {
                return true;
            };
            subEntries.Add(loadTemplatesFromFile);

            if (mcpServer.templates.Count > 0)
            {
                DirectMenuEntry SaveTemplatesToFile = new DirectMenuEntry("RpcTemplate.SaveToFile");
                SaveTemplatesToFile.ExecuteMenu = (frame) =>
                {
                    // Only the templates recorded in this session: the loaded ones are in their files already, and
                    // writing them again would make the new file take them over from their groups at the next start.
                    List<KeyValuePair<string, List<JsonElement>>> toSave = SessionTemplates();
                    if (toSave.Count == 0)
                    {
                        frame.UIService.ShowMessageBox(StringTable.GetString("RpcTemplate.NothingToSave"), StringTable.GetString("RpcTemplate.SaveToFile"), MessageBoxButtons.OK);
                        return true;
                    }
                    int filterIndex = 1;
                    // proposed in the folder loaded at startup, so that what is saved there comes back next time,
                    // under a name not taken yet, so that an earlier file is not overwritten by accident
                    string fileName = IOPath.Combine(TemplateLibrary.UserDirectory, "Templates.json");
                    for (int n = 2; File.Exists(fileName); n++) fileName = IOPath.Combine(TemplateLibrary.UserDirectory, $"Templates {n}.json");
                    if (frame.UIService.ShowSaveFileDlg("Templates", StringTable.GetString("MCPServer.SaveTemplateFile"), StringTable.GetString("MCPServer.Template.Filter"), ref filterIndex, ref fileName) == DialogResult.OK)
                    {
                        using var fileStream = File.Create(fileName);
                        using var writer = new Utf8JsonWriter(fileStream, new JsonWriterOptions { Indented = true });

                        writer.WriteStartObject();
                        writer.WritePropertyName("templates");
                        writer.WriteStartArray();
                        foreach (var item in toSave)
                        {
                            writer.WriteStartObject();

                            writer.WriteString("name", item.Key);

                            writer.WritePropertyName("items");
                            writer.WriteStartArray();

                            for (int i = 0; i < item.Value.Count; i++)
                            {
                                item.Value[i].WriteTo(writer);
                            }

                            writer.WriteEndArray();
                            writer.WriteEndObject();
                        }
                        writer.WriteEndArray();
                        writer.WriteEndObject();
                        // from now on they come from this file, as they will after the next start
                        List<string> names = toSave.Select(t => t.Key).ToList();
                        templateFiles.Add(new TemplateFile(IOPath.GetFileNameWithoutExtension(fileName), IOPath.GetFileNameWithoutExtension(fileName), null, names));
                        RememberLoaded(names);
                        mcpServer.OnTemplatesChanged();
                    }
                    return true;
                }
            ;
                SaveTemplatesToFile.IsSelected = (selected, frame) =>
                {
                    return true;
                };
                subEntries.Add(SaveTemplatesToFile);

                SelectEntry templates = new SelectEntry("MenuId.RPCTemplate", true);
                subEntries.Add(templates);
                foreach (var item in mcpServer.templates)
                {
                    string? templateLabel = mcpServer.GetTemplateLabel(item.Key);
                    string? templateDescription = mcpServer.GetTemplateDescription(item.Key);
                    string resourceId;
                    if (templateDescription != null)
                        resourceId = "@" + templateLabel + "@" + templateDescription;
                    else resourceId = "@" + templateLabel;
                    if (templateLabel != null)
                    {
                        DirectMenuEntry templateMenu = new DirectMenuEntry(resourceId);
                        templateMenu.LabelText = templateLabel;
                        templateMenu.IconId = TemplateMenuId(item.Key);
                        templateMenu.ExecuteMenu = (frame) =>
                        {
                            cadFrame.ControlCenter.ShowPropertyPage("Action");
                            frame.SetAction(new RpcTemplateAction(mcpServer, item.Key));
                            return true;
                        };
                        templateMenu.IsSelected = (selected, frame) =>
                        {
                            return true;
                        };
                        templates.Add(templateMenu);
                    }
                }
                templates.IsOpen = true;
            }



            IPropertyPage pp = propertyPage;
            if (pp != null)
            {
                pp.Remove(this); // to reflect this newly composed entry
                pp.Add(this, true);
            }
            //if (action.GetID() != "SelectObjects") cadFrame.ControlCenter.ShowPropertyPage("Action");
        }

        public bool OnUpdateCommand(string MenuId, CommandState CommandState)
        {
            if (MenuId.StartsWith(TemplateCommandPrefix))
            {
                CommandState.Enabled = mcpServer.templates.ContainsKey(MenuId.Substring(TemplateCommandPrefix.Length));
                return true;
            }
            if (templateGroupPopups.Contains(MenuId))
            {   // the drop-down button of a template file
                CommandState.Enabled = true;
                return true;
            }
            switch (MenuId)
            {
                case "MenuId.Edit.Paste":
                    CommandState.Enabled = Frame.UIService.HasClipboardData(typeof(GeoObjectList));
                    return true;
                case "MenuId.Edit.Copy":
                case "MenuId.Object.Reflect":
                case "MenuId.Object.Scale":
                case "MenuId.Object.Rotate":
                case "MenuId.Object.Move":
                case "MenuId.Object.Delete":
                case "MenuId.Copy.Matrix":
                case "MenuId.Copy.Circular":
                    CommandState.Enabled = modelligIsActive && selectedObjects.Any();
                    return true;
                case "MenuId.Align.Hcenter":
                case "MenuId.Align.Vcenter":
                case "MenuId.Align.Center":
                    CommandState.Enabled = modelligIsActive && (selectedObjects.Count > 0);
                    return true;
                case "MenuId.Object.MakePath":
                case "MenuId.Align.Left":
                case "MenuId.Align.Right":
                case "MenuId.Align.Top":
                case "MenuId.Align.Bottom":
                case "MenuId.Same.Width":
                case "MenuId.Same.Height":
                case "MenuId.Save.Symbol":
                case "MenuId.SelectedObjects.ComposeAll":
                    CommandState.Enabled = modelligIsActive && (selectedObjects.Count > 1);
                    return true;
                case "MenuId.Space.Down":
                case "MenuId.Space.Across":
                    CommandState.Enabled = modelligIsActive && (selectedObjects.Count > 2);
                    return true;
                default: return false;
            }
        }

        public void OnSelected(MenuWithHandler selectedMenu, bool selected)
        {
            throw new NotImplementedException();
        }

        internal GeoObjectList SelectedObjects
        {
            get
            {
                return new GeoObjectList(selectedObjects);
            }
        }

    }
}
