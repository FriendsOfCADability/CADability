using CADability.GeoObject;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.Serialization;

namespace CADability
{
    /// <summary>
    /// Describes a vertex of an <see cref="Edge"/>. A vertex is the start or endpoint of an edge.
    /// It connects at least two edges but can belong to any number of edges.
    /// </summary>

    [DebuggerDisplayAttribute("Vertex, hc = {hashCode.ToString()}"), Serializable()]
    public class Vertex : IComparable<Vertex>, IOctTreeInsertable, ISerializable, IDeserializationCallback, IJsonSerialize, IExportStep
    {
        private GeoPoint position;
        private HashSet<Edge> edges;
        Dictionary<Face, GeoPoint2D> uvposition; // a cache of already calculated uv positions on faces
        internal static int hashCodeCounter = 0;
        private int hashCode;
        private Edge[] deserializedEdges; // we need this, because we cannot serialize/deserialize HashSet<Edge>
        /// <summary>
        /// Creates a vertex at <paramref name="position"/> without edges. Edges are attached when they get this vertex as
        /// their start or end vertex (e.g. by <see cref="Edge.UseVertices(Vertex[])"/>).
        /// </summary>
        /// <param name="position">the position of the vertex</param>
        public Vertex(GeoPoint position)
        {
            this.position = position;
            edges = new HashSet<Edge>();
            uvposition = new Dictionary<Face, GeoPoint2D>();
            hashCode = System.Threading.Interlocked.Increment(ref hashCodeCounter) - 1;
            DebugBreak.OnVertexCreated(hashCode); // breaks if this hashCode was requested, e.g. via command line "-v:3435"
        }
        internal void AddEdge(Edge edge)
        {
            lock (edges)
            {
                edges.Add(edge);
                lock (uvposition)
                {
                    if (edge.PrimaryFace != null && edge.PrimaryFace.Surface != null && !uvposition.ContainsKey(edge.PrimaryFace))
                    {
                        uvposition[edge.PrimaryFace] = edge.PrimaryFace.PositionOf(position);
                    }
                    if (edge.SecondaryFace != null && edge.SecondaryFace.Surface != null && !uvposition.ContainsKey(edge.SecondaryFace))
                    {
                        uvposition[edge.SecondaryFace] = edge.SecondaryFace.PositionOf(position);
                    }
                }
            }
        }
        internal void AddEdge(Edge edge, GeoPoint2D pruv, GeoPoint2D scuv)
        {
            lock (edges)
            {
                edges.Add(edge);
                lock (uvposition)
                {
                    if (!uvposition.ContainsKey(edge.PrimaryFace))
                    {
                        uvposition[edge.PrimaryFace] = pruv;
                    }
                    if (!uvposition.ContainsKey(edge.SecondaryFace))
                    {
                        uvposition[edge.SecondaryFace] = scuv;
                    }
                }
            }
        }
        internal void AddEdge(Edge edge, GeoPoint2D pruv)
        {
            lock (edges)
            {
                edges.Add(edge);
                lock (uvposition)
                {
                    if (!uvposition.ContainsKey(edge.PrimaryFace))
                    {
                        uvposition[edge.PrimaryFace] = pruv;
                    }
                }
            }
        }
        internal void RemoveEdge(Edge edge)
        {
            lock (edges)
            {
                edges.Remove(edge);
            }
        }
        internal void RemoveAllEdges()
        {
            lock (edges)
            {
                edges.Clear();
            }
        }
        internal void Modify(ModOp m)
        {
            position = m * position;
        }
        /// <summary>
        /// Gets the position of this vertex
        /// </summary>
        public GeoPoint Position
        {
            get
            {
                return position;
            }
            internal set
            {
                position = value; // take care when setting the position of an existing vertex!
                uvposition.Clear();
            }
        }
        /// <summary>
        /// Gets the list of edges of this vertex
        /// </summary>
        public Edge[] Edges
        {
            get
            {
                lock (edges)
                {
                    return edges.ToArray();
                }
            }
        }
        /// <summary>
        /// Returns the edges of this vertex that belong to <paramref name="onThisFace"/> (as primary or secondary face).
        /// Normally these are two edges: the one arriving at and the one leaving the vertex in the loop of the face.
        /// </summary>
        /// <param name="onThisFace">the face</param>
        /// <returns>the edges of the face at this vertex</returns>
        public List<Edge> EdgesOnFace(Face onThisFace)
        {
            List<Edge> res = new List<Edge>();
            foreach (Edge edge in edges)
            {
                if (edge.PrimaryFace == onThisFace || edge.SecondaryFace == onThisFace)
                    res.Add(edge);
            }
            return res;
        }
        /// <summary>
        /// Returns a list of all edges in this vertex that satisfy the provided condition.
        /// </summary>
        /// <param name="pr">The condition</param>
        /// <returns>Edges that satisfy the condition</returns>
        public List<Edge> ConditionalEdges(Predicate<Edge> pr)
        {

            lock (edges)
            {
                List<Edge> res = new List<Edge>(edges.Where(e => pr(e)));
                return res;
            }
        }
        /// <summary>
        /// Returns the edges of this vertex that satisfy the provided condition, as a set (see
        /// <see cref="ConditionalEdges(Predicate{Edge})"/> for a list).
        /// </summary>
        /// <param name="pr">the condition</param>
        /// <returns>a new set with the edges that satisfy the condition</returns>
        public HashSet<Edge> ConditionalEdgesSet(Predicate<Edge> pr)
        {
            lock (edges)
            {
                return new HashSet<Edge>(edges.Where(e => pr(e)));
            }
        }
        internal void AddPositionOnFace(Face fc, GeoPoint2D uv)
        {
            lock (uvposition)
            {
                uvposition[fc] = uv;
            }
        }
        internal void RemovePositionOnFace(Face face)
        {
            lock (uvposition)
            {
                uvposition.Remove(face);
            }
        }
        /// <summary>
        /// Returns the position of this vertex in the parameter (u/v) space of the surface of <paramref name="fc"/>. The
        /// positions are cached per face: they are recorded when edges are attached and otherwise computed with
        /// <see cref="Face.PositionOf(GeoPoint)"/> on first request. For a vertex on the seam of a periodic surface the
        /// recorded value is the one consistent with the 2d curves of the edges, which a plain projection might not give.
        /// </summary>
        /// <param name="fc">the face</param>
        /// <returns>the u/v position of the vertex on the face</returns>
        public GeoPoint2D GetPositionOnFace(Face fc)
        {
            GeoPoint2D res;
            lock (uvposition)
            {
                if (uvposition.TryGetValue(fc, out res)) return res;
                GeoPoint2D uv = fc.PositionOf(position);
                uvposition[fc] = uv;
                return uv;
            }
        }
        /// <summary>
        /// The faces for which a u/v position of this vertex has been cached (see <see cref="GetPositionOnFace(Face)"/>),
        /// which normally are the faces of its edges. Use <see cref="InvolvedFaces"/> to get the faces from the edges
        /// directly.
        /// </summary>
        public Face[] Faces
        {
            get
            {
                lock (uvposition)
                {
                    List<Face> res = new List<Face>(uvposition.Keys);
                    return res.ToArray();
                }
            }
        }
        /// <summary>
        /// All faces that meet at this vertex, collected from the primary and secondary faces of its edges. A new set is
        /// created on each access.
        /// </summary>
        public HashSet<Face> InvolvedFaces
        {
            get
            {
                HashSet<Face> res = new HashSet<Face>();
                foreach (Edge edge in edges)
                {
                    res.Add(edge.PrimaryFace);
                    if (edge.SecondaryFace != null) res.Add(edge.SecondaryFace);
                }
                return res;
            }
        }
        /// <summary>
        /// The edges of this vertex as a new set (the same edges as <see cref="Edges"/>).
        /// </summary>
        public HashSet<Edge> AllEdges
        {
            get
            {
                return new HashSet<Edge>(edges);
            }
        }
        /// <inheritdoc/>
        public override int GetHashCode()
        {
            return hashCode;
        }
        /// <inheritdoc/>
        public override bool Equals(object obj)
        {
            Vertex other = obj as Vertex;
            if (other == null) return false;
            return other.hashCode == hashCode;
        }
        #region IComparable<Vertex> Members
        int IComparable<Vertex>.CompareTo(Vertex other)
        {
            return hashCode.CompareTo(other.hashCode);
        }
        #endregion
        /// <summary>
        /// Returns the edges that connect <paramref name="v1"/> and <paramref name="v2"/>, i.e. the edges that belong to both
        /// vertices. Usually there is at most one, but two faces may be connected by two different edges between the same
        /// vertices (e.g. the two halves of a circle).
        /// </summary>
        /// <param name="v1">the first vertex</param>
        /// <param name="v2">the second vertex</param>
        /// <returns>the common edges, empty when the vertices are not connected</returns>
        public static IEnumerable<Edge> ConnectingEdges(Vertex v1, Vertex v2)
        {
            lock (v1.edges)
            {
                return (v1.edges.Intersect(v2.edges));
            }
        }
        /// <summary>
        /// Returns an edge that connects <paramref name="v1"/> and <paramref name="v2"/>, or null when there is none. When
        /// several edges connect the two vertices, an arbitrary one of them is returned (see
        /// <see cref="ConnectingEdges(Vertex, Vertex)"/>).
        /// </summary>
        /// <param name="v1">the first vertex</param>
        /// <param name="v2">the second vertex</param>
        /// <returns>a connecting edge, or null</returns>
        public static Edge SingleConnectingEdge(Vertex v1, Vertex v2)
        {
            lock (v1.edges)
            {
                return v1.edges.Intersect(v2.edges).FirstOrDefault();
            }
        }

