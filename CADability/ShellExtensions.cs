using CADability.Curve2D;
using CADability.Shapes;
using MathNet.Numerics.LinearAlgebra;
using MathNet.Numerics.LinearAlgebra.Factorization;
using MathNet.Numerics.RootFinding;
using System;
using System.Collections.Generic;
using System.Linq;
using Color = System.Drawing.Color;

namespace CADability.GeoObject
{
    /// <summary>
    /// A reference to a edge. This is mainly used as a UserData: the Clone method does not clone the edge but returns this object, so you won't have an infinite loop
    /// when the userdata of a edge refers to itself.
    /// </summary>
    public class EdgeReference : ICloneable
    {
        public EdgeReference(Edge edge) { Edge = edge; }
        public Edge Edge { get; }
        public object Clone()
        {
            return this; // don't clone the edge, this would result in an infinite loop
        }
    }

    public static class EllipseDistanceSolver
    {
        /// <summary>
        /// Finds a point on the line G(t) = P0 + t*v, whose minimal distance to the ellipse
        /// E(θ) = (a*cos(θ), b*sin(θ), 0) equals a given value d.
        /// </summary>
        public static bool FindPointOnLineAtDistanceToEllipse(
            GeoPoint P0, GeoVector v,
            Ellipse elli,
            double d,
            out GeoPoint pointOnLine,
            out GeoPoint closestPointOnEllipse)
        {
            pointOnLine = default;
            closestPointOnEllipse = default;

            // Function F(θ) = distance between E(θ) and G(t(θ)) - d
            Func<double, double> F = theta =>
            {
                // Ellipse point
                GeoPoint E = elli.PointAt(theta);

                // Tangent vector of the ellipse at θ (treated as normal to plane)
                GeoVector tangent = elli.DirectionAt(theta);

                // Plane through E with tangent as normal
                Plane plane = new Plane(E, tangent);

                // Intersect line with tangent plane
                if (!plane.Intersect(P0, v, out GeoPoint G))
                    return double.NaN; // Degenerate case: line parallel to plane

                // Distance between ellipse point and line point
                return (G | E) - d;
            };

            // Search interval in θ (full ellipse)
            double thetaMin = 0;
            double thetaMax = 1;

            // Discretely sample to find a sign change (zero crossing)
            int samples = 36;
            while (thetaMax - thetaMin > 0.001)
            {
                double prevTheta = thetaMin;
                double prevValue = F(prevTheta);

                List<(double, double)> vals = new List<(double, double)>();
                vals.Add((prevTheta, prevValue));
                for (int i = 1; i <= samples; i++)
                {
                    double theta = thetaMin + i * (thetaMax - thetaMin) / samples;
                    double value = F(theta);

                    if (double.IsNaN(prevValue) || double.IsNaN(value))
                    {
                        prevTheta = theta;
                        prevValue = value;
                        continue;
                    }
                    vals.Add((theta, value));

                    if (prevValue * value < 0)
                    {
                        // Found sign change → root between prevTheta and theta
                        var result = Brent.FindRoot(F, prevTheta, theta, accuracy: 1e-10, maxIterations: 100);

                        // Evaluate result
                        double thetaRoot = result;
                        GeoPoint E = elli.PointAt(thetaRoot);
                        GeoVector tangent = elli.DirectionAt(thetaRoot);
                        Plane plane = new Plane(E, tangent);

                        if (!plane.Intersect(P0, v, out GeoPoint G))
                            return false;

                        pointOnLine = G;
                        closestPointOnEllipse = E;
                        return true;
                    }

                    prevTheta = theta;
                    prevValue = value;
                }
                int mini = -1;
                double minval = double.MaxValue;
                for (int i = 0; i < vals.Count; i++)
                {
                    if (Math.Abs(vals[i].Item2) < minval)
                    {
                        minval = vals[i].Item2;
                        mini = i;
                    }
                }
                thetaMin = vals[Math.Max(mini - 1, 0)].Item1;
                thetaMax = vals[Math.Min(mini + 1, vals.Count - 1)].Item1;
            }
            // No zero crossing found
            return false;
        }
    }
    /// <summary>
    /// Why <see cref="ShellExtensions.MakeHollow(Shell, IEnumerable{Face}, double, out MakeHollowFailure)"/> or the hollow
    /// action (<see cref="CADability.Actions.Constr3DMakeHollow"/>) has no result.
    /// </summary>
    internal enum MakeHollowFailure
    {
        /// <summary>There is a result.</summary>
        None,
        /// <summary>The open faces, with the faces in the same surfaces, are the whole shell: no wall is left.</summary>
        EverythingOpen,
        /// <summary>The open faces could not be moved outwards to cut the openings (<c>PushPull</c> failed).</summary>
        OpeningsFailed,
        /// <summary>The inward offset of the shell is empty: the wall is so thick that no cavity is left.</summary>
        NoCavity,
        /// <summary>The result is not a closed solid.</summary>
        NotClosed,
        /// <summary>Any other reason: nothing is left of the solid, or the computation threw an exception.</summary>
        Failed
    }
    /// <summary>
    /// Extension methods for the analysis of shells, faces and edges.
    /// </summary>
    public static class ShellExtensions
    {
        /// <summary>
        /// Finds the faces of the shell which are parallel to <paramref name="distanceFrom"/> (see <see cref="Surfaces.ParallelDistance"/>):
        /// for a sheet metal part or the flat walls of a rectangular tube these are the faces on the other side of the material,
        /// and the distance is the thickness. The lists contain the faces, the distances and the points on both faces.
        /// </summary>
        /// <returns>the number of faces found</returns>
        public static int GetFaceDistances(this Shell shell, Face distanceFrom, GeoPoint touchingPoint, out List<Face> distanceTo, out List<double> distance, out List<GeoPoint> pointsFrom, out List<GeoPoint> pointsTo)
        {
            distanceTo = new List<Face>();
            distance = new List<double>();
            pointsFrom = new List<GeoPoint>();
            pointsTo = new List<GeoPoint>();
            foreach (Face face in shell.Faces)
            {
                if (face == distanceFrom) continue;
                if (Surfaces.ParallelDistance(distanceFrom.Surface, distanceFrom.Domain, face.Surface, face.Domain, touchingPoint, out GeoPoint2D uv1, out GeoPoint2D uv2))
                {
                    GeoPoint pFrom = distanceFrom.Surface.PointAt(uv1);
                    GeoPoint pTo = face.Surface.PointAt(uv2);
                    double dist = pFrom | pTo;
                    if (dist > Precision.eps)
                    {
                        distanceTo.Add(face);
                        distance.Add(dist);
                        pointsFrom.Add(pFrom);
                        pointsTo.Add(pTo);
                    }
                }
            }
            return distanceTo.Count;
        }
        /// <summary>
        /// How two faces meet at an edge, see <see cref="Adjacency(Edge)"/>.
        /// </summary>
        public enum AdjacencyType
        {
            Unknown,
            Open,
            SameSurface,
            Tangent,
            Convex,
            Concave,
            Mixed
        }
        /// <summary>
        /// Classifies the edge by the two faces it connects: open (only one face), on the same surface, tangential, or with a
        /// convex (outer) or concave (inner) bend. The outer wall of a tube meets its end faces with convex edges, a cut-out
        /// in the wall is bounded by concave edges when seen from the outer wall.
        /// </summary>
        public static AdjacencyType Adjacency(this Edge edge)
        {
            if (edge.Curve3D == null) return AdjacencyType.Unknown; // a pole
            if (edge.SecondaryFace != null)
            {
                if (edge.PrimaryFace.Surface.SameGeometry(edge.PrimaryFace.Domain, edge.SecondaryFace.Surface, edge.SecondaryFace.Domain, Precision.eps, out ModOp2D _)) return AdjacencyType.SameSurface;
                if (edge.IsTangentialEdge()) return AdjacencyType.Tangent;
                // there should be a test for "mixed"
                Vertex v1 = edge.StartVertex(edge.PrimaryFace);
                if (IsPoleOfFacesOf(edge, v1))
                {   // a face has no normal in its pole (the apex of a cone): decided in the middle of the edge
                    double inTheMiddle = ConvexityAt(edge, 0.5);
                    if (!double.IsNaN(inTheMiddle)) return inTheMiddle > 0 ? AdjacencyType.Convex : AdjacencyType.Concave;
                }
                GeoPoint2D uvp = v1.GetPositionOnFace(edge.PrimaryFace);
                GeoPoint2D uvs = v1.GetPositionOnFace(edge.SecondaryFace);
                GeoVector curveDir;
                if (edge.Forward(edge.PrimaryFace)) curveDir = edge.Curve3D.StartDirection;
                else curveDir = -edge.Curve3D.EndDirection;
                double orientation = curveDir * (edge.PrimaryFace.Surface.GetNormal(uvp) ^ edge.SecondaryFace.Surface.GetNormal(uvs));
                if (orientation > 0) return AdjacencyType.Convex;
                else return AdjacencyType.Concave;
            }
            else
            {
                return AdjacencyType.Open;
            }
        }
        /// <summary>
        /// Like <see cref="Adjacency"/>, but convex and concave are decided along the whole edge and not only at its
        /// start vertex. Where the two faces are tangential at the start vertex (e.g. a ruled surface which runs
        /// parallel to the adjacent cylinder there), the sign at the start is only noise. Returns
        /// <see cref="AdjacencyType.Mixed"/> for an edge which is convex in some parts and concave in others, and
        /// the result of <see cref="Adjacency"/> when no sample point has a clear sign.
        /// </summary>
        public static AdjacencyType AdjacencyAlongEdge(this Edge edge)
        {
            AdjacencyType adjacency = edge.Adjacency();
            if (adjacency != AdjacencyType.Convex && adjacency != AdjacencyType.Concave) return adjacency;
            (bool convex, bool concave) = edge.SampleConvexity();
            if (convex && concave) return AdjacencyType.Mixed;
            if (convex) return AdjacencyType.Convex;
            if (concave) return AdjacencyType.Concave;
            return adjacency;
        }

        /// <summary>
        /// Samples the edge: whether it is convex at some sample points and whether it is concave at some. Tangential
        /// sample points (no clear sign) count for neither.
        /// </summary>
        public static (bool convex, bool concave) SampleConvexity(this Edge edge)
        {
            bool convex = false, concave = false;
            if (edge.SecondaryFace == null || edge.Curve3D == null) return (convex, concave);
            const int samples = 8;
            for (int i = 0; i <= samples; i++)
            {
                double orientation = ConvexityAt(edge, (double)i / samples);
                if (orientation > 1e-3) convex = true;
                else if (orientation < -1e-3) concave = true;
            }
            return (convex, concave);
        }

        /// <summary>
        /// The sine of the angle between the two faces of <paramref name="edge"/> at the parameter <paramref name="t"/> of
        /// its curve: positive where the edge is convex, negative where it is concave, 0 where the faces are tangential.
        /// NaN where it is not defined (a pole).
        /// </summary>
        private static double ConvexityAt(Edge edge, double t)
        {
            // in a pole the normal has no direction: what GetNormal returns there, if anything, depends on the u which
            // PositionOf happens to find
            if ((t <= 0.0 && IsPoleOfFacesOf(edge, edge.Vertex1)) || (t >= 1.0 && IsPoleOfFacesOf(edge, edge.Vertex2))) return double.NaN;
            GeoPoint p = edge.Curve3D.PointAt(t);
            GeoVector dir = edge.Curve3D.DirectionAt(t);
            if (!edge.Forward(edge.PrimaryFace)) dir = -dir;
            GeoVector n1 = edge.PrimaryFace.Surface.GetNormal(edge.PrimaryFace.Surface.PositionOf(p));
            GeoVector n2 = edge.SecondaryFace.Surface.GetNormal(edge.SecondaryFace.Surface.PositionOf(p));
            if (dir.IsNullVector() || n1.IsNullVector() || n2.IsNullVector()) return double.NaN;
            return dir.Normalized * (n1.Normalized ^ n2.Normalized);
        }

        /// <summary>
        /// Sorts edges, whose curves form a closed loop, in the order of that loop. Returns null, when they form none.
        /// </summary>
        private static List<Edge> SortedToLoop(List<Edge> edges, double precision)
        {
            List<Edge> remaining = new List<Edge>(edges);
            List<Edge> res = new List<Edge> { remaining[0] };
            remaining.RemoveAt(0);
            GeoPoint start = res[0].Curve3D.StartPoint, end = res[0].Curve3D.EndPoint;
            while (remaining.Count > 0)
            {
                int next = remaining.FindIndex(e => (e.Curve3D.StartPoint | end) < precision || (e.Curve3D.EndPoint | end) < precision);
                if (next < 0) return null;
                ICurve curve = remaining[next].Curve3D;
                end = (curve.StartPoint | end) < precision ? curve.EndPoint : curve.StartPoint;
                res.Add(remaining[next]);
                remaining.RemoveAt(next);
            }
            return (start | end) < precision ? res : null;
        }
        /// <summary>
        /// A sphere around <paramref name="center"/> for the face between <paramref name="arcs"/>, which are arcs on it:
        /// its x-axis in the middle of the arcs, its poles as far from them as possible. With a negative
        /// <paramref name="offset"/> the sphere is left-handed, its normal points to the centre (the vertex of a cavity).
        /// </summary>
        private static SphericalSurface SphereForPatch(GeoPoint center, List<Edge> arcs, double offset)
        {
            List<GeoVector> directions = new List<GeoVector>();
            GeoVector middle = GeoVector.NullVector;
            foreach (Edge arc in arcs)
            {
                for (int i = 0; i < 8; i++)
                {
                    GeoVector direction = arc.Curve3D.PointAt(i / 8.0) - center;
                    if (direction.IsNullVector()) return null;
                    directions.Add(direction.Normalized);
                    middle += direction.Normalized;
                }
            }
            if (middle.Length < 1e-6) return null;
            GeoVector dirx = middle.Normalized;
            dirx.ArbitraryNormals(out GeoVector a, out GeoVector b);
            a = a.Normalized;
            b = b.Normalized;
            GeoVector dirz = a;
            double closest = double.MaxValue;
            for (int i = 0; i < 36; i++)
            {
                double angle = i * Math.PI / 36.0;
                GeoVector candidate = Math.Cos(angle) * a + Math.Sin(angle) * b;
                double toPole = directions.Max(d => Math.Abs(d * candidate)); // the cosine of the angle to the closer pole
                if (toPole < closest)
                {
                    closest = toPole;
                    dirz = candidate;
                }
            }
            if (closest > 1.0 - 1e-6) return null;
            GeoVector diry = dirz ^ dirx;
            if (offset < 0) diry = -diry;
            double radius = Math.Abs(offset);
            return new SphericalSurface(center, radius * dirx, radius * diry, radius * dirz);
        }
        /// <summary>
        /// Whether one of <paramref name="arcs"/> around <paramref name="center"/> is further than 80° from
        /// <paramref name="middle"/>. A sphere with its poles perpendicular to <paramref name="middle"/> then may have a pole
        /// inside the patch bounded by the arcs or closer to an arc than 10°; otherwise not.
        /// </summary>
        private static bool ReachesPoleCircle(GeoPoint center, GeoVector middle, List<Edge> arcs)
        {
            if (middle.IsNullVector()) return true;
            GeoVector m = middle.Normalized;
            double cosLimit = Math.Cos(80.0 * Math.PI / 180.0);
            foreach (Edge arc in arcs)
            {
                for (int i = 0; i <= 32; i++)
                {   // an arc on the sphere is less than 180° long: one point every 5.6° or closer
                    GeoVector direction = arc.Curve3D.PointAt(i / 32.0) - center;
                    if (direction.IsNullVector()) continue;
                    if (direction.Normalized * m < cosLimit) return true;
                }
            }
            return false;
        }
        /// <summary>
        /// Whether <paramref name="vtx"/> is a pole of one of the faces of <paramref name="edge"/>, e.g. the apex of a cone,
        /// in which a seam of its mantle or an edge of a cut through the apex ends.
        /// </summary>
        private static bool IsPoleOfFacesOf(Edge edge, Vertex vtx)
        {
            foreach (Edge pole in vtx.Edges)
            {
                if (pole.Curve3D != null || pole.Vertex1 != pole.Vertex2) continue;
                if (pole.PrimaryFace == edge.PrimaryFace || pole.PrimaryFace == edge.SecondaryFace) return true;
                if (pole.SecondaryFace != null && (pole.SecondaryFace == edge.PrimaryFace || pole.SecondaryFace == edge.SecondaryFace)) return true;
            }
            return false;
        }

        /// <summary>
        /// The parameters on the curve of <paramref name="edge"/> where it changes from convex to concave or back, i.e.
        /// where its two faces are tangential, e.g. where an oblique cone runs over the end circle of a cylinder.
        /// </summary>
        private static List<double> ConvexityChanges(Edge edge)
        {
            List<double> res = [];
            const int samples = 32;
            double lastT = double.NaN, lastSign = 0;
            for (int i = 0; i <= samples; i++)
            {
                double t = (double)i / samples;
                double orientation = ConvexityAt(edge, t);
                if (double.IsNaN(orientation) || Math.Abs(orientation) <= 1e-3) continue; // no clear sign
                double sign = Math.Sign(orientation);
                if (lastSign != 0 && sign != lastSign)
                {   // bisection between the last clear sample and this one
                    double lo = lastT, hi = t;
                    for (int k = 0; k < 50; k++)
                    {
                        double m = (lo + hi) / 2;
                        double o = ConvexityAt(edge, m);
                        if (double.IsNaN(o)) break;
                        if (Math.Sign(o) == lastSign) lo = m; else hi = m;
                    }
                    res.Add((lo + hi) / 2);
                }
                lastT = t;
                lastSign = sign;
            }
            return res;
        }

        /// <summary>
        /// Splits the edges of <paramref name="shell"/> which are convex in some parts and concave in others where they
        /// change (<see cref="ConvexityChanges"/>), so that each edge is either convex or concave. Returns true, if an
        /// edge was split.
        /// </summary>
        private static bool SplitMixedEdges(Shell shell)
        {
            bool split = false;
            foreach (Edge edge in shell.Edges)
            {
                if (edge.AdjacencyAlongEdge() != AdjacencyType.Mixed) continue;
                List<double> changes = ConvexityChanges(edge);
                // too close to a vertex the change needs no vertex of its own: the parts would be degenerated
                double minPar = 1e-6 * shell.GetExtent(0.0).Size / edge.Curve3D.Length;
                SortedList<double, Vertex> splitAt = [];
                foreach (double t in changes)
                {
                    if (t > minPar && t < 1 - minPar) splitAt[t] = new Vertex(edge.Curve3D.PointAt(t));
                }
                if (splitAt.Count == 0) continue;
                edge.Split(splitAt, Precision.eps);
                split = true;
            }
            if (split) shell.SetFaces(shell.Faces); // the cached edges are outdated
            return split;
        }

        public static bool AllEdgesAreConvex(this Face face, bool reverse)
        {
            AdjacencyType toFollow = reverse ? AdjacencyType.Concave : AdjacencyType.Convex;
            foreach (Edge edge in face.AllEdges)
            {
                if (edge.Adjacency() != AdjacencyType.Tangent && edge.Adjacency() != toFollow) return false;
            }
            return true;
        }
        /// <summary>
        /// Groups the faces into regions which are connected by convex (or concave, if <paramref name="reverse"/>) or
        /// tangential edges.
        /// </summary>
        public static List<List<Face>> GetConvexParts(IEnumerable<Face> faces, bool reverse)
        {
            // HashSet<Face> faces = new HashSet<Face>(shell.Faces);
            var visited = new HashSet<Face>();
            var result = new List<List<Face>>();

            AdjacencyType toFollow = reverse ? AdjacencyType.Concave : AdjacencyType.Convex;

            foreach (var face in faces)
            {
                if (visited.Contains(face))
                    continue;

                // start a new region
                var region = new List<Face>();
                var queue = new Queue<Face>();
                queue.Enqueue(face);
                visited.Add(face);

                while (queue.Count > 0)
                {
                    var current = queue.Dequeue();
                    region.Add(current);

                    foreach (var edge in current.Edges)
                    {
                        // only respect convex or tangential connections
                        if (edge.Adjacency() != toFollow &&
                            edge.Adjacency() != AdjacencyType.Tangent)
                            continue;

                        Face neighbor = edge.OtherFace(current);

                        if (neighbor == null || visited.Contains(neighbor))
                            continue;

                        if (faces.Contains(neighbor))
                        {
                            queue.Enqueue(neighbor);
                            visited.Add(neighbor);
                        }
                    }
                }

                result.Add(region);
            }

            return result;
        }

        /// <summary>
        /// Finds the (u,v) on <paramref name="surface"/> that minimises
        /// the distance to <paramref name="target"/>.
        /// </summary>
        /// <param name="surface">Parametric surface f(u,v).</param>
        /// <param name="target">3-D point P.</param>
        /// <param name="startValue">Initial guess (u0,v0).</param>
        /// <param name="tol">Tolerance in world units.</param>
        /// <param name="maxIter">Maximum number of Newton steps.</param>
        public static GeoPoint2D PositionOf(
            this ISurface surface,
            GeoPoint target,
            GeoPoint2D startValue,
            double tol = 1e-8,
            int maxIter = 30)
        {
            var uv = new GeoPoint2D(startValue.x, startValue.y);

            for (int iter = 0; iter < maxIter; iter++)
            {
                // First- and second-order surface data
                surface.Derivative2At(
                    uv, out GeoPoint loc, out GeoVector du, out GeoVector dv,
                    out GeoVector duu, out GeoVector dvv, out GeoVector duv);

                GeoVector r = loc - target;               // residual f-P
                double resLen = r.Length;
                if (resLen < tol) return uv;              // converged

                // Gradient of g
                var g = Vector<double>.Build.DenseOfArray(new[]
                {
                r * du,                               // dot product
                r * dv
            });

                // Hessian of g
                var H = Matrix<double>.Build.DenseOfArray(new[,]
                {
                { du * du + r * duu,  du * dv + r * duv },
                { du * dv + r * duv,  dv * dv + r * dvv }
            });

                // Solve H Δ = -∇g  (fallback to damped GN if necessary)
                Vector<double> delta;
                try
                {
                    delta = H.Solve(-g);
                }
                catch (Exception)                   // singular Hessian
                {
                    // Levenberg-Marquardt fallback: (H + λI) Δ = -∇g
                    double lambda = 1e-4 * H.Diagonal().Maximum();
                    delta = (H + lambda * Matrix<double>.Build.DenseIdentity(2)).Solve(-g);
                }

                // Update parameters
                uv.x += delta[0];
                uv.y += delta[1];

                if (delta.L2Norm() < tol) return uv;      // small step → done
            }

            // If we get here we did not converge
            return GeoPoint2D.Invalid;
        }

        public static (double from, double upto) EllipticalPipeSelfIntersectionInterval(Ellipse ellipticalArc, double r)
        {
            double a = ellipticalArc.MajorRadius;
            double b = ellipticalArc.MinorRadius;
            double C = Math.Pow((a * b * r), (2.0 / 3.0));
            double sin2u = (C - b * b) / (a * a - b * b);
            double u0 = Math.Asin(Math.Sqrt(sin2u));
            double pos1 = (ellipticalArc as ICurve).ParameterToPosition(u0);
            double pos2 = (ellipticalArc as ICurve).ParameterToPosition(-u0);
            if ((pos1 >= 0 && pos1 <= 1) || (pos2 >= 0 && pos2 <= 1))
            {   // the elliptical arc contains the point at the major axis
                return (Math.Min(pos2, pos1), Math.Max(pos2, pos1));
            }
            double pos3 = (ellipticalArc as ICurve).ParameterToPosition(Math.PI + u0);
            double pos4 = (ellipticalArc as ICurve).ParameterToPosition(Math.PI - u0);
            if ((pos3 >= 0 && pos3 <= 1) || (pos4 >= 0 && pos4 <= 1))
            {   // the elliptical arc contains the point at the negative major axis
                return (Math.Min(pos4, pos3), Math.Max(pos4, pos3));
            }
            return (double.MaxValue, double.MaxValue);
        }

        /// <summary>
        /// On the elliptical arc there is a self intersection for the swept circle with radius <paramref name="r"/> at the returned parameter (radian) of the circle.
        /// The circle 0 position ist in the plane of the ellipse outside of the ellipse.
        /// </summary>
        /// <param name="ellipticalArc"></param>
        /// <param name="r"></param>
        /// <param name="earcPos"></param>
        /// <returns>Parameters on the circle of the self intersection</returns>
        public static (double, double) EllipticalPipeSelfIntersection(Ellipse ellipticalArc, double r, double earcPos)
        {
            ModOp toUnit = ellipticalArc.ToUnitCircle;
            double a = ellipticalArc.MajorRadius;
            double b = ellipticalArc.MinorRadius;
            Func<double, double> rho = (double u) =>
            {
                double su = Math.Sin(u);
                double cu = Math.Cos(u);
                double s = a * a * su * su + b * b * cu * cu;
                return Math.Pow(s, 1.5) / (a * b);
            };
            double C = Math.Pow((a * b * r), (2.0 / 3.0));
            double sin2u = (C - b * b) / (a * a - b * b);
            double earcPar = (ellipticalArc as ICurve).PositionToParameter(earcPos);
            double delta = Math.Acos(rho(earcPar) / r);
            double v = Math.PI - delta;
            return (Math.PI - delta, Math.PI + delta);
        }

        public static void EllipticalPipe(Ellipse ellipse, double r, List<GeoPoint> selfInt3, List<GeoPoint2D> selfInt2)
        {
            ModOp toUnit = ellipse.ToUnitCircle;
            double a = (toUnit * ellipse.MajorAxis).Length;
            double b = (toUnit * ellipse.MinorAxis).Length;
            Func<double, double> rho = (double u) =>
                {
                    double su = Math.Sin(u);
                    double cu = Math.Cos(u);
                    double s = a * a * su * su + b * b * cu * cu;
                    return Math.Pow(s, 1.5) / (a * b);
                };
            double C = Math.Pow((a * b * r), (2.0 / 3.0));
            double sin2u = (C - b * b) / (a * a - b * b);
            double u0 = Math.Asin(Math.Sqrt(sin2u));
            //double u1 = Math.PI - u0;
            //double u2 = Math.PI + u0;
            double u1 = -u0;
            double u2 = +u0;
            int n = 100;
            GeoPoint2D[] p2d = new GeoPoint2D[n];
            GeoPoint[] p3d = new GeoPoint[n];
            for (int i = 0; i < n; i++)
            {
                double u = u1 + i * (u2 - u1) / (n - 1);
                double delta = Math.Acos(rho(u) / r);
                double v = Math.PI - delta;
                if (u < 0) u += 2.0 * Math.PI;
                if (u > 2 * Math.PI) u -= 2.0 * Math.PI;
                double eu = (ellipse as ICurve).ParameterToPosition(u);
                if (eu < -0.5) eu = (ellipse as ICurve).ParameterToPosition(u + 2 * Math.PI);
                p2d[i] = new GeoPoint2D(v, eu);
                GeoPoint ep = ellipse.PointAt(eu);
                GeoVector edir = ellipse.DirectionAt(eu);
                Plane cPlane = new Plane(ep, edir ^ ellipse.Plane.Normal, ellipse.Plane.Normal);
                GeoPoint2D cp = new GeoPoint2D(r * Math.Cos(v), r * Math.Sin(v));
                p3d[i] = cPlane.ToGlobal(cp);
            }
            selfInt2.AddRange(p2d);
            selfInt3.AddRange(p3d);
        }
        /// <summary>
        /// Make a fillet like face, which fills the gap between two offset faces at the provided <paramref name="axis"/>
        /// </summary>
        /// <param name="axis">the edge of the original shell the fillet runs along (the spine of the pipe)</param>
        /// <param name="radius">the offset, negative for an inner offset</param>
        /// <param name="forward">the edge of the offset face of the primary face of <paramref name="axis"/> that runs
        /// parallel to it and which the fillet connects</param>
        /// <param name="backward">the corresponding edge of the offset face of the secondary face of <paramref name="axis"/></param>
        /// <param name="dontUseForward">true when the offset face of <paramref name="forward"/> is reversed (e.g. a cylinder
        /// whose radius became negative) and does not appear in the result: the fillet is then not connected to
        /// <paramref name="forward"/>, and a toroidal fillet that runs over a pole of the torus is cut at that pole.</param>
        /// <param name="dontUseBackward">the same as <paramref name="dontUseForward"/> for <paramref name="backward"/>.</param>
        /// <returns>the faces of the fillet: more than one where the pipe folds over itself</returns>
        public static Face[] MakeOffsetFillet(Edge axis, double radius, Edge forward, Edge backward, bool dontUseForward, bool dontUseBackward)
        {
            return MakeOffsetFillet(new (Edge, Edge, Edge)[] { (axis, forward, backward) }, radius, dontUseForward, dontUseBackward);
        }

