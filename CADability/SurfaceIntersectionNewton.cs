using CADability.GeoObject;
using System;

namespace CADability
{
    /// <summary>
    /// Newton's method for the common points of surfaces: of a plane and two surfaces, the basic step of tracing an
    /// intersection curve (marching, <see cref="InterpolatedDualSurfaceCurve"/>), of three surfaces, the vertex where
    /// an intersection curve meets a third surface, and of a curve and a surface (<see cref="CurveAndSurface"/>, a damped
    /// Gauss-Newton method, because it starts far away).
    /// <para>
    /// The unknowns are the uv parameters on the surfaces, the equations say that the surface points coincide (and lie
    /// in the plane): square systems of 4 or 6 equations. The Levenberg-Marquardt solvers used so far treated a plane as
    /// a surface with parameters of its own, had more residuals than unknowns (9 for 6) and allocate vectors, matrices
    /// and delegates on every call. Here everything is on the stack, a good start value converges in two or three steps
    /// and a failure is a return value, not an exception.
    /// </para>
    /// <para>
    /// Where surfaces touch the Jacobian is (almost) singular and Newton's method is not reliable: then it gives up, and
    /// the caller should use the damped Levenberg-Marquardt solver.
    /// </para>
    /// </summary>
    public static class SurfaceIntersectionNewton
    {
        /// <summary>
        /// The point where <paramref name="plane"/> intersects the curve of intersection of <paramref name="surface1"/>
        /// and <paramref name="surface2"/>, starting from <paramref name="uv1"/> and <paramref name="uv2"/>.
        /// </summary>
        /// <param name="plane">the plane, usually perpendicular to the intersection curve</param>
        /// <param name="surface1">the first surface</param>
        /// <param name="surface2">the second surface</param>
        /// <param name="uv1">start value and result on the first surface</param>
        /// <param name="uv2">start value and result on the second surface</param>
        /// <param name="ip">the intersection point, the middle of the points of the two surfaces</param>
        /// <param name="maxIterations">the maximum number of Newton steps</param>
        /// <returns>true, when the point has been found; the uv values are unchanged otherwise</returns>
        public static bool PlaneAndSurfaces(Plane plane, ISurface surface1, ISurface surface2,
            ref GeoPoint2D uv1, ref GeoPoint2D uv2, out GeoPoint ip, int maxIterations = 12)
        {
            ip = GeoPoint.Origin;
            GeoVector n = plane.Normal;
            if (n.IsNullVector()) return false;
            n.Norm();
            PlaneAndTwoSurfaces system = new PlaneAndTwoSurfaces(plane.Location, n, surface1, surface2);
            Span<double> x = stackalloc double[4] { uv1.x, uv1.y, uv2.x, uv2.y };
            if (!Solve(ref system, x, 4, Scale(plane.Location), maxIterations)) return false;
            uv1 = new GeoPoint2D(x[0], x[1]);
            uv2 = new GeoPoint2D(x[2], x[3]);
            ip = new GeoPoint(surface1.PointAt(uv1), surface2.PointAt(uv2));
            return true;
        }

