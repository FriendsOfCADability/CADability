using CADability.GeoObject;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;

namespace CADability
{
    /// <summary>
    /// Reads STL files, ASCII or binary, and returns their triangles as <see cref="Shell"/>s of planar triangular
    /// faces. Adjacent triangles are connected, so every set of connected triangles becomes one shell. A shell without
    /// open edges can be turned into a solid with <see cref="Solid.MakeSolid(Shell)"/>, which
    /// <see cref="Project.ReadFromFile(string, string)"/> with the format "stl" does.
    /// </summary>
    public class ImportSTL
    {
        private StreamReader sr;
        private bool isASCII;
        private BinaryReader br;
        private int numdec = 0, numnum = 0; // to estimate the coordinate resolution of ASCII files from the number of decimal places

        /// <summary>
        /// Creates an importer.
        /// </summary>
        public ImportSTL()
        {
        }
        /// <summary>
        /// After a call to <see cref="Read(string)"/> this list contains the recognition result: for each recognized
        /// region a raw face on the fitted surface, colored by surface type (plane: green, cylinder: blue,
        /// cone: orange, sphere: red, torus: violet); unrecognized regions as gray triangles. Empty unless
        /// <see cref="RecognizeSurfaces"/> and <see cref="BuildRawFaces"/> are true.
        /// </summary>
        internal GeoObjectList RecognizedFaces { get; private set; }
        /// <summary>
        /// The triangle mesh created by the last call to <see cref="Read(string)"/>.
        /// </summary>
        internal StlTriangleMesh Mesh { get; private set; }
        /// <summary>
        /// The result of the surface recognition of the last call to <see cref="Read(string)"/>, null unless
        /// <see cref="RecognizeSurfaces"/> is true.
        /// </summary>
        internal StlSurfaceReconstruction Reconstruction { get; private set; }
        /// <summary>
        /// When true, <see cref="Read(string)"/> also runs the experimental surface recognition on the triangles and
        /// provides its result in <see cref="Reconstruction"/> (and <see cref="RecognizedFaces"/>, see
        /// <see cref="BuildRawFaces"/>). The default is false: the recognition makes reading 30 to 60 times slower
        /// (e.g. 0.06 s instead of 3.7 s for 4400 triangles) and does not change the returned shells, which consist of
        /// the planar triangles in either case.
        /// </summary>
        internal bool RecognizeSurfaces { get; set; } = false;
        /// <summary>
        /// Only used when <see cref="RecognizeSurfaces"/> is true. When true (the default), <see cref="Read(string)"/> also
        /// builds the raw faces (<see cref="RecognizedFaces"/>). Set to false to only run the surface recognition (populates
        /// <see cref="StlSurfaceReconstruction.Regions"/>), which skips the still fragile / incomplete stage 2 face building.
        /// </summary>
        internal bool BuildRawFaces { get; set; } = true;

        /// <summary>
        /// Reads the STL file, ASCII or binary, and returns the shells of connected triangles. A file that cannot be
        /// opened throws an <see cref="IOException"/>, a file that is not a STL file an <see cref="ApplicationException"/>.
        /// </summary>
        /// <param name="fileName">Path of the STL file</param>
        /// <returns>The shells, one for each set of connected triangles</returns>
        public Shell[] Read(string fileName)
        {
            using (Stream stream = File.Open(fileName, FileMode.Open, FileAccess.Read, FileShare.Read)) // may throw exceptions like "file not found" etc.
            {
                return Read(stream);
            }
        }

        /// <summary>
        /// Reads STL data, ASCII or binary, from memory and returns the shells of connected triangles, see
        /// <see cref="Read(string)"/>.
        /// </summary>
        /// <param name="byteArray">The contents of a STL file</param>
        /// <returns>The shells, one for each set of connected triangles</returns>
        public Shell[] Read(byte[] byteArray)
        {
            using (Stream stream = new MemoryStream(byteArray))
            {
                return Read(stream);
            }
        }

