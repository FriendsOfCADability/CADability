using CADability.Curve2D;
using CADability.GeoObject;
using System;
using System.Collections.Generic;

namespace CADability
{
    /// <summary>
    /// Prepares the triangulation of a twisted ruled face: a face on a surface with straight parameter lines (the
    /// rulings) whose normal turns along them. These are a <see cref="RuledSurface"/>, a <see cref="NurbsSurface"/> that
    /// is linear in one direction (the form in which STEP files bring ruled faces), a line turned about an axis it is
    /// skew to (<see cref="SurfaceOfRevolution"/>: a hyperboloid of one sheet) and a line moved along a helix or another
    /// curve (<see cref="HelicalSurface"/>, <see cref="HelicalSweepSurface"/>, <see cref="SweptCurveSurface"/>: a helicoid).
    /// <para>
    /// The outline of such a face has its points on the two curves, and <see cref="Triangulation"/> connects them with
    /// triangles that span the whole ruling. The edges of these triangles are close to the surface, a ruling is even exact,
    /// but the triangles are not: the normal of the surface turns along the ruling, by up to 180 degrees, and a flat triangle
    /// has only one. The triangles overlap or fold over their neighbours, and the triangulated area is too large, the more
    /// the stronger the twist. Splitting the inner edges does not help, the triangles at the border keep their border edge,
    /// which is never split, and become slivers.
    /// </para>
    /// <para>
    /// So the face is cut across the rulings into strips in which the normal turns by a limited angle, and each strip is
    /// triangulated on its own. The cuts are sampled like an edge would be: by the deflection and by the turn of the normal.
    /// The points of the outline stay as they are, the cuts only add points where they cross it. A face without twist
    /// (a developable surface: cylinder, cone, tangent surface, or a plane) is not cut and triangulates as before.
    /// </para>
    /// <para>
    /// A NURBS surface that is linear with several spans has rulings with kinks at the inner knots. It is a ruled surface
    /// from knot to knot, and its twist is measured there. Where it has a kink, the face is cut exactly along it, also when
    /// there is no twist: a triangle that spans a kink does not follow it either. The same holds for a polyline or a path
    /// of lines that is turned about an axis or moved along a curve: each of its segments is a ruling, and the corners
    /// between them are the kinks.
    /// </para>
    /// <para>
    /// A NURBS surface that is linear in both directions has rulings in both, and kinks at the knots of both. One
    /// direction is taken for the rulings and the strips, and the face is cut along the kinks at the knots of the other
    /// direction as well (the cross kinks), so that every triangle lies within one patch between the knots.
    /// </para>
    /// </summary>
    internal static class RuledFaceStrips
    {
        /// <summary>Number of rulings on which the twist of the surface is measured.</summary>
        private const int CrossSamples = 9;
        /// <summary>Upper limit for the number of strips of a face.</summary>
        private const int MaxStrips = 256;
        /// <summary>Limit for bisecting a cut between two points of the outline: at most 2^10 segments.</summary>
        private const int MaxCutDepth = 10;
        /// <summary>The largest deflection of a chord of a cut, as a part of the height of the strips beside it.</summary>
        private const double MaxTilt = 1.0 / 8.0;
        /// <summary>The narrowest strip does not make a cut finer than this part of the precision.</summary>
        private const double MinCutPrecision = 1.0 / 16.0;

        /// <summary>
        /// The angle by which the normal may turn along a ruling within one strip, and between two points of a cut: the
        /// angle between two points of a circle as large as the face that is approximated with <paramref name="precision"/>.
        /// A twisted face gets rows of triangles as a cylinder of its size gets columns.
        /// </summary>
        private static double MaxTwist(double precision, double size)
        {
            if (size <= 0.0 || precision <= 0.0) return double.MaxValue;
            return 4.0 * Math.Sqrt(precision / size);
        }

        /// <summary>The surface and the direction of its rulings; a point is addressed by its position across (c) and along (r) the rulings.</summary>
        private readonly struct Frame
        {
            private readonly ISurface surface;
            private readonly bool ruledInV;
            public Frame(ISurface surface, bool ruledInV)
            {
                this.surface = surface;
                this.ruledInV = ruledInV;
            }
            public GeoPoint2D ToFrame(GeoPoint2D uv) { return ruledInV ? uv : new GeoPoint2D(uv.y, uv.x); }
            public GeoPoint2D ToUv(double c, double r) { return ruledInV ? new GeoPoint2D(c, r) : new GeoPoint2D(r, c); }
            /// <summary>The normal of the surface, not normalized; the null vector where the surface is singular.</summary>
            public GeoVector Normal(double c, double r, out GeoPoint location)
            {
                surface.DerivativeAt(ToUv(c, r), out location, out GeoVector du, out GeoVector dv);
                GeoVector n = du ^ dv;
                if (n.Length <= 1e-12 * du.Length * dv.Length) return GeoVector.NullVector;
                return n;
            }
            public GeoPoint Point(double c, double r) { return surface.PointAt(ToUv(c, r)); }
            public double MaxDist(double c1, double c2, double r)
            {
                return surface.MaxDist(ToUv(c1, r), ToUv(c2, r), out _);
            }
        }