        /// <summary>
        /// Make the fillet like faces which fill the gap between the offset faces along a chain of edges. The edges
        /// of the chain must be tangential continuations of each other, so that all their fillets are parts of one
        /// and the same pipe surface: only then a self intersection of that pipe - which occurs where the curvature
        /// radius of the chain falls below <paramref name="radius"/> - can be resolved, because both sheets which
        /// penetrate each other belong to the same surface. The chain may be closed, e.g. the elliptical edge of a
        /// slanted bore, which is usually split into two edges.
        /// </summary>
        /// <param name="chain">the edges to make the fillet for, in consecutive order, each one together with the
        /// two edges of the offset faces which the fillet has to connect</param>
        /// <param name="radius">the offset, negative for an inner offset</param>
        /// <param name="dontUseForward">true when the offset face of the forward edges is reversed (e.g. a cylinder whose
        /// radius became negative) and does not appear in the result: the fillet is then not connected to the forward
        /// edges, and a toroidal fillet that runs over a pole of the torus is cut at that pole.</param>
        /// <param name="dontUseBackward">the same as <paramref name="dontUseForward"/> for the backward edges.</param>
        /// <returns>the faces of the fillet: more than one where the pipe folds over itself</returns>
        public static Face[] MakeOffsetFillet(IReadOnlyList<(Edge axis, Edge forward, Edge backward)> chain, double radius,
            bool dontUseForward = false, bool dontUseBackward = false)
        {
            Edge axis = chain[0].axis, forward = chain[0].forward, backward = chain[0].backward;
            ISurface surface = null;
            GeoVector toInside;
            if (chain.Count > 1)
            {
                surface = ChainPipeSurface(chain, radius);
                if (surface == null)
                {   // the edges cannot be joined into a single spine, so every edge gets its own fillet. A self
                    // intersection which runs across such a joint cannot be resolved then
                    List<Face> single = new List<Face>();
                    for (int i = 0; i < chain.Count; i++)
                    {
                        single.AddRange(MakeOffsetFillet(chain[i].axis, radius, chain[i].forward, chain[i].backward, dontUseForward, dontUseBackward));
                    }
                    return single.ToArray();
                }
            }
            else if (axis.Curve3D is Line line)
            {
                if (axis.Forward(axis.PrimaryFace))
                {
                    Vertex v = axis.StartVertex(axis.PrimaryFace);
                    GeoPoint2D uvp = v.GetPositionOnFace(axis.PrimaryFace);
                    GeoPoint2D uvs = v.GetPositionOnFace(axis.SecondaryFace);
                    if (IsPoleOfFacesOf(axis, v))
                    {   // a face has no normal in its pole (an edge which starts in the apex of a cone): the normals in the middle
                        GeoPoint middle = line.PointAt(0.5);
                        uvp = axis.PrimaryFace.Surface.PositionOf(middle);
                        uvs = axis.SecondaryFace.Surface.PositionOf(middle);
                    }
                    toInside = -(axis.PrimaryFace.Surface.GetNormal(uvp).Normalized + axis.SecondaryFace.Surface.GetNormal(uvs).Normalized); // points away from the edge
                    GeoVector dir = line.StartDirection;
                    GeoVector majorAxis = radius * toInside.Normalized;
                    GeoVector minorAxis = radius * (dir ^ majorAxis).Normalized;
                    surface = new CylindricalSurface(v.Position, majorAxis, minorAxis, dir);
                }
                else
                {
                    Vertex v = axis.EndVertex(axis.PrimaryFace);
                    GeoPoint2D uvp = v.GetPositionOnFace(axis.PrimaryFace);
                    GeoPoint2D uvs = v.GetPositionOnFace(axis.SecondaryFace);
                    if (IsPoleOfFacesOf(axis, v))
                    {   // a face has no normal in its pole (an edge which starts in the apex of a cone): the normals in the middle
                        GeoPoint middle = line.PointAt(0.5);
                        uvp = axis.PrimaryFace.Surface.PositionOf(middle);
                        uvs = axis.SecondaryFace.Surface.PositionOf(middle);
                    }
                    toInside = -(axis.PrimaryFace.Surface.GetNormal(uvp).Normalized + axis.SecondaryFace.Surface.GetNormal(uvs).Normalized); // points away from the edge
                    GeoVector dir = -line.EndDirection;
                    GeoVector majorAxis = radius * toInside.Normalized;
                    GeoVector minorAxis = radius * (dir ^ majorAxis).Normalized;
                    surface = new CylindricalSurface(v.Position, majorAxis, minorAxis, dir);
                }
            }
            else if (axis.Curve3D is Ellipse bigCircle && bigCircle.IsCircle)
            {
                if (axis.Forward(axis.PrimaryFace))
                {
                    Vertex v = axis.StartVertex(axis.PrimaryFace);
                    GeoVector dirx = (v.Position - bigCircle.Center).Normalized;
                    GeoVector dirz = (bigCircle.SweepParameter > 0) ? bigCircle.Plane.Normal : -bigCircle.Plane.Normal;
                    GeoVector diry = dirz ^ dirx; // still to test
                    surface = new ToroidalSurface(bigCircle.Center, dirx, diry, dirz, bigCircle.MajorRadius, radius);
                }
                else
                {
                    Vertex v = axis.EndVertex(axis.PrimaryFace);
                    GeoVector dirx = -(v.Position - bigCircle.Center).Normalized;
                    GeoVector dirz = (bigCircle.SweepParameter > 0) ? bigCircle.Plane.Normal : -bigCircle.Plane.Normal;
                    GeoVector diry = dirz ^ dirx; // still to test
                    surface = new ToroidalSurface(bigCircle.Center, dirx, diry, dirz, bigCircle.MajorRadius, radius);
                }
            }
            else
            {   // the general case: a pipe around the edge. Where the curvature radius of the edge falls below
                // the radius of the pipe, the surface folds over and penetrates itself; that is resolved below
                surface = new SweptCircleSurface(axis.Curve3D, Math.Abs(radius));
            }
            if (surface is ToroidalSurface toroidalSurface)
            {
                BoundingRect domain = new BoundingRect(surface.PositionOf(forward.Curve3D.PointAt(0.5))); // toroidal fillets may sweep over 180°. so it would be ambiguous which part to use
                GeoPoint2D uv = surface.PositionOf(forward.Vertex2.Position);
                SurfaceHelper.AdjustPeriodic(surface, domain, ref uv);
                domain.MinMax(uv);
                uv = surface.PositionOf(forward.Vertex1.Position);
                SurfaceHelper.AdjustPeriodic(surface, domain, ref uv);
                domain.MinMax(uv);
                uv = surface.PositionOf(backward.Vertex1.Position);
                SurfaceHelper.AdjustPeriodic(surface, domain, ref uv);
                domain.MinMax(uv);
                uv = surface.PositionOf(backward.Vertex2.Position);
                SurfaceHelper.AdjustPeriodic(surface, domain, ref uv);
                domain.MinMax(uv);

                ICurve2D c1 = surface.GetProjectedCurve(forward.Curve3D, Precision.eps);
                ICurve2D c3 = surface.GetProjectedCurve(backward.Curve3D, Precision.eps);
                SurfaceHelper.AdjustPeriodic(toroidalSurface, domain, c1);
                SurfaceHelper.AdjustPeriodic(toroidalSurface, domain, c3);
                if (forward.Forward(forward.PrimaryFace)) c1.Reverse(); // then it is backward on secondary face
                if (backward.Forward(backward.PrimaryFace)) c3.Reverse();
                ICurve2D c2 = new Line2D(c1.EndPoint, c3.StartPoint);
                ICurve2D c4 = new Line2D(c3.EndPoint, c1.StartPoint);
                Border bdr = new Border(new ICurve2D[] { c1, c2, c3, c4 });
                double[] vs = toroidalSurface.GetVSingularities(); // this are the poles of the torus, when minor radius > major radius
                double vToSplit = double.MaxValue;
                double vPeriod = toroidalSurface.VPeriod; // is Math.PI*2.0
                for (int i = 0; i < vs.Length; i++)
                {
                    while (vs[i] > domain.Top) vs[i] -= vPeriod;
                    while (vs[i] < domain.Bottom) vs[i] += vPeriod;
                    if (vs[i] > domain.Bottom && vs[i] < domain.Top) vToSplit = vs[i];
                }
                if (vToSplit < double.MaxValue)
                {
                    // one of the two provided edges must be invalid

                    if (dontUseBackward)
                    {
                        c2.EndPoint = new GeoPoint2D(c1.EndPoint.x, vToSplit);
                        c4.StartPoint = new GeoPoint2D(c1.StartPoint.x, vToSplit);
                        bdr = new Border(new ICurve2D[] { c1, c2, new Line2D(c2.EndPoint, c4.StartPoint), c4 });
                    }
                    else
                    {
                        System.Diagnostics.Debug.Assert(dontUseForward); // this must be the case here
                        c2.StartPoint = new GeoPoint2D(c3.StartPoint.x, vToSplit);
                        c4.EndPoint = new GeoPoint2D(c3.EndPoint.x, vToSplit);
                        bdr = new Border(new ICurve2D[] { c2, c3, c4, new Line2D(c4.EndPoint, c2.StartPoint) });
                    }
                    Face res = Face.MakeFace(toroidalSurface, new SimpleShape(bdr));
                    // orientation for the toroidalSurface is difficult, so we fix it here
                    res.Surface.DerivativeAt(bdr.Extent.GetCenter(), out GeoPoint loc, out GeoVector du, out GeoVector dv);
                    GeoPoint locOnAxis = axis.Curve3D.PointAt(axis.Curve3D.PositionOf(loc));
                    double dd = (du ^ dv) * (locOnAxis - loc);
                    if (Math.Sign(dd) == Math.Sign(radius)) res.ReverseOrientation();
                    if (!dontUseForward) res.UseEdge(forward);
                    if (!dontUseBackward) res.UseEdge(backward);
                    return new Face[] { res };
                }
                else
                {
                    Face res = Face.MakeFace(toroidalSurface, new SimpleShape(bdr));
                    res.Surface.DerivativeAt(bdr.Extent.GetCenter(), out GeoPoint loc, out GeoVector du, out GeoVector dv);
                    GeoPoint locOnAxis = axis.Curve3D.PointAt(axis.Curve3D.PositionOf(loc));
                    double dd = (du ^ dv) * (locOnAxis - loc);
                    if (Math.Sign(dd) == Math.Sign(radius)) res.ReverseOrientation();
                    res.UseEdge(forward);
                    res.UseEdge(backward);
                    return new Face[] { res };
                }
            }
            if (surface == null) return new Face[0];
            // the fillet covers the area between the two curves where the pipe touches the offset faces
            SimpleShape area = FilletArea(chain, surface, radius, out double uSeam, out Ellipse[] endArcs);
            if (area == null) return new Face[0];
            List<Face> filletFaces = new List<Face>();
            List<Edge> offsetEdges = new List<Edge>(); // the edges of the offset faces the fillet is connected to
            for (int i = 0; i < chain.Count; i++) { offsetEdges.Add(chain[i].forward); offsetEdges.Add(chain[i].backward); }
            // a pipe which folds over itself is split into several faces, everything else stays a single face
            if (surface is SweptCircleSurface sweptCircle)
            {
                // a closed chain is additionally split where its edges meet: a face which covers a whole period
                // would be glued to itself along the seam, and such a face is hard to handle further on. The
                // vertices of the chain cost nothing, the offset faces have their edges ending there anyway
                List<double> atJunctions = double.IsNaN(uSeam) ? null : ChainJunctions(chain, sweptCircle, uSeam);
                filletFaces.AddRange(sweptCircle.OuterShell(area, atJunctions, out double[] splitPositions));
                List<double> splits = new List<double>(splitPositions);
                if (!double.IsNaN(uSeam)) splits.Add(uSeam); // a closed chain is cut open at the seam
                offsetEdges = SplitOffsetEdges(chain, surface, splits);
            }
            else filletFaces.Add(Face.MakeFace(surface, area));
            // the fillet uses the edges of the offset faces themselves, so that the two are really connected and
            // not only close enough to be connected afterwards
            for (int i = 0; i < filletFaces.Count; i++)
            {
                for (int j = 0; j < offsetEdges.Count; j++) filletFaces[i].UseEdge(offsetEdges[j]);
            }
            for (int i = filletFaces.Count - 1; i >= 0; --i)
            {
                if (filletFaces[i] == null) { filletFaces.RemoveAt(i); continue; }
                foreach (Edge edg in filletFaces[i].Edges)
                {   // where an edge is the projection of one of the curves the area was built from, the exact 3d
                    // curve is used instead of the approximation MakeFace created from the 2d curve: only then it
                    // is close enough to the edge of the offset face to be connected with it
                    if (edg.PrimaryCurve2D is ProjectedCurve pc && !pc.IsCurveOfIntersection && pc.Surface == surface && edg.Curve3D != null)
                    {
                        ICurve exact = pc.Curve3DFromParams;
                        if (exact != null && exact.Length > Precision.eps)
                        {
                            edg.Curve3D = exact;
                            edg.Orient();
                        }
                    }
                    else if (edg.Curve3D != null && !(edg.PrimaryCurve2D is ProjectedCurve) && ExactEndArc(edg.Curve3D, endArcs) is Ellipse arc)
                    {   // the end arcs are projected too, but the 2d curve may have been simplified to a line on the way. The
                        // 3d curve made from that line is a circle around a point of the approximated spine of a pipe, which
                        // misses the vertex by up to the precision of the spine (2e-4 in OffsetBug5): then the arc is not
                        // recognized as a side of the spherical patch at the vertex, and the offset has a hole there
                        // the 3d curve must start at Vertex1 like the one it replaces, the vertices are not swapped
                        ICurve exactArc = arc.Clone() as ICurve;
                        if ((exactArc.StartPoint | edg.Vertex1.Position) > (exactArc.EndPoint | edg.Vertex1.Position)) exactArc.Reverse();
                        edg.Curve3D = exactArc;
                        edg.Orient();
                    }
                }
            }
            if (radius < 0 && surface is SweptCircleSurface)
            {   // the pipe is made with the positive radius, its normals point away from the spine. For an inner offset
                // the material of the offset lies outside of the pipe, so the fillet must point towards the spine
                // (the cylindrical and toroidal fillets above take care of the sign themselves)
                for (int i = 0; i < filletFaces.Count; i++) filletFaces[i].ReverseOrientation();
            }
            return filletFaces.ToArray();
        }
        /// <summary>
        /// The one of the exact <paramref name="endArcs"/> of a fillet which <paramref name="curve"/>, an edge of the fillet
        /// face, approximates: same end points and the middle close to the arc. Null when there is none.
        /// </summary>
        private static Ellipse ExactEndArc(ICurve curve, Ellipse[] endArcs)
        {
            foreach (Ellipse arc in endArcs)
            {
                double tolerance = 1e-3 * arc.Radius; // the approximated curve may be that far off, the arc is much shorter
                bool sameEnds = ((curve.StartPoint | arc.StartPoint) < tolerance && (curve.EndPoint | arc.EndPoint) < tolerance)
                    || ((curve.StartPoint | arc.EndPoint) < tolerance && (curve.EndPoint | arc.StartPoint) < tolerance);
                if (sameEnds && (arc as ICurve).DistanceTo(curve.PointAt(0.5)) < tolerance) return arc;
            }
            return null;
        }
        /// <summary>
        /// Groups the edges which get a fillet into chains: two edges belong to the same chain when they meet in a
        /// vertex, when they continue each other tangentially there and when the offset edges on both sides meet there
        /// as well. Where more than two such edges meet, they are connected only when all of them pair up this way.
        /// The fillets of such a chain are parts of one and the same pipe surface. Every other edge forms a chain of
        /// its own.
        /// </summary>
        private static List<List<Edge>> FilletChains(Dictionary<Edge, (Edge forward, Edge backward)> filletEdges)
        {
            Dictionary<Vertex, List<Edge>> atVertex = new Dictionary<Vertex, List<Edge>>();
            foreach (Edge edge in filletEdges.Keys)
            {
                foreach (Vertex vtx in new Vertex[] { edge.Vertex1, edge.Vertex2 })
                {
                    if (!atVertex.TryGetValue(vtx, out List<Edge> edges)) atVertex[vtx] = edges = new List<Edge>();
                    if (!edges.Contains(edge)) edges.Add(edge);
                }
            }
            // for every edge at a vertex the edge it continues into there. Usually exactly two edges meet in such a
            // vertex. More edges are possible where two tangential curves touch each other in the vertex, e.g. a
            // body of revolution split at a plane, where both curves are split at the same point: then every edge
            // has exactly one partner, the fillets simply continue and no spherical face is needed. The end arcs of
            // the fillets would otherwise coincide pairwise and the spherical face would have no area at all.
            Dictionary<(Vertex, Edge), Edge> continuation = new Dictionary<(Vertex, Edge), Edge>();
            foreach (KeyValuePair<Vertex, List<Edge>> item in atVertex)
            {
                List<Edge> edges = item.Value;
                if (edges.Count < 2 || edges.Count % 2 != 0) continue;
                Edge[] partner = new Edge[edges.Count];
                bool unique = true;
                for (int i = 0; i < edges.Count && unique; i++)
                {
                    for (int j = i + 1; j < edges.Count && unique; j++)
                    {
                        if (!ContinuesTangentially(edges[i], edges[j], item.Key, filletEdges)) continue;
                        if (partner[i] != null || partner[j] != null) unique = false;
                        partner[i] = edges[j];
                        partner[j] = edges[i];
                    }
                }
                // only when all edges pair up: a vertex where a fillet ends needs a spherical face
                if (!unique || partner.Any(p => p == null)) continue;
                for (int i = 0; i < edges.Count; i++) continuation[(item.Key, edges[i])] = partner[i];
            }
            HashSet<Edge> used = new HashSet<Edge>();
            List<List<Edge>> res = new List<List<Edge>>();
            foreach (Edge edge in filletEdges.Keys)
            {
                if (used.Contains(edge)) continue;
                List<Edge> chain = new List<Edge> { edge };
                used.Add(edge);
                Vertex at = edge.Vertex2;
                while (continuation.TryGetValue((at, chain[chain.Count - 1]), out Edge next))
                {
                    if (used.Contains(next)) break; // the chain is closed
                    chain.Add(next);
                    used.Add(next);
                    at = next.Vertex1 == at ? next.Vertex2 : next.Vertex1;
                }
                at = edge.Vertex1;
                while (continuation.TryGetValue((at, chain[0]), out Edge previous))
                {
                    if (used.Contains(previous)) break;
                    chain.Insert(0, previous);
                    used.Add(previous);
                    at = previous.Vertex1 == at ? previous.Vertex2 : previous.Vertex1;
                }
                res.Add(chain);
            }
            return res;
        }

        /// <summary>
        /// Whether the two edges continue each other smoothly in the vertex <paramref name="vtx"/> and their offset
        /// edges meet there: only then their fillets are two parts of one and the same pipe, which can be made in
        /// one piece.
        /// </summary>
        private static bool ContinuesTangentially(Edge e1, Edge e2, Vertex vtx, Dictionary<Edge, (Edge forward, Edge backward)> filletEdges)
        {
            if (e1 == e2 || e1.Curve3D == null || e2.Curve3D == null) return false;
            GeoVector d1 = vtx == e1.Vertex1 ? e1.Curve3D.StartDirection : e1.Curve3D.EndDirection;
            GeoVector d2 = vtx == e2.Vertex1 ? e2.Curve3D.StartDirection : e2.Curve3D.EndDirection;
            if (!Precision.SameDirection(d1, d2, false)) return false;
            // the two offset edges of the one fillet must end where those of the other one start, otherwise the
            // outline of the common fillet would have a gap at this vertex
            (Edge forward, Edge backward) o1 = filletEdges[e1], o2 = filletEdges[e2];
            GeoPoint p11 = CloserEndPoint(o1.forward.Curve3D, vtx.Position), p12 = CloserEndPoint(o1.backward.Curve3D, vtx.Position);
            GeoPoint p21 = CloserEndPoint(o2.forward.Curve3D, vtx.Position), p22 = CloserEndPoint(o2.backward.Curve3D, vtx.Position);
            return (Precision.IsEqual(p11, p21) && Precision.IsEqual(p12, p22))
                || (Precision.IsEqual(p11, p22) && Precision.IsEqual(p12, p21));
        }

        /// <summary>
        /// The pipe surface for a chain of edges: all their curves must be arcs of one and the same ellipse, then
        /// the circle is swept along that ellipse, which is closed when the arcs cover it completely. Returns null
        /// when the edges do not fit together this way; every edge needs its own fillet then.
        /// </summary>
        private static SweptCircleSurface ChainPipeSurface(IReadOnlyList<(Edge axis, Edge forward, Edge backward)> chain, double radius)
        {
            if (!(chain[0].axis.Curve3D is Ellipse first)) return null;
            // a chain of circular arcs is left alone: its fillet is a torus, and the fold of a torus whose minor
            // radius exceeds the major one is a pole, which the toroidal branch resolves on its own
            if (first.IsCircle) return null;
            double covered = 0.0;
            for (int i = 0; i < chain.Count; i++)
            {
                if (!(chain[i].axis.Curve3D is Ellipse elli)) return null;
                if (!Precision.IsEqual(elli.Center, first.Center)) return null;
                if (Math.Abs(elli.MajorRadius - first.MajorRadius) > Precision.eps) return null;
                if (Math.Abs(elli.MinorRadius - first.MinorRadius) > Precision.eps) return null;
                if (!Precision.SameDirection(elli.Plane.Normal, first.Plane.Normal, false)) return null;
                if (!Precision.SameDirection(elli.MajorAxis, first.MajorAxis, false)) return null;
                covered += Math.Abs(elli.SweepParameter);
            }
            Ellipse spine = first.Clone() as Ellipse;
            spine.SweepParameter = Math.Sign(first.SweepParameter) * 2.0 * Math.PI; // the whole ellipse first
            if (covered < 2.0 * Math.PI - 1e-6)
            {   // an open chain: it starts at the vertex of the first edge which the second one does not share and
                // ends at the corresponding vertex of the last edge
                Vertex startVertex = ChainEndVertex(chain, true);
                Vertex endVertex = ChainEndVertex(chain, false);
                spine.StartParameter = spine.StartParameter + spine.PositionOf(startVertex.Position) * spine.SweepParameter;
                if (spine.PositionOf(chain[0].axis.Curve3D.PointAt(0.5)) > 0.5)
                {   // the chain runs against the direction of the first edge
                    spine.SweepParameter = -spine.SweepParameter;
                }
                double endPosition = spine.PositionOf(endVertex.Position);
                if (endPosition < 1e-6 || endPosition > 1.0 - 1e-6) return null; // cannot tell where the chain ends
                spine.SweepParameter = endPosition * spine.SweepParameter;
            }
            return new SweptCircleSurface(spine, Math.Abs(radius));
        }

        /// <summary>
        /// Whether the chain forms a closed loop, i.e. whether every one of its vertices is shared by two of its
        /// edges. A closed chain has no ends where the fillet would be closed by an arc.
        /// </summary>
        private static bool ChainIsClosed(IReadOnlyList<(Edge axis, Edge forward, Edge backward)> chain)
        {
            Dictionary<Vertex, int> count = new Dictionary<Vertex, int>();
            for (int i = 0; i < chain.Count; i++)
            {
                foreach (Vertex vtx in new Vertex[] { chain[i].axis.Vertex1, chain[i].axis.Vertex2 })
                {
                    count.TryGetValue(vtx, out int n);
                    count[vtx] = n + 1;
                }
            }
            foreach (KeyValuePair<Vertex, int> item in count) if (item.Value != 2) return false;
            return true;
        }

        /// <summary>The vertex where the chain starts or ends, i.e. the one which the neighbouring edge does not share.</summary>
        private static Vertex ChainEndVertex(IReadOnlyList<(Edge axis, Edge forward, Edge backward)> chain, bool atStart)
        {
            Edge edge = atStart ? chain[0].axis : chain[chain.Count - 1].axis;
            if (chain.Count == 1) return atStart ? edge.Vertex1 : edge.Vertex2;
            Edge neighbour = atStart ? chain[1].axis : chain[chain.Count - 2].axis;
            if (edge.Vertex1 == neighbour.Vertex1 || edge.Vertex1 == neighbour.Vertex2) return edge.Vertex2;
            return edge.Vertex1;
        }

        /// <summary>
        /// The area in the (u,v) system of <paramref name="surface"/> which the fillet covers: between the two
        /// curves where the pipe touches the offset faces, limited by the arcs around the two ends of the chain.
        /// A closed chain has no ends, its area is cut open at a fold of the surface - where it is split anyway -
        /// and the two sides of the cut become a seam.
        /// </summary>
        private static SimpleShape FilletArea(IReadOnlyList<(Edge axis, Edge forward, Edge backward)> chain, ISurface surface,
            double radius, out double uSeam, out Ellipse[] endArcs)
        {
            uSeam = double.NaN;
            endArcs = new Ellipse[0];
            BoundingRect domain = BoundingRect.EmptyBoundingRect;
            List<ICurve2D> curves = new List<ICurve2D>();
            void AddProjected(ICurve curve3d, BoundingRect window)
            {
                if (curve3d == null) return;
                ICurve2D c2d;
                if (window.IsEmpty())
                {   // a cylinder or a torus: the curves are brought into a common period as usual
                    c2d = surface.GetProjectedCurve(curve3d, Precision.eps);
                    if (c2d != null && !domain.IsEmpty()) SurfaceHelper.AdjustPeriodic(surface, domain, c2d);
                }
                else
                {   // a pipe: the projection window already places the curve at the right u, which is the parameter
                    // of the spine and unique along the whole chain. Only v is adjusted here, a periodic adjustment
                    // of u would move the curve into the wrong period of a closed spine
                    c2d = new ProjectedCurve(curve3d, surface, true, window);
                    if (c2d != null && !domain.IsEmpty() && surface.IsVPeriodic)
                    {
                        double vm = (domain.Bottom + domain.Top) / 2.0, vPeriod = surface.VPeriod, dv = 0.0;
                        double mv = c2d.PointAt(0.5).y;
                        dv = Periodic.OffsetToClosest(mv, vm, vPeriod);
                        while (Math.Abs(mv + dv - vm) > Math.Abs(mv + dv - vPeriod - vm)) dv -= vPeriod;
                        while (Math.Abs(mv + dv - vm) > Math.Abs(mv + dv + vPeriod - vm)) dv += vPeriod;
                        if (dv != 0.0) c2d.Move(0.0, dv);
                    }
                }
                if (c2d == null) return;
                if (domain.IsEmpty()) domain = c2d.GetExtent();
                else domain.MinMax(c2d.GetExtent());
                curves.Add(c2d);
            }
            if (!(surface is SweptCircleSurface))
            {   // the domain of a cylindrical or toroidal fillet is fixed by the four corners of the area: the
                // surface needs it to project the following curves into the right period
                domain = new BoundingRect(surface.PositionOf(chain[0].forward.Curve3D.PointAt(0.5)));
                foreach (Edge offsetEdge in new Edge[] { chain[0].forward, chain[0].backward })
                {
                    foreach (GeoPoint p in new GeoPoint[] { offsetEdge.Curve3D.StartPoint, offsetEdge.Curve3D.EndPoint })
                    {
                        GeoPoint2D uv = surface.PositionOf(p);
                        SurfaceHelper.AdjustPeriodic(surface, domain, ref uv);
                        domain.MinMax(uv);
                    }
                }
                surface.Domain = domain;
            }
            for (int i = 0; i < chain.Count; i++)
            {
                AddProjected(chain[i].forward.Curve3D, ProjectionWindow(surface, chain[i].axis, chain[i].forward.Curve3D));
                AddProjected(chain[i].backward.Curve3D, ProjectionWindow(surface, chain[i].axis, chain[i].backward.Curve3D));
            }
            if (!ChainIsClosed(chain))
            {
                Ellipse startArc = EndArc(chain[0], ChainEndVertex(chain, true), radius);
                Ellipse endArc = EndArc(chain[chain.Count - 1], ChainEndVertex(chain, false), radius);
                AddProjected(startArc, ProjectionWindow(surface, chain[0].axis, startArc));
                AddProjected(endArc, ProjectionWindow(surface, chain[chain.Count - 1].axis, endArc));
                endArcs = new Ellipse[] { startArc, endArc }.Where(a => a != null).ToArray();
                return MakeSimpleShape(curves);
            }
            // the chain is closed: everything is moved into one period [uSeam, uSeam+1]. The seam is put at a fold
            // of the surface, because there the surface is split anyway, and only then the two sides of the double
            // curve end up on two different faces, which can be sewn together along it. It must be a fold which
            // really cuts into the area: the pipe may also fold where the fillet does not reach, and a seam there
            // is no split line of a fold, so a split at a junction of the chain next to it would not be recognized
            // as lying inside a fold
            if (surface is SweptCircleSurface sweptCircle)
            {
                (double uVertex, ICurve2D ascending, ICurve2D descending)[] branches = sweptCircle.GetSelfIntersectionBranches(domain);
                foreach ((double uVertex, ICurve2D ascending, ICurve2D descending) branch in branches)
                {
                    SimpleShape candidate = AreaCutOpenAt(curves, branch.uVertex);
                    if (candidate != null && sweptCircle.FoldCutsInto(candidate, branch))
                    {
                        uSeam = branch.uVertex;
                        return candidate;
                    }
                }
                if (branches.Length > 0)
                {   // no fold cuts into the area, any of them will do
                    uSeam = branches[0].uVertex;
                    return AreaCutOpenAt(curves, uSeam);
                }
            }
            uSeam = 0.0;
            return AreaCutOpenAt(curves, uSeam);
        }

        /// <summary>
        /// The area of a closed chain, cut open at <paramref name="uSeam"/>: the curves are moved into the period
        /// [uSeam, uSeam+1] and the two ends of the area are closed with the circle of the pipe at the seam.
        /// </summary>
        private static SimpleShape AreaCutOpenAt(List<ICurve2D> curves, double uSeam)
        {
            List<ICurve2D> moved = new List<ICurve2D>();
            for (int i = 0; i < curves.Count; i++) PlaceInPeriod(curves[i], uSeam, true, moved);
            List<GeoPoint2D> atSeam = new List<GeoPoint2D>(), atPeriod = new List<GeoPoint2D>();
            for (int i = 0; i < moved.Count; i++)
            {
                CollectSeamPoint(moved[i].StartPoint, uSeam, atSeam, atPeriod);
                CollectSeamPoint(moved[i].EndPoint, uSeam, atSeam, atPeriod);
            }
            if (atSeam.Count != 2 || atPeriod.Count != 2) return null; // the curves do not cover the period as expected
            moved.Add(new Line2D(atSeam[0], atSeam[1]));
            moved.Add(new Line2D(atPeriod[0], atPeriod[1]));
            return MakeSimpleShape(moved);
        }

        /// <summary>
        /// The parameters where the edges of a closed chain meet, expressed in the period which starts at
        /// <paramref name="uSeam"/>. The seam itself is not among them, it is the border of the area anyway.
        /// </summary>
        private static List<double> ChainJunctions(IReadOnlyList<(Edge axis, Edge forward, Edge backward)> chain,
            SweptCircleSurface surface, double uSeam)
        {
            List<double> res = new List<double>();
            double period = surface.UPeriod;
            for (int i = 0; i < chain.Count; i++)
            {
                if (chain[i].axis.Curve3D == null) continue;
                double u = surface.Spine.PositionOf(chain[i].axis.Curve3D.StartPoint);
                u -= Math.Floor((u - uSeam) / period) * period; // into the period which starts at the seam
                if (u > uSeam + 1e-6 && u < uSeam + period - 1e-6) res.Add(u);
            }
            return res;
        }

        /// <summary>
        /// Splits the edges of the offset faces where the fillet has been split at a fold of the pipe (and at the
        /// seam of a closed chain): the fillet is connected to those faces along its whole length, so wherever it
        /// ends, its neighbour has to end as well, otherwise the two cannot be sewn together.
        /// </summary>
        private static List<Edge> SplitOffsetEdges(IReadOnlyList<(Edge axis, Edge forward, Edge backward)> chain, ISurface surface,
            List<double> splitPositions)
        {
            List<Edge> res = new List<Edge>();
            for (int i = 0; i < chain.Count; i++) { res.Add(chain[i].forward); res.Add(chain[i].backward); }
            if (splitPositions.Count == 0) return res;
            res.Clear();
            for (int i = 0; i < chain.Count; i++)
            {
                foreach (Edge offsetEdge in new Edge[] { chain[i].forward, chain[i].backward })
                {
                    res.Add(offsetEdge);
                    if (offsetEdge.Curve3D == null) continue;
                    BoundingRect window = ProjectionWindow(surface, chain[i].axis, offsetEdge.Curve3D);
                    ICurve2D c2d = window.IsEmpty() ? surface.GetProjectedCurve(offsetEdge.Curve3D, Precision.eps)
                        : new ProjectedCurve(offsetEdge.Curve3D, surface, true, window);
                    if (c2d == null) continue;
                    BoundingRect ext = c2d.GetExtent();
                    SortedList<double, Vertex> splitHere = new SortedList<double, Vertex>();
                    for (int j = 0; j < splitPositions.Count; j++)
                    {
                        for (int period = -1; period <= 1; ++period)
                        {
                            if (period != 0 && !surface.IsUPeriodic) continue;
                            double u = splitPositions[j] + period * (surface.IsUPeriodic ? surface.UPeriod : 0.0);
                            if (u <= ext.Left + 1e-6 || u >= ext.Right - 1e-6) continue;
                            // the point where the fillet ends, expressed on the edge of the offset face
                            GeoPoint p = surface.PointAt(c2d.PointAt(ParameterAtU(c2d, u)));
                            double position = offsetEdge.Curve3D.PositionOf(p);
                            if (position <= 1e-6 || position >= 1.0 - 1e-6) continue;
                            splitHere[position] = new Vertex(offsetEdge.Curve3D.PointAt(position));
                        }
                    }
                    if (splitHere.Count > 0)
                    {
                        res.RemoveAt(res.Count - 1);
                        res.AddRange(offsetEdge.Split(splitHere, Precision.eps));
                    }
                }
            }
            return res;
        }

        /// <summary>
        /// The part of the (u,v) system where the curves along one edge of the chain are expected. On a closed
        /// spine the projection of a curve which comes close to the seam of the parameter range would otherwise
        /// jump from one period into the other and the resulting 2d curve would be useless. Empty (i.e. no hint
        /// needed) when the surface is not periodic in u.
        /// </summary>
        private static BoundingRect ProjectionWindow(ISurface surface, Edge axis, ICurve toProject)
        {
            if (!surface.IsUPeriodic || !(surface is SweptCircleSurface sweptCircle) || axis.Curve3D == null || toProject == null)
            {
                return BoundingRect.EmptyBoundingRect;
            }
            double length = sweptCircle.Spine.Length;
            if (length < Precision.eps) return BoundingRect.EmptyBoundingRect;
            // the middle of the edge is far away from the seam, so its parameter can be determined safely. Only the
            // center of the window is relevant: the projection maps every point into the period closest to it
            double period = surface.UPeriod;
            double uMiddle = sweptCircle.Spine.PositionOf(axis.Curve3D.PointAt(0.5));
            uMiddle -= Math.Floor(uMiddle / period) * period;
            double halfWidth = 0.5 * axis.Curve3D.Length / length * period + 0.01 * period;
            double vMiddle = surface.PositionOf(toProject.PointAt(0.5)).y;
            return new BoundingRect(uMiddle - halfWidth, vMiddle - 0.24 * surface.VPeriod,
                uMiddle + halfWidth, vMiddle + 0.24 * surface.VPeriod);
        }

