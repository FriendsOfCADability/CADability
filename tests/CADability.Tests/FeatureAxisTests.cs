using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using CADability.GeoObject;

namespace CADability.Tests
{
    /// <summary>
    /// <see cref="Shell.FeatureAxis"/>: every face with a surface of revolution belongs to exactly one axis line, and faces
    /// with the same axis whose axial extents overlap or touch share one line.
    /// </summary>
    [TestClass]
    public class FeatureAxisTests
    {
        private static string FileOfTests([CallerFilePath] string path = "") => path;

        private static string BRepFile(string name) => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(FileOfTests())!, "Files", "BRep", name + ".cdb.json");

        private static Face[] FacesOf(IGeoObject axis) => (Face[])axis.UserData.GetData("CADability.AxisOf");

        /// <summary>
        /// The common checks: each face of revolution is covered by exactly one axis, the line is a line on the axis of
        /// each of its faces, and no two axes could have been merged.
        /// </summary>
        private static void AssertValidAxes(Shell shell)
        {
            GeoObjectList axes = shell.FeatureAxis;
            HashSet<Face> revolutionFaces = new HashSet<Face>(shell.Faces.Where(f => f.Surface is ISurfaceOfRevolution));
            List<Face> covered = new List<Face>();
            foreach (IGeoObject go in axes)
            {
                Assert.IsInstanceOfType(go, typeof(Line), "an axis is a line");
                Line line = (Line)go;
                Face[] faces = FacesOf(line);
                Assert.IsNotNull(faces, "the axis knows its faces");
                Assert.IsTrue(faces.Length > 0, "the axis has at least one face");
                foreach (Face face in faces)
                {
                    Axis ax = (face.Surface as ISurfaceOfRevolution)!.Axis;
                    Assert.IsTrue(ax.Distance(line.StartPoint) < 1e-6 && ax.Distance(line.EndPoint) < 1e-6, "the line is on the axis of its faces");
                }
                covered.AddRange(faces);
            }
            Assert.AreEqual(covered.Count, covered.Distinct().Count(), "no face belongs to two axes");
            Assert.IsTrue(revolutionFaces.SetEquals(covered), "every face of revolution has an axis");
            for (int i = 0; i < axes.Count; i++)
            {
                for (int j = i + 1; j < axes.Count; j++)
                {
                    Line l1 = (Line)axes[i], l2 = (Line)axes[j];
                    if (!Precision.SameAxis(new Axis(l1.StartPoint, l1.StartDirection), new Axis(l2.StartPoint, l2.StartDirection))) continue;
                    GeoVector dir = l1.StartDirection.Normalized;
                    double a = (l2.StartPoint - l1.StartPoint) * dir, b = (l2.EndPoint - l1.StartPoint) * dir;
                    Assert.IsTrue(Math.Max(a, b) < 0.0 || Math.Min(a, b) > l1.Length, "two overlapping axes on the same line should have been merged");
                }
            }
        }

        [TestMethod]
        public void a_cylinder_has_one_axis()
        {
            Solid cylinder = Make3D.MakeCylinder(GeoPoint.Origin, 10 * GeoVector.XAxis, 30 * GeoVector.ZAxis);
            Shell shell = cylinder.Shells[0];
            AssertValidAxes(shell);
            Assert.AreEqual(1, shell.FeatureAxis.Count, "the faces of the cylinder share one axis");
            Line axis = (Line)shell.FeatureAxis[0];
            Assert.IsTrue(axis.Length > 30.0, "the axis covers the height of the cylinder and a little more");
        }

        [TestMethod]
        public void fillets_of_a_box_have_their_own_axes()
        {
            Solid box = Make3D.MakeBox(GeoPoint.Origin, 40 * GeoVector.XAxis, 60 * GeoVector.YAxis, 20 * GeoVector.ZAxis);
            Edge[] bottom = box.Shells[0].Edges.Where(e => Math.Abs(e.Curve3D.StartPoint.z) < 1e-6 && Math.Abs(e.Curve3D.EndPoint.z) < 1e-6).ToArray();
            Shell? shell = box.Shells[0].RoundEdges(bottom, 8.0);
            Assert.IsNotNull(shell, "the bottom edges could not be rounded");
            AssertValidAxes(shell);
            Assert.AreEqual(4, shell.FeatureAxis.Count, "four fillets along four different axes");
        }

        [TestMethod]
        public void RoundEdgesBug1_has_axes()
        {
            Project project = Project.ReadFromFile(BRepFile("RoundEdgesBug1"), "cdb");
            Assert.IsNotNull(project, "the file is read");
            List<Shell> shells = new List<Shell>();
            foreach (IGeoObject go in project.GetActiveModel().AllObjects)
            {
                if (go is Solid solid) shells.AddRange(solid.Shells);
                else if (go is Shell sh) shells.Add(sh);
            }
            Assert.IsTrue(shells.Count > 0, "the file contains shells");
            int revolutionFaces = 0, axes = 0;
            foreach (Shell shell in shells)
            {
                AssertValidAxes(shell);
                revolutionFaces += shell.Faces.Count(f => f.Surface is ISurfaceOfRevolution);
                axes += shell.FeatureAxis.Count;
                foreach (IGeoObject ax in shell.FeatureAxis)
                {
                    Line l = (Line)ax;
                    Console.WriteLine($"axis {l.StartPoint} -> {l.EndPoint}, faces: {string.Join(", ", FacesOf(l).Select(f => f.Surface.GetType().Name))}");
                }
            }
            Assert.IsTrue(revolutionFaces >= 4, "two cylinders and two tori");
            Assert.AreEqual(1, axes, "the part is rotationally symmetric: all cylinders and tori share the z-axis");
        }
    }
}
