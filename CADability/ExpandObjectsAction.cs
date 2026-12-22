using CADability.Curve2D;
using CADability.GeoObject;
using CADability.UserInterface;
using System;
using System.Collections.Generic;

namespace CADability.Actions
{
    internal class ExpandObjectsAction : ConstructAction
    {
        // The optional stop curve: if set, the picked curves are extended up to their intersection with this curve.
        // If null, each curve is extended up to the next curve in the model that lies in its extension.
        private ICurve stopCurve;
        private CurveInput stopObject; // the input field for stopCurve
        // The optional distance from the target curve: positive ends the curve beyond the target, negative before it,
        // measured perpendicular to the target (as the extend tool before 1.10 did).
        private LengthInput distanceInput;

        /// <summary>
        /// Creates the action, optionally with a preset <paramref name="stopCurve"/>.
        /// </summary>
        public ExpandObjectsAction(ICurve stopCurve = null)
        {
            this.stopCurve = stopCurve;
        }
        /// <summary>
        /// Constructor for the "autorepeat" mechanism (see <see cref="ActionStack"/>), which recreates the action by
        /// reflection and only accepts a parameterless constructor or one taking the same action type. A constructor
        /// with optional parameters does not qualify. Keeps the stop curve the user was working with, as the extend tool
        /// before 1.10 did; a stop curve which is no longer in a model is dropped. The distance is kept by its default.
        /// </summary>
        public ExpandObjectsAction(ExpandObjectsAction autorepeat)
        {
            if ((autorepeat.stopCurve as IGeoObject)?.Owner != null) stopCurve = autorepeat.stopCurve;
        }

        // Describes how a single curve has to be extended.
        internal class ExpandInfo
        {
            public ICurve curve;      // the curve to extend
            public bool lowerEnd;     // true: move the start point; false: move the end point
            public GeoPoint newPoint; // the new position of that end point
        }

        public override void OnSetAction()
        {
            base.ActiveObject = null;
            base.TitleId = "ToolsExpand";
            stopObject = new CurveInput("ToolsExpand.SourceObject");
            stopObject.Optional = true;
            stopObject.Decomposed = true;
            stopObject.MouseOverCurvesEvent += new CurveInput.MouseOverCurvesDelegate(MouseOverStopObject);
            stopObject.CurveSelectionChangedEvent += new CurveInput.CurveSelectionChangedDelegate(StopObjectChanged);
            CurveInput curveInput = new CurveInput("ToolsExpand.Object"); // the input field for the curves to be extended
            curveInput.ModifiableOnly = true;
            curveInput.HitCursor = CursorTable.GetCursor("Expand.cur");
            curveInput.MouseOverCurvesEvent += new CurveInput.MouseOverCurvesDelegate(MouseOverCurvesToExpand);
            curveInput.PreferPath = true; // prefer paths, i.e. extend a whole path instead of one of its sub curves
            distanceInput = new LengthInput("ToolsExpand.Distance");
            distanceInput.Optional = true;
            distanceInput.DefaultLength = ConstrDefaults.DefaultExpandDist;
            distanceInput.ForwardMouseInputTo = curveInput; // keep processing mouse input for the curve while the distance is shown
            base.SetInput(curveInput, stopObject, distanceInput);
            base.ShowActiveObject = false;
            base.OnSetAction();
            if (stopCurve != null)
            {
                stopObject.SetCurves([stopCurve], stopCurve); // show in the input field
            }
        }

        private bool MouseOverStopObject(CurveInput sender, ICurve[] curves, bool up)
        {
            if (up)
            {   // update the display in the stopObject input field; show all curves so the user can pick one
                if (curves.Length == 0) sender.SetCurves(curves, null);
                else sender.SetCurves(curves, curves[0]);
            }
            if (curves.Length > 0)
            {
                stopCurve = curves[0]; // simply use the first one
                return true;
            }
            else stopCurve = null;
            return false;
        }

        private void StopObjectChanged(CurveInput sender, ICurve selectedCurve)
        {   // the user chose a different stop curve
            stopCurve = selectedCurve;
        }

