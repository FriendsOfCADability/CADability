#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using CADability;
using CADability.GeoObject;

namespace CADability.Tests.BRep
{
    /// <summary>
    /// Which implementation carries out a boolean step of a case.
    /// <para>
    /// The kernel contains two of them since the ShapeIt kernel was merged: <see cref="BRepOperation"/> is master's,
    /// it is what <see cref="Solid.Subtract"/>, <see cref="Solid.Intersect"/> and <see cref="Solid.Unite"/> call and
    /// what users of the library get. <see cref="BooleanOperation"/> is ShapeIt's, the kernel uses it for
    /// <see cref="RoundEdges"/>, <see cref="ChamferEdges"/>, PushPull, MakeHollow, the offset and
    /// <see cref="BooleanOperation.SplitSolidByShell"/>. The BRep cases and their baselines were recorded in ShapeIt,
    /// i.e. with <see cref="BooleanOperation"/>.
    /// </para>
    /// </summary>
    public enum BooleanEngine
    {
        /// <summary>Master's <see cref="CADability.BRepOperation"/>, the engine behind the boolean operations of <see cref="Solid"/>.</summary>
        BRepOperation,
        /// <summary>ShapeIt's <see cref="CADability.BooleanOperation"/>, the engine the cases were recorded with.</summary>
        BooleanOperation
    }

    public class BRepRunResult
    {
        public Shell[] Shells { get; set; } = Array.Empty<Shell>();
        public Exception? Error { get; set; }
        public bool TimedOut { get; set; }
        public long ElapsedMilliseconds { get; set; }
        public BooleanEngine Engine { get; set; }
        /// <summary>Things the runner had to leave out of <see cref="Shells"/>, e.g. cavities of master's difference.</summary>
        public List<string> Notes { get; } = new List<string>();

        public string Status => TimedOut ? "timeout" : Error != null ? "exception" : "ok";

        /// <summary>Tier 0 of the comparison: is this a usable result at all?</summary>
        public bool IsValid => Status == "ok" && Shells.Length > 0 && BRepRunner.AllShellsAreValid(Shells);

        public string Describe()
        {
            if (TimedOut) return "timed out";
            if (Error != null) return Error.GetType().Name + ": " + BRepSummary.FirstLine(Error.Message);
            if (Shells.Length == 0) return "no resulting shell";
            if (!BRepRunner.AllShellsAreValid(Shells)) return "the resulting shell(s) are not consistent/closed";
            return $"{Shells.Length} shell(s)";
        }
    }

    /// <summary>
    /// Executes a <see cref="BRepCase"/>. Ported from the ShapeIt application (ShapeIt/BRepRunner.cs); the only
    /// addition is the choice of the <see cref="BooleanEngine"/> for the boolean cases.
    /// <para>
    /// <see cref="Execute"/> runs on the calling thread. <see cref="Run"/> wraps it in a background thread with a
    /// time budget, because a BRep bug quite often shows up as an endless loop and a single hanging case must not
    /// take the whole test run with it. A timed out thread cannot be killed in .NET, it is simply left behind as a
    /// background thread.
    /// </para>
    /// </summary>
    public static class BRepRunner
    {
        /// <summary>True for the operations that are nothing but boolean steps, i.e. that both engines can run.</summary>
        public static bool IsPlainBoolean(BRepOperationKind kind)
            => kind == BRepOperationKind.Union || kind == BRepOperationKind.Difference
            || kind == BRepOperationKind.Intersection || kind == BRepOperationKind.UniteAll;

        public static BRepRunResult Run(BRepCase testCase, int timeoutSeconds, BooleanEngine engine)
        {
            BRepRunResult result = new BRepRunResult { Engine = engine };
            Stopwatch watch = Stopwatch.StartNew();
            Thread thread = new Thread(() =>
            {
                try { result.Shells = Execute(testCase, engine, result.Notes); }
                catch (Exception e) { result.Error = e; }
            }, 32 * 1024 * 1024) // BRep code recurses deeply, give it a generous stack
            {
                IsBackground = true,
                Name = "BRep " + testCase.Name
            };
            thread.Start();
            if (!thread.Join(TimeSpan.FromSeconds(timeoutSeconds)))
            {
                result.TimedOut = true;
                result.Shells = Array.Empty<Shell>();
            }
            watch.Stop();
            result.ElapsedMilliseconds = watch.ElapsedMilliseconds;
            return result;
        }