        /// <summary>
        /// The common point of <paramref name="surface1"/>, <paramref name="surface2"/> and <paramref name="surface3"/>,
        /// starting from <paramref name="uv1"/>, <paramref name="uv2"/> and <paramref name="uv3"/>.
        /// </summary>
        /// <param name="surface1">first of the three surfaces to intersect</param>
        /// <param name="surface2">second of the three surfaces to intersect</param>
        /// <param name="surface3">third of the three surfaces to intersect</param>
        /// <param name="uv1">start value and result in the parameter space of <paramref name="surface1"/></param>
        /// <param name="uv2">start value and result in the parameter space of <paramref name="surface2"/></param>
        /// <param name="uv3">start value and result in the parameter space of <paramref name="surface3"/></param>
        /// <param name="ip">the intersection point, the center of the points of the three surfaces</param>
        /// <param name="maxIterations">the maximum number of Newton steps</param>
        /// <returns>true, when the point has been found; the uv values are unchanged otherwise</returns>
        public static bool ThreeSurfaces(ISurface surface1, ISurface surface2, ISurface surface3,
            ref GeoPoint2D uv1, ref GeoPoint2D uv2, ref GeoPoint2D uv3, out GeoPoint ip, int maxIterations = 12)
        {
            ip = GeoPoint.Origin;
            ThreeSurfacesSystem system = new ThreeSurfacesSystem(surface1, surface2, surface3);
            Span<double> x = stackalloc double[6] { uv1.x, uv1.y, uv2.x, uv2.y, uv3.x, uv3.y };
            if (!Solve(ref system, x, 6, Scale(surface1.PointAt(uv1)), maxIterations)) return false;
            uv1 = new GeoPoint2D(x[0], x[1]);
            uv2 = new GeoPoint2D(x[2], x[3]);
            uv3 = new GeoPoint2D(x[4], x[5]);
            ip = new GeoPoint(surface1.PointAt(uv1), surface2.PointAt(uv2), surface3.PointAt(uv3));
            return true;
        }

        /// <summary>
        /// <see cref="ThreeSurfaces"/>, and where it gives up the Levenberg-Marquardt solver
        /// <see cref="BoxedSurfaceExtension.SurfacesIntersectionLM(ISurface, ISurface, ISurface, ref GeoPoint2D, ref GeoPoint2D, ref GeoPoint2D, ref GeoPoint)"/>,
        /// with the same parameters as that.
        /// </summary>
        public static bool ThreeSurfacesOrLM(ISurface surface1, ISurface surface2, ISurface surface3,
            ref GeoPoint2D uv1, ref GeoPoint2D uv2, ref GeoPoint2D uv3, ref GeoPoint ip)
        {
            if (ThreeSurfaces(surface1, surface2, surface3, ref uv1, ref uv2, ref uv3, out GeoPoint found))
            {
                ip = found;
                return true;
            }
            return BoxedSurfaceExtension.SurfacesIntersectionLM(surface1, surface2, surface3, ref uv1, ref uv2, ref uv3, ref ip);
        }

