using System;
using System.Collections.Generic;
using CADability.GeoObject;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CADability.Tests
{
    /// <summary>
    /// The edges of the offset faces of <see cref="ShellExtensions.GetOffsetParts"/> where the edge of the original
    /// face is the curve of an intersection or of a projection: the offset edge has the same 2d curve on the offset
    /// surface, and its 3d curve was a spline interpolated through eleven points of it.
    /// </summary>
    [TestClass]
    public class OffsetEdgesOnCurvedFacesTests
    {
        /// <summary>A box which is the half space below a plane tilted against all axes, to cut a solid with.</summary>
        private static Solid AboveTiltedPlane(double angle, double height)
        {
            Solid box = Make3D.MakeBox(new GeoPoint(-100, -100, 0), 200 * GeoVector.XAxis, 200 * GeoVector.YAxis, 200 * GeoVector.ZAxis);
            box.Modify(ModOp.Rotate(GeoPoint.Origin, new GeoVector(1, 2, 0), new SweepAngle(angle)) * ModOp.Translate(0, 0, height));
            return box;
        }

        private static Solid Single(Solid[] solids)
        {
            Assert.AreEqual(1, solids.Length);
            return solids[0];
        }

        /// <summary>
        /// Solids with edges between two curved faces, or between a plane and a cone or torus, which are neither lines
        /// nor arcs. "hole": a cylinder of which no axis is parallel to one of the solid is subtracted, the edges are
        /// convex; "boss": the cylinder is added, the edges are concave; "plane": the part above a tilted plane is
        /// cut off.
        /// </summary>
        private static Solid Fixture(string name)
        {
            GeoVector tilt = new GeoVector(0.1, 0.05, 1).Normalized;
            tilt.ArbitraryNormals(out GeoVector across, out GeoVector _);
            across = across.Normalized;
            switch (name)
            {
                case "sphere with hole":
                    return Single(Solid.Subtract(Make3D.MakeSphere(GeoPoint.Origin, 20), Make3D.MakeCylinder(new GeoPoint(6, 1, 0) - 50 * tilt, 5 * across, 100 * tilt)));
                case "sphere without poles with hole":
                    return Single(Solid.Subtract(Make3D.MakeSphereWithoutPoles(GeoPoint.Origin, 20), Make3D.MakeCylinder(new GeoPoint(6, 1, 0) - 50 * tilt, 5 * across, 100 * tilt)));
                case "sphere with boss":
                    return Solid.Unite(Make3D.MakeSphere(GeoPoint.Origin, 20), Make3D.MakeCylinder(new GeoPoint(6, 1, 0), 5 * across, 30 * tilt));
                case "cone under plane":
                    return Single(Solid.Subtract(Make3D.MakeCone(GeoPoint.Origin, GeoVector.XAxis, 40 * GeoVector.ZAxis, 20, 8), AboveTiltedPlane(0.3, 15)));
                case "cone with hole":
                    return Single(Solid.Subtract(Make3D.MakeCone(GeoPoint.Origin, GeoVector.XAxis, 30 * GeoVector.ZAxis, 20, 10),
                        Make3D.MakeCylinder(new GeoPoint(2, 0, 15) - 50 * GeoVector.YAxis, 4 * GeoVector.XAxis, 100 * GeoVector.YAxis)));
                case "cone with boss":
                    return Solid.Unite(Make3D.MakeCone(GeoPoint.Origin, GeoVector.XAxis, 30 * GeoVector.ZAxis, 20, 10),
                        Make3D.MakeCylinder(new GeoPoint(2, 0, 15), 4 * GeoVector.XAxis, 30 * GeoVector.YAxis));
                case "torus under plane":
                    return Single(Solid.Subtract(Make3D.MakeTorus(GeoPoint.Origin, GeoVector.ZAxis, 50, 20), AboveTiltedPlane(0.2, 8)));
                case "turned torus under plane":
                    {   // the same solid, but the seams of the torus are somewhere else
                        Solid torus = Make3D.MakeTorus(GeoPoint.Origin, GeoVector.ZAxis, 50, 20);
                        torus.Modify(ModOp.Rotate(GeoPoint.Origin, GeoVector.ZAxis, new SweepAngle(1.0)));
                        return Single(Solid.Subtract(torus, AboveTiltedPlane(0.2, 8)));
                    }
                case "torus with hole":
                    return Single(Solid.Subtract(Make3D.MakeTorus(GeoPoint.Origin, GeoVector.ZAxis, 50, 20), Make3D.MakeCylinder(new GeoPoint(53, 2, 0) - 50 * tilt, 6 * across, 100 * tilt)));
                case "torus with boss":
                    return Solid.Unite(Make3D.MakeTorus(GeoPoint.Origin, GeoVector.ZAxis, 50, 20), Make3D.MakeCylinder(new GeoPoint(53, 2, 0), 6 * across, 35 * tilt));
            }
            throw new ArgumentException(name);
        }

        /// <summary>
        /// Every edge of the offset faces and of the fillets between them lies on its faces within the precision. The
        /// interpolated splines were 3e-4 (sphere and cylinder) to 2.5e-3 (torus and cylinder) off the offset surface for
        /// edges of a length of 5 to 25, and 2.3e-2 for the edge of the length 200 between the torus and the plane.
        /// </summary>
        [TestMethod]
        [DataRow("sphere with hole", -2.0)]
        [DataRow("sphere with hole", 2.0)]
        [DataRow("sphere without poles with hole", 2.0)]
        [DataRow("sphere with boss", -2.0)]
        [DataRow("cone under plane", -2.0)]
        [DataRow("cone under plane", 2.0)]
        [DataRow("cone with hole", 2.0)]
        [DataRow("cone with boss", -2.0)]
        [DataRow("torus under plane", -2.0)]
        [DataRow("torus under plane", 2.0)]
        [DataRow("torus with hole", 2.0)]
        [DataRow("torus with boss", -2.0)]
        public void the_edges_of_the_offset_faces_lie_on_their_faces(string solid, double offset)
        {
            Face[] parts = Fixture(solid).Shells[0].GetOffsetParts(offset, out bool _);
            Assert.IsTrue(parts.Length > 0);
            HashSet<Edge> tested = new HashSet<Edge>();
            foreach (Face part in parts)
            {
                foreach (Edge edge in part.AllEdges)
                {
                    if (edge.Curve3D == null || !tested.Add(edge)) continue;
                    foreach (Face face in new[] { edge.PrimaryFace, edge.SecondaryFace })
                    {
                        if (face == null) continue;
                        double off = 0.0;
                        for (int i = 0; i <= 40; i++)
                        {
                            GeoPoint onEdge = edge.Curve3D.PointAt(i / 40.0);
                            off = Math.Max(off, face.Surface.PointAt(face.Surface.PositionOf(onEdge)) | onEdge);
                        }
                        Assert.IsTrue(off < 1e-6, $"an edge ({edge.Curve3D.GetType().Name}, length {edge.Curve3D.Length:f1}) is {off:g3} off its face ({face.Surface.GetType().Name})");
                    }
                }
            }
        }

        /// <summary>
        /// The offset of a solid does not depend on where the seams of its faces are. The offset of the torus under a
        /// plane had a volume of 362322.45 or 362317.92 (at 0.001), depending on the seams, which are different pieces
        /// of the long edge between torus and plane; both give 362318.97 now.
        /// </summary>
        [TestMethod]
        public void the_volume_of_the_offset_does_not_depend_on_the_seams()
        {
            Shell[] offset = Fixture("torus under plane").Shells[0].GetOffset(2.0);
            Shell[] turned = Fixture("turned torus under plane").Shells[0].GetOffset(2.0);
            Assert.AreEqual(1, offset.Length);
            Assert.AreEqual(1, turned.Length);
            Assert.AreEqual(0, offset[0].OpenEdgesExceptPoles.Length);
            Assert.AreEqual(0, turned[0].OpenEdgesExceptPoles.Length);
            double volume = offset[0].Volume(0.01);
            Assert.AreEqual(volume, turned[0].Volume(0.01), volume * 1e-6);
        }
    }
}