        /// <summary>Performs the operation of the case on the calling thread.</summary>
        /// <param name="testCase">the case</param>
        /// <param name="engine">the engine for the boolean steps of Union, Difference, Intersection and UniteAll.
        /// The other operations always use what the kernel uses for them, which is ShapeIt's
        /// <see cref="BooleanOperation"/>.</param>
        /// <param name="notes">receives what had to be left out of the result</param>
        public static Shell[] Execute(BRepCase testCase, BooleanEngine engine = BooleanEngine.BooleanOperation, List<string>? notes = null)
        {
            notes ??= new List<string>();
            switch (testCase.Operation)
            {
                case BRepOperationKind.Union:
                    return FoldUnion(testCase.Operands, engine, notes);
                case BRepOperationKind.Difference:
                    return Fold(testCase.Operands, BooleanOperation.Operation.difference, engine, notes);
                case BRepOperationKind.Intersection:
                    return Fold(testCase.Operands, BooleanOperation.Operation.intersection, engine, notes);
                case BRepOperationKind.UniteAll:
                    return UniteAll(testCase.Operands, engine, notes);
                case BRepOperationKind.RoundEdges:
                    {
                        RoundEdges round = new RoundEdges(testCase.Operands[0], testCase.MarkedEdges, testCase.Parameter);
                        Shell? shell = round.Execute();
                        return shell == null ? Array.Empty<Shell>() : new[] { shell };
                    }
                case BRepOperationKind.ChamferEdges:
                    {
                        double length2 = double.IsNaN(testCase.SecondaryParameter) ? testCase.Parameter : testCase.SecondaryParameter;
                        ChamferEdges chamfer = new ChamferEdges(testCase.Operands[0], testCase.MarkedEdges, testCase.Parameter, length2);
                        Shell? shell = chamfer.Execute();
                        return shell == null ? Array.Empty<Shell>() : new[] { shell };
                    }
                case BRepOperationKind.OffsetShell:
                    return ShellExtensions.GetOffset(testCase.Operands[0], testCase.Parameter);
                case BRepOperationKind.SplitByShell:
                    {
                        // SplitSolidByShell takes a solid. Use the solid the shell belongs to in the model; only a
                        // bare shell marked "Operand1" gets wrapped, as a clone, so the model stays untouched.
                        Solid solid = testCase.Operands[0].Owner as Solid ?? Solid.MakeSolid((Shell)testCase.Operands[0].Clone());
                        Solid[] parts = BooleanOperation.SplitSolidByShell(solid, testCase.Operands[1], true);
                        return parts.Where(p => p.Shells.Length > 0).Select(p => p.Shells[0]).ToArray();
                    }
                case BRepOperationKind.MakeHollow:
                    // MakeHollow works on a clone, so the model stays untouched.
                    return testCase.Operands[0].MakeHollow(testCase.OpenFaces, testCase.Parameter);
                default:
                    throw new InvalidOperationException($"cannot execute operation {testCase.Operation}");
            }
        }

        public static bool AllShellsAreValid(IEnumerable<Shell> shells)
        {
            foreach (Shell shell in shells)
            {
                try
                {
                    if (!shell.CheckConsistency()) return false;
                    if (shell.OpenEdgesExceptPoles.Length > 0) return false;
                    // the same explicit precision the summary uses, so validity and baseline agree
                    if (shell.Volume(ShellMetrics.PrecisionFor(shell)) <= 0.0) return false;
                }
                catch (Exception) { return false; }
            }
            return true;
        }

