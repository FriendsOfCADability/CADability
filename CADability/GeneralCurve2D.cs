// #define DEBUGCURVE

using CADability.GeoObject;
using MathNet.Numerics.LinearAlgebra;
using MathNet.Numerics.LinearAlgebra.Double;
using MathNet.Numerics.Optimization;
using MathNet.Numerics.RootFinding;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;

namespace CADability.Curve2D
{

    /// <summary>
    /// Non-generic <see cref="IComparer"/> that orders <see cref="GeoPoint2DWithParameter"/> values by
    /// <see cref="GeoPoint2DWithParameter.par1"/>, the parameter on the first curve of an intersection. Sorting the result of
    /// <see cref="ICurve2D.Intersect(ICurve2D)"/> with it arranges the intersection points along the first curve. The generic
    /// counterpart for a <see cref="List{T}"/> is <see cref="ICompareGeoPoint2DWithParameter1"/>.
    /// </summary>
    public class CompareGeoPoint2DWithParameter1 : IComparer
    {
        /// <summary>
        /// Creates the comparer. It has no state.
        /// </summary>
        public CompareGeoPoint2DWithParameter1() { }
        #region IComparer Members

        /// <summary>
        /// Compares two boxed <see cref="GeoPoint2DWithParameter"/> values by their <see cref="GeoPoint2DWithParameter.par1"/>.
        /// </summary>
        /// <param name="x">the first value, must be a <see cref="GeoPoint2DWithParameter"/></param>
        /// <param name="y">the second value, must be a <see cref="GeoPoint2DWithParameter"/></param>
        /// <returns>-1 if the parameter of <paramref name="x"/> is smaller, 1 if it is greater, 0 if both are equal</returns>
        public int Compare(object x, object y)
        {
            GeoPoint2DWithParameter px = (GeoPoint2DWithParameter)x;
            GeoPoint2DWithParameter py = (GeoPoint2DWithParameter)y;
            if (px.par1 < py.par1) return -1;
            if (px.par1 > py.par1) return 1;
            return 0;
        }

        #endregion
    }

    /// <summary>
    /// Orders <see cref="GeoPoint2DWithParameter"/> values by <see cref="GeoPoint2DWithParameter.par1"/>, the parameter on the
    /// first of the two curves of an intersection, so that the intersection points returned by <see cref="ICurve2D.Intersect(ICurve2D)"/>
    /// can be sorted along the first curve. <see cref="ICompareGeoPoint2DWithParameter2"/> sorts along the second curve.
    /// </summary>
    public class ICompareGeoPoint2DWithParameter1 : IComparer<GeoPoint2DWithParameter>
    {
        /// <summary>
        /// Creates the comparer. It has no state.
        /// </summary>
        public ICompareGeoPoint2DWithParameter1() { }
        #region IComparer<GeoPoint2DWithParameter> Members

        int IComparer<GeoPoint2DWithParameter>.Compare(GeoPoint2DWithParameter x, GeoPoint2DWithParameter y)
        {
            if (x.par1 < y.par1) return -1;
            if (x.par1 > y.par1) return 1;
            return 0;
        }

        #endregion
    }

    /// <summary>
    /// Orders <see cref="GeoPoint2DWithParameter"/> values by <see cref="GeoPoint2DWithParameter.par2"/>, the parameter on the
    /// second of the two curves of an intersection, so that the intersection points returned by <see cref="ICurve2D.Intersect(ICurve2D)"/>
    /// can be sorted along the second curve. <see cref="ICompareGeoPoint2DWithParameter1"/> sorts along the first curve.
    /// </summary>
    public class ICompareGeoPoint2DWithParameter2 : IComparer<GeoPoint2DWithParameter>
    {
        /// <summary>
        /// Creates the comparer. It has no state.
        /// </summary>
        public ICompareGeoPoint2DWithParameter2() { }
        #region IComparer<GeoPoint2DWithParameter> Members

        int IComparer<GeoPoint2DWithParameter>.Compare(GeoPoint2DWithParameter x, GeoPoint2DWithParameter y)
        {
            if (x.par2 < y.par2) return -1;
            if (x.par2 > y.par2) return 1;
            return 0;
        }

        #endregion
    }

    /// <summary>
    /// A point in 2d together with its parameters on two curves, as returned by <see cref="ICurve2D.Intersect(ICurve2D)"/> and
    /// <see cref="ICurve2D.Intersect(GeoPoint2D, GeoPoint2D)"/>: <see cref="p"/> is the intersection point, <see cref="par1"/> its
    /// parameter on the curve the method was called on and <see cref="par2"/> its parameter on the other curve (or on the line
    /// given by two points). The parameters are normalized (0.0 at the start point, 1.0 at the end point of the respective curve);
    /// values outside that range denote a point on the extension of the curve.
    /// </summary>
    public struct GeoPoint2DWithParameter
    {
        /// <summary>
        /// Creates the value from its three components.
        /// </summary>
        /// <param name="p">the point</param>
        /// <param name="par1">the parameter of the point on the first curve</param>
        /// <param name="par2">the parameter of the point on the second curve</param>
        public GeoPoint2DWithParameter(GeoPoint2D p, double par1, double par2)
        {
            this.p = p;
            this.par1 = par1;
            this.par2 = par2;
        }
        /// <summary>
        /// The point, usually an intersection point of the two curves.
        /// </summary>
        public GeoPoint2D p; // der Punkt, meist ein Schnittpunkt
        /// <summary>
        /// The normalized parameter of <see cref="p"/> on the first (par1) and on the second (par2) curve involved. A parameter below
        /// 0.0 or above 1.0 denotes a point on the extension of that curve.
        /// </summary>
        public double par1, par2; // Parameter auf der 1. bzw. 2. beteiligten Kurve
    }


    /// <summary>
    /// Exception thrown by operations on 2d curves (<see cref="ICurve2D"/>) that cannot be carried out, e.g. setting the
    /// start point of a full circle or computing the parallel of a line with zero length. <see cref="ExceptionType"/> tells the
    /// kind of failure.
    /// </summary>
    public class Curve2DException : System.ApplicationException
    {
        /// <summary>
        /// The kind of failure a <see cref="Curve2DException"/> reports: <c>General</c> for an operation the curve does not support
        /// (e.g. modifying the start point of a <see cref="Circle2D"/>), <c>LineIsNull</c> for a line of zero length, which has no
        /// direction (e.g. in <see cref="Line2D.Parallel(double, bool, double, double)"/>), <c>InternalError</c> for an
        /// inconsistency in the data of the curve itself.
        /// </summary>
        public enum Curve2DExceptionType { General, LineIsNull, InternalError };
        /// <summary>
        /// The kind of failure, as passed to the constructor.
        /// </summary>
        public Curve2DExceptionType ExceptionType;
        /// <summary>
        /// Creates the exception.
        /// </summary>
        /// <param name="message">the message describing the failure</param>
        /// <param name="tp">the kind of failure, stored in <see cref="ExceptionType"/></param>
        public Curve2DException(string message, Curve2DExceptionType tp)
            : base(message)
        {
            ExceptionType = tp;
        }
    }

    /// <summary>
    /// Intended to select how the corners of a parallel (offset) curve are treated: <c>Standard</c> extends the offset segments
    /// to their intersection, <c>RoundEdges</c> joins them with an arc. Not used by the library at present:
    /// <see cref="ICurve2D.Parallel(double, bool, double, double)"/> decides this from its <c>roundAngle</c> parameter instead.
    /// </summary>
    public enum ParallelFlag { Standard = 0, RoundEdges = 1 }
    /// <summary>
    /// Interface for intersecting unbounded 2d curves such as infinite lines, parabolas and hyperbolas, which are not limited in
    /// length and whose parameter does not necessarily run from 0 to 1.
    /// </summary>
    internal interface I2DIntersectable
    {
        GeoPoint2D[] IntersectWith(I2DIntersectable other);
    }
    /// <summary>
    /// Interface for a 2-dimensional curve.
    /// 2-dimensional curves occur e.g. in the parametric system of surfaces to build the outline of faces or
    /// as projections of 3-dimensional curves on a plane.
    /// There is a normalized parametric system for the curve that starts at 0.0 and ends at 1.0
    /// </summary>
    /// <remarks>
    /// Implement this interface only by deriving from <see cref="GeneralCurve2D"/>. Members may be added to it in a minor release; the base
    /// class then provides them, so that classes derived from it keep working.
    /// </remarks>

    public interface ICurve2D : IQuadTreeInsertable
    {
        /// <summary>
        /// Sets or gets the startpoint. The endpoint remains unchanged when setting the startpoint.
        /// </summary>
        GeoPoint2D StartPoint { get; set; }
        /// <summary>
        /// Sets or gets the endpoint of the curve. When the endpoint is set, the startpoint remains unchanged.
        /// </summary>
        GeoPoint2D EndPoint { get; set; }
        /// <summary>
        /// Returns the direction of the curve at the startpoint.
        /// </summary>
        GeoVector2D StartDirection { get; }
        /// <summary>
        /// Returns the direction of the curve at the endpoint.
        /// </summary>
        GeoVector2D EndDirection { get; }
        /// <summary>
        /// Returns the direction of the curve at its middle point.
        /// </summary>
        GeoVector2D MiddleDirection { get; }
        /// <summary>
        /// Returns the direction of the curve at the provided normalized position.
        /// The vector is not normalized: it is the derivative of <see cref="PointAt"/> by the position, so its length
        /// is the speed of the point. The Newton iterations on 2d curves (intersections, foot points) and the surfaces
        /// made from 2d curves rely on that. Where the curve has a corner (the joints of a <c>Path2D</c>, the vertices
        /// of a <c>Polyline2D</c>) the derivative of the following part is returned, at position 1.0 that of the
        /// last part.
        /// </summary>
        /// <param name="Position">Where to get the direction</param>
        /// <returns>The derivative of the point by the position</returns>
        GeoVector2D DirectionAt(double Position);
        /// <summary>
        /// Returns the point of the curve at the provided normalized position
        /// </summary>
        /// <param name="Position">Where to get the direction</param>
        /// <returns>The point</returns>
        GeoPoint2D PointAt(double Position);
        /// <summary>
        /// Returns the position of point p on the curve: 0.0 corresponds to the StartPoint
        /// 1.0 to the EndPoint
        /// </summary>
        /// <param name="p"></param>
        /// <returns></returns>
        double PositionOf(GeoPoint2D p);
        /// <summary>
        /// Converts an arc length, measured along the curve from the start point, into the normalized parameter of the point at
        /// that length, so that <c>PositionAtLength(Length)</c> is 1.0. Used e.g. to cut a piece of a given length off a curve by
        /// <see cref="Trim"/>.
        /// </summary>
        /// <param name="position">the arc length from the start point, in the units of the curve</param>
        /// <returns>the normalized parameter (0.0 to 1.0) of the point at that length; a length beyond the end of the curve yields
        /// 1.0 or a parameter greater than 1.0, depending on the type of the curve</returns>
        double PositionAtLength(double position);
        /// <summary>
        /// Returns the length of the curve
        /// </summary>
        double Length { get; }
        /// <summary>
        /// Returns the signed area swept by the line from <paramref name="p"/> to the moving point of the curve as it runs from the
        /// start point to the end point, i.e. the area enclosed by the segment from <paramref name="p"/> to <see cref="StartPoint"/>,
        /// the curve and the segment from <see cref="EndPoint"/> back to <paramref name="p"/>. The area is positive when this loop
        /// runs counterclockwise. Summed over the segments of a closed loop it gives the enclosed area, independent of
        /// <paramref name="p"/>, with the sign telling the orientation of the loop; <see cref="CADability.Shapes.Border"/> and
        /// <see cref="Face"/> use it this way.
        /// </summary>
        /// <param name="p">the reference point</param>
        /// <returns>the signed area</returns>
        double GetAreaFromPoint(GeoPoint2D p);
        /// <summary>
        /// Returns the signed area swept by the line from the origin to the moving point of the curve, i.e.
        /// <see cref="GetAreaFromPoint(GeoPoint2D)"/> with the origin as reference point. For a closed curve this is the enclosed
        /// area, positive when the curve runs counterclockwise, negative when it runs clockwise.
        /// </summary>
        /// <returns>the signed area</returns>
        double GetArea();
        /// <summary>
        /// The total signed change of direction along the curve from the start point to the end point, in radians: positive for
        /// turning to the left (counterclockwise), 0.0 for a line, the sweep angle for a circular arc, +2*pi or -2*pi for a full
        /// circle. A <see cref="Path2D"/> also counts the kinks between its segments. The sum over the segments of a closed loop is
        /// 2*pi for a counterclockwise and -2*pi for a clockwise loop, which is how <see cref="CADability.Shapes.Border"/> determines
        /// its orientation.
        /// </summary>
        double Sweep { get; }
        /// <summary>
        /// Splits the curve at the given normalized parameter. The curve itself remains unchanged.
        /// </summary>
        /// <param name="Position">the parameter where to split</param>
        /// <returns>two new curves, the part from 0.0 to <paramref name="Position"/> and the part from <paramref name="Position"/> to 1.0;
        /// a single copy of the whole curve when <paramref name="Position"/> is not strictly between 0.0 and 1.0</returns>
        ICurve2D[] Split(double Position);
        /// <summary>
        /// Returns the distance of the specified point to this curve. If this curve
        /// can be extended (e.g. a line or an arc) this method will return the distance to
        /// the extended curve. If you need the distance to the unextended curve use <see cref="MinDistance(GeoPoint2D)"/>.
        /// </summary>
        /// <param name="p">Point to compute the distance to</param>
        /// <returns>the distance</returns>
        double Distance(GeoPoint2D p);
        /// <summary>
        /// Returns the minimal distance between this curve and the other curve given in the parameter.
        /// If the two curves intersect, the minimal distance ist 0.
        /// </summary>
        /// <param name="Other">curve to compute the distance to</param>
        /// <returns></returns>
        double MinDistance(ICurve2D Other);
        /// <summary>
        /// Returns the distance of the point to the curve. In opposite to <see cref="Distance"/>
        /// this method will return the distance to the unextended curve
        /// </summary>
        /// <param name="p">Point to compute the distance to</param>
        /// <returns>the distance</returns>
        double MinDistance(GeoPoint2D p);
        /// <summary>
        /// Returns a new curve of the same type which is the part of this curve between the two normalized parameters. The curve
        /// itself remains unchanged. Normally <paramref name="StartPos"/> is less than <paramref name="EndPos"/>; for a closed curve
        /// (<see cref="Circle2D"/>, <see cref="Ellipse2D"/>) reversed parameters select the part that runs across the start point of
        /// the curve, for other curves the behaviour depends on the type (a <see cref="Line2D"/> or <see cref="Arc2D"/> returns the
        /// part in reversed direction).
        /// </summary>
        /// <param name="StartPos">parameter of the start of the part</param>
        /// <param name="EndPos">parameter of the end of the part</param>
        /// <returns>the trimmed curve, or null when the result would be degenerate (e.g. an arc with zero sweep)</returns>
        ICurve2D Trim(double StartPos, double EndPos);
        /// <summary>
        /// Returns the parallel (offset) curve at the distance <paramref name="Dist"/>. A positive distance offsets to the right of
        /// the direction of the curve (for a counterclockwise arc: outward), a negative distance to the left. Curves which have no exact
        /// parallel of their own type (e.g. <see cref="BSpline2D"/>) are first approximated by lines and arcs when
        /// <paramref name="approxSpline"/> is true, and throw an exception otherwise. For composed curves (<see cref="Path2D"/>,
        /// <see cref="Polyline2D"/>) the offset segments at a convex corner are joined by an arc when the inner angle of the corner
        /// is less than <paramref name="roundAngle"/>, and are extended to their intersection otherwise. A line of zero length
        /// throws a <see cref="Curve2DException"/>.
        /// </summary>
        /// <param name="Dist">the offset distance, positive to the right of the curve</param>
        /// <param name="approxSpline">true to allow replacing the curve by an approximation of lines and arcs</param>
        /// <param name="precision">the maximal deviation of that approximation</param>
        /// <param name="roundAngle">corners with an inner angle (in radians) below this value are rounded by an arc, others are
        /// extended to a sharp corner; 0.0 never rounds. A negative value is used with its absolute value and additionally removes
        /// offset segments that fold back onto their predecessor</param>
        /// <returns>the parallel curve</returns>
        ICurve2D Parallel(double Dist, bool approxSpline, double precision, double roundAngle);
        /// <summary>
        /// Calculates the intersection points of this curve with another curve. Each result carries the point and its parameters
        /// on both curves (<see cref="GeoPoint2DWithParameter.par1"/> on this curve, <see cref="GeoPoint2DWithParameter.par2"/> on
        /// <paramref name="IntersectWith"/>). Depending on the types involved the result may also contain intersections on the
        /// extensions of the curves (e.g. of two lines, or of the full circles of two arcs), recognizable by parameters outside
        /// 0.0 to 1.0; use <see cref="IsParameterOnCurve"/> to filter them. The result is not sorted.
        /// </summary>
        /// <param name="IntersectWith">the other curve</param>
        /// <returns>the intersection points, an empty array when there are none</returns>
        GeoPoint2DWithParameter[] Intersect(ICurve2D IntersectWith);
        /// <summary>
        /// Calculates the intersection points of this curve with the line from <paramref name="StartPoint"/> to <paramref name="EndPoint"/>.
        /// Same as <see cref="Intersect(ICurve2D)"/> with a <see cref="Line2D"/>: <see cref="GeoPoint2DWithParameter.par2"/> is the
        /// parameter on that line (0.0 at <paramref name="StartPoint"/>, 1.0 at <paramref name="EndPoint"/>), and points on the
        /// extension of the line or of this curve may be included.
        /// </summary>
        /// <param name="StartPoint">start point of the line</param>
        /// <param name="EndPoint">end point of the line</param>
        /// <returns>the intersection points, an empty array when there are none</returns>
        GeoPoint2DWithParameter[] Intersect(GeoPoint2D StartPoint, GeoPoint2D EndPoint);
        /// <summary>
        /// Calculates the foot points of the perpendicular projection of the given point
        /// on the curve. Perpendicular foot points are points, where the direction of the 
        /// curve ist perpendicular to the line that connects foot-point to the given point.
        /// </summary>
        /// <param name="FromHere">from this point</param>
        /// <returns>array of foot points</returns>
        GeoPoint2D[] PerpendicularFoot(GeoPoint2D FromHere);
        /// <summary>
        /// Calculates the points where the direction of the curve is parallel to the direction
        /// from the given point to the calculated point. For circles and ellipses it reveals all
        /// possible solutions, for other curves (e.g. BSpline) it reveals only the closest 
        /// solution to the point "CloseTo".
        /// </summary>
        /// <param name="FromHere">From this point</param>
        /// <param name="CloseTo">Find the solution close to this point</param>
        /// <returns>array of tangential points</returns>
        GeoPoint2D[] TangentPoints(GeoPoint2D FromHere, GeoPoint2D CloseTo);
        /// <summary>
        /// Calculates the points where the direction of the curve is parallel to the direction
        /// of the given angle. For circles and ellipses it reveals all
        /// possible solutions, for other curves (e.g. BSpline) it reveals only the closest 
        /// solution to the point "CloseTo".
        /// </summary>
        /// <param name="ang">the angle of the tangent</param>
        /// <param name="CloseTo">Find the solution close to this point</param>
        /// <returns>array of tangential points</returns>
        GeoPoint2D[] TangentPointsToAngle(Angle ang, GeoPoint2D CloseTo);
        /// <summary>
        /// Calculates the points where the direction of the curve is parallel to the given direction.
        /// Returns all possible position within the curve (not the extended curve)
        /// </summary>
        /// <param name="direction">the direction</param>
        /// <returns>positions found</returns>
        double[] TangentPointsToAngle(GeoVector2D direction);
        /// <summary>
        /// Returns a list of inflection points of this curve. The list might be empty
        /// </summary>
        /// <returns>List of inflection points</returns>
        double[] GetInflectionPoints();
        /// <summary>
        /// Reverses the direction of this curve
        /// </summary>
        void Reverse();
        /// <summary>
        /// Returns an independent copy of this curve of the same type. Modifying the copy does not affect this curve.
        /// </summary>
        /// <returns>the copy</returns>
        ICurve2D Clone();
        /// <summary>
        /// Returns a copy of this curve (see <see cref="Clone"/>) which is reversed when <paramref name="reverse"/> is true, i.e.
        /// start point and end point are exchanged and the parameter runs the other way round.
        /// </summary>
        /// <param name="reverse">true to reverse the copy, false to copy it as it is</param>
        /// <returns>the copy</returns>
        ICurve2D CloneReverse(bool reverse);
        /// <summary>
        /// Copies the data of the given object to this object. Both objects must be of the same type.
        /// </summary>
        /// <param name="toCopyFrom">Copies the data of this object</param>
        void Copy(ICurve2D toCopyFrom);
        /// <summary>
        /// Creates the 3d object that corresponds to this curve placed in the plane <paramref name="p"/>: the 2d coordinates are
        /// taken as coordinates in the coordinate system of the plane (see <see cref="Plane.ToGlobal(GeoPoint2D)"/>). A
        /// <see cref="Line2D"/> yields a <see cref="Line"/>, a circle, arc or ellipse an <see cref="Ellipse"/>, a spline a
        /// <see cref="BSpline"/>, a path a <see cref="Path"/> and so on.
        /// </summary>
        /// <param name="p">the plane to place the curve in</param>
        /// <returns>the 3d curve as an <see cref="IGeoObject"/></returns>
        IGeoObject MakeGeoObject(Plane p);
        /// <summary>
        /// The 2d-curve is assumed to reside in plane "fromPlane". It will be projected
        /// perpendicular onto the plane "toPlane".
        /// </summary>
        /// <param name="fromPlane">the containing plane</param>
        /// <param name="toPlane">the projection plane</param>
        /// <returns>the projected curve</returns>
        ICurve2D Project(Plane fromPlane, Plane toPlane);
        /// <summary>
        /// Determines, whether the given parameter denotes a point inside the bounds of the curve.
        /// i.e. the parameter must be greater or equal to 0.0 and less than or equal 1.0.
        /// The actual interval is a little bit extended according to the <see cref="Precision.eps"/> value.
        /// </summary>
        /// <param name="par">the parameter to test</param>
        /// <returns>true if on curve</returns>
        bool IsParameterOnCurve(double par);
        /// <summary>
        /// Determines, whether the given parameter is valid for this curve. Some curves are restricted to a 
        /// parameterrange by their nature.
        /// </summary>
        /// <param name="par">the parameter to test</param>
        /// <returns>true if valid</returns>
        bool IsValidParameter(double par);
        /// <summary>
        /// Returns an IQuadTreeInsertable interface. The HitTest Method of this interface
        /// returns true if the rectangle coincides with the infinite extension of this curve
        /// (unbounded curve). Most curves are not extendable and therefore simply return "this".
        /// </summary>
        /// <returns></returns>
        IQuadTreeInsertable GetExtendedHitTest();
        /// <summary>
        /// Returns pairs of double values. Each pair defines the two parameters of the curve
        /// of a self intersection. The result is either empty or has an even number of double values.
        /// </summary>
        /// <returns>self intersection parameters</returns>
        double[] GetSelfIntersections();
        /// <summary>
        /// Some curves especially Arc and EllipseArc have two possibilities to define
        /// a parameter of a point outside the curve: either as a parameter less than 0
        /// which means ahead of the startpoint or as a parameter greater than 1 behind 
        /// the endpoint. This method brings the given parameter into the other system,
        /// that means a parameter less than 0 will become greater than 1 and vice versa.
        /// Parameters between 0 and 1 will remain unchanged as well as most curves
        /// will return false, because the double interpretation isnt meaningfull.
        /// </summary>
        /// <param name="p">parameter to change</param>
        /// <returns>true if possible, false otherwise</returns>
        bool ReinterpretParameter(ref double p);
        /// <summary>
        /// Approximate this curve and return the approximation. maxError specifies the maximal
        /// allowed error, i.e. the maximal deviation of the returned curve from this curve.
        /// Is linesOnly ist true, only lines are returned, if linesOnly is false, lines
        /// and circular arcs are returned. The result is usually a path consiting of lines and 
        /// arcs or lines only.
        /// </summary>
        /// <param name="linesOnly"></param>
        /// <param name="maxError"></param>
        /// <returns></returns>
        ICurve2D Approximate(bool linesOnly, double maxError);
        /// <summary>
        /// Move the curve by the given offset
        /// </summary>
        /// <param name="x"></param>
        /// <param name="y"></param>
        void Move(double x, double y);
        /// <summary>
        /// Determins wether this curve is a closed curve (e.g. a circle)
        /// </summary>
        bool IsClosed { get; }
        /// <summary>
        /// Returns a ICurve which is this curve modified by m. The curve can be of different type, e.g. a 
        /// Circle may return an Ellpse
        /// </summary>
        /// <param name="m"></param>
        /// <returns></returns>
        ICurve2D GetModified(ModOp2D m);
        /// <summary>
        /// A container for arbitrary named data attached to this curve (see <see cref="CADability.UserData"/>), e.g. the edge a
        /// curve stems from, which the border and face algorithms store there. It is created on first access; most implementations
        /// copy it when the curve is cloned.
        /// </summary>
        UserData UserData { get; }
        /// <summary>
        /// Returnes a new curve of the same type which is the fusion of this curve with the provided curve, e.g. two
        /// overlapping lines build a longer line. Returnes null if the fusion is not possible (e.g. a line and an arc 
        /// or two lines with different direction)
        /// </summary>
        /// <param name="toFuseWith">Curve to fuse with</param>
        /// <param name="precision">the fused curve or null</param>
        /// <returns></returns>
        ICurve2D GetFused(ICurve2D toFuseWith, double precision);
        /// <summary>
        /// Tries to get the point and the first and second derivative of the curve at the specified position. (0..1)
        /// Some curves do not implement the second derivative and hence will return false.
        /// </summary>
        /// <param name="position">Position where to calculate point and derivatives</param>
        /// <param name="point">The point at the required position</param>
        /// <param name="deriv1">The first derivative at the provided parameter</param>
        /// <param name="deriv2">The second derivative at the provided parameter</param>
        /// <returns></returns>
        bool TryPointDeriv2At(double position, out GeoPoint2D point, out GeoVector2D deriv1, out GeoVector2D deriv2);
    }

