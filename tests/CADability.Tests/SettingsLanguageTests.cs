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
        private bool originalNeverLoad, originalNeverSave;

        private string TempFileName() => fileName;

        [TestInitialize]
        public void UseTemporarySettingsFile()
        {
            originalSettings = Settings.GlobalSettings;
            originalLanguage = StringTable.ActiveLanguage;
            originalNeverLoad = SettingsGlobalFileName.neverLoadGlobalSettings;
            originalNeverSave = SettingsGlobalFileName.neverSaveGlobalSettings;
            fileName = Path.Combine(Path.GetTempPath(), "CADability.GlobalSettings." + System.Guid.NewGuid().ToString("N") + ".json");
            SettingsGlobalFileName.GetGlobalSettingsFileName += TempFileName;
            SettingsGlobalFileName.neverLoadGlobalSettings = false;
            SettingsGlobalFileName.neverSaveGlobalSettings = false;
            Settings.GlobalSettings = null; // the next access loads the temporary file; the original settings stay intact
        }

        [TestCleanup]
        public void RestoreSettings()
        {
            if (Settings.GlobalSettings != originalSettings) Settings.GlobalSettings.Dispose();
            Settings.GlobalSettings = originalSettings;
            SettingsGlobalFileName.GetGlobalSettingsFileName -= TempFileName;
            SettingsGlobalFileName.neverLoadGlobalSettings = originalNeverLoad;
            SettingsGlobalFileName.neverSaveGlobalSettings = originalNeverSave;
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
            Assert.IsTrue(Settings.GlobalSettings.SubEntries.Contains(Settings.GlobalSettings.GetValue("Language") as IShowProperty));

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
            Assert.IsFalse(Settings.GlobalSettings.SubEntries.Contains(language));
            Assert.IsTrue(Settings.GlobalSettings.SubEntries.Length > 0);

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
