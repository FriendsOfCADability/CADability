using CADability.GeoObject;
using System;
using System.Collections.Generic;

namespace CADability
{
    /// <summary>
    /// Prepares the triangulation of a twisted ruled face: a face on a <see cref="RuledSurface"/> or on a
    /// <see cref="NurbsSurface"/> that is linear in one direction (the form in which STEP files bring ruled faces), whose
    /// normal turns along the rulings.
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
        /// The direction of the rulings of <paramref name="surface"/>, when it is a surface this class handles.
        /// </summary>
        private static bool IsRuled(ISurface surface, out bool ruledInV)
        {
            ruledInV = true;
            if (surface is RuledSurface) return true;
            if (surface is NurbsSurface nurbs)
            {   // linear with a single span: straight lines from one side to the other
                if (nurbs.VDegree == 1 && nurbs.Poles.GetLength(1) == 2) return true;
                if (nurbs.UDegree == 1 && nurbs.Poles.GetLength(0) == 2)
                {
                    ruledInV = false;
                    return true;
                }
            }
            return false;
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
            if (!IsRuled(surface, out bool ruledInV)) return null;
            try
            {
                Frame frame = new Frame(surface, ruledInV);
                // the polygons in the frame of the rulings: x across, y along the rulings; the outline counterclockwise,
                // the holes clockwise, so that the face is on the left side of each segment
                GeoPoint2D[][] loops = new GeoPoint2D[polylines.Length][];
                BoundingRect ext = BoundingRect.EmptyBoundingRect;
                for (int i = 0; i < polylines.Length; i++)
                {
                    loops[i] = new GeoPoint2D[polylines[i].Length];
                    for (int j = 0; j < loops[i].Length; j++) loops[i][j] = frame.ToFrame(polylines[i][j]);
                    if (loops[i].Length < 3) return null;
                    if ((GeoPoint2D.Area(loops[i]) > 0) != (i == 0)) Array.Reverse(loops[i]);
                }
                for (int j = 0; j < loops[0].Length; j++) ext.MinMax(loops[0][j]);
                if (ext.Width <= 0.0 || ext.Height <= 0.0) return null;

                double[] cs = new double[CrossSamples];
                for (int i = 0; i < cs.Length; i++) cs[i] = ext.Left + i * ext.Width / (cs.Length - 1);
                // The normal of a ruled surface turns in one direction along a ruling, by less than 180 degrees, so the
                // normals at the two ends tell whether there is any twist. This is all that is computed for most faces.
                BoundingBox extent = BoundingBox.Empty;
                GeoVector[] nBottom = Normals(frame, cs, ext.Bottom, ref extent);
                GeoVector[] nTop = Normals(frame, cs, ext.Top, ref extent);
                double maxTwist = MaxTwist(precision, extent.DiagonalLength);
                if (Twist(nBottom, nTop) <= maxTwist) return null;

                double[] levels = Levels(frame, cs, ext, nBottom, nTop, maxTwist, loops);
                if (levels.Length == 0) return null;
                return Cut(frame, loops, polylines, levels, ext, precision, maxTwist);
            }
            catch (Exception ex) when (ex is ApplicationException || ex is ArithmeticException || ex is IndexOutOfRangeException)
            {   // a surface that cannot be evaluated here: triangulate the face as a whole
                return null;
            }
        }

