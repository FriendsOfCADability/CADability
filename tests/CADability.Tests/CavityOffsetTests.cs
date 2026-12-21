using CADability;
using CADability.GeoObject;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;

namespace CADability.Tests
{
    /// <summary>
    /// Offsets of cavities beyond <c>Shell.GetOffset</c> of a single cavity (see <see cref="ConeApexOffsetTests"/>): a
    /// cavity is a closed shell whose normals point into the hollow, it encloses a negative volume. Covered here are
    /// <c>GetOffsetParts</c>, <c>Thicken</c> of a closed shell (a solid or a cavity), and <c>GetOffset</c>,
    /// <c>Thicken</c> and <c>MakeHollow</c> of a solid which has a cavity already (hull and cavity in one shell, as a
    /// boolean operation returns it). All expected volumes are exact.
    /// </summary>
    [TestClass]
    public class CavityOffsetTests
    {
        private const double Radius = 10.0, Height = 20.0;
        private static readonly double Slant = Math.Sqrt(Radius * Radius + Height * Height);
        private static readonly double InRadius = Radius * Height / (Radius + Slant); // of the sphere inscribed in the cone

        /// <summary>A box 10 x 20 x 30, a cone (radius 10, height 20) or a sphere (radius 10), all inside (-40, 40)³.</summary>
        private static Shell Body(string kind)
        {
            switch (kind)
            {
                case "box": return Make3D.MakeBox(new GeoPoint(1, 2, 3), 10 * GeoVector.XAxis, 20 * GeoVector.YAxis, 30 * GeoVector.ZAxis).Shells[0];
                case "cone": return Make3D.MakeCone(GeoPoint.Origin, GeoVector.XAxis, Height * GeoVector.ZAxis, Radius, 0).Shells[0];
                case "sphere": return Make3D.MakeSphere(new GeoPoint(1, 2, 3), Radius).Shells[0];
                default: throw new ArgumentException(kind);
            }
        }
        private static Shell Cavity(string kind)
        {
            Shell cavity = Body(kind);
            cavity.ReverseOrientation();
            return cavity;
        }
        /// <summary>
        /// The exact volume of the offset of the solid <see cref="Body"/>. To the outside the Steiner formula of a convex
        /// body, V + S d + M d² + 4π/3 d³ (S the surface, M the integral of the mean curvature); to the inside the smaller
        /// box, the similar cone around the smaller inscribed sphere, the smaller sphere.
        /// </summary>
        private static double OffsetVolume(string kind, double d)
        {
            double sphere = 4 * Math.PI / 3 * d * d * d;
            switch (kind)
            {
                case "box":
                    if (d <= 0) return (10 + 2 * d) * (20 + 2 * d) * (30 + 2 * d);
                    return 6000.0 + 2 * (200 + 300 + 600) * d + Math.PI * 60 * d * d + sphere;
                case "cone":
                    double volume = Math.PI * Radius * Radius * Height / 3;
                    if (d <= 0) return volume * Math.Pow(1 + d / InRadius, 3);
                    double surface = Math.PI * Radius * Radius + Math.PI * Radius * Slant;
                    double meanCurvature = Math.PI * Height + Math.PI * Radius * Math.Acos(-Radius / Slant);
                    return volume + surface * d + meanCurvature * d * d + sphere;
                case "sphere": return 4 * Math.PI / 3 * Math.Pow(Radius + d, 3);
                default: throw new ArgumentException(kind);
            }
        }
        /// <summary>The cube (-40, 40)³ with the cavity <see cref="Cavity"/> in a single shell.</summary>
        private static Shell CubeWithCavity(string kind)
        {
            Shell hull = Make3D.MakeBox(new GeoPoint(-40, -40, -40), 80 * GeoVector.XAxis, 80 * GeoVector.YAxis, 80 * GeoVector.ZAxis).Shells[0];
            return Shell.MakeShell(hull.Faces.Concat(Cavity(kind).Faces).ToArray());
        }
        private static double CubeOffsetVolume(double d)
        {
            if (d <= 0) return Math.Pow(80 + 2 * d, 3);
            return 512000.0 + 6 * 6400 * d + Math.PI * 240 * d * d + 4 * Math.PI / 3 * d * d * d;
        }
        private static Shell SingleClosedShell(Shell[] shells)
        {
            Assert.AreEqual(1, shells.Length, "the number of shells");
            Assert.AreEqual(0, shells[0].OpenEdgesExceptPoles.Length, "the result has open edges");
            Assert.IsTrue(shells[0].CheckConsistency(), "the result is not consistent");
            return shells[0];
        }
        private static void AssertVolume(double expected, Shell shell, string message = "")
        {
            Assert.AreEqual(expected, shell.Volume(0.001), Math.Abs(expected) * 1e-5, message);
        }

