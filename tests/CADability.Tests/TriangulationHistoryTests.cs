using CADability.GeoObject;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;

namespace CADability.Tests
{
    /// <summary>
    /// The triangulation of a face is a function of the face and the precision only: it must not
    /// depend on what was triangulated before in the same process. It did: Triangulation counted
    /// the exchanges of diagonals, which it limits to 10000 checks, in a static field, so a face
    /// got no exchanges at all once the faces before it had used them up.
    /// </summary>
    [TestClass]
    public class TriangulationHistoryTests
    {
        public TestContext TestContext { get; set; }

        private List<Face> Load(string name)
        {
            string path = System.IO.Path.Combine(TestContext.DeploymentDirectory, name);
            Assert.IsTrue(File.Exists(path), name + " missing");
            Project pr;
            using (FileStream stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read)) pr = new JsonSerialize().FromStream(stream) as Project;
            Assert.IsNotNull(pr, "could not load " + name);
            List<Face> faces = new List<Face>();
            foreach (IGeoObject go in pr.GetActiveModel())
            {
                if (go is Face f) faces.Add(f);
                else if (go is Shell sh) faces.AddRange(sh.Faces);
                else if (go is Solid so) foreach (Shell shell in so.Shells) faces.AddRange(shell.Faces);
            }
            Assert.AreNotEqual(0, faces.Count, "no face in " + name);
            return faces;
        }

        private static string Hash(GeoPoint[] p3d, GeoPoint2D[] uv, int[] idx)
        {
            using MemoryStream ms = new MemoryStream();
            using (BinaryWriter bw = new BinaryWriter(ms, System.Text.Encoding.UTF8, true))
            {
                bw.Write(p3d.Length);
                foreach (GeoPoint p in p3d) { bw.Write(p.x); bw.Write(p.y); bw.Write(p.z); }
                bw.Write(uv.Length);
                foreach (GeoPoint2D p in uv) { bw.Write(p.x); bw.Write(p.y); }
                bw.Write(idx.Length);
                foreach (int i in idx) bw.Write(i);
            }
            using SHA256 sha = SHA256.Create();
            return Convert.ToHexString(sha.ComputeHash(ms.ToArray())).Substring(0, 16) + " (" + p3d.Length + " points, " + idx.Length / 3 + " triangles)";
        }

        private static double Size(List<Face> faces)
        {
            BoundingBox ext = BoundingBox.Empty;
            foreach (Face face in faces) ext.MinMax(face.GetExtent(0.0));
            return ext.Size;
        }

        /// <summary>The triangulations of all faces at three precisions, one entry per face, precision and kind</summary>
        private static List<string> Triangulate(List<Face> faces, bool simple)
        {
            double size = Size(faces);
            List<string> res = new List<string>();
            foreach (double factor in new double[] { 1e-2, 1e-3, 1e-4 })
            {
                for (int i = 0; i < faces.Count; i++)
                {
                    GeoPoint[] p3d; GeoPoint2D[] uv; int[] idx;
                    if (simple) faces[i].GetSimpleTriangulation(size * factor, false, out p3d, out uv, out idx, out int[] _);
                    else faces[i].GetTriangulation(size * factor, out p3d, out uv, out idx, out BoundingBox _);
                    res.Add("face " + i + " at " + factor + ": " + Hash(p3d, uv, idx));
                }
            }
            return res;
        }

        /// <summary>
        /// The refinement iterates sets of its edges, which are hashed by identity. The identity hash codes come from a
        /// generator per thread, each object that asks for one moves it on, so they differ with the history as well.
        /// The order of the sets must not depend on them.
        /// </summary>
        private static void MoveIdentityHashCodes(int count)
        {
            for (int i = 0; i < count; i++) RuntimeHelpers.GetHashCode(new object());
        }

        [TestMethod]
        [DeploymentItem(@"Files/BRep/ChamferBug1.cdb.json")]
        [DeploymentItem(@"Files/BRep/ChamferBug2.cdb.json")]
        [DeploymentItem(@"Files/BRep/UniteBug6.cdb.json")]
        [DataRow("ChamferBug1.cdb.json", true)]
        [DataRow("ChamferBug2.cdb.json", true)]
        [DataRow("ChamferBug1.cdb.json", false)]
        [DataRow("ChamferBug2.cdb.json", false)]
        public void triangulation_does_not_depend_on_what_was_triangulated_before(string file, bool simple)
        {
            List<string> first = Triangulate(Load(file), simple);
            for (int round = 1; round <= 3; round++)
            {
                // other faces first, and a different number of them (and of identity hash codes) in each round
                if (round > 1) Triangulate(Load("UniteBug6.cdb.json"), simple);
                MoveIdentityHashCodes(round);
                List<string> again = Triangulate(Load(file), simple);
                Assert.AreEqual(first.Count, again.Count);
                List<string> different = new List<string>();
                for (int i = 0; i < first.Count; i++)
                {
                    if (first[i] != again[i]) different.Add(first[i] + " -> " + again[i]);
                }
                Assert.AreEqual(0, different.Count, different.Count + " of " + first.Count + " triangulations of " + file
                    + " differ in round " + round + ":\n" + string.Join("\n", different.Take(10)));
            }
        }
    }
}
