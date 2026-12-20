using System;
using System.Linq;
using CADability.Curve2D;
using CADability.GeoObject;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CADability.Tests
{
    /// <summary>
    /// <see cref="ShellExtensions.MakeHollow"/> and <see cref="ShellExtensions.GetOffset"/> of solids whose faces vanish
    /// or turn inside out when the wall is as thick as their radius, and the edges of the offset of a spherical face.
    /// </summary>
    [TestClass]
    public class MakeHollowCurvedSolidsTests
    {
        private const double radius = 20.0;

        private static Solid Sphere(bool withPoles)
            => withPoles ? Make3D.MakeSphere(GeoPoint.Origin, radius) : Make3D.MakeSphereWithoutPoles(GeoPoint.Origin, radius);

        /// <summary>A sphere of radius 20 around the origin without the part above a plane at a distance of 5 from the centre, which is tilted against all axes.</summary>
        private static Solid TiltedSphericalSegment(bool withPoles)
        {
            Solid box = Make3D.MakeBox(new GeoPoint(-100, -100, 0), 200 * GeoVector.XAxis, 200 * GeoVector.YAxis, 200 * GeoVector.ZAxis);
            box.Modify(ModOp.Rotate(GeoPoint.Origin, new GeoVector(1, 2, 0), new SweepAngle(0.4)) * ModOp.Translate(0, 0, 5));
            Solid[] segment = Solid.Subtract(Sphere(withPoles), box);
            Assert.AreEqual(1, segment.Length);
            return segment[0];
        }

        /// <summary>
        /// A wall as thick as the radius or thicker leaves no cavity, and <c>MakeHollow</c> returns nothing then, as for a
        /// box with a wall of half its width. The sphere without poles returned the whole sphere for a wall of the radius
        /// (the offset was a shell without faces, which has no open edges and passed as closed) and a sphere of the radius
        /// wall - radius for a thicker wall: the offset of a sphere beyond its centre is a sphere turned inside out, which
        /// keeps the direction of its normals and was not recognized as reversed. The sphere with poles was right only
        /// because its offset went through the boolean operation, which drops a shell with a negative volume.
        /// </summary>
        [TestMethod]
        [DataRow(true, 20.0)]
        [DataRow(true, 25.0)]
        [DataRow(true, 45.0)]
        [DataRow(false, 20.0)]
        [DataRow(false, 25.0)]
        [DataRow(false, 45.0)]
        public void make_hollow_of_a_sphere_with_a_wall_of_the_radius_or_more_leaves_nothing(bool withPoles, double wall)
        {
            Shell shell = Sphere(withPoles).Shells[0];
            Assert.AreEqual(0, shell.GetOffset(-wall).Length, "the offset to the inside");
            Assert.AreEqual(0, shell.MakeHollow(Array.Empty<Face>(), wall).Length, "the hollow sphere");
        }

        /// <summary>
        /// The segment of a sphere has a plane in addition, whose offset stays when the offset of the sphere vanishes or
        /// turns inside out: nothing is left there either.
        /// </summary>
        [TestMethod]
        [DataRow(true, 20.0)]
        [DataRow(true, 25.0)]
        [DataRow(false, 20.0)]
        [DataRow(false, 25.0)]
        public void make_hollow_of_a_segment_of_a_sphere_with_a_wall_of_the_radius_or_more_leaves_nothing(bool withPoles, double wall)
        {
            Shell shell = TiltedSphericalSegment(withPoles).Shells[0];
            Assert.AreEqual(0, shell.MakeHollow(Array.Empty<Face>(), wall).Length);
        }

        /// <summary>
        /// The same for a torus with a tube of radius 20: a wall of 20 threw a <see cref="PlaneException"/>
        /// (<see cref="ToroidalSurface.GetOffsetSurface"/> returned a torus with a tube of radius 0), a thicker wall returned
        /// the whole torus.
        /// </summary>
        [TestMethod]
        [DataRow(20.0)]
        [DataRow(25.0)]
        [DataRow(45.0)]
        public void make_hollow_of_a_torus_with_a_wall_of_the_radius_of_the_tube_or_more_leaves_nothing(double wall)
        {
            Shell shell = Make3D.MakeTorus(GeoPoint.Origin, GeoVector.ZAxis, 50.0, radius).Shells[0];
            Assert.AreEqual(0, shell.GetOffset(-wall).Length, "the offset to the inside");
            Assert.AreEqual(0, shell.MakeHollow(Array.Empty<Face>(), wall).Length, "the hollow torus");
        }

        [TestMethod]
        public void a_torus_offset_by_the_radius_of_its_tube_has_no_offset_surface()
        {
            ToroidalSurface torus = new ToroidalSurface(new GeoPoint(1, 2, 3), GeoVector.XAxis, GeoVector.YAxis, GeoVector.ZAxis, 50.0, radius);
            Assert.IsNull(torus.GetOffsetSurface(-radius));
            Assert.IsNotNull(torus.GetOffsetSurface(-radius + 1e-3));
            Assert.IsNotNull(torus.GetOffsetSurface(-radius - 1e-3));
        }

        /// <summary>
        /// The edges of the offset of a spherical face are the edges of the face scaled about the centre. Where the 2d
        /// curve of an edge is a <see cref="ProjectedCurve"/> (two of the four seams of the sphere without poles) the
        /// offset edge was a spline through a few points instead, up to 3.4e-3 off the 2d curves of its faces on a sphere
        /// of radius 18. The segment of the sphere with poles was right before and is here for comparison.
        /// </summary>
        [TestMethod]
        [DataRow("sphere without poles")]
        [DataRow("segment of a sphere")]
        [DataRow("segment of a sphere without poles")]
        public void the_edges_of_the_offset_of_a_spherical_face_are_exact(string solid)
        {
            Solid toOffset = solid == "sphere without poles" ? Sphere(false) : TiltedSphericalSegment(solid == "segment of a sphere");
            Shell[] offset = toOffset.Shells[0].GetOffset(-2.0);
            Assert.AreEqual(1, offset.Length);
            Assert.AreEqual(0, offset[0].OpenEdgesExceptPoles.Length);
            foreach (Face face in offset[0].Faces)
            {
                foreach (Edge edge in face.AllEdges)
                {
                    if (edge.Curve3D == null) continue; // a pole
                    Assert.IsInstanceOfType(edge.Curve3D, typeof(Ellipse), "an edge of the offset is not an arc");
                    ICurve2D curve2d = edge.Curve2D(face);
                    for (int i = 0; i <= 20; i++)
                    {
                        GeoPoint onFace = face.Surface.PointAt(curve2d.PointAt(i / 20.0));
                        Assert.IsTrue(edge.Curve3D.DistanceTo(onFace) < 1e-9, $"the 2d curve of an edge is {edge.Curve3D.DistanceTo(onFace):g3} off its 3d curve");
                    }
                }
            }
        }

        /// <summary>
        /// The hollow sphere without poles was 6.9e-6 short of the exact volume at every precision (9081.2345 instead of
        /// 9081.2972), the one with poles is exact: the two faces of the cavity did not have the same outline along two of
        /// their seams, see <see cref="the_edges_of_the_offset_of_a_spherical_face_are_exact"/>, so their meshes overlapped.
        /// </summary>
        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void the_hollow_sphere_has_the_exact_volume(bool withPoles)
        {
            Shell[] hollow = Sphere(withPoles).Shells[0].MakeHollow(Array.Empty<Face>(), 2.0);
            Assert.AreEqual(1, hollow.Length);
            double exact = 4.0 / 3.0 * Math.PI * (radius * radius * radius - 18.0 * 18.0 * 18.0);
            Assert.AreEqual(exact, hollow[0].Volume(0.001), exact * 5e-7);
        }

        /// <summary>
        /// The segment of a sphere under a tilted plane, hollowed out: the volume between the segment and the segment of
        /// the sphere of radius 18 under the plane 2 below.
        /// </summary>
        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void hollowing_out_a_segment_of_a_sphere_gives_the_exact_volume(bool withPoles)
        {
            Shell[] hollow = TiltedSphericalSegment(withPoles).Shells[0].MakeHollow(Array.Empty<Face>(), 2.0);
            Assert.AreEqual(1, hollow.Length);
            Assert.AreEqual(0, hollow[0].OpenEdgesExceptPoles.Length);
            // a sphere of radius r without the cap above a plane at the distance d from its centre
            static double Segment(double r, double d) => 4.0 / 3.0 * Math.PI * r * r * r - Math.PI * (r - d) * (r - d) * (2.0 * r + d) / 3.0;
            double exact = Segment(radius, 5.0) - Segment(18.0, 3.0);
            Assert.AreEqual(exact, hollow[0].Volume(0.001), exact * 5e-7);
        }
    }
}