        private static double Angle(GeoVector a, GeoVector b)
        {
            if (a.IsNullVector() || b.IsNullVector()) return 0.0; // a singular point of the surface says nothing
            return Math.Atan2((a ^ b).Length, a * b);
        }

        /// <summary>The normals on the rulings at <paramref name="cs"/> at the position <paramref name="r"/> along the rulings.</summary>
        private static GeoVector[] Normals(Frame frame, double[] cs, double r, ref BoundingBox extent)
        {
            GeoVector[] res = new GeoVector[cs.Length];
            for (int i = 0; i < cs.Length; i++)
            {
                res[i] = frame.Normal(cs[i], r, out GeoPoint location);
                extent.MinMax(location);
            }
            return res;
        }

        private static double Twist(GeoVector[] a, GeoVector[] b)
        {
            double res = 0.0;
            for (int i = 0; i < a.Length; i++) res = Math.Max(res, Angle(a[i], b[i]));
            return res;
        }

        /// <summary>An interval along the rulings and the angle by which the normal turns in it.</summary>
        private struct Interval
        {
            public double from, to, twist;
        }

        private static void CollectIntervals(Frame frame, double[] cs, double r1, GeoVector[] n1, double r2, GeoVector[] n2, double maxTwist, int depth, List<Interval> res, ref BoundingBox extent)
        {
            double twist = Twist(n1, n2);
            if (twist > maxTwist / 2.0 && depth < 8)
            {
                double rm = (r1 + r2) / 2.0;
                GeoVector[] nm = Normals(frame, cs, rm, ref extent);
                CollectIntervals(frame, cs, r1, n1, rm, nm, maxTwist, depth + 1, res, ref extent);
                CollectIntervals(frame, cs, rm, nm, r2, n2, maxTwist, depth + 1, res, ref extent);
            }
            else
            {
                res.Add(new Interval { from = r1, to = r2, twist = twist });
            }
        }

        /// <summary>
        /// The direction of the rulings of <paramref name="surface"/>, when it is a surface this class handles: a surface
        /// with a parameter direction in which all parameter lines are straight, or straight piece by piece.
        /// <paramref name="knots"/> are the positions along the rulings at which a ruling may have a kink (the inner knots
        /// of a NURBS surface that is linear with several spans, the corners of a polyline that is turned or moved), or
        /// null when the rulings are straight from end to end. <paramref name="crossKnots"/> are the positions across the
        /// rulings at which the surface may have a kink that is a straight line as well (the inner knots of the other
        /// direction of a NURBS surface that is linear in both), or null.
        /// </summary>
        private static bool IsRuled(ISurface surface, out bool ruledInV, out double[] knots, out double[] crossKnots)
        {
            ruledInV = true;
            knots = null;
            crossKnots = null;
            if (surface is RuledSurface) return true;
            if (surface is NurbsSurface nurbs)
            {
                if (nurbs.VDegree == 1 && nurbs.Poles.GetLength(1) == 2)
                {   // linear with a single span: straight lines from one side to the other
                    if (nurbs.UDegree == 1 && nurbs.Poles.GetLength(0) > 2) crossKnots = InnerKnots(nurbs.UKnots);
                    return true;
                }
                if (nurbs.UDegree == 1 && nurbs.Poles.GetLength(0) == 2)
                {
                    ruledInV = false;
                    if (nurbs.VDegree == 1) crossKnots = InnerKnots(nurbs.VKnots);
                    return true;
                }
                // linear with several spans: a ruled surface from knot to knot
                if (nurbs.VDegree == 1)
                {
                    knots = InnerKnots(nurbs.VKnots);
                    if (nurbs.UDegree == 1) crossKnots = InnerKnots(nurbs.UKnots);
                    return true;
                }
                if (nurbs.UDegree == 1)
                {
                    ruledInV = false;
                    knots = InnerKnots(nurbs.UKnots);
                    return true;
                }
                return false;
            }
            // a line that is turned about an axis: a hyperboloid of one sheet when the line is skew to the axis
            if (surface is SurfaceOfRevolution revolution)
            {
                if (!StraightPieces(revolution.BasisCurve, out knots)) return false;
                ToParameters(knots, revolution.ToParameter);
                return true;
            }
            // a line that is moved along a helix: a helicoid
            if (surface is HelicalSurface helical)
            {
                if (!StraightPieces(helical.BasisCurve2D, out knots)) return false;
                ToParameters(knots, helical.ToParameter);
                return true;
            }
            if (surface is HelicalSweepSurface helicalSweep)
            {
                ruledInV = false;
                return StraightPieces(helicalSweep.Curve, out knots);
            }
            // a line that is moved along a curve
            if (surface is SweptCurveSurface swept)
            {
                ruledInV = false;
                return StraightPieces(swept.Profile, out knots);
            }
            return false;
        }

        /// <summary>
        /// True, when <paramref name="curve"/> consists of straight pieces only: a line, a polyline or a path of such
        /// curves. <paramref name="corners"/> are the positions (from 0 to 1, ascending) at which one piece ends and the
        /// next one begins, or null for a single line.
        /// </summary>
        internal static bool StraightPieces(ICurve curve, out double[] corners)
        {
            corners = null;
            if (curve is Line) return true;
            List<double> res = new List<double>();
            bool straight = StraightPieces(curve, 0.0, 1.0, res);
            corners = straight && res.Count > 0 ? res.ToArray() : null;
            return straight;
        }

