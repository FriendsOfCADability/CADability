using CADability.Attribute;
using CADability.GeoObject;
using System.Drawing;
using System.Reflection;
using System.Text;
using FontStyle = CADability.Substitutes.FontStyle;
using Icon = CADability.GeoObject.Icon;

namespace CADability.Tests
{
    /// <summary>
    /// Since version 2.0 the kernel does not reference System.Drawing.Common: images are <see cref="RasterImage"/>s, the style
    /// of a text is <see cref="CADability.Substitutes.FontStyle"/>, and everything that needs GDI+ (printing, graphics paths,
    /// decoding images) is in the package CADability.Printing.Gdi; the Win32 and OpenGL bindings are in CADability.Forms. The
    /// style of a text is written as before, so that 1.x reads it.
    /// </summary>
    [TestClass]
    public class KernelWithoutGdiTests
    {
        // a PNG of 3 x 2 pixels
        private static readonly byte[] Png3x2 = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAMAAAACCAIAAAASFvFNAAAAEklEQVR4nGP4z8DAwMDAwMAAABTeAf8BSXq6AAAAAElFTkSuQmCC");

        [TestMethod]
        public void TheKernelDoesNotReferenceSystemDrawingCommon()
        {
            string[] referenced = typeof(Project).Assembly.GetReferencedAssemblies().Select(a => a.Name).ToArray();
            CollectionAssert.DoesNotContain(referenced, "System.Drawing.Common");
        }

        [TestMethod]
        public void TheKernelCallsNoNativeLibrary()
        {
            // the bindings of gdi32, opengl32, user32 and kernel32 (Gdi, Gl, Glu, Wgl, User, Kernel) are internal to
            // CADability.Forms since version 2.0
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            string[] imports = typeof(Project).Assembly.GetTypes()
                .SelectMany(t => t.GetMethods(all))
                .Where(m => (m.Attributes & MethodAttributes.PinvokeImpl) != 0)
                .Select(m => m.DeclaringType.FullName + "." + m.Name)
                .ToArray();
            Assert.AreEqual(0, imports.Length, string.Join(", ", imports));
            Assert.IsNull(typeof(Project).Assembly.GetType("CADability.Gl"));
            Assert.IsNull(typeof(Project).Assembly.GetType("CADability.Gdi"));
        }

        [TestMethod]
        public void TheFontStyleHasTheValuesOfSystemDrawing()
        {
            // the values are written into files and compared with those of GDI+ in CADability.Forms
            Assert.AreEqual(0, (int)FontStyle.Regular);
            Assert.AreEqual(1, (int)FontStyle.Bold);
            Assert.AreEqual(2, (int)FontStyle.Italic);
            Assert.AreEqual(4, (int)FontStyle.Underline);
            Assert.AreEqual(8, (int)FontStyle.Strikeout);
        }

        [TestMethod]
        public void TheStyleOfATextIsWrittenAsCADability1xWritesItAndReadBack()
        {
            Project project = Project.CreateSimpleProject();
            Text text = Text.Construct();
            text.Set(new GeoVector(10, 0, 0), new GeoVector(0, 10, 0), GeoPoint.Origin, "Arial", "Abc", FontStyle.Bold | FontStyle.Italic, Text.AlignMode.Baseline, Text.LineAlignMode.Left);
            project.GetActiveModel().Add(text);
            MemoryStream written = new MemoryStream();
            project.WriteToJson(written);
            string json = Encoding.UTF8.GetString(written.ToArray());
            // a property of a known enum type is written as the plain name of the value, which CADability 1.x parses into
            // System.Drawing.FontStyle: the values and names of both enums are the same
            Assert.IsTrue(json.Contains("\"FontStyle\":\"Bold, Italic\""), "the value as CADability 1.x writes and reads it");
            Assert.IsFalse(json.Contains("CADability.Substitutes.FontStyle"));

            Project read = Project.ReadFromJson(new MemoryStream(written.ToArray()));
            Text readText = read.GetActiveModel().AllObjects.OfType<Text>().Single();
            Assert.IsTrue(readText.Bold);
            Assert.IsTrue(readText.Italic);
            Assert.IsFalse(readText.Underline);
        }

