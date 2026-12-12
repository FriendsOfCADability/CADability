using CADability.Curve2D;
using CADability.UserInterface;
using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace CADability.GeoObject
{
    /// <summary>
    /// Interface to handle both CylindricalSurface and CylindricalSurfaceNP
    /// </summary>
    public interface ISphere : ISurfaceWithRadius
    {
        GeoPoint Center { get; set; }
        bool OutwardOriented { get; }
    }
    [Serializable()]
    public class SphericalSurface : ISurfaceImpl, ISerializable, IDeserializationCallback, IExportStep, ISphere, IJsonSerialize
    {
        // Die Kugel ist so beschaffen, dass sie lediglich durch eine ModOp definiert ist.
        // Die Einheitskugel steht im Ursprung mit Radius 1, u beschreibt einen Breitenkreis, v einen Längenkreis
        // u ist im Intervall 0 .. 2*pi, v: -pi/2 .. pi/2
        private ModOp toSphere; // diese ModOp modifiziert die Einheitskugel in die konkrete Kugel
        private ModOp toUnit; // die inverse ModOp zum schnelleren Rechnen
        public SphericalSurface(GeoPoint location, GeoVector directionx, GeoVector directiony, GeoVector directionz)
        {
            ModOp m1 = ModOp.Fit(new GeoVector[] { GeoVector.XAxis, GeoVector.YAxis, GeoVector.ZAxis },
                new GeoVector[] { directionx, directiony, directionz });
            ModOp m2 = ModOp.Translate(location.x, location.y, location.z);
            toSphere = m2 * m1;
            toUnit = toSphere.GetInverse();
        }
        internal SphericalSurface(ModOp toSphere, BoundingRect? domain = null) : base(domain)
        {
            this.toSphere = toSphere;
            toUnit = toSphere.GetInverse();
        }
        public double RadiusX
        {
            get
            {
                return (toSphere * GeoVector.XAxis).Length;
            }
        }
        public double RadiusY
        {
            get
            {
                return (toSphere * GeoVector.YAxis).Length;
            }
        }
        public double RadiusZ
        {
            get
            {
                return (toSphere * GeoVector.ZAxis).Length;
            }
        }
        public GeoPoint Location
        {
            get
            {
                return toSphere * GeoPoint.Origin;
            }
        }
        public GeoVector Axis
        {
            get
            {
                return toSphere * GeoVector.ZAxis;
            }
        }
        public GeoVector XAxis
        {
            get
            {
                return toSphere * GeoVector.XAxis;
            }
        }
        public GeoVector YAxis
        {
            get
            {
                return toSphere * GeoVector.YAxis;
            }
        }
        public GeoVector ZAxis
        {
            get
            {
                return toSphere * GeoVector.ZAxis;
            }
        }
        #region ISurfaceImpl Overrides
        /// <summary>
        /// Overrides <see cref="CADability.GeoObject.ISurfaceImpl.GetModified (ModOp)"/>
        /// </summary>
        /// <param name="m"></param>
        /// <returns></returns>
        public override ISurface GetModified(ModOp m)
        {
            return new SphericalSurface(m * toSphere, domain);
        }
        /// <summary>
        /// Overrides <see cref="CADability.GeoObject.ISurfaceImpl.GetNormal (GeoPoint2D)"/>
        /// </summary>
        /// <param name="uv"></param>
        /// <returns></returns>
        public override GeoVector GetNormal(GeoPoint2D uv)
        {
            //GeoVector res = toSphere * new GeoVector(Math.Cos(uv.x) * Math.Cos(uv.y), Math.Sin(uv.x) * Math.Cos(uv.y), Math.Sin(uv.y));
            //GeoVector res = UDirection(uv) ^ VDirection(uv); // wg. Berücksichtigung der Orientierung
            GeoVector res = (PointAt(uv) - toSphere * GeoPoint.Origin).Normalized;
            if (!toSphere.Oriented) res = -res;
            //res.Norm();
            return res;
        }
        /// <summary>
        /// Overrides <see cref="CADability.GeoObject.ISurfaceImpl.GetTangentCurves (GeoVector, double, double, double, double)"/>
        /// </summary>
        /// <param name="direction"></param>
        /// <param name="umin"></param>
        /// <param name="umax"></param>
        /// <param name="vmin"></param>
        /// <param name="vmax"></param>
        /// <returns></returns>
        public override ICurve2D[] GetTangentCurves(GeoVector direction, double umin, double umax, double vmin, double vmax)
        {
            GeoVector dirunit = toUnit * direction;
            // das ist ein GroßKreis auf der Kugel, der in uv auszudrücken ist
            // es gibt keine Standard ICurve2D, die das kann
            // zwei Sonderfälle sind der Blick von oben und der Blick aus der Äquatorebene
            if (Precision.SameDirection(dirunit, GeoVector.ZAxis, false))
            {
                return new ICurve2D[] { new Line2D(new GeoPoint2D(umin, 0.0), new GeoPoint2D(umax, 0.0)) };
            }
            else if (Precision.IsDirectionInPlane(dirunit, Plane.XYPlane))
            {
                double a = Math.Atan2(dirunit.x, -dirunit.y); // senkrecht zur Richtung der Betrachtung
                                                              // jetzt sind die Werte zwischen umin und umax gesucht
                                                              // vorausgesetzt umin<umax, aber das gilt ja wohl, oder?
                while (a >= umin) a -= Math.PI * 2.0;
                List<ICurve2D> res = new List<ICurve2D>(2);
                a += Math.PI;
                while (a <= umax)
                {
                    if (a >= umin)
                    {
                        res.Add(new Line2D(new GeoPoint2D(a, vmin), new GeoPoint2D(a, vmax)));
                    }
                    a += Math.PI; // 180° weiter ist die andere
                }
                return res.ToArray();
            }
            else
            {
                // der allgemeine schräge Fall: hier sollte noch eine bessere Lösung gefunden werden
                // ein ICurve2D, welches ein Großkreis auf einer Kugel beschreibt
                // vorläufig aber
                return base.GetTangentCurves(direction, umin, umax, vmin, vmax);
            }
        }
        /// <summary>
        /// Overrides <see cref="CADability.GeoObject.ISurfaceImpl.PointAt (GeoPoint2D)"/>
        /// </summary>
        /// <param name="uv"></param>
        /// <returns></returns>
        public override GeoPoint PointAt(GeoPoint2D uv)
        {
            return toSphere * new GeoPoint(Math.Cos(uv.x) * Math.Cos(uv.y), Math.Sin(uv.x) * Math.Cos(uv.y), Math.Sin(uv.y));
        }
        /// <summary>
        /// Overrides <see cref="CADability.GeoObject.ISurfaceImpl.UDirection (GeoPoint2D)"/>
        /// </summary>
        /// <param name="uv"></param>
        /// <returns></returns>
        public override GeoVector UDirection(GeoPoint2D uv)
        {
            return toSphere * new GeoVector(-Math.Sin(uv.x) * Math.Cos(uv.y), Math.Cos(uv.x) * Math.Cos(uv.y), 0.0);
        }
        /// <summary>
        /// Overrides <see cref="CADability.GeoObject.ISurfaceImpl.VDirection (GeoPoint2D)"/>
        /// </summary>
        /// <param name="uv"></param>
        /// <returns></returns>
        public override GeoVector VDirection(GeoPoint2D uv)
        {
            return toSphere * new GeoVector(-Math.Cos(uv.x) * Math.Sin(uv.y), -Math.Sin(uv.x) * Math.Sin(uv.y), Math.Cos(uv.y));
        }
        public override void Derivation2At(GeoPoint2D uv, out GeoPoint location, out GeoVector du, out GeoVector dv, out GeoVector duu, out GeoVector dvv, out GeoVector duv)
        {
            location = PointAt(uv);
            du = UDirection(uv);
            dv = VDirection(uv);
            duu = toSphere * new GeoVector(-Math.Cos(uv.x) * Math.Cos(uv.y), -Math.Sin(uv.x) * Math.Cos(uv.y), 0.0);
            duv = toSphere * new GeoVector(Math.Sin(uv.x) * Math.Sin(uv.y), -Math.Cos(uv.x) * Math.Sin(uv.y), 0.0);
            dvv = toSphere * new GeoVector(-Math.Cos(uv.x) * Math.Cos(uv.y), -Math.Sin(uv.x) * Math.Cos(uv.y), -Math.Sin(uv.y));
        }
        public override bool IsUPeriodic
        {
            get
            {
                return true;
            }
        }
        public override bool IsVPeriodic
        {
            get
            {
                return true;
            }
        }
        public override double UPeriod
        {
            get
            {
                return 2.0 * Math.PI;
            }
        }
        public override double VPeriod
        {
            get
            {
                return 2.0 * Math.PI;
            }
        }
        /// <summary>
        /// Overrides <see cref="CADability.GeoObject.ISurfaceImpl.GetLineIntersection (GeoPoint, GeoVector)"/>
        /// </summary>
        /// <param name="startPoint"></param>
        /// <param name="direction"></param>
        /// <returns></returns>
        public override GeoPoint2D[] GetLineIntersection(GeoPoint startPoint, GeoVector direction)
        {
            // return base.GetLineIntersection(startPoint, direction);
            GeoPoint sp = toUnit * startPoint;
            GeoVector dir = toUnit * direction;
            dir.Norm();
            double d = Geometry.DistPL(GeoPoint.Origin, sp, dir);
            if (d < Precision.eps)
            {
                // die Linie geht durch den Kugelmittelpunkt (Ursprung)
                GeoPoint2D[] ip = new GeoPoint2D[2];
                ip[0] = PositionOfUnit(GeoPoint.Origin + dir);
                ip[1] = PositionOfUnit(GeoPoint.Origin - dir);
                return ip;
            }
            else
            {
                // betrachte jetzt die Ebene, in der die Linie liegt und durch den Nullpunkt
                Plane pl = new Plane(GeoPoint.Origin, dir, sp - GeoPoint.Origin);
                GeoPoint2D spl = pl.Project(sp);
                GeoVector2D dirl = pl.Project(dir); // das muss die X-Achse sein, oder?
                GeoPoint2D[] ip = Geometry.IntersectLC(spl, spl + dirl, GeoPoint2D.Origin, 1.0);
                for (int i = 0; i < ip.Length; i++)
                {
                    ip[i] = PositionOfUnit(pl.ToGlobal(ip[i]));
                }
                return ip;
            }
        }
        private GeoPoint2D PositionOfUnit(GeoPoint geoPoint)
        {
            if (geoPoint.y == 0.0 && geoPoint.x == 0.0)
            {
                if (geoPoint.z > 0.0) return new GeoPoint2D(0.0, Math.PI / 2.0);
                else return new GeoPoint2D(0.0, -Math.PI / 2.0);
            }
            double u = Math.Atan2(geoPoint.y, geoPoint.x);
            if (u < 0.0) u += 2.0 * Math.PI; // Standardbereich für u zwischen 0 und 2*pi
                                             // it was Asin(z), but this is bad, if z>1, we should not return pi/2 for z>1, the following is better
            return new GeoPoint2D(u, Math.Atan2(geoPoint.z, Math.Sqrt(geoPoint.y * geoPoint.y + geoPoint.x * geoPoint.x)));
        }
        /// <summary>
        /// Overrides <see cref="CADability.GeoObject.ISurfaceImpl.IsVanishingProjection (Projection, double, double, double, double)"/>
        /// </summary>
        /// <param name="p"></param>
        /// <param name="umin"></param>
        /// <param name="umax"></param>
        /// <param name="vmin"></param>
        /// <param name="vmax"></param>
        /// <returns></returns>
        public override bool IsVanishingProjection(Projection p, double umin, double umax, double vmin, double vmax)
        {
            return false; // verschwindet nie
        }
        /// <summary>
        /// Overrides <see cref="CADability.GeoObject.ISurfaceImpl.Make3dCurve (ICurve2D)"/>
        /// </summary>
        /// <param name="curve2d"></param>
        /// <returns></returns>
        public override ICurve Make3dCurve(ICurve2D curve2d)
        {
            if (curve2d is Curve2DAspect)
            {
                ICurve res = (curve2d as Curve2DAspect).Get3DCurve(this);
                if (res != null) return res;
            }
            if (Curve3dOfProjected(curve2d) is ICurve onThisSurface) return onThisSurface;
            // return base.Make3dCurve(curve2d); warum stand das da?
            if (curve2d is Line2D)
            {
                // horizontale oder vertikale Linien als Besonderheit:
                Line2D l2d = curve2d as Line2D;
                double d = Math.Abs(l2d.StartPoint.y - l2d.EndPoint.y);
                // wir sind im uv sytem der Kugel, also absolutes epsilon
                if (d < 1e-8)
                {   // Parallelkreis zum Äquator
                    Ellipse e = Ellipse.Construct();
                    double z = Math.Sin(l2d.StartPoint.y);
                    double r = Math.Cos(l2d.StartPoint.y);
                    if (r < 1e-13) return null; // singuläre Stelle gibt keine Kurve!
                    e.SetArcPlaneCenterRadiusAngles(new Plane(Plane.StandardPlane.XYPlane, z),
                        new GeoPoint(0.0, 0.0, z), r, l2d.StartPoint.x, l2d.EndPoint.x - l2d.StartPoint.x);
                    e.Modify(toSphere);
                    return e;
                }
                d = Math.Abs(l2d.StartPoint.x - l2d.EndPoint.x);
                if (d < 1e-8)
                {
                    // senkrechte Linie, also Längengrad
                    Plane pl = new Plane(GeoPoint.Origin, new GeoVector(l2d.StartPoint.x, Angle.A0), GeoVector.ZAxis);
                    Ellipse e = Ellipse.Construct();
                    e.SetArcPlaneCenterRadiusAngles(pl, GeoPoint.Origin, 1.0, l2d.StartPoint.y, l2d.EndPoint.y - l2d.StartPoint.y);
                    e.Modify(toSphere);
                    return e;
                }
            }
            return base.Make3dCurve(curve2d);
        }
        /// <summary>
        /// Overrides <see cref="CADability.GeoObject.ISurfaceImpl.GetPlaneIntersection (PlaneSurface, double, double, double, double, double)"/>
        /// </summary>
        /// <param name="pl"></param>
        /// <param name="umin"></param>
        /// <param name="umax"></param>
        /// <param name="vmin"></param>
        /// <param name="vmax"></param>
        /// <param name="precision"></param>
        /// <returns></returns>
        public override IDualSurfaceCurve[] GetPlaneIntersection(PlaneSurface pl, double umin, double umax, double vmin, double vmax, double precision)
        {
            return GetDualSurfaceCurves(new BoundingRect(umin, vmin, umax, vmax), pl, BoundingRect.EmptyBoundingRect, null, null); // ist dort schon richtig implementiert

        }
        /// <summary>
        /// Intersects this sphere with the plane <paramref name="pl"/> and clips the resulting circle with the rectangular
        /// u/v domain given by <paramref name="umin"/>, <paramref name="umax"/>, <paramref name="vmin"/>, <paramref name="vmax"/>.
        /// The circle is parametrized as <c>center + cos(t)*r*pl.DirectionX + sin(t)*r*pl.DirectionY</c>, i.e. it runs
        /// counterclockwise (positive) in respect to the plane, and each arc is described by its startpoint and its endpoint.
        /// </summary>
        /// <param name="pl">the intersecting plane</param>
        /// <param name="umin">minimum u of the domain</param>
        /// <param name="umax">maximum u of the domain</param>
        /// <param name="vmin">minimum v of the domain</param>
        /// <param name="vmax">maximum v of the domain</param>
        /// <param name="center">center of the intersection circle (only meaningful when <paramref name="segments"/> is not empty)</param>
        /// <param name="segments">pairs of start- and endpoints of the arcs inside the u/v domain, i.e. 0, 2 or 4 points.
        /// A circle which is completely inside the domain is returned as a single pair of identical points.</param>
        private void GetPlaneIntersection(PlaneSurface pl, double umin, double umax, double vmin, double vmax, out GeoPoint center, out GeoPoint[] segments)
        {
            center = Location;
            segments = new GeoPoint[0];
            if (!IsRealSphere) return; // the intersection with a plane would be an ellipse, not a circle
            Plane pln = pl.Plane; // an orthonormal system, the normal is DirectionX ^ DirectionY
            double radius = RadiusX;
            double dist = pln.Distance(Location); // signed distance of the sphere's center from the plane
            double h2 = radius * radius - dist * dist;
            if (h2 <= Precision.eps * Precision.eps) return; // no intersection or only a tangential touching point, which is no arc
            double circleRadius = Math.Sqrt(h2);
            GeoPoint circleCenter = Location - dist * pln.Normal; // the foot point of the sphere's center is the center of the intersection circle
            GeoVector majax = circleRadius * pln.DirectionX;
            GeoVector minax = circleRadius * pln.DirectionY;
            // the intersection circle: pointAt(t) == circleCenter + cos(t)*majax + sin(t)*minax

            // the same circle expressed in the system of the unit sphere: unitPointAt(t) == c0 + cos(t)*ea + sin(t)*eb.
            // toUnit is affine, so the parameter t is preserved and all these points reside on the unit sphere.
            GeoPoint c0 = toUnit * circleCenter;
            GeoVector ea = toUnit * majax;
            GeoVector eb = toUnit * minax;
            GeoVector cv = c0 - GeoPoint.Origin;

            GeoPoint PointAtPar(double t) => circleCenter + Math.Cos(t) * majax + Math.Sin(t) * minax;
            GeoPoint UnitPointAtPar(double t) => c0 + Math.Cos(t) * ea + Math.Sin(t) * eb;

            bool fullU = umax - umin >= 2.0 * Math.PI - 1e-8; // the full u range is covered, there are no u boundaries
            bool IsInside(double t)
            {
                GeoPoint2D uv = PositionOfUnit(UnitPointAtPar(t));
                if (uv.y < vmin || uv.y > vmax) return false;
                if (fullU) return true;
                double u = uv.x - Math.Floor((uv.x - umin) / (2.0 * Math.PI)) * 2.0 * Math.PI; // u in [umin, umin+2*pi)
                return u <= umax;
            }
            // solutions of a*cos(t) + b*sin(t) == c, normalized to [0, 2*pi)
            double[] SolveTrig(double a, double b, double c)
            {
                double r = Math.Sqrt(a * a + b * b);
                if (r < 1e-13) return new double[0]; // no dependency on t: either no or infinitely many solutions
                double q = c / r;
                if (q > 1.0) { if (q > 1.0 + 1e-9) return new double[0]; q = 1.0; } // no solution or tangential
                if (q < -1.0) { if (q < -1.0 - 1e-9) return new double[0]; q = -1.0; }
                double phi = Math.Atan2(b, a);
                double dt = Math.Acos(q); // r*cos(t-phi) == c
                double t1 = phi - dt, t2 = phi + dt;
                t1 -= Math.Floor(t1 / (2.0 * Math.PI)) * 2.0 * Math.PI;
                t2 -= Math.Floor(t2 / (2.0 * Math.PI)) * 2.0 * Math.PI;
                return new double[] { t1, t2 };
            }

            // all parameters where the circle crosses one of the four boundaries of the u/v domain
            List<double> pars = new List<double>();
            foreach (double v in new double[] { vmin, vmax })
            {   // a latitude boundary v is the plane z == sin(v) in the system of the unit sphere
                if (v < -Math.PI / 2.0 || v > Math.PI / 2.0) continue; // this boundary doesn't exist on the sphere
                pars.AddRange(SolveTrig(ea.z, eb.z, Math.Sin(v) - c0.z));
            }
            if (!fullU)
            {
                foreach (double u in new double[] { umin, umax })
                {   // a longitude boundary u is a half plane containing the z-axis
                    GeoVector nrm = new GeoVector(Math.Sin(u), -Math.Cos(u), 0.0); // normal of the plane of this meridian
                    GeoVector hlf = new GeoVector(Math.Cos(u), Math.Sin(u), 0.0); // points into the half plane of u, the opposite half is u+pi
                    foreach (double t in SolveTrig(nrm * ea, nrm * eb, -(nrm * cv)))
                    {
                        if (hlf * (UnitPointAtPar(t) - GeoPoint.Origin) >= 0.0) pars.Add(t); // discard the solutions on the meridian u+pi
                    }
                }
            }
            pars.Sort();
            pars.RemoveDuplicatesWithTolerance(1e-9);
            if (pars.Count > 1 && pars[0] + 2.0 * Math.PI - pars[pars.Count - 1] < 1e-9) pars.RemoveAt(pars.Count - 1); // duplicate at the seam

            List<GeoPoint> res = new List<GeoPoint>();
            if (pars.Count == 0)
            {   // no boundary is crossed: the circle is either completely inside or completely outside
                if (IsInside(0.0))
                {
                    res.Add(PointAtPar(0.0));
                    res.Add(PointAtPar(0.0)); // a full circle: startpoint and endpoint are identical
                }
            }
            else
            {
                bool[] inside = new bool[pars.Count]; // inside[i]: the arc from pars[i] to pars[i+1] is inside the u/v domain
                int numInside = 0;
                for (int i = 0; i < pars.Count; i++)
                {
                    double t0 = pars[i];
                    double t1 = (i == pars.Count - 1) ? pars[0] + 2.0 * Math.PI : pars[i + 1];
                    if (IsInside((t0 + t1) / 2.0))
                    {
                        inside[i] = true;
                        ++numInside;
                    }
                }
                if (numInside == pars.Count)
                {   // the boundaries are only touched, the full circle is inside
                    res.Add(PointAtPar(pars[0]));
                    res.Add(PointAtPar(pars[0]));
                }
                else
                {
                    for (int i = 0; i < pars.Count; i++)
                    {
                        if (!inside[i] || inside[(i + pars.Count - 1) % pars.Count]) continue; // not the beginning of an arc
                        int j = i;
                        while (inside[j]) j = (j + 1) % pars.Count; // the end of the arc, boundaries which are only touched are skipped
                        res.Add(PointAtPar(pars[i]));
                        res.Add(PointAtPar(pars[j]));
                    }
                }
            }
            center = circleCenter;
            segments = res.ToArray();
        }
        /// <summary>
        /// Overrides <see cref="CADability.GeoObject.ISurfaceImpl.GetSafeParameterSteps (double, double, double, double, out double[], out double[])"/>
        /// </summary>
        /// <param name="umin"></param>
        /// <param name="umax"></param>
        /// <param name="vmin"></param>
        /// <param name="vmax"></param>
        /// <param name="intu"></param>
        /// <param name="intv"></param>
        public override void GetSafeParameterSteps(double umin, double umax, double vmin, double vmax, out double[] intu, out double[] intv)
        {
            intu = new double[7];
            intu[0] = umin;
            for (int i = 1; i < 6; ++i) intu[i] = umin + i * (umax - umin) / 6.0;
            intu[6] = umax;
            intv = new double[3];
            intv[0] = vmin;
            intv[1] = vmin + (vmax - vmin) / 2.0;
            intv[2] = vmax;
        }
        /// <summary>
        /// Overrides <see cref="CADability.GeoObject.ISurfaceImpl.PositionOf (GeoPoint)"/>
        /// </summary>
        /// <param name="p"></param>
        /// <returns></returns>
        public override GeoPoint2D PositionOf(GeoPoint p)
        {
            GeoPoint2D res = PositionOfUnit(toUnit * p);
            if (!domain.IsEmpty()) SurfaceHelper.AdjustPeriodic(this, domain, ref res); // must be adjusted to domain
            return res;
        }
        /// <summary>
        /// Overrides <see cref="CADability.GeoObject.ISurfaceImpl.GetZMinMax (Projection, double, double, double, double, ref double, ref double)"/>
        /// </summary>
        /// <param name="p"></param>
        /// <param name="umin"></param>
        /// <param name="umax"></param>
        /// <param name="vmin"></param>
        /// <param name="vmax"></param>
        /// <param name="zMin"></param>
        /// <param name="zMax"></param>
        public override void GetZMinMax(Projection p, double umin, double umax, double vmin, double vmax, ref double zMin, ref double zMax)
        {
            // zuerst die Eckpunkte einschließen
            CheckZMinMax(p, umin, vmin, ref zMin, ref zMax);
            CheckZMinMax(p, umin, vmax, ref zMin, ref zMax);
            CheckZMinMax(p, umax, vmin, ref zMin, ref zMax);
            CheckZMinMax(p, umax, vmax, ref zMin, ref zMax);
            GeoPoint2D uv = PositionOfUnit(GeoPoint.Origin + p.Direction);
            if (uv.x > umin && uv.x < umax && uv.y > vmin && uv.y < vmax)
            {
                CheckZMinMax(p, uv.x, uv.y, ref zMin, ref zMax);
            }
            uv = PositionOfUnit(GeoPoint.Origin - p.Direction);
            if (uv.x > umin && uv.x < umax && uv.y > vmin && uv.y < vmax)
            {
                CheckZMinMax(p, uv.x, uv.y, ref zMin, ref zMax);
            }
        }
        /// <summary>
        /// Overrides <see cref="CADability.GeoObject.ISurfaceImpl.Clone ()"/>
        /// </summary>
        /// <returns></returns>
        public override ISurface Clone()
        {
            return new SphericalSurface(toSphere, domain);
        }
        /// <summary>
        /// Overrides <see cref="CADability.GeoObject.ISurfaceImpl.Modify (ModOp)"/>
        /// </summary>
        /// <param name="m"></param>
        public override void Modify(ModOp m)
        {
            parallelepipedHull = null;
            toSphere = m * toSphere;
            toUnit = toSphere.GetInverse();
        }
        /// <summary>
        /// Overrides <see cref="CADability.GeoObject.ISurfaceImpl.CopyData (ISurface)"/>
        /// </summary>
        /// <param name="CopyFrom"></param>
        public override void CopyData(ISurface CopyFrom)
        {
            SphericalSurface cc = CopyFrom as SphericalSurface;
            if (cc != null)
            {
                this.toSphere = cc.toSphere;
                this.toUnit = cc.toUnit;
            }
        }
        public override bool Oriented
        {
            get
            {
                return true;
            }
        }
        /// <summary>
        /// Overrides <see cref="CADability.GeoObject.ISurfaceImpl.Orientation (GeoPoint)"/>
        /// </summary>
        /// <param name="p"></param>
        /// <returns></returns>
        public override double Orientation(GeoPoint p)
        {
            GeoVector v = toUnit * p - GeoPoint.Origin;
            return v.Length - 1;
            //GeoVector v = p-Location;
            //if (v.Length < Precision.eps)
            //    return 0;
            //GeoPoint2D[] g = GetLineIntersection(Location, p-Location);
            //double d = Math.Min(Location | PointAt(g[0]), Location | PointAt(g[1]));
            //return ((p|Location) - d);
        }
        /// <summary>
        /// Overrides <see cref="CADability.GeoObject.ISurfaceImpl.HitTest (BoundingCube, out GeoPoint2D)"/>: true, when the sphere
        /// passes through <paramref name="bc"/>. <paramref name="uv"/> is then the position of a point of the sphere inside the box.
        /// <para>
        /// In the system of the unit sphere the box is a parallelepiped K and the sphere is |p| == 1. K is convex and connected, so
        /// the sphere passes through K exactly when the smallest |p| in K is at most 1 and the largest is at least 1. The largest
        /// is at a corner, the smallest is the distance of K from the center (<see cref="UnitBox.ClosestToOrigin"/>). The former
        /// implementation missed a slab through the sphere, where neither a corner nor an edge nor an extreme point of the sphere is
        /// in the box. It runs very often (Face.HitBoundingCube), so the cheap cases come first and nothing is allocated.
        /// </para>
        /// </summary>
        public override bool HitTest(BoundingCube bc, out GeoPoint2D uv)
        {
            uv = GeoPoint2D.Origin;
            UnitBox box = new UnitBox(toUnit, bc);
            double tol = box.Tolerance;
            // 0. a sphere around the box which doesn't reach the surface: most boxes of an octtree are far away
            double centerDist = Math.Sqrt(box.Center.x * box.Center.x + box.Center.y * box.Center.y + box.Center.z * box.Center.z);
            if (Math.Abs(centerDist - 1.0) > box.Radius + tol) return false;
            // 1. the whole box inside the sphere
            double maxR2 = -1.0;
            int farthest = 0;
            for (int i = 0; i < 8; ++i)
            {
                double r2 = box.Corner(i).x * box.Corner(i).x + box.Corner(i).y * box.Corner(i).y + box.Corner(i).z * box.Corner(i).z;
                if (r2 > maxR2)
                {
                    maxR2 = r2;
                    farthest = i;
                }
            }
            if (maxR2 < (1.0 - tol) * (1.0 - tol)) return false;
            // 2. the whole box outside of the sphere
            GeoPoint a = box.ClosestToOrigin();
            double c = a.x * a.x + a.y * a.y + a.z * a.z - 1.0;
            if (c > (1.0 + tol) * (1.0 + tol) - 1.0) return false;
            // 3. a hit: the segment from the closest point to the farthest corner lies in the box and crosses the sphere
            GeoVector d = box.Corner(farthest) - a;
            double t = UnitBox.Crossing(d * d, a.x * d.x + a.y * d.y + a.z * d.z, c);
            uv = PositionOf(toSphere * (a + t * d));
            return true;
        }
        public override bool MayIntersectSegment(GeoPoint a, GeoPoint b)
        {
            double da = Location | a;
            double db = Location | b;
            if (da < RadiusX && db < RadiusX) return false; // both points are inside the sphere
            if (Math.Sign(da - RadiusX) != Math.Sign(db - RadiusX)) return true; // one point is inside, the other outside)
            // both points are outside the sphere, check the distance of the segment to the sphere center
            double par = Geometry.LinePar(a, b, Location);
            if (par < 0) return false;
            if (par > 1) return false;
            return Geometry.DistPL(Location, a, b - a) <= RadiusX; // distance of the segment to the sphere center is less than radius and both points are outside
        }
        /// <summary>
        /// Overrides <see cref="CADability.GeoObject.ISurfaceImpl.GetSaveUSteps ()"/>
        /// </summary>
        /// <returns></returns>
        protected override double[] GetSaveUSteps()
        {
            return new double[] { 0.0, Math.PI / 2.0, Math.PI, 3 * Math.PI / 2, 2 * Math.PI };
        }
        /// <summary>
        /// Overrides <see cref="CADability.GeoObject.ISurfaceImpl.GetSaveVSteps ()"/>
        /// </summary>
        /// <returns></returns>
        protected override double[] GetSaveVSteps()
        {
            return new double[] { -Math.PI, 0.0, Math.PI };
        }
        /// <summary>
        /// Overrides <see cref="CADability.GeoObject.ISurfaceImpl.GetExtrema ()"/>
        /// </summary>
        /// <returns></returns>
        public override GeoPoint2D[] GetExtrema()
        {   // noch nicht getestet
            GeoPoint2D[] res = new GeoPoint2D[6];
            GeoVector axis = toUnit * GeoVector.XAxis;
            double u = Math.Atan2(axis.y, axis.x);
            double v = Math.Atan2(axis.z, Math.Sqrt(axis.x * axis.x + axis.y * axis.y));
            res[0] = new GeoPoint2D(u, v);
            res[1] = new GeoPoint2D(u + Math.PI, -v);
            axis = toUnit * GeoVector.YAxis;
            u = Math.Atan2(axis.y, axis.x);
            v = Math.Atan2(axis.z, Math.Sqrt(axis.x * axis.x + axis.y * axis.y));
            res[2] = new GeoPoint2D(u, v);
            res[3] = new GeoPoint2D(u + Math.PI, -v);
            axis = toUnit * GeoVector.ZAxis;
            u = Math.Atan2(axis.y, axis.x);
            v = Math.Atan2(axis.z, Math.Sqrt(axis.x * axis.x + axis.y * axis.y));
            res[4] = new GeoPoint2D(u, v);
            res[5] = new GeoPoint2D(u + Math.PI, -v);
            return res;
        }
        /// <summary>
        /// Overrides <see cref="CADability.GeoObject.ISurfaceImpl.GetPolynomialParameters ()"/>
        /// </summary>
        /// <returns></returns>
        public override double[] GetPolynomialParameters()
        {
            double[,] m = toSphere.Matrix;
            double[] res = { 0, 0, 0, 0, 0, 0, 0, 0, 0, -1 };
            for (int i = 0; i < 3; ++i)
            {
                res[0] += m[i, 0] * m[i, 0]; res[1] += m[i, 1] * m[i, 1]; res[2] += m[i, 2] * m[i, 2];
                res[3] += 2 * m[i, 0] * m[i, 1]; res[4] += 2 * m[i, 1] * m[i, 2]; res[5] += 2 * m[i, 0] * m[i, 2];
                res[6] += 2 * m[i, 0] * m[i, 3]; res[7] += 2 * m[i, 1] * m[i, 3]; res[8] += 2 * m[i, 2] * m[i, 3];
                res[9] += m[i, 3] * m[i, 3];
            }
            return res;
        }
        /// <summary>
        /// Overrides <see cref="CADability.GeoObject.ISurfaceImpl.ReverseOrientation ()"/>
        /// </summary>
        /// <returns></returns>
        public override ModOp2D ReverseOrientation()
        {
            parallelepipedHull = null;
            toSphere = toSphere * new ModOp(1, 0, 0, 0, 0, -1, 0, 0, 0, 0, 1, 0); // umkehrung von y
            toUnit = toSphere.GetInverse();
            return new ModOp2D(-1, 0, 2.0 * Math.PI, 0, 1, 0);
        }
        /// <summary>
        /// Overrides <see cref="CADability.GeoObject.ISurfaceImpl.FixedU (double, double, double)"/>
        /// </summary>
        /// <param name="u"></param>
        /// <param name="vmin"></param>
        /// <param name="vmax"></param>
        /// <returns></returns>
        public override ICurve FixedU(double u, double vmin, double vmax)
        {
            Ellipse e = Ellipse.Construct();
            Plane pln = new Plane(GeoPoint.Origin, new GeoVector(Math.Cos(u), Math.Sin(u), 0.0), GeoVector.ZAxis);
            e.SetArcPlaneCenterStartEndPoint(pln, GeoPoint2D.Origin, new GeoPoint2D(Math.Cos(vmin), Math.Sin(vmin)), new GeoPoint2D(Math.Cos(vmax), Math.Sin(vmax)), pln, true);
            e.Modify(toSphere);
            return e;
        }
        /// <summary>
        /// Overrides <see cref="CADability.GeoObject.ISurfaceImpl.FixedV (double, double, double)"/>
        /// </summary>
        /// <param name="v"></param>
        /// <param name="umin"></param>
        /// <param name="umax"></param>
        /// <returns></returns>
        public override ICurve FixedV(double v, double umin, double umax)
        {
            Ellipse e = Ellipse.Construct();
            double z = Math.Sin(v);
            e.SetCirclePlaneCenterRadius(new Plane(Plane.XYPlane, z), new GeoPoint(0, 0, z), Math.Cos(v));
            e.StartParameter = umin;
            e.SweepParameter = umax - umin;
            e.Modify(toSphere);
            return e;
        }
        /// <summary>
        /// Overrides <see cref="CADability.GeoObject.ISurfaceImpl.SameGeometry (BoundingRect, ISurface, BoundingRect, double, out ModOp2D)"/>
        /// </summary>
        /// <param name="thisBounds"></param>
        /// <param name="other"></param>
        /// <param name="otherBounds"></param>
        /// <param name="precision"></param>
        /// <param name="firstToSecond"></param>
        /// <returns></returns>
        public override bool SameGeometry(BoundingRect thisBounds, ISurface other, BoundingRect otherBounds, double precision, out ModOp2D firstToSecond)
        {
            firstToSecond = ModOp2D.Null;
            if (other is SphericalSurface)
            {
                SphericalSurface othersphere = other as SphericalSurface;
                if ((othersphere.Location | Location) < precision &&
                    Math.Abs(RadiusX - othersphere.RadiusX) < precision &&
                    Math.Abs(RadiusY - othersphere.RadiusY) < precision &&
                    Math.Abs(RadiusZ - othersphere.RadiusZ) < precision)
                {
                    if (Precision.SameDirection(this.ZAxis, othersphere.ZAxis, false))
                    {
                        if (Precision.SameDirection(this.XAxis, othersphere.XAxis, false) && Precision.SameDirection(this.YAxis, othersphere.YAxis, false))
                        {
                            firstToSecond = ModOp2D.Identity;
                        }
                        else
                        {
                            GeoPoint2D[] src = new GeoPoint2D[3];
                            GeoPoint2D[] dst = new GeoPoint2D[3];
                            src[0] = GeoPoint2D.Origin;
                            src[1] = new GeoPoint2D(1.0, 0.0);
                            src[2] = new GeoPoint2D(0.0, 1.0);
                            for (int i = 0; i < 3; ++i)
                            {
                                dst[i] = othersphere.PositionOf(PointAt(src[i]));
                            }
                            firstToSecond = ModOp2D.Fit(src, dst, true);
                        }
                    }
                    else firstToSecond = ModOp2D.Null; // it is the same surface but with different axis orientation

                    return true;
                }
                return false;
            }
            // sonst die allgemeine Überprüfung
            return base.SameGeometry(thisBounds, other, otherBounds, precision, out firstToSecond);
        }
        public override double MaxDist(GeoPoint2D sp, GeoPoint2D ep, out GeoPoint2D mp)
        {
            mp = new GeoPoint2D(sp, ep);
            return Geometry.DistPL(PointAt(mp), PointAt(sp), PointAt(ep));
        }
        public override double[] GetUSingularities()
        {
            return new double[] { };
        }
        public override double[] GetVSingularities()
        {
            return new double[] { -Math.PI / 2.0, Math.PI / 2.0 };
        }
        public override bool IsRotated(Axis rotationAxis)
        {
            return Precision.IsPointOnLine(toSphere * GeoPoint.Origin, rotationAxis.Location, rotationAxis.Location + this.RadiusX * rotationAxis.Direction);
        }

        protected override void GetCurveIntersectionCandidates(ICurve curve, BoundingRect uvExtent, out GeoPoint[] ips, out GeoPoint2D[] uvOnFaces, out double[] uOnCurve3Ds)
        {
            ips = null;
            if (curve is Line)
            {
                Line line = curve as Line;
                ips = Geometry.IntersectSphereLine(toUnit * line.StartPoint, toUnit * line.StartDirection);
            }
            else if (curve is Ellipse)
            {
                Ellipse elli = (curve as Ellipse);
                ips = Geometry.IntersectSphereEllipse(toUnit * elli.Center, toUnit * elli.MajorAxis, toUnit * elli.MinorAxis);
            }
            if (ips != null)
            {
                uvOnFaces = new GeoPoint2D[ips.Length];
                uOnCurve3Ds = new double[ips.Length];
                for (int i = 0; i < ips.Length; i++)
                {
                    ips[i] = toSphere * ips[i];
                    uvOnFaces[i] = PositionOf(ips[i]);
                    SurfaceHelper.AdjustPeriodic(this, uvExtent, ref uvOnFaces[i]);
                    uOnCurve3Ds[i] = curve.PositionOf(ips[i]);
                }
            }
            else base.GetCurveIntersectionCandidates(curve, uvExtent, out ips, out uvOnFaces, out uOnCurve3Ds);
        }
        public override ICurve Intersect(BoundingRect thisBounds, ISurface other, BoundingRect otherBounds, GeoPoint seed)
        {
            ICurve[] cvs = Intersect(thisBounds, other, otherBounds);
            for (int i = 0; i < cvs.Length; i++)
            {
                if (cvs[i].DistanceTo(seed) < Precision.eps) return cvs[i];
            }
            return null;
        }
        public override ICurve[] Intersect(BoundingRect thisBounds, ISurface other, BoundingRect otherBounds)
        {
            GetExtremePositions(thisBounds, other, otherBounds, out List<Tuple<double, double, double, double>> extremePositions);
            IDualSurfaceCurve[] dsc = GetDualSurfaceCurves(thisBounds, other, otherBounds, null, extremePositions);
            if (dsc != null && dsc.Length > 0)
            {
                ICurve[] res = new ICurve[dsc.Length];
                for (int i = 0; i < dsc.Length; i++)
                {
                    res[i] = dsc[i].Curve3D;
                }
                return res;
            }
            return ParallelepipedHull.Intersect(thisBounds, other, otherBounds, null, extremePositions); // allgemeine Lösung
        }
        public override IDualSurfaceCurve[] GetDualSurfaceCurves(BoundingRect thisBounds, ISurface other, BoundingRect otherBounds, List<GeoPoint> seeds, List<Tuple<double, double, double, double>> extremePositions)
        {   // hier sollten die Schnitte mit Ebene, Cylinder, Kegel und Kugel gelöst werden
            // Two surfaces which are rotationally symmetric about the same axis intersect in circles, and those
            // are found in one meridian section. This covers cylinder, cone, torus, surfaces of revolution and a
            // sphere centered on the axis in one place; it returns null when there is no common axis.
            IDualSurfaceCurve[] onCommonAxis = Surfaces.IntersectOnCommonAxis(this, thisBounds, other, otherBounds);
            if (onCommonAxis != null) return onCommonAxis;
            // mit höheren Flächen sollte bei diesen (also z.B. Torus) implementiert werden
            if (other is PlaneSurface pls)
            {   // das Ergebnis sollte aus einer möglichst nicht geschlossenen Kurve bestehen
                // selbst, wenn in den Bounds zwei Stücke entstehen.
                if (Precision.IsPointOnPlane(Location, pls.Plane) && Precision.IsPerpendicular(pls.Normal, this.ZAxis, false))
                {   // special case: plane through center and perpendicular to ZAxis a circle through the poles, resulting in two 2d lines or two half circles in 3d
                    GeoPoint p1 = Location + RadiusX * (ZAxis ^ pls.Normal).Normalized;
                    double u = PositionOf(p1).x;
                    Line2D l2d1 = new Line2D(new GeoPoint2D(u, -Math.PI / 2), new GeoPoint2D(u, +Math.PI / 2));
                    Line2D l2d2 = new Line2D(new GeoPoint2D(u + Math.PI, -Math.PI / 2), new GeoPoint2D(u + Math.PI, +Math.PI / 2));
                    Ellipse elli1 = Make3dCurve(l2d1) as Ellipse;
                    Ellipse elli2 = Make3dCurve(l2d2) as Ellipse;
                    return [new DualSurfaceCurve(elli1, this, l2d1, other, other.GetProjectedCurve(elli1, 0.0)), new DualSurfaceCurve(elli2, this, l2d2, other, other.GetProjectedCurve(elli2, 0.0))];
                }
                GetPlaneIntersection(pls, thisBounds.Left, thisBounds.Right, thisBounds.Bottom, thisBounds.Top, out GeoPoint acrCenter, out GeoPoint[] arcSegments);
                List<DualSurfaceCurve> res = new List<DualSurfaceCurve>();
                for (int i = 0; i < arcSegments.Length; i += 2)
                {
                    Ellipse elli = Ellipse.Construct();
                    if (arcSegments[i] == arcSegments[i + 1])
                    {
                        elli.SetCirclePlaneCenterRadius(pls.Plane, acrCenter, arcSegments[i] | acrCenter);
                    }
                    else
                    {
                        elli.SetArcPlaneCenterStartEndPoint(pls.Plane, pls.Plane.Project(acrCenter), pls.Plane.Project(arcSegments[i]), pls.Plane.Project(arcSegments[i + 1]), pls.Plane, true);
                    }
                    ICurve2D pc = this.GetProjectedCurve(elli, 0.0);
                    ICurve2D opc = other.GetProjectedCurve(elli, 0.0);
                    res.Add(new DualSurfaceCurve(elli, this, pc, other, opc));
                }
                return res.ToArray();
            }
            else if (other is SphericalSurface sp && this.IsRealSphere && sp.IsRealSphere)
            {
                // intersect two spheres: this is a circle (or empty)
                List<IDualSurfaceCurve> res = new List<IDualSurfaceCurve>();
                GeoVector v = sp.Location - Location;
                double r1 = RadiusX, r2 = sp.RadiusX;

                double d = v.Length;

                // ignore special cases: same centers, too far apart, one inside the other
                if (d > Precision.eps && (d < r1 + r2 + Precision.eps) && (d > Math.Abs(r1 - r2) - Precision.eps))
                {

                    // Einmaliges/zweifaches Schneiden:
                    // Abstand a vom Mittelpunkt c1 entlang der Achse zu c2 bis zur Schnitt-Ebene
                    // a = (r1^2 - r2^2 + d^2) / (2d)
                    double a = (r1 * r1 - r2 * r2 + v.LengthSqared) / (2.0 * d);

                    // Radius^2 des Schnittkreises: h^2 = r1^2 - a^2
                    double h2 = r1 * r1 - a * a;

                    if (h2 > 0)
                    {
                        double radius = Math.Sqrt(h2);

                        // Einheitsrichtung von c1 nach c2
                        GeoVector n = v.Normalized;
                        // Mittelpunkt des Schnittkreises
                        GeoPoint center = Location + a * n;
                        Ellipse elli = Ellipse.Construct();
                        elli.SetCirclePlaneCenterRadius(new Plane(center, n), center, radius);
                        if (seeds.Count >= 2)
                        {   // check which part of the circle is needed
                            List<double> pars = new List<double>();
                            for (int i = 0; i < seeds.Count; i++)
                            {
                                pars.Add(elli.PositionOf(seeds[i]));
                            }
                            pars.Sort();
                            pars.RemoveDuplicatesWithTolerance(1e-6);
                            for (int i = 0; i < pars.Count; i++)
                            {
                                Ellipse clone = elli.Clone() as Ellipse;
                                double endPar;
                                if (i == pars.Count - 1) endPar = pars[0] + 1;
                                else endPar = pars[i + 1];
                                clone.Trim(pars[i], endPar);
                                GeoPoint mid = clone.PointAt(0.5);
                                GeoPoint2D uvt = PositionOf(mid);
                                GeoPoint2D uvo = sp.PositionOf(mid);
                                if (thisBounds.ContainsPeriodic(uvt, UPeriod, VPeriod) && otherBounds.ContainsPeriodic(uvo, other.UPeriod, other.VPeriod))
                                {
                                    ICurve2D pc = this.GetProjectedCurve(clone, 0.0);
                                    ICurve2D opc = other.GetProjectedCurve(clone, 0.0);
                                    res.Add(new DualSurfaceCurve(clone, this, pc, other, opc));
                                }
                            }
                        }
                        // when more seeds are provided, I don't know what to do with them
                        else if (seeds.Count == 0)
                        {   // here we could clip to the bounds of both surfaces
                        }
                        return res.ToArray();
                    }
                }
            }
            return base.GetDualSurfaceCurves(thisBounds, other, otherBounds, seeds, extremePositions);
        }
        public override GeoPoint2D[] PerpendicularFoot(GeoPoint fromHere)
        {
            GeoVector dir = toUnit * (Location - fromHere);
            dir.Norm();
            GeoPoint2D[] ip = new GeoPoint2D[2];
            ip[0] = PositionOfUnit(GeoPoint.Origin + dir);
            ip[1] = PositionOfUnit(GeoPoint.Origin - dir);
            return ip;
        }
        public override ICurve2D GetProjectedCurve(ICurve curve, double precision)
        {
            if (curve is Ellipse elli)
            {
                // two special kinds of ellipses: longitudinal and latitudinal  circles
                GeoPoint2D sp = PositionOf(elli.StartPoint);
                GeoPoint2D ep = PositionOf(elli.EndPoint);
                if (Math.Abs(Math.Abs(sp.y) - Math.PI / 2) < 1e-5)
                {   // when a pole point is projected, the x value is arbitrary. We set it to the x-value of the other point to make a straight line
                    sp.x = ep.x;
                }
                if (Math.Abs(Math.Abs(ep.y) - Math.PI / 2) < 1e-5)
                {   // when a pole point is projected, the x value is arbitrary. We set it to the x-value of the other point to make a straight line
                    ep.x = sp.x;
                }
                if (Math.Abs(sp.x - ep.x) > Math.PI * 2 - 1e-6)
                {   // an arc on the seam
                    sp.x = ep.x;
                }
                if (Precision.SameDirection(elli.Normal, this.ZAxis, false))
                {
                    // a longitudinal circle, i.e. a horizontal line in uv
                    if (!elli.IsArc || (sp | ep) < 1e-6)
                    {
                        ep.x = sp.x + Math.PI * 2;
                        if (UDirection(sp) * elli.StartDirection < 0)
                        {
                            double tmp = ep.x;
                            ep.x = sp.x;
                            sp.x = tmp;
                        }
                    }
                    else
                    {
                        if (ep.x > sp.x)
                        {
                            if (UDirection(sp) * elli.StartDirection < 0)
                            {
                                ep.x -= Math.PI * 2;
                            }
                        }
                        else
                        {
                            if (UDirection(sp) * elli.StartDirection > 0)
                            {
                                ep.x += Math.PI * 2;
                            }
                        }
                    }
                    ICurve2D res = new Line2D(sp, ep);
                    if (!domain.IsEmpty()) SurfaceHelper.AdjustPeriodic(this, domain, res); // must be adjusted to domain
                    return res;
                }
                else if (Precision.IsPerpendicular(elli.Normal, ZAxis, false) && Precision.IsEqual(elli.Center, Location))
                {
                    // a latitudinal circle
                    // the u-parameter (x) of sp and ep may be unprecise, when the point is close to the pole
                    // the u-parameters of sp and ep must be identical
                    // since v (y) is in the range -pi/2 .. pi/2 we use the point which is closer to the "equator"
                    if (Math.Abs(sp.y) < Math.Abs(ep.y)) ep.x = sp.x;
                    else sp.x = ep.x;
                    if (!elli.IsArc || (sp | ep) < 1e-6)
                    {
                        ep.y = sp.y + Math.PI * 2;
                    }
                    if (ep.y > sp.y)
                    {
                        if (VDirection(sp) * elli.StartDirection < 0)
                        {
                            ep.y += Math.PI * 2;
                        }
                    }
                    else
                    {
                        if (VDirection(sp) * elli.StartDirection > 0)
                        {
                            ep.y += Math.PI * 2;
                        }
                    }
                    ICurve2D res = new Line2D(sp, ep);
                    if (!domain.IsEmpty()) SurfaceHelper.AdjustPeriodic(this, domain, res); // must be adjusted to domain
                    return res;
                }
                if (elli.IsCircle && this.IsRealSphere) // it is not a longitudinal or latitudial circle
                {
                    if (Geometry.DistPL(elli.Center, this.Location, elli.Plane.Normal) < Precision.eps)
                    {   // this is a circle on the sphere - or above or below the sphere, but parallel
                        if (Math.Abs(GetDistance(elli.StartPoint)) > Precision.eps)
                        {   // the circle hovers above or below the sphere, but can be projected onto the sphere
                            GeoVector ctoc = elli.StartPoint - Location;
                            ctoc.Length = RadiusX;
                            GeoPoint c = Geometry.DropPL(Location + ctoc, Location, elli.Normal);
                            Ellipse clone = elli.Clone() as Ellipse;
                            clone.Center = c;
                            clone.Radius = (Location + ctoc) | c;
                            curve = clone;
                        }
                        return new ProjectedCurve(curve, this, true, this.domain);
                    }
                }
            }
            return base.GetProjectedCurve(curve, precision);
        }
        public override ISurface GetOffsetSurface(double offset)
        {
            if (Math.Abs(RadiusX - RadiusY) < Precision.eps && Math.Abs(RadiusY - RadiusZ) < Precision.eps)
            {
                if (toSphere.Determinant > 0)
                {   // outward oriented surface
                    if (Math.Abs(offset + RadiusX) < Precision.eps) return null;
                    if (offset < 0 && -offset > RadiusX)
                    {   // reversing the orientation
                        GeoVector xx = (offset + RadiusX) * XAxis.Normalized;
                        GeoVector yy = (offset + RadiusY) * YAxis.Normalized;
                        GeoVector zz = (offset + RadiusZ) * ZAxis.Normalized;
                        return new SphericalSurface(this.Location, xx, yy, zz);
                    }
                    else
                    {
                        GeoVector xx = (offset + RadiusX) * XAxis.Normalized;
                        GeoVector yy = (offset + RadiusY) * YAxis.Normalized;
                        GeoVector zz = (offset + RadiusZ) * ZAxis.Normalized;
                        return new SphericalSurface(this.Location, xx, yy, zz);
                    }
                }
                else
                {
                    GeoVector xx = (RadiusX - offset) * XAxis.Normalized;
                    GeoVector yy = (RadiusY - offset) * YAxis.Normalized;
                    GeoVector zz = (RadiusZ - offset) * ZAxis.Normalized;
                    return new SphericalSurface(this.Location, xx, yy, zz);
                }
            }
            else return base.GetOffsetSurface(offset);

        }
        public override int GetExtremePositions(BoundingRect thisBounds, ISurface other, BoundingRect otherBounds, out List<Tuple<double, double, double, double>> extremePositions)
        {
            switch (other)
            {
                case PlaneSurface _:
                case CylindricalSurface _:
                case ConicalSurface _:
                    {
                        int res = other.GetExtremePositions(otherBounds, this, thisBounds, out extremePositions);
                        for (int i = 0; i < extremePositions.Count; i++)
                        {
                            extremePositions[i] = new Tuple<double, double, double, double>(extremePositions[i].Item3, extremePositions[i].Item4, extremePositions[i].Item1, extremePositions[i].Item2);
                        }
                        return res;
                    }
                case SphericalSurface ss:
                    {
                        GeoVector connect = ss.Location - Location;
                        extremePositions = new List<Tuple<double, double, double, double>>();
                        if (!connect.IsNullVector())
                        {
                            GeoPoint2D[] ips = GetLineIntersection(Location, connect);
                            for (int i = 0; i < ips.Length; i++)
                            {
                                SurfaceHelper.AdjustPeriodic(this, thisBounds, ref ips[i]);
                                if (thisBounds.Contains(ips[i])) extremePositions.Add(new Tuple<double, double, double, double>(ips[i].x, ips[i].y, double.NaN, double.NaN));
                            }
                            ips = ss.GetLineIntersection(Location, connect);
                            for (int i = 0; i < ips.Length; i++)
                            {
                                SurfaceHelper.AdjustPeriodic(other, otherBounds, ref ips[i]);
                                if (otherBounds.Contains(ips[i])) extremePositions.Add(new Tuple<double, double, double, double>(double.NaN, double.NaN, ips[i].x, ips[i].y));
                            }
                        }
                        return extremePositions.Count;
                    }
                case ToroidalSurface ts:
                    {
                        extremePositions = new List<Tuple<double, double, double, double>>();
                        if (Precision.IsPointOnLine(Location, ts.Location, ts.Location + ts.Axis)) return 0;
                        Ellipse circle = ts.GetAxisEllipse();
                        double pos = circle.PositionOf(Location); // closest point to torus ring circle
                        GeoPoint closest1 = circle.PointAt(pos);
                        GeoPoint closest2 = circle.PointAt((pos + 0.5) % 1.0); // the farthest point
                        foreach (GeoPoint closest in new GeoPoint[] { closest1, closest2 })
                        {
                            if (!Precision.IsEqual(closest, Location))
                            {
                                GeoPoint2D[] ips = GetLineIntersection(Location, closest - Location);
                                for (int i = 0; i < ips.Length; i++)
                                {
                                    SurfaceHelper.AdjustPeriodic(this, thisBounds, ref ips[i]);
                                    if (thisBounds.Contains(ips[i])) extremePositions.Add(new Tuple<double, double, double, double>(ips[i].x, ips[i].y, double.NaN, double.NaN));
                                }
                                ips = ts.GetLineIntersection(Location, closest - Location);
                                for (int i = 0; i < ips.Length; i++)
                                {
                                    SurfaceHelper.AdjustPeriodic(other, otherBounds, ref ips[i]);
                                    if (otherBounds.Contains(ips[i])) extremePositions.Add(new Tuple<double, double, double, double>(double.NaN, double.NaN, ips[i].x, ips[i].y));
                                }
                            }
                        }
                        return extremePositions.Count;
                    }
            }
            extremePositions = null;
            return -1; // means: no implementation for this combination
        }
        /// <summary>
        /// Overrides <see cref="CADability.GeoObject.ISurfaceImpl.GetNonPeriodicSurface (Border)"/>
        /// </summary>
        /// <returns></returns>
        public override ISurface GetNonPeriodicSurface(ICurve[] orientedCurves)
        {
            SphericalSurfaceNP res = new SphericalSurfaceNP(Location, RadiusX, toUnit.Determinant > 0, orientedCurves);
            return res;
        }
        #endregion
        #region ISerializable Members
        protected SphericalSurface(SerializationInfo info, StreamingContext context)
        {
            toSphere = (ModOp)info.GetValue("ToSphere", typeof(ModOp));
        }

        void ISerializable.GetObjectData(SerializationInfo info, StreamingContext context)
        {
            info.AddValue("ToSphere", toSphere, typeof(ModOp));
        }
        protected SphericalSurface() { } // for IJsonSerialize
        public void GetObjectData(IJsonWriteData data)
        {
            data.AddProperty("ToSphere", toSphere);
        }
        public void SetObjectData(IJsonReadData data)
        {
            toSphere = data.GetProperty<ModOp>("ToSphere");
            toUnit = toSphere.GetInverse();
        }

        #endregion
        #region IDeserializationCallback Members
        void IDeserializationCallback.OnDeserialization(object sender)
        {
            toUnit = toSphere.GetInverse();
        }
        #endregion
        public override IPropertyEntry GetPropertyEntry(IFrame frame)
        {
            List<IPropertyEntry> se = new List<IPropertyEntry>();
            GeoPointProperty center = new GeoPointProperty(frame, "SphericalSurface.Center");
            center.ReadOnly = true;
            center.OnGetValue = () => toSphere * GeoPoint.Origin;
            se.Add(center);
            DoubleProperty radius = new DoubleProperty(frame, "SphericalSurface.Radius");
            radius.ReadOnly = true;
            radius.OnGetValue = () => (toSphere * GeoVector.XAxis).Length;
            radius.Refresh();
            se.Add(radius);
            return new GroupProperty("SphericalSurface", se.ToArray());
        }
        public bool IsRealSphere
        {
            get
            {
                if (Math.Abs((toSphere * GeoVector.XAxis).Length - (toSphere * GeoVector.YAxis).Length) > Precision.eps) return false;
                if (Math.Abs((toSphere * GeoVector.XAxis).Length - (toSphere * GeoVector.ZAxis).Length) > Precision.eps) return false;
                if (Math.Abs((toSphere * GeoVector.ZAxis).Length - (toSphere * GeoVector.YAxis).Length) > Precision.eps) return false;
                return true;

            }
        }
        public bool OutwardOriented => toSphere.Determinant > 0;

        GeoPoint ISphere.Center { get => Location; set => this.Modify(ModOp.Translate(value - Location)); }

        bool ISurfaceWithRadius.IsModifiable => IsRealSphere; // can set the radius of a real sphere only

        double ISurfaceWithRadius.Radius { get => (toSphere * GeoVector.XAxis).Length; set => Modify(ModOp.Scale(Location, value / RadiusX)); }

        double GetRadius(DoubleProperty sender)
        {
            return (toSphere * GeoVector.XAxis).Length;
        }
        GeoPoint GetCenter(GeoPointProperty sender)
        {
            return toSphere * GeoPoint.Origin;
        }
        int IExportStep.Export(ExportStep export, bool topLevel)
        {
            int ax = export.WriteAxis2Placement3d(Location, Axis, XAxis);
            int res = export.WriteDefinition("SPHERICAL_SURFACE('',#" + ax.ToString() + "," + export.ToString(RadiusX) + ")");
            if (toSphere.Determinant < 0) return -res; // the normal vector points to the inside, STEP only knows sperical surfaces with outside pointing normals, 
                                                       // the sign of the result holds the orientation information
            else return res;

        }

    }
}