        internal IGeoObject DebugPoint
        {
            get
            {
                Point res = Point.Construct();
                res.Location = position;
                res.Symbol = PointSymbol.Cross;
                return res;
            }
        }

        internal void MergeWith(Vertex ev)
        {
            if (ev == this) return;
#if DEBUG
            HashSet<Edge> both = new HashSet<Edge>(edges.Intersect(ev.edges));
            double dist = Position | ev.Position;
#endif
            foreach (Edge edge in ev.Edges)
            {
                if (edge.PrimaryFace != null) edge.ReplaceVertex(ev, this);
            }
            lock (ev.uvposition)
            {
                foreach (KeyValuePair<Face, GeoPoint2D> kv in ev.uvposition)
                {
                    lock (uvposition)
                    {
                        if (!uvposition.ContainsKey(kv.Key)) uvposition[kv.Key] = kv.Value;
                    }
                }
            }
        }

        BoundingBox IOctTreeInsertable.GetExtent(double precision)
        {

            return new BoundingBox(position);
        }

        bool IOctTreeInsertable.HitTest(ref BoundingBox cube, double precision)
        {
            return cube.Contains(position, precision);
        }

        bool IOctTreeInsertable.HitTest(Projection projection, BoundingRect rect, bool onlyInside)
        {
            throw new NotImplementedException();
        }

