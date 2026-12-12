using CADability;
using CADability.Actions;
using CADability.GeoObject;
using CADability.Substitutes;
using CADability.UserInterface;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ShapeIt
{
    /// <summary>
    /// The part which is moved by the <see cref="PositionAction"/>. The derived classes implement how the part is moved:
    /// a whole solid, a feature (detail) of a solid which is removed and re-inserted with boolean operations, or a set of
    /// faces moved by <see cref="Parametric"/>.
    /// </summary>
    public abstract class PositioningPart
    {
        /// <summary>
        /// The shell which contains the moved part.
        /// </summary>
        public abstract Shell Shell { get; }
        /// <summary>
        /// True, if <paramref name="bRepObject"/> (a face, edge, vertex or axis line) moves together with this part and may
        /// be used as the reference on the moved part.
        /// </summary>
        public abstract bool IsPartOf(object bRepObject);
        /// <summary>
        /// True, if <paramref name="bRepObject"/> stays in place and may be used as the reference (Bezug) to which the distance is measured.
        /// </summary>
        public virtual bool CanBeReference(object bRepObject)
        {
            return !IsPartOf(bRepObject);
        }
        /// <summary>
        /// Objects which show the part moved by <paramref name="offset"/>, for the feedback.
        /// </summary>
        public abstract IEnumerable<IGeoObject> Preview(GeoVector offset);
        /// <summary>
        /// Move the part by <paramref name="offset"/> and replace the affected objects in the model.
        /// </summary>
        /// <returns>false, if the part could not be moved; the model is unchanged then</returns>
        public abstract bool Apply(GeoVector offset, IFrame frame);

        /// <summary>
        /// True, if <paramref name="o"/> is an axis line of a feature (see <see cref="Shell.FeatureAxis"/>), its faces are provided in <paramref name="faces"/>.
        /// </summary>
        protected static bool IsAxis(object o, out Face[] faces)
        {
            faces = null;
            if (o is Line line && line.UserData.GetData("CADability.AxisOf") is Face[] axisOf)
            {
                faces = axisOf;
                return true;
            }
            return false;
        }
    }

    /// <summary>
    /// A feature (detail) of a solid: either a gap (e.g. a hole) or a part sticking out (a boss). To move it, the feature is
    /// removed from the solid (a gap is filled by uniting the solid with the feature, a boss is subtracted), the feature is
    /// moved and then inserted again (a gap is subtracted, a boss is united).
    /// </summary>
    public class FeaturePart : PositioningPart
    {
        private readonly Shell shell; // the shell of the solid containing the feature
        private readonly HashSet<Face> featureFaces; // the faces of shell, which belong to the feature
        private readonly Shell feature; // the closed, outward oriented shell of the feature (not part of the model)
        private readonly bool isGap; // the feature is a hole and not a boss

        /// <summary>
        /// Create the moving part for a feature.
        /// </summary>
        /// <param name="shell">the shell of the solid which contains the feature</param>
        /// <param name="featureFaces">the faces of <paramref name="shell"/>, which belong to the feature</param>
        /// <param name="feature">the closed and outward oriented shell of the feature (the feature faces closed by the connection faces)</param>
        /// <param name="isGap">true for a hole, false for a part sticking out of the solid</param>
        public FeaturePart(Shell shell, IEnumerable<Face> featureFaces, Shell feature, bool isGap)
        {
            this.shell = shell;
            this.featureFaces = new HashSet<Face>(featureFaces);
            this.feature = feature;
            this.isGap = isGap;
        }

        /// <summary>
        /// Create the moving part for the feature made by <paramref name="featureFaces"/> and closed by <paramref name="connection"/>,
        /// as provided by <see cref="Shell.FeatureFromLoops"/> or <see cref="Shell.NamedFeature"/>. The faces are not modified.
        /// </summary>
        /// <param name="featureFaces">faces of a shell, which belong to the feature</param>
        /// <param name="connection">faces, which close the feature</param>
        /// <param name="isGap">true for a hole, false for a part sticking out of the solid</param>
        public static FeaturePart FromFaces(IEnumerable<Face> featureFaces, IEnumerable<Face> connection, bool isGap)
        {
            Shell shell = featureFaces.First().Owner as Shell;
            Dictionary<Edge, Edge> clonedEdges = new Dictionary<Edge, Edge>();
            Dictionary<Vertex, Vertex> clonedVertices = new Dictionary<Vertex, Vertex>();
            List<Face> faces = featureFaces.Select(f => f.Clone(clonedEdges, clonedVertices)).ToList();
            faces.AddRange(connection.Select(f => f.Clone() as Face));
            BoundingCube ext = BoundingCube.EmptyBoundingCube;
            foreach (Face face in faces) ext.MinMax(face.GetExtent(0.0));
            Shell.ConnectFaces(faces.ToArray(), Math.Max(Precision.eps, ext.Size * 1e-6));
            Shell feature = Shell.FromFaces(faces.ToArray());
            feature.AssertOutwardOrientation();
            return new FeaturePart(shell, featureFaces, feature, isGap);
        }

        public override Shell Shell => shell;

        public bool IsGap => isGap;

        public override bool IsPartOf(object bRepObject)
        {
            switch (bRepObject)
            {
                case Face face:
                    return featureFaces.Contains(face);
                case Edge edge:
                    return featureFaces.Contains(edge.PrimaryFace) || (edge.SecondaryFace != null && featureFaces.Contains(edge.SecondaryFace));
                case Vertex vertex:
                    return vertex.Edges.Any(e => IsPartOf(e));
            }
            if (IsAxis(bRepObject, out Face[] faces)) return faces.Length > 0 && faces.All(f => featureFaces.Contains(f));
            return false;
        }

        public override bool CanBeReference(object bRepObject)
        {
            if (IsAxis(bRepObject, out Face[] faces)) return !faces.Any(f => featureFaces.Contains(f));
            return !IsPartOf(bRepObject);
        }

        public override IEnumerable<IGeoObject> Preview(GeoVector offset)
        {
            Shell moved = feature.Clone() as Shell;
            moved.Modify(ModOp.Translate(offset));
            yield return moved;
        }

        /// <summary>
        /// The solids which replace the solid of <see cref="Shell"/>, when the feature is moved by <paramref name="offset"/>.
        /// The model is not changed.
        /// </summary>
        /// <returns>the resulting solids or null, if a boolean operation failed</returns>
        public Solid[] Compute(GeoVector offset)
        {
            if (!(shell.Owner is Solid solid)) return null;
            Solid featureSolid = Solid.MakeSolid(feature.Clone() as Shell);
            Solid moved = Solid.MakeSolid(feature.Clone() as Shell);
            moved.Modify(ModOp.Translate(offset));
            List<Solid> res = new List<Solid>();
            if (isGap)
            {   // fill the hole, then make the hole at the new position
                Solid filled = Solid.Unite(solid, featureSolid);
                if (filled == null) return null;
                Solid[] subtracted = Solid.Subtract(filled, moved);
                if (subtracted == null || subtracted.Length == 0) return null;
                res.AddRange(subtracted);
            }
            else
            {   // remove the boss, then add it at the new position
                Solid[] remaining = Solid.Subtract(solid, featureSolid);
                if (remaining == null || remaining.Length == 0) return null;
                Solid united = null;
                foreach (Solid part in remaining)
                {
                    if (united == null)
                    {
                        united = Solid.Unite(part, moved);
                        if (united != null) continue;
                    }
                    res.Add(part);
                }
                if (united == null) return null; // the moved boss doesn't touch the solid any more
                res.Insert(0, united);
            }
            foreach (Solid sld in res) sld.CopyAttributes(solid);
            return res.ToArray();
        }

        public override bool Apply(GeoVector offset, IFrame frame)
        {
            if (!(shell.Owner is Solid solid) || solid.Owner == null) return false;
            Solid[] res = Compute(offset);
            if (res == null) return false;
            IGeoObjectOwner owner = solid.Owner; // Model or Block
            using (frame.Project.Undo.UndoFrame)
            {
                owner.Remove(solid);
                foreach (Solid sld in res) owner.Add(sld);
            }
            return true;
        }
    }

    /// <summary>
    /// Positions a part (see <see cref="PositioningPart"/>) relative to a reference: the distance between a reference
    /// object (Bezug), which stays in place, and a reference object on the moved part is set to a new value. The part is
    /// moved along the measured connection (see <see cref="DistanceCalculator"/>).
    /// The action has two inputs for these objects, which may be preset by the constructor (e.g. the axis of a hole as the
    /// reference on the moved part), and an input for the distance.
    /// </summary>
    public class PositionAction : ConstructAction
    {
        private readonly PositioningPart part; // what is moved
        private object movingReference; // face, edge, vertex or axis of the moved part, from which the distance is measured
        private GeoPoint movingTouchingPoint; // where movingReference was touched
        private object reference; // face, edge, vertex or axis, which stays in place, to which the distance is measured
        private GeoPoint referenceTouchingPoint; // where reference was touched
        private DistanceResult measured; // the connection from reference to movingReference before the movement
        private double distance; // the new distance, the value of distanceInput

        private BRepObjectInput movingReferenceInput;
        private BRepObjectInput referenceInput;
        private LengthInput distanceInput;
        private Feedback feedback;

        /// <summary>
        /// Create the action for <paramref name="part"/>. The reference on the moved part and the reference (Bezug) may be
        /// preset, otherwise the user selects them.
        /// </summary>
        /// <param name="part">the part to move</param>
        /// <param name="movingReference">null or a face, edge, vertex or axis line of the moved part</param>
        /// <param name="movingTouchingPoint">where <paramref name="movingReference"/> was touched, null if unknown</param>
        /// <param name="reference">null or a face, edge, vertex or axis line, which stays in place</param>
        /// <param name="referenceTouchingPoint">where <paramref name="reference"/> was touched, null if unknown</param>
        public PositionAction(PositioningPart part, object movingReference = null, GeoPoint? movingTouchingPoint = null,
            object reference = null, GeoPoint? referenceTouchingPoint = null)
        {
            this.part = part;
            this.movingReference = movingReference;
            this.movingTouchingPoint = movingReference != null && movingTouchingPoint.HasValue ? movingTouchingPoint.Value : GeoPoint.Invalid;
            this.reference = reference;
            this.referenceTouchingPoint = reference != null && referenceTouchingPoint.HasValue ? referenceTouchingPoint.Value : GeoPoint.Invalid;
            feedback = new Feedback();
        }

        public override string GetID()
        {
            return "Constr.Position";
        }

        public override void OnSetAction()
        {
            base.TitleId = "Constr.Position";

            movingReferenceInput = new BRepObjectInput("Position.MovingReference");
            movingReferenceInput.MultipleInput = false;
            movingReferenceInput.MouseOverBRepObjectsEvent += OnMouseOverMovingReference;

            referenceInput = new BRepObjectInput("Position.Reference");
            referenceInput.MultipleInput = false;
            referenceInput.MouseOverBRepObjectsEvent += OnMouseOverReference;

            distanceInput = new LengthInput("Position.Distance");
            distanceInput.GetLengthEvent += () => distance;
            distanceInput.SetLengthEvent += (double val) =>
            {
                distance = val;
                return RefreshFeedback();
            };

            SetInput(movingReferenceInput, referenceInput, distanceInput);
            base.OnSetAction();

            if (movingReference != null)
            {
                movingReferenceInput.SetBRepObject(new object[] { movingReference }, movingReference);
                movingReferenceInput.Fixed = true;
            }
            if (reference != null)
            {
                referenceInput.SetBRepObject(new object[] { reference }, reference);
                referenceInput.Fixed = true;
            }
            Measure();
            if (measured != null && measured.IsValid) distanceInput.ForceValue(distance);

            feedback.Attach(CurrentMouseView);
            RefreshFeedback();
        }

        public override void OnViewsChanged()
        {
            feedback.Detach();
            feedback.Attach(CurrentMouseView);
            base.OnViewsChanged();
        }

        public override void OnDisplayChanged(DisplayChangeArg d)
        {
            RefreshFeedback(); // the size of the arrows depends on the display
            base.OnDisplayChanged(d);
        }

        public override void OnRemoveAction()
        {
            feedback.Detach();
            base.OnRemoveAction();
        }

        public override void OnDone()
        {
            GeoVector offset = Offset();
            if (offset.IsValid() && !offset.IsNullVector())
            {
                if (!part.Apply(offset, Frame))
                {
                    Frame.UIService.ShowMessageBox(StringTable.GetString("Position.Failed"), StringTable.GetString("Constr.Position"),
                        MessageBoxButtons.OK);
                }
            }
            base.OnDone();
        }

        /// <summary>
        /// The movement of the part for the current distance, invalid if there is no valid measurement.
        /// </summary>
        private GeoVector Offset()
        {
            if (measured == null || !measured.IsValid || !measured.Direction.IsValid()) return GeoVector.Invalid;
            return (distance - measured.Length) * measured.Direction;
        }

        /// <summary>
        /// The point which selects among several solutions of the distance calculation: preferably the touching point on a
        /// curved face, because it tells which side of the cylinder etc. is meant, otherwise the point on the moved part.
        /// </summary>
        private GeoPoint PreferredPoint()
        {
            bool IsCurved(object o) => o is Face f && !(f.Surface is PlaneSurface);
            if (IsCurved(reference) && !IsCurved(movingReference) && referenceTouchingPoint.IsValid) return referenceTouchingPoint;
            if (movingTouchingPoint.IsValid) return movingTouchingPoint;
            return referenceTouchingPoint;
        }

        /// <summary>
        /// Measure the connection between reference and movingReference and reset the distance to the measured value.
        /// </summary>
        private void Measure()
        {
            measured = null;
            if (reference == null || movingReference == null) return;
            measured = DistanceCalculator.Calculate(reference, movingReference, GeoVector.Invalid, PreferredPoint());
            if (measured.IsValid) distance = measured.Length;
        }

        private bool RefreshFeedback()
        {
            feedback.Clear();
            GeoVector offset = Offset();
            bool valid = offset.IsValid();
            if (!valid) offset = GeoVector.NullVector;
            feedback.FrontFaces.AddRange(part.Preview(offset).ToArray());
            IGeoObject referenceDisplay = Helper.ToGeoObject(reference);
            if (referenceDisplay != null) feedback.BackFaces.Add(Helper.ThickLines(referenceDisplay));
            if (valid)
            {
                feedback.Arrows.AddRange(FeedbackArrow.MakeLengthArrow(part.Shell, measured.StartPoint, measured.EndPoint + offset, null,
                    measured.Direction, PreferredPoint(), CurrentMouseView, FeedbackArrow.ArrowFlags.secondRed));
            }
            feedback.Refresh();
            return valid;
        }

        /// <summary>
        /// The point where the object was hit by the mouse, used to select among several solutions (e.g. the near or far
        /// side of a cylinder) and to position the dimension.
        /// </summary>
        private GeoPoint TouchingPoint(BRepObjectInput sender, object bRepObject)
        {
            int pickRadius = Frame.GetIntSetting("Select.PickRadius", 5);
            Projection.PickArea pa = CurrentMouseView.Projection.GetPickSpace(new Rectangle(sender.currentMousePoint.X - pickRadius,
                sender.currentMousePoint.Y - pickRadius, pickRadius * 2, pickRadius * 2));
            switch (bRepObject)
            {
                case Vertex vtx:
                    return vtx.Position;
                case Face face:
                    {
                        GeoPoint[] ips = face.GetLineIntersection(pa.FrontCenter, pa.Direction);
                        if (ips.Length == 0) return GeoPoint.Invalid;
                        return ips.MinBy(p => Geometry.LinePar(pa.FrontCenter, pa.Direction, p));
                    }
            }
            ICurve curve = bRepObject is Edge edge ? edge.Curve3D : bRepObject as ICurve;
            if (curve is IGeoObject go)
            {
                double z = go.Position(pa.FrontCenter, pa.Direction, 0.0);
                GeoPoint onBeam = pa.FrontCenter + z * pa.Direction;
                return curve.PointAt(curve.PositionOf(onBeam));
            }
            return GeoPoint.Invalid;
        }

        /// <summary>
        /// Select the most specific object: an axis or a vertex before an edge before a face.
        /// </summary>
        private static object BestCandidate(IEnumerable<object> candidates)
        {
            int Rank(object o)
            {
                if (o is Vertex) return 0;
                if (o is Line line && line.UserData.ContainsData("CADability.AxisOf")) return 1;
                if (o is Edge) return 2;
                return 3;
            }
            return candidates.OrderBy(Rank).FirstOrDefault();
        }

        private bool OnMouseOverMovingReference(BRepObjectInput sender, object[] bRepObjects, bool up)
        {
            object found = BestCandidate(bRepObjects.Where(o => part.IsPartOf(o)));
            if (found == null) return false;
            if (up)
            {
                sender.SetBRepObject(new object[] { found }, found);
                movingReference = found;
                movingTouchingPoint = TouchingPoint(sender, found);
                Measure();
                if (measured != null && measured.IsValid) distanceInput.ForceValue(distance);
                RefreshFeedback();
            }
            return true;
        }

        private bool OnMouseOverReference(BRepObjectInput sender, object[] bRepObjects, bool up)
        {
            // the reference must be measurable to the moving reference
            object found = null;
            GeoPoint touchingPoint = GeoPoint.Invalid;
            foreach (object candidate in bRepObjects.Where(o => part.CanBeReference(o)).OrderBy(o => o is Face ? 1 : 0))
            {
                GeoPoint tp = TouchingPoint(sender, candidate);
                if (movingReference == null)
                {
                    found = candidate;
                    touchingPoint = tp;
                    break;
                }
                GeoPoint pp = movingTouchingPoint.IsValid ? movingTouchingPoint : tp;
                if (DistanceCalculator.Calculate(candidate, movingReference, GeoVector.Invalid, pp).IsValid)
                {
                    found = candidate;
                    touchingPoint = tp;
                    break;
                }
            }
            if (found == null) return false;
            if (up)
            {
                sender.SetBRepObject(new object[] { found }, found);
                reference = found;
                referenceTouchingPoint = touchingPoint;
                Measure();
                if (measured != null && measured.IsValid) distanceInput.ForceValue(distance);
                RefreshFeedback();
            }
            return true;
        }
    }
}
