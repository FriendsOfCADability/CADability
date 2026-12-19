using CADability.Curve2D;
using System;
using System.Collections.Generic;

namespace CADability.GeoObject
{
    /// <summary>
    /// Makes the edges of a shell lie on the surfaces of both of their faces again, after a boolean operation has taken two
    /// faces as coincident although their surfaces are a little apart (within the precision of the operation).
    /// <para>
    /// The part of a face that remains then is bounded by edges of the other shell: a box 1e-5 beside a face of a bar cuts a
    /// pocket into that face whose rim keeps the vertices and the 3d curves of the box, 1e-5 off the plane of the face. The
    /// 2d curves of the face are projections, so its mesh lies in its plane, while the meshes of the walls of the pocket end
    /// at the vertices: the meshes do not meet, and the volume of the shell depends on the point the tetrahedra are spanned
    /// from. Here each such vertex is moved to the point where the surfaces of all of its faces meet, and the 3d and 2d
    /// curves of its edges follow.
    /// </para>
    /// </summary>
    internal static class SeamAlignment
    {
        /// <summary>
        /// Moves the vertices of <paramref name="shell"/> which are off the surface of one of their faces onto the common point
        /// of these surfaces, and recalculates the curves of their edges. A vertex is only moved when a point on all of its
        /// surfaces exists close to it and when all of its edges can follow (lines, and curves which are a line in the parameter
        /// space of one of their surfaces, like the circle of a cylinder standing on a plane); otherwise it stays where it is.
        /// </summary>
        /// <param name="shell">the shell to repair, typically the result of a boolean operation</param>
        /// <param name="precision">the precision of the operation: surfaces up to this distance were taken as coincident</param>
        /// <param name="coincident">the faces of the operands which were taken as coincident with a face of the other operand.
        /// Only vertices on these faces are looked at: whatever else is imprecise in the shell (an imported part) was so before</param>
        /// <returns>the number of vertices moved</returns>
        internal static int Align(Shell shell, double precision, IEnumerable<Face> coincident)
        {
            double onSurface = 1e-4 * precision; // closer than this is on the surface
            double maxMove = 10.0 * precision; // further away than this is no leftover of coincident faces
            Face[] faces = shell.Faces;
            HashSet<Face> faceSet = new HashSet<Face>(faces);
            Dictionary<Vertex, HashSet<Face>> facesOfVertex = new Dictionary<Vertex, HashSet<Face>>();
            HashSet<Edge> edges = new HashSet<Edge>();
            foreach (Face face in faces)
            {
                foreach (Edge edge in face.AllEdges)
                {
                    edges.Add(edge);
                    foreach (Vertex vertex in new[] { edge.Vertex1, edge.Vertex2 })
                    {
                        if (vertex == null) continue;
                        if (!facesOfVertex.TryGetValue(vertex, out HashSet<Face> vf)) facesOfVertex[vertex] = vf = new HashSet<Face>();
                        vf.Add(face);
                    }
                }
            }

            // only the vertices on the coincident faces
            List<(ISurface surface, BoundingBox extent)> regions = new List<(ISurface, BoundingBox)>();
            foreach (Face face in coincident)
            {
                try
                {
                    regions.Add((face.Surface, face.GetExtent(0.0)));
                }
                catch (Exception e) when (!(e is OutOfMemoryException)) { }
            }
            HashSet<Vertex> candidates = new HashSet<Vertex>();
            foreach (Vertex vertex in facesOfVertex.Keys)
            {
                foreach ((ISurface surface, BoundingBox extent) in regions)
                {
                    try
                    {
                        if (extent.Contains(vertex.Position, maxMove) && Distance(surface, vertex.Position) <= maxMove)
                        {
                            candidates.Add(vertex);
                            break;
                        }
                    }
                    catch (Exception e) when (!(e is OutOfMemoryException)) { }
                }
            }
            if (candidates.Count == 0) return 0;

            // 0. A vertex where two faces meet whose planes are the same within the precision, but apart, cannot lie on both: a
            // box standing on a cube and reaching over its edge leaves a part of its bottom beside the top of the cube, and no
            // step between them. The smaller face is moved into the plane of the bigger one.
            HashSet<Face> changedFaces = new HashSet<Face>();
            foreach (KeyValuePair<Vertex, HashSet<Face>> kv in facesOfVertex)
            {
                if (!candidates.Contains(kv.Key)) continue;
                try
                {
                    double deviation = MaxDistance(kv.Value, kv.Key.Position);
                    if (deviation <= onSurface || deviation > maxMove) continue;
                    if (CommonPoint(kv.Value, kv.Key.Position, onSurface, maxMove, out GeoPoint _)) continue;
                    Face[] atVertex = new Face[kv.Value.Count];
                    kv.Value.CopyTo(atVertex);
                    for (int i = 0; i < atVertex.Length; i++)
                    {
                        for (int j = i + 1; j < atVertex.Length; j++)
                        {
                            if (!(atVertex[i].Surface is PlaneSurface p1) || !(atVertex[j].Surface is PlaneSurface p2)) continue;
                            if ((p1.Normal.Normalized ^ p2.Normal.Normalized).Length > 1e-6) continue;
                            GeoPoint onFirst = p1.PointAt(p1.PositionOf(kv.Key.Position));
                            double apart = Distance(p2, onFirst);
                            if (apart <= onSurface || apart > maxMove) continue;
                            bool firstIsSmaller = atVertex[i].GetExtent(0.0).Size < atVertex[j].GetExtent(0.0).Size;
                            Face small = firstIsSmaller ? atVertex[i] : atVertex[j];
                            Face big = firstIsSmaller ? atVertex[j] : atVertex[i];
                            if (changedFaces.Contains(small)) continue; // only once
                            small.Surface = MovedInto((PlaneSurface)small.Surface, big.Surface);
                            changedFaces.Add(small);
                            changedFaces.Add(big); // not changed, but no longer to be moved itself
                        }
                    }
                }
                catch (Exception e) when (!(e is OutOfMemoryException)) { }
            }

            // 1. the vertices which are off one of their surfaces, and where they belong
            Dictionary<Vertex, GeoPoint> moved = new Dictionary<Vertex, GeoPoint>();
            foreach (KeyValuePair<Vertex, HashSet<Face>> kv in facesOfVertex)
            {
                if (!candidates.Contains(kv.Key)) continue;
                try
                {
                    double deviation = MaxDistance(kv.Value, kv.Key.Position);
                    if (deviation <= onSurface || deviation > maxMove) continue;
                    if (CommonPoint(kv.Value, kv.Key.Position, onSurface, maxMove, out GeoPoint common)) moved[kv.Key] = common;
                }
                catch (Exception e) when (!(e is OutOfMemoryException)) { } // a surface that cannot be evaluated there: leave the vertex
            }

            // 2. the new curves of the edges. A vertex with an edge which cannot follow stays where it is, which may in turn
            // change the edges at the other end of its edges, so this is repeated until nothing changes any more.
            Dictionary<Edge, ICurve> newCurves = new Dictionary<Edge, ICurve>();
            bool pinned = true;
            while (pinned)
            {
                pinned = false;
                newCurves.Clear();
                foreach (Edge edge in edges)
                {
                    if (edge.Vertex1 == null || edge.Vertex2 == null) continue;
                    bool vertexMoved = moved.ContainsKey(edge.Vertex1) || moved.ContainsKey(edge.Vertex2);
                    if (!vertexMoved && !(edge.Curve3D is Line && (candidates.Contains(edge.Vertex1) || candidates.Contains(edge.Vertex2)))) continue;
                    GeoPoint p1 = moved.TryGetValue(edge.Vertex1, out GeoPoint m1) ? m1 : edge.Vertex1.Position;
                    GeoPoint p2 = moved.TryGetValue(edge.Vertex2, out GeoPoint m2) ? m2 : edge.Vertex2.Position;
                    ICurve replacement = null;
                    bool needed = vertexMoved;
                    try
                    {
                        if (edge.Curve3D != null && faceSet.Contains(edge.PrimaryFace) && (edge.SecondaryFace == null || faceSet.Contains(edge.SecondaryFace)))
                        {
                            bool reversed = (edge.Curve3D.StartPoint | edge.Vertex1.Position) > (edge.Curve3D.StartPoint | edge.Vertex2.Position);
                            GeoPoint start = reversed ? p2 : p1, end = reversed ? p1 : p2;
                            if (!vertexMoved)
                            {   // a line which does not end in its vertices: a vertex has been merged with another one
                                double off = Math.Max(edge.Curve3D.StartPoint | start, edge.Curve3D.EndPoint | end);
                                needed = off > onSurface && off <= maxMove;
                            }
                            if (needed) replacement = NewCurve(edge, start, end, onSurface);
                        }
                    }
                    catch (Exception e) when (!(e is OutOfMemoryException)) { replacement = null; }
                    if (!needed) continue;
                    if (replacement != null) newCurves[edge] = replacement;
                    else if (vertexMoved)
                    {
                        pinned = true;
                        moved.Remove(edge.Vertex1);
                        moved.Remove(edge.Vertex2);
                    }
                }
            }

            // 3. move the vertices, replace the 3d curves and project them into the faces anew
            foreach (KeyValuePair<Vertex, GeoPoint> kv in moved) kv.Key.Position = kv.Value;
            foreach (KeyValuePair<Edge, ICurve> kv in newCurves)
            {
                Edge edge = kv.Key;
                edge.Curve3D = kv.Value;
                Reproject(edge, true, changedFaces, onSurface, true);
                if (edge.SecondaryFace != null) Reproject(edge, false, changedFaces, onSurface, true);
            }
            // 4. 2d curves which do not end in the vertices of their edge, although the 3d curve does: the edge has been taken
            // over from a coincident face together with a vertex of this face
            foreach (Edge edge in edges)
            {
                if (newCurves.ContainsKey(edge) || edge.Curve3D == null || edge.Vertex1 == null || edge.Vertex2 == null) continue;
                if (!candidates.Contains(edge.Vertex1) && !candidates.Contains(edge.Vertex2)) continue;
                if (!faceSet.Contains(edge.PrimaryFace) || (edge.SecondaryFace != null && !faceSet.Contains(edge.SecondaryFace))) continue;
                try
                {
                    if (Math.Max(Math.Min(edge.Curve3D.StartPoint | edge.Vertex1.Position, edge.Curve3D.StartPoint | edge.Vertex2.Position),
                        Math.Min(edge.Curve3D.EndPoint | edge.Vertex1.Position, edge.Curve3D.EndPoint | edge.Vertex2.Position)) > onSurface) continue;
                    Reproject(edge, true, changedFaces, onSurface, false);
                    if (edge.SecondaryFace != null) Reproject(edge, false, changedFaces, onSurface, false);
                }
                catch (Exception e) when (!(e is OutOfMemoryException)) { }
            }
            foreach (Face face in changedFaces) face.InvalidateSecondaryData();
            return moved.Count;
        }