        private static Shell[] Boolean(Shell first, Shell second, BooleanOperation.Operation operation, BooleanEngine engine, List<string> notes)
        {
            if (engine == BooleanEngine.BooleanOperation)
            {
                BooleanOperation booleanOperation = new BooleanOperation();
                booleanOperation.SetShells(first, second, operation);
                return booleanOperation.Execute() ?? Array.Empty<Shell>();
            }
            // exactly what Solid.Unite/Intersect/Subtract do
            BRepOperation.Operation brepOperation = operation switch
            {
                BooleanOperation.Operation.union => BRepOperation.Operation.union,
                BooleanOperation.Operation.intersection => BRepOperation.Operation.intersection,
                BooleanOperation.Operation.difference => BRepOperation.Operation.difference,
                _ => throw new InvalidOperationException($"no BRepOperation for {operation}")
            };
            BRepOperation bro = new BRepOperation(first, second, brepOperation);
            Shell[] result = bro.Result() ?? Array.Empty<Shell>();
            Shell[] cavities = bro.Cavities;
            // Solid.Subtract makes a solid with a cavity of these; a shell list cannot express that
            if (cavities.Length > 0) notes.Add($"{cavities.Length} cavity shell(s) of the difference are not part of the result");
            return result;
        }

        /// <summary>
        /// Applies the operation to Operand1 and then, one after the other, to every further operand, in the
        /// order they appear in the model: A - B1 - B2 - ... A step may split its input, so every shell
        /// produced so far takes part in the next step. When nothing is left, the remaining operands are
        /// skipped - subtracting from nothing stays nothing.
        /// </summary>
        private static Shell[] Fold(List<Shell> operands, BooleanOperation.Operation operation, BooleanEngine engine, List<string> notes)
        {
            List<Shell> current = new List<Shell> { operands[0] };
            for (int i = 1; i < operands.Count && current.Count > 0; i++)
            {
                List<Shell> next = new List<Shell>();
                foreach (Shell shell in current) next.AddRange(Boolean(shell, operands[i], operation, engine, notes));
                current = next;
            }
            return current.ToArray();
        }

        /// <summary>
        /// Unites the operands one after the other, in the order they appear in the model. The accumulated result
        /// has to stay a single shell, because only then can the next operand be united with it. When a step does
        /// not yield exactly one shell, its result is handed back as it is and the remaining operands are not
        /// applied; the summary then shows how many shells came out of it.
        /// </summary>
        private static Shell[] FoldUnion(List<Shell> operands, BooleanEngine engine, List<string> notes)
        {
            Shell accumulated = operands[0];
            for (int i = 1; i < operands.Count; i++)
            {
                Shell[] united = Boolean(accumulated, operands[i], BooleanOperation.Operation.union, engine, notes);
                if (united.Length != 1) return united;
                accumulated = united[0];
            }
            return new[] { accumulated };
        }

        /// <summary>
        /// Unites all operands one after the other. A pair that does not unite (yet) goes back to the end of the
        /// queue, because a later union may make it touch the accumulated solid. When a full round through the
        /// queue makes no progress at all, the remaining solids cannot be united and that is reported.
        /// </summary>
        private static Shell[] UniteAll(List<Shell> operands, BooleanEngine engine, List<string> notes)
        {
            Queue<Shell> queue = new Queue<Shell>(operands.Skip(1));
            Shell accumulated = operands[0];
            int failuresSinceProgress = 0;
            while (queue.Count > 0)
            {
                Shell next = queue.Dequeue();
                Shell[] united = Boolean(next, accumulated, BooleanOperation.Operation.union, engine, notes);
                if (united.Length == 1)
                {
                    accumulated = united[0];
                    failuresSinceProgress = 0;
                }
                else
                {
                    queue.Enqueue(next);
                    if (++failuresSinceProgress > queue.Count)
                        throw new InvalidOperationException($"{queue.Count} of {operands.Count} solids could not be united");
                }
            }
            return new[] { accumulated };
        }
    }
}
