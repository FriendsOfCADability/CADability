using CADability.GeoObject;
using System.Collections.Generic;
using System.Linq;

namespace CADability.Actions
{
    /// <summary>
    /// Common code of the actions that modify the shell of a solid (fillet, chamfer, push/pull, make hollow): collecting the
    /// edges and faces of a selection, the preview of the new faces and the replacement of the shell with undo.
    /// </summary>
    internal static class ModifyShellHelper
    {
        /// <summary>
        /// The preview of a shell modification: the new faces of the result, painted as selected objects. Selected objects
        /// are painted on top of the model, so faces inside the unchanged original (a fillet, the inner wall of a hollow
        /// solid) are visible too.
        /// </summary>
        internal class Preview
        {
            private readonly List<IGeoObject> shown = new List<IGeoObject>();
            private ActionFeedBack feedBack;
            /// <summary>
            /// Replaces the faces shown so far by <paramref name="faces"/>.
            /// </summary>
            internal void Show(ActionFeedBack feedBack, IEnumerable<Face> faces)
            {
                Clear();
                this.feedBack = feedBack;
                foreach (Face face in faces)
                {
                    feedBack.AddSelected(face);
                    shown.Add(face);
                }
            }
            /// <summary>
            /// Removes the preview.
            /// </summary>
            internal void Clear()
            {
                if (feedBack != null)
                {
                    foreach (IGeoObject go in shown) feedBack.RemoveSelected(go);
                }
                shown.Clear();
            }
        }
        /// <summary>
        /// Returns the edges of the provided objects: picked edges are the 3d curves of the edges (their
        /// <see cref="IGeoObject.Owner"/> is the <see cref="Edge"/>). Only edges between two faces of a shell are returned.
        /// </summary>
        internal static List<Edge> EdgesOf(IEnumerable<IGeoObject> objects)
        {
            List<Edge> res = new List<Edge>();
            foreach (IGeoObject go in objects)
            {
                if (go?.Owner is Edge edge && edge.SecondaryFace != null && edge.PrimaryFace?.Owner is Shell && !res.Contains(edge)) res.Add(edge);
            }
            return res;
        }
        /// <summary>
        /// Returns the faces of the provided objects that belong to a shell.
        /// </summary>
        internal static List<Face> FacesOf(IEnumerable<IGeoObject> objects)
        {
            List<Face> res = new List<Face>();
            foreach (IGeoObject go in objects)
            {
                if (go is Face face && face.Owner is Shell && !res.Contains(face)) res.Add(face);
            }
            return res;
        }
        /// <summary>
        /// The shell the edge belongs to (edge → face → shell), or null.
        /// </summary>
        internal static Shell ShellOf(Edge edge)
        {
            return edge?.PrimaryFace?.Owner as Shell;
        }
        /// <summary>
        /// Rounds or chamfers the given edges on a copy of their shell, so that the shell in the model stays unchanged until the
        /// action is done. <paramref name="operation"/> receives the copy, the corresponding edges of the copy and the map from
        /// the faces of the shell to the faces of the copy. Returns null when the operation fails or throws.
        /// </summary>
        internal static Shell OnCopy(Shell shell, IEnumerable<Edge> edges, System.Func<Shell, List<Edge>, Dictionary<Face, Face>, Shell> operation)
        {
            Dictionary<Edge, Edge> clonedEdges = new Dictionary<Edge, Edge>();
            Dictionary<Face, Face> clonedFaces = new Dictionary<Face, Face>();
            Shell copy = shell.Clone(clonedEdges, null, clonedFaces);
            List<Edge> copiedEdges = new List<Edge>();
            foreach (Edge edge in edges)
            {
                if (clonedEdges.TryGetValue(edge, out Edge clone)) copiedEdges.Add(clone);
            }
            if (copiedEdges.Count == 0) return null;
            try
            {
                return operation(copy, copiedEdges, clonedFaces);
            }
            catch (System.Exception e) when (!(e is System.Threading.ThreadAbortException))
            {   // the kernel may throw on unusual geometry; for the user this is just "not possible"
                return null;
            }
        }
        /// <summary>
        /// Like <see cref="OnCopy(Shell, IEnumerable{Edge}, System.Func{Shell, List{Edge}, Dictionary{Face, Face}, Shell})"/> for operations on
        /// faces: <paramref name="operation"/> receives a copy of the shell and the corresponding faces of the copy.
        /// </summary>
        internal static T OnCopy<T>(Shell shell, IEnumerable<Face> faces, System.Func<Shell, List<Face>, T> operation) where T : class
        {
            Dictionary<Face, Face> clonedFaces = new Dictionary<Face, Face>();
            Shell copy = shell.Clone(null, null, clonedFaces);
            List<Face> copiedFaces = new List<Face>();
            foreach (Face face in faces)
            {
                if (clonedFaces.TryGetValue(face, out Face clone)) copiedFaces.Add(clone);
            }
            try
            {
                return operation(copy, copiedFaces);
            }
            catch (System.Exception e) when (!(e is System.Threading.ThreadAbortException))
            {
                return null;
            }
        }
        /// <summary>
        /// The faces of the <paramref name="results"/> whose surface is not the surface of a face of <paramref name="original"/>:
        /// the new faces of a fillet or chamfer, the moved faces of a push/pull, the inner faces of a hollow solid. The preview
        /// shows them as selected objects, so they are visible even inside the unchanged original.
        /// </summary>
        internal static List<Face> NewFaces(Shell original, IEnumerable<Shell> results)
        {
            List<Face> res = new List<Face>();
            Face[] originalFaces = original.Faces;
            BoundingBox[] originalExtents = originalFaces.Select(f => f.GetExtent(0.0)).ToArray();
            foreach (Shell result in results)
            {
                foreach (Face face in result.Faces)
                {
                    BoundingBox ext = face.GetExtent(0.0);
                    bool found = false;
                    for (int i = 0; i < originalFaces.Length && !found; i++)
                    {
                        if (BoundingBox.Disjoint(ext, originalExtents[i])) continue;
                        try
                        {
                            found = face.Surface.SameGeometry(face.Domain, originalFaces[i].Surface, originalFaces[i].Domain, Precision.eps, out ModOp2D _);
                        }
                        catch (System.Exception e) when (!(e is System.Threading.ThreadAbortException))
                        {   // the preview must not break the action: a surface that cannot be compared counts as new
                        }
                    }
                    if (!found) res.Add(face);
                }
            }
            return res;
        }
        /// <summary>
        /// Makes a solid of the closed <paramref name="shell"/>. When the shell consists of several connected parts, an outer hull
        /// and parts inside it with their faces pointing into the enclosed space (see <see cref="Shell.GetHullAndHoles"/>), as the
        /// boolean operations and <see cref="ShellExtensions.MakeHollow(Shell, IEnumerable{Face}, double)"/> return a cavity, the parts inside become cavities of the
        /// solid (<see cref="Solid.Shells"/> 1 and following), as <see cref="Solid.Subtract"/> makes them.
        /// </summary>
        internal static Solid MakeSolidWithCavities(Shell shell)
        {
            (HashSet<Face> hull, HashSet<Face>[] holes) = shell.GetHullAndHoles();
            if (holes.Length == 0) return Solid.MakeSolid(shell);
            Shell outer = Shell.MakeShell(hull.ToArray());
            outer.CopyAttributes(shell);
            Shell[] cavities = holes.Select(h => Shell.MakeShell(h.ToArray())).ToArray();
            return Solid.MakeSolid(outer, cavities);
        }
        /// <summary>
        /// The cavities of the solid that <paramref name="shell"/> is the outer shell of (<see cref="Solid.Shells"/> 1 and
        /// following), as copies oriented outwards like a solid, so that they can be subtracted. Empty when the shell has no
        /// solid or the solid has no cavities.
        /// </summary>
        internal static List<Shell> CavitiesOfSolid(Shell shell)
        {
            List<Shell> cavities = new List<Shell>();
            if (shell.Owner is Solid sld && sld.Shells.Length > 1 && sld.Shells[0] == shell)
            {
                for (int i = 1; i < sld.Shells.Length; i++) cavities.Add(Outwards(sld.Shells[i].Clone() as Shell));
            }
            return cavities;
        }
        /// <summary>
        /// Splits the closed <paramref name="shell"/> into its hull and the parts inside it (see <see cref="Shell.GetHullAndHoles"/>),
        /// as solids hollowed out without openings by earlier builds of the hollow action consist of: the hull is returned as a
        /// shell of its own (or <paramref name="shell"/> itself, when there are no parts inside), the parts inside as shells
        /// oriented outwards like a solid. The faces are used, not copied, so call it with a copy.
        /// </summary>
        internal static (Shell hull, List<Shell> inner) SplitHull(Shell shell)
        {
            (HashSet<Face> hull, HashSet<Face>[] holes) = shell.GetHullAndHoles();
            if (holes.Length == 0) return (shell, new List<Shell>());
            Shell outer = Shell.MakeShell(hull.ToArray());
            return (outer, holes.Select(h => Outwards(Shell.MakeShell(h.ToArray()))).ToList());
        }
        private static Shell Outwards(Shell cavity)
        {
            cavity.ReverseOrientation(); // the faces of a cavity point into it, a solid's point outwards
            return cavity;
        }
        /// <summary>
        /// Replaces <paramref name="original"/> by <paramref name="results"/> in one undo step. Nothing is replaced when the shell
        /// belongs to a solid with several shells, unless <paramref name="resultsContainCavities"/> says that the results already
        /// contain its cavities. When there is one result without cavities, the shell of the solid is replaced (the solid keeps
        /// its attributes and its place in the model). Otherwise the solid is replaced by one solid per result with the attributes
        /// of the original solid; a result shell that encloses cavities (connected parts inside the hull, as a hollow solid
        /// without openings) becomes a solid with these cavities (see <see cref="MakeSolidWithCavities"/>). A shell
        /// directly in a model or block is replaced by the result shells.
        /// </summary>
        /// <returns>the objects that replace the original (solids or shells)</returns>
        internal static List<IGeoObject> Replace(Project project, Shell original, IList<Shell> results, bool resultsContainCavities = false)
        {
            List<IGeoObject> replacement = new List<IGeoObject>();
            if (results == null || results.Count == 0) return replacement;
            // a solid with several shells cannot be rebuilt from the modified shell without losing the other shells, unless the
            // operation took the cavities into account (resultsContainCavities)
            if (original.Owner is Solid multi && multi.Shells.Length > 1 && !resultsContainCavities) return replacement;
            using (project.Undo.UndoFrame)
            {
                if (original.Owner is Solid sld)
                {
                    if (results.Count == 1 && sld.Shells.Length == 1 && results[0].GetConnectedFaceSets().Count == 1)
                    {
                        sld.SetShell(results[0]); // keeps the attributes and the identity of the solid
                        replacement.Add(sld);
                    }
                    else
                    {
                        IGeoObjectOwner owner = sld.Owner;
                        if (owner == null) return replacement;
                        owner.Remove(sld);
                        foreach (Shell sh in results)
                        {
                            Solid part = MakeSolidWithCavities(sh);
                            part.CopyAttributes(sld);
                            owner.Add(part);
                            replacement.Add(part);
                        }
                    }
                }
                else if (original.Owner != null)
                {
                    IGeoObjectOwner owner = original.Owner;
                    owner.Remove(original);
                    foreach (Shell sh in results)
                    {
                        sh.CopyAttributes(original);
                        owner.Add(sh);
                        replacement.Add(sh);
                    }
                }
            }
            return replacement;
        }
    }
}
