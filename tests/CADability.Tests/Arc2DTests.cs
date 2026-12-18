using CADability.Curve2D;
using System.Linq;

namespace CADability.Tests
{
	[TestClass]
	public class Arc2DTests
	{
		[TestMethod]
		public void Trim_ZeroToZero_ReturnsNull()
		{
			var arc = new Arc2D(new GeoPoint2D(0, 0), 10, new Angle(0), new SweepAngle(90));
			var trimmed = arc.Trim(0.0, 0.0);
			Assert.IsNull(trimmed);
		}

		[TestMethod]
		public void Trim_FirstHalf_ReturnsValidArc()
		{
			var arc = new Arc2D(new GeoPoint2D(0, 0), 10, new Angle(0), new SweepAngle(90));
			var trimmed = arc.Trim(0.0, 0.5);
			Assert.IsNotNull(trimmed);
			Assert.IsTrue(trimmed.Length > 0);
		}

		[TestMethod]
		public void Trim_ReversedHalf_ReturnsValidArc()
		{
			var arc = new Arc2D(new GeoPoint2D(0, 0), 10, new Angle(0), new SweepAngle(90));
			var trimmed = arc.Trim(0.5, 0.0);
			Assert.IsNotNull(trimmed);
			Assert.IsTrue(trimmed.Length > 0);
		}

		[TestMethod]
		public void Trim_AlmostZeroSweep_ReturnsNull()
		{
			var arc = new Arc2D(new GeoPoint2D(0, 0), 10, new Angle(0), new SweepAngle(90));
			var trimmed = arc.Trim(0.5, 0.500000001);
			Assert.IsNull(trimmed);
		}

		/// <summary>
		/// TryPointDeriv2At must describe the same curve as PointAt. For a negative sweep it used to evaluate the
		/// circle at the mirrored angle, which made Derivative2At of surfaces built on arcs wrong.
		/// </summary>
		[TestMethod]
		public void TryPointDeriv2At_MatchesDifferencesOfPointAt()
		{
			double h = 1e-6;
			foreach (double sweep in new double[] { 2.5, -2.5, 5.0, -5.0 })
			{
				var arc = new Arc2D(new GeoPoint2D(10, 2), 3.0, 0.4, sweep);
				foreach (double pos in new double[] { 0.1, 0.45, 0.8 })
				{
					Assert.IsTrue(arc.TryPointDeriv2At(pos, out GeoPoint2D point, out GeoVector2D deriv1, out GeoVector2D deriv2));
					GeoVector2D fd1 = (1.0 / (2 * h)) * (arc.PointAt(pos + h) - arc.PointAt(pos - h));
					GeoVector2D fd2 = (1.0 / (2 * h)) * (arc.DirectionAt(pos + h) - arc.DirectionAt(pos - h));
					string at = $"sweep {sweep}, position {pos}";
					Assert.IsTrue((point | arc.PointAt(pos)) < 1e-12, $"point, {at}: {point} instead of {arc.PointAt(pos)}");
					Assert.IsTrue((fd1 - deriv1).Length < 1e-7 * fd1.Length, $"first derivative, {at}: {deriv1} instead of {fd1}");
					Assert.IsTrue((fd1 - arc.DirectionAt(pos)).Length < 1e-7 * fd1.Length, $"DirectionAt, {at}: {arc.DirectionAt(pos)} instead of {fd1}");
					Assert.IsTrue((fd2 - deriv2).Length < 1e-6 * fd2.Length, $"second derivative, {at}: {deriv2} instead of {fd2}");
				}
			}
		}

		/// <summary>
		/// An arc ending just below 2*pi: Angle.Quadrant yields 4 for its end angle, and HitTest fell into the default case
		/// of its switch statements, so it tested a whole quarter circle that does not belong to the arc. Border.GetPosition
		/// and Border.Clip depend on HitTest, so boolean operations went wrong (ShapeIt's UniteBug30).
		/// </summary>
		[TestMethod]
		public void HitTest_ArcEndingJustBelowTwoPi_DoesNotHitTheCircleOutsideTheArc()
		{
			Arc2D arc = new Arc2D(new GeoPoint2D(0, 0), 10, new Angle(Math.PI), new SweepAngle(2 * Math.PI - 1e-14 - Math.PI));
			Assert.AreEqual(4, (arc.StartAngle + arc.SweepAngle).Quadrant, "the case of this test: the end angle is in quadrant 4");

			GeoPoint2D outside = new GeoPoint2D(10 * Math.Cos(Math.PI / 4), 10 * Math.Sin(Math.PI / 4)); // on the circle at 45°
			BoundingRect atOutside = new BoundingRect(outside, 0.1, 0.1); // 0.2 x 0.2
			Assert.IsFalse(arc.HitTest(ref atOutside, false), "the circle at 45° is not part of the arc from 180° to 360°");

			GeoPoint2D inside = new GeoPoint2D(0, -10); // on the arc at 270°
			BoundingRect atInside = new BoundingRect(inside, 0.1, 0.1);
			Assert.IsTrue(arc.HitTest(ref atInside, false), "the arc at 270°");
		}
	}
}