        /// <summary>
        /// The point where <paramref name="curve"/> meets <paramref name="surface"/>, starting from <paramref name="uv"/> on
        /// the surface and <paramref name="position"/> on the curve (0..1, see <see cref="ICurve.PointAt"/>), which may be far
        /// from the solution.
        /// <para>
        /// The residual is S(u, v) - C(t), three equations for three unknowns. The iteration is a damped Gauss-Newton
        /// method (Levenberg-Marquardt with the Marquardt scaling): near an intersection the damping vanishes and it is
        /// Newton's method, far away or where there is no intersection it decreases the distance of the two points, like
        /// a minimization of the distance, and ends in a point of locally minimal distance. Only first derivatives are
        /// needed, everything is on the stack.
        /// </para>
        /// <para>
        /// Returns true, when the iteration ends in an intersection or in a point of locally minimal distance - as the
        /// Newton minimizer of MathNet, which this replaces, did; the caller checks whether there is an intersection and
        /// whether it lies in the range it was looking for. False, when it does not settle within
        /// <paramref name="maxIterations"/>; <paramref name="uv"/> and <paramref name="position"/> are unchanged then.
        /// </para>
        /// </summary>
        /// <param name="surface">the surface to intersect with <paramref name="curve"/></param>
        /// <param name="curve">the curve to intersect with <paramref name="surface"/></param>
        /// <param name="uv">start value and result in the parameter space of <paramref name="surface"/></param>
        /// <param name="position">start value and result on <paramref name="curve"/>, in the normalized range 0..1 of
        /// <see cref="ICurve.PointAt"/>; the result is not clamped to this range</param>
        /// <param name="ip">the middle of the curve point and the surface point</param>
        /// <param name="maxIterations">the maximum number of iteration steps</param>
        public static bool CurveAndSurface(ISurface surface, ICurve curve, ref GeoPoint2D uv, ref double position, out GeoPoint ip,
            int maxIterations = 30)
        {
            ip = GeoPoint.Origin;
            Span<double> x = stackalloc double[3] { uv.x, uv.y, position };
            Span<double> r = stackalloc double[3];
            Span<double> jac = stackalloc double[9];
            Span<double> trial = stackalloc double[3];
            Span<double> trialR = stackalloc double[3];
            Span<double> trialJac = stackalloc double[9];
            Span<double> a = stackalloc double[9];
            Span<double> g = stackalloc double[3];
            Span<double> delta = stackalloc double[3];
            Span<double> damped = stackalloc double[9];

            double norm = EvaluateCurveAndSurface(surface, curve, x, r, jac, out GeoPoint s, out GeoPoint c);
            if (double.IsNaN(norm)) return false;
            double scale = Scale(s);
            double tight = 1e-12 * scale; // an intersection
            double loose = 1e-9 * scale;
            double mu = 1e-6; // relative damping, small: near a solution this is Newton's method
            bool settled = false;
            for (int iteration = 0; iteration < maxIterations; iteration++)
            {
                if (norm <= tight) { settled = true; break; }
                // the normal equations: a = J^T J, g = J^T r
                double maxDiag = 0.0;
                for (int i = 0; i < 3; i++)
                {
                    g[i] = jac[i] * r[0] + jac[3 + i] * r[1] + jac[6 + i] * r[2];
                    for (int k = 0; k < 3; k++) a[i * 3 + k] = jac[i] * jac[k] + jac[3 + i] * jac[3 + k] + jac[6 + i] * jac[6 + k];
                    maxDiag = Math.Max(maxDiag, a[i * 4]);
                }
                if (!(maxDiag > 0.0)) return false;
                // a point of locally minimal distance: the gradient of |r|^2 / 2 vanishes relative to |J| |r|
                double gradient = Math.Sqrt(g[0] * g[0] + g[1] * g[1] + g[2] * g[2]);
                if (gradient <= 1e-12 * Math.Sqrt(maxDiag) * norm) { settled = true; break; }
                bool improved = false;
                double stepSize = 0.0;
                for (int attempt = 0; attempt < 12; attempt++)
                {
                    a.CopyTo(damped);
                    for (int i = 0; i < 3; i++) damped[i * 4] += mu * Math.Max(a[i * 4], 1e-12 * maxDiag);
                    for (int i = 0; i < 3; i++) delta[i] = -g[i];
                    if (SolveLinear(damped, delta, 3))
                    {
                        for (int i = 0; i < 3; i++) trial[i] = x[i] + delta[i];
                        double trialNorm = EvaluateCurveAndSurface(surface, curve, trial, trialR, trialJac, out GeoPoint ts, out GeoPoint tc);
                        if (trialNorm < norm)
                        {
                            stepSize = Math.Max(Math.Abs(delta[0]), Math.Max(Math.Abs(delta[1]), Math.Abs(delta[2])));
                            trial.CopyTo(x);
                            trialR.CopyTo(r);
                            trialJac.CopyTo(jac);
                            s = ts;
                            c = tc;
                            norm = trialNorm;
                            mu = Math.Max(mu / 3.0, 1e-12);
                            improved = true;
                            break;
                        }
                    }
                    mu *= 4.0;
                }
                if (!improved)
                {   // no step decreases the distance any more: an intersection or a minimum within the precision
                    settled = norm <= loose || gradient <= 1e-6 * Math.Sqrt(maxDiag) * norm;
                    break;
                }
                double size = Math.Max(Math.Abs(x[0]), Math.Max(Math.Abs(x[1]), Math.Abs(x[2])));
                if (stepSize <= 1e-15 * (1.0 + size)) { settled = true; break; } // the parameters don't change any more
            }
            if (!settled) return false;
            uv = new GeoPoint2D(x[0], x[1]);
            position = x[2];
            ip = new GeoPoint(c, s);
            return true;
        }