    /// <summary>
    /// Only temporary (commented out): later all 2d curves were meant to be derived from TriangulatedCurve2D
    /// </summary>
    //internal class TempTriangulatedCurve2D : TriangulatedCurve2D
    //{
    //    ICurve2D curve;
    //    public TempTriangulatedCurve2D(ICurve2D curve)
    //    {
    //        this.curve = curve;
    //        MakeTringulation();
    //    }
    //    protected override void GetTriangulationBasis(out GeoPoint2D[] points, out GeoVector2D[] directions, out double[] parameters)
    //    {
    //        if (curve is GeneralCurve2D)
    //        {
    //            (curve as GeneralCurve2D).GetTriangulationPoints(out points, out parameters);
    //            directions = new GeoVector2D[parameters.Length];
    //            for (int i = 0; i < parameters.Length; ++i)
    //            {
    //                directions[i] = curve.DirectionAt(parameters[i]);
    //            }
    //        }
    //        else if (curve is Path2D)
    //        {   // Overkill, aber so am schnellsten programmiert
    //            Path2D p2d = (curve as Path2D);
    //            HashSet<double> pars = new HashSet<double>();
    //            for (int i = 0; i < p2d.SubCurvesCount; i++)
    //            {
    //                TempTriangulatedCurve2D ttc = new TempTriangulatedCurve2D(p2d.SubCurves[i]);
    //                double[] spars;
    //                ttc.GetTriangulationBasis(out points, out directions, out spars);
    //                for (int j = 0; j < spars.Length; j++)
    //                {
    //                    pars.Add((i + spars[j]) / p2d.SubCurvesCount);
    //                }
    //            }
    //            parameters = pars.ToArray();
    //            Array.Sort(parameters);
    //            directions = new GeoVector2D[parameters.Length];
    //            points = new GeoPoint2D[parameters.Length];
    //            for (int i = 0; i < parameters.Length; ++i)
    //            {
    //                points[i] = curve.PointAt(parameters[i]);
    //                directions[i] = curve.DirectionAt(parameters[i]);
    //            }
    //        }
    //        else
    //        {
    //            parameters = new double[] { 0.0, 0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 1.0 };
    //            directions = new GeoVector2D[parameters.Length];
    //            points = new GeoPoint2D[parameters.Length];
    //            for (int i = 0; i < parameters.Length; ++i)
    //            {
    //                points[i] = curve.PointAt(parameters[i]);
    //                directions[i] = curve.DirectionAt(parameters[i]);
    //            }
    //        }
    //    }

    //    public override GeoVector2D DirectionAt(double Position)
    //    {
    //        return curve.DirectionAt(Position);
    //    }

    //    public override GeoPoint2D PointAt(double Position)
    //    {
    //        return curve.PointAt(Position);
    //    }
    //    public override void Reverse()
    //    {
    //        curve.Reverse();
    //        base.ClearTriangulation();
    //    }

    //    public override ICurve2D Clone()
    //    {
    //        return new TempTriangulatedCurve2D(curve);
    //    }

    //    public override void Copy(ICurve2D toCopyFrom)
    //    {
    //        TempTriangulatedCurve2D tc = toCopyFrom as TempTriangulatedCurve2D;
    //        if (tc != null)
    //        {
    //            curve = tc.curve;
    //        }
    //    }

    //    public override bool TryPointDeriv2At(double position, out GeoPoint2D point, out GeoVector2D deriv, out GeoVector2D deriv2)
    //    {
    //        return this.curve.TryPointDeriv2At(position, out point, out deriv, out deriv2);
    //    }
    //}

    [Serializable()]
    public abstract class GeneralCurve2D : ICurve2D, ISerializable
    {
        // This was called TriangulatedCurve2D in earlier versions
        private GeoPoint2D[] interpol; // gewisse Stützpunkte für jeden Knoten und ggf Zwischenpunkte (Wendepunkte, zu große Dreiecke)
        private GeoVector2D[] interdir; // Richtungen an den Stützpunkten
        private double[] interparam; // Parameterwerte an den Stützpunkten
        private GeoPoint2D[] tringulation; // Dreiecks-Zwischenpunkte (einer weniger als interpol)
        private ICurve2D baseApproximation;
        /// <summary>
        /// Creates an empty curve. The triangulation and the other cached data are built on first use.
        /// </summary>
        protected GeneralCurve2D()
        {
        }
        /// <summary>
        /// Helper for derived classes: the square of <paramref name="d"/>.
        /// </summary>
        /// <param name="d">the value</param>
        /// <returns><paramref name="d"/> multiplied by itself</returns>
        protected double sqr(double d) => d * d;
        /// <summary>
        /// Supplies the base points of the triangulation (see <see cref="MakeTriangulation"/>): a list of parameters, ascending from
        /// 0.0 to 1.0, with the points and the directions of the curve at them. Between two consecutive base points the curve must
        /// be free of kinks, and it should bend to one side only, so that the triangle spanned by the two points and their tangents
        /// encloses that piece of the curve; the knots of a spline or the quadrant points of an arc are typical choices.
        /// <see cref="GetInflectionPoints"/> and <see cref="Length"/> use the same basis to bracket their numerical work. The default
        /// implementation takes the parameters 0.0, 0.25, 0.5, 0.75 and 1.0 with the normalized <see cref="DirectionAt"/>.
        /// </summary>
        /// <param name="points">the base points on the curve</param>
        /// <param name="directions">the directions of the curve at the base points</param>
        /// <param name="parameters">the normalized parameters of the base points, ascending</param>
        protected virtual void GetTriangulationBasis(out GeoPoint2D[] points, out GeoVector2D[] directions, out double[] parameters)
        {
            GetTriangulationPoints(out points, out parameters);
            directions = new GeoVector2D[parameters.Length];
            for (int i = 0; i < parameters.Length; i++)
            {
                directions[i] = DirectionAt(parameters[i]).Normalized;
            }
        }
        internal virtual void GetTriangulationPoints(out GeoPoint2D[] interpol, out double[] interparam)
        {
            interparam = new double[] { 0, 0.25, 0.5, 0.75, 1.0 };
            interpol = new GeoPoint2D[interparam.Length];
            for (int i = 0; i < interparam.Length; i++)
            {
                interpol[i] = PointAt(interparam[i]);
            }
        }
        /// <summary>
        /// Merges the triangulation basis with additional parameters that must become base points, keeping
        /// the result sorted. Both inputs are sorted; parameters closer than <paramref name="tolerance"/>
        /// are taken as the same one and the basis value wins.
        /// </summary>
        private void MergeIntoBasis(ref GeoPoint2D[] points, ref GeoVector2D[] directions, ref double[] parameters,
            double[] additional, double tolerance)
        {
            List<GeoPoint2D> mergedPoints = new List<GeoPoint2D>(points.Length + additional.Length);
            List<GeoVector2D> mergedDirections = new List<GeoVector2D>(points.Length + additional.Length);
            List<double> mergedParameters = new List<double>(points.Length + additional.Length);
            int i = 0, j = 0;
            while (i < parameters.Length || j < additional.Length)
            {
                bool takeBasis;
                if (i >= parameters.Length) takeBasis = false;
                else if (j >= additional.Length) takeBasis = true;
                else takeBasis = parameters[i] <= additional[j];
                if (takeBasis)
                {
                    if (j < additional.Length && Math.Abs(parameters[i] - additional[j]) < tolerance) j++; // the same point
                    mergedParameters.Add(parameters[i]);
                    mergedPoints.Add(points[i]);
                    mergedDirections.Add(directions[i]);
                    i++;
                }
                else
                {
                    mergedParameters.Add(additional[j]);
                    mergedPoints.Add(PointAt(additional[j]));
                    mergedDirections.Add(DirectionAt(additional[j]));
                    j++;
                }
            }
            points = mergedPoints.ToArray();
            directions = mergedDirections.ToArray();
            parameters = mergedParameters.ToArray();
        }

        /// <summary>
        /// A triangle of the triangulation only encloses its piece of the curve while the curve stays on
        /// one side of the base line and the two tangents meet in front of it. Both hold once the tangents
        /// at the ends deviate little enough from the secant. Segments that deviate more are halved until
        /// they do, or until <paramref name="maxPoints"/> is reached. A segment whose two tangents lie on the same side
        /// of the secant contains an inflection point that was missed, its tangents intersect outside of the band of the
        /// secant and the triangle does not enclose the curve: it is halved as well (from ShapeIt b42c9cac, UniteBug25).
        /// </summary>
        private void SubdivideUntilFlat(ref GeoPoint2D[] points, ref GeoVector2D[] directions, ref double[] parameters,
            int maxPoints)
        {
            const double maxDeviation = Math.PI / 3.0; // 60 degrees between a tangent and the secant
            const double minInterval = 1e-3; // smallest parameter interval which is still subdivided
            const double maxMisalignment = 1e-3; // radian, below this an almost straight piece is not treated as having an inflection
            List<GeoPoint2D> workPoints = new List<GeoPoint2D>(points);
            List<GeoVector2D> workDirections = new List<GeoVector2D>(directions);
            List<double> workParameters = new List<double>(parameters);
            for (int i = 1; i < workParameters.Count; i++)
            {
                if (workParameters.Count >= maxPoints) break;
                GeoVector2D secant = workPoints[i] - workPoints[i - 1];
                // A null direction or a degenerate secant says nothing about the deviation, and halving
                // a segment does not make a double point go away.
                if (secant.Length < 1e-6 || workDirections[i - 1].Length < 1e-6 || workDirections[i].Length < 1e-6) continue;
                if (workParameters[i] - workParameters[i - 1] < minInterval) continue; // stops the subdivision at cusps and other singularities
                double sa0 = new SweepAngle(workDirections[i - 1], secant).Radian;
                double sa1 = new SweepAngle(workDirections[i], secant).Radian;
                double atStart = Math.Abs(sa0);
                double atEnd = Math.Abs(sa1);
                bool invalidTriangle = sa0 * sa1 > 0 && Math.Max(atStart, atEnd) > maxMisalignment;
                if (invalidTriangle || atStart > maxDeviation || atEnd > maxDeviation)
                {
                    double middleParameter = 0.5 * (workParameters[i] + workParameters[i - 1]);
                    if (middleParameter <= workParameters[i - 1] || middleParameter >= workParameters[i]) continue; // no room left
                    workParameters.Insert(i, middleParameter);
                    workPoints.Insert(i, PointAt(middleParameter));
                    workDirections.Insert(i, DirectionAt(middleParameter));
                    i--; // the first half has to be examined as well
                }
            }
            points = workPoints.ToArray();
            directions = workDirections.ToArray();
            parameters = workParameters.ToArray();
        }

        /// <summary>
        /// Builds the triangulation of the curve from the basis supplied by <see cref="GetTriangulationBasis"/>, after adding the
        /// inflection points and halving segments that turn too far: for each pair of consecutive base points the intersection of
        /// their tangents gives a third vertex, so that the triangle encloses that piece of the curve. The base implementations of
        /// <see cref="HitTest"/>, <see cref="GetExtent"/>, <see cref="PositionOf(GeoPoint2D)"/>, <see cref="Intersect(ICurve2D)"/> and
        /// <see cref="PerpendicularFoot"/> work on these triangles. It is called automatically when the triangulation is needed;
        /// derived classes call <see cref="ClearTriangulation"/> when their geometry changes.
        /// </summary>
        static internal int mtCount = 0; // number of calls of MakeTriangulation, for diagnostics
        protected void MakeTriangulation()
        {   // ACHTUNG: Probleme sind hier Singularitäten und doppelte Punkte. Das muss noch überprüft werden
            // am Besten mit bösartigen BSplines (mehrfach identische Pole)
            ++mtCount;
            GeoPoint2D[] points;
            GeoVector2D[] directions;
            double[] parameters;
            GetTriangulationBasis(out points, out directions, out parameters);
            // The triangles are built on the assumption that there is no inflection point strictly inside a
            // segment - a segment that contains one bends both ways and no triangle can enclose it. The
            // inflection points used to be searched for inside the loop below, from the base points and
            // tangents of two neighbouring segments, and the comment there already said it did not work
            // well. They are now computed directly (see GetInflectionPoints) and made base points here.
            double[] inflectionParameters = GetInflectionPoints();
            if (inflectionParameters != null && inflectionParameters.Length > 0)
            {
                Array.Sort(inflectionParameters);
                MergeIntoBasis(ref points, ref directions, ref parameters, inflectionParameters, 1e-9);
            }
            // Even without an inflection point a segment can turn too far for its triangle to enclose it -
            // a free form spline with few knots does exactly that, and the coarse triangle test of HitTest
            // then rejects the curve everywhere but at the base points themselves.
            SubdivideUntilFlat(ref points, ref directions, ref parameters, 1000);
#if DEBUG
            DebuggerContainer dc1 = new DebuggerContainer();
            try
            {
                Polyline2D pl2d = new Polyline2D(points);
                dc1.Add(pl2d, System.Drawing.Color.Red, -1);
                for (int i = 0; i < directions.Length; ++i)
                {
                    Line2D l2d = new Line2D(points[i], points[i] + directions[i]);
                    dc1.Add(l2d, System.Drawing.Color.Blue, i);
                }
            }
            catch (Polyline2DException) { }
#endif
            List<GeoPoint2D> linterpol = new List<GeoPoint2D>();
            List<GeoVector2D> linterdir = new List<GeoVector2D>();
            List<double> linterparam = new List<double>();
            List<GeoPoint2D> ltringulation = new List<GeoPoint2D>();
            linterpol.Add(points[0]);
            try
            {
                if (directions[0].IsNullVector()) linterdir.Add((points[1] - points[0]).Normalized);
                else linterdir.Add(directions[0].Normalized);
            }
            catch (GeoVectorException)
            {
                linterdir.Add(GeoVector2D.XAxis);
            }
            linterparam.Add(parameters[0]);
            if (points.Length > 1)
            {
                for (int i = 1; i < points.Length; ++i)
                {
                    GeoVector2D d = points[i] - points[i - 1];
                    if (!directions[i].IsNullVector() || !d.IsNullVector())
                    {
                        GeoPoint2D ip;
                        if (!Geometry.IntersectLL(linterpol[linterpol.Count - 1], linterdir[linterdir.Count - 1], points[i], directions[i], out ip))
                            ip = new GeoPoint2D(points[i], points[i - 1]); // Mittelpunkt
                        ltringulation.Add(ip);
                        linterpol.Add(points[i]);
                        linterparam.Add(parameters[i]);
                        if (directions[i].IsNullVector()) linterdir.Add((points[i] - points[i - 1]).Normalized);
                        else linterdir.Add(directions[i].Normalized);
                    }
                }
            }
            interpol = linterpol.ToArray();
            interdir = linterdir.ToArray();
            interparam = linterparam.ToArray();
            tringulation = ltringulation.ToArray();
            //#if DEBUG
            //            DebuggerContainer dc = new DebuggerContainer();
            //            Attribute.ColorDef red = new Attribute.ColorDef("red", System.Drawing.Color.Red);
            //            Attribute.ColorDef green = new Attribute.ColorDef("green", System.Drawing.Color.Green);
            //            Attribute.ColorDef blue = new Attribute.ColorDef("blue", System.Drawing.Color.Blue);
            //            for (int i = 1; i < interpol.Length; ++i)
            //            {
            //                Line2D l1 = new Line2D(interpol[i - 1], interpol[i]);
            //                dc.Add(l1, System.Drawing.Color.Red, i);
            //                Line2D l2 = new Line2D(interpol[i - 1], tringulation[i - 1]);
            //                dc.Add(l2, System.Drawing.Color.Green, i);
            //                Line2D l3 = new Line2D(tringulation[i - 1], interpol[i]);
            //                dc.Add(l3, System.Drawing.Color.Blue, i);
            //            }
            //            for (int i = 0; i < 100; ++i)
            //            {
            //                Line2D l1 = new Line2D(PointAt(i / 100.0), PointAt((i + 1) / 100.0));
            //                dc.Add(l1, System.Drawing.Color.Black, i);
            //            }
            //            if (baseApproximation == null) baseApproximation = Approximate(false, 0.0); // Annäherung mit Bögen unter Auswertung der Tangenten
            //            dc.Add(baseApproximation, System.Drawing.Color.Cyan, 0);
            //#endif
        }
        /// <summary>
        /// Discards the cached triangulation, the cached approximation by arcs and the cached length, so that they are recomputed
        /// on next use. Derived classes call it whenever their geometry changes (e.g. when a point is moved or the curve is reversed).
        /// </summary>
        protected void ClearTriangulation()
        {
            interpol = null;
            interdir = null;
            interparam = null;
            tringulation = null;
            baseApproximation = null;
            lengthValid = false;
        }
        /// <summary>
        /// Tells whether the triangulation has already been computed (and not been cleared since).
        /// </summary>
        /// <returns>true if the triangulation exists</returns>
        protected bool HasTriangulation()
        {
            return interpol != null;
        }

