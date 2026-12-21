using CADability.Curve2D;
using CADability.UserInterface;
using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace CADability.GeoObject
{
    /// <summary>
    /// The surface at a constant distance from another surface: the point at (u, v) is the point of <see cref="BaseSurface"/>
    /// at (u, v) moved by <see cref="Offset"/> along the normal of the base surface, so both surfaces share the same parameter
    /// space. <see cref="ISurface.GetOffsetSurface(double)"/> returns it for surfaces that have no exact offset of their own
    /// kind, and the STEP import creates it for OFFSET_SURFACE entities. Derivatives are computed from the derivatives of the
    /// base surface; where the base surface is curved more strongly than the offset (radius of curvature below the offset)
    /// the offset surface is singular.
    /// </summary>
    [Serializable()]
    public class OffsetSurface : ISurfaceImpl, ISerializable, IExportStep
    {
        private ISurface baseSurface;
        private double offset;
        double umin, umax, vmin, vmax; // nur zur Kommunikation mit OCas nötig
        /// <summary>
        /// Creates the offset of <paramref name="baseSurface"/> at the distance <paramref name="offset"/>.
        /// </summary>
        /// <param name="baseSurface">the surface to offset; it is used as it is, not copied</param>
        /// <param name="offset">the distance along the normal of the base surface; negative values offset against the normal</param>
        /// <param name="domain">the rectangle in parameter space that is actually used, if known; it helps methods that need to sample the surface</param>
        public OffsetSurface(ISurface baseSurface, double offset, BoundingRect? domain = null) : base(domain)
        {
            this.baseSurface = baseSurface;
            this.offset = offset;
            baseSurface.GetNaturalBounds(out umin, out umax, out vmin, out vmax);
        }
        /// <summary>
        /// The surface this surface is the offset of.
        /// </summary>
        public ISurface BaseSurface
        {
            get
            {
                return baseSurface;
            }
        }
        /// <summary>
        /// The distance between the base surface and this surface, measured along the normal of the base surface; negative when
        /// this surface lies on the back side of the base surface.
        /// </summary>
        public double Offset
        {
            get
            {
                return offset;
            }
        }
        /// <summary>
        /// The iso curve of an <see cref="OffsetSurface"/>: the curve at a fixed u (or fixed v) parameter. The curve parameter
        /// 0..1 runs linear from pstart to pend on the free surface parameter; pstart is greater than pend when the curve
        /// is reversed. Point and derivative are taken from the offset surface itself, not from the iso curve of the base
        /// surface: the latter is the curve this one is parallel to, but its points and its direction are different.
        /// The offset surface is a copy of its own, which is never changed in place (see <see cref="Modify"/>): the surface
        /// of a face is changed in place, e.g. <see cref="ReverseOrientation"/> of a ruled surface inverts u, and the
        /// edges of the face keep their 3d curves. A curve sharing that surface would then describe a different curve.
        /// </summary>
        [Serializable]
        class FixedCurve : GeneralCurve, ISerializable
        {
            // the offset surface, or the surface it became by a modification which is not isogonal (see Modify), e.g. a NurbsSurface
            ISurface offsetSurface;
            bool fixedU; // true: u is fixed and the curve runs along v, false: v is fixed and the curve runs along u
            double param; // the fixed parameter
            double pstart, pend; // the free parameter at the start and at the end of the curve
            public FixedCurve(ISurface offsetSurface, double param, double pstart, double pend, bool fixedU)
            {
                this.fixedU = fixedU;
                this.offsetSurface = offsetSurface;
                this.param = param;
                this.pstart = pstart;
                this.pend = pend;
            }
            private GeoPoint2D UvAt(double position)
            {
                double p = pstart + position * (pend - pstart);
                if (fixedU) return new GeoPoint2D(param, p);
                else return new GeoPoint2D(p, param);
            }
            protected override double[] GetBasePoints()
            {   // the iso curve of the base surface knows where its curvature changes (e.g. the knots of a spline),
                // the offset curve changes at the same parameters. The base curve runs from the smaller to the greater
                // parameter, linear in the free surface parameter like this curve.
                double pmin = Math.Min(pstart, pend), pmax = Math.Max(pstart, pend);
                List<double> res = new List<double>();
                if (pmax > pmin)
                {
                    try
                    {
                        // the iso curve of the base surface, or of the surface itself after a modification which is not isogonal
                        ISurface isoSource = offsetSurface is OffsetSurface os ? os.baseSurface : offsetSurface;
                        ICurve baseCurve = fixedU ? isoSource.FixedU(param, pmin, pmax) : isoSource.FixedV(param, pmin, pmax);
                        double[] sp = baseCurve?.GetSavePositions();
                        if (sp != null)
                        {
                            foreach (double s in sp)
                            {
                                if (s > 0.0 && s < 1.0) res.Add(pstart < pend ? s : 1.0 - s);
                            }
                        }
                    }
                    catch (NotImplementedException) { }
                    catch (ApplicationException) { }
                }
                res.Sort();
                res.Insert(0, 0.0);
                res.Add(1.0);
                for (int i = res.Count - 2; i > 0; --i)
                {   // keep 0 and 1, drop inner positions too close to their neighbour
                    if (res[i] - res[i - 1] < 1e-3 || res[i + 1] - res[i] < 1e-3) res.RemoveAt(i);
                }
                while (res.Count < 5)
                {   // refine the longest interval: start and end point alone are too few for the tetrahedron hull
                    int longest = 0;
                    for (int i = 1; i < res.Count - 1; i++) if (res[i + 1] - res[i] > res[longest + 1] - res[longest]) longest = i;
                    res.Insert(longest + 1, (res[longest] + res[longest + 1]) / 2.0);
                }
                return res.ToArray();
            }
            public override GeoVector DirectionAt(double Position)
            {   // d/dPosition of offsetSurface.PointAt(UvAt(Position)): the partial derivative of the offset surface
                // in the free direction, scaled by the length of the parameter interval
                GeoPoint2D uv = UvAt(Position);
                if (fixedU) return (pend - pstart) * offsetSurface.VDirection(uv);
                else return (pend - pstart) * offsetSurface.UDirection(uv);
            }
            public override GeoPoint PointAt(double Position)
            {
                return offsetSurface.PointAt(UvAt(Position));
            }
            public override double Length
            {
                get
                {   // integrate the speed, the TetraederHull estimate of GeneralCurve is too short
                    if (pend == pstart) return 0.0;
                    return ArcLength.FromSpeed(t => DirectionAt(t).Length, 0.0, 1.0, GetBasePoints());
                }
            }
            public override void Reverse()
            {
                double tmp = pstart;
                pstart = pend;
                pend = tmp;
                InvalidateSecondaryData();
            }
            public override ICurve[] Split(double Position)
            {
                if (Position <= 0.0 || Position >= 1.0) return new ICurve[] { Clone() as ICurve };
                double p = pstart + Position * (pend - pstart);
                return new ICurve[] { new FixedCurve(offsetSurface, param, pstart, p, fixedU), new FixedCurve(offsetSurface, param, p, pend, fixedU) };
            }
            public override void Trim(double StartPos, double EndPos)
            {
                double p1 = pstart + StartPos * (pend - pstart);
                double p2 = pstart + EndPos * (pend - pstart);
                pstart = p1;
                pend = p2;
                InvalidateSecondaryData();
            }
            /// <inheritdoc/>
            public override void Modify(ModOp m)
            {   // The curve is defined by the surface. A face modifies its surface with GetModified, which returns a new surface,
                // so the curve must modify its own reference to the surface in the same way, or it stays where it was.
                // The surface is replaced, not changed in place: it may be shared with clones and pieces of this curve.
                // A modification which is not isogonal turns the offset surface into an approximating NurbsSurface (#415).
                offsetSurface = offsetSurface.GetModified(m);
                InvalidateSecondaryData();
            }
            /// <inheritdoc/>
            public override IGeoObject Clone()
            {
                return new FixedCurve(offsetSurface, param, pstart, pend, fixedU);
            }
            /// <inheritdoc/>
            public override void CopyGeometry(IGeoObject ToCopyFrom)
            {
                FixedCurve other = ToCopyFrom as FixedCurve;
                offsetSurface = other.offsetSurface;
                fixedU = other.fixedU;
                param = other.param;
                pstart = other.pstart;
                pend = other.pend;
                InvalidateSecondaryData();
            }
            /// <summary>
            /// The free surface parameter of the point p, in the period closest to <paramref name="near"/>.
            /// </summary>
            private double FreeParameter(GeoPoint p, double near)
            {
                GeoPoint2D uv = offsetSurface.PositionOf(p);
                double res = fixedU ? uv.y : uv.x;
                bool periodic = fixedU ? offsetSurface.IsVPeriodic : offsetSurface.IsUPeriodic;
                if (periodic)
                {
                    double period = fixedU ? offsetSurface.VPeriod : offsetSurface.UPeriod;
                    if (period > 0.0) res += Math.Round((near - res) / period) * period;
                }
                return res;
            }
            public override GeoPoint EndPoint
            {
                get
                {
                    return base.EndPoint;
                }
                set
                {
                    pend = FreeParameter(value, pend);
                    InvalidateSecondaryData();
                }
            }
            public override GeoPoint StartPoint
            {
                get
                {
                    return base.StartPoint;
                }
                set
                {
                    pstart = FreeParameter(value, pstart);
                    InvalidateSecondaryData();
                }
            }

            #region ISerializable Members
            protected FixedCurve(SerializationInfo info, StreamingContext context)
            {   // older files also contain "FixedCurve", the iso curve of the base surface, which is no longer needed
                fixedU = info.GetBoolean("FixedU");
                offsetSurface = info.GetValue("OffsetSurface", typeof(ISurface)) as ISurface;
                param = info.GetDouble("Param");
                pstart = info.GetDouble("Pmin");
                pend = info.GetDouble("Pmax");
            }
            void ISerializable.GetObjectData(SerializationInfo info, StreamingContext context)
            {
                info.AddValue("FixedCurve", IsoCurveForOlderVersions()); // version 1.9.2 needs it to read the file
                info.AddValue("FixedU", fixedU);
                info.AddValue("OffsetSurface", offsetSurface);
                info.AddValue("Param", param);
                info.AddValue("Pmin", pstart);
                info.AddValue("Pmax", pend);
            }
            /// <summary>
            /// The iso curve of the base surface from the start to the end of this curve. Version 1.9.2 kept it and took the
            /// direction and the save positions of this curve from it, so it reads a file only with it. When the base surface
            /// cannot make it, the line from the start to the end point stands in, which is still better than none.
            /// </summary>
            private ICurve IsoCurveForOlderVersions()
            {
                ISurface isoSource = offsetSurface is OffsetSurface os ? os.baseSurface : offsetSurface;
                try
                {
                    ICurve res = fixedU ? isoSource.FixedU(param, pstart, pend) : isoSource.FixedV(param, pstart, pend);
                    if (res != null) return res;
                }
                catch (NotImplementedException) { }
                catch (ApplicationException) { }
                return Line.TwoPoints(StartPoint, EndPoint);
            }
            #endregion
        }
        #region ISurfaceImpl overrides
        /// <inheritdoc/>
        public override void GetNaturalBounds(out double umin, out double umax, out double vmin, out double vmax)
        {
            base.GetNaturalBounds(out umin, out umax, out vmin, out vmax);
            if (umin == double.MinValue || vmin == double.MinValue)
            {
                umin = this.umin; // diese Werte existieren immer (siehe Konstruktoren) Das Problem ist die BoxedSurface, die domain braucht
                umax = this.umax;
                vmin = this.vmin;
                vmax = this.vmax;
                // baseSurface.GetNaturalBounds(out umin, out umax, out vmin, out vmax);
            }
        }
        /// <inheritdoc/>
        public override bool SameGeometry(BoundingRect thisBounds, ISurface other, BoundingRect otherBounds, double precision, out ModOp2D firstToSecond)
        {
            if (other is OffsetSurface)
            {
                OffsetSurface oos = (other as OffsetSurface);
                return baseSurface.SameGeometry(thisBounds, oos.baseSurface, otherBounds, precision, out firstToSecond) && oos.offset == offset;
            }
            return base.SameGeometry(thisBounds, other, otherBounds, precision, out firstToSecond);
        }

        /// <inheritdoc/>
        public override GeoPoint PointAt(GeoPoint2D uv)
        {
            return baseSurface.PointAt(uv) + offset * baseSurface.GetNormal(uv).Normalized;
        }
        /// <inheritdoc/>
        public override GeoVector UDirection(GeoPoint2D uv)
        {
            /* Formula from maxima, syntax:
             * load(vect);
             * f(x,y) := depends([f1,f2,f3],[x,y]);
             * g(x,y) := f(x,y)+c*(diff(f(x,y),x)~diff(f(x,y),y))/((diff(f(x,y),x)~diff(f(x,y),y)).(diff(f(x,y),x)~diff(f(x,y),y)))^0.5;
             * Note: "." means scalarproduct, "~" is crossprodukt, note that x~y~z is x~(y~z) not (x~y)~z
             * diff(g(x,y),x);
             * stringout("file",%);
             * With appropriate substitution you get the formula below.
             */

            GeoVector du, dv, duu, dvv, duv;
            GeoPoint loc;
            baseSurface.Derivative2At(uv, out loc, out du, out dv, out duu, out dvv, out duv);
            GeoVector crop;
            crop = (dv ^ (du ^ dv));
            return -0.5 * offset * (duu * crop + (du * (dv ^ ((duu ^ dv) + (du ^ duv)))) + (du * (duv ^ (du ^ dv)))) / System.Math.Pow((du * crop), 1.5) * (du ^ dv) + offset * ((duu ^ dv) + (du ^ duv)) / System.Math.Pow((du * crop), 0.5) + du;
        }
        /// <inheritdoc/>
        public override GeoVector VDirection(GeoPoint2D uv)
        {
            /* Formula from maxima, syntax:
             * load(vect);
             * f(x,y) := depends([f1,f2,f3],[x,y]);
             * g(x,y) := f(x,y)+c*(diff(f(x,y),x)~diff(f(x,y),y))/((diff(f(x,y),x)~diff(f(x,y),y)).(diff(f(x,y),x)~diff(f(x,y),y)))^0.5;
             * Note: "." means scalarproduct, "~" is crossprodukt, note that x~y~z is x~(y~z) not (x~y)~z
             * diff(g(x,y),y);
             * With appropriate substitution you get the formula below.
             */
            GeoVector du, dv, duu, dvv, duv;
            GeoPoint loc;
            baseSurface.Derivative2At(uv, out loc, out du, out dv, out duu, out dvv, out duv);
            GeoVector crop = dv ^ (du ^ dv);
            return (-0.5 * offset * ((duv * crop) + (du * (dvv ^ (du ^ dv))) + (du * (dv ^ ((duv ^ dv) + (du ^ dvv))))) / System.Math.Pow(du * crop, 1.5) * (du ^ dv)) + (offset / System.Math.Pow(du * crop, 0.5) * ((duv ^ dv) + (du ^ dvv))) + dv;
        }
        /// <inheritdoc/>
        public override GeoVector GetNormal(GeoPoint2D uv)
        {
            return baseSurface.GetNormal(uv); // the normal should be the same, and we would have to handle singularities here
            // return this.UDirection(uv) ^ this.VDirection(uv);
        }
        /// <summary>
        /// Overrides <see cref="ISurfaceImpl.Derivative2At"/>: the point and the first derivatives are those of this offset
        /// surface (<see cref="PointAt"/>, <see cref="UDirection"/>, <see cref="VDirection"/>), not those of the base surface.
        /// The second derivatives are central differences of the first derivatives, which are much less affected by rounding
        /// errors than second differences of points.
        /// </summary>
        public override void Derivative2At(GeoPoint2D uv, out GeoPoint location, out GeoVector du, out GeoVector dv, out GeoVector duu, out GeoVector dvv, out GeoVector duv)
        {
            location = PointAt(uv);
            du = UDirection(uv);
            dv = VDirection(uv);
            BoundingRect bounds = domain;
            double hu = 1e-6, hv = 1e-6;
            if (!bounds.IsEmpty() && !bounds.IsInfinite && bounds.Width > 0.0 && bounds.Height > 0.0)
            {
                hu = 1e-6 * bounds.Width;
                hv = 1e-6 * bounds.Height;
            }
            GeoPoint2D uPlus = new GeoPoint2D(uv.x + hu, uv.y), uMinus = new GeoPoint2D(uv.x - hu, uv.y);
            GeoPoint2D vPlus = new GeoPoint2D(uv.x, uv.y + hv), vMinus = new GeoPoint2D(uv.x, uv.y - hv);
            duu = (1.0 / (2 * hu)) * (UDirection(uPlus) - UDirection(uMinus));
            dvv = (1.0 / (2 * hv)) * (VDirection(vPlus) - VDirection(vMinus));
            duv = 0.5 * ((1.0 / (2 * hv)) * (UDirection(vPlus) - UDirection(vMinus)) + (1.0 / (2 * hu)) * (VDirection(uPlus) - VDirection(uMinus)));
        }
        /// <inheritdoc/>
        public override double[] GetUSingularities()
        {
            return baseSurface.GetUSingularities();
        }
        /// <inheritdoc/>
        public override double[] GetVSingularities()
        {
            return baseSurface.GetVSingularities();
        }
        /// <inheritdoc/>
        public override void GetZMinMax(Projection p, double umin, double umax, double vmin, double vmax, ref double zMin, ref double zMax)
        {
            throw new NotImplementedException("GetZMinMax not implemented");
        }
        /// <inheritdoc/>
        public override ICurve Make3dCurve(ICurve2D curve2d)
        {
            if (curve2d is Curve2DAspect)
            {
                ICurve res = (curve2d as Curve2DAspect).Get3DCurve(this);
                if (res != null) return res;
            }
            if (Curve3dOfProjected<OffsetSurface>(curve2d) is ICurve onThisSurface) return onThisSurface;
            return base.Make3dCurve(curve2d);
        }
        /// <inheritdoc/>
        public override IDualSurfaceCurve[] GetPlaneIntersection(PlaneSurface pl, double umin, double umax, double vmin, double vmax, double precision)
        {
            return base.GetPlaneIntersection(pl, umin, umax, vmin, vmax, precision);
        }
        /// <inheritdoc/>
        public override ISurface Clone()
        {
            OffsetSurface res = new OffsetSurface(baseSurface.Clone(), offset);
            res.umin = umin;
            res.umax = umax;
            res.vmin = vmin;
            res.vmax = vmax;
            res.domain = domain;
            return res;
        }
        /// <inheritdoc/>
        public override void Modify(ModOp m)
        {   // genaugenommen geht eine Modifikation hier nicht, wird aber z.Z. nur zur Translation verwendet
            parallelepipedHull = null;
            if (m.IsOrthogonal)
            {
                baseSurface = baseSurface.GetModified(m);
                offset = m * offset;
            }
            else throw new NotImplementedException("Modify OffsetSurface with non ortogonal Matrix");
        }
        /// <summary>
        /// Returns the modified surface. Under a rotation, reflection or translation, optionally with a uniform scaling, this is
        /// again an offset surface. Under any other modification, e.g. a scaling with different factors along the axes, the image
        /// of an offset surface is no offset surface: its distance to the modified base surface depends on the direction of the
        /// normal. Then the part of the parameter space in which the surface is used (the domain of its face) is approximated by a
        /// <see cref="NurbsSurface"/> in the same (u, v) parametrisation (see <see cref="Approximate"/>), and the modified
        /// approximation is returned, so the 2d curves of the face stay valid.
        /// </summary>
        /// <param name="m">the modification</param>
        /// <returns>the modified surface</returns>
        public override ISurface GetModified(ModOp m)
        {
            if (m.IsIsogonal) return new OffsetSurface(baseSurface.GetModified(m), offset * m.Factor, domain);
            if (UsedBounds(out BoundingRect bounds))
            {   // the approximation is modified, so its deviation is scaled by up to the largest stretch of m
                double[,] a = m.Matrix;
                double stretch = 0.0;
                for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) stretch += a[i, j] * a[i, j];
                stretch = Math.Sqrt(stretch); // the Frobenius norm is at least the largest stretch
                NurbsSurface approximation = Approximate(bounds.Left, bounds.Right, bounds.Bottom, bounds.Top, Precision.eps / Math.Max(stretch, 1.0));
                return approximation.GetModified(m);
            }
            // without a finite part of the parameter space there is nothing to approximate: keep the result of the versions
            // before #415 for a scaling along perpendicular axes, which has the right shape only for a uniform scaling
            if (HasPerpendicularAxes(m)) return new OffsetSurface(baseSurface.GetModified(m), offset * m.Factor, domain);
            throw new NotImplementedException("Modify OffsetSurface without bounds with a non orthogonal matrix");
        }
        /// <summary>
        /// The part of the parameter space in which this surface is used: <see cref="ISurfaceImpl.Domain"/> or the natural
        /// bounds, if they are finite.
        /// </summary>
        private bool UsedBounds(out BoundingRect bounds)
        {
            bounds = domain;
            if (IsFinite(bounds)) return true;
            GetNaturalBounds(out double umin, out double umax, out double vmin, out double vmax);
            bounds = new BoundingRect(umin, vmin, umax, vmax);
            return IsFinite(bounds);
        }
        private static bool IsFinite(BoundingRect r)
        {
            return !r.IsEmpty() && !r.IsInfinite && r.Width > 0.0 && r.Height > 0.0 &&
                r.Left > double.MinValue && r.Right < double.MaxValue && r.Bottom > double.MinValue && r.Top < double.MaxValue;
        }
        /// <summary>
        /// Approximates this surface in the given part of its parameter space by a non rational <see cref="NurbsSurface"/> with
        /// the same parametrisation: the point at (u, v) of the result is (within <paramref name="precision"/>) the point at (u, v)
        /// of this surface. The surface is interpolated by a cubic spline surface through a grid of points, which is refined in
        /// each direction until the points between the grid points are within <paramref name="precision"/>, or up to 256 segments.
        /// </summary>
        /// <param name="umin">the lower bound of u</param>
        /// <param name="umax">the upper bound of u</param>
        /// <param name="vmin">the lower bound of v</param>
        /// <param name="vmax">the upper bound of v</param>
        /// <param name="precision">the maximum distance of the approximation from this surface</param>
        /// <returns>the approximation</returns>
        public override NurbsSurface Approximate(double umin, double umax, double vmin, double vmax, double precision)
        {
            const int maxSegments = 256;
            int nu = 8, nv = 8;
            double g1 = 0.5 - 0.5 / Math.Sqrt(5.0), g2 = 0.5 + 0.5 / Math.Sqrt(5.0);
            double[] checkPositions = new double[] { g1, 0.5, g2 };
            (double, double)[] cellCheckPositions = new (double, double)[] { (g1, g1), (g2, g1), (0.5, 0.5), (g1, g2), (g2, g2) };
            while (true)
            {
                NurbsSurface res = Interpolate(umin, umax, vmin, vmax, nu, nv);
                // The deviation between the grid points: along u, along v and inside the cells. It is checked at the
                // middle and at the inner Gauss-Lobatto points (1 -/+ 1/sqrt(5))/2 of each interval, not at the middle
                // only: a surface which repeats with a period of the grid is on the approximation at all middles.
                double du = 0.0, dv = 0.0, dc = 0.0;
                for (int i = 0; i <= nu; i++)
                {
                    for (int j = 0; j <= nv; j++)
                    {
                        double u0 = umin + i * (umax - umin) / nu, v0 = vmin + j * (vmax - vmin) / nv;
                        if (i < nu)
                        {
                            foreach (double q in checkPositions) du = Math.Max(du, Deviation(u0 + q * (umax - umin) / nu, v0));
                        }
                        if (j < nv)
                        {
                            foreach (double q in checkPositions) dv = Math.Max(dv, Deviation(u0, v0 + q * (vmax - vmin) / nv));
                        }
                        if (i < nu && j < nv)
                        {
                            foreach ((double qu, double qv) in cellCheckPositions) dc = Math.Max(dc, Deviation(u0 + qu * (umax - umin) / nu, v0 + qv * (vmax - vmin) / nv));
                        }
                    }
                }
                double Deviation(double u, double v)
                {
                    GeoPoint2D uv = new GeoPoint2D(u, v);
                    return res.PointAt(uv) | PointAt(uv);
                }
                bool refineU = du > precision || (dc > precision && dv <= precision);
                bool refineV = dv > precision || (dc > precision && du <= precision);
                if (refineU && nu < maxSegments) nu *= 2;
                else refineU = false;
                if (refineV && nv < maxSegments) nv *= 2;
                else refineV = false;
                if (!refineU && !refineV) return res;
            }
        }
        /// <summary>
        /// The cubic spline surface through the points of a grid of <paramref name="nu"/> x <paramref name="nv"/> segments, with
        /// the parameters of the grid points as its parameters (NURBS book A9.4: the rows are interpolated in u, then the poles of
        /// the rows in v).
        /// </summary>
        private NurbsSurface Interpolate(double umin, double umax, double vmin, double vmax, int nu, int nv)
        {
            double[] up = new double[nu + 1];
            for (int i = 0; i <= nu; i++) up[i] = umin + i * (umax - umin) / nu;
            double[] vp = new double[nv + 1];
            for (int j = 0; j <= nv; j++) vp[j] = vmin + j * (vmax - vmin) / nv;
            int udegree = Math.Min(3, nu), vdegree = Math.Min(3, nv);
            GeoPoint[,] rowPoles = null;
            double[] uKnots = null;
            for (int j = 0; j <= nv; j++)
            {
                GeoPoint[] row = new GeoPoint[nu + 1];
                for (int i = 0; i <= nu; i++) row[i] = PointAt(new GeoPoint2D(up[i], vp[j]));
                Nurbs<GeoPoint, GeoPointPole> rowCurve = new Nurbs<GeoPoint, GeoPointPole>(row, up, udegree);
                if (rowPoles == null) rowPoles = new GeoPoint[rowCurve.Poles.Length, nv + 1];
                for (int i = 0; i < rowCurve.Poles.Length; i++) rowPoles[i, j] = rowCurve.Poles[i];
                uKnots = rowCurve.UKnots;
            }
            GeoPoint[,] poles = null;
            double[] vKnots = null;
            for (int i = 0; i < rowPoles.GetLength(0); i++)
            {
                GeoPoint[] column = new GeoPoint[nv + 1];
                for (int j = 0; j <= nv; j++) column[j] = rowPoles[i, j];
                Nurbs<GeoPoint, GeoPointPole> columnCurve = new Nurbs<GeoPoint, GeoPointPole>(column, vp, vdegree);
                if (poles == null) poles = new GeoPoint[rowPoles.GetLength(0), columnCurve.Poles.Length];
                for (int j = 0; j < columnCurve.Poles.Length; j++) poles[i, j] = columnCurve.Poles[j];
                vKnots = columnCurve.UKnots;
            }
            return new NurbsSurface(poles, null, uKnots, vKnots, udegree, vdegree, false, false);
        }
        private static bool HasPerpendicularAxes(ModOp m)
        {
            double[,] a = m.Matrix;
            GeoVector x = new GeoVector(a[0, 0], a[1, 0], a[2, 0]);
            GeoVector y = new GeoVector(a[0, 1], a[1, 1], a[2, 1]);
            GeoVector z = new GeoVector(a[0, 2], a[1, 2], a[2, 2]);
            return Precision.IsPerpendicular(x, y, false) && Precision.IsPerpendicular(x, z, false) && Precision.IsPerpendicular(y, z, false);
        }
        /// <inheritdoc/>
        public override void CopyData(ISurface CopyFrom)
        {
            OffsetSurface cc = CopyFrom as OffsetSurface;
            if (cc != null)
            {
                this.baseSurface = cc.baseSurface.Clone();
                this.offset = cc.offset;
            }
        }
        /// <inheritdoc/>
        public override GeoPoint2D[] GetLineIntersection(GeoPoint startPoint, GeoVector direction)
        {
            return base.GetLineIntersection(startPoint, direction);
        }
        /// <inheritdoc/>
        public override ISurface GetOffsetSurface(double offset)
        {
            return new OffsetSurface(baseSurface.Clone(), this.offset + offset);
        }
        /// <inheritdoc/>
        public override ICurve FixedU(double u, double vmin, double vmax)
        {
            return new FixedCurve(Clone() as OffsetSurface, u, vmin, vmax, true); // vmin > vmax gives the reversed curve
        }
        /// <inheritdoc/>
        public override ICurve FixedV(double u, double umin, double umax)
        {
            return new FixedCurve(Clone() as OffsetSurface, u, umin, umax, false); // umin > umax gives the reversed curve
        }
        /// <inheritdoc/>
        public override bool IsUPeriodic
        {
            get
            {
                return baseSurface.IsUPeriodic;
            }
        }
        /// <inheritdoc/>
        public override bool IsVPeriodic
        {
            get
            {
                return baseSurface.IsVPeriodic;
            }
        }
        /// <inheritdoc/>
        public override double UPeriod => baseSurface.UPeriod;
        /// <inheritdoc/>
        public override double VPeriod => baseSurface.VPeriod;
        /// <inheritdoc/>
        public override RuledSurfaceMode IsRuled
        {
            get
            {
                return baseSurface.IsRuled;
            }
        }
        /// <inheritdoc/>
        public override ModOp2D ReverseOrientation()
        {
            parallelepipedHull = null;
            offset = -offset;
            return baseSurface.ReverseOrientation();
        }
        #endregion
        /// <inheritdoc/>
        public override IPropertyEntry GetPropertyEntry(IFrame frame)
        {
            // to implement:
            return new GroupProperty("OffsetSurface", new IPropertyEntry[0]);
        }
        #region ISerializable Members
        /// <summary>
        /// Constructor for the legacy binary deserialization (<see cref="System.Runtime.Serialization.ISerializable"/>). Files are
        /// written in the JSON format now; the binary format is still read.
        /// </summary>
        /// <param name="info">the data of the object</param>
        /// <param name="context">the source of the deserialization</param>
        protected OffsetSurface(SerializationInfo info, StreamingContext context)
        {
            baseSurface = info.GetValue("BaseSurface", typeof(ISurface)) as ISurface;
            offset = info.GetDouble("Offset");
            umin = info.GetDouble("Umin");
            umax = info.GetDouble("Umax");
            vmin = info.GetDouble("Vmin");
            vmax = info.GetDouble("Vmax");
        }
        void ISerializable.GetObjectData(SerializationInfo info, StreamingContext context)
        {
            info.AddValue("BaseSurface", baseSurface);
            info.AddValue("Offset", offset);
            info.AddValue("Umin", umin);
            info.AddValue("Umax", umax);
            info.AddValue("Vmin", vmin);
            info.AddValue("Vmax", vmax);
        }

        int IExportStep.Export(ExportStep export, bool topLevel)
        {
            int n = (baseSurface as IExportStep).Export(export, false);
            return export.WriteDefinition("OFFSET_SURFACE('',#" + n.ToString() + "," + export.ToString(offset) + ",.F.)");
        }
        #endregion
    }
}