        bool IOctTreeInsertable.HitTest(Projection.PickArea area, bool onlyInside)
        {
            throw new NotImplementedException();
        }

        double IOctTreeInsertable.Position(GeoPoint fromHere, GeoVector direction, double precision)
        {
            throw new NotImplementedException();
        }

        internal void AdjustCoordinate(GeoPoint p)
        {
            DebugBreak.Hit("Vertex.AdjustCoordinate", hashCode);
            GeoPoint mp = new GeoPoint(position, p); // point in between the two starting positions
            // collect all involved surfaces
            HashSet<Face> surfaces = new HashSet<Face>();
            foreach (Edge edg in edges)
            {
                surfaces.Add(edg.PrimaryFace);
                if (edg.SecondaryFace != null)
                    surfaces.Add(edg.SecondaryFace);
            }
            // find surfaces, which are not tangential at this position
            Dictionary<GeoVector, Face> nonTangentialSurfaces = new Dictionary<GeoVector, Face>();
            foreach (Face srf in surfaces)
            {
                GeoVector n = srf.Surface.GetNormal(srf.Surface.PositionOf(mp));
                if (n.IsNullVector()) continue; // a pole
                bool found = false;
                foreach (KeyValuePair<GeoVector, Face> kv in nonTangentialSurfaces)
                {
                    GeoVector cross = kv.Key.Normalized ^ n.Normalized;
                    double cl = cross.Length;
                    if (cl < 1e-3)
                    {
                        found = true;
                        break;
                    }
                }
                if (!found) nonTangentialSurfaces[n] = srf;
            }
            if (nonTangentialSurfaces.Count >= 3)
            {
                Face[] fcs = new Face[nonTangentialSurfaces.Count];
                nonTangentialSurfaces.Values.CopyTo(fcs, 0);
                GeoPoint2D uv1, uv2, uv3;
                Surfaces.NewtonIntersect(fcs[0].Surface, fcs[0].Area.GetExtent(), fcs[1].Surface, fcs[1].Area.GetExtent(), fcs[2].Surface, fcs[2].Area.GetExtent(), ref mp, out uv1, out uv2, out uv3);
                if ((!fcs[0].Area.Contains(uv1, true) && fcs[0].Area.Distance(uv1) > fcs[0].Area.GetExtent().Size * 1e-4)
                    || (!fcs[1].Area.Contains(uv2, true) && fcs[1].Area.Distance(uv2) > fcs[0].Area.GetExtent().Size * 1e-4)
                    || (!fcs[2].Area.Contains(uv3, true) && fcs[2].Area.Distance(uv3) > fcs[2].Area.GetExtent().Size * 1e-4))
                {
                    mp = position; // invalid recalculation, e.g.: three planes with a common intersection line like in 3567_0005_01_02.stp
                }
            }
            else if (nonTangentialSurfaces.Count == 2)
            {   // use the two non tangential surfaces and a plane perpendicular to both surfaces in that point
                // to calculate a good point
                Face[] fcs = new Face[nonTangentialSurfaces.Count];
                GeoVector[] nrm = new GeoVector[nonTangentialSurfaces.Count];
                nonTangentialSurfaces.Values.CopyTo(fcs, 0);
                nonTangentialSurfaces.Keys.CopyTo(nrm, 0);
                PlaneSurface pls = new PlaneSurface(new Plane(mp, nrm[0], nrm[1]));
                GeoPoint2D uv1, uv2, uv3;
                Surfaces.NewtonIntersect(fcs[0].Surface, fcs[0].Area.GetExtent(), fcs[1].Surface, fcs[1].Area.GetExtent(), pls, BoundingRect.HalfInfiniteBoundingRect, ref mp, out uv1, out uv2, out uv3);
            }

            position = mp;
            foreach (Edge edg in edges)
            {
                if (edg.Curve3D != null && edg.Vertex1 != edg.Vertex2)
                {
                    try
                    {
                        if (edg.Vertex1 == this && !Precision.IsEqual(edg.Curve3D.EndPoint, mp)) edg.Curve3D.StartPoint = mp;
                        else if (edg.Vertex2 == this && !Precision.IsEqual(edg.Curve3D.StartPoint, mp)) edg.Curve3D.EndPoint = mp;
                        else if (edg.Vertex1 != this && edg.Vertex2 != this) throw new ApplicationException("Edge-Vertex mismatch");
                    }
                    catch { }
                }
            }
        }

