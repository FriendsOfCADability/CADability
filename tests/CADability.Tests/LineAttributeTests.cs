using CADability.Attribute;
using CADability.GeoObject;
using System.Drawing;

namespace CADability.Tests
{
    /// <summary>
    /// An object without line width or line pattern is painted with neither, whatever was painted before it. Line, Polyline,
    /// Ellipse, BSpline and GeneralCurve set them only when they had one, so such an object kept the width and pattern of the
    /// object painted before: on the screen, in display lists and in prints.
    /// </summary>
    [TestClass]
    public class LineAttributeTests
    {
        /// <summary>Records the line width and pattern in force at every curve painted.</summary>
        private class RecordingPaintTo3D : IPaintTo3D
        {
            private LineWidth lineWidth;
            private LinePattern linePattern;
            public readonly List<(LineWidth width, LinePattern pattern)> Curves = new List<(LineWidth, LinePattern)>();

            public PaintCapabilities Capabilities { get; set; } = PaintCapabilities.Standard;
            public void SetLineWidth(LineWidth lineWidth) { this.lineWidth = lineWidth; }
            public void SetLinePattern(LinePattern pattern) { linePattern = pattern; }
            public void Polyline(GeoPoint[] points) { Curves.Add((lineWidth, linePattern)); }
            public void Arc(GeoPoint center, GeoVector majorAxis, GeoVector minorAxis, double startParameter, double sweepParameter) { Curves.Add((lineWidth, linePattern)); }
            public void Nurbs(GeoPoint[] poles, double[] weights, double[] knots, int degree) { Curves.Add((lineWidth, linePattern)); }

            #region unused IPaintTo3D members
            public bool PaintSurfaces => true;
            public bool PaintEdges => true;
            public bool PaintSurfaceEdges { get; set; } = true;
            public bool UseLineWidth { get; set; } = true;
            public double Precision { get; set; } = 0.01;
            public double PixelToWorld => 1.0;
            public bool SelectMode { get; set; }
            public Color SelectColor { get; set; }
            public bool DelayText { get; set; }
            public bool DelayAll { get; set; }
            public bool TriangulateText { get; set; } = true;
            public bool DontRecalcTriangulation { get; set; }
            public IDisposable FacesBehindEdgesOffset => null;
            public bool IsBitmap => false;

            public void MakeCurrent() { }
            public void SetColor(Color color, int lockColor = 0) { }
            public void AvoidColor(Color color) { }
            public void FilledPolyline(GeoPoint[] points) { }
            public void Points(GeoPoint[] points, float size, PointSymbol pointSymbol) { }
            public void Triangle(GeoPoint[] vertex, GeoVector[] normals, int[] indextriples) { }
            public void PrepareText(string fontName, string textString, FontStyle fontStyle) { }
            public void PreparePointSymbol(PointSymbol pointSymbol) { }
            public void PrepareIcon(Bitmap icon) { }
            public void PrepareBitmap(Bitmap bitmap, int xoffset, int yoffset) { }
            public void PrepareBitmap(Bitmap bitmap) { }
            public void RectangularBitmap(Bitmap bitmap, GeoPoint location, GeoVector directionWidth, GeoVector directionHeight) { }
            public void Text(GeoVector lineDirection, GeoVector glyphDirection, GeoPoint location, string fontName, string textString, FontStyle fontStyle, CADability.GeoObject.Text.AlignMode alignment, CADability.GeoObject.Text.LineAlignMode lineAlignment) { }
            public void List(IPaintTo3DList paintThisList) { }
            public void SelectedList(IPaintTo3DList paintThisList, int wobbleRadius) { }
            public void Line2D(int sx, int sy, int ex, int ey) { }
            public void Line2D(PointF p1, PointF p2) { }
            public void FillRect2D(PointF p1, PointF p2) { }
            public void Point2D(int x, int y) { }
            public void DisplayIcon(GeoPoint p, Bitmap icon) { }
            public void DisplayBitmap(GeoPoint p, Bitmap bitmap) { }
            public void SetProjection(Projection projection, BoundingCube boundingCube) { }
            public void Clear(Color background) { }
            public void Resize(int width, int height) { }
            public void OpenList(string name = null) { }
            public IPaintTo3DList CloseList() => null;
            public IPaintTo3DList MakeList(List<IPaintTo3DList> sublists) => null;
            public void OpenPath() { }
            public void ClosePath(Color color) { }
            public void CloseFigure() { }
            public void FreeUnusedLists() { }
            public void UseZBuffer(bool use) { }
            public void Blending(bool on) { }
            public void FinishPaint() { }
            public void PaintFaces(PaintTo3D.PaintMode paintMode) { }
            public void Dispose() { }
            public void PushState() { }
            public void PopState() { }
            public void PushMultModOp(ModOp insertion) { }
            public void PopModOp() { }
            public void SetClip(Rectangle clipRectangle) { }
            #endregion
        }

