using System.IO;
using System.Linq;
using CADability.UserInterface;

namespace CADability.Tests
{
    /// <summary>
    /// The active language of the <see cref="StringTable"/> and the "Language" setting of the global settings: by default
    /// loading the global settings sets the language from the file; with <see cref="StringTable.LanguageFromGlobalSettings"/>
    /// set to false the application determines it, and reloading the global settings (as after closing a frame) leaves it
    /// alone. The tests use a temporary settings file instead of the developer's one and run alone, because they replace
    /// the global settings and change the active language of the process.
    /// </summary>
    [TestClass]
    public class SettingsLanguageTests
    {
        private string fileName;
        private Settings originalSettings;
        private string originalLanguage;
        private string originalFileName;

        [TestInitialize]
        public void UseTemporarySettingsFile()
        {
            originalSettings = Settings.GlobalSettings;
            originalLanguage = StringTable.ActiveLanguage;
            originalFileName = Settings.GlobalSettingsFileName;
            fileName = Path.Combine(Path.GetTempPath(), "CADability.GlobalSettings." + System.Guid.NewGuid().ToString("N") + ".json");
            Settings.GlobalSettings = null; // so that UseGlobalSettingsFile does not release the original settings
            Settings.UseGlobalSettingsFile(fileName); // the next access loads the temporary file
        }

        [TestCleanup]
        public void RestoreSettings()
        {
            if (Settings.GlobalSettings != originalSettings) Settings.GlobalSettings.Dispose();
            Settings.GlobalSettings = null;
            Settings.UseGlobalSettingsFile(originalFileName);
            Settings.GlobalSettings = originalSettings;
            StringTable.LanguageFromGlobalSettings = true;
            StringTable.ActiveLanguage = originalLanguage;
            if (File.Exists(fileName)) File.Delete(fileName);
        }

        /// <summary>
        /// Saves and releases the global settings and loads them again, as closing a frame and opening the next one does.
        /// </summary>
        private static void CloseAndReload()
        {
            Settings.SaveGlobalSettings();
            Settings.GlobalSettings.Dispose();
            _ = Settings.GlobalSettings;
        }

        private static int IndexOf(string language)
        {
            string active = StringTable.ActiveLanguage;
            try
            {
                for (int i = 0; i < StringTable.GetLanguageNames().Length; i++)
                {
                    StringTable.SetActiveLanguage(i);
                    if (StringTable.ActiveLanguage == language) return i;
                }
                Assert.Fail("no language " + language);
                return -1;
            }
            finally
            {
                StringTable.ActiveLanguage = active;
            }
        }

        /// <summary>
        /// Writes a settings file whose "Language" setting is German, as the first start of a standalone CADability
        /// program under a German user interface does.
        /// </summary>
        private static void WriteGermanSettingsFile()
        {
            StringTable.ActiveLanguage = "deutsch";
            _ = Settings.GlobalSettings;
            Assert.AreEqual(IndexOf("deutsch"), (Settings.GlobalSettings.GetValue("Language") as MultipleChoiceSetting).CurrentSelection);
            Settings.SaveGlobalSettings();
            Settings.GlobalSettings.Dispose();
        }

        [TestMethod]
        [DoNotParallelize]
        public void WithoutSwitchTheLanguageComesFromTheFile()
        {
            WriteGermanSettingsFile();
            _ = Settings.GlobalSettings;
            StringTable.ActiveLanguage = "english";
            CloseAndReload();
            Assert.AreEqual("deutsch", StringTable.ActiveLanguage);
            Assert.IsTrue(Settings.GlobalSettings.SubItems.Contains(Settings.GlobalSettings.GetValue("Language") as IPropertyEntry));

            // choosing the language in the control center changes the active language
            (Settings.GlobalSettings.GetValue("Language") as MultipleChoiceSetting).ListBoxSelected(IndexOf("english"));
            Assert.AreEqual("english", StringTable.ActiveLanguage);
        }

        [TestMethod]
        [DoNotParallelize]
        public void WithSwitchTheHostKeepsItsLanguage()
        {
            WriteGermanSettingsFile();
            StringTable.LanguageFromGlobalSettings = false;
            _ = Settings.GlobalSettings;
            StringTable.ActiveLanguage = "english";
            CloseAndReload();
            Assert.AreEqual("english", StringTable.ActiveLanguage);
            CloseAndReload();
            Assert.AreEqual("english", StringTable.ActiveLanguage);

            // the language stored by another program is kept in the file, but neither applied nor shown
            MultipleChoiceSetting language = Settings.GlobalSettings.GetValue("Language") as MultipleChoiceSetting;
            Assert.IsNotNull(language);
            Assert.AreEqual(IndexOf("deutsch"), language.CurrentSelection);
            Assert.IsFalse(Settings.GlobalSettings.SubItems.Contains(language));
            Assert.IsTrue(Settings.GlobalSettings.SubItems.Length > 0);

            // a change of the setting does not change the active language either
            StringTable.SetActiveLanguage(IndexOf("english")); // a host may call it, it registers for changes of the setting
            language.ListBoxSelected(IndexOf("deutsch"));
            Assert.AreEqual("english", StringTable.ActiveLanguage);
        }