        /// <summary>
        /// The wall between the two offsets of a closed shell. A closed shell has no open edges at which the two offsets
        /// could be connected: <c>Thicken</c> returned one of the two offsets as a solid (or nothing, or threw a
        /// <see cref="NullReferenceException"/> at the pole edges of a cone or a sphere). For a solid the wall is the
        /// outer offset with the inner offset as its cavity, for a cavity the larger cavity, filled, without the smaller
        /// one. In both cases the first distance is measured along the normals and the second against them.
        /// </summary>
        [TestMethod]
        [DataRow("box", false, 2.0, 0.0)]
        [DataRow("box", false, 0.0, 2.0)]
        [DataRow("box", false, 2.0, 1.0)]
        [DataRow("box", false, 3.0, -1.0)]
        [DataRow("box", false, -1.0, 3.0)]
        [DataRow("box", true, 2.0, 0.0)]
        [DataRow("box", true, 0.0, 2.0)]
        [DataRow("box", true, 2.0, 1.0)]
        [DataRow("box", true, 3.0, -1.0)]
        [DataRow("box", true, -1.0, 3.0)]
        [DataRow("cone", false, 2.0, 0.0)]
        [DataRow("cone", false, 0.0, 2.0)]
        [DataRow("cone", false, 2.0, 1.0)]
        [DataRow("cone", true, 2.0, 0.0)]
        [DataRow("cone", true, 0.0, 2.0)]
        [DataRow("cone", true, 2.0, 1.0)]
        [DataRow("cone", true, -1.0, 3.0)]
        [DataRow("sphere", false, 2.0, 0.0)]
        [DataRow("sphere", false, 0.0, 2.0)]
        [DataRow("sphere", false, 2.0, 1.0)]
        [DataRow("sphere", true, 2.0, 0.0)]
        [DataRow("sphere", true, 0.0, 2.0)]
        [DataRow("sphere", true, 2.0, 1.0)]
        [DataRow("sphere", true, 3.0, -1.0)]
        public void thicken_of_a_closed_shell_is_the_wall_between_its_offsets(string kind, bool cavity, double outer, double inner)
        {
            Shell shell = cavity ? Cavity(kind) : Body(kind);
            double before = shell.Volume(0.001);
            Shell wall = SingleClosedShell(shell.Thicken(outer, inner));
            // along the normals of a cavity the solid which fills it gets smaller
            double expected = cavity
                ? OffsetVolume(kind, inner) - OffsetVolume(kind, -outer)
                : OffsetVolume(kind, outer) - OffsetVolume(kind, -inner);
            AssertVolume(expected, wall);
            Assert.AreEqual(2, wall.GetConnectedFaceSets().Count, "the wall has a hull and a cavity");
            Assert.AreEqual(before, shell.Volume(0.001), Math.Abs(before) * 1e-9, "the shell itself has changed");
        }

        /// <summary>The two distances may be given in any order.</summary>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void thicken_of_a_closed_shell_does_not_depend_on_the_order_of_the_offsets(bool cavity)
        {
            Shell shell = cavity ? Cavity("box") : Body("box");
            // -3 along the normals and -1 against them: the same wall as 1 along and 3 against
            Shell wall = SingleClosedShell(shell.Thicken(-3.0, -1.0));
            double expected = cavity ? OffsetVolume("box", 3.0) - OffsetVolume("box", -1.0) : OffsetVolume("box", 1.0) - OffsetVolume("box", -3.0);
            AssertVolume(expected, wall);
        }

