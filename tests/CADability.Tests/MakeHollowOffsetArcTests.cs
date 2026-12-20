using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using CADability.Curve2D;
using CADability.GeoObject;
using CADability.Tests.BRep;

namespace CADability.Tests
{
    /// <summary>
    /// The offset of a cone moves its 2d curves into the (u,v) system of the offset cone. An arc at a constant height
    /// of the cone becomes a line there, and that line has to stay a <see cref="Line2D"/> (ShapeIt 1e99c97): a
    /// <see cref="BSpline2D"/> approximating it makes a 3d curve that only interpolates its knots and leaves the
    /// surface between them, by up to 0.05 on the cones of HollowBug1. CADability's boolean operation copes with
    /// that in HollowBug1, ShapeIt's missed intersections there.
    /// </summary>
    [TestClass]
    public class MakeHollowOffsetArcTests
    {
        private static string CaseFile(string name, [CallerFilePath] string thisFile = "")
            => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(thisFile)!, "Files", "BRep", name + ".cdb.json");

        private static readonly MethodInfo offsetCurve2D = typeof(ShellExtensions).GetMethod("OffsetCurve2D", BindingFlags.NonPublic | BindingFlags.Static)!;

        [TestMethod]
        public void HollowBug1_TheOffsetCurvesOfTheConesLieOnTheOffsetCones()
        {
            BRepCase testCase = BRepCaseReader.Read(CaseFile("HollowBug1"));
            Assert.IsTrue(testCase.IsRunnable, string.Join("; ", testCase.Problems));
            Assert.IsNotNull(offsetCurve2D, "ShellExtensions.OffsetCurve2D not found");
            // the shell MakeHollow offsets: the open faces pushed out by the wall thickness. PushPull recomputes the edges
            // between the planes and the cones, which then have ProjectedCurves on the cones
            Dictionary<Face, Face> clonedFaces = new Dictionary<Face, Face>();
            Shell pushedShell = testCase.Operands[0].Clone(null, null, clonedFaces);
            Assert.IsTrue(pushedShell.PushPull(testCase.OpenFaces.Select(f => clonedFaces[f]), testCase.Parameter));
            double maxDistance = 0.0;
            int curves = 0;
            foreach (Face face in pushedShell.Faces.Where(f => f.Surface is ConicalSurface))
            {
                ISurface offsetSurface = ((ConicalSurface)face.Surface).GetOffsetSurface(-testCase.Parameter, out ModOp2D toOffsetUv);
                Assert.IsNotNull(offsetSurface);
                foreach (Edge edge in face.AllEdges)
                {
                    ICurve2D c2d = (ICurve2D)offsetCurve2D.Invoke(null, new object[] { edge, face, toOffsetUv, offsetSurface })!;
                    ICurve c3d = offsetSurface.Make3dCurve(c2d);
                    if (c3d == null) continue;
                    ++curves;
                    for (int i = 0; i <= 32; i++)
                    {
                        GeoPoint p = c3d.PointAt(i / 32.0);
                        maxDistance = Math.Max(maxDistance, offsetSurface.PointAt(offsetSurface.PositionOf(p)) | p);
                    }
                }
            }
            Assert.IsTrue(curves > 0, "no edges on the cones");
            Assert.IsTrue(maxDistance < 1e-6, $"an offset curve is {maxDistance} away from its offset cone");
        }
    }
}
