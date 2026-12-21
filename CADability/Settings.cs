using CADability.Actions;
using CADability.GeoObject;
using System;
using System.Collections;
using System.IO;
using System.Runtime.Serialization;
using System.Drawing;


namespace CADability
{
    using CADability.Attribute;
    using CADability.Substitutes;
    using System.Collections.Generic;
    using System.Threading;
    using UserInterface;

    internal class SettingSerializationBinder : SerializationBinder
    {
        public override Type BindToType(string assemblyName, string typeName)
        {
            try
            {
                // System.Diagnostics.Trace.WriteLine(typeName);
                if (typeName.Contains("CADability, Version="))
                {
                    int ind = typeName.IndexOf("CADability, Version=");
                    int ind1 = typeName.IndexOf(",", ind + 20);
                    typeName = typeName.Remove(ind + 20, ind1 - ind - 20);
                    typeName = typeName.Insert(ind + 20, "*");
                }
                Type t = Type.GetType(typeName);
                if (t == null && typeName == "Color") // das macht Probleme wg. verschiedenem Framework
                {
                    Color clr = Color.Black;
                    t = clr.GetType();
                }
                if (t == null && typeName.StartsWith("System.Collections.Generic.Dictionary") && typeName.Contains("System.String")
                    && typeName.Contains("System.Windows.Forms.Shortcut")) // das macht Probleme wg. verschiedenem Framework
                {
                    //Dictionary<string, Shortcut> dct = new Dictionary<string, Shortcut>();
                    //t = dct.GetType();
                }
                if (t == null)
                {
                    t = Type.GetType(typeName + ", " + assemblyName);
                    if (t == null)
                    {
                        t = Type.GetType(typeName);
                    }
                    if (t == null)
                    {
                        t = typeof(DummySerialized);
                    }
                }
                return t;
            }
            catch (Exception e)
            {
                if (e is ThreadAbortException) throw (e);
                return typeof(DummySerialized);
            }
        }
    }
    [Serializable]
    internal class DummySerialized : ISerializable
    {
        Dictionary<string, object> deserializedObjects;
        #region ISerializable Members
        protected DummySerialized(SerializationInfo info, StreamingContext context)
        {
            deserializedObjects = new Dictionary<string, object>();
            SerializationInfoEnumerator e = info.GetEnumerator();
            while (e.MoveNext())
            {
                deserializedObjects[e.Name] = e.Value;
            }
        }
        /// <summary>
        /// Writes the data of this object for the legacy binary serialization (<see cref="System.Runtime.Serialization.ISerializable"/>).
        /// Files are written in the JSON format (<see cref="IJsonSerialize"/>) now; the binary format is still read.
        /// </summary>
        /// <param name="info">receives the data</param>
        /// <param name="context">the destination of the serialization</param>
        public void GetObjectData(SerializationInfo info, StreamingContext context)
        {
            // sollte nicht drankommen
        }

        #endregion
    }

    /// <summary>
    /// Exception thrown by the methods of the <see cref="Settings"/> class, e.g. when a setting is accessed with an invalid name.
    /// </summary>

    public class SettingsException : System.Exception
    {
        /// <summary>
        /// Creates the exception with the given message.
        /// </summary>
        /// <param name="Info">The message (<see cref="Exception.Message"/>)</param>
        public SettingsException(string Info)
            : base(Info)
        {
        }
    }

    /// <summary>
    /// A setting has been changed
    /// </summary>
    public delegate void SettingChangedDelegate(string Name, object NewValue);
    /// <summary>
    /// Implemented by objects that can be values of a <see cref="Settings"/> object and can be changed interactively,
    /// e.g. <see cref="BooleanProperty"/>, <see cref="ColorSetting"/>, <see cref="MultipleChoiceSetting"/> and Settings
    /// itself (for sub settings). The containing Settings object subscribes to the event to notice changes of its values
    /// and forwards them as its own <see cref="Settings.SettingChangedEvent"/>.
    /// </summary>
    public interface ISettingChanged
    {
        /// <summary>
        /// Raised when the value has been changed. The handler receives the name of the setting and the new value.
        /// </summary>
        event SettingChangedDelegate SettingChangedEvent;
    }
    /// <summary>
    /// Delegate for the notification of a change of a value
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="NewValue"></param>
    public delegate void ValueChangedDelegate(object sender, object NewValue);


    /// <summary>
    /// This class is used to give access and store information that influences global behavior of the
    /// CADability system.
    /// There is a static variable <see cref="Settings.GlobalSettings"/>. This is the only use of settings in CADability.
    /// This class behaves as a hierarchical dictionary. The keys are strings, which may have the form "mainkey.subkey"
    /// The values are objects, i.e. any kind of data.
    /// If the objects implement the IPropertyEntry interface they are displayed in the global setting tab of the controlcenter.
    /// There are some classes like <see cref="ColorSetting"/>, <see cref="IntegerProperty"/>, <see cref="DoubleProperty"/>,
    /// <see cref="StringProperty"/> which can be used as a setting value. If you instead simply use a double or string value
    /// the setting will be only available to programming code but not to the user in the ControlCenter.
    /// </summary>
    [Serializable()]
    public class Settings : PropertyEntryImpl, ISerializable, ISettingChanged, IAttributeListContainer, IDeserializationCallback, IJsonSerialize, IJsonSerializeDone
    {
        private Hashtable entries; // Zugriff auf die Settings über den Namen
        [Serializable()]
        private class Pair : IJsonSerialize
        {
            public string Name;
            public object Value;
            public Pair(string name, object val)
            {
                Name = name;
                Value = val;
            }
            protected Pair() // Constructor for JSonSerialize
            {
            }
            public void GetObjectData(IJsonWriteData data)
            {
                data.AddProperty("Name", Name);
                data.AddProperty("Value", Value);
            }