        /// <summary>
        /// Adds the corners of <paramref name="curve"/>, which covers the positions from <paramref name="from"/> on over
        /// <paramref name="length"/>, to <paramref name="corners"/>. The positions are those of <see cref="ICurve.PointAt"/>:
        /// the segments of a polyline and the curves of a path cover equal parts of the position, whatever their lengths.
        /// </summary>
        private static bool StraightPieces(ICurve curve, double from, double length, List<double> corners)
        {
            if (curve is Line) return true;
            if (curve is Polyline polyline)
            {
                int n = polyline.IsClosed ? polyline.PointCount : polyline.PointCount - 1;
                if (n < 1) return false;
                for (int i = 1; i < n; i++) corners.Add(from + i * length / n);
                return true;
            }
            if (curve is Path path)
            {
                int n = path.CurveCount;
                if (n < 1) return false;
                for (int i = 0; i < n; i++)
                {
                    if (i > 0) corners.Add(from + i * length / n);
                    if (!StraightPieces(path.Curve(i), from + i * length / n, length / n, corners)) return false;
                }
                return true;
            }
            return false;
        }

        /// <summary>
        /// The same for a curve in 2d. Here the positions are those of <see cref="ICurve2D.PointAt"/>: the curves of a
        /// <see cref="Path2D"/> cover equal parts of the position, the segments of a <see cref="Polyline2D"/> parts
        /// according to their lengths.
        /// </summary>
        internal static bool StraightPieces(ICurve2D curve, out double[] corners)
        {
            corners = null;
            if (curve is Line2D) return true;
            List<double> res = new List<double>();
            bool straight = StraightPieces(curve, 0.0, 1.0, res);
            corners = straight && res.Count > 0 ? res.ToArray() : null;
            return straight;
        }

        private static bool StraightPieces(ICurve2D curve, double from, double length, List<double> corners)
        {
            if (curve is Line2D) return true;
            if (curve is Polyline2D polyline)
            {
                GeoPoint2D[] vertex = polyline.Vertex;
                double total = polyline.Length;
                if (vertex.Length < 2 || total <= 0.0) return false;
                double sum = 0.0;
                for (int i = 1; i < vertex.Length - 1; i++)
                {
                    sum += vertex[i] | vertex[i - 1];
                    corners.Add(from + sum / total * length);
                }
                return true;
            }
            if (curve is Path2D path)
            {
                ICurve2D[] subCurves = path.SubCurves;
                int n = subCurves.Length;
                if (n < 1) return false;
                for (int i = 0; i < n; i++)
                {
                    if (i > 0) corners.Add(from + i * length / n);
                    if (!StraightPieces(subCurves[i], from + i * length / n, length / n, corners)) return false;
                }
                return true;
            }
            return false;
        }

        /// <summary>Replaces the positions on a curve by the parameters of the surface along this curve, in ascending order.</summary>
        private static void ToParameters(double[] positions, Func<double, double> toParameter)
        {
            if (positions == null) return;
            for (int i = 0; i < positions.Length; i++) positions[i] = toParameter(positions[i]);
            Array.Sort(positions);
        }

        /// <summary>The knots without the first and the last one, each of them once.</summary>
        private static double[] InnerKnots(double[] knots)
        {
            List<double> res = new List<double>();
            for (int i = 1; i < knots.Length - 1; i++)
            {
                if (knots[i] > knots[0] && knots[i] < knots[knots.Length - 1] && (res.Count == 0 || knots[i] > res[res.Count - 1])) res.Add(knots[i]);
            }
            return res.ToArray();
        }

        /// <summary>A part of the face between two positions along the rulings in which the rulings are straight, and the normals at its two ends.</summary>
        private struct Span
        {
            public double from, to;
            public GeoVector[] nFrom, nTo;
        }

        /// <summary>
        /// True, when the surface has a kink between two spans that a strip must not contain: the normal jumps by more than
        /// half of what it may turn within a strip.
        /// </summary>
        private static bool IsKink(Span lower, Span upper, double maxTwist)
        {
            return Twist(lower.nTo, upper.nFrom) > maxTwist / 2.0;
        }

        /// <summary>
        /// The parts of the extent of the face in which the rulings are straight: the whole extent, or the parts between the
        /// <paramref name="knots"/>. At a knot the surface may have a kink, so the normals are taken a little inside the
        /// part they belong to.
        /// </summary>
        private static List<Span> Spans(Frame frame, double[] cs, BoundingRect ext, double[] knots, ref BoundingBox extent)
        {
            List<double> limits = new List<double> { ext.Bottom };
            double tolerance = ext.Height * 1e-6;
            if (knots != null)
            {
                for (int i = 0; i < knots.Length; i++)
                {
                    if (knots[i] - limits[limits.Count - 1] > tolerance && ext.Top - knots[i] > tolerance) limits.Add(knots[i]);
                }
            }
            limits.Add(ext.Top);
            List<Span> res = new List<Span>(limits.Count - 1);
            for (int i = 0; i < limits.Count - 1; i++)
            {
                double inside = (limits[i + 1] - limits[i]) * 1e-7;
                res.Add(new Span
                {
                    from = limits[i],
                    to = limits[i + 1],
                    nFrom = Normals(frame, cs, i == 0 ? limits[i] : limits[i] + inside, ref extent),
                    nTo = Normals(frame, cs, i == limits.Count - 2 ? limits[i + 1] : limits[i + 1] - inside, ref extent)
                });
            }
            return res;
        }

