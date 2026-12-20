using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CADability.UserInterface;

namespace CADability.Tests
{
    /// <summary>
    /// Asking <see cref="StringTable"/> for an id it does not know. A Debug build used to append each such id to the file
    /// <c>C:\Temp\MissingString.txt</c>, which threw an <see cref="System.IO.IOException"/> when two threads came there at
    /// the same time (tests running in parallel), and wrote to the disk of whoever used a Debug build of the library.
    /// Now a Debug build keeps the ids in memory and reports them to the debug output.
    /// </summary>
    [TestClass]
    public class StringTableMissingStringTests
    {
        [TestMethod]
        public void missing_strings_asked_for_in_parallel_do_not_throw()
        {
            const int threads = 16, idsPerThread = 200;
            string prefix = "StringTableMissingStringTests.Parallel." + Guid.NewGuid().ToString("N") + ".";
            using Barrier barrier = new Barrier(threads);
            Task[] tasks = new Task[threads];
            for (int t = 0; t < threads; t++)
            {
                int thread = t;
                tasks[t] = Task.Factory.StartNew(() =>
                {
                    barrier.SignalAndWait();
                    for (int i = 0; i < idsPerThread; i++)
                    {
                        // every second id is asked for by all threads, the others by this thread only
                        string id = prefix + (i % 2 == 0 ? "shared" : "thread" + thread) + "." + i;
                        Assert.AreEqual("missing string: " + id, StringTable.GetString(id));
                        Assert.AreEqual("missing string: " + id, StringTable.GetString(id, StringTable.Category.info));
                    }
                }, TaskCreationOptions.LongRunning);
            }
            Task.WaitAll(tasks);
#if DEBUG
            string[] recorded = StringTable.MissingStringIds.Where(id => id.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
            HashSet<string> expected = new HashSet<string>();
            for (int t = 0; t < threads; t++)
                for (int i = 0; i < idsPerThread; i++)
                    expected.Add(prefix + (i % 2 == 0 ? "shared" : "thread" + t) + "." + i);
            Assert.AreEqual(expected.Count, recorded.Length, "each missing id is recorded once");
            Assert.IsTrue(expected.SetEquals(recorded));
#endif
        }

#if DEBUG
        [TestMethod]
        public void a_debug_build_records_missing_strings_in_the_order_they_were_asked_for()
        {
            string prefix = "StringTableMissingStringTests.Order." + Guid.NewGuid().ToString("N") + ".";
            StringTable.GetString(prefix + "b");
            StringTable.GetString(prefix + "a<&>");
            StringTable.GetString(prefix + "b"); // asked for again: recorded once
            StringTable.GetString(" "); // an empty id is no missing string
            StringTable.GetString("MenuId.ToggleDebugFlag"); // a known id

            string[] recorded = StringTable.MissingStringIds;
            CollectionAssert.AreEqual(new string[] { prefix + "b", prefix + "a<&>" }, recorded.Where(id => id.StartsWith(prefix, StringComparison.Ordinal)).ToArray());
            CollectionAssert.DoesNotContain(recorded, " ");
            CollectionAssert.DoesNotContain(recorded, "MenuId.ToggleDebugFlag");

            string template = StringTable.MissingStringsTemplate;
            StringAssert.Contains(template, "<data name=\"" + prefix + "a&lt;&amp;&gt;\">");
            // the template can be pasted into a string table file
            System.Xml.XmlDocument document = new System.Xml.XmlDocument();
            document.LoadXml("<root>" + template + "</root>");
            Assert.IsTrue(document.SelectNodes("root/data").Count >= 2);
        }
#endif
    }
}
