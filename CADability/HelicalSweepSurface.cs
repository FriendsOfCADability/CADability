using CADability.Attribute;
using CADability.Curve2D;
using CADability.UserInterface;
using System;
using System.Collections.Generic;
using System.Text;

namespace CADability.GeoObject
{
    /// <summary>
    /// A helical swept surface, defined by a curve to be swept, the pitch and the axis
    /// Parameter u : along the curve
    /// Parameter v : along the helix
    /// </summary>
    public class HelicalSweepSurface : ISurfaceImpl, IJsonSerialize
    {
        private ICurve curve;
        private double pitch;
        private Axis axis;

        public HelicalSweepSurface(ICurve curve, double pitch, Axis axis)
        {
            this.curve = curve;
            this.pitch = pitch;
            this.axis = axis.Normalized;
        }
        protected HelicalSweepSurface() { } // for IJsonSerialize
        /// <summary>The curve that is swept; u runs along it.</summary>
        internal ICurve Curve => curve;
        private double K => pitch / (2.0 * Math.PI);  // per radiant
        private static GeoVector RotateVectorAroundUnitAxis(GeoVector x, GeoVector aUnit, double cos, double sin)
        {
            // Rodrigues: x' = x*cos + (a×x)*sin + a*(a·x)*(1-cos)
            GeoVector ax = aUnit ^ x;            // Cross
            double adx = aUnit * x;              // Dot (oder aUnit.Dot(x))
            return cos * x + sin * ax + (adx * (1.0 - cos)) * aUnit;
        }

        public override ICurve FixedU(double u, double vmin, double vmax)
        {
            // The coordinate system of the HelicalCurve must be built at v==0, not at v==vmin: its x-axis is the
            // reference for the angle 0 and its origin is the point on the axis where the height is 0. Both refer to
            // the parameter which is passed as the start parameter of the helix, and that is v.
            GeoPoint pointAtV0 = PointAt(new GeoPoint2D(u, 0.0));
            GeoPoint axisPoint = Geometry.DropPL(pointAtV0, axis.Location, axis.Direction);
            GeoVector xAxis = pointAtV0 - axisPoint;
            if (xAxis.IsNullVector())
            {   // this part of the profile lies on the axis: the swept curve degenerates to a straight line
                return Line.TwoPoints(PointAt(new GeoPoint2D(u, vmin)), PointAt(new GeoPoint2D(u, vmax)));
            }
            Plane pln = new Plane(axisPoint, xAxis, axis.Direction ^ xAxis);
            HelicalCurve helicalCurve = HelicalCurve.Construct();
            helicalCurve.SetHelix(pln, xAxis.Length, pitch, vmin, vmax - vmin);
            return helicalCurve;
        }

        public override ICurve FixedV(double v, double umin, double umax)
        {
            GeoVector offset = (K * v) * axis.Direction;

            ModOp rot = ModOp.Rotate(axis.Location, axis.Direction, new SweepAngle(v));
            ModOp tra = ModOp.Translate(offset);

            ICurve fv = curve.CloneModified(tra * rot);
            fv.Trim(umin, umax);
            return fv;
        }

        public override ISurface GetModified(ModOp m)
        {

            HelicalSweepSurface res = new HelicalSweepSurface(curve.CloneModified(m), pitch, (m * axis).Normalized);
            res.Domain = this.Domain;
            return res;
        }
        public override ModOp2D ReverseOrientation()
        {
            curve.Reverse();
            return new ModOp2D(-1, 0, 1, 0, 1, 0);
        }
        public override ISurface Clone()
        {
            HelicalSweepSurface res = new HelicalSweepSurface(curve.Clone(), pitch, axis);
            res.Domain = this.Domain;
            return res;
        }

