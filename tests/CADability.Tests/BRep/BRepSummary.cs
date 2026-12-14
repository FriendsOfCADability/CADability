#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using CADability;
using CADability.Curve2D;
using CADability.GeoObject;
using CADability.Shapes;

namespace CADability.Tests.BRep
{
    /// <summary>
    /// An ordered list of key/value pairs describing a case and its result. This is what the BRep regression
    /// tests write to their baseline files and compare - deliberately <b>not</b> the topology itself.
    /// <para>
    /// The reason: face order, split points, seam positions and surface parametrization legitimately change when
    /// the algorithms change, without the result being wrong. Comparing them would produce a stream of false
    /// alarms. Volume, area, face/edge/vertex counts, the Euler characteristic and the bounding box on the other
    /// hand catch the errors that matter (a missing face, the wrong intersection branch, a superfluous part)
    /// and are immune to harmless re-parametrization.
    /// </para>
    /// <para>
    /// Numbers are compared with a relative tolerance, integers and strings exactly. The text form stays readable
    /// and diffable, so a failing test tells you what changed at a glance.
    /// </para>
    /// </summary>
    public class BRepSummary
    {
        private readonly List<KeyValuePair<string, string>> entries = new List<KeyValuePair<string, string>>();

        public IReadOnlyList<KeyValuePair<string, string>> Entries => entries;

        public void Add(string key, string value) => entries.Add(new KeyValuePair<string, string>(key, value));
        public void Add(string key, int value) => Add(key, value.ToString(CultureInfo.InvariantCulture));
        public void Add(string key, bool value) => Add(key, value ? "true" : "false");
        public void Add(string key, double value) => Add(key, Format(value));
        public void Add(string key, IEnumerable<double> values) => Add(key, string.Join(", ", values.Select(Format)));

        /// <summary>
        /// Describes a case and the result of running it - the single place where both callers (the regression
        /// test and ShapeIt's AutoDebug) turn a run into text, so that what you see in the app is what the baseline holds.
        /// </summary>
        public static BRepSummary Describe(BRepCase testCase, BRepRunResult run)
        {
            BRepSummary summary = new BRepSummary();
            summary.Add("case.operation", testCase.Operation.ToString());
            if (!double.IsNaN(testCase.Parameter)) summary.Add("case.parameter", testCase.Parameter);
            if (!double.IsNaN(testCase.SecondaryParameter)) summary.Add("case.parameter2", testCase.SecondaryParameter);
            summary.Add("case.markedEdges", testCase.MarkedEdges.Count);
            // only for MakeHollow, so that the baselines of all other cases stay as they are
            if (testCase.Operation == BRepOperationKind.MakeHollow) summary.Add("case.openFaces", testCase.OpenFaces.Count);
            for (int i = 0; i < testCase.Operands.Count; i++)
                ShellDescription.Describe(summary, $"in{i}.", testCase.Operands[i]);
            if (testCase.ExpectedResult != null) ShellDescription.Describe(summary, "exp.", testCase.ExpectedResult);

            summary.Add("out.status", run.Status);
            if (run.Error != null)
            {
                summary.Add("out.exception", run.Error.GetType().FullName ?? run.Error.GetType().Name);
                // Debug.Assert failures all arrive as the same exception type, so the message is what
                // distinguishes them. Truncated, because some messages carry a whole stack trace.
                summary.Add("out.exceptionMessage", Truncate(FirstLine(run.Error.Message), 120));
            }
            summary.Add("out.shells", run.Shells.Length);
            Shell[] sorted = ShellDescription.SortCanonically(run.Shells);
            for (int i = 0; i < sorted.Length; i++) ShellDescription.Describe(summary, $"out{i}.", sorted[i]);
            return summary;
        }

        public static string Format(double value)
        {
            if (double.IsNaN(value)) return "NaN";
            if (double.IsPositiveInfinity(value)) return "+inf";
            if (double.IsNegativeInfinity(value)) return "-inf";
            return value.ToString("G12", CultureInfo.InvariantCulture);
        }

        public static string FirstLine(string text)
        {
            int nl = text.IndexOfAny(new[] { '\r', '\n' });
            return nl < 0 ? text : text.Substring(0, nl);
        }

        public static string Truncate(string text, int maxLength)
            => text.Length <= maxLength ? text : text.Substring(0, maxLength) + "...";

        public string ToText()
        {
            StringBuilder sb = new StringBuilder();
            int width = entries.Count == 0 ? 0 : entries.Max(e => e.Key.Length);
            foreach (KeyValuePair<string, string> entry in entries)
                sb.Append(entry.Key.PadRight(width)).Append(" = ").Append(entry.Value).Append('\n');
            return sb.ToString();
        }

