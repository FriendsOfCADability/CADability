using CADability;
using CADability.Curve2D;
using CADability.GeoObject;
using CADability.Shapes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CADability.Tests
{
    /// <summary>
    /// <c>ShellExtensions.Thicken</c> of an open shell (a sheet): the solid between the offset by the first distance
    /// along the normals and the offset by the second distance against them, closed along the open edges by the faces
    /// which the normals of the sheet sweep there. All expected volumes are exact. For the closed shells see
    /// <see cref="CavityOffsetTests"/>.
    /// </summary>
    [TestClass]
    public class ThickenOpenShellTests
    {
        private const double R = 10.0, H = 20.0; // of the cylinder, the cone and the sphere
        private static readonly double L = Math.Sqrt(R * R + H * H); // the slant height of the cone

        /// <summary>The faces of a solid without those which <paramref name="remove"/> selects, as an open shell.</summary>
        private static Shell Without(Solid solid, Func<Face, bool> remove)
        {
            Face[] faces = solid.Shells[0].Faces.Where(f => !remove(f)).Select(f => f.Clone() as Face).ToArray();
            Shell[] sewn = Make3D.SewFaces(faces);
            Assert.AreEqual(1, sewn.Length, "the test shell");
            return sewn[0];
        }
        private static bool IsPlaneWithNormal(Face face, GeoVector normal)
        {
            return face.Surface is PlaneSurface && Precision.SameNotOppositeDirection(face.Surface.GetNormal(face.Domain.GetCenter()), normal);
        }
        private static Face PlanarFace(params GeoPoint2D[] polygon)
        {
            return Face.MakeFace(new PlaneSurface(Plane.XYPlane), new SimpleShape(Polygon(polygon)));
        }
        private static Border Polygon(params GeoPoint2D[] polygon)
        {
            ICurve2D[] lines = new ICurve2D[polygon.Length];
            for (int i = 0; i < polygon.Length; i++) lines[i] = new Line2D(polygon[i], polygon[(i + 1) % polygon.Length]);
            return new Border(lines);
        }

        /// <summary>
        /// The sheets:
        /// <list type="bullet">
        /// <item>rectangle: 10 x 20 in the plane z = 0, normal +z</item>
        /// <item>L: an L-shaped planar sheet (a concave corner in its outline), area 300</item>
        /// <item>holed: a rectangle 30 x 20 with a circular hole of radius 5</item>
        /// <item>angle: two rectangles 10 x 20 and 15 x 20 which meet at a right angle, normals into the angle</item>
        /// <item>vee: two rectangles 10 x 20 which meet at an angle of 45°, normals into the angle</item>
        /// <item>step: three rectangles 10 x 20 as a step, so that each side has a convex and a concave edge</item>
        /// <item>pyramid: the four sides of a pyramid with a square base, without the base, normals to the outside</item>
        /// <item>skew pyramid: the same with the apex not above the centre of the base</item>
        /// <item>box: the box 10 x 20 x 30 without its top, normals to the outside</item>
        /// <item>cup: the cylinder of radius 10 and height 20 without its top</item>
        /// <item>tube: only the mantle of that cylinder</item>
        /// <item>patch: a quarter of that mantle, a single cylindrical face</item>
        /// <item>cone: the mantle of the cone of radius 10 and height 20, with its apex</item>
        /// <item>hemisphere: the upper half of a sphere of radius 10, with its pole</item>
        /// <item>half cone, quarter cone: the half (y ≥ 0) and the quarter (x, y ≥ 0) of the mantle of the cone, the
        /// border runs through the apex</item>
        /// <item>quarter sphere, octant: the half (y ≥ 2) and the quarter (x ≥ 1, y ≥ 2) of the hemisphere, the border
        /// runs through the pole</item>
        /// </list>
        /// </summary>
        private static Shell Sheet(string kind)
        {
            switch (kind)
            {
                case "rectangle":
                    return Shell.MakeShell(new[] { PlanarFace(new GeoPoint2D(0, 0), new GeoPoint2D(10, 0), new GeoPoint2D(10, 20), new GeoPoint2D(0, 20)) });
                case "L":
                    return Shell.MakeShell(new[] { PlanarFace(new GeoPoint2D(0, 0), new GeoPoint2D(20, 0), new GeoPoint2D(20, 10), new GeoPoint2D(10, 10), new GeoPoint2D(10, 20), new GeoPoint2D(0, 20)) });
                case "holed":
                    {
                        Border outline = Polygon(new GeoPoint2D(0, 0), new GeoPoint2D(30, 0), new GeoPoint2D(30, 20), new GeoPoint2D(0, 20));
                        Border hole = Border.MakeCircle(new GeoPoint2D(12, 9), 5);
                        return Shell.MakeShell(new[] { Face.MakeFace(new PlaneSurface(Plane.XYPlane), new SimpleShape(outline, hole)) });
                    }
                case "angle":
                    {
                        Solid box = Make3D.MakeBox(GeoPoint.Origin, 10 * GeoVector.XAxis, 20 * GeoVector.YAxis, 15 * GeoVector.ZAxis);
                        Shell angle = Without(box, f => !IsPlaneWithNormal(f, -GeoVector.ZAxis) && !IsPlaneWithNormal(f, -GeoVector.XAxis));
                        angle.ReverseOrientation(); // the normals point into the angle
                        return angle;
                    }
                case "vee":
                    {
                        Face Rectangle(GeoVector u, GeoVector v, double width, double height) => Face.MakeFace(new PlaneSurface(new Plane(GeoPoint.Origin, u, v)),
                            new SimpleShape(Polygon(new GeoPoint2D(0, 0), new GeoPoint2D(width, 0), new GeoPoint2D(width, height), new GeoPoint2D(0, height))));
                        // the normals x × y = +z and y × (1, 0, 1) = (1, 0, -1) point into the angle
                        Shell[] vee = Make3D.SewFaces(new[] { Rectangle(GeoVector.XAxis, GeoVector.YAxis, 10, 20), Rectangle(GeoVector.YAxis, new GeoVector(1, 0, 1).Normalized, 20, 10) });
                        Assert.AreEqual(1, vee.Length, "the test shell");
                        Face first = vee[0].Faces[0];
                        GeoPoint2D uv = first.Domain.GetCenter();
                        if (first.Surface.GetNormal(uv) * (new GeoPoint(5, 10, 2) - first.Surface.PointAt(uv)) < 0) vee[0].ReverseOrientation();
                        return vee[0];
                    }
                case "step":
                    {
                        Face Rectangle(GeoPoint corner, GeoVector across) => Face.MakeFace(new PlaneSurface(new Plane(corner, across, GeoVector.YAxis)),
                            new SimpleShape(Polygon(new GeoPoint2D(0, 0), new GeoPoint2D(10, 0), new GeoPoint2D(10, 20), new GeoPoint2D(0, 20))));
                        Shell[] step = Make3D.SewFaces(new[] { Rectangle(new GeoPoint(0, 0, 0), GeoVector.XAxis), Rectangle(new GeoPoint(10, 0, 0), GeoVector.ZAxis), Rectangle(new GeoPoint(10, 0, 10), GeoVector.XAxis) });
                        Assert.AreEqual(1, step.Length, "the test shell");
                        return step[0];
                    }
                case "pyramid":
                case "skew pyramid":
                    {
                        GeoPoint[] p = Pyramid(kind);
                        Face[] sides = new Face[4];
                        for (int i = 0; i < 4; i++) sides[i] = Face.MakeFace(p[i], p[(i + 1) % 4], p[4]);
                        Shell[] pyramid = Make3D.SewFaces(sides);
                        Assert.AreEqual(1, pyramid.Length, "the test shell");
                        Face first = pyramid[0].Faces[0];
                        GeoPoint2D uv = first.Domain.GetCenter();
                        if (first.Surface.GetNormal(uv) * (first.Surface.PointAt(uv) - new GeoPoint(0, 0, 3)) < 0) pyramid[0].ReverseOrientation();
                        return pyramid[0];
                    }
                case "box":
                    return Without(Make3D.MakeBox(new GeoPoint(1, 2, 3), 10 * GeoVector.XAxis, 20 * GeoVector.YAxis, 30 * GeoVector.ZAxis), f => IsPlaneWithNormal(f, GeoVector.ZAxis));
                case "cup":
                    return Without(Make3D.MakeCylinder(new GeoPoint(1, 2, 3), R * GeoVector.XAxis, H * GeoVector.ZAxis), f => IsPlaneWithNormal(f, GeoVector.ZAxis));
                case "tube":
                    return Without(Make3D.MakeCylinder(new GeoPoint(1, 2, 3), R * GeoVector.XAxis, H * GeoVector.ZAxis), f => f.Surface is PlaneSurface);
                case "patch":
                    {
                        Shell tube = Sheet("tube");
                        Face biggest = tube.Faces.OrderBy(f => f.Domain.Width).Last();
                        ISurface surface = biggest.Surface.Clone();
                        BoundingRect domain = biggest.Domain;
                        bool uIsAngle = surface.IsUPeriodic;
                        if (uIsAngle) domain.Right = domain.Left + Math.PI / 2;
                        else domain.Top = domain.Bottom + Math.PI / 2;
                        return Shell.MakeShell(new[] { Face.MakeFace(surface, domain) });
                    }
                case "cone":
                    return Without(Make3D.MakeCone(GeoPoint.Origin, GeoVector.XAxis, H * GeoVector.ZAxis, R, 0), f => f.Surface is PlaneSurface);
                case "hemisphere":
                    {
                        Solid sphere = Make3D.MakeSphere(new GeoPoint(1, 2, 3), R);
                        Solid upper = Make3D.MakeBox(new GeoPoint(-20, -20, 3), 40 * GeoVector.XAxis, 40 * GeoVector.YAxis, 40 * GeoVector.ZAxis);
                        Solid[] half = Make3D.Intersection(sphere, upper);
                        Assert.AreEqual(1, half.Length, "the half sphere");
                        return Without(half[0], f => f.Surface is PlaneSurface);
                    }
                case "half cone":
                    return Part(Make3D.MakeCone(GeoPoint.Origin, GeoVector.XAxis, H * GeoVector.ZAxis, R, 0), new GeoPoint(-20, 0, -20));
                case "quarter cone":
                    return Part(Make3D.MakeCone(GeoPoint.Origin, GeoVector.XAxis, H * GeoVector.ZAxis, R, 0), new GeoPoint(0, 0, -20));
                case "quarter sphere":
                    return Part(Make3D.MakeSphere(new GeoPoint(1, 2, 3), R), new GeoPoint(-20, 2, 3));
                case "octant":
                    return Part(Make3D.MakeSphere(new GeoPoint(1, 2, 3), R), new GeoPoint(1, 2, 3));
                default: throw new ArgumentException(kind);
            }
        }
        /// <summary>
        /// The curved faces of the part of <paramref name="solid"/> in the box from <paramref name="corner"/> 40 along
        /// each axis: the border runs through the apex of the cone or the pole of the sphere.
        /// </summary>
        private static Shell Part(Solid solid, GeoPoint corner)
        {
            Solid box = Make3D.MakeBox(corner, 40 * GeoVector.XAxis, 40 * GeoVector.YAxis, 40 * GeoVector.ZAxis);
            Solid[] part = Make3D.Intersection(solid, box);
            Assert.AreEqual(1, part.Length, "the part");
            return Without(part[0], f => f.Surface is PlaneSurface);
        }
        /// <summary>The corners of the base and the apex of a pyramid with a square base; the apex of the skew one is not above the centre.</summary>
        private static GeoPoint[] Pyramid(string kind)
        {
            GeoPoint apex = kind == "pyramid" ? new GeoPoint(0, 0, 12) : new GeoPoint(4, 2, 12);
            return new[] { new GeoPoint(-10, -10, 0), new GeoPoint(10, -10, 0), new GeoPoint(10, 10, 0), new GeoPoint(-10, 10, 0), apex };
        }
        /// <summary>
        /// The volume which the mantle of a pyramid sweeps when it moves by <paramref name="s"/> to the outside (Steiner):
        /// a prism on each face, a sector of a cylinder along each edge between two faces (the angle between their
        /// normals), which ends square at the base, and at the apex the sector of a sphere which the normals span.
        /// </summary>
        private static double PyramidSweptOutside(string kind, double s)
        {
            GeoPoint[] p = Pyramid(kind);
            GeoVector[] normals = new GeoVector[4];
            double volume = 0.0;
            for (int i = 0; i < 4; i++)
            {
                GeoVector cross = (p[(i + 1) % 4] - p[i]) ^ (p[4] - p[i]);
                volume += cross.Length / 2 * s;
                normals[i] = cross.Normalized;
            }
            double angles = 0.0;
            for (int i = 0; i < 4; i++)
            {
                GeoVector n = normals[i], before = normals[(i + 3) % 4], after = normals[(i + 1) % 4];
                // the edge between the faces i and i + 1 ends in the corner i + 1 of the base
                volume += Math.Acos(n * after) / 2 * s * s * (p[4] | p[(i + 1) % 4]);
                // the angle of the spherical polygon of the normals at this normal
                GeoVector toBefore = before - (before * n) * n, toAfter = after - (after * n) * n;
                angles += Math.Acos(toBefore.Normalized * toAfter.Normalized);
            }
            return volume + (angles - 2 * Math.PI) / 3 * s * s * s;
        }
        /// <summary>
        /// The volume which the mantle of a pyramid sweeps when it moves by <paramref name="d"/> to the inside: the union
        /// of a prism under each face, which ends square to its face, without what reaches through the opposite faces
        /// near the apex. Where two faces run into each other the prisms overlap; at the corners of the base the prism
        /// of one face reaches beyond the line where the offsets of the two faces meet, because each ends square to its
        /// own face, and along the base the prisms reach below it. So it is the union of the prisms in the solid pyramid
        /// and below its base.
        /// </summary>
        private static double PyramidSweptInside(string kind, double d)
        {
            GeoPoint[] p = Pyramid(kind);
            List<ConvexVolume.HalfSpace> solid = new List<ConvexVolume.HalfSpace> { new ConvexVolume.HalfSpace(-GeoVector.ZAxis, 0.0) };
            for (int i = 0; i < 4; i++)
            {
                GeoVector n = (p[(i + 1) % 4] - p[i]) ^ (p[4] - p[i]); // to the outside
                solid.Add(new ConvexVolume.HalfSpace(n, n * (p[i] - GeoPoint.Origin)));
            }
            ConvexVolume.HalfSpace[] belowBase = { new ConvexVolume.HalfSpace(GeoVector.ZAxis, 0.0) };
            ConvexVolume.HalfSpace[][] prisms = Enumerable.Range(0, 4).Select(i => ConvexVolume.Prism(p[i], p[(i + 1) % 4], p[4], -d, 0.0)).ToArray();
            double inside = ConvexVolume.UnionVolume(prisms.Select(prism => prism.Concat(solid).ToArray()).ToList());
            double below = ConvexVolume.UnionVolume(prisms.Select(prism => prism.Concat(belowBase).ToArray()).ToList());
            return inside + below;
        }
        /// <summary>The volume of the solid of revolution of a polygon in the (r, z) half plane around the z axis.</summary>
        private static double Revolved(params (double r, double z)[] polygon)
        {
            double sum = 0.0;
            for (int i = 0; i < polygon.Length; i++)
            {
                (double r1, double z1) = polygon[i];
                (double r2, double z2) = polygon[(i + 1) % polygon.Length];
                sum += (r1 * z2 - r2 * z1) * (r1 + r2);
            }
            return Math.Abs(sum) * Math.PI / 3.0;
        }
        /// <summary>
        /// The signed volume which the sheet sweeps when it moves by <paramref name="s"/> along its normals (negative:
        /// against them): the union of a prism over each face, which ends square to its face, and of the roundings along the
        /// edges and at the vertices on the convex side, without what passes through the sheet to its other side (the
        /// prism of a face of the vee or near the apex of a pyramid). The wall between two offsets is the difference of
        /// two of these.
        /// </summary>
        private static double Swept(string kind, double s)
        {
            double d = Math.Abs(s);
            switch (kind)
            {
                case "rectangle": return 200.0 * s;
                case "L": return 300.0 * s;
                case "holed": return (600.0 - 25.0 * Math.PI) * s;
                case "angle": // along the normals into the angle, where the prisms over the faces of the widths 10 and 15 overlap, against them around the edge of the length 20
                    return s >= 0 ? 500.0 * s - 20.0 * Math.Min(s, 10.0) * Math.Min(s, 15.0) : -(500.0 * d + Math.PI / 4 * d * d * 20.0);
                case "vee": // into the angle the prisms, each without a triangle d²/2 beyond the other face, overlap in a parallelogram √2 d²; outside around the edge a sector of 135°
                    return s >= 0 ? 20.0 * (20.0 * s - (1 + Math.Sqrt(2)) * s * s) : -(400.0 * d + 3 * Math.PI / 8 * d * d * 20.0);
                case "step": return 600.0 * s + (s >= 0 ? 1 : -1) * (Math.PI / 4 - 1) * 20.0 * s * s;
                case "pyramid":
                case "skew pyramid": return s >= 0 ? PyramidSweptOutside(kind, s) : -PyramidSweptInside(kind, d);
                case "box": // 5 faces, 4 edges of the length 30 and 4 of the total length 60, 4 corners
                    return s >= 0 ? 2000.0 * s + Math.PI / 4 * s * s * 180.0 + 2.0 / 3.0 * Math.PI * s * s * s
                        : -(6000.0 - Math.Max(10 - 2 * d, 0.0) * Math.Max(20 - 2 * d, 0.0) * Math.Max(30 - d, 0.0)); // what is left of the inside
                case "cup": // the bottom, the mantle and a quarter of a torus (Pappus)
                    return s >= 0 ? Math.PI * R * R * s + Math.PI * ((R + s) * (R + s) - R * R) * H + 2 * Math.PI * (R + 4 * s / (3 * Math.PI)) * Math.PI * s * s / 4
                        : -(Math.PI * R * R * H - Math.PI * (R - d) * (R - d) * (H - d));
                case "tube": return Math.PI * ((R + s) * (R + s) - R * R) * H;
                case "patch": return Math.PI / 4 * ((R + s) * (R + s) - R * R) * H;
                case "cone": // the normal is (H, R) / L in (r, z); to the outside the cap at the apex is a spherical sector
                    return s >= 0 ? Revolved((R, 0), (R + s * H / L, s * R / L), (s * H / L, H + s * R / L), (0, H)) + 2 * Math.PI / 3 * (1 - R / L) * s * s * s
                        : -Revolved((R, 0), (0, H), (0, H - d * L / R), (R - d * H / L, -d * R / L));
                case "hemisphere": return 2 * Math.PI / 3 * (Math.Pow(R + s, 3) - R * R * R);
                // cut by planes through the axis: the normals along the cut lie in these planes, so the wall is cut there too
                case "half cone": return Swept("cone", s) / 2;
                case "quarter cone": return Swept("cone", s) / 4;
                case "quarter sphere": return Swept("hemisphere", s) / 2;
                case "octant": return Swept("hemisphere", s) / 4;
                default: throw new ArgumentException(kind);
            }
        }
        private static Shell SingleSolid(Shell[] shells, string message)
        {
            Assert.IsNotNull(shells, message);
            Assert.AreEqual(1, shells.Length, "the number of shells " + message);
            Shell wall = shells[0];
            Assert.AreEqual(0, wall.OpenEdgesExceptPoles.Length, "the result has open edges " + message);
            Assert.IsTrue(wall.CheckConsistency(), "the result is not consistent " + message);
            foreach (Edge edge in wall.Edges)
            {   // every edge is on both of its faces
                if (edge.Curve3D == null) continue;
                foreach (Face face in new[] { edge.PrimaryFace, edge.SecondaryFace })
                {
                    for (int i = 0; i <= 4; i++)
                    {
                        GeoPoint p = edge.Curve3D.PointAt(i / 4.0);
                        Assert.IsTrue((face.Surface.PointAt(face.Surface.PositionOf(p)) | p) < 1e-5, "an edge is not on its face " + message);
                    }
                }
            }
            return wall;
        }

        /// <summary>
        /// The wall of an open shell. Before, only the cup thickened to the outside was right: the other shells had no
        /// result, several small solids, or a <see cref="NullReferenceException"/> at the pole of the cone. Where the
        /// offsets are trimmed at an edge which reaches the border, the wall ended at the line where the two offsets
        /// meet instead of square to each face (#683): too small inside the pyramid, no result inside the skew pyramid,
        /// where the side faces of two faces did not meet, and none for a wall thicker than a face is wide (the angle
        /// and the box at 12 and 6).
        /// </summary>
        [TestMethod]
        [DataRow("rectangle", 2.0, 0.0)]
        [DataRow("rectangle", 0.0, 2.0)]
        [DataRow("rectangle", 1.0, 1.5)]
        [DataRow("rectangle", 3.0, -1.0)]
        [DataRow("rectangle", -1.0, 3.0)]
        [DataRow("L", 2.0, 0.0)]
        [DataRow("L", 0.0, 2.0)]
        [DataRow("L", 1.0, 1.5)]
        [DataRow("holed", 2.0, 0.0)]
        [DataRow("holed", 1.0, 1.5)]
        [DataRow("angle", 2.0, 0.0)]
        [DataRow("angle", 0.0, 2.0)]
        [DataRow("angle", 2.0, 1.0)]
        [DataRow("angle", 3.0, -1.0)]
        [DataRow("angle", -1.0, 3.0)]
        [DataRow("angle", 12.0, 0.0)]
        [DataRow("angle", 12.0, 3.0)]
        [DataRow("vee", 2.0, 0.0)]
        [DataRow("vee", 4.0, 0.0)]
        [DataRow("vee", 0.0, 2.0)]
        [DataRow("vee", 2.0, 1.0)]
        [DataRow("vee", 3.0, -1.0)]
        [DataRow("step", 2.0, 0.0)]
        [DataRow("step", 0.0, 2.0)]
        [DataRow("step", 2.0, 1.0)]
        [DataRow("step", 3.0, -1.0)]
        [DataRow("pyramid", 2.0, 0.0)]
        [DataRow("pyramid", 0.0, 1.0)]
        [DataRow("pyramid", 0.0, 2.0)]
        [DataRow("pyramid", 2.0, 1.0)]
        [DataRow("pyramid", 1.0, 2.0)]
        [DataRow("pyramid", 3.0, -1.0)]
        [DataRow("pyramid", -1.0, 3.0)]
        [DataRow("skew pyramid", 2.0, 0.0)]
        [DataRow("skew pyramid", 0.0, 1.0)]
        [DataRow("skew pyramid", 0.0, 2.0)]
        [DataRow("skew pyramid", 2.0, 1.0)]
        [DataRow("skew pyramid", 3.0, -1.0)]
        [DataRow("skew pyramid", -1.0, 3.0)]
        [DataRow("box", 2.0, 0.0)]
        [DataRow("box", 0.0, 2.0)]
        [DataRow("box", 2.0, 1.0)]
        [DataRow("box", 3.0, -1.0)]
        [DataRow("box", -1.0, 3.0)]
        [DataRow("box", 0.0, 6.0)]
        [DataRow("box", 2.0, 6.0)]
        [DataRow("cup", 2.0, 0.0)]
        [DataRow("cup", 0.0, 2.0)]
        [DataRow("cup", 2.0, 1.0)]
        [DataRow("tube", 2.0, 0.0)]
        [DataRow("tube", 0.0, 2.0)]
        [DataRow("tube", 2.0, 1.0)]
        [DataRow("tube", 3.0, -1.0)]
        [DataRow("patch", 2.0, 0.0)]
        [DataRow("patch", 0.0, 2.0)]
        [DataRow("patch", 2.0, 1.0)]
        [DataRow("patch", -1.0, 3.0)]
        [DataRow("cone", 2.0, 0.0)]
        [DataRow("cone", 0.0, 2.0)]
        [DataRow("cone", 2.0, 1.0)]
        [DataRow("cone", 3.0, -1.0)]
        [DataRow("hemisphere", 2.0, 0.0)]
        [DataRow("hemisphere", 0.0, 2.0)]
        [DataRow("hemisphere", 2.0, 1.0)]
        [DataRow("hemisphere", -1.0, 3.0)]
        [DataRow("half cone", 2.0, 0.0)]
        [DataRow("half cone", 0.0, 2.0)]
        [DataRow("half cone", 2.0, 1.0)]
        [DataRow("half cone", 3.0, -1.0)]
        [DataRow("quarter cone", 2.0, 0.0)]
        [DataRow("quarter cone", 0.0, 2.0)]
        [DataRow("quarter cone", 2.0, 1.0)]
        [DataRow("quarter cone", 3.0, -1.0)]
        [DataRow("quarter sphere", 2.0, 0.0)]
        [DataRow("quarter sphere", 0.0, 2.0)]
        [DataRow("quarter sphere", 2.0, 1.0)]
        [DataRow("quarter sphere", -1.0, 3.0)]
        [DataRow("octant", 2.0, 0.0)]
        [DataRow("octant", 0.0, 2.0)]
        [DataRow("octant", 2.0, 1.0)]
        [DataRow("octant", -1.0, 3.0)]
        public void thicken_of_an_open_shell_is_one_solid_with_the_volume_of_the_wall(string kind, double outer, double inner)
        {
            Shell sheet = Sheet(kind);
            int faces = sheet.Faces.Length, openEdges = sheet.OpenEdgesExceptPoles.Length;
            string message = $"({kind}, {outer}, {inner})";
            Shell wall = SingleSolid(sheet.Thicken(outer, inner), message);
            double expected = Swept(kind, outer) - Swept(kind, -inner);
            Assert.AreEqual(expected, wall.Volume(0.001), expected * 1e-5, "the volume " + message);
            Assert.AreEqual(1, wall.GetConnectedFaceSets().Count, "the wall is a single part " + message);
            Assert.AreEqual(faces, sheet.Faces.Length, "the sheet has changed " + message);
            Assert.AreEqual(openEdges, sheet.OpenEdgesExceptPoles.Length, "the sheet has changed " + message);
        }

        /// <summary>The exact volumes of the reference: a box, two overlapping boxes, the prism over a triangle.</summary>
        [TestMethod]
        public void the_reference_volumes_of_convex_polyhedra_are_right()
        {
            ConvexVolume.HalfSpace[] Box(double x0, double x1, double y0, double y1, double z0, double z1) => new[]
            {
                new ConvexVolume.HalfSpace(GeoVector.XAxis, x1), new ConvexVolume.HalfSpace(-GeoVector.XAxis, -x0),
                new ConvexVolume.HalfSpace(GeoVector.YAxis, y1), new ConvexVolume.HalfSpace(-GeoVector.YAxis, -y0),
                new ConvexVolume.HalfSpace(GeoVector.ZAxis, z1), new ConvexVolume.HalfSpace(-GeoVector.ZAxis, -z0),
            };
            Assert.AreEqual(6.0, ConvexVolume.Volume(Box(0, 1, 0, 2, 0, 3)), 1e-9);
            // a plane given twice counts once
            Assert.AreEqual(6.0, ConvexVolume.Volume(Box(0, 1, 0, 2, 0, 3).Concat(Box(0, 1, 0, 2, 0, 3))), 1e-9);
            Assert.AreEqual(8.0 + 8.0 - 1.0, ConvexVolume.UnionVolume(new[] { Box(0, 2, 0, 2, 0, 2), Box(1, 3, 1, 3, 1, 3) }), 1e-9);
            // the right triangle with the legs 3 and 4, 2 deep, on either side of it
            Assert.AreEqual(12.0, ConvexVolume.Volume(ConvexVolume.Prism(GeoPoint.Origin, new GeoPoint(3, 0, 0), new GeoPoint(0, 4, 0), -1.0, 1.0)), 1e-9);
        }

        /// <summary>The two distances may be given in any order: the wall is between the same two offsets.</summary>
        [TestMethod]
        [DataRow("box")]
        [DataRow("angle")]
        public void the_order_of_the_distances_does_not_matter(string kind)
        {
            // the offsets at -3 and +1 along the normals, given the wrong way round
            Shell wall = SingleSolid(Sheet(kind).Thicken(-3.0, -1.0), kind);
            double expected = Swept(kind, 1.0) - Swept(kind, -3.0);
            Assert.AreEqual(expected, wall.Volume(0.001), expected * 1e-5);
        }

        /// <summary>
        /// No wall: both distances name the same offset, or the offset does not exist because the faces vanish (a
        /// cylinder or a sphere moved to the inside by its radius or more). There is no result and no exception.
        /// </summary>
        [TestMethod]
        [DataRow("rectangle", 2.0, -2.0)]
        [DataRow("box", 0.0, 0.0)]
        [DataRow("patch", 0.0, 10.0)]
        [DataRow("patch", 0.0, 12.0)]
        [DataRow("tube", 2.0, 15.0)]
        [DataRow("hemisphere", 0.0, 10.0)]
        [DataRow("hemisphere", 1.0, 12.0)]
        [DataRow("cup", 0.0, 12.0)]
        public void no_wall_is_no_result(string kind, double outer, double inner)
        {
            Shell[] walls = Sheet(kind).Thicken(outer, inner);
            Assert.IsNotNull(walls);
            Assert.AreEqual(0, walls.Length, $"({kind}, {outer}, {inner})");
        }
    }
}