        public override IPropertyEntry GetPropertyEntry(IFrame frame)
        {
            return new GroupProperty("HelicalSweptSurface", new IPropertyEntry[0]);
        }
        public override void GetSafeParameterSteps(double umin, double umax, double vmin, double vmax, out double[] intu, out double[] intv)
        {
            intu = curve.GetSavePositions();
            int vnum = (int)Math.Max(2, Math.Ceiling((vmax - vmin) / Math.PI * 2)); // 4 divisions per round
            intv = new double[vnum];
            for (int i = 0; i < vnum; i++)
            {
                intv[i] = vmin + (vmax - vmin) * i / (vnum - 1);
            }
        }
        public override GeoPoint PointAt(GeoPoint2D uv)
        {
            double u = uv.x;
            double v = uv.y;

            double cos = Math.Cos(v);
            double sin = Math.Sin(v);

            // Kurve
            GeoPoint cu = curve.PointAt(u);

            // r = C(u) - A
            GeoVector r = cu - axis.Location;

            // rRot = Rv(r)
            GeoVector rRot = RotateVectorAroundUnitAxis(r, axis.Direction, cos, sin);

            // location = A + rRot + k*v*a
            return axis.Location + rRot + (K * v) * axis.Direction;
        }

        public override GeoVector UDirection(GeoPoint2D uv)
        {
            double u = uv.x;
            double v = uv.y;

            double cos = Math.Cos(v);
            double sin = Math.Sin(v);

            // Kurve
            GeoPoint cu = curve.PointAt(u);
            GeoVector c1 = curve.DirectionAt(u);

            // du = Rv(C'(u))
            return RotateVectorAroundUnitAxis(c1, axis.Direction, cos, sin);
        }

        public override GeoVector VDirection(GeoPoint2D uv)
        {
            double u = uv.x;
            double v = uv.y;

            double cos = Math.Cos(v);
            double sin = Math.Sin(v);

            // Kurve
            GeoPoint cu = curve.PointAt(u);

            // r = C(u) - A
            GeoVector r = cu - axis.Location;

            // rRot = Rv(r)
            GeoVector rRot = RotateVectorAroundUnitAxis(r, axis.Direction, cos, sin);

            // dv = a × rRot + k*a
            return (axis.Direction ^ rRot) + K * axis.Direction;

        }

        public override void DerivativeAt(GeoPoint2D uv, out GeoPoint location, out GeoVector du, out GeoVector dv)
        {
            double u = uv.x;
            double v = uv.y;

            double cos = Math.Cos(v);
            double sin = Math.Sin(v);

            // Kurve
            GeoPoint cu = curve.PointAt(u);
            GeoVector c1 = curve.DirectionAt(u);

            // r = C(u) - A
            GeoVector r = cu - axis.Location; // falls GeoPoint-GeoPoint => GeoVector

            // rRot = Rv(r)
            GeoVector rRot = RotateVectorAroundUnitAxis(r, axis.Direction, cos, sin);

            // location = A + rRot + k*v*a
            location = axis.Location + rRot + (K * v) * axis.Direction;

            // du = Rv(C'(u))
            du = RotateVectorAroundUnitAxis(c1, axis.Direction, cos, sin);

            // dv = a × rRot + k*a
            dv = (axis.Direction ^ rRot) + K * axis.Direction;
        }

        public override void Derivative2At(GeoPoint2D uv,
            out GeoPoint location,
            out GeoVector du, out GeoVector dv,
            out GeoVector duu, out GeoVector dvv, out GeoVector duv)
        {
            double u = uv.x;
            double v = uv.y;

            double cos = Math.Cos(v);
            double sin = Math.Sin(v);

            // Kurve + Ableitungen
            GeoPoint cu;
            GeoVector c1, c2;
            if (!curve.TryPointDeriv2At(u, out cu, out c1, out c2))
            {
                // Fallback: wenn 2. Ableitung nicht verfügbar ist
                cu = curve.PointAt(u);
                c1 = curve.DirectionAt(u);
                c2 = GeoVector.NullVector; // oder 0
            }

            GeoVector r = cu - axis.Location;
            GeoVector rRot = RotateVectorAroundUnitAxis(r, axis.Direction, cos, sin);

            location = axis.Location + rRot + (K * v) * axis.Direction;

            du = RotateVectorAroundUnitAxis(c1, axis.Direction, cos, sin);
            dv = (axis.Direction ^ rRot) + K * axis.Direction;

            duu = RotateVectorAroundUnitAxis(c2, axis.Direction, cos, sin);

            // dvv = a × (a × rRot)
            dvv = axis.Direction ^ (axis.Direction ^ rRot);

            // duv = a × du
            duv = axis.Direction ^ du;
        }
        public override bool IsUPeriodic => false;
        public override bool IsVPeriodic => false;

