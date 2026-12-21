using CADability.Attribute;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CADability.Tests
{
    /// <summary>
    /// The global settings are read by background threads while the user interface or the application changes them: a
    /// project created in a task clones the attribute lists of the global settings, and an import reads its settings. The
    /// constructor of <see cref="Project"/> enumerated the entries of the settings while another thread could add, remove or
    /// replace a value, which threw "Collection was modified" (#691), and it took a list and its key in separate steps, so
    /// that a setting added in between, which may reorder the table, could give it a list under the key of another one.
    /// Two threads changing the same settings object at the same time could corrupt it.
    /// </summary>
    [TestClass]
    public class SettingsThreadSafetyTests
    {
        private const string Prefix = "SettingsThreadSafetyTests_";

        [TestMethod]
        [DoNotParallelize] // changes the global settings
        public void projects_are_created_while_another_thread_changes_the_global_settings()
        {
            Settings settings = Settings.GlobalSettings;
            Dictionary<string, Type> listTypes = new Dictionary<string, Type>();
            IAttributeListContainer global = settings;
            for (int i = 0; i < global.ListCount; i++) listTypes[global.ListKeyName(i)] = global.List(i).GetType();
            Assert.IsTrue(listTypes.Count >= 5, "the global settings have the attribute lists");

            ConcurrentQueue<Exception> errors = new ConcurrentQueue<Exception>();
            int done = 0;
            Task writer = Task.Factory.StartNew(() =>
            {
                int i = 0;
                try
                {
                    while (Volatile.Read(ref done) == 0)
                    {
                        settings.SetValue(Prefix + "Counter", i); // replaces a top level value
                        settings.AddSetting(Prefix + (i % 50), i); // adds new keys, which grows the table
                        if (i % 50 == 49) for (int k = 0; k < 50; k++) settings.RemoveSetting(Prefix + k);
                        ++i;
                    }
                }
                catch (Exception e) { errors.Enqueue(e); }
            }, TaskCreationOptions.LongRunning);
            try
            {
                for (int n = 0; n < 5000 && errors.IsEmpty; n++)
                {
                    Project project = Project.CreateSimpleProject();
                    IAttributeListContainer lists = project;
                    foreach (KeyValuePair<string, Type> list in listTypes)
                    {
                        IAttributeList attributeList = lists.GetList(list.Key);
                        Assert.IsNotNull(attributeList, $"project {n} has the {list.Key}");
                        Assert.AreEqual(list.Value, attributeList.GetType(), $"project {n}: the {list.Key}");
                    }
                }
            }
            finally
            {
                Volatile.Write(ref done, 1);
                writer.Wait();
                settings.RemoveSetting(Prefix + "Counter");
                for (int k = 0; k < 50; k++) settings.RemoveSetting(Prefix + k);
            }
            Assert.IsTrue(errors.IsEmpty, string.Join(Environment.NewLine, errors));
            Assert.IsFalse(settings.GetAllKeys().Any(k => k.StartsWith(Prefix)), "the test removed its settings");
        }

        [TestMethod]
        public void settings_changed_by_several_threads_keep_every_entry()
        {
            const int threads = 4, count = 2000;
            Settings settings = new Settings();
            ConcurrentQueue<Exception> errors = new ConcurrentQueue<Exception>();
            int writing = threads;
            // a reader that enumerates the settings all the time, as the control center and the serialization do
            Task reader = Task.Factory.StartNew(() =>
            {
                try
                {
                    while (Volatile.Read(ref writing) > 0)
                    {
                        settings.GetAllKeys();
                        _ = settings.SubItems;
                        settings.RefreshSubentries();
                        _ = (settings as IAttributeListContainer).ListCount;
                    }
                }
                catch (Exception e) { errors.Enqueue(e); }
            }, TaskCreationOptions.LongRunning);
            Task[] writers = Enumerable.Range(0, threads).Select(t => Task.Factory.StartNew(() =>
            {
                try
                {
                    for (int i = 0; i < count; i++)
                    {
                        settings.SetValue($"top{t}_{i}", i);
                        settings.SetValue($"top{t}_{i}", i + 1); // replaces it
                        settings.SetValue($"Sub.sub{t}_{i}", i); // all threads create or use the same sub settings
                        if (i % 10 == 0) settings.RemoveSetting($"top{t}_{i}");
                    }
                }
                catch (Exception e) { errors.Enqueue(e); }
                finally { Interlocked.Decrement(ref writing); }
            }, TaskCreationOptions.LongRunning)).ToArray();
            Task.WaitAll(writers);
            reader.Wait();
            Assert.IsTrue(errors.IsEmpty, string.Join(Environment.NewLine, errors));

            string[] keys = settings.GetAllKeys();
            Assert.AreEqual(keys.Length, keys.Distinct().Count(), "every setting once");
            int top = threads * (count - count / 10), sub = threads * count;
            Assert.AreEqual(top + 1 + sub, keys.Length, "number of settings");
            for (int t = 0; t < threads; t++)
            {
                for (int i = 0; i < count; i++)
                {
                    if (i % 10 == 0) Assert.IsFalse(settings.ContainsSetting($"top{t}_{i}"), $"top{t}_{i} was removed");
                    else Assert.AreEqual(i + 1, settings.GetIntValue($"top{t}_{i}", -1), $"top{t}_{i}");
                    Assert.AreEqual(i, settings.GetIntValue($"Sub.sub{t}_{i}", -1), $"Sub.sub{t}_{i}");
                }
            }
        }
    }
}