        /// <summary>
        /// Where one of the two offsets vanishes the wall is solid, and a wall without thickness is nothing.
        /// </summary>
        [TestMethod]
        public void thicken_of_a_closed_shell_whose_inner_offset_vanishes_is_solid()
        {
            // the sphere of radius 10 has no offset by 12 to the inside
            AssertVolume(OffsetVolume("sphere", 0.0), SingleClosedShell(Body("sphere").Thicken(0.0, 12.0)), "the solid");
            Assert.AreEqual(1, Body("sphere").Thicken(0.0, 12.0)[0].GetConnectedFaceSets().Count, "the solid has a cavity");
            // the spherical cavity is closed by an offset of 12: the wall fills it
            AssertVolume(OffsetVolume("sphere", 1.0), SingleClosedShell(Cavity("sphere").Thicken(12.0, 1.0)), "the cavity");
            Assert.AreEqual(0, Body("box").Thicken(2.0, -2.0).Length, "a wall without thickness");
            Assert.AreEqual(0, Cavity("box").Thicken(-2.0, 2.0).Length, "a wall without thickness around a cavity");
        }

        /// <summary>
        /// A solid with a cavity in a single shell: the hull is offset as a solid and the cavity as a cavity. All faces went
        /// to one boolean operation, which drops the shells of a negative volume: to the inside the result was the offset of
        /// the hull without any cavity, to the outside there was no result at all (the box and the cone, whose smaller
        /// cavity has to be trimmed).
        /// </summary>
        [TestMethod]
        [DataRow("box", 2.0)]
        [DataRow("box", -2.0)]
        [DataRow("cone", 2.0)]
        [DataRow("cone", -2.0)]
        [DataRow("sphere", 2.0)]
        [DataRow("sphere", -2.0)]
        public void the_offset_of_a_solid_with_a_cavity_offsets_the_cavity_as_a_cavity(string kind, double offset)
        {
            Shell shell = CubeWithCavity(kind);
            double before = shell.Volume(0.001);
            Shell result = SingleClosedShell(shell.GetOffset(offset));
            AssertVolume(CubeOffsetVolume(offset) - OffsetVolume(kind, -offset), result);
            Assert.AreEqual(2, result.GetConnectedFaceSets().Count, "the hull and the cavity");
            Assert.AreEqual(before, shell.Volume(0.001), Math.Abs(before) * 1e-9, "the shell itself has changed");
            Assert.AreEqual(2, shell.GetConnectedFaceSets().Count, "the shell itself has changed");
        }

        /// <summary>
        /// A cavity which the offset to the inside pushes through the offset of the hull opens a pocket. The cube
        /// (0, 20)³ with the cavity (3, 8) x (6, 14) x (6, 14), offset by -2: the hull is (2, 18)³ and the cavity, with
        /// rounded edges, begins at x = 1. Of the cavity the slice between x = 1 and x = 2 is outside: its section at
        /// the distance t from the face x = 3 of the cavity is the square 8 x 8 widened by r = sqrt(4 - t²), and
        /// the integral of 64 + 32 r + π r² from t = 1 to t = 2 is 64 + 32 (2π/3 - sqrt(3)/2) + 5π/3.
        /// </summary>
        [TestMethod]
        public void the_offset_of_a_cavity_which_reaches_the_offset_of_the_hull_opens_a_pocket()
        {
            Shell hull = Make3D.MakeBox(GeoPoint.Origin, 20 * GeoVector.XAxis, 20 * GeoVector.YAxis, 20 * GeoVector.ZAxis).Shells[0];
            Shell cavity = Make3D.MakeBox(new GeoPoint(3, 6, 6), 5 * GeoVector.XAxis, 8 * GeoVector.YAxis, 8 * GeoVector.ZAxis).Shells[0];
            cavity.ReverseOrientation();
            Shell shell = Shell.MakeShell(hull.Faces.Concat(cavity.Faces).ToArray());
            Shell result = SingleClosedShell(shell.GetOffset(-2.0));
            double grownCavity = 320.0 + 2 * (40 + 40 + 64) * 2.0 + Math.PI * 21 * 4.0 + 4 * Math.PI / 3 * 8.0;
            double outside = 64.0 + 32.0 * (2 * Math.PI / 3 - Math.Sqrt(3.0) / 2) + 5 * Math.PI / 3;
            AssertVolume(4096.0 - (grownCavity - outside), result);
            Assert.AreEqual(1, result.GetConnectedFaceSets().Count, "the cavity has not become a pocket");
        }

