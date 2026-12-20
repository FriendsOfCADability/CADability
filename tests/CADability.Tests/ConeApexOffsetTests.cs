using System;
using System.Linq;
using CADability;
using CADability.GeoObject;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CADability.Tests
{
    /// <summary>
    /// The offset of a cone with its apex (<c>Shell.GetOffset</c>, and so the cavity of <c>MakeHollow</c>). The offset of a
    /// conical surface is the same cone with its apex moved along the axis. Towards the axis the outline of the mantle,
    /// which ends in the old apex, reaches beyond the new one: the offset face was built across the apex, on both nappes,
    /// and what the boolean operation left of it had no pole edge, so that <c>Shell.Volume</c> of it was 5.2 % short. Away
    /// from the axis the pole becomes a circle, and the hole it left at the apex made the whole offset fail. Now the
    /// mantle is clipped at the apex and gets its pole edge there, or a cap of the sphere around the apex closes the hole.
    /// </summary>
    [TestClass]
    public class ConeApexOffsetTests
    {
        private const double Radius = 10, Height = 20;
        private static readonly double Slant = Math.Sqrt(Radius * Radius + Height * Height);
        private static readonly double ConeVolume = Math.PI * Radius * Radius * Height / 3;
        /// <summary>The radius of the sphere inscribed in the cone: an offset by more to the inside leaves nothing.</summary>
        private static readonly double InRadius = Radius * Height / (Radius + Slant);

        /// <summary>The cone of radius 10 and height 20: its apex up, its apex down at a general position, or tilted.</summary>
        private static Shell Cone(string variant)
        {
            switch (variant)
            {
                case "up": return Make3D.MakeCone(GeoPoint.Origin, GeoVector.XAxis, Height * GeoVector.ZAxis, Radius, 0).Shells[0];
                case "down": return Make3D.MakeCone(new GeoPoint(1, 2, 3), GeoVector.XAxis, Height * GeoVector.ZAxis, 0, Radius).Shells[0];
                case "tilted":
                    GeoVector axis = new GeoVector(3, 4, 12).Normalized;
                    axis.ArbitraryNormals(out GeoVector dirx, out GeoVector _);
                    return Make3D.MakeCone(new GeoPoint(1, 2, 3), dirx, Height * axis, Radius, 0).Shells[0];
                default: throw new ArgumentException(variant);
            }
        }

        /// <summary>
        /// The exact volume of the offset. To the inside it is the similar cone with the inscribed sphere smaller by the
        /// offset. To the outside the Steiner formula of a convex body: V + S d + M d² + 4π/3 d³, where S is the surface
        /// and M the integral of the mean curvature, π h for the mantle and half the length times the angle between the
        /// normals for the edge of the base.
        /// </summary>
        private static double OffsetVolume(double offset)
        {
            if (offset <= 0) return ConeVolume * Math.Pow(1 + offset / InRadius, 3);
            double surface = Math.PI * Radius * Radius + Math.PI * Radius * Slant;
            double meanCurvature = Math.PI * Height + Math.PI * Radius * Math.Acos(-Radius / Slant);
            return ConeVolume + surface * offset + meanCurvature * offset * offset + 4 * Math.PI / 3 * offset * offset * offset;
        }

        private static Shell SingleClosedShell(Shell[] shells)
        {
            Assert.AreEqual(1, shells.Length, "the number of shells");
            Assert.AreEqual(0, shells[0].OpenEdgesExceptPoles.Length, "the result has open edges");
            Assert.IsTrue(shells[0].CheckConsistency(), "the result is not consistent");
            return shells[0];
        }

        private static bool HasPole(Face face) => face.AllEdges.Any(e => e.Curve3D == null);

        [TestMethod]
        [DataRow("up", -2.0)]
        [DataRow("down", -2.0)]
        [DataRow("tilted", -2.0)]
        [DataRow("up", -6.0)]
        public void the_offset_to_the_inside_is_a_cone_with_its_apex(string variant, double offset)
        {
            Shell shell = SingleClosedShell(Cone(variant).GetOffset(offset));
            Face[] mantle = shell.Faces.Where(f => f.Surface is ConicalSurface).ToArray();
            Assert.AreEqual(3, shell.Faces.Length, "the base and both halves of the mantle");
            Assert.AreEqual(2, mantle.Length);
            foreach (Face face in mantle)
            {
                Assert.IsTrue(HasPole(face), "a half of the mantle has no pole edge");
                Assert.AreEqual(4, face.AllEdges.Length, "rim, seam, pole and seam");
            }
            double expected = OffsetVolume(offset);
            Assert.AreEqual(expected, shell.Volume(0.001), expected * 1e-5 + 1e-5);
        }

        /// <summary>Further in than the centre of the inscribed sphere nothing is left.</summary>
        [TestMethod]
        public void the_offset_beyond_the_inscribed_sphere_is_empty()
        {
            Assert.AreEqual(0, Cone("up").GetOffset(-(InRadius + 0.5)).Length);
        }

        /// <summary>
        /// To the outside the pole of the mantle becomes a circle of the offset cone, and the apex is rounded by a cap of the
        /// sphere around it, as the edge of the base is rounded by a torus.
        /// </summary>
        [TestMethod]
        [DataRow("up", 2.0)]
        [DataRow("down", 2.0)]
        [DataRow("tilted", 2.0)]
        [DataRow("up", 0.1)]
        [DataRow("up", 30.0)]
        public void the_offset_to_the_outside_rounds_the_apex_with_a_sphere(string variant, double offset)
        {
            Shell original = Cone(variant);
            GeoPoint apex = original.Vertices.Single(v => v.Edges.Any(e => e.Curve3D == null)).Position;
            Shell shell = SingleClosedShell(original.GetOffset(offset));
            Assert.AreEqual(7, shell.Faces.Length, "base, two halves of the mantle, of the torus and of the cap");
            Face[] cap = shell.Faces.Where(f => f.Surface is SphericalSurface).ToArray();
            Assert.AreEqual(2, cap.Length);
            foreach (Face face in cap)
            {
                SphericalSurface sphere = face.Surface as SphericalSurface;
                Assert.IsTrue((sphere.Location | apex) < 1e-9, "the cap is not around the apex");
                Assert.AreEqual(offset, sphere.RadiusX, 1e-9);
                Assert.IsTrue(HasPole(face), "a half of the cap has no pole edge");
            }
            foreach (Face face in shell.Faces.Where(f => f.Surface is ConicalSurface)) Assert.IsFalse(HasPole(face), "the mantle still has a pole");
            double expected = OffsetVolume(offset);
            Assert.AreEqual(expected, shell.Volume(0.001), expected * 1e-5);
        }

        /// <summary>
        /// A conical cavity (the cone turned inside out): the offset to the inside of the material makes the cavity grow,
        /// and its apex is rounded by a sphere whose normal points to the apex.
        /// </summary>
        [TestMethod]
        public void the_offset_of_a_conical_cavity_rounds_its_apex()
        {
            Shell cavity = Cone("up");
            cavity.ReverseOrientation();
            Assert.AreEqual(-ConeVolume, cavity.Volume(0.001), ConeVolume * 1e-5, "the cavity");
            Shell shell = SingleClosedShell(cavity.GetOffset(-2.0));
            Assert.AreEqual(2, shell.Faces.Count(f => f.Surface is SphericalSurface));
            double expected = -OffsetVolume(2.0);
            Assert.AreEqual(expected, shell.Volume(0.001), -expected * 1e-5);
        }

        /// <summary>
        /// A conical cavity made smaller: the offset of a cavity is a cavity, the solid which fills it offset by the
        /// opposite distance and turned inside out. The edge at the base gets no fillet then, the boolean operation has to
        /// trim the faces, and it dropped the result because it encloses a negative volume: there was no offset at all.
        /// </summary>
        [TestMethod]
        [DataRow("up", 2.0)]
        [DataRow("down", 2.0)]
        [DataRow("tilted", 2.0)]
        [DataRow("up", 6.0)]
        public void the_offset_which_makes_a_conical_cavity_smaller_is_a_cavity_with_its_apex(string variant, double offset)
        {
            Shell cavity = Cone(variant);
            cavity.ReverseOrientation();
            Shell shell = SingleClosedShell(cavity.GetOffset(offset));
            Face[] mantle = shell.Faces.Where(f => f.Surface is ConicalSurface).ToArray();
            Assert.AreEqual(3, shell.Faces.Length, "the base and both halves of the mantle");
            Assert.AreEqual(2, mantle.Length);
            foreach (Face face in mantle) Assert.IsTrue(HasPole(face), "a half of the mantle has no pole edge");
            double expected = -OffsetVolume(-offset);
            Assert.AreEqual(expected, shell.Volume(0.001), -expected * 1e-5 + 1e-5);
            Assert.AreEqual(-ConeVolume, cavity.Volume(0.001), ConeVolume * 1e-5, "the cavity itself has changed");
        }

        /// <summary>A cavity which the offset closes completely leaves nothing.</summary>
        [TestMethod]
        public void the_offset_which_closes_a_conical_cavity_is_empty()
        {
            Shell cavity = Cone("up");
            cavity.ReverseOrientation();
            Assert.AreEqual(0, cavity.GetOffset(InRadius + 0.5).Length);
        }

        /// <summary>
        /// Not only the cone: every cavity whose offset needs the boolean operation had none, e.g. a box-shaped cavity made
        /// smaller (no edge gets a fillet). Made larger, all its edges and corners are rounded and the parts are connected
        /// without a boolean operation, which worked before.
        /// </summary>
        [TestMethod]
        [DataRow(2.0, -6.0 * 16.0 * 26.0)]
        [DataRow(-2.0, double.NaN)]
        public void the_offset_of_a_box_shaped_cavity_is_a_cavity(double offset, double expected)
        {
            Shell cavity = Make3D.MakeBox(new GeoPoint(1, 2, 3), 10 * GeoVector.XAxis, 20 * GeoVector.YAxis, 30 * GeoVector.ZAxis).Shells[0];
            cavity.ReverseOrientation();
            Shell shell = SingleClosedShell(cavity.GetOffset(offset));
            if (double.IsNaN(expected))
            {   // Steiner: V + S d + M d² + 4π/3 d³ with M = π (a + b + c) for a box
                double d = -offset;
                expected = -(6000.0 + 2 * (200 + 300 + 600) * d + Math.PI * 60 * d * d + 4 * Math.PI / 3 * d * d * d);
            }
            Assert.AreEqual(expected, shell.Volume(0.001), -expected * 1e-5);
        }

        /// <summary>
        /// The offset of an offset. The two halves of the mantle of an offset cone share one pole edge
        /// (<see cref="Shell.ConnectFaces"/> merges the pole edges of two faces at the same pole), where the cone made by
        /// <see cref="Make3D"/> has an open pole edge for each half. Such a pole was not taken as a pole: to the outside
        /// the apex got no cap and there was no result.
        /// </summary>
        [TestMethod]
        [DataRow(-1.0)]
        [DataRow(1.0)]
        public void the_offset_of_an_offset_cone_has_its_apex_or_its_cap(double second)
        {
            Shell first = SingleClosedShell(Cone("up").GetOffset(-2.0));
            Assert.IsTrue(first.Edges.Any(e => e.Curve3D == null && e.SecondaryFace != null), "the halves of the mantle do not share their pole edge: this test has lost its subject");
            Shell shell = SingleClosedShell(first.GetOffset(second));
            // the first offset is the similar cone, smaller by the factor k
            double k = 1 - 2.0 / InRadius;
            double expected;
            if (second < 0) expected = OffsetVolume(-2.0 + second);
            else
            {
                double surface = Math.PI * Radius * Radius + Math.PI * Radius * Slant;
                double meanCurvature = Math.PI * Height + Math.PI * Radius * Math.Acos(-Radius / Slant);
                expected = ConeVolume * k * k * k + surface * k * k * second + meanCurvature * k * second * second + 4 * Math.PI / 3 * second * second * second;
                Assert.AreEqual(2, shell.Faces.Count(f => f.Surface is SphericalSurface), "the halves of the cap");
            }
            Assert.AreEqual(expected, shell.Volume(0.001), expected * 1e-5);
        }

        /// <summary>
        /// A frustum with a small top (radius 0.5 at z = 19): the offset to the inside moves the mantle beyond the apex of
        /// its offset cone (at 20 - 2 * sqrt(5)), below the offset of the top (z = 17). The top vanishes, and the result is
        /// the same cone as the offset of the cone with its apex.
        /// </summary>
        [TestMethod]
        public void the_offset_of_a_frustum_whose_top_vanishes_is_a_cone_with_its_apex()
        {
            Shell frustum = Make3D.MakeCone(GeoPoint.Origin, GeoVector.XAxis, 19 * GeoVector.ZAxis, Radius, 0.5).Shells[0];
            Shell shell = SingleClosedShell(frustum.GetOffset(-2.0));
            Assert.AreEqual(3, shell.Faces.Length);
            foreach (Face face in shell.Faces.Where(f => f.Surface is ConicalSurface)) Assert.IsTrue(HasPole(face), "a half of the mantle has no pole edge");
            double expected = OffsetVolume(-2.0);
            Assert.AreEqual(expected, shell.Volume(0.001), expected * 1e-5);
        }

        /// <summary>
        /// The cone cut through its apex: by a plane through the axis (half), by two of them (quarter) or by a plane
        /// through the apex and a chord of the base (oblique: the part beyond y = 5).
        /// </summary>
        private static Shell CutCone(string variant)
        {
            Solid cone = Make3D.MakeCone(GeoPoint.Origin, GeoVector.XAxis, Height * GeoVector.ZAxis, Radius, 0);
            Solid belowY = Make3D.MakeBox(new GeoPoint(-30, -30, -5), 60 * GeoVector.XAxis, 30 * GeoVector.YAxis, 40 * GeoVector.ZAxis);
            Solid[] cut;
            switch (variant)
            {
                case "half":
                    cut = Solid.Subtract(cone, belowY);
                    break;
                case "quarter":
                    cut = Solid.Subtract(cone, belowY);
                    cut = Solid.Subtract(cut[0], Make3D.MakeBox(new GeoPoint(-30, -30, -5), 30 * GeoVector.XAxis, 60 * GeoVector.YAxis, 40 * GeoVector.ZAxis));
                    break;
                case "oblique":
                    GeoVector toRemoved = new GeoVector(0, -Height, -5).Normalized;
                    GeoVector toApex = new GeoVector(0, -5, Height).Normalized;
                    cut = Solid.Subtract(cone, Make3D.MakeBox(new GeoPoint(-30, 0, Height) - 40 * toApex, 60 * GeoVector.XAxis, 80 * toApex, 40 * toRemoved));
                    break;
                default: throw new ArgumentException(variant);
            }
            Assert.AreEqual(1, cut.Length, "the cut cone");
            return cut[0].Shells[0];
        }

        /// <summary>
        /// Volume, surface and integral of the mean curvature of <see cref="CutCone"/>, for the Steiner formula. The mean
        /// curvature of the mantle integrates to h / 2 times the angle it covers, an edge contributes half its length times
        /// the angle between the normals of its faces.
        /// </summary>
        private static (double volume, double surface, double meanCurvature) CutConeMeasures(string variant)
        {
            double rimAngle = Math.Acos(-Radius / Slant); // between the normals of the base and the mantle
            switch (variant)
            {
                case "half":
                    return (ConeVolume / 2, Math.PI * Radius * Radius / 2 + Math.PI * Radius * Slant / 2 + Radius * Height,
                        Math.PI * Height / 2 + Math.PI * Radius * rimAngle / 2 + Math.PI * Radius / 2 + Math.PI * Slant / 2);
                case "quarter":
                    return (ConeVolume / 4, Math.PI * Radius * Radius / 4 + Math.PI * Radius * Slant / 4 + Radius * Height,
                        Math.PI * Height / 4 + Math.PI * Radius * rimAngle / 4 + Math.PI * Radius / 2 + Math.PI * Height / 4 + Math.PI * Slant / 2);
                case "oblique":
                    double covered = 2 * Math.PI / 3; // the mantle from 30° to 150°
                    double chord = 2 * Radius * Math.Sin(covered / 2);
                    double segment = Radius * Radius / 2 * (covered - Math.Sin(covered));
                    double triangleHeight = Math.Sqrt(25 + Height * Height);
                    GeoVector planeNormal = new GeoVector(0, -Height, -5).Normalized;
                    GeoVector mantleNormal = new GeoVector(Math.Cos(Math.PI / 6) * Height / Slant, Math.Sin(Math.PI / 6) * Height / Slant, Radius / Slant);
                    return (segment * Height / 3, segment + Math.PI * Radius * Slant * covered / (2 * Math.PI) + chord * triangleHeight / 2,
                        Height / 2 * covered + Radius * covered * rimAngle / 2 + chord * Math.Acos(-planeNormal * GeoVector.ZAxis) / 2
                        + Slant * Math.Acos(planeNormal * mantleNormal));
                default: throw new ArgumentException(variant);
            }
        }

        /// <summary>
        /// A cone cut through its apex, offset to the outside: the pole of the mantle becomes an arc around the apex, and the
        /// gap between it and the fillets of the edges which end in the apex is closed by a face of the sphere around the
        /// apex, with the arc of the mantle (a small circle) and the arcs of the fillets (great circles) as its sides.
        /// There was no result: an edge which starts in the apex was taken as concave (the cone has no normal there) and
        /// got no fillet, and the face at the apex was not made.
        /// </summary>
        [TestMethod]
        [DataRow("half", 2.0)]
        [DataRow("half", 0.5)]
        [DataRow("quarter", 2.0)]
        [DataRow("oblique", 2.0)]
        public void the_offset_of_a_cone_cut_through_its_apex_rounds_the_apex(string variant, double offset)
        {
            Shell original = CutCone(variant);
            (double volume, double surface, double meanCurvature) = CutConeMeasures(variant);
            Assert.AreEqual(volume, original.Volume(0.001), volume * 1e-5, "the cut cone");
            GeoPoint apex = new GeoPoint(0, 0, Height);
            foreach (Edge edge in original.Edges.Where(e => e.Curve3D != null))
            {
                Assert.AreEqual(ShellExtensions.AdjacencyType.Convex, edge.AdjacencyAlongEdge(), "an edge of a convex solid");
                Assert.AreEqual(ShellExtensions.AdjacencyType.Convex, edge.Adjacency(), "an edge of a convex solid");
            }
            Shell shell = SingleClosedShell(original.GetOffset(offset));
            Face[] atApex = shell.Faces.Where(f => f.Surface is SphericalSurface sphere && (sphere.Location | apex) < 1e-9).ToArray();
            Assert.AreEqual(1, atApex.Length, "the face of the sphere around the apex");
            Assert.AreEqual(variant == "quarter" ? 4 : 3, atApex[0].AllEdges.Length, "the arc of the mantle and the arcs of the fillets");
            double expected = volume + surface * offset + meanCurvature * offset * offset + 4 * Math.PI / 3 * offset * offset * offset;
            Assert.AreEqual(expected, shell.Volume(0.001), expected * 1e-5);
        }

        /// <summary>
        /// Half a cone offset to the inside: the mantle 1 further in, cut by the planes y = 1 and z = 1. The plane y = 1 does
        /// not pass through the apex of the offset mantle, it cuts a hyperbola out of it.
        /// </summary>
        [TestMethod]
        public void the_offset_to_the_inside_of_half_a_cone()
        {
            Shell shell = SingleClosedShell(CutCone("half").GetOffset(-1.0));
            double apexHeight = Height - Slant / Radius; // of the offset mantle, whose radius is (apexHeight - z) / 2
            double Section(double z)
            {   // the part of the disc beyond y = 1
                double r = (apexHeight - z) * Radius / Height;
                return r <= 1 ? 0.0 : r * r * Math.Acos(1 / r) - Math.Sqrt(r * r - 1);
            }
            double top = apexHeight - Height / Radius; // where the radius is 1
            const int n = 20000; // Simpson; the section ends like a square root, hence the many steps
            double expected = Section(1.0) + Section(top);
            for (int i = 1; i < n; i++) expected += (i % 2 == 1 ? 4 : 2) * Section(1.0 + (top - 1.0) * i / n);
            expected *= (top - 1.0) / n / 3;
            Assert.AreEqual(expected, shell.Volume(0.001), expected * 1e-4);
        }

        /// <summary>The closed hollow cone: the cone without the cone 2 further in.</summary>
        [TestMethod]
        [DataRow("up")]
        [DataRow("tilted")]
        public void the_hollow_cone_has_the_exact_volume(string variant)
        {
            Shell shell = SingleClosedShell(Cone(variant).MakeHollow(Array.Empty<Face>(), 2.0));
            Assert.AreEqual(4, shell.Faces.Count(f => f.Surface is ConicalSurface && HasPole(f)), "the halves of both mantles with their poles");
            double expected = ConeVolume - OffsetVolume(-2.0);
            Assert.AreEqual(expected, shell.Volume(0.001), expected * 1e-5);
        }
    }
}
