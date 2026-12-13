using CADability.Curve2D;
using CADability.GeoObject;
using CADability.Shapes;
using CADability.UserInterface;
using MathNet.Numerics.LinearAlgebra;
using MathNet.Numerics.LinearAlgebra.Double;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using static CADability.InterpolatedDualSurfaceCurve.SurfacePoint;
using Color = System.Drawing.Color;

namespace CADability
{
    /* Projekt: InterpolatedDualSurfaceCurve für Schnitte zwischen Ebene, Zylinder, Kugel, Kegel, Torus, SurfaceOfRevolution (einfach Form), SurfaceOfLinearExtrusion (einfache Form).
     * Die Idee: Nehmen wir Torus/Zylinder: die FixedU und FixedV Kurven diese Flächen sind Linien oder Kreise.
     * Wenn man jetzt die Kurvenschaar zu FixedU bzw. FixedV betrachtet, so sind die jeweiligen Schnitte mit der anderen Fläche einfach zu berechnen (Torus: naja...)
     * Aber leider gibt es die Fälle, wo diese Kurven tangential zur anderen Fläche liegen. An diesen Stellen wäre die jeweils andere FixedUV Kurve natürlich besser.
     * Es gilt also diese Tangentialpunkte zu bestimmen und damit die Bereiche festzulegen, in denen mit FixedU bzw. mit FixedV gearbeitet werden muss.
     * Die idealen Intervallgrenzen wären die, wo FixedU und FixedV mit dem gleichen Winkel zur Ebene im Schnittpunkt stehen. Die sind nicht unbedingt leicht zu finden.
     * Vielleicht genügt es ja, Zwischenpunkte zwischen den Tangentialpunkten zu nehmen. Das sollte recht unkritisch sein.
     * Man müsste von InterpolatedDualSurfaceCurve ableiten. Die Punktbestimmung läuft eigentlich ziemlich genau wie in ApproximatePosition.
     * Zusätzlich zu den BasePoints gibt es für jeden Abschnitt (es sind immer geschlossene Kurven) noch die Information, ob mit FixedU oder mit FixedV gearbeitet wird
     * und das Intervall des nicht festen Parameters für diesen Abschnitt. ApproximatePosition würde dann nicht mehr iterativ arbeiten, sondern direkt den Punkt finden.
     * PositionOf
     */

    /// <summary>
    /// The intersection curve of two surfaces for which no exact analytic description exists, typically the 3d curve of an
    /// <see cref="Edge"/> between two faces. It is defined by the two surfaces and an array of base points, each given in 3d
    /// and in the 2d parameter space of both surfaces; between the base points the curve is interpolated and, where needed,
    /// refined by intersecting the surfaces again. The 2d curves on the two surfaces are
    /// <see cref="CADability.ProjectedCurve"/> objects made by this curve (<see cref="CurveOnSurface1"/>, <see cref="CurveOnSurface2"/>).
    /// </summary>
    [Serializable()]
    [JsonVersion(1)]
    public class InterpolatedDualSurfaceCurve : GeneralCurve, IDualSurfaceCurve, IJsonSerialize, IJsonSerializeDone, IOrientation, IDeserializationCallback
    {
        ISurface surface1; // the two surfaces
        ISurface surface2;
#if DEBUG
        internal
#endif
        SurfacePoint[] basePoints; // some points, especially start and endpoint, of the curve, that have been calculated
        bool isTangential = false; // we need a different point approximation for curves which describe the tangential intersection of two surfaces
        BSpline approxBSpline; // BSpline for approximation
        SortedList<double, SurfacePoint> hashedPositions; // already calculated points on the curve

        [Serializable()]
        [JsonVersion(serializeAsStruct = true, version = 1)]
        internal struct SurfacePoint : ISerializable, IJsonSerialize
        {
            public SurfacePoint(GeoPoint p3d, GeoPoint2D psurface1, GeoPoint2D psurface2)
            {
                this.p3d = p3d;
                this.psurface1 = psurface1;
                this.psurface2 = psurface2;
            }
            public GeoPoint p3d;
            public GeoPoint2D psurface1;
            public GeoPoint2D psurface2;

            static bool SnapToNearestPeriod(ref double curr, double prev, bool isPeriodic, double period)
            {
                if (!isPeriodic || period <= 0) return false;

                double delta = curr - prev;
                double snappedDelta = period * Math.Round(delta / period);

                if (snappedDelta != 0.0)
                {
                    curr -= snappedDelta;
                    return true;
                }
                return false;
            }
            internal static bool FixSurfacePoint2D(ref GeoPoint2D curr, in GeoPoint2D prev, bool isUPeriodic, double uPeriod, bool isVPeriodic, double vPeriod)
                {
                bool changed = false;
                changed |= SnapToNearestPeriod(ref curr.x, prev.x, isUPeriodic, uPeriod);
                changed |= SnapToNearestPeriod(ref curr.y, prev.y, isVPeriodic, vPeriod);
                return changed;
                }

            [Flags]
            internal enum SurfaceFixFlags
            {
                None = 0,
                Surface1 = 1,
                Surface2 = 2
            }
            internal SurfaceFixFlags FixAgainstNeighbour(in SurfacePoint prev, ISurface s1, ISurface s2)
            {
                SurfaceFixFlags changed = SurfaceFixFlags.None;
                if (FixSurfacePoint2D(ref psurface1, prev.psurface1, s1.IsUPeriodic, s1.UPeriod, s1.IsVPeriodic, s1.VPeriod)) changed |= SurfaceFixFlags.Surface1;
                if (FixSurfacePoint2D(ref psurface2, prev.psurface2, s2.IsUPeriodic, s2.UPeriod, s2.IsVPeriodic, s2.VPeriod)) changed |= SurfaceFixFlags.Surface2;
                return changed;
            }

            #region ISerializable Members
            public SurfacePoint(SerializationInfo info, StreamingContext context)
            {
                p3d = (GeoPoint)info.GetValue("P3d", typeof(GeoPoint));
                psurface1 = (GeoPoint2D)info.GetValue("Surface1", typeof(GeoPoint2D));
                psurface2 = (GeoPoint2D)info.GetValue("Surface2", typeof(GeoPoint2D));
            }
            void ISerializable.GetObjectData(SerializationInfo info, StreamingContext context)
            {
                info.AddValue("P3d", p3d);
                info.AddValue("Surface1", psurface1);
                info.AddValue("Surface2", psurface2);
            }
            public SurfacePoint(IJsonReadStruct data)
            {
                p3d = data.GetValue<GeoPoint>();
                psurface1 = data.GetValue<GeoPoint2D>();
                psurface2 = data.GetValue<GeoPoint2D>();
            }

            public void GetObjectData(IJsonWriteData data)
            {
                data.AddValues(p3d, psurface1, psurface2);
            }

            public void SetObjectData(IJsonReadData data)
            {
            }

            #endregion
        }
        /// <summary>
        /// The 2d curve of an <see cref="InterpolatedDualSurfaceCurve"/> on one of its two surfaces, as version 1.9.2 had it. The 2d
        /// curves of an intersection are <see cref="CADability.ProjectedCurve"/> objects now (<see cref="CurveOnSurface1"/>,
        /// <see cref="CurveOnSurface2"/>), which took over everything this class did. It remains for two reasons: programs built
        /// against 1.9.2 may use it, and it is the format of the files. Version 1.9.2 reads the 2d curve of an intersection only
        /// under this name, with the properties "Curve3d", "OnSurface1" and "Reversed", so a <see cref="CADability.ProjectedCurve"/>
        /// of an intersection is written as an object of this class whenever that format can describe it (see
        /// <see cref="CADability.ProjectedCurve.FitsFormatOfVersion192"/>), and the files of 1.9.2 make objects of this class.
        /// </summary>
        [Serializable()]
        [Obsolete("The 2d curves of an InterpolatedDualSurfaceCurve are CADability.ProjectedCurve objects (CurveOnSurface1, CurveOnSurface2). This class remains for compatibility with version 1.9.2.")]
        public class ProjectedCurve : CADability.ProjectedCurve, IJsonSerialize
        {
            /// <summary>The curve of <paramref name="curve3d"/> on its first or on its second surface, in the direction of <paramref name="curve3d"/>.</summary>
            public ProjectedCurve(InterpolatedDualSurfaceCurve curve3d, bool onSurface1)
                : base(curve3d, onSurface1, false)
            {
            }
            /// <summary>The curve of <paramref name="curve3d"/> on the surface and in the direction of <paramref name="toCloneFrom"/>.</summary>
            public ProjectedCurve(InterpolatedDualSurfaceCurve curve3d, ProjectedCurve toCloneFrom)
                : base(curve3d, toCloneFrom.IsOnSurface1, toCloneFrom.IsReverse)
            {
            }
            /// <summary>The curve of <paramref name="curve3d"/> on its first or on its second surface, backwards when <paramref name="reversed"/>.</summary>
            public ProjectedCurve(InterpolatedDualSurfaceCurve curve3d, bool onSurface1, bool reversed)
                : base(curve3d, onSurface1, reversed)
            {
            }
            /// <summary>A <see cref="BSpline2D"/> through this curve, see <see cref="GeneralCurve2D.ToBspline(double)"/>.</summary>
            public new BSpline2D ToBspline(double precision)
            {
                return base.ToBspline(precision);
            }
            /// <summary>Needed to read a file, see <see cref="SetObjectData"/>.</summary>
            protected ProjectedCurve() { }
            /// <summary>For the binary format; it reads both the format of this class and that of <see cref="CADability.ProjectedCurve"/>.</summary>
            protected ProjectedCurve(SerializationInfo info, StreamingContext context)
                : base(info, context)
            {
            }
            /// <summary>
            /// Writes the format of version 1.9.2: the 3d curve, on which of its surfaces and whether reversed. A curve this format
            /// cannot describe is written as a <see cref="CADability.ProjectedCurve"/> instead, see <see cref="IJsonWriteSubstitute"/>.
            /// </summary>
            public void GetObjectData(IJsonWriteData data)
            {
                JSonGetObjectData(data);
                data.AddProperty("Curve3d", IntersectionCurve);
                data.AddProperty("OnSurface1", IsOnSurface1);
                data.AddProperty("Reversed", IsReverse);
            }
            /// <summary>Reads what <see cref="GetObjectData(IJsonWriteData)"/> wrote.</summary>
            public void SetObjectData(IJsonReadData data)
            {
                ReadFormatOfVersion192(data);
            }
        }
#if DEBUG
        static int idcnt = 0;
        int id;
#endif
        /// <summary>
        /// The first or the second surface has been reparametrized in place by <paramref name="m"/>, see
        /// <see cref="ISurface.ReverseOrientation"/>: the uv values stored for it follow.
        /// </summary>
        internal void SurfaceReparametrized(bool onSurface1, ModOp2D m)
        {
            ModifySurfacePoints(onSurface1, m);
        }
        private void ModifySurfacePoints(bool onSurface1, ModOp2D m)
        {
            DualSurfaceCurveDiagnostics.Count("IDSC.ModifySurfacePoints" + (m.Determinant < 0 ? ", orientation reversed" : ""));
            for (int i = 0; i < basePoints.Length; i++)
            {
                if (onSurface1) basePoints[i].psurface1 = m * basePoints[i].psurface1;
                else basePoints[i].psurface2 = m * basePoints[i].psurface2;
            }
            // The curve in space does not change, so the approximating spline is kept (recalculating it is expensive),
            // and the points calculated so far are converted like the base points.
            BSpline keep = approxBSpline;
            KeyValuePair<double, SurfacePoint>[] calculated;
            lock (hashedPositions) calculated = hashedPositions.ToArray();
            InvalidateSecondaryData();
            approxBSpline = keep;
            lock (hashedPositions)
            {
                foreach (KeyValuePair<double, SurfacePoint> kv in calculated)
                {
                    SurfacePoint sp = kv.Value;
                    if (onSurface1) sp.psurface1 = m * sp.psurface1;
                    else sp.psurface2 = m * sp.psurface2;
                    hashedPositions[kv.Key] = sp;
                }
            }
        }