        /// <summary>
        /// Returns copies of the data of the triangulation (see <see cref="MakeTriangulation"/>), computing it first when necessary.
        /// The triangle with the index i is spanned by <paramref name="basisPoints"/>[i], <paramref name="basisPoints"/>[i+1] and
        /// <paramref name="vertices"/>[i], so there is one vertex less than there are base points.
        /// </summary>
        /// <param name="basisPoints">the base points, which lie on the curve</param>
        /// <param name="vertices">the third vertex of each triangle, the intersection of the tangents at its two base points</param>
        /// <param name="directions">the normalized directions of the curve at the base points</param>
        /// <param name="parameters">the normalized parameters of the base points</param>
        virtual public void GetTriangulationPoints(out GeoPoint2D[] basisPoints, out GeoPoint2D[] vertices, out GeoVector2D[] directions, out double[] parameters)
        {
            if (interpol == null) MakeTriangulation();
            basisPoints = interpol.Clone() as GeoPoint2D[];
            directions = interdir.Clone() as GeoVector2D[];
            parameters = interparam.Clone() as double[];
            vertices = tringulation.Clone() as GeoPoint2D[];
        }
        // FindInflectionPoint, a four point bisection between two base points, used to live here. It was
        // only ever called from the inflection point detection that MakeTriangulation no longer does;
        // GetInflectionPoints finds the sign changes of the curvature numerator directly instead.
#if DEBUG
        internal DebuggerContainer DebugTriangulation
        {
            get
            {
                if (interpol == null) MakeTriangulation();
                DebuggerContainer res = new DebuggerContainer();
                for (int i = 0; i < interpol.Length - 1; ++i)
                {
                    Line2D b = new Line2D(interpol[i + 1], interpol[i]);
                    res.Add(b, System.Drawing.Color.Blue, i);
                    Line2D s1 = new Line2D(interpol[i + 1], tringulation[i]);
                    res.Add(s1, System.Drawing.Color.Green, i);
                    Line2D s2 = new Line2D(interpol[i], tringulation[i]);
                    res.Add(s2, System.Drawing.Color.Green, i);
                }
                // res.Add(this);
                return res;
            }
        }
        public void DebugMakeTriangulation()
        {
            MakeTriangulation();
        }
        internal Polyline2D Debug100Points
        {
            get
            {
                if (interpol == null) MakeTriangulation();
                GeoPoint2D[] pnts = new GeoPoint2D[100];
                for (int i = 0; i < 100; i++) pnts[i] = PointAt(i / 99.0);
                return new Polyline2D(pnts);
            }
        }
        internal DebuggerContainer Debug100DirPoints
        {
            get
            {
                DebuggerContainer res = new DebuggerContainer();
                if (interpol == null) MakeTriangulation();
                GeoPoint2D[] pnts = new GeoPoint2D[100];
                for (int i = 0; i < 100; i++) pnts[i] = PointAt(i / 99.0);
                res.Add(new Polyline2D(pnts), System.Drawing.Color.Red, 0);
                for (int i = 0; i < 10; i++)
                {
                    GeoVector2D dir = DirectionAt(i / 9.0);
                    GeoPoint2D p = PointAt(i / 9.0);
                    res.Add(new Line2D(p, p + 0.1 * dir), System.Drawing.Color.Blue, i);
                }
                return res;
            }
        }
#endif
        #region ICurve2D Members

        /// <summary>
        /// The start point of the curve (see <see cref="ICurve2D.StartPoint"/>). This base implementation takes it from the first
        /// base point of the triangulation; setting it only replaces that base point and leaves the underlying geometry unchanged,
        /// which is acceptable for small corrections only. Curves with their own data override it.
        /// </summary>
        public virtual GeoPoint2D StartPoint
        {
            get
            {
                if (interpol == null) MakeTriangulation();
                return interpol[0];
            }
            set
            {
                if (interpol == null) MakeTriangulation();
                interpol[0] = value; // für nur geringe Änderungen ist das wohl ok
                segmentHullExcess = null; // the triangle at this end has changed
            }
        }

        /// <summary>
        /// The end point of the curve (see <see cref="ICurve2D.EndPoint"/>). This base implementation takes it from the last
        /// base point of the triangulation; setting it only replaces that base point and leaves the underlying geometry unchanged,
        /// which is acceptable for small corrections only. Curves with their own data override it.
        /// </summary>
        public virtual GeoPoint2D EndPoint
        {
            get
            {
                if (interpol == null) MakeTriangulation();
                return interpol[interpol.Length - 1];
            }
            set
            {
                if (interpol == null) MakeTriangulation();
                interpol[interpol.Length - 1] = value; // für nur geringe Änderungen ist das wohl ok
                segmentHullExcess = null; // the triangle at this end has changed
            }
        }

        /// <summary>
        /// The direction of the curve at the start point (see <see cref="ICurve2D.StartDirection"/>). This base implementation
        /// returns the normalized direction at the first base point of the triangulation.
        /// </summary>
        public virtual GeoVector2D StartDirection
        {
            get
            {
                if (interpol == null) MakeTriangulation();
                return interdir[0];
            }
        }

        /// <summary>
        /// The direction of the curve at the end point (see <see cref="ICurve2D.EndDirection"/>). This base implementation
        /// returns the normalized direction at the last base point of the triangulation.
        /// </summary>
        public virtual GeoVector2D EndDirection
        {
            get
            {
                if (interpol == null) MakeTriangulation();
                return interdir[interdir.Length - 1];
            }
        }

        /// <summary>
        /// The direction of the curve at the parameter 0.5 (see <see cref="ICurve2D.MiddleDirection"/>), computed by
        /// <see cref="DirectionAt"/>.
        /// </summary>
        public virtual GeoVector2D MiddleDirection
        {
            get
            {
                return DirectionAt(0.5);
            }
        }

        /// <inheritdoc/>
        public abstract GeoVector2D DirectionAt(double Position);

        /// <inheritdoc/>
        public abstract GeoPoint2D PointAt(double Position);

        /// <inheritdoc/>
        public virtual double PositionOf(GeoPoint2D p)
        {
            double res;
            if (interpol == null) MakeTriangulation();
            // find the best segment to start with
            int ind = -1;
            double bestdist = double.MaxValue;
            for (int i = 0; i < interpol.Length - 1; ++i)
            {
                double pos = Geometry.LinePar(interpol[i], interpol[i + 1], p);
                if (pos > -1e-8 && pos < 1 + 1e-8)
                {
                    double d = Math.Abs(Geometry.DistPL(p, interpol[i], interpol[i + 1]));
                    if (d < bestdist)
                    {
                        bestdist = d;
                        ind = i;
                    }
                }
            }
            // The polynomial form is evaluated with the knot values as parameters, which costs precision where they are
            // large, and its roots miss the foot points on spans whose derivative vanishes at an end (coinciding poles,
            // issue 173). The perpendicular foot on the curve itself may fail where the polynomial form succeeds. So both are computed and the
            // closer one is taken.
            double explicitRes = double.NaN;
            double explicitDist = double.MaxValue;
            if (this is IExplicitPCurve2D explicitP)
            {
                ExplicitPCurve2D explicitPCurve2D = explicitP.GetExplicitPCurve2D();
                if (explicitPCurve2D != null)
                {
                    double epos, dist;
                    if (ind >= 0) epos = explicitPCurve2D.PositionOf(p, out dist, interparam[ind], interparam[ind + 1]);
                    else epos = explicitPCurve2D.PositionOf(p, out dist);
                    if (dist < double.MaxValue)
                    {
                        explicitRes = explicitPCurve2D.NormalizeParameter(epos);
                        explicitDist = PointAt(explicitRes) | p;
                        if (explicitDist == 0.0) return explicitRes;
                    }
                }
            }
            bool found = false;
            res = double.MinValue;
            if (ind >= 0)
            {
                found = FindPerpendicularFoot(p, interparam[ind], interparam[ind + 1], interpol[ind], interpol[ind + 1], interdir[ind].ToRight(), interdir[ind + 1].ToRight(), out res);
            }
            if (!found)
            {
                found = FindPerpendicularFoot(p, 0.0, 1.0, StartPoint, EndPoint, StartDirection.ToRight(), EndDirection.ToRight(), out res);
            }
            if (!double.IsNaN(explicitRes) && (!found || explicitDist <= (PointAt(res) | p))) return explicitRes;
            if (!found)
            {
                double ds = p | StartPoint;
                double de = p | EndPoint;
                if (ds < this.Length * 1e-4) return 0.0;
                if (de < this.Length * 1e-4) return 1.0;
                return double.MinValue;
            }
            return res;
        }

        /// <summary>
        /// Refines the parameter <paramref name="u"/>, used as a start value, so that
        /// <see cref="PointAt"/> gets as close as possible to <paramref name="p"/>. The counterpart of
        /// <see cref="GeoObject.GeneralCurve.PositionOf(GeoObject.ICurve, GeoPoint, ref double)"/> for a
        /// 2d curve, for callers that already know roughly where the foot point sits - unlike
        /// <see cref="PositionOf(GeoPoint2D)"/> it does not search the triangulation first.
        /// </summary>
        /// <param name="p">the point to project onto the curve</param>
        /// <param name="u">start value on input, refined parameter on output; only written on success</param>
        /// <returns>true, if a minimum was found</returns>
        public bool PositionOf(GeoPoint2D p, ref double u)
        {
            // Minimize |curve(u) - p|^2 on [0,1]. At a minimum the connection to the curve stands
            // perpendicular on its direction, so this is the scalar root of
            //     f(u) = (curve(u) - p) * DirectionAt(u)
            // and the Gauss-Newton step on it is f(u) / |DirectionAt(u)|^2. The curvature term of the
            // exact Newton step is dropped: no second derivative is available on this class, only PointAt
            // and DirectionAt. Nothing is allocated here - a general minimizer would need vectors, a
            // Jacobian and a factorization per call to take the same step.
            const int maxIterations = 40;
            const int maxHalvings = 10;
            const double parameterTolerance = 1e-14;

            double position = Math.Max(0.0, Math.Min(1.0, u));
            // Carried from iteration to iteration: the accepted candidate of the previous round is the
            // current point of this one, and PointAt is the expensive call here - on a ProjectedCurve it
            // is a surface projection.
            GeoVector2D toCurrent = PointAt(position) - p;
            double currentDistance = toCurrent * toCurrent;
            bool converged = false;

            for (int i = 0; i < maxIterations; i++)
            {
                GeoVector2D direction = DirectionAt(position);
                double directionSquared = direction * direction;
                // A stationary parameterization gives no direction to step in.
                if (directionSquared < 1e-30) break;

                double step = (toCurrent * direction) / directionSquared;
                if (double.IsNaN(step) || double.IsInfinity(step)) break;

                // Backtracking. The undamped step assumes the direction stays what it is between here and
                // the root, and on a curve that bends away it overshoots. Halve until the distance really
                // drops, which makes the whole iteration monotone: the result can never be worse than the
                // start value.
                double next = position;
                double nextDistance = currentDistance;
                GeoVector2D nextVector = toCurrent;
                bool improved = false;
                for (int halving = 0; halving <= maxHalvings; halving++)
                {
                    // Once the step is down at the tolerance the distance only changes by rounding and
                    // halving further just buys another PointAt for nothing.
                    if (Math.Abs(step) < parameterTolerance) break;

                    double candidate = position - step;
                    if (candidate < 0.0) candidate = 0.0;
                    else if (candidate > 1.0) candidate = 1.0;

                    GeoVector2D toCandidate = PointAt(candidate) - p;
                    double candidateDistance = toCandidate * toCandidate;
                    if (candidateDistance <= currentDistance)
                    {
                        next = candidate;
                        nextDistance = candidateDistance;
                        nextVector = toCandidate;
                        improved = true;
                        break;
                    }
                    step *= 0.5;
                }

                // No step of any length got closer: as far as this iteration can tell this is the minimum.
                // That includes a constrained one, where the step only ever points out of [0,1] and the
                // clamp keeps returning the boundary.
                if (!improved) { converged = true; break; }

                double moved = Math.Abs(next - position);
                position = next;
                currentDistance = nextDistance;
                toCurrent = nextVector;
                if (moved < parameterTolerance)
                {
                    converged = true;
                    break;
                }
            }

            if (!converged) return false;
            u = position;
            return true;
        }

        /// <inheritdoc/>
        public virtual double PositionAtLength(double position)
        {
            return position / Length;
        }
        /// <summary>
        /// Returns the point and the first two derivatives of the curve with respect to the normalized parameter at
        /// <paramref name="position"/> (see <see cref="ICurve2D.TryPointDeriv2At"/>). This base implementation only provides the point
        /// and <see cref="DirectionAt"/> as first derivative, sets the second derivative to the null vector and returns false; curves
        /// that know their second derivative override it.
        /// </summary>
        /// <param name="position">the normalized parameter</param>
        /// <param name="point">the point at the parameter</param>
        /// <param name="deriv1">the first derivative at the parameter</param>
        /// <param name="deriv2">the second derivative, the null vector when not available</param>
        /// <returns>true if the second derivative is available, false otherwise</returns>
        public virtual bool TryPointDeriv2At(double position, out GeoPoint2D point, out GeoVector2D deriv1, out GeoVector2D deriv2)
        {
            point = PointAt(position);
            deriv1 = DirectionAt(position);
            deriv2 = GeoVector2D.NullVector;
            return false;
        }
        /// <summary>
        /// Returns the point and the first three derivatives of the curve with respect to the normalized parameter at
        /// <paramref name="position"/>. Used by Newton iterations that need the curvature and its change, e.g.
        /// <see cref="Ellipse2D.NewtonPerpendicular"/>. This base implementation only provides the point and <see cref="DirectionAt"/>
        /// as first derivative, sets the higher derivatives to the null vector and returns false; curves that know their derivatives
        /// (e.g. <see cref="Ellipse2D"/>) override it.
        /// </summary>
        /// <param name="position">the normalized parameter</param>
        /// <param name="point">the point at the parameter</param>
        /// <param name="deriv1">the first derivative at the parameter</param>
        /// <param name="deriv2">the second derivative, the null vector when not available</param>
        /// <param name="deriv3">the third derivative, the null vector when not available</param>
        /// <returns>true if the second and third derivative are available, false otherwise</returns>
        public virtual bool TryPointDeriv3At(double position, out GeoPoint2D point, out GeoVector2D deriv1, out GeoVector2D deriv2, out GeoVector2D deriv3)
        {
            point = PointAt(position);
            deriv1 = DirectionAt(position);
            deriv2 = GeoVector2D.NullVector;
            deriv3 = GeoVector2D.NullVector;
            return false;
        }
        private double length; // cached, because it takes many points of the curve
        private bool lengthValid;
        /// <summary>
        /// The arc length of the curve, from its points. Derived classes, which know a closed form or the derivative,
        /// should override this. The length used to be taken from an approximation by arcs, which is short by up
        /// to some tenths of a percent (e.g. a sine curve, the unrolled miter cut of a tube).
        /// </summary>
        public virtual double Length
        {
            get
            {
                if (lengthValid) return length;
                double res;
                try
                {
                    // the triangulation points are where the curve may have a kink or an inflection point
                    GetTriangulationBasis(out _, out _, out double[] parameters);
                    res = ArcLength.FromPoints(t => { GeoPoint2D p = PointAt(t); return new GeoPoint(p.x, p.y, 0.0); }, 0.0, 1.0, parameters);
                }
                catch (Exception)
                {
                    res = double.NaN;
                }
                if (double.IsNaN(res) || double.IsInfinity(res))
                {   // a curve with undefined points
                    if (baseApproximation == null) baseApproximation = Approximate(false, 0.0); // Annäherung mit Bögen unter Auswertung der Tangenten
                    return baseApproximation.Length;
                }
                length = res;
                lengthValid = true;
                return res;
            }
        }

        /// <inheritdoc/>
        public virtual double GetAreaFromPoint(GeoPoint2D p)
        {
            if (baseApproximation == null) baseApproximation = Approximate(false, 0.0); // Annäherung mit Bögen unter Auswertung der Tangenten
            return baseApproximation.GetAreaFromPoint(p);
        }

        /// <inheritdoc/>
        public virtual double GetArea()
        {
            if (baseApproximation == null) baseApproximation = Approximate(false, 0.0); // Annäherung mit Bögen unter Auswertung der Tangenten
            return baseApproximation.GetArea();
        }

        /// <summary>
        /// The total signed change of direction along the curve in radians (see <see cref="ICurve2D.Sweep"/>). This base
        /// implementation computes it from an approximation of the curve by circular arcs (<see cref="Approximate"/>), which is
        /// cached; curves with a closed form override it.
        /// </summary>
        public virtual double Sweep
        {
            get
            {
                if (baseApproximation == null) baseApproximation = Approximate(false, 0.0); // Annäherung mit Bögen unter Auswertung der Tangenten
                return baseApproximation.Sweep;
            }
        }

        /// <inheritdoc/>
        public virtual ICurve2D[] Split(double Position)
        {
            throw new Exception("The method or operation is not implemented.");
        }

        /// <inheritdoc/>
        public virtual double Distance(GeoPoint2D p)
        {
            double res = double.MaxValue;
            GeoPoint2D[] ft = PerpendicularFoot(p);
            for (int i = 0; i < ft.Length; ++i)
            {
                double d = ft[i] | p;
                if (d < res) res = d;
            }
            return res;
        }

        /// <inheritdoc/>
        public virtual double MinDistance(ICurve2D Other)
        {   // we should use the triangulation here!
            return Curves2D.SimpleMinimumDistance(this, Other);
        }
        /// <inheritdoc/>
        public virtual double MinDistance(GeoPoint2D p)
        {
            double res = Math.Min(p | StartPoint, p | EndPoint);
            GeoPoint2D[] ft = PerpendicularFoot(p);
            for (int i = 0; i < ft.Length; ++i)
            {
                double pos = PositionOf(ft[i]); // we need to check, whether the foot point is inside the curve, not on it's extension
                if (pos >= 0 && pos <= 1)
                {
                    double d = ft[i] | p;
                    if (d < res) res = d;
                }
            }
            return res;
        }

        /// <inheritdoc/>
        public virtual ICurve2D Trim(double StartPos, double EndPos)
        {
            // this must be overridden!
            return this;
        }

