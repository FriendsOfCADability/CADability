using CADability.GeoObject;
using Path = CADability.GeoObject.Path;

namespace CADability.Tests
{
    /// <summary>
    /// <see cref="Make3D.Rotate(IGeoObject, Axis, SweepAngle, SweepAngle, Project)"/> by more than half a turn. Every such
    /// solid was broken: <see cref="Face.MakeFace(ISurface, IEnumerable{ICurve})"/> took each point of the outline of a
    /// rotated face in the period closest to the domain found so far, so the end of a face rotated by 270° landed at -90°
    /// instead of 270°. The faces went the wrong way around, and the volume of a ring rotated by 330° was -1069 instead
    /// of 921.5. Two more errors showed up once that was fixed: on a sphere the walk along the outline crossed the pole,
    /// where the other parameter jumps, and <see cref="Shell.AssertOutwardOrientation"/> guessed the orientation of a
    /// flat ring rotated by 359°, which the rays from the corners of its extent pass by, and turned it inside out.
    /// The expected volumes follow from the theorem of Pappus: the area of the profile times the length of the path of
    /// its centroid.
    /// </summary>
    [TestClass]
    public class RotatePartialTests
    {
        private static Path Polygon(params (double x, double z)[] points)
        {
            Path path = Path.Construct();
            ICurve[] curves = new ICurve[points.Length];
            for (int i = 0; i < points.Length; i++)
            {
                (double x0, double z0) = points[i];
                (double x1, double z1) = points[(i + 1) % points.Length];
                curves[i] = Line.TwoPoints(new GeoPoint(x0, 0, z0), new GeoPoint(x1, 0, z1));
            }
            path.Set(curves);
            return path;
        }

        /// <summary>The profiles in the xz plane, rotated around the z axis, with their area and the distance of their centroid from the axis.</summary>
        private static (Face profile, double area, double centroid) Profile(string name)
        {
            Plane xz = new Plane(GeoPoint.Origin, GeoVector.XAxis, GeoVector.ZAxis);
            switch (name)
            {
                case "rectangle": // cylinders and planes
                    return (Face.MakeFace(new GeoObjectList(Polygon((8, 0), (12, 0), (12, 4), (8, 4)))), 16, 10);
                case "trapezoid": // a cone as well
                    return (Face.MakeFace(new GeoObjectList(Polygon((8, 0), (12, 0), (10, 4), (8, 4)))), 12, (8 * 9 + 4 * 32 / 3.0) / 12);
                case "triangle": // a cone with its apex on the axis
                    return (Face.MakeFace(new GeoObjectList(Polygon((0, 0), (5, 0), (0, 6)))), 15, 5 / 3.0);
                case "circle": // a torus
                    Ellipse circle = Ellipse.Construct();
                    circle.SetCirclePlaneCenterRadius(new Plane(new GeoPoint(10, 0, 0), GeoVector.XAxis, GeoVector.ZAxis), new GeoPoint(10, 0, 0), 3);
                    return (Face.MakeFace(new GeoObjectList(circle)), Math.PI * 9, 10);
                case "half circle": // a sphere with both poles on the axis
                    Ellipse arc = Ellipse.Construct();
                    arc.SetArcPlaneCenterStartEndPoint(xz, GeoPoint2D.Origin, new GeoPoint2D(0, -5), new GeoPoint2D(0, 5), xz, true);
                    Path path = Path.Construct();
                    path.Set(new ICurve[] { arc, Line.TwoPoints(new GeoPoint(0, 0, 5), new GeoPoint(0, 0, -5)) });
                    return (Face.MakeFace(new GeoObjectList(path)), Math.PI * 25 / 2, 4 * 5 / (3 * Math.PI));
            }
            throw new ArgumentException(name);
        }

        [TestMethod]
        [DataRow("rectangle", 270.0, 0.0)]
        [DataRow("rectangle", 330.0, 0.0)]
        [DataRow("rectangle", 359.0, 100.0)]
        [DataRow("rectangle", -270.0, -200.0)]
        [DataRow("trapezoid", 330.0, 0.0)]
        [DataRow("trapezoid", 359.0, 0.0)]
        [DataRow("triangle", 270.0, 100.0)]
        [DataRow("triangle", -330.0, 0.0)]
        [DataRow("circle", 200.0, 0.0)]
        [DataRow("circle", 330.0, -200.0)]
        [DataRow("half circle", 181.0, 0.0)]
        [DataRow("half circle", 270.0, 100.0)]
        [DataRow("half circle", -270.0, 0.0)]
        [DataRow("half circle", 359.0, 0.0)]
        public void a_profile_rotated_by_more_than_half_a_turn_has_the_volume_of_pappus(string name, double sweepDegree, double offsetDegree)
        {
            (Face profile, double area, double centroid) = Profile(name);
            Solid solid = Make3D.Rotate(profile, new Axis(GeoPoint.Origin, GeoVector.ZAxis),
                new SweepAngle(sweepDegree / 180 * Math.PI), new SweepAngle(offsetDegree / 180 * Math.PI), null) as Solid;
            Assert.IsNotNull(solid, "no solid");
            Shell shell = solid.Shells[0];
            double expected = area * centroid * Math.Abs(sweepDegree) / 180 * Math.PI;
            Assert.AreEqual(0, shell.OpenEdgesExceptPoles.Length, "open edges");
            Assert.IsTrue(shell.IsOutwardOriented(), "the faces point inward");
            Assert.AreEqual(expected, shell.Volume(1e-3), 1e-3 * expected, "volume");
        }

        /// <summary>
        /// The ring of #683 rotated by 330°: its faces are triangulated with the areas they have, the two cylinders
        /// were 393 and 807 square units instead of 184 and 276.
        /// </summary>
        [TestMethod]
        public void the_faces_of_a_ring_rotated_by_330_degrees_have_their_area()
        {
            (Face profile, _, _) = Profile("rectangle");
            double sweep = 330.0 / 180 * Math.PI;
            Solid solid = Make3D.Rotate(profile, new Axis(GeoPoint.Origin, GeoVector.ZAxis), new SweepAngle(sweep), 0.0, null) as Solid;
            Assert.IsNotNull(solid, "no solid");
            List<double> areas = new List<double>();
            foreach (Face face in solid.Shells[0].Faces)
            {
                face.GetTriangulation(1e-3, out GeoPoint[] points, out _, out int[] triangles, out _);
                double a = 0;
                for (int i = 0; i < triangles.Length; i += 3)
                    a += ((points[triangles[i + 1]] - points[triangles[i]]) ^ (points[triangles[i + 2]] - points[triangles[i]])).Length / 2;
                areas.Add(a);
            }
            areas.Sort();
            // two ends 4x4, the inner and the outer cylinder, the bottom and the top ring
            double ring = (12 * 12 - 8 * 8) * sweep / 2;
            double[] expected = { 16, 16, 8 * sweep * 4, ring, ring, 12 * sweep * 4 };
            Array.Sort(expected);
            Assert.AreEqual(expected.Length, areas.Count, "faces");
            for (int i = 0; i < expected.Length; i++) Assert.AreEqual(expected[i], areas[i], 1e-2 * expected[i], $"face {i}");
        }
    }
}