        /// <summary>
        /// The foot point of <paramref name="point"/> on <paramref name="surface"/>: the uv position of locally minimal
        /// distance, starting from <paramref name="uv"/>.
        /// <para>
        /// Newton's method for the minimum of f = |S(u, v) - point|^2 / 2: the gradient is J^T r, the Hessian J^T J plus
        /// the curvature term sum(r_i * S_i''). The curvature term matters for points off the surface: without it (the
        /// Gauss-Newton method) the iteration converges only linearly and zigzags when the distance exceeds the radius of
        /// curvature. The surfaces don't provide reliable second derivatives, so the Hessian is the forward difference of
        /// the gradient, two more evaluations of the first derivatives per step. Where the Hessian is not positive
        /// definite or a step does not decrease the distance, the step is damped towards steepest descent (Levenberg-
        /// Marquardt style). Everything is on the stack.
        /// </para>
        /// <para>
        /// It replaces the Levenberg-Marquardt minimizer of MathNet (<see cref="BoxedSurfaceExtension.PositionOfLM"/>),
        /// which allocates vectors, matrices and delegates on every call and computes a covariance nobody uses.
        /// </para>
        /// <para>
        /// Returns true, when the iteration ends in a point of the surface or in a point of locally minimal distance.
        /// False, when it does not settle within <paramref name="maxIterations"/> or the surface cannot be evaluated;
        /// <paramref name="uv"/> is unchanged then.
        /// </para>
        /// </summary>
        /// <param name="surface">the surface to find the foot point on</param>
        /// <param name="point">the point whose foot point is searched</param>
        /// <param name="uv">start value and result in the parameter space of <paramref name="surface"/></param>
        /// <param name="distance">the distance of <paramref name="point"/> to the surface point at the result</param>
        /// <param name="maxIterations">the maximum number of iteration steps</param>
        internal static bool FootPoint(ISurface surface, GeoPoint point, ref GeoPoint2D uv, out double distance, int maxIterations = 30)
        {
            distance = double.MaxValue;
            Span<double> x = stackalloc double[2] { uv.x, uv.y };
            Span<double> r = stackalloc double[3];
            Span<double> jac = stackalloc double[6];
            Span<double> shifted = stackalloc double[2];
            Span<double> shiftedR = stackalloc double[3];
            Span<double> shiftedJac = stackalloc double[6];
            Span<double> trial = stackalloc double[2];
            Span<double> trialR = stackalloc double[3];
            Span<double> trialJac = stackalloc double[6];
            Span<double> g = stackalloc double[2];
            Span<double> h = stackalloc double[4];
            Span<double> delta = stackalloc double[2];
            Span<double> damped = stackalloc double[4];

            double norm = EvaluateFootPoint(surface, point, x, r, jac);
            if (double.IsNaN(norm)) return false;
            double scale = Scale(point);
            double tight = 1e-12 * scale; // the point lies on the surface
            double mu = 0.0; // damping relative to the diagonal of J^T J, 0: Newton's method
            bool settled = false;
            for (int iteration = 0; iteration < maxIterations; iteration++)
            {
                if (norm <= tight) { settled = true; break; }
                FootPointGradient(r, jac, g);
                double guu = jac[0] * jac[0] + jac[2] * jac[2] + jac[4] * jac[4]; // |Su|^2
                double gvv = jac[1] * jac[1] + jac[3] * jac[3] + jac[5] * jac[5]; // |Sv|^2
                double maxDiag = Math.Max(guu, gvv);
                if (!(maxDiag > 0.0)) return false;
                // a point of locally minimal distance: the components of the residual along Su and Sv are negligible
                // compared to the coordinates, as for a point on the surface
                if (Math.Abs(g[0]) <= 1e-12 * scale * Math.Sqrt(guu) && Math.Abs(g[1]) <= 1e-12 * scale * Math.Sqrt(gvv))
                {
                    settled = true;
                    break;
                }
                // the Hessian of |r|^2 / 2 as the forward difference of the gradient
                for (int j = 0; j < 2; j++)
                {
                    double step = 1e-7 * (1.0 + Math.Abs(x[j]));
                    x.CopyTo(shifted);
                    shifted[j] += step;
                    if (double.IsNaN(EvaluateFootPoint(surface, point, shifted, shiftedR, shiftedJac))) return false;
                    for (int i = 0; i < 2; i++)
                    {
                        double gi = shiftedJac[i] * shiftedR[0] + shiftedJac[2 + i] * shiftedR[1] + shiftedJac[4 + i] * shiftedR[2];
                        h[i * 2 + j] = (gi - g[i]) / step;
                    }
                }
                double offDiagonal = 0.5 * (h[1] + h[2]); // the difference quotients are not exactly symmetric
                h[1] = offDiagonal;
                h[2] = offDiagonal;
                bool improved = false;
                double stepSize = 0.0;
                for (int attempt = 0; attempt < 30; attempt++)
                {
                    damped[0] = h[0] + mu * guu;
                    damped[1] = h[1];
                    damped[2] = h[2];
                    damped[3] = h[3] + mu * gvv;
                    // only a positive definite matrix gives a descent direction
                    if (damped[0] > 0.0 && damped[0] * damped[3] - damped[1] * damped[2] > 0.0)
                    {
                        delta[0] = -g[0];
                        delta[1] = -g[1];
                        if (SolveLinear(damped, delta, 2))
                        {
                            trial[0] = x[0] + delta[0];
                            trial[1] = x[1] + delta[1];
                            double trialNorm = EvaluateFootPoint(surface, point, trial, trialR, trialJac);
                            if (trialNorm < norm)
                            {
                                stepSize = Math.Max(Math.Abs(delta[0]), Math.Abs(delta[1]));
                                trial.CopyTo(x);
                                trialR.CopyTo(r);
                                trialJac.CopyTo(jac);
                                norm = trialNorm;
                                mu = mu < 1e-6 ? 0.0 : mu / 4.0;
                                improved = true;
                                break;
                            }
                        }
                    }
                    mu = mu == 0.0 ? 1e-6 : mu * 4.0;
                }
                if (!improved)
                {   // No step decreases the distance any more: a foot point within the precision of the surface evaluation.
                    // After successful steps this is accepted even with a larger gradient: far off the surface, e.g. where
                    // a swept surface is extrapolated beyond its spine, the derivatives are not precise enough for more.
                    double gradient = Math.Sqrt(g[0] * g[0] + g[1] * g[1]);
                    settled = iteration > 0 || norm <= 1e-9 * scale || gradient <= 1e-6 * Math.Sqrt(maxDiag) * norm;
                    break;
                }
                double size = Math.Max(Math.Abs(x[0]), Math.Abs(x[1]));
                if (stepSize <= 1e-15 * (1.0 + size)) { settled = true; break; } // the parameters don't change any more
            }
            if (!settled) return false;
            uv = new GeoPoint2D(x[0], x[1]);
            distance = norm;
            return true;
        }