        /// <inheritdoc/>
        public virtual ICurve2D Parallel(double Dist, bool approxSpline, double precision, double roundAngle)
        {
            if (approxSpline)
            {
                return Approximate(true, precision).Parallel(Dist, false, precision, roundAngle);
            }
            throw new Exception("The method or operation is not implemented.");
        }
        private static GeoPoint2DWithParameter[] CheckTriangleIntersect(ICurve2D curve1, GeoPoint2D sp1, GeoPoint2D ep1, double spar1, double epar1, GeoVector2D sd1, GeoVector2D ed1,
            ICurve2D curve2, GeoPoint2D sp2, GeoPoint2D ep2, double spar2, double epar2, GeoVector2D sd2, GeoVector2D ed2)
        {
#if DEBUGCURVE
            string[] dbgstack = Environment.StackTrace.Split(new string[] { "CheckTriangleIntersect" }, StringSplitOptions.None);
            if (dbgstack.Length > 3)
            {
            }
#endif
            // tested die beiden gegebenen Dreiecke auf Schnitt.
            // Die Dreiecke hüllen jeweils ein Kurvenstück ein, d.h. wenn die Dreiecke sich schneiden 
            // oder eines im anderen liegt, dann kann es einen Schnittpunkt geben, sonst nicht.
            // NEU: mit Newtonverfahren, solange es konvergiert
            if (Precision.IsEqual(sp1, sp2))
            {
                GeoPoint2DWithParameter res = new GeoPoint2DWithParameter();
                res.p.x = (sp1.x + sp2.x) / 2.0;
                res.p.y = (sp1.y + sp2.y) / 2.0;
                res.par1 = spar1;
                res.par2 = spar2;
                return new GeoPoint2DWithParameter[] { res };
            }
            if (Precision.IsEqual(sp1, ep2))
            {
                GeoPoint2DWithParameter res = new GeoPoint2DWithParameter();
                res.p.x = (sp1.x + ep2.x) / 2.0;
                res.p.y = (sp1.y + ep2.y) / 2.0;
                res.par1 = spar1;
                res.par2 = epar2;
                return new GeoPoint2DWithParameter[] { res };
            }
            if (Precision.IsEqual(ep1, ep2))
            {
                GeoPoint2DWithParameter res = new GeoPoint2DWithParameter();
                res.p.x = (ep1.x + ep2.x) / 2.0;
                res.p.y = (ep1.y + ep2.y) / 2.0;
                res.par1 = epar1;
                res.par2 = epar2;
                return new GeoPoint2DWithParameter[] { res };
            }
            if (Precision.IsEqual(ep1, sp2))
            {
                GeoPoint2DWithParameter res = new GeoPoint2DWithParameter();
                res.p.x = (ep1.x + sp2.x) / 2.0;
                res.p.y = (ep1.y + sp2.y) / 2.0;
                res.par1 = epar1;
                res.par2 = spar2;
                return new GeoPoint2DWithParameter[] { res };
            }
            bool intersects = false;
            bool baseLineIntersection = false;
            baseLineIntersection = intersects = Geometry.SegmentIntersection(sp1, ep1, sp2, ep2); // Schnitt der Grundlinien
#if DEBUGCURVE
            DebuggerContainer dc = new DebuggerContainer();
            dc.Add(new Line2D(sp1, ep1), System.Drawing.Color.Red, 1);
            dc.Add(new Line2D(sp2, ep2), System.Drawing.Color.Green, 2);
#endif
            if (!intersects)
            {   // Dreieckspunkt berechnen
                // bool notlinear1 = Geometry.IntersectLL(sp1, sd1, ep1, ed1, out ip1);
                bool notlinear1 = !Precision.SameDirection(sd1, ed1, false);
                GeoPoint2D ip1 = GeoPoint2D.Origin;
                if (notlinear1)
                {
                    if (Geometry.IntersectLL(sp1, sd1, ep1, ed1, out ip1))
                    {
                        // ungünstiger Fall: fast linear und der Schnittpunkt liegt weit weg
                        GeoVector2D perp = (ep1 - sp1).ToLeft();
                        if (Geometry.OnLeftSide(ip1, sp1, perp) == Geometry.OnLeftSide(ip1, ep1, perp))
                        {   // der Schnittpunkt muss eigentlich immer in dem Band liegen, wleches durch die Linie
                            // aufgespannt wird (Senkrechte zu Anfangs und Endpunkt). Liegt er nicht darin
                            // kann es eine fast lineare Fortsetzung sein, oder ein nicht erkannter Wendepunkt.
                            // Jedenfalls kommen wir hier sonst aus dem Tritt
                            notlinear1 = false;
#if DEBUGCURVE
                            dc.Add(new Line2D(sp1, ip1), System.Drawing.Color.Blue, 3);
                            dc.Add(new Line2D(ep1, ip1), System.Drawing.Color.Blue, 4);
#endif
                        }
                        // if (((ip1 | sp1) > (ep1 | sp1) || (ip1 | ep1) > (ep1 | sp1)) && Math.Abs(GeoVector2D.Cos(sd1,ed1))>0.999) notlinear1 = false;
                    }
                    else notlinear1 = false;
                }
                bool notlinear2 = !Precision.SameDirection(sd2, ed2, false);
                // Geometry.IntersectLL(sp2, sd2, ep2, ed2, out ip2);
                GeoPoint2D ip2 = GeoPoint2D.Origin;
                if (notlinear2)
                {
                    if (Geometry.IntersectLL(sp2, sd2, ep2, ed2, out ip2))
                    {
                        //if (((ip2 | sp2) > (ep2 | sp2) || (ip2 | ep2) > (ep2 | sp2)) && Math.Abs(GeoVector2D.Cos(sd2,ed2))>0.999) notlinear1 = false;
                        GeoVector2D perp = (ep2 - sp2).ToLeft();
                        if (Geometry.OnLeftSide(ip2, sp2, perp) == Geometry.OnLeftSide(ip2, ep2, perp))
                        {   // der Schnittpunkt muss eigentlich immer in dem Band liegen, wleches durch die Linie
                            // aufgespannt wird (Senkrechte zu Anfangs und Endpunkt). Liegt er nicht darin
                            // kann es eine fast lineare Fortsetzung sein, oder ein nicht erkannter Wendepunkt.
                            // Jedenfalls kommen wir hier sonst aus dem Tritt
                            notlinear2 = false;
#if DEBUGCURVE
                            dc.Add(new Line2D(sp2, ip2), System.Drawing.Color.Violet, 5);
                            dc.Add(new Line2D(ep2, ip2), System.Drawing.Color.Violet, 6);
#endif
                        }
                    }
                    else notlinear2 = false;
                }
                if (notlinear1 && notlinear2)
                {   // beides echte Dreiecke
                    intersects =
                        Geometry.SegmentIntersection(sp1, ep1, sp2, ip2) ||
                        Geometry.SegmentIntersection(sp1, ep1, ip2, ep2) ||
                        Geometry.SegmentIntersection(sp1, ip1, sp2, ip2) ||
                        Geometry.SegmentIntersection(sp1, ip1, ip2, ep2) ||
                        Geometry.SegmentIntersection(sp1, ip1, sp2, ep2) ||
                        Geometry.SegmentIntersection(ip1, ep1, sp2, ip2) ||
                        Geometry.SegmentIntersection(ip1, ep1, ip2, ep2) ||
                        Geometry.SegmentIntersection(ip1, ep1, sp2, ep2);
                    if (!intersects)
                    {   // es könnte sein, dass das eine dreieck ganz im anderen liegt
                        // zuerst sp2 testen, das ist so gut wie irgend ein Punkt von Dreieck 2
                        // hier ist es wichtig, dass die Richtungen in Richtung der Kurve sind und die reihenfolge der Punkte stimmt
                        bool l11 = Geometry.OnLeftSide(sp2, sp1, ip1 - sp1); // links von einer Seite
                        bool l21 = Geometry.OnLeftSide(sp2, ep1, ep1 - ip1); // links von der anderen Seite
                        bool l31 = Geometry.OnLeftSide(sp2, sp1, ep1 - sp1); // links von der Grundlinie
                        bool l12 = Geometry.OnLeftSide(sp1, sp2, ip2 - sp2);
                        bool l22 = Geometry.OnLeftSide(sp1, ep2, ep2 - ip2);
                        bool l32 = Geometry.OnLeftSide(sp1, sp2, ep2 - sp2);
                        intersects = ((l11 == l21) && (l11 != l31) || (l12 == l22) && (l12 != l32));
                        // d.h. auf der selben Seite der beiden Seiten und auf der anderen Seite der Grundlinien
                    }
                }
                else if (notlinear1)
                {   // 2. Dreieck ist nur eine Linie
                    intersects =
                        Geometry.SegmentIntersection(sp1, ip1, sp2, ep2) ||
                        Geometry.SegmentIntersection(ip1, ep1, sp2, ep2);
                    if (!intersects)
                    {
                        bool l11 = Geometry.OnLeftSide(sp2, sp1, ip1 - sp1); // links von einer Seite (sd1 geht in die falsche Richtung, anders als erwartet)
                        bool l21 = Geometry.OnLeftSide(sp2, ep1, ep1 - ip1); // links von der anderen Seite
                        bool l31 = Geometry.OnLeftSide(sp2, sp1, ep1 - sp1); // links von der Grundlinie
                        intersects = ((l11 == l21) && (l11 != l31));
                        // d.h. auf der selben Seite der beiden Seiten und af der anderen Seite der Grundlinien
                    }
                }
                else if (notlinear2)
                {   // 1. Dreieck ist nur eine Linie
                    intersects =
                        Geometry.SegmentIntersection(sp1, ep1, sp2, ip2) ||
                        Geometry.SegmentIntersection(sp1, ep1, ip2, ep2);
                    if (!intersects)
                    {
                        bool l12 = Geometry.OnLeftSide(sp1, sp2, ip2 - sp2);
                        bool l22 = Geometry.OnLeftSide(sp1, ep2, ep2 - ip2);
                        bool l32 = Geometry.OnLeftSide(sp1, sp2, ep2 - sp2);
                        intersects = ((l12 == l22) && (l12 != l32));
                        // d.h. auf der selben Seite der beiden Seiten und auf der anderen Seite der Grundlinien
                    }
                }
                // else: beides nur Linien, das ist schon oben abgecheckt
            }
            if (intersects)
            {
                if (baseLineIntersection)
                {
                    GeoPoint2D ip;
                    Geometry.IntersectLL(sp1, ep1, sp2, ep2, out ip);
                    double par1 = spar1 + Geometry.LinePar(sp1, ep1, ip) * (epar1 - spar1);
                    double par2 = spar2 + Geometry.LinePar(sp2, ep2, ip) * (epar2 - spar2);
                    // bool dbg = BoxedSurfaceExtension.CurveIntersection2D(curve1, spar1, epar1, curve2, spar2, epar2, ref par1, ref par2, ref ip);
                    if (NewtonApproximation(curve1, spar1, epar1, curve2, spar2, epar2, ref par1, ref par2, ref ip))
                    {
                        GeoPoint2DWithParameter res = new GeoPoint2DWithParameter();
                        res.p = ip;
                        res.par1 = par1;
                        res.par2 = par2;
                        return new GeoPoint2DWithParameter[] { res };
                    }
                    else
                    {
#if DEBUGCURVE
#endif
                    }
                }

                // hier muss man mittig aufteilen und die beiden entstehenden Dreiecke zum Schnitt bringen
                if (Precision.IsEqual(sp1, ep1) || (epar1 - spar1) < 1e-6)
                {   // 1. Dreieck nicht mehr aufteilen
                    if (Precision.IsEqual(sp2, ep2) || (epar2 - spar2) < 1e-6)
                    {   // 2. Dreieck nicht mehr aufteilen
                        GeoPoint2DWithParameter res = new GeoPoint2DWithParameter();
                        res.p.x = (sp1.x + ep1.x + sp2.x + ep2.x) / 4.0;
                        res.p.y = (sp1.y + ep1.y + sp2.y + ep2.y) / 4.0;
                        res.par1 = (spar1 + epar1) / 2.0;
                        res.par2 = (spar2 + epar2) / 2.0;
                        return new GeoPoint2DWithParameter[] { res };
                    }
                    else
                    {   // nur 2. Dreieck aufteilen
                        List<GeoPoint2DWithParameter> list = new List<GeoPoint2DWithParameter>();
                        double ipar2 = (spar2 + epar2) / 2.0;
                        GeoPoint2D ip2 = curve2.PointAt(ipar2);
                        GeoVector2D id2 = curve2.DirectionAt(ipar2);
                        list.AddRange(CheckTriangleIntersect(curve1, sp1, ep1, spar1, epar1, sd1, ed1,
                            curve2, sp2, ip2, spar2, ipar2, sd2, id2));
                        if (list.Count < 2)
                        {
                            list.AddRange(CheckTriangleIntersect(curve1, sp1, ep1, spar1, epar1, sd1, ed1,
                                curve2, ip2, ep2, ipar2, epar2, id2, ed2));
                        }
                        return list.ToArray();
                    }
                }
                else
                {
                    double ipar1 = (spar1 + epar1) / 2.0;
                    GeoPoint2D ip1 = curve1.PointAt(ipar1);
                    GeoVector2D id1 = curve1.DirectionAt(ipar1);
                    if (Precision.IsEqual(sp2, ep2) || (epar2 - spar2) < 1e-6)
                    {   // 2. Dreieck nicht mehr aufteilen
                        List<GeoPoint2DWithParameter> list = new List<GeoPoint2DWithParameter>();
                        list.AddRange(CheckTriangleIntersect(curve1, sp1, ip1, spar1, ipar1, sd1, id1,
                            curve2, sp2, ep2, spar2, epar2, sd2, ed2));
                        if (list.Count < 2)
                        {
                            list.AddRange(CheckTriangleIntersect(curve1, ip1, ep1, ipar1, epar1, id1, ed1,
                                curve2, sp2, ep2, spar2, epar2, sd2, ed2));
                        }
                        return list.ToArray();
                    }
                    else
                    {   // beide aufteilen
                        List<GeoPoint2DWithParameter> list = new List<GeoPoint2DWithParameter>();
                        double ipar2 = (spar2 + epar2) / 2.0;
                        GeoPoint2D ip2 = curve2.PointAt(ipar2);
                        GeoVector2D id2 = curve2.DirectionAt(ipar2);
                        list.AddRange(CheckTriangleIntersect(curve1, sp1, ip1, spar1, ipar1, sd1, id1,
                            curve2, sp2, ip2, spar2, ipar2, sd2, id2));
                        if (list.Count < 2)
                        {   // es gibt maximal 2 Schnittpunkte in dieser Methode, da die Kurve keinen Wendepunkt
                            // enthält
                            list.AddRange(CheckTriangleIntersect(curve1, sp1, ip1, spar1, ipar1, sd1, id1,
                                curve2, ip2, ep2, ipar2, epar2, id2, ed2));
                        }
                        if (list.Count < 2)
                        {
                            list.AddRange(CheckTriangleIntersect(curve1, ip1, ep1, ipar1, epar1, id1, ed1,
                                curve2, sp2, ip2, spar2, ipar2, sd2, id2));
                        }
                        if (list.Count < 2)
                        {
                            list.AddRange(CheckTriangleIntersect(curve1, ip1, ep1, ipar1, epar1, id1, ed1,
                                curve2, ip2, ep2, ipar2, epar2, id2, ed2));
                        }
                        return list.ToArray();
                    }
                }
            }
            else
            {   // kein Schnitt
                return new GeoPoint2DWithParameter[0];
            }
        }