        /// <summary>
        /// The positions along the rulings at which the face is cut, so that the normal turns by at most
        /// <paramref name="maxTwist"/> between two of them. No cut goes through a vertex of the polygons.
        /// </summary>
        private static double[] Levels(Frame frame, double[] cs, BoundingRect ext, GeoVector[] nBottom, GeoVector[] nTop, double maxTwist, GeoPoint2D[][] loops)
        {
            // the turn of the normal is not uniform along the rulings: measure it in intervals that are bisected where it is large
            List<Interval> intervals = new List<Interval>();
            BoundingBox unused = BoundingBox.Empty;
            const int startIntervals = 4;
            double r1 = ext.Bottom;
            GeoVector[] n1 = nBottom;
            for (int i = 1; i <= startIntervals; i++)
            {
                double r2 = i == startIntervals ? ext.Top : ext.Bottom + i * ext.Height / startIntervals;
                GeoVector[] n2 = i == startIntervals ? nTop : Normals(frame, cs, r2, ref unused);
                CollectIntervals(frame, cs, r1, n1, r2, n2, maxTwist, 0, intervals, ref unused);
                r1 = r2;
                n1 = n2;
            }
            double total = 0.0;
            for (int i = 0; i < intervals.Count; i++) total += intervals[i].twist;
            int strips = Math.Min(MaxStrips, (int)Math.Ceiling(total / maxTwist));
            if (strips < 2) return new double[0];
            double perStrip = total / strips;
            List<double> levels = new List<double>();
            double sum = 0.0;
            double next = perStrip;
            for (int i = 0; i < intervals.Count && levels.Count < strips - 1; i++)
            {
                while (sum + intervals[i].twist >= next && levels.Count < strips - 1)
                {
                    levels.Add(intervals[i].from + (next - sum) / intervals[i].twist * (intervals[i].to - intervals[i].from));
                    next += perStrip;
                }
                sum += intervals[i].twist;
            }
            // a cut must not go through a vertex of a polygon, or close to one: it would leave a sliver or an ambiguous crossing
            List<double> vertexPositions = new List<double>();
            for (int i = 0; i < loops.Length; i++)
            {
                for (int j = 0; j < loops[i].Length; j++) vertexPositions.Add(loops[i][j].y);
            }
            vertexPositions.Sort();
            double tolerance = ext.Height * 1e-6;
            List<double> res = new List<double>();
            for (int i = 0; i < levels.Count; i++)
            {
                double lower = i == 0 ? ext.Bottom : levels[i - 1];
                double upper = i == levels.Count - 1 ? ext.Top : levels[i + 1];
                double window = Math.Min(levels[i] - lower, upper - levels[i]) / 4.0;
                if (ClearOfVertices(vertexPositions, levels[i], window, tolerance, out double level)
                    && level - ext.Bottom > tolerance && ext.Top - level > tolerance
                    && (res.Count == 0 || level - res[res.Count - 1] > tolerance)) res.Add(level);
            }
            return res.ToArray();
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
            public Node next; // the following point of the polygon
            public Node partner; // the other end of the piece of the cut inside the face
            public GeoPoint2D[] cut; // the points between this node and partner, in this direction
            public bool visited;
        }

        private static GeoPoint2D[][][] Cut(Frame frame, GeoPoint2D[][] loops, GeoPoint2D[][] polylines, double[] levels, BoundingRect ext, double precision, double maxTwist)
        {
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
                    if (a.y == b.y) continue;
                    bool upward = b.y > a.y;
                    // the cuts between a and b, in the order in which the segment crosses them
                    int lo = FirstAbove(levels, Math.Min(a.y, b.y));
                    int hi = FirstAbove(levels, Math.Max(a.y, b.y)); // levels[lo..hi-1] are crossed
                    for (int k = 0; k < hi - lo; k++)
                    {
                        int l = upward ? lo + k : hi - 1 - k;
                        double x = a.x + (levels[l] - a.y) / (b.y - a.y) * (b.x - a.x);
                        Node n = new Node { p = new GeoPoint2D(x, levels[l]), level = l, upward = upward };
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
                nodes.Sort((n1, n2) => n1.p.x.CompareTo(n2.p.x));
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
                        SampleCut(frame, left.p.x, nl, right.p.x, nr, levels[l], below, above, precision, maxTwist, 0, cut);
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
                for (int i = 0; i < outlines.Count && inside < 0; i++)
                {
                    if (IsInside(outlines[i], loops[hole][0])) inside = i;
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