            public void SetObjectData(IJsonReadData data)
            {
                Name = data.GetStringProperty("Name");
                Value = data.GetProperty<object>("Value");
            }
        }
        private ArrayList sortedEntries; // enthält (Name,Value)-Paare, MasterDaten
        // Guards every change of entries and sortedEntries and every enumeration of them. The global settings are read by
        // background threads (a project created in a task clones the attribute lists, an import reads its settings) while
        // the user interface or the application changes them. Hashtable allows reading by key beside a single writer, so
        // GetValue and ContainsSetting do without the lock; but enumerating while another thread adds, removes or replaces
        // a value throws "Collection was modified", two writers at the same time can corrupt the table, and ArrayList allows
        // neither. One lock for all settings objects: changes are rare, and sub settings never wait for each other in a
        // different order. No event is raised and no value is changed while it is held, because handlers may wait for
        // other threads.
        private static readonly object entriesSync = new object();
        private bool modified;
        private bool deserialized; // leider notwendig um das deserialisieren und den callback in eine vernünftige ordnung zu bringen
        /// <summary>
        /// Internal state: the name (key) of this Settings object within the Settings object that contains it as sub settings,
        /// null for a root object like the global settings. It qualifies the names passed to
        /// <see cref="SettingChangedEvent"/> ("mainkey.subkey").
        /// </summary>
        protected string myName; // Name dieses Settings, wenn in einem anderen Setting anthalten
        // The global settings are loaded when they are first used, and again after they were released, by whichever
        // thread comes first: a background task of a construct action as well as the thread of the user interface. Loading
        // assigns globalSettings at its start and then fills it, and what it calls reads the settings through
        // GlobalSettings again. So globalSettings may be incomplete and is used only inside lock (globalSettingsSync), which
        // the loading thread holds (it enters it again); the other threads read loadedGlobalSettings, which is set when the
        // settings are complete.
        private static readonly object globalSettingsSync = new object();
        private static Settings globalSettings; // possibly still being loaded, guarded by globalSettingsSync
        private static Settings loadedGlobalSettings; // globalSettings once it is complete, read without the lock
        private static int loadingGlobalSettings; // > 0 while globalSettings is being loaded, guarded by globalSettingsSync
        /// <summary>
        /// Called inside lock (globalSettingsSync) when loading the global settings ends: makes them visible to the other
        /// threads, unless this was a nested step of loading.
        /// </summary>
        private static void EndLoadingGlobalSettings()
        {
            if (--loadingGlobalSettings == 0) Volatile.Write(ref loadedGlobalSettings, globalSettings);
        }
        /// <summary>
        /// The global settings contain many different settings or configurations for the program execution.
        /// The settings are displayed in the "global" tab of the controlcenter. User code may add or remove settings.
        /// <see cref="Settings.AddSetting"/>.
        /// Loading them sets <see cref="StringTable.ActiveLanguage"/> from the "Language" setting, which the user chooses
        /// in the control center. An application that determines the language itself sets
        /// <see cref="StringTable.LanguageFromGlobalSettings"/> to false before the first access; see
        /// <see cref="UseGlobalSettingsFile"/> for where the settings are stored.
        /// </summary>
        public static Settings GlobalSettings
        {
            get
            {
                Settings res = Volatile.Read(ref loadedGlobalSettings);
                if (res != null) return res;
                lock (globalSettingsSync)
                {   // a second thread waits here until the first one has loaded the settings completely
                    if (globalSettings == null) Reload();
                    return globalSettings;
                }
            }
            set
            {
                lock (globalSettingsSync)
                {
                    globalSettings = value;
                    if (loadingGlobalSettings == 0) Volatile.Write(ref loadedGlobalSettings, value);
                }
            }
        }
        /// <summary>
        /// Writes the global settings (<see cref="GlobalSettings"/>) in JSON format to the given file, overwriting an existing
        /// file. <see cref="SaveGlobalSettings()"/> uses the standard file.
        /// </summary>
        /// <param name="FileName">The name of the file to write</param>
        public static void SaveGlobalSettings(string FileName)
        {
            Stream stream = File.Open(FileName, FileMode.Create);
            JsonSerialize js = new JsonSerialize();
            js.ToStream(stream, GlobalSettings);
            stream.Close();
        }
        /// <summary>
        /// Writes the global settings to the file set with <see cref="UseGlobalSettingsFile"/>. Without such a file it does
        /// nothing. The frame calls it when it is disposed, so that changes made in the control center persist.
        /// </summary>
        public static void SaveGlobalSettings()
        {
            string fileName = GlobalSettingsFileName;
            if (fileName == null) return;
            string directory = System.IO.Path.GetDirectoryName(fileName);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            SaveGlobalSettings(fileName);
        }
        /// <summary>
        /// The file the global settings are read from and written to, set with <see cref="UseGlobalSettingsFile"/>. Null,
        /// the default, means that they are neither read nor written: CADability starts with default settings and does
        /// not touch the file system on its own.
        /// </summary>
        public static string GlobalSettingsFileName { get; private set; }
        /// <summary>
        /// True once the application has called <see cref="UseGlobalSettingsFile"/>, also with null. CADability.Forms then
        /// leaves the choice to it instead of using <see cref="DefaultGlobalSettingsFileName"/>.
        /// </summary>
        internal static bool GlobalSettingsFileChosen { get; private set; }
        /// <summary>
        /// The usual place of the global settings file of a desktop application: "CADability.GlobalSettings.json" in the
        /// local application data folder of the user, or in the documents folder if there is none. CADability.Forms uses it.
        /// </summary>
        public static string DefaultGlobalSettingsFileName
        {
            get
            {
                string path = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(path)) path = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                return System.IO.Path.Combine(path, "CADability.GlobalSettings.json");
            }
        }
        /// <summary>
        /// Reads the global settings from <paramref name="fileName"/> from now on and writes them there with
        /// <see cref="SaveGlobalSettings()"/>, e.g. <see cref="DefaultGlobalSettingsFileName"/>. Null stops reading and
        /// writing. Global settings that are already loaded are released, and the next access to <see cref="GlobalSettings"/>
        /// reads the file; settings it does not have get their default values, and if it does not exist or cannot be read,
        /// all settings start with their defaults. Call it at the start of the application, before the settings are used,
        /// because objects that were made with the previous settings keep them.
        /// </summary>
        /// <param name="fileName">The full path of the file, or null</param>
        public static void UseGlobalSettingsFile(string fileName)
        {
            lock (globalSettingsSync)
            {
                GlobalSettingsFileChosen = true;
                GlobalSettingsFileName = string.IsNullOrWhiteSpace(fileName) ? null : fileName;
                globalSettings?.Dispose();
                GlobalSettings = null;
            }
        }
        /// <summary>
        /// Reads the global settings from the given JSON file and makes them the <see cref="GlobalSettings"/>, disposing the
        /// previous ones. The active language of the <see cref="StringTable"/> is set from the "Language" setting of the file
        /// before the file is read a second time, so that language dependent choices are built correctly; if
        /// <see cref="StringTable.LanguageFromGlobalSettings"/> is false, the active language is left as it is. Exceptions (file
        /// not found, invalid content) are propagated. Usually an application calls <see cref="UseGlobalSettingsFile"/>
        /// instead: then the settings are read when <see cref="GlobalSettings"/> is first used, with default settings if the
        /// file cannot be read and with the settings added that are missing in the file; this method alone does not add
        /// them, and <see cref="SaveGlobalSettings()"/> does not write to <paramref name="FileName"/>.
        /// </summary>
        /// <param name="FileName">The name of the file to read</param>
        public static void LoadGlobalSettings(string FileName)
        {
            lock (globalSettingsSync)
            {
                ++loadingGlobalSettings; // the other threads keep the previous settings until the new ones are read
                try
                {
                    ReadGlobalSettings(FileName);
                }
                finally
                {
                    EndLoadingGlobalSettings();
                }
            }
        }
        private static void ReadGlobalSettings(string FileName)
        {
            Stream stream = null;
            try
            {
                stream = File.Open(FileName, FileMode.Open, FileAccess.Read, FileShare.Read);
                JsonSerialize jsonSerialize = new JsonSerialize();
                if (globalSettings != null) globalSettings.Dispose();
                GlobalSettings = (Settings)jsonSerialize.FromStream(stream);
                // The language must be set before DeserializationDone, because the choices are already built there.
                // If the application determines the language, the choices are built in the active language.
                if (StringTable.LanguageFromGlobalSettings)
                {
                    int lid = GlobalSettings.GetLanguageId();
                    StringTable.SetActiveLanguage(lid);
                }
                GlobalSettings.resourceIdInternal = "GlobalSettings";
                GlobalSettings.modified = false;
                // und nochmal einlesen, jetzt mit der richtigen SparchID
                stream.Seek(0, SeekOrigin.Begin);
                jsonSerialize = new JsonSerialize();
                GlobalSettings = (Settings)jsonSerialize.FromStream(stream);
                GlobalSettings.resourceIdInternal = "GlobalSettings";
                GlobalSettings.modified = false;
            }
            finally
            {
                stream?.Close();
            }
        }
        static Settings()
        {
            try
            {
                Reload();
            }
            catch (TypeInitializationException ex)
            {
                FrameImpl.MainFrame?.UIService.ShowMessageBox(ex.InnerException.Message, "TypeInitializationException", MessageBoxButtons.OK);
            }
        }
        internal static void Reload()
        {
            lock (globalSettingsSync)
            {
                ++loadingGlobalSettings; // the settings are incomplete until all missing ones are added
                try
                {
                    LoadOrCreateGlobalSettings();
                }
                finally
                {
                    EndLoadingGlobalSettings();
                }
            }
        }
        private static void LoadOrCreateGlobalSettings()
        {
            try
            {
                // without a file chosen by the application the settings start with their defaults
                if (GlobalSettingsFileName != null && File.Exists(GlobalSettingsFileName)) LoadGlobalSettings(GlobalSettingsFileName);
            }
            catch(Exception ex)
            {
                if (ex is ThreadAbortException)
                    throw;
                else                
                    globalSettings = new Settings();                
            }
            
            if (globalSettings == null)
            {
                // LoadGlobalSettings fängt exceptions ab, deshalb hier nochmal der test
                globalSettings = new Settings();
            }
            // nach dem Laden oder neu Erstellen der GlobalSettings wird sichergestellt, dass
            // alle gewünschten Settings darin enthalten sind.
            // Die reihenfolge wie die einzelnen Settings hier zugefügt werden ist entscheidend 
            // für die Darstellung im ControlCenter
            GlobalSettings.resourceIdInternal = "GlobalSettings";

            // The language must come first, because some of the following settings already use the StringTable, which
            // needs the active language. If the application determines the language, no "Language" setting is added and
            // an existing one is not applied, but kept unchanged for other applications sharing the file.
            if (!StringTable.LanguageFromGlobalSettings)
            {
                if (GlobalSettings.GetValue("Language") is MultipleChoiceSetting mcs)
                {
                    mcs.choices = StringTable.GetLanguageNames();
                }
            }
            else if (!GlobalSettings.ContainsSetting("Language"))
            {
                string[] values = StringTable.GetLanguageNames();
                MultipleChoiceSetting mcs = new MultipleChoiceSetting("Language.Selected", "Language", values);
                GlobalSettings.AddSetting("Language", mcs);
                int al = StringTable.GetActiveLanguage();
                mcs.SetSelection(al);
                mcs.CurrentSelection = mcs.CurrentIndex;
            }
            else
            {
                MultipleChoiceSetting mcs = GlobalSettings.GetValue("Language") as MultipleChoiceSetting;
                if (mcs != null)
                {
                    mcs.choices = StringTable.GetLanguageNames();
                    StringTable.SetActiveLanguage(mcs.CurrentSelection);
                    mcs.CurrentSelection = mcs.CurrentSelection; // die choices waren beim Lesen noch nicht vorhanden
                }
            }
            AddMissingSettings();
        }
        internal static void AddMissingSettings()
        {

            if (!GlobalSettings.ContainsSetting("ColorList") || GlobalSettings.ColorList.Count == 0)
            {
                GlobalSettings.AddSetting("ColorList", ColorList.GetDefault());
            }
            if (GlobalSettings.ColorList.Current == null)
                GlobalSettings.ColorList.Current = GlobalSettings.ColorList[0];
            (GlobalSettings as IAttributeListContainer).ColorList.menuResourceId = "MenuId.Settings.ColorList";

            if (!GlobalSettings.ContainsSetting("LayerList"))
            {
                LayerList ll = LayerList.GetDefault();
                GlobalSettings.AddSetting("LayerList", ll);
            }
            (GlobalSettings as IAttributeListContainer).LayerList.menuResourceId = "MenuId.Settings.LayerList";

            if (!GlobalSettings.ContainsSetting("LineWidthList"))
            {
                LineWidthList lwl = LineWidthList.GetDefault();
                GlobalSettings.AddSetting("LineWidthList", lwl);
            }
            (GlobalSettings as IAttributeListContainer).LineWidthList.menuResourceId = "MenuId.Settings.LineWidthList";

            if (!GlobalSettings.ContainsSetting("LinePatternList"))
            {
                LinePatternList lwl = LinePatternList.GetDefault();
                GlobalSettings.AddSetting("LinePatternList", lwl);
            }
            (GlobalSettings as IAttributeListContainer).LinePatternList.menuResourceId = "MenuId.Settings.LinePatternList";

            if (!GlobalSettings.ContainsSetting("HatchStyleList"))
            {
                HatchStyleList hsl = HatchStyleList.GetDefault(GlobalSettings);
                GlobalSettings.AddSetting("HatchStyleList", hsl);
            }
            (GlobalSettings as IAttributeListContainer).HatchStyleList.menuResourceId = "MenuId.Settings.HatchStyleList";

            if (!GlobalSettings.ContainsSetting("DimensionStyleList"))
            {
                DimensionStyleList dsl = DimensionStyleList.GetDefault();
                GlobalSettings.AddSetting("DimensionStyleList", dsl);
            }
            (GlobalSettings as IAttributeListContainer).DimensionStyleList.menuResourceId = "MenuId.Settings.DimStyleList";

            if (!GlobalSettings.ContainsSetting("StyleList"))
            {
                StyleList sl = StyleList.GetDefault(GlobalSettings);
                GlobalSettings.AddSetting("StyleList", sl);
                (sl as IAttributeList).Initialize();
            }
            (GlobalSettings as IAttributeListContainer).StyleList.menuResourceId = "MenuId.Settings.StyleList";

            if (!GlobalSettings.ContainsSetting("DefaultModelSize"))
            {
                GlobalSettings.AddSetting("DefaultModelSize", new BoundingBox(0, 100, 0, 100, 0, 100));
            }
            if (!GlobalSettings.ContainsSetting("Formatting"))
            {
                GlobalSettings.AddSetting("Formatting", StandardFormatting);
            }
            else
            {
                Settings s = GlobalSettings.GetSubSetting("Formatting");
                s.resourceIdInternal = "Setting.Formatting";
            }
            if (!GlobalSettings.ContainsSetting("Formatting.Angle"))
            {
                Settings FormattingSetting = GlobalSettings.GetSubSetting("Formatting");
                Settings Angle = new Settings();
                Angle.myName = "Angle";
                Angle.resourceIdInternal = "Setting.Formatting.Angle";
                MultipleChoiceSetting mcang = new MultipleChoiceSetting("Setting.Formatting.Angle.Mode", "Mode");
                mcang.CurrentSelection = 0; // |Grad (dezimal)|Grad (Minuten)|Grad (Minuten,Sekunden)|Bogenmaß
                Angle.AddSetting("Mode", mcang);
                IntegerProperty dec = new IntegerProperty("Setting.Formatting.Angle.Digits", "Digits");
                dec.IntegerValue = 3;
                Angle.AddSetting("Digits", dec);
                FormattingSetting.AddSetting("Angle", Angle);
            }
            if (!GlobalSettings.ContainsSetting("Formatting.Radius"))
            {
                Settings FormattingSetting = GlobalSettings.GetSubSetting("Formatting");
                BooleanProperty mcradius = new BooleanProperty("Setting.Formatting.Radius", "Setting.Formatting.Radius.Values", "Radius");
                mcradius.BooleanValue = true; // 
                FormattingSetting.AddSetting("Radius", mcradius);
            }
            if (!GlobalSettings.ContainsSetting("Formatting.GeneralDouble"))
            {
                Settings FormattingSetting = GlobalSettings.GetSubSetting("Formatting");
                IntegerProperty generalnumdigits = new IntegerProperty("Setting.Formatting.GeneralDouble", "GeneralDouble");
                generalnumdigits.IntegerValue = 3; // Nachkommastellen einzelner Komponenten
                FormattingSetting.AddSetting("GeneralDouble", generalnumdigits);
            }
            if (!GlobalSettings.ContainsSetting("Select"))
            {
                GlobalSettings.AddSetting("Select", SelectObjectsSettings.GetDefault());
            }
            else
            {
                if (GlobalSettings.ContainsSetting("Select.UseFixPoint"))
                {
                    GlobalSettings.RemoveSetting("Select.UseFixPoint");
                }
            }
            if (!GlobalSettings.ContainsSetting("Action"))
            {
                GlobalSettings.AddSetting("Action", new ActionSettings(true));
            }
            else
            {
                ActionSettings acts = GlobalSettings.GetValue("Action") as ActionSettings;
                if (acts != null)
                {
                    acts.Initialize();
                }
            }
            if (!(GlobalSettings.GetValue("Action.PopProperties") is BooleanProperty))
            {	// das soll BoolenProperty sein, war früher anders
                GlobalSettings.RemoveSetting("Action");
                GlobalSettings.AddSetting("Action", new ActionSettings(true));
            }
            Settings colorSettings = null;
            if (!GlobalSettings.ContainsSetting("Colors"))
            {
                colorSettings = new Settings();
                colorSettings.myName = "Colors";
                colorSettings.resourceIdInternal = "Setting.Colors";
                GlobalSettings.AddSetting("Colors", colorSettings);
            }
            else
            {
                colorSettings = GlobalSettings.GetSubSetting("Colors");
            }
            if (!colorSettings.ContainsSetting("Background"))
            {
                ColorSetting cs = new ColorSetting("Background", "Setting.Colors.Background");
                cs.Color = Color.AliceBlue;
                colorSettings.AddSetting("Background", cs);
            }
            if (!colorSettings.ContainsSetting("Grid"))
            {
                ColorSetting cs = new ColorSetting("Grid", "Setting.Colors.Grid");
                cs.Color = Color.LightGoldenrodYellow;
                colorSettings.AddSetting("Grid", cs);
            }
            if (!colorSettings.ContainsSetting("Feedback"))
            {
                ColorSetting cs = new ColorSetting("Feedback", "Setting.Colors.Feedback");
                cs.Color = Color.DarkGray;
                colorSettings.AddSetting("Feedback", cs);
            }
            if (!colorSettings.ContainsSetting("Layout"))
            {
                ColorSetting cs = new ColorSetting("Layout", "Setting.Colors.Layout");
                cs.Color = Color.LightYellow;
                colorSettings.AddSetting("Layout", cs);
            }
            if (!colorSettings.ContainsSetting("Drawingplane"))
            {
                ColorSetting cs = new ColorSetting("Drawingplane", "Setting.Colors.Drawingplane");
                cs.Color = Color.LightSkyBlue;
                colorSettings.AddSetting("Drawingplane", cs);
            }
            if (!colorSettings.ContainsSetting("ActiveFrame"))
            {
                ColorSetting cs = new ColorSetting("ActiveFrame", "Setting.Colors.ActiveFrame");
                cs.Color = Color.LightBlue;
                colorSettings.AddSetting("ActiveFrame", cs);
            }
            if (!GlobalSettings.ContainsSetting("Snap"))
            {
                Settings SnapSetting = new Settings();
                SnapSetting.myName = "Snap";
                SnapSetting.resourceIdInternal = "Setting.Snap";
                GlobalSettings.AddSetting("Snap", SnapSetting);
                BooleanProperty Snap30 = new BooleanProperty("Snap.Snap30", "YesNo.Values", "Snap30");
                Snap30.BooleanValue = false;
                SnapSetting.AddSetting("Circle30", Snap30);
                BooleanProperty Snap45 = new BooleanProperty("Snap.Snap45", "YesNo.Values", "Snap45");
                Snap45.BooleanValue = false;
                SnapSetting.AddSetting("Circle45", Snap45);
            }
            if (!GlobalSettings.ContainsSetting("Snap.SnapLocalOrigin"))
            {
                Settings SnapSetting = GlobalSettings.GetSubSetting("Snap");
                BooleanProperty SnapLocalOrigin = new BooleanProperty("Snap.SnapLocalOrigin", "YesNo.Values", "SnapLocalOrigin");
                SnapLocalOrigin.BooleanValue = true;
                SnapSetting.AddSetting("SnapLocalOrigin", SnapLocalOrigin);
            }
            if (!GlobalSettings.ContainsSetting("Snap.SnapGlobalOrigin"))
            {
                Settings SnapSetting = GlobalSettings.GetSubSetting("Snap");
                BooleanProperty SnapGlobalOrigin = new BooleanProperty("Snap.SnapGlobalOrigin", "YesNo.Values", "SnapGlobalOrigin");
                SnapGlobalOrigin.BooleanValue = true;
                SnapSetting.AddSetting("SnapGlobalOrigin", SnapGlobalOrigin);
            }
            if (!GlobalSettings.ContainsSetting("Approximate"))
            {
                Settings ApproximateSetting = new Settings();
                ApproximateSetting.resourceIdInternal = "Approximate";
                GlobalSettings.AddSetting("Approximate", ApproximateSetting);
                DoubleProperty prec = new DoubleProperty("Precision", "Approximate.Precision", 0.001, null);
                ApproximateSetting.AddSetting("Precision", prec);
                MultipleChoiceSetting mcs = new MultipleChoiceSetting("Approximate.Mode", "Approximate");
                mcs.CurrentSelection = 0;
                ApproximateSetting.AddSetting("Mode", mcs);
            }
            if (!GlobalSettings.ContainsSetting("Path"))
            {
                Settings PathSetting = new Settings();
                PathSetting.resourceIdInternal = "Path";
                GlobalSettings.AddSetting("Path", PathSetting);
                DoubleProperty gap = new DoubleProperty("MaxGap", "Path.MaxGap", 0.001, null);
                PathSetting.AddSetting("MaxGap", gap);
            }
            if (!GlobalSettings.ContainsSetting("UseReferences"))
            {
                MultipleChoiceSetting mcs = new MultipleChoiceSetting("Symbols.UseReferences", "UseReferences");
                GlobalSettings.AddSetting("UseReferences", mcs);
            }

            if (!GlobalSettings.ContainsSetting("Ruler"))
            {
                Settings RulerSetting = new Settings();
                RulerSetting.resourceIdInternal = "Ruler";
                RulerSetting.myName = "Ruler";
                GlobalSettings.AddSetting("Ruler", RulerSetting);
                MultipleChoiceSetting mcs = new MultipleChoiceSetting("Ruler.Show", "Show");
                mcs.CurrentSelection = 0; // kein Lineal anzeigen
                RulerSetting.AddSetting("Show", mcs);
            }
            if (!GlobalSettings.ContainsSetting("DxfDwg"))
            {
                Settings DxfDwgSetting = new Settings();
                DxfDwgSetting.resourceIdInternal = "DxfDwg";
                DxfDwgSetting.myName = "DxfDwg";
                GlobalSettings.AddSetting("DxfDwg", DxfDwgSetting);
                MultipleChoiceSetting mcsVersion = new MultipleChoiceSetting("DxfDwg.Version", "Version");
                mcsVersion.CurrentSelection = 7;
                DxfDwgSetting.AddSetting("Version", mcsVersion);
            }
            // "Format" (DWG/DXF/DXB) and "Text" (Fit/Original) were never read, the export dialog chooses the format
            if (GlobalSettings.ContainsSetting("DxfDwg.Format")) GlobalSettings.RemoveSetting("DxfDwg.Format");
            if (GlobalSettings.ContainsSetting("DxfDwg.Text")) GlobalSettings.RemoveSetting("DxfDwg.Text");
            if (!GlobalSettings.ContainsSetting("DxfDwg.ImportDimension"))
            {
                Settings DxfDwgSetting = GlobalSettings.GetSubSetting("DxfDwg");
                MultipleChoiceSetting mcsDimension = new MultipleChoiceSetting("DxfDwg.ImportDimension", "ImportDimension");
                mcsDimension.CurrentSelection = 0;
                DxfDwgSetting.AddSetting("ImportDimension", mcsDimension);
            }
            if (!GlobalSettings.ContainsSetting("DxfDwg.ExportDimension"))
            {
                Settings DxfDwgSetting = GlobalSettings.GetSubSetting("DxfDwg");
                MultipleChoiceSetting mcsDimension = new MultipleChoiceSetting("DxfDwg.ExportDimension", "ExportDimension");
                mcsDimension.CurrentSelection = 0;
                DxfDwgSetting.AddSetting("ExportDimension", mcsDimension);
            }
            if (!GlobalSettings.ContainsSetting("StepImport"))
            {
                Settings StepImportSetting = new Settings();
                StepImportSetting.resourceIdInternal = "StepImport";
                StepImportSetting.myName = "StepImport";
                GlobalSettings.AddSetting("StepImport", StepImportSetting);
                BooleanProperty parallel = new BooleanProperty("StepImport.Parallel", "YesNo.Values", "Parallel");
                parallel.BooleanValue = true;
                StepImportSetting.AddSetting("Parallel", parallel);
                BooleanProperty combineFaces = new BooleanProperty("StepImport.CombineFaces", "YesNo.Values", "CombineFaces");
                combineFaces.BooleanValue = true;
                StepImportSetting.AddSetting("CombineFaces", combineFaces);
            }
            if (!GlobalSettings.ContainsSetting("StepImport.Blocks"))
            {
                Settings StepImportSetting = GlobalSettings.GetSubSetting("StepImport");
                BooleanProperty makeBlocks = new BooleanProperty("StepImport.Blocks", "YesNo.Values", "Blocks");
                makeBlocks.BooleanValue = true;
                StepImportSetting.AddSetting("Blocks", makeBlocks);
            }
            if (!GlobalSettings.ContainsSetting("StepImport.PreferNonPeriodic"))
            {
                Settings StepImportSetting = GlobalSettings.GetSubSetting("StepImport");
                BooleanProperty preferNonPeriodic = new BooleanProperty("StepImport.PreferNonPeriodic", "YesNo.Values", "PreferNonPeriodic");
                preferNonPeriodic.BooleanValue = false;
                StepImportSetting.AddSetting("PreferNonPeriodic", preferNonPeriodic);
            }
            if (!GlobalSettings.ContainsSetting("SvgImport"))
            {
                Settings SvgImportSetting = new Settings();
                SvgImportSetting.resourceIdInternal = "SvgImport";
                SvgImportSetting.myName = "SvgImport";
                GlobalSettings.AddSetting("SvgImport", SvgImportSetting);
                BooleanProperty strokeToFaces = new BooleanProperty("SvgImport.StrokeToFaces", "YesNo.Values", "StrokeToFaces");
                strokeToFaces.BooleanValue = true;
                SvgImportSetting.AddSetting("StrokeToFaces", strokeToFaces);
                BooleanProperty respectPaintOrder = new BooleanProperty("SvgImport.RespectPaintOrder", "YesNo.Values", "RespectPaintOrder");
                respectPaintOrder.BooleanValue = true;
                SvgImportSetting.AddSetting("RespectPaintOrder", respectPaintOrder);
            }
            if (!GlobalSettings.ContainsSetting("Grid"))
            {
                Settings GridSetting = new Settings();
                GridSetting.resourceIdInternal = "Grid";
                GridSetting.myName = "Grid";
                GlobalSettings.AddSetting("Grid", GridSetting);
                DoubleProperty dxProperty = new DoubleProperty("XDistance", "Grid.XDistance", 10.0, null);
                DoubleProperty dyProperty = new DoubleProperty("YDistance", "Grid.YDistance", 10.0, null);
                MultipleChoiceSetting mcs = new MultipleChoiceSetting("Grid.DisplayMode", "DisplayMode");
                mcs.CurrentSelection = 0;
                GridSetting.AddSetting("XDistance", dxProperty);
                GridSetting.AddSetting("YDistance", dyProperty);
                GridSetting.AddSetting("DisplayMode", mcs);
                GlobalSettings.AddSetting("Grid", GridSetting);
            }
            if (!GlobalSettings.ContainsSetting("ShortCut"))
            {
                // GlobalSettings.AddSetting("ShortCut", new ShortCuts());
            }
            if (!GlobalSettings.ContainsSetting("Font"))
            {
                Settings FontSetting = new Settings();
                FontSetting.resourceIdInternal = "Font";
                FontSetting.myName = "Font";
                GlobalSettings.AddSetting("Font", FontSetting);
                MultipleChoiceSetting mcs = new MultipleChoiceSetting("Font.DisplayMode", "DisplayMode");
                mcs.CurrentSelection = 0;
                FontSetting.AddSetting("DisplayMode", mcs);
                MultipleChoiceSetting mcsp = new MultipleChoiceSetting("Font.Precision", "Precision");
                mcsp.CurrentSelection = 0;
                FontSetting.AddSetting("Precision", mcsp);
                GlobalSettings.AddSetting("Font", FontSetting);
            }
            if (!GlobalSettings.ContainsSetting("Printing"))
            {
                Settings PrintSetting = new Settings();
                PrintSetting.resourceIdInternal = "Printing";
                PrintSetting.myName = "Printing";
                GlobalSettings.AddSetting("Printing", PrintSetting);
                MultipleChoiceSetting mcs = new MultipleChoiceSetting("Printing.Mode", "PrintingMode");
                mcs.CurrentSelection = 0;
                PrintSetting.AddSetting("PrintingMode", mcs);
                // hier sollten noch mehr Einstellungen folgen
            }
            if (!GlobalSettings.ContainsSetting("Printing.GDIShading"))
            {
                Settings PrintSetting = GlobalSettings.GetSubSetting("Printing");
                BooleanProperty GDIShading = new BooleanProperty("Printing.GDIShading", "YesNo.Values", "GDIShading");
                GDIShading.BooleanValue = true;
                PrintSetting.AddSetting("GDIShading", GDIShading);
            }
            if (!GlobalSettings.ContainsSetting("Printing.GDIBitmap"))
            {
                Settings PrintSetting = GlobalSettings.GetSubSetting("Printing");
                BooleanProperty GDIBitmap = new BooleanProperty("Printing.GDIBitmap", "YesNo.Values", "GDIBitmap");
                GDIBitmap.BooleanValue = true;
                PrintSetting.AddSetting("GDIBitmap", GDIBitmap);
            }
            if (!GlobalSettings.ContainsSetting("Printing.GDICoverage"))
            {
                Settings PrintSetting = GlobalSettings.GetSubSetting("Printing");
                BooleanProperty GDICoverage = new BooleanProperty("Printing.GDICoverage", "YesNo.Values", "GDICoverage");
                GDICoverage.BooleanValue = false;
                PrintSetting.AddSetting("GDICoverage", GDICoverage);
            }
            if (!GlobalSettings.ContainsSetting("Printing.UseZOrder"))
            {
                Settings PrintSetting = GlobalSettings.GetSubSetting("Printing");
                BooleanProperty UseZOrder = new BooleanProperty("Printing.UseZOrder", "YesNo.Values", "UseZOrder");
                UseZOrder.BooleanValue = true;
                PrintSetting.AddSetting("UseZOrder", UseZOrder);
            }
            if (!GlobalSettings.ContainsSetting("Experimental"))
            {
                Settings ExperimentalSetting = new Settings();
                ExperimentalSetting.resourceIdInternal = "Experimental";
                ExperimentalSetting.myName = "Experimental";
                GlobalSettings.AddSetting("Experimental", ExperimentalSetting);
            }
            if (!GlobalSettings.ContainsSetting("Experimental.TestNewContextMenu"))
            {
                Settings ExperimentalSetting = GlobalSettings.GetSubSetting("Experimental");
                BooleanProperty TestNewContextMenu = new BooleanProperty("Experimental.TestNewContextMenu", "YesNo.Values", "TestNewContextMenu");
                TestNewContextMenu.BooleanValue = true;
                ExperimentalSetting.AddSetting("TestNewContextMenu", TestNewContextMenu);
            }
        }
        private static Settings StandardFormatting
        {
            get
            {
                Settings res = new Settings();
                res.myName = "Formatting";
                res.resourceIdInternal = "Setting.Formatting";
                MultipleChoiceSetting mcdim = new MultipleChoiceSetting("Setting.Formatting.Dimension", "Dimension");
                mcdim.CurrentSelection = 2; // immer 2D | vorzugsweise 2D | immer 3D
                res.AddSetting("Dimension", mcdim);

                MultipleChoiceSetting mcdec = new MultipleChoiceSetting("Setting.Formatting.Decimal", "Decimal");
                mcdec.CurrentSelection = 0; // Systemeinstellung | Punkt | Komma
                res.AddSetting("Decimal", mcdec);

                MultipleChoiceSetting mcsys = new MultipleChoiceSetting("Setting.Formatting.System", "System");
                mcsys.CurrentSelection = 0; // lokal | absolut | beides
                res.AddSetting("System", mcsys);

                // eingeschachtelt: Koordinaten
                Settings coordSystem = new Settings();
                coordSystem.myName = "Coordinate";
                coordSystem.resourceIdInternal = "Setting.Formatting.Coordinate";

                IntegerProperty coordnum = new IntegerProperty("Setting.Formatting.Coordinate.Digits", "Digits");
                coordnum.IntegerValue = 1; // Nachkommastellen Übersicht
                coordSystem.AddSetting("Digits", coordnum);

                IntegerProperty coordnumcomp = new IntegerProperty("Setting.Formatting.Coordinate.ComponentsDigits", "ComponentsDigits");
                coordnumcomp.IntegerValue = 3; // Nachkommastellen einzelner Komponenten
                coordSystem.AddSetting("ComponentsDigits", coordnumcomp);

                IntegerProperty generalnumdigits = new IntegerProperty("Setting.Formatting.GeneralDouble", "GeneralDouble");
                generalnumdigits.IntegerValue = 3; // Nachkommastellen einzelner Komponenten
                res.AddSetting("GeneralDouble", generalnumdigits);

                MultipleChoiceSetting mcshowz = new MultipleChoiceSetting("Setting.Formatting.Coordinate.ZValue", "ZValue");
                mcshowz.CurrentSelection = 0; // darstellen | nicht darstellen
                coordSystem.AddSetting("ZValue", mcshowz);

                res.AddSetting("Coordinate", coordSystem);

                // eingeschachtelt: Vektoren (Digits wie Koordinaten)
                Settings vector = new Settings();
                vector.myName = "Vector";
                vector.resourceIdInternal = "Setting.Formatting.Vector";

                MultipleChoiceSetting vectormode = new MultipleChoiceSetting("Setting.Formatting.Vector.Mode", "Mode");
                vectormode.CurrentSelection = 0; // als Winkel | polar | X-Y-Z-Werte
                vector.AddSetting("Mode", vectormode);

                res.AddSetting("Vector", vector);


                // fehlt noch: 
                // Winkel: Grad mit Dezimalstellen, Grad Minuten, Grad Minuten Sekunden
                // Vektoren brauchen auch Dezimalstellen, Längen auch.

                return res;
            }
        }
        /// <summary>
        /// GlobalSettings has registered the Application.ApplicationExit event. This call saves the settings
        /// and unregisters the event.
        /// </summary>
        public static void ShutDown()
        {
            GlobalSettings = null;
        }
        /// <summary>
        /// Creates an empty settings object. Sub settings are created automatically by
        /// <see cref="AddSetting(string, object)"/> with a dotted name; the deserialization also uses this constructor.
        /// </summary>
        public Settings()
        {
            entries = new Hashtable();
            sortedEntries = new ArrayList();
            modified = false;
        }