        private static SimpleShape MakeSimpleShape(List<ICurve2D> curves)
        {
            if (curves.Count < 3) return null;
            List<ICurve2D> loop = SortToLoop(curves);
            if (loop == null) return null;
            Border bdr = Border.FromUnorientedList(loop.ToArray(), true);
            if (bdr == null || bdr.Area < Precision.eps) return null;
            return new SimpleShape(bdr);
        }

        /// <summary>
        /// Brings the curves into the order in which they form a closed loop, reversing them where necessary:
        /// starting with the first one, the curve whose end point is closest is appended. Returns null when the
        /// loop does not close, i.e. when the curves do not describe a single closed outline.
        /// </summary>
        private static List<ICurve2D> SortToLoop(List<ICurve2D> curves)
        {
            BoundingRect ext = BoundingRect.EmptyBoundingRect;
            for (int i = 0; i < curves.Count; i++) ext.MinMax(curves[i].GetExtent());
            double maxGap = 1e-4 * Math.Max(ext.Width, ext.Height);
            List<ICurve2D> sorted = new List<ICurve2D>(curves.Count) { curves[0] };
            List<ICurve2D> rest = new List<ICurve2D>(curves.GetRange(1, curves.Count - 1));
            while (rest.Count > 0)
            {
                GeoPoint2D at = sorted[sorted.Count - 1].EndPoint;
                int best = -1;
                bool reverse = false;
                double bestDistance = double.MaxValue;
                for (int i = 0; i < rest.Count; i++)
                {
                    if ((at | rest[i].StartPoint) < bestDistance) { bestDistance = at | rest[i].StartPoint; best = i; reverse = false; }
                    if ((at | rest[i].EndPoint) < bestDistance) { bestDistance = at | rest[i].EndPoint; best = i; reverse = true; }
                }
                ICurve2D next = rest[best];
                rest.RemoveAt(best);
                if (reverse) next.Reverse();
                sorted.Add(next);
            }
            if ((sorted[sorted.Count - 1].EndPoint | sorted[0].StartPoint) > maxGap) return null;
            return sorted;
        }

        /// <summary>
        /// Moves a 2d curve into the period [uSeam, uSeam+1] of a closed pipe surface, splitting it when it
        /// contains the seam.
        /// </summary>
        private static void PlaceInPeriod(ICurve2D curve, double uSeam, bool maySplit, List<ICurve2D> res)
        {
            BoundingRect ext = curve.GetExtent();
            if (ext.Right <= uSeam + 1e-6) res.Add(MovedByPeriod(curve, 1.0));
            else if (ext.Left >= uSeam - 1e-6 || !maySplit) res.Add(curve);
            else
            {
                ICurve2D[] parts = curve.Split(ParameterAtU(curve, uSeam));
                if (parts == null || parts.Length != 2) res.Add(curve);
                else
                {
                    PlaceInPeriod(parts[0], uSeam, false, res);
                    PlaceInPeriod(parts[1], uSeam, false, res);
                }
            }
        }

        /// <summary>
        /// Moves a 2d curve by whole periods in u. Move is used and not GetModified, because a
        /// <see cref="ProjectedCurve"/> can only be moved by whole periods (it stays a projected curve then),
        /// whereas GetModified would replace it by a polygonal approximation, which would show up as a lot of tiny
        /// edges in the resulting face.
        /// </summary>
        private static ICurve2D MovedByPeriod(ICurve2D curve, double periods)
        {
            ICurve2D res = curve.Clone();
            try
            {
                res.Move(periods, 0.0);
            }
            catch (ApplicationException)
            {
                res = curve.GetModified(ModOp2D.Translate(periods, 0.0));
            }
            return res;
        }

        /// <summary>Collects the (unique) points at the two ends of the period, they are connected by the seam.</summary>
        private static void CollectSeamPoint(GeoPoint2D p, double uSeam, List<GeoPoint2D> atSeam, List<GeoPoint2D> atPeriod)
        {
            List<GeoPoint2D> list = null;
            if (Math.Abs(p.x - uSeam) < 1e-6) list = atSeam;
            else if (Math.Abs(p.x - uSeam - 1.0) < 1e-6) list = atPeriod;
            if (list == null) return;
            for (int i = 0; i < list.Count; i++) if ((p | list[i]) < 1e-6) return;
            list.Add(p);
        }

        /// <summary>The parameter of a 2d curve which is monotonous in u at the given u value.</summary>
        private static double ParameterAtU(ICurve2D curve, double u)
        {
            double lo = 0.0, hi = 1.0;
            bool ascending = curve.EndPoint.x > curve.StartPoint.x;
            for (int i = 0; i < 60; i++)
            {
                double m = (lo + hi) / 2.0;
                if (curve.PointAt(m).x < u == ascending) lo = m;
                else hi = m;
            }
            return (lo + hi) / 2.0;
        }

        /// <summary>
        /// The arc of the pipe around the end of the chain: it connects the ends of the two offset edges and is
        /// also a part of the spherical face which fills the gap at this vertex.
        /// </summary>
        private static Ellipse EndArc((Edge axis, Edge forward, Edge backward) item, Vertex vtx, double radius)
        {
            Edge axis = item.axis;
            GeoPoint center = vtx.Position;
            GeoVector toOutside = axis.PrimaryFace.Surface.GetNormal(vtx.GetPositionOnFace(axis.PrimaryFace)).Normalized +
                                  axis.SecondaryFace.Surface.GetNormal(vtx.GetPositionOnFace(axis.SecondaryFace)).Normalized;
            Plane pln = new Plane(center, vtx == axis.Vertex1 ? axis.Curve3D.StartDirection : axis.Curve3D.EndDirection);
            GeoPoint p1 = CloserEndPoint(item.forward.Curve3D, center);
            GeoPoint p2 = CloserEndPoint(item.backward.Curve3D, center);
            if (Precision.IsEqual(p1, p2)) return null; // the two offset edges meet in a single point
            // a face has no normal in its pole (an edge which ends in the apex of a cone): the offset edges end at the
            // distance of the offset in the directions of the two normals there
            if (IsPoleOfFacesOf(axis, vtx)) toOutside = (p1 - center) + (p2 - center);
            Ellipse arc = Ellipse.Construct();
            arc.SetArc3Points(p1, center + radius * toOutside.Normalized, p2, pln);
            if (Math.Abs(arc.SweepParameter) > Math.PI) arc.SetArc3Points(p1, center - radius * toOutside.Normalized, p2, pln);
            return arc;
        }

        private static GeoPoint CloserEndPoint(ICurve curve, GeoPoint p)
        {
            return (curve.StartPoint | p) < (curve.EndPoint | p) ? curve.StartPoint : curve.EndPoint;
        }

        static List<Face> ConnectedList(Face startWith, HashSet<Face> visited = null, List<Face> result = null)
        {
            if (visited == null)
            {
                visited = new HashSet<Face>();
                result = new List<Face>();
            }
            result.Add(startWith);
            visited.Add(startWith);
            foreach (Edge edg in startWith.AllEdges)
            {
                Face other = edg.OtherFace(startWith);
                if (visited.Contains(other)) continue;
                visited.Add(other);
                ConnectedList(other, visited, result);
            }
            return result;
        }
        /// <summary>
        /// Whether <paramref name="curve"/>, modified by <paramref name="m"/>, is the straight line from <paramref name="sp"/> to
        /// <paramref name="ep"/>, checked at some points along the curve.
        /// </summary>
        private static bool IsStraight(ICurve2D curve, ModOp2D m, GeoPoint2D sp, GeoPoint2D ep)
        {
            double length = sp | ep;
            if (length < Precision.eps) return false;
            for (int i = 1; i < 16; i++)
            {
                GeoPoint2D p = m * curve.PointAt(i / 16.0);
                if (Math.Abs(Geometry.DistPL(p, sp, ep)) > 1e-9 * length) return false;
                double along = (p - sp) * (ep - sp) / (length * length);
                if (along < 0.0 || along > 1.0) return false;
            }
            return true;
        }
        /// <summary>
        /// The 2d curve of <paramref name="edge"/> for the offset of <paramref name="face"/>: the curve it has on
        /// the original face, moved into the (u,v) system of the offset surface. For every surface except the cone
        /// that system is the same one and <paramref name="toOffsetUv"/> is the identity.
        /// </summary>
        /// <summary>
        /// The modification which moves every point of <paramref name="surface"/> by the offset along its normal onto
        /// <paramref name="offsetSurface"/>, when there is one: a sphere is scaled about its centre. Such a modification
        /// turns an edge of a face into the exact edge of its offset face.
        /// </summary>
        private static bool OffsetAsModification(ISurface surface, ISurface offsetSurface, out ModOp toOffset)
        {
            toOffset = ModOp.Identity;
            if (surface is ISphere sphere && offsetSurface is ISphere offsetSphere && Precision.IsEqual(sphere.Center, offsetSphere.Center)
                && sphere.Radius > Precision.eps)
            {   // an offset beyond the centre turns the sphere inside out, the point with the same (u,v) is the opposite one
                double factor = offsetSphere.Radius / sphere.Radius;
                if (sphere.OutwardOriented != offsetSphere.OutwardOriented) factor = -factor;
                toOffset = ModOp.Scale(sphere.Center, factor);
                return true;
            }
            return false;
        }
        /// <summary>
        /// The 2d curve of <paramref name="edge"/> on the offset of <paramref name="face"/>. The offset surface has the
        /// same (u,v) system as the surface of the face (a cone up to <paramref name="toOffsetUv"/>), so the curve is the
        /// same one. A <see cref="ProjectedCurve"/>, however, is the projection of the 3d curve of the edge, which does
        /// not lie on the offset surface: <see cref="ISurface.Make3dCurve"/> can only interpolate the offset edge through
        /// a few points then (the seams of <see cref="Make3D.MakeSphereWithoutPoles(GeoPoint, double)"/>, circles, came
        /// out as splines 3e-3 off the offset sphere of radius 18, and the two faces along such a seam did not have the
        /// same outline). Where the offset is a modification of space (<see cref="OffsetAsModification"/>) the curve is
        /// the projection of the modified 3d curve instead, and the edge of the offset face is exact. A curve of an
        /// intersection is left as it is: its 3d curve is defined by two surfaces, of which only one is offset. For that
        /// and every other curve which is still interpolated, <see cref="MakeOffsetEdgePrecise"/> refines the 3d curve.
        /// </summary>
        private static ICurve2D OffsetCurve2D(Edge edge, Face face, ModOp2D toOffsetUv, ISurface offsetSurface)
        {
            ICurve2D c2d = edge.Curve2D(face).Clone();
            if (c2d is Path2D)
            {   // sine curve is not maintained (14.6.25) but was converted to Path2D
                c2d = face.Surface.GetProjectedCurve(edge.Curve3D, 0.0);
                if (!edge.Forward(face)) c2d.Reverse();
            }
            if (c2d is ProjectedCurve && toOffsetUv.IsIdentity && edge.Curve3D != null && !(edge.Curve3D is InterpolatedDualSurfaceCurve)
                && OffsetAsModification(face.Surface, offsetSurface, out ModOp toOffset))
            {
                ICurve offsetCurve = edge.Curve3D.CloneModified(toOffset);
                ProjectedCurve exact = new ProjectedCurve(offsetCurve, offsetSurface, edge.Forward(face), c2d.GetExtent());
                // the same curve in the same periods, anything else means that the assumptions above do not hold
                if ((exact.StartPoint | c2d.StartPoint) < 1e-6 && (exact.EndPoint | c2d.EndPoint) < 1e-6 && (exact.PointAt(0.5) | c2d.PointAt(0.5)) < 1e-6)
                {
                    c2d = exact;
                }
            }
            if (!toOffsetUv.IsIdentity)
            {
                ICurve2D modified = c2d.GetModified(toOffsetUv);
                if (modified is Path2D || modified is Polyline2D)
                {   // a curve which cannot be modified exactly (e.g. a ProjectedCurve) comes back as an approximation
                    // in pieces, and MakeFace would turn every piece into an edge of its own. The fillet needs the one
                    // edge parallel to the original edge, so the modified curve is approximated as a whole
                    ICurve2D original = c2d;
                    GeoPoint2D sp = toOffsetUv * original.StartPoint, ep = toOffsetUv * original.EndPoint;
                    if (IsStraight(original, toOffsetUv, sp, ep))
                    {   // e.g. an arc at a constant height of a cone: a line in (u,v), which the surface turns into an exact
                        // 3d curve, while a 3d curve made from a BSpline2D is only an interpolation through a few points
                        modified = new Line2D(sp, ep);
                    }
                    else
                    {
                        BSpline2D single = BSpline2D.Approximate(u => toOffsetUv * original.PointAt(u), 0.0);
                        if (single != null) modified = single;
                    }
                }
                c2d = modified;
            }
            c2d.UserData.Add("CADability.CurveToEdge", edge);
            return c2d;
        }
        /// <summary>
        /// Clips a closed loop of 2d curves on the offset of a cone at the apex of that cone (v = 0): the offset of a cone
        /// is the cone with its apex moved along the axis, so an offset towards the axis moves the outline of a face which
        /// reaches the old apex, or comes close to it, beyond the new one. That part would lie on the other nappe, where
        /// the surface is turned inside out and crosses the face itself. It is cut off and replaced by a line along v = 0,
        /// which becomes the pole edge of the offset face: the face ends in the apex as the original face does.
        /// The curves keep their "CADability.CurveToEdge" reference; the pole gets the one of a curve it replaces, with
        /// preference for the pole of the original face.
        /// </summary>
        /// <param name="loop">the curves of the loop in their order, on the offset surface</param>
        /// <param name="onNegativeNappe">true to keep the part with negative v, false for the part with positive v</param>
        /// <returns>the clipped loop, <paramref name="loop"/> itself when it does not cross the apex, null when
        /// nothing of it is left</returns>
        private static List<ICurve2D> ClipAtApex(List<ICurve2D> loop, bool onNegativeNappe)
        {
            const double vPrecision = 1e-9;
            double sign = onNegativeNappe ? -1.0 : 1.0;
            BoundingRect ext = BoundingRect.EmptyBoundingRect;
            foreach (ICurve2D c2d in loop) ext.MinMax(c2d.GetExtent());
            if ((onNegativeNappe ? ext.Top : -ext.Bottom) <= vPrecision) return loop; // all of it on the right nappe
            GeoPoint2D sp = new GeoPoint2D(ext.Left - 1.0, 0.0), ep = new GeoPoint2D(ext.Right + 1.0, 0.0);
            // the parts which are kept, and for each whether something was cut away right before it
            List<ICurve2D> kept = new List<ICurve2D>();
            List<object> removedBefore = new List<object>(); // the original edge of a removed curve, false for none
            object removed = false;
            bool anyRemoved = false;
            foreach (ICurve2D c2d in loop)
            {
                object original = c2d.UserData.GetData("CADability.CurveToEdge");
                List<double> positions = new List<double> { 0.0, 1.0 };
                foreach (GeoPoint2DWithParameter ip in c2d.Intersect(sp, ep))
                {
                    if (ip.par1 > 1e-9 && ip.par1 < 1.0 - 1e-9) positions.Add(ip.par1);
                }
                positions.Sort();
                for (int i = 0; i < positions.Count - 1; i++)
                {
                    if (positions[i + 1] - positions[i] < 1e-9) continue;
                    double v = sign * c2d.PointAt((positions[i] + positions[i + 1]) / 2.0).y;
                    if (v < -vPrecision)
                    {   // beyond the apex
                        if (!(removed is Edge removedEdge) || removedEdge.Curve3D != null) removed = original ?? true;
                        anyRemoved = true;
                        continue;
                    }
                    ICurve2D part = c2d;
                    if (positions.Count > 2)
                    {
                        part = c2d.Trim(positions[i], positions[i + 1]);
                        if (i > 0) part.StartPoint = new GeoPoint2D(part.StartPoint.x, 0.0);
                        if (i < positions.Count - 2) part.EndPoint = new GeoPoint2D(part.EndPoint.x, 0.0);
                        if (original != null) part.UserData["CADability.CurveToEdge"] = original;
                    }
                    kept.Add(part);
                    removedBefore.Add(removed);
                    removed = false;
                }
            }
            if (!anyRemoved) return loop;
            if (kept.Count == 0) return null;
            if (!(removed is bool)) removedBefore[0] = removed; // the loop is closed: cut away at its end is before its start
            List<ICurve2D> res = new List<ICurve2D>();
            for (int i = 0; i < kept.Count; i++)
            {
                if (!(removedBefore[i] is bool))
                {   // the pole: along v = 0 from the end of the part before to the start of this one
                    GeoPoint2D from = kept[(i + kept.Count - 1) % kept.Count].EndPoint, to = kept[i].StartPoint;
                    from.y = to.y = 0.0;
                    if (Math.Abs(from.x - to.x) > 1e-9)
                    {
                        Line2D pole = new Line2D(from, to);
                        if (removedBefore[i] is Edge edge) pole.UserData["CADability.CurveToEdge"] = edge;
                        res.Add(pole);
                    }
                }
                res.Add(kept[i]);
            }
            return res;
        }
        /// <summary>
        /// Replaces the 3d curve of an edge of an offset face by one which follows its 2d curve on the offset surface
        /// within a tenth of the precision. The offset face takes over the 2d curves of the original face, and the edge of
        /// the offset is the curve at the distance of the offset along the normals from the original edge: the same 2d
        /// curve on the offset surface. Where that 2d curve is no line, arc or ellipse (the curve of an intersection, a
        /// <see cref="ProjectedCurve"/>, or the spline to which the offset of a cone moves it), <see cref="ISurface.Make3dCurve"/>
        /// only interpolates a spline through eleven points of it, or through the knots of a 2d spline: up to 4e-3 off
        /// the offset surface for an edge of the length 20 between a cylinder and a torus, 2e-2 for an edge of the length
        /// 200 between a plane and a torus. The fillet of the offset along that edge is connected to this very curve.
        /// </summary>
        private static void MakeOffsetEdgePrecise(Edge edge, Face offsetFace)
        {
            ISurface surface = offsetFace.Surface;
            if (surface is PlaneSurface || !(edge.Curve3D is BSpline)) return;
            ICurve interpolated = edge.Curve3D;
            ICurve2D c2d = edge.Curve2D(offsetFace);
            if (!(c2d is ProjectedCurve) && !(c2d is BSpline2D)) return;
            double precision = Precision.eps * 0.1;
            GeoPoint OnSurface(double position) => surface.PointAt(c2d.PointAt(position));
            // a spline which was not interpolated, e.g. an exact edge on the offset of a sphere, stays as it is
            bool isPrecise = true;
            for (int i = 0; i < 16 && isPrecise; i++) isPrecise = interpolated.DistanceTo(OnSurface((i + 0.5) / 16.0)) < precision;
            if (isPrecise) return;
            ICurve precise = BSpline.Approximate(OnSurface, precision, 0.0, 1.0, 500);
            // the vertices were made from the ends of the interpolated curve, which are points of the 2d curve as well
            if (precise == null || (precise.StartPoint | interpolated.StartPoint) > Precision.eps || (precise.EndPoint | interpolated.EndPoint) > Precision.eps) return;
            edge.Curve3D = precise;
        }
        public static Shell[] GetOffset(this Shell shell, double offset)
        {
            // A shell of several closed parts (a solid with cavities as a boolean operation returns it, see
            // Shell.AddInnerHole, an island inside a cavity, several cavities): each part has an offset of its own, a solid
            // as a solid and a cavity as a cavity, and they are combined by how they are nested. All faces handed to the
            // boolean operation below at once lost the cavities (they are shells with a negative volume), or everything.
            if (NestedParts(shell, out List<NestedPart> topLevel)) return OffsetOfNestedParts(topLevel, offset);
            // A cavity (a closed shell which encloses a negative volume, its normals point into the hollow): its offset is
            // a cavity again. The boolean operation below assembles the result as a solid and drops every shell with a
            // negative volume, which is what the overhanging parts of the offset of a solid form when they close. So the
            // offset of a cavity was only found where no boolean operation was needed (all edges get a fillet), and was
            // empty otherwise, e.g. for every cavity that is made smaller. The offset of a cavity by a distance is the
            // offset of the solid which fills it by the opposite distance, turned inside out again.
            if (IsCavity(shell))
            {
                Shell filling = shell.Clone() as Shell;
                filling.ReverseOrientation();
                Shell[] res = OffsetOfSolid(filling, -offset);
                foreach (Shell part in res) part.ReverseOrientation();
                return res;
            }
            return OffsetOfSolid(shell, offset);
        }
        /// <summary>
        /// True for a cavity: a closed shell which encloses a negative volume, i.e. whose normals point into the hollow.
        /// The shell is not changed (the volume is taken from a copy, the mesh it needs is not the one the caller wants to
        /// find at the shell).
        /// </summary>
        private static bool IsCavity(Shell shell)
        {
            if (shell.Faces.Length == 0 || shell.HasOpenEdgesExceptPoles() || shell.IsOutwardOriented()) return false;
            Shell filling = shell.Clone() as Shell;
            filling.ReverseOrientation();
            // the ray of IsOutwardOriented may have met only edges and tangents: the volume decides
            return filling.Volume(Math.Max(Precision.eps, filling.GetExtent(0.0).Size * 1e-3)) > 0.0;
        }
        /// <summary>A closed part of a shell (see <see cref="NestedParts"/>) and the parts directly inside of it.</summary>
        private class NestedPart
        {
            public Shell Shell; // a copy of the part, oriented as in the shell
            public bool IsCavity;
            public Shell Solid; // the solid of the part: the part itself, or for a cavity the solid which fills it
            public List<NestedPart> Inside = [];
        }
        /// <summary>
        /// Splits a closed shell which consists of several parts (see <see cref="Shell.GetConnectedFaceSets"/>) into copies
        /// of these parts and nests them: the cavities of a solid are inside of it, an island is inside of a cavity. A
        /// part is inside of the smallest other part which contains one of its points. <paramref name="topLevel"/> gets the
        /// parts which are inside of no other part, either solids only or cavities only. False when the shell is open, is
        /// a single part, or the parts are not nested that way (a solid inside of a solid, a cavity inside of a cavity,
        /// solids beside cavities): such a shell is offset as a whole.
        /// </summary>
        private static bool NestedParts(Shell shell, out List<NestedPart> topLevel)
        {
            topLevel = null;
            if (shell.Faces.Length == 0 || shell.HasOpenEdgesExceptPoles()) return false;
            if (shell.GetConnectedFaceSets().Count < 2) return false;
            Shell copy = shell.Clone() as Shell; // the parts become shells of their own, which the faces of the caller must not
            List<NestedPart> parts = [];
            foreach (HashSet<Face> faces in copy.GetConnectedFaceSets())
            {
                NestedPart part = new NestedPart() { Shell = Shell.MakeShell(faces.ToArray()) };
                part.IsCavity = IsCavity(part.Shell);
                part.Solid = part.Shell;
                if (part.IsCavity)
                {
                    part.Solid = part.Shell.Clone() as Shell;
                    part.Solid.ReverseOrientation();
                }
                parts.Add(part);
            }
            topLevel = [];
            foreach (NestedPart part in parts)
            {
                GeoPoint onPart = PointOnShell(part.Shell);
                NestedPart outside = null;
                double outsideSize = double.MaxValue;
                foreach (NestedPart other in parts)
                {
                    if (other == part) continue;
                    BoundingBox extent = other.Solid.GetExtent(0.0);
                    if (!extent.Contains(onPart) || extent.Size >= outsideSize || !other.Solid.Contains(onPart)) continue;
                    outside = other;
                    outsideSize = extent.Size;
                }
                if (outside == null) topLevel.Add(part);
                else if (outside.IsCavity == part.IsCavity) return false; // a solid inside of a solid, a cavity inside of a cavity
                else outside.Inside.Add(part);
            }
            if (topLevel.Select(part => part.IsCavity).Distinct().Count() != 1) return false; // solids beside cavities
            return true;
        }
        /// <summary>A point on one of the faces of <paramref name="shell"/>, not on an edge.</summary>
        private static GeoPoint PointOnShell(Shell shell)
        {
            foreach (Face face in shell.Faces)
            {
                GeoPoint2D center = face.Domain.GetCenter();
                if (face.Area.Contains(center, false)) return face.Surface.PointAt(center);
            }
            return shell.Vertices[0].Position;
        }
        /// <summary>
        /// The offset of a shell of nested parts (see <see cref="NestedParts"/>). A solid is its offset without the holes of
        /// its cavities, a hole is the offset of the solid which fills the cavity by the opposite distance without the
        /// offsets of the islands inside of it. This holds to the outside and to the inside alike, also where offsets of
        /// different parts run into each other. Solids which grow into each other are united, holes which grow into each
        /// other as well; the holes of a shell of cavities only are cavities again.
        /// </summary>
        private static Shell[] OffsetOfNestedParts(List<NestedPart> topLevel, double offset)
        {
            List<Shell> res = [];
            if (topLevel[0].IsCavity)
            {
                foreach (NestedPart cavity in topLevel) res = UniteWithEach(res, HoleOfOffset(cavity, offset));
                foreach (Shell hole in res) hole.ReverseOrientation();
            }
            else
            {
                foreach (NestedPart solid in topLevel) res = UniteWithEach(res, SolidOfOffset(solid, offset));
            }
            return [.. res];
        }
        /// <summary>The offset of the solid <paramref name="solid"/> of a shell of nested parts, without its cavities.</summary>
        private static List<Shell> SolidOfOffset(NestedPart solid, double offset)
        {
            List<Shell> material = [.. GetOffset(solid.Shell, offset)];
            foreach (NestedPart cavity in solid.Inside)
            {
                foreach (Shell hole in HoleOfOffset(cavity, offset)) material = SubtractFromEach(material, hole);
            }
            return material;
        }
        /// <summary>
        /// The hole which the offset of the cavity <paramref name="cavity"/> of a shell of nested parts makes: the offset
        /// of the solid which fills it by the opposite distance, without the offsets of the islands inside of it.
        /// </summary>
        private static List<Shell> HoleOfOffset(NestedPart cavity, double offset)
        {
            List<Shell> hole = [.. OffsetOfSolid(cavity.Solid.Clone() as Shell, -offset)];
            foreach (NestedPart island in cavity.Inside)
            {
                foreach (Shell material in SolidOfOffset(island, offset)) hole = SubtractFromEach(hole, material);
            }
            return hole;
        }
        /// <summary>
        /// Adds the solids <paramref name="added"/> to the solids <paramref name="parts"/>, which do not overlap: a solid
        /// which overlaps some of them is united with them.
        /// </summary>
        private static List<Shell> UniteWithEach(List<Shell> parts, List<Shell> added)
        {
            List<Shell> res = [.. parts];
            foreach (Shell solid in added)
            {
                Shell united = solid;
                foreach (Shell part in res.ToArray())
                {
                    if (BoundingBox.Disjoint(part.GetExtent(0.0), united.GetExtent(0.0))) continue;
                    BooleanOperation bo = new BooleanOperation();
                    bo.SetShells(part, united, BooleanOperation.Operation.union);
                    Shell[] both = bo.Execute();
                    if (both == null || both.Length != 1) continue; // they do not overlap after all
                    res.Remove(part);
                    united = both[0];
                }
                res.Add(united);
            }
            return res;
        }
        /// <summary>
        /// Subtracts the solid <paramref name="tool"/> from each of the solids in <paramref name="parts"/> and returns what
        /// is left of them. A tool inside of a part becomes a cavity of it.
        /// </summary>
        private static List<Shell> SubtractFromEach(List<Shell> parts, Shell tool)
        {
            BoundingBox toolExtent = tool.GetExtent(0.0);
            List<Shell> res = [];
            foreach (Shell part in parts)
            {   // a tool in one part does not touch the other parts
                if (BoundingBox.Disjoint(part.GetExtent(0.0), toolExtent))
                {
                    res.Add(part);
                    continue;
                }
                BooleanOperation bo = new BooleanOperation();
                bo.SetShells(part, tool, BooleanOperation.Operation.difference);
                res.AddRange(bo.Execute());
            }
            return res;
        }
        /// <summary>
        /// The offset of a shell whose normals point to the outside (or of an open shell), see <see cref="GetOffset"/>.
        /// </summary>
        private static Shell[] OffsetOfSolid(Shell shell, double offset)
        {
            Face[] faces = shell.GetOffsetParts(offset, out bool allEdgesAreConnected);
            // every face vanished or turned inside out, e.g. a sphere or a torus offset to the inside by its radius or more:
            // there is no offset (a shell without faces would have no open edges and pass as a closed shell below)
            if (faces.Length == 0) return [];
            if (allEdgesAreConnected)
            {   // the offset is a closed shell, which needs no boolean operation, unless faces which are far apart on the
                // shell run into each other (e.g. the two ends of a ring which is open on one side, #683)
                Shell s = Shell.MakeShell(faces);
                if (!s.HasOpenEdgesExceptPoles() && !OffsetSelfIntersection.NonNeighboursMeet(faces, OffsetMeshPrecision(faces)))
                    return new Shell[] { s };
            }
            // this boolean operation is a "multipleFaces" operation, which is a special case of a "union" operation. 
            BooleanOperation bo = new BooleanOperation();
            bo.SetFaces(faces, offset > 0);
            return bo.Execute();
        }

        /// <summary>
        /// The precision of the triangulations with which <see cref="OffsetSelfIntersection.NonNeighboursMeet"/> looks for
        /// faces of an offset which run into each other: a thousandth of the size of the offset.
        /// </summary>
        private static double OffsetMeshPrecision(Face[] faces)
        {
            BoundingBox extent = BoundingBox.Empty;
            foreach (Face face in faces) extent.MinMax(face.GetExtent(0.0));
            return Math.Max(extent.Size * 1e-3, Precision.eps);
        }