        [TestMethod]
        [DoNotParallelize]
        public void WithSwitchNoLanguageSettingIsAdded()
        {
            StringTable.LanguageFromGlobalSettings = false;
            StringTable.ActiveLanguage = "english";
            _ = Settings.GlobalSettings;
            Assert.IsFalse(Settings.GlobalSettings.ContainsSetting("Language"));
            CloseAndReload();
            Assert.IsFalse(Settings.GlobalSettings.ContainsSetting("Language"));
            Assert.AreEqual("english", StringTable.ActiveLanguage);
        }

        [TestMethod]
        [DoNotParallelize]
        public void FileWithoutLanguageKeepsTheActiveLanguage()
        {
            WriteGermanSettingsFile();
            _ = Settings.GlobalSettings;
            Settings.GlobalSettings.RemoveSetting("Language"); // threw a NullReferenceException
            Assert.IsFalse(Settings.GlobalSettings.ContainsSetting("Language"));
            StringTable.ActiveLanguage = "english";
            CloseAndReload(); // the file has no "Language" now: the active language used to become the first one, German
            Assert.AreEqual("english", StringTable.ActiveLanguage);
            // the setting is added again with the active language
            Assert.AreEqual(IndexOf("english"), (Settings.GlobalSettings.GetValue("Language") as MultipleChoiceSetting).CurrentSelection);
        }

        /// <summary>
        /// The global settings are loaded by the first thread that uses them, also after they were released. Loading
        /// publishes the object first and then adds the settings, so a second thread coming at that time used to get the
        /// settings half filled (or, checking a moment earlier, loaded them a second time and got another object).
        /// </summary>
        [TestMethod]
        [DoNotParallelize]
        public void ThreadsUsingTheSettingsAtOnceGetTheSameCompleteSettings()
        {
            const int threadCount = 16;
            for (int round = 0; round < 20; round++)
            {
                Settings[] seen = new Settings[threadCount];
                bool[] complete = new bool[threadCount];
                System.Exception[] failed = new System.Exception[threadCount];
                using (System.Threading.Barrier barrier = new System.Threading.Barrier(threadCount))
                {
                    System.Threading.Thread[] threads = new System.Threading.Thread[threadCount];
                    for (int i = 0; i < threadCount; i++)
                    {
                        int index = i;
                        threads[i] = new System.Threading.Thread(() =>
                        {
                            try
                            {
                                barrier.SignalAndWait();
                                seen[index] = Settings.GlobalSettings;
                                // the first and the last setting that loading adds
                                complete[index] = seen[index].ContainsSetting("ColorList")
                                    && seen[index].ContainsSetting("Experimental.TestNewContextMenu");
                            }
                            catch (System.Exception ex)
                            {
                                failed[index] = ex;
                            }
                        });
                        threads[i].Start();
                    }
                    foreach (System.Threading.Thread thread in threads) thread.Join();
                }
                Assert.IsTrue(failed.All(ex => ex == null), "round " + round + ": " + failed.FirstOrDefault(ex => ex != null));
                Assert.IsNotNull(seen[0], "round " + round);
                Assert.IsTrue(seen.All(s => ReferenceEquals(s, seen[0])), "one settings object for all threads, round " + round);
                Assert.IsTrue(complete.All(c => c), "no thread sees settings that are still being loaded, round " + round);
                Settings.GlobalSettings.Dispose(); // released: the next access loads them again
            }
        }

        [TestMethod]
        [DoNotParallelize]
        public void WithoutAFileNothingIsReadOrWritten()
        {
            WriteGermanSettingsFile();
            Settings.UseGlobalSettingsFile(null);
            StringTable.ActiveLanguage = "english";
            _ = Settings.GlobalSettings;
            Assert.AreEqual("english", StringTable.ActiveLanguage, "the German file is not read");
            File.Delete(fileName);
            Settings.SaveGlobalSettings();
            Assert.IsFalse(File.Exists(fileName), "nothing is written");
            Assert.IsNull(Settings.GlobalSettingsFileName);
        }

        [TestMethod]
        [DoNotParallelize]
        public void AMissingFileGivesTheDefaultsAndIsWrittenOnSave()
        {
            string nested = Path.Combine(Path.GetTempPath(), "CADability." + System.Guid.NewGuid().ToString("N"), "settings.json");
            try
            {
                Settings.UseGlobalSettingsFile(nested);
                Assert.IsTrue(Settings.GlobalSettings.ContainsSetting("ColorList"), "default settings");
                Settings.SaveGlobalSettings();
                Assert.IsTrue(File.Exists(nested), "the folder is created");
            }
            finally
            {
                Settings.GlobalSettings = null;
                Settings.UseGlobalSettingsFile(fileName);
                if (Directory.Exists(Path.GetDirectoryName(nested))) Directory.Delete(Path.GetDirectoryName(nested), true);
            }
        }

        [TestMethod]
        [DoNotParallelize]
        [DataRow(-1)]
        [DataRow(1000)]
        public void InvalidIndexKeepsTheActiveLanguage(int index)
        {
            StringTable.ActiveLanguage = "english";
            StringTable.SetActiveLanguage(index);
            Assert.AreEqual("english", StringTable.ActiveLanguage);
        }
    }
}