        protected InterpolatedDualSurfaceCurve()
        {
            hashedPositions = new SortedList<double, SurfacePoint>();
#if DEBUG
            id = idcnt++;
#endif
        }
        internal InterpolatedDualSurfaceCurve(ISurface surface1, ISurface surface2, SurfacePoint[] basePoints, bool isTangential = false)
            : this()
        {
            DualSurfaceCurveDiagnostics.ConstructionProbe probe = DualSurfaceCurveDiagnostics.BeginConstruction();
            // der 1. und der letzte Punkt müssen exakt sein, die anderen nur Näherungswerte, die aber eindeutig zur Fläche führen
            double dbg = basePoints[0].p3d | basePoints[basePoints.Length - 1].p3d;
            this.surface1 = surface1;
            this.surface2 = surface2;
            this.basePoints = basePoints;
            this.isTangential = isTangential;
            if (basePoints.Length == 2) RefineBasePoints();
            AnchorBasePoints();
            BSpline toUpdateBasepoints = ApproxBSpline;
            DualSurfaceCurveDiagnostics.EndConstruction(probe, this.surface1, this.surface2, this.basePoints, this.isTangential);
        }
        /// <summary>
        /// Completes a curve read from a file. The uv values of the base points stay in the periods they were written in,
        /// unlike in the constructors, which put them where <see cref="ISurface.PositionOf"/> puts them (<see cref="AnchorBasePoints()"/>):
        /// the 2d curves of this curve lie in the periods of these uv values (see <see cref="CADability.ProjectedCurve"/>, and
        /// the class of version 1.9.2 likewise), and the other edges of their faces were written to fit them. PositionOf
        /// depends on the domain of the surface, which the file does not keep, so after reading it may return other periods
        /// than when the file was written; moving the uv values there tore the outlines of the faces apart (two cylinders
        /// crossing each other lost 13% of their volume).
        /// </summary>
        private void Init()
        {
            if (basePoints.Length == 2) RefineBasePoints();
            BSpline toUpdateBasepoints = ApproxBSpline;
        }
        /// <summary>
        /// The intersection curve of two surfaces from <paramref name="startPoint"/> to <paramref name="endPoint"/>.
        /// <paramref name="bounds1"/> and <paramref name="bounds2"/> are not used: the uv values follow from
        /// <see cref="ISurface.PositionOf"/>, which honours the domain of each surface.
        /// </summary>
        public InterpolatedDualSurfaceCurve(ISurface surface1, BoundingRect bounds1, ISurface surface2, BoundingRect bounds2, GeoPoint startPoint, GeoPoint endPoint, bool isTangential = false)
            : this()
        {
            DualSurfaceCurveDiagnostics.ConstructionProbe probe = DualSurfaceCurveDiagnostics.BeginConstruction();
            this.surface1 = surface1;
            this.surface2 = surface2;
            this.isTangential = isTangential;
            List<SurfacePoint> points = new List<SurfacePoint>();
            SurfacePoint sp = new SurfacePoint(startPoint, surface1.PositionOf(startPoint), surface2.PositionOf(startPoint));
            points.Add(sp);
            SurfacePoint ep = new SurfacePoint(endPoint, surface1.PositionOf(endPoint), surface2.PositionOf(endPoint));
            ep.FixAgainstNeighbour(sp, surface1, surface2);
            points.Add(ep);
            basePoints = points.ToArray();
            CheckPeriodic();
            points.Clear();
            points.AddRange(basePoints); // damit die periodic Änderungen auch dort wirksam sind
            while (points.Count < 9)
            {
                double maxdist = double.MinValue;
                int ind = -1;
                for (int i = 0; i < points.Count - 1; ++i)
                {
                    double d = points[i].p3d | points[i + 1].p3d;
                    if (d > maxdist)
                    {
                        maxdist = d;
                        ind = i;
                    }
                }
                GeoPoint2D uv1, uv2;
                GeoPoint p;
                ApproximatePosition((ind + 0.5) / (basePoints.Length - 1), out uv1, out uv2, out p);
                points.Insert(ind + 1, new SurfacePoint(p, uv1, uv2));
                basePoints = points.ToArray(); // damit basePoints für die nächste Runde zu Verfügung steht
            }
            AnchorBasePoints();
            BSpline bsp = ApproxBSpline; // make sure it is created and the basepoints are refined
            hashedPositions.Clear();
            CheckPeriodic();
            DualSurfaceCurveDiagnostics.EndConstruction(probe, this.surface1, this.surface2, this.basePoints, this.isTangential);
        }
        /// <summary>
        /// The intersection curve of two surfaces from <paramref name="startPoint"/> to <paramref name="endPoint"/>, not tangential.
        /// Kept with the signature of the earlier versions for binary compatibility.
        /// </summary>
        public InterpolatedDualSurfaceCurve(ISurface surface1, BoundingRect bounds1, ISurface surface2, BoundingRect bounds2, GeoPoint startPoint, GeoPoint endPoint)
            : this(surface1, bounds1, surface2, bounds2, startPoint, endPoint, false)
        {
        }
        /// <summary>
        /// The intersection curve of two surfaces through <paramref name="pts"/>, not tangential. Kept with the signature of the
        /// earlier versions for binary compatibility.
        /// </summary>
        public InterpolatedDualSurfaceCurve(ISurface surface1, BoundingRect bounds1, ISurface surface2, BoundingRect bounds2, GeoPoint[] pts, List<GeoPoint2D> uvpts1, List<GeoPoint2D> uvpts2)
            : this(surface1, bounds1, surface2, bounds2, pts.ToList(), uvpts1, uvpts2, false, null)
        {
        }
        /// <summary>
        /// The intersection curve of two surfaces through <paramref name="pts"/>, not tangential. Kept with the signature of the
        /// earlier versions for binary compatibility.
        /// </summary>
        public InterpolatedDualSurfaceCurve(ISurface surface1, BoundingRect bounds1, ISurface surface2, BoundingRect bounds2, List<GeoPoint> pts, List<GeoPoint2D> uvpts1, List<GeoPoint2D> uvpts2)
            : this(surface1, bounds1, surface2, bounds2, pts, uvpts1, uvpts2, false, null)
        {
        }
        /// <summary>
        /// The intersection curve of two surfaces through <paramref name="pts"/>, see the constructor with a list of points.
        /// </summary>
        public InterpolatedDualSurfaceCurve(ISurface surface1, BoundingRect bounds1, ISurface surface2, BoundingRect bounds2, GeoPoint[] pts, List<GeoPoint2D> uvpts1 = null, List<GeoPoint2D> uvpts2 = null, bool isTangential = false, BSpline approxBSpline = null)
        : this(surface1, bounds1, surface2, bounds2, pts.ToList(), uvpts1, uvpts2, isTangential, approxBSpline)
        {
        }
        /// <summary>
        /// The intersection curve of two surfaces through <paramref name="pts"/>, where the first and the last point must be
        /// exact and the inner ones are refined onto both surfaces. <paramref name="uvpts1"/> and <paramref name="uvpts2"/>
        /// may give the uv values of the points, otherwise they follow from <see cref="ISurface.PositionOf"/>, which honours
        /// the domain of each surface. <paramref name="bounds1"/> and <paramref name="bounds2"/> are only used when there are
        /// just two points on a periodic surface: as the range in which an intermediate point is searched.
        /// </summary>
        public InterpolatedDualSurfaceCurve(ISurface surface1, BoundingRect bounds1, ISurface surface2, BoundingRect bounds2, List<GeoPoint> pts, List<GeoPoint2D> uvpts1 = null, List<GeoPoint2D> uvpts2 = null, bool isTangential = false, BSpline approxBSpline = null)
            : this()
        {
            DualSurfaceCurveDiagnostics.ConstructionProbe probe = DualSurfaceCurveDiagnostics.BeginConstruction();
            this.surface1 = surface1;
            this.surface2 = surface2;
            this.isTangential = isTangential;
            // consecutive duplicate points (e.g. from trimming exactly at a base point) would give a segment without direction.
            // The first and the last point are exact, so of a duplicate pair the inner point is removed
            List<int> keep = new List<int>();
            for (int i = 0; i < pts.Count; ++i)
            {
                if (keep.Count > 0 && (pts[i] - pts[keep[keep.Count - 1]]).Length < Precision.eps * 1e-3)
                {
                    if (i == pts.Count - 1 && keep.Count > 1) keep[keep.Count - 1] = i; // keep the exact last point
                    continue;
                }
                keep.Add(i);
            }
            if (keep.Count < pts.Count && keep.Count >= 2)
            {   // don't change the lists of the caller
                pts = keep.Select(i => pts[i]).ToList();
                if (uvpts1 != null) uvpts1 = keep.Select(i => uvpts1[i]).ToList();
                if (uvpts2 != null) uvpts2 = keep.Select(i => uvpts2[i]).ToList();
            }
            List<SurfacePoint> points = new List<SurfacePoint>();
            for (int i = 0; i < pts.Count; ++i)
            {
                SurfacePoint sp = new SurfacePoint();
                sp.p3d = pts[i];
                // without given uv values PositionOf, which honours the domain, and each point next to its predecessor
                if (uvpts1 != null)
                    sp.psurface1 = uvpts1[i];
                else
                {
                    sp.psurface1 = surface1.PositionOf(sp.p3d);
                    if (i > 0) SurfacePoint.FixSurfacePoint2D(ref sp.psurface1, points[i - 1].psurface1, surface1.IsUPeriodic, surface1.UPeriod, surface1.IsVPeriodic, surface1.VPeriod);
                }
                if (uvpts2 != null)
                    sp.psurface2 = uvpts2[i];
                else
                {
                    sp.psurface2 = surface2.PositionOf(sp.p3d);
                    if (i > 0) SurfacePoint.FixSurfacePoint2D(ref sp.psurface2, points[i - 1].psurface2, surface2.IsUPeriodic, surface2.UPeriod, surface2.IsVPeriodic, surface2.VPeriod);
                }
                points.Add(sp);
            }
            if (points.Count == 2)
            {   // sometimes we have an ambiguous curve here: a half circle on a rotational surface, which could be either way around.
                // since "ApproximatePosition" doesn't care about the u/v bounds, we try a different approach here: choose a fixed u or v curve
                // in the bounds of such a surface and intersect with the other surface. bounds1 and bounds2 are the parameters of this
                // constructor, the range in which the caller expects the curve
                List<GeoPoint> intermediatePoints = new List<GeoPoint>();
                if (surface1.IsUPeriodic && Math.Abs(points[0].psurface1.x - points[1].psurface1.x) > surface1.UPeriod / 3.0)
                {   // the curve spans more than 1/3 of a total period
                    ICurve fixedCurve = surface1.FixedU((points[0].psurface1.x + points[1].psurface1.x) / 2.0, bounds1.Bottom, bounds1.Top);
                    surface2.Intersect(fixedCurve, bounds2, out GeoPoint[] ips, out GeoPoint2D[] uvOn2, out double[] uOnCurve3Ds);
                    intermediatePoints.AddRange(ips);
                }
                if (surface1.IsVPeriodic && Math.Abs(points[0].psurface1.y - points[1].psurface1.y) > surface1.VPeriod / 3.0)
                {   // the curve spans more than 1/3 of a total period
                    ICurve fixedCurve = surface1.FixedV((points[0].psurface1.y + points[1].psurface1.y) / 2.0, bounds1.Left, bounds1.Right);
                    surface2.Intersect(fixedCurve, bounds2, out GeoPoint[] ips, out GeoPoint2D[] uvOn2, out double[] uOnCurve3Ds);
                    intermediatePoints.AddRange(ips);
                }
                if (surface2.IsUPeriodic && Math.Abs(points[0].psurface2.x - points[1].psurface2.x) > surface2.UPeriod / 3.0)
                {   // the curve spans more than 1/3 of a total period
                    ICurve fixedCurve = surface2.FixedU((points[0].psurface2.x + points[1].psurface2.x) / 2.0, bounds2.Bottom, bounds2.Top);
                    surface1.Intersect(fixedCurve, bounds1, out GeoPoint[] ips, out GeoPoint2D[] uvOn2, out double[] uOnCurve3Ds);
                    intermediatePoints.AddRange(ips);
                }
                if (surface2.IsVPeriodic && Math.Abs(points[0].psurface2.y - points[1].psurface2.y) > surface2.VPeriod / 3.0)
                {   // the curve spans more than 1/3 of a total period
                    ICurve fixedCurve = surface2.FixedV((points[0].psurface2.y + points[1].psurface2.y) / 2.0, bounds2.Left, bounds2.Right);
                    surface1.Intersect(fixedCurve, bounds1, out GeoPoint[] ips, out GeoPoint2D[] uvOn2, out double[] uOnCurve3Ds);
                    intermediatePoints.AddRange(ips);
                }
                if (intermediatePoints.Count > 0)
                {
                    double mindist = double.MaxValue;
                    int ind = -1;
                    for (int i = 0; i < intermediatePoints.Count; i++)
                    {
                        double d = (intermediatePoints[i] | points[0].p3d) + (intermediatePoints[i] | points[1].p3d);
                        if (d < mindist)
                        {
                            mindist = d;
                            ind = i;
                        }
                    }
                    if (ind >= 0)
                    {
                        SurfacePoint sp = new SurfacePoint();
                        sp.p3d = intermediatePoints[ind];
                        sp.psurface1 = surface1.PositionOf(sp.p3d);
                        sp.psurface2 = surface2.PositionOf(sp.p3d);
                        sp.FixAgainstNeighbour(points[0], surface1, surface2);
                        points.Insert(1, sp);
                    }
                }
            }
            basePoints = points.ToArray();

            // Recalculate the positions of the inner points, which are sometimes not precise
            for (int i = 1; i < basePoints.Length - 1; ++i)
            {
                GeoPoint2D uv1, uv2; // do not pass out basePoints[i].psurface1 as parameter, since uv1 is manipulated several times inside ApproximatePosition
                ApproximatePosition((double)i / (double)(basePoints.Length - 1), out uv1, out uv2, out basePoints[i].p3d);
                basePoints[i].psurface1 = uv1;
                basePoints[i].psurface2 = uv2;
                hashedPositions.Clear(); // die Werte hier sind unnütz, da die basePoints sich ja immer noch ändern
            }
            AnchorBasePoints();

            points.Clear();
            points.AddRange(basePoints); // damit die periodic Änderungen auch dort wirksam sind
            while (points.Count < 9)
            {
                double maxdist = double.MinValue;
                int ind = -1;
                for (int i = 0; i < points.Count - 1; ++i)
                {
                    double d = points[i].p3d | points[i + 1].p3d;
                    if (d > maxdist)
                    {
                        maxdist = d;
                        ind = i;
                    }
                }
                GeoPoint2D uv1, uv2;
                GeoPoint p;
                ApproximatePosition((ind + 0.5) / (basePoints.Length - 1), out uv1, out uv2, out p);
                hashedPositions.Clear(); // die Werte hier sind unnütz, da die basePoints sich ja immer noch ändern
                points.Insert(ind + 1, new SurfacePoint(p, uv1, uv2));
                basePoints = points.ToArray(); // damit basePoints für die nächste Runde zu Verfügung steht
            }
            double baseLength = 0.0;
            double minLength = double.MaxValue;
            int mlInd = -1;
            for (int i = 1; i < points.Count; i++)
            {
                double d = points[i].p3d | points[i - 1].p3d;
                if (d < minLength)
                {
                    minLength = d;
                    mlInd = i;
                }
                baseLength += d;
            }
            // remove basepoints, which are too close
            double avgLength = baseLength / (points.Count - 1);
            while (minLength < avgLength * 0.1 && (points.Count > 9 || minLength < Precision.eps))
            {
                int toRemove = mlInd;
                if (toRemove == points.Count - 1) --toRemove;
                else if (toRemove == 0) toRemove = 1;
                else if (toRemove > 1 && toRemove < points.Count - 2)
                {
                    double d1 = points[mlInd].p3d | points[mlInd + 1].p3d;
                    double d2 = points[mlInd - 1].p3d | points[mlInd - 2].p3d;
                    if (d1 > d2) --toRemove;
                }
                points.RemoveAt(toRemove);
                minLength = double.MaxValue;
                mlInd = -1;
                for (int i = 1; i < points.Count; i++)
                {
                    double d = points[i].p3d | points[i - 1].p3d;
                    if (d < minLength)
                    {
                        minLength = d;
                        mlInd = i;
                    }
                }
            }
            basePoints = points.ToArray();

            AnchorBasePoints();
            this.approxBSpline = approxBSpline; // may be null, the it will be calculated in the next line
            BSpline bsp = ApproxBSpline; // make sure it is created and the basepoints are refined
            CheckPeriodic(); // erst nach dieser Schleife, denn ApproximatePosition mach die uv-position evtl. falsch
            AnchorBasePoints();

            DualSurfaceCurveDiagnostics.EndConstruction(probe, this.surface1, this.surface2, this.basePoints, this.isTangential);
        }
        internal void Repair()
        {
            DualSurfaceCurveDiagnostics.Count("IDSC.Repair");
            BoundingCube ext = BoundingCube.EmptyBoundingCube;
            for (int i = 0; i < basePoints.Length; i++) ext.MinMax(basePoints[i].p3d);
            double eps = ext.Size * 1e-5;
            bool needsRepair = false;
            for (int i = 0; i < basePoints.Length; i++)
            {
                if ((surface1.PointAt(basePoints[i].psurface1) | basePoints[i].p3d) > eps)
                {
                    needsRepair = true;
                    break;
                }
                if ((surface2.PointAt(basePoints[i].psurface2) | basePoints[i].p3d) > eps)
                {
                    needsRepair = true;
                    break;
                }
            }
            if (needsRepair)
            {
                DualSurfaceCurveDiagnostics.Count("IDSC.Repair: needed a repair");
                RecalcSurfacePoints();
            }
        }
        private void CheckPeriodic()
        {
            for (int i = 1; i < basePoints.Length; i++)
            {
                AdjustPeriodic(ref basePoints[i].psurface1, true, i - 1);
                AdjustPeriodic(ref basePoints[i].psurface2, false, i - 1);
            }
        }
        /// <summary>
        /// Puts the uv values of the base points into their periods, without bounds: every point next to its
        /// predecessor, so that they run on continuously, and the whole row by whole periods so that it starts where
        /// PositionOf puts its first point - in the domain of the surface. The first point which is at a pole, where
        /// PositionOf may return another parameter for the same point, does not decide; the next one does.
        /// <para>
        /// This used to be done with the bounds of the curve. Measured over the whole test suite before they were
        /// dropped, both ways gave the same uv values at every base point of every curve, except for two closed curves
        /// on cylinders without a domain, which the bounds had put a period or two outside of themselves.
        /// </para>
        /// </summary>
        internal void AnchorBasePoints()
        {
            AnchorBasePoints(surface1, true);
            AnchorBasePoints(surface2, false);
        }
        private void AnchorBasePoints(ISurface surface, bool onSurface1)
        {
            if (!surface.IsUPeriodic && !surface.IsVPeriodic) return;
            double uPeriod = surface.IsUPeriodic ? surface.UPeriod : 0.0, vPeriod = surface.IsVPeriodic ? surface.VPeriod : 0.0;
            for (int i = 1; i < basePoints.Length; i++)
            {
                if (onSurface1) SurfacePoint.FixSurfacePoint2D(ref basePoints[i].psurface1, basePoints[i - 1].psurface1, surface.IsUPeriodic, uPeriod, surface.IsVPeriodic, vPeriod);
                else SurfacePoint.FixSurfacePoint2D(ref basePoints[i].psurface2, basePoints[i - 1].psurface2, surface.IsUPeriodic, uPeriod, surface.IsVPeriodic, vPeriod);
            }
            for (int i = 0; i < basePoints.Length; i++)
            {
                GeoPoint2D stored = onSurface1 ? basePoints[i].psurface1 : basePoints[i].psurface2;
                GeoPoint2D reference = surface.PositionOf(basePoints[i].p3d);
                double du = uPeriod > 0.0 ? uPeriod * Math.Round((reference.x - stored.x) / uPeriod) : 0.0;
                double dv = vPeriod > 0.0 ? vPeriod * Math.Round((reference.y - stored.y) / vPeriod) : 0.0;
                if (Math.Abs(reference.x - stored.x - du) > 1e-6 * Math.Max(1.0, uPeriod)) continue; // a pole or a stored value off the point
                if (Math.Abs(reference.y - stored.y - dv) > 1e-6 * Math.Max(1.0, vPeriod)) continue;
                if (du == 0.0 && dv == 0.0) return;
                GeoVector2D shift = new GeoVector2D(du, dv);
                for (int j = 0; j < basePoints.Length; j++)
                {
                    if (onSurface1) basePoints[j].psurface1 += shift;
                    else basePoints[j].psurface2 += shift;
                }
                return;
            }
        }
        /// <summary>
        /// Moves <paramref name="uv1"/> and <paramref name="uv2"/>, the parameters of a point at <paramref name="position"/>,
        /// by whole periods next to the base point nearest to that position. While the curve has no approximating spline
        /// yet, base point i is at i/(n-1).
        /// </summary>
        private void AnchorToNearestBasePoint(double position, ref GeoPoint2D uv1, ref GeoPoint2D uv2)
        {
            int nearest;
            if (approxBSpline == null) nearest = Math.Max(0, Math.Min(basePoints.Length - 1, (int)Math.Round(position * (basePoints.Length - 1))));
            else nearest = NearestIndex(ChordFractions(), position);
            SurfacePoint.FixSurfacePoint2D(ref uv1, basePoints[nearest].psurface1, surface1.IsUPeriodic, surface1.UPeriod, surface1.IsVPeriodic, surface1.VPeriod);
            SurfacePoint.FixSurfacePoint2D(ref uv2, basePoints[nearest].psurface2, surface2.IsUPeriodic, surface2.UPeriod, surface2.IsVPeriodic, surface2.VPeriod);
        }
        private void AdjustPeriodic(ref SurfacePoint toAdjust, int ind)
        {
            AdjustPeriodic(ref toAdjust.psurface1, true, ind);
            AdjustPeriodic(ref toAdjust.psurface2, false, ind);
        }
        private void AdjustPeriodic(ref GeoPoint2D toAdjust, bool onSurface1, int ind)
        {
            if (onSurface1)
            {
                if (surface1.IsUPeriodic)
                {
                    while (toAdjust.x - basePoints[ind].psurface1.x > surface1.UPeriod / 2) toAdjust.x -= surface1.UPeriod;
                    while (basePoints[ind].psurface1.x - toAdjust.x > surface1.UPeriod / 2) toAdjust.x += surface1.UPeriod;
                }
                if (surface1.IsVPeriodic)
                {
                    while (toAdjust.y - basePoints[ind].psurface1.y > surface1.VPeriod / 2) toAdjust.y -= surface1.VPeriod;
                    while (basePoints[ind].psurface1.y - toAdjust.y > surface1.VPeriod / 2) toAdjust.y += surface1.VPeriod;
                }
            }
            else
            {
                if (surface2.IsUPeriodic)
                {
                    while (toAdjust.x - basePoints[ind].psurface2.x > surface2.UPeriod / 2) toAdjust.x -= surface2.UPeriod;
                    while (basePoints[ind].psurface2.x - toAdjust.x > surface2.UPeriod / 2) toAdjust.x += surface2.UPeriod;
                }
                if (surface2.IsVPeriodic)
                {
                    while (toAdjust.y - basePoints[ind].psurface2.y > surface2.VPeriod / 2) toAdjust.y -= surface2.VPeriod;
                    while (basePoints[ind].psurface2.y - toAdjust.y > surface2.VPeriod / 2) toAdjust.y += surface2.VPeriod;
                }
            }
        }
        /// <summary>
        /// The uv value on the first or on the second surface of the point at <paramref name="position"/>, in the periods of
        /// the uv value stored at the base point next to that position. The 2d curves on the two surfaces run through these
        /// values, see <see cref="CADability.ProjectedCurve.IsCurveOfIntersection"/>.
        /// </summary>
        internal GeoPoint2D UvInStoredPeriods(bool onSurface1, double position)
        {
            ISurface surface = onSurface1 ? surface1 : surface2;
            GeoPoint p = PointAt(position);
            double[] fractions = ChordFractions();
            SurfacePoint nearest = basePoints[NearestIndex(fractions, position)];
            // The foot point near the stored uv values of the neighbouring base points. PositionOf is a global search and
            // may find a different part of the surface where it comes close to itself (the wavy NURBS band of SplitBug3:
            // the 2d curve was up to 2.5 away from its 3d curve there).
            if (!LocalFootPoint(surface, onSurface1, fractions, position, p, out GeoPoint2D uv)) uv = surface.PositionOf(p);
            SurfacePoint.FixSurfacePoint2D(ref uv, onSurface1 ? nearest.psurface1 : nearest.psurface2, surface.IsUPeriodic, surface.UPeriod, surface.IsVPeriodic, surface.VPeriod);
            return uv;
        }
        /// <summary>
        /// The uv value on <paramref name="surface"/> of <paramref name="p"/>, the point of this curve at
        /// <paramref name="position"/>: Gauss-Newton iterations for the foot point, starting from the uv values stored at
        /// the base points before and after that position, interpolated linearly by their chord fractions
        /// <paramref name="fractions"/>. False, when this does not lead to <paramref name="p"/> (e.g. at a pole).
        /// </summary>
        private bool LocalFootPoint(ISurface surface, bool onSurface1, double[] fractions, double position, GeoPoint p, out GeoPoint2D uv)
        {
            uv = GeoPoint2D.Origin;
            if (basePoints.Length < 2) return false;
            int index = Array.BinarySearch(fractions, position);
            if (index < 0) index = ~index - 1; // the last base point before position
            index = Math.Max(0, Math.Min(fractions.Length - 2, index));
            SurfacePoint low = basePoints[index], high = basePoints[index + 1];
            high.FixAgainstNeighbour(low, surface1, surface2);
            GeoPoint2D uvLow = onSurface1 ? low.psurface1 : low.psurface2, uvHigh = onSurface1 ? high.psurface1 : high.psurface2;
            double span = fractions[index + 1] - fractions[index];
            double d = span > 0.0 ? Math.Max(0.0, Math.Min(1.0, (position - fractions[index]) / span)) : 0.0;
            uv = new GeoPoint2D((1.0 - d) * uvLow.x + d * uvHigh.x, (1.0 - d) * uvLow.y + d * uvHigh.y);
            // the curve point lies on the surface only up to the precision of the approximating spline (1e-6 of the size)
            double tolerance = Math.Max(10 * Precision.eps, 1e-5 * BasePointExtent().Size);
            for (int i = 0; i < 20; i++)
            {
                surface.DerivativeAt(uv, out GeoPoint location, out GeoVector du, out GeoVector dv);
                GeoVector delta = p - location;
                double a11 = du * du, a12 = du * dv, a22 = dv * dv, r1 = du * delta, r2 = dv * delta;
                double det = a11 * a22 - a12 * a12;
                if (!(Math.Abs(det) > 1e-12 * a11 * a22)) break; // degenerate, e.g. at a pole
                double su = (r1 * a22 - r2 * a12) / det, sv = (a11 * r2 - a12 * r1) / det;
                uv = new GeoPoint2D(uv.x + su, uv.y + sv);
                if (Math.Abs(su) + Math.Abs(sv) <= 1e-14 * (1.0 + Math.Abs(uv.x) + Math.Abs(uv.y))) break;
            }
            return (surface.PointAt(uv) | p) <= tolerance;
        }
        /// <summary>The uv value on the first or on the second surface stored at the start or at the end of this curve.</summary>
        internal GeoPoint2D StoredUvAtEnd(bool onSurface1, bool atEnd)
        {
            SurfacePoint sp = basePoints[atEnd ? basePoints.Length - 1 : 0];
            return onSurface1 ? sp.psurface1 : sp.psurface2;
        }
        internal DualSurfaceCurve ToDualSurfaceCurve()
        {
            return new DualSurfaceCurve(this, surface1, new CADability.ProjectedCurve(this, true), surface2, new CADability.ProjectedCurve(this, false));
        }
        public ISurface Surface1
        {
            get
            {
                return surface1;
            }
            internal set
            {   // es muss sich um einen Clone handeln
                surface1 = value;
            }
        }
        public ISurface Surface2
        {
            get
            {
                return surface2;
            }
            internal set
            {   // es muss sich um einen Clone handeln
                surface2 = value;
            }
        }
        public ICurve2D CurveOnSurface1
        {
            get
            {
                return new CADability.ProjectedCurve(this, true);
            }
        }
        public ICurve2D CurveOnSurface2
        {
            get
            {
                return new CADability.ProjectedCurve(this, false);
            }
        }
        /// <inheritdoc/>
        protected override void InvalidateSecondaryData()
        {
            base.InvalidateSecondaryData();
            hashedPositions.Clear();
            approxBSpline = null;
        }
        internal void ReplaceSurface(ISurface oldSurface, ISurface newSurface)
        {   // die beiden surfaces müssen geometrisch identisch sein
            if (surface1 == oldSurface) surface1 = newSurface;
            if (surface2 == oldSurface) surface2 = newSurface;
        }
        internal void ReplaceSurface(ISurface oldSurface, ISurface newSurface, ModOp2D oldToNew)
        {   // die beiden surfaces müssen geometrisch identisch sein
            DualSurfaceCurveDiagnostics.Count("IDSC.ReplaceSurface with ModOp2D");
            if (surface1 == oldSurface)
            {
                surface1 = newSurface;
                ModifySurfacePoints(true, oldToNew);
            }
            else if (surface2 == oldSurface)
            {
                surface2 = newSurface;
                ModifySurfacePoints(false, oldToNew);
            }
            else if (surface1.SameGeometry((surface1 as ISurfaceImpl).Domain, oldSurface, (oldSurface as ISurfaceImpl).Domain, Precision.eps, out ModOp2D dumy))
            {
                surface1 = newSurface;
                ModifySurfacePoints(true, oldToNew);
            }
            else if (surface2.SameGeometry((surface2 as ISurfaceImpl).Domain, oldSurface, (oldSurface as ISurfaceImpl).Domain, Precision.eps, out dumy))
            {
                surface2 = newSurface;
                ModifySurfacePoints(false, oldToNew);
            }
            else
            {

            }
        }
        /// <summary>
        /// A trimmed copy of this curve, for an edge split into parts, together with the curves on the two surfaces along
        /// it, which stay in the periods and in the directions of <paramref name="c1"/> and <paramref name="c2"/>.
        /// </summary>
        internal InterpolatedDualSurfaceCurve CloneTrimmed(double startPos, double endPos, CADability.ProjectedCurve c1, CADability.ProjectedCurve c2, out ICurve2D c1trimmed, out ICurve2D c2trimmed)
        {
            // this used to pass forwardOriented, which bound to the parameter isTangential
            // a copy on the same surfaces with the same approximating spline, Trim recalculates it for the trimmed part
            // only (the constructor would approximate the whole curve again, just to throw that away in Trim)
            InterpolatedDualSurfaceCurve res = SharingCopy(surface1, surface2, basePoints.Clone() as SurfacePoint[], approxBSpline);
            res.Trim(startPos, endPos);
            c1trimmed = c1.OnTrimmedCurve(res);
            c2trimmed = c2.OnTrimmedCurve(res);
            return res;
        }
        public override BSpline ToBSpline(double precision)
        {   // better than through the base points. A copy: the spline is shared with the clones of this curve, and the
            // caller may modify what it gets - Edge.UpdateInterpolatedDualSurfaceCurve for instance makes it the curve of an edge.
            return ApproxBSpline.Clone() as BSpline;
        }
        internal GeoPoint[] BasePoints
        {
            get
            {
                GeoPoint[] res = new GeoPoint[basePoints.Length];
                for (int i = 0; i < basePoints.Length; i++)
                {
                    res[i] = basePoints[i].p3d;
                }
                return res;
            }
        }

#if DEBUG
        new DebuggerContainer Debug
        {
            get
            {
                DebuggerContainer res = new DebuggerContainer();
                Polyline pl = Polyline.Construct();
                GeoPoint[] pnts = new GeoPoint[basePoints.Length];
                for (int i = 0; i < basePoints.Length; ++i)
                {
                    pnts[i] = basePoints[i].p3d;
                    GeoVector u = surface1.UDirection(basePoints[i].psurface1);
                    GeoVector v = surface1.VDirection(basePoints[i].psurface1);
                    PlaneSurface pls = new PlaneSurface(pnts[i], u, v, u ^ v);
                    Face fc = Face.MakeFace(pls, new SimpleShape(new BoundingRect(-1, -1, 1, 1)));
                    fc.ColorDef = new CADability.Attribute.ColorDef("Surface1", System.Drawing.Color.Red);
                    res.Add(fc);
                    u = surface2.UDirection(basePoints[i].psurface2);
                    v = surface2.VDirection(basePoints[i].psurface2);
                    pls = new PlaneSurface(pnts[i], u, v, u ^ v);
                    fc = Face.MakeFace(pls, new SimpleShape(new BoundingRect(-1, -1, 1, 1)));
                    fc.ColorDef = new CADability.Attribute.ColorDef("Surface1", System.Drawing.Color.Green);
                    res.Add(fc);
                }
                pl.SetPoints(pnts, false);
                double size = pl.GetBoundingCube().Size / 10;
                res.Add(pl);
                return res;
            }
        }
        internal IGeoObject Debug100Points
        {
            get
            {
                GeoPoint[] dbgpnts = new CADability.GeoPoint[100];
                for (int i = 0; i < dbgpnts.Length; i++)
                {
                    dbgpnts[i] = PointAt(i / (double)(dbgpnts.Length - 1));
                }
                Polyline dbgpl = Polyline.Construct();
                dbgpl.SetPoints(dbgpnts, false);
                return dbgpl;
            }
        }
        internal GeoObjectList DebugOrientation
        {
            get
            {
                GeoObjectList res = new GeoObjectList();
                Polyline pl = Debug100Points as Polyline;
                res.Add(pl);
                double l = pl.Length / 50;
                for (int i = 0; i < 100; i++)
                {
                    GeoVector dir = (this as IOrientation).OrientationAt(i / 99.0);
                    Line line = Line.TwoPoints(pl.GetPoint(i), pl.GetPoint(i) + l * dir.Normalized);
                    res.Add(line);
                }
                return res;
            }
        }
        GeoObjectList DebugBasePoints
        {
            get
            {
                GeoObjectList res = new GeoObjectList();
                Polyline pl = Polyline.Construct();
                GeoPoint[] pnts = new GeoPoint[basePoints.Length];
                for (int i = 0; i < basePoints.Length; ++i)
                {
                    pnts[i] = basePoints[i].p3d;
                }
                pl.SetPoints(pnts, false);
                pl.ColorDef = new Attribute.ColorDef("org", System.Drawing.Color.Red);
                res.Add(pl);
                pl = Polyline.Construct();
                pnts = new GeoPoint[basePoints.Length];
                for (int i = 0; i < basePoints.Length; ++i)
                {
                    pnts[i] = surface1.PointAt(basePoints[i].psurface1);
                }
                pl.SetPoints(pnts, false);
                pl.ColorDef = new Attribute.ColorDef("surf1", System.Drawing.Color.Green);
                res.Add(pl);
                pl = Polyline.Construct();
                pnts = new GeoPoint[basePoints.Length];
                for (int i = 0; i < basePoints.Length; ++i)
                {
                    pnts[i] = surface2.PointAt(basePoints[i].psurface2);
                }
                pl.SetPoints(pnts, false);
                pl.ColorDef = new Attribute.ColorDef("surf1", System.Drawing.Color.Blue);
                res.Add(pl);
                return res;
            }
        }
        IGeoObject DebugHashedCurve1
        {
            get
            {
                SortedList<double, SurfacePoint> sl = new SortedList<double, SurfacePoint>(hashedPositions);
                List<GeoPoint2D> pnts = new List<GeoPoint2D>();
                foreach (SurfacePoint sp in sl.Values)
                {
                    pnts.Add(sp.psurface1);
                }
                Polyline2D pl2d = new Polyline2D(pnts.ToArray());
                return pl2d.MakeGeoObject(Plane.XYPlane);
            }
        }
        IGeoObject DebugHashedCurve2
        {
            get
            {
                SortedList<double, SurfacePoint> sl = new SortedList<double, SurfacePoint>(hashedPositions);
                List<GeoPoint2D> pnts = new List<GeoPoint2D>();
                foreach (SurfacePoint sp in sl.Values)
                {
                    pnts.Add(sp.psurface2);
                }
                Polyline2D pl2d = new Polyline2D(pnts.ToArray());
                return pl2d.MakeGeoObject(Plane.XYPlane);
            }
        }
        GeoObjectList DebugSurface
        {
            get
            {
                GeoObjectList res = new GeoObjectList();
                BoundingRect bnd = BoundingRect.EmptyBoundingRect;
                for (int i = 0; i < basePoints.Length; i++)
                {
                    bnd.MinMax(basePoints[i].psurface1);
                }
                bnd.Inflate(1.0);
                res.Add(Face.MakeFace(surface1, new SimpleShape(Border.MakeRectangle(bnd))));
                bnd = BoundingRect.EmptyBoundingRect;
                for (int i = 0; i < basePoints.Length; i++)
                {
                    bnd.MinMax(basePoints[i].psurface2);
                }
                bnd.Inflate(1.0);
                res.Add(Face.MakeFace(surface2, new SimpleShape(Border.MakeRectangle(bnd))));
                return res;
            }
        }
        public DebuggerContainer DebugFaces
        {
            get
            {
                DebuggerContainer res = new DebuggerContainer();
                res.Add(Face.MakeFace(surface1, Domain1), Color.MediumVioletRed);
                res.Add(Face.MakeFace(surface2, Domain2), Color.SeaShell);
                return res;
            }
        }
#endif
        #region IGeoObject override
        /// <inheritdoc/>
        public override BoundingCube GetBoundingCube()
        {   // not the base points: the curve bulges out between them. PointAt is the approximating spline, so its extent is exact
            return ApproxBSpline.GetBoundingCube();
        }
        /// <inheritdoc/>
        public override void Modify(ModOp m)
        {
            surface1 = surface1.GetModified(m);
            surface2 = surface2.GetModified(m);
            // nicht:
            // surface2.Modify(m);
            // denn man weiß nicht von wem die surface noch verwendet wird
            for (int i = 0; i < basePoints.Length; ++i)
            {
                basePoints[i].p3d = m * basePoints[i].p3d;
            }
            InvalidateSecondaryData();
        }
        /// <inheritdoc/>
        public override BoundingCube GetExtent(double precision)
        {
            return ApproxBSpline.GetBoundingCube();
        }
        public BoundingRect GetBoundingRect(bool onSurface1)
        {
            BoundingRect res = BoundingRect.EmptyBoundingRect;
            if (onSurface1)
            {
                for (int i = 0; i < basePoints.Length; i++)
                {
                    res.MinMax(basePoints[i].psurface1);
                }
            }
            else
            {
                for (int i = 0; i < basePoints.Length; i++)
                {
                    res.MinMax(basePoints[i].psurface2);
                }
            }
            return res;
        }
        /// <inheritdoc/>
        public override double Position(GeoPoint fromHere, GeoVector direction, double precision)
        {   // vorläufig mal auf die Polylinien beziehen
            double res = double.MaxValue;
            for (int i = 0; i < basePoints.Length - 1; ++i)
            {
                double pos1, pos2;
                double d = Geometry.DistLL(basePoints[i].p3d, basePoints[i + 1].p3d - basePoints[i].p3d, fromHere, direction, out pos1, out pos2);
                if (pos1 >= 0.0 && pos1 <= 1.0 && pos2 < res) res = pos2;
            }
            return res;
        }
        /// <inheritdoc/>
        public override void PaintTo3D(IPaintTo3D paintTo3D)
        {
            base.PaintTo3D(paintTo3D);
        }
        /// <inheritdoc/>
        public override void CopyGeometry(IGeoObject ToCopyFrom)
        {
            InterpolatedDualSurfaceCurve other = ToCopyFrom as InterpolatedDualSurfaceCurve;
            basePoints = other.basePoints.Clone() as SurfacePoint[];
            surface1 = other.surface1;
            surface2 = other.surface2;
            InvalidateSecondaryData();
        }
        /// <inheritdoc/>
        public override void FindSnapPoint(SnapPointFinder spf)
        {
            if (!spf.Accept(this)) return;
            if (spf.SnapToObjectCenter)
            {
                GeoPoint Center = (this as ICurve).PointAt(0.5);
                spf.Check(Center, this, SnapPointFinder.DidSnapModes.DidSnapToObjectCenter);
            }
            if (spf.SnapToObjectSnapPoint)
            {
                spf.Check(StartPoint, this, SnapPointFinder.DidSnapModes.DidSnapToObjectSnapPoint);
                spf.Check(EndPoint, this, SnapPointFinder.DidSnapModes.DidSnapToObjectSnapPoint);
            }
            if (spf.SnapToDropPoint && spf.BasePointValid)
            {
                //GeoPoint toTest = Geometry.DropPL(spf.BasePoint, startPoint, endPoint);
                //spf.Check(toTest, this, SnapPointFinder.DidSnapModes.DidSnapToDropPoint);
            }
            if (spf.SnapToObjectPoint)
            {
                double par = PositionOf(spf.SourcePoint3D, spf.Projection.ProjectionPlane);
                // TODO: hier ist eigentlich gefragt der nächste punkt auf der Linie im Sinne des Projektionsstrahls
                if (par >= 0.0 && par <= 1.0)
                {
                    spf.Check(PointAt(par), this, SnapPointFinder.DidSnapModes.DidSnapToObjectPoint);
                }
            }
        }
        #endregion
        #region ICurve Members
        /// <inheritdoc/>
        public override GeoPoint StartPoint
        {
            get
            {
                return basePoints[0].p3d;
            }
            set
            {   // es darf hier nur um minimale Änderungen gehen, nicht um trimmen
                // wird nur von BRepOperation verwendet
                SurfacePoint sp = new SurfacePoint(value, surface1.PositionOf(value), surface2.PositionOf(value));
                AdjustPeriodic(ref sp, 0);
                basePoints[0] = sp;
                InvalidateSecondaryData();
            }
        }
        /// <inheritdoc/>
        public override GeoPoint EndPoint
        {
            get
            {
                return basePoints[basePoints.Length - 1].p3d;
            }
            set
            {
                SurfacePoint sp = new SurfacePoint(value, surface1.PositionOf(value), surface2.PositionOf(value));
                AdjustPeriodic(ref sp, basePoints.Length - 1);
                basePoints[basePoints.Length - 1] = sp;
                InvalidateSecondaryData();
            }
        }
        /// <summary>
        /// Refines the collection of base points by adjusting their distribution to ensure a more uniform spacing.
        /// </summary>
        /// <remarks>This method iteratively evaluates the distances between consecutive base points and
        /// adjusts the collection  by either adding or removing points based on their relative spacing. Points that are
        /// too far apart will  have new points inserted between them, while points that are too close together will
        /// have one of them removed.  The process continues until no further adjustments are needed.  This operation
        /// invalidates any cached approximations or secondary data that depend on the base points.</remarks>
        private void RefineBasePoints()
        {
            bool changed = true;
            while (changed)
            {
                changed = false;
                double length = 0.0;
                for (int i = 0; i < basePoints.Length - 1; i++)
                {
                    length += basePoints[i + 1].p3d | basePoints[i].p3d;
                }
                length /= (basePoints.Length - 1);
                for (int i = 0; i < basePoints.Length - 1; i++)
                {
                    double d = basePoints[i + 1].p3d | basePoints[i].p3d;
                    if (d > 1.5 * length || basePoints.Length == 2)
                    {
                        changed = true;
                        approxBSpline = null;
                        hashedPositions.Clear();
                        ApproximatePosition((i + 0.5) / (basePoints.Length - 1), out GeoPoint2D uv1, out GeoPoint2D uv2, out GeoPoint p);
                        List<SurfacePoint> bpl = new List<SurfacePoint>(basePoints);
                        bpl.Insert(i + 1, new SurfacePoint(p, uv1, uv2));
                        basePoints = bpl.ToArray();
                        break; // nur einen Punkt pro Schleifendurchlauf einfügen
                    }
                    if (d < 0.5 * length && basePoints.Length > 2)
                    {
                        changed = true;
                        approxBSpline = null;
                        hashedPositions.Clear();
                        List<SurfacePoint> bpl = new List<SurfacePoint>(basePoints);
                        bpl.RemoveAt(i + 1);
                        basePoints = bpl.ToArray();
                        break; // nur einen Punkt pro Schleifendurchlauf entfernen
                    }
                }
            }
            InvalidateSecondaryData();
        }

