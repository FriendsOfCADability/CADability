using System;

namespace CADability
{
    /// <summary>
    /// Brings far-out angles and periodic parameters back before a loop normalises them by adding or subtracting
    /// the period step by step. Such a loop (<c>while (u &lt; umin) u += period;</c>) is exact and fast for a value
    /// a few periods away, which is the normal case, but it runs for hours with a value like 1e15 and never ends
    /// with <c>double.MaxValue</c> or infinity, where adding the period changes nothing.
    /// <para>All methods return their argument unchanged, bit for bit, while it is within <see cref="FarOut"/> periods
    /// of the reference, so that the loop that follows yields exactly what it always did. Only a value further away
    /// is reduced, in one step and without accumulating rounding errors.</para>
    /// </summary>
    internal static class Periodic
    {
        /// <summary>
        /// Number of periods a value may be away from its reference and still be left to the stepwise loop.
        /// </summary>
        internal const double FarOut = 1024.0;

        /// <summary>
        /// A period smaller than this fraction of a number (a few units in its last place) cannot be added to it or
        /// subtracted from it in a meaningful way: the sum is the number itself or a coarse step beside it.
        /// </summary>
        private const double Unresolved = 1.0 / (1L << 50);

        /// <summary>
        /// Returns <paramref name="value"/> itself when it is within <see cref="FarOut"/> periods of
        /// <paramref name="reference"/>, and otherwise the equivalent value at most half a period away from it.
        /// To be called before a loop that moves the value into a window containing <paramref name="reference"/>.
        /// <list type="bullet">
        /// <item>NaN (value, reference or period) and a period that is not positive: the value is returned unchanged.
        /// A loop does not run with NaN, a caller has to check the period as before.</item>
        /// <item>A huge finite value (<c>double.MaxValue</c> as the bound of a surface without domain) with an ordinary
        /// reference: reduced like any other value. The result has no meaning as an angle, since such a number does
        /// not resolve a period, but it is finite and inside the window, so an evaluation yields a point of the
        /// surface.</item>
        /// <item>An infinite value or reference, and a reference (or a value beside it) so large that the period is
        /// below the resolution of a double there: NaN. No equivalent value near the reference exists (as for
        /// <c>Math.Sin</c> of infinity), a loop could not step there, and with NaN the loop that follows ends at
        /// once, like it always did for a NaN argument.</item>
        /// </list>
        /// </summary>
        internal static double Near(double value, double reference, double period)
        {
            if (!(period > 0.0) || double.IsNaN(value) || double.IsNaN(reference)) return value;
            if (!(Math.Abs(value - reference) > FarOut * period))
            {   // the normal case: nothing to do, unless the loop could not step at this magnitude
                return period < Math.Max(Math.Abs(value), Math.Abs(reference)) * Unresolved ? double.NaN : value;
            }
            if (double.IsInfinity(value) || double.IsInfinity(reference)) return double.NaN;
            if (period < Math.Abs(reference) * Unresolved) return double.NaN;
            // value - reference may have overflowed, the remainders cannot. Math.IEEERemainder is exact.
            double r = Math.IEEERemainder(Math.IEEERemainder(value, period) - Math.IEEERemainder(reference, period), period);
            return reference + r;
        }

        /// <summary>
        /// For the loops that search the period closest to a target
        /// (<c>while (Math.Abs(u - um) > Math.Abs(u - period - um)) u -= period;</c> and the same with <c>+</c>).
        /// These loops end by themselves where the period is too small to change the value (huge numbers, infinity)
        /// and with NaN, and leave the value as it is; so does this method. It only shortcuts the range in between,
        /// where the loop would take millions of steps or more.
        /// </summary>
        internal static double Closest(double value, double target, double period)
        {
            if (!(period > 0.0)) return value;
            double d = value - target;
            if (!(Math.Abs(d) > FarOut * period)) return value; // the normal case, and NaN
            if (d - period == d || d + period == d) return value; // the loop would not have moved it either
            double near = Near(value, target, period);
            return double.IsNaN(near) ? value : near;
        }

        /// <summary>
        /// Like <see cref="Closest"/>, but returns the offset to add to <paramref name="value"/>: exactly 0.0 in the
        /// normal case. For the loops that accumulate the offset of a whole curve or shape.
        /// </summary>
        internal static double OffsetToClosest(double value, double target, double period)
        {
            double closest = Closest(value, target, period);
            if (closest == value || double.IsNaN(closest)) return 0.0; // NaN is the value itself here
            return closest - value;
        }

        /// <summary>
        /// True for an interval that is longer than <see cref="FarOut"/> periods or has an infinite bound, like the
        /// u-range <c>-double.MaxValue</c> to <c>double.MaxValue</c> of a surface that was asked without a domain.
        /// False when a bound or the period is NaN and when the period is not positive.
        /// </summary>
        internal static bool IsUnbounded(double min, double max, double period)
        {
            if (!(period > 0.0)) return false;
            return max - min > FarOut * period || double.IsInfinity(min) || double.IsInfinity(max);
        }

        /// <summary>
        /// For the loops that enumerate every position <c>a + k * period</c> between <paramref name="min"/> and
        /// <paramref name="max"/>: with an interval of <c>±double.MaxValue</c> (a surface asked without domain) or an
        /// infinite one they would never finish. An interval longer than <see cref="FarOut"/> periods or with an
        /// infinite bound is replaced by one period starting at <paramref name="naturalMin"/>, which contains
        /// each position once. Everything else, NaN included, stays as it is.
        /// </summary>
        internal static void LimitInterval(ref double min, ref double max, double period, double naturalMin)
        {
            if (IsUnbounded(min, max, period))
            {
                min = naturalMin;
                max = naturalMin + period;
            }
        }
    }
}
