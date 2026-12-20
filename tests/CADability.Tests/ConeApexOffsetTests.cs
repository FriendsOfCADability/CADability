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