        [TestMethod]
        public void SystemDrawingFontStyleIsResolvedToTheSubstitute()
        {
            Assert.AreEqual("CADability.Substitutes.FontStyle", RenamedTypes.Resolve("System.Drawing.FontStyle"));
            Assert.AreEqual("System.Drawing.FontStyle", RenamedTypes.NameToWrite(typeof(FontStyle)));
        }

        [TestMethod]
        public void ARasterImageKnowsSizeAndFormatAndCopiesItsBytes()
        {
            byte[] data = (byte[])Png3x2.Clone();
            RasterImage image = new RasterImage(data);
            Assert.AreEqual((3, 2), (image.Width, image.Height));
            Assert.AreEqual("png", image.Format);
            data[20] = 0xFF; // changing the array afterwards does not change the image
            CollectionAssert.AreEqual(Png3x2, image.GetData());
            image.GetData()[20] = 0xFF; // nor does changing what it returns
            CollectionAssert.AreEqual(Png3x2, image.GetData());
            using (Stream stream = image.OpenRead())
            {
                Assert.IsFalse(stream.CanWrite);
                Assert.AreEqual(Png3x2.Length, stream.Length);
            }
        }

        [TestMethod]
        public void ARasterImageIsMadeOfAKnownImageFormatOnly()
        {
            Assert.ThrowsException<ArgumentNullException>(() => new RasterImage(null));
            Assert.ThrowsException<ArgumentException>(() => new RasterImage(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }));
            Assert.ThrowsException<ArgumentException>(() => new RasterImage(Png3x2.Take(16).ToArray()), "a header that ends before the size");
        }

        [TestMethod]
        public void AnIconIsPaintedWithTheSameImageEachTime()
        {
            Icon icon = Icon.Construct();
            icon.Set(Png3x2, new GeoPoint(1, 2, 3), 0, 0);
            RecordingPaint paint = new RecordingPaint();
            icon.PrePaintTo3D(paint);
            icon.PaintTo3D(paint);
            icon.PaintTo3D(paint);
            Assert.AreEqual(1, paint.Prepared.Count);
            Assert.AreEqual(2, paint.Displayed.Count);
            Assert.AreSame(paint.Prepared[0], paint.Displayed[0]);
            Assert.AreSame(paint.Displayed[0], paint.Displayed[1]);
            Assert.AreEqual((3, 2), (paint.Displayed[0].Width, paint.Displayed[0].Height));
        }

        [TestMethod]
        [DataRow("#a0b", 255, 0xAA, 0x00, 0xBB)]
        [DataRow("#a0b8", 0x88, 0xAA, 0x00, 0xBB)]
        [DataRow("#A1B2C3", 255, 0xA1, 0xB2, 0xC3)]
        [DataRow("#a1b2c380", 0x80, 0xA1, 0xB2, 0xC3)]
        public void SvgHexColorsAreParsedWithoutGdi(string text, int a, int r, int g, int b)
        {
            System.Drawing.Color color = ImportSVG.ParseSvgColor(text);
            Assert.AreEqual((a, r, g, b), ((int)color.A, (int)color.R, (int)color.G, (int)color.B));
        }

        [TestMethod]
        [DataRow("#12")]
        [DataRow("#12345")]
        [DataRow("#ggg")]
        public void AMalformedSvgHexColorThrows(string text)
        {
            Assert.ThrowsException<FormatException>(() => ImportSVG.ParseSvgColor(text));
        }

