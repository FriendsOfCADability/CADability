#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using CADability.GeoObject;
using CADability.Tests.BRep;
using Path = System.IO.Path;

namespace CADability.Tests
{
    /// <summary>
    /// Regression harness for the BRep operations (union / difference / intersection / split / round / chamfer /
    /// offset), ported from ShapeIt.
    /// <para>
    /// Every *.cdb.json in Files/BRep is one case: the operands and the operation are marked inside the project
    /// itself (see <see cref="BRepCaseReader"/> and Files/BRep/readme.md), so the very same file can be opened in
    /// ShapeIt for debugging. The result is not compared object by object but through the invariants collected in
    /// <see cref="BRepSummary"/>, against a committed baseline in Files/BRep/Baselines. Files/BRep/cases.json says
    /// what is expected of each case.
    /// </para>
    /// <para>
    /// The baselines were recorded in ShapeIt, whose boolean operations are <see cref="BooleanOperation"/>. In
    /// CADability <see cref="Solid.Subtract"/>, <see cref="Solid.Intersect"/> and <see cref="Solid.Unite"/> use
    /// master's <see cref="BRepOperation"/>, and ShapeIt's <see cref="BooleanOperation"/> is used by the fillets,
    /// chamfers, PushPull, MakeHollow, the offset and the split. So every case is checked twice where it can be:
    /// </para>
    /// <list type="bullet">
    /// <item><see cref="CaseMatchesBaseline"/>: the operation as ShapeIt ran it, with <see cref="BooleanOperation"/>,
    /// against the complete baseline. For a fillet, chamfer, offset or split that is the engine the kernel uses;
    /// for a plain boolean case it guards the <see cref="BooleanOperation"/> that the fillets depend on.</item>
    /// <item><see cref="MasterEngineMatchesBaselineVolume"/>: the plain boolean cases once more with master's
    /// <see cref="BRepOperation"/>, the engine users get. It asserts what the case is about - a valid result with
    /// the same number of parts and the same volumes as the baseline - and reports the other differences (face
    /// counts and the like, where the two engines legitimately split and merge differently). A case where master's
    /// engine is worse is marked "MasterStatus": "KnownFail" with a "MasterComment" saying why.</item>
    /// </list>
    /// <para>Environment variables: <c>BREP_REGEN=1</c> rewrites all baselines, <c>BREP_CASE=&lt;name&gt;</c>
    /// restricts the run to a single case. Cases marked "Slow" in cases.json run in the methods with the category
    /// "Slow" (<c>--filter TestCategory!=Slow</c> leaves them out of a quick run).</para>
    /// </summary>
    [TestClass]
    public class BRepRegressionTests
    {
        public TestContext TestContext { get; set; } = null!;

        // Both switches can be set in cases.json ("Run": { "Only": ..., "Regenerate": ... }), which is what makes
        // them usable from the Visual Studio test explorer, or as an environment variable for a command line run.
        private static bool Regenerate
            => Environment.GetEnvironmentVariable("BREP_REGEN") == "1" || Manifest.Run.Regenerate;
        private static string? SingleCase
        {
            get
            {
                string? fromEnvironment = Environment.GetEnvironmentVariable("BREP_CASE");
                return string.IsNullOrWhiteSpace(fromEnvironment) ? Manifest.Run.Only : fromEnvironment;
            }
        }

        private static string BRepDir([CallerFilePath] string thisFile = "")
            => Path.Combine(Path.GetDirectoryName(thisFile)!, "Files", "BRep");
        private static string BaselineDir() => Path.Combine(BRepDir(), "Baselines");
        private static string ManifestPath() => Path.Combine(BRepDir(), "cases.json");

        // the data sources are evaluated at discovery, before any ClassInitialize, so the manifest is loaded lazily
        private static readonly Lazy<BRepCaseManifest> manifest = new Lazy<BRepCaseManifest>(() => BRepCaseManifest.Load(ManifestPath()));
        private static BRepCaseManifest Manifest => manifest.Value;