        /// <summary>
        /// The relative precision of the approximation of the curve of contact of a pipe, see <see cref="SweptContact"/>.
        /// With the default precision of <see cref="BSpline.Approximate(Func{double, GeoPoint}, double, double, double, int)"/> (1e-6 of the size) the curve would be that far
        /// off both surfaces between its exact points. A higher precision is affordable here, because the points of such
        /// a curve are cheap to calculate.
        /// </summary>
        private const double contactPrecision = 1e-9;

        /// <summary>
        /// When this is the curve along which a <see cref="SweptCircleSurface"/> touches the other surface (as a fillet
        /// touches the faces it connects), the pipe, otherwise null. The points of such a curve are calculated by
        /// <see cref="SweptCircleSurface.TryContactPoint"/> instead of the general tangential intersection.
        /// </summary>
        private SweptCircleSurface SweptContact
        {
            get
            {
                if (!isTangential) return null;
                SweptCircleSurface swept1 = surface1 as SweptCircleSurface, swept2 = surface2 as SweptCircleSurface;
                if (swept1 != null && swept2 == null) return swept1;
                if (swept2 != null && swept1 == null) return swept2;
                return null;
            }
        }

        /// <summary>
        /// A BSpline through the exact points of this curve, which deviates less than <paramref name="relativePrecision"/>
        /// times the size of the curve from it. It has the same parametrization as this curve. Used where the default
        /// precision of the approximation, which <see cref="PointAt"/> evaluates, is not good enough.
        /// </summary>
        internal BSpline PreciseApproximation(double relativePrecision)
        {
            _ = ApproxBSpline; // the exact points are calculated in the normal planes of this spline, so it must exist
            BoundingCube ext = BasePointExtent();
            if (ext.IsEmpty || ext.Size == 0.0) return null;
            return BSpline.Approximate(pos =>
            {
                ApproximatePosition(pos, out GeoPoint2D uv1, out GeoPoint2D uv2, out GeoPoint p);
                return p;
            }, ext.Size * relativePrecision);
        }