        /// <summary>
        /// The plane <paramref name="plane"/> moved into the plane <paramref name="into"/>, with the same parameter system, so
        /// that the 2d curves of a face on it stay valid.
        /// </summary>
        private static PlaneSurface MovedInto(PlaneSurface plane, ISurface into)
        {
            GeoPoint location = plane.PointAt(GeoPoint2D.Origin);
            GeoPoint newLocation = into.PointAt(into.PositionOf(location));
            GeoPoint u = location + plane.UDirection(GeoPoint2D.Origin), v = location + plane.VDirection(GeoPoint2D.Origin);
            return new PlaneSurface(newLocation, into.PointAt(into.PositionOf(u)) - newLocation, into.PointAt(into.PositionOf(v)) - newLocation);
        }

        private static double Distance(ISurface surface, GeoPoint p) => surface.PointAt(surface.PositionOf(p)) | p;

        private static double MaxDistance(IEnumerable<Face> faces, GeoPoint p)
        {
            double res = 0.0;
            foreach (Face face in faces) res = Math.Max(res, Distance(face.Surface, p));
            return res;
        }

        /// <summary>
        /// Finds the point closest to <paramref name="from"/> which lies on the surfaces of all <paramref name="faces"/>, by
        /// Newton's method on the distances to the tangent planes. With one or two surfaces (or more which are tangential
        /// there) this is the closest point on the surface or on the intersection curve. Fails when there is no such point
        /// within <paramref name="maxMove"/>, e.g. when two of the surfaces are parallel and apart.
        /// </summary>
        private static bool CommonPoint(IEnumerable<Face> faces, GeoPoint from, double onSurface, double maxMove, out GeoPoint common)
        {
            common = from;
            GeoVector[] basis = new GeoVector[3]; // orthonormal, spans the normals used so far
            GeoVector[] normals = new GeoVector[3];
            double[] distances = new double[3];
            for (int iteration = 0; iteration < 20; iteration++)
            {
                int n = 0;
                double maxDistance = 0.0;
                foreach (Face face in faces)
                {
                    GeoPoint2D uv = face.Surface.PositionOf(common);
                    GeoVector offset = common - face.Surface.PointAt(uv);
                    maxDistance = Math.Max(maxDistance, offset.Length);
                    GeoVector normal = face.Surface.GetNormal(uv);
                    if (normal.IsNullVector()) return false; // a pole
                    normal = normal.Normalized;
                    if (n == 3) continue;
                    // only normals which are independent of those used before: tangential surfaces add no condition
                    GeoVector rest = normal;
                    for (int i = 0; i < n; i++) rest = rest - (rest * basis[i]) * basis[i];
                    if (rest.Length < 1e-3) continue;
                    basis[n] = rest.Normalized;
                    normals[n] = normal;
                    distances[n] = offset * normal;
                    ++n;
                }
                if (maxDistance <= onSurface && iteration > 0 && maxDistance < 1e-3 * onSurface) return (common | from) <= maxMove;
                if (n == 0) return false;
                // the shortest step which brings the point onto the tangent planes: step * normals[i] == -distances[i]
                GeoVector step = GeoVector.NullVector;
                for (int i = 0; i < n; i++)
                {
                    double c = (-distances[i] - step * normals[i]) / (normals[i] * basis[i]);
                    step = step + c * basis[i];
                }
                if ((common + step | from) > maxMove) return false;
                if (step.Length < 1e-15 * (1.0 + Math.Abs(common.x) + Math.Abs(common.y) + Math.Abs(common.z)))
                {   // no further progress
                    return maxDistance <= onSurface && (common | from) <= maxMove;
                }
                common = common + step;
            }
            return false;
        }

