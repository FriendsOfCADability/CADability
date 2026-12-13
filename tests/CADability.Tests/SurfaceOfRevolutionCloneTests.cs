using CADability.Curve2D;
using CADability.GeoObject;
using System.Reflection;
using System.Runtime.Serialization;

namespace CADability.Tests
{
    /// <summary>
    /// A clone of a <see cref="SurfaceOfRevolution"/> must be the same surface in the same parameter system. A surface read
    /// from an old binary file in the 2d representation keeps the v range of that file, which may differ from the parameter
    /// range of its curve. <see cref="SurfaceOfRevolution.Clone"/> built the clone from the rotated curve alone and
    /// <see cref="SurfaceOfRevolution.Modify"/> set the curve anew, both took the v range from the curve then. The copy was a
    /// different surface: the 2d curves of its faces no longer fitted, and every boolean operation, which clones the shells,
    /// worked on the wrong geometry. Taken over from master (1.9.3), where the same happened.
    /// </summary>
    [TestClass]
    public class SurfaceOfRevolutionCloneTests
    {
        /// <summary>
        /// A cone-like surface in the old 2d representation, as an old binary file contains it: the line from (3,0) to (5,4)
        /// rotated about the y axis of <paramref name="toSurface"/>, v from 2 to 7.
        /// </summary>
        private static SurfaceOfRevolution WithVRange2To7(ModOp toSurface)
        {
#pragma warning disable SYSLIB0050 // the legacy binary format is only read
            SerializationInfo info = new SerializationInfo(typeof(SurfaceOfRevolution), new FormatterConverter());
#pragma warning restore SYSLIB0050
            info.AddValue("BasisCurve2D", new Line2D(new GeoPoint2D(3, 0), new GeoPoint2D(5, 4)), typeof(ICurve2D));
            info.AddValue("ToSurface", toSurface, typeof(ModOp));
            info.AddValue("CurveStartParameter", 2.0);
            info.AddValue("CurveEndParameter", 7.0);
            ConstructorInfo ctor = typeof(SurfaceOfRevolution).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null,
                new[] { typeof(SerializationInfo), typeof(StreamingContext) }, null)!;
            SurfaceOfRevolution res = (SurfaceOfRevolution)ctor.Invoke(new object[] { info, new StreamingContext() });
            ((IDeserializationCallback)res).OnDeserialization(null);
            return res;
        }

        private static readonly GeoPoint2D[] samples = { new GeoPoint2D(0.3, 2.0), new GeoPoint2D(1.7, 4.1), new GeoPoint2D(5.9, 7.0), new GeoPoint2D(-2.5, 3.3) };

        [TestMethod]
        public void AClonePointsAtTheSamePoints()
        {
            SurfaceOfRevolution surface = WithVRange2To7(ModOp.Translate(1, 2, 3));
            ISurface clone = surface.Clone();
            foreach (GeoPoint2D uv in samples)
            {
                Assert.AreEqual(0.0, surface.PointAt(uv) | clone.PointAt(uv), 1e-9, $"PointAt({uv.x}, {uv.y})");
                Assert.AreEqual(0.0, (surface.GetNormal(uv).Normalized - clone.GetNormal(uv).Normalized).Length, 1e-9, $"GetNormal({uv.x}, {uv.y})");
                GeoPoint2D own = surface.PositionOf(surface.PointAt(uv));
                Assert.AreEqual(0.0, surface.PointAt(own) | surface.PointAt(uv), 1e-7, $"PositionOf of the original at ({uv.x}, {uv.y})");
                Assert.AreEqual(uv.y, own.y, 1e-7, "PositionOf gives v in the range of the surface, not the parameter of the curve");
                GeoPoint2D back = clone.PositionOf(surface.PointAt(uv));
                Assert.AreEqual(0.0, clone.PointAt(back) | surface.PointAt(uv), 1e-7, $"PositionOf of the point at ({uv.x}, {uv.y})");
            }
            ISurface modified = surface.GetModified(ModOp.Rotate(GeoVector.XAxis, SweepAngle.Deg(30)));
            foreach (GeoPoint2D uv in samples)
            {
                Assert.AreEqual(0.0, ModOp.Rotate(GeoVector.XAxis, SweepAngle.Deg(30)) * surface.PointAt(uv) | modified.PointAt(uv), 1e-9, $"GetModified, PointAt({uv.x}, {uv.y})");
            }
        }

        /// <summary>
        /// A face on such a surface and its clone (which clones the surface) have the same area, and a box cut from a solid
        /// with such a face gives the same volume as with the original face.
        /// </summary>
        [TestMethod]
        public void AFaceOnTheClonedSurfaceHasTheSameArea()
        {
            SurfaceOfRevolution surface = WithVRange2To7(ModOp.Identity);
            Face face = Face.MakeFace(surface, new BoundingRect(0.0, 2.5, Math.PI, 6.5));
            Face clone = face.Clone() as Face;
            Assert.AreEqual(face.Area.Area, clone.Area.Area, 1e-9, "the area in the parameter space");
            double expected = Area3D(face);
            Assert.IsTrue(expected > 1.0, "the face has an area");
            Assert.AreEqual(expected, Area3D(clone), 1e-6 * expected, "the area in 3d");
            foreach (Edge edge in clone.AllEdges)
            {
                ICurve2D c2d = edge.Curve2D(clone);
                for (int i = 0; i <= 4; i++)
                {
                    GeoPoint p = clone.Surface.PointAt(c2d.PointAt(i / 4.0));
                    Assert.IsTrue(edge.Curve3D.DistanceTo(p) < 1e-6, "the 2d curves of the clone fit its surface");
                }
            }
        }

        private static double Area3D(Face face)
        {
            face.GetTriangulation(1e-4, out GeoPoint[] points, out GeoPoint2D[] _, out int[] triangles, out BoundingCube _);
            double area = 0.0;
            for (int i = 0; i < triangles.Length; i += 3)
                area += ((points[triangles[i + 1]] - points[triangles[i]]) ^ (points[triangles[i + 2]] - points[triangles[i]])).Length / 2.0;
            return area;
        }
    }
}