        /// <summary>
        /// Reads STL data, ASCII or binary, from a seekable stream, which the caller closes, and returns the shells of
        /// connected triangles, see <see cref="Read(string)"/>.
        /// </summary>
        /// <param name="stream">A seekable stream positioned at the start of the STL data</param>
        /// <returns>The shells, one for each set of connected triangles</returns>
        public Shell[] Read(Stream stream)
        {
            long startPosition = stream.Position;
            byte[] head = new byte[8];
            int headLength = stream.Read(head, 0, 8);
            if (headLength < 5) throw new ApplicationException("cannot read from stream");
            // an ASCII file may start with a UTF-8 byte order mark (the StreamReader in ReadMesh skips it)
            int s = (headLength >= 8 && head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF) ? 3 : 0;
            isASCII = head[s] == 's' && head[s + 1] == 'o' && head[s + 2] == 'l' && head[s + 3] == 'i' && head[s + 4] == 'd';
            stream.Position = startPosition;
            StlTriangleMesh mesh = ReadMesh(stream);
            if (mesh.TriangleCount == 0 && isASCII)
            {   // some binary STL files also start with "solid": try again in binary mode
                isASCII = false;
                numdec = numnum = 0;
                stream.Position = startPosition;
                mesh = ReadMesh(stream);
            }
            mesh.Finish();
            Mesh = mesh;
            RecognizedFaces = new GeoObjectList();
            Reconstruction = null;
            if (RecognizeSurfaces && mesh.TriangleCount > 0)
            {
                try
                {
                    double extent = mesh.Extent.Size;
                    double precision;
                    if (numnum > 0) precision = Math.Pow(10, -numdec / (double)numnum); // numdec/numnum is the average number of decimal places
                    else precision = extent * 1e-5; // binary STL: single precision floats
                    precision = Math.Max(Math.Min(precision, extent * 1e-3), extent * 1e-7);
                    Reconstruction = new StlSurfaceReconstruction(mesh, precision);
                    if (BuildRawFaces)
                    {
                        GeoObjectList rawFaces = Reconstruction.CreateRawFaces(); // inspect this list in the debugger to see the result
                        RecognizedFaces = rawFaces;
                    }
                    else
                    {
                        Reconstruction.Recognize(); // populate Regions only, skip the (stage 2) raw face building
                    }
                }
                catch (Exception ex) when (!(ex is ThreadAbortException || ex is OutOfMemoryException))
                {   // the surface recognition is still experimental: a failure must not prevent reading the triangles
                    Reconstruction = null;
                    RecognizedFaces = new GeoObjectList();
                }
            }
            // TODO (stage 2): build a Shell from the recognized surfaces with proper edges (intersection curves of
            // adjacent surfaces) and return it here. Until then the shells consist of the planar triangles.
            return ShellsFromMesh(mesh);
        }

        /// <summary>
        /// Creates a planar face for each triangle of the mesh, connects the faces by their common edges and returns
        /// one shell for each set of connected faces.
        /// </summary>
        private static Shell[] ShellsFromMesh(StlTriangleMesh mesh)
        {
            List<Shell> res = new List<Shell>();
            Vertex[] vertices = new Vertex[mesh.VertexCount];
            HashSet<Face> allFaces = new HashSet<Face>();
            for (int tri = 0; tri < mesh.TriangleCount; tri++)
            {
                try
                {
                    GeoPoint p1 = mesh.GetTrianglePoint(tri, 0);
                    GeoPoint p2 = mesh.GetTrianglePoint(tri, 1);
                    GeoPoint p3 = mesh.GetTrianglePoint(tri, 2);
                    PlaneSurface ps = new PlaneSurface(p1, p2, p3);
                    Vertex v1 = VertexOf(mesh, vertices, mesh.GetTriangleVertex(tri, 0));
                    Vertex v2 = VertexOf(mesh, vertices, mesh.GetTriangleVertex(tri, 1));
                    Vertex v3 = VertexOf(mesh, vertices, mesh.GetTriangleVertex(tri, 2));
                    Edge e1 = Vertex.SingleConnectingEdge(v1, v2);
                    if (e1 == null || e1.SecondaryFace != null) e1 = new Edge(Line.TwoPoints(v1.Position, v2.Position), v1, v2);
                    Edge e2 = Vertex.SingleConnectingEdge(v2, v3);
                    if (e2 == null || e2.SecondaryFace != null) e2 = new Edge(Line.TwoPoints(v2.Position, v3.Position), v2, v3);
                    Edge e3 = Vertex.SingleConnectingEdge(v3, v1);
                    if (e3 == null || e3.SecondaryFace != null) e3 = new Edge(Line.TwoPoints(v3.Position, v1.Position), v3, v1);
                    Face fc = Face.Construct();
                    fc.Surface = ps;
                    e1.SetFace(fc, e1.Vertex1 == v1);
                    e2.SetFace(fc, e2.Vertex1 == v2);
                    e3.SetFace(fc, e3.Vertex1 == v3);
                    fc.Set(ps, new Edge[][] { new Edge[] { e1, e2, e3 } });
                    allFaces.Add(fc);
                }
                catch (ModOpException)
                {
                    // empty triangle, plane construction failed
                }
            }
            while (allFaces.Count > 0)
            {
                res.Add(Shell.CollectConnected(allFaces));
            }
            return res.ToArray();
        }

