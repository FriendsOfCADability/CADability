using CADability;
using CADability.Curve2D;
using CADability.GeoObject;
using CADability.Substitutes;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using static CADability.GeoObject.ShellExtensions;
using Color = System.Drawing.Color;

namespace CADability.GeoObject
{
    public class RoundEdges : BlendEdges
    {
        double radius;
        /// <summary>
        /// - fillet: the face which rounds the edge
        /// - frontEnd: the two arcs at the end of the fillet face
        /// - tangent: the edges tangential to the primary face [0] and secondary face [1]
        /// </summary>
        /// <summary>
        /// Tool to round the given edges of a shell with the given radius.
        /// </summary>
        /// <param name="shell"></param>
        /// <param name="edges"></param>
        /// <param name="radius"></param>
        public RoundEdges(Shell shell, IEnumerable<Edge> edges, double radius) : base(shell, edges)
        {
            this.shell = shell;
            this.radius = Math.Abs(radius); // radius may not be negative
            // convexEdges and concaveEdges are set by the base class
        }

        /// <summary>
        /// Rounds the edges. Where convex and concave edges meet, this is done in stages, see <see cref="BlendEdges.PlanStages"/>.
        /// </summary>
        /// <returns>the rounded shell or null, if the selection is invalid (see <see cref="BlendEdges.CheckSelection"/>) or rounding failed</returns>
        public Shell? Execute()
        {
            return ExecuteStaged((s, edges) => new RoundEdges(s, edges, radius).ExecuteStage());
        }