        /// <summary>
        /// Cuts the outline and the holes of a face (<paramref name="polylines"/>, in the parameter space of
        /// <paramref name="surface"/>) across the rulings into strips, when the surface is ruled and its normal turns
        /// along the rulings by more than a strip may have. Returns the regions to triangulate, each with its outline
        /// first and its holes following, or null when the face is to be triangulated as a whole: the surface is not ruled,
        /// has no twist to speak of, or the polygons are not as simple as expected.
        /// </summary>
        /// <param name="polylines">the outline (counterclockwise) and the holes of the face</param>
        /// <param name="surface">the surface of the face</param>
        /// <param name="precision">the precision the edges of the face are approximated with</param>
        public static GeoPoint2D[][][] Split(GeoPoint2D[][] polylines, ISurface surface, double precision)
        {
            if (polylines == null || polylines.Length == 0 || polylines[0].Length < 3) return null;
            if (!IsRuled(surface, out bool ruledInV, out double[] knots, out double[] crossKnots)) return null;
            try
            {
                Frame frame = new Frame(surface, ruledInV);
                GeoPoint2D[][] loops = Loops(frame, polylines, out BoundingRect ext);
                if (loops == null) return null;

                double[] cs = new double[CrossSamples];
                for (int i = 0; i < cs.Length; i++) cs[i] = ext.Left + i * ext.Width / (cs.Length - 1);
                // The normal of a ruled surface turns in one direction along a ruling, by less than 180 degrees, so the
                // normals at the two ends tell whether there is any twist. This is all that is computed for most faces.
                // Where the rulings have kinks, this holds from kink to kink. A kink is no twist, but the face is cut along it.
                BoundingBox extent = BoundingBox.Empty;
                List<Span> spans = Spans(frame, cs, ext, knots, ref extent);
                double maxTwist = MaxTwist(precision, extent.DiagonalLength);
                double twist = 0.0;
                for (int i = 0; i < spans.Count; i++) twist += Twist(spans[i].nFrom, spans[i].nTo);
                bool kinked = false;
                for (int i = 0; i + 1 < spans.Count && !kinked; i++) kinked = IsKink(spans[i], spans[i + 1], maxTwist);
                double[] crossKinks = crossKnots == null ? null : CrossKinks(frame, crossKnots, ext, spans, maxTwist);
                if (twist <= maxTwist && !kinked && crossKinks == null) return null;

                GeoPoint2D[][][] regions = null;
                if (twist > maxTwist || kinked)
                {
                    double[] levels = Levels(frame, cs, ext, spans, maxTwist, loops, out bool[] onKink);
                    if (levels.Length > 0)
                    {
                        regions = Cut(frame, loops, polylines, levels, onKink, crossKinks, ext, ext.Height * 1e-6, ext.Width * 1e-7, precision, maxTwist);
                        if (regions == null) return null;
                    }
                }
                if (crossKinks == null) return regions;
                // The cuts along the kinks across the rulings. They start and end in the points that the strips have on these
                // kinks, so the regions on both sides of a cut between two strips still have the same points there.
                GeoPoint2D[][][] patches = CutAcross(new Frame(surface, !ruledInV), regions ?? new GeoPoint2D[][][] { polylines }, crossKinks, ext.Width * 1e-6, precision, maxTwist);
                if (regions == null && patches != null && patches.Length < 2) return null; // nothing was cut
                return patches ?? regions;
            }
            catch (Exception ex) when (ex is ApplicationException || ex is ArithmeticException || ex is IndexOutOfRangeException)
            {   // a surface that cannot be evaluated here: triangulate the face as a whole
                return null;
            }
        }

        /// <summary>
        /// The polygons in a frame of the rulings: x across, y along the rulings; the outline counterclockwise, the holes
        /// clockwise, so that the face is on the left side of each segment. <paramref name="ext"/> is the extent of the
        /// outline. Null, when a polygon has less than three points or the outline has no extent.
        /// </summary>
        private static GeoPoint2D[][] Loops(Frame frame, GeoPoint2D[][] polylines, out BoundingRect ext)
        {
            GeoPoint2D[][] loops = new GeoPoint2D[polylines.Length][];
            ext = BoundingRect.EmptyBoundingRect;
            for (int i = 0; i < polylines.Length; i++)
            {
                loops[i] = new GeoPoint2D[polylines[i].Length];
                for (int j = 0; j < loops[i].Length; j++) loops[i][j] = frame.ToFrame(polylines[i][j]);
                if (loops[i].Length < 3) return null;
                if ((GeoPoint2D.Area(loops[i]) > 0) != (i == 0)) Array.Reverse(loops[i]);
            }
            for (int j = 0; j < loops[0].Length; j++) ext.MinMax(loops[0][j]);
            if (ext.Width <= 0.0 || ext.Height <= 0.0) return null;
            return loops;
        }

