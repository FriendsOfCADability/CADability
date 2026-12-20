using CADability.Curve2D;
using CADability.Shapes;
using CADability.UserInterface;
using MathNet.Numerics;
using MathNet.Numerics.Optimization;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace CADability.GeoObject
{
    /// <summary>
    /// Implemented by surfaces which are defined by a single radius: <see cref="ICylinder"/>, <see cref="ISphere"/> and the surfaces
    /// implementing them. The parametric actions use it to display and change the radius of a face without knowing the concrete
    /// type of its surface.
    /// </summary>
    public interface ISurfaceWithRadius
    {
        /// <summary>
        /// True when <see cref="Radius"/> may be set. False e.g. for a <see cref="SphericalSurface"/> with different radii in x, y and z,
        /// which has no single radius.
        /// </summary>
        bool IsModifiable { get; }
        /// <summary>
        /// The radius of the surface. Setting it (only allowed when <see cref="IsModifiable"/> is true) changes the surface in place,
        /// keeping its axis or center; no change events are raised, the owning face has to be updated by the caller.
        /// </summary>
        double Radius { get; set; }

    }
    /// <summary>
    /// Interface to handle both CylindricalSurface and CylindricalSurfaceNP
    /// </summary>
    public interface ICylinder : ISurfaceWithRadius
    {
        /// <summary>
        /// The axis of the cylinder: a point on the axis and the direction of the generating lines. Setting it moves the cylinder onto the
        /// new axis, keeping its radius. <see cref="CylindricalSurface"/> does not implement the setter (it throws
        /// <see cref="NotImplementedException"/>), <see cref="CylindricalSurfaceNP"/> does.
        /// </summary>
        Axis Axis { get; set; }
        /// <summary>
        /// True when the normal of the surface points away from the axis, i.e. the solid is inside the cylinder (a shaft); false when
        /// it points towards the axis (a hole).
        /// </summary>
        bool OutwardOriented { get; }
    }
    /// <summary>
    /// A cylindrical surface which implements <see cref="ISurface"/>. The surface represents a circular or elliptical
    /// cylinder. The u parameter always describes a circle or ellipse, the v parameter a Line.
    /// </summary>
    [Serializable()]
    public class CylindricalSurface : ISurfaceImpl, ISurfaceOfRevolution, ISerializable, IDeserializationCallback, ISurfacePlaneIntersection,
        IExportStep, ISurfaceOfArcExtrusion, ICylinder, IJsonSerialize
    {
        // Der Zylinder ist so beschaffen, dass er lediglich durch eine ModOp definiert ist.
        // Der Einheitszylinder steht im Ursprung mit Radius 1, u beschreibt einen Kreis, v eine Mantellinie
        /// <summary>
        /// The transformation which maps the unit cylinder (axis = z-axis, radius 1, located at the origin) onto this cylinder; the surface
        /// is defined by this transformation alone. The u parameter is the angle on the unit circle, the v parameter the z coordinate.
        /// </summary>
        protected ModOp toCylinder; // diese ModOp modifiziert den Einheitszylinder in den konkreten Zylinder
        /// <summary>
        /// The inverse of <see cref="toCylinder"/>, cached to speed up computations like <see cref="PositionOf(GeoPoint)"/>.
        /// </summary>
        protected ModOp toUnit; // die inverse ModOp zum schnelleren Rechnen
        Polynom implicitPolynomial;
        /// <summary>
        /// Creates a cylindrical surface. The length of <paramref name="directionX"/> and <paramref name="directionY"/> specify the radius.
        /// The axis is perpendicular to <paramref name="directionX"/> and <paramref name="directionY"/> (right hand). The u parameter starts at
        /// <paramref name="location"/>+<paramref name="directionX"/>, the v parameter increments along the axis and is 0 at location.
        /// </summary>
        /// <param name="location"></param>
        /// <param name="directionX"></param>
        /// <param name="directionY"></param>
        /// <param name="directionZ">the direction of the axis, along which the v parameter increments; it should be perpendicular to
        /// <paramref name="directionX"/> and <paramref name="directionY"/>, but may also form a left handed system with them</param>
        public CylindricalSurface(GeoPoint location, GeoVector directionX, GeoVector directionY, GeoVector directionZ) : base()
        {
            // this may also be a left handed system
            try
            {
                ModOp m1 = ModOp.Fit(new GeoVector[] { GeoVector.XAxis, GeoVector.YAxis, GeoVector.ZAxis },
                    new GeoVector[] { directionX, directionY, directionZ });
                ModOp m2 = ModOp.Translate(location.x, location.y, location.z);
                toCylinder = m2 * m1;
                toUnit = toCylinder.GetInverse();
            }
            catch (Exception)
            {
                //ActiveFrame.Frame.UIService.ShowMessageBox("Error creating CylindricalSurface{" + directionX + ", " + directionY + ", " + directionZ + "}: " + ex.Message, "CylindricalSurface", MessageBoxButtons.OK);
                //throw new ApplicationException("CylindricalSurface: " + ex.Message);
            }
        }
        internal CylindricalSurface(CylindricalSurface toClone) : base()
        {
            this.toCylinder = toClone.toCylinder;
            toUnit = toCylinder.GetInverse();
        }
        internal CylindricalSurface(ModOp toCylinder, BoundingRect? domain = null) : base(domain)
        {
            this.toCylinder = toCylinder;
            toUnit = toCylinder.GetInverse();
        }
        /// <inheritdoc/>
        public override string ToString()
        {
            return "CylindricalSurface: " + "loc: " + Location.ToString() + "dirx: " + XAxis.ToString() + "diry: " + YAxis.ToString();
        }
        /// <summary>
        /// The radius in direction of <see cref="XAxis"/> (the length of that vector). For a circular cylinder this is the radius;
        /// an elliptical cylinder has different <see cref="RadiusX"/> and <see cref="RadiusY"/>.
        /// </summary>
        public double RadiusX
        {
            get
            {
                return (toCylinder * GeoVector.XAxis).Length;
            }
        }
        /// <summary>
        /// The radius in direction of <see cref="YAxis"/> (the length of that vector). Equal to <see cref="RadiusX"/> for a circular cylinder.
        /// </summary>
        public double RadiusY
        {
            get
            {
                return (toCylinder * GeoVector.YAxis).Length;
            }
        }
        /// <summary>
        /// The point on the axis where the v parameter is 0: the surface point at (0, 0) is Location + <see cref="XAxis"/>.
        /// Read only; use <see cref="ISurface.Modify(ModOp)"/> to move the surface.
        /// </summary>
        public GeoPoint Location
        {
            get
            {
                return toCylinder * GeoPoint.Origin;
            }
        }
        /// <summary>
        /// The direction of the axis of the cylinder, the same as <see cref="ZAxis"/>. Its length is the scale of the v parameter:
        /// the point on the axis with parameter v is <see cref="Location"/> + v*Axis.
        /// </summary>
        public GeoVector Axis
        {
            get
            {
                return toCylinder * GeoVector.ZAxis;
            }
        }
        /// <summary>
        /// The vector from the axis to the surface point with u = 0 (in the cross section v = 0). Its length is <see cref="RadiusX"/>.
        /// </summary>
        public GeoVector XAxis
        {
            get
            {
                return toCylinder * GeoVector.XAxis;
            }
        }
        /// <summary>
        /// The vector from the axis to the surface point with u = π/2 (in the cross section v = 0). Its length is <see cref="RadiusY"/>.
        /// Together with <see cref="XAxis"/> and <see cref="ZAxis"/> it may form a left handed system; then the normal points inward
        /// (see <see cref="OutwardOriented"/>).
        /// </summary>
        public GeoVector YAxis
        {
            get
            {
                return toCylinder * GeoVector.YAxis;
            }
        }
        /// <summary>
        /// The direction of the axis, identical to <see cref="Axis"/>. The v parameter increases in this direction; one unit of v is the
        /// length of this vector.
        /// </summary>
        public GeoVector ZAxis
        {
            get
            {
                return toCylinder * GeoVector.ZAxis;
            }
        }
        /// <summary>
        /// Returns the part of the axis which corresponds to the v interval [vmin, vmax] as a <see cref="Line"/>, e.g. for displaying the
        /// axis of a face on this surface: it starts at the point of the axis with v = vmin and ends at the point with v = vmax.
        /// </summary>
        /// <param name="vmin">The v parameter of the start point</param>
        /// <param name="vmax">The v parameter of the end point</param>
        /// <returns>The line segment on the axis</returns>
        public Line AxisLine(double vmin, double vmax)
        {
            return Line.TwoPoints(toCylinder * new GeoPoint(0, 0, vmin), toCylinder * new GeoPoint(0, 0, vmax));
        }
        /// <summary>
        /// True, when the cross section of this cylinder is a circle (and not an ellipse) and the axis is
        /// perpendicular to that cross section. Only then a helix on the unit cylinder is mapped onto a helix.
        /// </summary>
        private bool IsCircularWithPerpendicularAxis
        {
            get
            {
                GeoVector xdir = toCylinder * GeoVector.XAxis;
                GeoVector ydir = toCylinder * GeoVector.YAxis;
                GeoVector zdir = toCylinder * GeoVector.ZAxis;
                double rx = xdir.Length;
                double ry = ydir.Length;
                if (rx < Precision.eps || ry < Precision.eps) return false;
                if (Math.Abs(rx - ry) > Precision.eps * Math.Max(rx, ry)) return false; // an elliptical cylinder
                if (Math.Abs((xdir * ydir) / (rx * ry)) > Precision.epsa) return false; // a sheared cross section
                return Precision.SameDirection(zdir, xdir ^ ydir, false); // a sheared axis
            }
        }
        #region ISurfaceImpl Overrides
        /// <inheritdoc/>
        public override ISurface GetModified(ModOp m)
        {
            return new CylindricalSurface(m * toCylinder, domain);
        }
        /// <inheritdoc/>
        public override GeoVector GetNormal(GeoPoint2D uv)
        {
            // GeoVector res = toCylinder * new GeoVector(Math.Cos(uv.x), Math.Sin(uv.x), 0.0);
            // obiges berücksichtigt wohl nicht die Orientierung, deshalb:
            GeoVector res = (toCylinder * new GeoVector(-Math.Sin(uv.x), Math.Cos(uv.x), 0.0)) ^ (toCylinder * GeoVector.ZAxis);
            res.Norm();
            return res;
        }
        /// <inheritdoc/>
        public override ICurve2D[] GetTangentCurves(GeoVector direction, double umin, double umax, double vmin, double vmax)
        {
            GeoVector dirunit = toUnit * direction;
            if (Precision.SameDirection(dirunit, GeoVector.ZAxis, false))
            {
                return new ICurve2D[] { };
            }
            double a = Math.Atan2(dirunit.x, -dirunit.y); // senkrecht zur Richtung der Betrachtung
                                                          // jetzt sind die Werte zwischen umin und umax gesucht
                                                          // vorausgesetzt umin<umax, aber das gilt ja wohl, oder?
            // a u-range without end (±double.MaxValue for a surface without domain) is taken as one period
            Periodic.LimitInterval(ref umin, ref umax, Math.PI * 2.0, 0.0);
            a = Periodic.Near(a, umin, Math.PI * 2.0);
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
        /// <inheritdoc/>
        public override GeoPoint PointAt(GeoPoint2D uv)
        {
            return toCylinder * new GeoPoint(Math.Cos(uv.x), Math.Sin(uv.x), uv.y);
        }
        /// <inheritdoc/>
        public override GeoVector UDirection(GeoPoint2D uv)
        {
            return toCylinder * new GeoVector(-Math.Sin(uv.x), Math.Cos(uv.x), 0.0);
        }
        /// <inheritdoc/>
        public override GeoVector VDirection(GeoPoint2D uv)
        {
            return toCylinder * GeoVector.ZAxis;
        }
        /// <inheritdoc/>
        public override void DerivativeAt(GeoPoint2D uv, out GeoPoint location, out GeoVector du, out GeoVector dv)
        {
            location = toCylinder * new GeoPoint(Math.Cos(uv.x), Math.Sin(uv.x), uv.y);
            du = toCylinder * new GeoVector(-Math.Sin(uv.x), Math.Cos(uv.x), 0.0);
            dv = toCylinder * GeoVector.ZAxis;
        }
        /// <inheritdoc/>
        public override void Derivative2At(GeoPoint2D uv, out GeoPoint location, out GeoVector du, out GeoVector dv, out GeoVector duu, out GeoVector dvv, out GeoVector duv)
        {
            location = toCylinder * new GeoPoint(Math.Cos(uv.x), Math.Sin(uv.x), uv.y);
            du = toCylinder * new GeoVector(-Math.Sin(uv.x), Math.Cos(uv.x), 0.0);
            dv = toCylinder * GeoVector.ZAxis;
            duu = toCylinder * new GeoVector(-Math.Cos(uv.x), -Math.Sin(uv.x), 0.0);
            dvv = GeoVector.NullVector;
            duv = GeoVector.NullVector;
        }
        /// <inheritdoc/>
        public override bool IsUPeriodic
        {
            get
            {
                return true;
            }
        }
        /// <inheritdoc/>
        public override bool IsVPeriodic
        {
            get
            {
                return false;
            }
        }
        /// <inheritdoc/>
        public override double UPeriod
        {
            get
            {
                return 2.0 * Math.PI;
            }
        }
        /// <inheritdoc/>
        public override double VPeriod
        {
            get
            {
                return 0.0;
            }
        }
        /// <inheritdoc/>
        public override GeoPoint2D[] GetLineIntersection(GeoPoint startPoint, GeoVector direction)
        {
            // return base.GetLineIntersection(startPoint, direction);
            GeoPoint sp = toUnit * startPoint;
            GeoVector dir = toUnit * direction;
            if (Precision.IsNullVector(dir.To2D())) return new GeoPoint2D[0];
            GeoPoint2D[] ip = Geometry.IntersectLC(sp.To2D(), sp.To2D() + dir.To2D(), GeoPoint2D.Origin, 1.0);
            GeoPoint2D[] res = new GeoPoint2D[ip.Length];
            // gesucht sind uv Punkte
            for (int i = 0; i < res.Length; i++)
            {
                double l = Geometry.LinePar(sp.To2D(), dir.To2D(), ip[i]);
                double v = sp.z + l * dir.z;
                double u = Math.Atan2(ip[i].y, ip[i].x);
                if (u < 0.0) u += 2.0 * Math.PI;
                res[i] = new GeoPoint2D(u, v);
            }
            return res;
        }
        /// <inheritdoc/>
        public override ICurve Intersect(BoundingRect thisBounds, ISurface other, BoundingRect otherBounds, GeoPoint seed)
        {   // this is a general implementation, which is good when Intersect(BoundingRect thisBounds, ISurface other, BoundingRect otherBounds) is implemented. Should be used in base class
            ICurve[] res = Intersect(thisBounds, other, otherBounds);
            if (res != null)
            {
                double mindist = double.MaxValue;
                int found = -1;
                for (int i = 0; i < res.Length; i++)
                {
                    double dist = res[i].DistanceTo(seed);
                    if (dist < mindist)
                    {
                        mindist = dist;
                        found = i;
                    }
                }
                if (found >= 0) return res[found];
            }
            return base.Intersect(thisBounds, other, otherBounds, seed);
        }
        /// <inheritdoc/>
        public override ICurve[] Intersect(BoundingRect thisBounds, ISurface other, BoundingRect otherBounds)
        {
            if (other is PlaneSurface)
            {
                return other.Intersect(otherBounds, this, thisBounds);
            }
            if (other is CylindricalSurface)
            {
                CylindricalSurface cyl2 = other as CylindricalSurface;
                if (Precision.SameDirection(Axis, cyl2.Axis, false))
                {
                    GeoPoint2D c2 = (toUnit * cyl2.Location).To2D();
                    GeoVector2D dx2 = (toUnit * cyl2.XAxis).To2D();
                    GeoVector2D dy2 = (toUnit * cyl2.YAxis).To2D();
                    GeoPoint2D[] pnts = Geometry.IntersectEC(c2, dx2.Length, dy2.Length, dx2.Angle, GeoPoint2D.Origin, 1.0);
                    List<ICurve> res = new List<ICurve>();
                    for (int i = 0; i < pnts.Length; i++)
                    {
                        // SurfaceHelper.AdjustPeriodic(this, thisBounds, ref pnts[i]);
                        GeoPoint sp = toCylinder * new GeoPoint(pnts[i].x, pnts[i].y, thisBounds.Bottom);
                        GeoPoint ep = toCylinder * new GeoPoint(pnts[i].x, pnts[i].y, thisBounds.Top);
                        Line line = Line.Construct();
                        line.SetTwoPoints(sp, ep);
                        res.Add(line);
                    }
                    return res.ToArray();
                }
                else
                {   // catch a few special solutions (with ellipses as the result). ParallelepipedHull.Intersect is good as well, though!

                    double dpar1, dpar2;
                    double adist = Geometry.DistLL(this.Location, this.Axis, cyl2.Location, cyl2.Axis, out dpar1, out dpar2);
                    if (adist < Precision.eps)
                    {

                    }
                    GetExtremePositions(thisBounds, other, otherBounds, out List<Tuple<double, double, double, double>> extremePositions);
                    if (domain.IsInfinite || double.IsInfinity(domain.Size)) { Domain = thisBounds; } // via the property: the hull must be rebuilt
                    ICurve[] res = ParallelepipedHull.Intersect(thisBounds, other, otherBounds, null, extremePositions);
                    return res;

                    //Unreachable code
                    /*
                    InterpolatedDualSurfaceCurve.SurfacePoint[] basePoints = new InterpolatedDualSurfaceCurve.SurfacePoint[5];
                    // wir brauchen 4 Punkte (der 5. ist der 1.)
                    // zwei Ebenen sind gegeben durch die Achse eines Zylinder und der Senkrechten auf beide Achsen, dgl. mit dem anderen Zylinder
                    // in jeder Ebene gibt es 2 Schnittpunkte (es kann auch 4 geben - dünner mit dickem Zylinder - noch implementieren)
                    double par1, par2;
                    double dist = Geometry.DistLL(this.Location, this.Axis, cyl2.Location, cyl2.Axis, out par1, out par2);
                    if (dist > Precision.eps)
                    {
                        GeoPoint p1 = this.Location + par1 * this.Axis;
                        GeoPoint p2 = cyl2.Location + par2 * cyl2.Axis;
                        GeoVector nrm = this.Axis ^ cyl2.Axis;
                        Plane pln = new Plane(p1, p2 - p1, this.Axis);
                        GeoPoint[] ip;
                        GeoPoint2D[] uv1;
                        GeoPoint2D[] uv2;
                        Surfaces.PlaneIntersection(pln, this, cyl2, out ip, out uv1, out uv2);
                        if (ip.Length == 2)
                        {
                            basePoints[0] = new InterpolatedDualSurfaceCurve.SurfacePoint(ip[0], uv1[0], uv2[0]);
                            basePoints[2] = new InterpolatedDualSurfaceCurve.SurfacePoint(ip[1], uv1[1], uv2[1]);
                            basePoints[4] = basePoints[0]; // Kurve ist geschlossen
                            pln = new Plane(p1, p2 - p1, cyl2.Axis);
                            Surfaces.PlaneIntersection(pln, this, cyl2, out ip, out uv1, out uv2);
                            if (ip.Length == 2)
                            {
                                basePoints[1] = new InterpolatedDualSurfaceCurve.SurfacePoint(ip[0], uv1[0], uv2[0]);
                                basePoints[3] = new InterpolatedDualSurfaceCurve.SurfacePoint(ip[1], uv1[1], uv2[1]);
                                InterpolatedDualSurfaceCurve idsc = new InterpolatedDualSurfaceCurve(this, other, basePoints);
                                return new ICurve[] { idsc };
                            }
                        }
                    }
                    */
                }
            }
            if (other is SphericalSurface)
            {
                SphericalSurface sph = other as SphericalSurface;
                if (sph.IsRealSphere && this.IsRealCylinder)
                {
                    GeoPoint cnt = toUnit * sph.Location;
                    if (Math.Abs(cnt.x) < RadiusX * Precision.eps && Math.Abs(cnt.y) < RadiusX * Precision.eps)
                    {
                        // konzentrische Kugel
                        if (Math.Abs(sph.RadiusX - RadiusX) < Precision.eps)
                        {
                            // konzentrisch mit gleichem Radius: Berührung
                            Ellipse res = Ellipse.Construct();
                            res.SetArcPlaneCenterRadiusAngles(new Plane(Plane.XYPlane, cnt.z), cnt, 1, thisBounds.Left, thisBounds.Right - thisBounds.Left);
                            res.Modify(toCylinder);
                            return new ICurve[] { res };
                        }
                    }
                }
            }
            if (other is ToroidalSurface ts)
            {
                if (this.IsRealCylinder)
                {
                    GeoPoint cnt = toUnit * ts.Location;
                    if (Math.Abs(cnt.x) < RadiusX * Precision.eps && Math.Abs(cnt.y) < RadiusX * Precision.eps)
                    {
                        // concentric
                        if (Precision.SameDirection(this.ZAxis, ts.ZAxis, false))
                        {   // same or opposite orientation should result in one or two circles
                            if ((Math.Abs(ts.XAxis.Length + ts.MinorRadius - RadiusX) < Precision.eps) || // concentric, torus fits exactly inside cylinder
                                (Math.Abs(ts.XAxis.Length - ts.MinorRadius - RadiusX) < Precision.eps)) // concentric, cylinder fits exactly inside torus 
                            {
                                GeoPoint c = toUnit * ts.Location;
                                return new ICurve[] { this.FixedV(c.z, thisBounds.Left, thisBounds.Right) };
                            }
                            else if ((ts.XAxis.Length + ts.MinorRadius > RadiusX) && (ts.XAxis.Length - ts.MinorRadius < RadiusX))
                            {   // two circles
                                GeoPoint2D[] ips = ts.GetLineIntersection(this.PointAt(thisBounds.GetLowerMiddle()), this.ZAxis);
                                if (ips.Length == 2)
                                {
                                    GeoPoint c1 = toUnit * ts.PointAt(ips[0]);
                                    GeoPoint c2 = toUnit * ts.PointAt(ips[1]);
                                    return new ICurve[] { this.FixedV(c1.z, thisBounds.Left, thisBounds.Right), this.FixedV(c2.z, thisBounds.Left, thisBounds.Right) };
                                }
                            }
                        }
                    }
                    else if (Precision.IsPerpendicular(ts.ZAxis, ZAxis, false) && Geometry.CommonPlane(Location, ZAxis, ts.Location, ts.ZAxis ^ ZAxis, out Plane pln))
                    {   // the axis of the cylinder lies in the plane of the torus (axis-circle plane)
                        Ellipse circle = (ts as ISurfaceOfExtrusion).Axis(otherBounds) as Ellipse;
                        if (circle != null) // must be the case
                        {
                            GeoPoint pOnAxis = Geometry.DropPL(ts.Location, Location, ZAxis);
                            if (Math.Abs(RadiusX - ts.MinorRadius) < Precision.eps && Math.Abs((pOnAxis | circle.Center) - circle.Radius) < Precision.eps)
                            {
                                // the cylinder is tangential to the torus
                                GeoPoint c = toUnit * pOnAxis;
                                double v = c.z;
                                return new ICurve[] { FixedV(v, thisBounds.Left, thisBounds.Right) };
                            }

                        }
                    }
                }

            }
            if (other is ISurfaceOfRevolution rev)
            {
                List<ICurve> res = new List<ICurve>();
                if (Precision.SameAxis(rev.Axis, (this as ISurfaceOfRevolution).Axis))
                {   // two surfaces of revolution with the same axis
                    Intersect(rev.Curve, thisBounds, out GeoPoint[] ips, out GeoPoint2D[] uvOnFaces, out double[] uOnCurve3Ds);
                    for (int i = 0; i < uvOnFaces.Length; i++)
                    {
                        res.Add(FixedV(uvOnFaces[i].y, thisBounds.Left, thisBounds.Right));
                    }
                }
                if (res.Count > 0) return res.ToArray();
            }

            {
                GetExtremePositions(thisBounds, other, otherBounds, out List<Tuple<double, double, double, double>> extremePositions);
                if (!HasDomain) Domain = thisBounds; // via the property: the hull must be rebuilt
                return ParallelepipedHull.Intersect(thisBounds, other, otherBounds, null, extremePositions); // the general solution
            }
        }
        /// <inheritdoc/>
        protected override void GetCurveIntersectionCandidates(ICurve curve, BoundingRect uvExtent, out GeoPoint[] ips, out GeoPoint2D[] uvOnFaces, out double[] uOnCurve3Ds)
        {
            if (curve is Line)
            {
                List<GeoPoint2D> luvOnSurface = new List<GeoPoint2D>();
                List<double> luOnCurve = new List<double>();
                GeoPoint2D[] ip = GetLineIntersection(curve.StartPoint, curve.StartDirection);
                for (int i = 0; i < ip.Length; ++i)
                {
                    double par = curve.PositionOf(PointAt(ip[i]));
                    // if (par >= -1e-6 && par <= 1.0 + 1e-6)
                    // not sure why the curve parameter must be on the line and not on the extension. In the parametric this is a problem,
                    // there we need also the intersections in the extension of the line
                    {
                        SurfaceHelper.AdjustPeriodic(this, uvExtent, ref ip[i]);
                        luOnCurve.Add(par);
                        luvOnSurface.Add(ip[i]);
                    }
                }
                uvOnFaces = luvOnSurface.ToArray();
                uOnCurve3Ds = luOnCurve.ToArray();
                ips = new GeoPoint[uvOnFaces.Length];
                for (int i = 0; i < ips.Length; ++i)
                {
                    ips[i] = PointAt(uvOnFaces[i]);
                }
                return;
            }
            if (curve is Ellipse elli && elli.IsCircle && this.IsRealCylinder)
            {   // tangential intersections will be unprecise in the general case
                if (Precision.IsEqual(Geometry.DistPL(elli.Center, Location, Axis), elli.Radius + this.RadiusX))
                {   // a tangential intersection
                    GeoPoint pa = Geometry.DropPL(elli.Center, Location, Axis);
                    GeoPoint2D[] ip2d = GetLineIntersection(elli.Center, pa - elli.Center);
                    for (int i = 0; i < ip2d.Length; i++)
                    {
                        GeoPoint ip = PointAt(ip2d[i]);
                        if (Precision.IsEqual(ip | elli.Center, elli.Radius) && Precision.IsPointOnPlane(ip,elli.Plane))
                        {
                            uvOnFaces = [ip2d[i]];
                            uOnCurve3Ds = [elli.PositionOf(ip)];
                            ips = [ip];
                            return;
                        }
                    }

                }
            }
            if (curve.GetPlanarState() == PlanarState.Planar)
            {
                Plane pln = curve.GetPlane();
                BoundingBox ext = curve.GetExtent();
                ext.Modify(toUnit); // macht ihn ggf. zu groß, curve.CloneModified(toUnit).GetExtent() geht aber manchmal nicht und dauert zu lange
                IDualSurfaceCurve[] dsc = GetPlaneIntersection(new PlaneSurface(pln), 0.0, Math.PI * 2.0, ext.Zmin, ext.Zmax, 0.0);
                // liefert eine Ellipse oder zwei Linien oder nichts
                List<GeoPoint2D> luvOnSurface = new List<GeoPoint2D>();
                List<double> luOnCurve = new List<double>();
                for (int i = 0; i < dsc.Length; ++i)
                {
                    double[] ip = Curves.Intersect(curve, dsc[i].Curve3D, true);
                    for (int j = 0; j < ip.Length; ++j)
                    {
                        luOnCurve.Add(ip[j]);
                        luvOnSurface.Add(PositionOf(curve.PointAt(ip[j])));
                    }
                }
                uvOnFaces = luvOnSurface.ToArray();
                uOnCurve3Ds = luOnCurve.ToArray();
                ips = new GeoPoint[uvOnFaces.Length];
                for (int i = 0; i < ips.Length; ++i)
                {
                    ips[i] = PointAt(uvOnFaces[i]);
                    SurfaceHelper.AdjustPeriodic(this, uvExtent, ref uvOnFaces[i]);
                }
                return;
            }
            if (curve is BSpline)
            {   // ein projizierter BSpline hat das selbe Parameterverhalten wie der original BSpline
                BSpline2D bsp2d = curve.CloneModified(toUnit).GetProjectedCurve(Plane.XYPlane) as BSpline2D;
                if (bsp2d != null)
                {
                    GeoPoint2DWithParameter[] ips2d = bsp2d.Intersect(new Circle2D(GeoPoint2D.Origin, 1.0));
                    ips = new GeoPoint[ips2d.Length];
                    uvOnFaces = new GeoPoint2D[ips2d.Length];
                    uOnCurve3Ds = new double[ips2d.Length];
                    for (int i = 0; i < ips2d.Length; i++)
                    {
                        uOnCurve3Ds[i] = ips2d[i].par1;
                        ips[i] = curve.PointAt(ips2d[i].par1);
                        uvOnFaces[i] = PositionOf(ips[i]);
                        SurfaceHelper.AdjustPeriodic(this, uvExtent, ref uvOnFaces[i]);
                    }
                    return;
                }
            }
            base.GetCurveIntersectionCandidates(curve, uvExtent, out ips, out uvOnFaces, out uOnCurve3Ds);
        }
        /// <inheritdoc/>
        public override bool MayIntersectSegment(GeoPoint a, GeoPoint b)
        {
            double da = Geometry.DistPL(a, Location, Axis);
            double db = Geometry.DistPL(b, Location, Axis);
            if (da < RadiusX && db < RadiusX) return false; // both inside: no intersection
            if (Math.Sign(da - RadiusX) != Math.Sign(db - RadiusX)) return true; // one inside, one outside: intersection
            double dl = Geometry.DistLL(Location, Axis, a, b - a, out double par1, out double par2);
            if (dl > RadiusX) return false; // both outside and line misses cylinder:no intersection
            return par2 >= 0.0 && par2 <= 1.0; // intersection only if within segment
        }

        /// <inheritdoc/>
        public override bool IsVanishingProjection(Projection p, double umin, double umax, double vmin, double vmax)
        {
            return Precision.SameDirection(toUnit * p.Direction, GeoVector.ZAxis, false);
        }
        /// <inheritdoc/>
        public override ICurve Make3dCurve(ICurve2D curve2d)
        {
            if (curve2d is Curve2DAspect)
            {
                ICurve res = (curve2d as Curve2DAspect).Get3DCurve(this);
                if (res != null) return res;
            }
            if (Curve3dOfProjected(curve2d) is ICurve onThisSurface) return onThisSurface;
            // a 2d line yields a line (v direction), an ellipse (u direction) or a helical curve (slanted)
            // a sine curve with the period 2*pi also yields an ellipse, this is handled below. And there is a special
            // 2d curve, which is the parameter curve of a surface intersected with another surface. When the other
            // surface is a plane, the result is an ellipse, which is already provided by the Curve2DAspect above
            //
            if (curve2d is Line2D)
            {
                Line2D l2d = curve2d as Line2D;
                GeoVector2D dir = l2d.EndPoint - l2d.StartPoint;
                if (Math.Abs(dir.x) < Precision.eps)
                {   // the result is a line on the surface of the cylinder
                    Line res = Line.Construct();
                    res.StartPoint = PointAt(l2d.StartPoint);
                    res.EndPoint = PointAt(l2d.EndPoint);
                    return res;
                }
                else if (Math.Abs(dir.y) < Precision.eps)
                {
                    // circular arc resp. elliptical arc
                    Ellipse res = Ellipse.Construct();
                    res.SetArcPlaneCenterRadius(new Plane(Plane.StandardPlane.XYPlane, l2d.StartPoint.y), new GeoPoint(0.0, 0.0, l2d.StartPoint.y), 1.0);
                    res.StartPoint = new GeoPoint(Math.Cos(l2d.StartPoint.x), Math.Sin(l2d.StartPoint.x), l2d.StartPoint.y);
                    // res.StartPoint = new GeoPoint(Math.Cos(l2d.StartPoint.x), Math.Sin(l2d.StartPoint.x), l2d.StartPoint.y);
                    res.StartParameter = l2d.StartPoint.x;
                    res.SweepParameter = l2d.EndPoint.x - l2d.StartPoint.x;
                    res.Modify(toCylinder);
                    return res;
                }
                else if (IsCircularWithPerpendicularAxis)
                {   // a slanted line yields a helical curve. On the unit cylinder the v coordinate advances by
                    // k = dir.y/dir.x per radian, i.e. the pitch (per full turn) is 2*PI*k. The HelicalCurve
                    // measures its height from the origin of its plane, so that origin has to be the point on the
                    // axis where the height is 0, which is v - k*u at the start point of the line.
                    double k = dir.y / dir.x;
                    Plane pln = new Plane(new GeoPoint(0.0, 0.0, l2d.StartPoint.y - k * l2d.StartPoint.x), GeoVector.XAxis, GeoVector.YAxis);
                    HelicalCurve res = HelicalCurve.Construct();
                    res.SetHelix(pln, 1.0, k * 2.0 * Math.PI, l2d.StartPoint.x, dir.x);
                    res.Modify(toCylinder); // toCylinder is a similarity here, so the helix is preserved
                    return res;
                }
            }
            if (curve2d is SineCurve2D sc)
            {   // A sine curve in the (u,v) system of the cylinder is planar - and hence a 3d ellipse - exactly when v
                // is a pure sine of u with the period 2*pi: v == a*sin(u-phi)+c. With fromUnit mapping the unit sine
                // curve (t, sin(t)) onto (u,v) this means: u must be a linear function of t with the slope +/-1 (a
                // negative slope only reverses the direction) and v must not contain a linear part. Any other sine
                // curve (a different period or a slanted one) is not planar and is left to the base implementation.
                ModOp2D fromUnit = sc.FromUnit;
                if (Math.Abs(Math.Abs(fromUnit[0, 0]) - 1.0) < 1e-8 && Math.Abs(fromUnit[0, 1]) < 1e-8 && Math.Abs(fromUnit[1, 0]) < 1e-8)
                {
                    double sign = Math.Sign(fromUnit[0, 0]); // u == sign*t+phi, i.e. t == sign*(u-phi) and sin(t) == sign*sin(u-phi)
                    double phi = fromUnit[0, 2];
                    double a = sign * fromUnit[1, 1]; // v == a*sin(u-phi)+c
                    double c = fromUnit[1, 2];
                    double ustart = sign * sc.UStart + phi; // the angle u at the startpoint
                    double usweep = sign * sc.UDiff; // the swept angle u
                    // On the unit cylinder the curve is (cos(u), sin(u), a*sin(u-phi)+c). With w == u-phi this is
                    // center + cos(w)*(cos(phi), sin(phi), 0) + sin(w)*(-sin(phi), cos(phi), a), where the two vectors
                    // are perpendicular and the second one is the longer one, i.e. the major axis. An ellipse is
                    // parametrized as center + cos(t)*majorAxis + sin(t)*minorAxis, which requires t == w-pi/2:
                    GeoPoint center = toCylinder * new GeoPoint(0.0, 0.0, c);
                    GeoVector majorAxis = toCylinder * new GeoVector(-Math.Sin(phi), Math.Cos(phi), a);
                    GeoVector minorAxis = toCylinder * new GeoVector(-Math.Cos(phi), -Math.Sin(phi), 0.0);
                    double startParameter = ustart - phi - Math.PI / 2.0;
                    // toCylinder may distort (an elliptical or a sheared cylinder), then the two axes are no more
                    // perpendicular but still conjugate diameters. Rotating the pair by theta makes them perpendicular
                    // again, i.e. yields the principal axes:
                    double theta = 0.5 * Math.Atan2(2.0 * (majorAxis * minorAxis), majorAxis * majorAxis - minorAxis * minorAxis);
                    if (theta != 0.0)
                    {   // cos(t)*ma+sin(t)*mi == cos(t-theta)*(cos(theta)*ma+sin(theta)*mi) + sin(t-theta)*(cos(theta)*mi-sin(theta)*ma)
                        GeoVector ma = Math.Cos(theta) * majorAxis + Math.Sin(theta) * minorAxis;
                        minorAxis = Math.Cos(theta) * minorAxis - Math.Sin(theta) * majorAxis;
                        majorAxis = ma;
                        startParameter -= theta;
                    }
                    if (majorAxis.Length < minorAxis.Length)
                    {   // exchange the axes: cos(t)*ma+sin(t)*mi == cos(t-pi/2)*mi + sin(t-pi/2)*(-ma)
                        GeoVector ma = minorAxis;
                        minorAxis = -majorAxis;
                        majorAxis = ma;
                        startParameter -= Math.PI / 2.0;
                    }
                    Ellipse res = Ellipse.Construct();
                    res.SetEllipseArcCenterAxis(center, majorAxis, minorAxis, startParameter, usweep);
                    return res;
                }
            }
            return base.Make3dCurve(curve2d);
        }
        /// <inheritdoc/>
        public override IDualSurfaceCurve[] GetPlaneIntersection(PlaneSurface pl, double umin, double umax, double vmin, double vmax, double precision)
        {
            // A u-range without end (±double.MaxValue for a surface without domain) is taken as one period: the curves
            // are built from umin to umax, and the positions inside the range are listed one by one.
            Periodic.LimitInterval(ref umin, ref umax, 2 * Math.PI, 0.0);
            // hier könnte man die oben beschriebene 2D Schnittkure erzeugen
            /*
             * Schnitt Ebene Zyliner ist auf dem Zylinsermantel eine Sinuskurve
             * Die Kurve könnte allerdings auch als NURBS darstellbar sein, nur wie?
             * Als Sinuskurve sieht sie so aus: u = t, v = v0 + v1*sin(t+v2), also 3 Unbekannte mit sin(a+b)==sina*cosb+cosa*sinb
             * ergibt sich v = v0 + v1*(sin(t)*cos(v2)+cos(t)*sin(v2))
             * v2 sollte leicht zu bestimmen sein: pi/2 ist die Stelle, wo die Kurve am höchsten ist.
             * Eine Möglichkeit für die Schnittbestimmung wäre die methode mit den Dreieckshüllen vom NURBS
             * zu verallgemeinern. Die Wendepunkte sind hier ja bekannt.
             * Beim Schnitt Ebene/Kegel ist es wohl kein Sinus mehr, die Wendepunkte könnten aber trotzdem bestimmbar sein.
             * Und beim Torus???
             * 
             * Zunächst mal NURBS 2d (und 3d) aus Punkten (und Tangenten) bestimmbar machen. Damit kann man grob rechnen...
             */
            // umin, umax, vmin, vmax sind die Grenzen des Cylinders, nicht der Ebene!
            Plane pln = new Plane(toUnit * pl.Location, toUnit * pl.DirectionX, toUnit * pl.DirectionY);
            if (Precision.IsPerpendicular(pln.Normal, GeoVector.ZAxis, true))
            {
                // parallel zur ZAchse
                // return base.GetPlaneIntersection(pl, umin, umax, vmin, vmax);
                // die Ebene pl erscheint in der XY-Ebene als Linie
                GeoVector dir = pln.Normal ^ GeoVector.ZAxis; // Richtung der Linie in der XY Ebene
                GeoVector2D ldir = new GeoVector2D(dir.x, dir.y);
                GeoPoint2D lstart = new GeoPoint2D(pln.Location.x, pln.Location.y); // Startpunkt der Linie in der XY Ebene
                GeoPoint2D[] ip = Geometry.IntersectLC(lstart, ldir, GeoPoint2D.Origin, 1.0);
                List<IDualSurfaceCurve> res = new List<IDualSurfaceCurve>();
                for (int i = 0; i < ip.Length; ++i)
                {
                    Line l3d = Line.Construct();
                    l3d.StartPoint = toCylinder * (new GeoPoint(ip[i].x, ip[i].y, 0.0) + vmin * GeoVector.ZAxis);
                    l3d.EndPoint = toCylinder * (new GeoPoint(ip[i].x, ip[i].y, 0.0) + vmax * GeoVector.ZAxis);
                    double u = Math.Atan2(ip[i].y, ip[i].x);
                    Line2D cl2d = new Line2D(new GeoPoint2D(u, vmin), new GeoPoint2D(u, vmax));
                    SurfaceHelper.AdjustPeriodic(this, new BoundingRect(umin, vmin, umax, vmax), cl2d);
                    Line2D pl2d = new Line2D(pl.PositionOf(l3d.StartPoint), pl.PositionOf(l3d.EndPoint));
                    DualSurfaceCurve dsc = new DualSurfaceCurve(l3d, this, cl2d, pl, pl2d);
                    res.Add(dsc);
                }
                return res.ToArray();
            }
            else
            {
                // pln ist ja die (schräge) Ebene im Einheitssystem des Zylinders
                GeoPoint cnt = pln.Intersect(GeoPoint.Origin, GeoVector.ZAxis);
                // die Hauptachse der entstehenden Ellipse ist die Projektion der ZAchse auf die Ebene
                Ellipse elli = Ellipse.Construct();
                if (Precision.SameDirection(pln.Normal, GeoVector.ZAxis, true))
                {   // waagrechte Ebene gibt ein Kreis
                    elli.SetEllipseArcCenterAxis(toCylinder * cnt, XAxis, YAxis, umin, umax - umin);
                }
                else
                {
                    GeoPoint2D center;
                    GeoVector2D majdir, mindir;
                    Geometry.IntersectCylinderPlane(pln, out center, out majdir, out mindir);
                    //GeoPoint majaxpnt = pln.Intersect(GeoPoint.Origin + GeoVector.XAxis, GeoVector.ZAxis);
                    //GeoPoint minaxpnt = pln.Intersect(GeoPoint.Origin + GeoVector.YAxis, GeoVector.ZAxis);
                    GeoPoint startPoint = pln.Intersect(new GeoPoint(Math.Cos(umin), Math.Sin(umin)), GeoVector.ZAxis);
                    GeoPoint endPoint = pln.Intersect(new GeoPoint(Math.Cos(umax), Math.Sin(umax)), GeoVector.ZAxis);
                    cnt = toCylinder * pln.ToGlobal(center);
                    GeoVector majax = toCylinder * pln.ToGlobal(majdir);
                    GeoVector minax = toCylinder * pln.ToGlobal(mindir);
                    elli.SetEllipseArcCenterAxis(cnt, majax, minax, 0, 2 * Math.PI); // damit es ein Bogen ist
                    if (umin != 0.0 || umax != Math.PI * 2)
                    {   // ansonsten Vollkreis/-Ellipse
                        elli.StartPoint = toCylinder * startPoint;
                        double a = elli.ParameterOf(toCylinder * endPoint);
                        SweepAngle sw = new SweepAngle(elli.StartParameter, a, elli.SweepParameter > 0);
                        elli.SweepParameter = sw;
                        // statt: elli.EndPoint = toCylinder * endPoint;, das geht nicht bei Vollellipsen
                    }
                }

                //elli.SweepParameter = Math.PI * 2.0; // das folgende setzt sweepparameter nicht, deshalb hier
                //elli.SetEllipseCenterAxis(toCylinder * cnt, toCylinder * majax, toCylinder * minax);
                // Ellipse2D elli2d = Geometry.Ellipse2P2T(p1OnPl, p2OnPl, p2OnPl - centerOnPl, p1OnPl - centerOnPl);
                ICurve2D elli2d = pl.GetProjectedCurve(elli, 0.0); // das kann ein EllipsenBogen oder ein Kreisbogen sein
                                                                   // ICurve2D c2dpl = elli2d.Trim(0.0, 1.0); // damit wird sie zum Bogen
                ICurve2D c2d; // the 2d curve on the cylinder
                if (Precision.SameDirection(pln.Normal, GeoVector.ZAxis, true))
                {
                    GeoPoint2D p = PositionOf(elli.Center + elli.MajorAxis);
                    c2d = new Line2D(new GeoPoint2D(umin, p.y), new GeoPoint2D(umax, p.y));
                }
                else
                {
                    //int n = Math.Max(3, (int)((umax - umin) / (Math.PI * 2) * 500));
                    //double u1 = PositionOf(elli.Center + elli.MajorAxis).x;
                    //double u2 = PositionOf(elli.Center - elli.MajorAxis).x;
                    //double u3 = PositionOf(elli.Center + elli.MinorAxis).x;
                    //double u4 = PositionOf(elli.Center - elli.MinorAxis).x;
                    //while (u1 < umin) u1 += Math.PI;
                    //while (u1 > umax) u1 -= Math.PI;
                    //while (u2 < umin) u2 += Math.PI;
                    //while (u2 > umax) u2 -= Math.PI;
                    //while (u3 < umin) u3 += Math.PI;
                    //while (u3 > umax) u3 -= Math.PI;
                    //while (u4 < umin) u4 += Math.PI;
                    //while (u4 > umax) u4 -= Math.PI;
                    //List<double> uvals = new List<double>(n + 4);
                    //double du = (umax - umin) / (n - 1);
                    //for (int i = 0; i < n; i++)
                    //{
                    //    uvals.Add(umin + i * du);
                    //}
                    //if (u1 > umin && u1 < umax) uvals.Add(u1);
                    //if (u2 > umin && u2 < umax) uvals.Add(u2);
                    //if (u3 > umin && u3 < umax) uvals.Add(u3);
                    //if (u4 > umin && u4 < umax) uvals.Add(u4);
                    //uvals.Sort();
                    //for (int i = 1; i < uvals.Count; i++)
                    //{
                    //    if (uvals[i] - uvals[i - 1] < 1e-3)
                    //    {
                    //        uvals.RemoveAt(i);
                    //        --i;
                    //    }
                    //}
                    //if (uvals.Count > 2)

                    //GeoPoint2D[] pnts = new GeoPoint2D[uvals.Count];
                    //for (int i = 0; i < pnts.Length; ++i)
                    //{
                    //    pnts[i].x = uvals[i];
                    //    GeoPoint b = new GeoPoint(Math.Cos(pnts[i].x), Math.Sin(pnts[i].x), 0.0);
                    //    GeoPoint z = pln.Intersect(b, GeoVector.ZAxis);
                    //    pnts[i].y = z.z;
                    //}
                    //c2d = new BSpline2D(pnts, 3, false);

                    GeoPoint2D ps0 = PositionOf(elli.Center + elli.MajorAxis);
                    GeoPoint2D ps1 = PositionOf(elli.Center - elli.MajorAxis);
                    ps1.x = ps0.x + Math.PI;
                    GeoPoint2D ps2 = new GeoPoint2D(ps1.x + Math.PI / 2, (ps0.y + ps1.y) / 2);
                    GeoPoint2D pu0 = new GeoPoint2D(Math.PI / 2, 1);
                    GeoPoint2D pu1 = new GeoPoint2D(3 * Math.PI / 2, -1);
                    GeoPoint2D pu2 = new GeoPoint2D(2 * Math.PI, 0);
                    ModOp2D fromUnit = ModOp2D.Fit(new GeoPoint2D[] { pu0, pu1, pu2 }, new GeoPoint2D[] { ps0, ps1, ps2 }, true);
                    ModOp2D toUnit = fromUnit.GetInverse();
                    double ustart = (toUnit * new GeoPoint2D(umin, 0)).x;
                    double uend = (toUnit * new GeoPoint2D(umax, 0)).x;
                    if (uend < ustart) uend += Math.PI * 2;
                    // ustart + 0 * udiff == umin -> ustart = umin
                    // umin + 1 * udiff = umax -> 
                    SineCurve2D sc2d = new SineCurve2D(ustart, uend - ustart, fromUnit);
                    c2d = sc2d;
                }
                if (c2d != null)
                {
                    SurfaceHelper.AdjustPeriodic(this, new BoundingRect(umin, vmin, umax, vmax), c2d);
                    DualSurfaceCurve dsc = new DualSurfaceCurve(elli, this, c2d, pl, elli2d);
                    return new IDualSurfaceCurve[] { dsc };
                }
                else return new IDualSurfaceCurve[0];
            }
            // return base.GetPlaneIntersection(pl, umin, umax, vmin, vmax, precision);
        }
        ICurve2D[] ISurfacePlaneIntersection.GetPlaneIntersection(Plane plane, double umin, double umax, double vmin, double vmax)
        {
            Plane pln = new Plane(toUnit * plane.Location, toUnit * plane.DirectionX, toUnit * plane.DirectionY);
            if (Precision.IsPerpendicular(pln.Normal, GeoVector.ZAxis, true))
            {
                // parallel zur ZAchse
                // return base.GetPlaneIntersection(pl, umin, umax, vmin, vmax);
                // die Ebene pl erscheint in der XY-Ebene als Linie
                GeoVector dir = pln.Normal ^ GeoVector.ZAxis; // Richtung der Linie in der XY Ebene
                GeoVector2D ldir = new GeoVector2D(dir.x, dir.y);
                GeoPoint2D lstart = new GeoPoint2D(pln.Location.x, pln.Location.y); // Startpunkt der Linie in der XY Ebene
                GeoPoint2D[] ip = Geometry.IntersectLC(lstart, ldir, GeoPoint2D.Origin, 1.0);
                List<ICurve2D> res = new List<ICurve2D>();
                for (int i = 0; i < ip.Length; ++i)
                {
                    GeoPoint sp = toCylinder * (new GeoPoint(ip[i].x, ip[i].y, 0.0) + vmin * GeoVector.ZAxis);
                    GeoPoint ep = toCylinder * (new GeoPoint(ip[i].x, ip[i].y, 0.0) + vmax * GeoVector.ZAxis);
                    Line2D pl2d = new Line2D(plane.Project(sp), plane.Project(ep));
                    res.Add(pl2d);
                }
                return res.ToArray();
            }
            else
            {
                GeoPoint cnt = pln.Intersect(GeoPoint.Origin, GeoVector.ZAxis);
                // die Hauptachse der entstehenden Ellipse ist die Projektion der ZAchse auf die Ebene
                GeoVector majax, minax;
                if (Precision.SameDirection(pln.Normal, GeoVector.ZAxis, true))
                {   // waagrechte Ebene gibt ein Kreis
                    majax = GeoVector.XAxis;
                    minax = GeoVector.YAxis;
                }
                else
                {
                    majax = pln.ToGlobal(pln.Project(GeoVector.ZAxis));
                    minax = majax ^ GeoVector.ZAxis;
                    double f = Math.Sqrt(majax.x * majax.x + majax.y * majax.y);
                    // die Länge der Projektion muss 1 sein
                    majax = (1.0 / f) * majax;
                    minax.Norm();
                }

                GeoPoint center = toCylinder * cnt;
                GeoVector majoraxis = toCylinder * majax;
                GeoVector minoraxis = toCylinder * minax;
                GeoPoint2D centerOnPl = plane.Project(center);
                GeoPoint2D p1OnPl = plane.Project(center + majoraxis);
                GeoPoint2D p2OnPl = plane.Project(center + minoraxis);
                Ellipse2D elli2d = Geometry.Ellipse2P2T(p1OnPl, p2OnPl, p2OnPl - centerOnPl, p1OnPl - centerOnPl);
                ICurve2D c2dpl = elli2d.Trim(0.0, 1.0); // damit wird sie zum Bogen
                return new ICurve2D[] { c2dpl };
            }
        }
        /// <summary>
        /// The intersection of two cylinders of the same radius, whose axes intersect: four half ellipses from one of the two points,
        /// where the cylinders touch each other, to the other one. These two points are added to <paramref name="seeds"/>, because the
        /// curves meet there. Radii, which differ by less than <paramref name="precision"/>, are taken as the same, so the ellipses lie
        /// within the precision of both cylinders: the exact intersection curves of cylinders of almost the same radius turn too sharply
        /// close to these points to be approximated (issue #458). Returns null, when the cylinders are not such a pair.
        /// </summary>
        internal IDualSurfaceCurve[] CrossingWithSameRadius(BoundingRect thisBounds, CylindricalSurface cyl2, BoundingRect otherBounds, List<GeoPoint> seeds, double precision)
        {
            if (!cyl2.IsRealCylinder || !this.IsRealCylinder || Math.Abs(XAxis.Length - cyl2.XAxis.Length) >= Math.Max(precision, Precision.eps)) return null;
            if (Precision.SameDirection(Axis, cyl2.Axis, false)) return null;
            double par1, par2;
            if (Geometry.DistLL(Location, ZAxis, cyl2.Location, cyl2.ZAxis, out par1, out par2) >= Precision.eps) return null;
            // Sonderfall: zwei Zylinder mit gleichem Durchmesser schneiden sich mit ihren Achsen, dann ist das Ergebnis eine Ellipse
            GeoPoint ip = Location + par1 * ZAxis;
            ip = cyl2.Location + par2 * cyl2.ZAxis;
            GeoVector perp = RadiusX * (ZAxis ^ cyl2.ZAxis).Normalized;
            GeoPoint top = ip + perp;
            GeoPoint bottom = ip - perp;
            Plane pln = new Plane(ip, ZAxis, cyl2.ZAxis); // die Ebene der beiden Achsen
            GeoVector2D perp1 = pln.Project(RadiusX * (ZAxis ^ perp).Normalized); // senkrecht zur 1. Achse in der gemeinsamen Ebene
            GeoVector2D perp2 = pln.Project(cyl2.RadiusX * (cyl2.ZAxis ^ perp).Normalized); // senkrecht zur 2. Achse in der gemeinsamen Ebene
            GeoVector2D ax1 = pln.Project(ZAxis);
            GeoVector2D ax2 = pln.Project(cyl2.ZAxis); // die Zylinderachsen in der gemeinsamen Ebene
                                                       // der Nullpunkt der Ebene ist ja der Schnittpunkt der Zylinderachsen
            GeoPoint2D[] ip2d = new CADability.GeoPoint2D[4]; // die 4 Schnittpunkte
            bool ok = Geometry.IntersectLL(GeoPoint2D.Origin + perp1, ax1, GeoPoint2D.Origin + perp2, ax2, out ip2d[0]) &&
                Geometry.IntersectLL(GeoPoint2D.Origin - perp1, ax1, GeoPoint2D.Origin + perp2, ax2, out ip2d[1]) &&
                Geometry.IntersectLL(GeoPoint2D.Origin + perp1, ax1, GeoPoint2D.Origin - perp2, ax2, out ip2d[2]) &&
                Geometry.IntersectLL(GeoPoint2D.Origin - perp1, ax1, GeoPoint2D.Origin - perp2, ax2, out ip2d[3]);
            if (ok) // das muss immer der Fall sein
            {   // es gibt 4 halb-Ellipsen (oder 2 ganze Ellipsen, die sich aber schneiden, und das ist hier nicht erwünscht)
                // die gehen alle von "oben", wo sich die beiden Zylinder tangential schneiden, nach "unten", dem gegenüberliegenden Berührpunkt
                // über den Außenpunkt in der gemeinsamen Ebene
                List<IDualSurfaceCurve> lres = new List<IDualSurfaceCurve>();
                for (int i = 0; i < 4; i++)
                {
                    GeoPoint maxpnt = pln.ToGlobal(ip2d[i]); // Schnittpunkt der beiden Zylinder mit der Ebene durch beide Achsen
                    Ellipse elli = Ellipse.Construct();
                    elli.SetEllipseArcCenterAxis(ip, maxpnt - ip, top - ip, Math.PI * 2.0 - Math.PI / 2.0, Math.PI);
                    if (i == 0)
                    {   // these two points are the points where the two ellipses intersect. We return 4 ellipse arcs
                        // the boolean operation needs these two points as additional vertices, add them if they don't exist
                        if (seeds == null) seeds = new List<GeoPoint>();
                        bool foundsp = false, foundep = false;
                        for (int j = 0; j < seeds.Count; j++)
                        {
                            foundsp |= Precision.IsEqual(seeds[j], elli.StartPoint);
                            foundep |= Precision.IsEqual(seeds[j], elli.EndPoint);
                        }
                        if (!foundsp) seeds.Add(elli.StartPoint);
                        if (!foundep) seeds.Add(elli.EndPoint);
                    }
                    ICurve2D sc1 = this.GetProjectedCurve(elli, 0.0);
                    SurfaceHelper.AdjustPeriodic(this, thisBounds, sc1);
                    BoundingRect common = BoundingRect.Common(sc1.GetExtent(), thisBounds);
                    if (common.Width * common.Height > Precision.eps)
                    {
                        ICurve2D sc2 = cyl2.GetProjectedCurve(elli, 0.0);
                        SurfaceHelper.AdjustPeriodic(cyl2, otherBounds, sc2);
                        common = BoundingRect.Common(sc2.GetExtent(), otherBounds);
                        if (common.Width * common.Height > Precision.eps)
                        {
                            lres.Add(new DualSurfaceCurve(elli, this, sc1, cyl2, sc2));
                        }
                    }
                }
                return lres.ToArray();
            }
            return null;
        }
        /// <inheritdoc/>
        public override IDualSurfaceCurve[] GetDualSurfaceCurves(BoundingRect thisBounds, ISurface other, BoundingRect otherBounds, List<GeoPoint> seeds, List<Tuple<double, double, double, double>> extremePositions)
        {
            // Two surfaces which are rotationally symmetric about the same axis intersect in circles, and those
            // are found in one meridian section. This covers cylinder, cone, torus, surfaces of revolution and a
            // sphere centered on the axis in one place; it returns null when there is no common axis.
            if (other is SphericalSurface commonAxisSphere && commonAxisSphere.IsRealSphere && Surfaces.GetCommonAxis(this, other, out Axis _))
            {   // a sphere whose center is on the axis: the sphere splits the circles at its seam, its bounds and the seeds
                // (SphericalSurface.CircleIntersection). The full circles of IntersectOnCommonAxis were split later at the
                // seeds only, and a part crossing the seam got the 2d curve of the other part (master).
                IDualSurfaceCurve[] fromSphere = other.GetDualSurfaceCurves(otherBounds, this, thisBounds, seeds, null);
                for (int i = 0; i < fromSphere.Length; i++) fromSphere[i].SwapSurfaces();
                return fromSphere;
            }
            IDualSurfaceCurve[] onCommonAxis = Surfaces.IntersectOnCommonAxis(this, thisBounds, other, otherBounds);
            if (onCommonAxis != null) return onCommonAxis;
            if (seeds == null && extremePositions != null)
            {
                if (extremePositions.Count > 0)
                {
                    ICurve crv = null;
                    if (!double.IsNaN(extremePositions[0].Item1)) crv = FixedU(extremePositions[0].Item1, thisBounds.Bottom, thisBounds.Top);
                    else crv = FixedV(extremePositions[0].Item2, thisBounds.Left, thisBounds.Right);
                    if (crv != null)
                    {
                        other.Intersect(crv, otherBounds, out GeoPoint[] ips, out GeoPoint2D[] uvOnFaces, out double[] uOnCurve3Ds);
                        if (ips.Length > 1)
                        {
                            seeds = new List<GeoPoint>(ips);
                        }
                        else
                        {
                            return new IDualSurfaceCurve[0];
                        }
                    }
                }
            }
            if (other is SphericalSurface sphere && sphere.IsRealSphere && Surfaces.GetCommonAxis(this, other, out Axis _))
            {   // a sphere whose center is on the axis: the sphere intersects them in exact circles (the code below splits the
                // bounds into parts and returned every circle on every face of the sphere)
                IDualSurfaceCurve[] fromSphere = other.GetDualSurfaceCurves(otherBounds, this, thisBounds, seeds, null);
                for (int i = 0; i < fromSphere.Length; i++) fromSphere[i].SwapSurfaces();
                return fromSphere;
            }
            if (other is PlaneSurface)
            {
                return GetPlaneIntersection(other as PlaneSurface, thisBounds.Left, thisBounds.Right, thisBounds.Bottom, thisBounds.Top, Precision.eps);
            }
            else if (other is CylindricalSurface)
            {
                // Sonderfall: parallele Zylinder: zwei Linien
                CylindricalSurface cyl2 = other as CylindricalSurface;
                if (Precision.SameDirection(Axis, cyl2.Axis, false))
                {
                    GeoPoint cnt2 = toUnit * cyl2.Location;
                    GeoVector dirx2 = toUnit * cyl2.XAxis;
                    GeoVector diry2 = toUnit * cyl2.YAxis;
                    GeoPoint2D[] ips = Geometry.IntersectCC(GeoPoint2D.Origin, 1.0, cnt2.To2D(), dirx2.Length);
                    List<IDualSurfaceCurve> res = new List<CADability.IDualSurfaceCurve>();
                    if (ips.Length == 2)
                    {
                        int n = ips.Length;
                        if (ips[0] == ips[1]) n = 1;
                        for (int i = 0; i < n; i++)
                        {
                            double u = new Angle(ips[i].x, ips[i].y).Radian;
                            SurfaceHelper.AdjustUPeriodic(this, thisBounds, ref u);
                            if (u >= thisBounds.Left - 1e-10 && u <= thisBounds.Right + 1e-10)
                            {
                                Line2D l1 = new Line2D(new GeoPoint2D(u, thisBounds.Bottom), new GeoPoint2D(u, thisBounds.Top));
                                Line l = Line.TwoPoints(PointAt(l1.StartPoint), PointAt(l1.EndPoint));
                                Line2D l2 = new Curve2D.Line2D(cyl2.PositionOf(l.StartPoint), cyl2.PositionOf(l.EndPoint));
                                res.Add(new DualSurfaceCurve(l, this, l1, other, l2));
                            }
                        }
                    }
                    return res.ToArray();
                }
                else
                {
                    IDualSurfaceCurve[] ellipses = CrossingWithSameRadius(thisBounds, cyl2, otherBounds, seeds, Precision.eps);
                    if (ellipses != null) return ellipses;
                }
                // two cylinders intersect: 
                // There are two interseciont curves when the distance between the axis is less than the difference of the radii
                // There is one intersection curve when the distance between the axis is greater than the difference of the radii and smaller than the sum of the radii
                // There is a special case when the distance between the axis is equal to the difference of the radii, there is a singular point where two intersection curves meet
                double par11, par22;
                if (cyl2.IsRealCylinder && this.IsRealCylinder && Math.Abs(Geometry.DistLL(Location, ZAxis, cyl2.Location, cyl2.ZAxis, out par11, out par22) - Math.Abs(this.RadiusX - cyl2.RadiusX)) < Precision.eps)
                {   // the two cylinders have a touching point
                    GeoPoint p1 = Location + par11 * ZAxis;
                    GeoPoint p2 = cyl2.Location + par22 * cyl2.ZAxis;
                    GeoPoint2D[] uv1 = this.GetLineIntersection(p1, p2 - p1);
                    GeoPoint2D[] uv2 = cyl2.GetLineIntersection(p1, p2 - p1);
                    GeoPoint touchingpoint = GeoPoint.Invalid;
                    for (int i = 0; i < uv1.Length; i++)
                    {
                        SurfaceHelper.AdjustPeriodic(this, thisBounds, ref uv1[i]);
                        if (thisBounds.ContainsEps(uv1[i], Precision.eps))
                        {
                            for (int j = 0; j < uv2.Length; j++)
                            {
                                SurfaceHelper.AdjustPeriodic(cyl2, otherBounds, ref uv2[j]);
                                if (otherBounds.ContainsEps(uv2[j], Precision.eps))
                                {
                                    p1 = PointAt(uv1[i]);
                                    p2 = cyl2.PointAt(uv2[j]);
                                    if (Precision.IsEqual(p1, p2))
                                    {
                                        // this should be a seed point
                                        touchingpoint = new GeoPoint(p1, p2);
                                    }
                                }
                            }
                        }
                    }
                    if (touchingpoint.IsValid)
                    {
                        // make many curves, from each seed to the touching point
                        List<IDualSurfaceCurve> res = new List<IDualSurfaceCurve>();
                        for (int i = 0; i < seeds.Count; i++)
                        {   // look for an appropriate middle point between this seed and touching point
                            if (Precision.IsEqual(seeds[i], touchingpoint)) continue; // the touchingpoint was already in the seeds
                            Plane pln = new Plane(new GeoPoint(seeds[i], touchingpoint), seeds[i] - touchingpoint);
                            PlaneSurface pls = new PlaneSurface(pln);
                            IDualSurfaceCurve[] tisc = this.GetPlaneIntersection(pls, thisBounds.Left, thisBounds.Right, thisBounds.Bottom, thisBounds.Top, 0.0);
                            IDualSurfaceCurve[] oisc = other.GetPlaneIntersection(pls, otherBounds.Left, otherBounds.Right, otherBounds.Bottom, otherBounds.Top, 0.0);
                            GeoPoint innerPoint = GeoPoint.Invalid;
                            double mindist = double.MaxValue;
                            for (int j = 0; j < tisc.Length; j++)
                            {
                                for (int k = 0; k < oisc.Length; k++)
                                {
                                    ICurve2D ct;
                                    if (tisc[j].Surface1 is PlaneSurface) ct = tisc[j].Curve2D1;
                                    else ct = tisc[j].Curve2D2;
                                    ICurve2D co;
                                    if (oisc[k].Surface1 is PlaneSurface) co = oisc[k].Curve2D1;
                                    else co = oisc[k].Curve2D2;
                                    GeoPoint2DWithParameter[] ip2d = co.Intersect(ct);
                                    for (int l = 0; l < ip2d.Length; l++)
                                    {
                                        GeoPoint ip = pls.PointAt(ip2d[l].p);
                                        if (thisBounds.ContainsPeriodic(this.PositionOf(ip), Math.PI * 2.0, 0.0) && otherBounds.ContainsPeriodic(other.PositionOf(ip), Math.PI * 2.0, 0.0))
                                        {
                                            double d = Geometry.DistPL(ip, seeds[i], touchingpoint);
                                            if (d < mindist)
                                            {
                                                mindist = d;
                                                innerPoint = ip;
                                            }
                                        }
                                    }
                                }
                            }
                            if (innerPoint.IsValid && !Precision.IsEqual(seeds[i], innerPoint) && !Precision.IsEqual(innerPoint, touchingpoint))
                            {
                                res.Add(new InterpolatedDualSurfaceCurve(this, thisBounds, other, otherBounds, new GeoPoint[] { seeds[i], innerPoint, touchingpoint }));
                            }
                        }
                        seeds.Add(touchingpoint);
                        return res.ToArray();
                    }
                    else return base.GetDualSurfaceCurves(thisBounds, other, otherBounds, seeds, extremePositions);
                }
                else
                    if (cyl2.IsRealCylinder && this.IsRealCylinder && Geometry.DistLL(Location, ZAxis, cyl2.Location, cyl2.ZAxis, out par11, out par22) < Math.Abs(this.RadiusX - cyl2.RadiusX) + Precision.eps && seeds.Count == 2)
                    {   // the smaller of this two cylinders completely penetrates the wider cylinder
                        // so we have two intersection curves (entering and leaving) But since we only handle seeds.count==2, we are only looking for a single curve
                        CylindricalSurface cyl1 = this;
                        BoundingRect bounds1;
                        if (cyl2.RadiusX < cyl1.RadiusX)
                        {
                            cyl1 = cyl2;
                            cyl2 = this;
                            bounds1 = otherBounds;
                        }
                        else
                        {
                            bounds1 = thisBounds;
                        }
                        // cyl1 is the smaller one
                        GeoPoint2D uv0 = cyl1.PositionOf(seeds[0]);
                        SurfaceHelper.AdjustPeriodic(cyl1, bounds1, ref uv0);
                        GeoPoint2D uv1 = cyl1.PositionOf(seeds[1]);
                        SurfaceHelper.AdjustPeriodic(cyl1, bounds1, ref uv1);
                        bool reversedSeeds = false;
                        if (uv0.x > uv1.x)
                        {
                            (uv0, uv1) = (uv1, uv0);
                            reversedSeeds = true;
                            seeds.Reverse();
                        }
                        GeoPoint2D[] ips0 = cyl2.GetLineIntersection(cyl1.PointAt(new GeoPoint2D(uv0.x, bounds1.Bottom)), cyl1.Axis);
                        // we expect 2 intersection points. Which is closer to seeds[0]?
                        if (ips0.Length == 2)
                            {
                            bool firstip = false;
                            GeoPoint ip0 = cyl2.PointAt(ips0[0]);
                            GeoPoint ip1 = cyl2.PointAt(ips0[1]);
                            if ((ip0 | seeds[0]) < (ip1 | seeds[0])) firstip = cyl1.PositionOf(ip0).y < cyl1.PositionOf(ip1).y;
                            else firstip = cyl1.PositionOf(ip1).y < cyl1.PositionOf(ip0).y;
                            double ustep = (uv1.x - uv0.x) / 9;
                            List<GeoPoint> pnts = [seeds[0]];
                            for (int i = 1; i < 9; i++)
                            {
                                ips0 = cyl2.GetLineIntersection(cyl1.PointAt(new GeoPoint2D(uv0.x + i * ustep, bounds1.Bottom)), cyl1.Axis);
                                if (ips0.Length == 2)
                                {
                                    ip0 = cyl2.PointAt(ips0[0]);
                                    ip1 = cyl2.PointAt(ips0[1]);
                                    if ((cyl1.PositionOf(ip0).y < cyl1.PositionOf(ip1).y) == firstip) pnts.Add(ip0);
                                    else pnts.Add(ip1);
                            }
                        }
                            pnts.Add(seeds[1]);
                            if (reversedSeeds)
                        {
                                pnts.Reverse();
                                seeds.Reverse(); // undo the above
                                }
                        return new IDualSurfaceCurve[] {
                                new InterpolatedDualSurfaceCurve(this, thisBounds, other, otherBounds, pnts.ToArray()) };

                        }
                        //GeoVector nrm = (cyl1.Axis ^ cyl2.Axis).Normalized;
                        //GeoPoint2D upos1 = cyl1.PositionOf(cyl1.Location + cyl1.XAxis.Length * nrm);
                        //GeoPoint2D upos2 = cyl2.PositionOf(cyl2.Location + cyl2.XAxis.Length * nrm);
                        //int n = Math.Max(2, (int)((bounds1.Right - bounds1.Left) / Math.PI * 4.0));
                        //double step = (bounds1.Right - bounds1.Left) / n;
                        //double uAtExtreme = upos1.x;
                        //while (uAtExtreme < bounds1.Left) uAtExtreme += Math.PI; // yes PI, both sides are extreme values
                        //while (uAtExtreme > bounds1.Right) uAtExtreme -= Math.PI;
                        //List<GeoPoint> pnts1 = new List<GeoPoint>();
                        //List<GeoPoint> pnts2 = new List<GeoPoint>();
                        //List<double> usteps = new List<double>(n + 2);
                        //for (int i = 0; i <= n; i++) usteps.Add(bounds1.Left + i * step);
                        //for (int i = 1; i < usteps.Count; i++)
                        //{
                        //    if (uAtExtreme > usteps[i - 1] + 0.01 && uAtExtreme < usteps[i] - 0.01)
                        //    {
                        //        usteps.Insert(i, uAtExtreme);
                        //        break;
                        //    }
                        //}
                        //for (int i = 0; i < usteps.Count; i++)
                        //{
                        //    double u = usteps[i];
                        //    GeoPoint loc = cyl1.PointAt(new GeoPoint2D(u, bounds1.Bottom));
                        //    GeoPoint2D[] ips = cyl2.GetLineIntersection(loc, cyl1.Axis);
                        //    if (ips.Length == 2)
                        //    {
                        //        GeoPoint p0 = cyl2.PointAt(ips[0]);
                        //        GeoPoint p1 = cyl2.PointAt(ips[1]);
                        //        // The two intersection point belong to different curves. 
                        //        // We must consider the y component of cyl1, not of cyl2, to sort them into the correct points list.
                        //        if (cyl1.PositionOf(p0).y < cyl1.PositionOf(p1).y)
                        //        {
                        //            pnts1.Add(p0);
                        //            pnts2.Add(p1);
                        //        }
                        //        else
                        //        {
                        //            pnts1.Add(p1);
                        //            pnts2.Add(p0);
                        //        }
                        //    }
                        //    else if (ips.Length == 1)
                        //    {
                        //        pnts1.Add(cyl2.PointAt(ips[0]));
                        //        pnts2.Add(cyl2.PointAt(ips[0]));
                        //    }
                        //}
                        //// the result is not good, we need more points or extra points at the extreme position
                        //return new IDualSurfaceCurve[] {
                        //new InterpolatedDualSurfaceCurve(this, thisBounds, other, otherBounds, pnts2.ToArray()),
                        //new InterpolatedDualSurfaceCurve(this, thisBounds, other, otherBounds, pnts1.ToArray()) };
                    }
                    else if (cyl2.IsRealCylinder && this.IsRealCylinder && Geometry.DistLL(Location, ZAxis, cyl2.Location, cyl2.ZAxis, out par11, out par22) < Math.Abs(this.RadiusX + cyl2.RadiusX))
                    {
                        // the two cylinders have a single closed intersection curve
                        // the following computes too few points, when the cylinder axis are not perpendicular
                        // it would be easy to find more points, but difficult to bring them into the right order.
                        // the base implementation does a good job, so no need to do something here.
#if DEBUG
                        Face dbgc1 = Face.MakeFace(this, thisBounds);
                        Face dbgc2 = Face.MakeFace(cyl2, otherBounds);
                        DebuggerContainer dccyl = new DebuggerContainer();
                        dccyl.Add(dbgc1);
                        dccyl.Add(dbgc2);

                        for (int i = 0; i < seeds.Count; i++) dccyl.Add(seeds[i], System.Drawing.Color.Red, i);
#endif
                        for (int i = 0; i < seeds.Count; i++)
                        {
                            GeoPoint2D pc1 = this.PerpendicularFoot(seeds[i]).MinBy(p2d => this.PointAt(p2d) | seeds[i]);
                            GeoPoint2D pc2 = cyl2.PerpendicularFoot(seeds[i]).MinBy(p2d => cyl2.PointAt(p2d) | seeds[i]);
                            seeds[i] = new GeoPoint(this.PointAt(pc1), cyl2.PointAt(pc2));
                        }
                        //GeoPoint m = new GeoPoint(Location + par11 * ZAxis, cyl2.Location + par22 * cyl2.ZAxis); // middle point between the two cylinders
                        //GeoPoint c = toUnit * (Location + par11 * ZAxis);
                        //double v1 = c.z;
                        //c = cyl2.toUnit * (cyl2.Location + par22 * cyl2.ZAxis);
                        //double v2 = c.z;
                        //ICurve e1 = FixedV(v1, 0.0, Math.PI * 2.0);
                        //ICurve e2 = cyl2.FixedV(v2, 0.0, Math.PI * 2.0);
                        //this.Intersect(e2, BoundingRect.InfiniteBoundingRect, out GeoPoint[] ips1, out GeoPoint2D[] uv1, out double[] u1);
                        //cyl2.Intersect(e1, BoundingRect.InfiniteBoundingRect, out GeoPoint[] ips2, out GeoPoint2D[] uv2, out double[] u2);
                        //if (ips1.Length == 2 && ips2.Length == 2)
                        //{
                        //    GeoPoint[] pnts = new GeoPoint[5];
                        //    pnts[0] = pnts[4] = ips1[0];
                        //    pnts[1] = ips2[0];
                        //    pnts[2] = ips1[1];
                        //    pnts[3] = ips2[1];
                        //    // doesn't work with Difference1.cdb
                        //    // return new IDualSurfaceCurve[] { new InterpolatedDualSurfaceCurve(this, thisBounds, other, otherBounds, pnts) };
                        //}
                    }

            }
            else if (other is SphericalSurface)
            {
                if (Geometry.DistPL((other as SphericalSurface).Location, Location, ZAxis) < Precision.eps)
                {   // cylinder/sphere intersection, where the cylinder axis passes through the sphere's center
                    // unfortunately (design error) the matrix toUnit is not orthogonal.
                    // So we have to calculate in 3d:
                    GeoPoint2D[] ips = other.GetLineIntersection(PointAt(GeoPoint2D.Origin), ZAxis);
                    IDualSurfaceCurve[] res = new IDualSurfaceCurve[ips.Length];
                    for (int i = 0; i < ips.Length; i++)
                    {
                        GeoPoint2D pos = PositionOf(other.PointAt(ips[i]));
                        ICurve crv = FixedV(pos.y, thisBounds.Left, thisBounds.Right);
                        res[i] = new DualSurfaceCurve(crv, this, new Line2D(new GeoPoint2D(thisBounds.Left, pos.y), new GeoPoint2D(thisBounds.Right, pos.y)), other, other.GetProjectedCurve(crv, Precision.eps));
                    }
                    return res;
                }
            }
            else if (other is ConicalSurface cone)
            {
                if (Precision.SameAxis(new CADability.Axis(Location, Axis), new CADability.Axis(cone.Location, cone.Axis)))
                {
                    ICurve line = cone.FixedU((otherBounds.Left + otherBounds.Right) / 2, otherBounds.Bottom, otherBounds.Top);
                    double coneVMiddle = (otherBounds.Bottom + otherBounds.Top) / 2;
                    GeoPoint2D[] uvInts = GetLineIntersection(line.StartPoint, line.StartDirection);
                    if (uvInts.Length > 0)
                    {
                        GeoPoint2D uv = uvInts.MinBy(p => Math.Abs(cone.PositionOf(PointAt(p)).y - coneVMiddle));
                        ICurve crv = FixedV(uv.y, thisBounds.Left, thisBounds.Right);
                        return [new DualSurfaceCurve(crv, this, new Line2D(new GeoPoint2D(thisBounds.Left, uv.y), new GeoPoint2D(thisBounds.Right, uv.y)), other, other.GetProjectedCurve(crv, Precision.eps))];
                    }
                }
            }
            else if (other is ToroidalSurface torus)
            {
                if (Math.Abs(torus.MinorRadius - XAxis.Length) < Precision.eps)
                {
                    if (Math.Abs(torus.MajorRadius - Geometry.DistPL(torus.Location, Location, ZAxis)) < Precision.eps && Precision.IsPerpendicular(torus.ZAxis, ZAxis, false))
                    {   // special case: tangential intersection, the radius of the cylinder and the minor radius of the torus are the same and the axis of the cylinder
                        // is tangential to the torus ring circle (center circle of the tube)
                        // Tangential intersections are a major problem in BRep operations. The solution should be implemented there.Here we have to fix a problem,
                        // which should not occur: we have 3 seed points and should return two curves
                        if (seeds.Count > 2)
                        {   // devide the seeds into two parts:
                            GeoPoint2D[] uvseeds = new GeoPoint2D[seeds.Count];
                            double umin = double.MaxValue;
                            double umax = double.MinValue;
                            for (int i = 0; i < seeds.Count; i++)
                            {
                                uvseeds[i] = PositionOf(seeds[i]);
                                SurfaceHelper.AdjustPeriodic(this, thisBounds, ref uvseeds[i]);
                                if (uvseeds[i].x < umin) umin = uvseeds[i].x;
                                if (uvseeds[i].x > umax) umax = uvseeds[i].x;
                            }
                            double uMedium = (umin + umax) / 2;
                            List<GeoPoint> upperSeeds = new List<GeoPoint>();
                            List<GeoPoint> lowerSeeds = new List<GeoPoint>();
                            for (int i = 0; i < seeds.Count; i++)
                            {
                                if (uvseeds[i].x < uMedium) lowerSeeds.Add(seeds[i]);
                                else upperSeeds.Add(seeds[i]);
                            }
                            List<IDualSurfaceCurve> tres = new List<IDualSurfaceCurve>();
                            for (int i = 0; i < Math.Max(lowerSeeds.Count, upperSeeds.Count); i++)
                            {
                                tres.AddRange(
                                    GetDualSurfaceCurves(thisBounds, other, otherBounds,
                                    new List<GeoPoint>(new GeoPoint[] { lowerSeeds[i % lowerSeeds.Count], upperSeeds[i % upperSeeds.Count] }), null));
                            }
                            return tres.ToArray();
                        }
                        GeoPoint axisTouchingPoint = Geometry.DropPL(torus.Location, Location, ZAxis);
                        GeoPoint c = toUnit * axisTouchingPoint;
                        double v = c.z;
                        // ICurve arc = FixedV(v, thisBounds.Left,thisBounds.Right);
                        // the uv curves are the horizontal line for the cylinder at the calculated v
                        GeoPoint2D uvStartThis = this.PositionOf(seeds[0]);
                        GeoPoint2D uvEndThis = this.PositionOf(seeds.Last());
                        SurfaceHelper.AdjustPeriodic(this, thisBounds, ref uvStartThis);
                        SurfaceHelper.AdjustPeriodic(this, thisBounds, ref uvEndThis);
                        // uvStartThis and uvEndThis must have the same y value, it should be the above calculated v
                        uvStartThis.y = uvEndThis.y = v;
                        GeoPoint2D tuv = torus.PositionOf(axisTouchingPoint);
                        GeoPoint2D uvStartTorus = torus.PositionOf(seeds[0]);
                        GeoPoint2D uvEndTorus = torus.PositionOf(seeds.Last());
                        SurfaceHelper.AdjustPeriodic(torus, otherBounds, ref tuv);
                        SurfaceHelper.AdjustPeriodic(torus, otherBounds, ref uvStartTorus);
                        SurfaceHelper.AdjustPeriodic(torus, otherBounds, ref uvEndTorus);
                        // uvStartTorus and uvEndTorus must have the same x value, which should be the x value of tuv. Here we force it
                        uvStartTorus.x = uvEndTorus.x = tuv.x;
                        Line2D l1 = new Line2D(uvStartThis, uvEndThis);
                        this.Make3dCurve(l1);
                        Line2D l2 = new Curve2D.Line2D(uvStartTorus, uvEndTorus);
                        return new IDualSurfaceCurve[] { new DualSurfaceCurve(this.Make3dCurve(l1), this, l1, torus, l2) };
                    }
                }
                if (Precision.SameAxis(new Axis(torus.Location, torus.Axis), new Axis(Location, Axis)) && IsRealCylinder) // we assume torus is not elliptical
                {
                    // special case: cylinder and torus are on a common axis
                    if (Math.Abs(Math.Abs(torus.XAxis.Length - torus.MinorRadius) - RadiusX) < Precision.eps ||
                        Math.Abs(Math.Abs(torus.XAxis.Length + torus.MinorRadius) - RadiusX) < Precision.eps)
                    {   // cylinder touches inner hole of torus or the torus is exactely inside the cylinder
                        if (seeds.Count > 1)
                        { // the first and last seed is the start and endpoint of the arc of intersection
                            GeoPoint2D uvStartThis = this.PositionOf(seeds[0]);
                            GeoPoint2D uvEndThis = this.PositionOf(seeds.Last());
                            SurfaceHelper.AdjustPeriodic(this, thisBounds, ref uvStartThis);
                            SurfaceHelper.AdjustPeriodic(this, thisBounds, ref uvEndThis);
                            GeoPoint2D uvStartTorus = torus.PositionOf(seeds[0]);
                            GeoPoint2D uvEndTorus = torus.PositionOf(seeds.Last());
                            Line2D l1 = new Line2D(uvStartThis, uvEndThis);
                            this.Make3dCurve(l1);
                            Line2D l2 = new Curve2D.Line2D(uvStartTorus, uvEndTorus);
                            return new IDualSurfaceCurve[] { new DualSurfaceCurve(this.Make3dCurve(l1), this, l1, torus, l2) };
                        }
                    }
                    else
                    {
                        double u = thisBounds.GetCenter().x;
                        GeoPoint2D[] lips = torus.GetLineIntersection(PointAt(new GeoPoint2D(u, thisBounds.Bottom)), Axis);
                        List<IDualSurfaceCurve> lres = new List<IDualSurfaceCurve>();
                        for (int i = 0; i < lips.Length; i++)
                        {
                            GeoPoint ip = torus.PointAt(lips[i]);
                            GeoPoint2D uvStartThis, uvEndThis;
                            uvStartThis = uvEndThis = PositionOf(ip);
                            uvStartThis.x = thisBounds.Left;
                            uvEndThis.x = thisBounds.Right;
                            GeoPoint2D tuv = lips[i];
                            GeoPoint2D uvStartTorus = torus.PositionOf(PointAt(uvStartThis));
                            GeoPoint2D uvEndTorus = torus.PositionOf(PointAt(uvEndThis));
                            SurfaceHelper.AdjustPeriodic(torus, otherBounds, ref tuv);
                            SurfaceHelper.AdjustPeriodic(torus, otherBounds, ref uvStartTorus);
                            SurfaceHelper.AdjustPeriodic(torus, otherBounds, ref uvEndTorus);
                            // uvStartTorus and uvEndTorus must have the same x value, which should be the x value of tuv. Here we force it
                            uvStartTorus.x = uvEndTorus.x = tuv.x;
                            Line2D l1 = new Line2D(uvStartThis, uvEndThis);
                            Line2D l2 = new Curve2D.Line2D(uvStartTorus, uvEndTorus);
                            lres.Add(new DualSurfaceCurve(this.Make3dCurve(l1), this, l1, torus, l2));
                        }
                        return lres.ToArray();
                    }
                }

                return base.GetDualSurfaceCurves(thisBounds, other, otherBounds, seeds, extremePositions);
                // the following returns bad results with more than two seeds, and it is too complex
#pragma warning disable CS0162 // unreachable: kept as in ShapeIt


                ImplicitPSurface ips = (torus as IImplicitPSurface).GetImplicitPSurface();
                double[] tangentPositions = ips.PerpendicularToGradient(Location, Axis);
                // tangentPositions are v-values for the cylinder, where it might be tangential to the torus.
                Ellipse e1 = torus.GetAxisEllipse();
                ExplicitPCurve3D epcra = (e1 as IExplicitPCurve3D).GetExplicitPCurve3D();
                double[] ppa = epcra.GetPerpendicularToDirection(Axis);
                for (int i = 0; i < ppa.Length; i++)
                {
                    GeoPoint ppra = epcra.PointAt(ppa[i]);
                    GeoPoint ppca = Geometry.DropPL(ppra, Location, Axis);
                    Line ldbg = Line.MakeLine(ppra, ppca);
                    GeoVector epcdir = epcra.DirectionAt(ppa[i]);
                    double perp0 = epcdir * (ppca - ppra);
                    double perp1 = e1.DirectionAt(e1.PositionOf(ppra)) * (ppca - ppra);
                    double perp2 = Axis * (ppca - ppra);
                }
                List<GeoPoint> tp = new List<GeoPoint>(); // potential tangent points for the cylinder
                GeoPoint[] clpd = Geometry.CircleLinePerpDist(e1, Location, Axis);
                GeoPoint[] dclpd = Geometry.CircleLineDist(e1, Location, Axis);
                double radiusTorus = torus.MinorRadius;
                double radiusCylinder = XAxis.Length;
                List<GeoPoint> touchingPoints = new List<GeoPoint>(2); // two points maximum
                List<IDualSurfaceCurve> res = new List<IDualSurfaceCurve>();
                for (int i = 0; i < clpd.Length; i += 2)
                {
                    double d = clpd[i] | clpd[i + 1];
                    if (d > radiusTorus + radiusCylinder + Precision.eps)
                    {
                        // no intersection here
                    }
                    else if (d > radiusTorus + radiusCylinder - Precision.eps)
                    {
                        // touching point here
                        GeoPoint tpOnTor = clpd[i] + radiusTorus * (clpd[i + 1] - clpd[i]).Normalized;
                        GeoPoint tpOnCyl = clpd[i + 1] - radiusCylinder * (clpd[i + 1] - clpd[i]).Normalized;
                        touchingPoints.Add(new GeoPoint(tpOnCyl, tpOnTor));
                    }
                    else if (d > Math.Abs(radiusTorus - radiusCylinder) && d > Precision.eps)
                    {
                        // !!! Wir brauchen mehr Punkte: Die Ellipsen zur winkelhalbierenden Ebene auch noch verwenden !!!
                        // Wir müssen die Kurve dynamisch aufteilen, etwa so: Eine Ebenenschaar durch die Verbindungs-Achse (clpd[i + 1] - clpd[i])
                        // Die 4 Auptpunkte sind die Ausgangsmenge. Wie stark weicht die Tangente (Kreuzprodukt Normalenvektoren) in einem schon gefundenen Punkt von der Sekante des Polygons ab.
                        // Je stärker, umso eher muss ein Zwischenpunkt her.
                        // Also: betrachte ein Segment und die Abweichung der Tangenten von der Segmentrichtung in der Ebene, die die Verbindungsachse als Normalenvektor hat.
                        // 
                        // half penetration, one intersection curve
                        GeoPoint cpOnCyl = clpd[i + 1] - radiusCylinder * (clpd[i + 1] - clpd[i]).Normalized;
                        GeoPoint[] tcips = new GeoPoint[9];
                        GeoPoint2D onCyl = PositionOf(clpd[i + 1] - radiusCylinder * (clpd[i + 1] - clpd[i]).Normalized);
                        GeoVector dir45p = ModOp.Rotate(clpd[i + 1], (clpd[i + 1] - clpd[i]), SweepAngle.Deg(45)) * Axis;
                        GeoVector dir45m = ModOp.Rotate(clpd[i + 1], (clpd[i + 1] - clpd[i]), SweepAngle.Deg(135)) * Axis;
                        Plane pln = new Plane(toUnit * clpd[i + 1], toUnit * (clpd[i + 1] - clpd[i]), toUnit * dir45p);
                        GeoPoint2D elliCenter;
                        GeoVector2D majdir, mindir;
                        Geometry.IntersectCylinderPlane(pln, out elliCenter, out majdir, out mindir);
                        Ellipse elli45p = Ellipse.Construct();
                        elli45p.SetEllipseArcCenterAxis(pln.ToGlobal(elliCenter), pln.ToGlobal(majdir), pln.ToGlobal(mindir), 0, Math.PI * 2);
                        elli45p.Modify(toCylinder);

                        pln = new Plane(toUnit * clpd[i + 1], toUnit * (clpd[i + 1] - clpd[i]), toUnit * dir45m);
                        Geometry.IntersectCylinderPlane(pln, out elliCenter, out majdir, out mindir);
                        Ellipse elli45m = Ellipse.Construct();
                        elli45m.SetEllipseArcCenterAxis(pln.ToGlobal(elliCenter), pln.ToGlobal(majdir), pln.ToGlobal(mindir), 0, Math.PI * 2);
                        elli45m.Modify(toCylinder);

                        IDualSurfaceCurve[] plints = this.GetPlaneIntersection(new PlaneSurface(pln), 0, Math.PI * 2.0, double.MinValue, double.MaxValue, 0.0);
                        ICurve line = FixedU(onCyl.x, 0, 1); // this makes a line with the same u-parameter as the cylinders v-parameter
                        GeoPoint[] ips3d;
                        GeoPoint2D[] uvOnTorus;
                        double[] uOnLine, uOnCircle;
                        torus.Intersect(line, new BoundingRect(0, double.MinValue, Math.PI * 2.0, double.MaxValue), out ips3d, out uvOnTorus, out uOnLine);
                        (int below, int above) = FindClosestIndex(uOnLine, onCyl.y, false);
                        if (ips3d.Length >= 2 && below >= 0 && above >= 0)
                        {
                            tcips[0] = tcips[8] = ips3d[below];
                            tcips[4] = ips3d[above];
                            ICurve cylCirc = FixedV(onCyl.y, 0.0, Math.PI * 2.0);
                            torus.Intersect(cylCirc, new BoundingRect(0, 0, Math.PI * 2, Math.PI * 2), out ips3d, out uvOnTorus, out uOnCircle);
                            (below, above) = FindClosestIndex(uOnCircle, onCyl.x / (Math.PI * 2), true);
                            if (ips3d.Length >= 2 && below >= 0 && above >= 0)
                            {
                                tcips[2] = ips3d[below];
                                tcips[6] = ips3d[above];
                                torus.Intersect(elli45p, new BoundingRect(0, 0, Math.PI * 2, Math.PI * 2), out ips3d, out uvOnTorus, out uOnCircle);
                                (below, above) = FindClosestIndex(uOnCircle, elli45p.PositionOf(cpOnCyl), true);
                                if (ips3d.Length >= 2 && below >= 0 && above >= 0)
                                {
                                    tcips[1] = ips3d[below];
                                    tcips[5] = ips3d[above];
                                    torus.Intersect(elli45m, new BoundingRect(0, 0, Math.PI * 2, Math.PI * 2), out ips3d, out uvOnTorus, out uOnCircle);
                                    (below, above) = FindClosestIndex(uOnCircle, elli45m.PositionOf(cpOnCyl), true);
                                    if (ips3d.Length >= 2 && below >= 0 && above >= 0)
                                    {
                                        tcips[3] = ips3d[below];
                                        tcips[7] = ips3d[above];
#if DEBUG
                                        // verschaffe ein Bild der Situation
                                        // hier sieht man gut: der Schnitt der Tangenten ist ein guter Ausgangspunkt für die nächste Ebene im Ebenenbündel
                                        DebuggerContainer dcn = new DebuggerContainer();
                                        GeoPoint2D[] dbgpln = new GeoPoint2D[8];
                                        Plane plnConnNorm = new Plane(cpOnCyl, (clpd[i + 1] - clpd[i])); // Ebene senkrecht zur Verbindung
                                        for (int k = 0; k < 8; k++)
                                        {
                                            GeoPoint2D uvcyl0 = PositionOf(tcips[k]);
                                            GeoPoint2D uvtor0 = torus.PositionOf(tcips[k]);
                                            GeoVector2D dir0 = 10 * plnConnNorm.Project(GetNormal(uvcyl0) ^ torus.GetNormal(uvtor0)).Normalized;
                                            dcn.Add(new Line2D(plnConnNorm.Project(tcips[k]), plnConnNorm.Project(tcips[k]) + dir0), System.Drawing.Color.Red, 0);
                                            dbgpln[k] = plnConnNorm.Project(tcips[k]);
                                        }
                                        dcn.Add(new Polyline2D(dbgpln), System.Drawing.Color.Red, 0);
#endif
                                        InterpolatedDualSurfaceCurve dsc = new InterpolatedDualSurfaceCurve(this, thisBounds, torus, otherBounds, tcips);
                                        GeoPoint dbgdsc = dsc.PointAt(0.02);
                                        res.Add(dsc);
                                    }
                                }
                            }
                        }
                    }
                    else
                    {
                        // full penetration, two intersection curves
                        if (radiusTorus < radiusCylinder)
                        {
                            // the torus goes through the cylinder intersection with two curves here 
                            // (and maybe one or two other curves, which are computed with another pair of clpd points)
                            List<GeoPoint> potentialPoints = new List<GeoPoint>(); // max. 4 intersections of bigCircle with cylinder
                            double dv = (otherBounds.Top - otherBounds.Bottom) / 7.0; // use 8 big circles intersection with cylinder
                            for (int j = 0; j < 8; j++)
                            {
                                ICurve bigCircle = torus.FixedV(otherBounds.Bottom + j * dv, 0.0, Math.PI * 2.0);
                                GeoPoint[] ips3d;
                                GeoPoint2D[] uvOnTCylinder;
                                double[] uOnBigCircle;
                                this.Intersect(bigCircle, new BoundingRect(0, double.MinValue, Math.PI * 2.0, double.MaxValue), out ips3d, out uvOnTCylinder, out uOnBigCircle);
                                potentialPoints.AddRange(ips3d);
                            }
                            // if we have less than Math.PI in thisBounds u-direction, then the intersectionpoints must lie between first and last seed. If not
                            // we will have to fix something!!!
                            for (int j = potentialPoints.Count - 1; j >= 0; --j)
                            {   // remove all points not between startpoint and endpoint
                                GeoPoint2D uvt = torus.PositionOf(potentialPoints[j]);
                                SurfaceHelper.AdjustPeriodic(torus, otherBounds, ref uvt);
                                GeoPoint2D uvc = this.PositionOf(potentialPoints[j]);
                                SurfaceHelper.AdjustPeriodic(this, thisBounds, ref uvc);
                                double par = Geometry.LinePar(seeds.First(), seeds.Last(), potentialPoints[j]);
                                if (par < -Precision.eps || par > 1 + Precision.eps || !thisBounds.ContainsEps(uvc, -0.01) || !otherBounds.ContainsEps(uvt, -0.01))
                                {
                                    potentialPoints.RemoveAt(j);
                                }
                            }
                            List<GeoPoint> onCurve = new List<GeoPoint>();
                            // we try to find point between first and last seed, ignoring points too far away
                            onCurve.Add(seeds.First());
                            for (int j = 1; j < seeds.Count - 1; j++)
                            {
                                potentialPoints.Add(seeds[j]); // also use inner seeds
                            }
                            while (true)
                            {
                                double minDist = onCurve.Last() | seeds.Last();
                                int jFound = -1;
                                for (int j = 0; j < potentialPoints.Count; ++j)
                                {
                                    double dist = potentialPoints[j] | onCurve.Last();
                                    if (dist < minDist)
                                    {
                                        jFound = j;
                                        minDist = dist;
                                    }
                                }
                                if (jFound < 0)
                                {
                                    if (minDist > Precision.eps) onCurve.Add(seeds.Last());
                                    break;
                                }
                                else
                                {
                                    if (minDist > Precision.eps) onCurve.Add(potentialPoints[jFound]);
                                    potentialPoints.RemoveAt(jFound);
                                }
                            }
                            InterpolatedDualSurfaceCurve dsca = new InterpolatedDualSurfaceCurve(this, thisBounds, torus, otherBounds, onCurve);
                            if (res.Count == 0 || dsca.DistanceTo(res.Last().Curve3D.PointAt(0.5)) > Precision.eps) res.Add(dsca); // only add when different
                        }
                        else
                        {   // the cylinder goes through the torus
                            GeoPoint[] crvbelow = new GeoPoint[8];
                            GeoPoint[] crvabove = new GeoPoint[8];
                            double du = (thisBounds.Right - thisBounds.Left) / 7.0;
                            List<GeoPoint> potentialPoints = new List<GeoPoint>(); // all intersection points between lines on the cylinder and the torus
                            for (int j = 0; j < 8; j++)
                            {
                                ICurve line = FixedU(thisBounds.Left + j * du, thisBounds.Bottom, thisBounds.Top); // torus.Intersect doesn't use the line length
                                GeoPoint[] ips3d;
                                GeoPoint2D[] uvOnTorus;
                                double[] uOnLine;
                                torus.Intersect(line, new BoundingRect(0, double.MinValue, Math.PI * 2.0, double.MaxValue), out ips3d, out uvOnTorus, out uOnLine);
                                potentialPoints.AddRange(ips3d);
                            }
                            // if we have lass than Math.PI in thisBounds u-direction, then the intersectionpoints must lie between first and last seed. If not
                            // we will have to fix something!!!
                            for (int j = potentialPoints.Count - 1; j >= 0; --j)
                            {   // remove all points not between startpoint and endpoint
                                GeoPoint2D uvt = torus.PositionOf(potentialPoints[j]);
                                SurfaceHelper.AdjustPeriodic(torus, otherBounds, ref uvt);
                                GeoPoint2D uvc = this.PositionOf(potentialPoints[j]);
                                SurfaceHelper.AdjustPeriodic(this, thisBounds, ref uvc);
                                double par = Geometry.LinePar(seeds.First(), seeds.Last(), potentialPoints[j]);
                                if (par < -Precision.eps || par > 1 + Precision.eps || !thisBounds.ContainsEps(uvc, -0.01) || !otherBounds.ContainsEps(uvt, -0.01))
                                {
                                    potentialPoints.RemoveAt(j);
                                }
                            }
                            List<GeoPoint> onCurve = new List<GeoPoint>();
                            // we try to find point between first and last seed, ignoring points too far away
                            onCurve.Add(seeds.First());
                            for (int j = 1; j < seeds.Count - 1; j++)
                            {
                                potentialPoints.Add(seeds[j]); // also use inner seeds
                            }
                            while (true)
                            {
                                double minDist = onCurve.Last() | seeds.Last();
                                int jFound = -1;
                                for (int j = 0; j < potentialPoints.Count; ++j)
                                {
                                    double dist = potentialPoints[j] | onCurve.Last();
                                    if (dist < minDist)
                                    {
                                        jFound = j;
                                        minDist = dist;
                                    }
                                }
                                if (jFound < 0)
                                {
                                    if (minDist > Precision.eps) onCurve.Add(seeds.Last());
                                    break;
                                }
                                else
                                {
                                    if (minDist > Precision.eps) onCurve.Add(potentialPoints[jFound]);
                                    potentialPoints.RemoveAt(jFound);
                                }
                            }
                            InterpolatedDualSurfaceCurve dsca = new InterpolatedDualSurfaceCurve(this, thisBounds, torus, otherBounds, onCurve);
                            if (res.Count == 0 || dsca.DistanceTo(res.Last().Curve3D.PointAt(0.5)) > Precision.eps) res.Add(dsca); // only add when different
                        }
                    }
                }
#if DEBUG
                GeoObjectList dbgl = new GeoObjectList();
                for (int i = 0; i < clpd.Length; i += 2)
                {
                    Line ldbg = Line.MakeLine(clpd[i], clpd[i + 1]);
                    dbgl.Add(ldbg);
                }
                dbgl.Add(e1);
#endif
                //for (int i = 0; i < tangentPositions.Length; i++)
                //{
                //    Ellipse ei = FixedV(tangentPositions[i], 0.0, Math.PI * 2) as Ellipse;
                //    ExplicitPCurve3D epc3d = (ei as IExplicitPCurve3D).GetExplicitPCurve3D();
                //    double[] uei = ips.PerpendicularToGradient(epc3d);
                //    for (int j = 0; j < uei.Length; j++)
                //    {
                //        GeoPoint c = toUnit * epc3d.PointAt(uei[j]);
                //        double u = Math.Atan2(c.y, c.x);
                //        tp.Add(PointAt(new GeoPoint2D(u, tangentPositions[i])));
                //    }
                //}
                List<GeoPoint2D> tpOnCylinder = new List<GeoPoint2D>();
                List<GeoPoint2D> tpOnTorus = new List<GeoPoint2D>();
                for (int i = 0; i < tangentPositions.Length; i++)
                {
                    GeoPoint cax = toCylinder * new GeoPoint(0, 0, tangentPositions[i]); // Point on cylinder axis
                    GeoPoint pe = e1.PointAt(e1.PositionOf(cax)); // closest point on the ring axis of the torus
#if DEBUG
                    Line ldbg = Line.MakeLine(cax, pe);
                    double perp1 = e1.DirectionAt(e1.PositionOf(cax)) * (cax - pe);
                    double perp2 = Axis * (cax - pe);
#endif
                    double dist = cax | pe;
                    double d = Math.Abs(torus.MinorRadius + this.RadiusX - dist); // d==0: touching from outside
                    double d1 = Math.Abs(Math.Abs(torus.MinorRadius - this.RadiusX) - dist); // d1==0: touching from inside
                    if (d < Precision.eps || d1 < Precision.eps)
                    {
                        // this is a tangential point between cylinder and torus
                        GeoPoint ce = toUnit * pe;
                        double u = Math.Atan2(pe.y, pe.x);
                        GeoPoint2D tpc = new GeoPoint2D(u, tangentPositions[i]);
                        touchingPoints.Add(PointAt(tpc));
                        SurfaceHelper.AdjustPeriodic(this, thisBounds, ref tpc);
                        tpOnCylinder.Add(tpc);
                        GeoPoint2D tpt = torus.PositionOf(touchingPoints[touchingPoints.Count - 1]);
                        SurfaceHelper.AdjustPeriodic(torus, otherBounds, ref tpt);
                        tpOnTorus.Add(tpt);
                    }
                }
                // the following can be generalized for all surfaces:
                // if we have touching points (points where the cylinder and torus surfaces are tangential)
                // we have to split the bounds at these points, add the touching points to the seeds and compute the intersection curves
                // ending in the touching points
                for (int i = touchingPoints.Count - 1; i >= 0; --i)
                {   // use only those touching points which are inside the bounds on both surfaces
                    if (!thisBounds.Contains(tpOnCylinder[i]) || !otherBounds.Contains(tpOnTorus[i]))
                    {
                        tpOnCylinder.RemoveAt(i);
                        tpOnTorus.RemoveAt(i);
                    }
                }
                if (tpOnTorus.Count > 1)
                {
                    // we have to split the bounds at the found positions and create new seedpoints
                    double[] cu = new double[tpOnTorus.Count];
                    double[] cv = new double[tpOnTorus.Count];
                    double[] tu = new double[tpOnTorus.Count];
                    double[] tv = new double[tpOnTorus.Count];
                    for (int i = 0; i < tpOnTorus.Count; i++)
                    {
                        cu[i] = tpOnCylinder[i].x;
                        cv[i] = tpOnCylinder[i].y;
                        tu[i] = tpOnTorus[i].x;
                        tv[i] = tpOnTorus[i].y;
                    }
                    Array.Sort(cu);
                    Array.Sort(cv);
                    Array.Sort(tu);
                    Array.Sort(tv);
                    List<BoundingRect> thisParts = new List<BoundingRect>();
                    List<BoundingRect> otherParts = new List<BoundingRect>();
                    for (int i = 0; i < cu.Length - 1; i++)
                    {
                        double left, right;
                        if (i == 0) left = thisBounds.Left;
                        else left = cu[i];
                        if (i < cu.Length - 1) right = cu[i + 1];
                        else right = thisBounds.Right;
                        for (int j = 0; j < cv.Length - 1; j++)
                        {
                            double bottom, top;
                            if (j == 0) bottom = thisBounds.Bottom;
                            else bottom = cv[j];
                            if (j < cv.Length - 1) top = cv[j + 1];
                            else top = thisBounds.Top;
                            thisParts.Add(new BoundingRect(left, bottom, right, top));
                        }
                    }
                    for (int i = 0; i < tu.Length - 1; i++)
                    {
                        double left, right;
                        if (i == 0) left = otherBounds.Left;
                        else left = tu[i];
                        if (i < tu.Length - 1) right = tu[i + 1];
                        else right = otherBounds.Right;
                        for (int j = 0; j < tv.Length - 1; j++)
                        {
                            double bottom, top;
                            if (j == 0) bottom = otherBounds.Bottom;
                            else bottom = tv[j];
                            if (j < tv.Length - 1) top = tv[j + 1];
                            else top = otherBounds.Top;
                            otherParts.Add(new BoundingRect(left, bottom, right, top));
                        }
                    }
                    List<GeoPoint2D> seedsUvThis = new List<GeoPoint2D>();
                    List<GeoPoint2D> seedsUvOther = new List<GeoPoint2D>();
                    seeds.AddRange(touchingPoints);
                    for (int i = 0; i < touchingPoints.Count; i++)
                    {
                        seedsUvThis.Add(PositionOf(touchingPoints[i], thisBounds));
                        seedsUvOther.Add(torus.PositionOf(touchingPoints[i], otherBounds));
                    }
                    Dictionary<int, HashSet<int>> thisSeeds = new Dictionary<int, HashSet<int>>();
                    double eps = thisBounds.Size * 1e-6;
                    for (int i = 0; i < thisParts.Count; i++)
                    {
                        thisSeeds[i] = new HashSet<int>();
                        for (int j = 0; j < seedsUvThis.Count; j++)
                        {
                            if (thisParts[i].ContainsEps(seedsUvThis[j], eps)) thisSeeds[i].Add(j);
                        }
                    }
                    Dictionary<int, HashSet<int>> otherSeeds = new Dictionary<int, HashSet<int>>();
                    eps = otherBounds.Size * 1e-6;
                    for (int i = 0; i < otherParts.Count; i++)
                    {
                        otherSeeds[i] = new HashSet<int>();
                        for (int j = 0; j < seedsUvOther.Count; j++)
                        {
                            if (otherParts[i].ContainsEps(seedsUvOther[j], eps)) otherSeeds[i].Add(j);
                        }
                    }
                    // List<IDualSurfaceCurve> res = new List<IDualSurfaceCurve>();
                    for (int i = 0; i < thisParts.Count; i++)
                    {
                        for (int j = 0; j < otherParts.Count; j++)
                        {
                            HashSet<int> commonPoints = thisSeeds[i].Intersection(otherSeeds[j]);
                            if (commonPoints.Count > 1)
                            {
                                List<GeoPoint> seedsij = new List<GeoPoint>();
                                foreach (int n in commonPoints)
                                {
                                    seedsij.Add(seeds[n]);
                                }
                                res.AddRange(base.GetDualSurfaceCurves(thisParts[i], other, otherParts[j], seedsij, null));
                            }
                        }
                    }
                }
                if (res.Count > 0) return res.ToArray();
            }
            // a pipe touching this cylinder (rounding edges) is handled by ISurfaceImpl.TangentialPipeIntersection in the base implementation
            return base.GetDualSurfaceCurves(thisBounds, other, otherBounds, seeds, extremePositions);
#pragma warning restore CS0162
        }

        private static (int below, int above) FindClosestIndex(double[] pars, double closeTo, bool isPeriodic)
        {
            int below = -1;
            int above = -1;
            double maxBelow = double.MinValue;
            double minAbove = double.MaxValue;
            for (int i = 0; i < pars.Length; i++)
            {
                double u = pars[i] - closeTo;
                if (u >= 0.0)
                {
                    if (u < minAbove)
                    {
                        minAbove = u;
                        above = i;
                    }
                }
                else if (u + 1 >= 0.0)
                {
                    if (u + 1 < minAbove)
                    {
                        minAbove = u + 1;
                        above = i;
                    }
                }
                if (u <= 0.0)
                {
                    if (u > maxBelow)
                    {
                        maxBelow = u;
                        below = i;
                    }
                }
                if (u - 1 <= 0.0)
                {
                    if (u - 1 > maxBelow)
                    {
                        maxBelow = u - 1;
                        below = i;
                    }
                }
            }
            return (below, above);
        }

        /// <inheritdoc/>
        public override void GetSafeParameterSteps(double umin, double umax, double vmin, double vmax, out double[] intu, out double[] intv)
        {
            if (umax - umin > Math.PI)
            {
                intu = new double[3];
                intu[0] = umin;
                intu[1] = (umin + umax) / 2.0;
                intu[2] = umax;
            }
            else
            {
                intu = new double[2];
                intu[0] = umin;
                intu[1] = umax;
            }
            intv = new double[2];
            intv[0] = vmin;
            intv[1] = vmax;
        }
        /// <inheritdoc/>
        public override GeoPoint2D PositionOf(GeoPoint p)
        {
            GeoPoint c = toUnit * p;
            double u = Math.Atan2(c.y, c.x);
            if (u < 0.0) u += 2.0 * Math.PI;
            double v = c.z;
            GeoPoint2D res = new GeoPoint2D(u, v);
            if (!domain.IsEmpty()) SurfaceHelper.AdjustPeriodic(this, domain, ref res); // must be adjusted to domain
            return res;
        }
        private GeoPoint2D PositionOfUnit(GeoPoint p)
        {
            double u = Math.Atan2(p.y, p.x);
            if (u < 0.0) u += 2.0 * Math.PI;
            double v = p.z;
            return new GeoPoint2D(u, v);
        }
        /// <inheritdoc/>
        public override void GetZMinMax(Projection p, double umin, double umax, double vmin, double vmax, ref double zMin, ref double zMax)
        {
            // zuerst die Eckpunkte einschließen
            CheckZMinMax(p, umin, vmin, ref zMin, ref zMax);
            CheckZMinMax(p, umin, vmax, ref zMin, ref zMax);
            CheckZMinMax(p, umax, vmin, ref zMin, ref zMax);
            CheckZMinMax(p, umax, vmax, ref zMin, ref zMax);
            // Maxima und Minima liegen in der Richtung dir
            GeoVector dir = toUnit * p.Direction;
            // a u-range without end (±double.MaxValue for a surface without domain) is taken as one period
            double uFrom = umin, uTo = umax;
            Periodic.LimitInterval(ref uFrom, ref uTo, Math.PI * 2.0, 0.0);
            for (double a = Periodic.Near(Math.Atan2(dir.y, dir.x), uFrom, Math.PI); a < uTo; a += Math.PI)
            {
                if (a > uFrom)
                {
                    CheckZMinMax(p, a, vmin, ref zMin, ref zMax);
                    CheckZMinMax(p, a, vmax, ref zMin, ref zMax);
                }
            }
        }
        /// <inheritdoc/>
        public override ISurface Clone()
        {
            return new CylindricalSurface(toCylinder, domain);
        }
        /// <inheritdoc/>
        public override void Modify(ModOp m)
        {
            parallelepipedHull = null;
            toCylinder = m * toCylinder;
            toUnit = toCylinder.GetInverse();
        }
        /// <inheritdoc/>
        public override void CopyData(ISurface CopyFrom)
        {
            CylindricalSurface cc = CopyFrom as CylindricalSurface;
            if (cc != null)
            {
                this.toCylinder = cc.toCylinder;
                this.toUnit = cc.toUnit;
            }
        }
        /// <inheritdoc/>
        public override ISurface GetOffsetSurface(double offset)
        {
            if (toUnit.Determinant < 0) offset = -offset;
            GeoVector xaxis = XAxis + offset * XAxis.Normalized;
            GeoVector yaxis = YAxis + offset * YAxis.Normalized;
            if (Precision.IsNullVector(xaxis) || Precision.IsNullVector(yaxis)) return null;
            return new CylindricalSurface(Location, xaxis, yaxis, ZAxis);
        }
        /// <summary>
        /// The 2d curve of an elliptical arc on this cylinder (given in the unit system as <paramref name="e"/>): a sine curve
        /// through the start-, middle- and endpoint, found in closed form. Returns null, if no solution fits the curve.
        /// </summary>
        private SineCurve2D TryProjectEllipticalArc(ICurve curve, Ellipse e)
        {
            GeoPoint2D pse = PositionOfUnit(e.StartPoint);
            GeoPoint2D pme = PositionOfUnit(e.PointAt(0.5));
            GeoPoint2D pee = PositionOfUnit(e.EndPoint);
            if (Math.Abs(pse.x - pme.x) > Math.PI)
            {   // the middle point must be less than 180° from the starting point
                if (pme.x < pse.x) pme.x += 2 * Math.PI;
                else pme.x -= 2 * Math.PI;
            }
            if (Math.Abs(pee.x - pme.x) > Math.PI)
            {   // the ending point must be less than 180° from the middle point
                if (pee.x < pme.x) pee.x += 2 * Math.PI;
                else pee.x -= 2 * Math.PI;
            }
            // Polyline2D dbgpl = new Polyline2D(new GeoPoint2D[] { pse, pme, pee });
            double a = pme.x - pse.x;
            double b = pee.x - pse.x;
            double cosa = Math.Cos(a);
            double sina = Math.Sin(a);
            double cosb = Math.Cos(b);
            double sinb = Math.Sin(b);
            double c = (pme.y - pse.y);
            double d = (pee.y - pse.y);
            double c2 = c * c;
            double d2 = d * d;
            double cd2 = 2 * c * d;
            double cos2a = cosa * cosa;
            double cos2b = cosb * cosb;
            double sin2a = sina * sina;
            double sin2b = sinb * sinb;
            {   // The curve is v == ty + fy * sin(u + x - pse.x). Through the three points: c == fy * (sin(u + a) - sin(u)) and
                // d == fy * (sin(u + b) - sin(u)), hence sin(u) * (c * (cosb - 1) - d * (cosa - 1)) + cos(u) * (c * sinb - d * sina) == 0.
                // The arc cosine below loses half of the digits where the arc starts close to a zero of the sine (at an end of the
                // minor axis of the ellipse): the 2d curve of a quarter of an ellipse was 5e-8 off its 3d curve. u and u + pi describe the same curve.
                double u = Math.Atan2(-(c * sinb - d * sina), c * (cosb - 1) - d * (cosa - 1));
                double fy = d / (Math.Sin(u + b) - Math.Sin(u));
                if (!double.IsNaN(fy) && !double.IsInfinity(fy))
                {
                    SineCurve2D exact = new SineCurve2D(u, b, ModOp2D.Translate(pse.x - u, pse.y - fy * Math.Sin(u)) * ModOp2D.Scale(1, fy));
                    GeoPoint testPoint = PointAt(exact.PointAt(0.5));
                    if ((curve.PointAt(curve.PositionOf(testPoint)) | testPoint) < (RadiusX + RadiusY) * 1e-10) return exact;
                }
            }
            double s = -cd2 * sina * sinb - cd2 * cosa * cosb + cd2 * cosa + d2 * sin2a + d2 * cos2a - 2 * d2 * cosa + c2 * sin2b + c2 * cos2b - 2 * c2 * cosb + cd2 * cosb + c2 - cd2 + d2;
            // can s ever be negative?
            if (s >= 0)
            {
                double ac = -d * cosa + c * cosb - c + d;
                double cosarg = Math.Max(-1.0, Math.Min(1.0, ac / Math.Sqrt(s)));
                double u1 = -Math.Acos(cosarg);
                double u3 = -Math.Acos(-cosarg);
                double minDist = double.MaxValue;
                SineCurve2D res = null;
                foreach (double u in new double[] { u1, -u1, u3, -u3 })
                {   // find the correct solution of the 4 possible solutions
                    double fy = (pee.y - pse.y) / (Math.Sin(u + b) - Math.Sin(u));
                    double tx = pse.x - u;
                    double ty = pse.y - fy * Math.Sin(u);
                    SineCurve2D s2cx = new SineCurve2D(u, b, ModOp2D.Translate(tx, ty) * ModOp2D.Scale(1, fy));
                    GeoPoint testPoint = PointAt(s2cx.PointAt(0.5));
                    double dist = curve.PointAt(curve.PositionOf(testPoint)) | testPoint;
                    if (dist < minDist)
                    {
                        minDist = dist;
                        res = s2cx;
                    }
                }
                if (minDist < (RadiusX + RadiusY) * 1e-5) return res;
            }
            return null;
        }
        /// <summary>
        /// The 2d curve of a planar section of this cylinder (given in the unit system as <paramref name="e"/>, which may also be
        /// a closed ellipse): a sine curve with the period 2*pi fitted through four points of the curve. The points are taken in
        /// the order of the curve and unwrapped, so a closed ellipse yields a full period. Returns null, if the fit fails.
        /// </summary>
        private SineCurve2D FitSineCurve(ICurve curve, Ellipse e)
        {
            GeoPoint2D[] testPoints = new GeoPoint2D[4];
            for (int i = 0; i < 4; i++) testPoints[i] = PositionOfUnit(e.PointAt(i / 3.0));
            SurfaceHelper.UnwrapPeriodic(this, BoundingRect.EmptyBoundingRect, testPoints); // continuous, also across the seam
            double tolerance = (RadiusX + RadiusY) * 1e-5;
            bool Fits(SineCurve2D candidate)
            {
                if (candidate == null) return false;
                foreach (double t in new double[] { 1.0 / 6.0, 0.5, 5.0 / 6.0 })
                {
                    if (curve.DistanceTo(PointAt(candidate.PointAt(t))) > tolerance) return false;
                }
                return true;
            }
            SineCurve2D fitted = SineCurve2D.Create(testPoints[0], testPoints[1], testPoints[2], testPoints[3]);
            if (Fits(fitted)) return fitted;
            // the least squares fit did not converge to the right solution: try the four sine curves defined by the normal
            // of the plane of the ellipse
            GeoVector normal = e.Plane.Normal;
            double fy = Math.Sqrt(normal.x * normal.x + normal.y * normal.y) / Math.Abs(normal.z); // the amplitude of the sine curve
            double tx1 = Math.Atan2(normal.y, normal.x) + Math.PI / 2; // the offset in x of the sine curve, maybe + Math.PI
            double tx2 = tx1 + Math.PI;
            double udiff = testPoints[3].x - testPoints[0].x;
            foreach ((double u0, double tx) in new[] { (testPoints[0].x, tx1), (testPoints[0].x, tx2), (testPoints[0].x + Math.PI, tx1), (testPoints[0].x + Math.PI, tx2) })
            {
                SineCurve2D candidate = new SineCurve2D(u0, udiff, new ModOp2D(1, 0, tx, 0, fy, e.Center.z));
                if (Fits(candidate))
                {
                    candidate.StartAt(testPoints[0]);
                    return candidate;
                }
            }
            return null;
        }
        /// <summary>
        /// Overrides <see cref="CADability.GeoObject.ISurfaceImpl.GetTouchingPoints(BoundingRect, ISurface, BoundingRect)"/>:
        /// returns the points, where this surface and <paramref name="other"/> touch each other (are tangential)
        /// </summary>
        /// <param name="thisBounds">the uv bounds of this surface, in which touching points are searched</param>
        /// <param name="other">the other surface</param>
        /// <param name="otherBounds">the uv bounds of the other surface, in which touching points are searched</param>
        /// <returns></returns>
        public override GeoPoint[] GetTouchingPoints(BoundingRect thisBounds, ISurface other, BoundingRect otherBounds)
        {   // still most of it to implement!!!
            if (other is PlaneSurface)
            {
            }
            else if (other is CylindricalSurface)
            {
            }
            else if (other is ToroidalSurface)
            {
                ToroidalSurface torus = other as ToroidalSurface;
                ImplicitPSurface ips = (torus as IImplicitPSurface).GetImplicitPSurface();
                double[] tangentPositions = ips.PerpendicularToGradient(Location, Axis);
                // tangentPositions are v-values for the cylinder, where it might be tangential to the torus.
                Ellipse e1 = torus.GetAxisEllipse();
                List<GeoPoint> tp = new List<GeoPoint>(); // potential tangent points for the cylinder
                List<GeoPoint> touchingPoints = new List<GeoPoint>();
                //List<GeoPoint2D> tpOnCylinder = new List<GeoPoint2D>();
                //List<GeoPoint2D> tpOnTorus = new List<GeoPoint2D>();
                for (int i = 0; i < tangentPositions.Length; i++)
                {
                    GeoPoint cax = toCylinder * new GeoPoint(0, 0, tangentPositions[i]); // Point on cylinder axis
                    GeoPoint pe = e1.PointAt(e1.PositionOf(cax)); // closest point on the ring axis of the torus
                    double dist = cax | pe;
                    double d = Math.Abs(torus.MinorRadius + this.RadiusX - dist);
                    if (d < Precision.eps)
                    {
                        // this is a tangential point between cylinder and torus
                        GeoPoint ce = toUnit * pe;
                        double u = Math.Atan2(pe.y, pe.x);
                        GeoPoint2D tpc = new GeoPoint2D(u, tangentPositions[i]);
                        touchingPoints.Add(PointAt(tpc));
                        //SurfaceHelper.AdjustPeriodic(this, thisBounds, ref tpc);
                        //tpOnCylinder.Add(tpc);
                        //GeoPoint2D tpt = torus.PositionOf(touchingPoints[touchingPoints.Count - 1]);
                        //SurfaceHelper.AdjustPeriodic(torus, otherBounds, ref tpt);
                        //tpOnTorus.Add(tpt);
                    }
                }
                return touchingPoints.ToArray();
            }
            return new GeoPoint[0];
        }
        /// <summary>
        /// Adjusts a 2d curve computed in the unit system to the periodic <see cref="ISurface.Domain"/> of this surface, if it has one.
        /// </summary>
        private ICurve2D AdjustedToDomain(ICurve2D res)
        {
            if (!domain.IsEmpty()) SurfaceHelper.AdjustPeriodic(this, domain, res); // must be adjusted to domain
            return res;
        }
        /// <inheritdoc/>
        public override ICurve2D GetProjectedCurve(ICurve curve, double precision)
        {
            // only lines and ellipses are handled here, and some other curves (e.g. from STEP files) cannot be modified
            ICurve crvunit = (curve is Line || curve is Ellipse) ? curve.CloneModified(toUnit) : null;
            if (crvunit is Line)
            {
                Line l = crvunit as Line;
                if (Precision.SameDirection(GeoVector.ZAxis, l.StartDirection, false))
                {
                    double u = Math.Atan2(l.StartPoint.y, l.StartPoint.x);
                    if (u < 0.0) u += 2.0 * Math.PI;
                    return AdjustedToDomain(new Line2D(new GeoPoint2D(u, l.StartPoint.z), new GeoPoint2D(u, l.EndPoint.z)));
                }
            }
            else if (crvunit is Ellipse)
            {
                Ellipse e = (crvunit as Ellipse);
                if (Precision.SameDirection(GeoVector.ZAxis, e.Plane.Normal, true))
                {   // es wird immer davon ausgegangen, dass curve sehr nahe am Zylinder liegt, also aus einem Schnitt
                    // oder einer anderen Berechnung kommt. Es wird auch erwartet, dass ein Bogen nicht über den Saum geht.
                    bool forward = Math.Sign(e.SweepParameter) == Math.Sign(e.Plane.Normal.z);
                    if (e.IsArc)
                    {
                        double ustart = Math.Atan2(e.StartPoint.y, e.StartPoint.x);
                        if (ustart < 0.0) ustart += 2.0 * Math.PI;
                        double uend = Math.Atan2(e.EndPoint.y, e.EndPoint.x);
                        if (uend < 0.0) uend += 2.0 * Math.PI;
                        if (Math.Abs(e.Center.x) + Math.Abs(e.Center.y) > Precision.eps)
                        {   // The arc lies on the cylinder within the precision, but it is not a circle around the axis:
                            // a boolean operation left the arc of another surface here, which may be curved the other way
                            // round (e.g. the outline of a cylinder touching this one from outside). The sense of rotation
                            // of the arc then says nothing about the direction on this cylinder; the middle point does.
                            GeoPoint m = e.PointAt(0.5);
                            double umiddle = Math.Atan2(m.y, m.x);
                            double toMiddle = umiddle - ustart, toEnd = uend - ustart;
                            while (toMiddle < 0.0) toMiddle += 2.0 * Math.PI;
                            while (toEnd < 0.0) toEnd += 2.0 * Math.PI;
                            forward = toMiddle < toEnd;
                        }
                        // da der Bogen nicht über den Saum gehen darf müsste hier ustart und uend richtig sein
                        // man könnte mit forward checken, was jedoch, wenn nicht richtig?
                        if (!forward && ustart < uend)
                        {
                            // entweder ustart + 2*pi oder uend - 2*pi
                            ustart += 2 * Math.PI;
                        }
                        if (forward && ustart > uend)
                        {
                            uend += 2 * Math.PI; // noch nicht getestet
                        }
                        // Grenzfälle: ustart oder uend liegen auf 0.0 oder 2*pi
                        // dann weiß man nicht ob der Punkt zyklisch richtig ist
                        return AdjustedToDomain(new Line2D(new GeoPoint2D(ustart, e.Center.z), new GeoPoint2D(uend, e.Center.z)));
                    }
                    else
                    {
                        if (forward)
                            return AdjustedToDomain(new Line2D(new GeoPoint2D(0.0, e.Center.z), new GeoPoint2D(2.0 * Math.PI, e.Center.z)));
                        else
                            return AdjustedToDomain(new Line2D(new GeoPoint2D(2.0 * Math.PI, e.Center.z), new GeoPoint2D(0.0, e.Center.z)));
                    }
                }
                else if (Math.Abs(e.Center.x) + Math.Abs(e.Center.y) < Precision.eps && Math.Abs(e.MinorRadius - 1) < Precision.eps)
                {   // a planar section of the cylinder (center on the axis, minor axis the radius) is a sine curve in 2d
                    if (!e.IsClosed && TryProjectEllipticalArc(curve, e) is SineCurve2D arc) return AdjustedToDomain(arc);
                    if (FitSineCurve(curve, e) is SineCurve2D fitted) return AdjustedToDomain(fitted); // also for the closed ellipse
                }
                else
                {
                    // an ellipse on a cylinder is a sine curve in 2d
                    //bool forward = Math.Sign(e.SweepParameter) == Math.Sign(e.Plane.Normal.z);
                    //GeoPoint2D ps0 = PositionOfUnit(e.Center + e.MajorAxis);
                    //GeoPoint2D ps1 = PositionOfUnit(e.Center - e.MajorAxis);
                    //ps1.x = ps0.x + Math.PI;
                    //GeoPoint2D ps2 = new GeoPoint2D(ps1.x + Math.PI / 2, (ps0.y + ps1.y) / 2);
                    //GeoPoint2D pu0 = new GeoPoint2D(Math.PI / 2, 1);
                    //GeoPoint2D pu1 = new GeoPoint2D(3 * Math.PI / 2, -1);
                    //GeoPoint2D pu2 = new GeoPoint2D(2 * Math.PI, 0);
                    //ModOp2D fromUnit = ModOp2D.Fit(new GeoPoint2D[] { pu0, pu1, pu2 }, new GeoPoint2D[] { ps0, ps1, ps2 }, true);
                    //ModOp2D toUnit = fromUnit.GetInverse();
                    //double ustart = (toUnit * PositionOf(curve.StartPoint)).x;
                    //double uend = (toUnit * PositionOf(curve.EndPoint)).x;
                    //if (!forward)
                    //{
                    //    double tmp = ustart;
                    //    ustart = uend;
                    //    uend = tmp;
                    //}
                    //if (uend < ustart) uend += Math.PI * 2;
                    //// ustart + 0 * udiff == umin -> ustart = umin
                    //// umin + 1 * udiff = umax -> 
                    //SineCurve2D sc2d = new SineCurve2D(ustart, uend - ustart, fromUnit);
                    // if (!forward) sc2d.Reverse();


                    // The above code assumes the correct orientation of the ellipse axis. This may not be the case in some situations. (STEP import!, e.g. 3590_E10_NN_FUNZIONA.stp)
                    // So we try to find a sine curve, which is scaled in y and moved in x and y by providing 3 points and two deltas for the sine parameter u.
                    // For 3 points on the curve (start, middle, end) we have two parameter deltas: "a" and "b"
                    // Wolfram Alpha: solve [(Sin(x+a)-Sin(x))*d = (Sin(x+b)-Sin(x))*c, {x}] yields: (substitute u for x, x is the unknown in Wolfram Alpha)
                    // x = -cos^(-1)(-(-d cos(a) + c cos(b) - c + d)/sqrt(-2 c d sin(a) sin(b) - 2 c d cos(a) cos(b) + 2 c d cos(a) + d^2 sin^2(a) + d^2 cos^2(a) - 2 d^2 cos(a) + c^2 sin^2(b) + c^2 cos^2(b) - 2 c^2 cos(b) + 2 c d cos(b) + c^2 - 2 c d + d^2))
                    // x = cos^(-1)(-(-d cos(a) + c cos(b) - c + d)/sqrt(-2 c d sin(a) sin(b) - 2 c d cos(a) cos(b) + 2 c d cos(a) + d^2 sin^2(a) + d^2 cos^2(a) - 2 d^2 cos(a) + c^2 sin^2(b) + c^2 cos^2(b) - 2 c^2 cos(b) + 2 c d cos(b) + c^2 - 2 c d + d^2))
                    // x = -cos^(-1)((-d cos(a) + c cos(b) - c + d)/sqrt(-2 c d sin(a) sin(b) - 2 c d cos(a) cos(b) + 2 c d cos(a) + d^2 sin^2(a) + d^2 cos^2(a) - 2 d^2 cos(a) + c^2 sin^2(b) + c^2 cos^2(b) - 2 c^2 cos(b) + 2 c d cos(b) + c^2 - 2 c d + d^2))
                    // x = cos^(-1)((-d cos(a) + c cos(b) - c + d)/sqrt(-2 c d sin(a) sin(b) - 2 c d cos(a) cos(b) + 2 c d cos(a) + d^2 sin^2(a) + d^2 cos^2(a) - 2 d^2 cos(a) + c^2 sin^2(b) + c^2 cos^2(b) - 2 c^2 cos(b) + 2 c d cos(b) + c^2 - 2 c d + d^2))
                    // (all roots are the same)
                    // this method can be used when 3 points are known and the deltas of their u-parameters are also known

                    if (TryProjectEllipticalArc(curve, e) is SineCurve2D res) return AdjustedToDomain(res);
                }
            }
            return base.GetProjectedCurve(curve, precision);
        }
        /// <inheritdoc/>
        public override ModOp2D ReverseOrientation()
        {
            parallelepipedHull = null;
            toCylinder = toCylinder * new ModOp(-1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0); // umkehrung von x
            toUnit = toCylinder.GetInverse();
            return new ModOp2D(-1, 0, Math.PI, 0, 1, 0);
        }
        /// <inheritdoc/>
        public override bool HitTest(BoundingBox cube, double umin, double umax, double vmin, double vmax)
        {
            throw new NotImplementedException("HitTest must be implemented");
        }
        /// <summary>
        /// Overrides <see cref="CADability.GeoObject.ISurfaceImpl.HitTest (BoundingBox, out GeoPoint2D)"/>: true, when the
        /// unbounded cylinder passes through <paramref name="bc"/>. <paramref name="uv"/> is then the position of a point of the
        /// cylinder inside <paramref name="bc"/>.
        /// <para>
        /// In the system of the unit cylinder (toUnit) the box is a parallelepiped K and the cylinder is r == 1, where r is the
        /// distance from the z-axis. K is convex and connected, so the cylinder passes through K exactly when the smallest r in K
        /// is at most 1 and the largest is at least 1. The largest r is at a corner, because r is a convex function. The smallest r
        /// is 0, when the axis passes through the box, otherwise it is on an edge of K: the outline of the projection of K onto
        /// the xy-plane consists of projected edges. An edge may enter and leave the cylinder while both of its ends are outside,
        /// which the former implementation missed: it only looked at edges with their ends on different sides.
        /// </para>
        /// <para>
        /// This is called for many boxes when the faces are sorted into an octtree (Face.HitBoundingBox), so the cheap cases
        /// come first and nothing is allocated.
        /// </para>
        /// </summary>
        public override unsafe bool HitTest(BoundingBox bc, out GeoPoint2D uv)
        {
            uv = GeoPoint2D.Origin;
            // the edges of the box in the unit system
            double wx = bc.Xmax - bc.Xmin, wy = bc.Ymax - bc.Ymin, wz = bc.Zmax - bc.Zmin;
            GeoVector ux = toUnit * GeoVector.XAxis, uy = toUnit * GeoVector.YAxis, uz = toUnit * GeoVector.ZAxis;
            // f bounds how much a distance in the world grows in the xy-plane of the unit system (the Frobenius norm of the rows
            // of toUnit which give x and y)
            double f = Math.Sqrt(ux.x * ux.x + ux.y * ux.y + uy.x * uy.x + uy.y * uy.y + uz.x * uz.x + uz.y * uz.y);
            // Precision.eps in the unit system. A box which only touches the cylinder counts as a hit: a wrong hit only costs a
            // little time in the octtree, a missed one loses a face
            double tol = Precision.eps * f;
            double rMin = 1.0 - tol, rMax = 1.0 + tol;

            // 0. a sphere around the box: most boxes of an octtree are far away from the cylinder or deep inside
            GeoPoint center = toUnit * new GeoPoint((bc.Xmin + bc.Xmax) / 2.0, (bc.Ymin + bc.Ymax) / 2.0, (bc.Zmin + bc.Zmax) / 2.0);
            double centerR = Math.Sqrt(center.x * center.x + center.y * center.y);
            double radius = f * Math.Sqrt(wx * wx + wy * wy + wz * wz) / 2.0;
            if (centerR - radius > rMax || centerR + radius < rMin) return false;

            // the corners in the unit system: corner i is at the maximum in x, y or z, when bit 0, 1 or 2 of i is set
            GeoPoint c0 = toUnit * new GeoPoint(bc.Xmin, bc.Ymin, bc.Zmin);
            GeoVector ex = wx * ux;
            GeoVector ey = wy * uy;
            GeoVector ez = wz * uz;
            double* x = stackalloc double[8];
            double* y = stackalloc double[8];
            double* z = stackalloc double[8];
            double maxR2 = -1.0;
            int farthest = 0;
            for (int i = 0; i < 8; ++i)
            {
                x[i] = c0.x; y[i] = c0.y; z[i] = c0.z;
                if ((i & 1) != 0) { x[i] += ex.x; y[i] += ex.y; z[i] += ex.z; }
                if ((i & 2) != 0) { x[i] += ey.x; y[i] += ey.y; z[i] += ey.z; }
                if ((i & 4) != 0) { x[i] += ez.x; y[i] += ez.y; z[i] += ez.z; }
                double r2 = x[i] * x[i] + y[i] * y[i];
                if (r2 > maxR2)
                {
                    maxR2 = r2;
                    farthest = i;
                }
            }
            // 1. the whole box is inside the cylinder
            if (maxR2 < rMin * rMin) return false;

            // 2. the point of the box closest to the axis: on the axis, when the axis passes through the box, otherwise on an edge
            double ax, ay, az; // this point in the unit system
            if (UnitBox.LinePassesThrough(Location, Axis, bc, Precision.eps, out double s))
            {
                ax = 0.0; ay = 0.0; az = s; // s is the z coordinate in the unit system
            }
            else
            {
                double minR2 = double.MaxValue;
                ax = ay = az = 0.0;
                for (int i = 0; i < 8; ++i)
                {
                    for (int bit = 1; bit < 8; bit <<= 1)
                    {
                        if ((i & bit) != 0) continue; // each edge once: from the corner without the bit to the one with it
                        int j = i | bit;
                        double dx = x[j] - x[i], dy = y[j] - y[i];
                        double len2 = dx * dx + dy * dy;
                        // the closest point to the origin on the projected edge
                        double t = len2 > 0.0 ? -(x[i] * dx + y[i] * dy) / len2 : 0.0;
                        if (t < 0.0) t = 0.0;
                        else if (t > 1.0) t = 1.0;
                        double px = x[i] + t * dx, py = y[i] + t * dy;
                        double r2 = px * px + py * py;
                        if (r2 < minR2)
                        {
                            minR2 = r2;
                            ax = px; ay = py; az = z[i] + t * (z[j] - z[i]);
                        }
                    }
                }
                // 3. the whole box is outside of the cylinder, also when the axis is close
                if (minR2 > rMax * rMax) return false;
            }

            // 4. a hit: the segment from the closest point to the farthest corner lies in the box and crosses r == 1. Solve
            // |a + t*(f - a)|^2 == 1 in the xy-plane: A*t^2 + 2*B*t + C == 0 with C <= 0 (within the tolerance)
            double fx = x[farthest] - ax, fy = y[farthest] - ay, fz = z[farthest] - az;
            double A = fx * fx + fy * fy;
            double B = ax * fx + ay * fy;
            double C = ax * ax + ay * ay - 1.0;
            double tHit;
            double discriminant = B * B - A * C;
            if (A > 0.0 && discriminant >= 0.0) tHit = (-B + Math.Sqrt(discriminant)) / A;
            else tHit = Math.Abs(C) <= Math.Abs(maxR2 - 1.0) ? 0.0 : 1.0; // only touching, within the tolerance
            if (tHit < 0.0) tHit = 0.0;
            else if (tHit > 1.0) tHit = 1.0;
            uv = PositionOf(toCylinder * new GeoPoint(ax + tHit * fx, ay + tHit * fy, az + tHit * fz));
            return true;
        }
        /// <inheritdoc/>
        public override bool Oriented
        {
            get
            {
                return true;
            }
        }
        /// <inheritdoc/>
        public override double Orientation(GeoPoint p)
        {
            GeoPoint q = toUnit * p;
            return (q.x * q.x + q.y * q.y - 1);
        }
        /// <inheritdoc/>
        public override bool SameGeometry(BoundingRect thisBounds, ISurface other, BoundingRect otherBounds, double precision, out ModOp2D firstToSecond)
        {
            firstToSecond = ModOp2D.Null;
            if (other is CylindricalSurface)
            {
                CylindricalSurface othercylinder = other as CylindricalSurface;
                // the precision passed in, like the other surfaces: with Precision.eps, two cylinders whose radii differ by 1e-6 were
                // different for a boolean operation with a precision of 3e-5, which then found no intersection curve of them (#400)
                double prec = precision > 0.0 ? precision : Precision.eps;
                if (Math.Abs(XAxis.Length - othercylinder.XAxis.Length) < prec &&
                Math.Abs(YAxis.Length - othercylinder.YAxis.Length) < prec &&
                Precision.SameDirection(ZAxis, othercylinder.ZAxis, false) &&
                Geometry.DistPL(othercylinder.Location, Location, ZAxis) < prec)
                {
                    GeoPoint2D[] src = new GeoPoint2D[3];
                    GeoPoint2D[] dst = new GeoPoint2D[3];
                    src[0] = GeoPoint2D.Origin;
                    src[1] = new GeoPoint2D(1.0, 0.0);
                    src[2] = new GeoPoint2D(0.0, 1.0);
                    for (int i = 0; i < 3; ++i)
                    {
                        dst[i] = othercylinder.PositionOf(PointAt(src[i]));
                    }
                    for (int i = 0; i < 3; ++i)
                    {
                        SurfaceHelper.AdjustPeriodic(othercylinder, otherBounds, ref dst[i]);
                    }
                    if (dst[1].x - dst[0].x > Math.PI) dst[1].x -= Math.PI * 2.0;
                    if (dst[1].x - dst[0].x < -Math.PI) dst[1].x += Math.PI * 2.0;

                    // firstToSecond = ModOp2D.Translate(dx, dst[0].y) * ModOp2D.Scale(1.0, src[2].y - src[0].y);
                    firstToSecond = ModOp2D.Fit(src, dst, true); // für den Fall, dass die Z-Achse gegenläufig ist, braucht man dieses und nicht die Zeile vorher

                    //GeoPoint2D cnt = other.PositionOf(PointAt(thisBounds.GetCenter()));
                    //GeoPoint2D cnt2 = firstToSecond * thisBounds.GetCenter();
                    //double obx = (otherBounds.Left + otherBounds.Right) / 2.0;
                    //if (Math.Abs(obx - cnt2.x) > Math.Abs(obx - (cnt2.x + Math.PI * 2))) firstToSecond = ModOp2D.Translate(Math.PI * 2.0, 0) * firstToSecond;
                    //if (Math.Abs(obx - cnt2.x) > Math.Abs(obx - (cnt2.x - Math.PI * 2))) firstToSecond = ModOp2D.Translate(-Math.PI * 2.0, 0) * firstToSecond;
                    if (firstToSecond[0, 2] > Math.PI) firstToSecond[0, 2] = firstToSecond[0, 2] - 2.0 * Math.PI;
                    if (firstToSecond[0, 2] < -Math.PI) firstToSecond[0, 2] = firstToSecond[0, 2] + 2.0 * Math.PI;
                    return true;
                }
                return false;
            }
            // sonst die allgemeine Überprüfung
            return base.SameGeometry(thisBounds, other, otherBounds, precision, out firstToSecond);
        }
        /// <inheritdoc/>
        public override double IsParallel(BoundingRect thisBounds, ISurface other, BoundingRect otherBounds)
        {
            if (other is ICylinder c)
            {
                if (c.Axis.SameGeometry((this as ICylinder).Axis))
                {
                    return Math.Abs(Math.Abs((this as ICylinder).Radius) - Math.Abs(c.Radius));
                }
            }
            return double.MaxValue;
        }

        /// <inheritdoc/>
        public override Polynom GetImplicitPolynomial()
        {
            if (implicitPolynomial == null)
            {
                GeoVector zNormed = ZAxis.Normalized;
                PolynomVector x = zNormed ^ (new GeoVector(Location.x, Location.y, Location.z) - PolynomVector.xyz);
                implicitPolynomial = (x * x) - XAxis * XAxis;
                // we need to scale the implicit polynomial so that it yields the true distance to the surface
                GeoPoint p = Location + XAxis + XAxis.Normalized; // a point outside the cylinder with distance 1
                double d = implicitPolynomial.Eval(p); // this should be 1 when the polynomial is normalized
                if ((XAxis ^ YAxis) * ZAxis < 0) d = -d; // inverse oriented cylinder
                implicitPolynomial = (1 / d) * implicitPolynomial; // normalize the polynomial
            }
            return implicitPolynomial;
        }
        /// <inheritdoc/>
        public override GeoPoint2D[] GetExtrema()
        {
            return new GeoPoint2D[0];
        }
        /// <inheritdoc/>
        public override ICurve FixedU(double u, double vmin, double vmax)
        {
            Line l = Line.Construct();
            l.SetTwoPoints(PointAt(new GeoPoint2D(u, vmin)), PointAt(new GeoPoint2D(u, vmax)));
            return l;
        }
        /// <inheritdoc/>
        public override ICurve FixedV(double v, double umin, double umax)
        {
            Ellipse e = Ellipse.Construct();
            e.SetCirclePlaneCenterRadius(new Plane(Plane.XYPlane, v), new GeoPoint(0, 0, v), 1.0);
            e.StartParameter = umin;
            e.SweepParameter = umax - umin;
            e.Modify(toCylinder);
            return e;
        }
        /// <inheritdoc/>
        public override ISurface GetNonPeriodicSurface(ICurve[] orientedCurves)
        {
            CylindricalSurfaceNP res = new CylindricalSurfaceNP(Location, RadiusX, ZAxis, toUnit.Determinant > 0, orientedCurves);
            return res;
        }
        /// <inheritdoc/>
        public override CADability.GeoObject.RuledSurfaceMode IsRuled
        {
            get
            {
                return RuledSurfaceMode.ruledInV;
            }
        }
        /// <inheritdoc/>
        public override double MaxDist(GeoPoint2D sp, GeoPoint2D ep, out GeoPoint2D mp)
        {
            mp = new GeoPoint2D(sp, ep);
            return Geometry.DistPL(PointAt(mp), PointAt(sp), PointAt(ep));
        }
        /// <inheritdoc/>
        public override int GetExtremePositions(BoundingRect thisBounds, ISurface other, BoundingRect otherBounds, out List<Tuple<double, double, double, double>> extremePositions)
        {
            switch (other)
            {
                case PlaneSurface ps:
                    {
                        other.GetExtremePositions(otherBounds, this, thisBounds, out extremePositions);
                        if (extremePositions != null)
                        {
                            for (int i = 0; i < extremePositions.Count; i++)
                            {
                                extremePositions[i] = new Tuple<double, double, double, double>(extremePositions[i].Item3, extremePositions[i].Item4, extremePositions[i].Item1, extremePositions[i].Item2);
                            }
                            return extremePositions.Count;
                        }
                        return 0;
                    }
                case CylindricalSurface cs:
                    {
                        extremePositions = new List<Tuple<double, double, double, double>>();
                        if (!Precision.SameDirection(ZAxis, cs.ZAxis, false))
                        {
                            Geometry.DistLL(Location, ZAxis, cs.Location, cs.ZAxis, out double par1, out double par2);
                            if (par1 >= thisBounds.Bottom && par1 <= thisBounds.Top) extremePositions.Add(new Tuple<double, double, double, double>(double.NaN, par1, double.NaN, double.NaN));
                            if (par2 >= otherBounds.Bottom && par2 <= otherBounds.Top) extremePositions.Add(new Tuple<double, double, double, double>(double.NaN, double.NaN, double.NaN, par2));
                            // these are fixed u curves (circles) on both cylinders
                        }
                        return extremePositions.Count;
                    }
                case ConicalSurface cos:
                    {
                        extremePositions = new List<Tuple<double, double, double, double>>();
                        if (!Precision.SameDirection(ZAxis, cos.ZAxis, false))
                        {
                            Geometry.DistLL(Location, ZAxis, cos.Location, cos.ZAxis, out double par1, out double par2);
                            GeoPoint cp = Location + par1 * ZAxis; // point on the cylinder axis closest to cone axis
                            GeoPoint2D[] fpOnCone = cos.PerpendicularFoot(cp); // perpendicular from this point onto the cone
                            for (int i = 0; i < fpOnCone.Length; i++)
                            {
                                SurfaceHelper.AdjustPeriodic(cos, otherBounds, ref fpOnCone[i]);
                                if (otherBounds.Contains(fpOnCone[i])) extremePositions.Add(new Tuple<double, double, double, double>(double.NaN, double.NaN, fpOnCone[i].x, fpOnCone[i].y));
                            }
                            if (par1 >= thisBounds.Bottom && par1 <= thisBounds.Top) extremePositions.Add(new Tuple<double, double, double, double>(double.NaN, par1, double.NaN, double.NaN));
                        }
                        return extremePositions.Count;
                    }
                case SphericalSurface ss:
                    {
                        GeoPoint fp = Geometry.DropPL(ss.Location, this.Location, this.ZAxis);
                        GeoVector ldir = fp - ss.Location;
                        extremePositions = new List<Tuple<double, double, double, double>>();
                        if (Precision.IsNullVector(ldir))
                        {
                            return 0; // sphere and cylinder have the same axis
                        }
                        GeoPoint2D[] ip = ss.GetLineIntersection(ss.Location, fp - ss.Location);
                        for (int i = 0; i < ip.Length; i++)
                        {
                            SurfaceHelper.AdjustPeriodic(ss, otherBounds, ref ip[i]);
                            if (otherBounds.Contains(ip[i])) extremePositions.Add(new Tuple<double, double, double, double>(double.NaN, double.NaN, ip[i].x, ip[i].y));
                        }
                        return extremePositions.Count;
                    }
                case ToroidalSurface ts:
                    {
                        GeoPoint[] fp = Geometry.CircleLinePerpDist(ts.GetAxisEllipse(), Location, ZAxis); // fp are points on the axis-circle of the torus
                        extremePositions = new List<Tuple<double, double, double, double>>();
                        for (int i = 0; i < fp.Length; i++)
                        {
                            GeoPoint2D uv = ts.PositionOf(fp[i]);
                            SurfaceHelper.AdjustPeriodic(ts, otherBounds, ref uv); // use small circles of the torus
                            if (otherBounds.Left <= uv.x && otherBounds.Right >= uv.x) extremePositions.Add(new Tuple<double, double, double, double>(double.NaN, double.NaN, uv.x, double.NaN));
                            uv = PositionOf(fp[i]); // on this cylinder
                            if (thisBounds.Contains(uv)) extremePositions.Add(new Tuple<double, double, double, double>(double.NaN, uv.y, double.NaN, double.NaN));
                        }
                        return extremePositions.Count;
                    }
            }
            // otherwise: boxedsurface
            extremePositions = null;
            return -1; // means: no implementation for this combination
        }
        /// <inheritdoc/>
        public override bool IsExtruded(GeoVector direction)
        {
            return Precision.SameDirection(Axis, direction, false);
        }
        /// <inheritdoc/>
        public override bool IsRotated(Axis rotationAxis)
        {
            return Precision.SameDirection(Axis, rotationAxis.Direction, false);
        }

        #endregion
        #region ISerializable Members
        /// <summary>
        /// Constructor for the legacy binary deserialization (<see cref="System.Runtime.Serialization.ISerializable"/>).
        /// </summary>
        /// <param name="info">The serialized data</param>
        /// <param name="context">The source of the deserialization</param>
        protected CylindricalSurface(SerializationInfo info, StreamingContext context) : base()
        {
            toCylinder = (ModOp)info.GetValue("ToCylinder", typeof(ModOp));
            toUnit = toCylinder.GetInverse(); // das ist ein struct, also schon eingelesen
                                              // OnDeserialization kommt manchmal zu spät
        }
        /// <summary>
        /// Writes the data of this object for the legacy binary serialization (<see cref="System.Runtime.Serialization.ISerializable"/>).
        /// Files are written in the JSON format (<see cref="IJsonSerialize"/>) now; the binary format is still read.
        /// </summary>
        /// <param name="info">receives the data</param>
        /// <param name="context">the destination of the serialization</param>
        void ISerializable.GetObjectData(SerializationInfo info, StreamingContext context)
        {
            info.AddValue("ToCylinder", toCylinder, typeof(ModOp));
        }
        #endregion
        #region IDeserializationCallback Members
        /// <summary>
        /// Implements <see cref="IDeserializationCallback.OnDeserialization(object)"/> for the legacy binary deserialization: recomputes
        /// the cached inverse transformation after all fields have been read.
        /// </summary>
        /// <param name="sender">Not used</param>
        public void OnDeserialization(object sender)
        {
            toUnit = toCylinder.GetInverse();
        }
        #endregion
        /// <inheritdoc/>
        public override IPropertyEntry GetPropertyEntry(IFrame frame)
        {
            List<IPropertyEntry> se = new List<IPropertyEntry>();
            GeoPointProperty location = new GeoPointProperty(frame, "CylindricalSurface.Location");
            location.ReadOnly = true;
            location.OnGetValue = () => toCylinder * GeoPoint.Origin;
            se.Add(location);
            GeoVectorProperty dirX = new GeoVectorProperty(frame, "CylindricalSurface.DirectionX");
            dirX.ReadOnly = true;
            dirX.IsAngle = false;
            dirX.OnGetValue = () => toCylinder * GeoVector.XAxis;
            se.Add(dirX);
            GeoVectorProperty dirY = new GeoVectorProperty(frame, "CylindricalSurface.DirectionY");
            dirY.ReadOnly = true;
            dirY.IsAngle = false;
            dirY.OnGetValue = () => toCylinder * GeoVector.YAxis;
            se.Add(dirY);
            if (Precision.IsEqual(RadiusX, RadiusY))
            {
                DoubleProperty radius = new DoubleProperty(frame, "CylindricalSurface.Radius");
                radius.ReadOnly = true;
                radius.SetDouble(RadiusX);
                radius.OnGetValue = () => RadiusX;
                se.Add(radius);
            }
            return new GroupProperty("CylindricalSurface", se.ToArray());
        }

        /// <summary>
        /// This surface is a round cylinder, not an elliptical cylinder
        /// </summary>
        public bool IsRealCylinder => Math.Abs(XAxis.Length - YAxis.Length) < Precision.eps;

        #region ISurfaceOfRevolution Members
        Axis ISurfaceOfRevolution.Axis
        {
            get
            {
                return new Axis(Location, Axis);
            }
        }
        ICurve ISurfaceOfRevolution.Curve
        {
            get
            {
                return Line.MakeLine(PointAt(new GeoPoint2D(0.0, 0.0)), PointAt(new GeoPoint2D(0.0, 1.0)));
            }
        }
        #endregion
        #region ISurfaceOf(Arc)Extrusion
        ICurve ISurfaceOfExtrusion.Axis(BoundingRect domain)
        {
            return Line.TwoPoints(Location + domain.Bottom * ZAxis, Location + domain.Top * ZAxis);
        }
        bool ISurfaceOfExtrusion.ModifyAxis(GeoPoint throughPoint)
        {
            GeoPoint onAxis = Geometry.DropPL(throughPoint, Location, ZAxis);
            this.Modify(ModOp.Translate(throughPoint - onAxis));
            return true;
        }
        IOrientation ISurfaceOfExtrusion.Orientation => throw new NotImplementedException();
        ICurve ISurfaceOfExtrusion.ExtrudedCurve => !HasDomain ?
            FixedV(0.0, 0.0, Math.PI) : FixedV(0.0, domain.Left, domain.Right);

        double ISurfaceOfArcExtrusion.Radius
        {
            get
            {
                return XAxis.Length;
            }
            set
            {
                GeoVector directionx = value * XAxis.Normalized;
                GeoVector directiony = value * YAxis.Normalized;
                ModOp m1 = ModOp.Fit(new GeoVector[] { GeoVector.XAxis, GeoVector.YAxis, GeoVector.ZAxis },
                    new GeoVector[] { directionx, directiony, ZAxis });
                ModOp m2 = ModOp.Translate(Location.x, Location.y, Location.z);
                toCylinder = m2 * m1;
                toUnit = toCylinder.GetInverse();
            }
        }

        bool ISurfaceOfExtrusion.ExtrusionDirectionIsV => true;
        #endregion
        /// <summary>
        /// True when the normal of the surface points away from the axis (<see cref="XAxis"/>, <see cref="YAxis"/> and <see cref="ZAxis"/>
        /// form a right handed system), false when it points towards the axis, as it does for the surface of a hole.
        /// </summary>
        public bool OutwardOriented => toCylinder.Determinant > 0;

        Axis ICylinder.Axis
        {
            get => new Axis(Location, ZAxis);
            set
            {
                throw new NotImplementedException();
            }
        }

        double ISurfaceWithRadius.Radius
        {
            get => RadiusX;
            set
            {
                double f = value / RadiusX;
                ModOp m = ModOp.Scale(f);
                toCylinder = toCylinder * m;
                toUnit = toCylinder.GetInverse();
            }
        }
        bool ISurfaceWithRadius.IsModifiable => true;

        int IExportStep.Export(ExportStep export, bool topLevel)
        {
            //CYLINDRICAL_SURFACE
            int ax = export.WriteAxis2Placement3d(Location, Axis, XAxis);
            int res = export.WriteDefinition("CYLINDRICAL_SURFACE('',#" + ax.ToString() + "," + export.ToString(RadiusX) + ")");
            if (toCylinder.Determinant < 0) return -res; // the normal vector points to the inside, STEP only knows cylindrical surfaces with outside pointing normals, 
                                                         // the sign of the result holds the orientation information
            else return res;
        }

        /// <summary>
        /// Empty constructor for the JSON deserialization (<see cref="IJsonSerialize"/>); the data is set by <see cref="SetObjectData(IJsonReadData)"/>.
        /// </summary>
        protected CylindricalSurface() : base(null)
        {
            // empty constructor for Json
        }
        /// <summary>
        /// Writes the data of this surface for the JSON serialization (<see cref="IJsonSerialize"/>).
        /// </summary>
        /// <param name="data">Receives the data</param>
        public void GetObjectData(IJsonWriteData data)
        {
            data.AddProperty("ToCylinder", toCylinder);
        }

        /// <summary>
        /// Restores this surface from the JSON data written by <see cref="GetObjectData(IJsonWriteData)"/> (<see cref="IJsonSerialize"/>).
        /// </summary>
        /// <param name="data">The data to read</param>
        public void SetObjectData(IJsonReadData data)
        {
            toCylinder = data.GetProperty<ModOp>("ToCylinder");
            toUnit = toCylinder.GetInverse();
        }
    }
}
