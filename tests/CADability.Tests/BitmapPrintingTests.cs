using CADability.GeoObject;
using CADability.Printing.Gdi;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CADability.Tests
{
    /// <summary>
    /// How finely <see cref="GdiPrinting"/> asks a bitmap renderer to approximate curves when it prints a patch of a layout as
    /// a bitmap (<see cref="GdiPrinting.BitmapPrecision"/>). Plain arithmetic, so these tests also run without GDI+.
    /// </summary>
    [TestClass]
    public class BitmapPrintingTests
    {
        private static LayoutPatch Patch(double modelSize, double scale)
        {
            Project project = Project.CreateSimpleProject();
            Model model = project.GetActiveModel();
            if (modelSize > 0)
            {
                Line line = Line.Construct();
                line.SetTwoPoints(new GeoPoint(0, 0, 0), new GeoPoint(modelSize, 0, 0));
                model.Add(line);
            }
            Layout layout = new Layout(project) { Name = "Test", PaperWidth = 210, PaperHeight = 297 };
            project.AddLayout(layout);
            Projection projection = new Projection(Projection.StandardProjection.FromTop);
            projection.SetPlacement(scale, 0.0, 0.0);
            layout.AddPatch(model, projection, null);
            return layout.Patches[0];
        }

        [TestMethod]
        public void ACurveDeviatesAtMostFiveHundredthsOfAMillimetreOnThePaper()
        {
            // a drawing of 300 mm at 1:1: a thousandth of it, 0.3 mm, printed circles with corners
            Assert.AreEqual(0.05, GdiPrinting.BitmapPrecision(Patch(300, 1.0)), 1e-9);
            // 3 m at 1:10: 0.05 mm on the paper are 0.5 mm in the model
            Assert.AreEqual(0.5, GdiPrinting.BitmapPrecision(Patch(3000, 0.1)), 1e-9);
        }

        [TestMethod]
        public void ASmallModelKeepsItsThousandth()
        {
            // a part of 20 mm enlarged 1:1 still gets a thousandth of its size, which is finer
            Assert.AreEqual(0.02, GdiPrinting.BitmapPrecision(Patch(20, 1.0)), 1e-9);
        }

        [TestMethod]
        public void AnEmptyModelGetsAPositivePrecision()
        {
            // a precision of zero would make the curves of the renderer endless
            Assert.AreEqual(0.05, GdiPrinting.BitmapPrecision(Patch(0, 1.0)), 1e-9);
        }
    }
}
