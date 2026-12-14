using CADability.Curve2D;
using CADability.Shapes;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace CADability.Printing.Gdi
{
    /// <summary>
    /// Conversions of CADability's 2d geometry to GDI+: curves, borders and shapes to a <see cref="GraphicsPath"/>, a
    /// <see cref="ModOp2D"/> to a <see cref="Matrix"/>. Up to version 1.x these were members of the classes themselves; since
    /// 2.0 the kernel does not reference System.Drawing.Common, and the conversions live here.
    /// </summary>
    public static class GdiGeometry
    {
        /// <summary>
        /// Appends <paramref name="curve"/> to a GDI+ graphics path, for drawing, filling or clipping. Lines, arcs and
        /// polylines are added exactly (in single precision), ellipses as cardinal splines through points in steps of
        /// 10°, all other curves as polylines.
        /// </summary>
        /// <param name="curve">The curve to add</param>
        /// <param name="path">The graphics path to append to</param>
        /// <param name="forward">true: in the direction of the curve, false: reversed</param>
        public static void AddToGraphicsPath(this ICurve2D curve, GraphicsPath path, bool forward)
        {
            switch (curve)
            {
                case Line2D line:
                    {
                        GeoPoint2D sp = forward ? line.StartPoint : line.EndPoint;
                        GeoPoint2D ep = forward ? line.EndPoint : line.StartPoint;
                        path.AddLine((float)sp.x, (float)sp.y, (float)ep.x, (float)ep.y);
                    }
                    break;
                case Arc2D arc: // before Circle2D, of which it is derived
                    {
                        double start = new Angle(arc.StartParameter).Degree;
                        double sweep = arc.SweepAngle.Degree;
                        if (!forward)
                        {
                            start += sweep;
                            sweep = -sweep;
                        }
                        path.AddArc((float)(arc.Center.x - arc.Radius), (float)(arc.Center.y - arc.Radius), (float)(2 * arc.Radius),
                            (float)(2 * arc.Radius), (float)start, (float)sweep);
                    }
                    break;
                case Circle2D circle:
                    // an arc rather than AddEllipse, so that the direction counts in FillMode.Winding
                    path.AddArc((float)(circle.Center.x - circle.Radius), (float)(circle.Center.y - circle.Radius), (float)(2 * circle.Radius),
                        (float)(2 * circle.Radius), 0.0f, forward ? 360.0f : -360.0f);
                    break;
                case EllipseArc2D ellipseArc: // before Ellipse2D, of which it is derived
                    {
                        int n = (int)Math.Round(Math.Abs(ellipseArc.Sweep) / Math.PI * 18);
                        path.AddCurve(PointsOf(ellipseArc, Math.Max(n, 2), forward));
                    }
                    break;
                case Ellipse2D ellipse:
                    path.AddCurve(PointsOf(ellipse, 36, forward));
                    break;
                case Polyline2D polyline:
                    {
                        GeoPoint2D[] vertex = polyline.Vertex;
                        if (forward)
                        {
                            for (int i = 1; i < vertex.Length; ++i)
                                path.AddLine((float)vertex[i - 1].x, (float)vertex[i - 1].y, (float)vertex[i].x, (float)vertex[i].y);
                        }
                        else
                        {
                            for (int i = vertex.Length - 1; i > 0; --i)
                                path.AddLine((float)vertex[i].x, (float)vertex[i].y, (float)vertex[i - 1].x, (float)vertex[i - 1].y);
                        }
                    }
                    break;
                case Path2D path2D:
                    {
                        ICurve2D[] subCurves = path2D.SubCurves;
                        if (forward)
                        {
                            for (int i = 0; i < subCurves.Length; ++i) subCurves[i].AddToGraphicsPath(path, true);
                        }
                        else
                        {
                            for (int i = subCurves.Length - 1; i >= 0; --i) subCurves[i].AddToGraphicsPath(path, false);
                        }
                    }
                    break;
                case BSpline2D bspline:
                    path.AddLines(PointsOf(bspline, bspline.Poles.Length * 4 + 1, forward));
                    break;
                default:
                    path.AddLines(PointsOf(curve, 32, forward));
                    break;
            }
        }
        /// <summary>
        /// n+1 points of the curve at equidistant parameters from 0 to 1, the last one exactly the end point.
        /// </summary>
        private static PointF[] PointsOf(ICurve2D curve, int n, bool forward)
        {
            PointF[] points = new PointF[n + 1];
            for (int i = 0; i < n; ++i)
            {
                GeoPoint2D p = curve.PointAt((double)i / n);
                points[i] = new PointF((float)p.x, (float)p.y);
            }
            GeoPoint2D endPoint = curve.EndPoint;
            points[n] = new PointF((float)endPoint.x, (float)endPoint.y);
            if (!forward) Array.Reverse(points);
            return points;
        }
        /// <summary>
        /// Appends the segments of <paramref name="border"/> to a GDI+ graphics path, e.g. for filling or clipping. With
        /// <paramref name="counterClockWise"/> false the segments are added in reverse order and direction, which is how
        /// the holes of a <see cref="SimpleShape"/> are added so that they stay unfilled.
        /// </summary>
        /// <param name="border">The border to add</param>
        /// <param name="path">The graphics path to append to</param>
        /// <param name="counterClockWise">true: add in the direction of the border, false: add reversed</param>
        public static void AddToGraphicsPath(this Border border, GraphicsPath path, bool counterClockWise)
        {
            ICurve2D[] segments = border.Segments;
            if (counterClockWise)
            {
                for (int i = 0; i < segments.Length; ++i) segments[i].AddToGraphicsPath(path, true);
            }
            else
            {
                for (int i = segments.Length - 1; i >= 0; --i) segments[i].AddToGraphicsPath(path, false);
            }
        }
        /// <summary>
        /// Appends <paramref name="shape"/> to a GDI+ graphics path: the outline counterclockwise, the holes clockwise, each
        /// as a figure of its own.
        /// </summary>
        /// <param name="shape">The shape to add</param>
        /// <param name="path">The graphics path to append to</param>
        public static void AddToGraphicsPath(this SimpleShape shape, GraphicsPath path)
        {
            shape.Outline.AddToGraphicsPath(path, true);
            path.CloseFigure();
            foreach (Border hole in shape.Holes)
            {
                hole.AddToGraphicsPath(path, false);
                path.CloseFigure();
            }
        }
        /// <summary>
        /// Converts <paramref name="shape"/> to a GDI+ graphics path for drawing or clipping, with
        /// <see cref="FillMode.Alternate"/>.
        /// </summary>
        /// <param name="shape">The shape to convert</param>
        /// <returns>A new graphics path, which the caller disposes</returns>
        public static GraphicsPath CreateGraphicsPath(this CompoundShape shape)
        {
            GraphicsPath res = new GraphicsPath();
            foreach (SimpleShape simpleShape in shape.SimpleShapes) simpleShape.AddToGraphicsPath(res);
            return res;
        }
        /// <summary>
        /// Converts <paramref name="modOp"/> to a GDI+ matrix with the same coefficients (in single precision), e.g. to apply
        /// it when drawing with GDI+.
        /// </summary>
        /// <param name="modOp">The modification to convert</param>
        /// <returns>A new matrix, which the caller disposes</returns>
        public static Matrix ToGdiMatrix(this ModOp2D modOp)
        {
            double[,] m = modOp.Matrix;
            return new Matrix((float)m[0, 0], (float)m[1, 0], (float)m[0, 1], (float)m[1, 1], (float)m[0, 2], (float)m[1, 2]);
        }
    }
}