        private BoundingCube BasePointExtent()
        {
            BoundingCube ext = BoundingCube.EmptyBoundingCube;
            foreach (SurfacePoint sp in basePoints) ext.MinMax(sp.p3d);
            return ext;
        }

        /// <summary>
        /// Inserts exact points between two base points where the curve turns by more than 30 degrees between them. The
        /// spline through the base points is the first guess of the curve, and the points of the curve are searched in the
        /// planes perpendicular to it. Where it cuts a sharp bend of the curve short (crossing cylinders with almost equal
        /// radii, near the points where they almost touch), those planes miss the curve nearby. The new point is searched
        /// in the plane perpendicular to the chord through its middle, which always crosses the curve between the two
        /// points.
        /// </summary>
        private void RefineSharpTurns()
        {
            double maxTurn = Math.Cos(30.0 / 180.0 * Math.PI);
            List<SurfacePoint> points = new List<SurfacePoint>(basePoints);
            GeoVector TangentAt(SurfacePoint sp)
            {
                GeoVector n1 = surface1.GetNormal(sp.psurface1), n2 = surface2.GetNormal(sp.psurface2);
                if (n1.IsNullVector() || n2.IsNullVector()) return GeoVector.NullVector;
                GeoVector t = n1.Normalized ^ n2.Normalized;
                return t.Length < 1e-3 ? GeoVector.NullVector : t.Normalized; // (almost) tangential: no usable tangent
            }
            int inserted = 0;
            for (int i = 0; i < points.Count - 1 && inserted < 64;)
            {
                GeoVector chord = points[i + 1].p3d - points[i].p3d;
                GeoVector t0 = TangentAt(points[i]), t1 = TangentAt(points[i + 1]);
                if (chord.Length < 100 * Precision.eps || t0.IsNullVector() || t1.IsNullVector())
                {
                    ++i;
                    continue;
                }
                if (t0 * chord < 0) t0 = -t0;
                if (t1 * chord < 0) t1 = -t1;
                if (t0 * t1 >= maxTurn)
                {
                    ++i;
                    continue;
                }
                SurfacePoint high = points[i + 1];
                high.FixAgainstNeighbour(points[i], surface1, surface2);
                GeoPoint2D uv1 = new GeoPoint2D(points[i].psurface1, high.psurface1);
                GeoPoint2D uv2 = new GeoPoint2D(points[i].psurface2, high.psurface2);
                GeoPoint middle = new GeoPoint(points[i].p3d, points[i + 1].p3d);
                Plane plane = new Plane(middle, chord);
                if (SolveInPlane(plane, ref uv1, ref uv2, out GeoPoint p) && (p | middle) < chord.Length
                    && IsPlausibleIntersection(uv1, uv2, plane, false))
                {
                    SurfacePoint sp = new SurfacePoint(p, uv1, uv2);
                    sp.FixAgainstNeighbour(points[i], surface1, surface2);
                    points.Insert(i + 1, sp);
                    ++inserted; // and check the first of the two new intervals again
                }
                else ++i;
            }
            if (inserted > 0)
            {
                basePoints = points.ToArray();
                hashedPositions.Clear();
            }
        }
        private BSpline ApproxBSpline
        {
            get
            {
                if (approxBSpline != null) return approxBSpline;
                if (!isTangential) RefineSharpTurns();
                BSpline bsp = BSpline.Construct();
                bsp.ThroughPoints(BasePoints, 3, false);
                // BasePoints are unevenly distributed. The parameter of bsp is running much more evenly
                // since the knots are calculated according to the chord length
                // setting approxBSpline changes the "speed" of the parameter, makes it more even
                approxBSpline = bsp;
                hashedPositions.Clear(); // don't use hased positions, they are no more correct
                Func<double, GeoPoint> curve = (pos) => // input parameter for BSpline.Approximate
                {
                    ApproximatePosition(pos, out GeoPoint2D uv1, out GeoPoint2D uv2, out GeoPoint p);
                    return p;
                };
                double precision = 0.0; // the default precision of BSpline.Approximate
                if (SweptContact != null) precision = BasePointExtent().Size * contactPrecision;
                approxBSpline = BSpline.Approximate(curve, precision);
                hashedPositions.Clear(); // don't use hashed positions, they are no more correct
                return approxBSpline;
            }
        }