        private static bool NewtonApproximation(ICurve2D curve1, double spar1, double epar1, ICurve2D curve2, double spar2, double epar2, ref double par1, ref double par2, ref GeoPoint2D ip)
        {   // Finde den Schnittpunkt mit Newton
            // der Fehler muss immer kleiner werden und der Parameterbereich der beiden Kurven darf nicht verlassen werden.
            // Dann ist die Approximation sicher
#if DEBUGCURVE
            DebuggerContainer dc = new DebuggerContainer();
            dc.Add(curve1, System.Drawing.Color.Red, 1);
            dc.Add(curve2, System.Drawing.Color.Green, 2);
            dc.Add(curve1.PointAt(spar1), System.Drawing.Color.Blue, 3);
            dc.Add(curve1.PointAt(epar1), System.Drawing.Color.Blue, 4);
            dc.Add(curve2.PointAt(spar2), System.Drawing.Color.DarkGreen, 5);
            dc.Add(curve2.PointAt(epar2), System.Drawing.Color.DarkGreen, 6);
            dc.Add(curve1.PointAt(par1), System.Drawing.Color.Black, 7);
            dc.Add(curve2.PointAt(par2), System.Drawing.Color.Black, 8);
            dc.Add(new Line2D(curve1.PointAt(spar1), curve1.PointAt(spar1) + curve1.DirectionAt(spar1)), System.Drawing.Color.Chocolate, 9);
            dc.Add(new Line2D(curve2.PointAt(spar2), curve2.PointAt(spar2) + curve2.DirectionAt(spar2)), System.Drawing.Color.Chocolate, 10);
            dc.Add(new Line2D(curve1.PointAt(epar1), curve1.PointAt(epar1) + curve1.DirectionAt(epar1)), System.Drawing.Color.Chocolate, 11);
            dc.Add(new Line2D(curve2.PointAt(epar2), curve2.PointAt(epar2) + curve2.DirectionAt(epar2)), System.Drawing.Color.Chocolate, 12);
            dc.Add(new Line2D(curve1.PointAt(par1), curve1.PointAt(par1) + curve1.DirectionAt(par1)), System.Drawing.Color.Cyan, 13);
            dc.Add(new Line2D(curve2.PointAt(par2), curve2.PointAt(par2) + curve2.DirectionAt(par2)), System.Drawing.Color.Cyan, 14);
#endif
            GeoPoint2D p1 = curve1.PointAt(par1);
            GeoPoint2D p2 = curve2.PointAt(par2);
            double error = p1 | p2; // Anfangsfehler
            while (error > Precision.eps)
            {
                GeoVector2D dir1 = curve1.DirectionAt(par1);
                GeoVector2D dir2 = curve2.DirectionAt(par2);
                // TODO: die Länge der Ableitung ist wichtig für alle Kurven überprüfen
                double pos1, pos2;
                Geometry.IntersectLLpar(p1, dir1, p2, dir2, out pos1, out pos2);
                if (double.IsNaN(pos1) || double.IsNaN(pos2)) return false;
                par1 += pos1;
                par2 += pos2;
                if (par1 < spar1 || par1 > epar1 || par2 < spar2 || par2 > epar2) return false; // aus dem Bereich gelaufen
                p1 = curve1.PointAt(par1);
                p2 = curve2.PointAt(par2);
                double e = p1 | p2; // Fehler
                if (e >= error) return false;
                error = e;
            }
            ip = new GeoPoint2D(p1, p2); // die Mitte
            return true;
        }
        //        private static GeoPoint2DWithParameter[] CheckTriangleIntersect(ICurve2D curve1, GeoPoint2D sp1, GeoPoint2D ep1, double spar1, double epar1, GeoVector2D sd1, GeoVector2D ed1,
        //            ICurve2D curve2, GeoPoint2D sp2, GeoPoint2D ep2, double spar2, double epar2, GeoVector2D sd2, GeoVector2D ed2)
        //        {
        //            // tested die beiden gegebenen Dreiecke auf Schnitt.
        //            // Die dreiecke hüllen jeweils ein Kurvenstück ein, d.h. wenn die Dreiecke sich schneiden 
        //            // oder eines im anderen liegt, dann kann es einen Schnittpunkt geben, sonst nicht.
        //            // wir arbeiten hier mit sicherer Bisektion
        //            if (Precision.IsEqual(sp1, sp2))
        //            {
        //                GeoPoint2DWithParameter res = new GeoPoint2DWithParameter();
        //                res.p.x = (sp1.x + sp2.x) / 2.0;
        //                res.p.y = (sp1.y + sp2.y) / 2.0;
        //                res.par1 = spar1;
        //                res.par2 = spar2;
        //                return new GeoPoint2DWithParameter[] { res };
        //            }
        //            if (Precision.IsEqual(sp1, ep2))
        //            {
        //                GeoPoint2DWithParameter res = new GeoPoint2DWithParameter();
        //                res.p.x = (sp1.x + ep2.x) / 2.0;
        //                res.p.y = (sp1.y + ep2.y) / 2.0;
        //                res.par1 = spar1;
        //                res.par2 = epar2;
        //                return new GeoPoint2DWithParameter[] { res };
        //            }
        //            if (Precision.IsEqual(ep1, ep2))
        //            {
        //                GeoPoint2DWithParameter res = new GeoPoint2DWithParameter();
        //                res.p.x = (ep1.x + ep2.x) / 2.0;
        //                res.p.y = (ep1.y + ep2.y) / 2.0;
        //                res.par1 = epar1;
        //                res.par2 = epar2;
        //                return new GeoPoint2DWithParameter[] { res };
        //            }
        //            if (Precision.IsEqual(ep1, sp2))
        //            {
        //                GeoPoint2DWithParameter res = new GeoPoint2DWithParameter();
        //                res.p.x = (ep1.x + sp2.x) / 2.0;
        //                res.p.y = (ep1.y + sp2.y) / 2.0;
        //                res.par1 = epar1;
        //                res.par2 = spar2;
        //                return new GeoPoint2DWithParameter[] { res };
        //            }
        //            bool intersects = false;
        //            intersects = Geometry.SegmentIntersection(sp1, ep1, sp2, ep2); // Schnitt der Grundlinien
        //#if DEBUG
        //            DebuggerContainer dc = new DebuggerContainer();
        //            dc.Add(new Line2D(sp1, ep1), System.Drawing.Color.Red, 1);
        //            dc.Add(new Line2D(sp2, ep2), System.Drawing.Color.Green, 2);
        //#endif
        //            if (!intersects)
        //            {   // Dreieckspunkt berechnen
        //                // bool notlinear1 = Geometry.IntersectLL(sp1, sd1, ep1, ed1, out ip1);
        //                bool notlinear1 = !Precision.SameDirection(sd1, ed1, false);
        //                GeoPoint2D ip1 = GeoPoint2D.Origin;
        //                if (notlinear1)
        //                {
        //                    if (Geometry.IntersectLL(sp1, sd1, ep1, ed1, out ip1))
        //                    {
        //                        // ungünstiger Fall: fast linear und der Schnittpunkt liegt weit weg
        //                        if ((ip1 | sp1) > (ep1 | sp1) || (ip1 | ep1) > (ep1 | sp1)) notlinear1 = false;
        //#if DEBUG
        //                        dc.Add(new Line2D(sp1, ip1), System.Drawing.Color.Blue, 3);
        //                        dc.Add(new Line2D(ep1, ip1), System.Drawing.Color.Blue, 4);
        //#endif
        //                    }
        //                    else notlinear1 = false;
        //                }
        //                bool notlinear2 = !Precision.SameDirection(sd2, ed2, false);
        //                // Geometry.IntersectLL(sp2, sd2, ep2, ed2, out ip2);
        //                GeoPoint2D ip2 = GeoPoint2D.Origin;
        //                if (notlinear2)
        //                {
        //                    if (Geometry.IntersectLL(sp2, sd2, ep2, ed2, out ip2))
        //                    {
        //                        if ((ip2 | sp2) > (ep2 | sp2) || (ip2 | ep2) > (ep2 | sp2)) notlinear1 = false;
        //#if DEBUG
        //                        dc.Add(new Line2D(sp2, ip2), System.Drawing.Color.Violet, 5);
        //                        dc.Add(new Line2D(ep2, ip2), System.Drawing.Color.Violet, 6);
        //#endif
        //                    }
        //                    else notlinear2 = false;
        //                }
        //                if (notlinear1 && notlinear2)
        //                {   // beides echte Dreiecke
        //                    intersects =
        //                        Geometry.SegmentIntersection(sp1, ep1, sp2, ip2) ||
        //                        Geometry.SegmentIntersection(sp1, ep1, ip2, ep2) ||
        //                        Geometry.SegmentIntersection(sp1, ip1, sp2, ip2) ||
        //                        Geometry.SegmentIntersection(sp1, ip1, ip2, ep2) ||
        //                        Geometry.SegmentIntersection(sp1, ip1, sp2, ep2) ||
        //                        Geometry.SegmentIntersection(ip1, ep1, sp2, ip2) ||
        //                        Geometry.SegmentIntersection(ip1, ep1, ip2, ep2) ||
        //                        Geometry.SegmentIntersection(ip1, ep1, sp2, ep2);
        //                    if (!intersects)
        //                    {   // es könnte sein, dass das eine dreieck ganz im anderen liegt
        //                        // zuerst sp2 testen, das ist so gut wie irgend ein Punkt von Dreieck 2
        //                        // hier ist es wichtig, dass die Richtungen in Richtung der Kurve sind und die reihenfolge der Punkte stimmt
        //                        bool l11 = Geometry.OnLeftSide(sp2, sp1, sd1); // links von einer Seite
        //                        bool l21 = Geometry.OnLeftSide(sp2, ep1, ed1); // links von der anderen Seite
        //                        bool l31 = Geometry.OnLeftSide(sp2, sp1, ep1 - sp1); // links von der Grundlinie
        //                        bool l12 = Geometry.OnLeftSide(sp1, sp2, sd2);
        //                        bool l22 = Geometry.OnLeftSide(sp1, ep2, ed2);
        //                        bool l32 = Geometry.OnLeftSide(sp1, sp2, ep2 - sp2);
        //                        intersects = ((l11 == l21) && (l11 != l31) || (l12 == l22) && (l12 != l32));
        //                        if (((l11 == l21) && (l11 != l31) && (l12 == l22) && (l12 != l32)))
        //                        {
        //                        }
        //                        // d.h. auf der selben Seite der beiden Seiten und af der anderen Seite der Grundlinien
        //                    }
        //                }
        //                else if (notlinear1)
        //                {   // 2. Dreieck ist nur eine Linie
        //                    intersects =
        //                        Geometry.SegmentIntersection(sp1, ip1, sp2, ep2) ||
        //                        Geometry.SegmentIntersection(ip1, ep1, sp2, ep2);
        //                    if (!intersects)
        //                    {
        //                        bool l11 = Geometry.OnLeftSide(sp2, sp1, sd1); // links von einer Seite
        //                        bool l21 = Geometry.OnLeftSide(sp2, ep1, ed1); // links von der anderen Seite
        //                        bool l31 = Geometry.OnLeftSide(sp2, sp1, ep1 - sp1); // links von der Grundlinie
        //                        intersects = ((l11 == l21) && (l11 != l31));
        //                        // d.h. auf der selben Seite der beiden Seiten und af der anderen Seite der Grundlinien
        //                    }
        //                }
        //                else if (notlinear2)
        //                {   // 1. Dreieck ist nur eine Linie
        //                    intersects =
        //                        Geometry.SegmentIntersection(sp1, ep1, sp2, ip2) ||
        //                        Geometry.SegmentIntersection(sp1, ep1, ip2, ep2);
        //                    if (!intersects)
        //                    {
        //                        bool l12 = Geometry.OnLeftSide(sp1, sp2, sd2);
        //                        bool l22 = Geometry.OnLeftSide(sp1, ep2, ed2);
        //                        bool l32 = Geometry.OnLeftSide(sp1, sp2, ep2 - sp2);
        //                        intersects = ((l12 == l22) && (l12 != l32));
        //                        // d.h. auf der selben Seite der beiden Seiten und af der anderen Seite der Grundlinien
        //                    }
        //                }
        //                // else: beides nur Linien, das ist schon oben abgecheckt
        //            }
        //            if (intersects)
        //            {   // hier muss man mittig aufteilen und die beiden entstehenden Dreiecke zum Schnitt bringen
        //                if (Precision.IsEqual(sp1, ep1) || (epar1 - spar1) < 1e-6)
        //                {   // 1. Dreieck nicht mehr aufteilen
        //                    if (Precision.IsEqual(sp2, ep2) || (epar2 - spar2) < 1e-6)
        //                    {   // 2. Dreieck nicht mehr aufteilen
        //                        GeoPoint2DWithParameter res = new GeoPoint2DWithParameter();
        //                        res.p.x = (sp1.x + ep1.x + sp2.x + ep2.x) / 4.0;
        //                        res.p.y = (sp1.y + ep1.y + sp2.y + ep2.y) / 4.0;
        //                        res.par1 = (spar1 + epar1) / 2.0;
        //                        res.par2 = (spar2 + epar2) / 2.0;
        //                        return new GeoPoint2DWithParameter[] { res };
        //                    }
        //                    else
        //                    {   // nur 2. Dreieck aufteilen
        //                        List<GeoPoint2DWithParameter> list = new List<GeoPoint2DWithParameter>();
        //                        double ipar2 = (spar2 + epar2) / 2.0;
        //                        GeoPoint2D ip2 = curve2.PointAt(ipar2);
        //                        GeoVector2D id2 = curve2.DirectionAt(ipar2);
        //                        list.AddRange(CheckTriangleIntersect(curve1, sp1, ep1, spar1, epar1, sd1, ed1,
        //                            curve2, sp2, ip2, spar2, ipar2, sd2, id2));
        //                        if (list.Count < 2)
        //                        {
        //                            list.AddRange(CheckTriangleIntersect(curve1, sp1, ep1, spar1, epar1, sd1, ed1,
        //                                curve2, ip2, ep2, ipar2, epar2, id2, ed2));
        //                        }
        //                        return list.ToArray();
        //                    }
        //                }
        //                else
        //                {
        //                    double ipar1 = (spar1 + epar1) / 2.0;
        //                    GeoPoint2D ip1 = curve1.PointAt(ipar1);
        //                    GeoVector2D id1 = curve1.DirectionAt(ipar1);
        //                    if (Precision.IsEqual(sp2, ep2) || (epar2 - spar2) < 1e-6)
        //                    {   // 2. Dreieck nicht mehr aufteilen
        //                        List<GeoPoint2DWithParameter> list = new List<GeoPoint2DWithParameter>();
        //                        list.AddRange(CheckTriangleIntersect(curve1, sp1, ip1, spar1, ipar1, sd1, id1,
        //                            curve2, sp2, ep2, spar2, epar2, sd2, ed2));
        //                        if (list.Count < 2)
        //                        {
        //                            list.AddRange(CheckTriangleIntersect(curve1, ip1, ep1, ipar1, epar1, id1, ed1,
        //                                curve2, sp2, ep2, spar2, epar2, sd2, ed2));
        //                        }
        //                        return list.ToArray();
        //                    }
        //                    else
        //                    {   // beide aufteilen
        //                        List<GeoPoint2DWithParameter> list = new List<GeoPoint2DWithParameter>();
        //                        double ipar2 = (spar2 + epar2) / 2.0;
        //                        GeoPoint2D ip2 = curve2.PointAt(ipar2);
        //                        GeoVector2D id2 = curve2.DirectionAt(ipar2);
        //                        list.AddRange(CheckTriangleIntersect(curve1, sp1, ip1, spar1, ipar1, sd1, id1,
        //                            curve2, sp2, ip2, spar2, ipar2, sd2, id2));
        //                        if (list.Count < 2)
        //                        {   // es gibt maximal 2 Schnittpunkte in dieser Methode, da die Kurve keinen Wendepunkt
        //                            // enthält
        //                            list.AddRange(CheckTriangleIntersect(curve1, sp1, ip1, spar1, ipar1, sd1, id1,
        //                                curve2, ip2, ep2, ipar2, epar2, id2, ed2));
        //                        }
        //                        if (list.Count < 2)
        //                        {
        //                            list.AddRange(CheckTriangleIntersect(curve1, ip1, ep1, ipar1, epar1, id1, ed1,
        //                                curve2, sp2, ip2, spar2, ipar2, sd2, id2));
        //                        }
        //                        if (list.Count < 2)
        //                        {
        //                            list.AddRange(CheckTriangleIntersect(curve1, ip1, ep1, ipar1, epar1, id1, ed1,
        //                                curve2, ip2, ep2, ipar2, epar2, id2, ed2));
        //                        }
        //                        return list.ToArray();
        //                    }
        //                }
        //            }
        //            else
        //            {   // kein Schnitt
        //                return new GeoPoint2DWithParameter[0];
        //            }
        //        }
        /// <inheritdoc/>
        public virtual GeoPoint2DWithParameter[] Intersect(ICurve2D IntersectWith)
        {
            ICurve2D[] sc = null;
            if (IntersectWith is Path2D pth2d) sc = pth2d.SubCurves;
            else if (IntersectWith is Polyline2D pl2d) sc = pl2d.GetSubCurves();
            if (sc != null)
            {
                List<GeoPoint2DWithParameter> res = new List<GeoPoint2DWithParameter>();
                for (int i = 0; i < sc.Length; i++)
                {
                    GeoPoint2DWithParameter[] p2ds = Intersect(sc[i]);
                    List<GeoPoint2DWithParameter> validIntersectionPoints = new List<GeoPoint2DWithParameter>();
                    for (int j = 0; j < p2ds.Length; j++)
                    {
                        if (p2ds[j].par2 < -1e-6 || p2ds[j].par2 > 1 + 1e-6) continue;
                        // this only allows inner intersections for IntersectWith. If we need outer intersection
                        // they are only allowed for the first segment, par2<0 or for the last segment, par2>1
                        // in that case, the parameter calculation is diffidult
                        p2ds[j].par2 = IntersectWith.PositionOf(p2ds[j].p);
                        validIntersectionPoints.Add(p2ds[j]);
                    }
                    res.AddRange(validIntersectionPoints);
                }
                return res.ToArray();
            }
            else if (IntersectWith is GeneralCurve2D)
            {
                return Intersect(this, IntersectWith as GeneralCurve2D);
            }
            else
            {   // das soll eliminiert werden, indem alles von TriangulatedCurve2D abgeleitet wird.
                //return Intersect(this, new TempTriangulatedCurve2D(IntersectWith));
                throw new ApplicationException("must be a GeneralCurve2D");
            }
        }
        internal static GeoPoint2DWithParameter[] Intersect(GeneralCurve2D curve1, GeneralCurve2D curve2)
        {
            List<GeoPoint2DWithParameter> res = new List<GeoPoint2DWithParameter>();
            GeoPoint2D[] pts1, pts2;
            GeoVector2D[] dirs1, dirs2;
            double[] par1, par2;
            if (curve1.interpol == null) curve1.MakeTriangulation();
            pts1 = curve1.interpol;
            par1 = curve1.interparam;
            dirs1 = curve1.interdir;
            if (curve2.interpol == null) curve2.MakeTriangulation();
            pts2 = curve2.interpol;
            par2 = curve2.interparam;
            dirs2 = curve2.interdir;
#if DEBUG
            DebuggerContainer dc = new DebuggerContainer();
            // dc.Add(curve1);
            for (int i = 0; i < 100; ++i)
            {
                Line2D l2d = new Line2D(curve1.PointAt(i / 100.0), curve1.PointAt((i + 1) / 100.0));
                dc.Add(l2d, System.Drawing.Color.Green, i);
            }
            for (int i = 0; i < 100; ++i)
            {
                Line2D l2d = new Line2D(curve2.PointAt(i / 100.0), curve2.PointAt((i + 1) / 100.0));
                dc.Add(l2d, System.Drawing.Color.HotPink, i);
            }
            // dc.Add(curve2);
            for (int i = 0; i < pts1.Length - 1; ++i)
            {
                Line2D l2d = new Line2D(pts1[i], pts1[i + 1]);
                dc.Add(l2d, System.Drawing.Color.Red, i);
            }
            for (int i = 0; i < pts2.Length - 1; ++i)
            {
                Line2D l2d = new Line2D(pts2[i], pts2[i + 1]);
                dc.Add(l2d, System.Drawing.Color.Blue, i);
            }
#endif
            // segment pairs which produced a crossing; the search for touching points skips them
            HashSet<(int, int)> crossingPairs = new HashSet<(int, int)>();
            for (int i = 0; i < pts1.Length - 1; ++i)
            {
                for (int j = 0; j < pts2.Length - 1; ++j)
                {
                    GeoPoint2DWithParameter[] gpwp = CheckTriangleIntersect(curve1, pts1[i], pts1[i + 1], par1[i], par1[i + 1], dirs1[i], dirs1[i + 1],
                        curve2, pts2[j], pts2[j + 1], par2[j], par2[j + 1], dirs2[j], dirs2[j + 1]);
                    for (int k = 0; k < gpwp.Length; ++k)
                    {
                        if (curve1.IsValidParameter(gpwp[k].par1) && curve2.IsValidParameter(gpwp[k].par2))
                        {
                            res.Add(gpwp[k]);
                            crossingPairs.Add((i, j));
                        }
                    }
                }
            }
            // ggf noch nachbessern wie in GeneralCurve2D
            if (res.Count == 0)
            {
                if (Precision.IsNull(curve2.Distance(curve1.StartPoint))) res.Add(new GeoPoint2DWithParameter(curve1.StartPoint, 0.0, curve2.PositionOf(curve1.StartPoint)));
                if (Precision.IsNull(curve2.Distance(curve1.EndPoint))) res.Add(new GeoPoint2DWithParameter(curve1.EndPoint, 1.0, curve2.PositionOf(curve1.EndPoint)));
                if (Precision.IsNull(curve1.Distance(curve2.StartPoint))) res.Add(new GeoPoint2DWithParameter(curve2.StartPoint, curve1.PositionOf(curve2.StartPoint), 0.0));
                if (Precision.IsNull(curve1.Distance(curve2.EndPoint))) res.Add(new GeoPoint2DWithParameter(curve2.EndPoint, curve1.PositionOf(curve2.EndPoint), 1.0));
            }
            MergeMultipleContacts(curve1, curve2, Precision.eps, res);
            AddTouchingPoints(curve1, curve2, crossingPairs, Precision.eps, res);

            return res.ToArray();
        }

        /// <summary>
        /// Adds the points where <paramref name="curve1"/> and <paramref name="curve2"/> touch each other, i.e. come
        /// closer than <paramref name="tolerance"/> without crossing.
        /// <para>
        /// The triangle intersection in <see cref="CheckTriangleIntersect"/> only finds crossings: it relies on the
        /// two chords intersecting once the triangles are small enough. At a tangential contact the curves stay on
        /// the same side of each other, so the chords never intersect and the subdivision ends without a result -
        /// also when a short curve ends on the other one and lies completely inside one of its hull triangles.
        /// Here the closest approach of each pair of segments whose hulls come close enough is computed instead,
        /// which is the same for a crossing and for a contact. Pairs which already produced a crossing are skipped.
        /// </para>
        /// </summary>
        private static void AddTouchingPoints(GeneralCurve2D curve1, GeneralCurve2D curve2, HashSet<(int, int)> crossingPairs, double tolerance, List<GeoPoint2DWithParameter> res)
        {
            BoundingRect[] hulls1 = curve1.SegmentHulls(tolerance);
            BoundingRect[] hulls2 = curve2.SegmentHulls(tolerance);
            double[] excess1 = curve1.SegmentHullExcess();
            double[] excess2 = curve2.SegmentHullExcess();
            for (int i = 0; i < hulls1.Length; ++i)
            {
                for (int j = 0; j < hulls2.Length; ++j)
                {
                    if (crossingPairs.Contains((i, j))) continue;
                    if (BoundingRect.Disjoint(hulls1[i], hulls2[j])) continue;
                    // The bounding rectangle of a slanted segment (e.g. the test line of Border.GetPosition) covers much more
                    // than the segment. The hull triangles themselves are a much tighter bound, and the closest approach below
                    // is expensive: skip the pairs whose triangles are further apart than the tolerance plus the distances by
                    // which the two curves may leave their triangles
                    if (excess1[i] < double.MaxValue && excess2[j] < double.MaxValue && HullTrianglesApart(curve1, i, curve2, j, 2 * tolerance + excess1[i] + excess2[j])) continue;
                    double ua = curve1.interparam[i], ub = curve1.interparam[i + 1];
                    double va = curve2.interparam[j], vb = curve2.interparam[j + 1];
                    double u = ClosestApproach(curve1, ua, ub, curve2, va, vb, out double v, out double dist);
                    if (dist > tolerance) continue;
                    if (!curve1.IsValidParameter(u) || !curve2.IsValidParameter(v)) continue;
                    // when both ends of the segment are close to the other curve, the curves overlap here: that is
                    // not a contact point, and the triangle intersection is responsible for this case
                    if (u > ua && u < ub && DistanceToSegment(curve1.PointAt(ua), curve2, va, vb, out _) <= tolerance
                        && DistanceToSegment(curve1.PointAt(ub), curve2, va, vb, out _) <= tolerance) continue;
                    // the same contact is typically found by neighbouring segment pairs, or it is a crossing which
                    // has already been found: it is the same, when the curve stays close to the other curve in between
                    bool known = false;
                    for (int k = 0; k < res.Count; ++k)
                    {
                        if (IsSameContact(curve1, u, res[k].par1, curve2, tolerance))
                        {
                            known = true;
                            break;
                        }
                    }
                    if (!known) res.Add(new GeoPoint2DWithParameter(new GeoPoint2D(curve1.PointAt(u), curve2.PointAt(v)), u, v));
                }
            }
        }

        private Tuple<GeoPoint2D[], double[]> segmentHullExcess; // see SegmentHullExcess, valid for the triangulation in Item1
        /// <summary>
        /// The cubic spline whose points are the points of this curve at the same parameters, null if there is none.
        /// For such a curve <see cref="SegmentHullExcess"/> is a strict bound.
        /// </summary>
        internal virtual BSpline2D CubicSplineOfThisCurve => null;
        /// <summary>
        /// For each segment of the triangulation: an upper bound of the distance by which the curve leaves the hull triangle
        /// of that segment, double.MaxValue if nothing is known. The triangle of the two tangents encloses a piece of a curve
        /// which has no inflection, but that is not guaranteed: an inflection may have been missed, an almost straight
        /// piece is deliberately not split at its inflections, and an end point which has been set (see
        /// <see cref="StartPoint"/>) moves a corner of the triangle away from the curve.
        /// <para>
        /// For a curve which is a cubic spline (<see cref="CubicSplineOfThisCurve"/>, e.g. a <see cref="ProjectedCurve"/>)
        /// the bound is strict: between two knots the spline is a cubic polynomial, which lies in the convex hull of its
        /// four Bezier points, and these follow from the points and the derivatives at the ends of the piece. The bound
        /// is the greatest distance of these Bezier points from the triangle. For the other curves the segment is checked
        /// at its ends and at three points in between, which yields 0 or "unknown".
        /// </para>
        /// Calculated once for a triangulation.
        /// </summary>
        private double[] SegmentHullExcess()
        {
            if (interpol == null) MakeTriangulation();
            Tuple<GeoPoint2D[], double[]> known = segmentHullExcess;
            if (known != null && known.Item1 == interpol) return known.Item2;
            GeoPoint2D[] nodes = interpol;
            double[] res = new double[nodes.Length - 1];
            BSpline2D spline = CubicSplineOfThisCurve;
            if (spline != null)
            {
                spline.GetTriangulationPoints(out _, out double[] knotPositions); // ascending positions of the knots
                int k = 0;
                for (int i = 0; i < res.Length; ++i)
                {
                    double ua = interparam[i], ub = interparam[i + 1];
                    double minPiece = (ub - ua) * 1e-9;
                    while (k < knotPositions.Length && knotPositions[k] <= ua + minPiece) ++k;
                    double excess = 0.0, s = ua;
                    while (excess < double.MaxValue && s < ub)
                    {
                        double t = ub;
                        if (k < knotPositions.Length && knotPositions[k] < ub - minPiece) t = knotPositions[k++];
                        excess = Math.Max(excess, CubicPieceExcess(spline, s, t, nodes[i], nodes[i + 1], tringulation[i]));
                        s = t;
                    }
                    res[i] = excess;
                }
            }
            else
            {
                bool[] nodeMatches = new bool[nodes.Length];
                for (int i = 0; i < nodes.Length; ++i)
                {
                    double chord = i > 0 ? nodes[i] | nodes[i - 1] : nodes.Length > 1 ? nodes[1] | nodes[0] : 0.0;
                    nodeMatches[i] = (PointAt(interparam[i]) | nodes[i]) <= 1e-6 * chord + Precision.eps;
                }
                for (int i = 0; i < res.Length; ++i)
                {
                    bool inside = nodeMatches[i] && nodeMatches[i + 1];
                    for (int k = 1; k < 4 && inside; ++k)
                    {
                        GeoPoint2D p = PointAt(interparam[i] + (interparam[i + 1] - interparam[i]) * k / 4.0);
                        inside = InHullTriangle(p, nodes[i], nodes[i + 1], tringulation[i], 1e-7 * (nodes[i] | nodes[i + 1]) + 1e-12);
                    }
                    res[i] = inside ? 0.0 : double.MaxValue;
                }
            }
            segmentHullExcess = new Tuple<GeoPoint2D[], double[]>(nodes, res);
            return res;
        }
        /// <summary>
        /// The greatest distance of the four Bezier points of the piece from <paramref name="s"/> to <paramref name="t"/> of
        /// the cubic <paramref name="spline"/> from the triangle; the piece must not contain a knot. double.MaxValue, if
        /// the Bezier points do not reproduce the middle of the piece, i.e. the piece is not a single cubic polynomial
        /// (e.g. the derivative jumps at a multiple knot).
        /// </summary>
        private static double CubicPieceExcess(BSpline2D spline, double s, double t, GeoPoint2D t0, GeoPoint2D t1, GeoPoint2D t2)
        {
            GeoPoint2D b0 = spline.PointAt(s), b3 = spline.PointAt(t);
            double third = (t - s) / 3.0;
            GeoPoint2D b1 = b0 + third * spline.DirectionAt(s); // the derivative by the position, not normalized
            GeoPoint2D b2 = b3 - third * spline.DirectionAt(t);
            GeoPoint2D middle = new GeoPoint2D((b0.x + 3 * b1.x + 3 * b2.x + b3.x) / 8.0, (b0.y + 3 * b1.y + 3 * b2.y + b3.y) / 8.0);
            double size = (b0 | b1) + (b1 | b2) + (b2 | b3);
            if (!((middle | spline.PointAt((s + t) / 2.0)) <= 1e-8 * size + 1e-13)) return double.MaxValue;
            return Math.Max(Math.Max(DistanceToTriangle(b0, t0, t1, t2), DistanceToTriangle(b1, t0, t1, t2)),
                Math.Max(DistanceToTriangle(b2, t0, t1, t2), DistanceToTriangle(b3, t0, t1, t2)));
        }
        /// <summary>The distance of <paramref name="p"/> from the triangle, 0 inside. The triangle may be degenerated to a line.</summary>
        private static double DistanceToTriangle(GeoPoint2D p, GeoPoint2D t0, GeoPoint2D t1, GeoPoint2D t2)
        {
            double c0 = (t1.x - t0.x) * (p.y - t0.y) - (t1.y - t0.y) * (p.x - t0.x);
            double c1 = (t2.x - t1.x) * (p.y - t1.y) - (t2.y - t1.y) * (p.x - t1.x);
            double c2 = (t0.x - t2.x) * (p.y - t2.y) - (t0.y - t2.y) * (p.x - t2.x);
            if ((c0 >= 0 && c1 >= 0 && c2 >= 0 && c0 + c1 + c2 > 0) || (c0 <= 0 && c1 <= 0 && c2 <= 0 && c0 + c1 + c2 < 0)) return 0.0;
            return Math.Min(DistanceToSide(p, t0, t1), Math.Min(DistanceToSide(p, t1, t2), DistanceToSide(p, t2, t0)));
        }
        private static double DistanceToSide(GeoPoint2D p, GeoPoint2D e0, GeoPoint2D e1)
        {
            double dx = e1.x - e0.x, dy = e1.y - e0.y;
            double dd = dx * dx + dy * dy;
            double pos = dd > 0.0 ? Math.Max(0.0, Math.Min(1.0, ((p.x - e0.x) * dx + (p.y - e0.y) * dy) / dd)) : 0.0;
            double ex = e0.x + pos * dx - p.x, ey = e0.y + pos * dy - p.y;
            return Math.Sqrt(ex * ex + ey * ey);
        }
        /// <summary>
        /// Whether <paramref name="p"/> lies in the triangle (which may be degenerated to a line), within <paramref name="eps"/>:
        /// its projections onto the directions and onto the normals of the three sides lie within those of the triangle.
        /// </summary>
        private static bool InHullTriangle(GeoPoint2D p, GeoPoint2D t0, GeoPoint2D t1, GeoPoint2D t2, double eps)
        {
            return InSlab(p, t0, t1, t2, eps) && InSlab(p, t1, t2, t0, eps) && InSlab(p, t2, t0, t1, eps);
        }
        private static bool InSlab(GeoPoint2D p, GeoPoint2D e0, GeoPoint2D e1, GeoPoint2D opposite, double eps)
        {
            double dx = e1.x - e0.x, dy = e1.y - e0.y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (!(len > 1e-100)) return true; // a degenerate side restricts nothing
            dx /= len; dy /= len;
            // along the side: all three corners count, across the side: the side itself (0) and the opposite corner
            double along = dx * (p.x - e0.x) + dy * (p.y - e0.y), alongOpposite = dx * (opposite.x - e0.x) + dy * (opposite.y - e0.y);
            if (along < Math.Min(0.0, alongOpposite) - eps || along > Math.Max(len, alongOpposite) + eps) return false;
            double across = dx * (p.y - e0.y) - dy * (p.x - e0.x), acrossOpposite = dx * (opposite.y - e0.y) - dy * (opposite.x - e0.x);
            return across >= Math.Min(0.0, acrossOpposite) - eps && across <= Math.Max(0.0, acrossOpposite) + eps;
        }
        /// <summary>
        /// True, if the hull triangle of segment <paramref name="i"/> of <paramref name="curve1"/> and the hull triangle of
        /// segment <paramref name="j"/> of <paramref name="curve2"/> are separated by more than <paramref name="gap"/>.
        /// Separating axis test with the normals of the six edges: the gap along such an axis is never greater than the
        /// true distance of the triangles, so a "true" is safe, while two triangles which are apart may still yield "false".
        /// </summary>
        private static bool HullTrianglesApart(GeneralCurve2D curve1, int i, GeneralCurve2D curve2, int j, double gap)
        {
            GeoPoint2D a0 = curve1.interpol[i], a1 = curve1.interpol[i + 1], a2 = curve1.tringulation[i];
            GeoPoint2D b0 = curve2.interpol[j], b1 = curve2.interpol[j + 1], b2 = curve2.tringulation[j];
            return SeparatedAlongNormal(a0, a1, a0, a1, a2, b0, b1, b2, gap) || SeparatedAlongNormal(a1, a2, a0, a1, a2, b0, b1, b2, gap)
                || SeparatedAlongNormal(a2, a0, a0, a1, a2, b0, b1, b2, gap) || SeparatedAlongNormal(b0, b1, a0, a1, a2, b0, b1, b2, gap)
                || SeparatedAlongNormal(b1, b2, a0, a1, a2, b0, b1, b2, gap) || SeparatedAlongNormal(b2, b0, a0, a1, a2, b0, b1, b2, gap);
        }
        /// <summary>
        /// True, if the projections of the triangles a and b onto the normal of the edge from <paramref name="e0"/> to
        /// <paramref name="e1"/> are separated by more than <paramref name="gap"/>.
        /// </summary>
        private static bool SeparatedAlongNormal(GeoPoint2D e0, GeoPoint2D e1, GeoPoint2D a0, GeoPoint2D a1, GeoPoint2D a2,
            GeoPoint2D b0, GeoPoint2D b1, GeoPoint2D b2, double gap)
        {
            double nx = e0.y - e1.y, ny = e1.x - e0.x;
            double len = Math.Sqrt(nx * nx + ny * ny);
            if (!(len > 1e-100)) return false; // a degenerate edge has no normal
            double pa0 = nx * a0.x + ny * a0.y, pa1 = nx * a1.x + ny * a1.y, pa2 = nx * a2.x + ny * a2.y;
            double pb0 = nx * b0.x + ny * b0.y, pb1 = nx * b1.x + ny * b1.y, pb2 = nx * b2.x + ny * b2.y;
            double mina = Math.Min(pa0, Math.Min(pa1, pa2)), maxa = Math.Max(pa0, Math.Max(pa1, pa2));
            double minb = Math.Min(pb0, Math.Min(pb1, pb2)), maxb = Math.Max(pb0, Math.Max(pb1, pb2));
            return Math.Max(minb - maxa, mina - maxb) > gap * len;
        }

