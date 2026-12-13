using CADability.Curve2D;
using CADability.GeoObject;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Formatters.Binary;

namespace CADability.Tests
{
    /// <summary>
    /// A <see cref="SurfaceOfRevolution"/> must keep its v range when it is written and read. Up to version 1.9.2 the
    /// JSON and the binary format only contained the rotated curve and the axis, and reading left the v range empty
    /// (0 to 0): every v was mapped to an infinite position on the curve, so the 2d curves of the faces no longer fitted
    /// the surface. A solid made by <see cref="Make3D.Rotate"/> from a face with a BSpline in its outline came back with
    /// the volume 942.35 instead of 3529.23, and computing with it took minutes.
    /// </summary>
    [TestClass]
    public class SurfaceOfRevolutionSerializationTests
    {
        private const double ExpectedVolume = 3529.23;
        private const int TimeoutMilliseconds = 60000;

        private static string CdbFile(string name, [CallerFilePath] string thisFile = "")
            => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(thisFile), "Files", "CDB", name);

        /// <summary>
        /// The solid of the report: the profile Line, BSpline, Line, Line in the xz plane, rotated a full circle about the z axis.
        /// </summary>
        private static Solid RevolvedBSplineProfile()
        {
            BSpline bsp = BSpline.Construct();
            bsp.ThroughPoints(new[] { new GeoPoint(10, 0, 0), new GeoPoint(12, 0, 3), new GeoPoint(11, 0, 6), new GeoPoint(10, 0, 9) }, 3, false);
            GeoObject.Path path = GeoObject.Path.Construct();
            path.Set(new ICurve[] { Line.TwoPoints(new GeoPoint(0, 0, 0), new GeoPoint(10, 0, 0)), bsp,
                Line.TwoPoints(new GeoPoint(10, 0, 9), new GeoPoint(0, 0, 9)), Line.TwoPoints(new GeoPoint(0, 0, 9), new GeoPoint(0, 0, 0)) });
            Face face = Face.MakeFace(new GeoObjectList(path));
            Solid res = Make3D.Rotate(face, new Axis(GeoPoint.Origin, GeoVector.ZAxis), SweepAngle.Full, 0.0, null) as Solid;
            Assert.IsNotNull(res, "the rotation makes a solid");
            Assert.IsTrue(res.Shells[0].Faces.Any(f => f.Surface is SurfaceOfRevolution), "the BSpline makes a SurfaceOfRevolution");
            return res;
        }

        private static Solid JsonRoundTrip(Solid solid)
        {
            Project project = Project.CreateSimpleProject();
            project.GetActiveModel().Add(solid);
            MemoryStream written = new MemoryStream();
            project.WriteToJson(written);
            return SingleSolid(Project.ReadFromJson(new MemoryStream(written.ToArray())));
        }

        private static Solid SingleSolid(Project project)
        {
            Solid[] solids = project.GetActiveModel().AllObjects.OfType<Solid>().ToArray();
            Assert.AreEqual(1, solids.Length, "the model contains one solid");
            return solids[0];
        }

        /// <summary>
        /// Runs <paramref name="action"/> with a time limit: with the empty v range, computing with the solid did not end
        /// in reasonable time.
        /// </summary>
        private static T WithTimeout<T>(Func<T> action, string what)
        {
            Task<T> task = Task.Run(action);
            Assert.IsTrue(task.Wait(TimeoutMilliseconds), what + " did not return in time");
            return task.Result;
        }

        /// <summary>
        /// Every 2d curve of an edge must lie on the surface where the 3d curve of the edge is.
        /// </summary>
        private static void AssertEdgesFitTheSurfaces(Solid solid)
        {
            foreach (Face face in solid.Shells.SelectMany(s => s.Faces))
            {
                foreach (Edge edge in face.AllEdges)
                {
                    ICurve2D c2d = edge.Curve2D(face);
                    if (c2d == null || edge.Curve3D == null) continue;
                    for (int i = 0; i <= 10; i++)
                    {
                        GeoPoint p = face.Surface.PointAt(c2d.PointAt(i / 10.0));
                        double dist = edge.Curve3D.DistanceTo(p);
                        Assert.IsTrue(dist < 1e-4, $"the 2d curve on the {face.Surface.GetType().Name} deviates by {dist} from the edge");
                    }
                }
            }
        }