        /// <summary>
        /// The positions across the rulings, out of <paramref name="crossKnots"/>, at which the surface has a kink within
        /// the extent of the face: the normal jumps by more than half of what it may turn within a strip (as in
        /// <see cref="IsKink"/>). It is compared a little before and behind the knot, at the ends and in the middle of each
        /// of the <paramref name="spans"/>. Null, when there is no such kink.
        /// </summary>
        private static double[] CrossKinks(Frame frame, double[] crossKnots, BoundingRect ext, List<Span> spans, double maxTwist)
        {
            List<double> res = null;
            double tolerance = ext.Width * 1e-6;
            double beside = ext.Width * 1e-7;
            for (int i = 0; i < crossKnots.Length; i++)
            {
                double c = crossKnots[i];
                if (c - ext.Left <= tolerance || ext.Right - c <= tolerance) continue;
                bool kink = false;
                for (int j = 0; j < spans.Count && !kink; j++)
                {
                    double inside = (spans[j].to - spans[j].from) * 1e-7;
                    double[] rs = { spans[j].from + inside, (spans[j].from + spans[j].to) / 2.0, spans[j].to - inside };
                    for (int k = 0; k < rs.Length && !kink; k++)
                    {
                        kink = Angle(frame.Normal(c - beside, rs[k], out _), frame.Normal(c + beside, rs[k], out _)) > maxTwist / 2.0;
                    }
                }
                if (!kink) continue;
                if (res == null) res = new List<double>();
                res.Add(c);
            }
            return res?.ToArray();
        }

        /// <summary>
        /// Cuts the <paramref name="regions"/> (each with its outline and its holes, in the parameter space of the surface)
        /// along the kinks at the positions <paramref name="kinks"/>. <paramref name="frame"/> is the frame in which these
        /// kinks are positions along y. Returns null, when a region cannot be cut.
        /// </summary>
        private static GeoPoint2D[][][] CutAcross(Frame frame, GeoPoint2D[][][] regions, double[] kinks, double tolerance, double precision, double maxTwist)
        {
            List<GeoPoint2D[][]> res = new List<GeoPoint2D[][]>();
            for (int i = 0; i < regions.Length; i++)
            {
                GeoPoint2D[][] loops = Loops(frame, regions[i], out BoundingRect ext);
                if (loops == null) return null;
                List<double> levels = new List<double>();
                for (int j = 0; j < kinks.Length; j++)
                {
                    if (kinks[j] - ext.Bottom > tolerance && ext.Top - kinks[j] > tolerance) levels.Add(kinks[j]);
                }
                if (levels.Count == 0)
                {
                    res.Add(regions[i]);
                    continue;
                }
                bool[] onKink = new bool[levels.Count];
                for (int j = 0; j < onKink.Length; j++) onKink[j] = true;
                GeoPoint2D[][][] cut = Cut(frame, loops, regions[i], levels.ToArray(), onKink, null, ext, tolerance, 0.0, precision, maxTwist);
                if (cut == null) return null;
                res.AddRange(cut);
            }
            return res.ToArray();
        }

        /// <summary>
        /// The positions along the rulings at which the face is cut, so that the normal turns by at most
        /// <paramref name="maxTwist"/> between two of them. No cut goes through a vertex of the polygons, except the cuts
        /// along a kink of the rulings (<paramref name="onKink"/>): where the surface has a kink between two
        /// <paramref name="spans"/>, the face is cut exactly there, so that no triangle spans the kink.
        /// </summary>
        private static double[] Levels(Frame frame, double[] cs, BoundingRect ext, List<Span> spans, double maxTwist, GeoPoint2D[][] loops, out bool[] onKink)
        {
            List<double> vertexPositions = new List<double>();
            for (int i = 0; i < loops.Length; i++)
            {
                for (int j = 0; j < loops[i].Length; j++) vertexPositions.Add(loops[i][j].y);
            }
            vertexPositions.Sort();
            double tolerance = ext.Height * 1e-6;
            List<double> res = new List<double>();
            List<bool> kinks = new List<bool>();
            int first = 0;
            while (first < spans.Count)
            {   // the spans up to the next kink are cut like a single one
                int last = first;
                while (last + 1 < spans.Count && !IsKink(spans[last], spans[last + 1], maxTwist)) ++last;
                LevelsBetweenKinks(frame, cs, spans, first, last, maxTwist, vertexPositions, tolerance, res);
                while (kinks.Count < res.Count) kinks.Add(false);
                if (last + 1 < spans.Count)
                {
                    res.Add(spans[last].to);
                    kinks.Add(true);
                }
                first = last + 1;
            }
            onKink = kinks.ToArray();
            return res.ToArray();
        }