        /// <summary>
        /// The wall of a solid with a cavity: one part along the hull and one around the cavity (thickness 3 each, 2 into the
        /// material and 1 out of it).
        /// </summary>
        [TestMethod]
        [DataRow("box")]
        [DataRow("cone")]
        [DataRow("sphere")]
        public void thicken_of_a_solid_with_a_cavity_has_a_wall_at_the_hull_and_one_around_the_cavity(string kind)
        {
            Shell[] walls = CubeWithCavity(kind).Thicken(2.0, 1.0);
            Assert.AreEqual(2, walls.Length);
            foreach (Shell wall in walls)
            {
                Assert.AreEqual(0, wall.OpenEdgesExceptPoles.Length, "a wall has open edges");
                Assert.AreEqual(2, wall.GetConnectedFaceSets().Count, "a wall has a hull and a cavity");
            }
            double[] volumes = walls.Select(w => w.Volume(0.001)).OrderBy(v => v).ToArray();
            double atCavity = OffsetVolume(kind, 1.0) - OffsetVolume(kind, -2.0);
            double atHull = CubeOffsetVolume(2.0) - CubeOffsetVolume(-1.0);
            Assert.AreEqual(atCavity, volumes[0], atCavity * 1e-5);
            Assert.AreEqual(atHull, volumes[1], atHull * 1e-5);
        }

        /// <summary>
        /// <c>MakeHollow</c> of a solid which has a cavity already keeps the cavity as it is, like the hollow action does
        /// with the further shells of a solid: the wall follows the hull only, and the cavity inside the new hollow is a part
        /// of it. (Unchanged, but only by coincidence before: the offset of the whole shell had lost the cavity.)
        /// </summary>
        [TestMethod]
        [DataRow("box")]
        [DataRow("cone")]
        [DataRow("sphere")]
        public void make_hollow_of_a_solid_with_a_cavity_follows_the_hull(string kind)
        {
            Shell shell = CubeWithCavity(kind);
            Shell hollow = SingleClosedShell(shell.MakeHollow(Array.Empty<Face>(), 2.0));
            AssertVolume(CubeOffsetVolume(0.0) - CubeOffsetVolume(-2.0), hollow);
            Assert.AreEqual(2, hollow.GetConnectedFaceSets().Count, "the hull and one cavity");
        }

        /// <summary>
        /// <c>GetOffsetParts</c> does not need to know a cavity: its faces are those of the solid which fills the cavity
        /// for the opposite distance, turned inside out. Made larger all edges of the cavity get a fillet and the parts
        /// are a closed shell; made smaller the faces stand out and have to be trimmed, which <c>GetOffset</c> does with the
        /// solid which fills the cavity. (Characterization: this was right before.)
        /// </summary>
        [TestMethod]
        [DataRow("box", -2.0, 26)]
        [DataRow("box", 2.0, 6)]
        [DataRow("cone", -2.0, 7)]
        [DataRow("cone", 2.0, 3)]
        [DataRow("sphere", -2.0, 2)]
        [DataRow("sphere", 2.0, 2)]
        public void the_offset_parts_of_a_cavity_are_those_of_its_filling_turned_inside_out(string kind, double offset, int count)
        {
            Face[] parts = Cavity(kind).GetOffsetParts(offset, out bool connected);
            Face[] ofFilling = Body(kind).GetOffsetParts(-offset, out bool fillingConnected);
            Assert.AreEqual(count, parts.Length);
            Assert.AreEqual(ofFilling.Length, parts.Length);
            Assert.AreEqual(fillingConnected, connected);
            Assert.AreEqual(offset < 0 || kind == "sphere", connected);
            Shell shell = Shell.MakeShell(parts);
            Shell fillingShell = Shell.MakeShell(ofFilling);
            Assert.AreEqual(-fillingShell.Volume(0.001), shell.Volume(0.001), 1e-6, "the signed volume below the parts");
            if (connected)
            {
                Assert.AreEqual(0, shell.OpenEdgesExceptPoles.Length);
                AssertVolume(-OffsetVolume(kind, -offset), shell);
            }
        }