        private static void AssertSameVolume(double expected, Solid read)
        {
            double volume = WithTimeout(() => read.Volume(1e-3), "the volume");
            Assert.AreEqual(expected, volume, 1e-3 * expected);
        }

        [TestMethod]
        public void ARevolvedBSplineProfileKeepsItsVolumeInAJsonRoundTrip()
        {
            Solid solid = RevolvedBSplineProfile();
            Assert.AreEqual(ExpectedVolume, solid.Volume(1e-3), 0.01);
            Solid read = WithTimeout(() => JsonRoundTrip(solid), "reading");
            AssertEdgesFitTheSurfaces(read);
            AssertSameVolume(ExpectedVolume, read);
        }

        /// <summary>
        /// A boolean operation with the solid that was read must end and give what it gives with the original solid. With the
        /// empty v range, reading and computing with the difference of this solid and a box did not end within two minutes.
        /// </summary>
        [TestMethod]
        public void ABooleanOperationWithTheReadSolidEndsAndGivesTheSameResult()
        {
            Solid original = RevolvedBSplineProfile();
            Solid read = WithTimeout(() => JsonRoundTrip(RevolvedBSplineProfile()), "reading");
            Solid Slab() => Make3D.MakeBox(new GeoPoint(-20, -20, 3), 40 * GeoVector.XAxis, 40 * GeoVector.YAxis, 3 * GeoVector.ZAxis);
            double[] expected = Solid.Subtract(original, Slab()).Select(s => Math.Round(s.Volume(1e-3), 1)).OrderBy(v => v).ToArray();
            double[] actual = WithTimeout(() => Solid.Subtract(read, Slab()).Select(s => Math.Round(s.Volume(1e-3), 1)).OrderBy(v => v).ToArray(), "the boolean operation");
            CollectionAssert.AreEqual(expected, actual);
        }

        /// <summary>
        /// The file was written by version 1.9.2, which writes neither the v range nor anything that would tell it.
        /// </summary>
        [TestMethod]
        public void AJsonFileOfVersion192WithARevolvedBSplineProfileReadsCorrectly()
        {
            Solid read = WithTimeout(() => SingleSolid(Project.ReadFromFile(CdbFile("revolution-bspline-1.9.2.cdb.json"), "cdb")), "reading");
            AssertEdgesFitTheSurfaces(read);
            AssertSameVolume(ExpectedVolume, read);
        }

        /// <summary>
        /// The binary file was written by version 1.9.2 as well (with the BinaryFormatter compatibility package on .NET 10),
        /// it lacked the v range in the same way.
        /// </summary>
        [TestMethod]
        [DoNotParallelize] // enables the BinaryFormatter for the process
        public void ABinaryFileOfVersion192WithARevolvedBSplineProfileReadsCorrectly()
        {
            RequireBinaryFormatter();
            Solid read;
            using (FileStream stream = File.OpenRead(CdbFile("revolution-bspline-1.9.2.cdb")))
            {
#pragma warning disable CS0618 // ReadFromStream is kept for old binary files
                read = WithTimeout(() => SingleSolid(Project.ReadFromStream(stream)), "reading");
#pragma warning restore CS0618
            }
            AssertEdgesFitTheSurfaces(read);
            AssertSameVolume(ExpectedVolume, read);
        }

        [TestMethod]
        [DoNotParallelize] // enables the BinaryFormatter for the process
        public void ARevolvedBSplineProfileKeepsItsVolumeInABinaryRoundTrip()
        {
            RequireBinaryFormatter();
            Project project = Project.CreateSimpleProject();
            project.GetActiveModel().Add(RevolvedBSplineProfile());
            MemoryStream written = new MemoryStream();
#pragma warning disable CS0618 // the binary format is obsolete, but still written by WriteToStream
            project.WriteToStream(written);
            Solid read = WithTimeout(() => SingleSolid(Project.ReadFromStream(new MemoryStream(written.ToArray()))), "reading");
#pragma warning restore CS0618
            AssertEdgesFitTheSurfaces(read);
            AssertSameVolume(ExpectedVolume, read);
        }