        /// <summary>
        /// Records the images an <see cref="Icon"/> hands to the paint interface; everything else is ignored.
        /// </summary>
        private class RecordingPaint : IPaintTo3D
        {
            public List<RasterImage> Prepared { get; } = new List<RasterImage>();
            public List<RasterImage> Displayed { get; } = new List<RasterImage>();
            public void PrepareBitmap(RasterImage bitmap, int xoffset, int yoffset) { Prepared.Add(bitmap); }
            public void DisplayBitmap(GeoPoint p, RasterImage bitmap) { Displayed.Add(bitmap); }

            public bool PaintSurfaces => true;
            public bool PaintEdges => true;
            public bool PaintSurfaceEdges { get; set; }
            public bool UseLineWidth { get; set; }
            public double Precision { get; set; }
            public double PixelToWorld => 1.0;
            public bool SelectMode { get; set; }
            public Color SelectColor { get; set; }
            public bool DelayText { get; set; }
            public bool DelayAll { get; set; }
            public bool TriangulateText { get; set; }
            public bool DontRecalcTriangulation { get; set; }
            public PaintCapabilities Capabilities => PaintCapabilities.Standard;
            public bool IsBitmap => false;
            public void MakeCurrent() { }
            public void SetColor(Color color, int lockColor = 0) { }
            public void AvoidColor(Color color) { }
            public void SetLineWidth(LineWidth lineWidth) { }
            public void SetLinePattern(LinePattern pattern) { }
            public void Polyline(GeoPoint[] points) { }
            public void FilledPolyline(GeoPoint[] points) { }
            public void Points(GeoPoint[] points, float size, PointSymbol pointSymbol) { }
            public void Triangle(GeoPoint[] vertex, GeoVector[] normals, int[] indextriples) { }
            public void PrepareText(string fontName, string textString, FontStyle fontStyle) { }
            public void PreparePointSymbol(PointSymbol pointSymbol) { }
            public void PrepareIcon(RasterImage icon) { }
            public void PrepareBitmap(RasterImage bitmap) { }
            public void RectangularBitmap(RasterImage bitmap, GeoPoint location, GeoVector directionWidth, GeoVector directionHeight) { }
            public void Text(GeoVector lineDirection, GeoVector glyphDirection, GeoPoint location, string fontName, string textString, FontStyle fontStyle, Text.AlignMode alignment, Text.LineAlignMode lineAlignment) { }
            public void List(IPaintTo3DList paintThisList) { }
            public void SelectedList(IPaintTo3DList paintThisList, int wobbleRadius) { }
            public void Nurbs(GeoPoint[] poles, double[] weights, double[] knots, int degree) { }
            public void Line2D(int sx, int sy, int ex, int ey) { }
            public void Line2D(PointF p1, PointF p2) { }
            public void FillRect2D(PointF p1, PointF p2) { }
            public void Point2D(int x, int y) { }
            public void DisplayIcon(GeoPoint p, RasterImage icon) { }
            public void SetProjection(Projection projection, BoundingBox boundingBox) { }
            public void Clear(Color background) { }
            public void Resize(int width, int height) { }
            public void OpenList(string name = null) { }
            public IPaintTo3DList CloseList() => null;
            public IPaintTo3DList MakeList(List<IPaintTo3DList> sublists) => null;
            public void OpenPath() { }
            public void ClosePath(Color color) { }
            public void CloseFigure() { }
            public void Arc(GeoPoint center, GeoVector majorAxis, GeoVector minorAxis, double startParameter, double sweepParameter) { }
            public void FreeUnusedLists() { }
            public void UseZBuffer(bool use) { }
            public void Blending(bool on) { }
            public void FinishPaint() { }
            public void PaintFaces(PaintTo3D.PaintMode paintMode) { }
            public IDisposable FacesBehindEdgesOffset => null;
            public void Dispose() { }
            public void PushState() { }
            public void PopState() { }
            public void PushMultModOp(ModOp insertion) { }
            public void PopModOp() { }
            public void SetClip(Rectangle clipRectangle) { }
        }
    }
}