        /// <summary>
        /// The faces the offset of this shell is made of: the offset of every face of the shell, a fillet along
        /// every convex edge (concave for a negative offset) and a spherical patch at every vertex where three or
        /// more of those fillets meet. The faces are already connected where they share an edge, but parts which
        /// stand out still have to be trimmed against each other, which is what <see cref="GetOffset"/> does with a
        /// boolean operation afterwards. Exposed separately because it is the part of the offset which can be
        /// tested and looked at on its own. For a cavity (a closed shell whose normals point into the hollow) the faces
        /// are those of the solid which fills it for the opposite distance, turned inside out; they must not be
        /// trimmed with <see cref="BooleanOperation.SetFaces"/>, which drops a shell of a negative volume
        /// (<see cref="GetOffset"/> trims the offset of the filling solid instead).
        /// </summary>
        /// <param name="shell">the shell to offset; its convexity decides which edges get a fillet</param>
        /// <param name="offset">the distance, positive to the outside</param>
        /// <param name="allEdgesAreConnected">true when every edge of the shell got a fillet or needs none, i.e.
        /// when the faces should already form a closed shell</param>
        public static Face[] GetOffsetParts(this Shell shell, double offset, out bool allEdgesAreConnected)
        {
            Dictionary<(Face, Edge), Edge> faceEdgeToParallelEdge = new Dictionary<(Face, Edge), Edge>(); // the parallel edges to the original edges, also depend on the face
            Dictionary<Vertex, List<Edge>> vertexToArcs = new Dictionary<Vertex, List<Edge>>(); // for each vertex there are the sides of the wedges, which build spherical wedges
            Dictionary<Face, Face> faceToOffsetFace = new Dictionary<Face, Face>(); // for each face of the original shell we have a face with the required offset here
            List<Face> filletFaces = new List<Face>(); // the "fillet" faces along the convex edges
            HashSet<Face> inverseFaces = new HashSet<Face>();
            List<Face> sphercalWegdes = new List<Face>(); // the sphreical faces fill the gaps between the fillets
                                                          // for the brep operation we need edge-face pairs, which should not be tested for intersection, because they connect adjacent parts like the offset faces with the fillets
                                                          // or the fillets with the spherical faces. Since each breop operation creates new faces and edges, we attach this information to the user data of the original parts
                                                          // and retrieve them after the brep operation is done.
            HashSet<(Edge, Face)> dontIntersect = new HashSet<(Edge, Face)>(); // NOT USED ANY MORE, these pairs will be connected and there is no need to calculate the intersection
                                                                               // set UserData with the original face and edge references to 
            // An edge which is convex in some parts and concave in others needs a fillet only in one kind of parts: it is
            // split where it changes, on a copy, the shell of the caller must stay as it is
            if (shell.Edges.Any(e => e.AdjacencyAlongEdge() == AdjacencyType.Mixed))
            {
                Shell split = shell.Clone() as Shell;
                if (SplitMixedEdges(split)) shell = split;
            }
            DebuggerContainer dc = new DebuggerContainer();
            foreach (Face face in shell.Faces)
            {   // makeparallel faces with the provided offset
                // The offset surface usually uses the same (u,v) system as the original one, so the 2d curves of
                // the face can be taken over unchanged. The cone is the exception: its v is shifted by the offset,
                // and GetOffsetSurface tells by how much. Same pattern as Face.GetOffsetFace.
                ModOp2D toOffsetUv = ModOp2D.Identity;
                ISurface offsetSurface;
                if (face.Surface is ConicalSurface conicalSurface) offsetSurface = conicalSurface.GetOffsetSurface(offset, out toOffsetUv);
                else offsetSurface = face.Surface.GetOffsetSurface(offset);
                if (offsetSurface == null) continue; // a sphere, cylinder or torus shrinking to 0
                GeoPoint2D cnt = face.Domain.GetCenter();
                // if the orentation is reversed (e.g. a cylinder will have a negativ radius) or the surface disappears, don't use it
                if (offsetSurface != null) // 
                {
                    // A cone ends at its apex: the part of the outline which the offset moves beyond the apex of the offset
                    // cone would lie on its other nappe, where the surface is turned inside out.
                    bool clipAtApex = false, onNegativeNappe = false;
                    if (face.Surface is ConicalSurface cone && offsetSurface is ConicalSurface)
                    {
                        clipAtApex = true;
                        onNegativeNappe = (cone.PointAt(cnt) - cone.Location) * cone.ZAxis < 0.0;
                    }
                    List<ICurve2D> outline = new List<ICurve2D>();
                    foreach (Edge edge in face.OutlineEdges) outline.Add(OffsetCurve2D(edge, face, toOffsetUv, offsetSurface));
                    if (clipAtApex)
                    {
                        List<ICurve2D> clipped = ClipAtApex(outline, onNegativeNappe);
                        if (clipped == null) clipAtApex = false; // nothing is left: the face is turned inside out as a whole
                        else outline = clipped;
                    }
                    Border outlineBorder = new Border(outline.ToArray(), true);
                    List<Border> holes = new List<Border>();
                    for (int i = 0; i < face.HoleCount; i++)
                    {
                        List<ICurve2D> hole = new List<ICurve2D>();
                        foreach (Edge edge in face.HoleEdges(i)) hole.Add(OffsetCurve2D(edge, face, toOffsetUv, offsetSurface));
                        if (clipAtApex)
                        {
                            hole = ClipAtApex(hole, onNegativeNappe);
                            if (hole == null) continue; // the hole is beyond the apex
                        }
                        Border holeBorder = new Border(hole.ToArray(), true);
                        holes.Add(holeBorder);
                    }
                    SimpleShape ss = new SimpleShape(outlineBorder, holes.ToArray());
                    Face offsetFace = Face.MakeFace(offsetSurface, ss);
                    offsetFace.UserData.Add("ShapeIt.OriginalFace", new FaceReference(offsetFace));
#if DEBUG
                    dc.Add(face);
                    dc.Add(offsetFace);
                    foreach (Vertex vtx in face.Vertices)
                    {
                        Line l = Line.TwoPoints(vtx.Position, vtx.Position + offset * face.Surface.GetNormal(vtx.GetPositionOnFace(face)).Normalized);
                        dc.Add(l);
                    }
#endif

                    // we need a reference from edges of the original face to the edges of the paralell face.
                    foreach (Edge edg in offsetFace.Edges)
                    {
                        MakeOffsetEdgePrecise(edg, offsetFace);
                        Edge originalEdge = edg.Curve2D(offsetFace).UserData["CADability.CurveToEdge"] as Edge;
                        if (originalEdge != null) faceEdgeToParallelEdge[(face, originalEdge)] = edg;
                        edg.Curve2D(offsetFace).UserData.Remove("CADability.CurveToEdge"); // no longer needed
                        if (edg.Curve3D is IGeoObject go)
                        {
                            go.UserData.Add("ShapeIt.OriginalEdge", new EdgeReference(edg));
                        }
                    }
                    faceToOffsetFace[face] = offsetFace;
                    // what is left of a face clipped at the apex is on the nappe of the original face, whatever its centre says
                    if ((!clipAtApex && offsetSurface.GetNormal(toOffsetUv * cnt) * face.Surface.GetNormal(cnt) < 0)
                        || (face.Surface is ISphere sphere && offsetSurface is ISphere offsetSphere && sphere.OutwardOriented != offsetSphere.OutwardOriented))
                    {   // this face is reversed, e.g. a cylinder, which now has negative radius
                        // we still need to create it, because we need the edges for the fillets, but we do not use it in the result.
                        // A sphere offset beyond its centre is reversed too, but it keeps its normals: both directions of
                        // curvature change their sign, and the normal with the same (u,v) belongs to the opposite point. The
                        // sphere of the radius (offset - radius) with normals pointing to its centre encloses a negative volume.
                        inverseFaces.Add(offsetFace);
                    }
                }
            }

            // the edges which need a fillet: convex edges (concave for an inner offset) whose two offset faces exist
            allEdgesAreConnected = true;
            Dictionary<Edge, (Edge forward, Edge backward)> filletEdges = new Dictionary<Edge, (Edge, Edge)>();
            foreach (Edge sedge in shell.Edges)
            {
                if (IsPoleEdge(sedge)) continue; // connects nothing; the apex of a cone gets its cap below
                AdjacencyType toCheckFor = offset > 0 ? AdjacencyType.Convex : AdjacencyType.Concave;
                // decided along the edge: at a vertex where the faces are tangential the sign is only noise
                AdjacencyType adjacency = sedge.AdjacencyAlongEdge();
                if (adjacency == AdjacencyType.Mixed) adjacency = sedge.Adjacency(); // a change which could not be split off
                if (adjacency == toCheckFor && faceEdgeToParallelEdge.TryGetValue((sedge.PrimaryFace, sedge), out Edge e1)
                    && faceEdgeToParallelEdge.TryGetValue((sedge.SecondaryFace, sedge), out Edge e2))
                {
                    filletEdges[sedge] = (e1, e2);
                }
                else if (adjacency != AdjacencyType.Open && adjacency != AdjacencyType.SameSurface && adjacency != AdjacencyType.Tangent) allEdgesAreConnected = false;
            }
            // The fillets are built independently and their end arcs meet the vertices only within a tolerance relative
            // to the size of the shell: the spine of a fillet along an intersection curve (InterpolatedDualSurfaceCurve)
            // is only about 1e-6 * size precise, so the center of its end arc may be a few 1e-6 off the vertex.
            // The same tolerance is used to connect the parts at the end.
            double connectPrecision = Math.Max(Precision.eps, shell.GetExtent(0.0).Size * 1e-6);
            // edges which continue each other tangentially share a single fillet: only then the pipe which folds
            // over itself at a tightly curved edge can be resolved, because both sheets belong to the same surface
            foreach (List<Edge> chain in FilletChains(filletEdges))
            {
                List<(Edge axis, Edge forward, Edge backward)> withOffsetEdges = new List<(Edge, Edge, Edge)>(chain.Count);
                for (int i = 0; i < chain.Count; i++) withOffsetEdges.Add((chain[i], filletEdges[chain[i]].forward, filletEdges[chain[i]].backward));
                Face[] fillets = MakeOffsetFillet(withOffsetEdges, offset,
                    inverseFaces.Contains(filletEdges[chain[0]].forward.PrimaryFace), inverseFaces.Contains(filletEdges[chain[0]].backward.PrimaryFace));
                if (fillets == null) continue;
                // only where the chain ends several fillets meet in a vertex and a spherical patch is needed: at
                // the junctions inside a chain the fillet simply continues, and a closed chain has no ends at all
                HashSet<Vertex> chainVertices = new HashSet<Vertex>();
                if (!ChainIsClosed(withOffsetEdges))
                {
                    chainVertices.Add(ChainEndVertex(withOffsetEdges, true));
                    chainVertices.Add(ChainEndVertex(withOffsetEdges, false));
                }
                foreach (Face fillet in fillets)
                {
                    if (fillet == null) continue;
                    fillet.UserData.Add("ShapeIt.OriginalFace", new FaceReference(fillet));
                    filletFaces.Add(fillet);
                    foreach (Edge edg in fillet.AllEdges)
                    {
                        if (edg.Curve3D is IGeoObject go && !go.UserData.ContainsData("ShapeIt.OriginalEdge"))
                        {
                            go.UserData.Add("ShapeIt.OriginalEdge", new EdgeReference(edg));
                        }
                        // the arcs at the ends of the chain are the sides of the spherical faces at those vertices
                        if (edg.Curve3D is Ellipse elli && elli.IsCircle && Math.Abs(elli.Radius - Math.Abs(offset)) < Precision.eps)
                        {
                            foreach (Vertex vtx in chainVertices)
                            {
                                if ((elli.Center | vtx.Position) > connectPrecision) continue;
                                if (!vertexToArcs.TryGetValue(vtx, out List<Edge> arcs)) vertexToArcs[vtx] = arcs = new List<Edge>();
                                if (!arcs.Contains(edg)) arcs.Add(edg);
                            }
                        }
                    }
                }
            }
            //#if DEBUG
            //            foreach ((Edge, Face) item in dontIntersect)
            //            {
            //                DebuggerContainer dc = new DebuggerContainer();
            //                dc.Add(item.Item1.Curve3D as IGeoObject);
            //                dc.Add(item.Item2);
            //                System.Diagnostics.Trace.WriteLine(item.Item1.GetHashCode().ToString() + " - - " + item.Item2.GetHashCode().ToString());
            //            }
            //#endif

            // The apex of a cone whose mantle moves away from the axis: the offset of the pole is an arc on the offset cone
            // around the apex, with the radius of the offset as the arcs at the ends of the fillets
            Dictionary<Vertex, List<(Face face, Edge pole, Edge arc)>> vertexToPoleArcs = new Dictionary<Vertex, List<(Face, Edge, Edge)>>();
            HashSet<Vertex> fullPoleCircle = new HashSet<Vertex>(); // the apex of a full cone: the arcs form a closed circle
            foreach (Vertex vtx in shell.Vertices)
            {
                List<(Face face, Edge pole, Edge arc)> poleArcs = new List<(Face, Edge, Edge)>();
                foreach (Edge pole in vtx.Edges)
                {
                    if (!IsPoleEdge(pole)) continue;
                    foreach (Face poleFace in new[] { pole.PrimaryFace, pole.SecondaryFace })
                    {   // one edge may be the pole of two faces
                        if (poleFace == null || !(poleFace.Surface is ConicalSurface)) continue;
                        if (!faceEdgeToParallelEdge.TryGetValue((poleFace, pole), out Edge arc)) continue;
                        if (arc.Curve3D == null || inverseFaces.Contains(arc.PrimaryFace)) continue; // still a pole, or nothing to connect to
                        poleArcs.Add((poleFace, pole, arc));
                    }
                }
                if (poleArcs.Count == 0) continue;
                vertexToPoleArcs[vtx] = poleArcs;
                bool closed = true;
                foreach ((Face _, Edge _, Edge arc) in poleArcs)
                {
                    closed &= poleArcs.Count(pa => pa.arc.Vertex1 == arc.Vertex2 || (pa.arc.Vertex1.Position | arc.Vertex2.Position) < connectPrecision) == 1
                        && poleArcs.Count(pa => pa.arc.Vertex2 == arc.Vertex1 || (pa.arc.Vertex2.Position | arc.Vertex1.Position) < connectPrecision) == 1;
                }
                if (closed) fullPoleCircle.Add(vtx);
            }
            foreach (Vertex vtx in shell.Vertices)
            {
                if (!vertexToArcs.TryGetValue(vtx, out List<Edge> arcs)) continue;
                // A cone cut through its apex (half a cone, a wedge of a cone): the pole arcs of the mantle are sides of the
                // spherical face at the apex like the arcs of the fillets of the edges which end there. They are arcs of a
                // small circle of the sphere, the arcs of the fillets are arcs of great circles.
                vertexToPoleArcs.TryGetValue(vtx, out List<(Face face, Edge pole, Edge arc)> poleArcsHere);
                if (poleArcsHere != null && !fullPoleCircle.Contains(vtx))
                {
                    arcs = new List<Edge>(arcs);
                    foreach ((Face _, Edge _, Edge arc) in poleArcsHere) if (!arcs.Contains(arc)) arcs.Add(arc);
                }
                for (int i = 0; i < arcs.Count - 1; i++)
                {
                    for (int j = i + 1; j < arcs.Count; j++)
                    {
                        if (Curves.GetCommonPlane(new ICurve[] { arcs[i].Curve3D, arcs[j].Curve3D }, out Plane _))
                        {   // two tangential edges in a vertex create the same arc edge and should be connected
                            dontIntersect.Add((arcs[i], arcs[j].PrimaryFace));
                            dontIntersect.Add((arcs[j], arcs[i].PrimaryFace));
                        }
                    }
                }
                if (arcs.Count < 3) continue; // this is not a valid spherical face
                if (arcs.Count > 3)
                {   // three arcs follow each other in any order, more of them (a vertex of four or more faces, the apex of a
                    // pyramid) have to be in the order of the outline: Border.FromUnorientedList connects each to the next one
                    List<Edge> sorted = SortedToLoop(arcs, connectPrecision);
                    if (sorted != null) arcs = sorted;
                }
                GeoVector toOutside = GeoVector.NullVector;
                foreach (Face face in vtx.Faces.Intersect(shell.Faces)) // only use faces of this shell
                {
                    GeoPoint2D uv = vtx.GetPositionOnFace(face);
                    if (poleArcsHere != null)
                    {   // a face has no normal in its pole: the normal along the ruling in the middle of the pole
                        foreach ((Face poleFace, Edge pole, Edge _) in poleArcsHere)
                        {
                            if (poleFace != face) continue;
                            GeoPoint2D onPole = pole.Curve2D(face).PointAt(0.5);
                            uv = new GeoPoint2D(onPole.x, face.Domain.GetCenter().y); // the pole of a cone is a line along u
                        }
                    }
                    GeoVector n = face.Surface.GetNormal(uv);
                    if (n.IsNullVector()) continue;
                    toOutside += n.Normalized;
                }
                toOutside.ArbitraryNormals(out GeoVector dirx, out GeoVector diry);
                SphericalSurface sphericalSurface = new SphericalSurface(vtx.Position, offset * toOutside.Normalized, offset * dirx.Normalized, offset * diry.Normalized);
                if (ReachesPoleCircle(vtx.Position, offset * toOutside, arcs))
                {   // the poles are perpendicular to the middle of the patch. The patch at a sharp corner reaches further than 90°
                    // from its middle (104° at a corner of the base of a pyramid), so it may contain a pole or pass close to it,
                    // and its outline is no closed curve in (u,v): the sphere is laid out with its poles as far from the arcs as
                    // possible (#681)
                    sphericalSurface = SphereForPatch(vtx.Position, arcs, offset) ?? sphericalSurface;
                }
                if (poleArcsHere != null && !fullPoleCircle.Contains(vtx))
                {   // the normals at an apex spread widely (by 153° for half a cone of radius 10 and height 20), and their sum
                    // is no good centre: the sphere is laid out by the arcs themselves, which are sorted to a loop
                    arcs = SortedToLoop(arcs, connectPrecision);
                    if (arcs == null) continue; // the arcs do not close: a concave edge ends in the apex as well
                    sphericalSurface = SphereForPatch(vtx.Position, arcs, offset);
                    if (sphericalSurface == null) continue;
                }
                List<ICurve2D> curvesOnSphere = new List<ICurve2D>();
                BoundingRect domain = BoundingRect.EmptyBoundingRect;
                for (int i = 0; i < arcs.Count; i++)
                {
                    ICurve2D c2d = sphericalSurface.GetProjectedCurve(arcs[i].Curve3D, Precision.eps);
                    if (domain.IsEmpty()) domain.MinMax(c2d.GetExtent());
                    else
                    {
                        SurfaceHelper.AdjustPeriodic(sphericalSurface, domain, c2d);
                        domain.MinMax(c2d.GetExtent());
                    }
                    curvesOnSphere.Add(c2d);
                }
                Border bdr = Border.FromUnorientedList(curvesOnSphere.ToArray(), true); // we would need to sort the curves when more than 3
                Face sphere = Face.MakeFace(sphericalSurface, new SimpleShape(bdr));
                for (int i = 0; i < arcs.Count; i++) sphere.UseEdge(arcs[i]);

                //sphere.ReverseOrientation();
                sphercalWegdes.Add(sphere);
                foreach (Edge edg in sphere.Edges)
                {
                    for (int i = 0; i < arcs.Count; i++)
                    {
                        if (Curves.GetCommonPlane(edg.Curve3D, arcs[i].Curve3D, out Plane _))
                        {
                            dontIntersect.Add((edg, arcs[i].PrimaryFace));
                            dontIntersect.Add((arcs[i], sphere));
                        }
                    }
                }
            }
            // Where the pole arcs form a full circle (the apex of a full cone), the gap is closed by a cap of the sphere
            // around the apex. One piece of the cap for each face which has its pole there, with its own pole in the
            // direction of the axis.
            // The same where the apex is on the border of an open shell and no fillet ends there (half a cone, a quarter of
            // a cone, #683): a curve on a cone through its apex arrives along a ruling, and the normals along a ruling lie
            // in the plane of the ruling and the axis. The sides of the pieces of the cap are arcs in these planes, which is
            // where Thicken puts the side faces of the wall along these edges.
            HashSet<Vertex> capped = new HashSet<Vertex>(fullPoleCircle);
            foreach (Vertex vtx in vertexToPoleArcs.Keys)
            {
                if (!vertexToArcs.ContainsKey(vtx) && vtx.Edges.Any(e => !IsPoleEdge(e) && e.SecondaryFace == null)) capped.Add(vtx);
            }
            foreach (Vertex vtx in capped)
            {
                List<(Face face, Edge pole, Edge arc)> poleArcs = vertexToPoleArcs[vtx];
                List<Face> cap = new List<Face>();
                foreach ((Face face, Edge _, Edge arc) in poleArcs)
                {
                    ConicalSurface cone = face.Surface as ConicalSurface;
                    // from the inside of the face to its apex
                    GeoVector toApex = cone.ZAxis.Normalized;
                    if ((cone.Location - cone.PointAt(face.Domain.GetCenter())) * toApex < 0.0) toApex = -toApex;
                    toApex.ArbitraryNormals(out GeoVector dirx, out GeoVector diry);
                    // a negative offset is the cap of a conical cavity: its normal points to the apex, which is what
                    // a left-handed sphere does
                    double radius = Math.Abs(offset);
                    if (offset < 0) diry = -diry;
                    SphericalSurface sphericalSurface = new SphericalSurface(vtx.Position, radius * dirx, radius * diry, radius * toApex);
                    if (!(sphericalSurface.GetProjectedCurve(arc.Curve3D, Precision.eps) is Line2D onSphere) || Math.Abs(onSphere.StartPoint.y - onSphere.EndPoint.y) > 1e-9) { cap = null; break; }
                    BoundingRect domain = new BoundingRect(Math.Min(onSphere.StartPoint.x, onSphere.EndPoint.x), onSphere.StartPoint.y, Math.Max(onSphere.StartPoint.x, onSphere.EndPoint.x), Math.PI / 2.0);
                    Face sphere = Face.MakeFace(sphericalSurface, domain);
                    if (!sphere.UseEdge(arc)) { cap = null; break; }
                    sphere.UserData.Add("ShapeIt.OriginalFace", new FaceReference(sphere));
                    foreach (Edge edg in sphere.AllEdges)
                    {
                        if (edg.Curve3D is IGeoObject go && !go.UserData.ContainsData("ShapeIt.OriginalEdge")) go.UserData.Add("ShapeIt.OriginalEdge", new EdgeReference(edg));
                    }
                    cap.Add(sphere);
                }
                if (cap != null) sphercalWegdes.AddRange(cap);
            }
            HashSet<Face> faces = new HashSet<Face>(faceToOffsetFace.Values); // the raw offset faces
            faces.ExceptWith(inverseFaces); // these faces will not appear in the result
            faces.UnionWith(filletFaces); // the fillets on the edges
            faces.UnionWith(sphercalWegdes); // the spherical faces on the vertices
                                             // faces contains all the faces for the offset shell, the edges are properly connected but some parts are standing out
            Face[] res = faces.ToArray();
            // the parts are built independently and only meet exactly in theory: where a fillet has been split at a
            // fold, the 2d operations which cut it leave the common point a few 1e-6 apart, so the tolerance for
            // connecting them has to be relative to the size of the shell
            Shell.ConnectFaces(res, connectPrecision);
            return res;
        }
        internal static Shell RoundEdgesOld(this Shell shell, IEnumerable<Edge> edges, double radius)
        {
            if (radius < 0) radius = -radius; // radius always >0
            List<Shell> shellsToSubtract = new List<Shell>();
            List<Shell> shellsToAdd = new List<Shell>();
            Dictionary<Face, Edge> tangentialEdges = new Dictionary<Face, Edge>(); // edges of the fillet which are tangential to a face of the original shell
            bool isConvex = false;
            foreach (Edge edgeToRound in edges)
            {
                double dist = 0.0;
                switch (Adjacency(edgeToRound))
                {
                    case AdjacencyType.Convex:
                        isConvex = true;
                        dist = -radius;
                        break; // the fillet will be subtracted
                    case AdjacencyType.Concave:
                        isConvex = false;
                        dist = radius;
                        break; // the fillet will be added
                    default: continue; // tangential or mixed: not possible to round
                }
                // for documentation we assume the following:
                // the edge edgeToRound is going from left to right. We call one of the faces top, the other bottom.
                // we create a body here which we call fillet. The fillet may be removed from the shell or added to the shell depending on whether the edge is convex or concav
                // the fillet is bounded by 5 surfaces/faces: the swept circle, the bottom and top surface (part of bottom and top faces) and the two lids on the left and right side.
                ISurface topSurface = edgeToRound.PrimaryFace.Surface; // for previty
                ISurface bottomSurface = edgeToRound.SecondaryFace.Surface;
                ICurve leadingEdge = edgeToRound.Curve3D.Clone();
                if (!edgeToRound.Forward(edgeToRound.PrimaryFace)) leadingEdge.Reverse(); // always forward on topSurface
                // we are looking for the three vertices on each side of the "negative fillet" (the part we want to remove from the shell
                // this "negative fillet" is bounded by the two offset surfaces, the fillet surface (swept circle) and the two sides. For the sides we can either
                // use the third face of the vertex of the edge e (if there is exactely a third face - which is in most cases) or a plane perpendicular ti the start or endpoint of the edge
                ISurface topOffset = topSurface.GetOffsetSurface(dist);
                ISurface bottomOffset = bottomSurface.GetOffsetSurface(dist);
                if (topOffset == null || bottomOffset == null) continue; // e.g. a sphere shrinking to a point
                topOffset.Domain = edgeToRound.PrimaryFace.Domain;
                bottomOffset.Domain = edgeToRound.SecondaryFace.Domain;
                PlaneSurface leftPlane = new PlaneSurface(new Plane(leadingEdge.StartPoint, -leadingEdge.StartDirection));
                PlaneSurface rightPlane = new PlaneSurface(new Plane(leadingEdge.EndPoint, leadingEdge.EndDirection));
                GeoPoint filletAxisLeft = leadingEdge.StartPoint; // a first guess for the intersection, typically a good start
                GeoPoint filletAxisRight = leadingEdge.EndPoint; // the start and endpoint of the axis (spine) of the swept circle
                BoundingRect plnBounds = new BoundingRect(GeoPoint2D.Origin, radius, radius);
                BoundingRect topDomain = edgeToRound.PrimaryFace.Domain; // the domains of the top and bottom surfaces may be a little bit bigger than the original domains
                BoundingRect bottomDomain = edgeToRound.SecondaryFace.Domain;
                if (!CADability.GeoObject.Surfaces.IntersectThreeSurfaces(topOffset, edgeToRound.PrimaryFace.Domain, bottomOffset, edgeToRound.SecondaryFace.Domain, leftPlane, plnBounds,
                    ref filletAxisLeft, out GeoPoint2D uv11, out GeoPoint2D uv12, out GeoPoint2D uv13)) return null;
                SurfaceHelper.AdjustPeriodic(topSurface, topDomain, ref uv11);
                SurfaceHelper.AdjustPeriodic(bottomSurface, bottomDomain, ref uv12);
                topDomain.MinMax(uv11);
                bottomDomain.MinMax(uv12);
                if (!CADability.GeoObject.Surfaces.IntersectThreeSurfaces(topOffset, edgeToRound.PrimaryFace.Domain, bottomOffset, edgeToRound.SecondaryFace.Domain, rightPlane, plnBounds,
                    ref filletAxisRight, out GeoPoint2D uv21, out GeoPoint2D uv22, out GeoPoint2D uv23)) return null;
                SurfaceHelper.AdjustPeriodic(topSurface, topDomain, ref uv21);
                SurfaceHelper.AdjustPeriodic(bottomSurface, bottomDomain, ref uv22);
                topDomain.MinMax(uv21);
                bottomDomain.MinMax(uv22);
                IDualSurfaceCurve filletAxisCurve = topOffset.GetDualSurfaceCurves(topDomain, bottomOffset, bottomDomain, new List<GeoPoint>([filletAxisLeft, filletAxisRight]))
                    .MinBy(dsc => dsc.Curve3D.DistanceTo(filletAxisLeft) + dsc.Curve3D.DistanceTo(filletAxisRight));
                if (filletAxisCurve == null) return null;
                Vertex lt, lb, rb, rt; // the four vertices, left plane (lid) with bottom face lb, etc.
                // we calculate the four vertices as intersection of the swept circle with the left and right plane and the top and bottom surface
                SweptCircleSurface swc = new SweptCircleSurface(filletAxisCurve.Curve3D, radius);
                GeoPoint2D uvswc, uvs;
                if (BoxedSurfaceExtension.FindTangentialIntersectionPoint(leftPlane.Location, leftPlane.Normal, swc, bottomSurface, out uvswc, out uvs))
                {
                    GeoPoint ipswc = swc.PointAt(uvswc);
                    GeoPoint ips = bottomSurface.PointAt(uvs);
                    lb = new Vertex(new GeoPoint(ipswc, ips)); // both points should be almost identical
                }
                else return null;
                if (BoxedSurfaceExtension.FindTangentialIntersectionPoint(leftPlane.Location, leftPlane.Normal, swc, topSurface, out uvswc, out uvs))
                {
                    GeoPoint ipswc = swc.PointAt(uvswc);
                    GeoPoint ips = topSurface.PointAt(uvs);
                    lt = new Vertex(new GeoPoint(ipswc, ips)); // both points should be almost identical
                }
                else return null;
                if (BoxedSurfaceExtension.FindTangentialIntersectionPoint(rightPlane.Location, rightPlane.Normal, swc, bottomSurface, out uvswc, out uvs))
                {
                    GeoPoint ipswc = swc.PointAt(uvswc);
                    GeoPoint ips = bottomSurface.PointAt(uvs);
                    rb = new Vertex(new GeoPoint(ipswc, ips)); // both points should be almost identical
                }
                else return null;
                if (BoxedSurfaceExtension.FindTangentialIntersectionPoint(rightPlane.Location, rightPlane.Normal, swc, topSurface, out uvswc, out uvs))
                {
                    GeoPoint ipswc = swc.PointAt(uvswc);
                    GeoPoint ips = topSurface.PointAt(uvs);
                    rt = new Vertex(new GeoPoint(ipswc, ips)); // both points should be almost identical
                }
                else return null;
                filletAxisCurve.Trim(filletAxisLeft, filletAxisRight); // the axis for the fillet
                // construct the left lid of the "negative fillet"
                // now lets construct the lid as a face
                IDualSurfaceCurve lid1crv1 = topSurface.GetDualSurfaceCurves(edgeToRound.PrimaryFace.Domain, leftPlane, new BoundingRect(GeoPoint2D.Origin, radius, radius),
                    new List<GeoPoint>([lt.Position, leadingEdge.StartPoint])).MinBy(dsc => dsc.Curve3D.DistanceTo(lt.Position));
                if (lid1crv1 == null) return null;
                lid1crv1.Trim(leadingEdge.StartPoint, lt.Position); // lt.Location
                IDualSurfaceCurve lid1crv2 = bottomSurface.GetDualSurfaceCurves(edgeToRound.SecondaryFace.Domain, leftPlane, new BoundingRect(GeoPoint2D.Origin, radius, radius),
                    new List<GeoPoint>([lb.Position, leadingEdge.StartPoint])).MinBy(dsc => dsc.Curve3D.DistanceTo(lb.Position));
                if (lid1crv2 == null) return null;
                lid1crv2.Trim(lb.Position, leadingEdge.StartPoint);
                Arc2D arc2DOnLeftPlane = new Arc2D(leftPlane.PositionOf(filletAxisLeft), radius, leftPlane.PositionOf(lt.Position), leftPlane.PositionOf(lb.Position), false);
                if (!isConvex) arc2DOnLeftPlane.Complement();
                ICurve lid1crv3 = leftPlane.Make3dCurve(arc2DOnLeftPlane);
                lid1crv3.StartPoint = lt.Position; // for better precision, should be almost equal
                lid1crv3.EndPoint = lb.Position;
                Edge le1;
                Edge le2;
                Edge le3;
                Face leftLid;
                if (isConvex)
                {
                    le1 = new Edge(null, lid1crv1.Curve3D, null, lid1crv1.Curve2D2, true);
                    le1.UseVertices(lb, lt);
                    le2 = new Edge(null, lid1crv3, null, arc2DOnLeftPlane, true);
                    le2.UseVertices(lb, lt);
                    le3 = new Edge(null, lid1crv2.Curve3D, null, lid1crv2.Curve2D2, true);
                    le3.UseVertices(lb, lt);
                    leftLid = Face.MakeFace(leftPlane, new Edge[] { le1, le2, le3 });
                }
                else
                {
                    lid1crv1.Reverse();
                    lid1crv3.Reverse();
                    lid1crv2.Reverse();
                    arc2DOnLeftPlane.Reverse();
                    le1 = new Edge(null, lid1crv1.Curve3D, null, lid1crv1.Curve2D2, true);
                    le1.UseVertices(lb, lt);
                    le2 = new Edge(null, lid1crv3, null, arc2DOnLeftPlane, true);
                    le2.UseVertices(lb, lt);
                    le3 = new Edge(null, lid1crv2.Curve3D, null, lid1crv2.Curve2D2, true);
                    le3.UseVertices(lb, lt);
                    leftLid = Face.MakeFace(leftPlane, new Edge[] { le3, le2, le1 });
                }
#if DEBUG
                for (int i = 0; i < leftLid.OutlineEdges.Length; i++)
                {
                    int j = (i + 1) % leftLid.OutlineEdges.Length;
                    double d = leftLid.OutlineEdges[i].EndVertex(leftLid).Position | leftLid.OutlineEdges[j].StartVertex(leftLid).Position;
                }
                leftLid.CheckConsistency();
#endif

                // construct the right lid of the "negative fillet"
                // now lets construct the lid as a face
                IDualSurfaceCurve lid2crv1 = topSurface.GetDualSurfaceCurves(edgeToRound.PrimaryFace.Domain, rightPlane, new BoundingRect(GeoPoint2D.Origin, radius, radius),
                    new List<GeoPoint>([rt.Position, leadingEdge.EndPoint])).MinBy(dsc => dsc.Curve3D.DistanceTo(rt.Position));
                if (lid2crv1 == null) return null;
                lid2crv1.Trim(rt.Position, leadingEdge.EndPoint);
                IDualSurfaceCurve lid2crv2 = bottomSurface.GetDualSurfaceCurves(edgeToRound.SecondaryFace.Domain, rightPlane, new BoundingRect(GeoPoint2D.Origin, radius, radius),
                    new List<GeoPoint>([rb.Position, leadingEdge.EndPoint])).MinBy(dsc => dsc.Curve3D.DistanceTo(rb.Position));
                if (lid2crv2 == null) return null;
                lid2crv2.Trim(leadingEdge.EndPoint, rb.Position);
                Arc2D arc2DOnRightPlane = new Arc2D(rightPlane.PositionOf(filletAxisRight), radius, rightPlane.PositionOf(rb.Position), rightPlane.PositionOf(rt.Position), false);
                if (!isConvex) arc2DOnRightPlane.Complement();
                ICurve lid2crv3 = rightPlane.Make3dCurve(arc2DOnRightPlane);
                lid2crv3.StartPoint = rb.Position;
                lid2crv3.EndPoint = rt.Position;
                Edge re1;
                Edge re2;
                Edge re3;
                Face rightLid;
                if (isConvex)
                {
                    re1 = new Edge(null, lid2crv1.Curve3D, null, lid2crv1.Curve2D2, true);
                    re1.UseVertices(rb, rt);
                    re2 = new Edge(null, lid2crv3, null, arc2DOnRightPlane, true);
                    re2.UseVertices(rb, rt);
                    re3 = new Edge(null, lid2crv2.Curve3D, null, lid2crv2.Curve2D2, true);
                    re3.UseVertices(rb, rt);
                    rightLid = Face.MakeFace(rightPlane, new Edge[] { re1, re2, re3 });
                }
                else
                {
                    lid2crv1.Reverse();
                    lid2crv3.Reverse();
                    lid2crv2.Reverse();
                    arc2DOnRightPlane.Reverse();
                    re1 = new Edge(null, lid2crv1.Curve3D, null, lid2crv1.Curve2D2, true);
                    re1.UseVertices(rb, rt);
                    re2 = new Edge(null, lid2crv3, null, arc2DOnRightPlane, true);
                    re2.UseVertices(rb, rt);
                    re3 = new Edge(null, lid2crv2.Curve3D, null, lid2crv2.Curve2D2, true);
                    re3.UseVertices(rb, rt);
                    rightLid = Face.MakeFace(rightPlane, new Edge[] { re3, re2, re1 });
                }
#if DEBUG
                for (int i = 0; i < rightLid.OutlineEdges.Length; i++)
                {
                    int j = (i + 1) % rightLid.OutlineEdges.Length;
                    double d = rightLid.OutlineEdges[i].EndVertex(rightLid).Position | rightLid.OutlineEdges[j].StartVertex(rightLid).Position;
                }
                rightLid.CheckConsistency();
#endif

                // now we need the tangential edges between the swept arc and the top rsp. bottom face
                // we could do an intersection, which is currently numerical instable with tangential intersections
                // or we get the perpendicular projection of the filletAxisCurve on both surfaces
                ICurve topTangentialCurve = topSurface.Make3dCurve(filletAxisCurve.Curve2D1);
                topTangentialCurve.StartPoint = lt.Position; // adjust the curve to the already calculated vertices
                topTangentialCurve.EndPoint = rt.Position;
                ICurve bottomTangentialCurve = bottomSurface.Make3dCurve(filletAxisCurve.Curve2D2);
                bottomTangentialCurve.StartPoint = lb.Position; // adjust the curve to the already calculated vertices
                bottomTangentialCurve.EndPoint = rb.Position;
                ICurve edgeCurve = leadingEdge.Clone();
                // le1 and re1 are two edges we need for the top face, the orientation of the topTangentialCurve and edgeCurve and the order must be tested
                // the filletAxisCurve and the leadingEdge have the same orientation.
                // on the top face, the edgCurve must have the same orientation as the edgeToRound
                Edge[] topEdges = new Edge[4];
                Face topFace;
                if (isConvex)
                {
                    topTangentialCurve.Reverse();
                    topEdges[0] = new Edge(null, topTangentialCurve, null, filletAxisCurve.Curve2D1.CloneReverse(true), true);
                    topEdges[1] = le1; // we know the 2d curve but cannot provide it
                    topEdges[2] = new Edge(null, edgeCurve, null, edgeToRound.Curve2D(edgeToRound.PrimaryFace), true);
                    topEdges[3] = re1;
                    topFace = Face.MakeFace(topSurface.Clone(), topEdges);
                }
                else
                {
                    ISurface surface = topSurface.Clone();
                    ModOp2D rev = surface.ReverseOrientation();
                    ICurve2D tan = filletAxisCurve.Curve2D1.GetModified(rev);
                    topEdges[3] = new Edge(null, topTangentialCurve, null, tan, true);
                    topEdges[2] = le1; // we know the 2d curve but cannot provide it
                    ICurve2D lead = edgeToRound.Curve2D(edgeToRound.PrimaryFace).GetModified(rev);
                    lead.Reverse();
                    edgeCurve.Reverse();
                    topEdges[1] = new Edge(null, edgeCurve, null, lead, true);
                    topEdges[0] = re1;
                    topFace = Face.MakeFace(surface, topEdges);
                }
#if DEBUG
                topFace.CheckConsistency();
#endif

                Edge[] bottomEdges = new Edge[4];
                Face bottomFace;
                if (isConvex)
                {
                    bottomEdges[3] = new Edge(null, bottomTangentialCurve, null, filletAxisCurve.Curve2D2.CloneReverse(edgeToRound.Forward(edgeToRound.SecondaryFace)), true);
                    bottomEdges[2] = le3; // we know the 2d curve but cannot provide it
                    bottomEdges[1] = topEdges[2];
                    bottomEdges[0] = re3;
                    bottomFace = Face.MakeFace(bottomSurface.Clone(), bottomEdges);
                }
                else
                {
                    ISurface surface = bottomSurface.Clone();
                    ModOp2D rev = surface.ReverseOrientation();
                    bottomTangentialCurve.Reverse();
                    ICurve2D tan = filletAxisCurve.Curve2D2.GetModified(rev);
                    bottomEdges[0] = new Edge(null, bottomTangentialCurve, null, tan, true);
                    bottomEdges[1] = le3; // we know the 2d curve but cannot provide it
                    bottomEdges[2] = topEdges[1];
                    bottomEdges[3] = re3;
                    bottomFace = Face.MakeFace(surface.Clone(), bottomEdges);
                }
#if DEBUG
                bottomFace.CheckConsistency();
#endif

                ISurface sweptCircle;
                sweptCircle = SweptCircleSurface.MakePipeSurface(filletAxisCurve.Curve3D, radius, filletAxisCurve.Curve3D.PointAt(0.5) - leadingEdge.PointAt(0.5));
                //GeoPoint2D dbguv = new GeoPoint2D(0, 2 * Math.PI - Math.PI / 4);
                //GeoPoint dbg3d = sweptCircle.PointAt(dbguv);
                //GeoVector dbgudir = sweptCircle.UDirection(dbguv);
                //GeoVector dbgvdir = sweptCircle.VDirection(dbguv);
                //GeoVector dbgdir = sweptCircle.GetNormal(dbguv);
                //ModOp2D revo = sweptCircle.ReverseOrientation();
                //GeoPoint dbg3d1 = sweptCircle.PointAt(revo * dbguv);
                //GeoPoint2D uvxxx = sweptCircle.PositionOf(dbg3d);
                //dbg3d1 = sweptCircle.PointAt(uvxxx);
                //GeoVector dbgdir1 = sweptCircle.GetNormal(revo * dbguv);
                //GeoVector dbgudir1 = sweptCircle.UDirection(revo * dbguv);
                //GeoVector dbgvdir1 = sweptCircle.VDirection(revo * dbguv);

                // we need bounds for sweptCircle to enable Makeface to use BoxedSurface methods
                sweptCircle.Domain = new BoundingRect(0, Math.PI / 2, 1, 3 * Math.PI / 2);
                //sweptCircle.PointAt(GeoPoint2D.Origin);
                //Face dbgfc = Face.MakeFace(sweptCircle, new BoundingRect(0.0, Math.PI / 2, 1.0, 3 * Math.PI / 2));
                //Face dbgfc1 = Face.MakeFace(sweptCircle, new BoundingRect(0.0, 3 * Math.PI / 2, 1.0, 5 * Math.PI / 2));
                //SimpleShape dbgss = dbgfc.Area;
                //sweptCircle.Intersect(Line.TwoPoints(GeoPoint.Origin, new GeoPoint(100, 100, 100)), new BoundingRect(0.1, 0, 0.2, 0.5), out GeoPoint[] ips, out GeoPoint2D[] uvOnFaces, out double[] uOnCurve3Ds);
                Face sweptFace;
                // how to test for correct orientation of the sweptCircle?
                // The normal of the swept circle must point towards the filletAxisCurve, it must be a concave surface in both cases
                // In the covex-edge case the fillet shell is removed, the result will be a convex swept surface
                // In the concave-edge case the fillet shell is added, the result will be a concave swept surface
                GeoVector testNormal = sweptCircle.GetNormal(new GeoPoint2D(0.5, Math.PI));
                GeoPoint testPoint = sweptCircle.PointAt(new GeoPoint2D(0.5, Math.PI));
                Face dbgfc0 = Face.MakeFace(sweptCircle, SimpleShape.MakeCircle(new GeoPoint2D(0.5, Math.PI), 0.5));
                if (testNormal * (filletAxisCurve.Curve3D.PointAt(0.5) - testPoint) < 0) sweptCircle.ReverseOrientation();
                GeoPoint dbgp = sweptCircle.PointAt(new GeoPoint2D(0.3, 1.5));
                GeoPoint2D dbg2d = sweptCircle.PositionOf(dbgp);
                Face dbgfc = Face.MakeFace(sweptCircle, SimpleShape.MakeCircle(new GeoPoint2D(0.5, Math.PI), 0.5));
                dbgfc.GetTriangulation(0.01, out GeoPoint[] trianglePoint, out GeoPoint2D[] triangleUVPoint, out int[] triangleIndex, out BoundingBox triangleExtent);
                GeoObjectList dbgtr = new GeoObjectList();
                for (int i = 0; i < triangleIndex.Length; i += 3)
                {
                    dbgtr.Add(Line.MakeLine(trianglePoint[triangleIndex[i]], trianglePoint[triangleIndex[i + 1]]));
                    dbgtr.Add(Line.MakeLine(trianglePoint[triangleIndex[i + 1]], trianglePoint[triangleIndex[i + 2]]));
                    dbgtr.Add(Line.MakeLine(trianglePoint[triangleIndex[i + 2]], trianglePoint[triangleIndex[i]]));
                }
                // end of the provisional phase, see the remarks on ISurface.Domain
                sweptCircle.Domain = BoundingRect.EmptyBoundingRect;
                if (isConvex)
                {
                    sweptFace = Face.MakeFace(sweptCircle, new Edge[] { topEdges[0], re2, bottomEdges[3], le2 });
                }
                else
                {
                    sweptFace = Face.MakeFace(sweptCircle, new Edge[] { topEdges[3], le2, bottomEdges[0], re2 });
                    sweptFace.RecalcVertices();
                    // sweptFace = Face.MakeFace(sweptCircle, new Edge[] { re2, bottomEdges[0], le2, topEdges[3] });
                    for (int i = 0; i < sweptFace.OutlineEdges.Length; i++)
                    {
                        int j = (i + 1) % sweptFace.OutlineEdges.Length;
                        double d = sweptFace.OutlineEdges[i].EndVertex(sweptFace).Position | sweptFace.OutlineEdges[j].StartVertex(sweptFace).Position;
                    }
                }
                GeoVector testNormal1 = sweptCircle.GetNormal(new GeoPoint2D(0.5, Math.PI));
                GeoPoint testPoint1 = sweptCircle.PointAt(new GeoPoint2D(0.5, Math.PI));
                bool oksw = sweptFace.CheckConsistency();
                SimpleShape dbgss = sweptFace.Area;
                Shell filletShell = Shell.FromFaces(sweptFace, bottomFace, topFace, rightLid, leftLid);
                List<Edge> te = [.. sweptFace.Edges.Intersect(bottomFace.Edges)];
                if (te.Count == 1) tangentialEdges[edgeToRound.SecondaryFace] = te[0];
                te = [.. sweptFace.Edges.Intersect(topFace.Edges)];
                if (te.Count == 1) tangentialEdges[edgeToRound.PrimaryFace] = te[0];
#if DEBUG
                bool ok = filletShell.CheckConsistency();
#endif
                if (isConvex) shellsToSubtract.Add(filletShell);
                else shellsToAdd.Add(filletShell);
            }

            Dictionary<Edge, Edge> clonedEdges = new Dictionary<Edge, Edge>();
            Dictionary<Vertex, Vertex> clonedVertices = new Dictionary<Vertex, Vertex>();
            Dictionary<Face, Face> clonedFaces = new Dictionary<Face, Face>();
            Shell toOperateOn = shell.Clone(clonedEdges, clonedVertices, clonedFaces) as Shell;
            bool success = false;
            for (int i = 0; i < shellsToSubtract.Count; i++)
            {
                BooleanOperation bo = new BooleanOperation();
                List<Face> sweptFaces = new List<Face>(shellsToSubtract[i].Faces.Where(f => !(f.Surface is PlaneSurface)));
                Shell dbg = Shell.FromFaces(sweptFaces.ToArray());
                bo.SetShells(toOperateOn, dbg, BooleanOperation.Operation.difference);
                // bo.SetShells(toOperateOn, shellsToSubtract[i], BooleanOperation.Operation.difference);
                tangentialEdges = tangentialEdges.ToDictionary(kv => clonedFaces[kv.Key], kv => kv.Value);
                Shell[] bores = bo.Execute();
                if (bores.Length == 1)
                {
                    toOperateOn = bores[0];
                    success = true; // at least one rounding succeeded
                }
            }
            for (int i = 0; i < shellsToAdd.Count; i++)
            {
                BooleanOperation bo = new BooleanOperation();
                bo.SetShells(toOperateOn, shellsToAdd[i], BooleanOperation.Operation.union);
                tangentialEdges = tangentialEdges.ToDictionary(kv => clonedFaces[kv.Key], kv => kv.Value);
                Shell[] bores = bo.Execute();
                if (bores.Length == 1)
                {
                    toOperateOn = bores[0];
                    success = true; // at least one rounding succeeded
                }
            }
            if (success) return toOperateOn;
            else return null;
        }