        /// <summary>The gradient J^T r of |r|^2 / 2 for the 3 x 2 Jacobian <paramref name="jac"/> (row major).</summary>
        private static void FootPointGradient(ReadOnlySpan<double> r, ReadOnlySpan<double> jac, Span<double> g)
        {
            g[0] = jac[0] * r[0] + jac[2] * r[1] + jac[4] * r[2];
            g[1] = jac[1] * r[0] + jac[3] * r[1] + jac[5] * r[2];
        }

        /// <summary>
        /// The residual S(u, v) - <paramref name="point"/> at <paramref name="x"/> = (u, v) and its Jacobian (row major,
        /// the columns are Su and Sv), returns the norm of the residual (NaN, when it cannot be evaluated there).
        /// </summary>
        private static double EvaluateFootPoint(ISurface surface, GeoPoint point, ReadOnlySpan<double> x, Span<double> r, Span<double> jac)
        {
            surface.DerivativeAt(new GeoPoint2D(x[0], x[1]), out GeoPoint s, out GeoVector su, out GeoVector sv);
            r[0] = s.x - point.x;
            r[1] = s.y - point.y;
            r[2] = s.z - point.z;
            jac[0] = su.x; jac[1] = sv.x;
            jac[2] = su.y; jac[3] = sv.y;
            jac[4] = su.z; jac[5] = sv.z;
            return Norm(r);
        }