        /// <summary>
        /// The minimizer also reports success when it stalls somewhere without having found a common point of the two
        /// surfaces and the plane. And near a node of the intersection it may converge to the other branch, whose tangent
        /// crosses the plane at a large angle. <paramref name="planeFromSpline"/>: the plane is perpendicular to the
        /// approximating spline, so its normal is a good estimate of the tangent. A plane perpendicular to a chord
        /// between two base points is not, so the tangent is not checked then.
        /// </summary>
        private bool IsPlausibleIntersection(GeoPoint2D uv1, GeoPoint2D uv2, Plane plane, bool planeFromSpline)
        {
            GeoPoint p1 = surface1.PointAt(uv1), p2 = surface2.PointAt(uv2);
            double tolerance = 100 * Precision.eps;
            if ((p1 | p2) > tolerance) return false;
            if (Math.Abs(plane.Distance(p1)) > tolerance) return false;
            if (!planeFromSpline) return true;
            GeoVector n1 = surface1.GetNormal(uv1), n2 = surface2.GetNormal(uv2);
            if (n1.IsNullVector() || n2.IsNullVector()) return true;
            GeoVector tangent = n1.Normalized ^ n2.Normalized;
            if (tangent.Length < 1e-2) return true; // the surfaces (almost) touch here, n1 x n2 is no usable tangent
            return Math.Abs(tangent.Normalized * plane.Normal.Normalized) >= Math.Cos(30.0 / 180.0 * Math.PI);
        }
        private void ApproximatePosition(double position, out GeoPoint2D uv1, out GeoPoint2D uv2, out GeoPoint p)
        {
            lock (hashedPositions)
            {
                // Zuerst nachsehen, ob der Punkt schon bekannt ist
                (bool hasLower, double lowerKey, SurfacePoint lowerValue, bool hasUpper, double upperKey, SurfacePoint upperValue, bool exact, int exactIndex) = hashedPositions.Neighbors(position);
                if (exact)
                {
                    SurfacePoint found = hashedPositions.Values[exactIndex];
                    p = found.p3d;
                    uv1 = found.psurface1;
                    uv2 = found.psurface2;
                    DualSurfaceCurveDiagnostics.RecordCacheHit();
                    return;
                }
                Plane normalPlane; // Plane normal tu the BSpline or segment-polyline at position
                if (approxBSpline == null)
                {   // in the constructor we need to calculate a few basepoints before we can build the BSpline

                int ind = (int)Math.Floor(position * (basePoints.Length - 1));
                    if (ind < 0) ind = 0;
                    if (ind > basePoints.Length - 1) ind = basePoints.Length - 1;
                double d = position * (basePoints.Length - 1) - ind;
                GeoPoint location;
                if (d > 0.0 && ind < basePoints.Length - 1) location = basePoints[ind].p3d + d * (basePoints[ind + 1].p3d - basePoints[ind].p3d);
                else location = basePoints[ind].p3d;
                    if (ind == basePoints.Length - 1) --ind;
                GeoVector normal = basePoints[ind + 1].p3d - basePoints[ind].p3d;
                    normalPlane = new Plane(location, normal);
                                        }
                                        else
                                        {
                    GeoVector normal = (approxBSpline as ICurve).DirectionAt(position);
                    normalPlane = new Plane((approxBSpline as ICurve).PointAt(position), normal);
                                        }
                if (isTangential)
                                            {
                    GeoPoint2D uv1s, uv2s;
                    if (hasLower && hasUpper)
                    {
                        double d1 = (position - lowerKey) / (upperKey - lowerKey);
                        double d2 = (upperKey - position) / (upperKey - lowerKey);
                        uv1s = new GeoPoint2D((1.0 - d1) * lowerValue.psurface1.x + d1 * upperValue.psurface1.x, (1.0 - d1) * lowerValue.psurface1.y + d1 * upperValue.psurface1.y);
                        uv2s = new GeoPoint2D((1.0 - d1) * lowerValue.psurface2.x + d1 * upperValue.psurface2.x, (1.0 - d1) * lowerValue.psurface2.y + d1 * upperValue.psurface2.y);
                                            }
                    else if (hasLower)
                    {
                        uv1s = lowerValue.psurface1;
                        uv2s = lowerValue.psurface2;
                                        }
                    else if (hasUpper)
                    {
                        uv1s = upperValue.psurface1;
                        uv2s = upperValue.psurface2;
                                    }
                                    else
                                    {
                        uv1s = surface1.PositionOf(normalPlane.Location);
                        uv2s = surface2.PositionOf(normalPlane.Location);
                                        }

                    bool found = false;
                    uv1 = uv1s;
                    uv2 = uv2s;
                    SweptCircleSurface sweptContact = SweptContact;
                    if (sweptContact != null)
                    {   // the curve along which a pipe touches the other surface: the contact point follows from the spine
                        // the u parameter of the pipe is the parameter of its spine, the neighbours give a good estimate
                        double startU = (hasLower || hasUpper) ? (sweptContact == surface1 ? uv1s.x : uv2s.x) : double.NaN;
                        if (sweptContact == surface1) found = sweptContact.TryContactPoint(surface2, normalPlane, startU, out uv1, out uv2, out p);
                        else found = sweptContact.TryContactPoint(surface1, normalPlane, startU, out uv2, out uv1, out p);
                            }
                    if (!found) found = BoxedSurfaceExtension.FindTangentialIntersectionPoint(normalPlane.Location, normalPlane.Normal, surface1, surface2, out uv1, out uv2, uv1s, uv2s);
                    if (found)
                            {
                        // if (BoxedSurfaceExtension.FindTangentialIntersectionPointJ(normalPlane.Location, normalPlane.Normal, surface1, surface2, out uv1, out uv2))
                        // FindTangentialIntersectionPointJ is maybe faster, but we will have to check its reliability
                        p = new GeoPoint(surface1.PointAt(uv1), surface2.PointAt(uv2));
                        SurfacePoint spt = new SurfacePoint(p, uv1, uv2);
                        if (hasLower && hasUpper)
                        {
                            if (position - lowerKey < upperKey - position) spt.FixAgainstNeighbour(lowerValue, surface1, surface2);
                            else spt.FixAgainstNeighbour(upperValue, surface1, surface2);
                        }
                        else if (hasLower) spt.FixAgainstNeighbour(lowerValue, surface1, surface2);
                        else if (hasUpper) spt.FixAgainstNeighbour(upperValue, surface1, surface2);
                        else AnchorToNearestBasePoint(position, ref spt.psurface1, ref spt.psurface2);
                        hashedPositions[position] = spt;
                        uv1 = spt.psurface1;
                        uv2 = spt.psurface2;
                        if (DualSurfaceCurveDiagnostics.Enabled) DualSurfaceCurveDiagnostics.RecordRefinement("tangential solver", false,
                            approxBSpline != null, isTangential, surface1, uv1, surface2, uv2, normalPlane, p);
                                return;
                            }
                        }
                            else
                            {
                    p = normalPlane.Location;
                    bool solved = false;
                    // The known points of the curve (the base points, e.g. the marched points, and the points already
                    // calculated) are close by: their uv values give a much better start than the global PositionOf,
                    // which is expensive and may jump to a different part of the surface.
                    if (LocalStart(position, hasLower, lowerKey, lowerValue, hasUpper, upperKey, upperValue,
                        out uv1, out uv2, out GeoPoint expected, out double reach))
                    {
                        solved = SolveInPlane(normalPlane, ref uv1, ref uv2, out p)
                            && (p | expected) <= reach
                            && IsPlausibleIntersection(uv1, uv2, normalPlane, approxBSpline != null);
                        DualSurfaceCurveDiagnostics.Count(solved ? "IDSC.ApproximatePosition local start" : "IDSC.ApproximatePosition local start failed");
                    }
                    if (!solved)
                    {
                        uv1 = surface1.PositionOf(normalPlane.Location);
                        uv2 = surface2.PositionOf(normalPlane.Location);
                        AnchorToNearestBasePoint(position, ref uv1, ref uv2);
                        solved = SolveInPlane(normalPlane, ref uv1, ref uv2, out p)
                            && IsPlausibleIntersection(uv1, uv2, normalPlane, approxBSpline != null);
                        if (!solved) p = normalPlane.Location;
                        }
                    if (solved)
                    {
                        SurfacePoint spt = new SurfacePoint(p, uv1, uv2);
                        if (hasLower && hasUpper)
                        {
                            if (position - lowerKey < upperKey - position) spt.FixAgainstNeighbour(lowerValue, surface1, surface2);
                            else spt.FixAgainstNeighbour(upperValue, surface1, surface2);
                        }
                        else if (hasLower) spt.FixAgainstNeighbour(lowerValue, surface1, surface2);
                        else if (hasUpper) spt.FixAgainstNeighbour(upperValue, surface1, surface2);
                        else AnchorToNearestBasePoint(position, ref spt.psurface1, ref spt.psurface2);
                        hashedPositions[position] = spt;
                        uv1 = spt.psurface1;
                        uv2 = spt.psurface2;
                        if (DualSurfaceCurveDiagnostics.Enabled) DualSurfaceCurveDiagnostics.RecordRefinement("transversal solver (LM)", false,
                            approxBSpline != null, isTangential, surface1, uv1, surface2, uv2, normalPlane, p);
                        return;
                    }
                }
                // we should not reach this point. It could be there is an inner point, which is tangential or the curve is tangential but isTangential is false
                {
                    p = normalPlane.Location;
                    uv1 = surface1.PositionOf(normalPlane.Location);
                    uv2 = surface2.PositionOf(normalPlane.Location);
                    SurfacePoint spt = new SurfacePoint(p, uv1, uv2);
                    if (hasLower && hasUpper)
                    {
                        if (position - lowerKey < upperKey - position) spt.FixAgainstNeighbour(lowerValue, surface1, surface2);
                        else spt.FixAgainstNeighbour(upperValue, surface1, surface2);
                    }
                    else if (hasLower) spt.FixAgainstNeighbour(lowerValue, surface1, surface2);
                    else if (hasUpper) spt.FixAgainstNeighbour(upperValue, surface1, surface2);
                    else AnchorToNearestBasePoint(position, ref spt.psurface1, ref spt.psurface2);
                    uv1 = spt.psurface1;
                    uv2 = spt.psurface2;
                    hashedPositions[position] = spt;
                    if (DualSurfaceCurveDiagnostics.Enabled) DualSurfaceCurveDiagnostics.RecordRefinement(
                        isTangential ? "fallback after the tangential solver failed" : "fallback after the transversal solver failed", true,
                        approxBSpline != null, isTangential, surface1, uv1, surface2, uv2, normalPlane, p);
                        }
                    }
                }
        /// <summary>
        /// The common point of <paramref name="plane"/> and the two surfaces, from the start values <paramref name="uv1"/>
        /// and <paramref name="uv2"/>: Newton's method (<see cref="SurfaceIntersectionNewton"/>), and where it gives up,
        /// which it does where the surfaces (almost) touch, the damped Levenberg-Marquardt solver.
        /// </summary>
        private bool SolveInPlane(Plane plane, ref GeoPoint2D uv1, ref GeoPoint2D uv2, out GeoPoint p)
        {
            if (SurfaceIntersectionNewton.PlaneAndSurfaces(plane, surface1, surface2, ref uv1, ref uv2, out p)) return true;
            GeoPoint2D uvplane = GeoPoint2D.Origin;
            p = plane.Location;
            return BoxedSurfaceExtension.SurfacesIntersectionLM(new PlaneSurface(plane), surface1, surface2, ref uvplane, ref uv1, ref uv2, ref p);
            }
        /// <summary>
        /// Start values for the uv parameters of the curve point at <paramref name="position"/>, interpolated between the
        /// nearest known points of the curve before and after that position: the base points and the points calculated so
        /// far (<paramref name="lowerValue"/>, <paramref name="upperValue"/> from <see cref="hashedPositions"/>).
        /// <paramref name="expected"/> is the point interpolated in the same way and <paramref name="reach"/> how far from it
        /// a solution found from these values may plausibly be: the distance between the two known points. A solution
        /// further away belongs to a different part of the intersection (e.g. a neighbouring curve, as in SplitBug3).
        /// The start values are deliberately not moved towards the location of the normal plane: while the approximating
        /// spline is not yet exact, that location may be closer to a neighbouring curve than to this one.
        /// Returns false, when there are no such points.
        /// </summary>
        private bool LocalStart(double position, bool hasLower, double lowerKey, SurfacePoint lowerValue, bool hasUpper, double upperKey,
            SurfacePoint upperValue, out GeoPoint2D uv1, out GeoPoint2D uv2, out GeoPoint expected, out double reach)
        {
            uv1 = uv2 = GeoPoint2D.Origin;
            expected = GeoPoint.Origin;
            reach = 0.0;
            if (basePoints.Length < 2) return false;
            // the positions of the base points: while there is no approximating spline yet, base point i is at i/(n-1),
            // the spline is parametrized by the chord length of the base points
            double[] fractions;
            if (approxBSpline == null)
            {
                fractions = new double[basePoints.Length];
                for (int i = 0; i < fractions.Length; i++) fractions[i] = (double)i / (fractions.Length - 1);
            }
            else fractions = ChordFractions();
            int index = Array.BinarySearch(fractions, position);
            if (index < 0) index = ~index - 1; // the last base point before position
            index = Math.Max(0, Math.Min(fractions.Length - 2, index));
            double lowPos = fractions[index], highPos = fractions[index + 1];
            SurfacePoint low = basePoints[index], high = basePoints[index + 1];
            // the points calculated so far are used, when they are closer to position than the base points
            if (hasLower && lowerKey > lowPos && lowerKey <= position)
            {
                low = lowerValue;
                lowPos = lowerKey;
            }
            if (hasUpper && upperKey < highPos && upperKey >= position)
            {
                high = upperValue;
                highPos = upperKey;
            }
            high.FixAgainstNeighbour(low, surface1, surface2);
            double d = highPos > lowPos ? Math.Max(0.0, Math.Min(1.0, (position - lowPos) / (highPos - lowPos))) : 0.0;
            uv1 = new GeoPoint2D((1.0 - d) * low.psurface1.x + d * high.psurface1.x, (1.0 - d) * low.psurface1.y + d * high.psurface1.y);
            uv2 = new GeoPoint2D((1.0 - d) * low.psurface2.x + d * high.psurface2.x, (1.0 - d) * low.psurface2.y + d * high.psurface2.y);
            expected = low.p3d + d * (high.p3d - low.p3d);
            reach = (low.p3d | high.p3d) + 100 * Precision.eps;
            return true;
        }
        /// <summary>
        /// Debug check that the uv values of the base points lie on both surfaces at their 3d points (used by the debug code
        /// of <see cref="BRepOperation"/>).
        /// </summary>
        [System.Diagnostics.Conditional("DEBUG")]
        internal void CheckSurfaceParameters()
        {
            for (int i = 0; i < basePoints.Length; i++)
            {
                double d1 = surface1.PointAt(basePoints[i].psurface1) | basePoints[i].p3d;
                double d2 = surface2.PointAt(basePoints[i].psurface2) | basePoints[i].p3d;
                System.Diagnostics.Debug.Assert(d1 < Precision.eps * 100 && d2 < Precision.eps * 100, "InterpolatedDualSurfaceCurve: base point not on its surfaces");
            }
        }
        /// <summary>
        /// The point of the curve at <paramref name="position"/> as a smooth function of the position, for an integral along
        /// the curve (#459): the uv values on both surfaces.
        /// <para>
        /// The former <see cref="ApproximatePosition(double, out GeoPoint2D, out GeoPoint2D, out GeoPoint)"/> intersected the
        /// surfaces on a plane through the chord of the base points where the plane of the approximating polynom failed, and
        /// the position of its points along the curve jumped. Now ApproximatePosition always intersects the surfaces on the
        /// plane perpendicular to the approximating spline at <paramref name="position"/> (which is smooth), starting from the
        /// neighbouring known points, so it is smooth as soon as the spline exists. This method only makes sure of that.
        /// </para>
        /// <para>
        /// ApproximatePosition starts from the neighbouring known points, so which point of the normal plane it finds depends
        /// on the points computed before; where the curve turns sharply (crossing cylinders of almost equal radius) the plane
        /// meets the curve more than once and the volume integrated along the curve was 2e-4 off. As on master (#459), the
        /// point is therefore taken by Newton's method on that plane, starting at the point of the spline, and only accepted
        /// when it is within the distance of the neighbouring base points; otherwise the result of ApproximatePosition is
        /// returned. The result is not cached.
        /// </para>
        /// </summary>
        internal void SmoothPosition(double position, out GeoPoint2D uv1, out GeoPoint2D uv2)
        {
            BSpline spline = ApproxBSpline; // the exact points are calculated in the normal planes of this spline, so it must exist
            ApproximatePosition(position, out uv1, out uv2, out GeoPoint _); // the period for the result below
            if (spline == null || isTangential || position <= 0.0 || position >= 1.0) return;
            double[] fractions = ChordFractions();
            int ind = 0;
            while (ind < fractions.Length - 2 && fractions[ind + 1] <= position) ++ind;
            if (ind + 1 >= basePoints.Length) return;
            double chord = basePoints[ind].p3d | basePoints[ind + 1].p3d;
            GeoPoint onPlane = (spline as ICurve).PointAt(position);
            Plane pln;
            try { pln = new Plane(onPlane, (spline as ICurve).DirectionAt(position)); }
            catch (PlaneException) { return; }
            GeoPoint2D s1 = NearestPeriod(surface1, surface1.PositionOf(onPlane), uv1);
            GeoPoint2D s2 = NearestPeriod(surface2, surface2.PositionOf(onPlane), uv2);
            GeoPoint p1 = surface1.PointAt(s1), p2 = surface2.PointAt(s2);
            double tolerance = Math.Max(chord, Precision.eps) * 1e-12;
            bool converged = false;
            for (int i = 0; i < 32 && !converged; i++)
            {   // the tangent planes of both surfaces at p1 and p2 and the plane pln meet in one point
                GeoVector du1 = surface1.UDirection(s1), dv1 = surface1.VDirection(s1);
                GeoVector du2 = surface2.UDirection(s2), dv2 = surface2.VDirection(s2);
                GeoVector du3 = pln.DirectionX, dv3 = pln.DirectionY;
                Matrix m = DenseMatrix.OfArray(new double[,]
                {
                    {du1.x,dv1.x,0,0,du3.x,dv3.x},
                    {du1.y,dv1.y,0,0,du3.y,dv3.y},
                    {du1.z,dv1.z,0,0,du3.z,dv3.z},
                    {0,0,du2.x,dv2.x,du3.x,dv3.x},
                    {0,0,du2.y,dv2.y,du3.y,dv3.y},
                    {0,0,du2.z,dv2.z,du3.z,dv3.z},
                });
                Matrix sol = (Matrix)m.Solve(DenseMatrix.OfArray(new double[,] { { onPlane.x - p1.x }, { onPlane.y - p1.y }, { onPlane.z - p1.z },
                    { onPlane.x - p2.x }, { onPlane.y - p2.y }, { onPlane.z - p2.z } }));
                if (!sol.IsValid()) return;
                s1 = new GeoPoint2D(s1.x + sol[0, 0], s1.y + sol[1, 0]);
                s2 = new GeoPoint2D(s2.x + sol[2, 0], s2.y + sol[3, 0]);
                GeoPoint q1 = surface1.PointAt(s1), q2 = surface2.PointAt(s2);
                if (!q1.IsValid || !q2.IsValid) return;
                converged = (q1 | p1) < tolerance && (q2 | p2) < tolerance;
                p1 = q1;
                p2 = q2;
            }
            if (!converged || (p1 | p2) > Precision.eps || Math.Abs(pln.Distance(p1)) > Precision.eps) return;
            if ((p1 | onPlane) > chord || (p1 | basePoints[ind].p3d) > 2 * chord || (p1 | basePoints[ind + 1].p3d) > 2 * chord) return;
            uv1 = NearestPeriod(surface1, s1, uv1);
            uv2 = NearestPeriod(surface2, s2, uv2);
        }
        /// <summary><paramref name="uv"/> moved by whole periods of <paramref name="surface"/> as close as possible to <paramref name="near"/>.</summary>
        private static GeoPoint2D NearestPeriod(ISurface surface, GeoPoint2D uv, GeoPoint2D near)
        {
            if (surface.IsUPeriodic) uv.x += surface.UPeriod * Math.Round((near.x - uv.x) / surface.UPeriod);
            if (surface.IsVPeriodic) uv.y += surface.VPeriod * Math.Round((near.y - uv.y) / surface.VPeriod);
            return uv;
        }
        /// <summary>
        /// The positions of the inner base points on this curve (estimated by <see cref="ChordFractions"/>), sorted. Breaks for
        /// an integral along the curve with <see cref="SmoothPosition"/>, see ShellMetrics.
        /// </summary>
        internal double[] SmoothSegmentBreaks
        {
            get
            {
                double[] fractions = ChordFractions();
                if (fractions.Length <= 2) return new double[0];
                double[] res = new double[fractions.Length - 2];
                Array.Copy(fractions, 1, res, 0, res.Length);
                return res;
            }
        }
        internal BoundingRect Domain1
        {
            get
            {
                BoundingRect res = BoundingRect.EmptyBoundingRect;
                for (int i = 0; i < basePoints.Length; i++)
                {
                    res.MinMax(basePoints[i].psurface1);
                }
                return res;
            }
        }
        internal BoundingRect Domain2
        {
            get
            {
                BoundingRect res = BoundingRect.EmptyBoundingRect;
                for (int i = 0; i < basePoints.Length; i++)
                {
                    res.MinMax(basePoints[i].psurface2);
                }
                return res;
            }
        }
        /// <inheritdoc/>
        public override GeoVector StartDirection
        {
            get
            {
                GeoVector adir = (ApproxBSpline as ICurve).StartDirection;
                if (isTangential)
                {
                    return adir;
                }
                else
                {
                GeoVector v = surface1.GetNormal(basePoints[0].psurface1) ^ surface2.GetNormal(basePoints[0].psurface2);
                    if (v.Length < 1e-5) return adir; // if the two surfaces are tangential at the start point, then the cross product is zero and we take the direction of the approximating BSpline)
                    if (v * adir < 0.0) v.Reverse(); // n1 x n2 is the tangent up to its sign, the spline tells which way the curve runs
                    v.Length = adir.Length; // make the same lengt as the approximating BSpline would have. This is very close
                return v;
            }
        }
        }
        public override GeoVector EndDirection
        {
            get
            {
                GeoVector adir = (ApproxBSpline as ICurve).EndDirection;
                if (isTangential)
                {
                    return adir;
                }
                else
                {
                GeoVector v = surface1.GetNormal(basePoints[basePoints.Length - 1].psurface1) ^ surface2.GetNormal(basePoints[basePoints.Length - 1].psurface2);
                    if (v.Length < 1e-5) return adir; // if the two surfaces are tangential at the end point, then the cross product is zero and we take the direction of the approximating BSpline
                    if (v * adir < 0.0) v.Reverse(); // n1 x n2 is the tangent up to its sign, the spline tells which way the curve runs
                    v.Length = adir.Length; // make the same lengt as the approximating BSpline would have. This is very close to the factual length
                return v;
            }
        }
        }
        public override GeoVector DirectionAt(double Position)
        {
            return (ApproxBSpline as ICurve).DirectionAt(Position);
        }
        /// <inheritdoc/>
        public override GeoPoint PointAt(double Position)
        {
            return (ApproxBSpline as ICurve).PointAt(Position);
        }
        /// <inheritdoc/>
        public override double PositionAtLength(double position)
        {
            return (ApproxBSpline as ICurve).PositionAtLength(position);
        }
        /// <inheritdoc/>
        public override double PositionOf(GeoPoint p)
        {
            double ppos = TetraederHull.PositionOf(p);
            double pos1 = (ApproxBSpline as ICurve).PositionOf(p);

            if ((pos1 != double.MaxValue) && (PointAt(pos1) | p) < (PointAt(ppos) | p))
                return pos1;

            return ppos;
        }
        /// <inheritdoc/>
        public override double PositionOf(GeoPoint p, double prefer)
        {
            return (ApproxBSpline as ICurve).PositionOf(p, prefer);
        }
        /// <inheritdoc/>
        public override double PositionOf(GeoPoint p, Plane pl)
        {   // FindSnapPoint uses this
            return (ApproxBSpline as ICurve).PositionOf(p, pl);
        }
        // the length of the curve, valid as long as approxBSpline is the spline it was measured with
        private double cachedLength = double.NaN;
        private BSpline lengthOfSpline;
        /// <summary>
        /// The arc length of the intersection curve itself, measured from its exact points (on both surfaces), not the
        /// length of the approximating spline: that one depends on the base points, so the parts of a split curve, each
        /// with its own spline, did not add up to the length of the whole curve (about 1e-8 relative). The exact points
        /// are found in the planes perpendicular to the approximating spline, which is a smooth parametrization.
        /// </summary>
        /// <summary>
        /// The length of the approximating spline: cheap, and within the precision of the approximation, but the pieces of a
        /// split curve do not add up exactly (see <see cref="Length"/>). For internal uses which only need a scale or an
        /// order, like a tolerance or sorting edges: the exact <see cref="Length"/> solves the intersection at every point
        /// of a Romberg integration, and asking it for every new curve made a chamfer several times slower.
        /// </summary>
        internal double ApproximateLength
        {
            get
            {
                try
                {
                    double l = (ApproxBSpline as ICurve).Length;
                    if (l > 0.0 && !double.IsNaN(l) && !double.IsInfinity(l)) return l;
                }
                catch (Exception e)
                {
                    if (e is System.Threading.ThreadAbortException) throw;
                }
                return Length;
            }
        }
        public override double Length
        {
            get
            {
                BSpline spline = ApproxBSpline;
                if (spline != null && ReferenceEquals(spline, lengthOfSpline) && !double.IsNaN(cachedLength)) return cachedLength;
                try
                {
                    double l = ArcLength.FromPoints(pos =>
                    {
                        ApproximatePosition(pos, out GeoPoint2D _, out GeoPoint2D _, out GeoPoint p);
                        return p;
                    }, 0.0, 1.0, SmoothSegmentBreaks);
                    if (l > 0.0 && !double.IsNaN(l) && !double.IsInfinity(l))
                    {
                        cachedLength = l;
                        lengthOfSpline = approxBSpline;
                        return l;
                    }
                }
                catch (Exception e)
                {
                    if (e is System.Threading.ThreadAbortException) throw;
                }
                try
                {   // the approximating spline is what PointAt and DirectionAt return
                    double l = (ApproxBSpline as ICurve).Length;
                    if (l > 0.0 && !double.IsNaN(l) && !double.IsInfinity(l)) return l;
                }
                catch (Exception e)
                {
                    if (e is System.Threading.ThreadAbortException) throw;
                }
                // fallback: the chord sum, a rough estimate which should never be 0
                double d = 0.0;
                for (int i = 0; i < basePoints.Length - 1; ++i)
                {
                    d += basePoints[i].p3d | basePoints[i + 1].p3d;
                }
                return d;
            }
        }
        /// <summary>
        /// The positions of the base points on this curve. They come from the approximating spline, which is
        /// parametrized by the chord length of the base points: base point i is in general not at i/(n-1).
        /// </summary>
        /// <summary>
        /// The fractions of the length of the base polygon at the base points, 0 at the first and 1 at the last. The
        /// approximating spline is parametrized by the chord length of the base points, so this estimates their
        /// positions well enough to find the base point next to a position - without a PositionOf. For a closed curve
        /// it tells the first base point from the last, which are the same point in space.
        /// </summary>
        internal double[] ChordFractions()
        {
            double[] res = new double[basePoints.Length];
            for (int i = 1; i < res.Length; i++) res[i] = res[i - 1] + (basePoints[i].p3d | basePoints[i - 1].p3d);
            double total = res[res.Length - 1];
            for (int i = 1; i < res.Length; i++) res[i] = total > 0.0 ? res[i] / total : (double)i / (res.Length - 1);
            res[res.Length - 1] = 1.0;
            return res;
        }
        /// <summary>The index of the value in the ascending <paramref name="values"/> which is nearest to <paramref name="value"/>.</summary>
        internal static int NearestIndex(double[] values, double value)
        {
            int index = Array.BinarySearch(values, value);
            if (index >= 0) return index;
            index = ~index; // the first value greater than value
            if (index == 0) return 0;
            if (index == values.Length) return values.Length - 1;
            return value - values[index - 1] <= values[index] - value ? index - 1 : index;
        }
        private double[] BasePointPositions()
        {
            double[] res = new double[basePoints.Length];
            for (int i = 1; i < basePoints.Length - 1; i++) res[i] = PositionOf(basePoints[i].p3d);
            res[basePoints.Length - 1] = 1.0;
            return res;
        }
        public override ICurve[] Split(double Position)
        {
            double[] positions = BasePointPositions();
            SurfacePoint splitPoint;
            int atBasePoint = Array.FindIndex(positions, pos => Math.Abs(pos - Position) < 1e-9);
            if (atBasePoint >= 0) splitPoint = basePoints[atBasePoint]; // keep the exact point
            else
                {
                ApproximatePosition(Position, out GeoPoint2D uv1, out GeoPoint2D uv2, out GeoPoint p);
                splitPoint = new SurfacePoint(p, uv1, uv2);
                }
            List<SurfacePoint> l1 = new List<SurfacePoint> { basePoints[0] };
            List<SurfacePoint> l2 = new List<SurfacePoint>();
            for (int i = 1; i < basePoints.Length - 1; i++)
            {   // base points very close to the split position would make a tiny segment, they are left out (as in Trim)
                if (positions[i] < Position - 1e-3) l1.Add(basePoints[i]);
                else if (positions[i] > Position + 1e-3) l2.Add(basePoints[i]);
            }
            l2.Add(basePoints[basePoints.Length - 1]);
            l1.Add(splitPoint);
            l2.Insert(0, splitPoint);
            for (int i = l1.Count - 1; i > 0; --i)
            {
                if ((l1[i].p3d | l1[i - 1].p3d) == 0.0) l1.RemoveAt(i);
            }
            for (int i = l2.Count - 1; i > 0; --i)
            {
                if ((l2[i].p3d | l2[i - 1].p3d) == 0.0) l2.RemoveAt(i);
            }
            InterpolatedDualSurfaceCurve dsc1 = new InterpolatedDualSurfaceCurve(surface1.Clone(), surface2.Clone(), l1.ToArray(), isTangential);
            InterpolatedDualSurfaceCurve dsc2 = new InterpolatedDualSurfaceCurve(surface1.Clone(), surface2.Clone(), l2.ToArray(), isTangential);
            return new ICurve[] { dsc1, dsc2 };
        }

