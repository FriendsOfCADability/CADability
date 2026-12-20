using CADability.GeoObject;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;

namespace CADability.Tests
{
    /// <summary>
    /// Geometric operations of the kernel run on several threads at once: the hollow action computes in a background task
    /// while the user interface may start a boolean operation, and an application may compute independent solids in
    /// parallel. Independent operations must not share mutable static state. A Debug build did:
    /// <c>BooleanOperation.collectConnected</c>, a static <see cref="HashSet{T}"/> that every boolean operation added the
    /// faces of its result to. Nothing read it and nothing cleared it, so it also kept every face ever produced alive, and
    /// two operations adding at the same time corrupted it.
    /// </summary>
    [TestClass]
    public class KernelThreadSafetyTests
    {
        private const double size = 40.0;

        private static Solid Box(double x = 0.0) => Make3D.MakeBox(new GeoPoint(x, 0.0, 0.0), size * GeoVector.XAxis, size * GeoVector.YAxis, size * GeoVector.ZAxis);

        /// <summary>The operations each thread runs, with the exact volume of the result.</summary>
        private static readonly (string name, Func<double> volume, double exact)[] operations =
        {
            ("box - cylinder", () => Single(Solid.Subtract(Box(), Make3D.MakeCylinder(new GeoPoint(20.0, 20.0, -5.0), 5.0 * GeoVector.XAxis, 50.0 * GeoVector.ZAxis))).Volume(0.001),
                size * size * size - Math.PI * 25.0 * size),
            ("box + box", () => Solid.Unite(Box(), Box(20.0)).Volume(0.001),
                60.0 * size * size),
            ("box * sphere", () => Single(Solid.Intersect(Box(), Make3D.MakeSphere(GeoPoint.Origin, 10.0))).Volume(0.001),
                4.0 / 3.0 * Math.PI * 1000.0 / 8.0),
            ("offset of a box", () => Single(Box().Shells[0].GetOffset(2.0)).Volume(0.001),
                size * size * size + 6.0 * size * size * 2.0 + 3.0 * Math.PI * 4.0 * size + 4.0 / 3.0 * Math.PI * 8.0),
            ("hollow box", () => Single(Box().Shells[0].MakeHollow(Array.Empty<Face>(), 2.0)).Volume(0.001),
                size * size * size - 36.0 * 36.0 * 36.0),
        };

        private static T Single<T>(T[] result)
        {
            Assert.AreEqual(1, result.Length, "number of results");
            return result[0];
        }

        /// <summary>
        /// Boolean operations, an offset and <c>MakeHollow</c> on several threads at once give the results they give alone, and
        /// none of them throws.
        /// </summary>
        [TestMethod]
        public void operations_on_several_threads_do_not_disturb_each_other()
        {
            // alone first: the values to compare with
            double[] alone = operations.Select(o => o.volume()).ToArray();
            for (int i = 0; i < operations.Length; i++)
            {
                Assert.AreEqual(operations[i].exact, alone[i], operations[i].exact * 1e-5, operations[i].name + ", alone");
            }

            const int threadCount = 8, rounds = 6;
            List<string> failures = new List<string>();
            using (Barrier start = new Barrier(threadCount))
            {
                Thread[] threads = new Thread[threadCount];
                for (int t = 0; t < threadCount; t++)
                {
                    int threadIndex = t;
                    threads[t] = new Thread(() =>
                    {
                        start.SignalAndWait();
                        for (int round = 0; round < rounds; round++)
                        {
                            for (int i = 0; i < operations.Length; i++)
                            {
                                // every thread starts with another operation, so that different operations overlap
                                (string name, Func<double> volume, double exact) = operations[(i + threadIndex) % operations.Length];
                                double expected = alone[(i + threadIndex) % operations.Length];
                                try
                                {
                                    double result = volume();
                                    if (Math.Abs(result - expected) > exact * 1e-6)
                                    {
                                        lock (failures) failures.Add($"{name} on thread {threadIndex}, round {round}: volume {result:R} instead of {expected:R}");
                                    }
                                }
                                catch (Exception e)
                                {
                                    lock (failures) failures.Add($"{name} on thread {threadIndex}, round {round}: {e.GetType().Name}: {e.Message}");
                                }
                            }
                        }
                    }, 16 * 1024 * 1024);
                    threads[t].IsBackground = true;
                    threads[t].Start();
                }
                foreach (Thread thread in threads) thread.Join();
            }
            Assert.AreEqual(0, failures.Count, string.Join(Environment.NewLine, failures.Take(10)));
        }

