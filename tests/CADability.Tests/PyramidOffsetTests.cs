using System;
using System.Linq;
using CADability;
using CADability.GeoObject;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CADability.Tests
{
    /// <summary>
    /// The offset of a closed pyramid (<c>Shell.GetOffset</c>, issue #681). To the outside every edge is rounded by a
    /// cylinder and every vertex by a piece of a sphere. At a corner of the base the faces meet so sharply that the piece of
    /// the sphere reaches 104° from its middle, and the poles of the sphere, laid out at random perpendicular to the
    /// middle, could lie on one of its arcs. An arc through a pole has no continuous curve in (u,v): the piece of the
    /// sphere was not connected to the cylinders, and the offset was empty (on a debug build an assertion in the boolean
    /// operation). The poles are now put as far from the arcs as possible.
    /// </summary>
    [TestClass]
    public class PyramidOffsetTests
    {
        /// <summary>
        /// A pyramid with the square base 20 x 20 at z == 0 and the apex at the height 12 above (<paramref name="apexX"/>, 0),
        /// optionally turned about an oblique axis, so that no edge is parallel to an axis.
        /// </summary>
        private static Shell Pyramid(double apexX = 0, bool turned = false)
        {
            GeoPoint[] p = { new GeoPoint(-10, -10, 0), new GeoPoint(10, -10, 0), new GeoPoint(10, 10, 0), new GeoPoint(-10, 10, 0), new GeoPoint(apexX, 0, 12) };
            Face[] faces = new Face[5];
            for (int i = 0; i < 4; i++) faces[i] = Face.MakeFace(p[i], p[(i + 1) % 4], p[4]);
            faces[4] = Face.MakeFace(new PlaneSurface(new Plane(GeoPoint.Origin, GeoVector.YAxis, GeoVector.XAxis)), new BoundingRect(-10, -10, 10, 10));
            Solid pyramid = Solid.MakeSolid(Make3D.SewFaces(faces)[0]);
            if (turned) pyramid.Modify(ModOp.Rotate(new GeoPoint(1, 2, 3), new GeoVector(3, 4, 12), SweepAngle.Deg(37)));
            Assert.AreEqual(1600, pyramid.Volume(1e-6), 1e-6, "the volume of the pyramid");
            return pyramid.Shells[0];
        }

        /// <summary>
        /// The exact volume of the offset of a convex polyhedron to the outside, by the Steiner formula: V + S d + M d² +
        /// 4π/3 d³, with S the surface and M the sum of half the length times the angle between the normals over the edges.
        /// </summary>
        private static double SurfaceArea(Shell shell) => shell.Faces.Sum(f =>
        {   // all faces are planar: the area in (u,v) times the area of the unit cell of the plane
            PlaneSurface plane = (PlaneSurface)f.Surface;
            return f.Area.Area * (plane.DirectionX ^ plane.DirectionY).Length;
        });

        private static double OffsetVolume(Shell shell, double offset)
        {
            double surface = SurfaceArea(shell);
            double meanCurvature = 0;
            foreach (Edge edge in shell.Edges)
            {
                GeoVector n1 = edge.PrimaryFace.Surface.GetNormal(edge.PrimaryFace.Domain.GetCenter()).Normalized;
                GeoVector n2 = edge.SecondaryFace.Surface.GetNormal(edge.SecondaryFace.Domain.GetCenter()).Normalized;
                meanCurvature += edge.Curve3D.Length * Math.Acos(Math.Max(-1, Math.Min(1, n1 * n2))) / 2;
            }
            return 1600 + surface * offset + meanCurvature * offset * offset + 4 * Math.PI / 3 * offset * offset * offset;
        }

        private static Shell SingleClosedShell(Shell[] shells)
        {
            Assert.AreEqual(1, shells.Length, "the number of shells");
            Assert.AreEqual(0, shells[0].OpenEdgesExceptPoles.Length, "the result has open edges");
            Assert.IsTrue(shells[0].CheckConsistency(), "the result is not consistent");
            return shells[0];
        }

        [TestMethod]
        [DataRow(0.0, false, 0.5)]
        [DataRow(0.0, false, 1.0)]
        [DataRow(0.0, false, 2.0)]
        [DataRow(0.0, false, 5.0)]
        [DataRow(4.0, false, 2.0)]
        [DataRow(0.0, true, 2.0)]
        [DataRow(4.0, true, 1.0)]
        public void the_offset_to_the_outside_rounds_the_edges_and_the_vertices(double apexX, bool turned, double offset)
        {
            Shell pyramid = Pyramid(apexX, turned);
            Shell shell = SingleClosedShell(pyramid.GetOffset(offset));
            Assert.AreEqual(5, shell.Faces.Count(f => f.Surface is PlaneSurface), "the faces moved outwards");
            Assert.AreEqual(8, shell.Faces.Count(f => f.Surface is CylindricalSurface), "a cylinder along each edge");
            Assert.AreEqual(5, shell.Faces.Count(f => f.Surface is SphericalSurface), "a piece of a sphere at each vertex");
            double expected = OffsetVolume(pyramid, offset);
            Assert.AreEqual(expected, shell.Volume(1e-4), expected * 1e-5);
        }

        /// <summary>
        /// To the inside the offset of the pyramid with the apex above the centre is the similar pyramid around the centre of
        /// the inscribed sphere, whose radius is 3 V / S.
        /// </summary>
        [TestMethod]
        public void the_offset_to_the_inside_is_a_similar_pyramid()
        {
            Shell pyramid = Pyramid();
            double inRadius = 3 * 1600 / SurfaceArea(pyramid);
            Shell shell = SingleClosedShell(pyramid.GetOffset(-2));
            Assert.AreEqual(5, shell.Faces.Length);
            double expected = 1600 * Math.Pow(1 - 2 / inRadius, 3);
            Assert.AreEqual(expected, shell.Volume(1e-4), expected * 1e-5);
        }
    }
}