        public static Face? MakeConvexFilletFace(Edge edgeToRound, double radius, out Edge[]? frontEnd, out Edge[]? tangential)
        {
            frontEnd = null;
            tangential = null;
            ISurface topSurface = edgeToRound.PrimaryFace.Surface; // for previty
            ISurface bottomSurface = edgeToRound.SecondaryFace.Surface;
            ICurve leadingEdge = edgeToRound.Curve3D.Clone();
            if (!edgeToRound.Forward(edgeToRound.PrimaryFace)) leadingEdge.Reverse(); // always forward on topSurface
            ISurface topOffset = topSurface.GetOffsetSurface(-radius);
            ISurface bottomOffset = bottomSurface.GetOffsetSurface(-radius);
            if (topOffset == null || bottomOffset == null) return null; // e.g. a sphere shrinking to a point
            topOffset.Domain = edgeToRound.PrimaryFace.Domain;
            bottomOffset.Domain = edgeToRound.SecondaryFace.Domain;
            // construct the two planes at the front and end side of the fillet
            // we did move them a little bit outwards but rejected this solution again, because we need it at the exact endposition sometimes
            PlaneSurface leftPlane = new PlaneSurface(new Plane(leadingEdge.StartPoint, -leadingEdge.StartDirection));
            PlaneSurface rightPlane = new PlaneSurface(new Plane(leadingEdge.EndPoint, leadingEdge.EndDirection));
            GeoPoint filletAxisLeft = leadingEdge.StartPoint; // a first guess for the intersection, typically a good start
            GeoPoint filletAxisRight = leadingEdge.EndPoint; // the start and endpoint of the axis (spine) of the swept circle
            BoundingRect plnBounds = new BoundingRect(GeoPoint2D.Origin, radius, radius);
            BoundingRect topDomain = edgeToRound.PrimaryFace.Domain; // the domains of the top and bottom surfaces may be a little bit bigger than the original domains
            BoundingRect bottomDomain = edgeToRound.SecondaryFace.Domain;
            if (!CADability.GeoObject.Surfaces.IntersectThreeSurfaces(topOffset, edgeToRound.PrimaryFace.Domain, bottomOffset, edgeToRound.SecondaryFace.Domain, leftPlane, plnBounds,
                ref filletAxisLeft, out GeoPoint2D uv11, out GeoPoint2D uv12, out GeoPoint2D uv13)) return null;
            SurfaceHelper.AdjustPeriodic(topSurface, topDomain, ref uv11);
            SurfaceHelper.AdjustPeriodic(bottomSurface, bottomDomain, ref uv12);
            topDomain.MinMax(uv11);
            bottomDomain.MinMax(uv12);
            if (!CADability.GeoObject.Surfaces.IntersectThreeSurfaces(topOffset, edgeToRound.PrimaryFace.Domain, bottomOffset, edgeToRound.SecondaryFace.Domain, rightPlane, plnBounds,
                ref filletAxisRight, out GeoPoint2D uv21, out GeoPoint2D uv22, out GeoPoint2D uv23)) return null;
            SurfaceHelper.AdjustPeriodic(topSurface, topDomain, ref uv21);
            SurfaceHelper.AdjustPeriodic(bottomSurface, bottomDomain, ref uv22);
            topDomain.MinMax(uv21);
            bottomDomain.MinMax(uv22);
            IDualSurfaceCurve? filletAxisCurve = topOffset.GetDualSurfaceCurves(topDomain, bottomOffset, bottomDomain, new List<GeoPoint>([filletAxisLeft, filletAxisRight]))
                .MinBy(dsc => dsc.Curve3D.DistanceTo(filletAxisLeft) + dsc.Curve3D.DistanceTo(filletAxisRight));
            if (filletAxisCurve == null) return null;
            filletAxisCurve.Trim(filletAxisLeft, filletAxisRight);
            ISurface sweptCircle;
            sweptCircle = SweptCircleSurface.MakePipeSurface(filletAxisCurve.Curve3D, radius, filletAxisCurve.Curve3D.PointAt(0.5) - leadingEdge.PointAt(0.5));

            // we need bounds for sweptCircle to enable Makeface to use BoxedSurface methods
            sweptCircle.Domain = new BoundingRect(0, Math.PI / 2, 1, 3 * Math.PI / 2);
#if DEBUG
            GeoObjectList dbgsws = (sweptCircle as ISurfaceImpl).DebugGrid;
            GeoObjectList dbgswd = (sweptCircle as ISurfaceImpl).DebugDirectionsGrid;
#endif
            Face sweptFace;
            // how to test for correct orientation of the sweptCircle?
            // The normal of the swept circle must point towards the filletAxisCurve, it must be a concave surface in both cases
            // In the covex-edge case the fillet shell is removed, the result will be a convex swept surface
            // In the concave-edge case the fillet shell is added, the result will be a concave swept surface

            GeoVector testNormal = sweptCircle.GetNormal(new GeoPoint2D(0.5, Math.PI));
            GeoPoint testPoint = sweptCircle.PointAt(new GeoPoint2D(0.5, Math.PI));
            if (testNormal * (filletAxisCurve.Curve3D.PointAt(0.5) - testPoint) < 0) sweptCircle.ReverseOrientation();
            // find the tangential curves at the "long" sides of the sweptSurface

            GeoPoint2D uvswc, uvs;
            GeoPoint rb, rt;
            if (BoxedSurfaceExtension.FindTangentialIntersectionPoint(rightPlane.Location, rightPlane.Normal, sweptCircle, bottomSurface, out uvswc, out uvs))
            {
                GeoPoint ipswc = sweptCircle.PointAt(uvswc);
                GeoPoint ips = bottomSurface.PointAt(uvs);
                rb = new GeoPoint(ipswc, ips); // both points should be almost identical
            }
            else return null;
            if (BoxedSurfaceExtension.FindTangentialIntersectionPoint(rightPlane.Location, rightPlane.Normal, sweptCircle, topSurface, out uvswc, out uvs))
            {
                GeoPoint ipswc = sweptCircle.PointAt(uvswc);
                GeoPoint ips = topSurface.PointAt(uvs);
                rt = new GeoPoint(ipswc, ips); // both points should be almost identical
            }
            else return null;
            Arc2D arc2DOnRightPlane = new Arc2D(rightPlane.PositionOf(filletAxisRight), radius, rightPlane.PositionOf(rb), rightPlane.PositionOf(rt), false);
            ICurve lid2crv3 = rightPlane.Make3dCurve(arc2DOnRightPlane);
            lid2crv3.StartPoint = rb;
            lid2crv3.EndPoint = rt;
            lid2crv3.Reverse();
            Edge e2 = new Edge(null, lid2crv3, null, sweptCircle.GetProjectedCurve(lid2crv3, 0.0), true);


            GeoPoint lb, lt;
            if (BoxedSurfaceExtension.FindTangentialIntersectionPoint(leftPlane.Location, leftPlane.Normal, sweptCircle, bottomSurface, out uvswc, out uvs))
            {
                GeoPoint ipswc = sweptCircle.PointAt(uvswc);
                GeoPoint ips = bottomSurface.PointAt(uvs);
                lb = new GeoPoint(ipswc, ips); // both points should be almost identical
            }
            else return null;
            if (BoxedSurfaceExtension.FindTangentialIntersectionPoint(leftPlane.Location, leftPlane.Normal, sweptCircle, topSurface, out uvswc, out uvs))
            {
                GeoPoint ipswc = sweptCircle.PointAt(uvswc);
                GeoPoint ips = topSurface.PointAt(uvs);
                lt = new GeoPoint(ipswc, ips); // both points should be almost identical
            }
            else return null;
            Arc2D arc2DOnLeftPlane = new Arc2D(leftPlane.PositionOf(filletAxisLeft), radius, leftPlane.PositionOf(lt), leftPlane.PositionOf(lb), false);
            ICurve lid1crv3 = leftPlane.Make3dCurve(arc2DOnLeftPlane);
            lid1crv3.StartPoint = lt; // for better precision, should be almost equal
            lid1crv3.EndPoint = lb;
            lid1crv3.Reverse();
            Edge e4 = new Edge(null, lid1crv3, null, sweptCircle.GetProjectedCurve(lid1crv3, 0.0), true);

            BoundingRect sweptBounds = new BoundingRect(sweptCircle.PositionOf(rt), sweptCircle.PositionOf(rb), sweptCircle.PositionOf(lt), sweptCircle.PositionOf(lb));
            IDualSurfaceCurve[] tcCandidates = topSurface.GetDualSurfaceCurves(edgeToRound.PrimaryFace.Domain, sweptCircle, sweptBounds, new List<GeoPoint>([lt, rt]));
            if (tcCandidates == null || tcCandidates.Length == 0) return null;
            IDualSurfaceCurve[] bcCandidates = bottomSurface.GetDualSurfaceCurves(edgeToRound.SecondaryFace.Domain, sweptCircle, sweptBounds, new List<GeoPoint>([rb, lb]));
            if (bcCandidates == null || bcCandidates.Length == 0) return null;
            if (tcCandidates.Length > 1)
            {
                // select best solution here
            }
            if (bcCandidates.Length > 1)
            {
                // select best solution here
            }
            if ((bcCandidates[0].Curve3D.StartPoint | rb) + (bcCandidates[0].Curve3D.EndPoint | lb) > (bcCandidates[0].Curve3D.StartPoint | lb) + (bcCandidates[0].Curve3D.EndPoint | rb))
            {
                bcCandidates[0].Reverse();
            }
            if ((tcCandidates[0].Curve3D.StartPoint | lt) + (tcCandidates[0].Curve3D.EndPoint | rt) > (tcCandidates[0].Curve3D.StartPoint | rt) + (tcCandidates[0].Curve3D.EndPoint | lt))
            {
                tcCandidates[0].Reverse();
            }
            Edge e1 = new Edge(null, tcCandidates[0].Curve3D, null, tcCandidates[0].Curve2D2, true); // this is primary face of the edge with swept circle face
            Edge e3 = new Edge(null, bcCandidates[0].Curve3D, null, bcCandidates[0].Curve2D2, true); // this is secondary face of the edge with swept circle face


            sweptFace = Face.MakeFace(sweptCircle, [e1, e2, e3, e4]);
#if DEBUG
            bool ok = sweptFace.CheckConsistency();
#endif

            // when the leading edge goes from left to right, we look from top onto the primary face. the leading edge is the lower outline of the primary face. The e2 is on the right side.
            // Now we want to construct the right end face of the rounding wedge. All edges are forward on the swept circle, i.e. Vertex1 and Vertex2 are start and endpoints.
            // The swept circle points to the outward.

            IDualSurfaceCurve[] dsctr = rightPlane.GetDualSurfaceCurves(plnBounds, edgeToRound.PrimaryFace.Surface, edgeToRound.PrimaryFace.Domain, [leadingEdge.EndPoint, e2.Vertex1.Position], null);
            dsctr[0].Trim(leadingEdge.EndPoint, e2.Vertex1.Position);
            IDualSurfaceCurve[] dsctl = leftPlane.GetDualSurfaceCurves(plnBounds, edgeToRound.PrimaryFace.Surface, edgeToRound.PrimaryFace.Domain, [e4.Vertex2.Position, leadingEdge.StartPoint], null);
            dsctl[0].Trim(e4.Vertex2.Position, leadingEdge.StartPoint);

            Face topFace = Face.Construct();
            topSurface = edgeToRound.PrimaryFace.Surface.Clone();
            Edge etr = new Edge(topFace, dsctr[0].Curve3D, topFace, topSurface.GetProjectedCurve(dsctr[0].Curve3D, 0.0), true);
            e1.SetFace(topFace, topSurface.GetProjectedCurve(e1.Curve3D, 0.0), false); // the tangential edge on the primary face, but reverse (SetFace with forward==false reverses the 2d curve)
            Edge etl = new Edge(topFace, dsctl[0].Curve3D, topFace, topSurface.GetProjectedCurve(dsctl[0].Curve3D, 0.0), true);
            Edge lde = new Edge(topFace, leadingEdge, topFace, topSurface.GetProjectedCurve(leadingEdge, 0.0), true); // leading edge, which is identical to the edgeToRound
            topFace.Set(topSurface, [[etr, e1, etl, lde]]);
#if DEBUG
            //            ok = topFace.CheckConsistency();
#endif

            IDualSurfaceCurve[] dscbr = rightPlane.GetDualSurfaceCurves(plnBounds, edgeToRound.SecondaryFace.Surface, edgeToRound.SecondaryFace.Domain, [e2.Vertex2.Position, leadingEdge.EndPoint], null);
            dscbr[0].Trim(e2.Vertex2.Position, leadingEdge.EndPoint);
            IDualSurfaceCurve[] dscbl = leftPlane.GetDualSurfaceCurves(plnBounds, edgeToRound.SecondaryFace.Surface, edgeToRound.SecondaryFace.Domain, [leadingEdge.StartPoint, e4.Vertex1.Position], null);
            dscbl[0].Trim(leadingEdge.StartPoint, e4.Vertex1.Position);

            Face bottomFace = Face.Construct();
            bottomSurface = edgeToRound.SecondaryFace.Surface.Clone();
            Edge ebr = new Edge(bottomFace, dscbr[0].Curve3D, bottomFace, bottomSurface.GetProjectedCurve(dscbr[0].Curve3D, 0.0), true);
            e3.SetFace(bottomFace, bottomSurface.GetProjectedCurve(e3.Curve3D, 0.0), false); // the tangential edge on the secondary face, but reverse (SetFace with forward==false reverses the 2d curve)
            Edge ebl = new Edge(bottomFace, dscbl[0].Curve3D, bottomFace, bottomSurface.GetProjectedCurve(dscbl[0].Curve3D, 0.0), true);
            lde.SetFace(bottomFace, bottomSurface.GetProjectedCurve(leadingEdge, 0.0), false); // leading edge, which is identical to the edgeToRound, now in reverse direction
            bottomFace.Set(bottomSurface, [[lde, ebl, e3, ebr]]);
#if DEBUG
            //            ok = bottomFace.CheckConsistency();
#endif

            Face rightEndFace = Face.Construct();
            e2.SetFace(rightEndFace, rightPlane.GetProjectedCurve(e2.Curve3D, 0.0), false); // the arc of the right hand side
            etr.SetFace(rightEndFace, rightPlane.GetProjectedCurve(etr.Curve3D, 0.0), false); // the top bound
            ebr.SetFace(rightEndFace, rightPlane.GetProjectedCurve(ebr.Curve3D, 0.0), false);
            rightEndFace.Set(rightPlane, [[e2, etr, ebr]]);
            Face leftEndFace = Face.Construct();
            e4.SetFace(leftEndFace, leftPlane.GetProjectedCurve(e4.Curve3D, 0.0), false);
            ebl.SetFace(leftEndFace, leftPlane.GetProjectedCurve(ebl.Curve3D, 0.0), false);
            etl.SetFace(leftEndFace, leftPlane.GetProjectedCurve(etl.Curve3D, 0.0), false);
            leftEndFace.Set(leftPlane, [[e4, ebl, etl]]);
            Shell res = Shell.FromFaces(sweptFace, topFace, bottomFace, rightEndFace, leftEndFace);
            res.RecalcVertices();
#if DEBUG
            ok = res.CheckConsistency();
#endif


            frontEnd = [e2, e4];
            tangential = [e1, e3];


            return sweptFace;
        }
        public enum EdgeConnection { Convex, Concave, Tangential };
        public static Shell? RoundEdges(this Shell shell, IEnumerable<Edge> edges, double radius)
        {
            RoundEdges re = new RoundEdges(shell, edges, radius);
            return re.Execute();
        }
        public static Shell? ChamferEdges(this Shell shell, IEnumerable<Edge> edges, double length1, double length2)
        {
            ChamferEdges re = new ChamferEdges(shell, edges, length1, length2);
            return re.Execute();
        }
        internal static Shell RoundEdgesX(this Shell shell, IEnumerable<Edge> edges, double radius)
        {
            if (radius < 0) radius = -radius; // radius always >0

            // cluster the edges into connected groups
            List<List<Edge>> clusteredEdges = [];
            while (edges.Any())
            {
                Edge startEdge = edges.First();
                edges = edges.Except(new List<Edge> { startEdge });
                List<Edge> cluster = new List<Edge> { startEdge };
                Queue<Edge> toProcess = new Queue<Edge>();
                toProcess.Enqueue(startEdge);
                while (toProcess.Count > 0)
                {
                    Edge current = toProcess.Dequeue();
                    List<Edge> connected = edges.Where(e => e.IsConnected(current)).ToList();
                    foreach (Edge ce in connected)
                    {
                        cluster.Add(ce);
                        toProcess.Enqueue(ce);
                    }
                    edges = edges.Except(connected);
                }
                clusteredEdges.Add(cluster);
            }

            List<Shell> shellsForRounding = new List<Shell>();
            foreach (List<Edge> edgeCluster in clusteredEdges)
            {
                // we must differentiate between vertices at the open end of the cluster and vertices inside the cluster
                // inside the cluster, vertices may be connected to two edges or three (or more) edges, where more than three is currently not supported
                Dictionary<Vertex, List<Edge>> connectedVertices = new Dictionary<Vertex, List<Edge>>(); // how many and which edges of this cluster are connected to the vertex
                foreach (Edge edgeToRound in edgeCluster)
                {
                    foreach (Vertex vtx in new List<Vertex>([edgeToRound.Vertex1, edgeToRound.Vertex1]))
                    {
                        if (!connectedVertices.TryGetValue(vtx, out List<Edge>? edgesAtVertex)) connectedVertices[vtx] = edgesAtVertex = new List<Edge>();
                        edgesAtVertex.Add(edgeToRound);
                    }
                }
                // patchToFillets helps to make shells from the fillets and the patches (torus or pipe segments) later
                Dictionary<Face, List<Face>> patchToFillets = new Dictionary<Face, List<Face>>();
                // edgeToFillet collects infos regarding the fillet, which was created for this edge:
                // - fillet: the face the bounds of the edge
                // - frontEnd: the two arcs at the end of the fillet face
                // - tangent: the edges tangential to the primary face [0] and secondary face [1]
                Dictionary<Edge, (Face fillet, Edge[]? frontEnd, Edge[]? tangent)> edgeToFillet = new Dictionary<Edge, (Face fillet, Edge[]? frontEnd, Edge[]? tangent)>();
                foreach (Edge edgeToRound in edgeCluster)
                {
                    if (Adjacency(edgeToRound) == AdjacencyType.Convex)
                    {
                        Face? filletFace = MakeConvexFilletFace(edgeToRound, radius, out Edge[]? frontEnd, out Edge[]? tangential);
                        if (filletFace != null)
                        {
                            edgeToFillet[edgeToRound] = (filletFace, frontEnd, tangential);
                        }
                    }
                }
                foreach (var item in connectedVertices)
                {
                    if (item.Value.Count == 1)
                    {   // this is an open end
                        Edge? openEdge = edgeToFillet[item.Value[0]].frontEnd?.MinBy(edg => edg.Curve3D.DistanceTo(item.Key.Position));
                        Ellipse? ellipse = openEdge?.Curve3D as Ellipse;
                        // we need to check whether we need a face extension on the third (impact) face here
                        if (ellipse == null) continue; // should not happen
                        GeoPoint cnt = ellipse.Center;
                        GeoVector edgeDirAtTheEnd; // the direction at the end of the fillet, at the position of this vertex, poiting outward in the extension of the fillet
                        if (item.Key == item.Value[0].Vertex1) edgeDirAtTheEnd = -item.Value[0].Curve3D.StartDirection;
                        else if (item.Key == item.Value[0].Vertex2) edgeDirAtTheEnd = item.Value[0].Curve3D.EndDirection;
                        else continue; // this should not happen
                        IEnumerable<Face> thirdFaces = item.Key.Faces.Except([item.Value[0].PrimaryFace, item.Value[0].SecondaryFace]);
                        GeoVector dirOfImpactFaces = GeoVector.NullVector;
                        foreach (Face fc in thirdFaces)
                        {
                            dirOfImpactFaces += fc.Surface.GetNormal(item.Key.GetPositionOnFace(fc)).Normalized;
                        }
                        if (dirOfImpactFaces.IsNullVector()) continue; // no impact faces?
                        // we have to decide how to extent the fillet in this direction, there is no simple, definite and obvious solution
                        // first check, whether the two tangents of the fillet intersect the shell
                        if (edgeToFillet[item.Value[0]].tangent == null || edgeToFillet[item.Value[0]].tangent.Length != 2) continue; // there must be two tangents where the fillet touches the shell
                        bool shortExtensionIsOk = true;
                        foreach (GeoPoint startPoint in new List<GeoPoint>([ellipse.PointAt(0.05), ellipse.PointAt(0.5), ellipse.PointAt(0.95)]))
                        {
                            // lets see, whether the extension intersects the shell close to the point
                            if (shell.IsInside(startPoint)) // this point on the fillet ellipse is inside, check whether we can savely expand it
                            {
                                GeoPoint[] extIntsect = shell.GetLineIntersection(startPoint, edgeDirAtTheEnd);
                                bool ok = false;
                                for (int i = 0; i < extIntsect.Length; i++)
                                {
                                    if ((extIntsect[i] | startPoint) < 2 * radius)
                                    {
                                        ok = true;
                                        break;
                                    }
                                }
                                if (!ok)
                                {
                                    shortExtensionIsOk = false;
                                    break;
                                }
                            }
                        }
                        double impact = dirOfImpactFaces.Normalized * edgeDirAtTheEnd.Normalized;
                        // if the impact faces point in the same direction as the fillet, they are probably trimmed by the fillet
                        // if it points the other way, it may have to be extended
                        if (!shortExtensionIsOk && impact < 0)
                        {
                            Face impactFace = item.Key.Faces.Except([item.Value[0].PrimaryFace, item.Value[0].SecondaryFace]).First(); // how to deal with multiple?
                            GeoPoint2D[] impInts = impactFace.Surface.GetLineIntersection(ellipse.StartPoint, edgeDirAtTheEnd);
                            if (impInts.Length > 0)
                            {
                                GeoPoint2D firstPoint = impInts.MinBy(uv =>
                                {
                                    double par = Geometry.LinePar(ellipse.StartPoint, edgeDirAtTheEnd, impactFace.Surface.PointAt(uv));
                                    if (par < 0) return double.MaxValue;
                                    else return par;
                                });
                                GeoPoint ip = impactFace.Surface.PointAt(firstPoint);
                            }
                        }
                        // following is the case where the impact face is truncated by the fillet if the fillet was extented egnough
                        // we construct a torus extension that bends the fillet outwards
                        GeoVector torusXAxis = (item.Key.Position - cnt).Normalized;
                        ToroidalSurface ts = new ToroidalSurface(item.Key.Position, torusXAxis, edgeDirAtTheEnd.Normalized, -(torusXAxis ^ edgeDirAtTheEnd).Normalized, item.Key.Position | cnt, radius);
                        // the ellipse lies on the torus surface, but we need to define a domain that covers the ellipse
                        GeoPoint2D uvsp = ts.PositionOf(ellipse.StartPoint);
                        GeoPoint2D uvep = ts.PositionOf(ellipse.EndPoint);
                        BoundingRect torusDomain = new BoundingRect(uvep, uvsp); // this should work without periodic adjustments, because we are at the inside of the torus surface
                        torusDomain.Left = torusDomain.Right - Math.PI; // a 180° segment is sufficient
                        Face torusFace = Face.MakeFace(ts, torusDomain);
                        torusFace.ReverseOrientation();
                        if (!patchToFillets.TryGetValue(torusFace, out List<Face>? patchFillets))
                        {
                            patchToFillets[torusFace] = patchFillets = new List<Face>();
                        }
                        patchFillets.Add(edgeToFillet[item.Value[0]].fillet);
                    }
                    else if (item.Value.Count == 2)
                    {
                        // this is the connection of two fillets which meet at the vertex
                        // try to make a torus-like segment to fill the gap
                        Face? commonFace = Edge.CommonFace(item.Value[0], item.Value[1]);
                        Edge? thirdEdge = item.Key.AllEdges.Except(item.Value).TheOnlyOrDefault();
                        // in most cases we have a vertex with three faces meeting, so one common face and one third edge
                        // if there are more than three faces meeting at the vertex, we cannot handle this currently
                        if (commonFace == null || thirdEdge == null) continue;
                        GeoVector normalCommon = commonFace.Surface.GetNormal(item.Key.GetPositionOnFace(commonFace)).Normalized;
                        // for brevity:
                        Vertex vtx = item.Key;
                        Face fillet1 = edgeToFillet[item.Value[0]].fillet;
                        Face fillet2 = edgeToFillet[item.Value[1]].fillet;
                        Face touchedByFillet1 = Edge.CommonFace(item.Value[0], thirdEdge);
                        Face touchedByFillet2 = Edge.CommonFace(item.Value[1], thirdEdge);
                        GeoVector normal1 = touchedByFillet1.Surface.GetNormal(item.Key.GetPositionOnFace(touchedByFillet1)).Normalized;
                        GeoVector normal2 = touchedByFillet2.Surface.GetNormal(item.Key.GetPositionOnFace(touchedByFillet2)).Normalized;
                        bool forwardConnected;
                        if (item.Value[0].EndVertex(commonFace) == item.Value[1].StartVertex(commonFace)) forwardConnected = true;
                        else if (item.Value[0].StartVertex(commonFace) == item.Value[1].EndVertex(commonFace)) forwardConnected = false;
                        else continue; // edges are not connected properly
                        double orientation = (forwardConnected ? 1 : -1) * normalCommon * (normal1 ^ normal2); // >0: convex, <0: concave, ==0: tangential
#pragma warning disable CS0219 // computed but not used yet (as in ShapeIt)
                        EdgeConnection edgeConnection;
#pragma warning restore CS0219
                        if (orientation > 1e-6) edgeConnection = EdgeConnection.Convex;
                        else if (orientation < -1e-6) edgeConnection = EdgeConnection.Concave;
                        else edgeConnection = EdgeConnection.Tangential;
                        // now we have to differentiate between the cases: the third edge is convex or concave or tangential
                        ICurve? spine1 = (fillet1.Surface as ISurfaceOfExtrusion)?.Axis(fillet1.Domain);
                        ICurve? spine2 = (fillet2.Surface as ISurfaceOfExtrusion)?.Axis(fillet2.Domain);
                        // the fillets "overshoot" the leading edge, which they are rounding, so we should find an intersection with the third edge.
                        // the fillets should stop ehere and a toroidal surface should connect the two fillets
                        // it is a tangential intersection here, there should be only one intersection point
                        fillet1.Surface.Intersect(thirdEdge.Curve3D, fillet1.Domain, out GeoPoint[] ips1, out GeoPoint2D[] uvs1, out double[] uOnCurve1);
                        fillet2.Surface.Intersect(thirdEdge.Curve3D, fillet2.Domain, out GeoPoint[] ips2, out GeoPoint2D[] uvs2, out double[] uOnCurve2);
                        if (ips1 == null || ips2 == null || ips1.Length != 1 || ips2.Length != 1) continue; // no intersection found, should not happen
                        ISurface aroundThirdEdge = SweptCircleSurface.MakePipeSurface(thirdEdge.Curve3D, radius, -(fillet1.Surface.GetNormal(uvs1[0]).Normalized + fillet2.Surface.GetNormal(uvs2[0]).Normalized));
                        BoundingRect aroundThirdEdgeDomain;
                        if ((aroundThirdEdge as ISurfaceOfExtrusion)!.ExtrusionDirectionIsV) aroundThirdEdgeDomain = new BoundingRect(0, 0, 2 * Math.PI, 1);
                        else aroundThirdEdgeDomain = new BoundingRect(0, 0, 1, 2 * Math.PI);
                        // two points (start and endpoint) on the toroidal spine:
                        GeoPoint tor1 = ips1[0] - radius * fillet1.Surface.GetNormal(uvs1[0]).Normalized;
                        GeoPoint tor2 = ips2[0] - radius * fillet2.Surface.GetNormal(uvs2[0]).Normalized;
#if DEBUG
                        Face dbgAround = Face.MakeFace(aroundThirdEdge, aroundThirdEdgeDomain);
#endif

                        ISurface offset = commonFace.Surface.GetOffsetSurface(-radius);
                        if (offset != null)
                        {
                            IDualSurfaceCurve[] dsc = offset.GetDualSurfaceCurves(commonFace.Domain, aroundThirdEdge, aroundThirdEdgeDomain, [ips1[0], ips2[0]]);
                            ICurve? toroidalSpine = null;
                            double minLength = double.MaxValue;
                            for (int i = 0; i < dsc.Length; i++)
                            {
                                if (dsc[i].Curve3D.IsClosed)
                                {   // we might cross to 1/0 bound
                                    // but it should not cross as we have choosen the seam of aroundThirdEdge accordingly
                                }
                                ICurve ts = dsc[i].Curve3D.Clone();
                                double pos1 = ts.PositionOf(tor1);
                                double pos2 = ts.PositionOf(tor2);
                                if (Math.Abs(pos2 - pos1) > 0.5 && ts.IsClosed)
                                {
                                    ts.Trim(Math.Max(pos1, pos2), Math.Min(pos1, pos2));
                                    if ((ts.StartPoint | tor1) + (ts.EndPoint | tor2) > (ts.StartPoint | tor2) + (ts.EndPoint | tor1)) ts.Reverse();
                                }
                                else
                                {
                                    if (pos1 > pos2)
                                    {
                                        ts.Reverse();
                                        pos1 = 1 - pos1;
                                        pos2 = 1 - pos2;
                                    }
                                    ts.Trim(pos1, pos2);
                                }
                                if (ts.Length < minLength)
                                {
                                    minLength = ts.Length;
                                    toroidalSpine = ts;
                                }
                            }
                            if (toroidalSpine != null)
                            {
                                ISurface connectingToroid = SweptCircleSurface.MakePipeSurface(toroidalSpine, radius, commonFace.Surface.GetNormal(commonFace.Surface.PositionOf(item.Key.Position)));
                                PlaneSurface pln1 = new PlaneSurface(new Plane(toroidalSpine.StartPoint, -toroidalSpine.StartDirection));
                                Face toClipWith1 = Face.MakeFace(pln1, new BoundingRect(GeoPoint2D.Origin, radius * 1.1, radius * 1.1));
                                PlaneSurface pln2 = new PlaneSurface(new Plane(toroidalSpine.EndPoint, toroidalSpine.EndDirection));
                                Face toClipWith2 = Face.MakeFace(pln2, new BoundingRect(GeoPoint2D.Origin, radius * 1.1, radius * 1.1));
                                Face fillet1Clipped = BooleanOperation.ClipFace(fillet1, toClipWith1).TheOnlyOrDefault();
                                Face fillet2Clipped = BooleanOperation.ClipFace(fillet2, toClipWith2).TheOnlyOrDefault();
                                bool tangentialEdgeGoesFrom1to2 = false; // the tangential edge on the common face connects fillet1 and fillet2, but in which direction?
                                if (fillet1Clipped != null && fillet2Clipped != null)
                                {
                                    // create the torus face, which is not a real torus but a segment of a swept circle surface
                                    // the two fillet faces have two edges of the torus face a third edge is the (tangential) intersection with the common face, the fourth
                                    // edge is the segment of the third edge
                                    // find the edges
                                    Edge? arcEdgeOn1 = null, arcEdgeOn2 = null, tangentialEdge = null, thirdEdgeSegment = null;
                                    GeoPoint tangentialp1 = GeoPoint.Invalid, tangentialp2 = GeoPoint.Invalid; // points on the tangential edge
                                    GeoPoint thirdEdgep1 = GeoPoint.Invalid, thirdEdgep2 = GeoPoint.Invalid; // points on the third edge
                                    Face torusFace = Face.Construct();
                                    foreach (Edge edge in fillet1Clipped.AllEdges)
                                    {
                                        if (Math.Abs(pln1.GetDistance(edge.Vertex1.Position)) < Precision.eps && Math.Abs(pln1.GetDistance(edge.Vertex2.Position)) < Precision.eps)
                                        {
                                            ICurve2D onct = connectingToroid.GetProjectedCurve(edge.Curve3D, 0.0);
                                            if (edge.Forward(fillet1Clipped))
                                            {
                                                onct.Reverse();
                                                edge.SetFace(torusFace, onct, false);
                                            }
                                            else
                                            {
                                                edge.SetFace(torusFace, onct, true);
                                            }
                                            arcEdgeOn1 = edge;
                                            if (Math.Abs(commonFace.Surface.GetDistance(edge.StartVertex(fillet1Clipped).Position)) < Precision.eps)
                                            {
                                                tangentialp1 = edge.StartVertex(fillet1Clipped).Position;
                                                tangentialEdgeGoesFrom1to2 = false;
                                            }
                                            else thirdEdgep1 = edge.StartVertex(fillet1Clipped).Position;
                                            if (Math.Abs(commonFace.Surface.GetDistance(edge.EndVertex(fillet1Clipped).Position)) < Precision.eps)
                                            {
                                                tangentialp1 = edge.EndVertex(fillet1Clipped).Position;
                                                tangentialEdgeGoesFrom1to2 = true;
                                            }
                                            else thirdEdgep1 = edge.EndVertex(fillet1Clipped).Position;
                                        }
                                    }
                                    foreach (Edge edge in fillet2Clipped.AllEdges)
                                    {
                                        if (Math.Abs(pln2.GetDistance(edge.Vertex1.Position)) < Precision.eps && Math.Abs(pln2.GetDistance(edge.Vertex2.Position)) < Precision.eps)
                                        {
                                            ICurve2D onct = connectingToroid.GetProjectedCurve(edge.Curve3D, 0.0);
                                            if (edge.Forward(fillet2Clipped))
                                            {
                                                onct.Reverse();
                                                edge.SetFace(torusFace, onct, false);
                                            }
                                            else
                                            {
                                                edge.SetFace(torusFace, onct, true);
                                            }
                                            arcEdgeOn2 = edge;
                                            if (Math.Abs(commonFace.Surface.GetDistance(edge.Vertex1.Position)) < Precision.eps) tangentialp2 = edge.Vertex1.Position;
                                            else thirdEdgep2 = edge.Vertex1.Position;
                                            if (Math.Abs(commonFace.Surface.GetDistance(edge.Vertex2.Position)) < Precision.eps) tangentialp2 = edge.Vertex2.Position;
                                            else thirdEdgep2 = edge.Vertex2.Position;
                                        }
                                    }
                                    if (arcEdgeOn1 == null || arcEdgeOn2 == null) continue; // no edges found, should not happen
                                    if (!tangentialp1.IsValid || !tangentialp2.IsValid) continue; // we need two points to make the tangential edge
                                    // find a domain on connectingToroid. it is in both directions (u and v) less than 180°
                                    // so we can adjust the uv points close to each other
                                    BoundingRect toroidDomain = BoundingRect.EmptyBoundingRect;
                                    foreach (Edge edg in (List<Edge>)[arcEdgeOn1, arcEdgeOn2])
                                    {
                                        GeoPoint2D uv = connectingToroid.PositionOf(edg.Vertex1.Position);
                                        if (!toroidDomain.IsEmpty()) SurfaceHelper.AdjustPeriodic(connectingToroid, toroidDomain, ref uv);
                                        toroidDomain.MinMax(uv);
                                        uv = connectingToroid.PositionOf(edg.Vertex2.Position);
                                        SurfaceHelper.AdjustPeriodic(connectingToroid, toroidDomain, ref uv);
                                        toroidDomain.MinMax(uv);
                                    }
                                    // we must have two points on the common face here and two curves (arcs)

                                    // construct the edge segment on the third edge between the two intersection points
                                    double pos1 = thirdEdge.Curve3D.PositionOf(ips1[0]);
                                    double pos2 = thirdEdge.Curve3D.PositionOf(ips2[0]);
                                    if (pos1 > pos2) (pos1, pos2) = (pos2, pos1);
                                    ICurve tes = thirdEdge.Curve3D.Clone();
                                    tes.Trim(pos1, pos2); // this is the connection between the two arcs on thirdEdge
                                    if (tangentialEdgeGoesFrom1to2)
                                    {
                                        if ((tes.StartPoint | thirdEdgep1) + (tes.EndPoint | thirdEdgep2) > (tes.StartPoint | thirdEdgep2) + (tes.EndPoint | thirdEdgep1)) tes.Reverse();
                                    }
                                    else
                                    {
                                        if ((tes.StartPoint | thirdEdgep2) + (tes.EndPoint | thirdEdgep1) > (tes.StartPoint | thirdEdgep1) + (tes.EndPoint | thirdEdgep2)) tes.Reverse();
                                    }
                                    thirdEdgeSegment = new Edge(torusFace, tes, torusFace, connectingToroid.GetProjectedCurve(tes, 0.0), true);

                                    // construct the tangential edge on the common face
                                    IDualSurfaceCurve? onCommonFace = connectingToroid.GetDualSurfaceCurves(toroidDomain, commonFace.Surface, commonFace.Domain, [tangentialp1, tangentialp2]).TheOnlyOrDefault();
                                    if (onCommonFace == null)
                                    {
                                        onCommonFace = new InterpolatedDualSurfaceCurve(commonFace.Surface, commonFace.Domain, connectingToroid, toroidDomain, tangentialp1, tangentialp2, true);
                                    }
                                    if (onCommonFace == null) continue; // there must be a tangential intersection between the connecting toroid and the common face
                                    if (tangentialEdgeGoesFrom1to2) onCommonFace.Trim(tangentialp2, tangentialp1);
                                    else onCommonFace.Trim(tangentialp1, tangentialp2);
                                    tangentialEdge = new Edge(torusFace, onCommonFace.Curve3D, torusFace, onCommonFace.Curve2D1, true);
#if DEBUG
                                    DebuggerContainer dbg3d = new DebuggerContainer();
                                    dbg3d.Add(arcEdgeOn1.Curve3D as IGeoObject, arcEdgeOn1.GetHashCode());
                                    dbg3d.Add(arcEdgeOn2.Curve3D as IGeoObject, arcEdgeOn2.GetHashCode());
                                    dbg3d.Add(tangentialEdge.Curve3D as IGeoObject, tangentialEdge.GetHashCode());
                                    dbg3d.Add(thirdEdgeSegment.Curve3D as IGeoObject, thirdEdgeSegment.GetHashCode());
                                    DebuggerContainer dbg2d = new DebuggerContainer();
                                    dbg2d.Add(arcEdgeOn1.Curve2D(torusFace), Color.Red, arcEdgeOn1.GetHashCode());
                                    dbg2d.Add(arcEdgeOn2.Curve2D(torusFace), Color.Red, arcEdgeOn2.GetHashCode());
                                    dbg2d.Add(tangentialEdge.Curve2D(torusFace), Color.Red, tangentialEdge.GetHashCode());
                                    dbg2d.Add(thirdEdgeSegment.Curve2D(torusFace), Color.Red, thirdEdgeSegment.GetHashCode());
#endif

                                    // construct the "torus" face
                                    if (tangentialEdgeGoesFrom1to2) torusFace.Set(connectingToroid, [[arcEdgeOn2, tangentialEdge, arcEdgeOn1, thirdEdgeSegment]], false);
                                    else torusFace.Set(connectingToroid, [[arcEdgeOn1, tangentialEdge, arcEdgeOn2, thirdEdgeSegment]], false);
                                    // now we substitute fillet1 and fillet2 by fillet1Clipped and fillet2Clipped
                                    // we must do this in edgeToFillet and patchToFillets
                                    ReplaceFace(item.Value[0], edgeToFillet, fillet1, fillet1Clipped);
                                    ReplaceFace(item.Value[1], edgeToFillet, fillet2, fillet2Clipped);
                                    ReplaceFace(patchToFillets, fillet1, fillet1Clipped);
                                    ReplaceFace(patchToFillets, fillet2, fillet2Clipped);
                                    // connect the patch with the two fillets here
                                    if (!patchToFillets.TryGetValue(torusFace, out List<Face>? fillets1))
                                    {
                                        patchToFillets[torusFace] = fillets1 = new List<Face>();
                                    }
                                    fillets1.Add(fillet1Clipped);
                                    fillets1.Add(fillet2Clipped);
                                }
                            }
                        }
                    }
                    else if (item.Value.Count == 3)
                    {
                        // vertex connected to three edges, make a sphere segment to fill the gap
                        // all edges must be convex
                        List<Face> offsetFaces = new(item.Key.InvolvedFaces);
                        List<Edge> vertexEdges = new(item.Key.AllEdges);
                        List<ISurface> offsetSurfaces = [];
                        for (int i = 0; i < offsetFaces.Count; i++)
                        {
                            offsetSurfaces.AddIfNotNull(offsetFaces[i].Surface.GetOffsetSurface(-radius));
                        }
                        if (offsetSurfaces.Count == 3 && offsetFaces.Count == 3 && vertexEdges.Count == 3)
                        {
                            GeoPoint ip = item.Key.Position;
                            if (CADability.GeoObject.Surfaces.IntersectThreeSurfaces(offsetSurfaces[0], offsetFaces[0].Domain, offsetSurfaces[1], offsetFaces[1].Domain,
                                offsetSurfaces[2], offsetFaces[2].Domain, ref ip, out GeoPoint2D uv1, out GeoPoint2D uv2, out GeoPoint2D uv3))
                            {
                                // create sphere segment here. The spherical surface connects the three fillets
                                Solid dbgsph = Make3D.MakeSphere(ip, radius);
                                List<Ellipse> ellipseArcs = [];
                                List<Face> clippedFillets = [];
                                foreach (var edge in vertexEdges)
                                {
                                    var fillet = edgeToFillet[edge].fillet;
                                    if (fillet.Surface is not ISurfaceOfExtrusion ex) continue; // sollte nie passieren

                                    ICurve axis = ex.Axis(fillet.Domain);
                                    double pos = axis.PositionOf(ip);
                                    var dir = axis.DirectionAt(pos);
                                    if (pos > 0.5) dir = -dir;
                                    var plane = new Plane(ip, dir);
                                    var planeSurface = new PlaneSurface(plane);
                                    var toClipWith = Face.MakeFace(planeSurface, new BoundingRect(GeoPoint2D.Origin, radius * 1.1, radius * 1.1));

                                    var filletClipped = BooleanOperation.ClipFace(fillet, toClipWith).TheOnlyOrDefault();
                                    clippedFillets.Add(filletClipped);
                                    foreach (var edg in filletClipped.AllEdges.Where(e => e.Curve3D is Ellipse))
                                    {
                                        if (Math.Abs(planeSurface.GetDistance(edg.Vertex1.Position)) < Precision.eps && Math.Abs(planeSurface.GetDistance(edg.Vertex2.Position)) < Precision.eps)
                                        {
                                            var ellipse = edg.Curve3D as Ellipse;
                                            if (ellipse != null)
                                            {
                                                ellipseArcs.Add(ellipse);
                                            }
                                        }
                                    }

                                    ReplaceFace(edge, edgeToFillet, fillet, filletClipped);
                                    ReplaceFace(patchToFillets, fillet, filletClipped);
                                }
                                if (ellipseArcs.Count == 3)
                                {
                                    for (int i = 0; i < 3; i++) ellipseArcs[i] = ellipseArcs[i].Clone() as Ellipse;
                                    Face sphericalPatch = Face.MakeNonPolarSphere(ellipseArcs[0], ellipseArcs[1], ellipseArcs[2]);
                                    patchToFillets[sphericalPatch] = clippedFillets;
#if DEBUG
                                    DebuggerContainer dc = new DebuggerContainer();
                                    dc.Add(sphericalPatch, Color.Green, sphericalPatch.GetHashCode());
                                    dc.Add(clippedFillets[0], Color.Red, clippedFillets[0].GetHashCode());
                                    dc.Add(clippedFillets[1], Color.Red, clippedFillets[1].GetHashCode());
                                    dc.Add(clippedFillets[2], Color.Red, clippedFillets[2].GetHashCode());
#endif
                                }
                            }
                        }
                    }
                }
                HashSet<Face> allFillets = new HashSet<Face>(edgeToFillet.Values.Select(v => v.fillet));
                while (patchToFillets.Any())
                {
                    Face ptf = patchToFillets.First().Key;
                    HashSet<Face> shellAroundPatch = new([ptf]);
                    shellAroundPatch.UnionWith(patchToFillets[ptf]);
                    List<Face> patchesToRemove = [ptf];
                    foreach (var ptf1 in patchToFillets)
                    {
                        if (ptf1.Key != ptf)
                        {
                            if (shellAroundPatch.Overlaps(ptf1.Value))
                            {
                                shellAroundPatch.Add(ptf1.Key);
                                shellAroundPatch.UnionWith(ptf1.Value);
                                patchesToRemove.Add(ptf1.Key);
                            }
                        }
                    }
                    // shellAroundPatch contains all patches an their fillets which are connected
                    Face[] s = shellAroundPatch.ToArray();
                    Shell.ConnectFaces(s, Precision.eps);
                    shellsForRounding.AddIfNotNull(Shell.FromFaces(s));
                    allFillets.ExceptWith(shellAroundPatch);
                    foreach (var patch in patchesToRemove) patchToFillets.Remove(patch);
                }
                // the remaining fillets (which are not connected to patches) are used as singl-face shells
                foreach (Face fillet in allFillets) shellsForRounding.AddIfNotNull(Shell.FromFaces(fillet));
            }

            // here we have the convex rounded edges as shells, which have to be subtracted from the shell on which the edges are to be rounded
            Shell toOperateOn = shell;
            for (int i = 0; i < shellsForRounding.Count; i++)
            {
                BooleanOperation bo = new BooleanOperation();
                bo.SetShells(toOperateOn, shellsForRounding[i], BooleanOperation.Operation.intersection);
                bo.SetClosedShells(true, false);
                Shell[] roundedShells = bo.Execute();
                if (roundedShells != null && roundedShells.Length == 1) toOperateOn = roundedShells[0];
            }

            return toOperateOn;
        }
        /// <summary>
        /// Moves the provided faces by <paramref name="distance"/> along their normals (replaces their surfaces by the offset surfaces)
        /// and extends or shortens the adjacent faces in their own surfaces. The operation is all or nothing: everything is computed
        /// before the shell is modified, when something cannot be computed, the shell remains unchanged and false is returned.
        /// <para>A face with the same surface as a moved face (e.g. the other half of a split cylinder) is moved as well.</para>
        /// <para>Tangential edges: a tangential edge between two faces which are both not moved keeps its curve, the moved vertex
        /// slides along this curve. A tangential edge between two moved faces is the offset of the original edge. In both cases the
        /// vertex is the intersection of the edge curve with the third face, because intersecting three surfaces, two of which are
        /// tangential, is ill-conditioned. A tangential edge between a moved face and a face which is not moved (typically a fillet)
        /// stays where it is: the moved face is connected to it by a new face, the ruled surface between the edge and its offset
        /// (the edge swept along the common normal). At the ends of such an edge the faces are extended by the straight line
        /// from the old to the new vertex, which must lie in the third face (e.g. a side face perpendicular to the moved face).</para>
        /// <para>Vertices: a vertex of a moved face must be the corner of exactly three faces with three edges, or all its faces
        /// are moved and are tangential there or have their pole there. Such a vertex moves along the common normal, a pole stays
        /// a pole (the apex of a cone moves along the axis). This is how a sphere, a torus or the mantle of a cone with its apex
        /// is pushed or pulled.</para>
        /// </summary>
        public static bool PushPull(this Shell shell, IEnumerable<Face> facesToMove, double distance)
        {
            if (distance == 0.0) return true;
            HashSet<Face> moved = WithFacesOnSameSurface(facesToMove);
            Dictionary<Face, ISurface> parallelSurfaces = [];
            foreach (Face face in moved)
            {
                ISurface parallelSurface = face.Surface.GetOffsetSurface(distance);
                if (parallelSurface == null) return false; // e.g. a cylinder whose radius would become 0
                parallelSurfaces[face] = parallelSurface;
            }
            ISurface NewSurface(Face face) => parallelSurfaces.TryGetValue(face, out ISurface parallel) ? parallel : face.Surface;
            Face MovedFace(Edge edge) => moved.Contains(edge.PrimaryFace) ? edge.PrimaryFace : edge.SecondaryFace;
            ICurve OffsetCurve(Edge edge, Face onFace)
            {   // The offset surfaces keep the uv system, the offset of the edge is the old 2d curve on the offset surface.
                ICurve offsetCurve = parallelSurfaces[onFace].Make3dCurve(edge.Curve2D(onFace));
                if (offsetCurve != null && !edge.Forward(onFace)) offsetCurve.Reverse();
                return offsetCurve;
            }

            // a vertex may still reference edges which do not belong to this shell (e.g. left over from a boolean operation)
            HashSet<Edge> shellEdges = [.. shell.Edges];
            Edge[] EdgesAt(Vertex vtx) => [.. vtx.Edges.Where(shellEdges.Contains)];
            HashSet<Vertex> verticesOfMoved = [.. moved.SelectMany(f => f.Vertices)];
            HashSet<Edge> edgesAtMoved = [.. verticesOfMoved.SelectMany(EdgesAt)];

            // Curves of tangential edges, which are known before the vertices are known: the unchanged curve between two faces
            // which are not moved, or the offset curve between two moved faces. The edges in setDirectly are trimmed to these
            // curves instead of intersecting their (tangential) surfaces. Tangential edges between a moved face and a face which
            // is not moved get a strip.
            Dictionary<Edge, ICurve> knownCurves = [];
            HashSet<Edge> setDirectly = [];
            Dictionary<Edge, ICurve> stripEdges = []; // the tangential edges between a moved and a not moved face and their offset
            foreach (Edge edge in edgesAtMoved)
            {
                if (IsPoleEdge(edge)) continue; // a pole moves with its face or faces, see OffsetOfVertex
                if (edge.SecondaryFace == null) return false; // an open edge, nothing to intersect with
                bool primaryMoved = moved.Contains(edge.PrimaryFace);
                if (!edge.IsTangentialEdge()) continue; // also true for a seam between two faces with the same surface
                if (primaryMoved != moved.Contains(edge.SecondaryFace))
                {
                    if (edge.Vertex1 == edge.Vertex2) return false; // cannot happen: CADability has no closed edges, periodic faces are split
                    ICurve offsetCurve = OffsetCurve(edge, MovedFace(edge));
                    if (offsetCurve == null) return false;
                    stripEdges[edge] = offsetCurve;
                }
                else if (primaryMoved)
                {   // Tangential surfaces have the same normal along the edge, so the offset of the edge lies in both offset
                    // surfaces. A planar face yields the more exact curve.
                    Face onFace = edge.PrimaryFace.Surface is PlaneSurface || !(edge.SecondaryFace.Surface is PlaneSurface) ? edge.PrimaryFace : edge.SecondaryFace;
                    ICurve offsetCurve = OffsetCurve(edge, onFace);
                    if (offsetCurve == null) return false;
                    knownCurves[edge] = offsetCurve;
                    setDirectly.Add(edge);
                }
                else
                {
                    knownCurves[edge] = edge.Curve3D;
                    // seams on lines and arcs are handled by Edge.ComputeCurves, other tangential edges are kept as they are
                    if (edge.Adjacency() != AdjacencyType.SameSurface || !(edge.Curve3D is Line || edge.Curve3D is Ellipse)) setDirectly.Add(edge);
                }
            }

            // The vertices of the strip edges stay where they are, the moved face gets a new vertex at the other end of the strip
            Dictionary<Vertex, GeoPoint> splitPositions = [];
            foreach (Vertex vtx in stripEdges.Keys.SelectMany(e => new[] { e.Vertex1, e.Vertex2 }).Distinct())
            {
                Edge[] edges = EdgesAt(vtx);
                if (edges.Any(IsPoleEdge)) return false; // a pole cannot be split
                HashSet<Face> faces = [.. edges.SelectMany(e => new[] { e.PrimaryFace, e.SecondaryFace })];
                if (edges.Length != 3 || faces.Count != 3) return false;
                Face[] movedFaces = [.. faces.Where(moved.Contains)];
                if (movedFaces.Length != 1) return false; // the third face must stay, otherwise this vertex would have to move
                Edge[] stripsHere = [.. edges.Where(stripEdges.ContainsKey)];
                GeoPoint newPosition;
                if (stripsHere.Length == 2)
                {   // two strips meet here, the new vertex is the offset of the vertex
                    Face m = movedFaces[0];
                    newPosition = parallelSurfaces[m].PointAt(m.Surface.PositionOf(vtx.Position));
                }
                else
                {
                    Face third = faces.First(f => f != stripsHere[0].PrimaryFace && f != stripsHere[0].SecondaryFace);
                    if (!IntersectKnownCurve(stripEdges[stripsHere[0]], third.Surface, third, vtx.Position, out newPosition)) return false;
                }
                splitPositions[vtx] = newPosition;
            }

            // The (u,v) system of the offset surface: the same as the one of the surface, for a cone shifted in v
            Dictionary<Face, ModOp2D> offsetUv = [];
            ModOp2D ToOffsetUv(Face face)
            {
                if (!offsetUv.TryGetValue(face, out ModOp2D toOffsetUv))
                {
                    if (!(face.Surface is ISurfaceImpl impl) || impl.GetOffsetSurface(distance, out toOffsetUv) == null) toOffsetUv = ModOp2D.Identity;
                    offsetUv[face] = toOffsetUv;
                }
                return toOffsetUv;
            }
            Dictionary<Vertex, GeoPoint> newPositions = [];
            HashSet<Vertex> offsetVertices = []; // the vertices which are moved along the common normal of their faces
            foreach (Vertex vtx in verticesOfMoved.Where(v => !splitPositions.ContainsKey(v)))
            {
                Edge[] edges = EdgesAt(vtx);
                if (edges.Any(IsPoleEdge) || edges.Length != 3 || edges.SelectMany(e => new[] { e.PrimaryFace, e.SecondaryFace }).Distinct().Count() != 3)
                {   // Not the corner of three faces, where the topology would have to change when the faces meet at an angle.
                    // But when all faces are moved and are tangential here, or the vertex is their pole, it is simply the
                    // offset of the vertex: a sphere, a torus, the apex of a cone, the corner of a box with rounded edges.
                    if (!OffsetOfVertex(vtx, edges, moved, parallelSurfaces, ToOffsetUv, distance, out GeoPoint offset)) return false;
                    newPositions[vtx] = offset;
                    offsetVertices.Add(vtx);
                    continue;
                }
                HashSet<Face> faces = [.. edges.SelectMany(e => new[] { e.PrimaryFace, e.SecondaryFace })];
                bool found = false;
                bool hasKnownCurve = false;
                foreach (Edge edge in edges)
                {
                    if (!knownCurves.TryGetValue(edge, out ICurve curve)) continue;
                    hasKnownCurve = true;
                    Face third = faces.First(f => f != edge.PrimaryFace && f != edge.SecondaryFace);
                    if (IntersectKnownCurve(curve, NewSurface(third), third, vtx.Position, out GeoPoint ip))
                    {
                        newPositions[vtx] = ip;
                        found = true;
                        break;
                    }
                }
                if (found) continue;
                if (hasKnownCurve) return false; // the tangential edge does not reach the third face, e.g. beyond the pole of a sphere
                // no tangential edges: intersect the three surfaces, the moved faces first
                Face[] ordered = [.. faces.OrderBy(f => moved.Contains(f) ? 0 : 1)];
                GeoPoint p = vtx.Position;
                if (!Surfaces.IntersectThreeSurfaces(NewSurface(ordered[0]), ordered[0].Domain, NewSurface(ordered[1]), ordered[1].Domain,
                    NewSurface(ordered[2]), ordered[2].Domain, ref p, out GeoPoint2D uv0, out _, out _)) return false;
                newPositions[vtx] = moved.Contains(ordered[0]) ? NewSurface(ordered[0]).PointAt(uv0) : p;
            }

            // The edges of the moved faces at a strip vertex continue at the new vertex, the others stay at the old vertex
            bool UsesSplitVertex(Edge edge, Vertex vtx) => splitPositions.ContainsKey(vtx) && !stripEdges.ContainsKey(edge)
                && (moved.Contains(edge.PrimaryFace) || moved.Contains(edge.SecondaryFace));
            GeoPoint NewPosition(Edge edge, Vertex vtx)
            {
                if (newPositions.TryGetValue(vtx, out GeoPoint p)) return p;
                if (UsesSplitVertex(edge, vtx)) return splitPositions[vtx];
                return vtx.Position;
            }
            Dictionary<Edge, (ICurve curve3d, ICurve2D primary2d, ICurve2D secondary2d)> newCurves = [];
            foreach (Edge edge in edgesAtMoved)
            {
                if (IsPoleEdge(edge)) continue; // has no 3d curve, its 2d curve follows the adjacent edges, see below
                if (stripEdges.ContainsKey(edge)) continue; // stays unchanged on the face which is not moved
                bool changed = moved.Contains(edge.PrimaryFace) || moved.Contains(edge.SecondaryFace)
                    || newPositions.ContainsKey(edge.Vertex1) || newPositions.ContainsKey(edge.Vertex2);
                if (!changed) continue;
                GeoPoint p1 = NewPosition(edge, edge.Vertex1);
                GeoPoint p2 = NewPosition(edge, edge.Vertex2);
                ISurface primarySurface = NewSurface(edge.PrimaryFace);
                ISurface secondarySurface = NewSurface(edge.SecondaryFace);
                (ICurve curve3d, ICurve2D primary2d, ICurve2D secondary2d) curves;
                if (setDirectly.Contains(edge) && offsetVertices.Contains(edge.Vertex1) && offsetVertices.Contains(edge.Vertex2)
                    && moved.Contains(edge.PrimaryFace) && moved.Contains(edge.SecondaryFace)
                    && OffsetOfEdge(edge, primarySurface, secondarySurface, ToOffsetUv, p1, p2, out curves))
                {   // the offset of a tangential edge between the offsets of its vertices: the edge keeps its 2d curves
                    newCurves[edge] = curves;
                    continue;
                }
                bool ok = setDirectly.Contains(edge) ? edge.ComputeCurvesOnCurve(knownCurves[edge], primarySurface, secondarySurface, p1, p2, out curves)
                    : edge.ComputeCurves(primarySurface, secondarySurface, p1, p2, edge.Adjacency() == AdjacencyType.SameSurface, out curves);
                if (!ok) return false;
                newCurves[edge] = curves;
            }

            // A pole stays a pole of the offset surface: an edge without a 3d curve, which connects the two edges of its face
            // that end in the pole
            // (ConnectFaces merges the pole edges of two faces at the same pole into one edge with both faces)
            Dictionary<(Edge pole, Face face), ICurve2D> poleCurves = [];
            foreach ((Edge pole, Face face) in edgesAtMoved.Where(IsPoleEdge).SelectMany(e => new[] { (e, e.PrimaryFace), (e, e.SecondaryFace) }).Where(pf => pf.Item2 != null))
            {
                ICurve2D NewCurve2D(Edge edge) => newCurves.TryGetValue(edge, out var curves) ? (edge.PrimaryFace == face ? curves.primary2d : curves.secondary2d) : edge.Curve2D(face);
                Edge previous = face.AllEdges.FirstOrDefault(e => face.GetNextEdge(e) == pole), next = face.GetNextEdge(pole);
                if (previous == null || next == null || IsPoleEdge(previous) || IsPoleEdge(next)) return false;
                GeoPoint2D sp = NewCurve2D(previous).EndPoint, ep = NewCurve2D(next).StartPoint;
                ISurface surface = NewSurface(face);
                GeoPoint position = newPositions[pole.Vertex1];
                foreach (GeoPoint2D uv in new[] { sp, new GeoPoint2D(sp, ep), ep })
                {
                    if ((surface.PointAt(uv) | position) > Precision.eps * 100) return false; // no pole of the offset surface
                }
                poleCurves[(pole, face)] = new Line2D(sp, ep);
            }

            List<StripPlan> strips = [];
            Dictionary<Vertex, RulingPlan> rulings = [];
            foreach (KeyValuePair<Edge, ICurve> kv in stripEdges)
            {
                StripPlan strip = PlanStrip(kv.Key, kv.Value, MovedFace(kv.Key), parallelSurfaces[MovedFace(kv.Key)], splitPositions, stripEdges, rulings, EdgesAt);
                if (strip == null) return false;
                strips.Add(strip);
            }

            // now modify the shell, nothing can fail from here on
            foreach (Face face in moved) face.Surface = parallelSurfaces[face];
            foreach (KeyValuePair<Vertex, GeoPoint> kv in newPositions) kv.Key.Position = kv.Value;
            Dictionary<Vertex, Vertex> splitVertices = splitPositions.ToDictionary(kv => kv.Key, kv => new Vertex(kv.Value));
            foreach (Edge edge in newCurves.Keys)
            {
                foreach (Vertex vtx in new[] { edge.Vertex1, edge.Vertex2 })
                {
                    if (UsesSplitVertex(edge, vtx)) edge.ReplaceVertex(vtx, splitVertices[vtx]);
                }
            }
            foreach (KeyValuePair<Edge, (ICurve curve3d, ICurve2D primary2d, ICurve2D secondary2d)> kv in newCurves) kv.Key.SetCurves(kv.Value);
            foreach (KeyValuePair<(Edge pole, Face face), ICurve2D> kv in poleCurves)
            {
                if (kv.Key.pole.PrimaryFace == kv.Key.face) kv.Key.pole.PrimaryCurve2D = kv.Value;
                else kv.Key.pole.SecondaryCurve2D = kv.Value;
            }
            foreach (StripPlan strip in strips) strip.Face = Face.Construct();
            foreach (KeyValuePair<Vertex, RulingPlan> kv in rulings)
            {
                RulingPlan ruling = kv.Value;
                Face first = ruling.Third ?? ruling.Strips[0].Face;
                Face second = ruling.Strips[ruling.Third != null ? 0 : 1].Face;
                ruling.Edge = new Edge(first, ruling.Line, first, ruling.Curves2d[0], ruling.Forward[0], second, ruling.Curves2d[1], ruling.Forward[1]);
                ruling.Edge.SetVertices(kv.Key, splitVertices[kv.Key]);
                if (ruling.Third != null) ruling.Third.InsertEdgeAfter(ruling.InsertAfter, ruling.Edge);
            }
            foreach (StripPlan strip in strips)
            {
                Face m = strip.MovedFace;
                Edge offsetEdge = new Edge(m, strip.OffsetCurve, m, strip.OffsetCurve2dOnMoved, strip.ForwardOnMoved, strip.Face, strip.Curves2d[2], !strip.ForwardOnMoved);
                offsetEdge.SetVertices(splitVertices[strip.Edge.Vertex1], splitVertices[strip.Edge.Vertex2]);
                m.ExchangeEdge(strip.Edge, offsetEdge);
                if (strip.Edge.PrimaryFace == m) strip.Edge.SetPrimary(strip.Face, strip.Curves2d[0], strip.ForwardOnMoved);
                else strip.Edge.SetSecondary(strip.Face, strip.Curves2d[0], strip.ForwardOnMoved);
                strip.Face.Set(strip.Surface, new Edge[] { strip.Edge, strip.EndRuling.Edge, offsetEdge, strip.StartRuling.Edge }, (Edge[][])null);
                strip.Face.CopyAttributes(m);
                shell.AddIntegratedFace(strip.Face, false);
            }
            HashSet<Face> touchedFaces = [.. edgesAtMoved.SelectMany(e => new[] { e.PrimaryFace, e.SecondaryFace }).Where(f => f != null)];
            touchedFaces.UnionWith(strips.Select(s => s.Face));
            foreach (Face face in touchedFaces) face.InvalidateSecondaryData();
            return true;
        }
        /// <summary>
        /// The faces and all faces which continue them in the same surface (e.g. the other half of a split cylinder, the
        /// other faces of a sphere or a torus): <see cref="PushPull"/> moves them together.
        /// </summary>
        private static HashSet<Face> WithFacesOnSameSurface(IEnumerable<Face> faces)
        {
            HashSet<Face> moved = [.. faces];
            Queue<Face> sameSurfaceCandidates = new Queue<Face>(moved);
            while (sameSurfaceCandidates.Count > 0)
            {
                Face face = sameSurfaceCandidates.Dequeue();
                foreach (Edge edge in face.AllEdges)
                {
                    Face other = edge.OtherFace(face);
                    if (other != null && !moved.Contains(other) && edge.Adjacency() == AdjacencyType.SameSurface)
                    {
                        moved.Add(other);
                        sameSurfaceCandidates.Enqueue(other);
                    }
                }
            }
            return moved;
        }
        /// <summary>
        /// A pole of a face, e.g. of a sphere or the apex of a cone: an edge without a 3d curve, which starts and ends in the
        /// same vertex. Each face has its own pole edge where <see cref="Make3D"/> made the solid; <see cref="Shell.ConnectFaces"/>
        /// (and so <see cref="GetOffset"/> and the boolean operations) and <see cref="Shell.CloseEdgeLoop"/> merge the pole
        /// edges of two faces at the same pole into a single edge with both faces. Both forms are a pole.
        /// </summary>
        private static bool IsPoleEdge(Edge edge) => edge.Curve3D == null && edge.Vertex1 == edge.Vertex2;
        /// <summary>
        /// The new position of a vertex of <see cref="PushPull"/> where not exactly three faces meet in three edges. There is
        /// one, when all faces at the vertex are moved and their offsets still meet in a single point: the faces are
        /// tangential there, and the vertex moves by <paramref name="distance"/> along their common normal (the vertices of a
        /// sphere without poles or of a torus, the corner of a box with rounded edges), or the vertex is a pole of the faces
        /// and stays one (the poles of a sphere, the apex of a cone, which moves along the axis). Faces which meet at an angle
        /// have offsets that pass the vertex at different points; false is returned then, also when a face at the vertex is
        /// not moved or when the offset turns a face inside out (a sphere pushed in by more than its radius).
        /// </summary>
        private static bool OffsetOfVertex(Vertex vtx, Edge[] edges, HashSet<Face> moved, Dictionary<Face, ISurface> parallelSurfaces,
            Func<Face, ModOp2D> toOffsetUv, double distance, out GeoPoint offset)
        {
            offset = GeoPoint.Invalid;
            Face[] faces = [.. edges.SelectMany(e => new[] { e.PrimaryFace, e.SecondaryFace }).Where(f => f != null).Distinct()];
            if (faces.Length == 0 || !faces.All(moved.Contains)) return false;
            double tolerance = Precision.eps * 100;
            bool first = true;
            foreach (Face face in faces)
            {
                ISurface surface = face.Surface, parallel = parallelSurfaces[face];
                ModOp2D mod = toOffsetUv(face);
                // the offset must be the surface moved along its normal in the same (u,v) system, not turned inside out
                GeoPoint2D centre = face.Domain.GetCenter();
                GeoVector normal = surface.GetNormal(centre);
                if (normal.Length < 1e-12) return false;
                GeoPoint expected = surface.PointAt(centre) + distance * normal.Normalized;
                if ((parallel.PointAt(mod * centre) | expected) > tolerance) return false;
                if (parallel.GetNormal(mod * centre) * normal <= 0.0) return false;
                // beyond a centre of curvature the offset has the same normal, but runs the other way: a sphere pushed in by
                // more than its radius is the sphere of the remaining radius turned inside out
                if (parallel.UDirection(mod * centre) * surface.UDirection(centre) < 0.0) return false;
                if (parallel.VDirection(mod * centre) * surface.VDirection(centre) < 0.0) return false;
                List<GeoPoint2D> uvs = [];
                foreach (Edge pole in edges.Where(e => IsPoleEdge(e) && (e.PrimaryFace == face || e.SecondaryFace == face)))
                {   // The pole of the offset surface. For a sphere it has the same (u,v), but the apex of a cone has not: the
                    // points at the distance of the offset from the old apex are a circle on the offset cone.
                    ICurve2D c2d = pole.Curve2D(face);
                    foreach (GeoPoint2D uv in new[] { c2d.StartPoint, c2d.EndPoint })
                    {
                        GeoPoint2D onOffset = mod * uv;
                        bool alongU = Math.Abs(c2d.EndPoint.y - c2d.StartPoint.y) < Math.Abs(c2d.EndPoint.x - c2d.StartPoint.x);
                        double[] singularities = alongU ? parallel.GetVSingularities() : parallel.GetUSingularities();
                        if (singularities == null || singularities.Length == 0) return false;
                        double closest = singularities.MinBy(sv => Math.Abs(sv - (alongU ? onOffset.y : onOffset.x)));
                        uvs.Add(alongU ? new GeoPoint2D(onOffset.x, closest) : new GeoPoint2D(closest, onOffset.y));
                    }
                }
                if (uvs.Count == 0) uvs.Add(mod * surface.PositionOf(vtx.Position));
                foreach (GeoPoint2D uv in uvs)
                {
                    GeoPoint p = parallel.PointAt(uv);
                    if (first) offset = p;
                    else if ((p | offset) > tolerance) return false;
                    first = false;
                }
            }
            return true;
        }
        /// <summary>
        /// The curves of a tangential edge between two moved faces of <see cref="PushPull"/>, whose vertices both move along
        /// the normal (<see cref="OffsetOfVertex"/>): the offset of the edge. Its 2d curves stay the same in the (u,v) system
        /// of the offset surfaces, see <see cref="OffsetCurve2D"/>, and the 3d curve is the one they describe. Returns false
        /// when this curve does not connect the new positions of the vertices.
        /// </summary>
        private static bool OffsetOfEdge(Edge edge, ISurface primarySurface, ISurface secondarySurface, Func<Face, ModOp2D> toOffsetUv, GeoPoint p1, GeoPoint p2,
            out (ICurve curve3d, ICurve2D primary2d, ICurve2D secondary2d) curves)
        {
            curves = default;
            ICurve2D primary2d = OffsetCurve2D(edge, edge.PrimaryFace, toOffsetUv(edge.PrimaryFace), primarySurface);
            ICurve2D secondary2d = OffsetCurve2D(edge, edge.SecondaryFace, toOffsetUv(edge.SecondaryFace), secondarySurface);
            primary2d.UserData.Remove("CADability.CurveToEdge");
            secondary2d.UserData.Remove("CADability.CurveToEdge");
            ICurve curve3d;
            if (OffsetAsModification(edge.PrimaryFace.Surface, primarySurface, out ModOp toOffset)) curve3d = edge.Curve3D.CloneModified(toOffset);
            else
            {   // a ProjectedCurve is the projection of the 3d curve, from which the surface can only interpolate
                bool onPrimary = !(primary2d is ProjectedCurve) || secondary2d is ProjectedCurve;
                curve3d = onPrimary ? primarySurface.Make3dCurve(primary2d) : secondarySurface.Make3dCurve(secondary2d);
                if (curve3d == null) return false;
                if (!edge.Forward(onPrimary ? edge.PrimaryFace : edge.SecondaryFace)) curve3d.Reverse();
            }
            if ((curve3d.StartPoint | p1) > Precision.eps * 100 || (curve3d.EndPoint | p2) > Precision.eps * 100) return false;
            curves = (curve3d, primary2d, secondary2d);
            return true;
        }
        /// <summary>
        /// The straight edge from a vertex, which stays, to the new vertex of the moved face at the end of a strip. It is shared by
        /// the strip and the third face at the vertex (<see cref="Third"/>) or by two strips.
        /// </summary>
        private class RulingPlan
        {
            public Line Line;
            public Face Third; // null, when the ruling is shared by two strips
            public Edge InsertAfter; // the edge of Third after which the ruling is inserted
            public List<StripPlan> Strips = [];
            public ICurve2D[] Curves2d = new ICurve2D[2]; // on Third (or the first strip) and on the (second) strip
            public bool[] Forward = new bool[2];
            public Edge Edge;
        }
        /// <summary>
        /// The face which connects a tangential edge between a moved and a not moved face with the offset of this edge.
        /// Its outline is: the edge (in the direction of the moved face), the ruling at the end, the offset edge (reversed), the
        /// ruling at the start.
        /// </summary>
        private class StripPlan
        {
            public Edge Edge;
            public Face MovedFace;
            public bool ForwardOnMoved; // the orientation of Edge on MovedFace
            public ISurface Surface;
            public ICurve OffsetCurve;
            public ICurve2D OffsetCurve2dOnMoved;
            public ICurve2D[] Curves2d = new ICurve2D[4]; // the 2d curves of the outline on Surface
            public RulingPlan StartRuling, EndRuling;
            public Face Face;
        }
        private static StripPlan PlanStrip(Edge edge, ICurve offsetCurve, Face moved, ISurface movedSurface, Dictionary<Vertex, GeoPoint> splitPositions,
            Dictionary<Edge, ICurve> stripEdges, Dictionary<Vertex, RulingPlan> rulings, Func<Vertex, Edge[]> edgesAt)
        {
            StripPlan strip = new StripPlan { Edge = edge, MovedFace = moved, ForwardOnMoved = edge.Forward(moved) };
            strip.OffsetCurve = Edge.TrimmedThrough(offsetCurve, splitPositions[edge.Vertex1], splitPositions[edge.Vertex2]);
            if (strip.OffsetCurve == null) return null;
            // the offset edge on the moved face, in the period of the original edge
            strip.OffsetCurve2dOnMoved = movedSurface.GetProjectedCurve(strip.OffsetCurve, 0.0);
            if (!strip.ForwardOnMoved) strip.OffsetCurve2dOnMoved.Reverse();
            SurfaceHelper.AdjustPeriodicStartPoint(movedSurface, edge.Curve2D(moved).StartPoint, strip.OffsetCurve2dOnMoved);
            strip.Surface = Make3D.MakeRuledSurface(edge.Curve3D, strip.OffsetCurve);
            Vertex start = edge.StartVertex(moved), end = edge.EndVertex(moved);
            // the strip traverses the edge in the direction of the moved face, the offset edge in the opposite direction
            ICurve[] outline = [edge.Curve3D, null, strip.OffsetCurve, null];
            bool[] forward = [strip.ForwardOnMoved, true, !strip.ForwardOnMoved, false];
            RulingPlan[] rulingPlans = new RulingPlan[2];
            for (int i = 0; i < 2; i++)
            {
                Vertex vtx = i == 0 ? end : start;
                if (!rulings.TryGetValue(vtx, out RulingPlan ruling))
                {
                    ruling = new RulingPlan { Line = Line.TwoPoints(vtx.Position, splitPositions[vtx]) };
                    Edge[] edges = edgesAt(vtx);
                    Face[] faces = [.. edges.SelectMany(e => new[] { e.PrimaryFace, e.SecondaryFace }).Distinct()];
                    Face third = faces.First(f => f != edge.PrimaryFace && f != edge.SecondaryFace);
                    Edge thirdToOther = edges.First(e => e != edge && (e.PrimaryFace == third || e.SecondaryFace == third) && e.OtherFace(third) != moved);
                    Edge thirdToMoved = edges.First(e => e != edge && e != thirdToOther);
                    if (thirdToMoved.OtherFace(third) != moved) return null;
                    if (!stripEdges.ContainsKey(thirdToMoved))
                    {   // the ruling runs in the third face, between the edge to the face which stays and the edge to the moved face
                        if (!SegmentOnSurface(third.Surface, ruling.Line)) return null;
                        ruling.Third = third;
                        // in the third face, the ruling runs opposite to the strip: from the old to the new vertex, if the strip goes
                        // from the new to the old vertex, i.e. at the start of the edge
                        bool thirdForward = i == 1;
                        ruling.Forward[0] = thirdForward;
                        ruling.InsertAfter = thirdForward ? thirdToOther : thirdToMoved;
                        Edge following = thirdForward ? thirdToMoved : thirdToOther;
                        if (third.GetNextEdge(ruling.InsertAfter) != following) return null;
                        ICurve2D c2d = third.Surface.GetProjectedCurve(ruling.Line, 0.0);
                        if (!thirdForward) c2d.Reverse();
                        // stay in the period of the edge to the face which stays
                        ICurve2D neighbour = thirdToOther.Curve2D(third);
                        if (thirdForward) SurfaceHelper.AdjustPeriodicStartPoint(third.Surface, neighbour.EndPoint, c2d);
                        else
                        {
                            c2d.Reverse();
                            SurfaceHelper.AdjustPeriodicStartPoint(third.Surface, neighbour.StartPoint, c2d);
                            c2d.Reverse();
                        }
                        ruling.Curves2d[0] = c2d;
                    }
                    rulings[vtx] = ruling;
                }
                if (!SegmentOnSurface(strip.Surface, ruling.Line)) return null;
                ruling.Strips.Add(strip);
                if (ruling.Third == null && ruling.Strips.Count == 2 && ruling.Forward[0] == forward[i == 0 ? 1 : 3]) return null; // inconsistent orientation
                rulingPlans[i] = ruling;
                outline[i == 0 ? 1 : 3] = ruling.Line;
            }
            strip.EndRuling = rulingPlans[0];
            strip.StartRuling = rulingPlans[1];
            // the 2d curves on the strip, which must form a counterclockwise loop. Otherwise the surface is reversed.
            for (int pass = 0; pass < 2; pass++)
            {
                BoundingRect domain = BoundingRect.EmptyBoundingRect;
                for (int i = 0; i < 4; i++)
                {
                    ICurve2D c2d = strip.Surface.GetProjectedCurve(outline[i], 0.0);
                    if (!forward[i]) c2d.Reverse();
                    if (i > 0) SurfaceHelper.AdjustPeriodic(strip.Surface, domain, c2d);
                    domain.MinMax(c2d.GetExtent());
                    strip.Curves2d[i] = c2d;
                }
                if (Border.SignedArea(strip.Curves2d) > 0) break;
                if (pass == 1) return null;
                strip.Surface.ReverseOrientation();
            }
            for (int i = 0; i < 2; i++)
            {
                RulingPlan ruling = rulingPlans[i];
                int index = ruling.Third != null || ruling.Strips.Count == 2 ? 1 : 0;
                ruling.Curves2d[index] = strip.Curves2d[i == 0 ? 1 : 3];
                ruling.Forward[index] = forward[i == 0 ? 1 : 3];
            }
            return strip;
        }
        private static bool SegmentOnSurface(ISurface surface, Line line)
        {
            for (int i = 0; i <= 4; i++)
            {
                GeoPoint p = line.PointAt(i / 4.0);
                if ((surface.PointAt(surface.PositionOf(p)) | p) > Precision.eps * 10) return false;
            }
            return true;
        }
        /// <summary>
        /// Intersects a curve, which lies in two surfaces around a vertex, with the (maybe moved) surface of the third face at
        /// this vertex and returns the intersection point closest to <paramref name="closeTo"/>. The curve is extended beyond
        /// its ends, because the vertex may move outside of the original edge.
        /// </summary>
        private static bool IntersectKnownCurve(ICurve curve, ISurface surface, Face face, GeoPoint closeTo, out GeoPoint ip)
        {
            ip = GeoPoint.Invalid;
            GeoPoint[] ips;
            if (curve is Line line)
            {
                ips = [.. surface.GetLineIntersection(line.StartPoint, line.StartDirection).Select(uv => surface.PointAt(uv))];
            }
            else if (curve is Ellipse ellipse)
            {   // e.g. a seam of a split sphere or torus. Not necessarily a curve with constant u or v (a sphere is split like a
                // tennis ball, see Face.MakeNonPolarSphere), but in 3d always a circle or an ellipse
                Ellipse fullEllipse = Ellipse.Construct();
                fullEllipse.SetEllipseCenterAxis(ellipse.Center, ellipse.MajorAxis, ellipse.MinorAxis);
                surface.Intersect(fullEllipse, face.Domain, out ips, out _, out _);
            }
            else
            {
                surface.Intersect(curve, face.Domain, out ips, out _, out _);
                if (ips.Length == 0)
                {
                    ICurve extended = curve.Clone();
                    double length = face.GetBoundingBox().DiagonalLength + curve.Length;
                    if (extended.Extend(length, length)) surface.Intersect(extended, face.Domain, out ips, out _, out _);
                }
            }
            if (ips.Length == 0) return false;
            ip = ips.MinBy(p => p | closeTo);
            return true;
        }
        public static Shell[] MakeHollow(this Shell shell, IEnumerable<Face> openFaces, double innerOffset)
        {
            return MakeHollow(shell, openFaces, innerOffset, out _);
        }
        /// <summary>
        /// <see cref="MakeHollow(Shell, IEnumerable{Face}, double)"/>, which also tells in <paramref name="failure"/> why
        /// there is no result (<see cref="MakeHollowFailure.None"/> when there is one), so that the hollow action can tell
        /// the user.
        /// </summary>
        internal static Shell[] MakeHollow(this Shell shell, IEnumerable<Face> openFaces, double innerOffset, out MakeHollowFailure failure)
        {
            failure = MakeHollowFailure.None;
            Dictionary<Face, Face> clonedFaces = [];
            Shell pushedShell = shell.Clone(null, null, clonedFaces);
            // An open face opens every face in the same surface with it. When that is the whole shell (any face of a sphere
            // or a torus, or all faces of some other solid), no wall is left.
            if (WithFacesOnSameSurface(openFaces.Select(f => clonedFaces[f])).Count == pushedShell.Faces.Length)
            {
                failure = MakeHollowFailure.EverythingOpen;
                return [];
            }
            if (!pushedShell.PushPull(openFaces.Select(f => clonedFaces[f]), innerOffset))
            {
                failure = MakeHollowFailure.OpeningsFailed;
                return [];
            }
            // The inward offset may consist of several parts, e.g. when a section of the solid thinner than twice the wall
            // thickness vanishes: each part is a cavity (or, through the open faces, a pocket) of its own.
            // A solid which already has cavities (further closed parts of the shell inside its hull) keeps them as they
            // are, like the cavities the hollow action keeps for a solid with several shells: the wall follows the hull only.
            // A cavity inside the new hollow is part of it then, one which reaches into the hollow opens into it.
            Shell hull = pushedShell;
            (HashSet<Face> hullFaces, HashSet<Face>[] holes) = pushedShell.GetHullAndHoles();
            if (holes.Length > 0) hull = Shell.MakeShell(hullFaces.ToArray());
            Shell[] innerShells = ShellExtensions.GetOffset(hull, -innerOffset);
            if (innerShells.Length == 0)
            {
                failure = MakeHollowFailure.NoCavity;
                return [];
            }
            List<Shell> result = [shell];
            foreach (Shell inner in innerShells) result = SubtractFromEach(result, inner);
            if (result.Count == 0) failure = MakeHollowFailure.Failed;
            return [.. result];
        }