        /// <summary>
        /// At a tangential contact the subdivision in <see cref="CheckTriangleIntersect"/> does not converge to a
        /// single point: the triangles keep overlapping until they are too small to be divided, and then each
        /// remaining pair reports the middle of its triangles. So one contact comes as several close points with
        /// a poor position. Such groups of points are replaced by the single point of closest approach.
        /// </summary>
        private static void MergeMultipleContacts(GeneralCurve2D curve1, GeneralCurve2D curve2, double tolerance, List<GeoPoint2DWithParameter> res)
        {
            if (res.Count < 2) return;
            res.Sort((a, b) => a.par1.CompareTo(b.par1));
            List<GeoPoint2DWithParameter> merged = new List<GeoPoint2DWithParameter>(res.Count);
            int start = 0;
            while (start < res.Count)
            {
                int end = start + 1;
                while (end < res.Count && IsSameContact(curve1, res[end - 1].par1, res[end].par1, curve2, tolerance)) ++end;
                if (end - start == 1) merged.Add(res[start]);
                else
                {
                    double umin = res[start].par1, umax = res[end - 1].par1;
                    double vmin = double.MaxValue, vmax = double.MinValue;
                    for (int k = start; k < end; ++k)
                    {
                        vmin = Math.Min(vmin, res[k].par2);
                        vmax = Math.Max(vmax, res[k].par2);
                    }
                    // the points are only approximations, so search a little beyond them, but not beyond the curves
                    double du = Math.Max(umax - umin, 1e-6), dv = Math.Max(vmax - vmin, 1e-6);
                    double u = ClosestApproach(curve1, Math.Max(0.0, umin - du), Math.Min(1.0, umax + du),
                        curve2, Math.Max(0.0, vmin - dv), Math.Min(1.0, vmax + dv), out double v, out double dist);
                    if (dist <= tolerance) merged.Add(new GeoPoint2DWithParameter(new GeoPoint2D(curve1.PointAt(u), curve2.PointAt(v)), u, v));
                    else merged.Add(res[start]); // should not happen, keep one of the original points
                }
                start = end;
            }
            res.Clear();
            res.AddRange(merged);
        }

        /// <summary>
        /// The bounding rectangles of the hull triangles of the segments of the triangulation, inflated by
        /// <paramref name="inflate"/>.
        /// </summary>
        private BoundingRect[] SegmentHulls(double inflate)
        {
            if (interpol == null) MakeTriangulation();
            BoundingRect[] res = new BoundingRect[interpol.Length - 1];
            for (int i = 0; i < res.Length; ++i)
            {
                res[i] = new BoundingRect(interpol[i], interpol[i + 1], tringulation[i]);
                res[i].Inflate(inflate);
            }
            return res;
        }

        /// <summary>
        /// Two points at <paramref name="u1"/> and <paramref name="u2"/> on <paramref name="curve1"/> belong to the
        /// same contact with <paramref name="curve2"/>, when the curve is still close to it halfway in between.
        /// </summary>
        private static bool IsSameContact(GeneralCurve2D curve1, double u1, double u2, GeneralCurve2D curve2, double tolerance)
        {
            if (Math.Abs(u1 - u2) < 1e-10) return true;
            return curve2.MinDistance(curve1.PointAt((u1 + u2) / 2.0)) <= tolerance;
        }

        /// <summary>
        /// Finds the parameter on [<paramref name="ua"/>, <paramref name="ub"/>] of <paramref name="curve1"/>, where
        /// it comes closest to the part [<paramref name="va"/>, <paramref name="vb"/>] of <paramref name="curve2"/>.
        /// The segments of the triangulation have no inflection point, so the distance is assumed to have a single
        /// minimum there. Golden section search is used, because it needs neither the second derivative nor
        /// correctly scaled first derivatives, and because the minimum of a tangential contact is too flat for
        /// a method based on the derivative of the distance.
        /// </summary>
        private static double ClosestApproach(ICurve2D curve1, double ua, double ub, ICurve2D curve2, double va, double vb, out double v, out double dist)
        {
            const double invPhi = 0.6180339887498949;
            double a = ua, b = ub;
            double c = b - invPhi * (b - a);
            double d = a + invPhi * (b - a);
            double fc = DistanceToSegment(curve1.PointAt(c), curve2, va, vb, out double vc);
            double fd = DistanceToSegment(curve1.PointAt(d), curve2, va, vb, out double vd);
            while (b - a > 1e-14 * Math.Max(1.0, Math.Abs(a)))
            {
                if (fc <= fd)
                {
                    b = d; d = c; fd = fc;
                    c = b - invPhi * (b - a);
                    fc = DistanceToSegment(curve1.PointAt(c), curve2, va, vb, out vc);
                }
                else
                {
                    a = c; c = d; fc = fd;
                    d = a + invPhi * (b - a);
                    fd = DistanceToSegment(curve1.PointAt(d), curve2, va, vb, out vd);
                }
            }
            double u = (a + b) / 2.0;
            dist = DistanceToSegment(curve1.PointAt(u), curve2, va, vb, out v);
            // the minimum may be at an end of the interval, which golden section only approaches
            double distA = DistanceToSegment(curve1.PointAt(ua), curve2, va, vb, out double vA);
            if (distA < dist)
            {
                u = ua; v = vA; dist = distA;
            }
            double distB = DistanceToSegment(curve1.PointAt(ub), curve2, va, vb, out double vB);
            if (distB < dist)
            {
                u = ub; v = vB; dist = distB;
            }
            return u;
        }

        /// <summary>
        /// The distance of <paramref name="p"/> to the part [<paramref name="va"/>, <paramref name="vb"/>] of
        /// <paramref name="curve"/>, which must not contain an inflection point. The foot point is the root of
        /// (p - curve(v)) * curve'(v), which does not depend on the length of the derivative. It is found by the
        /// Illinois variant of regula falsi; without a sign change the closest point is one of the two ends.
        /// </summary>
        private static double DistanceToSegment(GeoPoint2D p, ICurve2D curve, double va, double vb, out double v)
        {
            double ga = (p - curve.PointAt(va)) * curve.DirectionAt(va);
            double gb = (p - curve.PointAt(vb)) * curve.DirectionAt(vb);
            if (ga <= 0.0 || gb >= 0.0)
            {   // no foot point inside: the closest point is one of the ends
                double da = p | curve.PointAt(va);
                double db = p | curve.PointAt(vb);
                v = da <= db ? va : vb;
                return Math.Min(da, db);
            }
            double a = va, b = vb;
            int side = 0;
            v = (a + b) / 2.0;
            for (int i = 0; i < 100; ++i)
            {
                v = (a * gb - b * ga) / (gb - ga);
                if (b - a < 1e-15 * Math.Max(1.0, Math.Abs(a))) break;
                double gv = (p - curve.PointAt(v)) * curve.DirectionAt(v);
                if (gv == 0.0) break;
                if (gv > 0.0)
                {
                    a = v; ga = gv;
                    if (side == 1) gb /= 2.0;
                    side = 1;
                }
                else
                {
                    b = v; gb = gv;
                    if (side == -1) ga /= 2.0;
                    side = -1;
                }
            }
            return p | curve.PointAt(v);
        }

        /// <inheritdoc/>
        public virtual GeoPoint2DWithParameter[] Intersect(GeoPoint2D StartPoint, GeoPoint2D EndPoint)
        {
            return Intersect(new Line2D(StartPoint, EndPoint));
        }

        /// <inheritdoc/>
        public virtual GeoPoint2D[] PerpendicularFoot(GeoPoint2D fromHere)
        {
            List<GeoPoint2D> res = new List<GeoPoint2D>();
            if (interpol == null) MakeTriangulation();
            for (int i = 0; i < interpol.Length - 1; ++i)
            {
                GeoVector2D snorm = interdir[i].ToRight();
                GeoVector2D enorm = interdir[i + 1].ToRight();
                bool l1 = Geometry.OnLeftSide(fromHere, interpol[i], snorm);
                bool l2 = Geometry.OnLeftSide(fromHere, interpol[i + 1], enorm);
                // tho point "fromHere" must be on different sides of the normals at the two endpoints of this segment
                // it means the normal on the curve wipes over the point "fromHere" when it moves along this segment
                if (l1 != l2)
                {
                    double par;
                    if (FindPerpendicularFoot(fromHere, interparam[i], interparam[i + 1], interpol[i], interpol[i + 1], snorm, enorm, out par))
                    {
                        res.Add(PointAt(par));
                    }
                }
            }
            return res.ToArray();
        }

        private bool FindPerpendicularFoot(GeoPoint2D fromHere, double spar, double epar, GeoPoint2D sp, GeoPoint2D ep, GeoVector2D snorm, GeoVector2D enorm, out double par)
        {
            double pos = Geometry.LinePar(sp, ep, Geometry.DropPL(fromHere, sp, ep));
            if (-1e-6 <= pos && pos <= 1.0 + 1e-6)
            {   // here we are close enough to try with newton
                par = (spar + epar) / 2.0;
                int iterations = 20;
                // A NaN first derivative makes functionTolerance NaN, every comparison in the Newton
                // iteration false, and the iteration runs its full count to return garbage. The slower
                // but robust NewtonPerpendicular below handles those curves.
                if (TryPointDeriv2At(par, out GeoPoint2D point, out GeoVector2D deriv1, out GeoVector2D deriv2) && deriv1.IsValid)
                {
                    double stepTolerance = (epar - spar) * 1e-8;
                    double functionTolerance = (point | fromHere) * deriv1.Length * 1e-18;
                    par = Geometry.SimpleNewtonApproximation(delegate (double w, out double x, out double dx)
                    {
                        TryPointDeriv2At(w, out point, out deriv1, out deriv2);
                        x = (fromHere - point) * deriv1;
                        dx = (fromHere - point) * deriv2 - deriv1 * deriv1;

                    }, ref iterations, spar - stepTolerance, epar + stepTolerance, functionTolerance, stepTolerance);
                    if (par != double.MaxValue && Math.Abs((PointAt(par) - fromHere) * DirectionAt(par)) < Precision.eps) return true;
                }
                par = (spar + epar) / 2.0;
                if (NewtonPerpendicular(fromHere, ref par) && !double.IsNaN(par) && par != double.MaxValue)
                {
                    return true;
                }
            }
            double mpar = (spar + epar) / 2.0;
            par = mpar;
            bool l1 = Geometry.OnLeftSide(fromHere, sp, snorm);
            bool l2 = Geometry.OnLeftSide(fromHere, ep, enorm);
            GeoPoint2D mp = PointAt(mpar);
            GeoVector2D mnorm = DirectionAt(mpar).ToRight();
            bool lm = Geometry.OnLeftSide(fromHere, mp, mnorm);
            if (Math.Abs(Geometry.DistPL(fromHere, mp, mnorm)) < Precision.eps || (epar - spar) < 1e-6)
            {   // Abbruchbedingung mit Abstand von der Normalen ist bei starker Krümmung natürlich schwer zu erreichen
                // deshalb zusätzlich die Parametergrenze
                return true;
            }
            // die Normalen in den beiden Punkten müssen den Punkt auf verschiedenen Seiten haben, dann kann es einen Lotfußpunkt geben
            // geometrisch bedeutet das, dass die Normale auf der Kurve den Punkt überstreicht
            if (l1 != lm)
            {
                if (FindPerpendicularFoot(fromHere, spar, mpar, sp, mp, snorm, mnorm, out par))
                {
                    return true;
                }
            }
            else if (lm != l2)
            {
                if (FindPerpendicularFoot(fromHere, mpar, epar, mp, ep, mnorm, enorm, out par))
                {
                    return true;
                }
            }
            else
            {
                if ((fromHere | sp) < Precision.eps)
                {
                    par = spar; // was 0.0, but I am pretty sure it should be spar
                    return true;
                }
                if ((fromHere | ep) < Precision.eps)
                {
                    par = epar; // was 0.0, but I am pretty sure it should be epar
                    return true;
                }
            }
            return false;
        }

        private bool NewtonPerpendicular(GeoPoint2D p, ref double par)
        {   // funktioniert nicht gut, wenn zuweit entfernt
            double dp = double.MaxValue;
            int dbg = 0;
            do
            {
                ++dbg;
                GeoPoint2D s = PointAt(par);
                GeoVector2D v = DirectionAt(par);
                double d = (v.x * v.x + v.y * v.y);
                if (d == 0.0) return true; // singulärer Punkt
                double l = -((s.x - p.x) * v.x + (s.y - p.y) * v.y) / d;
                if (Math.Abs(l) > Math.Abs(dp / 2.0)) return false; // konvergiert nicht
                dp = l;
                par += dp;
#if DEBUGCURVE

                DebuggerContainer dc = new DebuggerContainer();
                dc.Add(this);
                Line2D l2d = new Line2D(s, s + v);
                dc.Add(l2d);
                dc.Add(p, System.Drawing.Color.Red, 0);
#endif
            } while (Math.Abs(dp) > 1e-6);
            return true;
        }
        private bool NewtonTangential(GeoVector2D dir, ref double par)
        {
            double dp = double.MaxValue;
            int dbg = 0;
            dir = dir.ToLeft().Normalized; // search for perpendicular
            do
            {
                ++dbg;
                GeoPoint2D s = PointAt(par);
                GeoVector2D v = DirectionAt(par);
                double d = (v.x * v.x + v.y * v.y);
                if (d == 0.0) return true; // null vector: singularity
                double l = (dir * v);
                if (Math.Abs(l) > Math.Abs(dp / 2.0)) return false; // konvergiert nicht
                dp = l;
                par += dp;
#if DEBUGCURVE

                DebuggerContainer dc = new DebuggerContainer();
                dc.Add(this);
                Line2D l2d = new Line2D(s, s + v);
                dc.Add(l2d);
                dc.Add(p, System.Drawing.Color.Red, 0);
#endif
            } while (Math.Abs(dp) > 1e-6);
            return true;
        }

        /// <inheritdoc/>
        public virtual GeoPoint2D[] TangentPoints(GeoPoint2D FromHere, GeoPoint2D CloseTo)
        {
            if (tringulation == null) MakeTriangulation();
            List<GeoPoint2D> res = new List<GeoPoint2D>();
            for (int i = 0; i < tringulation.Length; ++i)
            {
                if (Geometry.OnSameSide(interpol[i], interpol[i + 1], FromHere, tringulation[i]))
                {   // notwendige und hinreichende Bedingung für eine tangente. Für die Eckpunkte ggf kritisch
                    // erstmal als Bisektion implementiert. Man könnte auch einen Ellipsenbogen durch die beiden
                    // Punkte und Richtungen legen und die Position der Tangente nehmen...
                    double sparam = interparam[i];
                    double eparam = interparam[i + 1];
                    GeoVector2D sdir = interdir[i];
                    GeoVector2D edir = interdir[i + 1];
                    GeoPoint2D spoint = interpol[i];
                    GeoPoint2D epoint = interpol[i + 1];
                    GeoVector2D tdir = tringulation[i] - FromHere;
                    double sz = sdir.x * tdir.y - sdir.y * tdir.x;
                    double ez = edir.x * tdir.y - edir.y * tdir.x;
                    // sz und ez sind die ZKomponente des Vektorproduktes, d.h. der sin des Winkels
                    // zwischen der angenäherten tangente und der NURBS Kurve. Uns interessiert nur das Vorzeichen
                    GeoPoint2D mpoint;
                    do
                    {
                        double mparam = (sparam + eparam) / 2.0;
                        GeoVector2D mdir;
                        mpoint = PointAt(mparam);
                        mdir = DirectionAt(mparam);
                        tdir = mpoint - FromHere;
                        double mz = mdir.x * tdir.y - mdir.y * tdir.x;
                        if ((mz < 0 && sz < 0) || (mz >= 0 && sz >= 0))
                        {
                            sz = mz;
                            sparam = mparam;
                        }
                        else
                        {
                            ez = mz;
                            eparam = mparam;
                        }
                    }
                    while (Math.Abs(eparam - sparam) > 1e-8); // parameter space if from 0 to 1
                    res.Add(mpoint);
                }
            }
            res.Sort(new GeoPoint2D.CompareCloseTo(CloseTo));
            return res.ToArray();
        }

