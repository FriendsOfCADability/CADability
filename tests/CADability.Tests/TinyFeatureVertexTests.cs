using CADability.GeoObject;
using CADability.Shapes;
using System;
using System.Linq;

namespace CADability.Tests
{
    /// <summary>
    /// A solid with a feature which is tiny compared to its size: a box of 10000 with a pocket of 0.0001, the result of
    /// <see cref="BooleanSizeRatioTests.TinyBoxOnABigBox"/>. Whatever is done with such a solid afterwards, the pocket must keep
    /// its eight vertices. Several places of the kernel merged vertices by a distance which only depended on the size of the
    /// whole (1e-6 or 1e-8 of the extent): all vertices of the pocket are closer together than that, so its edges ended up with
    /// a single vertex, or the pocket was lost.
    /// <list type="bullet">
    /// <item><see cref="Make3D.SewFaces"/> merged within 1e-6 of the extent of all faces, also the faces of two solids far apart</item>
    /// <item>a boolean operation took 1e-6 of the size of its operands as the distance of identical points: a second operation
    /// on the solid with the pocket merged the vertices of the pocket, or dropped the pocket</item>
    /// <item><see cref="Shell.ConnectFaces"/> merged within the precision it was called with, which is by the size of the shell
    /// when a periodic face is split</item>
    /// <item><c>Edge.RecalcVertices</c>, used by <see cref="Make3D.MakeRevolution"/>, merged within 1e-8 of the extent</item>
    /// </list>
    /// They now merge only vertices closer than half the shortest edge, as <see cref="Shell.RecalcVertices"/> does.
    /// </summary>
    [TestClass]
    public class TinyFeatureVertexTests
    {
        private static Solid Box(double x, double y, double z, double dx, double dy, double dz)
            => Make3D.MakeBox(new GeoPoint(x, y, z), dx * GeoVector.XAxis, dy * GeoVector.YAxis, dz * GeoVector.ZAxis);

        /// <summary>A cube of <paramref name="size"/> with a pocket of <paramref name="tiny"/> in the middle of its top face, half as deep.</summary>
        private static Solid WithPocket(double size, double tiny)
        {
            Solid[] res = Solid.Subtract(Box(0, 0, 0, size, size, size), Box(size / 2 - tiny / 2, size / 2 - tiny / 2, size - tiny / 2, tiny, tiny, tiny));
            Assert.AreEqual(1, res.Length);
            AssertShell(res[0].Shells[0], 11, 16, tiny / 2, "the solid with the pocket");
            return res[0];
        }

        /// <summary>Independent copies of the faces: nothing connects them but the positions of their vertices.</summary>
        private static Face[] IndependentFaces(Shell shell) => shell.Faces.Select(f => (Face)f.Clone()).ToArray();

        private static void AssertShell(Shell shell, int faces, int vertices, double shortestEdge, string what)
        {
            Assert.AreEqual(faces, shell.Faces.Length, what + ": faces");
            Assert.AreEqual(vertices, shell.Vertices.Length, what + ": vertices");
            foreach (Edge edge in shell.Edges) Assert.AreNotSame(edge.Vertex1, edge.Vertex2, what + ": an edge from a vertex to the same vertex");
            Assert.AreEqual(0, shell.OpenEdges.Length, what + ": open edges");
            Assert.IsTrue(shell.CheckConsistency(), what + ": the shell is not consistent");
            // the feature is really there: the shortest edge is an edge of the feature
            Assert.AreEqual(shortestEdge, shell.Edges.Min(e => e.Vertex1.Position | e.Vertex2.Position), shortestEdge * 1e-3, what + ": shortest edge");
        }

        [TestMethod]
        [DataRow(10000.0, 0.0001)]
        [DataRow(100000.0, 0.00001)]
        public void SewFaces_keeps_the_vertices_of_a_tiny_feature(double size, double tiny)
        {
            Shell[] sewn = Make3D.SewFaces(IndependentFaces(WithPocket(size, tiny).Shells[0]));
            Assert.AreEqual(1, sewn.Length, "shells");
            AssertShell(sewn[0], 11, 16, tiny / 2, "the sewn solid with the pocket");
        }

        [TestMethod]
        [DataRow(10000.0, 0.0001)]
        [DataRow(100000.0, 0.00001)]
        public void SewFaces_keeps_a_tiny_solid_beside_a_big_one(double size, double tiny)
        {
            Face[] faces = IndependentFaces(Box(0, 0, 0, size, size, size).Shells[0])
                .Concat(IndependentFaces(Box(2 * size, 0, 0, tiny, tiny, tiny).Shells[0])).ToArray();
            Shell[] sewn = Make3D.SewFaces(faces);
            Assert.AreEqual(2, sewn.Length, "shells");
            Shell big = sewn.OrderByDescending(s => s.GetExtent(0.0).Size).First(), small = sewn.OrderBy(s => s.GetExtent(0.0).Size).First();
            AssertShell(big, 6, 8, size, "the big box");
            AssertShell(small, 6, 8, tiny, "the tiny box");
        }

