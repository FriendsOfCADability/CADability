using CADability.GeoObject;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CADability
{
    /// <summary>
    /// Finds out whether the parts of an offset (<see cref="ShellExtensions.GetOffsetParts"/>) run into each other where
    /// they are not neighbours. When every edge of a shell gets a fillet, the parts already form a closed shell and
    /// <see cref="ShellExtensions.GetOffset"/> did not trim them, which is about ten times faster than the boolean
    /// operation. But faces which are far apart on the shell can meet in the offset, e.g. the two ends of a ring which is
    /// open on one side, and then the closed shell intersects itself (#683).
    /// </summary>
    internal static class OffsetSelfIntersection
    {
        /// <summary>
        /// True when two of <paramref name="faces"/> which do not share a vertex intersect. The faces are compared by their
        /// triangulations with <paramref name="precision"/>:
        /// <list type="bullet">
        /// <item>Faces which share a vertex (a face and its fillet) are not compared, they touch there.</item>
        /// <item>Faces which share a vertex with a common third face (the offsets of the two faces of an edge with the
        /// fillet between them, the faces around a spherical patch) are reported when their triangulations intersect.
        /// They may come very close without intersecting, e.g. across the fillet of an almost flat edge, so no distance
        /// can be required of them. An intersection shallower than the deviation of the triangulations from the surfaces
        /// may be missed there.</item>
        /// <item>All other faces are reported when their triangulations come closer than twice
        /// <paramref name="precision"/>, which covers the deviation of both triangulations: faces which intersect are
        /// always found, faces which are only close may be reported as well.</item>
        /// </list>
        /// Faces which share a vertex and run into each other further away from it are not found.
        /// </summary>
        public static bool NonNeighboursMeet(IReadOnlyList<Face> faces, double precision)
        {
            if (faces.Count < 3) return false;
            double tolerance = 2.0 * precision;
            Dictionary<Face, int> index = new Dictionary<Face, int>();
            for (int i = 0; i < faces.Count; i++) index[faces[i]] = i;
            // the faces at each vertex, then the neighbours of each face (sharing a vertex)
            Dictionary<Vertex, List<int>> facesAtVertex = new Dictionary<Vertex, List<int>>();
            for (int i = 0; i < faces.Count; i++)
            {
                foreach (Vertex vtx in faces[i].Vertices)
                {
                    if (!facesAtVertex.TryGetValue(vtx, out List<int> list)) facesAtVertex[vtx] = list = new List<int>();
                    if (!list.Contains(i)) list.Add(i);
                }
            }
            HashSet<int>[] neighbours = new HashSet<int>[faces.Count];
            for (int i = 0; i < faces.Count; i++) neighbours[i] = new HashSet<int> { i };
            foreach (List<int> list in facesAtVertex.Values)
            {
                foreach (int i in list) neighbours[i].UnionWith(list);
            }

            BoundingBox[] faceBoxes = new BoundingBox[faces.Count];
            for (int i = 0; i < faces.Count; i++)
            {
                faceBoxes[i] = faces[i].GetExtent(precision);
                faceBoxes[i].Expand(tolerance);
            }
            BVHTree faceTree = new BVHTree(faceBoxes);
            Dictionary<int, (GeoPoint[] points, int[] triangles, BVHTree tree)> meshes = new Dictionary<int, (GeoPoint[], int[], BVHTree)>();
            (GeoPoint[] points, int[] triangles, BVHTree tree) MeshOf(int i)
            {
                if (!meshes.TryGetValue(i, out var mesh))
                {
                    faces[i].GetTriangulation(precision, out GeoPoint[] points, out _, out int[] triangles, out _);
                    BoundingBox[] boxes = new BoundingBox[triangles.Length / 3];
                    for (int t = 0; t < boxes.Length; t++)
                    {
                        boxes[t] = new BoundingBox(points[triangles[3 * t]], points[triangles[3 * t + 1]], points[triangles[3 * t + 2]]);
                        boxes[t].Expand(tolerance);
                    }
                    meshes[i] = mesh = (points, triangles, new BVHTree(boxes));
                }
                return mesh;
            }
            foreach ((int i, int j) in faceTree.SelfOverlappingPairs())
            {
                if (neighbours[i].Contains(j)) continue; // they touch where they share a vertex or an edge
                // faces with a common neighbour may come as close as they like, e.g. across the fillet of an almost flat
                // edge, but must not intersect; all other faces must keep the distance
                double minDistance = neighbours[i].Overlaps(neighbours[j]) ? 0.0 : tolerance;
                var mi = MeshOf(i);
                var mj = MeshOf(j);
                foreach ((int ti, int tj) in mi.tree.Overlapping(mj.tree))
                {
                    if (TrianglesCloserThan(mi.points[mi.triangles[3 * ti]], mi.points[mi.triangles[3 * ti + 1]], mi.points[mi.triangles[3 * ti + 2]],
                        mj.points[mj.triangles[3 * tj]], mj.points[mj.triangles[3 * tj + 1]], mj.points[mj.triangles[3 * tj + 2]], minDistance)) return true;
                }
            }
            return false;
        }

        /// <summary>
        /// True when the triangles (a0, a1, a2) and (b0, b1, b2) intersect or are closer to each other than
        /// <paramref name="tolerance"/> (which may be 0). The distance of two triangles which do not intersect is that between a vertex of
        /// one and the other triangle or between an edge of one and an edge of the other.
        /// </summary>
        internal static bool TrianglesCloserThan(GeoPoint a0, GeoPoint a1, GeoPoint a2, GeoPoint b0, GeoPoint b1, GeoPoint b2, double tolerance)
        {
            GeoPoint[] a = { a0, a1, a2 }, b = { b0, b1, b2 };
            double tol2 = tolerance * tolerance;
            for (int k = 0; k < 3; k++)
            {
                if (SegmentPiercesTriangle(a[k], a[(k + 1) % 3], b0, b1, b2)) return true;
                if (SegmentPiercesTriangle(b[k], b[(k + 1) % 3], a0, a1, a2)) return true;
            }
            for (int k = 0; k < 3; k++)
            {
                if ((ClosestPointOnTriangle(a[k], b0, b1, b2) - a[k]).Length < tolerance) return true;
                if ((ClosestPointOnTriangle(b[k], a0, a1, a2) - b[k]).Length < tolerance) return true;
                for (int l = 0; l < 3; l++)
                {
                    if (SegmentSegmentDistance2(a[k], a[(k + 1) % 3], b[l], b[(l + 1) % 3]) < tol2) return true;
                }
            }
            return false;
        }

        /// <summary>Whether the segment from <paramref name="p"/> to <paramref name="q"/> crosses or touches the triangle (a, b, c).</summary>
        private static bool SegmentPiercesTriangle(GeoPoint p, GeoPoint q, GeoPoint a, GeoPoint b, GeoPoint c)
        {
            GeoVector n = (b - a) ^ (c - a);
            if (n.IsNullVector()) return false; // a degenerate triangle: its edges are tested as segments
            double dp = n * (p - a), dq = n * (q - a);
            if (dp > 0 && dq > 0 || dp < 0 && dq < 0) return false; // both ends on the same side
            if (dp == dq) return false; // the segment lies in the plane: found by the distances of the edges
            GeoPoint x = p + (dp / (dp - dq)) * (q - p);
            // x inside the triangle: on the same side of all three edges
            double s1 = n * ((b - a) ^ (x - a)), s2 = n * ((c - b) ^ (x - b)), s3 = n * ((a - c) ^ (x - c));
            return s1 >= 0 && s2 >= 0 && s3 >= 0 || s1 <= 0 && s2 <= 0 && s3 <= 0;
        }

        /// <summary>The point of the triangle (a, b, c) closest to <paramref name="p"/> (Ericson, Real-Time Collision Detection, 5.1.5).</summary>
        private static GeoPoint ClosestPointOnTriangle(GeoPoint p, GeoPoint a, GeoPoint b, GeoPoint c)
        {
            GeoVector ab = b - a, ac = c - a, ap = p - a;
            double d1 = ab * ap, d2 = ac * ap;
            if (d1 <= 0 && d2 <= 0) return a;
            GeoVector bp = p - b;
            double d3 = ab * bp, d4 = ac * bp;
            if (d3 >= 0 && d4 <= d3) return b;
            double vc = d1 * d4 - d3 * d2;
            if (vc <= 0 && d1 >= 0 && d3 <= 0 && d1 - d3 > 0) return a + (d1 / (d1 - d3)) * ab;
            GeoVector cp = p - c;
            double d5 = ab * cp, d6 = ac * cp;
            if (d6 >= 0 && d5 <= d6) return c;
            double vb = d5 * d2 - d1 * d6;
            if (vb <= 0 && d2 >= 0 && d6 <= 0 && d2 - d6 > 0) return a + (d2 / (d2 - d6)) * ac;
            double va = d3 * d6 - d5 * d4;
            if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0 && (d4 - d3) + (d5 - d6) > 0) return b + ((d4 - d3) / ((d4 - d3) + (d5 - d6))) * (c - b);
            double sum = va + vb + vc;
            if (sum <= 0) // a degenerate triangle: the closest of its vertices
            {
                double da = (p - a).Length, db = (p - b).Length, dc = (p - c).Length;
                return da <= db && da <= dc ? a : db <= dc ? b : c;
            }
            double v = vb / sum, w = vc / sum;
            return a + v * ab + w * ac;
        }

        private static double Clamp01(double x) => x < 0.0 ? 0.0 : x > 1.0 ? 1.0 : x;

        /// <summary>The squared distance of the segments p1-q1 and p2-q2 (Ericson, Real-Time Collision Detection, 5.1.9).</summary>
        private static double SegmentSegmentDistance2(GeoPoint p1, GeoPoint q1, GeoPoint p2, GeoPoint q2)
        {
            GeoVector d1 = q1 - p1, d2 = q2 - p2, r = p1 - p2;
            double a = d1 * d1, e = d2 * d2, f = d2 * r;
            double s, t;
            if (a <= double.Epsilon && e <= double.Epsilon) return r * r;
            if (a <= double.Epsilon)
            {
                s = 0.0;
                t = Clamp01(f / e);
            }
            else
            {
                double c = d1 * r;
                if (e <= double.Epsilon)
                {
                    t = 0.0;
                    s = Clamp01(-c / a);
                }
                else
                {
                    double b = d1 * d2, denom = a * e - b * b;
                    s = denom != 0.0 ? Clamp01((b * f - c * e) / denom) : 0.0;
                    t = (b * s + f) / e;
                    if (t < 0.0)
                    {
                        t = 0.0;
                        s = Clamp01(-c / a);
                    }
                    else if (t > 1.0)
                    {
                        t = 1.0;
                        s = Clamp01((b - c) / a);
                    }
                }
            }
            GeoVector diff = (p1 + s * d1) - (p2 + t * d2);
            return diff * diff;
        }
    }
}