        /// <inheritdoc/>
        public virtual GeoPoint2D[] TangentPointsToAngle(Angle ang, GeoPoint2D CloseTo)
        {
            GeoVector2D direction = new GeoVector2D(ang);
            List<GeoPoint2D> res = new List<GeoPoint2D>();
            for (int i = 0; i < tringulation.Length; ++i)
            {
                if (Geometry.OnSameSide(interpol[i], interpol[i + 1], tringulation[i], direction))
                {   // notwendige und hinreichende Bedingung für eine tangente. Für die Eckpunkte ggf kritisch
                    // erstmal als Bisektion implementiert. Man könnte auch einen Ellipsenbogen durch die beiden
                    // Punkte und Richtungen legen und die Position der Tangente nehmen...
                    double sparam = interparam[i];
                    double eparam = interparam[i + 1];
                    GeoVector2D sdir = interdir[i];
                    GeoVector2D edir = interdir[i + 1];
                    GeoPoint2D spoint = interpol[i];
                    GeoPoint2D epoint = interpol[i + 1];
                    GeoVector2D tdir = direction;
                    double sz = sdir.x * tdir.y - sdir.y * tdir.x;
                    double ez = edir.x * tdir.y - edir.y * tdir.x;
                    // sz und ez sind die ZKomponente des Vektorproduktes, d.h. der sin des Winkels
                    // zwischen der angenäherten tangente und der NURBS Kurve. Uns interessiert nur das Vorzeichen
                    GeoPoint2D mpoint;
                    do
                    {
                        double mparam = (sparam + eparam) / 2.0;
                        GeoVector2D mdir;
                        mpoint = PointAt(mparam);
                        mdir = DirectionAt(mparam);
                        double mz = mdir.x * tdir.y - mdir.y * tdir.x;
                        if ((mz < 0 && sz < 0) || (mz >= 0 && sz >= 0))
                        {
                            sz = mz;
                            sparam = mparam;
                        }
                        else
                        {
                            ez = mz;
                            eparam = mparam;
                        }
                    }
                    while (Math.Abs(eparam - sparam) > 1e-8);
                    res.Add(mpoint);
                }
            }
            res.Sort(new GeoPoint2D.CompareCloseTo(CloseTo));
            return res.ToArray();
        }

        /// <inheritdoc/>
        public virtual double[] TangentPointsToAngle(GeoVector2D direction)
        {
            List<double> res = new List<double>();
            if (tringulation == null) MakeTriangulation();
            for (int i = 0; i < tringulation.Length; ++i)
            {
                if (Geometry.OnSameSide(interpol[i], interpol[i + 1], tringulation[i], direction))
                {   // notwendige und hinreichende Bedingung für eine tangente. Für die Eckpunkte ggf kritisch
                    // erstmal als Bisektion implementiert. Man könnte auch einen Ellipsenbogen durch die beiden
                    // Punkte und Richtungen legen und die Position der Tangente nehmen...
                    double sparam = interparam[i];
                    double eparam = interparam[i + 1];
                    GeoVector2D sdir = interdir[i];
                    GeoVector2D edir = interdir[i + 1];
                    GeoPoint2D spoint = interpol[i];
                    GeoPoint2D epoint = interpol[i + 1];
                    GeoVector2D tdir = direction;
                    double sz = sdir.x * tdir.y - sdir.y * tdir.x;
                    double ez = edir.x * tdir.y - edir.y * tdir.x;
                    // sz und ez sind die ZKomponente des Vektorproduktes, d.h. der sin des Winkels
                    // zwischen der angenäherten tangente und der NURBS Kurve. Uns interessiert nur das Vorzeichen
                    GeoPoint2D mpoint;
                    double mparam;
                    do
                    {
                        mparam = (sparam + eparam) / 2.0;
                        GeoVector2D mdir;
                        mpoint = PointAt(mparam);
                        mdir = DirectionAt(mparam);
                        double mz = mdir.x * tdir.y - mdir.y * tdir.x;
                        if ((mz < 0 && sz < 0) || (mz >= 0 && sz >= 0))
                        {
                            sz = mz;
                            sparam = mparam;
                        }
                        else
                        {
                            ez = mz;
                            eparam = mparam;
                        }
                    }
                    while (Math.Abs(eparam - sparam) > 1e-8);
                    res.Add(mparam);
                }
            }
            return res.ToArray();
        }

        /// <summary>
        /// The numerator of the curvature, x'*y'' - y'*x'', whose sign changes exactly at an inflection
        /// point. The second derivative is taken as a central difference of <see cref="DirectionAt"/>,
        /// which every derived class provides; a class that knows its second derivative exactly should
        /// override <see cref="GetInflectionPoints"/> instead (BSpline2D does).
        /// </summary>
        private double CurvatureNumerator(double u, double h)
        {
            if (u < h) u = h; // stay inside the parameter range
            if (u > 1 - h) u = 1 - h;
            GeoVector2D dirPlus = DirectionAt(u + h);
            GeoVector2D dirMinus = DirectionAt(u - h);
            GeoVector2D deriv2 = new GeoVector2D((dirPlus.x - dirMinus.x) / (2 * h), (dirPlus.y - dirMinus.y) / (2 * h));
            GeoVector2D deriv1 = DirectionAt(u);
            return deriv1.x * deriv2.y - deriv1.y * deriv2.x;
        }

        /// <summary>
        /// Finds the inflection points of the curve numerically (see <see cref="ICurve2D.GetInflectionPoints"/>): the intervals of the
        /// triangulation basis (<see cref="GetTriangulationBasis"/>) are scanned for sign changes of the curvature numerator
        /// x'*y'' - y'*x'', with the second derivative taken as a central difference of <see cref="DirectionAt"/>, and each sign change
        /// is refined by Brent's root finding. Sign changes within the noise of an almost straight curve are ignored. Curves that know
        /// their second derivative exactly override it (<see cref="BSpline2D"/> does).
        /// </summary>
        /// <returns>the normalized parameters of the inflection points in ascending order; empty for a line or a curve without
        /// inflection points</returns>
        public virtual double[] GetInflectionPoints()
        {
            // This used to read the inflection points back out of the triangulation, by comparing on which
            // side of its base line each triangle apex sat. That test is decided by the triangulation's own
            // resolution: on an almost straight curve the apexes wander far enough for rounding to flip the
            // answer, and an inflection point falling inside one segment was not seen at all. It also made
            // the two circular: MakeTriangulation needs the inflection points to place its base points, so
            // it could not ask for them without first building the very triangulation it was about to build.
            //
            // Instead find the sign changes of x'*y'' - y'*x'' directly. The triangulation BASIS - the
            // knots of a spline, the quadrant points of an arc - is still what brackets the search, since
            // the classes guarantee at most one inflection point between two of those.
            List<double> res = new List<double>();
            const double h = 1e-6; // step of the central difference, constant over the whole run
            const int subdivisions = 8; // scan steps per interval of the basis
            GeoPoint2D[] points;
            GeoVector2D[] directions;
            double[] parameters;
            GetTriangulationBasis(out points, out directions, out parameters);
            if (parameters.Length < 2) return res.ToArray();
            if (Precision.IsColinear(points)) return res.ToArray(); // a straight line has no inflection point

            // The basis alone is too coarse a grid: two inflection points inside one of its intervals
            // cancel each other's sign change and both are missed, which a spline of higher degree does
            // easily (a degree 5 spline has a curvature numerator of degree 7 per knot span). Scanning
            // each interval in several steps separates them.
            List<double> grid = new List<double>((parameters.Length - 1) * subdivisions + 1);
            grid.Add(parameters[0]);
            for (int i = 1; i < parameters.Length; i++)
            {
                for (int k = 1; k <= subdivisions; k++)
                {
                    grid.Add(parameters[i - 1] + (parameters[i] - parameters[i - 1]) * k / (double)subdivisions);
                }
            }

            Func<double, double> f = delegate (double u)
            {
                GeoVector2D dir = DirectionAt(u);
                if (dir.Length < 1e-12) return 0.0; // a singularity of the parameterization says nothing
                return CurvatureNumerator(u, h);
            };

            // Scale for "is this sign change real or is it noise": the largest value seen on the grid.
            double[] values = new double[grid.Count];
            double scale = 0.0;
            for (int i = 0; i < grid.Count; i++)
            {
                values[i] = f(grid[i]);
                scale = Math.Max(scale, Math.Abs(values[i]));
            }
            if (scale <= 0.0) return res.ToArray(); // no curvature anywhere
            double noise = scale * 1e-8;

            for (int i = 1; i < grid.Count; i++)
            {
                if ((values[i - 1] < 0) == (values[i] < 0)) continue; // no sign change here
                // On an almost straight curve both ends are noise around zero and a root between them
                // means nothing, so ask for a pronounced change relative to the curve's own scale.
                if (Math.Abs(values[i - 1]) < noise && Math.Abs(values[i]) < noise) continue;
                try
                {
                    double root = MathNet.Numerics.RootFinding.Brent.FindRoot(f, grid[i - 1], grid[i], 1e-8, 100);
                    double step = Math.Max(1e-9, (grid[i] - grid[i - 1]) * 1e-3);
                    double left = f(Math.Max(0.0, root - step));
                    double right = f(Math.Min(1.0, root + step));
                    if (left * right < 0) res.Add(root); // a real sign change, not a touch
                }
                catch (Exception e)
                {
                    if (e is System.Threading.ThreadAbortException) throw;
                    // no usable root in this interval
                }
            }
            return res.ToArray();
        }

        /// <inheritdoc/>
        public abstract void Reverse();

        /// <inheritdoc/>
        public abstract ICurve2D Clone();

        /// <inheritdoc/>
        public virtual ICurve2D CloneReverse(bool reverse)
        {
            ICurve2D res = this.Clone();
            if (reverse) res.Reverse();
            return res;
        }

        /// <inheritdoc/>
        public abstract void Copy(ICurve2D toCopyFrom);

        /// <inheritdoc/>
        public virtual IGeoObject MakeGeoObject(Plane p)
        {
            BSpline2D bsp = ToBSpline(0.0);
            if (bsp == null)
            {
                Line ln = Line.TwoPoints(p.ToGlobal(StartPoint), p.ToGlobal(EndPoint));
                return ln;
            }
            return bsp.MakeGeoObject(p);
        }

        /// <summary>
        /// Converts this curve into a <see cref="BSpline2D"/>: a cubic spline interpolating up to 100 points of the curve, evenly
        /// spaced in the parameter, where a point closer than 1% of the length of the curve to its predecessor is skipped. Used by
        /// the base implementation of <see cref="MakeGeoObject"/>. Only the precision 0.0 is implemented.
        /// </summary>
        /// <param name="precision">must be 0.0; any other value returns null</param>
        /// <returns>the spline, or null when the curve does not provide two distinct points</returns>
        protected BSpline2D ToBspline(double precision)
        {
            return ToBSpline(precision);
        }
        /// <summary>
        /// Converts this curve into a <see cref="BSpline2D"/>, see <see cref="ToBspline(double)"/>.
        /// </summary>
        /// <param name="precision">must be 0.0; any other value returns null</param>
        /// <returns>the spline, or null when the curve does not provide two distinct points</returns>
        internal BSpline2D ToBSpline(double precision) // internal: a public member must not differ from ToBspline only in case (CS3005)
        {
            if (interpol == null) MakeTriangulation();
            double len = 0.0;
            for (int i = 1; i < interpol.Length; i++)
            {
                len += interpol[i] | interpol[i - 1];
            }
            if (precision == 0.0)
            {
                List<GeoPoint2D> pnts = new List<GeoPoint2D>();
                for (int i = 0; i < 100; i++)
                {
                    GeoPoint2D p = this.PointAt((double)i / (double)(100 - 1));
                    if (pnts.Count > 0)
                    {
                        if ((p | pnts[pnts.Count - 1]) > len / 100) pnts.Add(p);
                    }
                    else
                    {
                        pnts.Add(p);
                    }
                    if (i == 100 - 1) pnts[pnts.Count - 1] = p;
                }
                if (pnts.Count > 1) return new BSpline2D(pnts.ToArray(), 3, false);
                else return null;
            }
            else
            {
                return null;
            }
        }

        /// <inheritdoc/>
        public virtual ICurve2D Project(Plane fromPlane, Plane toPlane)
        {
            throw new Exception("The method or operation is not implemented.");
        }


        /// <inheritdoc/>
        public virtual bool IsParameterOnCurve(double par)
        {
            return par >= -1e-6 && par <= 1 + 1e-6; // changed from 1e-8 to 1e-6 to allow for more numerical inaccuracies
        }

        /// <inheritdoc/>
        public virtual bool IsValidParameter(double par)
        {
            return true;
        }

        /// <inheritdoc/>
        public virtual IQuadTreeInsertable GetExtendedHitTest()
        {
            throw new Exception("The method or operation is not implemented.");
        }

        /// <inheritdoc/>
        public virtual double[] GetSelfIntersections()
        {
            //private GeoPoint2D[] interpol; // gewisse Stützpunkte für jeden Knoten und ggf Zwischenpunkte (Wendepunkte, zu große Dreiecke)
            //private GeoVector2D[] interdir; // Richtungen an den Stützpunkten
            //private double[] interparam; // Parameterwerte an den Stützpunkten
            //private GeoPoint2D[] tringulation; // Dreiecks-Zwischenpunkte (einer weniger als interpol)
            List<double> res = new List<double>();
            if (interpol == null) MakeTriangulation();
            for (int i = 0; i < interpol.Length - 2; ++i)
            {
                for (int j = i + 2; j < interpol.Length - 1; ++j)
                {
                    GeoPoint2DWithParameter[] gpwp = CheckTriangleIntersect(this, interpol[i], interpol[i + 1], interparam[i], interparam[i + 1], interdir[i], interdir[i + 1],
                        this, interpol[j], interpol[j + 1], interparam[j], interparam[j + 1], interdir[j], interdir[j + 1]);
                    for (int k = 0; k < gpwp.Length; ++k)
                    {
                        if (IsValidParameter(gpwp[k].par1) && IsValidParameter(gpwp[k].par2))
                        {
                            res.Add(gpwp[k].par1);
                            res.Add(gpwp[k].par2);
                        }
                    }
                }
            }
            return res.ToArray();
        }

        /// <inheritdoc/>
        public virtual bool ReinterpretParameter(ref double p)
        {
            return false;
            //throw new Exception("The method or operation is not implemented.");
        }

        /// <inheritdoc/>
        public virtual ICurve2D Approximate(bool linesOnly, double maxError)
        {
            if (interpol == null) MakeTriangulation();
            if (maxError == 0.0)
            {   // nur gemäß Stützpunkten
                if (linesOnly)
                {
                    return new Polyline2D(interpol);
                }
                else
                {
                    List<ICurve2D> curves = new List<ICurve2D>();
                    for (int i = 0; i < interpol.Length - 1; ++i)
                    {
                        ICurve2D[] arcs = Curves2D.ConnectByTwoArcs(interpol[i], interpol[i + 1], interdir[i], interdir[i + 1]);
#if DEBUG
                        if (arcs.Length == 2)
                        {
                            if ((arcs[0] as Arc2D).Radius > 10000 || (arcs[1] as Arc2D).Radius > 10000)
                            {

                            }
                        }
#endif
                        curves.AddRange(arcs);
                    }
                    for (int i = 1; i < curves.Count; ++i)
                    {
                        curves[i].StartPoint = curves[i - 1].EndPoint;
                    }
                    return new Path2D(curves.ToArray(), true);
                }
            }
            else
            {
                List<ICurve2D> segments = new List<ICurve2D>();
                if (linesOnly)
                {
                    for (int i = 0; i < interpol.Length - 1; ++i)
                    {
                        segments.AddRange(approxLin(interparam[i], interparam[i + 1], maxError));
                    }
                }
                else
                {
                    for (int i = 0; i < interpol.Length - 1; ++i)
                    {
                        segments.AddRange(approxArc(interparam[i], interparam[i + 1], maxError));
                    }
                }
                for (int i = segments.Count - 1; i >= 0; --i)
                {
                    if (segments[i].Length == 0.0) segments.RemoveAt(i);
                }
                return new Path2D(segments.ToArray(), true);
            }
        }
        private bool approxTwoArcs(double par1, double par2, out GeoPoint2D c1, out GeoPoint2D c2, out GeoPoint2D innerPoint)
        {   // gesucht sind zwei Kreisbögen, die an par1 bzw. par2 tangential zu dieser Kurve sind
            // und an einem inneren Punkt tangential ineinander übergehen. 
            // Es wird zuerst eine (willkürliche) innere Tangente bestimmt.
            // der innere Punkt innerPoint wird dann so bestimmt, dass p1, innerPoint und die beiden
            // Richtungen dir1 und innerTangent ein gleichschenkliges Dreieck bilden und ebenso
            // p2, dir2 und innerPoint, innerTangent. Mit dem gleichschenkligen Dreieck ist
            // gewährleistet, dass es jeweils einen Bogen gibt, der durch beide Eckpunkte geht
            // und dort tangential ist. 
            // Die bestimmung der inneren Tangente kann evtl. noch verbessert werden
            GeoVector2D dir1 = (this as ICurve2D).DirectionAt(par1);
            GeoVector2D dir2 = (this as ICurve2D).DirectionAt(par2);
            try
            {
                dir1.Norm();
                dir2.Norm();
                GeoVector2D innerTangent = dir1 + dir2; // die Richtung der Tangente im inneren Schnittpunkt
                if (!Precision.IsNullVector(innerTangent))
                {
                    innerTangent.Norm(); // di1, dir2 und innerTangent sind normiert
                    GeoPoint2D p1 = (this as ICurve2D).PointAt(par1);
                    GeoPoint2D p2 = (this as ICurve2D).PointAt(par2);
                    GeoVector2D sec1 = dir1 + innerTangent;
                    GeoVector2D sec2 = dir2 + innerTangent;
                    if (Geometry.IntersectLL(p1, sec1, p2, sec2, out innerPoint))
                    {
                        double pos = Geometry.LinePar(p1, p2, innerPoint);
                        if (pos > 0.0 && pos < 1.0)
                        {
                            if (Geometry.IntersectLL(p1, dir1.ToLeft(), innerPoint, innerTangent.ToLeft(), out c1))
                            {
                                if (Geometry.IntersectLL(p2, dir2.ToLeft(), innerPoint, innerTangent.ToLeft(), out c2))
                                {
                                    return true;
                                }
                            }
                        }
                    }
                }
            }
            catch (GeoVectorException)
            {
            }
            innerPoint = c1 = c2 = new GeoPoint2D(0.0, 0.0);
            return false;
        }
        /// <summary>
        /// Is the curve between <paramref name="par1"/> and <paramref name="par2"/> closer than <paramref name="maxError"/>
        /// to its approximation also beside the middle? <see cref="approxLin"/> and <see cref="approxArc"/> compare the
        /// point in the middle of the interval only, and the intervals they start with and those they get by halving
        /// are simple fractions of the parameter range. A curve which repeats with such a period (sixteen waves, with the
        /// crests at the base points of the triangulation) is on its chord in all of these middles, down to an interval
        /// of half a wave, which passes the middle of its chord as well. So an interval that was found to be precise in its
        /// middle is checked at the inner Gauss-Lobatto points (1 -/+ 1/sqrt(5))/2 too, which are no simple fractions (as
        /// <see cref="BSpline2D.Approximate(Func{double, GeoPoint2D}, double, double, double, int)"/> does it).
        /// </summary>
        private bool StaysClose(double par1, double par2, Func<GeoPoint2D, double> distance, double maxError)
        {
            const double q = 0.27639320225002106; // 0.5 - 0.5 / sqrt(5)
            double d = par2 - par1;
            return distance((this as ICurve2D).PointAt(par1 + q * d)) < maxError && distance((this as ICurve2D).PointAt(par2 - q * d)) < maxError;
        }
        private List<ICurve2D> approxLin(double par1, double par2, double maxError)
        {
            GeoPoint2D p1 = (this as ICurve2D).PointAt(par1);
            GeoPoint2D p2 = (this as ICurve2D).PointAt(par2);
            GeoPoint2D pi = new GeoPoint2D(p1, p2);
            GeoPoint2D ps = (this as ICurve2D).PointAt((par1 + par2) / 2.0);
            // (par2 - par1) < 1e-6: emergency stop when the subdivision gets too deep
            if (maxError < 0.0 || (par2 - par1) < 1e-6 || ((ps | pi) < maxError && StaysClose(par1, par2, p => Math.Abs(Geometry.DistPL(p, p1, p2)), maxError)))
            {
                Line2D l = new Line2D(p1, p2);
                List<ICurve2D> al = new List<ICurve2D>(1);
                l.UserData.Add("CADability.Approximation.StartParameter", par1);
                l.UserData.Add("CADability.Approximation.EndParameter", par2);
                al.Add(l);
                return al;
            }
            else
            {
                List<ICurve2D> al = new List<ICurve2D>();
                double par = (par1 + par2) / 2.0;
                al.AddRange(approxLin(par1, par, maxError));
                al.AddRange(approxLin(par, par2, maxError));
                return al;
            }
        }
        private List<ICurve2D> approxArc(double par1, double par2, double maxError)
        {
            // maxError < 0.0: a single subdivision only, not recursive
            double par = (par1 + par2) / 2.0;
            GeoPoint2D ps = (this as ICurve2D).PointAt(par);
            GeoPoint2D p1 = (this as ICurve2D).PointAt(par1);
            GeoPoint2D p2 = (this as ICurve2D).PointAt(par2);
            GeoVector2D dir1 = (this as ICurve2D).DirectionAt(par1);
            GeoVector2D dir2 = (this as ICurve2D).DirectionAt(par2);
            // DistPL is signed, positive on the left side of the line: without the absolute value a curve which turns to
            // the left, and so is on the right side of its chord, passed this test however far away it was. (With
            // maxError below zero, a single subdivision, the test is left as it was.)
            double chordDistance = Geometry.DistPL(ps, p1, p2);
            if (maxError < 0.0 ? chordDistance < maxError : Math.Abs(chordDistance) < maxError)
            {   // check whether a single line will do: a line is less than two arcs and is preferred
                if (Geometry.DistPL(ps, p1, dir1) < maxError)
                {
                    if (Geometry.DistPL(ps, p2, dir2) < maxError && (maxError < 0.0 || StaysClose(par1, par2, p => Math.Abs(Geometry.DistPL(p, p1, p2)), maxError)))
                    {
                        List<ICurve2D> al = new List<ICurve2D>(1);
                        Line2D l2d = new Line2D(p1, p2);
                        l2d.UserData.Add("CADability.Approximation.StartParameter", par1);
                        l2d.UserData.Add("CADability.Approximation.EndParameter", par2);
                        al.Add(l2d);
                        return al;
                    }
                }
            }
            GeoPoint2D c1, c2, innerPoint;
            bool ok = approxTwoArcs(par1, par2, out c1, out c2, out innerPoint);
            if (!ok) return approxLin(par1, par2, maxError);
            Arc2D a1 = null, a2 = null;
            bool accept = maxError < 0.0 || (par2 - par1) < 1e-6; // the latter is the emergency stop when the subdivision gets too deep
            if (accept || (innerPoint | ps) < maxError)
            {
                a1 = new Arc2D(c1, Geometry.Dist(c1, innerPoint), p1, innerPoint, !Geometry.OnLeftSide(p1, c1, innerPoint - c1));
                a2 = new Arc2D(c2, Geometry.Dist(c2, innerPoint), innerPoint, p2, Geometry.OnLeftSide(p2, c2, innerPoint - c2));
                accept = accept || StaysClose(par1, par2, p => Math.Min(a1.MinDistance(p), a2.MinDistance(p)), maxError);
            }
            if (accept)
            {
                BoundingRect ext = this.GetExtent();
                if (a1.Radius > ext.Size * 1e+3 || a2.Radius > ext.Size * 1e+3 || Math.Abs(a1.Sweep) < 1e-3 || Math.Abs(a2.Sweep) < 1e-3)
                {   // es sind sehr große oder sehr kurze Bögen entstanden, d.h. es handelt sich fast um eine Linie
                    return approxLin(par1, par2, maxError);
                }
                else
                {
                    List<ICurve2D> al = new List<ICurve2D>(2);
                    a1.UserData.Add("CADability.Approximation.StartParameter", par1);
                    a2.UserData.Add("CADability.Approximation.EndParameter", par2);
                    al.Add(a1);
                    al.Add(a2);
                    return al;
                }
            }
            else
            {
                List<ICurve2D> al = new List<ICurve2D>();
                al.AddRange(approxArc(par1, par, maxError));
                al.AddRange(approxArc(par, par2, maxError));
                return al;
            }
        }