        [TestMethod]
        [DataRow(10000.0, 0.0001)]
        [DataRow(100000.0, 0.00001)]
        public void ConnectFaces_with_a_precision_by_the_size_keeps_the_vertices_of_a_tiny_feature(double size, double tiny)
        {
            Face[] faces = IndependentFaces(WithPocket(size, tiny).Shells[0]);
            Shell.ConnectFaces(faces, size * 1e-5); // as Shell.SplitPeriodicFaces does for the faces around a split face
            AssertShell(Shell.FromFaces(faces), 11, 16, tiny / 2, "the connected faces");
        }

        /// <summary>
        /// A second boolean operation on the solid with the pocket, with a tool of the size of the solid: the precision of the
        /// operation by the size of the operands is 1.7e-2 for the cube of 10000, far more than the pocket.
        /// </summary>
        [TestMethod]
        [DataRow(10000.0, 0.0001)]
        [DataRow(100000.0, 0.00001)]
        public void A_second_boolean_operation_keeps_a_tiny_pocket(double size, double tiny)
        {
            double big = size * size * size;
            // a slab through a corner of the cube, away from the pocket
            Solid Slab() => Box(-size / 2, -size / 2, size / 4, size, size, size / 2);
            double common = size / 2 * size / 2 * size / 2;

            Solid[] difference = Solid.Subtract(WithPocket(size, tiny), Slab());
            Assert.AreEqual(1, difference.Length, "pocket - slab");
            AssertShell(difference[0].Shells[0], 15, 24, tiny / 2, "pocket - slab");
            Assert.AreEqual(big - common, difference[0].Volume(tiny * 1e-4), 1e-7 * big, "volume of pocket - slab");

            Solid union = Solid.Unite(WithPocket(size, tiny), Slab());
            Assert.IsNotNull(union, "pocket + slab");
            AssertShell(union.Shells[0], 17, 28, tiny / 2, "pocket + slab");
            Assert.AreEqual(big + size * size * size / 2 - common, union.Volume(tiny * 1e-4), 1e-7 * big, "volume of pocket + slab");

            // a block which contains the pocket: the pocket is part of the common solid, and of the block without the solid
            Solid Block() => Box(size / 4, size / 4, size / 2, size / 2, size / 2, size);
            Solid[] intersection = Solid.Intersect(WithPocket(size, tiny), Block());
            Assert.AreEqual(1, intersection.Length, "pocket * block");
            AssertShell(intersection[0].Shells[0], 11, 16, tiny / 2, "pocket * block");

            Solid[] reverse = Solid.Subtract(Block(), WithPocket(size, tiny));
            Assert.AreEqual(1, reverse.Length, "block - pocket");
            AssertShell(reverse[0].Shells[0], 11, 16, tiny / 2, "block - pocket"); // the block above the cube with the filling of the pocket

            (Shell[] upper, Shell[] lower) = BooleanOperation.SplitByPlane(WithPocket(size, tiny).Shells[0], new Plane(new GeoPoint(size / 4, 0, 0), GeoVector.XAxis));
            Shell[] parts = upper.Concat(lower).ToArray();
            Assert.AreEqual(2, parts.Length, "parts of the split solid");
            AssertShell(parts.Single(p => p.Faces.Length > 6), 11, 16, tiny / 2, "the part with the pocket");
        }

        [TestMethod]
        [DataRow(10000.0, 0.0001)]
        public void A_fillet_keeps_a_tiny_pocket(double size, double tiny)
        {
            Shell shell = WithPocket(size, tiny).Shells[0];
            Edge bottom = shell.Edges.Where(e => e.Curve3D.Length > size / 2).OrderBy(e => e.Curve3D.PointAt(0.5).z).First();
            Shell rounded = Make3D.MakeFillet(new[] { bottom }, size / 100, out _);
            Assert.IsNotNull(rounded);
            AssertShell(rounded, 12, 18, tiny / 2, "the rounded solid");
        }

        /// <summary>
        /// A square with a tiny notch at a corner, rotated around an axis beside it. <see cref="Make3D.MakeRevolution"/> merges the
        /// vertices of the side faces by their distance.
        /// </summary>
        [TestMethod]
        [DataRow(10000.0, 0.0001, Math.PI / 2, 8, 12, 18)]
        [DataRow(10000.0, 0.0001, 2 * Math.PI, 12, 12, 24)]
        public void A_revolution_keeps_a_tiny_notch(double size, double tiny, double sweep, int faces, int vertices, int edges)
        {
            Border outline = new Border(new GeoPoint2D[] { new GeoPoint2D(0, 0), new GeoPoint2D(size, 0), new GeoPoint2D(size, size - tiny),
                new GeoPoint2D(size - tiny, size - tiny), new GeoPoint2D(size - tiny, size), new GeoPoint2D(0, size) });
            Face profile = Face.MakeFace(new PlaneSurface(Plane.XYPlane), new SimpleShape(outline));
            Solid solid = Make3D.MakeRevolution(profile, new GeoPoint(-size, 0, 0), GeoVector.YAxis, sweep, null) as Solid;
            Assert.IsNotNull(solid);
            AssertShell(solid.Shells[0], faces, vertices, tiny, "the solid of revolution");
            Assert.AreEqual(edges, solid.Shells[0].Edges.Length, "edges");
        }
    }
}
