using CADability.GeoObject;

namespace CADability.Tests
{
    /// <summary>
    /// A clone of a <see cref="NurbsSurface"/> takes over the <see cref="ParallelepipedHull"/> of the original instead of
    /// building its own. That hull is built for the domain the original had at that time. While a face is read from a
    /// file without a stored domain, the domain grows from vertex to vertex (Face.SerializationDone) and the hull built in
    /// between covers a single point. A clone that took over such a hull did not find the intersection of a line with the
    /// surface: the boolean operation of version 1.x (BRepOperation) cloned its operands, so the edges of a box were not intersected with the inner
    /// NURBS wall of DifferenceTest4 (Files/BRep), and the difference kept a part of the wall it should have cut away.
    /// </summary>
    [TestClass]
    public class NurbsSurfaceCloneHullTests
    {
        /// <summary>A biquadratic surface over [0,1]x[0,1], a bump over the square 0..10 x 0..10 in the xy plane.</summary>
        private static NurbsSurface Bump()
        {
            GeoPoint[,] poles = new GeoPoint[3, 3];
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    poles[i, j] = new GeoPoint(5.0 * i, 5.0 * j, i == 1 && j == 1 ? 4.0 : 0.0);
            return new NurbsSurface(poles, null, new double[] { 0, 1 }, new double[] { 0, 1 }, new int[] { 3, 3 }, new int[] { 3, 3 }, 2, 2, false, false);
        }

        [TestMethod]
        public void CloneDoesNotTakeOverAHullOfAProvisionalDomain()
        {
            NurbsSurface original = Bump();
            // the provisional domain while a face is read: a single point, and a hull built for it
            original.Domain = new BoundingRect(0.1, 0.1, 0.1, 0.1);
            Assert.AreEqual(0.1, original.PositionOf(original.PointAt(new GeoPoint2D(0.1, 0.1))).x, 1e-6);
            NurbsSurface clone = (NurbsSurface)original.Clone();
            clone.Domain = new BoundingRect(0, 0, 1, 1);

            GeoPoint2D[] ips = clone.GetLineIntersection(new GeoPoint(5, 5, -10), GeoVector.ZAxis);
            Assert.AreEqual(1, ips.Length, "the vertical line through the middle hits the bump once");
            Assert.AreEqual(1.0, clone.PointAt(ips[0]).z, 1e-6);
        }

        [TestMethod]
        public void CloneStillTakesOverACoveringHull()
        {
            NurbsSurface original = Bump();
            original.Domain = new BoundingRect(0, 0, 1, 1);
            GeoPoint2D[] fromOriginal = original.GetLineIntersection(new GeoPoint(5, 5, -10), GeoVector.ZAxis);
            NurbsSurface clone = (NurbsSurface)original.Clone();
            clone.Domain = new BoundingRect(0, 0, 1, 1);
            GeoPoint2D[] fromClone = clone.GetLineIntersection(new GeoPoint(5, 5, -10), GeoVector.ZAxis);
            Assert.AreEqual(fromOriginal.Length, fromClone.Length);
            Assert.AreEqual(1, fromClone.Length);
            Assert.AreEqual(1.0, clone.PointAt(fromClone[0]).z, 1e-6);
        }
    }
}