        /// <inheritdoc/>
        public virtual void Move(double x, double y)
        {
            throw new ApplicationException("The method or operation is not implemented.");
        }

        /// <summary>
        /// Tells whether the curve is closed (see <see cref="ICurve2D.IsClosed"/>). This base implementation tests whether
        /// <see cref="StartPoint"/> and <see cref="EndPoint"/> coincide according to <see cref="Precision.IsEqual(GeoPoint2D, GeoPoint2D)"/>.
        /// </summary>
        public virtual bool IsClosed
        {
            get
            {
                return Precision.IsEqual(this.StartPoint, this.EndPoint);
            }
        }

        /// <inheritdoc/>
        public virtual ICurve2D GetModified(ModOp2D m)
        {
            if (baseApproximation == null) baseApproximation = Approximate(false, 0.0); // Annäherung mit Bögen unter Auswertung der Tangenten
            return baseApproximation.GetModified(m);
            //TriangulatedCurve2D res = this.Clone() as TriangulatedCurve2D;
            //res.baseApproximation = baseApproximation.GetModified(m);
            //    res.interpol = new GeoPoint2D[interpol.Length];
            //    for (int i = 0; i < interpol.Length; i++)
            //    {

            //    }

            //private GeoPoint2D[] interpol; // gewisse Stützpunkte für jeden Knoten und ggf Zwischenpunkte (Wendepunkte, zu große Dreiecke)
            //private GeoVector2D[] interdir; // Richtungen an den Stützpunkten
            //private double[] interparam; // Parameterwerte an den Stützpunkten
            //private GeoPoint2D[] tringulation; // Dreiecks-Zwischenpunkte (einer weniger als interpol)

            //    throw new Exception("The method or operation is not implemented.");
        }

        private UserData userData;
        /// <summary>
        /// The container for arbitrary named data attached to this curve (see <see cref="ICurve2D.UserData"/>). It is created on
        /// first access and is written and read by the serialization of the curve.
        /// </summary>
        public virtual UserData UserData
        {
            get
            {
                if (userData == null) userData = new UserData();
                return userData;
            }
        }

        /// <inheritdoc/>
        public virtual ICurve2D GetFused(ICurve2D toFuseWith, double precision)
        {
            return null; // should be implemented
                         // throw new Exception("The method or operation is not implemented.");
        }

        #endregion

        #region IQuadTreeInsertable Members

        /// <summary>
        /// Returns the bounding rectangle of the curve (see <see cref="IQuadTreeInsertable.GetExtent"/>). This base implementation
        /// takes the base points of the triangulation and adds the points where the direction of the curve changes its sign in x
        /// or y between two base points, found by a simple interpolation; the result may therefore be slightly imprecise.
        /// </summary>
        /// <returns>the extent</returns>
        public virtual BoundingRect GetExtent()
        {
            if (interpol == null) MakeTriangulation();
            BoundingRect ext = BoundingRect.EmptyBoundingRect;
            for (int i = 0; i < interpol.Length; ++i)
            {
                ext.MinMax(interpol[i]);
            }
            double eps = ext.Size * 1e-6;
            for (int i = 0; i < interpol.Length - 1; ++i)
            {   // also add points where the curve changes horizontal or vertical direction
                if ((Math.Sign(interdir[i].x) != Math.Sign(interdir[i + 1].x)) && (Math.Abs(interdir[i].x) + Math.Abs(interdir[i + 1].x) > eps))
                {
                    if (BisectPerpendicular(interparam[i], interparam[i + 1], GeoVector2D.XAxis, out double par))
                    {
                        ext.MinMax(PointAt(par));
                    }
                }
                if ((Math.Sign(interdir[i].y) != Math.Sign(interdir[i + 1].y)) && (Math.Abs(interdir[i].y) + Math.Abs(interdir[i + 1].y) > eps))
                {
                    if (BisectPerpendicular(interparam[i], interparam[i + 1], GeoVector2D.YAxis, out double par))
                    {
                        ext.MinMax(PointAt(par));
                    }
                }
            }
            return ext;
        }
        private bool NewtonMaximum(double p1, double p2, bool horizontal, out double par)
        {
            double u = (p1 + p2) / 2.0;
            TryPointDeriv2At(u, out GeoPoint2D p, out GeoVector2D deriv1, out GeoVector2D deriv2);
            while (Math.Abs(deriv1.x) > 1e-6)
            {
                u = u - (deriv1.x / deriv2.x);
                TryPointDeriv2At(u, out p, out deriv1, out deriv2);
            }
            par = u;
            return true;
        }
        private bool BisectPerpendicular(double p1, double p2, GeoVector2D dir, out double par)
        {
            double d1 = DirectionAt(p1) * dir;
            double d2 = DirectionAt(p2) * dir;
            if (d1 == 0.0)
            {
                par = p1;
                return true;
            }
            if (d2 == 0.0)
            {
                par = p2;
                return true;
            }
            if (Math.Sign(d1) == Math.Sign(d2))
            {
                par = 0.0;
                return false;
            }
            par = p1 + Math.Abs(d1) / (Math.Abs(d1) + Math.Abs(d2)) * (p2 - p1);
            return true; // this is a good value without much iteration. This method is only used to find the extend and may be somewhat imprecise

            //Unreachable code
            /*
            while (p2 - p1 > 1e-6)
            {
                double p = (p1 + p2) / 2.0;
                double d = DirectionAt(p) * dir;
                if (d == 0.0)
                {
                    par = p;
                    return true;
                }
                else if (Math.Sign(d) == Math.Sign(d1))
                {
                    p1 = p;
                }
                else
                {
                    p2 = p;
                }
            }
            par = (p1 + p2) / 2.0;
            return true;
            */
        }

        private bool TriangleHitTest(ref ClipRect rect, GeoPoint2D sp, GeoPoint2D ep, GeoPoint2D tr, double spar, double epar, GeoVector2D sdir, GeoVector2D edir)
        {
            if (!rect.TriangleHitTest(sp, ep, tr)) return false;
            if (rect.Contains(sp)) return true;
            if (rect.Contains(ep)) return true;
            if (epar - spar < 1e-6) return true;
            // ansonsten aufteilen:
            double mpar = (spar + epar) / 2.0;
            GeoPoint2D mp = PointAt(mpar);
            GeoVector2D mdir = DirectionAt(mpar);
            GeoPoint2D tr1, tr2;
            if (!Geometry.IntersectLL(sp, sdir, mp, mdir, out tr1))
            {
                if (rect.LineHitTest(sp, mp)) return true;
            }
            else
            {   // wenn es fast eine Linie ist, dann kann der Schnittpunkt ausarten
                // Hier wird getestet, ob der Schnittpunkt in dem durch die Linie aufgespannten Band liegt
                // sonst hat man es mit einer annährnden Linie zu tun
                GeoVector2D perp = (mp - sp).ToLeft();
                if (Geometry.OnLeftSide(tr1, mp, perp) == Geometry.OnLeftSide(tr1, sp, perp))
                {
                    if (rect.LineHitTest(sp, mp)) return true;
                }
                else
                {
                    if (TriangleHitTest(ref rect, sp, mp, tr1, spar, mpar, sdir, mdir)) return true;
                }
            }
            if (!Geometry.IntersectLL(mp, mdir, ep, edir, out tr2))
            {
                if (rect.LineHitTest(mp, ep)) return true;
            }
            else
            {
                GeoVector2D perp = (ep - mp).ToLeft();
                if (Geometry.OnLeftSide(tr2, ep, perp) == Geometry.OnLeftSide(tr2, mp, perp))
                {
                    if (rect.LineHitTest(mp, ep)) return true;
                }
                else
                {
                    if (TriangleHitTest(ref rect, mp, ep, tr2, mpar, epar, mdir, edir)) return true;
                }
            }
            return false;
        }
        /// <summary>
        /// Tests whether the curve touches or crosses the rectangle (see <see cref="IQuadTreeInsertable.HitTest"/>). This base
        /// implementation tests the triangles of the triangulation and subdivides a hit triangle until the decision is certain.
        /// </summary>
        /// <param name="rect">the rectangle to test</param>
        /// <param name="includeControlPoints">ignored by this implementation, there are no control points</param>
        /// <returns>true if the curve and the rectangle have a point in common</returns>
        public virtual bool HitTest(ref BoundingRect rect, bool includeControlPoints)
        {
            ClipRect clr = new ClipRect(rect);
            if (interpol == null) MakeTriangulation();
            for (int i = 0; i < interpol.Length - 1; ++i)
            {
                if (TriangleHitTest(ref clr, interpol[i], interpol[i + 1], tringulation[i], interparam[i], interparam[i + 1], interdir[i], interdir[i + 1]))
                {
                    return true;
                }
            }
            return false;
            //if (baseApproximation == null) baseApproximation = Approximate(true, 0.0); // Annäherung mit Bögen unter Auswertung der Tangenten
            //return baseApproximation.HitTest(ref rect, includeControlPoints);
        }

        /// <summary>
        /// The object this curve stands for in a quad tree (see <see cref="IQuadTreeInsertable.ReferencedObject"/>). This base
        /// implementation does not support it and throws an exception.
        /// </summary>
        public virtual object ReferencedObject
        {
            get { throw new Exception("The method or operation is not implemented."); }
        }

        #endregion

        #region ISerializable Members
        /// <summary>
        /// Constructor for the legacy binary deserialization (<see cref="ISerializable"/>): restores the <see cref="UserData"/>.
        /// </summary>
        /// <param name="info">the serialized data</param>
        /// <param name="context">the source of the deserialization</param>
        protected GeneralCurve2D(SerializationInfo info, StreamingContext context)
        {
            userData = info.GetValue("UserData", typeof(UserData)) as UserData;
        }
        /// <summary>
        /// Writes the data of this object for the legacy binary serialization (<see cref="System.Runtime.Serialization.ISerializable"/>).
        /// Files are written in the JSON format (<see cref="IJsonSerialize"/>) now; the binary format is still read.
        /// </summary>
        /// <param name="info">receives the data</param>
        /// <param name="context">the destination of the serialization</param>
        public virtual void GetObjectData(SerializationInfo info, StreamingContext context)
        {
            info.AddValue("UserData", userData);
        }
        /// <summary>
        /// Writes the <see cref="UserData"/> for the JSON serialization. Derived classes implementing <see cref="IJsonSerialize"/>
        /// call it from their <see cref="IJsonSerialize.GetObjectData(IJsonWriteData)"/>.
        /// </summary>
        /// <param name="data">receives the data</param>
        protected void JSonGetObjectData(IJsonWriteData data)
        {
            if (userData != null) data.AddProperty("UserData", userData);
        }
        /// <summary>
        /// Reads the <see cref="UserData"/> from the JSON serialization. Derived classes implementing <see cref="IJsonSerialize"/>
        /// call it from their <see cref="IJsonSerialize.SetObjectData(IJsonReadData)"/>.
        /// </summary>
        /// <param name="data">the data to read from</param>
        protected void JSonSetObjectData(IJsonReadData data)
        {
            userData = data.GetPropertyOrDefault<UserData>("UserData");
        }
        #endregion
    }

    /// <summary>
    /// Interface for non affine parameterspace transformation for 2d curves
    /// </summary>

    public interface ICurveTransformation2D
    {
        /// <summary>
        /// Maps a point of the original 2d space to the transformed space.
        /// </summary>
        /// <param name="p">the point in the original space</param>
        /// <returns>the transformed point</returns>
        GeoPoint2D TransformPoint(GeoPoint2D p);
        /// <summary>
        /// Maps a point of the transformed space back to the original 2d space; the inverse of <see cref="TransformPoint(GeoPoint2D)"/>.
        /// </summary>
        /// <param name="p">the point in the transformed space</param>
        /// <returns>the point in the original space</returns>
        GeoPoint2D ReverseTransformPoint(GeoPoint2D p);
        /// <summary>
        /// Returns the transformed point of a curve of the original space at the normalized parameter <paramref name="par"/>, i.e.
        /// <see cref="TransformPoint(GeoPoint2D)"/> applied to <c>curve.PointAt(par)</c>.
        /// </summary>
        /// <param name="curve">the curve in the original space</param>
        /// <param name="par">the normalized parameter on the curve</param>
        /// <returns>the transformed point</returns>
        GeoPoint2D TransformPoint(ICurve2D curve, double par);
        /// <summary>
        /// Returns the first derivative (the direction) of the transformed curve at the normalized parameter <paramref name="par"/>,
        /// i.e. the derivative of the composition of <paramref name="curve"/> and the transformation.
        /// </summary>
        /// <param name="curve">the curve in the original space</param>
        /// <param name="par">the normalized parameter on the curve</param>
        /// <returns>the direction of the transformed curve</returns>
        GeoVector2D TransformDeriv1(ICurve2D curve, double par);
        /// <summary>
        /// Returns the second derivative of the transformed curve at the normalized parameter <paramref name="par"/>. Not every
        /// implementation provides it; the one of the non-periodic cylindrical surface throws <see cref="NotImplementedException"/>.
        /// </summary>
        /// <param name="curve">the curve in the original space</param>
        /// <param name="par">the normalized parameter on the curve</param>
        /// <returns>the second derivative of the transformed curve</returns>
        GeoVector2D TransformDeriv2(ICurve2D curve, double par);
    }

    /// <summary>
    /// A general 2D Curve which results from a non-affine transformation of the 2D space
    /// </summary>

    public class TransformedCurve2D : GeneralCurve2D
    {
        ICurve2D original;
        ICurveTransformation2D transformation2D;
        /// <summary>
        /// Creates the transformed curve. The original curve is referenced, not copied; points and directions are computed from it
        /// through the transformation on demand.
        /// </summary>
        /// <param name="original">the curve in the original space</param>
        /// <param name="transformation2D">the transformation to apply</param>
        public TransformedCurve2D(ICurve2D original, ICurveTransformation2D transformation2D)
        {
            this.original = original;
            this.transformation2D = transformation2D;
        }
        /// <inheritdoc/>
        protected override void GetTriangulationBasis(out GeoPoint2D[] points, out GeoVector2D[] directions, out double[] parameters)
        {
            if (original is GeneralCurve2D)
            {
                (original as GeneralCurve2D).GetTriangulationPoints(out points, out parameters);
                directions = new GeoVector2D[points.Length];
                for (int i = 0; i < parameters.Length; ++i)
                {
                    points[i] = transformation2D.TransformPoint(original, parameters[i]);
                    directions[i] = transformation2D.TransformDeriv1(original, parameters[i]);
                }
            }
            else
            {
                parameters = new double[] { 0.0, 0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 1.0 };
                directions = new GeoVector2D[parameters.Length];
                points = new GeoPoint2D[parameters.Length];
                for (int i = 0; i < parameters.Length; ++i)
                {
                    points[i] = transformation2D.TransformPoint(original, parameters[i]);
                    directions[i] = transformation2D.TransformDeriv1(original, parameters[i]);
                }
            }
        }
        internal override void GetTriangulationPoints(out GeoPoint2D[] points, out double[] parameters)
        {
            if (original is GeneralCurve2D)
            {
                (original as GeneralCurve2D).GetTriangulationPoints(out points, out parameters);
                for (int i = 0; i < parameters.Length; ++i)
                {
                    points[i] = transformation2D.TransformPoint(original, parameters[i]);
                }
            }
            else
            {
                parameters = new double[] { 0.0, 0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 1.0 };
                points = new GeoPoint2D[parameters.Length];
                for (int i = 0; i < parameters.Length; ++i)
                {
                    points[i] = transformation2D.TransformPoint(original, parameters[i]);
                }
            }
        }
        /// <inheritdoc/>
        public override GeoVector2D DirectionAt(double Position)
        {
            return transformation2D.TransformDeriv1(original, Position);
        }
        /// <inheritdoc/>
        public override GeoPoint2D StartPoint
        {
            get
            {
                return transformation2D.TransformPoint(original.StartPoint);
            }
            set
            {
                original.StartPoint = transformation2D.ReverseTransformPoint(value);
            }
        }
        /// <inheritdoc/>
        public override GeoPoint2D EndPoint
        {
            get
            {
                return transformation2D.TransformPoint(original.EndPoint);
            }
            set
            {
                original.EndPoint = transformation2D.ReverseTransformPoint(value);
            }
        }
        /// <inheritdoc/>
        public override GeoPoint2D PointAt(double Position)
        {
            return transformation2D.TransformPoint(original, Position);
        }
        /// <inheritdoc/>
        public override double PositionOf(GeoPoint2D p)
        {
            return original.PositionOf(transformation2D.ReverseTransformPoint(p));
        }

        /// <inheritdoc/>
        public override ICurve2D Clone()
        {
            return new TransformedCurve2D(original.Clone(), transformation2D);
        }
        /// <inheritdoc/>
        public override ICurve2D CloneReverse(bool reverse)
        {
            return new TransformedCurve2D(original.CloneReverse(reverse), transformation2D);
        }
        /// <inheritdoc/>
        public override void Copy(ICurve2D toCopyFrom)
        {
            if (toCopyFrom is TransformedCurve2D)
            {
                this.original = (toCopyFrom as TransformedCurve2D).original;
                this.transformation2D = (toCopyFrom as TransformedCurve2D).transformation2D;
            }
        }
        /// <inheritdoc/>
        public override ICurve2D GetModified(ModOp2D m)
        {
            return new TransformedCurve2D(original.GetModified(m), transformation2D);
        }
        /// <inheritdoc/>
        public override void Move(double x, double y)
        {
            original.Move(x, y);
        }
        /// <inheritdoc/>
        public override void Reverse()
        {
            original.Reverse();
        }
        /// <inheritdoc/>
        public override ICurve2D[] Split(double Position)
        {
            ICurve2D[] splitted = original.Split(Position);
            TransformedCurve2D[] res = new TransformedCurve2D[splitted.Length];
            for (int i = 0; i < res.Length; i++)
            {
                res[i] = new TransformedCurve2D(splitted[i], transformation2D);
            }
            return res;
        }
        /// <inheritdoc/>
        public override ICurve2D Trim(double StartPos, double EndPos)
        {
            ICurve2D c2d = original.Trim(StartPos, EndPos);
            if (c2d != null) return new TransformedCurve2D(c2d, transformation2D);
            return null;
        }

        /// <inheritdoc/>
        public override bool TryPointDeriv2At(double position, out GeoPoint2D point, out GeoVector2D deriv, out GeoVector2D deriv2)
        {
            if (original.TryPointDeriv2At(position, out point, out deriv, out deriv2))
            {
                point = transformation2D.TransformPoint(original, position);
                deriv = transformation2D.TransformDeriv1(original, position);
                deriv2 = transformation2D.TransformDeriv2(original, position);
                return true;
            }
            // no second derivative, but the point and the first derivative of this curve, not those of the original
            return base.TryPointDeriv2At(position, out point, out deriv, out deriv2);
        }
    }

    /// <summary>
    /// Could be used for 2d curves given in implicit (non-parametric) form. An experiment, currently without implementations.
    /// </summary>
    internal interface IImplicitCurve2D
    {
        GeoPoint2D[] Intersect(IImplicitCurve2D other);
    }
}