        private bool MouseOverCurvesToExpand(CurveInput sender, ICurve[] curves, bool up)
        {
            // Handle mouse over events for the curves to be extended. When several curves are under the cursor, all of
            // them are extended at once: the user has no influence on their order anyway, and if he wants to extend a
            // single object he can zoom in until only that object lies under the cursor.
            FeedBack.ClearSelected();
            List<ExpandInfo> expandInfos = new List<ExpandInfo>();
            foreach (ICurve curve in curves)
            {
                if (curve == stopCurve) continue; // never extend the stop curve itself
                ExpandInfo expandInfo = ComputeExpandInfo(curve);
                if (expandInfo != null) expandInfos.Add(expandInfo);
            }
            if (expandInfos.Count == 0) return false;
            if (up)
            {   // extend the curves in place
                using (base.Frame.Project.Undo.UndoFrame)
                {
                    foreach (ExpandInfo expandInfo in expandInfos)
                    {
                        if (expandInfo.lowerEnd) expandInfo.curve.StartPoint = expandInfo.newPoint;
                        else expandInfo.curve.EndPoint = expandInfo.newPoint;
                    }
                }
            }
            else
            {   // show the extended curves as a preview
                foreach (ExpandInfo expandInfo in expandInfos)
                {
                    FeedBack.AddSelected(GetPreview(expandInfo) as IGeoObject);
                }
            }
            return true;
            // when true is returned and up == true, this action terminates, because there are no more open (unfixed) inputs.
        }

        /// <summary>
        /// Returns a clone of the curve extended to its new end point (used for the feedback preview).
        /// </summary>
        private ICurve GetPreview(ExpandInfo expandInfo)
        {
            ICurve preview = expandInfo.curve.Clone();
            if (expandInfo.lowerEnd) preview.StartPoint = expandInfo.newPoint;
            else preview.EndPoint = expandInfo.newPoint;
            (preview as IGeoObject).CopyAttributes(expandInfo.curve as IGeoObject);
            return preview;
        }

        /// <summary>
        /// Determines how <paramref name="toExtend"/> has to be extended, based on the current cursor position and the
        /// intersections with the stop curve or with the nearby model curves. Returns null if the curve cannot be
        /// extended (closed curves and NURBS/BSplines are not extendable, or there is no intersection to extend to).
        /// </summary>
        private ExpandInfo ComputeExpandInfo(ICurve toExtend)
        {
            if (toExtend == null) return null;
            // The pick position decides which end is extended: the start ("lower") end when the first half is picked,
            // otherwise the end. It is evaluated in 2D, because in 3D the pick point may be far from the curve.
            ICurve2D curve2D = toExtend.GetProjectedCurve(CurrentMouseView.Projection.ProjectionPlane);
            if (curve2D == null) return null;
            GeoPoint2D pick2D = CurrentMouseView.Projection.ProjectUnscaled(base.CurrentMousePosition);
            bool lowerEnd = curve2D.PositionOf(pick2D) < 0.5;
            double distance = distanceInput != null ? distanceInput.Length : 0.0;
            ProjectedModel projectedModel = base.Frame.ActiveView.ProjectedModel;
            return ComputeExpandInfo(toExtend, lowerEnd, stopCurve, distance, (curve, mode) =>
            {
                double[] pars = projectedModel.GetIntersectionParameters(curve, mode, out ICurve[] targets);
                return (pars, targets);
            });
        }

