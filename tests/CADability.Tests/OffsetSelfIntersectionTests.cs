using System;
using System.Linq;
using CADability;
using CADability.GeoObject;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CADability.Tests
{
    /// <summary>
    /// Offsets in which faces run into each other that are far apart on the shell (issue #683). The shell is a ring
    /// which is open on one side: a rectangle of width 4 and height 4 (radius 8 to 12, z from 0 to 4) swept by 330°
    /// around the z-axis, built by extrusion. All its edges are convex, so every edge of the offset gets a fillet and the
    /// parts of the offset already form a closed shell, which <c>GetOffset</c> returned without trimming. The two ends of
    /// the ring face each other across a gap of 30°, which is 4.14 wide at the inner radius: from an offset of 2.07 on
    /// they run into each other, and the closed shell intersected itself.
    /// </summary>
    [TestClass]
    public class OffsetSelfIntersectionTests
    {
        private const double InnerRadius = 8, OuterRadius = 12, Height = 4;

        /// <summary>The ring from <paramref name="fromDeg"/> by <paramref name="sweepDeg"/> around the z-axis.</summary>
        private static Shell Ring(double sweepDeg, double fromDeg = 0)
        {
            double sweep = sweepDeg / 180 * Math.PI;
            Ellipse outer = Ellipse.Construct();
            outer.SetArcPlaneCenterRadiusAngles(Plane.XYPlane, GeoPoint.Origin, OuterRadius, 0, sweep);
            Ellipse inner = Ellipse.Construct();
            inner.SetArcPlaneCenterRadiusAngles(Plane.XYPlane, GeoPoint.Origin, InnerRadius, 0, sweep);
            (inner as ICurve).Reverse();
            GeoObject.Path outline = GeoObject.Path.Construct();
            outline.Set(new ICurve[] { Line.TwoPoints(new GeoPoint(InnerRadius, 0, 0), new GeoPoint(OuterRadius, 0, 0)), outer,
                Line.TwoPoints(outer.EndPoint, inner.StartPoint), inner });
            Solid ring = (Solid)Make3D.Extrude(Face.MakeFace(new GeoObjectList(outline)), Height * GeoVector.ZAxis, null);
            ring.Modify(ModOp.Rotate(GeoVector.ZAxis, new SweepAngle(fromDeg / 180 * Math.PI)));
            return ring.Shells[0];
        }

        /// <summary>
        /// The volume of the offset of the ring of 330° by <paramref name="d"/>, as long as the ends do not meet: within
        /// the 330° the rounded rectangle swept around the axis (Pappus, its centroid is at the radius 10), and at each end
        /// the points on the outer side of the end face which are closer to it than <paramref name="d"/>, half of the
        /// rectangle grown by a ball (A d + P π d² / 4 + 2π/3 d³). Where the ends meet, this counts the common part twice.
        /// </summary>
        private static double VolumeWithoutOverlap(double d)
        {
            double width = OuterRadius - InnerRadius;
            double roundedRectangle = (width + 2 * d) * (Height + 2 * d) - (4 - Math.PI) * d * d;
            double atEnd = width * Height * d + 2 * (width + Height) * Math.PI * d * d / 4 + 2 * Math.PI / 3 * d * d * d;
            return 330.0 / 180 * Math.PI * (InnerRadius + OuterRadius) / 2 * roundedRectangle + 2 * atEnd;
        }

        private static Shell SingleClosedShell(Shell[] shells, string message)
        {
            Assert.AreEqual(1, shells.Length, message + ": one shell");
            Assert.AreEqual(0, shells[0].OpenEdgesExceptPoles.Length, message + ": closed");
            return shells[0];
        }

        [TestMethod]
        [DataRow(1.0)]
        [DataRow(2.0)]
        public void the_offset_of_a_ring_whose_ends_stay_apart_is_not_changed(double d)
        {
            Shell offset = SingleClosedShell(Ring(330).GetOffset(d), $"offset {d}");
            Assert.AreEqual(VolumeWithoutOverlap(d), offset.Volume(1e-4), 1e-3, $"the volume of the offset {d}");
        }

        /// <summary>
        /// The offset of the ring of 330° by <paramref name="d"/> made another way: the union of the offsets of two halves
        /// of the ring which overlap (the offset of a union is the union of the offsets), each of which keeps its ends
        /// apart. The union is made by the boolean operation on two shells, not by the trimming of the parts of the offset.
        /// </summary>
        private static Solid OffsetOfTheHalves(double d)
        {
            Shell first = SingleClosedShell(Ring(180).GetOffset(d), "the offset of the first half");
            Shell second = SingleClosedShell(Ring(180, 150).GetOffset(d), "the offset of the second half");
            Solid union = Make3D.Union(Solid.MakeSolid(first), Solid.MakeSolid(second));
            Assert.IsNotNull(union, "the union of the halves");
            return union;
        }

        [TestMethod]
        [DataRow(3.0)]
        [DataRow(4.0)]
        public void the_ends_of_a_ring_which_meet_in_the_offset_are_united(double d)
        {
            Shell offset = SingleClosedShell(Ring(330).GetOffset(d), $"offset {d}");
            double expected = OffsetOfTheHalves(d).Volume(1e-4);
            Assert.IsTrue(expected < VolumeWithoutOverlap(d) - 40, "the ends overlap");
            Assert.AreEqual(expected, offset.Volume(1e-4), 1e-2, $"the volume of the offset {d}");
        }

        /// <summary>
        /// The ring without its top and bottom, an open band, thickened to the outside. The wall is the region within
        /// <paramref name="d"/> of the ring in the planes between z = 0 and z = 4, without the ring: the offset of the ring
        /// (made from the halves) cut there. While the ends stay apart, it is made. Where they meet, the side of the wall is trimmed now, but the
        /// faces which close the wall at the top and bottom would have to be united as well (the first point of #683), so
        /// there is no wall; it used to be a solid which intersected itself.
        /// </summary>
        [TestMethod]
        [DataRow(1.0)]
        [DataRow(2.0)]
        [DataRow(3.0)]
        public void a_band_whose_ends_meet_is_not_thickened_into_itself(double d)
        {
            Shell ring = Ring(330);
            Face[] mantle = ring.Faces.Where(f => !(f.Surface is PlaneSurface plane && Math.Abs(plane.Normal.Normalized.z) > 0.5))
                .Select(f => f.Clone() as Face).ToArray();
            Shell[] sewn = Make3D.SewFaces(mantle);
            Assert.AreEqual(1, sewn.Length, "the band");
            Shell[] walls = sewn[0].Thicken(d, 0);
            Solid slab = Make3D.MakeBox(new GeoPoint(-20, -20, 0), 40 * GeoVector.XAxis, 40 * GeoVector.YAxis, Height * GeoVector.ZAxis);
            Solid[] cut = Make3D.Intersection(OffsetOfTheHalves(d), slab);
            double expected = cut.Sum(s => s.Volume(1e-4)) - ring.Volume(1e-4);
            if (d < 2.07) Assert.AreEqual(1, walls.Length, $"the wall {d}");
            else Assert.IsTrue(walls.Length <= 1, $"the wall {d}");
            if (walls.Length == 1) Assert.AreEqual(expected, walls[0].Volume(1e-4), 1e-2, $"the volume of the wall {d}");
        }
    }
}