        /// <summary>
        /// The residual S(u, v) - C(t) at <paramref name="x"/> = (u, v, t) and its Jacobian (row major, the columns are
        /// Su, Sv and -C'), returns the norm of the residual (NaN, when it cannot be evaluated there).
        /// </summary>
        private static double EvaluateCurveAndSurface(ISurface surface, ICurve curve, ReadOnlySpan<double> x, Span<double> r, Span<double> jac,
            out GeoPoint s, out GeoPoint c)
        {
            surface.DerivativeAt(new GeoPoint2D(x[0], x[1]), out s, out GeoVector su, out GeoVector sv);
            GeoVector ct = CurveDerivative(curve, x[2], out c);
            r[0] = s.x - c.x;
            r[1] = s.y - c.y;
            r[2] = s.z - c.z;
            jac[0] = su.x; jac[1] = sv.x; jac[2] = -ct.x;
            jac[3] = su.y; jac[4] = sv.y; jac[5] = -ct.y;
            jac[6] = su.z; jac[7] = sv.z; jac[8] = -ct.z;
            return Norm(r);
        }

        /// <summary>
        /// The point of <paramref name="curve"/> at <paramref name="position"/> and the derivative with respect to the
        /// position: from <see cref="ICurve.TryPointDeriv2At"/>, or central differences where a curve does not implement
        /// it. <see cref="ICurve.DirectionAt"/> is not used, it is only required to give the direction (Path, for
        /// instance, gives the derivative of its segment). The point is always <see cref="ICurve.PointAt"/>.
        /// </summary>
        private static GeoVector CurveDerivative(ICurve curve, double position, out GeoPoint point)
        {
            point = curve.PointAt(position);
            if (curve.TryPointDeriv2At(position, out GeoPoint _, out GeoVector d1, out GeoVector _)) return d1;
            const double h = 1e-6;
            return (1.0 / (2.0 * h)) * (curve.PointAt(position + h) - curve.PointAt(position - h));
        }

        /// <summary>The achievable precision is limited by the magnitude of the coordinates.</summary>
        private static double Scale(GeoPoint p)
        {
            return 1.0 + Math.Max(Math.Abs(p.x), Math.Max(Math.Abs(p.y), Math.Abs(p.z)));
        }

        /// <summary>
        /// A square system of nonlinear equations: the residual and its Jacobian at a point.
        /// </summary>
        private interface ISystem
        {
            /// <summary>
            /// The residual <paramref name="f"/> and its Jacobian <paramref name="jac"/> (row major) at <paramref name="x"/>,
            /// returns the norm of the residual (NaN, when it cannot be evaluated there).
            /// </summary>
            double Evaluate(ReadOnlySpan<double> x, Span<double> f, Span<double> jac);
        }