        /// <summary>
        /// Computes the uv values of the base points anew from their 3d points, e.g. after the domain of a surface was
        /// set: PositionOf puts them into that domain.
        /// </summary>
        internal void RecalcSurfacePoints()
        {
            DualSurfaceCurveDiagnostics.Count("IDSC.RecalcSurfacePoints");
            for (int i = 0; i < basePoints.Length; i++)
            {
                basePoints[i].psurface1 = surface1.PositionOf(basePoints[i].p3d);
                basePoints[i].psurface2 = surface2.PositionOf(basePoints[i].p3d);
            }
            InvalidateSecondaryData();
            AnchorBasePoints();
        }

        /// <inheritdoc/>
        public override ICurve[] Split(double Position1, double Position2)
        {   // only for closed curves: one part from the smaller to the bigger position, the other one across the start point
            if (Position2 < Position1) (Position1, Position2) = (Position2, Position1);
            double[] positions = BasePointPositions();
            ApproximatePosition(Position1, out GeoPoint2D uv1, out GeoPoint2D uv2, out GeoPoint p);
            SurfacePoint p1 = new SurfacePoint(p, uv1, uv2);
            ApproximatePosition(Position2, out uv1, out uv2, out p);
            SurfacePoint p2 = new SurfacePoint(p, uv1, uv2);
            List<SurfacePoint> l1 = new List<SurfacePoint> { p1 };
            List<SurfacePoint> l2 = new List<SurfacePoint> { p2 };
            // the last base point of a closed curve is the first one again, so it is not used here
            for (int i = 0; i < basePoints.Length - 1; i++)
            {
                if (positions[i] > Position1 + 1e-3 && positions[i] < Position2 - 1e-3) l1.Add(basePoints[i]);
            }
            for (int i = 0; i < basePoints.Length - 1; i++)
            {
                if (positions[i] > Position2 + 1e-3) l2.Add(basePoints[i]);
            }
            for (int i = 0; i < basePoints.Length - 1; i++)
            {
                if (positions[i] < Position1 - 1e-3) l2.Add(basePoints[i]);
            }
                l1.Add(p2);
                l2.Add(p1);
            InterpolatedDualSurfaceCurve dsc1 = new InterpolatedDualSurfaceCurve(surface1.Clone(), surface2.Clone(), l1.ToArray(), isTangential);
            InterpolatedDualSurfaceCurve dsc2 = new InterpolatedDualSurfaceCurve(surface1.Clone(), surface2.Clone(), l2.ToArray(), isTangential);
            return new ICurve[] { dsc1, dsc2 };
        }
        /// <inheritdoc/>
        public override bool IsClosed
        {
            get
            {
                return Precision.IsEqual(StartPoint, EndPoint);
            }
        }
        /// <inheritdoc/>
        public override void Reverse()
        {
            DualSurfaceCurveDiagnostics.Count("IDSC.Reverse");
            Array.Reverse(basePoints);
            // The approximating spline is reversed instead of being recalculated: position p becomes 1-p, which is also
            // what the chord fractions of the reversed base points give. It is shared with clones of this curve and
            // never modified in place, so a reversed copy is made.
            BSpline reversed = approxBSpline?.Clone() as BSpline;
            if (reversed != null) (reversed as ICurve).Reverse();
            KeyValuePair<double, SurfacePoint>[] calculated;
            lock (hashedPositions) calculated = hashedPositions.ToArray();
            InvalidateSecondaryData();
            approxBSpline = reversed;
            if (reversed != null)
            {
                lock (hashedPositions)
                {
                    foreach (KeyValuePair<double, SurfacePoint> kv in calculated) hashedPositions[1.0 - kv.Key] = kv.Value;
                }
            }
        }
        /// <summary>
        /// Joins pieces of intersection curves of the same two surfaces, which meet at their end points, to as few curves
        /// as possible. The orientation of the pieces is arbitrary, a piece is reversed when necessary. A chain, which
        /// returns to its start point, gives a closed curve, otherwise an open curve results. The base points of the
        /// pieces are concatenated, the joining point is used only once, and then thinned out (see <see cref="ThinOut"/>).
        /// <para>
        /// The pieces are only joined, when all of them lie on the same two surfaces (the same objects in the same order)
        /// and have the same tangential state. Otherwise or when nothing can be joined, <paramref name="pieces"/> is
        /// returned unchanged.
        /// </para>
        /// </summary>
        /// <param name="pieces">the curve pieces, they are not modified</param>
        /// <param name="tolerance">maximum distance of two end points that are considered to be the same point</param>
        /// <returns>the joined curves</returns>
        internal static InterpolatedDualSurfaceCurve[] Join(InterpolatedDualSurfaceCurve[] pieces, double tolerance)
        {
            if (pieces.Length < 2) return pieces;
            ISurface s1 = pieces[0].surface1, s2 = pieces[0].surface2;
            bool tangential = pieces[0].isTangential;
            for (int i = 1; i < pieces.Length; i++)
            {
                if (pieces[i].surface1 != s1 || pieces[i].surface2 != s2 || pieces[i].isTangential != tangential) return pieces;
            }
            // the base points of the pieces, which have not been used yet, with the index of their piece
            List<(SurfacePoint[] points, int index)> open = new List<(SurfacePoint[], int)>(pieces.Length);
            for (int i = 0; i < pieces.Length; i++) open.Add(((SurfacePoint[])pieces[i].basePoints.Clone(), i));
            List<InterpolatedDualSurfaceCurve> res = new List<InterpolatedDualSurfaceCurve>();
            bool joinedAny = false;
            while (open.Count > 0)
            {
                int startIndex = open[open.Count - 1].index;
                List<SurfacePoint> chain = new List<SurfacePoint>(open[open.Count - 1].points);
                open.RemoveAt(open.Count - 1);
                int numPieces = 1;
                // extend the chain at its end, then reverse it and extend at the other end
                for (int side = 0; side < 2; side++)
                {
                    while (open.Count > 0 && (chain[0].p3d | chain[chain.Count - 1].p3d) > tolerance)
                    {
                        GeoPoint end = chain[chain.Count - 1].p3d;
                        int best = -1;
                        bool reverse = false;
                        double minDist = tolerance;
                        for (int i = 0; i < open.Count; i++)
                        {
                            SurfacePoint[] candidate = open[i].points;
                            double ds = end | candidate[0].p3d;
                            double de = end | candidate[candidate.Length - 1].p3d;
                            if (ds <= minDist) { minDist = ds; best = i; reverse = false; }
                            if (de < minDist) { minDist = de; best = i; reverse = true; }
                        }
                        if (best < 0) break; // the chain ends here
                        SurfacePoint[] toAppend = open[best].points;
                        open.RemoveAt(best);
                        if (reverse) Array.Reverse(toAppend);
                        // the first point of toAppend is the last point of the chain
                        for (int i = 1; i < toAppend.Length; i++)
                        {
                            SurfacePoint sp = toAppend[i];
                            sp.FixAgainstNeighbour(chain[chain.Count - 1], s1, s2); // continuous uv values on periodic surfaces
                            chain.Add(sp);
                        }
                        ++numPieces;
                    }
                    if ((chain[0].p3d | chain[chain.Count - 1].p3d) <= tolerance) break; // closed, no need to look at the other end
                    if (side == 0) chain.Reverse();
                }
                if (numPieces == 1)
                {   // nothing to join with: keep the original piece
                    res.Add(pieces[startIndex]);
                    continue;
                }
                joinedAny = true;
                if ((chain[0].p3d | chain[chain.Count - 1].p3d) <= tolerance)
                {   // closed: the last point is exactly the first point (in the period next to its predecessor)
                    SurfacePoint last = chain[0];
                    last.FixAgainstNeighbour(chain[chain.Count - 2], s1, s2);
                    chain[chain.Count - 1] = last;
                }
                res.Add(new InterpolatedDualSurfaceCurve(s1, s2, ThinOut(chain, thinOutMaxTurn).ToArray(), tangential));
            }
            return joinedAny ? res.ToArray() : pieces;
        }
        /// <summary>
        /// The maximum angle by which the tangent of the curve may turn between two neighbouring base points, which
        /// remain after <see cref="ThinOut"/>.
        /// </summary>
        internal const double thinOutMaxTurn = Math.PI / 18.0; // 10 degrees
        /// <summary>
        /// Reduces a dense sequence of points of an intersection curve (e.g. from marching) to the base points needed for
        /// an <see cref="InterpolatedDualSurfaceCurve"/>: the base points only guide the calculation of the curve points,
        /// which are always computed exactly on both surfaces, so they need not be dense. A point is kept, when the
        /// tangent of the curve turns by more than <paramref name="maxTurn"/> between the last kept point and the next one.
        /// The tangents are estimated from the neighbouring points, so the input must be dense. The first and the last
        /// point are always kept, and at least one inner point remains.
        /// </summary>
        internal static List<SurfacePoint> ThinOut(IList<SurfacePoint> points, double maxTurn)
        {
            int n = points.Count;
            if (n <= 3) return new List<SurfacePoint>(points);
            GeoVector[] tangent = new GeoVector[n];
            for (int i = 0; i < n; i++)
            {
                GeoVector t = points[Math.Min(i + 1, n - 1)].p3d - points[Math.Max(i - 1, 0)].p3d;
                tangent[i] = t.Length > 0.0 ? t.Normalized : GeoVector.NullVector;
            }
            double cosMax = Math.Cos(maxTurn);
            List<SurfacePoint> res = new List<SurfacePoint> { points[0] };
            int kept = 0;
            for (int j = 1; j < n - 1; j++)
            {
                GeoVector chord = points[j + 1].p3d - points[kept].p3d;
                bool turnsTooMuch = !tangent[kept].IsNullVector() && !tangent[j + 1].IsNullVector() && tangent[kept] * tangent[j + 1] < cosMax;
                // the chord to the next point must still follow the tangent at the last kept point
                if (!turnsTooMuch && !tangent[kept].IsNullVector() && chord.Length > 0.0) turnsTooMuch = chord.Normalized * tangent[kept] < cosMax;
                if (turnsTooMuch)
                {   // the next point is too far around the bend: j is the last point we can go to
                    res.Add(points[j]);
                    kept = j;
                }
            }
            if (res.Count == 1) res.Add(points[n / 2]); // keep at least one inner point
            res.Add(points[n - 1]);
            return res;
        }
        /// <inheritdoc/>
        public override void Trim(double StartPos, double EndPos)
        {
            if (StartPos <= Precision.eps && EndPos >= 1 - Precision.eps) return; // trim from start to end, nothing to do
            DualSurfaceCurveDiagnostics.Count("IDSC.Trim");
            // the positions are positions on the approximating spline. Without it (e.g. right after Reverse, which discards
            // it) ApproximatePosition would interpret them as indices of the base points and find other points
            _ = ApproxBSpline;
            List<SurfacePoint> spl = new List<SurfacePoint>();
            GeoPoint2D uv1, uv2;
            GeoPoint p;
            ApproximatePosition(StartPos, out uv1, out uv2, out p);
            spl.Add(new SurfacePoint(p, uv1, uv2));
            if (StartPos > EndPos && IsClosed)
            {
                for (int i = 0; i < basePoints.Length; ++i)
                {
                    double pos = (double)i / (double)(basePoints.Length - 1);
                    pos = PositionOf(basePoints[i].p3d);
                    // keine fast identischen Punkte zufügen, die führen zu Nullvektoren in der Differenz
                    if (pos > StartPos + 1e-3) spl.Add(basePoints[i]);
                }
                for (int i = 1; i < basePoints.Length; ++i)
                {
                    double pos = (double)i / (double)(basePoints.Length - 1);
                    pos = PositionOf(basePoints[i].p3d);
                    // keine fast identischen Punkte zufügen, die führen zu Nullvektoren in der Differenz
                    if (pos < EndPos - 1e-3) spl.Add(basePoints[i]);
                    else break;
                }
            }
            else
            {
                for (int i = 0; i < basePoints.Length; ++i)
                {
                    double pos = (double)i / (double)(basePoints.Length - 1);
                    pos = PositionOf(basePoints[i].p3d);
                    // keine fast identischen Punkte zufügen, die führen zu Nullvektoren in der Differenz
                    if (pos > StartPos + 1e-3 && pos < EndPos - 1e-3) spl.Add(basePoints[i]);
                }
                if (spl.Count == 1)
                {   // es müssen mindesten 3 basepoints vorhanden sein
                    double pos = (EndPos + StartPos) / 2.0;
                    ApproximatePosition(pos, out uv1, out uv2, out p);
                    spl.Add(new SurfacePoint(p, uv1, uv2));
                }
            }
            ApproximatePosition(EndPos, out uv1, out uv2, out p);
            spl.Add(new SurfacePoint(p, uv1, uv2));
            basePoints = spl.ToArray();
            InvalidateSecondaryData();
            BSpline init = ApproxBSpline;
        }
        /// <inheritdoc/>
        public override IGeoObject Clone()
        {
            return new InterpolatedDualSurfaceCurve(this);
            }
        /// <summary>
        /// A clone which shares nothing with this curve that changes while it is used, so that it can be used on another
        /// thread. <see cref="Clone"/> keeps the approximating spline of the original, whose caches (e.g. its TetraederHull)
        /// are filled on demand; here it is cloned as well. The surfaces are cloned in both cases.
        /// </summary>
        internal InterpolatedDualSurfaceCurve CloneUnshared()
        {
            InterpolatedDualSurfaceCurve res = new InterpolatedDualSurfaceCurve(this);
            if (approxBSpline != null) res.approxBSpline = approxBSpline.Clone() as BSpline;
            return res;
        }
        /// <summary>
        /// The copy <see cref="Clone"/> makes: the same base points and flag, and the same approximating
        /// spline, which is never modified in place, only replaced. The surfaces are cloned, because BRep operations
        /// need independent surfaces.
        /// <para>
        /// Clone used to rebuild the curve with the constructor, which refined the inner base points again, filled
        /// them up to nine and removed close ones. So a clone was a slightly different curve than its original, and
        /// most constructions of this class are clones.
        /// </para>
        /// </summary>
        private InterpolatedDualSurfaceCurve(InterpolatedDualSurfaceCurve toCopy)
            : this()
        {
            DualSurfaceCurveDiagnostics.ConstructionProbe probe = DualSurfaceCurveDiagnostics.BeginConstruction();
            surface1 = toCopy.surface1.Clone();
            surface2 = toCopy.surface2.Clone();
            basePoints = toCopy.basePoints.Clone() as SurfacePoint[];
            isTangential = toCopy.isTangential;
            approxBSpline = toCopy.approxBSpline;
            DualSurfaceCurveDiagnostics.EndConstruction(probe, surface1, surface2, basePoints, isTangential);
        }
        internal void SetSurfaces(ISurface surface1, ISurface surface2, bool swapped)
        {
            DualSurfaceCurveDiagnostics.Count("IDSC.SetSurfaces");
#if DEBUG
            bool ok = swapped == surface1.SameGeometry(BoundingRect.UnitBoundingRect, this.surface2, BoundingRect.UnitBoundingRect, 1e-6, out ModOp2D dumy);
#endif
            bool ok1 = SameSurface(surface1, this.surface1);
            bool ok2 = SameSurface(surface2, this.surface2);
            if (ok1 && ok2)
            {
                this.surface1 = surface1;
                this.surface2 = surface2;
                return;
            }
            else
            {
                ok1 = SameSurface(surface1, this.surface2);
                ok2 = SameSurface(surface2, this.surface1);
                if (ok1 && ok2)
                {
                    this.surface1 = surface1;
                    this.surface2 = surface2;
                    // if (swapped)
                    {
                        if (basePoints != null)
                        {
                            for (int i = 0; i < basePoints.Length; i++)
                            {
                                GeoPoint2D tmp = basePoints[i].psurface1;
                                basePoints[i].psurface1 = basePoints[i].psurface2;
                                basePoints[i].psurface2 = tmp;
                            }
                        }
                        hashedPositions.Clear();
                    }
                    return;
                }
                else throw new ApplicationException("Wrong surfaces in InterpolatedDualSurfaceCurve.SetSurfaces");
            }
        }
        /// <summary>
        /// Whether the two surfaces are geometrically the same, as <see cref="ISurface.SameGeometry"/> tells it, for
        /// <see cref="SetSurfaces"/>, which is called for every edge of every cloned face and does not need the mapping
        /// between the uv systems: for two RuledSurfaces that mapping is the expensive part.
        /// </summary>
        private static bool SameSurface(ISurface a, ISurface b)
        {
            if (a is RuledSurface ra && b is RuledSurface rb && a.GetType() == typeof(RuledSurface)) return ra.SameCurves(rb, Precision.eps);
            return a.SameGeometry(BoundingRect.UnitBoundingRect, b, BoundingRect.UnitBoundingRect, Precision.eps, out ModOp2D _);
        }
        /// <summary>
        /// A curve with the provided surfaces, base points and approximating spline, which are used as they are (not
        /// cloned and not recalculated), and the tangential state of this curve.
        /// </summary>
        private InterpolatedDualSurfaceCurve SharingCopy(ISurface surface1, ISurface surface2, SurfacePoint[] basePoints, BSpline approxBSpline)
        {
            InterpolatedDualSurfaceCurve res = new InterpolatedDualSurfaceCurve();
            res.surface1 = surface1;
            res.surface2 = surface2;
            res.basePoints = basePoints;
            res.isTangential = isTangential;
            res.approxBSpline = approxBSpline;
            return res;
        }
        /// <summary>
        /// This curve on <paramref name="newSurface1"/> and <paramref name="newSurface2"/>, which are geometrically the two
        /// surfaces of this curve, but one or both of them may have been reparametrized by <paramref name="m"/> (as
        /// <see cref="ISurface.ReverseOrientation"/> does), possibly in place. The curve in space does not change, so the
        /// base points and the approximating spline are kept, and the uv values of the base points are converted: from
        /// either surface of this curve, with or without <paramref name="m"/>, whatever reproduces all base points on the
        /// new surface. When nothing does, the curve is rebuilt from its base points with the constructor, which uses
        /// <paramref name="bounds1"/> and <paramref name="bounds2"/>.
        /// </summary>
        internal InterpolatedDualSurfaceCurve OnSurfaces(ISurface newSurface1, BoundingRect bounds1, ISurface newSurface2, BoundingRect bounds2, ModOp2D m, bool isTangential)
        {
            if (approxBSpline != null && basePoints.Length > 2
                && TryUvOn(newSurface1, m, out GeoPoint2D[] uv1) && TryUvOn(newSurface2, m, out GeoPoint2D[] uv2))
            {
                SurfacePoint[] sp = new SurfacePoint[basePoints.Length];
                for (int i = 0; i < sp.Length; i++) sp[i] = new SurfacePoint(basePoints[i].p3d, uv1[i], uv2[i]);
                InterpolatedDualSurfaceCurve res = SharingCopy(newSurface1, newSurface2, sp, approxBSpline);
                res.isTangential = isTangential;
                res.AnchorBasePoints(); // into the periods where PositionOf puts them, as the constructor does
                DualSurfaceCurveDiagnostics.Count("IDSC.OnSurfaces kept the spline");
                return res;
            }
            DualSurfaceCurveDiagnostics.Count("IDSC.OnSurfaces rebuilt");
            return new InterpolatedDualSurfaceCurve(newSurface1, bounds1, newSurface2, bounds2, new List<GeoPoint>(BasePoints), null, null, isTangential);
        }
        /// <summary>
        /// The uv values of the base points on <paramref name="surface"/>: those stored for the first or for the second
        /// surface, unchanged or converted by <paramref name="m"/>, the first of these candidates which puts every base
        /// point onto <paramref name="surface"/>.
        /// </summary>
        private bool TryUvOn(ISurface surface, ModOp2D m, out GeoPoint2D[] uv)
        {
            double tolerance = 100 * Precision.eps;
            uv = new GeoPoint2D[basePoints.Length];
            for (int candidate = 0; candidate < 4; candidate++)
            {
                bool onSurface1 = candidate < 2, convert = (candidate & 1) == 1;
                bool fits = true;
                for (int i = 0; i < basePoints.Length && fits; i++)
                {
                    GeoPoint2D stored = onSurface1 ? basePoints[i].psurface1 : basePoints[i].psurface2;
                    uv[i] = convert ? m * stored : stored;
                    fits = (surface.PointAt(uv[i]) | basePoints[i].p3d) <= tolerance;
                }
                if (fits) return true;
            }
            return false;
        }
        public override ICurve CloneModified(ModOp m)
        {
            SurfacePoint[] sp = basePoints.Clone() as SurfacePoint[];
            for (int i = 0; i < sp.Length; ++i)
            {
                sp[i].p3d = m * sp[i].p3d;
            }
            if (approxBSpline != null && m.IsIsogonal)
            {   // an angle preserving modification maps the approximating spline to an approximation of the modified curve
                // with the same parametrization (and normal planes), so it need not be recalculated
                BSpline modified = approxBSpline.Clone() as BSpline;
                modified.Modify(m);
                InterpolatedDualSurfaceCurve res = SharingCopy(surface1.GetModified(m), surface2.GetModified(m), sp, modified);
                res.AnchorBasePoints();
                return res;
            }
            InterpolatedDualSurfaceCurve ipdsc = new InterpolatedDualSurfaceCurve(surface1.GetModified(m), surface2.GetModified(m), sp, IsTangential);
            return ipdsc;
        }
        /// <inheritdoc/>
        public override PlanarState GetPlanarState()
        {
            GeoPoint[] bp = new GeoPoint[basePoints.Length];
            for (int i = 0; i < bp.Length; i++)
            {
                bp[i] = basePoints[i].p3d;
            }
            double maxDist;
            bool isLinear;
            Plane.FromPoints(bp, out maxDist, out isLinear);
            if (isLinear) return PlanarState.UnderDetermined;
            if (maxDist < Precision.eps) return PlanarState.Planar;
            return PlanarState.NonPlanar;
        }
        /// <inheritdoc/>
        public override Plane GetPlane()
        {
            if (surface1 is PlaneSurface) return (surface1 as PlaneSurface).Plane;
            if (surface2 is PlaneSurface) return (surface2 as PlaneSurface).Plane;
            GeoPoint[] bp = new GeoPoint[basePoints.Length];
            for (int i = 0; i < bp.Length; i++)
            {
                bp[i] = basePoints[i].p3d;
            }
            double maxDist;
            bool isLinear;
            return Plane.FromPoints(bp, out maxDist, out isLinear);
        }
        /// <inheritdoc/>
        public override bool IsInPlane(Plane p)
        {
            if (surface1 is PlaneSurface) return (surface1 as PlaneSurface).Plane.SamePlane(p);
            if (surface2 is PlaneSurface) return (surface2 as PlaneSurface).Plane.SamePlane(p);
            for (int i = 0; i < basePoints.Length; i++)
            {
                if (Math.Abs(p.Distance(basePoints[i].p3d)) > Precision.eps) return false;
            }
            return true;
        }
        /// <inheritdoc/>
        public override CADability.Curve2D.ICurve2D GetProjectedCurve(Plane p)
        {
            return base.GetProjectedCurve(p);
        }
        /// <inheritdoc/>
        public override string Description
        {
            get
            {
                return StringTable.GetString("GeneralCurve.Description");
            }
        }
        /// <inheritdoc/>
        public override bool IsComposed
        {
            get
            {
                return false;
            }
        }
        /// <inheritdoc/>
        public override ICurve[] SubCurves
        {
            get { throw new Exception("The method or operation is not implemented."); }
        }