        /// <summary>
        /// Creates an empty settings object with the given resource id, which determines the label and the tooltip when the
        /// settings are shown in the control center (see <see cref="PropertyEntryImpl.resourceIdInternal"/>).
        /// </summary>
        /// <param name="ResourceID">The resource id for the <see cref="StringTable"/></param>
        public Settings(string ResourceID)
        {
            entries = new Hashtable();
            sortedEntries = new ArrayList();
            modified = false;
            resourceIdInternal = ResourceID;
            myName = ResourceID;
        }

        /// <summary>
        /// Adds a setting with the given name and value, replacing an existing setting of that name. A name of the form
        /// "mainkey.subkey" puts the value into the sub settings "mainkey", which are created if necessary. Values that
        /// implement <see cref="ISettingChanged"/> are observed so that their changes raise <see cref="SettingChangedEvent"/>,
        /// attribute lists (<see cref="IAttributeList"/>) get this object as their owner. Raises
        /// <see cref="SettingChangedEvent"/> with the new value and marks the settings as modified. The settings keep the
        /// order in which they were added, which is the order of display in the control center.
        /// </summary>
        /// <param name="Name">The name (key) of the setting, dotted for sub settings</param>
        /// <param name="Value">The value. An object implementing <see cref="IPropertyEntry"/> (e.g. <see cref="BooleanProperty"/>,
        /// <see cref="IntegerProperty"/>, <see cref="DoubleProperty"/>, <see cref="ColorSetting"/>,
        /// <see cref="MultipleChoiceSetting"/>) is shown and can be edited in the control center; a plain value (bool, int,
        /// double, string) is only accessible by code</param>
        public void AddSetting(string Name, object Value)
        {
            string[] Parts = Name.Split(new Char[] { '.' }, 2); // beim 1. Punkt auftrennen
            modified = true;
            if (Parts.Length == 1)
            {
                // überschreibt bestehenden. Vollständigkeitshalber müsste der bestehende 
                // die events abmelden
                RemoveSetting(Name);
                lock (entriesSync)
                {   // another thread may have added the same name since RemoveSetting
                    RemoveEntry(Name);
                    entries[Name] = Value;
                    sortedEntries.Add(new Pair(Name, Value));
                }
                Observe(Value);
            }
            else if (Parts.Length == 2)
            {
                Settings SubSettings;
                lock (entriesSync)
                {
                    SubSettings = entries[Parts[0]] as Settings;
                    if (SubSettings == null)
                    {
                        SubSettings = new Settings();
                        SubSettings.myName = Parts[0];
                        RemoveEntry(Parts[0]);
                        entries[Parts[0]] = SubSettings;
                        sortedEntries.Add(new Pair(Parts[0], SubSettings));
                    }
                }
                SubSettings.AddSetting(Parts[1], Value);
            }

            if (SettingChangedEvent != null) SettingChangedEvent(Name, Value);
        }
        /// <summary>
        /// Removes the setting with the given name (dotted names address sub settings). Raises
        /// <see cref="SettingChangedEvent"/> with a null value before the setting is removed. Nothing happens if there is
        /// no such setting.
        /// </summary>
        /// <param name="Name">The name of the setting</param>
        public void RemoveSetting(string Name)
        {
            //TODO: fehlt noch events entfernen
            string[] Parts = Name.Split(new Char[] { '.' }, 2); // beim 1. Punkt auftrennen
            if (Parts.Length == 1)
            {
                if (entries.Contains(Name))
                {
                    OnSettingChanged(Name, null);
                    lock (entriesSync) RemoveEntry(Name);
                }
            }
            else
            {
                Settings SubSettings = entries[Parts[0]] as Settings;
                if (SubSettings != null)
                {
                    SubSettings.RemoveSetting(Parts[1]);
                }
            }
        }
        /// <summary>
        /// Adds the direct entry <paramref name="name"/> like <see cref="AddSetting(string, object)"/>, but only if there is
        /// no entry of that name: when two threads add the same missing entry at the same time, both use the one added
        /// first. Returns false if there already was one.
        /// </summary>
        private bool AddSettingIfMissing(string name, object value)
        {
            lock (entriesSync)
            {
                if (entries.ContainsKey(name)) return false;
                entries[name] = value;
                sortedEntries.Add(new Pair(name, value));
            }
            modified = true;
            Observe(value);
            SettingChangedEvent?.Invoke(name, value);
            return true;
        }
        /// <summary>
        /// Subscribes to the change events of a value that was just added and makes this object the owner of an attribute list.
        /// </summary>
        private void Observe(object value)
        {
            ISettingChanged sc = value as ISettingChanged;
            if (sc != null) sc.SettingChangedEvent += new SettingChangedDelegate(OnSettingChanged);

            IAttributeList al = value as IAttributeList;
            if (al != null) al.Owner = this;

            INotifyModification nm = value as INotifyModification;
            if (nm != null) nm.DidModifyEvent += new DidModifyDelegate(OnDidModify);
        }
        /// <summary>
        /// Removes the direct entry <paramref name="name"/> from <see cref="entries"/> and <see cref="sortedEntries"/>, if
        /// there is one. Called inside lock (entriesSync).
        /// </summary>
        private void RemoveEntry(string name)
        {
            entries.Remove(name);
            for (int i = 0; i < sortedEntries.Count; ++i)
            {
                Pair p = sortedEntries[i] as Pair;
                if (p.Name == name)
                {
                    sortedEntries.RemoveAt(i);
                    break;
                }
            }
        }
        /// <summary>
        /// Returns a copy of <see cref="sortedEntries"/>, so that it can be enumerated while other threads change the settings.
        /// </summary>
        private Pair[] SortedEntriesSnapshot()
        {
            lock (entriesSync) return (Pair[])sortedEntries.ToArray(typeof(Pair));
        }
        /// <summary>
        /// Checks whether a setting with the given name exists (dotted names address sub settings).
        /// </summary>
        /// <param name="Name">The name of the setting</param>
        /// <returns>true if the setting exists</returns>
        public bool ContainsSetting(string Name)
        {
            string[] Parts = Name.Split(new Char[] { '.' }, 2); // beim 1. Punkt auftrennen
            if (Parts.Length == 1)
            {
                return entries.ContainsKey(Name);
            }
            else if (Parts.Length == 2)
            {
                Settings SubSettings = entries[Parts[0]] as Settings;
                if (SubSettings != null)
                {
                    return SubSettings.ContainsSetting(Parts[1]);
                }
                else
                {
                    return false;
                }
            }
            return false;
        }
        /// <summary>
        /// Changes the order of the settings, which is the order of display in the control center: the setting
        /// <paramref name="toMove"/> is placed directly before or after the setting <paramref name="moveTo"/>. Both names
        /// must be direct entries of this settings object (not dotted); if one of them does not exist, nothing happens.
        /// </summary>
        /// <param name="toMove">The name of the setting to move</param>
        /// <param name="moveTo">The name of the setting that marks the new position</param>
        /// <param name="setBefore">true to place it before <paramref name="moveTo"/>, false to place it after</param>
        public void RearrangeSetting(string toMove, string moveTo, bool setBefore)
        {
            lock (entriesSync)
            {
                Pair sourcePair = null;
                Pair targetPair = null;
                foreach (Pair p in sortedEntries)
                {
                    if (p.Name == toMove)
                    {
                        sourcePair = p;
                    }
                    else if (p.Name == moveTo)
                    {
                        targetPair = p;
                    }
                }
                if (sourcePair != null && targetPair != null)
                {
                    sortedEntries.Remove(sourcePair);
                    int ind = sortedEntries.IndexOf(targetPair);
                    if (!setBefore) ++ind;
                    sortedEntries.Insert(ind, sourcePair);
                }
            }
        }
        internal int GetLanguageId()
        {   // das wird aufgerufen wenn das Objekt noch nicht DeserializationDone bekommen hat. Aber
            // sortedEntries sollte schon existieren
            if (sortedEntries == null) return -1;
            foreach (Pair p in SortedEntriesSnapshot())
            {
                if (p.Name == "Language")
                {
                    MultipleChoiceSetting mcs = p.Value as MultipleChoiceSetting;
                    if (mcs != null)
                    {
                        return mcs.CurrentSelection;
                    }
                }
            }
            return -1;
        }
        /// <summary>
        /// Returns the value of the setting with the given name. A dotted name ("mainkey.subkey") addresses a setting in the
        /// sub settings "mainkey". The value is the object as it was added: a plain value or a property object like
        /// <see cref="BooleanProperty"/>; the typed methods <see cref="GetBoolValue(string, bool)"/>,
        /// <see cref="GetIntValue(string, int)"/>, <see cref="GetDoubleValue(string, double)"/> and
        /// <see cref="GetStringValue(string, string)"/> unwrap it.
        /// </summary>
        /// <param name="Name">The name of the setting</param>
        /// <returns>The value, or null if there is no such setting</returns>
        public object GetValue(string Name)
        {
            // wenn der Name mit Punkten getrennt ist, so handelt es sich um SubSettings
            string[] Parts = Name.Split(new Char[] { '.' }, 2); // beim 1. Punkt auftrennen
            if (Parts.Length == 1) return entries[Name];
            else if (Parts.Length == 2)
            {
                Settings SubSettings = entries[Parts[0]] as Settings;
                if (SubSettings != null) return SubSettings.GetValue(Parts[1]);
            }
            return null;
        }
        /// <summary>
        /// Returns the setting with the given name as a double. The setting may be stored as a double or as a
        /// <see cref="DoubleProperty"/>.
        /// </summary>
        /// <param name="name">The name of the setting (dotted for sub settings)</param>
        /// <param name="defaultValue">The value to return if the setting does not exist or has another type</param>
        /// <returns>The value of the setting or <paramref name="defaultValue"/></returns>
        public double GetDoubleValue(string name, double defaultValue)
        {
            object o = GetValue(name);
            if (o is double d) 
                return d;
            if (o is DoubleProperty property) 
                return property.GetDouble();

            return defaultValue;
        }
        /// <summary>
        /// Returns the setting with the given name as an int. The setting may be stored as an int, a double (truncated), an
        /// <see cref="IntegerProperty"/> or a <see cref="MultipleChoiceSetting"/> (the index of the current selection).
        /// </summary>
        /// <param name="name">The name of the setting (dotted for sub settings)</param>
        /// <param name="defaultValue">The value to return if the setting does not exist or has another type</param>
        /// <returns>The value of the setting or <paramref name="defaultValue"/></returns>
        public int GetIntValue(string name, int defaultValue)
        {
            object o = GetValue(name);
            switch (o)
            {
                case int i:
                    return i;
                case double d:
                    return (int)d;
                case IntegerProperty property:
                    return (int)property;
                case MultipleChoiceSetting setting:
                    return setting.CurrentSelection;
                default:
                    return defaultValue;
            }
        }
        /// <summary>
        /// Returns the setting with the given name as a bool. The setting may be stored as a bool or as a
        /// <see cref="BooleanProperty"/>.
        /// </summary>
        /// <param name="name">The name of the setting (dotted for sub settings)</param>
        /// <param name="defaultValue">The value to return if the setting does not exist or has another type</param>
        /// <returns>The value of the setting or <paramref name="defaultValue"/></returns>
        public bool GetBoolValue(string name, bool defaultValue)
        {
            object o = GetValue(name);
            switch (o)
            {
                case bool b:
                    return b;
                case BooleanProperty property:
                    return property.BooleanValue;
                default:
                    return defaultValue;
            }
        }
        /// <summary>
        /// Returns the setting with the given name as a string. A <see cref="StringProperty"/> yields its text, any other
        /// existing value is converted with ToString().
        /// </summary>
        /// <param name="name">The name of the setting (dotted for sub settings)</param>
        /// <param name="defaultValue">The value to return if the setting does not exist</param>
        /// <returns>The value of the setting or <paramref name="defaultValue"/></returns>
        public string GetStringValue(string name, string defaultValue)
        {
            object o = GetValue(name);
            if (o is StringProperty property) 
                return property.GetString();
            if (o != null) 
                return o.ToString();
            return defaultValue;
        }
        /// <summary>
        /// Returns the names of all settings, one entry per setting in display order; the entries of a sub settings object
        /// follow its own entry with dotted names (e.g. "Snap.Circle30"), so every entry is a valid name for
        /// <see cref="GetValue(string)"/>. <see cref="Dispose"/> uses it to unsubscribe from all settings.
        /// </summary>
        /// <returns>One name per setting</returns>
        public string[] GetAllKeys()
        {
            List<string> res = new List<string>();
            foreach (Pair p in SortedEntriesSnapshot())
            {
                res.Add(p.Name);
                if (p.Value is Settings settings)
                {
                    string[] sub = settings.GetAllKeys();
                    for (int j = 0; j < sub.Length; j++)
                    {
                        res.Add(p.Name + "." + sub[j]);
                    }
                }
            }
            return res.ToArray();
        }
        /// <summary>
        /// Sets the value of the setting with the given name (dotted names address sub settings, which are created if
        /// necessary). A setting that does not exist is added (<see cref="AddSetting(string, object)"/>). If the existing
        /// setting is a property object (<see cref="BooleanProperty"/>, <see cref="IntegerProperty"/>,
        /// <see cref="DoubleProperty"/>, <see cref="ColorSetting"/>, <see cref="MultipleChoiceSetting"/>), the plain value
        /// (bool, int, double, <see cref="Color"/>, index of the selection) is set into that object, otherwise the value is
        /// replaced. A null value is ignored. Raises <see cref="SettingChangedEvent"/> and marks the settings as modified.
        /// </summary>
        /// <param name="name">The name of the setting</param>
        /// <param name="newValue">The new value</param>
        /// <exception cref="SettingsException">if the type of the new value does not fit the existing setting, or the name is invalid</exception>
        public void SetValue(string name, object newValue)
        {
            SetValue(name, newValue, false);
            OnSettingChanged(name, newValue);
        }
        private void SetValue(string name, object NewValue, bool notify)
        {
            // wenn der Name mit Punkten getrennt ist, so handelt es sich um SubSettings
            string[] Parts = name.Split(new Char[] { '.' }, 2); // beim 1. Punkt auftrennen
            if (Parts.Length == 2)
            {
                object existing = entries[Parts[0]];
                if (existing == null) AddSettingIfMissing(Parts[0], new Settings());
                else if (!(existing is Settings)) AddSetting(Parts[0], new Settings()); // replaces a plain value of that name
                Settings SubSettings = entries[Parts[0]] as Settings;
                if (SubSettings != null) SubSettings.SetValue(Parts[1], NewValue, false);
            }
            else if (Parts.Length == 1)
            {
                object existing = entries[name];
                if (NewValue == null)
                {
                }
                else if (existing != null)
                {
                    if (NewValue.GetType() == existing.GetType())
                    {
                        ReplaceEntry(name, NewValue); // damit sind die primitiven Typen abgedeckt
                    }
                    else
                    {	// der Key existiert, aber hat einen anderen Typ. Das sind die Fälle
                        // in denen ein IPropertyEntry Typ existiert. Wenn der cast von NewValue
                        // nicht klappt, dann gibt es halt eine exception, aber das ist explizit
                        // so gewollt
                        // The property objects are changed in place, outside the lock: they raise their events.
                        if (existing.GetType() == typeof(BooleanProperty))
                        {
                            ((BooleanProperty)existing).BooleanValue = (bool)NewValue;
                        }
                        else if (existing.GetType() == typeof(IntegerProperty) && NewValue is int value)
                        {
                            ((IntegerProperty)existing).SetInt(value);
                        }
                        else if (existing.GetType() == typeof(DoubleProperty) && NewValue is double newValue)
                        {
                            ((DoubleProperty)existing).SetDouble(newValue);
                        }
                        else if (existing.GetType() == typeof(ColorSetting))
                        {
                            ((ColorSetting)existing).Color = (Color)NewValue;
                        }
                        else if (existing.GetType() == typeof(MultipleChoiceSetting))
                        {
                            ((MultipleChoiceSetting)existing).SetSelection((int)NewValue);
                        }
                        else if (existing.GetType() == typeof(bool) && NewValue is BooleanProperty)
                        {
                            ReplaceEntry(name, NewValue);
                        }
                        else if (existing.GetType() == typeof(double) && NewValue is int)
                        {   // maybe was read as a double from global settings
                            ReplaceEntry(name, NewValue);
                        }
                        // TODO: andere PropertyTypen implementieren
                        else
                        {
                            throw new SettingsException("SetValue: invalid value type");
                        }
                    }
                }
                else
                {
                    this.AddSetting(name, NewValue);
                }
            }
            else
            {
                throw new SettingsException("SetValue: parameter Name is invalid");
            }
        }
        /// <summary>
        /// Replaces the value of the existing direct entry <paramref name="name"/> in <see cref="entries"/> and in its pair
        /// of <see cref="sortedEntries"/>. If another thread has removed the entry in the meantime, it is added again.
        /// </summary>
        private void ReplaceEntry(string name, object value)
        {
            lock (entriesSync)
            {
                entries[name] = value;
                for (int i = 0; i < sortedEntries.Count; ++i)
                {
                    Pair p = sortedEntries[i] as Pair;
                    if (p.Name == name)
                    {
                        p.Value = value;
                        return;
                    }
                }
                sortedEntries.Add(new Pair(name, value));
            }
        }
        /// <summary>
        /// Converts the given object into a bool. Values of type bool can be stored in the settings in two ways: as a primitive
        /// bool and as a <see cref="BooleanProperty"/>, which additionally knows how it can be changed interactively by the user
        /// in a property grid. If the given object has another type, an InvalidCastException is thrown.
        /// </summary>
        /// <param name="TheValue">An object, usually taken from the settings</param>
        /// <returns>The bool value of the object</returns>
        public static bool GetBoolValue(object TheValue)
        {
            if (TheValue.GetType() == typeof(bool)) return (bool)TheValue;
            if (TheValue.GetType() == typeof(BooleanProperty)) return (bool)(BooleanProperty)TheValue;
            throw new InvalidCastException("Settings.GetBoolValue: type of parameter is invalid");
        }
        /// <summary>
        /// Converts an object taken from the settings into an int. An int, an <see cref="IntegerProperty"/> and a
        /// <see cref="MultipleChoiceSetting"/> (the index of the current selection) are accepted; any other object is cast to
        /// int, which throws an <see cref="InvalidCastException"/> when that is not possible.
        /// </summary>
        /// <param name="TheValue">An object, usually taken from the settings</param>
        /// <returns>The int value of the object</returns>
        public static int GetIntValue(object TheValue)
        {
            if (TheValue.GetType() == typeof(int)) return (int)TheValue;
            if (TheValue.GetType() == typeof(IntegerProperty)) return (int)(IntegerProperty)TheValue;
            if (TheValue.GetType() == typeof(MultipleChoiceSetting)) return (TheValue as MultipleChoiceSetting).CurrentSelection;
            else return (int)TheValue; // auf die Gefahr hin, dass der cast nicht geht
        }
        /// <summary>
        /// Converts an object taken from the settings into a double. A double and a <see cref="DoubleProperty"/> are
        /// accepted; any other object is cast to double, which throws an <see cref="InvalidCastException"/> when that is
        /// not possible.
        /// </summary>
        /// <param name="theValue">An object, usually taken from the settings</param>
        /// <returns>The double value of the object</returns>
        public static double GetDoubleValue(object theValue)
        {
            if (theValue is double value) 
                return value;
            if (theValue is DoubleProperty property) 
                return property.GetDouble();
            return (double)theValue;
        }
        /// <summary>
        /// Returns the sub settings (the group) with the given name, e.g. "Snap" or "Printing" for groups of the global
        /// settings. Dotted names address nested groups.
        /// </summary>
        /// <param name="Name">The name of the group</param>
        /// <returns>The sub settings, or null if there is no such setting or it is not a Settings object</returns>
        public Settings GetSubSetting(string Name)
        {
            object o = GetValue(Name);
            if (o is Settings settings) return settings;
            return null;
        }
        /// <summary>
        /// Whether the settings have been changed since they were loaded or saved. All modifying methods and the changes
        /// made in the control center set it; writing the settings resets it. The global settings are saved when the frame
        /// is disposed, regardless of this flag.
        /// </summary>
        public bool Modified
        {
            get
            {
                return modified;
            }
            set
            {
                modified = value;
                bool b = (this == GlobalSettings);
            }
        }
        private IPropertyEntry[] ShowProperties; // die Anzeige wird hier lokal gehalten, um die TabIndizes setzen zu können
        /// <summary>
        /// Discards the cached property entries of this settings object and refreshes its display in the control center, if
        /// it is shown there. Call it after adding or removing settings while the settings are displayed.
        /// </summary>
        public void RefreshSubentries()
        {
            ShowProperties = null;
            if (propertyPage != null)
                propertyPage.Refresh(this);


        }
        #region IPropertyEntry overrides