        /// <summary>
        /// Static collections of the kernel that are shared by all threads on purpose, with the reason why that is safe.
        /// A new static collection has to be thread-static, a concurrent collection or guarded by a lock, and is then
        /// entered here; one that only serves debugging is better made <see cref="ThreadStaticAttribute"/> or left out.
        /// The key is the name of the declaring type without namespace and the name of the field. The fields of a Debug
        /// build are listed as well, a field that does not exist in this build is ignored.
        /// </summary>
        private static readonly Dictionary<string, string> sharedOnPurpose = new Dictionary<string, string>
        {
            // guarded by a lock
            ["DomainDiagnostics.whenAreaWasCached"] = "lock (sync)",
            ["DomainDiagnostics.whenAreaWasRecalculated"] = "lock (sync)",
            ["DomainDiagnostics.whenAreaWritesBack"] = "lock (sync)",
            ["DomainDiagnostics.differentSamples"] = "lock (sync)",
            ["DomainDiagnostics.degenerateStacks"] = "lock (sync)",
            ["DomainDiagnostics.adjustCallSites"] = "lock (sync)",
            ["DomainDiagnostics.periodShiftSamples"] = "lock (sync)",
            ["DualSurfaceCurveDiagnostics.creators"] = "lock (sync)",
            ["DualSurfaceCurveDiagnostics.uvAtConstruction"] = "lock (sync)",
            ["DualSurfaceCurveDiagnostics.chainAtConstruction"] = "lock (sync)",
            ["DualSurfaceCurveDiagnostics.chainSamples"] = "lock (sync)",
            ["DualSurfaceCurveDiagnostics.refinementBranches"] = "lock (sync)",
            ["DualSurfaceCurveDiagnostics.refinementQuality"] = "lock (sync)",
            ["DualSurfaceCurveDiagnostics.operations"] = "lock (sync)",
            ["DualSurfaceCurveDiagnostics.fallbackSamples"] = "lock (sync)",
            ["DualSurfaceCurveDiagnostics.offSurfaceSamples"] = "lock (sync)",
            ["DualSurfaceCurveDiagnostics.uvSamples"] = "lock (sync)",
            ["DualSurfaceCurveDiagnostics.failureSamples"] = "lock (sync)",
            ["ParallelHelper.debug"] = "lock (debug)",
            ["JsonSerialize.registeredTypes"] = "lock (allowedSync)",
            ["JsonSerialize.registeredAssemblies"] = "lock (allowedSync)",
            ["PerfTimer.Timers"] = "lock (Timers)",
            ["PerformanceTimer.AllTimers"] = "lock (AllTimers)",
            // filled once, in the static constructor or the field initializer, and only read afterwards
            ["ImportSVG.CssNamedColors"] = "read only",
            ["RenamedTypes.renamed"] = "read only",
            ["RenamedTypes.writtenAs"] = "read only",
            ["UserData.persistentKeys"] = "read only",
            ["Filter.allGeoObjects"] = "read only",
            ["StepSyntax.subType"] = "read only, filled in the static constructor",
            ["StepSyntax.parameter"] = "read only, filled in the static constructor",
            ["Item.TypeOfName"] = "read only, filled in the static constructor",
            ["Parser.BinaryOps"] = "read only",
            ["Evaluator.sharedRandom"] = "lock (sharedRandom)",
            ["StrokeFontData.decompositions"] = "built completely before it is published, read only afterwards",
            // configuration that an application or a developer sets up before it computes
            ["DebugBreak.edges"] = "configured at start",
            ["DebugBreak.faces"] = "configured at start",
            ["DebugBreak.vertices"] = "configured at start",
            ["DebugBreak.custom"] = "configured at start",
            ["SvgIconRegistry.icons"] = "configured at start",
            ["StrokeFonts.shxSubstitutes"] = "lock (sync)",
            // user interface, used on its thread only
            ["StringTable.allLanguages"] = "user interface texts",
            ["StringTable.allStrings"] = "user interface texts",
            ["StringTable.notifiedMissingString"] = "user interface texts",
            ["Text.fontFamilyNames"] = "LazyInitializer, read only afterwards",
            ["ConstructAction.lastStyle"] = "user interface",
        };

        private static readonly Type[] unsafeCollections =
        {
            typeof(Dictionary<,>), typeof(HashSet<>), typeof(List<>), typeof(Stack<>), typeof(Queue<>), typeof(LinkedList<>),
            typeof(SortedList<,>), typeof(SortedDictionary<,>), typeof(SortedSet<>),
        };

        private static bool IsUnsafeCollection(Type type)
        {
            if (type == typeof(Hashtable) || type == typeof(ArrayList) || type == typeof(GeoObjectList) || type == typeof(Random)) return true;
            return type.IsGenericType && unsafeCollections.Contains(type.GetGenericTypeDefinition());
        }

        /// <summary>
        /// No type of the kernel has a static collection that is not made for several threads, except those listed in
        /// <see cref="sharedOnPurpose"/>. In a Debug build this finds the collections that only exist there, which is where
        /// the shared state of the boolean operation was.
        /// </summary>
        [TestMethod]
        public void the_kernel_has_no_unguarded_static_collections()
        {
            List<string> found = new List<string>();
            foreach (Type type in typeof(GeoPoint).Assembly.GetTypes())
            {
                if (type.IsDefined(typeof(CompilerGeneratedAttribute), false)) continue;
                foreach (FieldInfo field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (field.IsLiteral || field.Name.StartsWith("<")) continue;
                    if (field.IsDefined(typeof(ThreadStaticAttribute), false)) continue;
                    if (!IsUnsafeCollection(field.FieldType)) continue;
                    string name = type.Name + "." + field.Name;
                    if (!sharedOnPurpose.ContainsKey(name)) found.Add(name + " (" + field.FieldType.Name + ")");
                }
            }
            found.Sort(StringComparer.Ordinal);
            Assert.AreEqual(0, found.Count, "static collections shared by all threads; make them thread-static, concurrent or guarded by a lock, "
                + "or enter them in sharedOnPurpose with the reason:" + Environment.NewLine + string.Join(Environment.NewLine, found));
        }

        /// <summary>
        /// A boolean operation leaves nothing behind in a static field: the faces of its result can be collected when the
        /// caller drops them.
        /// </summary>
        [TestMethod]
        public void a_boolean_operation_keeps_no_faces_in_static_fields()
        {
            Solid.Unite(Box(), Box(20.0));
            foreach (Type type in new[] { typeof(BooleanOperation), typeof(Shell), typeof(Face), typeof(Edge), typeof(Make3D) })
            {
                foreach (FieldInfo field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (field.IsLiteral || !(field.GetValue(null) is IEnumerable values) || values is string) continue;
                    foreach (object value in values)
                    {
                        Assert.IsFalse(value is IGeoObject, type.Name + "." + field.Name + " holds a " + value?.GetType().Name);
                    }
                }
            }
        }
    }
}