        /// <summary>
        /// <see cref="Thicken"/> of a closed shell: the wall between its two offsets, as solids. There are no open edges to
        /// connect the two offsets with, each of them is a closed shell (or several, or none), and the wall is their
        /// difference: the offset to the outside with the offset to the inside as its cavity. For a cavity (a closed shell
        /// whose normals point into the hollow) "outside" is inside the hollow: the wall is the larger of the two cavities,
        /// filled, without the smaller one.
        /// </summary>
        private static Shell[] ThickenClosed(Shell shell, double outerOffset, double innerOffset)
        {
            if (outerOffset == -innerOffset) return []; // a wall without thickness
            Shell[] outer = outerOffset == 0.0 ? [shell.Clone() as Shell] : GetOffset(shell, outerOffset);
            Shell[] inner = innerOffset == 0.0 ? [shell.Clone() as Shell] : GetOffset(shell, -innerOffset);
            if (IsCavity(shell))
            {   // the material is around the cavities: the solids which fill them, the larger ones first
                (outer, inner) = (inner, outer);
                foreach (Shell part in outer) part.ReverseOrientation();
                foreach (Shell part in inner) part.ReverseOrientation();
            }
            List<Shell> wall = [.. outer];
            foreach (Shell part in inner) wall = SubtractFromEach(wall, part);
            return [.. wall];
        }
        /// <summary>
        /// The wall between two offsets of the shell: the one by <paramref name="outerOffset"/> along its normals and the
        /// one by <paramref name="innerOffset"/> against them. Either distance may be 0 (the shell itself is that side of
        /// the wall) or negative (both sides of the wall are on the same side of the shell), and the two may be given in
        /// any order.
        /// <para>A closed shell, a solid or a cavity, yields solids with the offset on the inner side as their cavity; a
        /// solid whose cavities are parts of the shell gets a wall at its hull and one around each cavity.</para>
        /// <para>An open shell (a sheet) yields a solid. Its two sides are the offsets of the sheet as
        /// <see cref="GetOffset"/> makes them: rounded where the faces move apart (the convex side of an edge) and trimmed
        /// where they run into each other (the concave side). Along the open edges the wall ends square: it is closed by
        /// the surface which the normals of the sheet sweep along the edge, i.e. the ruled surface between the two offsets
        /// of that edge, perpendicular to the sheet. Where the rounding of an edge of the sheet reaches the border, it
        /// ends in a plane perpendicular to that edge (a sector of a circle or of a ring).</para>
        /// <para>The result is empty when there is no wall: both distances name the same offset, an offset does not exist
        /// (a face vanishes or turns inside out, like a cylinder moved to the inside by its radius or more), or the parts
        /// do not close to a solid. The latter is the case on the concave side of a sheet whose border is not cut square
        /// to the edge which ends there, so that the side faces of the two neighbouring faces do not meet in a common
        /// line, for a wall so thick that two faces pass each other on the concave side, and where the offsets of faces
        /// which are not neighbours run into each other at the border (e.g. the two ends of a band which is open on one
        /// side): the side of the wall is trimmed there, but the faces which close the wall along the border would have
        /// to be united as well.</para>
        /// </summary>
        /// <param name="shell">the shell to thicken, it is not changed</param>
        /// <param name="outerOffset">the distance of the one side of the wall along the normals of the shell</param>
        /// <param name="innerOffset">the distance of the other side against the normals of the shell</param>
        /// <returns>the solids as closed shells, empty when there is no wall</returns>
        public static Shell[] Thicken(this Shell shell, double outerOffset, double innerOffset)
        {
            // the two offsets are at the distances outerOffset and -innerOffset along the normals: when they are given the
            // other way round, each takes the place of the other (exchanging the two numbers would mirror the wall instead)
            if (outerOffset < -innerOffset) (outerOffset, innerOffset) = (-innerOffset, -outerOffset);
            if (shell.Faces.Length == 0 || outerOffset == -innerOffset) return []; // a wall without thickness
            if (!shell.HasOpenEdgesExceptPoles()) return ThickenClosed(shell, outerOffset, innerOffset);
            try
            {
                return ThickenOpenAsUnion(shell, -innerOffset, outerOffset);
            }
            catch (ApplicationException)
            {   // a degenerate face or curve of an offset which does not exist that way
                return [];
            }
        }

