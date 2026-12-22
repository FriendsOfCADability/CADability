using CADability.Curve2D;
using CADability.GeoObject;
using CADability.UserInterface;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CADability.Actions
{
    /// <summary>
    /// Rounds (fillet) or chamfers corners of curves. The operation (<see cref="CornerGeometry.Operation"/>) is fixed per
    /// invocation (from the menu); the size input is the fillet radius or the chamfer length accordingly. A chamfer also
    /// has an angle and a method (<see cref="CornerGeometry.ChamferMethod"/>) that says what the length and the angle
    /// mean; the first curve they refer to is the one of the two the cursor is closer to. In
    /// <see cref="Mode.SingleCorner"/> the user approaches one corner (the two curves are found via the pick ray
    /// <see cref="ConstructAction.CurrentMouseBeam"/>; a picked path/polyline is reduced to its end segment); in
    /// <see cref="Mode.AllCorners"/> every corner of the picked path, polyline or connected chain is processed at once.
    /// The geometric core is <see cref="CornerGeometry"/>.
    /// </summary>
    internal class CornerCurvesAction : ConstructAction
    {
        /// <summary>What is processed: one corner or every corner of the picked object.</summary>
        public enum Mode
        {
            SingleCorner, // the one corner the user points at
            AllCorners    // every corner of the picked path / polyline / connected chain
        }
        private readonly CornerGeometry.Operation operation; // fillet or chamfer, fixed per invocation
        private Mode mode; // the current mode, preset by the constructor and adjustable via modeInput
        private MultipleChoiceInput modeInput; // the input field to choose the mode
        private LengthInput sizeInput; // the input field for the fillet radius / chamfer length
        private double size; // the current fillet radius or chamfer length
        private CornerGeometry.ChamferMethod chamferMethod; // what the chamfer length and angle mean
        private Angle chamferAngle; // the chamfer angle, see CornerGeometry.ChamferMethod

        // The result is computed from the current pick, size and mode whenever any of them changes, shown as feedback and
        // remembered here; it is applied to the model only in OnDone, when all inputs are fixed.
        private CornerInfo pendingCorner;     // the single-corner result to apply
        private MultiCornerInfo pendingMulti;  // the all-corners result to apply
        private ICurve[] singleCurves;         // curves under the cursor at the last pick (single-corner mode)
        private Axis singleBeam;               // the pick ray at the last pick (single-corner mode)
        private ICurve allPicked;              // the object picked (all-corners mode)
        // The second curve, picked in a step of its own as in the corner tools before 1.10: the corner is then the one
        // between the two picked curves, the first one is the curve the chamfer length and angle refer to, and each
        // curve keeps the part on the side where it was picked. The step is asked for when the first pick finds no
        // corner on its own; otherwise it is optional.
        private CurveInput curve2Input;
        private ICurve firstCurve;             // the curve picked first (single-corner mode)
        private Axis firstBeam;                // the pick ray of the first pick
        private ICurve secondCurve;            // the curve picked in the second step, null if none
        private Axis secondBeam;               // the pick ray of the second pick

        public CornerCurvesAction(CornerGeometry.Operation operation = CornerGeometry.Operation.Fillet, Mode mode = Mode.SingleCorner)
        {
            this.operation = operation;
            this.mode = mode;
        }
        /// <summary>
        /// Constructor for the "autorepeat" mechanism (see <see cref="ActionStack"/>), which recreates the action by
        /// reflection and only accepts a parameterless constructor or one taking the same action type. A constructor
        /// with optional parameters does not qualify. Keeps the operation and the mode the user was working with.
        /// </summary>
        public CornerCurvesAction(CornerCurvesAction autorepeat) : this(autorepeat.operation, autorepeat.mode) { }

        // one curve of a corner, reduced to the simple segment that touches the corner
        private class CornerCurve
        {
            public ICurve original;      // the model object to remove on apply
            public ICurve segment;       // the simple segment at the corner used for the geometry
            public List<ICurve> remnant; // the other segments of a composed curve, recombined afterwards (original order)
        }

        // one computed corner result: the two shortened segments joined by the corner curve (arc or chamfer line)
        private class CornerInfo
        {
            public List<IGeoObject> originals; // the objects to remove on apply
            public ICurve segA;                // the two simple segments meeting at the corner
            public ICurve segB;
            public List<ICurve> remnant;       // the other segments (of a composed curve), recombined afterwards
            public ICurve cornerCurve;         // the fillet arc or the chamfer line
            public GeoPoint corner;
        }

        // one fully-processed object: the objects to remove and the parts of the result (shortened segments + corner curves)
        private class MultiCornerInfo
        {
            public List<IGeoObject> originals;
            public List<ICurve> resultParts;
        }

        public override void OnSetAction()
        {
            base.ActiveObject = null;
            UpdateTitle();
            bool fillet = operation == CornerGeometry.Operation.Fillet;
            size = fillet ? ConstrDefaults.DefaultRoundRadius : ConstrDefaults.DefaultCutOffLength;

            CurveInput curveInput = new CurveInput("ToolsRound.Object"); // the corner to be processed
            curveInput.ModifiableOnly = true;
            curveInput.HitCursor = CursorTable.GetCursor(fillet ? "RoundOff.cur" : "CutOff.cur");
            curveInput.MouseOverCurvesEvent += new CurveInput.MouseOverCurvesDelegate(MouseOverCorners);
            curveInput.CurveSelectionChangedEvent += new CurveInput.CurveSelectionChangedDelegate(FirstCurveChanged);

            curve2Input = new CurveInput(fillet ? "ToolsRound.Object2" : "ToolsCutOff.Object2"); // the optional second curve
            curve2Input.ModifiableOnly = true;
            curve2Input.Optional = true;
            curve2Input.ReadOnly = mode == Mode.AllCorners;
            curve2Input.HitCursor = CursorTable.GetCursor(fillet ? "RoundOff.cur" : "CutOff.cur");
            curve2Input.MouseOverCurvesEvent += new CurveInput.MouseOverCurvesDelegate(MouseOverSecondCurve);
            curve2Input.CurveSelectionChangedEvent += new CurveInput.CurveSelectionChangedDelegate(SecondCurveChanged);

            // the label differs by operation: fillet radius vs. chamfer edge length
            sizeInput = new LengthInput(fillet ? "ToolsRound.Radius" : "ToolsCutOff.Length");
            sizeInput.DefaultLength = fillet ? ConstrDefaults.DefaultRoundRadius : ConstrDefaults.DefaultCutOffLength;
            sizeInput.ForwardMouseInputTo = curveInput; // keep processing mouse input for the corner
            sizeInput.SetLengthEvent += new LengthInput.SetLengthDelegate(SetSize);

            modeInput = new MultipleChoiceInput("ToolsRound.Mode", "ToolsRound.Mode.Values", (int)mode);
            modeInput.Optional = true;
            modeInput.ForwardMouseInputTo = curveInput;
            modeInput.SetChoiceEvent += new MultipleChoiceInput.SetChoiceDelegate(SetMode);

            if (fillet) base.SetInput(curveInput, curve2Input, sizeInput, modeInput);
            else
            {   // the chamfer angle and the meaning of length and angle, as in the chamfer tool before 1.10
                chamferAngle = ConstrDefaults.DefaultCutOffAngle;
                chamferMethod = (CornerGeometry.ChamferMethod)(int)ConstrDefaults.DefaultCutOffMethod;
                if (!Enum.IsDefined(typeof(CornerGeometry.ChamferMethod), chamferMethod)) chamferMethod = CornerGeometry.ChamferMethod.OnFirstCurve;

                AngleInput angleInput = new AngleInput("ToolsCutOff.Angle");
                angleInput.DefaultAngle = ConstrDefaults.DefaultCutOffAngle;
                angleInput.Optional = true; // preset with the last angle, the corner and the length are enough to chamfer
                angleInput.ForwardMouseInputTo = curveInput;
                angleInput.GetAngleEvent += () => chamferAngle;
                angleInput.SetAngleEvent += new AngleInput.SetAngleDelegate(SetChamferAngle);

                MultipleChoiceInput methodInput = new MultipleChoiceInput("ToolsCutOff.Method", "ToolsCutOff.Method.Values");
                methodInput.DefaultChoice = ConstrDefaults.DefaultCutOffMethod;
                methodInput.Optional = true;
                methodInput.ForwardMouseInputTo = curveInput;
                methodInput.GetChoiceEvent += () => (int)chamferMethod;
                methodInput.SetChoiceEvent += new MultipleChoiceInput.SetChoiceDelegate(SetChamferMethod);

                base.SetInput(curveInput, curve2Input, sizeInput, angleInput, methodInput, modeInput);
            }
            base.ShowActiveObject = false;
            base.OnSetAction();
        }

        private bool SetSize(double length)
        {
            if (length >= 0.0)
            {
                size = length;
                Recompute(); // the size changed: rebuild the result and the preview
                return true;
            }
            return false;
        }

        private bool SetChamferAngle(Angle angle)
        {   // a chamfer at 0° only exists when the angle tilts the chamfer against the bisector
            if (chamferMethod != CornerGeometry.ChamferMethod.Bisector && angle.Radian < Precision.eps) return false;
            chamferAngle = angle;
            Recompute();
            return true;
        }

        private void SetChamferMethod(int val)
        {   // the user changed what the chamfer length and angle mean
            chamferMethod = (CornerGeometry.ChamferMethod)val;
            Recompute();
        }

        private void SetMode(int val)
        {   // the user changed the mode in the property grid
            mode = (Mode)val;
            if (curve2Input != null) curve2Input.ReadOnly = mode == Mode.AllCorners; // all corners of one object
            UpdateTitle();
            Recompute();
        }

        private void UpdateTitle()
        {   // the title reflects the operation and the mode
            base.TitleId = operation == CornerGeometry.Operation.Fillet
                ? (mode == Mode.AllCorners ? "ToolsRoundMultiple" : "ToolsRoundOff")
                : (mode == Mode.AllCorners ? "ToolsCutOffMultiple" : "ToolsCutOff");
        }

        private bool MouseOverCorners(CurveInput sender, ICurve[] curves, bool up)
        {
            // Only remember what the user points at and show the preview; the result is applied in OnDone once the curve
            // input and the size input are both fixed (the user may pick the corner and the size in any order).
            if (mode == Mode.AllCorners)
                allPicked = curves.Length > 0 ? curves[0] : null;
            else
            {
                singleCurves = (ICurve[])curves.Clone();
                singleBeam = base.CurrentMouseBeam;
                firstCurve = curves.Length > 0 ? curves[0] : null;
                firstBeam = singleBeam;
                secondCurve = null;
            }
            Recompute();
            if (mode == Mode.SingleCorner && up && pendingCorner == null && firstCurve != null && curve2Input != null)
            {   // no corner found from this curve alone: the second curve is asked for, as in the tools before 1.10
                curve2Input.Optional = false;
                return true;
            }
            return mode == Mode.AllCorners ? pendingMulti != null : pendingCorner != null;
            // returning true on up fixes the curve input; the action ends when the size input is fixed as well
        }

        private void FirstCurveChanged(CurveInput sender, ICurve selectedCurve)
        {   // the user chose another one of the curves under the cursor as the first curve
            firstCurve = selectedCurve;
            if (secondCurve != null) Recompute();
        }

        private bool MouseOverSecondCurve(CurveInput sender, ICurve[] curves, bool up)
        {
            if (firstCurve == null || curves.Length == 0)
            {
                secondCurve = null;
                pendingCorner = null;
                FeedBack.ClearSelected();
                return false;
            }
            // prefer a curve other than the first one; the first one again means its own first and last segment
            secondCurve = curves[0];
            foreach (ICurve c in curves)
                if (c != firstCurve) { secondCurve = c; break; }
            secondBeam = base.CurrentMouseBeam;
            Recompute();
            return pendingCorner != null;
        }

        private void SecondCurveChanged(CurveInput sender, ICurve selectedCurve)
        {   // the user chose another one of the curves under the cursor as the second curve
            secondCurve = selectedCurve;
            Recompute();
        }

        /// <summary>
        /// Recomputes the result for the current pick, size and mode, updates the feedback and stores the result
        /// (<see cref="pendingCorner"/> / <see cref="pendingMulti"/>) for OnDone. Called whenever the pick, the size or
        /// the mode changes.
        /// </summary>
        private void Recompute()
        {
            FeedBack.ClearSelected();
            pendingCorner = null;
            pendingMulti = null;
            // no size, nothing to do; a fillet of radius 0 makes a sharp corner (both curves trimmed or extended to it)
            if (size < 0.0 || (size == 0.0 && (operation != CornerGeometry.Operation.Fillet || mode == Mode.AllCorners))) return;
            if (mode == Mode.AllCorners)
            {
                if (allPicked == null) return;
                pendingMulti = ComputeAllCorners(allPicked);
                if (pendingMulti != null)
                    foreach (ICurve part in pendingMulti.resultParts) FeedBack.AddSelected(part as IGeoObject);
            }
            else
            {
                if (secondCurve != null && firstCurve != null) pendingCorner = ComputeCornerOfTwo(firstCurve, firstBeam, secondCurve, secondBeam);
                else if (singleCurves != null) pendingCorner = ComputeBestCorner(singleCurves, singleBeam);
                if (pendingCorner != null)
                {
                    if (pendingCorner.cornerCurve != null) FeedBack.AddSelected(pendingCorner.cornerCurve as IGeoObject);
                    else
                    {   // a sharp corner: show the two curves up to it
                        FeedBack.AddSelected(pendingCorner.segA as IGeoObject);
                        FeedBack.AddSelected(pendingCorner.segB as IGeoObject);
                    }
                }
            }
        }

        /// <summary>
        /// Finds the pair of connected curves whose shared corner the pick ray passes closest to, and returns the result,
        /// or null. The mouse position itself is useless here because it lies in the active drawing plane, which is
        /// unrelated to the curves; the decisive measure is the distance to the pick ray. Each (possibly composed) curve
        /// is reduced to the simple segment at the corner so that a common plane always exists.
        /// </summary>
        private CornerInfo ComputeBestCorner(ICurve[] curves, Axis beam)
        {
            List<ICurve> candidates = new List<ICurve>();
            foreach (ICurve c in curves)
                if (c != null && !candidates.Contains(c)) candidates.Add(c);

            // add nearby model curves so the neighbouring curve of the corner is found even if only one is under the cursor
            Model model = CurrentMouseView.Model;
            if (model != null && curves.Length > 0)
            {
                GeoObjectList closeObjects = model.GetObjectsCloseTo(curves[0] as IOctTreeInsertable);
                foreach (IGeoObject go in closeObjects)
                {
                    if (go.Layer != null && !CurrentMouseView.ProjectedModel.IsLayerVisible(go.Layer)) continue; // hidden layer
                    if (go.Owner is Edge) continue; // no edges of solids
                    if (go is ICurve c && !candidates.Contains(c)) candidates.Add(c);
                }
            }

            CornerInfo best = null;
            double bestDist = double.MaxValue;

            // corners between two distinct curves that share an endpoint
            for (int i = 0; i < candidates.Count; i++)
            {
                for (int j = i + 1; j < candidates.Count; j++)
                {
                    if (!ShareEndpoint(candidates[i], candidates[j], beam, out GeoPoint corner)) continue;
                    CornerCurve cc1 = MakeCornerCurve(candidates[i], corner);
                    CornerCurve cc2 = MakeCornerCurve(candidates[j], corner);
                    if (cc1 == null || cc2 == null) continue;
                    List<ICurve> remnant = new List<ICurve>();
                    remnant.AddRange(cc1.remnant);
                    remnant.AddRange(cc2.remnant);
                    EvaluateCorner(cc1.segment, cc2.segment, remnant,
                        new List<IGeoObject> { candidates[i] as IGeoObject, candidates[j] as IGeoObject },
                        corner, beam, ref best, ref bestDist, alreadySharp: true);
                }
            }

            // corners where two curves cross or would meet when extended, as the fillet and chamfer tools before 1.10
            // handled them; at least one of the two is under the cursor. A path or polyline takes part with the segment at
            // the crossing, also one in its middle.
            foreach (ICurve c in curves)
            {
                if (c == null) continue;
                foreach (ICurve other in candidates)
                    if (other != c && (Array.IndexOf(curves, other) < 0 || candidates.IndexOf(other) > candidates.IndexOf(c)))
                        EvaluateCrossing(c, other, beam, ref best, ref bestDist);
            }

            // corners inside a single path/polyline (and its seam if it is closed): a single path has no partner to be
            // joined with, so it is processed with its own adjacent segments
            foreach (ICurve candidate in candidates)
            {
                if (!candidate.IsComposed) continue;
                ICurve[] subs = candidate.SubCurves;
                if (subs.Length < 2) continue;
                for (int k = 0; k < subs.Length - 1; k++) // inner vertices
                    EvaluateSelfCorner(candidate, subs, k, k + 1, subs[k].EndPoint, candidates, beam, ref best, ref bestDist);
                if (candidate.IsClosed) // seam of a closed path
                    EvaluateSelfCorner(candidate, subs, subs.Length - 1, 0, candidate.StartPoint, candidates, beam, ref best, ref bestDist);
                EvaluateSelfIntersections(candidate, beam, ref best, ref bestDist);
                EvaluateExistingFillets(candidate, subs, beam, ref best, ref bestDist);
            }
            return best;
        }

        // evaluate a corner inside a single composed curve, between segment indices a and b, at the vertex 'corner'
        private void EvaluateSelfCorner(ICurve composed, ICurve[] subs, int a, int b, GeoPoint corner,
            List<ICurve> candidates, Axis beam, ref CornerInfo best, ref double bestDist, bool alreadySharp = true)
        {
            // if a further curve attaches at this vertex it would be three curves and ambiguous -> not processable
            if (ExternalAttachment(candidates, composed, corner)) return;
            List<ICurve> remnant = new List<ICurve>();
            for (int k = 0; k < subs.Length; k++)
                if (k != a && k != b) remnant.Add(subs[k].Clone());
            EvaluateCorner(subs[a].Clone(), subs[b].Clone(), remnant,
                new List<IGeoObject> { composed as IGeoObject }, corner, beam, ref best, ref bestDist, alreadySharp: alreadySharp);
        }

        /// <summary>
        /// Corners where a path or polyline crosses itself, as the corner tools before 1.10 offered them
        /// (<c>ToolsRoundOff.pathTestIntersection</c>). The crossing divides the path into the part before it, the loop
        /// and the part after it. Two corners are possible there: between the parts before and after the loop, which cuts
        /// the loop off, and between the end and the start of the loop, which keeps only the loop and closes it. The one
        /// whose corner curve is closer to the pick is taken.
        /// </summary>
        private void EvaluateSelfIntersections(ICurve composed, Axis beam, ref CornerInfo best, ref double bestDist)
        {
            double[] si = composed.GetSelfIntersections();
            for (int i = 0; i + 1 < si.Length; i += 2)
            {
                double t1 = Math.Min(si[i], si[i + 1]), t2 = Math.Max(si[i], si[i + 1]);
                if (t1 <= 1e-10 || t2 >= 1 - 1e-10 || t2 - t1 < 1e-10) continue; // a closed path at its seam
                GeoPoint crossing = composed.PointAt(t1);
                List<ICurve> before = new List<ICurve>(), loop = new List<ICurve>(), after = new List<ICurve>();
                AddPart(composed, 0.0, t1, before);
                AddPart(composed, t1, t2, loop);
                AddPart(composed, t2, 1.0, after);
                List<IGeoObject> originals = new List<IGeoObject> { composed as IGeoObject };
                if (before.Count > 0 && after.Count > 0)
                {   // cut the loop off
                    List<ICurve> remnant = new List<ICurve>();
                    remnant.AddRange(before.Take(before.Count - 1));
                    remnant.AddRange(after.Skip(1));
                    EvaluateCorner(before[before.Count - 1], after[0], remnant, originals, crossing, beam, ref best, ref bestDist);
                }
                if (loop.Count > 1)
                {   // keep the loop only
                    EvaluateCorner(loop[loop.Count - 1], loop[0], loop.Skip(1).Take(loop.Count - 2).ToList(), originals, crossing, beam,
                        ref best, ref bestDist);
                }
            }
        }

        // adds the simple segments of the part of 'curve' between the parameters t0 and t1 to 'subs'; returns their number
        private static int AddPart(ICurve curve, double t0, double t1, List<ICurve> subs)
        {
            ICurve part = curve.Clone();
            part.Trim(t0, t1);
            if (part.IsComposed)
            {
                ICurve[] ps = part.SubCurves;
                foreach (ICurve p in ps) subs.Add(p.Clone());
                return ps.Length;
            }
            subs.Add(part);
            return 1;
        }

        /// <summary>
        /// Replacing an existing fillet of a path, as the fillet tool before 1.10 did when its arc was picked: a circular
        /// arc of a path which is tangential to the segments before and after it is removed, and the corner where those
        /// two segments meet when extended gets the new corner curve, or none for a fillet of radius 0. The arc must be
        /// closest to the pick.
        /// </summary>
        private void EvaluateExistingFillets(ICurve composed, ICurve[] subs, Axis beam, ref CornerInfo best, ref double bestDist)
        {
            int n = subs.Length;
            bool closed = composed.IsClosed;
            for (int k = 0; k < n; k++)
            {
                if (!(subs[k] is Ellipse arc) || !arc.IsCircle || !arc.IsArc) continue;
                int before = k - 1, after = k + 1;
                if (closed) { before = (k + n - 1) % n; after = (k + 1) % n; }
                if (before < 0 || after >= n || before == after || before == k || after == k) continue;
                ICurve prev = subs[before], next = subs[after];
                if (!Tangential(prev.EndDirection, arc.StartDirection) || !Tangential(arc.EndDirection, next.StartDirection)) continue;
                if (!Curves.GetCommonPlane(prev, next, out Plane pl)) continue;
                ICurve2D prev2d = prev.GetProjectedCurve(pl), next2d = next.GetProjectedCurve(pl);
                if (prev2d == null || next2d == null) continue;
                GeoPoint arcMiddle = arc.PointAt(0.5);
                GeoPoint2D middle2d = pl.Project(arcMiddle);
                GeoPoint2DWithParameter[] crossings = prev2d.Intersect(next2d);
                if (crossings.Length == 0) continue;
                GeoPoint2D corner2d = crossings[0].p;
                foreach (GeoPoint2DWithParameter c in crossings)
                    if (Geometry.Dist(c.p, middle2d) < Geometry.Dist(corner2d, middle2d)) corner2d = c.p;
                GeoPoint corner = pl.ToGlobal(corner2d);
                if (!PartAtCrossing(prev, corner, prev.StartPoint, out ICurve segA)) continue; // keeps the part before the corner
                if (!PartAtCrossing(next, corner, next.EndPoint, out ICurve segB)) continue;   // keeps the part after it
                List<ICurve> remnant = new List<ICurve>();
                for (int j = 0; j < n; j++)
                    if (j != before && j != k && j != after) remnant.Add(subs[j].Clone());
                EvaluateCorner(segA, segB, remnant, new List<IGeoObject> { composed as IGeoObject }, corner, beam,
                    ref best, ref bestDist, gatePoint: arcMiddle, pickPoint: arcMiddle);
            }
        }

        private static bool EndsAt(ICurve curve, GeoPoint p) => Precision.IsEqual(curve.StartPoint, p) || Precision.IsEqual(curve.EndPoint, p);

        private static bool Tangential(GeoVector d1, GeoVector d2)
        {
            if (d1.IsNullVector() || d2.IsNullVector()) return false;
            return d1.Normalized * d2.Normalized > 1.0 - 1e-6;
        }

        /// <summary>
        /// Evaluates the corner where two curves cross, where one ends on the other, or where they would meet when
        /// extended. Each curve is reduced to the part on the side of the pick that ends at the crossing (see
        /// <see cref="SidePart"/>); the parts beyond the crossing are dropped when the result is applied.
        /// </summary>
        private void EvaluateCrossing(ICurve a, ICurve b, Axis beam, ref CornerInfo best, ref double bestDist)
        {
            if (!Curves.GetCommonPlane(a, b, out Plane pl)) return;
            GeoPoint pick = PickInPlane(pl, beam, a.StartPoint);
            ICurve2D a2 = a.GetProjectedCurve(pl);
            ICurve2D b2 = b.GetProjectedCurve(pl);
            if (a2 == null || b2 == null) return;
            foreach (GeoPoint2DWithParameter ip in a2.Intersect(b2))
            {
                GeoPoint crossing = pl.ToGlobal(ip.p);
                if (!SidePart(a, crossing, pick, out ICurve segA, out List<ICurve> remnantA)) continue;
                if (!SidePart(b, crossing, pick, out ICurve segB, out List<ICurve> remnantB)) continue;
                List<ICurve> remnant = new List<ICurve>(remnantA);
                remnant.AddRange(remnantB);
                bool sharp = EndsAt(a, crossing) && EndsAt(b, crossing); // two curves which already end at the same point
                EvaluateCorner(segA, segB, remnant, new List<IGeoObject> { a as IGeoObject, b as IGeoObject },
                    crossing, beam, ref best, ref bestDist, alreadySharp: sharp);
            }
        }

        /// <summary>
        /// The part of <paramref name="curve"/> on the side of <paramref name="pick"/> which ends at
        /// <paramref name="crossing"/>: the simple <paramref name="segment"/> at the crossing and, for a path or polyline,
        /// its other segments on that side as <paramref name="remnant"/>. A crossing inside the curve (also inside a
        /// segment in the middle of a path) cuts it there; a crossing at an end keeps the curve; a crossing on the
        /// extension of a line or a circular arc extends it, for a path its first or last segment. Returns false if the
        /// crossing is neither on the curve nor on such an extension.
        /// </summary>
        private static bool SidePart(ICurve curve, GeoPoint crossing, GeoPoint pick, out ICurve segment, out List<ICurve> remnant)
        {
            segment = null;
            remnant = new List<ICurve>();
            if (!curve.IsComposed)
                return PartAtCrossing(curve, crossing, pick, out segment);
            ICurve[] subs = curve.SubCurves;
            if (subs.Length == 0) return false;
            bool atStart = Precision.IsEqual(curve.StartPoint, crossing), atEnd = Precision.IsEqual(curve.EndPoint, crossing);
            double t = curve.PositionOf(crossing);
            bool inside = !atStart && !atEnd && t > 0.0 && t < 1.0 && Precision.IsEqual(curve.PointAt(t), crossing);
            if (curve.IsClosed && !inside) return false; // a closed path has no ends to extend
            if (inside)
            {
                List<ICurve> kept = new List<ICurve>();
                bool keepEnd = curve.PositionOf(pick) > t;
                AddPart(curve, keepEnd ? t : 0.0, keepEnd ? 1.0 : t, kept);
                if (kept.Count == 0) return false;
                int index = keepEnd ? 0 : kept.Count - 1; // the segment at the crossing
                segment = kept[index];
                kept.RemoveAt(index);
                remnant = kept;
                return true;
            }
            // at an end, or on the extension of an end: that end's segment, the others stay
            bool useEnd = atEnd || (!atStart && t >= 0.5);
            int k = useEnd ? subs.Length - 1 : 0;
            if (!PartAtCrossing(subs[k], crossing, useEnd ? subs[k].StartPoint : subs[k].EndPoint, out segment)) return false;
            if (segment == subs[k]) segment = subs[k].Clone();
            for (int j = 0; j < subs.Length; j++)
                if (j != k) remnant.Add(subs[j].Clone());
            return true;
        }

        /// <summary>
        /// The part of a simple <paramref name="curve"/> that ends at <paramref name="crossing"/>: for a crossing inside
        /// the curve the part on the side of <paramref name="pick"/>, for a crossing at an end the curve itself, for a
        /// crossing on the extension of a line or a circular arc the curve extended up to it. Other curves are not
        /// extended.
        /// </summary>
        private static bool PartAtCrossing(ICurve curve, GeoPoint crossing, GeoPoint pick, out ICurve part)
        {
            part = null;
            if (Precision.IsEqual(curve.StartPoint, crossing) || Precision.IsEqual(curve.EndPoint, crossing))
            {
                part = curve;
                return true;
            }
            double t = curve.PositionOf(crossing);
            if (t > 0.0 && t < 1.0 && Precision.IsEqual(curve.PointAt(t), crossing))
            {
                part = curve.Clone();
                if (curve.PositionOf(pick) > t) part.Trim(t, 1.0);
                else part.Trim(0.0, t);
                return true;
            }
            if (curve is Line line)
            {
                if (t > 0.0 && t < 1.0) return false; // beside the line
                Line extended = (Line)line.Clone();
                if (t >= 1.0) extended.EndPoint = crossing;
                else extended.StartPoint = crossing;
                part = extended;
                return true;
            }
            if (curve is Ellipse arc && arc.IsCircle && arc.IsArc)
                return ExtendArc(arc, crossing, out part);
            return false;
        }

        /// <summary>
        /// Extends a circular arc along its circle up to <paramref name="point"/>, at the end where that adds less: the
        /// original arc stays a part of the result. Returns false if the point is not on the circle.
        /// </summary>
        private static bool ExtendArc(Ellipse arc, GeoPoint point, out ICurve extended)
        {
            extended = null;
            if (Math.Abs((point | arc.Center) - arc.Radius) > Precision.eps * 10 + 1e-8 * arc.Radius) return false;
            double length = (arc as ICurve).Length;
            Ellipse atEnd = (Ellipse)arc.Clone();
            atEnd.EndPoint = point;
            Ellipse atStart = (Ellipse)arc.Clone();
            atStart.StartPoint = point;
            double lEnd = (atEnd as ICurve).Length, lStart = (atStart as ICurve).Length;
            bool endOk = lEnd > length && Precision.IsEqual(atEnd.StartPoint, arc.StartPoint);
            bool startOk = lStart > length && Precision.IsEqual(atStart.EndPoint, arc.EndPoint);
            if (endOk && (!startOk || lEnd <= lStart)) extended = atEnd;
            else if (startOk) extended = atStart;
            return extended != null;
        }

        /// <summary>
        /// The corner between two curves picked one after the other (the second step of the corner tools): each curve
        /// keeps the part on the side where it was picked, a path or polyline with the segment at the corner; where the
        /// curves cross or meet when extended more than once, the corner closest to the two picks counts. The first
        /// curve is the one the chamfer length and angle refer to. A path picked twice gets the corner between its
        /// first and its last segment, which closes it.
        /// </summary>
        private CornerInfo ComputeCornerOfTwo(ICurve first, Axis beam1, ICurve second, Axis beam2)
        {
            GeoPoint pick1 = PickOnCurve(first, beam1), pick2 = PickOnCurve(second, beam2);
            GeoPoint pick = new GeoPoint(pick1, pick2);
            CornerInfo best = null;
            double bestDist = double.MaxValue;
            if (first == second)
            {
                if (!first.IsComposed || first.IsClosed) return null;
                ICurve[] subs = first.SubCurves;
                if (subs.Length < 2) return null;
                ICurve head = subs[0], tail = subs[subs.Length - 1];
                if (!Curves.GetCommonPlane(head, tail, out Plane pl)) return null;
                ICurve2D head2d = head.GetProjectedCurve(pl), tail2d = tail.GetProjectedCurve(pl);
                if (head2d == null || tail2d == null) return null;
                foreach (GeoPoint2DWithParameter ip in head2d.Intersect(tail2d))
                {
                    GeoPoint crossing = pl.ToGlobal(ip.p);
                    // the first segment keeps the part towards the rest of the path, as does the last one
                    if (!PartAtCrossing(head, crossing, head.EndPoint, out ICurve segA)) continue;
                    if (!PartAtCrossing(tail, crossing, tail.StartPoint, out ICurve segB)) continue;
                    List<ICurve> remnant = new List<ICurve>();
                    for (int j = 1; j < subs.Length - 1; j++) remnant.Add(subs[j].Clone());
                    EvaluateCorner(segA == head ? head.Clone() : segA, segB == tail ? tail.Clone() : segB, remnant,
                        new List<IGeoObject> { first as IGeoObject }, crossing, beam2, ref best, ref bestDist,
                        noGate: true, rank: (crossing | pick1) + (crossing | pick2), pickPoint: crossing);
                }
                return best;
            }
            if (!Curves.GetCommonPlane(first, second, out Plane plane)) return null;
            ICurve2D first2d = first.GetProjectedCurve(plane), second2d = second.GetProjectedCurve(plane);
            if (first2d == null || second2d == null) return null;
            foreach (GeoPoint2DWithParameter ip in first2d.Intersect(second2d))
            {
                GeoPoint crossing = plane.ToGlobal(ip.p);
                if (!SidePart(first, crossing, pick1, out ICurve segA, out List<ICurve> remnantA)) continue;
                if (!SidePart(second, crossing, pick2, out ICurve segB, out List<ICurve> remnantB)) continue;
                List<ICurve> remnant = new List<ICurve>(remnantA);
                remnant.AddRange(remnantB);
                bool sharp = EndsAt(first, crossing) && EndsAt(second, crossing);
                EvaluateCorner(segA, segB, remnant, new List<IGeoObject> { first as IGeoObject, second as IGeoObject },
                    crossing, beam2, ref best, ref bestDist, alreadySharp: sharp, noGate: true, keepOrder: true,
                    rank: (crossing | pick1) + (crossing | pick2), pickPoint: pick);
            }
            return best;
        }

        // the point of the curve closest to the pick ray
        private static GeoPoint PickOnCurve(ICurve curve, Axis beam)
        {
            if (Curves.MinDist(beam, curve, out double parCurve, out double parBeam, out double distance))
                return curve.PointAt(Math.Max(0.0, Math.Min(1.0, parCurve)));
            return curve.PointAt(0.5);
        }

        // where the pick ray crosses the plane, or 'fallback' if the ray is parallel to it
        private static GeoPoint PickInPlane(Plane pl, Axis beam, GeoPoint fallback)
        {
            if (Math.Abs(pl.Normal.Normalized * beam.Direction.Normalized) < 1e-8) return fallback;
            return pl.Intersect(beam.Location, beam.Direction);
        }

        /// <summary>
        /// Core evaluation: gate by the pick-ray distance, then compute the corner curve of the two simple segments and
        /// keep it if it is closer to the pick than the best so far. <paramref name="alreadySharp"/>: the segments meet at
        /// the corner as they are, so a fillet of radius 0 would change nothing. <paramref name="gatePoint"/>: the point
        /// whose distance to the pick ray counts instead of the corner (the arc of an existing fillet).
        /// <paramref name="noGate"/> with <paramref name="rank"/>: two curves picked one after the other, ranked by
        /// <paramref name="rank"/> instead of the pick ray. <paramref name="keepOrder"/>: segA is the first curve for the
        /// chamfer. <paramref name="pickPoint"/>: the point which decides the side, instead of where the ray crosses the
        /// plane.
        /// </summary>
        private void EvaluateCorner(ICurve segA, ICurve segB, List<ICurve> remnant, List<IGeoObject> originals,
            GeoPoint corner, Axis beam, ref CornerInfo best, ref double bestDist, bool alreadySharp = false,
            GeoPoint? gatePoint = null, bool noGate = false, double rank = 0.0, bool keepOrder = false, GeoPoint? pickPoint = null)
        {
            bool sharpCorner = operation == CornerGeometry.Operation.Fillet && size == 0.0;
            if (sharpCorner && alreadySharp) return; // nothing would change
            double dist;
            if (noGate) dist = rank;
            else
            {
                // the ray must pass closer to the corner than to the far ends of both segments, otherwise the user is
                // hovering elsewhere (along a segment or near a neighbouring corner)
                dist = DistancePointBeam(gatePoint ?? corner, beam);
                if (dist > DistancePointBeam(FarEnd(segA, corner), beam)) return;
                if (dist > DistancePointBeam(FarEnd(segB, corner), beam)) return;
            }
            if (dist > bestDist + 1e-9) return;

            // the pick point in the segments' plane is where the ray crosses that plane (not the mouse position)
            if (!Curves.GetCommonPlane(segA, segB, out Plane pl)) return;
            GeoPoint pick = pickPoint ?? PickInPlane(pl, beam, corner); // ray parallel to the plane: fall back to the corner

            ICurve cornerCurve;
            GeoPoint cornerOut;
            bool ok;
            if (sharpCorner)
            {   // radius 0: the segments end at the corner already
                cornerCurve = null;
                cornerOut = corner;
                ok = true;
            }
            else if (operation == CornerGeometry.Operation.Fillet)
                ok = CornerGeometry.TryComputeCornerCurve(segA, segB, pick, size, operation, base.ActiveDrawingPlane,
                    out cornerCurve, out cornerOut);
            else
            {   // the chamfer length and angle refer to the first curve: the one picked first, or else the one the cursor
                // is closer to
                if (!keepOrder && DistanceToCurve(pick, segB) < DistanceToCurve(pick, segA))
                {
                    ICurve tmp = segA; segA = segB; segB = tmp;
                }
                ok = CornerGeometry.TryComputeChamfer(segA, segB, pick, size, chamferMethod, chamferAngle, base.ActiveDrawingPlane,
                    out Line chamferLine, out cornerOut);
                cornerCurve = chamferLine;
            }
            if (!ok) return;
            if (dist > bestDist - 1e-9 && best != null)
            {   // a tie (two corners at the same point, as at a self intersection): the one whose corner curve is closer
                // to the pick wins
                GeoPoint mine = cornerCurve != null ? cornerCurve.PointAt(0.5) : corner;
                GeoPoint theirs = best.cornerCurve != null ? best.cornerCurve.PointAt(0.5) : best.corner;
                if ((mine | pick) >= (theirs | pick)) return;
            }
            bestDist = dist;
            best = new CornerInfo { originals = originals, segA = segA, segB = segB, remnant = remnant, cornerCurve = cornerCurve, corner = cornerOut };
        }

        // true if a candidate curve other than 'self' has an endpoint at the given vertex
        private static bool ExternalAttachment(List<ICurve> candidates, ICurve self, GeoPoint vertex)
        {
            foreach (ICurve c in candidates)
            {
                if (c == self) continue;
                if (Precision.IsEqual(c.StartPoint, vertex) || Precision.IsEqual(c.EndPoint, vertex)) return true;
            }
            return false;
        }

        /// <summary>
        /// Reduces a curve to the simple segment at the corner; for a composed curve (path/polyline) the remaining
        /// segments become the remnant. Returns null if the corner is not at an end of the curve.
        /// </summary>
        private static CornerCurve MakeCornerCurve(ICurve curve, GeoPoint corner)
        {
            if (curve.IsComposed)
            {
                ICurve[] subs = curve.SubCurves;
                if (subs.Length == 0) return null;
                List<ICurve> remnant = new List<ICurve>();
                ICurve segment;
                if (Precision.IsEqual(curve.StartPoint, corner))
                {   // corner at the path start: the first segment is the working segment
                    segment = subs[0].Clone();
                    for (int k = 1; k < subs.Length; k++) remnant.Add(subs[k].Clone());
                }
                else if (Precision.IsEqual(curve.EndPoint, corner))
                {   // corner at the path end: the last segment is the working segment
                    segment = subs[subs.Length - 1].Clone();
                    for (int k = 0; k < subs.Length - 1; k++) remnant.Add(subs[k].Clone());
                }
                else return null; // corner not at a path end, cannot process here
                return new CornerCurve { original = curve, segment = segment, remnant = remnant };
            }
            // simple curve
            if (!Precision.IsEqual(curve.StartPoint, corner) && !Precision.IsEqual(curve.EndPoint, corner)) return null;
            return new CornerCurve { original = curve, segment = curve, remnant = new List<ICurve>() };
        }

        private void ApplyCorner(CornerInfo cornerInfo)
        {
            IGeoObject attrSource = cornerInfo.originals[0];
            IGeoObjectOwner owner = attrSource.Owner;
            if (owner == null) return; // should never happen

            List<ICurve> parts = new List<ICurve>();
            parts.AddRange(cornerInfo.remnant);
            if (cornerInfo.cornerCurve == null)
            {   // a sharp corner (fillet of radius 0): the two segments end at the corner already
                parts.Add(cornerInfo.segA.Clone());
                parts.Add(cornerInfo.segB.Clone());
            }
            else
            {
                // the two corner-curve endpoints are the cut points; assign each to the segment it lies on and shorten it
                GeoPoint tpA, tpB;
                if (DistanceToCurve(cornerInfo.cornerCurve.StartPoint, cornerInfo.segA) <= DistanceToCurve(cornerInfo.cornerCurve.EndPoint, cornerInfo.segA))
                {
                    tpA = cornerInfo.cornerCurve.StartPoint;
                    tpB = cornerInfo.cornerCurve.EndPoint;
                }
                else
                {
                    tpA = cornerInfo.cornerCurve.EndPoint;
                    tpB = cornerInfo.cornerCurve.StartPoint;
                }
                // collect all resulting segments: the remnant of the composed curve plus the two shortened segments and the corner curve
                parts.Add(TrimToTangent(cornerInfo.segA, tpA, cornerInfo.corner));
                parts.Add(cornerInfo.cornerCurve);
                parts.Add(TrimToTangent(cornerInfo.segB, tpB, cornerInfo.corner));
            }
            foreach (ICurve part in parts) (part as IGeoObject).CopyAttributes(attrSource);

            // remove the originals; they are replaced by the recombined result
            foreach (IGeoObject original in cornerInfo.originals) original.Owner?.Remove(original);

            bool composed = cornerInfo.remnant.Count > 0;
            foreach (IGeoObject original in cornerInfo.originals)
                if ((original as ICurve)?.IsComposed == true) composed = true;
            if (composed || Frame.GetBooleanSetting("Construct.MakePath", true))
            {   // combine the whole result into a single (new) path
                Path path = Path.FromSegments(parts, false);
                if (path != null)
                {
                    (path as IGeoObject).CopyAttributes(attrSource);
                    owner.Add(path as IGeoObject);
                    return;
                }
            }
            foreach (ICurve part in parts) owner.Add(part as IGeoObject);
        }

        /// <summary>
        /// Returns a clone of <paramref name="curve"/> shortened to the cut point, keeping the part away from the corner.
        /// </summary>
        private static ICurve TrimToTangent(ICurve curve, GeoPoint tangentPoint, GeoPoint corner)
        {
            ICurve clone = curve.Clone();
            double t = clone.PositionOf(tangentPoint);
            double c = clone.PositionOf(corner);
            if (Math.Abs(c - 1.0) < Math.Abs(c - 0.0)) clone.Trim(0.0, t); // corner is at the curve's end
            else clone.Trim(t, 1.0); // corner is at the curve's start
            return clone;
        }

        private static double DistanceToCurve(GeoPoint p, ICurve curve)
        {
            double pos = curve.PositionOf(p);
            if (pos < 0.0) pos = 0.0;
            if (pos > 1.0) pos = 1.0;
            return p | curve.PointAt(pos);
        }

        /// <summary>
        /// Returns true if the two curves share an endpoint (within precision); <paramref name="corner"/> is set to the
        /// shared endpoint the pick ray passes closest to.
        /// </summary>
        private static bool ShareEndpoint(ICurve a, ICurve b, Axis beam, out GeoPoint corner)
        {
            GeoPoint[] pa = { a.StartPoint, a.EndPoint };
            GeoPoint[] pb = { b.StartPoint, b.EndPoint };
            corner = GeoPoint.Origin;
            double best = double.MaxValue;
            bool found = false;
            foreach (GeoPoint x in pa)
                foreach (GeoPoint y in pb)
                    if (Precision.IsEqual(x, y))
                    {
                        double d = DistancePointBeam(x, beam);
                        if (d < best) { best = d; corner = x; found = true; }
                    }
            return found;
        }

        // perpendicular distance from a point to the (infinite) pick ray
        private static double DistancePointBeam(GeoPoint p, Axis beam)
        {
            double dirLength = beam.Direction.Length;
            if (dirLength < 1e-12) return p | beam.Location;
            return ((p - beam.Location) ^ beam.Direction).Length / dirLength;
        }

        // the endpoint of the curve that is not the corner
        private static GeoPoint FarEnd(ICurve curve, GeoPoint corner)
        {
            return Precision.IsEqual(curve.StartPoint, corner) ? curve.EndPoint : curve.StartPoint;
        }

        // ---- "all corners" mode ----------------------------------------------------------------------------------

        /// <summary>
        /// Processes every corner of <paramref name="picked"/> at once. The ordered segments come from a path/polyline or,
        /// for a single curve, from a connected chain of model curves. Each inner corner (and the seam of a closed
        /// outline) gets a corner curve, and each segment is shortened by the corner curves of its two neighbours.
        /// Returns null if nothing can be processed.
        /// </summary>
        private MultiCornerInfo ComputeAllCorners(ICurve picked)
        {
            if (picked == null) return null;
            if (!GetChain(picked, out List<ICurve> segments, out bool closed, out List<IGeoObject> originals)) return null;
            List<ICurve> resultParts = operation == CornerGeometry.Operation.Fillet
                ? CornerGeometry.AllCorners(segments, closed, size, operation, base.ActiveDrawingPlane)
                : CornerGeometry.AllCorners(segments, closed, size, chamferMethod, chamferAngle, base.ActiveDrawingPlane);
            if (resultParts == null) return null;
            foreach (ICurve part in resultParts) (part as IGeoObject).CopyAttributes(picked as IGeoObject);
            return new MultiCornerInfo { originals = originals, resultParts = resultParts };
        }

        /// <summary>
        /// Provides the ordered segments of the picked object plus the objects to remove: a path/polyline directly, or,
        /// for a single curve, a connected chain of model curves (CreateFromModel). Returns false for fewer than two
        /// segments.
        /// </summary>
        private bool GetChain(ICurve picked, out List<ICurve> segments, out bool closed, out List<IGeoObject> originals)
            => GetChain(picked, Frame.ActiveView.Model, Frame.ActiveView.Projection, out segments, out closed, out originals);

        /// <summary>
        /// The ordered segments of <paramref name="picked"/> and the curves connected to it in <paramref name="model"/>
        /// (<see cref="Path.CreateFromModel(ICurve, Model, Projection, bool)"/>), and the objects they come from, which
        /// the result replaces. A path or polyline takes the curves attached to its ends along as well, as the "all
        /// corners" tools before 1.10 did; without such curves it is processed alone. Returns false for fewer than two
        /// segments.
        /// </summary>
        internal static bool GetChain(ICurve picked, Model model, Projection projection, out List<ICurve> segments, out bool closed, out List<IGeoObject> originals)
        {
            segments = new List<ICurve>();
            originals = new List<IGeoObject>();
            closed = false;
            Path chain = model != null && projection != null && !(picked.IsComposed && picked.IsClosed)
                ? Path.CreateFromModel(picked, model, projection, true) : null;
            if (picked.IsComposed && (chain == null || chain.Count <= picked.SubCurves.Length))
            {   // a path or polyline without attached curves
                foreach (ICurve c in picked.SubCurves) segments.Add(c.Clone());
                closed = picked.IsClosed;
                originals.Add(picked as IGeoObject);
                return segments.Count >= 2;
            }
            if (chain == null) return false;
            if (picked.IsComposed) originals.Add(picked as IGeoObject); // its segments lose the tag when the chain is flattened
            for (int i = 0; i < chain.Count; i++)
            {
                segments.Add(chain.Curve(i).Clone());
                IGeoObject original = null;
                if ((chain.Curve(i) as IGeoObject).UserData.ContainsData("CADability.Path.Original"))
                    original = (chain.Curve(i) as IGeoObject).UserData.GetData("CADability.Path.Original") as IGeoObject;
                if (original != null && !originals.Contains(original)) originals.Add(original);
            }
            closed = chain.IsClosed;
            return segments.Count >= 2 && originals.Count > 0;
        }

        private void ApplyMultiCorner(MultiCornerInfo multi)
        {
            IGeoObject attrSource = multi.originals[0];
            IGeoObjectOwner owner = attrSource.Owner;
            if (owner == null) return; // should never happen
            foreach (IGeoObject original in multi.originals) original.Owner?.Remove(original);

            if (Frame.GetBooleanSetting("Construct.MakePath", true))
            {   // combine the whole result into a single path
                Path path = Path.FromSegments(multi.resultParts, false);
                if (path != null)
                {
                    (path as IGeoObject).CopyAttributes(attrSource);
                    owner.Add(path as IGeoObject);
                    return;
                }
            }
            foreach (ICurve part in multi.resultParts) owner.Add(part as IGeoObject);
        }

        public override void OnDone()
        {   // all inputs are fixed: now apply the result that was computed and previewed during the interaction
            if (mode == Mode.AllCorners)
            {
                if (pendingMulti != null)
                    using (base.Frame.Project.Undo.UndoFrame) ApplyMultiCorner(pendingMulti);
            }
            else
            {
                if (pendingCorner != null)
                    using (base.Frame.Project.Undo.UndoFrame) ApplyCorner(pendingCorner);
            }
            base.OnDone();
        }

        public override string GetID()
        {
            return operation == CornerGeometry.Operation.Fillet ? "ToolsRoundOff" : "ToolsCutOff";
        }
    }
}