        private static readonly LineWidth wide = new LineWidth("2 mm", 2.0);
        private static readonly LinePattern dashed = new LinePattern("dashed", 5.0, 2.0);

        private static IGeoObject LineWith(LineWidth lineWidth, LinePattern linePattern)
        {
            Line line = Line.Construct();
            line.SetTwoPoints(new GeoPoint(0, 0, 0), new GeoPoint(100, 0, 0));
            line.LineWidth = lineWidth;
            line.LinePattern = linePattern;
            return line;
        }

        /// <summary>The curves of every kind that paints itself with a line width and a pattern, without either.</summary>
        private static IEnumerable<IGeoObject> CurvesWithoutWidthAndPattern()
        {
            yield return LineWith(null, null);
            Polyline polyline = Polyline.Construct();
            polyline.SetPoints(new[] { new GeoPoint(0, 10, 0), new GeoPoint(50, 20, 0), new GeoPoint(100, 10, 0) }, false);
            yield return polyline;
            Ellipse circle = Ellipse.Construct();
            circle.SetCirclePlaneCenterRadius(Plane.XYPlane, new GeoPoint(50, 50, 0), 20);
            yield return circle;
            BSpline bspline = BSpline.Construct();
            bspline.ThroughPoints(new[] { new GeoPoint(0, 80, 0), new GeoPoint(30, 100, 0), new GeoPoint(60, 80, 0), new GeoPoint(100, 100, 0) }, 3, false);
            yield return bspline;
        }

        [TestMethod]
        public void ACurveWithoutLineWidthDoesNotKeepTheWidthOfTheCurveBefore()
        {
            foreach (PaintCapabilities capabilities in new[] { PaintCapabilities.Standard, PaintCapabilities.Standard | PaintCapabilities.CanDoArcs })
            {
                foreach (IGeoObject curve in CurvesWithoutWidthAndPattern())
                {
                    RecordingPaintTo3D paintTo3D = new RecordingPaintTo3D { Capabilities = capabilities };
                    LineWith(wide, dashed).PaintTo3D(paintTo3D);
                    int before = paintTo3D.Curves.Count;
                    curve.PaintTo3D(paintTo3D);
                    Assert.IsTrue(paintTo3D.Curves.Count > before, curve.GetType().Name + " painted nothing");
                    for (int i = before; i < paintTo3D.Curves.Count; ++i)
                    {
                        Assert.IsNull(paintTo3D.Curves[i].width, curve.GetType().Name + " was painted with the line width of the line before");
                        Assert.IsNull(paintTo3D.Curves[i].pattern, curve.GetType().Name + " was painted with the line pattern of the line before");
                    }
                }
            }
        }

        [TestMethod]
        public void ACurveIsPaintedWithItsOwnLineWidthAndPattern()
        {
            foreach (IGeoObject curve in CurvesWithoutWidthAndPattern())
            {
                (curve as ILineWidth).LineWidth = wide;
                (curve as ILinePattern).LinePattern = dashed;
                RecordingPaintTo3D paintTo3D = new RecordingPaintTo3D();
                LineWith(null, null).PaintTo3D(paintTo3D);
                int before = paintTo3D.Curves.Count;
                curve.PaintTo3D(paintTo3D);
                for (int i = before; i < paintTo3D.Curves.Count; ++i)
                {
                    Assert.AreSame(wide, paintTo3D.Curves[i].width, curve.GetType().Name);
                    Assert.AreSame(dashed, paintTo3D.Curves[i].pattern, curve.GetType().Name);
                }
            }
        }
    }
}