        /// <inheritdoc/>
        public override PropertyEntryType Flags
        {
            get
            {
                PropertyEntryType flags = PropertyEntryType.Selectable;
                flags |= PropertyEntryType.GroupTitle;
                if (SubItems.Length > 0) flags |= PropertyEntryType.HasSubEntries;
                return flags;
            }
        }
        /// <inheritdoc/>
        public override IPropertyEntry[] SubItems
        {
            get
            {
                if (ShowProperties == null)
                {
                    ArrayList al = new ArrayList();
                    foreach (Pair p in SortedEntriesSnapshot())
                    {
                        if (p.Value is IPropertyEntry value)
                        {
                            // the language is not offered to the user if the application determines it
                            if (p.Name == "Language" && this == globalSettings && !StringTable.LanguageFromGlobalSettings) continue;
                            if (value is Settings settings)
                            {
                                if (settings.resourceIdInternal == null) continue;
                                if (settings.resourceIdInternal.Length == 0) continue;
                            }
                            al.Add(value);
                        }
                    }
                    ShowProperties = (IPropertyEntry[])al.ToArray(typeof(IPropertyEntry));
                }
                return ShowProperties;
            }
        }
        /// <inheritdoc/>
        public override void Added(IPropertyPage propertyPage)
        {
            if (ShowProperties != null)
            {
                for (int i = 0; i < ShowProperties.Length; i++)
                {
                    if (ShowProperties[i] is ISettingChanged)
                    {
                        (ShowProperties[i] as ISettingChanged).SettingChangedEvent -= new SettingChangedDelegate(OnSettingChanged);
                        (ShowProperties[i] as ISettingChanged).SettingChangedEvent += new SettingChangedDelegate(OnSettingChanged);
                    }
                }
            }
            base.Added(propertyPage);
        }
        /// <inheritdoc/>
        public override void Removed(IPropertyPage propertyPage)
        {
            if (ShowProperties != null)
            {
                for (int i = 0; i < ShowProperties.Length; i++)
                {
                    if (ShowProperties[i] is ISettingChanged)
                    {
                        (ShowProperties[i] as ISettingChanged).SettingChangedEvent -= new SettingChangedDelegate(OnSettingChanged);
                    }
                }
            }
            base.Removed(propertyPage);

        }
        /// <summary>
        /// Releases the global settings: if this object is the <see cref="GlobalSettings"/>, it unsubscribes from the events of
        /// its values and sets <see cref="GlobalSettings"/> to null, so that they are reloaded from the file on the next
        /// access. For other settings objects it does nothing. The frame calls it when it is disposed, after saving the
        /// settings.
        /// </summary>
        public void Dispose()
        {
            if (GlobalSettings == this)
            {
                // remove all event-references to this GlobalSettings
                string[] allKeys = GlobalSettings.GetAllKeys();
                for (int i = 0; i < allKeys.Length; i++)
                {
                    object s = GlobalSettings.GetValue(allKeys[i]);
                    if (s is ISettingChanged sc) sc.SettingChangedEvent -= OnSettingChanged;
                    if (s is INotifyModification nm) nm.DidModifyEvent -= OnDidModify;
                }
                // StringTable.RemoveSettingsChanged();
                GlobalSettings = null;
            }
        }
        #endregion
        #region ISerializable Members
        /// <summary>
        /// Constructor required by deserialization
        /// </summary>
        /// <param name="info">SerializationInfo</param>
        /// <param name="context">StreamingContext</param>
        protected Settings(SerializationInfo info, StreamingContext context)
        {
            try
            {
                sortedEntries = (ArrayList)info.GetValue("SortedEntries", typeof(ArrayList));
            }
            catch (SerializationException)
            {	// früher wurden die unsortierten entries abgespeichert
                entries = (Hashtable)info.GetValue("Entries", typeof(Hashtable));
            }
            try
            {
                resourceIdInternal = (string)info.GetValue("ResourceId", typeof(string));
            }
            catch (SerializationException)
            {	// resourceId sollte hier unverändert sein
                resourceIdInternal = "";
            }
            try
            {
                myName = (string)info.GetValue("Name", typeof(string));
            }
            catch (SerializationException)
            {
            }
            deserialized = false;
        }
        /// <summary>
        /// Writes the data of this object for the legacy binary serialization (<see cref="System.Runtime.Serialization.ISerializable"/>).
        /// Files are written in the JSON format (<see cref="IJsonSerialize"/>) now; the binary format is still read.
        /// </summary>
        /// <param name="info">receives the data</param>
        /// <param name="context">the destination of the serialization</param>
        public void GetObjectData(SerializationInfo info, StreamingContext context)
        {
            ArrayList copy;
            lock (entriesSync) copy = new ArrayList(sortedEntries); // the serializer enumerates it later
            info.AddValue("SortedEntries", copy, copy.GetType());
            info.AddValue("ResourceId", resourceIdInternal, typeof(string));
            info.AddValue("Name", myName, typeof(string));
            modified = false;
        }
        /// <summary>
        /// Implements <see cref="IJsonSerialize.GetObjectData(IJsonWriteData)"/>: writes the settings as name/value pairs in
        /// display order (sub settings recursively), the resource id and the name of this settings object. Resets
        /// <see cref="Modified"/>.
        /// </summary>
        /// <param name="data">Receives the data</param>
        public virtual void GetObjectData(IJsonWriteData data)
        {
            ArrayList copy;
            lock (entriesSync) copy = new ArrayList(sortedEntries); // the serializer enumerates it later
            data.AddProperty("SortedEntries", copy);
            data.AddProperty("ResourceId", resourceIdInternal);
            data.AddProperty("Name", myName);
            modified = false;
        }