        private static Vertex VertexOf(StlTriangleMesh mesh, Vertex[] vertices, int index)
        {
            if (vertices[index] == null) vertices[index] = new Vertex(mesh.GetVertex(index));
            return vertices[index];
        }

        private StlTriangleMesh ReadMesh(Stream stream)
        {
            StlTriangleMesh mesh = new StlTriangleMesh();
            uint expectedTriangles = uint.MaxValue;
            if (isASCII)
            {
                sr = new StreamReader(stream);
                br = null;
                sr.ReadLine(); // the "solid ..." title line
            }
            else
            {
                br = new BinaryReader(stream);
                sr = null;
                br.ReadBytes(80); // the header
                expectedTriangles = br.ReadUInt32();
            }
            for (uint i = 0; i < expectedTriangles; i++)
            {
                if (!GetNextTriangle(out GeoPoint p1, out GeoPoint p2, out GeoPoint p3, out GeoVector normal)) break;
                // the normal of the STL file determines the orientation, the vertex order in the mesh is made consistent with it
                if (((p2 - p1) ^ (p3 - p2)) * normal >= 0) mesh.AddTriangle(p1, p2, p3);
                else mesh.AddTriangle(p1, p3, p2);
            }
            sr = null;
            br = null; // the underlying stream is closed by the caller
            return mesh;
        }

        private void accumulatePrecision(params string[] number)
        {
            for (int i = 0; i < number.Length; i++)
            {
                if (number[i].IndexOf('.') > 0)
                {
                    ++numnum;
                    numdec += number[i].Length - number[i].IndexOf('.') - 1;
                }
            }
        }

        private bool ParseVertex(string line, string expectedTag, out GeoPoint p)
        {
            p = GeoPoint.Origin;
            if (line == null) return false;
            string[] parts = line.Trim().Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 4 || parts[0] != expectedTag) return false;
            NumberStyles style = NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent | NumberStyles.AllowLeadingSign;
            if (!double.TryParse(parts[1], style, CultureInfo.InvariantCulture, out double x)) return false;
            if (!double.TryParse(parts[2], style, CultureInfo.InvariantCulture, out double y)) return false;
            if (!double.TryParse(parts[3], style, CultureInfo.InvariantCulture, out double z)) return false;
            accumulatePrecision(parts[1], parts[2], parts[3]);
            p = new GeoPoint(x, y, z);
            return true;
        }

        private bool GetNextTriangle(out GeoPoint p1, out GeoPoint p2, out GeoPoint p3, out GeoVector normal)
        {
            p1 = p2 = p3 = GeoPoint.Origin;
            normal = GeoVector.NullVector;
            if (isASCII)
            {
                try
                {
                    if (sr.EndOfStream) return false;
                    string line = sr.ReadLine();
                    if (line == null) return false;
                    string[] facet = line.Trim().Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (facet.Length != 5 || facet[0] != "facet" || facet[1] != "normal") return false; // e.g. "endsolid"
                    NumberStyles style = NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent | NumberStyles.AllowLeadingSign;
                    if (!double.TryParse(facet[2], style, CultureInfo.InvariantCulture, out double nx)) return false;
                    if (!double.TryParse(facet[3], style, CultureInfo.InvariantCulture, out double ny)) return false;
                    if (!double.TryParse(facet[4], style, CultureInfo.InvariantCulture, out double nz)) return false;
                    if (sr.ReadLine()?.Trim() != "outer loop") return false;
                    if (!ParseVertex(sr.ReadLine(), "vertex", out p1)) return false;
                    if (!ParseVertex(sr.ReadLine(), "vertex", out p2)) return false;
                    if (!ParseVertex(sr.ReadLine(), "vertex", out p3)) return false;
                    if (sr.ReadLine()?.Trim() != "endloop") return false;
                    if (sr.ReadLine()?.Trim() != "endfacet") return false;
                    normal = new GeoVector(nx, ny, nz);
                    return true;
                }
                catch (IOException)
                {
                    return false;
                }
            }
            else
            {
                try
                {
                    if (br.BaseStream.Position + 50 > br.BaseStream.Length) return false; // 12 floats + 2 bytes attribute
                    normal = new GeoVector(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                    p1 = new GeoPoint(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                    p2 = new GeoPoint(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                    p3 = new GeoPoint(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                    br.ReadUInt16(); // attribute byte count, unused
                    return true;
                }
                catch (EndOfStreamException)
                {
                    return false;
                }
            }
        }
    }
}