        /// <summary>
        /// The curve of <paramref name="edge"/> between the new positions of its vertices: a line stays a line, another curve is
        /// made from a line in the parameter space of one of its surfaces, if it is one there (a circle of a cylinder, a sphere
        /// or a cone in a plane perpendicular to the axis). Returns null when there is no such curve on both surfaces.
        /// </summary>
        private static ICurve NewCurve(Edge edge, GeoPoint start, GeoPoint end, double onSurface)
        {
            ICurve old = edge.Curve3D;
            if (old is Line)
            {
                if ((start | end) < onSurface) return null;
                Line line = Line.TwoPoints(start, end);
                return IsOnSurfaces(edge, line, old, onSurface) ? line : null;
            }
            for (int i = 0; i < 2; i++)
            {
                Face face = i == 0 ? edge.PrimaryFace : edge.SecondaryFace;
                if (face == null || (i == 1 && face == edge.PrimaryFace)) continue; // not from a seam, which has two 2d curves
                if (edge.SecondaryFace == edge.PrimaryFace) continue;
                ICurve2D c2d = i == 0 ? edge.PrimaryCurve2D : edge.SecondaryCurve2D;
                ISurface surface = face.Surface;
                if (!(c2d is Line2D))
                {   // the edge may come from the other face, where it is no line, and lie off this surface
                    c2d = surface.GetProjectedCurve(old, 0.0);
                    if (!(c2d is Line2D)) continue;
                }
                else if (!(i == 0 ? edge.ForwardOnPrimaryFace : edge.ForwardOnSecondaryFace)) c2d = c2d.CloneReverse(true);
                // c2d runs in the direction of the 3d curve now
                GeoPoint2D uvStart = Nearest(surface, surface.PositionOf(start), c2d.StartPoint);
                GeoPoint2D uvEnd = Nearest(surface, surface.PositionOf(end), c2d.EndPoint);
                if ((uvStart | uvEnd) < 1e-12) continue;
                ICurve curve = surface.Make3dCurve(new Line2D(uvStart, uvEnd));
                if (curve == null) continue;
                if ((curve.StartPoint | start) > onSurface || (curve.EndPoint | end) > onSurface) continue;
                if ((curve.PointAt(0.5) | old.PointAt(0.5)) > (old.PointAt(0.5) | old.StartPoint) * 0.5 + 100 * onSurface) continue; // another curve altogether
                if (IsOnSurfaces(edge, curve, old, onSurface)) return curve;
            }
            return null;
        }