        private static string[] CaseFiles()
        {
            string dir = BRepDir();
            if (!Directory.Exists(dir)) return Array.Empty<string>();
            IEnumerable<string> files = Directory.GetFiles(dir, "*.cdb.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(SingleCase))
                files = files.Where(f => string.Equals(BRepCaseReader.CaseName(f), SingleCase, StringComparison.OrdinalIgnoreCase));
            return files.ToArray();
        }

        private static string CaseFile(string name) => Path.Combine(BRepDir(), name + ".cdb.json");

        private static bool IsRun(CaseEntry entry)
            => entry.Status != CaseStatus.Skip && entry.Status != CaseStatus.CorruptInput && entry.Status != CaseStatus.NeedsFixup;

        private static BRepCase ReadCase(string file, CaseEntry entry)
            => BRepCaseReader.Read(file, entry.Operation, entry.Parameter ?? double.NaN, entry.SecondaryParameter ?? double.NaN);

        // The operation of a case is taken from its file, which costs a read per file. The data sources below need it
        // to pick the plain boolean cases, so they share one parse; nothing else touches these shells.
        private static readonly Lazy<List<BRepCase>> parsedCases = new Lazy<List<BRepCase>>(()
            => CaseFiles().Select(f => ReadCase(f, Manifest.Get(BRepCaseReader.CaseName(f)))).ToList());

        /// <summary>
        /// The row a data source returns when no case belongs to it (e.g. no case is marked "Slow"), because MSTest fails a
        /// data driven test whose source is empty. The test methods pass on it without doing anything.
        /// </summary>
        private const string NoCase = "(none)";

        private static IEnumerable<object[]> Select(bool slow, bool booleanOnly)
        {
            List<object[]> rows = new List<object[]>();
            foreach (BRepCase testCase in parsedCases.Value)
            {
                CaseEntry entry = Manifest.Get(testCase.Name);
                if (!IsRun(entry) || entry.Slow != slow) continue;
                if (booleanOnly && !BRepRunner.IsPlainBoolean(testCase.Operation)) continue;
                rows.Add(new object[] { testCase.Name });
            }
            if (rows.Count == 0) rows.Add(new object[] { NoCase });
            return rows;
        }

        public static IEnumerable<object[]> Cases => Select(slow: false, booleanOnly: false);
        public static IEnumerable<object[]> SlowCases => Select(slow: true, booleanOnly: false);
        public static IEnumerable<object[]> BooleanCases => Select(slow: false, booleanOnly: true);
        public static IEnumerable<object[]> SlowBooleanCases => Select(slow: true, booleanOnly: true);

        /// <summary>
        /// The two manual switches in cases.json have to be off. Both change what the suite means - "Regenerate"
        /// makes it rewrite its own expectations instead of checking them, "Only" makes it look at a single case -
        /// so leaving one on by accident would turn a green run into a meaningless one.
        /// </summary>
        [TestMethod]
        public void BaselineSwitchesAreTurnedOff()
        {
            List<string> active = new List<string>();
            if (Manifest.Run.Regenerate)
                active.Add("\"Regenerate\": true - the baselines are being overwritten instead of checked. "
                    + "Review the changed files under Files/BRep/Baselines and set it back to false.");
            if (!string.IsNullOrWhiteSpace(Manifest.Run.Only))
                active.Add($"\"Only\": \"{Manifest.Run.Only}\" - all other cases are being skipped. "
                    + "Set it back to \"\" to check the whole suite again.");
            if (active.Count > 0)
                Assert.Fail("cases.json is still in manual mode:\n  " + string.Join("\n  ", active));
        }

        /// <summary>
        /// Every file must be understandable by the harness. A file that silently does nothing is worse than no
        /// file at all. Files that do not follow the convention yet must be marked in cases.json. Also checks the
        /// master engine markers: a "KnownFail" for master needs its reason, and only plain boolean cases have one.
        /// </summary>
        [TestMethod]
        public void AllFilesFollowTheConvention()
        {
            List<BRepCase> cases = RequireCases();
            StringBuilder report = new StringBuilder().AppendLine();
            List<string> unexpectedlyBroken = new List<string>();
            List<string> unexpectedlyFine = new List<string>();
            List<string> badMasterMarkers = new List<string>();

            foreach (BRepCase testCase in cases)
            {
                CaseEntry entry = Manifest.Get(testCase.Name);
                string parameter = double.IsNaN(testCase.Parameter) ? "" : " " + BRepSummary.Format(testCase.Parameter);
                report.AppendLine($"{testCase.Name,-26} {entry.Status,-12} {testCase.Operation}{parameter}"
                    + $"  operands={testCase.Operands.Count} markedEdges={testCase.MarkedEdges.Count}"
                    + (entry.Slow ? "  slow" : "")
                    + (entry.MasterStatus != CaseStatus.Ok ? $"  master: {entry.MasterStatus}" : "")
                    + (entry.MasterUnstable ? "  master: unstable" : ""));
                foreach (string problem in testCase.Problems) report.AppendLine($"      problem: {problem}");
                foreach (string warning in testCase.Warnings) report.AppendLine($"      warning: {warning}");

                bool mayBeBroken = entry.Status == CaseStatus.NeedsFixup || entry.Status == CaseStatus.Skip;
                if (!testCase.IsRunnable && !mayBeBroken)
                    unexpectedlyBroken.Add($"{testCase.Name} [{entry.Status}]: {string.Join("; ", testCase.Problems)}");
                if (testCase.IsRunnable && entry.Status == CaseStatus.NeedsFixup)
                    unexpectedlyFine.Add(testCase.Name);
                if (entry.Status == CaseStatus.Regression && string.IsNullOrWhiteSpace(entry.Comment))
                    badMasterMarkers.Add($"{testCase.Name}: \"Status\": \"Regression\" needs a \"Comment\" saying what differs");
                if (entry.MasterStatus != CaseStatus.Ok && entry.MasterStatus != CaseStatus.KnownFail)
                    badMasterMarkers.Add($"{testCase.Name}: \"MasterStatus\" can only be Ok or KnownFail");
                if (entry.MasterUnstable && string.IsNullOrWhiteSpace(entry.MasterComment))
                    badMasterMarkers.Add($"{testCase.Name}: \"MasterUnstable\" needs a \"MasterComment\" saying why");
                if (entry.MasterStatus == CaseStatus.KnownFail && string.IsNullOrWhiteSpace(entry.MasterComment))
                    badMasterMarkers.Add($"{testCase.Name}: \"MasterStatus\": \"KnownFail\" needs a \"MasterComment\" saying why");
                if (entry.MasterStatus != CaseStatus.Ok && testCase.IsRunnable && !BRepRunner.IsPlainBoolean(testCase.Operation))
                    badMasterMarkers.Add($"{testCase.Name}: \"MasterStatus\" is only meaningful for a plain boolean case, this is {testCase.Operation}");
            }
            Write(report.ToString());

            List<string> failures = new List<string>();
            if (unexpectedlyBroken.Count > 0)
                failures.Add($"{unexpectedlyBroken.Count} file(s) do not follow the convention and are not marked "
                    + "\"NeedsFixup\" in cases.json:\n  " + string.Join("\n  ", unexpectedlyBroken));
            if (unexpectedlyFine.Count > 0)
                failures.Add($"{unexpectedlyFine.Count} file(s) marked \"NeedsFixup\" are fine now, please set their "
                    + "status in cases.json: " + string.Join(", ", unexpectedlyFine));
            if (badMasterMarkers.Count > 0)
                failures.Add(string.Join("\n  ", badMasterMarkers));
            if (failures.Count > 0) Assert.Fail(string.Join("\n\n", failures) + "\n" + report);
        }

        /// <summary>
        /// A case whose operands are already inconsistent is not a BRep regression test - it is an import or
        /// authoring bug. Such files are classified as "CorruptInput", but a newly broken input has to show up.
        /// </summary>
        [TestMethod]
        public void AllInputsAreConsistent()
        {
            List<BRepCase> cases = RequireCases();
            StringBuilder report = new StringBuilder().AppendLine();
            List<string> newlyCorrupt = new List<string>();
            List<string> noLongerCorrupt = new List<string>();

            foreach (BRepCase testCase in cases)
            {
                if (testCase.Operands.Count == 0) continue;
                CaseEntry entry = Manifest.Get(testCase.Name);
                List<string> broken = new List<string>();
                for (int i = 0; i < testCase.Operands.Count; i++)
                {
                    bool consistent;
                    try { consistent = testCase.Operands[i].CheckConsistency(); }
                    catch (Exception e) { consistent = false; broken.Add($"operand{i + 1} threw {e.GetType().Name}"); continue; }
                    if (!consistent) broken.Add($"operand{i + 1} is inconsistent");
                }
                report.AppendLine($"{testCase.Name,-26} {(broken.Count == 0 ? "input ok" : string.Join(", ", broken))}");

                if (broken.Count > 0 && entry.Status != CaseStatus.CorruptInput && entry.Status != CaseStatus.Skip)
                    newlyCorrupt.Add($"{testCase.Name} [{entry.Status}]: {string.Join(", ", broken)}");
                if (broken.Count == 0 && entry.Status == CaseStatus.CorruptInput)
                    noLongerCorrupt.Add(testCase.Name);
            }
            Write(report.ToString());

            List<string> failures = new List<string>();
            if (newlyCorrupt.Count > 0)
                failures.Add($"{newlyCorrupt.Count} case(s) have inconsistent input geometry and are not marked "
                    + "\"CorruptInput\" in cases.json:\n  " + string.Join("\n  ", newlyCorrupt));
            if (noLongerCorrupt.Count > 0)
                failures.Add($"{noLongerCorrupt.Count} case(s) marked \"CorruptInput\" have consistent input now, "
                    + "please update cases.json: " + string.Join(", ", noLongerCorrupt));
            if (failures.Count > 0) Assert.Fail(string.Join("\n\n", failures) + "\n" + report);
        }

        /// <summary>
        /// The counts in a baseline are supposed to say what the shell IS, not how it happens to be cut into
        /// faces. This holds that claim against the one operation that legitimately changes exactly that and
        /// nothing else: <see cref="Shell.CombineConnectedFaces()"/>.
        /// </summary>
        [TestMethod]
        public void CountsDoNotDependOnHowFacesAreSplit()
        {
            List<BRepCase> cases = RequireCases();
            StringBuilder report = new StringBuilder().AppendLine();
            List<string> differences = new List<string>();

            foreach (BRepCase testCase in cases)
            {
                CaseEntry entry = Manifest.Get(testCase.Name);
                // the operands of a CorruptInput case are broken to begin with, so what CombineConnectedFaces
                // makes of them says nothing about the metric
                if (!IsRun(entry)) continue;

                for (int i = 0; i < testCase.Operands.Count; i++)
                {
                    Shell original = testCase.Operands[i];
                    string what = $"{testCase.Name} operand{i + 1}";
                    int merged;
                    Shell combined;
                    try
                    {
                        combined = (Shell)original.Clone();
                        merged = combined.CombineConnectedFaces();
                    }
                    catch (Exception e)
                    {
                        report.AppendLine($"{what,-36} CombineConnectedFaces threw {e.GetType().Name}, not compared");
                        continue;
                    }
                    string before = Fingerprint(original), after = Fingerprint(combined);
                    report.AppendLine($"{what,-36} {original.Faces.Length,4} -> {combined.Faces.Length,4} faces "
                        + $"({merged} combined)   {before}");
                    if (!string.Equals(before, after, StringComparison.Ordinal))
                        differences.Add($"{what}: the shell has {original.Faces.Length} face(s), the same shell with "
                            + $"its faces combined has {combined.Faces.Length}, and the counts do not agree:"
                            + $"\n      as read  {before}\n      combined {after}");
                    double lengthBefore = ShellPartition.Of(original).EdgeLength;
                    double lengthAfter = ShellPartition.Of(combined).EdgeLength;
                    if (Math.Abs(lengthBefore - lengthAfter) > 1e-6 * Math.Max(lengthBefore, 1.0))
                        differences.Add($"{what}: edgeLength {BRepSummary.Format(lengthBefore)} as read, "
                            + $"{BRepSummary.Format(lengthAfter)} with the faces combined");
                }
            }
            Write(report.ToString());

            if (differences.Count > 0)
                Assert.Fail($"{differences.Count} shell(s) are counted differently once their faces are combined, "
                    + "so the baseline counts still depend on how the shell happens to be split:\n  "
                    + string.Join("\n  ", differences) + "\n" + report);
        }

        /// <summary>The split invariant counts of a shell, in one line, for an exact comparison.</summary>
        private static string Fingerprint(Shell shell)
        {
            ShellPartition partition = ShellPartition.Of(shell);
            return $"faces={partition.Patches} edges={partition.Edges} vertices={partition.Vertices} "
                + $"holeLoops={partition.HoleLoops} poleVertices={partition.PoleVertices} "
                + $"surfaces={partition.Surfaces}";
        }

        /// <summary>
        /// The case as ShapeIt ran it - boolean steps with <see cref="BooleanOperation"/> - against its complete
        /// baseline.
        /// </summary>
        [TestMethod]
        [DynamicData(nameof(Cases))]
        public void CaseMatchesBaseline(string name) => CheckAgainstBaseline(name);

        /// <summary>Same as <see cref="CaseMatchesBaseline"/> for the cases marked "Slow" in cases.json.</summary>
        [TestMethod]
        [TestCategory(BRepRegressionCategories.Slow)]
        [DynamicData(nameof(SlowCases))]
        public void SlowCaseMatchesBaseline(string name) => CheckAgainstBaseline(name);

        /// <summary>
        /// The plain boolean cases with master's <see cref="BRepOperation"/>, the engine behind the boolean
        /// operations of <see cref="Solid"/>: the result must be valid and must have the parts and volumes of the
        /// baseline.
        /// </summary>
        [TestMethod]
        [DynamicData(nameof(BooleanCases))]
        public void MasterEngineMatchesBaselineVolume(string name) => CheckMasterEngine(name);

        /// <summary>Same as <see cref="MasterEngineMatchesBaselineVolume"/> for the cases marked "Slow".</summary>
        [TestMethod]
        [TestCategory(BRepRegressionCategories.Slow)]
        [DynamicData(nameof(SlowBooleanCases))]
        public void SlowMasterEngineMatchesBaselineVolume(string name) => CheckMasterEngine(name);

        private void CheckAgainstBaseline(string name)
        {
            if (name == NoCase) return;
            string file = CaseFile(name);
            CaseEntry entry = Manifest.Get(name);
            // read fresh: the operations modify their operands
            BRepCase testCase = ReadCase(file, entry);
            if (!testCase.IsRunnable) Assert.Fail($"not runnable: {string.Join("; ", testCase.Problems)}");

            int timeout = entry.TimeoutSeconds ?? Manifest.Defaults.TimeoutSeconds;
            double tolerance = entry.RelativeTolerance ?? Manifest.Defaults.RelativeTolerance;
            BRepRunResult run = BRepRunner.Run(testCase, timeout, BooleanEngine.BooleanOperation);
            BRepSummary summary = BRepSummary.Describe(testCase, run);
            bool valid = run.IsValid;

            // "Repeat" runs the very same case again in the same process. Both the operation and the summary are
            // supposed to be a function of the input file alone, so a repeat has to produce the same fingerprint.
            int repeat = Math.Max(1, entry.Repeat ?? Manifest.Defaults.Repeat);
            List<string> unstable = new List<string>();
            Dictionary<string, string> firstRun = BRepSummary.ParseText(summary.ToText());
            for (int again = 1; again < repeat; again++)
            {   // read fresh again, the operation consumed the operands of the previous run
                BRepCase repeated = ReadCase(file, entry);
                BRepSummary repeatedSummary = BRepSummary.Describe(repeated, BRepRunner.Run(repeated, timeout, BooleanEngine.BooleanOperation));
                foreach (string difference in repeatedSummary.DiffAgainst(firstRun, tolerance, repeated.Scale))
                    unstable.Add($"run {again + 1} of {repeat}: {difference}");
            }

            string baselinePath = Path.Combine(BaselineDir(), name + ".txt");
            string oldBaseline = File.Exists(baselinePath) ? File.ReadAllText(baselinePath) : "";
            bool isVerified = BRepSummary.IsVerified(oldBaseline);

            Write($"{name} [{entry.Status}{(isVerified ? ", verified" : "")}] BooleanOperation: {run.Status} "
                + $"shells={run.Shells.Length} valid={valid} {run.ElapsedMilliseconds} ms"
                + (repeat > 1 ? unstable.Count > 0 ? $"  UNSTABLE over {repeat} runs" : $"  stable over {repeat} runs" : "")
                + (run.Error != null ? "  " + run.Error.GetType().Name + ": " + BRepSummary.FirstLine(run.Error.Message) : "")
                + "  " + VolumesOf(firstRun) + "  baseline " + VolumesOf(BRepSummary.ParseText(oldBaseline)));

            // instability first: for a case that does not reproduce, every other statement is about one throw of the dice
            if (unstable.Count > 0)
                Assert.Fail($"\"Repeat\": the case did not reproduce within this run, its baseline is not written:\n  "
                    + string.Join("\n  ", unstable));

            if (Regenerate || oldBaseline.Length == 0)
            {
                BuildConfiguration.RequireReleaseForBaselines("the BRep baseline of " + name);
                // keep the hand written comments - that is where the "# verified" note lives
                File.WriteAllText(baselinePath, BRepSummary.ExtractComments(oldBaseline) + summary.ToText());
                Assert.Inconclusive($"generated the baseline of {name}, please review and commit it"
                    + (isVerified ? ". CAUTION: it was marked as verified - check that the new values are still correct" : ""));
            }

            List<string> failures = new List<string>();
            List<string> diff = summary.DiffAgainst(BRepSummary.ParseText(oldBaseline), tolerance, testCase.Scale);
            if (entry.Status == CaseStatus.Regression)
            {
                if (diff.Count == 0 && valid)
                    Assert.Fail($"marked \"Regression\" ({entry.Comment}) but matches its baseline again - please set it back to \"Ok\" in cases.json");
                Assert.Inconclusive($"known regression since the ShapeIt kernel merge: {entry.Comment}\n    " + string.Join("\n    ", diff));
            }
            if (diff.Count > 0)
                failures.Add((isVerified
                    ? "this baseline is marked as VERIFIED, so a difference is a regression, not just a change:"
                    : "differs from its baseline (judge whether this is an improvement; if so, regenerate with BREP_REGEN=1):")
                    + "\n    " + string.Join("\n    ", diff));
            if (entry.Status == CaseStatus.Ok && !valid)
                failures.Add($"expected to work, but produced no valid result: {run.Describe()}");
            if (entry.Status == CaseStatus.KnownFail && valid)
                failures.Add("marked \"KnownFail\" but succeeds now - please promote it to \"Ok\" in cases.json");
            if (failures.Count > 0) Assert.Fail(string.Join("\n", failures));
        }

        /// <summary>
        /// The keys a plain boolean case has to reproduce with master's engine: the status, the number of parts, and
        /// for every part whether it is a valid closed shell and its volume. The face, edge and vertex counts, the
        /// area and the surface histogram are reported but not asserted: the two engines split and merge the faces
        /// of a result differently (master's <see cref="Shell.CombineConnectedFaces()"/> stops at half a period
        /// for example), and the baseline recorded how ShapeIt's engine did it.
        /// </summary>
        private static bool IsAssertedForMaster(string key)
        {
            if (key == "out.status" || key == "out.shells") return true;
            if (!key.StartsWith("out", StringComparison.Ordinal)) return false;
            return key.EndsWith(".volume", StringComparison.Ordinal) || key.EndsWith(".closed", StringComparison.Ordinal)
                || key.EndsWith(".consistent", StringComparison.Ordinal) || key.EndsWith(".openEdges", StringComparison.Ordinal);
        }

        private void CheckMasterEngine(string name)
        {
            if (name == NoCase) return;
            string file = CaseFile(name);
            CaseEntry entry = Manifest.Get(name);
            BRepCase testCase = ReadCase(file, entry);
            if (!testCase.IsRunnable) Assert.Fail($"not runnable: {string.Join("; ", testCase.Problems)}");
            Assert.IsTrue(BRepRunner.IsPlainBoolean(testCase.Operation), $"{testCase.Operation} is not a plain boolean operation");

            int timeout = entry.TimeoutSeconds ?? Manifest.Defaults.TimeoutSeconds;
            double tolerance = entry.RelativeTolerance ?? Manifest.Defaults.RelativeTolerance;
            BRepRunResult run = BRepRunner.Run(testCase, timeout, BooleanEngine.BRepOperation);
            BRepSummary summary = BRepSummary.Describe(testCase, run);
            bool valid = run.IsValid;

            string baselinePath = Path.Combine(BaselineDir(), name + ".txt");
            if (!File.Exists(baselinePath)) Assert.Inconclusive($"{name} has no baseline yet, CaseMatchesBaseline writes it");
            Dictionary<string, string> baseline = BRepSummary.ParseText(File.ReadAllText(baselinePath));
            Dictionary<string, string> actual = BRepSummary.ParseText(summary.ToText());

            List<string> diff = summary.DiffAgainst(baseline, tolerance, testCase.Scale);
            // a diff line names its key after "+ ", "- " or "! "
            static string KeyOf(string line)
            {
                string rest = line.Substring(2);
                int end = rest.IndexOfAny(new[] { ' ', ':' });
                return end < 0 ? rest : rest.Substring(0, end);
            }
            List<string> asserted = diff.Where(d => IsAssertedForMaster(KeyOf(d))).ToList();
            List<string> reported = diff.Where(d => !IsAssertedForMaster(KeyOf(d)) && KeyOf(d).StartsWith("out", StringComparison.Ordinal)).ToList();

            Write($"{name} [master {entry.MasterStatus}] BRepOperation: {run.Status} shells={run.Shells.Length} valid={valid} "
                + $"{run.ElapsedMilliseconds} ms  {VolumesOf(actual)}  baseline {VolumesOf(baseline)}"
                + (run.Error != null ? "  " + run.Error.GetType().Name + ": " + BRepSummary.FirstLine(run.Error.Message) : "")
                + (run.Notes.Count > 0 ? "\n  note: " + string.Join("\n  note: ", run.Notes.Distinct()) : "")
                + (reported.Count > 0 ? "\n  not asserted (face splitting etc.):\n    " + string.Join("\n    ", reported) : ""));

            bool matches = valid && asserted.Count == 0;
            if (entry.MasterUnstable)
                Assert.Inconclusive($"master's BRepOperation is not reproducible on this case ({entry.MasterComment}); this run: "
                    + (matches ? "reproduces the baseline" : "does not reproduce the baseline:\n    " + string.Join("\n    ", asserted)));
            if (entry.MasterStatus == CaseStatus.KnownFail)
            {
                if (matches)
                    Assert.Fail($"marked \"MasterStatus\": \"KnownFail\" ({entry.MasterComment}) but master's engine "
                        + "reproduces the baseline now - please set it back to Ok in cases.json");
                Assert.Inconclusive($"known to fail with master's BRepOperation: {entry.MasterComment}\n    " + string.Join("\n    ", asserted));
            }
            List<string> failures = new List<string>();
            if (!valid) failures.Add($"master's BRepOperation produced no valid result: {run.Describe()}");
            if (asserted.Count > 0)
                failures.Add("master's BRepOperation does not reproduce the parts and volumes of the baseline "
                    + "(recorded with ShapeIt's BooleanOperation):\n    " + string.Join("\n    ", asserted));
            if (failures.Count > 0) Assert.Fail(string.Join("\n", failures));
        }

        /// <summary>"volumes=[a, b]" from the out*.volume entries of a parsed summary.</summary>
        private static string VolumesOf(Dictionary<string, string> summary)
        {
            List<string> volumes = new List<string>();
            for (int i = 0; summary.TryGetValue($"out{i}.volume", out string? volume); i++) volumes.Add(volume);
            return "volumes=[" + string.Join(", ", volumes) + "]";
        }

        // ---- helpers ---------------------------------------------------------------------------------

        /// <summary>
        /// A fresh read of all cases for one inspection test. Not the shared <see cref="parsedCases"/>: the tests run
        /// in parallel, and checking or cloning the same shells from several threads at once would race on their
        /// cached triangulations.
        /// </summary>
        private static List<BRepCase> RequireCases()
        {
            List<BRepCase> cases = CaseFiles().Select(f => ReadCase(f, Manifest.Get(BRepCaseReader.CaseName(f)))).ToList();
            if (cases.Count == 0) Assert.Inconclusive($"no *.cdb.json in {BRepDir()}");
            return cases;
        }

        private void Write(string text)
        {
            TestContext.WriteLine(text);
            System.Diagnostics.Trace.WriteLine(text);
        }
    }
}
