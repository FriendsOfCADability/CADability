#if WINDOWS
using CADability.Attribute;
using CADability.GeoObject;
using CADability.Printing.Gdi;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Drawing;
using System.Drawing.Printing;

namespace CADability.Tests
{
    /// <summary>
    /// Where <see cref="PrintToGDI"/> puts a layout on the paper and how thick it draws its lines. The page is a bitmap of an
    /// A4 sheet at 100 pixels per inch: the graphics of a bitmap counts in pixels, which here are the hundredths of an inch
    /// of a printer page, so one pixel is 0.254 mm.
    /// </summary>
    [TestClass]
    public class PrintToGdiTests
    {
        private const double MmPerPixel = 0.254;
        private const int PageWidth = 827, PageHeight = 1169; // A4 in hundredths of an inch

        /// <summary>
        /// Prints <paramref name="model"/> 1:1 on an A4 layout as a print preview does: the graphics starts in the corner
        /// of the paper.
        /// </summary>
        private static Bitmap PrintPreviewPage(Project project, Model model)
        {
            Layout layout = new Layout(project) { Name = "Test", PaperWidth = 210, PaperHeight = 297 };
            project.AddLayout(layout);
            Projection projection = new Projection(Projection.StandardProjection.FromTop);
            projection.SetPlacement(1.0, 0.0, 0.0); // 1 mm in the model is 1 mm on the paper, the origin in the lower left corner
            layout.AddPatch(model, projection, null);
            Bitmap page = new Bitmap(PageWidth, PageHeight);
            using (Graphics graphics = Graphics.FromImage(page))
            using (PrintDocument document = new PrintDocument { PrintController = new PreviewPrintController() })
            {
                graphics.Clear(Color.White);
                Rectangle bounds = new Rectangle(0, 0, PageWidth, PageHeight);
                new PrintToGDI(new LayoutView(layout, project)).OnPrintPage(document, new PrintPageEventArgs(graphics, bounds, bounds, new PageSettings()));
            }
            return page;
        }

        private static Line AddLine(Model model, double x1, double y1, double x2, double y2, LineWidth width = null)
        {
            Line line = Line.Construct();
            line.SetTwoPoints(new GeoPoint(x1, y1, 0), new GeoPoint(x2, y2, 0));
            line.ColorDef = new ColorDef("black", Color.Black);
            if (width != null) line.LineWidth = width;
            model.Add(line);
            return line;
        }

        private static bool IsDark(Bitmap page, int x, int y) => page.GetPixel(x, y).GetBrightness() < 0.5f;

        /// <summary>
        /// The number of dark pixels in column <paramref name="x"/> around <paramref name="yMm"/> (mm from the bottom of the
        /// paper): the thickness of a horizontal line there.
        /// </summary>
        private static int DarkPixelsInColumn(Bitmap page, double xMm, double yMm)
        {
            int x = (int)(xMm / MmPerPixel);
            int y = (int)((297 - yMm) / MmPerPixel);
            int count = 0;
            for (int i = y - 20; i <= y + 20; i++) if (IsDark(page, x, i)) count++;
            return count;
        }

        [TestMethod]
        public void ALineWithoutLineWidthIsAThinLine()
        {
            // it was printed one millimetre thick, four pixels here
            Project project = Project.CreateSimpleProject();
            Model model = project.GetActiveModel();
            AddLine(model, 20, 150, 190, 150);
            using (Bitmap page = PrintPreviewPage(project, model))
            {
                int thickness = DarkPixelsInColumn(page, 105, 150);
                Assert.IsTrue(thickness >= 1 && thickness <= 2, "a line without line width is " + thickness + " pixels thick");
            }
        }

        [TestMethod]
        public void ALineWidthIsTheWidthOnThePaper()
        {
            Project project = Project.CreateSimpleProject();
            Model model = project.GetActiveModel();
            AddLine(model, 20, 150, 190, 150, new LineWidth("2 mm", 2.0));
            using (Bitmap page = PrintPreviewPage(project, model))
            {
                int thickness = DarkPixelsInColumn(page, 105, 150); // 2 mm are 7.9 pixels
                Assert.IsTrue(thickness >= 7 && thickness <= 9, "a line of 2 mm is " + thickness + " pixels thick");
            }
        }

        [TestMethod]
        public void TheGlyphsOfAStrokeFontAreThinLines()
        {
            // the glyphs have no line width; they were printed as one millimetre wide bars
            Project project = Project.CreateSimpleProject();
            Model model = project.GetActiveModel();
            Text text = Text.Construct();
            text.Font = "Hershey Simplex";
            text.Location = new GeoPoint(100, 150, 0);
            text.LineDirection = GeoVector.XAxis;
            text.GlyphDirection = GeoVector.YAxis;
            text.TextSize = 10; // after the directions: the length of the glyph direction is the size
            text.TextString = "-";
            text.ColorDef = new ColorDef("black", Color.Black);
            model.Add(text);
            BoundingRect extent = text.GetExtent(new Projection(Projection.StandardProjection.FromTop), ExtentPrecision.Exact);
            GeoPoint2D center = extent.GetCenter();
            using (Bitmap page = PrintPreviewPage(project, model))
            {
                int thickness = DarkPixelsInColumn(page, center.x, center.y);
                Assert.IsTrue(thickness >= 1 && thickness <= 2, "the stroke of a glyph is " + thickness + " pixels thick");
            }
        }

        [TestMethod]
        public void APreviewIsDrawnFromTheCornerOfThePaper()
        {
            Project project = Project.CreateSimpleProject();
            Model model = project.GetActiveModel();
            AddLine(model, 10, 10, 10, 287); // 10 mm from the left edge, 39.4 pixels
            using (Bitmap page = PrintPreviewPage(project, model))
            {
                int y = PageHeight / 2, x = 0;
                while (x < PageWidth && !IsDark(page, x, y)) x++;
                Assert.AreEqual(10 / MmPerPixel, x, 1.5);
            }
            using (PrintDocument preview = new PrintDocument { PrintController = new PreviewPrintController() })
            using (Bitmap bitmap = new Bitmap(10, 10))
            using (Graphics graphics = Graphics.FromImage(bitmap))
            {
                Rectangle bounds = new Rectangle(0, 0, PageWidth, PageHeight);
                Assert.AreEqual(PointF.Empty, GdiPrinting.GraphicsOrigin(preview, new PrintPageEventArgs(graphics, bounds, bounds, new PageSettings())));
            }
        }

        [TestMethod]
        public void APrinterPageStartsAtTheHardMargins()
        {
            // the Canon GX6500 starts printing 13 and 19 hundredths of an inch from the corner of an A4 sheet; a frame
            // 10 mm from the upper left corner must stay there, not move by 3.3 and 4.8 mm to the right and down
            using (System.Drawing.Drawing2D.Matrix paperToPage = GdiPrinting.PaperToPage(297, new PointF(13, 19)))
            {
                PointF[] corner = { new PointF(10, 287) };
                paperToPage.TransformPoints(corner);
                Assert.AreEqual(10 / MmPerPixel - 13, corner[0].X, 0.01);
                Assert.AreEqual(10 / MmPerPixel - 19, corner[0].Y, 0.01);
            }
        }
    }
}
#endif