        /// <summary>
        /// Implements <see cref="IJsonSerialize.SetObjectData(IJsonReadData)"/>: reads the data written by
        /// <see cref="GetObjectData(IJsonWriteData)"/> and registers for <see cref="SerializationDone(JsonSerialize)"/>,
        /// where the lookup table and the event subscriptions are built.
        /// </summary>
        /// <param name="data">The data to read from</param>
        public virtual void SetObjectData(IJsonReadData data)
        {
            sortedEntries = data.GetProperty<ArrayList>("SortedEntries");
            resourceIdInternal = data.GetProperty<string>("ResourceId");
            myName = data.GetProperty<string>("Name");
            data.RegisterForSerializationDoneCallback(this);
        }
        /// <summary>
        /// Implements <see cref="IJsonSerializeDone.SerializationDone(JsonSerialize)"/>: called when all objects of the file
        /// have been read; completes the deserialization (<see cref="OnDeserialization()"/>).
        /// </summary>
        /// <param name="jsonSerialize">The serializer</param>
        public virtual void SerializationDone(JsonSerialize jsonSerialize)
        {
            OnDeserialization();
        }

        #endregion
        #region IDeserializationCallback Members
        /// <summary>
        /// Completes the deserialization (binary or JSON): builds the lookup table of the settings from the stored ordered
        /// list (or, for very old files, the list from the table), subscribes to the change events of the values, makes this
        /// object the owner of the attribute lists it contains and resets <see cref="Modified"/>. Does nothing when called
        /// a second time.
        /// </summary>
        protected void OnDeserialization()
        {
            if (deserialized) return;
            if (entries == null || entries.Count == 0)
            {
                entries = new Hashtable();
                foreach (Pair p in sortedEntries)
                {
                    entries[p.Name] = p.Value;
                }
            }
            else
            {	// früher wurden die unsortierten entries abgespeichert
                sortedEntries = new ArrayList();
                foreach (DictionaryEntry de in entries)
                {
                    sortedEntries.Add(new Pair(de.Key as string, de.Value));
                }
            }
            foreach (Pair p in sortedEntries)
            {
                ISettingChanged sc = p.Value as ISettingChanged;
                if (sc != null) sc.SettingChangedEvent += new SettingChangedDelegate(OnSettingChanged);

                INotifyModification nm = p.Value as INotifyModification;
                if (nm != null) nm.DidModifyEvent += new DidModifyDelegate(OnDidModify);

                IAttributeList al = p.Value as IAttributeList;
                if (al != null)
                {
                    al.Owner = this;
                }
            }
            modified = false;
            deserialized = true;
        }
        void IDeserializationCallback.OnDeserialization(object sender)
        {
            OnDeserialization();
        }
        #endregion