        /// <summary>
        /// <see cref="Thicken"/> of an open shell: the wall between its offsets by <paramref name="lower"/> and by
        /// <paramref name="upper"/> along the normals, <paramref name="lower"/> &lt; <paramref name="upper"/>.
        /// <para>The two sides are made and trimmed independently (<see cref="ThickenSide"/>), and only then they are
        /// connected along what is left of their open edges: a strip for each open edge of the shell
        /// (<see cref="ThickenStrip"/>) and a sector where a fillet ends at the border. Side faces made before the
        /// trimming would overlap in a common plane wherever two faces of the shell run into each other at the border,
        /// which no trimming can resolve.</para>
        /// <para>A wall which has the shell inside (lower &lt; 0 &lt; upper) is made in two layers which meet in the
        /// border of the shell: at a vertex of the border the one side may be rounded and the other one trimmed, so the
        /// side faces have a corner there.</para>
        /// </summary>
        private static Shell[] ThickenOpen(Shell shell, double lower, double upper)
        {
            double precision = Math.Max(Precision.eps, shell.GetExtent(0.0).Size * 1e-6);
            List<Edge> border = shell.OpenEdgesExceptPoles.Where(e => e.Curve3D != null).ToList();
            List<Face> wall = [];
            // for each level the open edges of the (trimmed) side and the complete offset curve of each edge of the border
            Dictionary<double, (List<Edge> open, Dictionary<Edge, ICurve> complete)> sides = [];
            foreach (double level in new[] { lower, upper })
            {
                if (!ThickenSide(shell, level, border, precision, out Face[] side, out Dictionary<Edge, ICurve> complete)) return [];
                sides[level] = (OpenEdgesOf(side), complete);
                wall.AddRange(side);
            }
            List<(double from, double to)> layers = [];
            if (lower < 0.0 && upper > 0.0)
            {
                sides[0.0] = (border, border.ToDictionary(e => e, e => e.Curve3D.Clone()));
                layers.Add((lower, 0.0));
                layers.Add((0.0, upper));
            }
            else layers.Add((lower, upper));
            HashSet<Vertex> borderVertices = [.. border.SelectMany(e => new[] { e.Vertex1, e.Vertex2 })];
            foreach ((double from, double to) in layers)
            {
                foreach (Edge edge in border)
                {
                    List<ICurve> piecesFrom = PiecesOfOffsetEdge(edge, from, sides[from].open, precision, true);
                    List<ICurve> piecesTo = PiecesOfOffsetEdge(edge, to, sides[to].open, precision, true);
                    if (piecesFrom.Count != piecesTo.Count) return []; // the two sides are trimmed differently along this edge
                    ICurve completeFrom = sides[from].complete[edge], completeTo = sides[to].complete[edge];
                    for (int i = 0; i < piecesFrom.Count; i++)
                    {
                        Face strip = completeFrom != null && completeTo != null
                            ? ThickenStrip(completeFrom, completeTo, piecesFrom[i], piecesTo[i], precision)
                            : ThickenStrip(piecesFrom[i], piecesTo[i], piecesFrom[i], piecesTo[i], precision);
                        if (strip == null) return [];
                        wall.Add(strip);
                    }
                }
                // where a fillet ends at a vertex of the border: the face between its last arc and the vertex, in the
                // plane perpendicular to the edge which got the fillet
                foreach (Vertex vtx in borderVertices)
                {
                    List<Ellipse> arcsFrom = FilletEndArcs(vtx, from, sides[from].open, precision);
                    List<Ellipse> arcsTo = FilletEndArcs(vtx, to, sides[to].open, precision);
                    if (from != 0.0 && to != 0.0)
                    {   // both sides are rounded: a sector of a ring between the two arcs in the same plane
                        if (arcsFrom.Count != arcsTo.Count) return [];
                        foreach (Ellipse arcTo in arcsTo)
                        {
                            // in the same plane and on the same side of the vertex: two arcs at the apex of half a cone are
                            // in the same plane, on either side of the axis
                            Ellipse arcFrom = arcsFrom.Where(a => Precision.SameDirection(a.Plane.Normal, arcTo.Plane.Normal, false)
                                && (a.PointAt(0.5) - vtx.Position) * (arcTo.PointAt(0.5) - vtx.Position) > 0.0)
                                .OrderByDescending(a => (a.PointAt(0.5) - vtx.Position).Normalized * (arcTo.PointAt(0.5) - vtx.Position).Normalized).FirstOrDefault();
                            if (arcFrom == null) return [];
                            arcFrom = arcFrom.Clone() as Ellipse;
                            if ((arcFrom.StartPoint - vtx.Position) * (arcTo.StartPoint - vtx.Position) < (arcFrom.EndPoint - vtx.Position) * (arcTo.StartPoint - vtx.Position)) (arcFrom as ICurve).Reverse();
                            Face ring = ThickenStrip(arcFrom, arcTo, arcFrom, arcTo, precision);
                            if (ring == null) return [];
                            wall.Add(ring);
                        }
                    }
                    else
                    {   // the shell itself is the other side: a sector of a circle around the vertex
                        foreach (Ellipse arc in from == 0.0 ? arcsTo : arcsFrom)
                        {
                            Face sector = Face.MakeFace(new PlaneSurface(arc.Plane), new ICurve[] { arc.Clone() as ICurve, Line.TwoPoints(arc.EndPoint, vtx.Position), Line.TwoPoints(vtx.Position, arc.StartPoint) });
                            if (sector == null) return [];
                            wall.Add(sector);
                        }
                    }
                }
            }
            Face[] faces = [.. wall];
            Shell.ConnectFaces(faces, precision);
            Shell all = Shell.MakeShell(faces);
            if (all.HasOpenEdgesExceptPoles()) all.TryConnectOpenEdges(precision);
            if (all.HasOpenEdgesExceptPoles()) return []; // the parts do not close
            List<Shell> res = [];
            foreach (HashSet<Face> part in all.GetConnectedFaceSets())
            {   // more than one where a side has fallen apart
                Shell solid = Shell.MakeShell(part.ToArray());
                solid.OrientConsistently(part.First());
                double volume = solid.Volume(Math.Max(Precision.eps, solid.GetExtent(0.0).Size * 1e-3));
                if (volume < 0.0) solid.ReverseOrientation();
                solid.CombineConnectedFaces(); // the side faces of two layers, the side faces of two faces on the same surface
                res.Add(solid);
            }
            return [.. res];
        }