        public static Dictionary<string, string> ParseText(string text)
        {
            Dictionary<string, string> result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string rawLine in text.Replace("\r\n", "\n").Split('\n'))
            {
                string line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                int eq = line.IndexOf('=');
                if (eq < 0) continue;
                result[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }
            return result;
        }

        /// <summary>
        /// A comment line saying that the result of this case has been judged correct by hand, e.g.
        /// <c># verified 2026-08-01: subtraction leaves the two expected parts</c>.
        /// </summary>
        public const string VerifiedKeyword = "verified";

        /// <summary>
        /// All comment lines of a baseline file, in their original order. They are written back when the
        /// baseline is regenerated, so a hand written "# verified" note survives BREP_REGEN.
        /// </summary>
        public static string ExtractComments(string text)
        {
            StringBuilder sb = new StringBuilder();
            foreach (string rawLine in text.Replace("\r\n", "\n").Split('\n'))
            {
                string line = rawLine.Trim();
                if (line.StartsWith("#")) sb.Append(line).Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>True when a comment line marks this baseline as manually verified.</summary>
        public static bool IsVerified(string text)
        {
            foreach (string rawLine in text.Replace("\r\n", "\n").Split('\n'))
            {
                string line = rawLine.Trim();
                if (!line.StartsWith("#")) continue;
                if (line.TrimStart('#').TrimStart().StartsWith(VerifiedKeyword, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>
        /// Compares this summary against a baseline. Integers, booleans and strings must match exactly, floating
        /// point numbers within <paramref name="relativeTolerance"/>, where <paramref name="scale"/> (the size of
        /// the input) provides the absolute floor so that coordinates near zero do not need an exact match.
        /// </summary>
        /// <returns>One line per difference; empty when the summaries agree.</returns>
        public List<string> DiffAgainst(Dictionary<string, string> baseline, double relativeTolerance, double scale)
        {
            List<string> diff = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> entry in entries)
            {
                seen.Add(entry.Key);
                if (!baseline.TryGetValue(entry.Key, out string? expected))
                {
                    diff.Add($"+ {entry.Key} = {entry.Value}   (not in baseline)");
                    continue;
                }
                if (!ValuesAreEqual(expected, entry.Value, relativeTolerance, scale))
                    diff.Add($"! {entry.Key}: expected {expected}, got {entry.Value}");
            }
            foreach (KeyValuePair<string, string> entry in baseline)
                if (!seen.Contains(entry.Key)) diff.Add($"- {entry.Key} = {entry.Value}   (missing in result)");
            return diff;
        }

        private static bool ValuesAreEqual(string expected, string actual, double relativeTolerance, double scale)
        {
            if (string.Equals(expected, actual, StringComparison.Ordinal)) return true;
            double[]? a = TryParseNumbers(expected);
            double[]? b = TryParseNumbers(actual);
            if (a == null || b == null || a.Length != b.Length || a.Length == 0) return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (double.IsNaN(a[i]) && double.IsNaN(b[i])) continue;
                double tolerance = relativeTolerance * Math.Max(Math.Max(Math.Abs(a[i]), Math.Abs(b[i])), scale);
                if (Math.Abs(a[i] - b[i]) > tolerance) return false;
            }
            return true;
        }

        private static double[]? TryParseNumbers(string value)
        {
            string[] parts = value.Split(',');
            double[] result = new double[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                if (part == "NaN") { result[i] = double.NaN; continue; }
                if (!double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out result[i])) return null;
            }
            return result;
        }
    }


    /// <summary>
    /// Turns a shell into the lines of a baseline. Every single value is guarded: these shells may be broken, and a
    /// summary that throws is useless - "error:&lt;type&gt;" is a perfectly good baseline value.
    /// <para>
    /// The measuring itself (volume, area, Euler characteristic, size) is the kernel's <see cref="ShellMetrics"/>,
    /// which was ported from ShapeIt together with the kernel. What is left here is the part that only the harness
    /// needs: the text form, the pole diagnostics and the canonical order of the resulting shells (ShapeIt kept all of
    /// it in its ShellMetrics class in the application).
    /// </para>
    /// <para>
    /// The counts - faces, edges, vertices, holeLoops, poleVertices, edgeLength and the surface histogram - are
    /// taken from the <see cref="ShellPartition"/>, not from the shell as it happens to be cut up. Where a face
    /// is split, and whether it is merged back afterwards, is not part of the meaning of a shell: CADability
    /// forces a periodic surface apart as soon as the whole cycle is used, and how far
    /// <see cref="Shell.CombineConnectedFaces()"/> gets afterwards is an implementation detail. Counting the raw
    /// faces would report all of that as a difference.
    /// </para>
    /// </summary>
    public static class ShellDescription
    {
        /// <summary>
        /// Measures a shell. The triangulation dependent values - volume, area and extent - are taken from a
        /// CLONE of the shell, not from the shell itself.
        /// <para>
        /// The reason is the reuse rule in <see cref="Face.AssureTriangles"/>: it keeps an existing mesh as long as
        /// it is at least half as fine as the one being asked for. A face that the boolean operation already
        /// triangulated, or that CheckConsistency meshed on the way past, would otherwise never be re-meshed for
        /// the summary, and the numbers would depend on what ran before in the same process. Face.Clone does not
        /// copy the triangulation, so the copy is triangulated exactly once, at exactly
        /// <see cref="ShellMetrics.PrecisionFor"/>.
        /// </para>
        /// </summary>
        public static void Describe(BRepSummary summary, string prefix, Shell shell)
        {
            double precision = ShellMetrics.PrecisionFor(shell);
            Lazy<Shell> measured = new Lazy<Shell>(() => (Shell)shell.Clone());
            Lazy<ShellPartition> patches = new Lazy<ShellPartition>(() => ShellPartition.Of(shell));
            Add(summary, prefix + "consistent", () => shell.CheckConsistency() ? "true" : "false");
            Add(summary, prefix + "faces", () => patches.Value.Patches.ToString(CultureInfo.InvariantCulture));
            Add(summary, prefix + "edges", () => patches.Value.Edges.ToString(CultureInfo.InvariantCulture));
            Add(summary, prefix + "poleVertices", () => DescribePoleVertices(shell, patches.Value.PoleVertices));
            Add(summary, prefix + "vertices", () => patches.Value.Vertices.ToString(CultureInfo.InvariantCulture));
            Add(summary, prefix + "holeLoops", () => patches.Value.HoleLoops.ToString(CultureInfo.InvariantCulture));
            Add(summary, prefix + "euler", () => ShellMetrics.EulerCharacteristic(shell).ToString(CultureInfo.InvariantCulture));
            // Shell.IsClosed reports a pole edge as open, because it has no secondary face. For the same reason
            // pole edges do not count as edges, they must not make a shell count as open either.
            Add(summary, prefix + "closed", () => shell.OpenEdgesExceptPoles.Length == 0 ? "true" : "false");
            Add(summary, prefix + "openEdges", () => shell.OpenEdgesExceptPoles.Length.ToString(CultureInfo.InvariantCulture));
            Add(summary, prefix + "volume", () => BRepSummary.Format(ShellMetrics.IntegratedVolume(measured.Value)));
            Add(summary, prefix + "area", () => BRepSummary.Format(ShellMetrics.SurfaceArea(measured.Value)));
            Add(summary, prefix + "edgeLength", () => BRepSummary.Format(patches.Value.EdgeLength));
            Add(summary, prefix + "extent", () => FormatExtent(measured.Value.GetExtent(precision)));
            Add(summary, prefix + "surfaces", () => patches.Value.Surfaces);
        }

        private static void Add(BRepSummary summary, string key, Func<string> compute)
        {
            try { summary.Add(key, compute()); }
            catch (Exception e) { summary.Add(key, "error:" + e.GetType().Name); }
        }

        /// <summary>
        /// The number of pole VERTICES - one for the apex of a cone, two for a sphere - followed by the same
        /// broken data diagnostics <see cref="DescribePoleEdges"/> produces.
        /// <para>
        /// The vertices are counted rather than the edges because the edges are not split invariant: a cone
        /// whose mantle is one face has one pole edge, the same cone split in two has two, and both sit on the
        /// single apex vertex. Which of the two a shell shows says nothing about the result.
        /// </para>
        /// </summary>
        public static string DescribePoleVertices(Shell shell, int poleVertices)
        {
            string diagnostics = DescribePoleEdges(shell);
            int firstBracket = diagnostics.IndexOf('(');
            return poleVertices.ToString(CultureInfo.InvariantCulture)
                + (firstBracket < 0 ? "" : " " + diagnostics.Substring(firstBracket));
        }

        /// <summary>
        /// The number of pole edges. In CADability an edge without a 3d curve always starts and ends at the same
        /// vertex (there are no closed single edges), so both criteria have to agree - if they ever do not, that
        /// is broken data and it is spelled out here instead of being silently averaged away.
        /// </summary>
        public static string DescribePoleEdges(Shell shell)
        {
            int withoutCurve = 0;
            int withoutCurveButTwoVertices = 0;
            int closedWithCurve = 0;
            foreach (Edge edge in shell.Edges)
            {
                if (edge.Curve3D == null)
                {
                    ++withoutCurve;
                    if (edge.Vertex1 != edge.Vertex2) ++withoutCurveButTwoVertices;
                }
                else if (edge.Vertex1 == edge.Vertex2) ++closedWithCurve;
            }
            string result = withoutCurve.ToString(CultureInfo.InvariantCulture);
            if (withoutCurveButTwoVertices > 0) result += $" ({withoutCurveButTwoVertices} of them with two different vertices!)";
            if (closedWithCurve > 0) result += $" ({closedWithCurve} closed edge(s) with a 3d curve!)";
            return result;
        }

        private static string FormatExtent(BoundingCube box)
        {
            double[] values = { box.Xmin, box.Ymin, box.Zmin, box.Xmax, box.Ymax, box.Zmax };
            return string.Join(", ", values.Select(BRepSummary.Format));
        }

        /// <summary>The extent of the shell from vertices and edge curves only, never from a triangulation.</summary>
        private static BoundingCube ExactExtentOf(Shell shell)
        {
            BoundingCube box = BoundingCube.EmptyBoundingCube;
            foreach (Vertex vertex in shell.Vertices) box.MinMax(vertex.Position);
            foreach (Edge edge in shell.Edges) if (edge.Curve3D != null) box.MinMax(edge.Curve3D.GetExtent());
            return box;
        }

        /// <summary>
        /// Canonical order for the resulting shells, so that a different order inside the algorithm does not
        /// show up as a difference: biggest volume first, ties broken by face count, area and finally position.
        /// <para>
        /// Volume and area are compared with the relative tolerance <see cref="SortTolerance"/>, not exactly. Two
        /// mirror images have the same volume and area to about 1e-9, so which one came first would depend on
        /// rounding. Position is what really tells them apart, so it is the last key: the minimum corner of the
        /// exact extent, compared in x, then y, then z.
        /// </para>
        /// </summary>
        public static Shell[] SortCanonically(IEnumerable<Shell> shells)
        {   // the key has to be the same quantity the summary reports, or two shells of nearly equal size
            // could be ordered by one measure and described by the other
            var keyed = shells.Select(s => (shell: s, volume: Safe(() => ShellMetrics.IntegratedVolume(s)), faces: s.Faces.Length,
                area: Safe(() => ShellMetrics.SurfaceArea(s)), extent: ExactExtentOf(s), size: ShellMetrics.SizeOf(s))).ToList();
            // a stable sort: the input order only decides between shells that agree in every key
            return keyed.OrderBy(k => k, Comparer<(Shell shell, double volume, int faces, double area, BoundingCube extent, double size)>.Create(
                (a, b) =>
                {
                    int byVolume = CompareDescending(a.volume, b.volume);
                    if (byVolume != 0) return byVolume;
                    if (a.faces != b.faces) return b.faces.CompareTo(a.faces);
                    int byArea = CompareDescending(a.area, b.area);
                    if (byArea != 0) return byArea;
                    double positionTolerance = SortTolerance * Math.Max(a.size, b.size);
                    int byPosition = CompareAscending(a.extent.Xmin, b.extent.Xmin, positionTolerance);
                    if (byPosition == 0) byPosition = CompareAscending(a.extent.Ymin, b.extent.Ymin, positionTolerance);
                    if (byPosition == 0) byPosition = CompareAscending(a.extent.Zmin, b.extent.Zmin, positionTolerance);
                    return byPosition;
                })).Select(k => k.shell).ToArray();
        }

        /// <summary>
        /// The relative difference below which two volumes or areas count as equal for <see cref="SortCanonically"/>.
        /// Far above what the integration leaves (about 1e-9), far below any real difference between two parts.
        /// </summary>
        private const double SortTolerance = 1e-6;

        /// <summary>Larger first; equal within <see cref="SortTolerance"/> relative to the larger of the two.</summary>
        private static int CompareDescending(double a, double b)
        {
            if (double.IsNaN(a) || double.IsNaN(b) || double.IsInfinity(a) || double.IsInfinity(b)) return b.CompareTo(a);
            if (Math.Abs(a - b) <= SortTolerance * Math.Max(Math.Abs(a), Math.Abs(b))) return 0;
            return b.CompareTo(a);
        }

        /// <summary>Smaller first; equal within the absolute <paramref name="tolerance"/>.</summary>
        private static int CompareAscending(double a, double b, double tolerance)
            => Math.Abs(a - b) <= tolerance ? 0 : a.CompareTo(b);

        private static double Safe(Func<double> compute)
        {
            try { return compute(); }
            catch (Exception) { return double.NegativeInfinity; }
        }
    }
}