        /// <summary>
        /// The radius must be smaller than the radius of curvature of the faces of each edge on the side of the fillet:
        /// a ball of a bigger radius cannot touch the face tangentially. Example: a box with vertical edges rounded by 5,
        /// whose bottom edges (lines and arcs) are rounded by 8. Making the bigger fillet first and then the smaller one
        /// works in such cases.
        /// </summary>
        protected override string? CheckSize()
        {
            foreach ((IEnumerable<Edge> edges, bool convex) in new[] { (convexEdges, true), (concaveEdges, false) })
            {
                foreach (Edge edge in edges)
                {
                    double curvature = MaxCurvatureTowardsBlend(edge, convex, radius, out GeoPoint p);
                    // the curvature is measured by finite differences (relative error about 1e-4), and a radius very close to
                    // the radius of curvature makes a degenerated fillet (a horn torus) anyhow
                    if (radius * curvature > 1.0 - 1e-3)
                    {
                        return $"The radius {radius:G6} is too large: at ({p.x:G6}, {p.y:G6}, {p.z:G6}) a face of the edge is curved with a radius of {1.0 / curvature:G6}. "
                            + "Use a smaller radius, or make the fillets with the bigger radius first and then the ones with the smaller radius.";
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// Rounds all edges in one operation. Convex and concave edges must not meet.
        /// </summary>
        private Shell? ExecuteStage()
        {
            // 1. make a raw fillet for each edge. The fillet is a swept circle around a spine curve. The spine curve is the intersection
            // of two offset surfaces of the adjacent faces. The fillet starts and ends with a circular arc and has two tangential edges to the adjacent faces.
            // Later we have to trim or extent the fillet faces to get a proper result. The end vertices of the edge lie in the planes of the front arcs.
            edgeToTool = createFillets();
#if DEBUG
            DebuggerContainer dcRaw = new DebuggerContainer();
            foreach (var item in edgeToTool)
            {
                dcRaw.Add(item.Value, Color.FromArgb(0xFF, 0xFF, 0x00, 0x00), 0);
            }
#endif
            // there are one or more edges meeting at a vertex.
            Dictionary<Vertex, List<Edge>> vertexToConvexEdges = createVertexToEdges(convexEdges);
            Dictionary<Vertex, List<Edge>> vertexToConcaveEdges = createVertexToEdges(concaveEdges);
            // at the dead ends the fillets must reach beyond the vertex, so that trimming them with the ending face closes the gap
            Dictionary<Edge, Dictionary<Vertex, double>> deadEndExtensions = ExtendToolsAtDeadEnds(vertexToConvexEdges.Concat(vertexToConcaveEdges));
            // fillets which continue each other tangentially are made as one tool
            BuildChainTools(FindTangentJunctions(vertexToConvexEdges.Concat(vertexToConcaveEdges)), deadEndExtensions);

            List<HashSet<Shell>> cutters = []; // convex edges: each set contains the shells of one cutter (material to remove), the fillet tool and maybe some patches
            List<HashSet<Shell>> fillers = []; // concave edges: each set contains the shells of one filler (material to add), the fillet tool and maybe some patches
            foreach (var ve in vertexToConvexEdges.Concat(vertexToConcaveEdges))
            {
                HashSet<Shell>? filletAndExtension = null;
                if (ve.Value.Count == 1)
                { // the fillet ends here, there are different cases:
                    // There is one or more "impact" faces
                    filletAndExtension = createDeadEndExtension(ve.Key, ve.Value[0], radius);
                }
                else if (ve.Value.Count == 2)
                {
                    filletAndExtension = createExtensionTwoEdges(ve.Key, ve.Value[0], ve.Value[1], 2 * radius);
                }
                else if (ve.Value.Count == 3)
                {
                    filletAndExtension = createExtensionThreeEdges(ve.Key, ve.Value[0], ve.Value[1], ve.Value[2]);
                }
                if (filletAndExtension != null)
                {
                    if (convexEdges.Contains(ve.Value[0])) cutters.Add(filletAndExtension);
                    else fillers.Add(filletAndExtension);
                }
            }
            Combine(cutters);
            Combine(fillers);

            // here we have the convex rounded edges as shells, which have to be subtracted from the shell on which the edges are to be rounded
            Dictionary<Edge, Edge> clonedEdges = [];
            Dictionary<Vertex, Vertex> clonedVertices = [];
            Dictionary<Face, Face> originalToModified = [];
            Shell? toOperateOn = shell.Clone(clonedEdges, clonedVertices, originalToModified);
            for (int i = 0; i < cutters.Count; i++)
            {
                foreach (var item in cutters[i])
                {
                    BooleanOperation bo = new BooleanOperation();
                    bo.SetShells(toOperateOn, item, BooleanOperation.Operation.difference);
                    var edgeLiesInFace = item.UserData.GetData("CADability.BlendTool.EdgeLiesInFace") as Dictionary<Edge, (Face face, bool forward)>;
                    var edgeEndsInFace = item.UserData.GetData("CADability.BlendTool.EdgeEndsInFace") as Dictionary<Edge, HashSet<Face>>;
                    if (edgeLiesInFace != null && edgeEndsInFace != null)
                    {
                        if (originalToModified != null)
                        {
                            Lookup(edgeLiesInFace, originalToModified);
                            Lookup(edgeEndsInFace, originalToModified);
                        }
                        bo.EdgeLiesInFace = edgeLiesInFace;
                        bo.EdgeEndsInFace = edgeEndsInFace;
                    }
                    Shell[] roundedShells = bo.Execute();
                    if (roundedShells != null && roundedShells.Length == 1)
                    {
                        toOperateOn = roundedShells[0];
                        if (originalToModified == null) originalToModified = bo.OriginalToClonedFaces;
                        else AppendLookup(originalToModified, bo.OriginalToClonedFaces);
                        AppendLookup(originalToModified, bo.SplittedFaces);
                    }
                    else return null; // the boolean operation failed: a partially rounded shell would look like a valid result
                }
            }
            for (int i = 0; i < fillers.Count; i++)
            {
                foreach (var item in fillers[i])
                {
                    BooleanOperation bo = new BooleanOperation();
                    bo.SetShells(toOperateOn, item, BooleanOperation.Operation.union);

                    var edgeLiesInFace = item.UserData.GetData("CADability.BlendTool.EdgeLiesInFace") as Dictionary<Edge, (Face face, bool forward)>;
                    var edgeEndsInFace = item.UserData.GetData("CADability.BlendTool.EdgeEndsInFace") as Dictionary<Edge, HashSet<Face>>;
                    if (edgeLiesInFace != null && edgeEndsInFace != null)
                    {
                        if (originalToModified != null)
                        {
                            Lookup(edgeLiesInFace, originalToModified);
                            Lookup(edgeEndsInFace, originalToModified);
                        }
                        bo.EdgeLiesInFace = edgeLiesInFace;
                        bo.EdgeEndsInFace = edgeEndsInFace;
                    }
                    Shell[] roundedShells = bo.Execute();
                    if (roundedShells != null && roundedShells.Length == 1)
                    {
                        toOperateOn = roundedShells[0];
                        if (originalToModified == null) originalToModified = bo.OriginalToClonedFaces;
                        else AppendLookup(originalToModified, bo.OriginalToClonedFaces);
                        AppendLookup(originalToModified, bo.SplittedFaces);
                    }
                    else return null; // the boolean operation failed: a partially rounded shell would look like a valid result
                }
            }

            return toOperateOn;
        }

        private HashSet<Shell>? createExtensionThreeEdges(Vertex vtx, Edge edge1, Edge edge2, Edge edge3)
        {
            // find the fillets for these edges
            Shell? fillet1 = ToolOf(edge1);
            Shell? fillet2 = ToolOf(edge2);
            Shell? fillet3 = ToolOf(edge3);
            if (fillet1 == null || fillet2 == null || fillet3 == null) return null;

            // find the end faces of the fillets at this vertex
            Face? endFace1 = EndFaceAt(fillet1, vtx);
            Face? endFace2 = EndFaceAt(fillet2, vtx);
            Face? endFace3 = EndFaceAt(fillet3, vtx);
            if (endFace1 == null || endFace2 == null || endFace3 == null) return null;
            // find the swept faces of the fillets
            Face? sweptFace1 = SweptFaceAt(fillet1, vtx);
            Face? sweptFace2 = SweptFaceAt(fillet2, vtx);
            Face? sweptFace3 = SweptFaceAt(fillet3, vtx);
            if (sweptFace1 == null || sweptFace2 == null || sweptFace3 == null) return null;
            ISurfaceOfExtrusion? sweptSurface1 = sweptFace1.Surface as ISurfaceOfExtrusion;
            ISurfaceOfExtrusion? sweptSurface2 = sweptFace2.Surface as ISurfaceOfExtrusion;
            ISurfaceOfExtrusion? sweptSurface3 = sweptFace3.Surface as ISurfaceOfExtrusion;
            if (sweptSurface1 == null || sweptSurface2 == null || sweptSurface3 == null) return null;
            ICurve spine1 = sweptSurface1.Axis(sweptFace1.Domain);
            ICurve spine2 = sweptSurface2.Axis(sweptFace2.Domain);
            ICurve spine3 = sweptSurface3.Axis(sweptFace3.Domain);
            double [] ipp = Curves.Intersect(spine1, spine2, true);
            GeoPoint sp = vtx.Position;
            if (ipp.Length>0) sp = ipp.Select(spine1.PointAt).MinBy(p => (p | vtx.Position));
            var cp = Curves.FindCommonPoint([spine1, spine2, spine3], sp, null, 1E-6, 1E-6, 1E-8, 100);

            if (cp.SumOfSquaredDistances < Precision.eps)
            {
                // this is the center of the sphere, no we need the three arcs at the end faces to define the sphere
                ICurve arc1 = sweptSurface1.ExtrusionDirectionIsV ? sweptFace1.Surface.FixedV(cp.Parameters[0], sweptFace1.Domain.Left, sweptFace1.Domain.Right)
                    : sweptFace1.Surface.FixedU(cp.Parameters[0], sweptFace1.Domain.Bottom, sweptFace1.Domain.Top);
                ICurve arc2 = sweptSurface2.ExtrusionDirectionIsV ? sweptFace2.Surface.FixedV(cp.Parameters[1], sweptFace2.Domain.Left, sweptFace2.Domain.Right)
                    : sweptFace2.Surface.FixedU(cp.Parameters[1], sweptFace2.Domain.Bottom, sweptFace2.Domain.Top);
                ICurve arc3 = sweptSurface3.ExtrusionDirectionIsV ? sweptFace3.Surface.FixedV(cp.Parameters[2], sweptFace3.Domain.Left, sweptFace3.Domain.Right)
                    : sweptFace3.Surface.FixedU(cp.Parameters[2], sweptFace3.Domain.Bottom, sweptFace3.Domain.Top);
                // The sphere of ShapeIt's Make3D.MakeSphere: the faces of a "tennis ball" without poles. Master's MakeSphere
                // (two half spheres with poles, kept for its own boolean operations) has its poles on the planes which cut
                // the corner patch here, and BooleanOperation lost the cut in two of the eight octants: rounding all edges
                // of a box missed two corner patches.
                Shell[] sphereShells = Make3D.SewFaces(Face.MakeNonPolarSphere(cp.Point, this.radius * GeoVector.ZAxis));
                if (sphereShells == null || sphereShells.Length != 1) return null;
                Solid sphere = Solid.MakeSolid(sphereShells[0]);
                Solid box = Make3D.MakeBox(cp.Point - 2 * radius * GeoVector.XAxis - 2 * radius * GeoVector.YAxis - 2 * radius * GeoVector.ZAxis, 4 * radius * GeoVector.XAxis, 4 * radius * GeoVector.YAxis, 4 * radius * GeoVector.ZAxis); // a box big egnough
                double pos = spine1.PositionOf(cp.Point);
                Plane pln;
                if (pos > 0.5) pln = new Plane(cp.Point, -spine1.DirectionAt(pos));
                else pln = new Plane(cp.Point, spine1.DirectionAt(pos));
                Shell[] parts = BooleanOperation.SplitByPlane(box.Shell, pln).upperPart;
                if (parts.Length != 1) return null;
                pos = spine2.PositionOf(cp.Point);
                if (pos > 0.5) pln = new Plane(cp.Point, -spine2.DirectionAt(pos));
                else pln = new Plane(cp.Point, spine2.DirectionAt(pos));
                parts = BooleanOperation.SplitByPlane(parts[0], pln).upperPart;
                if (parts.Length != 1) return null;
                pos = spine3.PositionOf(cp.Point);
                if (pos > 0.5) pln = new Plane(cp.Point, -spine3.DirectionAt(pos));
                else pln = new Plane(cp.Point, spine3.DirectionAt(pos));
                parts = BooleanOperation.SplitByPlane(parts[0], pln).upperPart;
                if (parts.Length != 1) return null;
                Solid[] boxMinusSphere = BooleanOperation.Subtract(Solid.MakeSolid(parts[0]), sphere);
                if (boxMinusSphere.Length != 1) return null;
                Shell part = (boxMinusSphere[0].Shell.Clone() as Shell)!;
                foreach (var vertex in boxMinusSphere[0].Shell.Vertices)
                {
                    if (Math.Abs((vertex.Position | cp.Point) - radius) < Precision.eps && vertex.Edges.Any(e => e.Curve3D is Line))
                    {
                        pln = new Plane(vertex.Position, vertex.Position - cp.Point);
                        Shell[] tmp = BooleanOperation.SplitByPlane(part, pln).upperPart;
                        if (tmp.Length != 1) return null;
                        part = tmp[0];
                    }
                }
                if (part != null) return new HashSet<Shell>([fillet1, fillet2, fillet3, part]);
                else return new HashSet<Shell>([fillet1, fillet2, fillet3]);
            }
            int si1 = Curves.Intersect(spine1, spine2, out double[] par1, out double[] par2, out GeoPoint[] intersection);
            //double[] si2 = Curves.Intersect(spine2, spine3, true);
            //double[] si3 = Curves.Intersect(spine3, spine1, true);
            //GeoPoint p1 = spine1.PointAt(si1[0]);
            //GeoPoint p2 = spine2.PointAt(si2[0]);
            //GeoPoint p3 = spine3.PointAt(si3[0]);

            return null;
        }

        protected Shell? CreateConcavePatchX(Shell fillet1Shell, Shell fillet2Shell, Face commonFace, Vertex vtx, Edge edge1, Edge edge2)
        {
            // this is the connection of two fillets which meet at the vertex
            // try to make a torus-like segment to fill the gap
            Edge? thirdEdge = vtx.AllEdges.Except([edge1, edge2]).TheOnlyOrDefault();
            // in most cases we have a vertex with three faces meeting, so one common face and one third edge
            // if there are more than three faces meeting at the vertex, we cannot handle this currently
            if (commonFace == null || thirdEdge == null) return null;
            GeoVector normalCommon = commonFace.Surface.GetNormal(vtx.GetPositionOnFace(commonFace)).Normalized;
            // for brevity:
            Face touchedByFillet1 = Edge.CommonFace(edge1, thirdEdge);
            Face touchedByFillet2 = Edge.CommonFace(edge2, thirdEdge);
            GeoVector normal1 = touchedByFillet1.Surface.GetNormal(vtx.GetPositionOnFace(touchedByFillet1)).Normalized;
            GeoVector normal2 = touchedByFillet2.Surface.GetNormal(vtx.GetPositionOnFace(touchedByFillet2)).Normalized;
            bool forwardConnected;
            if (edge1.EndVertex(commonFace) == edge2.StartVertex(commonFace)) forwardConnected = true;
            else if (edge1.StartVertex(commonFace) == edge2.EndVertex(commonFace)) forwardConnected = false;
            else return null; // edges are not connected properly
            double orientation = (forwardConnected ? 1 : -1) * normalCommon * (normal1 ^ normal2); // >0: convex, <0: concave, ==0: tangential
            Face? fillet1 = fillet1Shell.Faces.Where(f => f.UserData.Contains("CADability.BlendTool.SweptFace")).TheOnlyOrDefault();
            Face? fillet2 = fillet2Shell.Faces.Where(f => f.UserData.Contains("CADability.BlendTool.SweptFace")).TheOnlyOrDefault();
            ICurve? spine1 = (fillet1.Surface as ISurfaceOfExtrusion)?.Axis(fillet1.Domain);
            ICurve? spine2 = (fillet2.Surface as ISurfaceOfExtrusion)?.Axis(fillet2.Domain);
            // the fillets "overshoot" the leading edge, which they are rounding, so we should find an intersection with the third edge.
            // the fillets should stop ehere and a toroidal surface should connect the two fillets
            // it is a tangential intersection here, there should be only one intersection point
            fillet1.Surface.Intersect(thirdEdge.Curve3D, fillet1.Domain, out GeoPoint[] ips1, out GeoPoint2D[] uvs1, out double[] uOnCurve1);
            fillet2.Surface.Intersect(thirdEdge.Curve3D, fillet2.Domain, out GeoPoint[] ips2, out GeoPoint2D[] uvs2, out double[] uOnCurve2);
            if (ips1 == null || ips2 == null || ips1.Length != 1 || ips2.Length != 1) return null; // no intersection found, should not happen
            ISurface aroundThirdEdge = SweptCircleSurface.MakePipeSurface(thirdEdge.Curve3D, radius, -(fillet1.Surface.GetNormal(uvs1[0]).Normalized + fillet2.Surface.GetNormal(uvs2[0]).Normalized));
            BoundingRect aroundThirdEdgeDomain;
            if ((aroundThirdEdge as ISurfaceOfExtrusion)!.ExtrusionDirectionIsV) aroundThirdEdgeDomain = new BoundingRect(0, 0, 2 * Math.PI, 1);
            else aroundThirdEdgeDomain = new BoundingRect(0, 0, 1, 2 * Math.PI);
            // two points (start and endpoint) on the toroidal spine:
            GeoPoint tor1 = ips1[0] - radius * fillet1.Surface.GetNormal(uvs1[0]).Normalized;
            GeoPoint tor2 = ips2[0] - radius * fillet2.Surface.GetNormal(uvs2[0]).Normalized;
#if DEBUG
            Face dbgAround = Face.MakeFace(aroundThirdEdge, aroundThirdEdgeDomain);
#endif

            ISurface offset = commonFace.Surface.GetOffsetSurface(-radius);
            if (offset != null)
            {
                IDualSurfaceCurve[] dsc = offset.GetDualSurfaceCurves(commonFace.Domain, aroundThirdEdge, aroundThirdEdgeDomain, [ips1[0], ips2[0]]);
                ICurve? toroidalSpine = null;
                double minLength = double.MaxValue;
                for (int i = 0; i < dsc.Length; i++)
                {
                    if (dsc[i].Curve3D.IsClosed)
                    {   // we might cross to 1/0 bound
                        // but it should not cross as we have choosen the seam of aroundThirdEdge accordingly
                    }
                    ICurve ts = dsc[i].Curve3D.Clone();
                    double pos1 = ts.PositionOf(tor1);
                    double pos2 = ts.PositionOf(tor2);
                    if (Math.Abs(pos2 - pos1) > 0.5 && ts.IsClosed)
                    {
                        ts.Trim(Math.Max(pos1, pos2), Math.Min(pos1, pos2));
                        if ((ts.StartPoint | tor1) + (ts.EndPoint | tor2) > (ts.StartPoint | tor2) + (ts.EndPoint | tor1)) ts.Reverse();
                    }
                    else
                    {
                        if (pos1 > pos2)
                        {
                            ts.Reverse();
                            pos1 = 1 - pos1;
                            pos2 = 1 - pos2;
                        }
                        ts.Trim(pos1, pos2);
                    }
                    if (ts.Length < minLength)
                    {
                        minLength = ts.Length;
                        toroidalSpine = ts;
                    }
                }
                if (toroidalSpine != null)
                {
                    ISurface connectingToroid = SweptCircleSurface.MakePipeSurface(toroidalSpine, radius, commonFace.Surface.GetNormal(commonFace.Surface.PositionOf(vtx.Position)));
                    Face dbgpatch = Face.MakeFace(connectingToroid, new BoundingRect(0, -Math.PI / 2, 1, Math.PI / 2));
                    return null;
                    PlaneSurface pln1 = new PlaneSurface(new Plane(toroidalSpine.StartPoint, -toroidalSpine.StartDirection));
                    Face toClipWith1 = Face.MakeFace(pln1, new BoundingRect(GeoPoint2D.Origin, radius * 1.1, radius * 1.1));
                    PlaneSurface pln2 = new PlaneSurface(new Plane(toroidalSpine.EndPoint, toroidalSpine.EndDirection));
                    Face toClipWith2 = Face.MakeFace(pln2, new BoundingRect(GeoPoint2D.Origin, radius * 1.1, radius * 1.1));
                    Face fillet1Clipped = BooleanOperation.ClipFace(fillet1, toClipWith1).TheOnlyOrDefault();
                    Face fillet2Clipped = BooleanOperation.ClipFace(fillet2, toClipWith2).TheOnlyOrDefault();
                    bool tangentialEdgeGoesFrom1to2 = false; // the tangential edge on the common face connects fillet1 and fillet2, but in which direction?
                    if (fillet1Clipped != null && fillet2Clipped != null)
                    {
                        // create the torus face, which is not a real torus but a segment of a swept circle surface
                        // the two fillet faces have two edges of the torus face a third edge is the (tangential) intersection with the common face, the fourth
                        // edge is the segment of the third edge
                        // find the edges
                        Edge? arcEdgeOn1 = null, arcEdgeOn2 = null, tangentialEdge = null, thirdEdgeSegment = null;
                        GeoPoint tangentialp1 = GeoPoint.Invalid, tangentialp2 = GeoPoint.Invalid; // points on the tangential edge
                        GeoPoint thirdEdgep1 = GeoPoint.Invalid, thirdEdgep2 = GeoPoint.Invalid; // points on the third edge
                        Face torusFace = Face.Construct();
                        foreach (Edge edge in fillet1Clipped.AllEdges)
                        {
                            if (Math.Abs(pln1.GetDistance(edge.Vertex1.Position)) < Precision.eps && Math.Abs(pln1.GetDistance(edge.Vertex2.Position)) < Precision.eps)
                            {
                                ICurve2D onct = connectingToroid.GetProjectedCurve(edge.Curve3D, 0.0);
                                if (edge.Forward(fillet1Clipped))
                                {
                                    onct.Reverse();
                                    edge.SetFace(torusFace, onct, false);
                                }
                                else
                                {
                                    edge.SetFace(torusFace, onct, true);
                                }
                                arcEdgeOn1 = edge;
                                if (Math.Abs(commonFace.Surface.GetDistance(edge.StartVertex(fillet1Clipped).Position)) < Precision.eps)
                                {
                                    tangentialp1 = edge.StartVertex(fillet1Clipped).Position;
                                    tangentialEdgeGoesFrom1to2 = false;
                                }
                                else thirdEdgep1 = edge.StartVertex(fillet1Clipped).Position;
                                if (Math.Abs(commonFace.Surface.GetDistance(edge.EndVertex(fillet1Clipped).Position)) < Precision.eps)
                                {
                                    tangentialp1 = edge.EndVertex(fillet1Clipped).Position;
                                    tangentialEdgeGoesFrom1to2 = true;
                                }
                                else thirdEdgep1 = edge.EndVertex(fillet1Clipped).Position;
                            }
                        }
                        foreach (Edge edge in fillet2Clipped.AllEdges)
                        {
                            if (Math.Abs(pln2.GetDistance(edge.Vertex1.Position)) < Precision.eps && Math.Abs(pln2.GetDistance(edge.Vertex2.Position)) < Precision.eps)
                            {
                                ICurve2D onct = connectingToroid.GetProjectedCurve(edge.Curve3D, 0.0);
                                if (edge.Forward(fillet2Clipped))
                                {
                                    onct.Reverse();
                                    edge.SetFace(torusFace, onct, false);
                                }
                                else
                                {
                                    edge.SetFace(torusFace, onct, true);
                                }
                                arcEdgeOn2 = edge;
                                if (Math.Abs(commonFace.Surface.GetDistance(edge.Vertex1.Position)) < Precision.eps) tangentialp2 = edge.Vertex1.Position;
                                else thirdEdgep2 = edge.Vertex1.Position;
                                if (Math.Abs(commonFace.Surface.GetDistance(edge.Vertex2.Position)) < Precision.eps) tangentialp2 = edge.Vertex2.Position;
                                else thirdEdgep2 = edge.Vertex2.Position;
                            }
                        }
                        if (arcEdgeOn1 == null || arcEdgeOn2 == null) return null; // no edges found, should not happen
                        if (!tangentialp1.IsValid || !tangentialp2.IsValid) return null; // we need two points to make the tangential edge
                                                                                         // find a domain on connectingToroid. it is in both directions (u and v) less than 180°
                                                                                         // so we can adjust the uv points close to each other
                        BoundingRect toroidDomain = BoundingRect.EmptyBoundingRect;
                        foreach (Edge edg in (List<Edge>)[arcEdgeOn1, arcEdgeOn2])
                        {
                            GeoPoint2D uv = connectingToroid.PositionOf(edg.Vertex1.Position);
                            if (!toroidDomain.IsEmpty()) SurfaceHelper.AdjustPeriodic(connectingToroid, toroidDomain, ref uv);
                            toroidDomain.MinMax(uv);
                            uv = connectingToroid.PositionOf(edg.Vertex2.Position);
                            SurfaceHelper.AdjustPeriodic(connectingToroid, toroidDomain, ref uv);
                            toroidDomain.MinMax(uv);
                        }
                        // we must have two points on the common face here and two curves (arcs)

                        // construct the edge segment on the third edge between the two intersection points
                        double pos1 = thirdEdge.Curve3D.PositionOf(ips1[0]);
                        double pos2 = thirdEdge.Curve3D.PositionOf(ips2[0]);
                        if (pos1 > pos2) (pos1, pos2) = (pos2, pos1);
                        ICurve tes = thirdEdge.Curve3D.Clone();
                        tes.Trim(pos1, pos2); // this is the connection between the two arcs on thirdEdge
                        if (tangentialEdgeGoesFrom1to2)
                        {
                            if ((tes.StartPoint | thirdEdgep1) + (tes.EndPoint | thirdEdgep2) > (tes.StartPoint | thirdEdgep2) + (tes.EndPoint | thirdEdgep1)) tes.Reverse();
                        }
                        else
                        {
                            if ((tes.StartPoint | thirdEdgep2) + (tes.EndPoint | thirdEdgep1) > (tes.StartPoint | thirdEdgep1) + (tes.EndPoint | thirdEdgep2)) tes.Reverse();
                        }
                        thirdEdgeSegment = new Edge(torusFace, tes, torusFace, connectingToroid.GetProjectedCurve(tes, 0.0), true);

                        // construct the tangential edge on the common face
                        IDualSurfaceCurve? onCommonFace = connectingToroid.GetDualSurfaceCurves(toroidDomain, commonFace.Surface, commonFace.Domain, [tangentialp1, tangentialp2]).TheOnlyOrDefault();
                        if (onCommonFace == null)
                        {
                            onCommonFace = new InterpolatedDualSurfaceCurve(commonFace.Surface, commonFace.Domain, connectingToroid, toroidDomain, tangentialp1, tangentialp2, true);
                        }
                        if (onCommonFace == null) return null; // there must be a tangential intersection between the connecting toroid and the common face
                        if (tangentialEdgeGoesFrom1to2) onCommonFace.Trim(tangentialp2, tangentialp1);
                        else onCommonFace.Trim(tangentialp1, tangentialp2);
                        tangentialEdge = new Edge(torusFace, onCommonFace.Curve3D, torusFace, onCommonFace.Curve2D1, true);
#if DEBUG
                        DebuggerContainer dbg3d = new DebuggerContainer();
                        dbg3d.Add(arcEdgeOn1.Curve3D as IGeoObject, arcEdgeOn1.GetHashCode());
                        dbg3d.Add(arcEdgeOn2.Curve3D as IGeoObject, arcEdgeOn2.GetHashCode());
                        dbg3d.Add(tangentialEdge.Curve3D as IGeoObject, tangentialEdge.GetHashCode());
                        dbg3d.Add(thirdEdgeSegment.Curve3D as IGeoObject, thirdEdgeSegment.GetHashCode());
                        DebuggerContainer dbg2d = new DebuggerContainer();
                        dbg2d.Add(arcEdgeOn1.Curve2D(torusFace), Color.Red, arcEdgeOn1.GetHashCode());
                        dbg2d.Add(arcEdgeOn2.Curve2D(torusFace), Color.Red, arcEdgeOn2.GetHashCode());
                        dbg2d.Add(tangentialEdge.Curve2D(torusFace), Color.Red, tangentialEdge.GetHashCode());
                        dbg2d.Add(thirdEdgeSegment.Curve2D(torusFace), Color.Red, thirdEdgeSegment.GetHashCode());
#endif

                        // construct the "torus" face
                        if (tangentialEdgeGoesFrom1to2) torusFace.Set(connectingToroid, [[arcEdgeOn2, tangentialEdge, arcEdgeOn1, thirdEdgeSegment]], false);
                        else torusFace.Set(connectingToroid, [[arcEdgeOn1, tangentialEdge, arcEdgeOn2, thirdEdgeSegment]], false);
                        // now we substitute fillet1 and fillet2 by fillet1Clipped and fillet2Clipped
                        // we must do this in edgeToFillet and patchToFillets

                    }
                }
            }
            return null;
        }
        /// <summary>
        /// Create a fillet as a single face, consisting of a ISurfaceOfExtrusion surface (cylinder, torus, sweptCircle) and four edges:
        /// two arcs at the ends and two tangential curves to the adjacent faces
        /// </summary>
        /// <param name="edges"></param>
        /// <returns> a dictionary with
        /// - fillet: the face the bounds of the edge
        /// - frontEnd: the two arcs at the end of the fillet face
        /// - tangent: the edges tangential to the primary face [0] and secondary face [1]
        /// for each edge
        /// </returns>
        private Dictionary<Edge, Shell> createFillets()
        {
            Dictionary<Edge, Shell> edgeToFillet = new();
            var edgesToRound = convexEdges.Select(e => (edge: e, isConvex: true)).Concat(concaveEdges.Select(e => (edge: e, isConvex: false)));

            foreach (var (edgeToRound, isConvex) in edgesToRound)
            {
                Shell? filletShell = MakeFilletShell(edgeToRound, radius, isConvex);
                if (filletShell != null)
                {
                    filletShell.CopyAttributes(edgeToRound.PrimaryFace);
                    edgeToFillet[edgeToRound] = filletShell;
                }
            }
            return edgeToFillet;
        }


        private bool curveIntersectsShell(ICurve curve)
        {
            for (int i = 0; i < shell.Faces.Length; i++)
            {
                shell.Faces[i].Intersect(curve, out GeoPoint[] ip, out GeoPoint2D[] uvOnFace, out double[] uOnCurve);
                for (int k = 0; k < uOnCurve.Length; k++)
                {
                    if (-Precision.eps <= uOnCurve[k] && uOnCurve[k] <= 1.0 + Precision.eps && shell.Faces[i].Contains(ref uvOnFace[k], true)) return true;
                }
            }
            return false;
        }
        /// <summary>
        /// Create a closed shell, which has to be removed from the shell containing the edge to round this edge
        /// </summary>
        /// <param name="edgeToRound"></param>
        /// <param name="radius"></param>
        /// <param name="convex"></param>
        /// <returns></returns>
        private Shell? MakeFilletShell(Edge edgeToRound, double radius, bool convex)
        {
            return MakeExtendedFilletShell(edgeToRound, radius, convex, 0.0, 0.0);
        }

        /// <summary>
        /// Like <see cref="MakeFilletShell"/>, but the fillet is made along the edge extended by <paramref name="extendStart"/>
        /// and <paramref name="extendEnd"/> beyond its start and end point (with respect to the primary face).
        /// </summary>
        private Shell? MakeExtendedFilletShell(Edge edgeToRound, double radius, bool convex, double extendStart, double extendEnd)
        {
            FilletPiece? piece = MakeFilletPiece(edgeToRound, radius, convex, extendStart, extendEnd, null);
            if (piece == null) return null;
            Shell[] sf = Make3D.SewFaces(piece.Faces.ToArray());
            Shell? res = (sf != null && sf.Length > 0) ? sf[0] : null;
            piece.Tag(extendStart > 0.0, extendEnd > 0.0);
            if (res != null && !piece.Extended) AddHints(res, [piece]);
#if DEBUG
            bool? ok = res?.CheckConsistency();
#endif
            return res;
        }

        /// <summary>
        /// The faces of the fillet of one edge, not yet sewn together, and what is known about them: which of their curves
        /// lie in which face of the shell to be rounded (hints for the <see cref="BooleanOperation"/>).
        /// </summary>
        private class FilletPiece
        {
            public Edge Edge = null!;
            public List<Face> Faces = [];
            public Face SweptFace = null!;
            public Face? LeftEndFace, RightEndFace; // null where the fillet runs out or ends in a tangential junction
            public bool Extended;
            /// <summary>curves which lie in a face of the shell, in the order of their priority (a later one overrides an earlier one)</summary>
            public List<(ICurve curve, Face shellFace, Face toolFace)> LiesInFace = [];
            /// <summary>curves which end in the two faces of the edge</summary>
            public List<ICurve> EndsInFaces = [];

            public void Tag(bool extendedStart, bool extendedEnd)
            {
                RightEndFace?.UserData.Add("CADability.BlendTool.EndFace", "endface"); // categorize faces
                LeftEndFace?.UserData.Add("CADability.BlendTool.EndFace", "endface");
                if (extendedStart) LeftEndFace?.UserData.Add("CADability.BlendTool.Extended", "extended"); // reaches beyond the edge
                if (extendedEnd) RightEndFace?.UserData.Add("CADability.BlendTool.Extended", "extended");
                SweptFace.UserData.Add("CADability.BlendTool.SweptFace", "sweptface");
            }
        }

        /// <summary>
        /// The edges play a role in the BooleanOperation, so we store which edge of <paramref name="tool"/> lies or ends
        /// in which face: the BooleanOperation doesn't need to calculate intersections which are already known.
        /// </summary>
        private static void AddHints(Shell tool, IEnumerable<FilletPiece> pieces)
        {
            Dictionary<Edge, (Face face, bool forward)> edgeLiesInFace = [];
            Dictionary<Edge, HashSet<Face>> edgeEndsInFace = [];
            foreach (Edge edg in tool.Edges)
            {
                if (edg.Curve3D == null) continue;
                foreach (FilletPiece piece in pieces)
                {
                    foreach ((ICurve curve, Face shellFace, Face toolFace) in piece.LiesInFace)
                    {
                        if (edg.Curve3D.SameGeometry(curve, Precision.eps)) edgeLiesInFace[edg] = (shellFace, edg.Forward(toolFace));
                    }
                    foreach (ICurve curve in piece.EndsInFaces)
                    {
                        if (edg.Curve3D.SameGeometry(curve, Precision.eps)) edgeEndsInFace[edg] = [piece.Edge.PrimaryFace, piece.Edge.SecondaryFace];
                    }
                }
            }
            tool.UserData.Add("CADability.BlendTool.EdgeLiesInFace", edgeLiesInFace);
            tool.UserData.Add("CADability.BlendTool.EdgeEndsInFace", edgeEndsInFace);
        }

        /// <summary>
        /// The faces of the fillet of <paramref name="edgeToRound"/>, see <see cref="MakeExtendedFilletShell"/>. At the vertices
        /// of the <paramref name="junctions"/> the fillet does not get an end face: it ends in the cross section of the ball
        /// common to both fillets of the junction, and its faces on the shell end in the tangent edge or in the curve from
        /// the vertex to the contact point on the common face (see <see cref="TangentJunction"/>). The faces of the fillets
        /// of a chain then fit together without any end faces in between.
        /// </summary>
        private FilletPiece? MakeFilletPiece(Edge edgeToRound, double radius, bool convex, double extendStart, double extendEnd,
            IEnumerable<TangentJunction>? junctions)
        {
            TangentJunction? leftJunction = junctions?.FirstOrDefault(j => j.Vertex == edgeToRound.StartVertex(edgeToRound.PrimaryFace));
            TangentJunction? rightJunction = junctions?.FirstOrDefault(j => j.Vertex == edgeToRound.EndVertex(edgeToRound.PrimaryFace));
            /* Zum Weitermachen:
             * Die Spine Kurve für die SweptCircleSurface Fläche entsteht natürlich aus dem Schnitt der beiden Offset Flächen.
             * Aber wie lang soll die werden?
             * Die erste Idee, die Ebenen senkrecht zur "leadingEdge" an den beiden Enden ist keine gute Begrenzung
             * vor allem, weil der Kreis von SweptCircleSurface i.A. nicht in den Ebenen liegt. Besser wäre es, die Spine Kurve
             * möglichst lang zu machen und ihre senkrecht Projektion auf die beiden Flächen mit den Face Grenzen clippen.
             * Wie aber Anfang und Ende der Spine Kurve finden? Mir scheint es da keine einfache geometrische Lösung zu geben.
             * Man könnte die senkrechten Ebenen am Anfang und Ende versuchsweise um "radius" nach außen schieben,
             * damit "filletAxisLeft/Right" bestimmen und schauen, bo die Fußpunkte noch in den beiden Flächen liegen.
             * 
             * */
            ISurface topSurface = edgeToRound.PrimaryFace.Surface.Clone(); // for previty
            ISurface bottomSurface = edgeToRound.SecondaryFace.Surface.Clone();
            ICurve leadingEdge = edgeToRound.Curve3D.Clone();
            if (!edgeToRound.Forward(edgeToRound.PrimaryFace)) leadingEdge.Reverse(); // always forward on topSurface
            // the domains of the two faces, extended when the fillet has to reach beyond the edge
            BoundingRect topFaceDomain = edgeToRound.PrimaryFace.Domain;
            BoundingRect bottomFaceDomain = edgeToRound.SecondaryFace.Domain;
            bool extended = extendStart > 0.0 || extendEnd > 0.0;
            if (extended)
            {   // the fillet is made along a longer edge: the intersection of the two surfaces beyond the vertices
                ICurve? longer = ExtendIntersectionCurve(leadingEdge, topSurface, ref topFaceDomain, bottomSurface, ref bottomFaceDomain, extendStart, extendEnd);
                if (longer == null) return null;
                leadingEdge = longer;
            }
            ICurve edgeCurve = extended ? leadingEdge : edgeToRound.Curve3D; // used to find domains
            ISurface topOffset, bottomOffset;
            if (convex)
            {
                topOffset = topSurface.GetOffsetSurface(-radius);
                bottomOffset = bottomSurface.GetOffsetSurface(-radius);
            }
            else
            {
                topOffset = topSurface.GetOffsetSurface(radius);
                bottomOffset = bottomSurface.GetOffsetSurface(radius);
            }
            if (topOffset == null || bottomOffset == null) return null; // e.g. a sphere shrinking to a point
            topOffset.Domain = topFaceDomain;
            bottomOffset.Domain = bottomFaceDomain;
            // construct the two planes at the front and end side of the fillet
            // we did move them a little bit outwards but rejected this solution again, because we need it at the exact endposition sometimes
            GeoPoint filletAxisLeft = leadingEdge.StartPoint; // a first guess for the intersection, typically a good start
            GeoPoint filletAxisRight = leadingEdge.EndPoint; // the start and endpoint of the axis (spine) of the swept circle
            BoundingRect plnBounds = new BoundingRect(GeoPoint2D.Origin, radius, radius);
            BoundingRect topDomain = topFaceDomain; // the domains of the top and bottom surfaces may be a little bit bigger than the original domains
            BoundingRect bottomDomain = bottomFaceDomain;
            // if (!CADability.GeoObject.Surfaces.IntersectThreeSurfaces(topOffset, topFaceDomain, bottomOffset, bottomFaceDomain, leftPlane, plnBounds, ref filletAxisLeft, out GeoPoint2D uv11, out GeoPoint2D uv12, out GeoPoint2D uv13)) return null;

            // find start and endpoint for the fillet axis
            // these are the points where the endpoints of the leading edge have their perpendicular foot points 
            // on the fillet axis
            // Where the two faces are tangential at an end of the edge (e.g. a miter edge between two fillets, which runs out
            // on the face below them), the fillet runs out in a point: the ball touches both faces in the end point of the edge.
            // There the spine point is known directly (the offset surfaces touch each other there, so the foot point
            // iteration does not converge), and there is no end face.
            GeoVector normalLeft = GeoVector.NullVector, normalRight = GeoVector.NullVector;
            bool runsOutLeft = leftJunction == null && RunsOutAt(edgeToRound, leadingEdge.StartPoint, out normalLeft);
            bool runsOutRight = rightJunction == null && RunsOutAt(edgeToRound, leadingEdge.EndPoint, out normalRight);
            if (runsOutLeft && runsOutRight) return null; // no fillet at all, or the edge is tangential somewhere in between
            double towardsSpine = convex ? -radius : radius; // the normals point outward
            GeoPoint2D uv11 = topOffset.PositionOf(leadingEdge.StartPoint); // start values for TryFootPointOnIntersectionCurveLM
            GeoPoint2D uv12 = bottomOffset.PositionOf(leadingEdge.StartPoint);
            GeoPoint fp;
            if (leftJunction != null)
            {   // the spine ends in the center of the ball common to both fillets of the junction
                filletAxisLeft = leftJunction.Center;
                uv11 = topOffset.PositionOf(filletAxisLeft);
                uv12 = bottomOffset.PositionOf(filletAxisLeft);
            }
            else if (runsOutLeft)
            {
                filletAxisLeft = leadingEdge.StartPoint + towardsSpine * normalLeft;
                uv11 = topOffset.PositionOf(filletAxisLeft);
                uv12 = bottomOffset.PositionOf(filletAxisLeft);
            }
            else if (SurfaceIntersectionFootPoint.TryFootPointOnIntersectionCurveLM(topOffset, bottomOffset, leadingEdge.StartPoint, ref uv11, ref uv12, out fp, polish: true))
            {
                filletAxisLeft = fp;
            }
            else return null; // maybe we should try with a better start point
            GeoPoint2D uv21 = topOffset.PositionOf(leadingEdge.EndPoint); // start values for TryFootPointOnIntersectionCurveLM
            GeoPoint2D uv22 = bottomOffset.PositionOf(leadingEdge.EndPoint);
            if (rightJunction != null)
            {
                filletAxisRight = rightJunction.Center;
                uv21 = topOffset.PositionOf(filletAxisRight);
                uv22 = bottomOffset.PositionOf(filletAxisRight);
            }
            else if (runsOutRight)
            {
                filletAxisRight = leadingEdge.EndPoint + towardsSpine * normalRight;
                uv21 = topOffset.PositionOf(filletAxisRight);
                uv22 = bottomOffset.PositionOf(filletAxisRight);
            }
            else if (SurfaceIntersectionFootPoint.TryFootPointOnIntersectionCurveLM(topOffset, bottomOffset, leadingEdge.EndPoint, ref uv21, ref uv22, out fp, polish: true))
            {
                filletAxisRight = fp;
            }
            else return null;
            // the four points lt, lb, rt, rb are the vertices of the swept circle face (two of them coincide where the fillet runs out)
            GeoPoint lb, lt;
            if (runsOutLeft) lt = lb = leadingEdge.StartPoint;
            else if (leftJunction != null)
            {   // the exact contact points, the tangent edge and the curve on the common face end there
                lt = leftJunction.ContactPoint(edgeToRound.PrimaryFace);
                lb = leftJunction.ContactPoint(edgeToRound.SecondaryFace);
            }
            else
            {
                lt = FootPoint(edgeToRound.PrimaryFace.Surface, filletAxisLeft);
                lb = FootPoint(edgeToRound.SecondaryFace.Surface, filletAxisLeft);
            }
            if (!lb.IsValid || !lt.IsValid) return null;
            GeoPoint rb, rt; // FootPoint is more precise than FindTangentialIntersectionPoint
            if (runsOutRight) rt = rb = leadingEdge.EndPoint;
            else if (rightJunction != null)
            {
                rt = rightJunction.ContactPoint(edgeToRound.PrimaryFace);
                rb = rightJunction.ContactPoint(edgeToRound.SecondaryFace);
            }
            else
            {
                rt = FootPoint(edgeToRound.PrimaryFace.Surface, filletAxisRight);
                rb = FootPoint(edgeToRound.SecondaryFace.Surface, filletAxisRight);
            }
            if (!rb.IsValid || !rt.IsValid) return null;
            PlaneSurface? leftPlane = runsOutLeft ? null : new PlaneSurface(new Plane(filletAxisLeft, lb - filletAxisLeft, lt - filletAxisLeft));
            PlaneSurface? rightPlane = runsOutRight ? null : new PlaneSurface(new Plane(filletAxisRight, rt - filletAxisRight, rb - filletAxisRight));

            SurfaceHelper.AdjustPeriodic(topSurface, topDomain, ref uv11);
            SurfaceHelper.AdjustPeriodic(bottomSurface, bottomDomain, ref uv12);
            topDomain.MinMax(uv11);
            bottomDomain.MinMax(uv12);
            // if (!CADability.GeoObject.Surfaces.IntersectThreeSurfaces(topOffset, topFaceDomain, bottomOffset, bottomFaceDomain, rightPlane, plnBounds, ref filletAxisRight, out GeoPoint2D uv21, out GeoPoint2D uv22, out GeoPoint2D uv23)) return null;
            SurfaceHelper.AdjustPeriodic(topSurface, topDomain, ref uv21);
            SurfaceHelper.AdjustPeriodic(bottomSurface, bottomDomain, ref uv22);
            topDomain.MinMax(uv21);
            bottomDomain.MinMax(uv22);
            // Where the fillet runs out, the spine ends in a point where the offset surfaces touch each other: their intersection
            // branches there (e.g. two crossing ellipses for two cylinders), and the intersection curve found may be a different
            // or a longer branch. A point in the middle of the spine decides which branch is the right one.
            GeoPoint? spineMiddle = null;
            if (runsOutLeft || runsOutRight)
            {
                GeoPoint m = leadingEdge.PointAt(0.5);
                GeoPoint2D uvm1 = topOffset.PositionOf(m), uvm2 = bottomOffset.PositionOf(m);
                if (!SurfaceIntersectionFootPoint.TryFootPointOnIntersectionCurveLM(topOffset, bottomOffset, m, ref uvm1, ref uvm2, out GeoPoint mfp, polish: true)) return null;
                spineMiddle = mfp;
            }
            IDualSurfaceCurve? filletAxisCurve = topOffset.GetDualSurfaceCurves(topDomain, bottomOffset, bottomDomain, new List<GeoPoint>([filletAxisLeft, filletAxisRight]))
                .MinBy(dsc => dsc.Curve3D.DistanceTo(filletAxisLeft) + dsc.Curve3D.DistanceTo(filletAxisRight) + (spineMiddle.HasValue ? dsc.Curve3D.DistanceTo(spineMiddle.Value) : 0.0));
            if (filletAxisCurve == null) return null;
            ICurve spine = filletAxisCurve.Curve3D;
            if (spineMiddle.HasValue)
            {
                if (spine.DistanceTo(spineMiddle.Value) > Precision.eps) return null; // the right branch was not found
                bool endsMatch = ((spine.StartPoint | filletAxisLeft) < Precision.eps && (spine.EndPoint | filletAxisRight) < Precision.eps)
                    || ((spine.StartPoint | filletAxisRight) < Precision.eps && (spine.EndPoint | filletAxisLeft) < Precision.eps);
                if (!endsMatch)
                {
                    spine = spine.Clone();
                    TrimCurve(spine, filletAxisLeft, filletAxisRight, spineMiddle.Value);
                }
            }
            ISurface sweptCircle;
            sweptCircle = SweptCircleSurface.MakePipeSurface(spine, radius, spine.PointAt(0.5) - leadingEdge.PointAt(0.5));
            ISurfaceOfExtrusion? sweptCircleExtrusion = sweptCircle as ISurfaceOfExtrusion;
            if (sweptCircleExtrusion == null) return null; // sweptCircle must always be a ISurfaceOfExtrusion. this is to satisfy the compiler

            // we need bounds for sweptCircle to enable Makeface to use BoxedSurface methods
            // we use the middle point of the axis to round as a starting position for the bounds
            GeoPoint2D uvm = sweptCircle.PositionOf(edgeCurve.PointAt(0.3));
            BoundingRect ext = new BoundingRect(uvm);
            uvm = sweptCircle.PositionOf(edgeCurve.PointAt(0.7));
            SurfaceHelper.AdjustPeriodic(sweptCircle, ext, ref uvm);
            ext.MinMax(uvm);
            sweptCircle.Domain = ext;
            uvm = sweptCircle.PositionOf(edgeCurve.StartPoint); // sweptCircle mus adjust the period according to its bounds
            ext.MinMax(uvm);
            uvm = sweptCircle.PositionOf(edgeCurve.EndPoint); // sweptCircle mus adjust the period according to its bounds
            ext.MinMax(uvm);
            // the extent goes along the spine of the sweptCircle, in the other direction (of the circle) we go from -90° to +90° relative to the edge
            if (sweptCircleExtrusion.ExtrusionDirectionIsV)
            {
                ext.Left -= Math.PI / 2;
                ext.Right += Math.PI / 2;
            }
            else
            {
                ext.Bottom -= Math.PI / 2;
                ext.Top += Math.PI / 2;
            }
            sweptCircle.Domain = ext;
#if DEBUG
            GeoObjectList dbgsws = (sweptCircle as ISurfaceImpl).DebugGrid;
            GeoObjectList dbgswd = (sweptCircle as ISurfaceImpl).DebugDirectionsGrid;
#endif
            Face sweptFace;
            // how to test for correct orientation of the sweptCircle?
            // The normal of the swept circle must point towards the filletAxisCurve, it must be a concave surface 
            GeoPoint facnt = spine.PointAt(0.5);
            GeoPoint lecnt = leadingEdge.PointAt(0.5);
            GeoPoint2D facnt2d = sweptCircle.PositionOf(new GeoPoint(facnt, lecnt));
            GeoVector testNormal = sweptCircle.GetNormal(facnt2d);
            GeoPoint testPoint = sweptCircle.PointAt(facnt2d);
            if (testNormal * (spine.PointAt(0.5) - testPoint) < 0) sweptCircle.ReverseOrientation();
            // find the tangential curves at the "long" sides of the sweptSurface

            //GeoPoint2D uvswc, uvs;
            //if (BoxedSurfaceExtension.FindTangentialIntersectionPoint(rightPlane.Location, rightPlane.Normal, sweptCircle, bottomSurface, out uvswc, out uvs))
            //{
            //    GeoPoint ipswc = sweptCircle.PointAt(uvswc);
            //    GeoPoint ips = bottomSurface.PointAt(uvs);
            //    rb = new GeoPoint(ipswc, ips); // both points should be almost identical
            //}
            //else return null;
            //if (BoxedSurfaceExtension.FindTangentialIntersectionPoint(rightPlane.Location, rightPlane.Normal, sweptCircle, topSurface, out uvswc, out uvs))
            //{
            //    GeoPoint ipswc = sweptCircle.PointAt(uvswc);
            //    GeoPoint ips = topSurface.PointAt(uvs);
            //    rt = new GeoPoint(ipswc, ips); // both points should be almost identical
            //}
            //else return null;
            ICurve? lid2crv3 = null; // no arc where the fillet runs out
            if (rightPlane != null)
            {
                Arc2D arc2DOnRightPlane = new Arc2D(rightPlane.PositionOf(filletAxisRight), radius, rightPlane.PositionOf(rb), rightPlane.PositionOf(rt), false);
                if (Math.Abs(arc2DOnRightPlane.SweepAngle) > Math.PI) arc2DOnRightPlane.Complement();
                lid2crv3 = rightPlane.Make3dCurve(arc2DOnRightPlane);
                // start and endpoint should be correct. Setting them here might change the radius, which leads to even worse
                // numerical problems
                lid2crv3.Reverse();
            }
            // lid2crv3.EndPoint | rb should be 0
            //if (BoxedSurfaceExtension.FindTangentialIntersectionPoint(leftPlane.Location, leftPlane.Normal, sweptCircle, bottomSurface, out uvswc, out uvs))
            //{
            //    GeoPoint ipswc = sweptCircle.PointAt(uvswc);
            //    GeoPoint ips = bottomSurface.PointAt(uvs);
            //    lb = new GeoPoint(ipswc, ips); // both points should be almost identical
            //}
            //else return null;
            //if (BoxedSurfaceExtension.FindTangentialIntersectionPoint(leftPlane.Location, leftPlane.Normal, sweptCircle, topSurface, out uvswc, out uvs))
            //{
            //    GeoPoint ipswc = sweptCircle.PointAt(uvswc);
            //    GeoPoint ips = topSurface.PointAt(uvs);
            //    lt = new GeoPoint(ipswc, ips); // both points should be almost identical
            //}
            //else return null;
            ICurve? lid1crv3 = null;
            if (leftPlane != null)
            {
                Arc2D arc2DOnLeftPlane = new Arc2D(leftPlane.PositionOf(filletAxisLeft), radius, leftPlane.PositionOf(lt), leftPlane.PositionOf(lb), false);
                if (Math.Abs(arc2DOnLeftPlane.SweepAngle) > Math.PI) arc2DOnLeftPlane.Complement();
                lid1crv3 = leftPlane.Make3dCurve(arc2DOnLeftPlane);
                // don't set start and enpoint. They are precise, and setting them might change the radius, which is bad numerically
                lid1crv3.Reverse(); // to debug: lid1crv3.EndPoint | lt , lid1crv3.StartPoint | lb
            }
            // if sweptCircle has a periodic spine, which is more than half the period, it is not egnough to use the middle point and the two endpoints
            // for calculationg the domain. instead we use points at 0.3 and 0.7, which is with a distanc of 0.4 less than half the period
            // and the other points are close to the bounds of the interval
            GeoPoint2D cntuv = sweptCircle.PositionOf(edgeCurve.PointAt(0.3));
            BoundingRect sweptBounds = new BoundingRect(cntuv);
            foreach (GeoPoint p in new List<GeoPoint>([edgeCurve.PointAt(0.7), rt, rb, lt, lb]))
            {
                GeoPoint2D uv = sweptCircle.PositionOf(p);
                SurfaceHelper.AdjustPeriodic(sweptCircle, sweptBounds, ref uv);
                sweptBounds.MinMax(uv);
            }

            ICurve? topCurve = null, bottomCurve = null;
            if (sweptCircle is SweptCircleSurface sc)
            {   // The intersections with the two surfaces are tangential and not very stable, but they are known: the contact
                // point of a spine point is the point of the surface, whose offset is the spine point (see PipeContact).
                SpineRange(sc.Spine, filletAxisLeft, filletAxisRight, out double tLeft, out double tRight);
                topCurve = PipeContactCurve.Create(topSurface, sc, lt, tLeft, rt, tRight);
                bottomCurve = PipeContactCurve.Create(bottomSurface, sc, rb, tRight, lb, tLeft);
            }
            else
            {
                IDualSurfaceCurve[] tcCandidates = topSurface.GetDualSurfaceCurves(topFaceDomain, sweptCircle, sweptBounds, new List<GeoPoint>([lt, rt]));
                topCurve = tcCandidates.Select(c => c.Curve3D).MinBy(c => c.DistanceTo(lt) + c.DistanceTo(rt));
                if (topCurve == null) return null;
                // with exactely half arcs this reverses the arc whereas "Trimm" yields the other half
                // the inner point decides which part of a closed curve (e.g. a full circle) is the tangential curve
                TrimCurve(topCurve, lt, rt, FootPoint(topSurface, spine.PointAt(0.5)));
                IDualSurfaceCurve[] bcCandidates = bottomSurface.GetDualSurfaceCurves(bottomFaceDomain, sweptCircle, sweptBounds, new List<GeoPoint>([rb, lb]));
                bottomCurve = bcCandidates.Select(c => c.Curve3D).MinBy(c => c.DistanceTo(lb) + c.DistanceTo(rb));
                if (bottomCurve == null) return null;
                TrimCurve(bottomCurve, rb, lb, FootPoint(bottomSurface, spine.PointAt(0.5)));
            }

            // end of the provisional phase: drop the guessed domain so MakeFace derives the real one
            // from the edges below (see the remarks on ISurface.Domain)
            sweptCircle.Domain = BoundingRect.EmptyBoundingRect;
            // topCurve.EndPoint | lid2crv3.StartPoint should be 0 and rt | lid2crv3.StartPoint
            // lid2crv3.EndPoint | bottomCurve.StartPoint should be 0 
            // lid1crv3.StartPoint | bottomCurve.EndPoint should be 0
            // where the fillet runs out, the two tangential curves meet in a point and there is no arc
            sweptFace = Face.MakeFace(sweptCircle, new ICurve?[] { topCurve, bottomCurve, lid2crv3, lid1crv3 }.OfType<ICurve>().ToArray());

            //sweptFace = Face.MakeFace(sweptCircle, [e1, e2, e3, e4]);

            // when the leading edge goes from left to right, we look from top onto the primary face. the leading edge is the lower outline of the primary face. The e2 is on the right side.
            // Now we want to construct the right end face of the rounding wedge. All edges are forward on the swept circle, i.e. Vertex1 and Vertex2 are start and endpoints.
            // The swept circle points to the outward.
            ICurve? topRight = null, topLeft = null, bottomRight = null, bottomLeft = null;
            if (rightJunction != null)
            {   // no end face: the faces on the shell end in the tangent edge or the curve on the common face
                topRight = rightJunction.SideCurve(edgeToRound.PrimaryFace, leadingEdge.EndPoint, rt);
                bottomRight = rightJunction.SideCurve(edgeToRound.SecondaryFace, rb, leadingEdge.EndPoint);
                if (topRight == null || bottomRight == null) return null;
            }
            else if (rightPlane != null && lid2crv3 != null)
            {
                IDualSurfaceCurve[] dsctr = rightPlane.GetDualSurfaceCurves(plnBounds, edgeToRound.PrimaryFace.Surface, topFaceDomain, [leadingEdge.EndPoint, lid2crv3.StartPoint], null);
                topRight = dsctr.MinBy(dsc => dsc.Curve3D.DistanceTo(leadingEdge.EndPoint) + dsc.Curve3D.DistanceTo(lid2crv3.StartPoint))?.Curve3D; // when there are more, take the one closest to the endpoints
                // we should not trim topLeft and topRight, it may lead to numerical problems
                // but we need to trimm it. There must be another solution for numerical precision
                topRight?.Trim(topRight.PositionOf(leadingEdge.EndPoint), topRight.PositionOf(lid2crv3.StartPoint));
                IDualSurfaceCurve[] dscbr = rightPlane.GetDualSurfaceCurves(plnBounds, edgeToRound.SecondaryFace.Surface, bottomFaceDomain, [lid2crv3.EndPoint, leadingEdge.EndPoint], null);
                bottomRight = dscbr.MinBy(dsc => dsc.Curve3D.DistanceTo(lid2crv3.EndPoint) + dsc.Curve3D.DistanceTo(leadingEdge.EndPoint))?.Curve3D; // when there are more, take the shortest
                bottomRight?.Trim(bottomRight.PositionOf(lid2crv3.EndPoint), bottomRight.PositionOf(leadingEdge.EndPoint));
            }
            if (leftJunction != null)
            {
                topLeft = leftJunction.SideCurve(edgeToRound.PrimaryFace, lt, leadingEdge.StartPoint);
                bottomLeft = leftJunction.SideCurve(edgeToRound.SecondaryFace, leadingEdge.StartPoint, lb);
                if (topLeft == null || bottomLeft == null) return null;
            }
            else if (leftPlane != null && lid1crv3 != null)
            {
                IDualSurfaceCurve[] dsctl = leftPlane.GetDualSurfaceCurves(plnBounds, edgeToRound.PrimaryFace.Surface, topFaceDomain, [lid1crv3.EndPoint, leadingEdge.StartPoint], null);
                topLeft = dsctl.MinBy(dsc => dsc.Curve3D.DistanceTo(lid1crv3.EndPoint) + dsc.Curve3D.DistanceTo(leadingEdge.StartPoint))?.Curve3D; // when there are more, take the one closest to the endpoints
                topLeft?.Trim(topLeft.PositionOf(lid1crv3.EndPoint), topLeft.PositionOf(leadingEdge.StartPoint));
                // leadingEdge.StartPoint | topLeft.EndPoint should be 0
                IDualSurfaceCurve[] dscbl = leftPlane.GetDualSurfaceCurves(plnBounds, edgeToRound.SecondaryFace.Surface, bottomFaceDomain, [leadingEdge.StartPoint, lid1crv3.StartPoint], null);
                bottomLeft = dscbl.MinBy(dsc => dsc.Curve3D.DistanceTo(leadingEdge.StartPoint) + dsc.Curve3D.DistanceTo(lid1crv3.StartPoint))?.Curve3D; // when there are more, take the shortest
                bottomLeft?.Trim(bottomLeft.PositionOf(leadingEdge.StartPoint), bottomLeft.PositionOf(lid1crv3.StartPoint));
            }
            // where the fillet runs out, the tangential curve meets the leading edge in its end point
            Face topFace = Face.MakeFace(topSurface, new ICurve?[] { topRight, topCurve, topLeft, leadingEdge }.OfType<ICurve>().ToArray());
            Face bottomFace = Face.MakeFace(bottomSurface, new ICurve?[] { bottomRight, bottomCurve, bottomLeft, leadingEdge }.OfType<ICurve>().ToArray());

            FilletPiece piece = new FilletPiece { Edge = edgeToRound, SweptFace = sweptFace, Extended = extended };
            piece.Faces.AddRange([sweptFace, topFace, bottomFace]);
            if (rightPlane != null && rightJunction == null) piece.Faces.Add(piece.RightEndFace = Face.MakeFace(rightPlane, [lid2crv3, topRight, bottomRight]));
            if (leftPlane != null && leftJunction == null) piece.Faces.Add(piece.LeftEndFace = Face.MakeFace(leftPlane, [lid1crv3, topLeft, bottomLeft]));
            // the hints for the BooleanOperation, in the order of their priority. The tangent edge of a junction coincides
            // with an edge of the shell, it gets no hint
            bool isHint(ICurve? curve, TangentJunction? junction) => curve != null && (junction == null || !junction.IsTangentSegment(curve));
            if (topCurve != null) piece.LiesInFace.Add((topCurve, edgeToRound.PrimaryFace, topFace));
            if (isHint(topRight, rightJunction)) piece.LiesInFace.Add((topRight!, edgeToRound.PrimaryFace, topFace));
            if (isHint(topLeft, leftJunction)) piece.LiesInFace.Add((topLeft!, edgeToRound.PrimaryFace, topFace));
            if (bottomCurve != null) piece.LiesInFace.Add((bottomCurve, edgeToRound.SecondaryFace, bottomFace));
            if (isHint(bottomRight, rightJunction)) piece.LiesInFace.Add((bottomRight!, edgeToRound.SecondaryFace, bottomFace));
            if (isHint(bottomLeft, leftJunction)) piece.LiesInFace.Add((bottomLeft!, edgeToRound.SecondaryFace, bottomFace));
            if (lid1crv3 != null && leftJunction == null) piece.EndsInFaces.Add(lid1crv3);
            if (lid2crv3 != null && rightJunction == null) piece.EndsInFaces.Add(lid2crv3);
            return piece;
        }

        /// <summary>
        /// A vertex where two fillets continue each other tangentially: the two edges have a common face, and their other
        /// faces are tangential along a third edge, the tangent edge. The ball which touches the common face and the tangent
        /// edge belongs to both fillets, its cross section is where the swept faces of the two fillets meet. When the tangent
        /// edge is not perpendicular to the common face, this cross section is not the plane through the vertex perpendicular
        /// to the spines, where the fillets end otherwise: there would be a gap on one side and an overlap on the other,
        /// and no planar end of the fillets can fit, since the faces of the shell change along the (oblique) tangent edge.
        /// Therefore the fillets of such a chain are made as one tool (see <see cref="BuildChainTools"/>): the faces
        /// of the fillets on the shell end in the tangent edge (from the vertex to the contact point of the ball) and in a
        /// curve on the common face (from the vertex to the other contact point), the swept faces end in the arc of the
        /// common ball. There are no end faces in between. This is done for all tangential junctions, also where planar
        /// ends would fit (a perpendicular tangent edge, a seam of one surface): one tool for a whole chain carries the
        /// connections of its faces, which the BooleanOperation would otherwise have to find again between separate tools.
        /// The tangent edge may also be the seam between two faces of the same surface (e.g. two halves of a cylinder).
        /// </summary>
        private class TangentJunction
        {
            public Vertex Vertex = null!;
            public Edge[] Edges = null!;
            public Face CommonFace = null!;
            public GeoPoint Center; // center of the common ball
            public GeoPoint OnCommonFace, OnTangentEdge; // where the ball touches the common face and the tangent edge
            public ICurve TangentSegment = null!; // the part of the tangent edge from the vertex to OnTangentEdge
            private ICurve? onCommonFaceCurve; // from the vertex to OnCommonFace, made once, so that both fillets use the same curve

            /// <summary>Where the common ball touches <paramref name="face"/>, a face of one of the edges.</summary>
            public GeoPoint ContactPoint(Face face) => face == CommonFace ? OnCommonFace : OnTangentEdge;

            /// <summary>
            /// The curve on <paramref name="face"/> (a face of one of the edges) from <paramref name="from"/> to
            /// <paramref name="to"/>, which are the vertex and the contact point in either order: the tangent segment on the
            /// side faces, a curve on the common face.
            /// </summary>
            public ICurve? SideCurve(Face face, GeoPoint from, GeoPoint to)
            {
                ICurve? res;
                if (face == CommonFace)
                {
                    if (onCommonFaceCurve == null)
                    {
                        GeoPoint2D uvVertex = CommonFace.Surface.PositionOf(Vertex.Position);
                        GeoPoint2D uvContact = CommonFace.Surface.PositionOf(OnCommonFace);
                        SurfaceHelper.AdjustPeriodic(CommonFace.Surface, new BoundingRect(uvVertex), ref uvContact);
                        if (CommonFace.Surface is PlaneSurface) onCommonFaceCurve = Line.TwoPoints(Vertex.Position, OnCommonFace);
                        else onCommonFaceCurve = CommonFace.Surface.Make3dCurve(new Line2D(uvVertex, uvContact));
                    }
                    res = onCommonFaceCurve?.Clone();
                }
                else res = TangentSegment.Clone();
                if (res == null) return null;
                if ((res.StartPoint | from) > (res.EndPoint | from)) res.Reverse();
                return res;
            }

            public bool IsTangentSegment(ICurve curve) => curve.SameGeometry(TangentSegment, Precision.eps);
        }

        /// <summary>
        /// The tangential junctions (see <see cref="TangentJunction"/>) of the edges in <paramref name="vertexToEdges"/>.
        /// </summary>
        private List<TangentJunction> FindTangentJunctions(IEnumerable<KeyValuePair<Vertex, List<Edge>>> vertexToEdges)
        {
            List<TangentJunction> res = [];
            HashSet<Edge> shellEdges = new HashSet<Edge>(shell.Edges);
            foreach (KeyValuePair<Vertex, List<Edge>> ve in vertexToEdges)
            {
                if (ve.Value.Count != 2) continue;
                Vertex vtx = ve.Key;
                Edge e1 = ve.Value[0], e2 = ve.Value[1];
                if (!TryTangentJunction(vtx, e1, e2, shellEdges, out Face common, out Face faceA, out Face _, out Edge third)) continue;
                // the center of the common ball is P + k*normal(P), where P is on the tangent edge, and it has the distance k
                // from the common face (the same offsets as in MakeExtendedFilletShell)
                double k = convexEdges.Contains(e1) ? -radius : radius;
                ICurve curve = third.Curve3D;
                double offsetError(double t)
                {
                    GeoPoint p = curve.PointAt(t);
                    GeoPoint q = p + k * faceA.Surface.GetNormal(faceA.Surface.PositionOf(p)).Normalized;
                    GeoPoint2D uv = common.Surface.PositionOf(q);
                    return (q - common.Surface.PointAt(uv)) * common.Surface.GetNormal(uv).Normalized - k;
                }
                double tVertex = (curve.StartPoint | vtx.Position) < (curve.EndPoint | vtx.Position) ? 0.0 : 1.0;
                double t0 = tVertex, f0 = offsetError(t0);
                if (Math.Abs(f0) < Precision.eps) continue; // degenerate: the ball touches the common face in the vertex
                double tBall = double.NaN;
                const int steps = 100;
                for (int i = 1; i <= steps; i++)
                {   // the first sign change, walking from the vertex along the tangent edge
                    double t1 = tVertex + (1.0 - 2.0 * tVertex) * i / steps, f1 = offsetError(t1);
                    if (Math.Sign(f1) != Math.Sign(f0))
                    {
                        for (int j = 0; j < 60; j++)
                        {
                            double tm = (t0 + t1) / 2.0, fm = offsetError(tm);
                            if (Math.Sign(fm) == Math.Sign(f0)) { t0 = tm; f0 = fm; }
                            else t1 = tm;
                        }
                        tBall = (t0 + t1) / 2.0;
                        break;
                    }
                    t0 = t1; f0 = f1;
                }
                if (double.IsNaN(tBall)) continue; // the tangent edge is too short, we cannot do better
                GeoPoint onTangentEdge = curve.PointAt(tBall);
                GeoPoint center = onTangentEdge + k * faceA.Surface.GetNormal(faceA.Surface.PositionOf(onTangentEdge)).Normalized;
                GeoPoint onCommonFace = FootPoint(common.Surface, center);
                if (!onCommonFace.IsValid) continue;
                GeoVector normal = (onTangentEdge - center) ^ (onCommonFace - center);
                if (normal.Length < Precision.eps) continue;
                normal.Norm();
                ICurve segment = curve.Clone();
                segment.Trim(Math.Min(tVertex, tBall), Math.Max(tVertex, tBall));
                res.Add(new TangentJunction
                {
                    Vertex = vtx, Edges = [e1, e2], CommonFace = common, Center = center,
                    OnCommonFace = onCommonFace, OnTangentEdge = segment.PointAt(tVertex == 0.0 ? 1.0 : 0.0), TangentSegment = segment
                });
            }
            return res;
        }

        /// <summary>
        /// Makes one tool for each chain of edges connected by <paramref name="junctions"/>, see <see cref="TangentJunction"/>.
        /// The fillets of the chain are made with <see cref="MakeFilletPiece"/> and sewn together. All edges of the chain
        /// refer to this tool in <see cref="BlendEdges.edgeToTool"/>. When something fails, the edges keep their own tools.
        /// <paramref name="extensions"/> are the extensions at the dead ends (see <see cref="BlendEdges.ExtendToolsAtDeadEnds"/>).
        /// </summary>
        private void BuildChainTools(List<TangentJunction> junctions, Dictionary<Edge, Dictionary<Vertex, double>> extensions)
        {
            if (edgeToTool == null || junctions.Count == 0) return;
            foreach (List<Edge> chain in Chains(junctions.Select(j => (j.Edges[0], j.Edges[1]))))
            {
                List<FilletPiece> pieces = [];
                foreach (Edge edge in chain)
                {
                    extensions.TryGetValue(edge, out Dictionary<Vertex, double>? ext);
                    double extendStart = 0.0, extendEnd = 0.0;
                    ext?.TryGetValue(edge.StartVertex(edge.PrimaryFace), out extendStart);
                    ext?.TryGetValue(edge.EndVertex(edge.PrimaryFace), out extendEnd);
                    FilletPiece? piece = MakeFilletPiece(edge, radius, convexEdges.Contains(edge), extendStart, extendEnd,
                        junctions.Where(j => j.Edges.Contains(edge)));
                    if (piece == null) break;
                    piece.Tag(extendStart > 0.0, extendEnd > 0.0);
                    pieces.Add(piece);
                }
                if (pieces.Count != chain.Count) continue; // a fillet could not be made, the edges keep their own tools
                Shell[] sewn = Make3D.SewFaces(pieces.SelectMany(p => p.Faces).ToArray());
                if (sewn == null || sewn.Length != 1 || sewn[0].HasOpenEdgesExceptPoles()) continue; // the pieces don't fit together
                Shell tool = sewn[0];
                if (!pieces.Any(p => p.Extended)) AddHints(tool, pieces);
                tool.CopyAttributes(pieces[0].Edge.PrimaryFace);
                foreach (FilletPiece piece in pieces) edgeToTool[piece.Edge] = tool;
            }
        }

        /// <summary>
        /// Rebuilds the fillet of <paramref name="edge"/> along a longer edge, which reaches the provided distances beyond
        /// the vertices of the edge, see <see cref="BlendEdges.ExtendToolsAtDeadEnds"/>.
        /// </summary>
        protected override Shell? MakeExtendedTool(Edge edge, Dictionary<Vertex, double> extensions)
        {
            // MakeFilletShell works on the edge oriented forward on the primary face
            Vertex start = edge.StartVertex(edge.PrimaryFace);
            Vertex end = edge.EndVertex(edge.PrimaryFace);
            extensions.TryGetValue(start, out double extendStart);
            extensions.TryGetValue(end, out double extendEnd);
            bool convex = convexEdges.Contains(edge);
            Shell? res = MakeExtendedFilletShell(edge, radius, convex, extendStart, extendEnd);
            res?.CopyAttributes(edge.PrimaryFace);
            return res;
        }

        /// <summary>
        /// The parameters of <paramref name="left"/> and <paramref name="right"/> on <paramref name="spine"/>, exactly 0 or 1
        /// at its end points. On a closed spine the fillet goes along the part which contains the middle of the spine (the
        /// parameter 0.5), then a parameter may be greater than 1.
        /// </summary>
        private static void SpineRange(ICurve spine, GeoPoint left, GeoPoint right, out double tLeft, out double tRight)
        {
            double parameter(GeoPoint p)
            {
                if (!spine.IsClosed)
                {
                    if ((spine.StartPoint | p) < Precision.eps && (spine.StartPoint | p) <= (spine.EndPoint | p)) return 0.0;
                    if ((spine.EndPoint | p) < Precision.eps) return 1.0;
                }
                return spine.PositionOf(p);
            }
            tLeft = parameter(left);
            tRight = parameter(right);
            if (spine.IsClosed && (0.5 < Math.Min(tLeft, tRight) || 0.5 > Math.Max(tLeft, tRight)))
            {   // the wanted part crosses the seam
                if (tLeft < tRight) tLeft += 1.0;
                else tRight += 1.0;
            }
        }

        private GeoPoint FootPoint(ISurface surface, GeoPoint p)
        {
            GeoPoint2D[] fpts = surface.PerpendicularFoot(p);
            GeoPoint res = GeoPoint.Invalid;
            double mindist = double.MaxValue;
            foreach (GeoPoint2D fp in fpts)
            {
                GeoPoint pt = surface.PointAt(fp);
                double dist = pt | p;
                if (dist < mindist)
                {
                    mindist = dist;
                    res = pt;
                }
            }
            return res;
        }
    }
}