        /// <summary>The volume of the offset of a cube with the edge <paramref name="a"/> by <paramref name="d"/> (Steiner).</summary>
        private static double CubeOffsetVolume(double a, double d)
        {
            if (d <= 0) return Math.Pow(a + 2 * d, 3);
            return a * a * a + 6 * a * a * d + 3 * Math.PI * a * d * d + 4 * Math.PI / 3 * d * d * d;
        }

        /// <summary>
        /// A shell with more than one solid part: the cube (-40, 40)³ with the cavity (-35, 35)³ and in it the solid
        /// <see cref="Body"/> as an island, all in one shell. The material outside the cavity and the island are offset on
        /// their own: the offset is the offset of the hull without the offset of the cavity, and the offset of the island
        /// inside it (#682).
        /// </summary>
        [TestMethod]
        [DataRow("cone", 2.0)]
        [DataRow("cone", -2.0)]
        [DataRow("sphere", 2.0)]
        [DataRow("sphere", -2.0)]
        public void the_offset_of_an_island_in_a_cavity_is_an_island_in_the_offset_of_the_cavity(string kind, double offset)
        {
            Shell hull = Make3D.MakeBox(new GeoPoint(-40, -40, -40), 80 * GeoVector.XAxis, 80 * GeoVector.YAxis, 80 * GeoVector.ZAxis).Shells[0];
            Shell cavity = Make3D.MakeBox(new GeoPoint(-35, -35, -35), 70 * GeoVector.XAxis, 70 * GeoVector.YAxis, 70 * GeoVector.ZAxis).Shells[0];
            cavity.ReverseOrientation();
            Shell shell = Shell.MakeShell(hull.Faces.Concat(cavity.Faces).Concat(Body(kind).Faces).ToArray());
            double before = shell.Volume(0.001);
            Shell[] result = shell.GetOffset(offset);
            Assert.AreEqual(2, result.Length, "the hull with its cavity and the island");
            foreach (Shell part in result)
            {
                Assert.AreEqual(0, part.OpenEdgesExceptPoles.Length, "a part has open edges");
                Assert.IsTrue(part.CheckConsistency(), "a part is not consistent");
            }
            Shell[] bySize = result.OrderBy(s => s.GetExtent(0.0).Size).ToArray();
            AssertVolume(OffsetVolume(kind, offset), bySize[0], "the island");
            AssertVolume(CubeOffsetVolume(80, offset) - CubeOffsetVolume(70, -offset), bySize[1], "the hull with its cavity");
            Assert.AreEqual(2, bySize[1].GetConnectedFaceSets().Count, "the hull and the cavity");
            Assert.AreEqual(before, shell.Volume(0.001), Math.Abs(before) * 1e-9, "the shell itself has changed");
            Assert.AreEqual(3, shell.GetConnectedFaceSets().Count, "the shell itself has changed");
        }

