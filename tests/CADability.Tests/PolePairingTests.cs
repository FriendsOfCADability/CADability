using System;
using System.Collections.Generic;
using System.Linq;
using CADability;
using CADability.GeoObject;
using CADability.Shapes;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CADability.Tests
{
    /// <summary>
    /// Pole edges (the edges without a 3d curve at the apex of a cone or the pole of a sphere) of bodies which touch in a
    /// pole: two cones apex to apex, the apex of a cone on the pole of a sphere, two spheres pole to pole. Each half of a
    /// mantle has its own pole edge, <c>Shell.ConnectFaces</c> merges the two pole edges of the halves into one edge with
    /// both faces. It took any two pole edges in the same vertex for that, whichever faces they belonged to, and with more
    /// than two it gave the first pole edge a third face: the faces that followed lost their pole edge, and
    /// <c>ConnectFaces</c> (so <c>Shell.FromFaces</c> with <c>connect</c>) ended in a <c>NullReferenceException</c>. Now only
    /// the pole edges of two faces which surround the pole alone, between the same two seams, are merged.
    /// </summary>
    [TestClass]
    public class PolePairingTests
    {
        private const double Radius = 10, Height = 20;
        private static readonly double ConeVolume = Math.PI * Radius * Radius * Height / 3;
        private static readonly double SphereVolume = 4 * Math.PI / 3 * Radius * Radius * Radius;

        /// <summary>A cone with its apex in the origin, which opens in the direction of <paramref name="axis"/>.</summary>
        private static Solid Cone(GeoVector axis)
        {
            axis = axis.Normalized;
            axis.ArbitraryNormals(out GeoVector dirx, out GeoVector _);
            return Make3D.MakeCone(GeoPoint.Origin + Height * axis, dirx, -Height * axis, Radius, 0);
        }
        /// <summary>A sphere (two halves, the poles on the z-axis) which touches the origin with one of its poles.</summary>
        private static Solid Sphere(bool above) => Make3D.MakeSphere(new GeoPoint(0, 0, above ? Radius : -Radius), Radius);

        /// <summary>Bodies which touch each other in the origin, in a pole of each of them.</summary>
        private static Solid[] Touching(string variant)
        {
            switch (variant)
            {
                case "two cones": return new[] { Cone(GeoVector.ZAxis), Cone(-GeoVector.ZAxis) };
                case "cone and sphere": return new[] { Cone(GeoVector.ZAxis), Sphere(false) };
                case "two spheres": return new[] { Sphere(true), Sphere(false) };
                case "three cones": return new[] { Cone(GeoVector.ZAxis), Cone(-GeoVector.ZAxis), Cone(GeoVector.XAxis) };
                default: throw new ArgumentException(variant);
            }
        }
        private static double Volume(Solid solid) => solid.Shells[0].Faces.Any(f => f.Surface is ConicalSurface) ? ConeVolume : SphereVolume;
        private static int PoleCount(Solid solid) => solid.Shells[0].Faces.Any(f => f.Surface is ConicalSurface) ? 1 : 2;

        /// <summary>Independent clones of the faces of the solids, as an import delivers them, and the solid each one is from.</summary>
        private static Face[] FreeFaces(Solid[] solids, out Dictionary<Face, int> solidOfFace)
        {
            List<Face> res = new List<Face>();
            solidOfFace = new Dictionary<Face, int>();
            for (int i = 0; i < solids.Length; i++)
            {
                foreach (Face face in solids[i].Shells[0].Faces)
                {
                    Face clone = face.Clone() as Face;
                    res.Add(clone);
                    solidOfFace[clone] = i;
                }
            }
            return res.ToArray();
        }
        private static Edge[] Poles(IEnumerable<Face> faces) => faces.SelectMany(f => f.AllEdges).Where(e => e.Curve3D == null).Distinct().ToArray();

        [TestMethod]
        [DataRow("two cones")]
        [DataRow("cone and sphere")]
        [DataRow("two spheres")]
        [DataRow("three cones")]
        public void pole_edges_of_touching_bodies_are_paired_within_each_body(string variant)
        {
            Solid[] solids = Touching(variant);
            Face[] faces = FreeFaces(solids, out Dictionary<Face, int> solidOfFace);
            Shell.ConnectFaces(faces, Precision.eps);
            Edge[] poles = Poles(faces);
            Assert.AreEqual(solids.Sum(PoleCount), poles.Length, "one pole edge for each pole of each body");
            foreach (Edge pole in poles)
            {
                Assert.IsNotNull(pole.PrimaryFace);
                Assert.IsNotNull(pole.SecondaryFace, "the two halves of a mantle share their pole edge");
                Assert.AreEqual(solidOfFace[pole.PrimaryFace], solidOfFace[pole.SecondaryFace], "a pole edge connects the faces of two bodies");
                Assert.IsNotNull(pole.Curve2D(pole.PrimaryFace));
                Assert.IsNotNull(pole.Curve2D(pole.SecondaryFace));
            }
            foreach (Face face in faces)
            {
                Assert.IsTrue(face.CheckConsistency(), "a face is not consistent");
                foreach (Edge edge in face.AllEdges)
                {
                    Assert.IsTrue(edge.PrimaryFace == face || edge.SecondaryFace == face, "an edge of a face does not know the face");
                    Assert.IsNotNull(edge.SecondaryFace, "an open edge");
                    Assert.AreEqual(solidOfFace[edge.PrimaryFace], solidOfFace[edge.SecondaryFace], "an edge connects the faces of two bodies");
                }
            }
        }

        [TestMethod]
        [DataRow("two cones")]
        [DataRow("cone and sphere")]
        [DataRow("two spheres")]
        [DataRow("three cones")]
        public void the_connected_shell_of_touching_bodies_is_consistent(string variant)
        {
            Solid[] solids = Touching(variant);
            Shell shell = Shell.FromFaces(FreeFaces(solids, out _), true);
            Assert.IsTrue(shell.CheckConsistency());
            Assert.AreEqual(0, shell.OpenEdges.Length, "all edges, also the poles, have two faces");
            double expected = solids.Sum(Volume);
            Assert.AreEqual(expected, shell.Volume(0.001), expected * 1e-6);
        }

        /// <summary>Sewing never connected poles: each body is a shell of its own, each face keeps its own pole edge.</summary>
        [TestMethod]
        [DataRow("two cones")]
        [DataRow("cone and sphere")]
        [DataRow("two spheres")]
        [DataRow("three cones")]
        public void sewing_touching_bodies_gives_one_shell_for_each(string variant)
        {
            Solid[] solids = Touching(variant);
            Shell[] shells = Make3D.SewFaces(FreeFaces(solids, out _));
            Assert.AreEqual(solids.Length, shells.Length);
            foreach (Shell shell in shells)
            {
                Assert.AreEqual(0, shell.OpenEdgesExceptPoles.Length);
                Assert.IsTrue(shell.CheckConsistency());
            }
            CollectionAssert.AreEquivalent(solids.Select(s => Math.Round(Volume(s), 2)).ToArray(), shells.Select(s => Math.Round(s.Volume(0.001), 2)).ToArray());
        }

        /// <summary>
        /// The offset to the inside of cones which touch in their apexes: the cones come apart, each one is a shell with its
        /// own apex. (The offset to the outside of such a shell is not tested: the offsets of the bodies overlap around the
        /// common point, and a shell of bodies which touch in a point is no manifold.)
        /// </summary>
        [TestMethod]
        [DataRow("two cones")]
        [DataRow("three cones")]
        public void the_offset_to_the_inside_of_touching_cones_is_a_cone_for_each(string variant)
        {
            Solid[] solids = Touching(variant);
            Shell shell = Shell.FromFaces(FreeFaces(solids, out _), true);
            Shell[] offset = shell.GetOffset(-1);
            Assert.AreEqual(solids.Length, offset.Length);
            double inRadius = Radius * Height / (Radius + Math.Sqrt(Radius * Radius + Height * Height));
            double expected = ConeVolume * Math.Pow(1 - 1 / inRadius, 3);
            foreach (Shell part in offset)
            {
                Assert.AreEqual(0, part.OpenEdgesExceptPoles.Length);
                Assert.IsTrue(part.CheckConsistency());
                Assert.AreEqual(3, part.Faces.Length);
                Assert.AreEqual(expected, part.Volume(0.001), expected * 1e-5);
            }
        }

        /// <summary>
        /// A face which does not reach the common apex can be moved. The mantle of one of the cones cannot: its apex is a
        /// vertex of the other cone as well, PushPull refuses and leaves the shell as it is.
        /// </summary>
        [TestMethod]
        public void push_pull_of_cones_which_touch_in_their_apexes()
        {
            Shell shell = Shell.FromFaces(FreeFaces(Touching("two cones"), out _), true);
            Face top = shell.Faces.Single(f => f.Surface is PlaneSurface && f.Vertices[0].Position.z > 0);
            Assert.IsTrue(shell.PushPull(new[] { top }, 2));
            Assert.IsTrue(shell.CheckConsistency());
            Assert.AreEqual(0, shell.OpenEdges.Length);
            double expected = ConeVolume * (1 + Math.Pow(1.1, 3)); // the upper cone is higher by a tenth
            Assert.AreEqual(expected, shell.Volume(0.001), expected * 1e-6);

            Face[] mantle = shell.Faces.Where(f => f.Surface is ConicalSurface && f.GetExtent(0.0).Zmin < -1).ToArray();
            Assert.AreEqual(2, mantle.Length);
            Assert.IsFalse(shell.PushPull(mantle, 1));
            Assert.IsTrue(shell.CheckConsistency());
            Assert.AreEqual(expected, shell.Volume(0.001), expected * 1e-6);
        }

        /// <summary>
        /// Three faces around an apex: no two of them surround the pole alone, each one keeps its own pole edge (a third
        /// face was given to the pole edge of the first two).
        /// </summary>
        [TestMethod]
        public void three_faces_around_an_apex_keep_their_pole_edges()
        {
            ConicalSurface cone = new ConicalSurface(GeoPoint.Origin, GeoVector.XAxis, GeoVector.YAxis, GeoVector.ZAxis, Math.Atan2(Radius, Height));
            double v = cone.PositionOf(new GeoPoint(Radius, 0, Height)).y;
            Face[] thirds = new Face[3];
            for (int i = 0; i < 3; i++)
            {
                thirds[i] = Face.MakeFace(cone.Clone(), new SimpleShape(Border.MakeRectangle(i * 2 * Math.PI / 3, (i + 1) * 2 * Math.PI / 3, Math.Min(0, v), Math.Max(0, v))));
            }
            Shell shell = Shell.FromFaces(thirds, true);
            Assert.IsTrue(shell.CheckConsistency());
            Assert.AreEqual(3, shell.OpenEdgesExceptPoles.Length, "the three arcs of the rim");
            Edge[] poles = Poles(thirds);
            Assert.AreEqual(3, poles.Length);
            foreach (Edge pole in poles)
            {
                Assert.IsNull(pole.SecondaryFace);
                Assert.IsNotNull(pole.Curve2D(pole.PrimaryFace));
            }
            Assert.AreEqual(1, thirds.SelectMany(f => f.Vertices).Where(vtx => vtx.Position.z < 1).Distinct().Count(), "one vertex at the apex");
        }

        /// <summary>The poles of a single body are connected as before, by ConnectFaces and by CloseOpenEdges.</summary>
        [TestMethod]
        [DataRow("cone", false)]
        [DataRow("sphere", false)]
        [DataRow("cone", true)]
        [DataRow("sphere", true)]
        public void the_halves_of_one_mantle_share_their_pole_edge(string body, bool closeOpenEdges)
        {
            Solid solid = body == "cone" ? Cone(new GeoVector(1, 2, 3)) : Sphere(true);
            Shell shell;
            if (closeOpenEdges)
            {
                shell = solid.Shells[0]; // from Make3D: each half has its own pole edge
                Assert.AreEqual(2 * PoleCount(solid), shell.OpenEdges.Length);
                Assert.IsTrue(shell.CloseOpenEdges());
            }
            else
            {
                shell = Shell.FromFaces(FreeFaces(new[] { solid }, out _), true);
            }
            Edge[] poles = Poles(shell.Faces);
            Assert.AreEqual(PoleCount(solid), poles.Length);
            Assert.IsTrue(poles.All(p => p.SecondaryFace != null && p.SecondaryFace != p.PrimaryFace));
            Assert.AreEqual(0, shell.OpenEdges.Length);
            Assert.IsTrue(shell.CheckConsistency());
            Assert.AreEqual(Volume(solid), shell.Volume(0.001), Volume(solid) * 1e-6);
        }
    }
}