        ICurve IDualSurfaceCurve.Curve3D
        {
            get
            {
                return this;
            }
        }

        ISurface IDualSurfaceCurve.Surface1
        {
            get
            {
                return surface1;
            }
        }

        ICurve2D IDualSurfaceCurve.Curve2D1
        {
            get
            {
                return CurveOnSurface1;
            }
        }

        ISurface IDualSurfaceCurve.Surface2
        {
            get
            {
                return surface2;
            }
        }

        ICurve2D IDualSurfaceCurve.Curve2D2
        {
            get
            {
                return CurveOnSurface2;
            }
        }

        public bool IsTangential => isTangential;

        /// <summary>
        /// True when the two surfaces clearly intersect at every inner base point, i.e. the curve is certainly no
        /// tangential intersection. The end points are not considered, a curve may end where the surfaces touch.
        /// </summary>
        private bool IsTransversalAtAllInnerPoints()
        {
            if (basePoints.Length < 3) return false;
            for (int i = 1; i < basePoints.Length - 1; i++)
            {
                GeoVector n1 = surface1.GetNormal(basePoints[i].psurface1);
                GeoVector n2 = surface2.GetNormal(basePoints[i].psurface2);
                if (n1.IsNullVector() || n2.IsNullVector()) return false;
                if ((n1.Normalized ^ n2.Normalized).Length < 1e-2) return false;
            }
            return true;
        }