        /// <summary>
        /// Adds the positions at which the <paramref name="spans"/> from <paramref name="first"/> to <paramref name="last"/>
        /// are cut to <paramref name="res"/>.
        /// </summary>
        private static void LevelsBetweenKinks(Frame frame, double[] cs, List<Span> spans, int first, int last, double maxTwist, List<double> vertexPositions, double tolerance, List<double> res)
        {
            double bottom = spans[first].from, top = spans[last].to;
            // the turn of the normal is not uniform along the rulings: measure it in intervals that are bisected where it is large
            List<Interval> intervals = new List<Interval>();
            BoundingBox unused = BoundingBox.Empty;
            int startIntervals = first == last ? 4 : 1;
            for (int s = first; s <= last; s++)
            {
                double r1 = spans[s].from;
                GeoVector[] n1 = spans[s].nFrom;
                for (int i = 1; i <= startIntervals; i++)
                {
                    double r2 = i == startIntervals ? spans[s].to : spans[s].from + i * (spans[s].to - spans[s].from) / startIntervals;
                    GeoVector[] n2 = i == startIntervals ? spans[s].nTo : Normals(frame, cs, r2, ref unused);
                    CollectIntervals(frame, cs, r1, n1, r2, n2, maxTwist, 0, intervals, ref unused);
                    r1 = r2;
                    n1 = n2;
                }
            }
            double total = 0.0;
            for (int i = 0; i < intervals.Count; i++) total += intervals[i].twist;
            int strips = Math.Min(MaxStrips, (int)Math.Ceiling(total / maxTwist));
            if (strips < 2) return;
            double perStrip = total / strips;
            List<double> levels = new List<double>();
            double sum = 0.0;
            double next = perStrip;
            for (int i = 0; i < intervals.Count && levels.Count < strips - 1; i++)
            {
                while (intervals[i].twist > 0.0 && sum + intervals[i].twist >= next && levels.Count < strips - 1)
                {
                    levels.Add(intervals[i].from + (next - sum) / intervals[i].twist * (intervals[i].to - intervals[i].from));
                    next += perStrip;
                }
                sum += intervals[i].twist;
            }
            // a cut must not go through a vertex of a polygon, or close to one: it would leave a sliver or an ambiguous crossing
            double previous = bottom;
            for (int i = 0; i < levels.Count; i++)
            {
                double lower = i == 0 ? bottom : levels[i - 1];
                double upper = i == levels.Count - 1 ? top : levels[i + 1];
                double window = Math.Min(levels[i] - lower, upper - levels[i]) / 4.0;
                if (ClearOfVertices(vertexPositions, levels[i], window, tolerance, out double level)
                    && level - previous > tolerance && top - level > tolerance)
                {
                    res.Add(level);
                    previous = level;
                }
            }
        }

        /// <summary>
        /// Finds the position closest to <paramref name="level"/>, within <paramref name="window"/>, which is at least
        /// <paramref name="tolerance"/> away from all <paramref name="sorted"/> positions.
        /// </summary>
        private static bool ClearOfVertices(List<double> sorted, double level, double window, double tolerance, out double res)
        {
            res = level;
            int ind = sorted.BinarySearch(level);
            if (ind < 0) ind = ~ind; // the first position above level
            bool isClear(double l, int above)
            {
                return (above >= sorted.Count || sorted[above] - l >= tolerance) && (above == 0 || l - sorted[above - 1] >= tolerance);
            }
            if (isClear(level, ind) && (ind >= sorted.Count || sorted[ind] != level)) return true;
            // the middle of the gaps between the vertices around level
            double best = double.MaxValue;
            for (int i = Math.Max(1, ind - 8); i < Math.Min(sorted.Count, ind + 9); i++)
            {
                if (sorted[i] - sorted[i - 1] < 2.0 * tolerance) continue;
                double middle = (sorted[i] + sorted[i - 1]) / 2.0;
                if (Math.Abs(middle - level) < Math.Min(window, best))
                {
                    best = Math.Abs(middle - level);
                    res = middle;
                }
            }
            return best < double.MaxValue;
        }

        /// <summary>A point of a polygon, or the point at which a segment of the polygon crosses a cut.</summary>
        private class Node
        {
            public GeoPoint2D p; // in the frame of the rulings
            public int level = -1; // the cut this point is on
            public bool upward; // the polygon crosses the cut in the direction of the rulings
            public double slope; // the way of the polygon across the rulings per way along them, where it crosses the cut
            public Node next; // the following point of the polygon
            public Node partner; // the other end of the piece of the cut inside the face
            public GeoPoint2D[] cut; // the points between this node and partner, in this direction
            public bool visited;
        }

        /// <summary>
        /// The position of <paramref name="y"/> along the rulings as the cuts see it: a point of a polygon that lies on a
        /// kink of the rulings, where the face is cut, is taken as exactly on that cut.
        /// </summary>
        private static double Snapped(double y, double[] levels, bool[] onKink, double tolerance)
        {
            for (int i = 0; i < levels.Length; i++)
            {
                if (onKink[i] && Math.Abs(y - levels[i]) < tolerance) return levels[i];
            }
            return y;
        }

