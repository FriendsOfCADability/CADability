using CADability.Curve2D;
using CADability.GeoObject;
using CADability.UserInterface;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace CADability
{
    /// <summary>
    /// Surface definition of a surface defined by two curves. Both curves use the standard parameter interval from 0.0 to 1.0
    /// The u-direction is provided by a combination of the two curves. The v parameter is defined by a line starting on the
    /// first curve and ending on the second curve. It is the surface described by a wire or rubber band synchronously moving along
    /// the two curves. the default parameter space is 0.0 to 1.0 on u and v.
    /// </summary>
    [Serializable()]
    public class RuledSurface : ISurfaceImpl, ISerializable, IExportStep
    {
        /// <summary>
        /// A curve of the ruled surface at a fixed v parameter: the linear interpolation between the two
        /// defining curves (v = 0 is the first curve, v = 1 the second), restricted to a parameter interval
        /// of these curves so that it can be trimmed and split. Returned by <see cref="RuledSurface.FixedV"/> when the
        /// result is not a simple line or arc.
        /// </summary>
        [Serializable()]
        private class IntermediateCurve : GeneralCurve, ISerializable
        {
            private ICurve firstCurve;
            private ICurve secondCurve;
            double v; // 0.0: firstCurve, 1.0: secondCurve, sonst dazwischen
            double startParam, endParam; // fürs Trimmen, gibt auch die Richtung an, oder?
            public IntermediateCurve(ICurve firstCurve, ICurve secondCurve, double v, double startParam, double endParam)
            {
                this.firstCurve = firstCurve.Clone(); // die werden bei Modify verändert, also nicht die originale nehmen
                this.secondCurve = secondCurve.Clone();
                this.v = v;
                this.startParam = startParam;
                this.endParam = endParam;
            }
            #region implement GeneralCurve abstract methods
            /// <inheritdoc/>
            public override IGeoObject Clone()
            {
                return new IntermediateCurve(firstCurve, secondCurve, v, startParam, endParam);
            }
            public override GeoPoint PointAt(double Position)
            {
                double p = startParam + (endParam - startParam) * Position;
                GeoPoint p1 = firstCurve.PointAt(p);
                GeoPoint p2 = secondCurve.PointAt(p);
                return p1 + v * (p2 - p1);
            }
            public override GeoVector DirectionAt(double Position)
            {
                double p = startParam + (endParam - startParam) * Position;
                GeoVector d1 = firstCurve.DirectionAt(p);
                GeoVector d2 = secondCurve.DirectionAt(p);
                return (endParam - startParam) * ((1.0 - v) * d1 + v * d2);
            }
            public override double Length
            {
                get
                {   // the TetraederHull estimate of GeneralCurve is too short by up to 0.04% (chamfer contact curves),
                    // integrate the speed instead. The save positions of both curves are where the speed may not be smooth
                    double span = endParam - startParam;
                    if (span == 0.0) return 0.0;
                    List<double> breakPoints = new List<double>();
                    foreach (double s in firstCurve.GetSavePositions()) breakPoints.Add((s - startParam) / span);
                    foreach (double s in secondCurve.GetSavePositions()) breakPoints.Add((s - startParam) / span);
                    return ArcLength.FromSpeed(t => DirectionAt(t).Length, 0.0, 1.0, breakPoints);
                }
            }
            /// <summary>
            /// The positions (between 0 and 1, exclusive) where the derivative of this curve may break: where one of the two
            /// curves has such a position (<see cref="RuledSurface.TangentBreaks"/>) within the interval of this curve.
            /// </summary>
            internal List<double> TangentBreaks()
            {
                List<double> res = new List<double>();
                if (endParam == startParam) return res;
                List<double> breaks = RuledSurface.TangentBreaks(firstCurve);
                breaks.AddRange(RuledSurface.TangentBreaks(secondCurve));
                foreach (double u in breaks)
                {
                    double p = (u - startParam) / (endParam - startParam);
                    if (p > 0.0 && p < 1.0) res.Add(p);
                }
                return res;
            }
            protected override double[] GetBasePoints()
            {
                List<double> res = new List<double>();
                res.AddRange(firstCurve.GetSavePositions());
                res.AddRange(secondCurve.GetSavePositions());
                res.Sort();
                for (int i = res.Count - 1; i > 0; --i)
                {
                    if (res[i] - res[i - 1] < 1e-3)
                    {
                        res[i - 1] = (res[i] + res[i - 1]) / 2.0;
                        res.RemoveAt(i);
                    }
                }
                if (res.Count < 4)
                {   // nur Start- und Endpunkt sind zu wenig
                    res.Add(1.0 / 3.0);
                    res.Add(2.0 / 3.0);
                    res.Sort(); // nochmal das gleiche Spielchen
                    for (int i = res.Count - 1; i > 0; --i)
                    {
                        if (res[i] - res[i - 1] < 1e-3)
                        {
                            res[i - 1] = (res[i] + res[i - 1]) / 2.0;
                            res.RemoveAt(i);
                        }
                    }
                }
                return res.ToArray();
            }
            /// <inheritdoc/>
            public override void CopyGeometry(IGeoObject ToCopyFrom)
            {
                IntermediateCurve other = ToCopyFrom as IntermediateCurve;
                this.firstCurve = other.firstCurve;
                this.secondCurve = other.secondCurve;
                this.v = other.v;
                this.startParam = other.startParam;
                this.endParam = other.endParam;
            }
            public override void Reverse()
            {
                double tmp = startParam;
                startParam = endParam;
                endParam = tmp;
            }
            public override ICurve[] Split(double Position)
            {
                double p = startParam + (endParam - startParam) * Position;
                IntermediateCurve im1 = this.Clone() as IntermediateCurve;
                IntermediateCurve im2 = this.Clone() as IntermediateCurve;
                im1.endParam = p;
                im2.startParam = p;
                return new ICurve[] { im1, im2 };
            }
            public override void Trim(double StartPos, double EndPos)
            {
                double p1 = startParam + (endParam - startParam) * StartPos;
                double p2 = startParam + (endParam - startParam) * EndPos;
                startParam = p1;
                endParam = p2;
            }
            /// <inheritdoc/>
            public override void Modify(ModOp m)
            {
                firstCurve.Modify(m);
                secondCurve.Modify(m);
                base.InvalidateSecondaryData();
            }
            #endregion
            #region ISerializable Members
            protected IntermediateCurve(SerializationInfo info, StreamingContext context)
            {
                firstCurve = info.GetValue("FirstCurve", typeof(ICurve)) as ICurve;
                secondCurve = info.GetValue("SecondCurve", typeof(ICurve)) as ICurve;
                v = info.GetDouble("V");
                startParam = info.GetDouble("StartParam");
                endParam = info.GetDouble("EndParam");
            }
            void ISerializable.GetObjectData(SerializationInfo info, StreamingContext context)
            {
                info.AddValue("FirstCurve", firstCurve);
                info.AddValue("SecondCurve", secondCurve);
                info.AddValue("V", v);
                info.AddValue("StartParam", startParam);
                info.AddValue("EndParam", endParam);
            }

            #endregion
        }
        private ICurve firstCurve; // die Kurve am Anfangspunkt des "Drahtes"
        private ICurve secondCurve; // die Kurve am Ende des "Drahtes"
        private ModOp toUnit = ModOp.Null;

        /// <summary>
        /// Creates the ruled surface between <paramref name="firstCurve"/> (v = 0) and <paramref name="secondCurve"/> (v = 1). The
        /// point at (u, v) is the linear interpolation between the points of the two curves at the same position u (0 to 1). The
        /// curves are used as they are, not copied; they should run in the same sense (start point to start point), otherwise the
        /// surface is twisted.
        /// </summary>
        /// <param name="firstCurve">the curve at v = 0</param>
        /// <param name="secondCurve">the curve at v = 1</param>
        public RuledSurface(ICurve firstCurve, ICurve secondCurve)
        {
            this.firstCurve = firstCurve;
            this.secondCurve = secondCurve;
#if DEBUG
#endif
        }
        /// <summary>
        /// The curve at v = 0. It is the object the surface works with, not a copy; do not modify it.
        /// </summary>
        public ICurve FirstCurve
        {
            get
            {
                return firstCurve;
            }
        }
        /// <summary>
        /// The curve at v = 1. It is the object the surface works with, not a copy; do not modify it.
        /// </summary>
        public ICurve SecondCurve
        {
            get
            {
                return secondCurve;
            }
        }
        /// <summary>
        /// Returns a NURBS surface which is this surface within <paramref name="precision"/>, with the same rulings: cubic
        /// in u at most, linear in v (the rulings), with u and v from 0 to 1. It is the surface a face on this surface is
        /// written with to a STEP file. Except in pieces between two arcs (see below) it has the uv system of this surface.
        /// <para>
        /// Both curves are interpolated by cubic splines at the same parameters, so they share the knots, and the point of
        /// a spline at u is the point of its curve at u: the rulings of the NURBS surface connect the same points as the
        /// rulings of this surface. The deviation is the distance of the points with the same parameter; it is checked at
        /// three positions in each interval between two interpolation parameters, and an interval that deviates more than
        /// <paramref name="precision"/> is split into as many parts as the error order of cubic interpolation (h^4)
        /// predicts to be necessary (the method of <see cref="BSpline.Approximate(Func{double, GeoPoint}, double, double, double, int)"/>
        /// and <see cref="ISurfaceImpl.Approximate"/>).
        /// </para>
        /// <para>
        /// The number of interpolation points is limited: 64 for each piece (see below) and 1000 more for all pieces
        /// together. Where that does not suffice the precision is not reached, and the points are spread: within a piece
        /// over all intervals which need more, and over the pieces which need more than their share.
        /// </para>
        /// <para>
        /// A curve with corners (a path, a polyline, a spline with multiple knots) cannot be met by a single smooth spline.
        /// The parameter range is split at the corners of both curves (<see cref="TangentBreaks"/>; a corner of one curve
        /// is a knot of the surface and so of both), each piece is approximated on its own, and the pieces are joined with
        /// knots of the multiplicity of the degree, as <see cref="ExportStep.ToBSpline"/> does it for a single curve: the
        /// surface passes through the corners and keeps them. A corner of a curve of another type, which does not tell
        /// where its corners are, is found when the splines do not converge as they do on a smooth curve: there the jump
        /// of <see cref="ICurve.DirectionAt"/> is located by bisection, and the piece is split.
        /// </para>
        /// <para>
        /// Where both curves are lines in their parameter (two lines, two polylines), the piece is linear in u as well and
        /// exact. Where both are circular or elliptical arcs with the same sweep angle (two circles, the arcs of an outline
        /// and of its offset), the piece is rational quadratic and exact (<see cref="NurbsPiece.Arcs"/>); there the
        /// parameter u of the result is not exactly the one of this surface, the rulings are the same. An arc opposite to
        /// any other curve is approximated like any curve: the surface is not a rational one. The result has the highest
        /// degree of its pieces: a bilinear patch or a strip of them for lines, degree 2 for lines and arcs.
        /// </para>
        /// </summary>
        /// <param name="precision">the maximum deviation, 0.0: a small fraction of the extent of the curves</param>
        internal NurbsSurface MakeNurbsSurface(double precision = 0.0)
        {
            const int initialIntervals = 8; // of the whole parameter range; a piece between two corners gets its share
            const int minInitialIntervals = 3; // of a piece: four points, a single cubic segment
            const int maxCount = 1000; // interpolation points, avoids absurd surfaces; there the precision may not be reached
            const int guaranteedCount = 64; // interpolation points every piece may use, whatever the other pieces needed
            const double minInterval = 1.0 / (1L << 40); // don't split intervals any further (at an unknown corner of a curve)
            const int maxSplit = 16; // the h^4 prediction is not reliable at corners or with very large deviations
            const int cubic = 3;
            const double breakWidth = 1e-13; // a corner of a curve of unknown type is located that precisely
            const double breakJump = 1e-5; // a jump of the derivative by this share of its length is a corner
            const double minPiece = 1e-10; // no piece shorter than this, as for the known corners
            const int maxBreaks = 1000; // corners found this way; more of them are rounded off
            int breaksFound = 0;
            // Where the deviation is checked within an interval: the middle and the inner Gauss-Lobatto points
            // (1 -/+ 1/sqrt(5))/2. The deviation of an interpolating spline is a smooth bump between two interpolation
            // points, three positions sample it well enough. They are deliberately no simple fractions: a periodic curve
            // (a sine wave) returns to its chord at simple fractions of its length, and with the middle as the only check
            // position the spline through the two end points of a full wave, a line, was found to be precise.
            double[] checkPositions = new double[] { 0.5 - 0.5 / Math.Sqrt(5.0), 0.5, 0.5 + 0.5 / Math.Sqrt(5.0) };
            Dictionary<double, (GeoPoint, GeoPoint)> samples = new Dictionary<double, (GeoPoint, GeoPoint)>();
            (GeoPoint first, GeoPoint second) Sample(double u)
            {
                if (!samples.TryGetValue(u, out (GeoPoint, GeoPoint) p)) samples[u] = p = (firstCurve.PointAt(u), secondCurve.PointAt(u));
                return p;
            }
            if (precision <= 0.0)
            {
                BoundingBox ext = BoundingBox.Empty;
                for (int i = 0; i <= initialIntervals; i++)
                {
                    ext.MinMax(Sample((double)i / initialIntervals).first);
                    ext.MinMax(Sample((double)i / initialIntervals).second);
                }
                precision = ext.Size * 1e-6;
                if (precision <= 0.0) precision = Precision.eps; // all points coincide
            }

            // The pieces without a corner: bounds[i] to bounds[i + 1]
            List<double> bounds = new List<double> { 0.0 };
            List<double> breaks = TangentBreaks(firstCurve);
            breaks.AddRange(TangentBreaks(secondCurve));
            breaks.Sort();
            foreach (double u in breaks)
            {   // the same corner in both curves is found twice, the parameters may differ by rounding
                if (u - bounds[bounds.Count - 1] > minPiece && 1.0 - u > minPiece) bounds.Add(u);
            }
            bounds.Add(1.0);

            Nurbs<GeoPoint, GeoPointPole> nurbs1 = null, nurbs2 = null;
            bool Interpolate(List<double> at, int degree)
            {
                GeoPoint[] through1 = new GeoPoint[at.Count], through2 = new GeoPoint[at.Count];
                for (int i = 0; i < at.Count; i++) (through1[i], through2[i]) = Sample(at[i]);
                try
                {   // the knots depend on the parameters only: they are the same for both splines
                    Nurbs<GeoPoint, GeoPointPole> n1 = new Nurbs<GeoPoint, GeoPointPole>(through1, at, Math.Min(degree, at.Count - 1));
                    Nurbs<GeoPoint, GeoPointPole> n2 = new Nurbs<GeoPoint, GeoPointPole>(through2, at, Math.Min(degree, at.Count - 1));
                    nurbs1 = n1;
                    nurbs2 = n2;
                    return true;
                }
                catch (NurbsException)
                {
                    return false; // keep the last usable result
                }
            }
            // The largest deviation of the two splines from their curves within the interval ua...ub. The deviation of
            // the surfaces at (u, v) is not larger than the larger one of the deviations of the two curves at u.
            double Deviation(double ua, double ub)
            {
                double error = 0.0;
                foreach (double q in checkPositions)
                {
                    double u = ua + (ub - ua) * q;
                    (GeoPoint p1, GeoPoint p2) = Sample(u);
                    error = Math.Max(error, Math.Max(nurbs1.CurvePoint(u) | p1, nurbs2.CurvePoint(u) | p2));
                }
                return error;
            }
            List<double> InitialNodes(double a, double b)
            {
                int n = Math.Max(minInitialIntervals, (int)Math.Ceiling(initialIntervals * (b - a) - 1e-9));
                List<double> res = new List<double>();
                for (int i = 0; i < n; i++) res.Add(a + (b - a) * i / n);
                res.Add(b);
                return res;
            }
            // Both curves are lines in their parameter between a and b (two lines, segments of polylines). It is checked
            // in all initial intervals, at their ends as well, not only between the two end points.
            bool IsLinear(double a, double b)
            {
                if (!Interpolate(new List<double> { a, b }, 1)) return false;
                List<double> initial = InitialNodes(a, b);
                for (int i = 0; i < initial.Count - 1; i++)
                {
                    (GeoPoint p1, GeoPoint p2) = Sample(initial[i]);
                    if (Deviation(initial[i], initial[i + 1]) > precision || (nurbs1.CurvePoint(initial[i]) | p1) > precision || (nurbs2.CurvePoint(initial[i]) | p2) > precision) return false;
                }
                return true;
            }
            // A break of the derivative of one of the curves between lo and hi, which TangentBreaks does not know: a
            // corner of a curve of another type, or NaN. The interval is halved towards the half over which the
            // derivative changes more. Over the remaining 1e-13 of the parameter range the derivative of a smooth curve
            // does not change noticeably, however narrow its bends are, a jump is still there.
            double FindBreak(ICurve curve, double lo, double hi)
            {
                GeoVector dlo = curve.DirectionAt(lo), dhi = curve.DirectionAt(hi);
                while (hi - lo > breakWidth)
                {
                    double m = (lo + hi) / 2.0;
                    GeoVector dm = curve.DirectionAt(m);
                    if ((dm - dlo).Length >= (dhi - dm).Length)
                    {
                        hi = m;
                        dhi = dm;
                    }
                    else
                    {
                        lo = m;
                        dlo = dm;
                    }
                }
                if ((dhi - dlo).Length > breakJump * Math.Max(dlo.Length, dhi.Length)) return (lo + hi) / 2.0;
                return double.NaN; // also when the derivative is not a number
            }
            List<(double lo, double hi)> smooth = new List<(double lo, double hi)>(); // where FindBreak found nothing
            bool outOfPoints = false; // Approximate could not refine all intervals that fail: maxNodes did not suffice
            // Sets nurbs1 and nurbs2 to cubic splines which are the curves between a and b within the precision, as far
            // as maxNodes interpolation points allow, and returns NaN. When the splines do not converge in an interval
            // because a curve has a corner there, nothing is set and the parameter of the corner is returned: the caller
            // splits the piece there.
            double Approximate(double a, double b, int maxNodes)
            {
                List<double> nodes = InitialNodes(a, b);
                bool refined = false;
                while (Interpolate(nodes, cubic))
                {
                    // All intervals are checked in every round, not only the new ones: interpolation is not local, so
                    // adding points changes the splines in the neighbouring intervals as well. The points of the curves
                    // are cached.
                    List<(int index, double error)> failed = new List<(int index, double error)>();
                    for (int i = 0; i < nodes.Count - 1; i++)
                    {
                        if (nodes[i + 1] - nodes[i] <= minInterval) continue;
                        double error = Deviation(nodes[i], nodes[i + 1]);
                        if (error > precision) failed.Add((i, error));
                    }
                    if (failed.Count == 0) break;
                    if (refined && breaksFound < maxBreaks)
                    {
                        // An interval which was refined according to the error of the interval it comes from and still
                        // fails: h^4 does not hold, as at a corner, where the error decreases with h only. A corner at
                        // an interpolation point belongs to the interval on either side, so the neighbours are searched
                        // as well.
                        foreach ((int index, double error) in failed)
                        {
                            double lo = nodes[Math.Max(0, index - 1)], hi = nodes[Math.Min(nodes.Count - 1, index + 2)];
                            if (smooth.Exists(known => known.lo <= lo && hi <= known.hi)) continue;
                            foreach (ICurve curve in new ICurve[] { firstCurve, secondCurve })
                            {
                                double found = FindBreak(curve, lo, hi);
                                if (found - a > minPiece && b - found > minPiece)
                                {
                                    ++breaksFound;
                                    nurbs1 = nurbs2 = null;
                                    return found;
                                }
                            }
                            smooth.Add((lo, hi));
                        }
                    }
                    int budget = maxNodes - nodes.Count;
                    if (budget <= 0)
                    {
                        outOfPoints = true;
                        break;
                    }
                    // The error of cubic interpolation decreases with h^4, so splitting an interval with the error e into
                    // k parts leaves about e/k^4. An interval that still fails is split again in the next round. The
                    // intervals with the largest error are served first, in case the budget doesn't suffice for all.
                    failed.Sort((x, y) => y.error.CompareTo(x.error));
                    // When the budget doesn't suffice for the predicted number of parts, the largest number of parts is
                    // reduced: many intervals split into a few parts each are better than a few intervals split into
                    // many, which would leave the rest of the piece as coarse as it is (as BSpline.Approximate does it).
                    int Parts(double error, int cap) => Math.Max(2, Math.Min(cap, (int)Math.Ceiling(Math.Pow(error / precision, 0.25))));
                    int maxParts = maxSplit;
                    while (maxParts > 2 && failed.Sum(f => Parts(f.error, maxParts) - 1) > budget) maxParts--;
                    Dictionary<int, int> splitInto = new Dictionary<int, int>();
                    foreach ((int index, double error) in failed)
                    {
                        int k = Parts(error, maxParts);
                        k = Math.Min(k, budget + 1);
                        if (k < 2)
                        {   // budget exhausted
                            outOfPoints = true;
                            break;
                        }
                        splitInto[index] = k;
                        budget -= k - 1;
                    }
                    if (splitInto.Count == 0) break;
                    List<double> finer = new List<double>();
                    for (int i = 0; i < nodes.Count - 1; i++)
                    {
                        finer.Add(nodes[i]);
                        if (splitInto.TryGetValue(i, out int k))
                        {
                            for (int j = 1; j < k; j++) finer.Add(nodes[i] + (nodes[i + 1] - nodes[i]) * j / k);
                        }
                    }
                    finer.Add(nodes[nodes.Count - 1]);
                    nodes = finer;
                    refined = true;
                }
                return double.NaN;
            }

            // The pieces of the surface from 0 to 1, each one a clamped spline for both curves with the same knots and
            // weights: of degree 1 where both curves are lines in their parameter, exact; rational of degree 2 where both
            // are arcs with the same sweep angle, exact; cubic splines within the precision otherwise.
            List<NurbsPiece> pieces = new List<NurbsPiece>();
            int pool = maxCount; // interpolation points beyond the guaranteed ones, for all pieces together
            int share = maxCount; // of the pool, the most a single piece may take
            // The points each approximated piece took from the pool, int.MaxValue when they did not suffice for it
            List<int> taken = new List<int>();
            void AddPieces(double a, double b)
            {
                if (IsLinear(a, b))
                {
                    pieces.Add(NurbsPiece.Line(a, b, Sample(a), Sample(b)));
                    return;
                }
                NurbsPiece arcs = NurbsPiece.Arcs(a, b, firstCurve, secondCurve);
                if (arcs != null)
                {
                    pieces.Add(arcs);
                    return;
                }
                nurbs1 = nurbs2 = null;
                outOfPoints = false;
                double corner = Approximate(a, b, guaranteedCount + Math.Min(pool, share));
                if (!double.IsNaN(corner))
                {   // a corner the curve did not tell: two pieces
                    AddPieces(a, corner);
                    AddPieces(corner, b);
                }
                else if (nurbs1 != null && nurbs1.UDegree == cubic)
                {
                    int fromPool = Math.Max(0, nurbs1.Poles.Length - guaranteedCount);
                    pool -= fromPool;
                    if (outOfPoints) taken.Add(int.MaxValue);
                    else if (fromPool > 0) taken.Add(fromPool);
                    double[] kn = nurbs1.UKnots; // flat and clamped: a (degree + 1) times, the inner knots, b (degree + 1) times
                    double[] inner = new double[kn.Length - 2 * (cubic + 1)];
                    Array.Copy(kn, cubic + 1, inner, 0, inner.Length);
                    pieces.Add(new NurbsPiece { degree = cubic, poles1 = nurbs1.Poles, poles2 = nurbs2.Poles, innerKnots = inner, end = b });
                }
                else
                {   // cannot happen with four or more distinct parameters; connect the ends rather than fail
                    pieces.Add(NurbsPiece.Line(a, b, Sample(a), Sample(b)));
                }
            }
            for (int i = 0; i < bounds.Count - 1; i++) AddPieces(bounds[i], bounds[i + 1]);
            if (taken.Count > 1 && taken.Contains(int.MaxValue))
            {
                // The pool did not suffice, and the pieces took from it in their order: the first ones all they asked
                // for, those behind them nothing. The pieces are made once more with the pool spread over them: a piece
                // which needs less than its share gets it, what it leaves is shared by the others. (The points of the
                // curves are cached, the second pass evaluates the curves only where it places other points.)
                taken.Sort();
                int remaining = maxCount;
                for (int i = 0; i < taken.Count; i++)
                {
                    share = remaining / (taken.Count - i);
                    if (taken[i] > share) break; // this one and all behind it get the same share
                    remaining -= taken[i];
                }
                pieces.Clear();
                taken.Clear();
                smooth.Clear();
                pool = maxCount;
                breaksFound = 0;
                for (int i = 0; i < bounds.Count - 1; i++) AddPieces(bounds[i], bounds[i + 1]);
            }

            // Concatenate the pieces with the highest of their degrees: a bilinear patch or a strip of them for lines, of
            // degree 2 for lines and arcs, cubic with an approximated piece. The last pole of a piece and the first pole
            // of the next one are the same point, the corner, so it is used only once, and the knot there has the
            // multiplicity of the degree. The splines are made with the parameters of the curves, the knots need no mapping.
            int degree = 1;
            foreach (NurbsPiece piece in pieces) degree = Math.Max(degree, piece.degree);
            List<GeoPoint> poles1 = new List<GeoPoint>(), poles2 = new List<GeoPoint>();
            List<double> weights = new List<double>();
            List<double> uKnots = new List<double>();
            bool rational = false;
            for (int j = 0; j <= degree; j++) uKnots.Add(0.0);
            for (int i = 0; i < pieces.Count; i++)
            {
                NurbsPiece piece = pieces[i];
                while (piece.degree < degree) piece = piece.Elevated();
                if (piece.bezier)
                {
                    foreach (double knot in piece.innerKnots) for (int j = 0; j < degree; j++) uKnots.Add(knot);
                }
                else uKnots.AddRange(piece.innerKnots);
                for (int j = 0; j < (i == pieces.Count - 1 ? degree + 1 : degree); j++) uKnots.Add(piece.end);
                for (int j = i == 0 ? 0 : 1; j < piece.poles1.Length; j++)
                {
                    poles1.Add(piece.poles1[j]);
                    poles2.Add(piece.poles2[j]);
                    weights.Add(piece.weights == null ? 1.0 : piece.weights[j]);
                }
                rational |= piece.weights != null;
            }
            GeoPoint[,] poles = new GeoPoint[poles1.Count, 2];
            double[,] bothWeights = rational ? new double[poles1.Count, 2] : null;
            for (int i = 0; i < poles1.Count; ++i)
            {
                poles[i, 0] = poles1[i];
                poles[i, 1] = poles2[i];
                if (rational) bothWeights[i, 0] = bothWeights[i, 1] = weights[i];
            }
            return new NurbsSurface(poles, bothWeights, uKnots.ToArray(), new double[] { 0.0, 0.0, 1.0, 1.0 }, degree, 1, false, false);
        }
        /// <summary>
        /// A piece of the surface of <see cref="MakeNurbsSurface"/> between two parameters where a curve may have a
        /// corner: the poles of both curves from the start to the end of the piece, with common weights and knots.
        /// </summary>
        private class NurbsPiece
        {
            public int degree;
            public double end; // the parameter where the piece ends; it starts where the previous one ends
            public GeoPoint[] poles1, poles2;
            public double[] weights; // of the poles of both curves, null: not rational
            /// <summary>
            /// The piece consists of Bézier segments: <see cref="innerKnots"/> are the parameters where they are joined, each
            /// one a knot with the multiplicity of the degree. Otherwise innerKnots are the inner knots as they are.
            /// </summary>
            public bool bezier;
            public double[] innerKnots;

            /// <summary>Both curves are lines in their parameter: the piece between the points at its ends.</summary>
            public static NurbsPiece Line(double a, double b, (GeoPoint first, GeoPoint second) start, (GeoPoint first, GeoPoint second) end)
            {
                return new NurbsPiece
                {
                    degree = 1,
                    end = b,
                    bezier = true,
                    innerKnots = new double[0],
                    poles1 = new GeoPoint[] { start.first, end.first },
                    poles2 = new GeoPoint[] { start.second, end.second }
                };
            }
            /// <summary>
            /// The exact piece between <paramref name="a"/> and <paramref name="b"/> if both curves are circular or elliptical
            /// arcs there with the same sweep angle (of either sign), null otherwise. Each arc is split into the same
            /// number of parts of at most 90 degrees, and each part is a rational quadratic Bézier segment (the standard
            /// representation of a conic, as <see cref="ExportStep.ExactBSpline"/> writes an arc: the middle pole is the
            /// intersection of the tangents at the ends, its weight the cosine of half the sweep of the part). The weights
            /// depend on the sweep angle only, so they are the same for both arcs, and with them the angle of the point at
            /// a parameter, counted from the start of the arc: the rulings connect the same points as those of the ruled
            /// surface. The parameter itself is not proportional to the angle within a part (it differs by up to 1 % of a
            /// part of 90 degrees). That is also why an arc cannot be exact opposite to any other curve, a line or an arc with
            /// another sweep angle: the other curve would have to be written with the parameter of the rational arc, which
            /// no spline with these weights can do.
            /// </summary>
            public static NurbsPiece Arcs(double a, double b, ICurve firstCurve, ICurve secondCurve)
            {
                if (!ArcBetween(firstCurve, a, b, out Ellipse arc1, out double start1, out double sweep1)) return null;
                if (!ArcBetween(secondCurve, a, b, out Ellipse arc2, out double start2, out double sweep2)) return null;
                if (Math.Abs(Math.Abs(sweep1) - Math.Abs(sweep2)) > 1e-12 || Math.Abs(sweep1) < 1e-9) return null;
                int n = Math.Max(1, (int)Math.Ceiling(Math.Abs(sweep1) / (Math.PI / 2.0) - 1e-9));
                double w = Math.Cos(sweep1 / n / 2.0);
                NurbsPiece res = new NurbsPiece { degree = 2, end = b, bezier = true };
                res.innerKnots = new double[n - 1];
                for (int i = 1; i < n; i++) res.innerKnots[i - 1] = a + (b - a) * i / n;
                res.weights = new double[2 * n + 1];
                for (int i = 0; i <= 2 * n; i++) res.weights[i] = (i & 1) == 0 ? 1.0 : w;
                GeoPoint[] Poles(Ellipse arc, double start, double sweep)
                {
                    GeoPoint[] p = new GeoPoint[2 * n + 1];
                    for (int i = 0; i <= 2 * n; i++)
                    {   // the points on the arc and, between them, the intersections of their tangents
                        double angle = start + sweep * i / (2 * n);
                        double f = (i & 1) == 0 ? 1.0 : 1.0 / w;
                        p[i] = arc.Center + (f * Math.Cos(angle)) * arc.MajorAxis + (f * Math.Sin(angle)) * arc.MinorAxis;
                    }
                    return p;
                }
                res.poles1 = Poles(arc1, start1, sweep1);
                res.poles2 = Poles(arc2, start2, sweep2);
                return res;
            }
            /// <summary>
            /// Is <paramref name="curve"/> an arc between its positions <paramref name="a"/> and <paramref name="b"/>: an
            /// <see cref="Ellipse"/> or a part of a single segment of a <see cref="Path"/> which is one? Returns the arc
            /// and the angle (parameter of the ellipse) at a and from a to b.
            /// </summary>
            private static bool ArcBetween(ICurve curve, double a, double b, out Ellipse arc, out double start, out double sweep)
            {
                arc = null;
                start = sweep = 0.0;
                if (curve is Ellipse ellipse)
                {
                    arc = ellipse;
                    start = ellipse.StartParameter + a * ellipse.SweepParameter;
                    sweep = (b - a) * ellipse.SweepParameter;
                    return true;
                }
                if (curve is Path path && path.CurveCount > 0)
                {   // each segment covers the same share of the parameter
                    int n = path.CurveCount;
                    int i = Math.Max(0, Math.Min(n - 1, (int)Math.Floor((a + b) / 2.0 * n)));
                    double sa = a * n - i, sb = b * n - i;
                    if (sa < -1e-9 || sb > 1.0 + 1e-9) return false; // more than one segment
                    return ArcBetween(path.Curve(i), Math.Max(0.0, sa), Math.Min(1.0, sb), out arc, out start, out sweep);
                }
                return false;
            }
            /// <summary>
            /// The same piece with a degree higher by one. Only for Bézier segments (<see cref="bezier"/>): the poles of
            /// each segment are raised in homogeneous coordinates.
            /// </summary>
            public NurbsPiece Elevated()
            {
                int d = degree, segments = innerKnots.Length + 1;
                NurbsPiece res = new NurbsPiece { degree = d + 1, end = end, bezier = true, innerKnots = innerKnots };
                res.poles1 = new GeoPoint[segments * (d + 1) + 1];
                res.poles2 = new GeoPoint[segments * (d + 1) + 1];
                if (weights != null) res.weights = new double[segments * (d + 1) + 1];
                for (int s = 0; s < segments; s++)
                {
                    for (int i = 0; i <= d + 1; i++)
                    {   // Q[i] = i/(d+1) P[i-1] + (1 - i/(d+1)) P[i], with weighted poles
                        double f = (double)i / (d + 1);
                        int lower = s * d + Math.Max(0, i - 1), upper = s * d + Math.Min(d, i);
                        double wl = f * (weights == null ? 1.0 : weights[lower]), wu = (1.0 - f) * (weights == null ? 1.0 : weights[upper]);
                        double sum = wl + wu;
                        int k = s * (d + 1) + i;
                        res.poles1[k] = Combine(poles1[lower], wl / sum, poles1[upper], wu / sum);
                        res.poles2[k] = Combine(poles2[lower], wl / sum, poles2[upper], wu / sum);
                        if (weights != null) res.weights[k] = sum;
                    }
                }
                return res;
            }
            private static GeoPoint Combine(GeoPoint p, double fp, GeoPoint q, double fq)
            {
                if (fq == 0.0) return p; // the ends exactly
                if (fp == 0.0) return q;
                return new GeoPoint(fp * p.x + fq * q.x, fp * p.y + fq * q.y, fp * p.z + fq * q.z);
            }
        }
        /// <summary>
        /// The parameters (positions between 0 and 1, exclusive) where <paramref name="curve"/> may have a corner or
        /// another break of its derivative: the joints of the segments of a <see cref="Path"/>, the vertices of a
        /// <see cref="Polyline"/>, the knots of a <see cref="BSpline"/> with at least the multiplicity of its degree, and
        /// the same inside the segments of a path and in the two curves of a curve of constant v of a ruled surface
        /// (<see cref="FixedV"/>). A smooth spline cannot follow the curve across such a parameter. A
        /// joint is returned also when the curve is tangential there: the derivative by the parameter still changes its
        /// length with the length of the segments, and a knot too many costs a few poles but no precision.
        /// </summary>
        private static List<double> TangentBreaks(ICurve curve)
        {
            List<double> res = new List<double>();
            void Collect(ICurve c, double start, double length)
            {   // the position p of c is the position start + p * length of curve
                if (c is Path path)
                {   // each segment covers the same share of the parameter
                    int n = path.CurveCount;
                    for (int i = 0; i < n; i++)
                    {
                        if (i > 0) res.Add(start + length * i / n);
                        Collect(path.Curve(i), start + length * i / n, length / n);
                    }
                }
                else if (c is Polyline polyline)
                {   // the parameter counts the segments
                    int n = polyline.Vertices.Length - (polyline.IsClosed ? 0 : 1);
                    for (int i = 1; i < n; i++) res.Add(start + length * i / n);
                }
                else if (c is BSpline bsp)
                {
                    double[] knots = bsp.Knots;
                    int[] multiplicities = bsp.Multiplicities;
                    if (knots == null || multiplicities == null) return;
                    for (int i = 0; i < knots.Length; i++)
                    {
                        if (multiplicities[i] < bsp.Degree) continue;
                        double p = c.ParameterToPosition(knots[i]);
                        if (p > 0.0 && p < 1.0) res.Add(start + length * p);
                    }
                }
                else if (c is IntermediateCurve intermediate)
                {   // a curve of constant v of a ruled surface, a curve of this surface in a chamfer for instance
                    foreach (double p in intermediate.TangentBreaks()) res.Add(start + length * p);
                }
            }
            Collect(curve, 0.0, 1.0);
            return res;
        }
        #region ISurfaceImpl Overrides
        /// <inheritdoc/>
        public override GeoPoint PointAt(GeoPoint2D uv)
        {
            GeoPoint p1 = firstCurve.PointAt(uv.x);
            GeoPoint p2 = secondCurve.PointAt(uv.x);
            return p1 + uv.y * (p2 - p1);
        }
        /// <inheritdoc/>
        public override GeoVector UDirection(GeoPoint2D uv)
        {
            GeoVector v1 = firstCurve.DirectionAt(uv.x);
            GeoVector v2 = secondCurve.DirectionAt(uv.x);
            return (1.0 - uv.y) * v1 + uv.y * v2;
        }
        /// <inheritdoc/>
        public override GeoVector VDirection(GeoPoint2D uv)
        {
            GeoPoint p1 = firstCurve.PointAt(uv.x);
            GeoPoint p2 = secondCurve.PointAt(uv.x);
            return p2 - p1; // ist ja auf die Länge bezogen, wie es sein soll
        }
        /// <inheritdoc/>
        public override void DerivativeAt(GeoPoint2D uv, out GeoPoint location, out GeoVector du, out GeoVector dv)
        {
            GeoPoint p1 = firstCurve.PointAt(uv.x);
            GeoPoint p2 = secondCurve.PointAt(uv.x);
            location = p1 + uv.y * (p2 - p1);
            GeoVector v1 = firstCurve.DirectionAt(uv.x);
            GeoVector v2 = secondCurve.DirectionAt(uv.x);
            du = ((1.0 - uv.y) * v1 + uv.y * v2); // hier stand 0.5 * davor, was m.E. falsch war
            dv = p2 - p1;
        }
        /// <inheritdoc/>
        public override void Derivative2At(GeoPoint2D uv, out GeoPoint location, out GeoVector du, out GeoVector dv, out GeoVector duu, out GeoVector dvv, out GeoVector duv)
        {
            GeoPoint p1, p2;
            GeoVector dir11, dir12, dir21, dir22;
            bool ok1 = firstCurve.TryPointDeriv2At(uv.x, out p1, out dir11, out dir12);
            bool ok2 = secondCurve.TryPointDeriv2At(uv.x, out p2, out dir21, out dir22);
            if (ok1 && ok2)
            {   // noch nicht ausführlich getestet
                // base.Derivative2At(uv, out location, out du, out dv, out duu, out dvv, out duv); sollte das gleiche Ergebnis liefern
                location = p1 + uv.y * (p2 - p1);
                du = ((1.0 - uv.y) * dir11 + uv.y * dir21);
                duu = ((1.0 - uv.y) * dir12 + uv.y * dir22);
                dv = p2 - p1;
                duv = dir21 - dir11; // d/du of dv = p2 - p1
                dvv = GeoVector.NullVector; // the surface is linear in v
            }
            else
            {
                base.Derivative2At(uv, out location, out du, out dv, out duu, out dvv, out duv);
            }
        }
        /// <inheritdoc/>
        public override ICurve FixedU(double u, double vmin, double vmax)
        {
            GeoPoint p1 = PointAt(new GeoPoint2D(u, vmin));
            GeoPoint p2 = PointAt(new GeoPoint2D(u, vmax));
            Line l = Line.Construct();
            l.SetTwoPoints(p1, p2);
            return l;
        }
        /// <inheritdoc/>
        public override ICurve FixedV(double v, double umin, double umax)
        {
            if (firstCurve is Line && secondCurve is Line)
            {
                Line res = Line.Construct();
                res.SetTwoPoints(PointAt(new GeoPoint2D(umin, v)), PointAt(new GeoPoint2D(umax, v)));
                return res;
            }
            else if (firstCurve is Ellipse && secondCurve is Ellipse)
            {
                Ellipse e1 = firstCurve as Ellipse;
                Ellipse e2 = secondCurve as Ellipse;
                if (Precision.SameDirection(e1.Plane.Normal, e2.Plane.Normal, false) &&
                    Precision.SameDirection(e1.Plane.DirectionX, e2.Plane.DirectionX, false) &&
                    Precision.SameDirection(e1.Plane.DirectionY, e2.Plane.DirectionY, false))
                {
                    if (e1.StartParameter == e2.StartParameter && e1.SweepParameter == e2.SweepParameter && e1.IsCircle && e2.IsCircle)
                    {   // also zwei Kreisbögen, die parallel sind und auch gleiche Start und Endwinkel haben
                        Ellipse e3 = e1.Clone() as Ellipse;
                        e3.Center = e1.Center + v * (e2.Center - e1.Center);
                        e3.Radius = e1.Radius + v * (e2.Radius - e1.Radius); // Radius verändert sich linear
                        double sw = e3.SweepParameter;
                        double sp = e3.StartParameter;
                        e3.StartParameter = sp + umin * sw;
                        e3.SweepParameter = (umax - umin) * sw;
                        return e3;
                    }
                }
            }
            if (BoundaryCurve(v, umin, umax) is ICurve boundary) return boundary;
            // the general case: a curve blended of both
            return new IntermediateCurve(firstCurve, secondCurve, v, umin, umax);
        }
        /// <summary>
        /// The parameter line at v = 0 or v = 1 is one of the two curves this surface is made of: returns that curve itself
        /// (a clone), trimmed to the u range and reversed when <paramref name="umin"/> is greater than <paramref name="umax"/>,
        /// instead of an <see cref="IntermediateCurve"/>, which is a <see cref="GeneralCurve"/> and only approximated by
        /// everything that needs to know the kind of curve (the STEP export, intersections, the display). Null when v is
        /// not a boundary, the u range is empty or leaves the curve (0 to 1), or the curve cannot be trimmed to it.
        /// <para>
        /// The parameter of the trimmed curve is not necessarily linear in u (a path trimmed within a segment), but
        /// its start point, end point and direction are those of the parameter line.
        /// </para>
        /// </summary>
        private ICurve BoundaryCurve(double v, double umin, double umax)
        {
            const double eps = 1e-12; // in the 0..1 parameter space
            ICurve source;
            if (Math.Abs(v) < eps) source = firstCurve;
            else if (Math.Abs(v - 1.0) < eps) source = secondCurve;
            else return null;
            double u0 = Math.Min(umin, umax), u1 = Math.Max(umin, umax);
            if (u0 < -eps || u1 > 1.0 + eps || u1 - u0 < 1e-9) return null;
            u0 = Math.Max(u0, 0.0);
            u1 = Math.Min(u1, 1.0);
            try
            {
                ICurve res = source.Clone();
                if (u0 > 0.0 || u1 < 1.0) res.Trim(u0, u1);
                if (umin > umax) res.Reverse();
                // not every curve trims exactly at the given parameters: only use the result when it is that part of the curve
                double prec = 1e-6 * ((source.PointAt(u0) | source.PointAt(u1)) + source.Length);
                if ((res.StartPoint | source.PointAt(umin > umax ? u1 : u0)) > prec || (res.EndPoint | source.PointAt(umin > umax ? u0 : u1)) > prec) return null;
                return res;
            }
            catch (Exception)
            {
                return null;
            }
        }
        /// <inheritdoc/>
        public override ISurface Clone()
        {
            return new RuledSurface(firstCurve.Clone(), secondCurve.Clone()); // need to clone the curves, because the new surface might be modified
        }
        /// <inheritdoc/>
        public override void CopyData(ISurface CopyFrom)
        {
            RuledSurface other = CopyFrom as RuledSurface;
            this.firstCurve = other.firstCurve;
            this.secondCurve = other.secondCurve;
        }
        /// <inheritdoc/>
        public override void GetNaturalBounds(out double umin, out double umax, out double vmin, out double vmax)
        {
            umin = 0.0;
            umax = 1.0;
            vmin = 0.0;
            vmax = 1.0;
        }
        /// <inheritdoc/>
        public override IDualSurfaceCurve[] GetPlaneIntersection(PlaneSurface pl, double umin, double umax, double vmin, double vmax, double precision)
        {
            return ExactPlaneIntersection(pl, umin, umax, vmin, vmax) ?? base.GetPlaneIntersection(pl, umin, umax, vmin, vmax, precision);
        }

        /// <summary>
        /// The intersection with a plane in the special cases where it is known exactly: two lines parallel to the plane give
        /// a line, two circular arcs in planes parallel to it, which turn alike, give a circular arc, and two curves which lie
        /// in planes parallel to the plane give the curve of constant v between them. Null, if none of these cases applies.
        /// </summary>
        private IDualSurfaceCurve[] ExactPlaneIntersection(PlaneSurface pl, double umin, double umax, double vmin, double vmax)
        {
            if (firstCurve is Line && secondCurve is Line)
            {
                if (Precision.IsPerpendicular(firstCurve.StartDirection, pl.Normal, false) &&
                    Precision.IsPerpendicular(secondCurve.StartDirection, pl.Normal, false))
                {   // a plane parallel to both lines
                    GeoPoint sp1, ep1, sp2, ep2;
                    sp1 = firstCurve.PointAt(umin);
                    ep1 = secondCurve.PointAt(umin);
                    sp2 = firstCurve.PointAt(umax);
                    ep2 = secondCurve.PointAt(umax);
                    GeoPoint2D[] ip1 = pl.GetLineIntersection(sp1, ep1 - sp1);
                    GeoPoint2D[] ip2 = pl.GetLineIntersection(sp2, ep2 - sp2);
                    if (ip1.Length == 1 && ip2.Length == 1)
                    {
                        GeoPoint sp = pl.PointAt(ip1[0]);
                        GeoPoint ep = pl.PointAt(ip2[0]);
                        double v = Geometry.LinePar(sp1, ep1, sp);
                        Line line = Line.Construct();
                        line.SetTwoPoints(sp, ep);
                        DualSurfaceCurve dsc = new DualSurfaceCurve(line, this, new Line2D(new GeoPoint2D(umin, v), new GeoPoint2D(umax, v)),
                            pl, new Line2D(ip1[0], ip2[0]));
                        return new IDualSurfaceCurve[] { dsc };
                    }
                }
            }
            if (firstCurve is Ellipse e1 && secondCurve is Ellipse e2 && e1.IsCircle && e2.IsCircle &&
                Precision.SameDirection(pl.Normal, e1.Plane.Normal, false) && Precision.SameDirection(pl.Normal, e2.Plane.Normal, false))
            {
                // the points of constant v are (1 - v)·(c1 + r1·e(a1 + s1·u)) + v·(c2 + r2·e(a2 + s2·u)). This is a circle, when both
                // arcs turn with the same angular speed around the normal of the plane, otherwise the curve of constant v below applies
                double turn1 = e1.SweepParameter * Math.Sign(e1.Plane.Normal * pl.Normal);
                double turn2 = e2.SweepParameter * Math.Sign(e2.Plane.Normal * pl.Normal);
                if (Math.Abs(turn1 - turn2) < 1e-10)
                {
                    GeoPoint sp1, ep1, sp2, ep2, spm, epm;
                    sp1 = firstCurve.PointAt(umin);
                    ep1 = secondCurve.PointAt(umin);
                    sp2 = firstCurve.PointAt(umax);
                    ep2 = secondCurve.PointAt(umax);
                    spm = firstCurve.PointAt((umin + umax) / 2.0);
                    epm = secondCurve.PointAt((umin + umax) / 2.0);
                    GeoPoint2D[] ip1 = pl.GetLineIntersection(sp1, ep1 - sp1);
                    GeoPoint2D[] ip2 = pl.GetLineIntersection(sp2, ep2 - sp2);
                    GeoPoint2D[] ipm = pl.GetLineIntersection(spm, epm - spm);
                    if (ip1.Length == 1 && ip2.Length == 1 && ipm.Length == 1)
                    {
                        Ellipse e3 = Ellipse.Construct();
                        e3.SetArc3Points(pl.PointAt(ip1[0]), pl.PointAt(ipm[0]), pl.PointAt(ip2[0]), pl.Plane);
                        double v = Geometry.LinePar(sp1, ep1, pl.PointAt(ip1[0]));
                        DualSurfaceCurve dsc = new DualSurfaceCurve(e3, this, new Line2D(new GeoPoint2D(umin, v), new GeoPoint2D(umax, v)),
                            pl, pl.GetProjectedCurve(e3, 0.0)); // the uv system of the PlaneSurface may differ from that of its Plane
                        return new IDualSurfaceCurve[] { dsc };
                    }
                }
            }
            if (LiesInPlaneParallelTo(firstCurve, pl.Normal) && LiesInPlaneParallelTo(secondCurve, pl.Normal))
            {   // both curves lie in planes parallel to the plane: the intersection has a constant v and is a curve between them
                GeoVector between = secondCurve.StartPoint - firstCurve.StartPoint;
                if (!Precision.IsPerpendicular(between, pl.Normal, false))
                {
                    GeoPoint ip = pl.Plane.Intersect(firstCurve.StartPoint, between);
                    double v = Geometry.LinePar(firstCurve.StartPoint, secondCurve.StartPoint, ip);
                    double vtol = 1e-6 * Math.Abs(vmax - vmin);
                    if (v <= vmin + vtol || v >= vmax - vtol) return null; // plane outside or at the border: leave it to the general case
                    ICurve cv = FixedV(v, umin, umax);
                    DualSurfaceCurve dsc = new DualSurfaceCurve(cv, this, new Line2D(new GeoPoint2D(umin, v), new GeoPoint2D(umax, v)),
                        pl, pl.GetProjectedCurve(cv, 0.0)); // the uv system of the PlaneSurface may differ from that of its Plane
                    return new IDualSurfaceCurve[] { dsc };
                }
            }
            return null;
        }
        /// <summary>
        /// With a plane: the exact intersection in the special cases (see <see cref="ExactPlaneIntersection"/>), otherwise the
        /// curves through the <paramref name="seeds"/>. The general plane intersection follows the hull of this surface and
        /// ends exactly at the boundary curves (v = 0 and v = 1), but the seeds are usually intersections of edges with the
        /// plane: when such an edge is only close to a boundary curve, e.g. the intersection of this surface with another
        /// face, the seed lies a little outside, and the curve would end short of it.
        /// </summary>
        public override IDualSurfaceCurve[] GetDualSurfaceCurves(BoundingRect thisBounds, ISurface other, BoundingRect otherBounds, List<GeoPoint> seeds, List<Tuple<double, double, double, double>> extremePositions)
        {
            if (other is PlaneSurface ps)
            {
                IDualSurfaceCurve[] exact = ExactPlaneIntersection(ps, thisBounds.Left, thisBounds.Right, thisBounds.Bottom, thisBounds.Top);
                if (exact != null) return exact;
                if (seeds != null && seeds.Count >= 2)
                {
                    try
                    {
                        IDualSurfaceCurve[] throughSeeds = Surfaces.GetIntersectionCurves(this, thisBounds, other, otherBounds, seeds);
                        if (throughSeeds.Length > 0) return throughSeeds;
                    }
                    catch (Exception) { } // fall back to the general plane intersection
                }
                return base.GetPlaneIntersection(ps, thisBounds.Left, thisBounds.Right, thisBounds.Bottom, thisBounds.Top, 0.0);
            }
            return base.GetDualSurfaceCurves(thisBounds, other, otherBounds, seeds, extremePositions);
        }
        /// <summary>
        /// True, when <paramref name="curve"/> lies in a plane perpendicular to <paramref name="normal"/>: a planar curve whose plane
        /// has this normal, or a line perpendicular to it.
        /// </summary>
        private static bool LiesInPlaneParallelTo(ICurve curve, GeoVector normal)
        {
            switch (curve.GetPlanarState())
            {
                case PlanarState.Planar: return Precision.SameDirection(curve.GetPlane().Normal, normal, false);
                case PlanarState.UnderDetermined: return Precision.IsPerpendicular(curve.StartDirection, normal, false);
                default: return false;
            }
        }
        /// <inheritdoc/>
        public override ICurve Make3dCurve(ICurve2D curve2d)
        {
            if (Curve3dOfProjected(curve2d) is ICurve onThisSurface) return onThisSurface;
            if (curve2d is Line2D)
            {
                Line2D l2d = curve2d as Line2D;
                if (Math.Abs(l2d.StartPoint.y - l2d.EndPoint.y) < 1e-10)
                {   // wir sind hier im 0..1 Raum
                    return FixedV(l2d.StartPoint.y, l2d.StartPoint.x, l2d.EndPoint.x);
                }
                else if (Math.Abs(l2d.StartPoint.x - l2d.EndPoint.x) < 1e-10)
                {
                    return FixedU(l2d.StartPoint.x, l2d.StartPoint.y, l2d.EndPoint.y);
                }
            }
            return base.Make3dCurve(curve2d);
        }
        public override ICurve2D GetProjectedCurve(ICurve curve, double precision)
        {
            // we should test for lines and for the two curves
            // but here is a simple NURBS curve returned
            double[] pos = curve.GetSavePositions();
            if (pos.Length < 10)
            {
                List<double> pars = new List<double>(pos);
                while (pars.Count < 10)
                {
                    double maxGap = 0;
                    int insertAt = -1;
                    for (int i = 0; i < pars.Count - 1; i++)
                    {
                        if (pars[i + 1] - pars[i] > maxGap)
                        {
                            insertAt = i;
                            maxGap = pars[i + 1] - pars[i];
                        }
                    }
                    if (insertAt >= 0)
                    {
                        double v = (pars[insertAt] + pars[insertAt + 1]) / 2;
                        pars.Insert(insertAt+1, v);
                    }
                }
                pos = pars.ToArray();
            }
            GeoPoint2D[] pnts = new GeoPoint2D[pos.Length];
            for (int i = 0; i < pos.Length; i++)
            {
                pnts[i] = PositionOf(curve.PointAt(pos[i]));
            }
            if (Precision.IsColinear(pnts))
            { // like the top or bottom curve or the seam of a closed ruled surface
                return new Line2D(pnts[0], pnts[pnts.Length - 1]);
            }
            BSpline2D bsp = new BSpline2D(pnts, 3, false);
            return bsp;
        }
        public override bool IsUPeriodic
        {
            get
            {
                return firstCurve.IsClosed && secondCurve.IsClosed;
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
                if (IsUPeriodic) return 1.0;
                else return 0.0;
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
        public override void GetSafeParameterSteps(double umin, double umax, double vmin, double vmax, out double[] intu, out double[] intv)
        {
            //base.GetSafeParameterSteps(umin, umax, vmin, vmax, out intu, out intv);
            //return;
            intv = new double[] { 0.0, 1.0 };
            double[] u1 = firstCurve.GetSavePositions();
            double[] u2 = secondCurve.GetSavePositions();
            SortedSet<double> usteps = new SortedSet<double>(u1);
            for (int i = 0; i < u2.Length; i++) usteps.Add(u2[i]);
            bool removed;
            do
            {   // remove usteps which are too close to each other
                removed = false;
                double lastu = -1.0;
                foreach (double u in usteps)
                {
                    if (lastu > 0)
                    {
                        if (u - lastu < 1e-5)
                        {
                            if (lastu == 0) usteps.Remove(u);
                            else usteps.Remove(lastu);
                            removed = true;
                            break;
                        }
                    }
                    lastu = u;
                }
            } while (removed);
            intu = new double[usteps.Count];
            if (usteps.Count > 2)
            {

            }
            usteps.CopyTo(intu);
        }
        /// <inheritdoc/>
        public override ISurface GetModified(ModOp m)
        {
            RuledSurface res = this.Clone() as RuledSurface;
            res.Modify(m);
            res.domain = domain;
            return res;
        }
        /// <inheritdoc/>
        public override void Modify(ModOp m)
        {
            firstCurve = firstCurve.CloneModified(m);
            secondCurve = secondCurve.CloneModified(m);
        }
        /// <inheritdoc/>
        public override GeoPoint2D[] GetExtrema()
        {   // in einer Richtung ist es immer liniear, es gibt also keine Beulen
            return new GeoPoint2D[0];
        }
        /// <inheritdoc/>
        public override ModOp2D ReverseOrientation()
        {
            parallelepipedHull = null;
            firstCurve.Reverse();
            secondCurve.Reverse();
            return new ModOp2D(-1.0, 0.0, 1.0, 0.0, 1.0, 0.0); // x wird invertiert, x ist der Parameter auf den Kurven
        }
#if DEBUG
        public static int hitcount = 0;
#endif
        /// <inheritdoc/>
        protected override void GetCurveIntersectionCandidates(ICurve curve, BoundingRect uvExtent, out GeoPoint[] ips, out GeoPoint2D[] uvOnFaces, out double[] uOnCurve3Ds)
        {
            if (curve is IExplicitPCurve3D && firstCurve is Line && secondCurve is Line)
            {
                if (Precision.SameDirection(firstCurve.StartDirection, secondCurve.StartDirection, false))
                { // a simple plane
                    PlaneSurface pls = new PlaneSurface(firstCurve.StartPoint, firstCurve.EndPoint, secondCurve.StartPoint); // has the same uv system
                    pls.Intersect(curve, uvExtent, out ips, out uvOnFaces, out uOnCurve3Ds);
                    return;
                }
                else
                {
                    if (toUnit.IsNull)
                    {
                        lock (this)
                        {
                            if (toUnit.IsNull)
                            {
                                toUnit = ModOp.Fit(new GeoPoint[] { firstCurve.StartPoint, firstCurve.EndPoint, secondCurve.StartPoint, secondCurve.EndPoint },
                                new GeoPoint[] { new GeoPoint(0, 0, 0), new GeoPoint(1, 0, 0), new GeoPoint(0, 1, 0), new GeoPoint(1, 1, 1) }, true);
                            }
                        }
                    }
                    ModOp fromUnit = toUnit.GetInverse();
                    ICurve unitCurve = curve.CloneModified(toUnit);
                    ExplicitPCurve3D explicitCurve = (unitCurve as IExplicitPCurve3D).GetExplicitPCurve3D();
                    GeoPoint[] hypLineIsp = implicitUnitHyperbolic.Intersect(explicitCurve, out double[] uc);
                    List<GeoPoint2D> luv = new List<GeoPoint2D>();
                    List<double> lu = new List<double>();
                    List<GeoPoint> lips = new List<GeoPoint>();

                    for (int i = 0; i < hypLineIsp.Length; i++)
                    {
                        double u = unitCurve.PositionOf(hypLineIsp[i]); // explicitCurve doesn't necessary have the same u system as curve
                        if (u >= -1e-6 && u <= 1 + 1e-6)
                        {
                            GeoPoint2D uv = new GeoPoint2D(hypLineIsp[i].x, hypLineIsp[i].y);
                            if (BoundingRect.UnitBoundingRect.ContainsEps(uv, -0.001))
                            {
                                lu.Add(u);
                                luv.Add(uv);
                                lips.Add(fromUnit * hypLineIsp[i]);
                            }
                        }
                    }

                    uvOnFaces = luv.ToArray();
                    uOnCurve3Ds = lu.ToArray();
                    ips = lips.ToArray();
#if DEBUG
                    ++hitcount;
#endif
                    return;
                }
            }
            base.GetCurveIntersectionCandidates(curve, uvExtent, out ips, out uvOnFaces, out uOnCurve3Ds);
        }

        // ParallelepipedHull is alot faster with the HitTest. Don't override it
        //public override bool HitTest(BoundingBox cube, out GeoPoint2D uv)
        //{
        //    foreach (GeoPoint2D pnt in new GeoPoint2D[] { GeoPoint2D.Origin, new GeoPoint2D(0.0, 1.0), new GeoPoint2D(1.0, 0.0), new GeoPoint2D(1.0, 1.0) })
        //    {
        //        if (cube.Contains(PointAt(pnt)))
        //        {
        //            uv = pnt;
        //            return true;
        //        }
        //    }
        //    {
        //        GeoPoint sp = firstCurve.StartPoint;
        //        GeoPoint ep = secondCurve.StartPoint;
        //        if (cube.ClipLine(ref sp, ref ep))
        //        {

        //            double v = Geometry.LinePar(firstCurve.StartPoint, secondCurve.StartPoint, new GeoPoint(sp, ep));
        //            uv = new GeoPoint2D(0.0, v);
        //            return true;
        //        }
        //        sp = firstCurve.EndPoint;
        //        ep = secondCurve.EndPoint;
        //        if (cube.ClipLine(ref sp, ref ep))
        //        {

        //            double v = Geometry.LinePar(firstCurve.EndPoint, secondCurve.EndPoint, new GeoPoint(sp, ep));
        //            uv = new GeoPoint2D(1.0, v);
        //            return true;
        //        }
        //    }
        //    if (firstCurve is Line && secondCurve is Line)
        //    {
        //        if (cube.OnSameSide(firstCurve.StartPoint, firstCurve.EndPoint, secondCurve.StartPoint, secondCurve.EndPoint))
        //        {
        //            uv = GeoPoint2D.Invalid; // must be set
        //            return false; // all points on the same side of the cube
        //        }
        //    }

        //    if (firstCurve.HitTest(cube))
        //    {
        //        if (firstCurve is Line)
        //        {
        //            GeoPoint sp = firstCurve.StartPoint;
        //            GeoPoint ep = firstCurve.EndPoint;
        //            if (cube.Interferes(ref sp, ref ep))
        //            {
        //                double u = firstCurve.PositionOf(new GeoPoint(sp, ep));
        //                uv = new GeoPoint2D(u, 0.0);
        //                return true;
        //            }
        //        }
        //        else
        //        {
        //            // we need a inner uv point, which already has been calculated by the HitTest but needs to be recalculated here
        //            PlaneSurface[] planes = cube.GetPlanes();
        //            BoundingRect uvExtend = new BoundingRect(0, 0, 1, 1);
        //            List<double> crvisp = new List<double>();
        //            for (int i = 0; i < planes.Length; i++)
        //            {
        //                planes[i].Intersect(firstCurve, uvExtend, out GeoPoint[] ips, out GeoPoint2D[] uvOnSurface, out double[] uOnCurve);
        //                for (int j = 0; j < ips.Length; j++)
        //                {
        //                    if (uvExtend.Contains(uvOnSurface[j]) && uOnCurve[j] >= 0.0 && uOnCurve[j] <= 1.0)
        //                    {
        //                        crvisp.Add(uOnCurve[j]);
        //                    }
        //                }
        //            }
        //            if (crvisp.Count > 1)
        //            {   // since the start- and enpoint is not inside the cube (because of the test above) the first segment must be inside
        //                double u = firstCurve.PositionOf(new GeoPoint(crvisp[0], crvisp[1]));
        //                uv = new GeoPoint2D(u, 0.0);
        //                return true;
        //            }
        //        }
        //    }
        //    if (secondCurve.HitTest(cube))
        //    {
        //        if (secondCurve is Line)
        //        {
        //            GeoPoint sp = secondCurve.StartPoint;
        //            GeoPoint ep = secondCurve.EndPoint;
        //            if (cube.Interferes(ref sp, ref ep))
        //            {
        //                double u = secondCurve.PositionOf(new GeoPoint(sp, ep));
        //                uv = new GeoPoint2D(u, 1.0);
        //                return true;
        //            }
        //        }
        //        else
        //        {
        //            // we need a inner uv point, which already has been calculated by the HitTest but needs to be recalculated here
        //            PlaneSurface[] planes = cube.GetPlanes();
        //            BoundingRect uvExtend = new BoundingRect(0, 0, 1, 1);
        //            List<double> crvisp = new List<double>();
        //            for (int i = 0; i < planes.Length; i++)
        //            {
        //                planes[i].Intersect(secondCurve, uvExtend, out GeoPoint[] ips, out GeoPoint2D[] uvOnSurface, out double[] uOnCurve);
        //                for (int j = 0; j < ips.Length; j++)
        //                {
        //                    if (uvExtend.Contains(uvOnSurface[j]) && uOnCurve[j] >= 0.0 && uOnCurve[j] <= 1.0)
        //                    {
        //                        crvisp.Add(uOnCurve[j]);
        //                    }
        //                }
        //            }
        //            if (crvisp.Count > 1)
        //            {   // since the start- and enpoint is not inside the cube (because of the test above) the first segment must be inside
        //                double u = secondCurve.PositionOf(new GeoPoint(crvisp[0], crvisp[1]));
        //                uv = new GeoPoint2D(u, 1.0);
        //                return true;
        //            }
        //        }
        //    }
        //    {
        //        GeoPoint sp = PointAt(new GeoPoint2D(0.0, 0.0));  // "left" edge
        //        GeoPoint ep = PointAt(new GeoPoint2D(0.0, 1.0));
        //        GeoPoint sp0 = sp;
        //        GeoPoint ep0 = ep;
        //        if (cube.Interferes(ref sp, ref ep))
        //        {
        //            double v = Geometry.LinePar(sp0, ep0, new GeoPoint(sp, ep));
        //            uv = new GeoPoint2D(0.0, v);
        //            return true;
        //        }
        //        sp = PointAt(new GeoPoint2D(1.0, 0.0));  // "right" edge
        //        ep = PointAt(new GeoPoint2D(1.0, 1.0));
        //        sp0 = sp;
        //        ep0 = ep;
        //        if (cube.Interferes(ref sp, ref ep))
        //        {
        //            double v = Geometry.LinePar(sp0, ep0, new GeoPoint(sp, ep));
        //            uv = new GeoPoint2D(1.0, v);
        //            return true;
        //        }
        //        // the four enclosing curves do not interfere with the cube and none of the four vertices is inside the cube. 
        //        // Test whether one of the cubes edges intersects this surface
        //        GeoPoint[,] lines = cube.Lines;
        //        for (int i = 0; i < 12; i++)
        //        {   // if this is a plane or a hyperbolic paraboloid then GetLineIntersection is directly implemented (no use of BoxedSurface)
        //            GeoPoint2D[] lips = GetLineIntersection(lines[i, 0], lines[i, 1] - lines[i, 0]);
        //            if (lips != null && lips.Length > 0)
        //            {
        //                uv = lips[0];
        //                return true;
        //            }
        //        }
        //        uv = GeoPoint2D.Origin; // must be set
        //    }
        //    return false;
        //}
        private static ImplicitPSurface implicitUnitHyperbolic = new ImplicitPSurface(new Polynom(1, "xy", -1, "z"));

        /// <inheritdoc/>
        public override GeoPoint2D[] GetLineIntersection(GeoPoint startPoint, GeoVector direction)
        {
            if (firstCurve is Line && secondCurve is Line)
            {
                if (Precision.SameDirection(firstCurve.StartDirection, secondCurve.StartDirection, false))
                { // a simple plane
                    PlaneSurface pls = new PlaneSurface(firstCurve.StartPoint, firstCurve.EndPoint, secondCurve.StartPoint);
                    return pls.GetLineIntersection(startPoint, direction);
                }
                else
                {
                    // a standard hyperbolic paraboloid with the form z = x*y as the affine transformation of this paraboloid
                    if (toUnit.IsNull)
                    {
                        lock (this)
                        {
                            if (toUnit.IsNull)
                            {
                                toUnit = ModOp.Fit(new GeoPoint[] { firstCurve.StartPoint, firstCurve.EndPoint, secondCurve.StartPoint, secondCurve.EndPoint },
                                new GeoPoint[] { new GeoPoint(0, 0, 0), new GeoPoint(1, 0, 0), new GeoPoint(0, 1, 0), new GeoPoint(1, 1, 1) }, true);
                            }
                        }
                    }
                    // ModOp fromUnit = toUnit.GetInverse();
                    // Polynom hyperbolic = new Polynom(1, "xy", -1, "z");
                    //Polynom hyperbolic = new Polynom(2, 3);
                    //hyperbolic.Set(1.0, new int[] { 1, 1, 0 });
                    //hyperbolic.Set(-1.0, new int[] { 0, 0, 1 }); // this is x*y-z==0
                    //ImplicitPSurface implicitHyperbolic = new ImplicitPSurface(hyperbolic);
                    ExplicitPCurve3D explicitCurve = ExplicitPCurve3D.MakeLine(toUnit * startPoint, toUnit * direction);
                    GeoPoint[] hypLineIsp = implicitUnitHyperbolic.Intersect(explicitCurve, out double[] uc);

                    List<GeoPoint2D> luv = new List<GeoPoint2D>();
                    for (int i = 0; i < hypLineIsp.Length; i++)
                    {
                        double u = uc[i]; //= explicitCurve.PositionOf(hypLineIsp[i], out double dist);
                        if (u >= -1e-6 && u <= 1 + 1e-6)
                        {
                            GeoPoint2D uv = new GeoPoint2D(hypLineIsp[i].x, hypLineIsp[i].y);
                            if (BoundingRect.UnitBoundingRect.ContainsEps(uv, -0.001))
                            {
                                luv.Add(uv);
                            }
                        }
                    }
#if DEBUG
                    ++hitcount;
                    if (luv.Count == 0)
                    { }
#endif

                    return luv.ToArray();
                }
            }
            return base.GetLineIntersection(startPoint, direction);
        }
        /// <summary>
        /// The answer of <see cref="SameGeometry"/> for another RuledSurface without the mapping between the two uv systems,
        /// which is the expensive part (it needs PositionOf on the other surface, and that builds its hull).
        /// </summary>
        internal bool SameCurves(RuledSurface rsother, double precision)
        {
            return (firstCurve.SameGeometry(rsother.firstCurve, precision) && secondCurve.SameGeometry(rsother.secondCurve, precision)) ||
                (firstCurve.SameGeometry(rsother.secondCurve, precision) && secondCurve.SameGeometry(rsother.firstCurve, precision));
        }
        public override bool SameGeometry(BoundingRect thisBounds, ISurface other, BoundingRect otherBounds, double precision, out ModOp2D firstToSecond)
        {
            if (other is RuledSurface)
            {
                RuledSurface rsother = other as RuledSurface;
                if (SameCurves(rsother, precision))
                {
                    GeoPoint2D[] srcPoints = new GeoPoint2D[] { GeoPoint2D.Origin, new GeoPoint2D(1, 0), new GeoPoint2D(0, 1) };
                    GeoPoint2D[] dstPoints = new GeoPoint2D[3];
                    for (int i = 0; i < dstPoints.Length; i++)
                    {
                        dstPoints[i] = rsother.PositionOf(this.PointAt(srcPoints[i]));
                    }
                    firstToSecond = ModOp2D.Fit(srcPoints, dstPoints, true);
                    return true;
                }
                firstToSecond = ModOp2D.Null;
                return false;
            }
            return base.SameGeometry(thisBounds, other, otherBounds, precision, out firstToSecond);
        }
        /// <inheritdoc/>
        public override IPropertyEntry GetPropertyEntry(IFrame frame)
        {
            List<IPropertyEntry> se = new List<IPropertyEntry>();
                if (firstCurve is not null)
                {
                    se.Add(firstCurve.GetPropertyEntry(frame) as IPropertyEntry);
                }
                if (secondCurve is not null)
                {
                    se.Add(secondCurve.GetPropertyEntry(frame) as IPropertyEntry);
                }
            return new GroupProperty("RuledSurface", se.ToArray());
        }
        #endregion
        #region ISerializable Members
        /// <summary>
        /// Constructor for the legacy binary deserialization (<see cref="System.Runtime.Serialization.ISerializable"/>). Files are
        /// written in the JSON format now; the binary format is still read.
        /// </summary>
        /// <param name="info">the data of the object</param>
        /// <param name="context">the source of the deserialization</param>
        protected RuledSurface(SerializationInfo info, StreamingContext context)
        {
            firstCurve = info.GetValue("FirstCurve", typeof(ICurve)) as ICurve;
            secondCurve = info.GetValue("SecondCurve", typeof(ICurve)) as ICurve;
        }
        void ISerializable.GetObjectData(SerializationInfo info, StreamingContext context)
        {
            info.AddValue("FirstCurve", firstCurve);
            info.AddValue("SecondCurve", secondCurve);
        }


        int IExportStep.Export(ExportStep export, bool topLevel)
        {
            NurbsSurface ns = MakeNurbsSurface(export.Precision);
            return (ns as IExportStep).Export(export, topLevel);
        }
        #endregion
#if DEBUG
        public int GetNumParEpis()
        {
            return ParallelepipedHull.DebugCount;
        }

        public int Export(ExportStep export, bool topLevel)
        {
            return (MakeNurbsSurface(export.Precision) as IExportStep).Export(export, topLevel);
        }
#endif
    }
}