        private void OnApplicationExit(object sender, EventArgs e)
        {	// nur GlobalSettings meldet sich dort an, deshalb hier problemlos:
            // das kommt nicht mehr dran, wird jetzt von SingleDocumentFrame.Dispose ausgelöst
            // if (this == GlobalSettings) das greift nicht, warum?
            {
                if (modified)
                {
                    //				if (MessageBox.Show(StringTable.GetString("GlobalSettings.SaveModified"),Application.ProductName,MessageBoxButtons.YesNo, MessageBoxIcon.Question)==DialogResult.Yes)
                    //				{
                    SaveGlobalSettings();
                    modified = false;
                    //				}
                }
            }
        }

        private void OnSettingChanged(string Name, object NewValue)
        {
            if (SettingChangedEvent != null)
            {
                if (myName != null) SettingChangedEvent(myName + "." + Name, NewValue);
                else SettingChangedEvent(Name, NewValue);
            }
            if (myName == null && Name == "Solid.OctTreeAlsoCheckInside" && NewValue is bool value)
            {
                Solid.octTreeAlsoCheckInside = value;
            }
            modified = true;
        }

        #region ISettingChanged Members

        /// <summary>
        /// Raised when a setting has been added, removed or changed, by the methods of this class or interactively in the
        /// control center. The handler receives the name of the setting, qualified with the names of the sub settings
        /// ("mainkey.subkey"), and the new value (null when the setting was removed). CADability itself listens to this
        /// event of the <see cref="GlobalSettings"/>, e.g. the frame and the views.
        /// </summary>
        public event CADability.SettingChangedDelegate SettingChangedEvent;