        /// <summary>
        /// Determines how the start (<paramref name="lowerEnd"/>) or the end of <paramref name="toExtend"/> has to be moved.
        /// Without a <paramref name="distance"/> it is extended up to the next intersection on its extension: with the
        /// <paramref name="stopCurve"/>, or else with the curves which <paramref name="modelIntersections"/> finds. With a
        /// distance it ends that far beyond (positive) or before (negative) the target, measured perpendicular to the
        /// target in the common plane, and with a stop curve it may also be shortened back to it: then the intersection
        /// closest to the moved end counts, also inside the curve. Returns null if the curve cannot be extended (closed
        /// curves and BSplines) or there is nothing to extend to.
        /// </summary>
        internal static ExpandInfo ComputeExpandInfo(ICurve toExtend, bool lowerEnd, ICurve stopCurve, double distance,
            Func<ICurve, ProjectedModel.IntersectionMode, (double[] parameters, ICurve[] targets)> modelIntersections)
        {
            if (toExtend == null) return null;
            if (toExtend.IsClosed) return null;    // a closed curve cannot be extended
            if (toExtend is BSpline) return null;  // a NURBS curve cannot be sensibly extended

            double[] cutPlace;
            ICurve[] targets = null;
            if (stopCurve != null)
            {   // intersections with the explicitly chosen stop curve, including those on the extension of toExtend
                cutPlace = Curves.Intersect(toExtend, stopCurve, false);
            }
            else
            {   // intersections with all model curves that lie in the extension of the relevant end
                ProjectedModel.IntersectionMode mode = lowerEnd
                    ? ProjectedModel.IntersectionMode.StartExtension
                    : ProjectedModel.IntersectionMode.EndExtension;
                (cutPlace, targets) = modelIntersections(toExtend, mode);
            }

            // find the closest intersection beyond the relevant end: for the start end the largest parameter below 0,
            // for the end the smallest parameter above 1 (the curve's own end points are excluded); with a distance and a
            // stop curve the closest one to the moved end, also inside the curve
            const double eps = 1e-8;
            bool mayShorten = distance != 0.0 && stopCurve != null;
            double param = 0.0;
            int found = -1;
            for (int i = 0; i < cutPlace.Length; i++)
            {
                double c = cutPlace[i];
                bool candidate = mayShorten
                    ? (lowerEnd ? c < 1.0 - eps : c > eps)
                    : (lowerEnd ? c < -eps : c > 1.0 + eps);
                if (!candidate) continue;
                double end = lowerEnd ? 0.0 : 1.0;
                if (found < 0 || Math.Abs(c - end) < Math.Abs(param - end))
                {
                    param = c;
                    found = i;
                }
            }
            if (found < 0) return null;
            GeoPoint newPoint = toExtend.PointAt(param);
            if (distance != 0.0)
            {
                ICurve target = stopCurve ?? (targets != null && found < targets.Length ? targets[found] : null);
                if (target == null || !AtDistance(toExtend, lowerEnd, param, target, distance, out newPoint)) return null;
            }
            return new ExpandInfo() { curve = toExtend, lowerEnd = lowerEnd, newPoint = newPoint };
        }

        /// <summary>
        /// The point where <paramref name="curve"/>, with its start (<paramref name="lowerEnd"/>) or end moved to the
        /// parameter <paramref name="param"/> on <paramref name="target"/>, reaches the parallel of the target at the
        /// <paramref name="distance"/>: beyond the target for a positive distance, before it for a negative one. Computed
        /// in the common plane of the two curves.
        /// </summary>
        private static bool AtDistance(ICurve curve, bool lowerEnd, double param, ICurve target, double distance, out GeoPoint point)
        {
            point = GeoPoint.Origin;
            if (!Curves.GetCommonPlane(curve, target, out Plane pl)) return false;
            ICurve2D target2d = target.GetProjectedCurve(pl);
            ICurve2D curve2d = curve.GetProjectedCurve(pl);
            if (target2d == null || curve2d == null) return false;
            // the curve up to the target, directed towards it
            if (lowerEnd) curve2d.StartPoint = curve2d.PointAt(param);
            else curve2d.EndPoint = curve2d.PointAt(param);
            if (lowerEnd) curve2d.Reverse();
            double d = Math.Abs(distance);
            double best = distance > 0 ? double.MaxValue : double.MinValue;
            foreach (ICurve2D parallel in new[] { target2d.Parallel(-d, true, Precision.eps, 0.0), target2d.Parallel(d, true, Precision.eps, 0.0) })
            {
                if (parallel == null) continue;
                foreach (GeoPoint2DWithParameter ip in curve2d.Intersect(parallel))
                {
                    if (ip.par2 < -1e-8 || ip.par2 > 1 + 1e-8) continue; // beside the parallel
                    if (distance > 0)
                    {   // beyond the target: the closest one after it
                        if (ip.par1 > 1.0 && ip.par1 < best) best = ip.par1;
                    }
                    else
                    {   // before the target: the closest one before it, still on the curve
                        if (ip.par1 > 0.0 && ip.par1 < 1.0 && ip.par1 > best) best = ip.par1;
                    }
                }
            }
            if (best == double.MaxValue || best == double.MinValue) return false;
            point = pl.ToGlobal(curve2d.PointAt(best));
            return true;
        }

        public override string GetID()
        {
            return "ToolsExpand";
        }
    }
}