        public override bool SameGeometry(BoundingRect thisBounds, ISurface other, BoundingRect otherBounds, double precision, out ModOp2D firstToSecond)
        {
            if (other is HelicalSweepSurface hs)
            {
                if (Precision.SameAxis(axis, hs.axis) && Math.Abs(pitch - hs.pitch) < precision)
                {
                    if (curve.SameGeometry(hs.curve, precision))
                    {
                        firstToSecond = ModOp2D.Identity;
                        return true;
                    }
                    // there is still the possibility that the surfaces are identical, and the curves are helically shifted
                }
            }
            firstToSecond = ModOp2D.Null;
            return false;
        }
        public override GeoPoint2D PositionOf(GeoPoint p)
        {   // when p is close to the surface, we can intersect the curve with the cylinder around the axis and through p
            // then we know the u-parameter
            GeoPoint pa = Geometry.DropPL(p, axis.Location, axis.Direction);
            GeoVector dirx = (p - pa);
            GeoVector diry = dirx ^ axis.Direction;
            diry.Length = dirx.Length;

            CylindricalSurface cs = new CylindricalSurface(axis.Location, dirx, diry, axis.Direction);
            // The part of the cylinder that can meet the curve: all the way round, and along the axis as far as the curve
            // reaches. The cylinder needs it as its domain: a curve that it intersects by the general method, e.g. a
            // straight polyline, asks for the hull of the cylinder, which has no bounds along the axis without a domain.
            // (The domain of this surface was passed as the extent, which has nothing to do with the parameters of the
            // cylinder.)
            double from = double.MaxValue, to = double.MinValue;
            foreach (GeoPoint corner in curve.GetExtent().Points)
            {
                double along = (corner - axis.Location) * axis.Direction;
                from = Math.Min(from, along);
                to = Math.Max(to, along);
            }
            double margin = Math.Max(1e-6, (to - from) * 1e-3);
            BoundingRect onCylinder = new BoundingRect(0.0, from - margin, 2.0 * Math.PI, to + margin);
            cs.Domain = onCylinder;
            cs.Intersect(curve, onCylinder, out GeoPoint[] ips, out GeoPoint2D[] uv, out double[] u);
            if (ips.Length > 0)
            {
                // now find the point with the right v-parameter
                double bestDist = double.MaxValue;
                int bestIndex = -1;
                GeoPoint2D bestuv = GeoPoint2D.Origin;
                Plane pln = new Plane(axis.Location, axis.Direction);
                for (int i = 0; i < ips.Length; i++)
                {
                    double dv = pln.Distance(p) - pln.Distance(ips[i]);
                    double v = (dv / pitch) * 2.0 * Math.PI;
                    double d = PointAt(new GeoPoint2D(u[i], v)) | p;
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestIndex = i;
                        bestuv = new GeoPoint2D(u[i], v);
                    }
                }
                if (bestIndex >= 0)
                {
                    if (SurfaceIntersectionNewton.FootPoint(this, p, ref bestuv, out double _)
                        || BoxedSurfaceExtension.PositionOfLM(this, p, ref bestuv, out double _)) // only where Newton fails
                    {
                        return bestuv;
                    }
                }
            }

            return base.PositionOf(p);
        }
        public void GetObjectData(IJsonWriteData data)
        {
            data.AddProperty("Curve", curve);
            data.AddProperty("Pitch", pitch);
            data.AddProperty("Axis", axis);
        }
        public void SetObjectData(IJsonReadData data)
        {
            curve = data.GetProperty<ICurve>("Curve");
            pitch = data.GetDoubleProperty("Pitch");
            axis = data.GetProperty<Axis>("Axis");
        }

    }
}