        #region IJsonSerialize Members
        /// <summary>
        /// Creates an empty vertex for the JSON deserialization (see <see cref="SetObjectData(IJsonReadData)"/>).
        /// </summary>
        protected Vertex()
        {
            edges = new HashSet<Edge>();
            uvposition = new Dictionary<Face, GeoPoint2D>();
            hashCode = System.Threading.Interlocked.Increment(ref hashCodeCounter) - 1;
            DebugBreak.OnVertexCreated(hashCode);
        }
        /// <summary>
        /// Writes this vertex for the JSON serialization (<see cref="IJsonSerialize"/>): its position and its edges (only
        /// the edges that belong to a face, since edges without faces cannot be restored).
        /// </summary>
        /// <param name="data">receives the properties</param>
        public void GetObjectData(IJsonWriteData data)
        {
            data.AddProperty("Position", position);
            List<Edge> usableEdges = new List<Edge>();
            foreach (Edge edge in edges)
            {
                if (edge.Owner is Face owner)
                {
                    if (edge.PrimaryFace == owner || edge.SecondaryFace == owner) usableEdges.Add(edge);
                    else
                    {
                        edge.Owner = edge.PrimaryFace;
                        usableEdges.Add(edge);
                    }
                }

            }
            data.AddProperty("Edges", usableEdges.ToArray());
        }
        /// <summary>
        /// Reads this vertex from the JSON serialization (<see cref="IJsonSerialize"/>), the counterpart of
        /// <see cref="GetObjectData(IJsonWriteData)"/>.
        /// </summary>
        /// <param name="data">the properties to read</param>
        public void SetObjectData(IJsonReadData data)
        {
            position = data.GetProperty<GeoPoint>("Position");
            edges = new HashSet<Edge>((data.GetProperty<Edge[]>("Edges")));
        }
        #endregion
        #region ISerializable
        void ISerializable.GetObjectData(SerializationInfo info, StreamingContext context)
        {
            info.AddValue("Position", position);
            info.AddValue("Edges", edges.ToArray());
        }