        /// <summary>
        /// <see cref="Thicken"/> of an open shell: the space which the normals of the shell sweep between the distances
        /// <paramref name="lower"/> and <paramref name="upper"/>. That is the union of a prism over each face, which ends
        /// square to its face, and of the roundings at the edges and vertices on the side where the faces move apart; on
        /// the side where two faces run into each other their prisms overlap, and what passes through the shell to its
        /// other side is not part of the wall (where two faces meet at an angle below 90°, or near a pointed vertex). When
        /// both distances are on the same side, the wall is bounded by the two offsets: what the farther one sweeps
        /// without what the nearer one sweeps.
        /// <para><see cref="ThickenOpen"/> makes this wall from the two trimmed offsets and the faces along the border, and
        /// gives the same, as long as no edge where the offsets are trimmed reaches the border. Where one does, the two
        /// offsets are trimmed at the line where they meet, but the prisms of the two faces end square to their own face,
        /// so that one of them reaches beyond that line (the mantle of a pyramid thickened to the inside, at the corners of
        /// the base), or the side faces along the border do not meet at all (the border is not cut square to the edge).
        /// <see cref="ThickenOpen"/> finds no wall either where two faces pass each other because the wall is thicker than a
        /// face is wide, or where the offsets of faces which are not neighbours run into each other at the border. In
        /// these cases the wall is the union of its parts (<see cref="PartsOfSide"/>).</para>
        /// </summary>
        private static Shell[] ThickenOpenAsUnion(Shell shell, double lower, double upper)
        {
            Shell[] wall = ThickenOpen(shell, lower, upper);
            if (shell.Faces.Length < 2) return wall;
            double precision = Math.Max(Precision.eps, shell.GetExtent(0.0).Size * 1e-6);
            if (wall.Length > 0 && !TrimmedAtBorder(shell, lower, upper, precision, 1) && !TrimmedAtBorder(shell, lower, upper, precision, -1)) return wall;
            List<Shell> parts = [];
            foreach (int side in new[] { 1, -1 })
            {
                if (!RangeOfSide(lower, upper, side, precision, out double from, out double to)) continue;
                double near = side > 0 ? from : to; // the distance of the offset nearer to the shell
                if (Math.Abs(near) > precision && TrimmedAtBorder(shell, from, to, precision, side))
                {   // the wall between two offsets on the same side, bounded by them: what the farther offset sweeps without what the nearer one sweeps
                    List<Shell> farther = UnionOfSide(shell, side, Math.Min(side > 0 ? to : from, 0.0), Math.Max(side > 0 ? to : from, 0.0), precision, true);
                    List<Shell> nearer = UnionOfSide(shell, side, Math.Min(near, 0.0), Math.Max(near, 0.0), precision, false);
                    List<Shell> between = farther == null || nearer == null ? null : Subtract(farther, nearer);
                    if (between == null) return wall;
                    parts.AddRange(between);
                }
                else
                {
                    List<Shell> ofSide = UnionOfSide(shell, side, from, to, precision, true);
                    if (ofSide == null) return wall;
                    parts.AddRange(ofSide);
                }
            }
            List<Shell> united = UniteAll(parts);
            return united == null || united.Count == 0 ? wall : [.. united];
        }

        /// <summary>
        /// The wall on one <paramref name="side"/> of the shell between the distances, as the union of its parts
        /// (<see cref="PartsOfSide"/>), null when that fails. With <paramref name="notThroughTheShell"/> without what
        /// reaches through the shell to its other side: where two faces meet at an angle below 90°, or near a pointed
        /// vertex, the prism of one face, square to it, passes through the other face. What lies there within the
        /// thickness of the wall on the other side of the shell is removed from each part. Removing it from the united
        /// wall instead fails: the boolean difference of two solids which share the faces of the shell keeps all of
        /// the first one.
        /// </summary>
        private static List<Shell> UnionOfSide(Shell shell, int side, double from, double to, double precision, bool notThroughTheShell)
        {
            List<Shell> parts = PartsOfSide(shell, side, from, to, precision);
            if (parts == null) return null;
            double thickness = Math.Max(Math.Abs(from), Math.Abs(to));
            if (notThroughTheShell && TrimmedAtBorder(shell, from, to, precision, side) // else the parts are the wall of ThickenOpen, made from the trimmed offsets
                && RangeOfSide(-thickness, thickness, -side, precision, out double otherFrom, out double otherTo))
            {
                List<Shell> other = UnionOfSide(shell, -side, otherFrom, otherTo, precision, false);
                if (other == null) return null;
                List<Shell> clipped = [];
                foreach (Shell part in parts)
                {
                    List<Shell> rest = Subtract([part], other);
                    if (rest == null) return null;
                    clipped.AddRange(rest);
                }
                parts = clipped;
            }
            return UniteAll(parts);
        }

        /// <summary>The closed shells <paramref name="from"/> without the closed shells <paramref name="without"/>, null when a boolean operation fails.</summary>
        private static List<Shell> Subtract(List<Shell> from, List<Shell> without)
        {
            List<Shell> res = [.. from];
            foreach (Shell cut in without)
            {
                List<Shell> next = [];
                foreach (Shell solid in res)
                {
                    if (BoundingBox.Disjoint(solid.GetExtent(0.0), cut.GetExtent(0.0)))
                    {
                        next.Add(solid);
                        continue;
                    }
                    BooleanOperation bo = new BooleanOperation();
                    bo.SetShells(solid, cut, BooleanOperation.Operation.difference);
                    Shell[] rest = bo.Execute();
                    if (rest == null) return null;
                    next.AddRange(rest);
                }
                res = next;
            }
            return res;
        }

        /// <summary>
        /// Whether the wall on the <paramref name="side"/> of the shell has an edge where the offsets are trimmed (the faces
        /// run into each other) and which reaches the border of the shell.
        /// </summary>
        private static bool TrimmedAtBorder(Shell shell, double lower, double upper, double precision, int side)
        {
            if (!RangeOfSide(lower, upper, side, precision, out _, out _)) return false;
            HashSet<Vertex> borderVertices = [.. shell.OpenEdgesExceptPoles.SelectMany(e => new[] { e.Vertex1, e.Vertex2 })];
            return EdgesOfSide(shell, side, false).Any(e => borderVertices.Contains(e.Vertex1) || borderVertices.Contains(e.Vertex2));
        }

        /// <summary>The range of the distances of the wall on one side of the shell: along the normals (side 1) or against them (side -1).</summary>
        private static bool RangeOfSide(double lower, double upper, int side, double precision, out double from, out double to)
        {
            from = side > 0 ? Math.Max(lower, 0.0) : lower;
            to = side > 0 ? upper : Math.Min(upper, 0.0);
            return to - from > precision;
        }

        /// <summary>
        /// The edges between two faces of <paramref name="shell"/> which are rounded (<paramref name="rounded"/>) or trimmed
        /// (not <paramref name="rounded"/>) in the offset to the <paramref name="side"/> of the shell, decided as in
        /// <see cref="GetOffsetParts"/>. Tangential edges and edges on the same surface are neither.
        /// </summary>
        private static List<Edge> EdgesOfSide(Shell shell, int side, bool rounded)
        {
            AdjacencyType wanted = (side > 0) == rounded ? AdjacencyType.Convex : AdjacencyType.Concave;
            List<Edge> res = [];
            foreach (Edge edge in shell.Edges)
            {
                if (edge.SecondaryFace == null || IsPoleEdge(edge) || edge.Curve3D == null) continue;
                AdjacencyType adjacency = edge.AdjacencyAlongEdge();
                if (adjacency == AdjacencyType.Mixed) adjacency = edge.Adjacency();
                if (adjacency == wanted) res.Add(edge);
            }
            return res;
        }

        /// <summary>Copies of <paramref name="faces"/> as an open shell of their own, null when they are not connected.</summary>
        private static Shell SheetOf(IEnumerable<Face> faces)
        {
            Shell[] sewn = Make3D.SewFaces(faces.Select(f => f.Clone() as Face).ToArray());
            return sewn.Length == 1 ? sewn[0] : null;
        }

        /// <summary>The wall of a single face: the prism over it between the distances, null when its offset does not exist.</summary>
        private static Shell PrismOfFace(Face face, double lower, double upper)
        {
            Shell sheet = SheetOf([face]);
            if (sheet == null) return null;
            Shell[] prism = ThickenOpen(sheet, lower, upper);
            return prism.Length == 1 ? prism[0] : null;
        }

        /// <summary>
        /// The parts whose union is the wall on one <paramref name="side"/> of an open shell (see
        /// <see cref="ThickenOpenAsUnion"/>), between the distances <paramref name="from"/> and <paramref name="to"/>, which
        /// lie on that side. Without an edge which is trimmed at the border it is the wall of <see cref="ThickenOpen"/>
        /// between these distances, if that exists. Otherwise it is the prism over each face and, for the roundings, the
        /// wall of the two faces of each edge which is rounded on that side and of the faces around each vertex where two
        /// or more rounded edges meet. Null when one of them does not exist.
        /// <para>A side is not made of the parts of both sides, and a prism over the whole range of distances is not used:
        /// the boolean union fails where a part lies inside a solid and shares faces with it (a prism inside the wall
        /// of <see cref="ThickenOpen"/>, see TODO.md).</para>
        /// </summary>
        private static List<Shell> PartsOfSide(Shell shell, int side, double from, double to, double precision)
        {
            if (!TrimmedAtBorder(shell, from, to, precision, side))
            {
                Shell[] sideWall = ThickenOpen(shell, from, to);
                if (sideWall.Length > 0) return [.. sideWall];
            }
            List<Shell> parts = [];
            foreach (Face face in shell.Faces)
            {
                Shell prism = PrismOfFace(face, from, to);
                if (prism == null) return null;
                parts.Add(prism);
            }
            List<Edge> rounded = EdgesOfSide(shell, side, true);
            foreach (Edge edge in rounded)
            {
                Shell pair = SheetOf([edge.PrimaryFace, edge.SecondaryFace]);
                if (pair == null) return null;
                Shell[] wedge = ThickenOpen(pair, from, to);
                if (wedge.Length != 1) return null;
                parts.Add(wedge[0]);
            }
            HashSet<Face> faces = [.. shell.Faces];
            foreach (Vertex vertex in rounded.SelectMany(e => new[] { e.Vertex1, e.Vertex2 }).Distinct())
            {
                if (rounded.Count(e => e.Vertex1 == vertex || e.Vertex2 == vertex) < 2) continue;
                Shell star = SheetOf(vertex.InvolvedFaces.Where(faces.Contains));
                if (star == null) return null;
                Shell[] corner = ThickenOpen(star, from, to);
                if (corner.Length != 1) return null;
                parts.Add(corner[0]);
            }
            return parts;
        }

        /// <summary>
        /// The union of the closed shells <paramref name="parts"/>, as few solids as possible: each part is united with the
        /// solids it overlaps or touches. Null when a boolean operation fails.
        /// </summary>
        private static List<Shell> UniteAll(List<Shell> parts)
        {
            List<Shell> res = [];
            foreach (Shell part in parts)
            {
                Shell united = part;
                for (int i = res.Count - 1; i >= 0; i--)
                {
                    if (BoundingBox.Disjoint(res[i].GetExtent(0.0), united.GetExtent(0.0))) continue;
                    BooleanOperation bo = new BooleanOperation();
                    bo.SetShells(res[i], united, BooleanOperation.Operation.union);
                    Shell[] both = bo.Execute();
                    if (both == null || both.Length == 0) return null;
                    if (both.Length > 1) continue; // apart
                    united = both[0];
                    res.RemoveAt(i);
                }
                res.Add(united);
            }
            return res;
        }

        /// <summary>The open edges of faces which are connected, without poles.</summary>
        private static List<Edge> OpenEdgesOf(Face[] faces)
        {
            return faces.SelectMany(f => f.AllEdges).Where(e => e.SecondaryFace == null && e.Curve3D != null).Distinct().ToList();
        }

        /// <summary>
        /// One side of the wall of an open shell (see <see cref="ThickenOpen"/>): the offset of the shell by
        /// <paramref name="level"/> as faces which are connected and trimmed, but still open where the shell is open; a
        /// copy of the shell for the level 0. <paramref name="complete"/> gets, for each edge of the border, the curve
        /// of its offset before any trimming and in the direction of the edge (null where it is in several pieces
        /// already): the side face along that edge is the ruled surface between two of them.
        /// False when there is no such side: the offset does not exist for a part of the border (the face there has
        /// vanished or is turned inside out) or the trimming fails.
        /// </summary>
        private static bool ThickenSide(Shell shell, double level, List<Edge> border, double precision, out Face[] side, out Dictionary<Edge, ICurve> complete)
        {
            complete = [];
            bool isConnected = true;
            side = level == 0.0 ? (shell.Clone() as Shell).Faces : GetOffsetParts(shell, level, out isConnected);
            if (side.Length == 0) return false;
            List<Edge> open = OpenEdgesOf(side);
            HashSet<Edge> expected = [];
            foreach (Edge edge in border)
            {
                List<ICurve> pieces = PiecesOfOffsetEdge(edge, level, open, precision, false, expected);
                if (pieces.Count == 0) return false;
                complete[edge] = pieces.Count == 1 ? pieces[0] : null;
            }
            foreach (Vertex vtx in border.SelectMany(e => new[] { e.Vertex1, e.Vertex2 }).Distinct()) FilletEndArcs(vtx, level, open, precision, expected);
            // Open edges inside the side: the parts of the offset are not connected everywhere, e.g. the spherical face at a
            // vertex of four or more faces with the fillets which end there. The trimming connects them, as in GetOffset.
            if (!isConnected || open.Count > expected.Count || (level != 0.0 && OffsetSelfIntersection.NonNeighboursMeet(side, OffsetMeshPrecision(side))))
            {   // the faces stand out where they run into each other: trimmed like the offset of a solid (GetOffset), but the
                // result stays open
                BooleanOperation bo = new BooleanOperation();
                bo.SetFaces(side, level > 0.0);
                bo.AllowOpenEdges = true;
                Shell[] trimmed = bo.Execute();
                if (trimmed == null || trimmed.Length == 0) return false;
                side = trimmed.SelectMany(part => part.Faces).ToArray();
            }
            // a closed open edge (a full circle) in two halves: the side face along it does not have to close on itself then
            foreach (Edge closed in OpenEdgesOf(side).Where(e => e.Vertex1 == e.Vertex2)) closed.Split(0.5);
            return true;
        }

        /// <summary>The point of the offset of an edge of the border of an open shell at the position <paramref name="t"/> of the edge.</summary>
        private static GeoPoint OffsetPointOfEdge(Edge edge, double level, double t)
        {
            GeoPoint onEdge = edge.Curve3D.PointAt(t);
            if (level == 0.0) return onEdge;
            ISurface surface = edge.PrimaryFace.Surface;
            return onEdge + level * surface.GetNormal(surface.PositionOf(onEdge)).Normalized;
        }

        /// <summary>
        /// The parts of the offset of the edge <paramref name="edge"/> of the border of an open shell which are among the
        /// open edges <paramref name="open"/> of the side at <paramref name="level"/>: an open edge is such a part when its
        /// points are at the distance <paramref name="level"/> along the normal of the shell from their perpendicular feet
        /// on the edge. The curves are copies, in the direction of the edge and sorted along it. With
        /// <paramref name="splitClosed"/> a closed curve (the offset of a full circle) is returned in the two halves which
        /// belong to the two halves of the edge, so that the side face between two of them does not close on itself.
        /// </summary>
        private static List<ICurve> PiecesOfOffsetEdge(Edge edge, double level, List<Edge> open, double precision, bool splitClosed, HashSet<Edge> used = null)
        {
            ICurve curve = edge.Curve3D;
            List<(double position, ICurve piece)> found = [];
            foreach (Edge candidate in open)
            {
                bool matches = true;
                double position = 0.0;
                for (int i = 1; i <= 3 && matches; i++)
                {
                    GeoPoint p = candidate.Curve3D.PointAt(i * 0.25);
                    double t = curve.PositionOf(p);
                    matches = t > -1e-6 && t < 1.0 + 1e-6 && (OffsetPointOfEdge(edge, level, t) | p) < precision;
                    if (i == 2) position = t;
                }
                if (!matches) continue;
                used?.Add(candidate);
                ICurve piece = candidate.Curve3D.Clone();
                if (piece.DirectionAt(0.5) * curve.DirectionAt(position) < 0.0) piece.Reverse();
                if (splitClosed && piece.IsClosed)
                {
                    double start = piece.PositionOf(OffsetPointOfEdge(edge, level, 0.0)), middle = piece.PositionOf(OffsetPointOfEdge(edge, level, 0.5));
                    ICurve[] halves = piece.Split(start, middle);
                    if (halves == null || halves.Length != 2) return [];
                    foreach (ICurve half in halves)
                    {
                        double t = curve.PositionOf(half.PointAt(0.5));
                        if (half.DirectionAt(0.5) * curve.DirectionAt(t) < 0.0) half.Reverse();
                        found.Add((t, half));
                    }
                }
                else found.Add((position, piece));
            }
            found.Sort((a, b) => a.position.CompareTo(b.position));
            return found.Select(f => f.piece).ToList();
        }

        /// <summary>
        /// The arcs among the open edges <paramref name="open"/> of the side at <paramref name="level"/> in which a fillet
        /// ends at the vertex <paramref name="vtx"/> of the border: arcs around the vertex with the radius of the offset.
        /// </summary>
        private static List<Ellipse> FilletEndArcs(Vertex vtx, double level, List<Edge> open, double precision, HashSet<Edge> used = null)
        {
            List<Ellipse> res = [];
            if (level == 0.0) return res;
            foreach (Edge candidate in open)
            {
                if (candidate.Curve3D is Ellipse arc && arc.IsCircle && Math.Abs(arc.Radius - Math.Abs(level)) < precision && (arc.Center | vtx.Position) < precision)
                {
                    res.Add(arc);
                    used?.Add(candidate);
                }
            }
            return res;
        }

        /// <summary>
        /// A side face of the wall of an open shell: the part of the ruled surface between the offsets
        /// <paramref name="completeFrom"/> and <paramref name="completeTo"/> of an edge of the border which is between
        /// <paramref name="pieceFrom"/> and <paramref name="pieceTo"/>, the parts of these offsets which are left after
        /// the trimming (all in the same direction). The ends are straight lines; null when such a line is not on the
        /// surface, i.e. when the two sides are trimmed at different positions of the edge and the surface is not a plane.
        /// </summary>
        private static Face ThickenStrip(ICurve completeFrom, ICurve completeTo, ICurve pieceFrom, ICurve pieceTo, double precision)
        {
            ISurface surface = Make3D.MakeRuledSurface(completeFrom.Clone(), completeTo.Clone());
            if (surface == null) return null;
            List<ICurve> outline = [pieceFrom.Clone(), pieceTo.Clone()];
            foreach ((GeoPoint p1, GeoPoint p2) in new[] { (pieceFrom.StartPoint, pieceTo.StartPoint), (pieceFrom.EndPoint, pieceTo.EndPoint) })
            {
                if ((p1 | p2) < precision) continue; // the strip ends in a point
                Line end = Line.TwoPoints(p1, p2);
                GeoPoint middle = end.PointAt(0.5);
                if ((surface.PointAt(surface.PositionOf(middle)) | middle) > precision) return null;
                outline.Add(end);
            }
            return Face.MakeFace(surface, outline);
        }

        private static void ReplaceFace(Dictionary<Face, List<Face>> patchToFillets, Face fillet1, Face fillet1Clipped)
        {
            foreach (var ptf in patchToFillets)
            {
                for (int i = 0; i < ptf.Value.Count; i++)
                {
                    if (ptf.Value[i] == fillet1) ptf.Value[i] = fillet1Clipped;
                }
            }
        }

        private static void ReplaceFace(Edge key, Dictionary<Edge, (Face fillet, Edge[]? frontEnd, Edge[]? tangent)> edgeToFillet, Face fillet1, Face fillet1Clipped)
        {
            edgeToFillet[key] = (fillet1Clipped, edgeToFillet[key].frontEnd, edgeToFillet[key].tangent);
        }

        public static IEnumerable<Face> AllFacesWithUserData(this Shell shell, string userDataKey)
        {
            return shell.Faces.Where(f => f.UserData.ContainsData(userDataKey));
        }
    }
}