        ICurve2D IDualSurfaceCurve.GetCurveOnSurface(ISurface onThisSurface)
        {
            if (onThisSurface == surface1) return CurveOnSurface1;
            else if (onThisSurface == surface2) return CurveOnSurface2;
            else return null;
        }

        void IDualSurfaceCurve.SwapSurfaces()
        {
            DualSurfaceCurveDiagnostics.Count("IDSC.SwapSurfaces");
            (surface1, surface2) = (surface2, surface1);
            for (int i = 0; i < basePoints.Length; i++)
            {
                GeoPoint2D t = basePoints[i].psurface1;
                basePoints[i].psurface1 = basePoints[i].psurface2;
                basePoints[i].psurface2 = t;
            }
            InvalidateSecondaryData();
        }

        /// <inheritdoc/>
        public override ICurve Approximate(bool linesOnly, double maxError)
        {
            if (linesOnly)
            {
                return Curves.ApproximateLinear(this, maxError);
            }
            else
            {
                ArcLineFitting3D alf = new ArcLineFitting3D(this, maxError, true, Math.Max(GetBasePoints().Length, 5));
                return alf.Approx;
            }
        }
        /// <inheritdoc/>
        public override double[] TangentPosition(GeoVector direction)
        {
            throw new Exception("The method or operation is not implemented.");
        }
        /// <inheritdoc/>
        public override double[] GetSelfIntersections()
        {
            throw new Exception("The method or operation is not implemented.");
        }
        /// <inheritdoc/>
        public override bool SameGeometry(ICurve other, double precision)
        {
            if ((StartPoint | other.StartPoint) < precision && (EndPoint | other.EndPoint) < precision)
            {
                // same direction
                for (double par = 0.25; par < 1.0; par += 0.25)
                {
                    if ((PointAt(par) | other.PointAt(par)) > precision)
                    {   // the curves may run with different "speed", so we need to test the distance (which is more expensive)
                        if (other.DistanceTo(PointAt(par))>precision) return false;
                    }
                }
                return true;
            }
            if ((EndPoint | other.StartPoint) < precision && (StartPoint | other.EndPoint) < precision)
            {
                for (double par = 0.25; par < 1.0; par += 0.25)
                {
                    if ((PointAt(par) | other.PointAt(1 - par)) > precision) 
                    {   // the curves may run with different "speed", so we need to test the distance (which is more expensive)
                        if (other.DistanceTo(PointAt(par)) > precision) return false;
                    }
                }
                return true;
            }
            return false;
        }
        /// <inheritdoc/>
        protected override double[] GetBasePoints()
        {
            double[] res = new double[basePoints.Length];
            for (int i = 0; i < res.Length; ++i)
            {
                res[i] = (double)i / (double)(basePoints.Length - 1);
            }
            return res;
        }
        #endregion
        #region ISerializable members
        protected InterpolatedDualSurfaceCurve(SerializationInfo info, StreamingContext context)
            : base(info, context)
        {
            surface1 = info.GetValue("Surface1", typeof(ISurface)) as ISurface;
            surface2 = info.GetValue("Surface2", typeof(ISurface)) as ISurface;
            basePoints = info.GetValue("BasePoints", typeof(SurfacePoint[])) as SurfacePoint[];
            hashedPositions = new SortedList<double, SurfacePoint>();
            // "ForwardOriented" is no longer read, see ForwardOrientedForOlderVersions
        }

        /// <summary>
        /// Older versions stored whether n1 x n2 runs along the curve ("ForwardOriented") and need it to read a file.
        /// The curve no longer keeps it: <see cref="StartDirection"/> and <see cref="EndDirection"/> take the sign from
        /// the approximating spline. So it is computed here the way those versions computed it, at an inner base point,
        /// because the surfaces may touch at the ends. Only surface normals are used, no spline is built while writing.
        /// </summary>
        /// <summary>
        /// Older versions read "Bounds1" and "Bounds2" and put the uv values into their periods with them. The curve has
        /// no bounds any more, it writes what those versions took when there were none: the domain of the surface, and
        /// where it has none, the extent of the uv values of the base points.
        /// </summary>
        private BoundingRect BoundsForOlderVersions(bool onSurface1)
        {
            ISurface surface = onSurface1 ? surface1 : surface2;
            if (surface is ISurfaceImpl simpl && simpl.HasDomain) return simpl.Domain;
            return GetBoundingRect(onSurface1);
        }
        private bool ForwardOrientedForOlderVersions()
        {
            int n = Math.Min(basePoints.Length / 2, basePoints.Length - 2);
            GeoVector v = surface1.GetNormal(basePoints[n].psurface1) ^ surface2.GetNormal(basePoints[n].psurface2);
            GeoVector chord = n == 0 ? basePoints[1].p3d - basePoints[0].p3d : basePoints[n + 1].p3d - basePoints[n - 1].p3d;
            return v * chord >= 0.0;
        }

        /// <summary>
        /// Writes the data of this object for the legacy binary serialization (<see cref="System.Runtime.Serialization.ISerializable"/>).
        /// Files are written in the JSON format (<see cref="IJsonSerialize"/>) now; the binary format is still read.
        /// </summary>
        /// <param name="info">receives the data</param>
        /// <param name="context">the destination of the serialization</param>
        public override void GetObjectData(SerializationInfo info, StreamingContext context)
        {
            base.GetObjectData(info, context);
            info.AddValue("Surface1", surface1);
            info.AddValue("Surface2", surface2);
            info.AddValue("BasePoints", basePoints);
            info.AddValue("ForwardOriented", ForwardOrientedForOlderVersions());
        }
        /// <inheritdoc/>
        public override void GetObjectData(IJsonWriteData data)
        {
            base.GetObjectData(data);
            data.AddProperty("Surface1", surface1);
            data.AddProperty("Surface2", surface2);
            data.AddProperty("BasePoints", basePoints);
            data.AddProperty("ForwardOriented", ForwardOrientedForOlderVersions());
            data.AddProperty("IsTangential", isTangential);
            data.AddProperty("Bounds1", BoundsForOlderVersions(true));
            data.AddProperty("Bounds2", BoundsForOlderVersions(false));
        }

        /// <inheritdoc/>
        public override void SetObjectData(IJsonReadData data)
        {
            base.SetObjectData(data);
            surface1 = data.GetPropertyOrDefault<ISurface>("Surface1");
            surface2 = data.GetPropertyOrDefault<ISurface>("Surface2");
            basePoints = data.GetPropertyOrDefault<SurfacePoint[]>("BasePoints");
            // "ForwardOriented" is no longer read, see ForwardOrientedForOlderVersions
            if (data.Version >= 1)
            {
                isTangential = data.GetPropertyOrDefault<bool>("IsTangential");
                // "Bounds1" and "Bounds2" are no longer read, see BoundsForOlderVersions
            }
            data.RegisterForSerializationDoneCallback(this);
        }
        /// <summary>
        /// A file may contain inner base points which are not on the surfaces, or whose uv values do not describe
        /// them. UniteBug17 has such curves: they were written while CloneTrimmed handed a wrong isTangential, so their
        /// points were computed by the solver for touching surfaces, which failed, and the unrefined points were
        /// stored. Clone used to rebuild every curve and refined these points on the way. Clone copies now, so they
        /// are refined here, once, when the file is read. The end points are left alone, they belong to vertices.
        /// </summary>
        private void RefineInconsistentInnerPoints()
        {
            BoundingCube ext = BoundingCube.EmptyBoundingCube;
            for (int i = 0; i < basePoints.Length; i++) ext.MinMax(basePoints[i].p3d);
            double tolerance = Math.Max(100 * Precision.eps, 1e-6 * ext.Size);
            for (int i = 1; i < basePoints.Length - 1; i++)
            {
                if ((surface1.PointAt(basePoints[i].psurface1) | basePoints[i].p3d) <= tolerance
                    && (surface2.PointAt(basePoints[i].psurface2) | basePoints[i].p3d) <= tolerance) continue;
                DualSurfaceCurveDiagnostics.Count("IDSC read: an inner base point was not on the surfaces and is refined");
                // without a spline the plane goes through the base point itself, perpendicular to the base polygon
                approxBSpline = null;
                ApproximatePosition((double)i / (basePoints.Length - 1), out GeoPoint2D uv1, out GeoPoint2D uv2, out basePoints[i].p3d);
                basePoints[i].psurface1 = uv1;
                basePoints[i].psurface2 = uv2;
                hashedPositions.Clear();
            }
        }
        /// <summary>
        /// Kept so that the class implements <see cref="IDeserializationCallback"/> as in version 1.9. Version 1.9 set the used
        /// area of a surface without one to the extent of the base points here; surfaces keep their
        /// <see cref="ISurface.Domain"/> themselves now, and the uv values of the base points stay in the periods they were
        /// written in, so nothing is left to do.
        /// </summary>
        void IDeserializationCallback.OnDeserialization(object sender)
        {
        }
        void IJsonSerializeDone.SerializationDone(JsonSerialize jsonSerialize)
        {
            if (jsonSerialize.GetTypeVersion(this.GetType()) < 1)
            {
                // Parameter isTangential was introduced in version 1
                // we have to determine it
                isTangential = true;
                for (int i = 1; i < basePoints.Length - 1; i++)
                {
                    GeoVector n1 = surface1.GetNormal(basePoints[i].psurface1).Normalized;
                    GeoVector n2 = surface2.GetNormal(basePoints[i].psurface2).Normalized;
                    if ((n1 ^ n2).Length > 1e-4)
                    {
                        isTangential = false;
                        break;
                    }
                }
            }
            jsonSerialize.InvokeSerializationDoneCallback(surface1);
            jsonSerialize.InvokeSerializationDoneCallback(surface2);
            // Files written while CloneTrimmed handed forwardOriented to the parameter isTangential may contain transversal
            // curves marked as tangential. Their points would be computed with the solver for touching surfaces, which
            // fails for them, so every point would silently remain unrefined.
            if (isTangential && IsTransversalAtAllInnerPoints()) isTangential = false;
            DualSurfaceCurveDiagnostics.ConstructionProbe probe = DualSurfaceCurveDiagnostics.BeginConstruction();
            RefineInconsistentInnerPoints();
            Init();
            DualSurfaceCurveDiagnostics.EndConstruction(probe, surface1, surface2, basePoints, isTangential,
                "JSON deserialization, type version " + jsonSerialize.GetTypeVersion(this.GetType()).ToString());
        }

        IDualSurfaceCurve[] IDualSurfaceCurve.Split(double v)
        {
            ICurve[] crvs = (this as ICurve).Split(v);
            IDualSurfaceCurve[] res = new IDualSurfaceCurve[crvs.Length];
            for (int i = 0; i < crvs.Length; i++)
            {
                res[i] = crvs[i] as IDualSurfaceCurve;
            }
            return res;
        }

        GeoVector IOrientation.OrientationAt(double u)
        {
            GeoPoint2D uv1, uv2;
            GeoPoint p;
            ApproximatePosition(u, out uv1, out uv2, out p);
            GeoVector v = surface1.GetNormal(uv1).Normalized + surface2.GetNormal(uv2).Normalized;
            return v;
        }

        void IDualSurfaceCurve.Trim(GeoPoint startPoint, GeoPoint endPoint)
        {
            if (Precision.IsEqual(startPoint, StartPoint) && Precision.IsEqual(endPoint, EndPoint)) return;
            double posSp = PositionOf(startPoint);
            double posEp = PositionOf(endPoint);
            Trim(posSp, posEp);
        }

        #endregion
    }
}