        void IDeserializationCallback.OnDeserialization(object sender)
        {
            edges = new HashSet<Edge>(deserializedEdges);
            deserializedEdges = null;
        }

        /// <summary>
        /// Constructor required by deserialization
        /// </summary>
        /// <param name="info">SerializationInfo</param>
        /// <param name="context">StreamingContext</param>
        protected Vertex(SerializationInfo info, StreamingContext context)
        {
            position = (GeoPoint)info.GetValue("Position", typeof(GeoPoint));
            deserializedEdges = (Edge[])info.GetValue("Edges", typeof(Edge[]));
            uvposition = new Dictionary<Face, GeoPoint2D>();
            hashCode = System.Threading.Interlocked.Increment(ref hashCodeCounter) - 1;
            DebugBreak.OnVertexCreated(hashCode);
        }

        /// <summary>
        /// Find an edge, which is leaving the vertex on the provided face
        /// </summary>
        /// <param name="onThisFace"></param>
        /// <returns></returns>
        internal Edge FindOutgoing(Face onThisFace)
        {
            HashSet<Edge> edgOnFace = onThisFace.AllEdgesSet;
            lock (edges)
            {
                foreach (Edge edg in edges.Intersect(edgOnFace))
                {
                    if (edg.StartVertex(onThisFace) == this) return edg;
                }
                return null;
            }
        }

        /// <summary>
        /// Find a connection (of edges) between startVertex and the first stopVertex on the provided face
        /// </summary>
        /// <param name="startVertex"></param>
        /// <param name="usableEdges">The edges that may be used for the connection</param>
        /// <param name="stopVertices"></param>
        /// <param name="onThisFace"></param>
        /// <returns></returns>
        internal static List<Edge> FindConnection(Vertex startVertex, HashSet<Edge> usableEdges, HashSet<Vertex> stopVertices, Face onThisFace)
        {
            List<Edge> res = new List<Edge>();
            do
            {
                Edge edg = startVertex.ConditionalEdgesSet(delegate (Edge e)
                {   // edges from usableEdges that start at startVertex (on onThisFace)
                    if (!usableEdges.Contains(e)) return false;
                    return e.StartVertex(onThisFace) == startVertex;
                }).First(); // this should be exactely one
                if (edg == null) return res; // this should never be the case
                res.Add(edg);
                startVertex = edg.EndVertex(onThisFace);
                if (stopVertices.Contains(startVertex)) return res;
            } while (res.Count < usableEdges.Count); // this condition should never be met, it is an emergency exit (maybe better throw an exception)
            return res;
        }

        internal static GeoPoint[] ToGeoPointArray(IEnumerable<Vertex> list)
        {
            List<GeoPoint> res = new List<GeoPoint>();
            foreach (Vertex vtx in list)
            {
                res.Add(vtx.position);
            }
            return res.ToArray();
        }

        int IExportStep.Export(ExportStep export, bool topLevel)
        {
            Vertex writtenAs = export.WrittenAs(this); // the two vertices at the ends of a seam are one in the file
            if (writtenAs != this) return (writtenAs as IExportStep).Export(export, topLevel);
            if (!export.VertexToDefInd.TryGetValue(this, out int vn))
            {
                // #43=CARTESIAN_POINT('Vertex',(25.,25.,50.));
                // #44=VERTEX_POINT('',#43) ;
                int cp = (Position as IExportStep).Export(export, false);
                vn = export.WriteDefinition("VERTEX_POINT('',#" + cp.ToString() + ")");
                export.VertexToDefInd[this] = vn;
            }
            return vn;
        }
        /// <summary>
        /// Check whether this vertex is a periodic vertex, i.e. there is another edge on another face, which has the same geometry
        /// Like a vertex on the seam of a cylinder
        /// </summary>
        /// <param name="face"></param>
        /// <returns></returns>
        internal bool IsPeriodicOnFace(Face face)
        {
            foreach (Edge edge in AllEdges)
            {
                if (edge.PrimaryFace == face || edge.SecondaryFace == face)
                {
                    if (edge.ConnectsSameSurfaces()) return true;
                }
            }
            return false;
        }

        #endregion
    }
}