        private readonly struct PlaneAndTwoSurfaces : ISystem
        {
            private readonly GeoPoint location;
            private readonly GeoVector normal;
            private readonly ISurface surface1, surface2;
            public PlaneAndTwoSurfaces(GeoPoint location, GeoVector normal, ISurface surface1, ISurface surface2)
            {
                this.location = location;
                this.normal = normal;
                this.surface1 = surface1;
                this.surface2 = surface2;
            }
            public double Evaluate(ReadOnlySpan<double> x, Span<double> f, Span<double> jac)
            {
                surface1.DerivativeAt(new GeoPoint2D(x[0], x[1]), out GeoPoint p1, out GeoVector du1, out GeoVector dv1);
                surface2.DerivativeAt(new GeoPoint2D(x[2], x[3]), out GeoPoint p2, out GeoVector du2, out GeoVector dv2);
                GeoVector n = normal;
                // S1 - S2 = 0 and the middle of both points in the plane
                f[0] = p1.x - p2.x;
                f[1] = p1.y - p2.y;
                f[2] = p1.z - p2.z;
                f[3] = 0.5 * (n * (p1 - location) + n * (p2 - location));
                jac[0] = du1.x; jac[1] = dv1.x; jac[2] = -du2.x; jac[3] = -dv2.x;
                jac[4] = du1.y; jac[5] = dv1.y; jac[6] = -du2.y; jac[7] = -dv2.y;
                jac[8] = du1.z; jac[9] = dv1.z; jac[10] = -du2.z; jac[11] = -dv2.z;
                jac[12] = 0.5 * (n * du1); jac[13] = 0.5 * (n * dv1); jac[14] = 0.5 * (n * du2); jac[15] = 0.5 * (n * dv2);
                return Norm(f);
            }
        }

        private readonly struct ThreeSurfacesSystem : ISystem
        {
            private readonly ISurface surface1, surface2, surface3;
            public ThreeSurfacesSystem(ISurface surface1, ISurface surface2, ISurface surface3)
            {
                this.surface1 = surface1;
                this.surface2 = surface2;
                this.surface3 = surface3;
            }
            public double Evaluate(ReadOnlySpan<double> x, Span<double> f, Span<double> jac)
            {
                surface1.DerivativeAt(new GeoPoint2D(x[0], x[1]), out GeoPoint p1, out GeoVector du1, out GeoVector dv1);
                surface2.DerivativeAt(new GeoPoint2D(x[2], x[3]), out GeoPoint p2, out GeoVector du2, out GeoVector dv2);
                surface3.DerivativeAt(new GeoPoint2D(x[4], x[5]), out GeoPoint p3, out GeoVector du3, out GeoVector dv3);
                // S1 - S2 = 0 and S2 - S3 = 0
                f[0] = p1.x - p2.x;
                f[1] = p1.y - p2.y;
                f[2] = p1.z - p2.z;
                f[3] = p2.x - p3.x;
                f[4] = p2.y - p3.y;
                f[5] = p2.z - p3.z;
                jac.Clear();
                jac[0] = du1.x; jac[1] = dv1.x; jac[2] = -du2.x; jac[3] = -dv2.x;
                jac[6] = du1.y; jac[7] = dv1.y; jac[8] = -du2.y; jac[9] = -dv2.y;
                jac[12] = du1.z; jac[13] = dv1.z; jac[14] = -du2.z; jac[15] = -dv2.z;
                jac[20] = du2.x; jac[21] = dv2.x; jac[22] = -du3.x; jac[23] = -dv3.x;
                jac[26] = du2.y; jac[27] = dv2.y; jac[28] = -du3.y; jac[29] = -dv3.y;
                jac[32] = du2.z; jac[33] = dv2.z; jac[34] = -du3.z; jac[35] = -dv3.z;
                return Norm(f);
            }
        }

        private static double Norm(ReadOnlySpan<double> f)
        {
            double sum = 0.0;
            for (int i = 0; i < f.Length; i++) sum += f[i] * f[i];
            double norm = Math.Sqrt(sum);
            return double.IsNaN(norm) || double.IsInfinity(norm) ? double.NaN : norm; // netstandard2.0 has no IsFinite
        }