        /// <summary>Whether <paramref name="curve"/> lies on the surfaces of both faces of the edge (or at least as close as <paramref name="old"/>).</summary>
        private static bool IsOnSurfaces(Edge edge, ICurve curve, ICurve old, double onSurface)
        {
            foreach (Face face in new[] { edge.PrimaryFace, edge.SecondaryFace })
            {
                if (face == null) continue;
                for (int i = 1; i < 4; i++)
                {
                    double d = Distance(face.Surface, curve.PointAt(i / 4.0));
                    if (d > onSurface && d > Distance(face.Surface, old.PointAt(i / 4.0))) return false;
                }
            }
            return true;
        }

        /// <summary><paramref name="uv"/>, moved by multiples of the periods of the surface as close as possible to <paramref name="reference"/>.</summary>
        private static GeoPoint2D Nearest(ISurface surface, GeoPoint2D uv, GeoPoint2D reference)
        {
            if (surface.IsUPeriodic) uv.x += Math.Round((reference.x - uv.x) / surface.UPeriod) * surface.UPeriod;
            if (surface.IsVPeriodic) uv.y += Math.Round((reference.y - uv.y) / surface.VPeriod) * surface.VPeriod;
            return uv;
        }

        /// <summary>
        /// Replaces the 2d curve of <paramref name="edge"/> on its primary or secondary face by the projection of its 3d curve.
        /// With <paramref name="always"/> false only when the 2d curve does not end in the vertices of the edge, and when the
        /// projection does.
        /// </summary>
        private static void Reproject(Edge edge, bool primary, HashSet<Face> changedFaces, double onSurface, bool always)
        {
            Face face = primary ? edge.PrimaryFace : edge.SecondaryFace;
            ICurve2D old = primary ? edge.PrimaryCurve2D : edge.SecondaryCurve2D;
            bool forward = primary ? edge.ForwardOnPrimaryFace : edge.ForwardOnSecondaryFace;
            if (face == null || old == null) return;
            ISurface surface = face.Surface;
            GeoPoint startVertex = edge.Vertex1.Position, endVertex = edge.Vertex2.Position;
            if ((edge.Curve3D.StartPoint | startVertex) > (edge.Curve3D.StartPoint | endVertex)) (startVertex, endVertex) = (endVertex, startVertex);
            if (!forward) (startVertex, endVertex) = (endVertex, startVertex);
            if (!always)
            {
                double off = Math.Max(surface.PointAt(old.StartPoint) | startVertex, surface.PointAt(old.EndPoint) | endVertex);
                if (off <= onSurface || off > 1e5 * onSurface) return;
            }
            ICurve2D projected = surface.GetProjectedCurve(edge.Curve3D, 0.0);
            if (projected == null) return;
            if (!forward) projected.Reverse();
            GeoPoint2D middle = projected.PointAt(0.5);
            GeoPoint2D shifted = Nearest(surface, middle, old.PointAt(0.5));
            if (shifted.x != middle.x || shifted.y != middle.y) projected.Move(shifted.x - middle.x, shifted.y - middle.y);
            if (!always && Math.Max(surface.PointAt(projected.StartPoint) | startVertex, surface.PointAt(projected.EndPoint) | endVertex) > onSurface) return;
            if (primary) edge.PrimaryCurve2D = projected; else edge.SecondaryCurve2D = projected;
            changedFaces.Add(face);
        }
    }
}