        #endregion

        #region IAttributeListContainer Members
        IAttributeList IAttributeListContainer.GetList(string keyName)
        {
            return GetValue(keyName) as IAttributeList;
        }
        int IAttributeListContainer.ListCount
        {
            get
            {
                return AttributeLists().Length;
            }
        }
        IAttributeList IAttributeListContainer.List(int keyIndex)
        {
            KeyValuePair<string, IAttributeList>[] lists = AttributeLists();
            return keyIndex >= 0 && keyIndex < lists.Length ? lists[keyIndex].Value : null;
        }
        string IAttributeListContainer.ListKeyName(int keyIndex)
        {
            KeyValuePair<string, IAttributeList>[] lists = AttributeLists();
            return keyIndex >= 0 && keyIndex < lists.Length ? lists[keyIndex].Key : null;
        }
        /// <summary>
        /// Returns the attribute lists of these settings with their keys, in the order of <see cref="IAttributeListContainer.List(int)"/>.
        /// The lists are taken in one step: a caller that goes through them with <see cref="IAttributeListContainer.ListCount"/>,
        /// <see cref="IAttributeListContainer.List(int)"/> and <see cref="IAttributeListContainer.ListKeyName(int)"/> while
        /// another thread adds a setting can get a list and the key of another one, because adding may reorder the table.
        /// </summary>
        internal KeyValuePair<string, IAttributeList>[] AttributeLists()
        {
            List<KeyValuePair<string, IAttributeList>> res = new List<KeyValuePair<string, IAttributeList>>();
            lock (entriesSync)
            {
                foreach (DictionaryEntry list in entries)
                {
                    if (list.Value is IAttributeList value) res.Add(new KeyValuePair<string, IAttributeList>(list.Key as string, value));
                }
            }
            return res.ToArray();
        }
        void IAttributeListContainer.Add(string KeyName, IAttributeList ToAdd)
        {
            if (ToAdd == null)
            {
                if (entries.ContainsKey(KeyName))
                    throw new AttributeException("KeyName already exists in Settings", AttributeException.AttributeExceptionType.InvalidArg);
                return;
            }
            lock (entriesSync)
            {
                if (entries.ContainsKey(KeyName))
                    throw new AttributeException("KeyName already exists in Settings", AttributeException.AttributeExceptionType.InvalidArg);
                entries.Add(KeyName, ToAdd);
                sortedEntries.Add(new Pair(KeyName, ToAdd));
            }
            ToAdd.Owner = this;
            if (propertyPage != null)
            {
                ShowProperties = null;
                propertyPage.Refresh(this);
            }
        }
        void IAttributeListContainer.Remove(string KeyName)
        {
            lock (entriesSync) RemoveEntry(KeyName);
        }
        /// <summary>
        /// The colours (<see cref="CADability.Attribute.ColorList"/>) stored in these settings under the key "ColorList", or null if
        /// there is none. The global settings contain the default attribute lists, which a new <see cref="Project"/> clones
        /// as its initial lists.
        /// </summary>
        public ColorList ColorList
        {
            get
            {
                return GetValue("ColorList") as ColorList;
            }
        }
        /// <summary>
        /// The layers (<see cref="CADability.Attribute.LayerList"/>) stored in these settings under the key "LayerList", or null if
        /// there is none. The global settings contain the default attribute lists, which a new <see cref="Project"/> clones
        /// as its initial lists.
        /// </summary>
        public LayerList LayerList
        {
            get
            {
                return GetValue("LayerList") as LayerList;
            }
        }
        /// <summary>
        /// The hatch styles (<see cref="CADability.Attribute.HatchStyleList"/>) stored in these settings under the key "HatchStyleList", or null if
        /// there is none. The global settings contain the default attribute lists, which a new <see cref="Project"/> clones
        /// as its initial lists.
        /// </summary>
        public HatchStyleList HatchStyleList
        {
            get
            {
                return GetValue("HatchStyleList") as HatchStyleList;
            }
        }
        /// <summary>
        /// The dimension styles (<see cref="CADability.Attribute.DimensionStyleList"/>) stored in these settings under the key "DimensionStyleList", or null if
        /// there is none. The global settings contain the default attribute lists, which a new <see cref="Project"/> clones
        /// as its initial lists.
        /// </summary>
        public DimensionStyleList DimensionStyleList
        {
            get
            {
                return GetValue("DimensionStyleList") as DimensionStyleList;
            }
        }
        /// <summary>
        /// The line widths (<see cref="CADability.Attribute.LineWidthList"/>) stored in these settings under the key "LineWidthList", or null if
        /// there is none. The global settings contain the default attribute lists, which a new <see cref="Project"/> clones
        /// as its initial lists.
        /// </summary>
        public LineWidthList LineWidthList
        {
            get
            {
                return GetValue("LineWidthList") as LineWidthList;
            }
        }
        /// <summary>
        /// The line patterns (<see cref="CADability.Attribute.LinePatternList"/>) stored in these settings under the key "LinePatternList", or null if
        /// there is none. The global settings contain the default attribute lists, which a new <see cref="Project"/> clones
        /// as its initial lists.
        /// </summary>
        public LinePatternList LinePatternList
        {
            get
            {
                return GetValue("LinePatternList") as LinePatternList;
            }
        }
        /// <summary>
        /// The styles (<see cref="CADability.Attribute.StyleList"/>) stored in these settings under the key "StyleList", or null if
        /// there is none. The global settings contain the default attribute lists, which a new <see cref="Project"/> clones
        /// as its initial lists.
        /// </summary>
        public StyleList StyleList
        {
            get
            {
                return GetValue("StyleList") as StyleList;
            }
        }
        void IAttributeListContainer.AttributeChanged(IAttributeList list, INamedAttribute attribute, ReversibleChange change)
        {
            modified = true;
        }
        bool IAttributeListContainer.RemovingItem(IAttributeList list, INamedAttribute attribute, string resourceId)
        {
            if (list.Count < 2)
            {
                FrameImpl.MainFrame.UIService.ShowMessageBox(StringTable.GetString(resourceId + ".DontRemoveLastItem"), StringTable.GetString(resourceId + ".Label"), MessageBoxButtons.OK);
                return false; // nicht entfernen
            }
            return true;
        }
        void IAttributeListContainer.UpdateList(IAttributeList list) { }
        #endregion

        private void OnDidModify(object sender, EventArgs args)
        {
            modified = true;
        }

    }
}