        /// <summary>
        /// The v range is written, so that it survives even where it is not the parameter range of the curve, as for a
        /// surface made from the old 2d representation, where v runs over an arbitrary interval.
        /// </summary>
        [TestMethod]
        public void AVRangeThatDiffersFromTheCurveSurvivesAJsonRoundTrip()
        {
            ICurve2D profile = new Line2D(new GeoPoint2D(3, 0), new GeoPoint2D(5, 4));
            SurfaceOfRevolution surface = FromOld2dRepresentation(profile, ModOp.Translate(1, 2, 3), 2.0, 7.0);
            SurfaceOfRevolution read = (SurfaceOfRevolution)JsonSerialize.FromString(JsonSerialize.ToString(surface));
            foreach (GeoPoint2D uv in new[] { new GeoPoint2D(0.3, 2.0), new GeoPoint2D(1.7, 4.1), new GeoPoint2D(5.9, 7.0) })
            {
                Assert.AreEqual(0.0, surface.PointAt(uv) | read.PointAt(uv), 1e-9, $"PointAt({uv.x}, {uv.y})");
            }
        }

        /// <summary>
        /// A curve whose parameter range is not 0 to 1, so that a wrong range shows even for v = 0 and v = 1.
        /// </summary>
        [TestMethod]
        public void ASurfaceOfABSplineWithKnotsFrom2To5SurvivesAJsonRoundTrip()
        {
            BSpline spline = BSpline.Construct();
            spline.SetData(3, new[] { new GeoPoint(5, 0, 0), new GeoPoint(8, 0, 1), new GeoPoint(6, 0, 2), new GeoPoint(9, 0, 3), new GeoPoint(7, 0, 4) },
                null, new double[] { 2, 3.5, 5 }, new int[] { 4, 1, 4 }, false);
            SurfaceOfRevolution surface = new SurfaceOfRevolution(spline, GeoPoint.Origin, GeoVector.ZAxis);
            SurfaceOfRevolution read = (SurfaceOfRevolution)JsonSerialize.FromString(JsonSerialize.ToString(surface));
            foreach (GeoPoint2D uv in new[] { new GeoPoint2D(0.3, 2.0), new GeoPoint2D(1.7, 3.1), new GeoPoint2D(5.9, 5.0) })
            {
                Assert.AreEqual(0.0, surface.PointAt(uv) | read.PointAt(uv), 1e-9, $"PointAt({uv.x}, {uv.y})");
            }
        }

        /// <summary>
        /// The surface as the binary reader makes it from an old file in the 2d representation: <paramref name="profile"/>
        /// rotated about the y axis of <paramref name="toSurface"/>, v from <paramref name="vStart"/> to <paramref name="vEnd"/>.
        /// </summary>
        private static SurfaceOfRevolution FromOld2dRepresentation(ICurve2D profile, ModOp toSurface, double vStart, double vEnd)
        {
#pragma warning disable SYSLIB0050 // the legacy binary format is only read
            SerializationInfo info = new SerializationInfo(typeof(SurfaceOfRevolution), new FormatterConverter());
#pragma warning restore SYSLIB0050
            info.AddValue("BasisCurve2D", profile, typeof(ICurve2D));
            info.AddValue("ToSurface", toSurface, typeof(ModOp));
            info.AddValue("CurveStartParameter", vStart);
            info.AddValue("CurveEndParameter", vEnd);
            System.Reflection.ConstructorInfo ctor = typeof(SurfaceOfRevolution).GetConstructor(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null,
                new[] { typeof(SerializationInfo), typeof(StreamingContext) }, null)!;
            SurfaceOfRevolution res = (SurfaceOfRevolution)ctor.Invoke(new object[] { info, new StreamingContext() });
            ((IDeserializationCallback)res).OnDeserialization(null);
            return res;
        }

        private static void RequireBinaryFormatter()
        {
            AppContext.SetSwitch("System.Runtime.Serialization.EnableUnsafeBinaryFormatterSerialization", true);
            try
            {
#pragma warning disable SYSLIB0011 // the binary format is only read, for old files
                new BinaryFormatter().Serialize(new MemoryStream(), 1);
#pragma warning restore SYSLIB0011
            }
            catch (Exception e) when (e is NotSupportedException || e is PlatformNotSupportedException)
            {
                Assert.Inconclusive("this runtime has no BinaryFormatter: " + e.Message);
            }
        }
    }
}