        /// <summary>
        /// Damped Newton iterations for the <paramref name="n"/> x <paramref name="n"/> <paramref name="system"/> from
        /// <paramref name="x"/>, which becomes the solution. A step is halved until the residual decreases. Converged,
        /// when the residual is below 1e-12 * <paramref name="scale"/>; accepted when it is below 1e-9 * scale and no
        /// further progress is possible. False, when the Jacobian is (almost) singular or the residual stays too large;
        /// <paramref name="x"/> is undefined then.
        /// </summary>
        private static bool Solve<T>(ref T system, Span<double> x, int n, double scale, int maxIterations) where T : struct, ISystem
        {
            double tight = 1e-12 * scale; // converged
            double loose = 1e-9 * scale; // good enough, when no further progress is possible
            Span<double> f = stackalloc double[n];
            Span<double> jac = stackalloc double[n * n];
            Span<double> delta = stackalloc double[n];
            Span<double> trial = stackalloc double[n];
            Span<double> trialF = stackalloc double[n];
            Span<double> trialJac = stackalloc double[n * n];
            Span<double> work = stackalloc double[n * n];

            double norm = system.Evaluate(x, f, jac);
            if (double.IsNaN(norm)) return false;
            for (int iteration = 0; iteration < maxIterations; iteration++)
            {
                if (norm <= tight) break;
                // the Newton step: jac * delta = -f
                for (int i = 0; i < n; i++) delta[i] = -f[i];
                jac.CopyTo(work);
                if (!SolveLinear(work, delta, n)) return false; // (almost) singular: the surfaces touch here
                double lambda = 1.0;
                bool improved = false;
                for (int halving = 0; halving < 10; halving++)
                {
                    for (int i = 0; i < n; i++) trial[i] = x[i] + lambda * delta[i];
                    double trialNorm = system.Evaluate(trial, trialF, trialJac);
                    if (trialNorm < norm)
                    {
                        trial.CopyTo(x);
                        trialF.CopyTo(f);
                        trialJac.CopyTo(jac);
                        norm = trialNorm;
                        improved = true;
                        break;
                    }
                    lambda *= 0.5;
                }
                if (!improved) break; // no more progress, decided below by the residual
                double stepSize = 0.0, size = 0.0;
                for (int i = 0; i < n; i++)
                {
                    stepSize = Math.Max(stepSize, Math.Abs(lambda * delta[i]));
                    size = Math.Max(size, Math.Abs(x[i]));
                }
                if (stepSize <= 1e-15 * (1.0 + size)) break; // the parameters don't change any more
            }
            return norm <= loose;
        }

        /// <summary>
        /// Solves a * x = b for the <paramref name="n"/> x <paramref name="n"/> matrix <paramref name="a"/> (row major, it is
        /// overwritten) by Gaussian elimination with partial pivoting; <paramref name="b"/> becomes the solution. False,
        /// when the matrix is (almost) singular.
        /// </summary>
        private static bool SolveLinear(Span<double> a, Span<double> b, int n)
        {
            double maxAbs = 0.0;
            for (int i = 0; i < n * n; i++) maxAbs = Math.Max(maxAbs, Math.Abs(a[i]));
            if (maxAbs == 0.0) return false;
            double singular = 1e-12 * maxAbs;
            for (int col = 0; col < n; col++)
            {
                int pivot = col;
                for (int row = col + 1; row < n; row++)
                {
                    if (Math.Abs(a[row * n + col]) > Math.Abs(a[pivot * n + col])) pivot = row;
                }
                if (Math.Abs(a[pivot * n + col]) <= singular) return false;
                if (pivot != col)
                {
                    for (int k = 0; k < n; k++) (a[col * n + k], a[pivot * n + k]) = (a[pivot * n + k], a[col * n + k]);
                    (b[col], b[pivot]) = (b[pivot], b[col]);
                }
                for (int row = col + 1; row < n; row++)
                {
                    double factor = a[row * n + col] / a[col * n + col];
                    if (factor == 0.0) continue;
                    for (int k = col; k < n; k++) a[row * n + k] -= factor * a[col * n + k];
                    b[row] -= factor * b[col];
                }
            }
            for (int row = n - 1; row >= 0; row--)
            {
                double sum = b[row];
                for (int k = row + 1; k < n; k++) sum -= a[row * n + k] * b[k];
                b[row] = sum / a[row * n + row];
            }
            return true;
        }
    }
}