        /// <summary>
        /// A shell which consists of cavities only: each one is offset as a cavity, i.e. the solid which fills it by the
        /// opposite distance, turned inside out. The box and the sphere, 30 apart (#682).
        /// </summary>
        [TestMethod]
        [DataRow(2.0)]
        [DataRow(-2.0)]
        public void the_offset_of_a_shell_of_cavities_only_is_the_offset_of_each_cavity(double offset)
        {
            Shell sphere = Make3D.MakeSphere(new GeoPoint(45, 0, 0), Radius).Shells[0];
            sphere.ReverseOrientation();
            Shell shell = Shell.MakeShell(Cavity("box").Faces.Concat(sphere.Faces).ToArray());
            Shell[] result = shell.GetOffset(offset);
            Assert.AreEqual(2, result.Length, "two cavities");
            foreach (Shell part in result)
            {
                Assert.AreEqual(0, part.OpenEdgesExceptPoles.Length, "a part has open edges");
                Assert.IsTrue(part.CheckConsistency(), "a part is not consistent");
            }
            Shell[] byX = result.OrderBy(s => s.GetExtent(0.0).GetCenter().x).ToArray();
            AssertVolume(-OffsetVolume("box", -offset), byX[0], "the box");
            AssertVolume(-OffsetVolume("sphere", -offset), byX[1], "the sphere");
        }
        /// <summary>
        /// An island which grows into the wall of its cavity becomes a part of the hull. The sphere of radius 10 at
        /// (0, 0, 23) in the cavity (-35, 35)³, offset by 2: the cavity ends at z = 33, the sphere of radius 12 reaches z = 35,
        /// and the cap of the height 2 above z = 33 is in the material of the hull (#682).
        /// </summary>
        [TestMethod]
        public void an_island_which_grows_into_the_wall_of_its_cavity_becomes_a_part_of_the_hull()
        {
            Shell hull = Make3D.MakeBox(new GeoPoint(-40, -40, -40), 80 * GeoVector.XAxis, 80 * GeoVector.YAxis, 80 * GeoVector.ZAxis).Shells[0];
            Shell cavity = Make3D.MakeBox(new GeoPoint(-35, -35, -35), 70 * GeoVector.XAxis, 70 * GeoVector.YAxis, 70 * GeoVector.ZAxis).Shells[0];
            cavity.ReverseOrientation();
            Shell island = Make3D.MakeSphere(new GeoPoint(0, 0, 23), Radius).Shells[0];
            Shell shell = Shell.MakeShell(hull.Faces.Concat(cavity.Faces).Concat(island.Faces).ToArray());
            Shell result = SingleClosedShell(shell.GetOffset(2.0));
            double islandInCavity = 4 * Math.PI / 3 * 12 * 12 * 12 - Math.PI * 2 * 2 * (3 * 12 - 2) / 3;
            AssertVolume(CubeOffsetVolume(80, 2.0) - CubeOffsetVolume(70, -2.0) + islandInCavity, result);
            Assert.AreEqual(2, result.GetConnectedFaceSets().Count, "the hull and the cavity with the island on its wall");
        }

        /// <summary>
        /// Cavities which grow into each other become one cavity. Two cubes 10³ 2 apart, as cavities, offset by -2: their
        /// fillings grow by 2 and overlap between them. At the distance t from the face of the first cube the overlap is
        /// the square 10 x 10 widened by the smaller of sqrt(4 - t²) and sqrt(4 - (2 - t)²), with rounded corners (#682).
        /// </summary>
        [TestMethod]
        public void cavities_which_grow_into_each_other_become_one_cavity()
        {
            Shell first = Make3D.MakeBox(GeoPoint.Origin, 10 * GeoVector.XAxis, 10 * GeoVector.YAxis, 10 * GeoVector.ZAxis).Shells[0];
            Shell second = Make3D.MakeBox(new GeoPoint(12, 0, 0), 10 * GeoVector.XAxis, 10 * GeoVector.YAxis, 10 * GeoVector.ZAxis).Shells[0];
            first.ReverseOrientation();
            second.ReverseOrientation();
            Shell shell = Shell.MakeShell(first.Faces.Concat(second.Faces).ToArray());
            Shell result = SingleClosedShell(shell.GetOffset(-2.0));
            double overlap = 0.0;
            const int steps = 200000;
            for (int i = 0; i < steps; i++)
            {   // the midpoint rule: the integrand is continuous, its steep ends are at t = 0 and t = 2 only
                double t = (i + 0.5) * 2.0 / steps;
                double r = Math.Min(Math.Sqrt(4 - t * t), Math.Sqrt(4 - (2 - t) * (2 - t)));
                overlap += (100 + 40 * r + Math.PI * r * r) * 2.0 / steps;
            }
            AssertVolume(-(2 * CubeOffsetVolume(10, 2.0) - overlap), result);
        }
    }
}
