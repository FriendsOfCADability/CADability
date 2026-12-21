using System.Collections.Concurrent;
using System.Text;

namespace CADability.Tests
{
    /// <summary>
    /// Two DXF files imported at the same time: ACadSharp keeps the DXF maps of its entities and table entries in a cache
    /// that all readers and writers of the process share, and every DXF reader emptied it when it was disposed. A reader
    /// that was fetching a map on another thread at that moment got none and failed with a NullReferenceException. In the
    /// tables the import failed with that exception; in the entities ACadSharp takes it for a broken entity and leaves
    /// the entity out, so the file was imported without any error and one entity short. That is how
    /// <c>ProjectTest.import_dxf_Z273_succeeds</c> found 32 instead of 33 objects in one of a dozen runs of all tests.
    /// </summary>
    [TestClass]
    public class DxfParallelImportTests
    {
        private const int Entities = 4;

        /// <summary>
        /// A small R12 drawing: a linetype, a layer, a text style and <see cref="Entities"/> entities of different types.
        /// The smaller the file, the more often a reader is disposed while another one reads.
        /// </summary>
        private static string SmallDrawing()
        {
            StringBuilder dxf = new StringBuilder();
            void Group(int code, string value) => dxf.Append(code.ToString().PadLeft(3)).Append('\n').Append(value).Append('\n');
            Group(0, "SECTION"); Group(2, "TABLES");
            Group(0, "TABLE"); Group(2, "LTYPE"); Group(70, "1");
            Group(0, "LTYPE"); Group(2, "CONTINUOUS"); Group(70, "0"); Group(3, "Solid line"); Group(72, "65"); Group(73, "0"); Group(40, "0.0");
            Group(0, "ENDTAB");
            Group(0, "TABLE"); Group(2, "LAYER"); Group(70, "1");
            Group(0, "LAYER"); Group(2, "PARTS"); Group(70, "0"); Group(62, "3"); Group(6, "CONTINUOUS");
            Group(0, "ENDTAB");
            Group(0, "TABLE"); Group(2, "STYLE"); Group(70, "1");
            Group(0, "STYLE"); Group(2, "STANDARD"); Group(70, "0"); Group(40, "0.0"); Group(41, "1.0"); Group(50, "0.0"); Group(71, "0"); Group(42, "2.5"); Group(3, "txt"); Group(4, "");
            Group(0, "ENDTAB");
            Group(0, "ENDSEC");
            Group(0, "SECTION"); Group(2, "ENTITIES");
            Group(0, "LINE"); Group(8, "PARTS"); Group(10, "0"); Group(20, "0"); Group(30, "0"); Group(11, "100"); Group(21, "0"); Group(31, "0");
            Group(0, "CIRCLE"); Group(8, "PARTS"); Group(10, "50"); Group(20, "50"); Group(30, "0"); Group(40, "20");
            Group(0, "ARC"); Group(8, "PARTS"); Group(10, "50"); Group(20, "50"); Group(30, "0"); Group(40, "30"); Group(50, "0"); Group(51, "90");
            Group(0, "POINT"); Group(8, "PARTS"); Group(10, "5"); Group(20, "5"); Group(30, "0");
            Group(0, "ENDSEC");
            Group(0, "EOF");
            return dxf.ToString();
        }

        [TestMethod]
        public void files_imported_at_the_same_time_keep_all_their_entities()
        {
            const int importers = 4, importsPerThread = 300, disposers = 2;
            string drawing = SmallDrawing();
            byte[] raw = Encoding.ASCII.GetBytes(drawing);
            string file = Path.Combine(Path.GetTempPath(), "cadability-parallel-import-" + Guid.NewGuid().ToString("N") + ".dxf");
            File.WriteAllText(file, drawing);
            try
            {
                Assert.AreEqual(Entities, Project.ReadFromFile(file, "dxf").GetActiveModel().Count, "the drawing as such");

                ConcurrentQueue<string> failures = new ConcurrentQueue<string>();
                int running = importers;
                List<Thread> threads = new List<Thread>();
                using (Barrier start = new Barrier(importers + disposers))
                {
                    for (int t = 0; t < importers; t++)
                    {
                        threads.Add(new Thread(() =>
                        {
                            start.SignalAndWait();
                            for (int i = 0; i < importsPerThread && failures.Count < 10; i++)
                            {
                                try
                                {
                                    int count = Project.ReadFromFile(file, "dxf").GetActiveModel().Count;
                                    if (count != Entities) failures.Enqueue("import " + i + ": " + count + " objects instead of " + Entities);
                                }
                                catch (Exception ex)
                                {
                                    failures.Enqueue("import " + i + ": " + ex.GetType().Name + ": " + ex.Message);
                                }
                            }
                            Interlocked.Decrement(ref running);
                        }));
                    }
                    // Readers of the import that finish all the time, as the imports of many small files do. Reading
                    // takes a reader much longer than being disposed, so without these the imports above meet the
                    // moment only once in some ten thousand files.
                    for (int t = 0; t < disposers; t++)
                    {
                        threads.Add(new Thread(() =>
                        {
                            start.SignalAndWait();
                            while (Volatile.Read(ref running) > 0)
                            {
                                using (MemoryStream stream = new MemoryStream(raw))
                                using (CADability.DXF.Import.NewDxfReader(stream)) { }
                            }
                        }));
                    }
                    foreach (Thread thread in threads) thread.Start();
                    foreach (Thread thread in threads) thread.Join();
                }
                Assert.AreEqual(0, failures.Count, string.Join("; ", failures));
            }
            finally
            {
                File.Delete(file);
            }
        }
    }
}