        /// <summary>
        /// Cuts the polygons <paramref name="loops"/> (in the <paramref name="frame"/>; <paramref name="polylines"/> are the
        /// same in the parameter space of the surface) at the positions <paramref name="levels"/> along y, see
        /// <see cref="Split"/>. A point of a polygon that is closer than <paramref name="tolerance"/> to a cut along a kink
        /// (<paramref name="onKink"/>) is taken as on it. <paramref name="breaks"/> are positions along x at which the
        /// surface has a kink that the cuts cross, or null: a cut gets a point exactly there, and is sampled from kink to
        /// kink, with the normals taken <paramref name="beside"/> the kink.
        /// </summary>
        private static GeoPoint2D[][][] Cut(Frame frame, GeoPoint2D[][] loops, GeoPoint2D[][] polylines, double[] levels, bool[] onKink, double[] breaks, BoundingRect ext, double tolerance, double beside, double precision, double maxTwist)
        {
            bool cutsAtKinks = Array.IndexOf(onKink, true) >= 0;
            List<Node>[] onLevel = new List<Node>[levels.Length];
            for (int i = 0; i < levels.Length; i++) onLevel[i] = new List<Node>();
            List<Node> crossings = new List<Node>();
            List<int> uncut = new List<int>(); // the polygons that no cut crosses, these are holes
            for (int i = 0; i < loops.Length; i++)
            {
                Node first = null, last = null;
                bool crossed = false;
                void append(Node n)
                {
                    if (first == null) first = n;
                    else last.next = n;
                    last = n;
                }
                for (int j = 0; j < loops[i].Length; j++)
                {
                    GeoPoint2D a = loops[i][j];
                    GeoPoint2D b = loops[i][(j + 1) % loops[i].Length];
                    append(new Node { p = a });
                    // A cut along a kink goes through the points that the polygons have on the kink. Such a point counts as
                    // above the cut, as if the cut were a little below it, and the polygon crosses the cut in this point.
                    double ay = cutsAtKinks ? Snapped(a.y, levels, onKink, tolerance) : a.y;
                    double by = cutsAtKinks ? Snapped(b.y, levels, onKink, tolerance) : b.y;
                    if (ay == by) continue;
                    bool upward = by > ay;
                    // the cuts between a and b, in the order in which the segment crosses them
                    int lo = FirstAbove(levels, Math.Min(ay, by));
                    int hi = FirstAbove(levels, Math.Max(ay, by)); // levels[lo..hi-1] are crossed
                    for (int k = 0; k < hi - lo; k++)
                    {
                        int l = upward ? lo + k : hi - 1 - k;
                        Node n;
                        if (levels[l] == by) n = new Node { p = b, level = l, upward = upward };
                        else if (levels[l] == ay) n = new Node { p = a, level = l, upward = upward };
                        else
                        {
                            double x = a.x + (levels[l] - a.y) / (b.y - a.y) * (b.x - a.x);
                            n = new Node { p = new GeoPoint2D(x, levels[l]), level = l, upward = upward };
                        }
                        n.slope = (b.x - a.x) / (by - ay);
                        append(n);
                        onLevel[l].Add(n);
                        crossings.Add(n);
                        crossed = true;
                    }
                }
                last.next = first;
                if (!crossed)
                {
                    if (i == 0) return null; // each cut crosses the outline
                    uncut.Add(i);
                }
            }
            // the pieces of the cuts inside the face: from a crossing downward to the next crossing upward
            for (int l = 0; l < levels.Length; l++)
            {
                List<Node> nodes = onLevel[l];
                if ((nodes.Count & 1) != 0) return null;
                // Where a polygon touches a cut along a kink from below, it crosses it twice in the same point. The cut is
                // taken as a little below this point, and there the crossing with the larger slope is the left one.
                nodes.Sort((n1, n2) => n1.p.x != n2.p.x ? n1.p.x.CompareTo(n2.p.x) : n2.slope.CompareTo(n1.slope));
                for (int i = 0; i < nodes.Count; i += 2)
                {
                    Node left = nodes[i], right = nodes[i + 1];
                    if (left.upward || !right.upward) return null; // the polygons overlap or are not oriented as expected
                    List<GeoPoint2D> cut = new List<GeoPoint2D>();
                    if (right.p.x - left.p.x > 0.0)
                    {
                        GeoVector nl = frame.Normal(left.p.x, levels[l], out _);
                        GeoVector nr = frame.Normal(right.p.x, levels[l], out _);
                        double below = l == 0 ? ext.Bottom : levels[l - 1];
                        double above = l == levels.Length - 1 ? ext.Top : levels[l + 1];
                        double from = left.p.x;
                        if (breaks != null)
                        {
                            for (int k = 0; k < breaks.Length; k++)
                            {
                                if (breaks[k] - left.p.x <= 2.0 * beside || right.p.x - breaks[k] <= 2.0 * beside) continue;
                                GeoVector nb = frame.Normal(breaks[k] - beside, levels[l], out _);
                                SampleCut(frame, from, nl, breaks[k], nb, levels[l], below, above, precision, maxTwist, 0, cut);
                                cut.Add(new GeoPoint2D(breaks[k], levels[l]));
                                from = breaks[k];
                                nl = frame.Normal(breaks[k] + beside, levels[l], out _);
                            }
                        }
                        SampleCut(frame, from, nl, right.p.x, nr, levels[l], below, above, precision, maxTwist, 0, cut);
                    }
                    left.partner = right;
                    left.cut = cut.ToArray();
                    right.partner = left;
                    cut.Reverse();
                    right.cut = cut.ToArray();
                }
            }
            // The regions: follow a polygon up to the point at which it leaves the strip, go along the cut to the point at
            // which a polygon enters the strip again, and so on. The face is on the left side, so each region is
            // surrounded counterclockwise.
            List<List<GeoPoint2D>> outlines = new List<List<GeoPoint2D>>();
            foreach (Node start in crossings)
            {
                if (start.visited) continue;
                List<GeoPoint2D> outline = new List<GeoPoint2D>();
                Node n = start;
                int limit = 0;
                do
                {
                    n.visited = true;
                    outline.Add(n.p);
                    for (n = n.next; n.level < 0; n = n.next) outline.Add(n.p);
                    outline.Add(n.p);
                    outline.AddRange(n.cut);
                    n = n.partner;
                    if (++limit > crossings.Count) return null;
                } while (n != start);
                if (cutsAtKinks)
                {   // a point of a polygon on a cut is there twice: as the point and as the crossing
                    for (int i = outline.Count - 1; i >= 0 && outline.Count > 1; i--)
                    {
                        GeoPoint2D following = outline[(i + 1) % outline.Count];
                        if (outline[i].x == following.x && outline[i].y == following.y) outline.RemoveAt(i);
                    }
                    if (outline.Count < 3) continue; // the tip of a polygon that touches a cut
                }
                outlines.Add(outline);
            }
            // the holes inside a strip belong to the region that surrounds them
            List<GeoPoint2D[]>[] regions = new List<GeoPoint2D[]>[outlines.Count];
            for (int i = 0; i < outlines.Count; i++)
            {
                GeoPoint2D[] outline = new GeoPoint2D[outlines[i].Count];
                for (int j = 0; j < outline.Length; j++) outline[j] = frame.ToUv(outlines[i][j].x, outlines[i][j].y);
                if (GeoPoint2D.Area(outline) < 0) Array.Reverse(outline); // the frame is mirrored when the rulings go along u
                regions[i] = new List<GeoPoint2D[]> { outline };
            }
            foreach (int hole in uncut)
            {
                int inside = -1;
                int probe = 0; // a point of the hole that is not on a cut
                if (cutsAtKinks)
                {
                    while (probe < loops[hole].Length - 1 && Array.IndexOf(levels, Snapped(loops[hole][probe].y, levels, onKink, tolerance)) >= 0) ++probe;
                }
                for (int i = 0; i < outlines.Count && inside < 0; i++)
                {
                    if (IsInside(outlines[i], loops[hole][probe])) inside = i;
                }
                if (inside < 0) return null;
                regions[inside].Add(polylines[hole]);
            }
            GeoPoint2D[][][] res = new GeoPoint2D[regions.Length][][];
            for (int i = 0; i < regions.Length; i++) res[i] = regions[i].ToArray();
            return res;
        }

