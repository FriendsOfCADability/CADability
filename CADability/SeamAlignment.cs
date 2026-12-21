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
    /// <para>
    /// Where two faces meet whose surfaces are the same within the precision, but apart, no point lies on both: one of them
    /// takes the surface of the other one first. This is done for parallel planes, for cylinders with the same axis and
    /// radius, for cones with the same axis and opening angle, for tori with the same axis, centre and radii, and for crossing
    /// cylinders of almost the same radius, which the operation intersects like cylinders of the same radius.
    /// </para>
    /// <para>
    /// The same happens without coincident faces, where a face touches a surface of the other shell in a line or a point within
    /// the precision: the operation makes a vertex on one of the two, or between them (the line of a cylinder lying in a
    /// face, the point where two spheres touch). So the vertices which the operation made or merged are looked at as well.
    /// </para>
    /// </summary>
    internal static class SeamAlignment
    {
        /// <summary>
        /// Moves the vertices of <paramref name="shell"/> which are off the surface of one of their faces onto the common point
        /// of these surfaces, and recalculates the curves of their edges. A vertex is only moved when a point on all of its
        /// surfaces exists close to it and when all of its edges can follow (lines, curves which are a line in the parameter
        /// space of one of their surfaces, like the circle of a cylinder standing on a plane, and the ellipses in which a
        /// cylinder is cut by a plane or by a crossing cylinder of the same radius); otherwise it stays where it is. Curves
        /// which do not end in their vertices, or which are off a face that got another surface, are made anew as well.
        /// </summary>
        /// <param name="shell">the shell to repair, typically the result of a boolean operation</param>
        /// <param name="precision">the precision of the operation: surfaces up to this distance were taken as coincident</param>
        /// <param name="coincident">the faces of the operands which were taken as coincident with a face of the other operand,
        /// and those on crossing cylinders which were taken as cylinders of the same radius.
        /// Only vertices on these faces and those of <paramref name="made"/> are looked at: whatever else is imprecise in the
        /// shell (an imported part) was so before</param>
        /// <param name="made">the vertices which the operation made, used for an intersection point or merged with another one</param>
        /// <returns>the number of vertices moved</returns>
        internal static int Align(Shell shell, double precision, IEnumerable<Face> coincident, IEnumerable<Vertex> made = null)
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
            if (made != null)
            {
                foreach (Vertex vertex in made) if (facesOfVertex.ContainsKey(vertex)) candidates.Add(vertex);
            }
            if (candidates.Count == 0) return 0;

            // 0. A vertex where two faces meet whose planes are the same within the precision, but apart, cannot lie on both: a
            // box standing on a cube and reaching over its edge leaves a part of its bottom beside the top of the cube, and no
            // step between them. The smaller face is moved into the plane of the bigger one. The same for two cylinders, see
            // UnifyCylinders, and for two cones or two tori, see Unify.
            HashSet<Face> changedFaces = new HashSet<Face>();
            HashSet<Face> resurfaced = new HashSet<Face>(); // faces on a cylinder, a cone or a torus which got another one
            HashSet<Face> replaned = new HashSet<Face>(); // planar faces which got the plane of a face that is gone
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
                            if (atVertex[i].Surface is CylindricalSurface c1 && atVertex[j].Surface is CylindricalSurface c2)
                            {
                                UnifyCylinders(faces, c1, c2, precision, onSurface, changedFaces, resurfaced);
                                continue;
                            }
                            if (atVertex[i].Surface is ConicalSurface k1 && atVertex[j].Surface is ConicalSurface k2)
                            {
                                Unify(faces, k1, k2, precision, onSurface, changedFaces, resurfaced, Apart, Leads, Adapted);
                                continue;
                            }
                            if (atVertex[i].Surface is ToroidalSurface t1 && atVertex[j].Surface is ToroidalSurface t2)
                            {
                                Unify(faces, t1, t2, precision, onSurface, changedFaces, resurfaced, Apart, Leads, (torus, lead) => torus.AdaptedTo(lead));
                                continue;
                            }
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
                    // The plane which a face was taken as coincident with may be gone at this vertex, while a face which touches
                    // that plane here is left: a box whose bottom is within the precision of the bottom of a bar with a rounded
                    // edge, where the rounding ends in the bottom of the bar. The vertex is on the rounding and on the plane it
                    // is tangent to, but the bottom of the box only meets the rounding far away, or not at all. The face
                    // takes the plane it was taken for, if the vertex can be on all of its surfaces then.
                    if (CommonPoint(kv.Value, kv.Key.Position, onSurface, maxMove, out GeoPoint _)) continue;
                    foreach (Face face in atVertex)
                    {
                        if (!(face.Surface is PlaneSurface own) || changedFaces.Contains(face)) continue;
                        PlaneSurface takenFor = null;
                        foreach ((ISurface surface, BoundingBox extent) in regions)
                        {
                            if (!(surface is PlaneSurface other) || !extent.Contains(kv.Key.Position, maxMove)) continue;
                            if ((own.Normal.Normalized ^ other.Normal.Normalized).Length > 1e-6) continue;
                            double apart = Distance(other, own.PointAt(own.PositionOf(kv.Key.Position)));
                            if (apart <= onSurface || apart > maxMove) continue;
                            List<ISurface> surfaces = new List<ISurface> { other };
                            foreach (Face atSameVertex in atVertex) if (atSameVertex != face) surfaces.Add(atSameVertex.Surface);
                            if (!CommonPoint(surfaces, kv.Key.Position, onSurface, maxMove, out GeoPoint _)) continue;
                            takenFor = other;
                            break;
                        }
                        if (takenFor == null) continue;
                        face.Surface = MovedInto(own, takenFor);
                        changedFaces.Add(face);
                        replaned.Add(face);
                        break;
                    }
                }
                catch (Exception e) when (!(e is OutOfMemoryException)) { }
            }

            // a face which got another surface must be followed by all of its edges, also by those away from the coincident faces
            foreach (KeyValuePair<Vertex, HashSet<Face>> kv in facesOfVertex)
            {
                if (kv.Value.Overlaps(resurfaced) || kv.Value.Overlaps(replaned)) candidates.Add(kv.Key);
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
                    if (CommonPoint(WithPlaneOfCircle(kv.Value, kv.Key.Position, onSurface), kv.Key.Position, onSurface, maxMove, out GeoPoint common)) moved[kv.Key] = common;
                }
                catch (Exception e) when (!(e is OutOfMemoryException)) { } // a surface that cannot be evaluated there: leave the vertex
            }

            LevelCirclesOfCones(edges, candidates, moved, onSurface, maxMove);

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
                    if (edge.Curve3D == null)
                    {   // a pole has no curve that could not follow, but its vertex must stay the pole of the surface
                        if (moved.TryGetValue(edge.Vertex1, out GeoPoint movedPole) && !IsPoleAt(edge, movedPole, onSurface))
                        {
                            pinned = true;
                            moved.Remove(edge.Vertex1);
                        }
                        continue;
                    }
                    bool vertexMoved = moved.ContainsKey(edge.Vertex1) || moved.ContainsKey(edge.Vertex2);
                    // an edge of a face which got another cylinder may be off it between its vertices, even when they stay
                    bool onResurfaced = resurfaced.Contains(edge.PrimaryFace) || (edge.SecondaryFace != null && resurfaced.Contains(edge.SecondaryFace));
                    if (!vertexMoved && !onResurfaced && !candidates.Contains(edge.Vertex1) && !candidates.Contains(edge.Vertex2)) continue;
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
                            {
                                // a curve which does not end in its vertices: a vertex has been merged with another one, or the edge comes
                                // from the other one of two coincident faces (the circles of a cone on a cone with the same axis)
                                double off = Math.Max(edge.Curve3D.StartPoint | start, edge.Curve3D.EndPoint | end);
                                needed = off > onSurface && off <= maxMove;
                                if (!needed && onResurfaced) needed = !IsOnSurfaces(edge, edge.Curve3D, null, onSurface);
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
        /// Gives each of the <paramref name="shells"/> vertices of its own. Two shells of a result which touch in a point within
        /// the precision (a cavity touching the hull from inside) share the vertex there, which can only lie on the surfaces of
        /// one of them.
        /// </summary>
        /// <param name="shells">the shells of the result</param>
        /// <param name="made">the vertices made by the operation, the new ones are added</param>
        internal static void SeparateSharedVertices(IEnumerable<Shell> shells, HashSet<Vertex> made)
        {
            Dictionary<Vertex, Shell> owner = new Dictionary<Vertex, Shell>();
            foreach (Shell shell in shells)
            {
                Dictionary<Vertex, Vertex> ownVertex = new Dictionary<Vertex, Vertex>();
                foreach (Face face in shell.Faces)
                {
                    foreach (Edge edge in face.AllEdges)
                    {
                        foreach (Vertex vertex in new[] { edge.Vertex1, edge.Vertex2 })
                        {
                            if (vertex == null) continue;
                            if (!owner.TryGetValue(vertex, out Shell ownedBy)) owner[vertex] = shell;
                            else if (ownedBy != shell)
                            {
                                if (!ownVertex.TryGetValue(vertex, out Vertex replacement))
                                {
                                    ownVertex[vertex] = replacement = new Vertex(vertex.Position);
                                    owner[replacement] = shell;
                                    made.Add(replacement);
                                }
                                edge.ReplaceVertex(vertex, replacement);
                            }
                        }
                    }
                }
            }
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

        /// <summary>
        /// Two cylindrical faces meet at a vertex which cannot lie on both of them, because the boolean operation has taken their
        /// cylinders as the same one (the same axis and radius within <paramref name="precision"/>), or as crossing cylinders of the
        /// same radius, whose intersection curves are ellipses that meet where the cylinders touch
        /// (<see cref="CylindricalSurface.CrossingWithSameRadius"/>). The edges of the result are those of one of the two
        /// cylinders, or lie on neither. Here the cylinders are made what they were taken for: the faces on the cylinder with the
        /// smaller extent get the cylinder of the other one, or, when the axes cross, its radius. All faces of the shell on that
        /// cylinder follow, so that they still have a common surface. The parameter system of each face stays as it is.
        /// </summary>
        /// <param name="faces">the faces of the shell</param>
        /// <param name="c1">the cylinder of one face at the vertex</param>
        /// <param name="c2">the cylinder of another face at the vertex</param>
        /// <param name="precision">the precision of the operation</param>
        /// <param name="onSurface">closer than this is the same</param>
        /// <param name="settled">the faces which must not change any more: those which got another surface, and those which gave theirs</param>
        /// <param name="resurfaced">the faces which got another cylinder are added here</param>
        private static void UnifyCylinders(Face[] faces, CylindricalSurface c1, CylindricalSurface c2, double precision, double onSurface,
            HashSet<Face> settled, HashSet<Face> resurfaced)
        {
            if (!c1.IsRealCylinder || !c2.IsRealCylinder) return;
            if (Math.Abs(c1.RadiusX - c2.RadiusX) >= precision) return;
            bool sameAxis = Precision.SameDirection(c1.ZAxis, c2.ZAxis, false);
            if (sameAxis)
            {
                double apart = Geometry.DistPL(c2.Location, c1.Location, c1.ZAxis);
                if (apart >= precision) return;
                if (apart <= onSurface && Math.Abs(c1.RadiusX - c2.RadiusX) <= onSurface) return; // nothing to do
            }
            else if (!AreCrossingCylindersOfAlmostTheSameRadius(c1, c2, precision) || Math.Abs(c1.RadiusX - c2.RadiusX) <= onSurface) return;
            List<Face> on1 = OnSameCylinder(faces, c1, onSurface), on2 = OnSameCylinder(faces, c2, onSurface);
            bool settled1 = settled.Overlaps(on1), settled2 = settled.Overlaps(on2);
            if (settled1 && settled2) return;
            bool firstFollows = settled2 || (!settled1 && Leads(c2, on2, c1, on1));
            List<Face> follow = firstFollows ? on1 : on2;
            CylindricalSurface lead = firstFollows ? c2 : c1;
            foreach (Face face in follow)
            {   // an interpolated curve refers to the surfaces it was made of
                foreach (Edge edge in face.AllEdges) if (edge.Curve3D is InterpolatedDualSurfaceCurve) return;
            }
            foreach (Face face in follow)
            {
                face.Surface = Adapted((CylindricalSurface)face.Surface, lead, sameAxis);
                resurfaced.Add(face);
            }
            settled.UnionWith(on1);
            settled.UnionWith(on2);
        }

        /// <summary>
        /// The same as <see cref="UnifyCylinders"/> for two cones or two tori which the boolean operation has taken as the same
        /// surface: cones with the same axis and opening angle, tori with the same axis, centre and radii, less than
        /// <paramref name="precision"/> apart. Such surfaces do not meet, so a face on one of them cannot be connected to a face on
        /// the other one by an edge on both: a conical plug in a conical hole which is longer than the hole keeps its own
        /// cone outside of the hole and gets the cone of the hole inside, and a ring lying in a groove keeps its upper half
        /// and gets the groove as its lower half. The faces on the surface with the smaller extent get the other surface, in their
        /// own parameter system.
        /// </summary>
        /// <param name="faces">the faces of the shell</param>
        /// <param name="s1">the surface of one face at the vertex</param>
        /// <param name="s2">the surface of another face at the vertex</param>
        /// <param name="precision">the precision of the operation</param>
        /// <param name="onSurface">closer than this is the same</param>
        /// <param name="settled">the faces which must not change any more: those which got another surface, and those which gave theirs</param>
        /// <param name="resurfaced">the faces which got another surface are added here</param>
        /// <param name="apart">an upper bound for the distance of two such surfaces, infinite when they are not of the same kind</param>
        /// <param name="leads">which of two surfaces with faces of the same extent the other one follows</param>
        /// <param name="adapted">the second surface in the parameter system of the first one</param>
        private static void Unify<T>(Face[] faces, T s1, T s2, double precision, double onSurface, HashSet<Face> settled, HashSet<Face> resurfaced,
            Func<T, T, double> apart, Func<T, T, bool> leads, Func<T, T, T> adapted) where T : class, ISurface
        {
            double distance = apart(s1, s2);
            if (distance >= precision || distance <= onSurface) return; // not the same, or nothing to do
            List<Face> on1 = new List<Face>(), on2 = new List<Face>();
            foreach (Face face in faces)
            {
                if (!(face.Surface is T surface)) continue;
                if (apart(surface, s1) <= onSurface) on1.Add(face);
                else if (apart(surface, s2) <= onSurface) on2.Add(face);
            }
            bool settled1 = settled.Overlaps(on1), settled2 = settled.Overlaps(on2);
            if (settled1 && settled2) return;
            bool firstFollows;
            if (settled1 || settled2) firstFollows = settled2;
            else
            {   // the surface whose faces have the greater extent leads; faces of the same extent must not leave it to their order
                double size1 = Extent(on1).Size, size2 = Extent(on2).Size;
                if (Math.Abs(size1 - size2) > 1e-6 * (size1 + size2)) firstFollows = size2 > size1;
                else firstFollows = leads(s2, s1);
            }
            List<Face> follow = firstFollows ? on1 : on2;
            T lead = firstFollows ? s2 : s1;
            foreach (Face face in follow)
            {   // an interpolated curve refers to the surfaces it was made of
                foreach (Edge edge in face.AllEdges) if (edge.Curve3D is InterpolatedDualSurfaceCurve) return;
            }
            foreach (Face face in follow)
            {
                face.Surface = adapted((T)face.Surface, lead);
                resurfaced.Add(face);
            }
            settled.UnionWith(on1);
            settled.UnionWith(on2);
        }

        /// <summary>Half of the opening angle of a cone with circular cross sections, NaN for another one.</summary>
        private static double SemiAngle(ConicalSurface cone)
        {
            double x = cone.XAxis.Length, y = cone.YAxis.Length, z = cone.ZAxis.Length;
            if (Math.Abs(x - y) > 1e-10 * (x + y) || Math.Abs(cone.XAxis * cone.YAxis) > 1e-10 * x * y) return double.NaN;
            if ((cone.PointAt(GeoPoint2D.Origin) | cone.Location) > 1e-10 * z) return double.NaN; // the v parameter does not start at the apex
            return Math.Atan2(x, z);
        }

        /// <summary>
        /// An upper bound for the distance of two cones with parallel axes and the same opening angle, infinite for other
        /// cones. The axes may be opposite: a cone is a double cone, the v parameter is negative on the half behind the apex
        /// (<see cref="Make3D.MakeCone"/> makes such faces), so the same faces lie on a cone with either direction of the axis.
        /// </summary>
        private static double Apart(ConicalSurface first, ConicalSurface second)
        {
            double angle1 = SemiAngle(first), angle2 = SemiAngle(second);
            if (double.IsNaN(angle1) || double.IsNaN(angle2) || Math.Abs(angle1 - angle2) > 1e-9) return double.PositiveInfinity;
            if (!Precision.SameDirection(first.ZAxis, second.ZAxis, false)) return double.PositiveInfinity;
            GeoVector axis = first.ZAxis.Normalized;
            GeoVector apexes = second.Location - first.Location;
            double along = apexes * axis;
            return Math.Abs(along) * Math.Sin(angle1) + (apexes - along * axis).Length * Math.Cos(angle1);
        }

        /// <summary>Of two cones which are the same but for the position of the apex the one whose apex comes first leads.</summary>
        private static bool Leads(ConicalSurface first, ConicalSurface second) => ComesFirst(first.Location, second.Location);

        /// <summary>
        /// The cone <paramref name="lead"/> in the parameter system of <paramref name="cone"/>, so that the 2d curves of a face on
        /// it stay valid, but for the v parameter, which starts at the apex of <paramref name="lead"/>.
        /// </summary>
        private static ConicalSurface Adapted(ConicalSurface cone, ConicalSurface lead)
        {
            GeoVector axis = lead.ZAxis.Normalized;
            if (axis * cone.ZAxis < 0) axis = -axis;
            GeoVector x = (cone.XAxis - (cone.XAxis * axis) * axis).Normalized;
            GeoVector y = cone.YAxis - (cone.YAxis * axis) * axis;
            y = (y - (y * x) * x).Normalized;
            double angle = SemiAngle(lead);
            double scale = cone.ZAxis.Length / Math.Cos(SemiAngle(cone)); // 1 unless the cone has been scaled
            return new ConicalSurface(lead.Location, scale * x, scale * y, scale * axis, angle);
        }

        /// <summary>An upper bound for the distance of two tori with the same axis, infinite for other tori.</summary>
        private static double Apart(ToroidalSurface first, ToroidalSurface second)
        {
            foreach (ToroidalSurface torus in new[] { first, second })
            {
                double x = torus.XAxis.Length, y = torus.YAxis.Length, z = torus.ZAxis.Length;
                if (Math.Abs(x - y) > 1e-10 * (x + y) || Math.Abs(x - z) > 1e-10 * (x + z)) return double.PositiveInfinity;
            }
            if (!Precision.SameDirection(first.ZAxis, second.ZAxis, false)) return double.PositiveInfinity;
            return (first.Location | second.Location) + Math.Abs(first.MajorRadius - second.MajorRadius) + Math.Abs(first.MinorRadius - second.MinorRadius);
        }

        /// <summary>Of two tori the one with the thicker tube leads, then the bigger one, then the one whose centre comes first.</summary>
        private static bool Leads(ToroidalSurface first, ToroidalSurface second)
        {
            if (first.MinorRadius != second.MinorRadius) return first.MinorRadius > second.MinorRadius;
            if (first.MajorRadius != second.MajorRadius) return first.MajorRadius > second.MajorRadius;
            return ComesFirst(first.Location, second.Location);
        }

        private static bool ComesFirst(GeoPoint first, GeoPoint second)
        {
            if (first.x != second.x) return first.x < second.x;
            if (first.y != second.y) return first.y < second.y;
            return first.z < second.z;
        }

        /// <summary>
        /// Whether the two surfaces are cylinders whose axes cross and whose radii differ, but by less than <paramref name="precision"/>:
        /// <see cref="CylindricalSurface.CrossingWithSameRadius"/> gives the intersection curves of cylinders of the same radius
        /// for them, which do not lie on both.
        /// </summary>
        internal static bool AreCrossingCylindersOfAlmostTheSameRadius(ISurface surface1, ISurface surface2, double precision)
        {
            if (!(surface1 is CylindricalSurface c1) || !(surface2 is CylindricalSurface c2)) return false;
            if (!c1.IsRealCylinder || !c2.IsRealCylinder) return false;
            double difference = Math.Abs(c1.RadiusX - c2.RadiusX);
            if (difference == 0.0 || difference >= Math.Max(precision, Precision.eps)) return false;
            if (Precision.SameDirection(c1.ZAxis, c2.ZAxis, false)) return false;
            return Geometry.DistLL(c1.Location, c1.ZAxis, c2.Location, c2.ZAxis, out double _, out double _) < Precision.eps;
        }

        /// <summary>The faces whose surface is the cylinder <paramref name="cylinder"/>, in whichever parameter system.</summary>
        private static List<Face> OnSameCylinder(Face[] faces, CylindricalSurface cylinder, double onSurface)
        {
            List<Face> res = new List<Face>();
            foreach (Face face in faces)
            {
                if (face.Surface is CylindricalSurface other && other.IsRealCylinder && Math.Abs(other.RadiusX - cylinder.RadiusX) <= onSurface &&
                    Precision.SameDirection(other.ZAxis, cylinder.ZAxis, false) && Geometry.DistPL(other.Location, cylinder.Location, cylinder.ZAxis) <= onSurface) res.Add(face);
            }
            return res;
        }

        /// <summary>
        /// Which of two cylinders the other one follows: the one whose faces have the greater extent. Faces of the same extent
        /// (two halves of a cylinder) must not leave it to the order of the faces, which is arbitrary: the wider cylinder leads
        /// then, and of two cylinders of the same radius the one whose axis comes first.
        /// </summary>
        private static bool Leads(CylindricalSurface first, List<Face> onFirst, CylindricalSurface second, List<Face> onSecond)
        {
            double size1 = Extent(onFirst).Size, size2 = Extent(onSecond).Size;
            if (Math.Abs(size1 - size2) > 1e-6 * (size1 + size2)) return size1 > size2;
            if (first.RadiusX != second.RadiusX) return first.RadiusX > second.RadiusX;
            GeoPoint foot1 = Geometry.DropPL(GeoPoint.Origin, first.Location, first.ZAxis), foot2 = Geometry.DropPL(GeoPoint.Origin, second.Location, second.ZAxis);
            if (foot1.x != foot2.x) return foot1.x < foot2.x;
            if (foot1.y != foot2.y) return foot1.y < foot2.y;
            return foot1.z < foot2.z;
        }

        private static BoundingBox Extent(List<Face> faces)
        {
            BoundingBox res = BoundingBox.Empty;
            foreach (Face face in faces) res.MinMax(face.GetExtent(0.0));
            return res;
        }

        /// <summary>
        /// The cylinder <paramref name="cylinder"/> with the radius of <paramref name="lead"/>, and with <paramref name="sameAxis"/>
        /// also with its axis, in the parameter system of <paramref name="cylinder"/>, so that the 2d curves of a face on it stay valid.
        /// </summary>
        private static CylindricalSurface Adapted(CylindricalSurface cylinder, CylindricalSurface lead, bool sameAxis)
        {
            GeoPoint location = cylinder.Location;
            GeoVector axis = cylinder.ZAxis.Normalized;
            if (sameAxis)
            {
                axis = lead.ZAxis.Normalized;
                if (axis * cylinder.ZAxis < 0) axis = -axis;
                location = Geometry.DropPL(cylinder.Location, lead.Location, lead.ZAxis);
            }
            GeoVector x = cylinder.XAxis - (cylinder.XAxis * axis) * axis;
            GeoVector y = cylinder.YAxis - (cylinder.YAxis * axis) * axis;
            y = y - (y * x.Normalized) * x.Normalized;
            double radius = lead.RadiusX;
            return new CylindricalSurface(location, radius * x.Normalized, radius * y.Normalized, cylinder.ZAxis.Length * axis);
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
            List<ISurface> surfaces = new List<ISurface>();
            foreach (Face face in faces) surfaces.Add(face.Surface);
            return CommonPoint(surfaces, from, onSurface, maxMove, out common);
        }

        /// <summary>
        /// The surfaces of <paramref name="faces"/>, which meet at a vertex at <paramref name="position"/>. When these are all
        /// the same cone (parts of a conical face, or faces which got the cone of another face), the closest point of the cone is
        /// not where the vertex belongs: it is at another height, and by a different amount for each vertex of a circle of the
        /// cone, which would be no circle any more. The plane perpendicular to the axis through the vertex is added then, so
        /// that the vertex stays at its height.
        /// </summary>
        private static List<ISurface> WithPlaneOfCircle(IEnumerable<Face> faces, GeoPoint position, double onSurface)
        {
            List<ISurface> surfaces = new List<ISurface>();
            foreach (Face face in faces) surfaces.Add(face.Surface);
            if (!(surfaces[0] is ConicalSurface cone)) return surfaces;
            for (int i = 1; i < surfaces.Count; i++)
            {
                if (!(surfaces[i] is ConicalSurface other) || !(Apart(cone, other) <= onSurface)) return surfaces;
            }
            if (double.IsNaN(SemiAngle(cone))) return surfaces;
            surfaces.Add(new PlaneSurface(new Plane(position, cone.ZAxis)));
            return surfaces;
        }

        /// <summary>
        /// The vertices of a circle between two faces on the same cone must be at the same height of the cone, or the edges
        /// between them are no circles. Where the operation has taken two cones as the same one, they are not: it has made
        /// some of them at the foot of a point of one cone on the other one, which is at another height, others between the
        /// cones, and the rest come from the circle of the other cone. All vertices of such a circle are moved to the height
        /// of the one closest to the apex.
        /// </summary>
        private static void LevelCirclesOfCones(HashSet<Edge> edges, HashSet<Vertex> candidates, Dictionary<Vertex, GeoPoint> moved, double onSurface, double maxMove)
        {
            // the circles, and the vertices connected by them
            Dictionary<Vertex, List<Vertex>> connected = new Dictionary<Vertex, List<Vertex>>();
            Dictionary<Vertex, ConicalSurface> coneOf = new Dictionary<Vertex, ConicalSurface>();
            Dictionary<Vertex, HashSet<Face>> facesOf = new Dictionary<Vertex, HashSet<Face>>();
            foreach (Edge edge in edges)
            {
                if (edge.Vertex1 == null || edge.Vertex2 == null || !(edge.Curve3D is Ellipse) || edge.SecondaryFace == null || edge.SecondaryFace == edge.PrimaryFace) continue;
                if (!candidates.Contains(edge.Vertex1) && !candidates.Contains(edge.Vertex2)) continue;
                if (!(edge.PrimaryFace.Surface is ConicalSurface first) || !(edge.SecondaryFace.Surface is ConicalSurface second)) continue;
                if (!(Apart(first, second) <= onSurface)) continue;
                foreach ((Vertex vertex, Vertex other) in new[] { (edge.Vertex1, edge.Vertex2), (edge.Vertex2, edge.Vertex1) })
                {
                    if (!connected.TryGetValue(vertex, out List<Vertex> others)) connected[vertex] = others = new List<Vertex>();
                    others.Add(other);
                    coneOf[vertex] = first;
                }
            }
            if (connected.Count == 0) return;
            foreach (Edge edge in edges)
            {
                foreach (Vertex vertex in new[] { edge.Vertex1, edge.Vertex2 })
                {
                    if (vertex == null || !connected.ContainsKey(vertex)) continue;
                    if (!facesOf.TryGetValue(vertex, out HashSet<Face> faces)) facesOf[vertex] = faces = new HashSet<Face>();
                    faces.Add(edge.PrimaryFace);
                    if (edge.SecondaryFace != null) faces.Add(edge.SecondaryFace);
                }
            }
            HashSet<Vertex> done = new HashSet<Vertex>();
            foreach (Vertex seed in connected.Keys)
            {
                if (!done.Add(seed)) continue;
                List<Vertex> circle = new List<Vertex> { seed };
                for (int i = 0; i < circle.Count; i++)
                {
                    foreach (Vertex next in connected[circle[i]]) if (done.Add(next)) circle.Add(next);
                }
                ConicalSurface cone = coneOf[seed];
                GeoVector axis = cone.ZAxis.Normalized;
                if ((seed.Position - cone.Location) * axis < 0) axis = -axis; // the circle is on the other half of the double cone
                double lowest = double.MaxValue, highest = double.MinValue;
                foreach (Vertex vertex in circle)
                {
                    double height = ((moved.TryGetValue(vertex, out GeoPoint target) ? target : vertex.Position) - cone.Location) * axis;
                    lowest = Math.Min(lowest, height);
                    highest = Math.Max(highest, height);
                }
                if (highest - lowest <= onSurface) continue;
                PlaneSurface level = new PlaneSurface(new Plane(cone.Location + lowest * axis, axis));
                foreach (Vertex vertex in circle)
                {
                    GeoPoint from = moved.TryGetValue(vertex, out GeoPoint target) ? target : vertex.Position;
                    if ((from - cone.Location) * axis - lowest <= onSurface) continue;
                    try
                    {
                        List<ISurface> surfaces = new List<ISurface> { level };
                        foreach (Face face in facesOf[vertex]) surfaces.Add(face.Surface);
                        if (CommonPoint(surfaces, from, onSurface, maxMove, out GeoPoint levelled) && (levelled | vertex.Position) <= maxMove) moved[vertex] = levelled;
                    }
                    catch (Exception e) when (!(e is OutOfMemoryException)) { }
                }
            }
        }

        /// <summary>The same for surfaces.</summary>
        private static bool CommonPoint(List<ISurface> surfaces, GeoPoint from, double onSurface, double maxMove, out GeoPoint common)
        {
            common = from;
            GeoVector[] basis = new GeoVector[3]; // orthonormal, spans the normals used so far
            GeoVector[] normals = new GeoVector[3];
            double[] distances = new double[3];
            for (int iteration = 0; iteration < 20; iteration++)
            {
                int n = 0;
                double maxDistance = 0.0;
                foreach (ISurface surface in surfaces)
                {
                    GeoPoint2D uv = surface.PositionOf(common);
                    GeoVector offset = common - surface.PointAt(uv);
                    maxDistance = Math.Max(maxDistance, offset.Length);
                    GeoVector normal = surface.GetNormal(uv);
                    if (normal.IsNullVector() || normal.Length < 1e-9 || AtPole(surface, ref uv, uv))
                    {   // a pole: the surface has a normal there all the same, the direction to the point
                        if (offset.Length < 1e-3 * onSurface) continue; // the pole itself: no condition
                        normal = offset;
                    }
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
        /// or a cone in a plane perpendicular to the axis), and an ellipse on a cylinder from the plane it lies in
        /// (<see cref="PlaneSection"/>). Returns null when there is no such curve on both surfaces.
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
                // at a pole the other parameter is arbitrary: the one of the other end, or of the old curve
                bool poleAtStart = AtPole(surface, ref uvStart, c2d.StartPoint), poleAtEnd = AtPole(surface, ref uvEnd, c2d.EndPoint);
                if (poleAtStart && !poleAtEnd) uvStart = AlongPole(surface, uvStart, uvEnd);
                if (poleAtEnd && !poleAtStart) uvEnd = AlongPole(surface, uvEnd, uvStart);
                if ((uvStart | uvEnd) < 1e-12) continue;
                ICurve curve = surface.Make3dCurve(new Line2D(uvStart, uvEnd));
                if (curve == null) continue;
                if ((curve.StartPoint | start) > onSurface || (curve.EndPoint | end) > onSurface) continue;
                if ((curve.PointAt(0.5) | old.PointAt(0.5)) > (old.PointAt(0.5) | old.StartPoint) * 0.5 + 100 * onSurface) continue; // another curve altogether
                if (IsOnSurfaces(edge, curve, old, onSurface)) return curve;
            }
            if (old is Ellipse && edge.SecondaryFace != null && edge.SecondaryFace != edge.PrimaryFace)
            {   // the ellipse in which a plane cuts a cylinder
                ICurve curve = PlaneSection(edge.PrimaryFace, edge.SecondaryFace, old, start, end) ?? PlaneSection(edge.SecondaryFace, edge.PrimaryFace, old, start, end);
                if (curve == null) return null;
                if ((curve.StartPoint | start) > onSurface || (curve.EndPoint | end) > onSurface) return null;
                if ((curve.PointAt(0.5) | old.PointAt(0.5)) > (old.PointAt(0.5) | old.StartPoint) * 0.5 + 100 * onSurface) return null; // another curve altogether
                if (IsOnSurfaces(edge, curve, old, onSurface)) return curve;
            }
            return null;
        }

        /// <summary>
        /// The arc from <paramref name="start"/> to <paramref name="end"/> of the ellipse in which the cylinder of
        /// <paramref name="onCylinder"/> is cut by the surface of <paramref name="other"/>: a plane, or a cylinder of the same radius
        /// whose axis crosses the axis of the first one. Two such cylinders meet in the two planes through both points where they
        /// touch which halve the angles between the axes; the one closer to <paramref name="old"/> is taken. Returns null for
        /// other surfaces.
        /// </summary>
        private static ICurve PlaneSection(Face onCylinder, Face other, ICurve old, GeoPoint start, GeoPoint end)
        {
            if (!(onCylinder.Surface is CylindricalSurface cylinder) || !cylinder.IsRealCylinder) return null;
            GeoPoint middle = old.PointAt(0.5);
            PlaneSurface plane = other.Surface as PlaneSurface;
            if (plane == null && other.Surface is CylindricalSurface crossing && crossing.IsRealCylinder)
            {
                if (Math.Abs(crossing.RadiusX - cylinder.RadiusX) > 1e-10 * cylinder.RadiusX) return null;
                if (Precision.SameDirection(cylinder.ZAxis, crossing.ZAxis, false)) return null;
                if (Geometry.DistLL(cylinder.Location, cylinder.ZAxis, crossing.Location, crossing.ZAxis, out double onAxis, out double _) >= Precision.eps) return null;
                GeoPoint centre = cylinder.Location + onAxis * cylinder.ZAxis;
                GeoVector axis1 = cylinder.ZAxis.Normalized, axis2 = crossing.ZAxis.Normalized;
                GeoVector touching = axis1 ^ axis2; // from the centre to a point where the cylinders touch
                Plane first = new Plane(centre, touching, axis1 + axis2), second = new Plane(centre, touching, axis1 - axis2);
                plane = new PlaneSurface(Math.Abs(first.Distance(middle)) < Math.Abs(second.Distance(middle)) ? first : second);
            }
            if (plane == null) return null;
            BoundingRect domain = onCylinder.Domain;
            return Surfaces.Intersect(plane, BoundingRect.EmptyBoundingRect, cylinder, domain, new List<GeoPoint> { start, middle, end });
        }

        /// <summary>Whether <paramref name="curve"/> lies on the surfaces of both faces of the edge (or at least as close as <paramref name="old"/>, if given).</summary>
        private static bool IsOnSurfaces(Edge edge, ICurve curve, ICurve old, double onSurface)
        {
            foreach (Face face in new[] { edge.PrimaryFace, edge.SecondaryFace })
            {
                if (face == null) continue;
                for (int i = 1; i < 4; i++)
                {
                    double d = Distance(face.Surface, curve.PointAt(i / 4.0));
                    if (d > onSurface && (old == null || d > Distance(face.Surface, old.PointAt(i / 4.0)))) return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Whether <paramref name="uv"/> is at a pole of the surface, where the other parameter does not matter: it is taken from
        /// <paramref name="reference"/> then.
        /// </summary>
        private static bool AtPole(ISurface surface, ref GeoPoint2D uv, GeoPoint2D reference)
        {
            foreach (double v in surface.GetVSingularities())
            {
                if (Math.Abs(uv.y - v) < 1e-9) { uv = new GeoPoint2D(reference.x, v); return true; }
            }
            foreach (double u in surface.GetUSingularities())
            {
                if (Math.Abs(uv.x - u) < 1e-9) { uv = new GeoPoint2D(u, reference.y); return true; }
            }
            return false;
        }

        /// <summary><paramref name="pole"/> with the free parameter of <paramref name="other"/>, the other end of a curve.</summary>
        private static GeoPoint2D AlongPole(ISurface surface, GeoPoint2D pole, GeoPoint2D other)
        {
            foreach (double v in surface.GetVSingularities())
            {
                if (Math.Abs(pole.y - v) < 1e-9) return new GeoPoint2D(other.x, pole.y);
            }
            return new GeoPoint2D(pole.x, other.y);
        }

        /// <summary>Whether the pole which the edge <paramref name="pole"/> stands for is at <paramref name="position"/>.</summary>
        private static bool IsPoleAt(Edge pole, GeoPoint position, double onSurface)
        {
            try
            {
                if (pole.PrimaryFace != null && pole.PrimaryCurve2D != null &&
                    (pole.PrimaryFace.Surface.PointAt(pole.PrimaryCurve2D.StartPoint) | position) > onSurface) return false;
                if (pole.SecondaryFace != null && pole.SecondaryCurve2D != null &&
                    (pole.SecondaryFace.Surface.PointAt(pole.SecondaryCurve2D.StartPoint) | position) > onSurface) return false;
                return true;
            }
            catch (Exception e) when (!(e is OutOfMemoryException)) { return false; }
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
            if (projected is Line2D && edge.Curve3D is Line &&
                Math.Max(surface.PointAt(projected.StartPoint) | startVertex, surface.PointAt(projected.EndPoint) | endVertex) > onSurface)
            {
                // A line which is almost a line of the surface: a line of a cylinder one end of which has been moved along the
                // cylinder to the face it touches there. The projection takes it for the line of the cylinder, which does not
                // end in the vertices. The line between the vertices in the parameter space is as close to the 3d line as the
                // surface is, if the surface is flat along the line.
                GeoPoint2D uvStart = Nearest(surface, surface.PositionOf(startVertex), projected.StartPoint);
                GeoPoint2D uvEnd = Nearest(surface, surface.PositionOf(endVertex), projected.EndPoint);
                Line2D between = new Line2D(uvStart, uvEnd);
                bool follows = (uvStart | uvEnd) > 1e-12;
                bool sameDirection = (edge.Curve3D.StartPoint | startVertex) <= (edge.Curve3D.StartPoint | endVertex);
                for (int i = 0; follows && i <= 4; i++)
                {
                    double pos = i / 4.0;
                    GeoPoint on3d = edge.Curve3D.PointAt(sameDirection ? pos : 1.0 - pos);
                    if ((surface.PointAt(between.PointAt(pos)) | on3d) > onSurface) follows = false;
                }
                if (follows) projected = between;
            }
            if (!always && Math.Max(surface.PointAt(projected.StartPoint) | startVertex, surface.PointAt(projected.EndPoint) | endVertex) > onSurface) return;
            if (primary) edge.PrimaryCurve2D = projected; else edge.SecondaryCurve2D = projected;
            changedFaces.Add(face);
        }
    }
}