        /// <summary>The index of the first of the ascending <paramref name="levels"/> above <paramref name="position"/>.</summary>
        private static int FirstAbove(double[] levels, double position)
        {
            int res = 0;
            while (res < levels.Length && levels[res] <= position) ++res;
            return res;
        }

        /// <summary>
        /// Adds the points between <paramref name="c1"/> and <paramref name="c2"/> on the cut at <paramref name="r"/>:
        /// as many as are needed to keep the polygon within <paramref name="precision"/> from the surface and the turn
        /// of the normal between two points below <paramref name="maxTwist"/>. A straight line of the surface needs the
        /// second condition: where the surface is twisted, the normal turns along it as well. Where the strips beside
        /// the cut (they reach to <paramref name="below"/> and <paramref name="above"/>) are narrow, the polygon must be
        /// closer to the surface than the precision asks for: a triangle that stands on a chord of the cut is tilted by
        /// the deflection of the chord over its height, and a tilted triangle is too large.
        /// </summary>
        private static void SampleCut(Frame frame, double c1, GeoVector n1, double c2, GeoVector n2, double r, double below, double above, double precision, double maxTwist, int depth, List<GeoPoint2D> res)
        {
            if (depth >= MaxCutDepth) return;
            double cm = (c1 + c2) / 2.0;
            GeoVector nm = frame.Normal(cm, r, out GeoPoint pm);
            bool split = Angle(n1, nm) + Angle(nm, n2) > maxTwist;
            if (!split)
            {
                double deflection = frame.MaxDist(c1, c2, r);
                split = deflection > precision;
                if (!split && deflection > precision * MinCutPrecision)
                {
                    double height = Math.Min(frame.Point(cm, below) | pm, frame.Point(cm, above) | pm);
                    split = deflection > Math.Max(height * MaxTilt, precision * MinCutPrecision);
                }
            }
            if (!split) return;
            SampleCut(frame, c1, n1, cm, nm, r, below, above, precision, maxTwist, depth + 1, res);
            res.Add(new GeoPoint2D(cm, r));
            SampleCut(frame, cm, nm, c2, n2, r, below, above, precision, maxTwist, depth + 1, res);
        }

        private static bool IsInside(List<GeoPoint2D> polygon, GeoPoint2D p)
        {
            bool inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                if ((polygon[i].y > p.y) != (polygon[j].y > p.y)
                    && p.x < polygon[j].x + (p.y - polygon[j].y) / (polygon[i].y - polygon[j].y) * (polygon[i].x - polygon[j].x)) inside = !inside;
            }
            return inside;
        }
    }
}
