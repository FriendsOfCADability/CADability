using CADability.GeoObject;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using System.Threading.Tasks;

namespace CADability
{
    /// <summary>
    /// Attribute for classes and structs serialized by <see cref="JsonSerialize"/>: <see cref="version"/> is the format version of
    /// the type, which is available as <see cref="IJsonReadData.Version"/> when the object is read, so that
    /// <see cref="IJsonSerialize.SetObjectData"/> can handle data written by older versions; <see cref="serializeAsStruct"/> makes the
    /// object be written inline as a sequence of values (the type then needs a constructor taking an <see cref="IJsonReadStruct"/>)
    /// instead of as a referenced object.
    /// </summary>
    [System.AttributeUsage(System.AttributeTargets.Class | System.AttributeTargets.Struct)]
    public class JsonVersion : System.Attribute
    {
        public bool serializeAsStruct = false;
        public int version = 0;

        public JsonVersion()
        {
        }
        public JsonVersion(int version)
        {
            this.version = version;
            this.serializeAsStruct = false;
        }
        public JsonVersion(int version, bool serializeAsStruct)
        {
            this.version = version;
            this.serializeAsStruct = serializeAsStruct;
        }
    }
    /// <summary>
    /// Marks a class which implements both <see cref="IJsonSerialize"/> and <see cref="ISerializable"/> and is written with
    /// <see cref="ISerializable.GetObjectData"/>, as typed values with type version -1, although it can read itself with
    /// <see cref="IJsonSerialize.SetObjectData"/>.
    /// <para>
    /// Files stay exchangeable between the versions of 1.x in both directions. A reader decides by the class it knows whether
    /// it reads an object with <see cref="IJsonSerialize"/> or with <see cref="ISerializable"/>, and the latter needs the typed
    /// values. The classes which were <see cref="ISerializable"/> only in version 1.9.2 and have learned
    /// <see cref="IJsonSerialize"/> since then, to read the files of ShapeIt, carry this attribute, so that 1.9.2 still reads
    /// what this version writes. <see cref="IJsonSerialize.SetObjectData"/> is then only needed for the files of ShapeIt: an
    /// object written with <see cref="ISerializable"/> (type version -1) is read with its constructor for
    /// <see cref="ISerializable"/>, whichever version wrote it. Not inherited: a derived class decides for itself.
    /// </para>
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    internal sealed class JsonWriteAsSerializableAttribute : System.Attribute
    {
    }
    /// <summary>
    /// An object which is written in a file as another object, see <see cref="JsonSubstitute"/>.
    /// </summary>
    internal interface IJsonWriteSubstitute
    {
        /// <summary>
        /// The object which is written instead of this one, or null to write this one. It is written at the place of this
        /// object, so the references to this object refer to it, and when the file is read, they get it. So it must be an
        /// object which can stand in for this one: of a class derived from the class of this object, or of a class from
        /// which this object is made again when it is read. Used to write the format older versions read, where this one
        /// cannot express itself in it.
        /// </summary>
        object JsonSubstitute { get; }
    }
    /// <summary>
    /// Intended for types which provide their assembly name and format version by code instead of by the <see cref="JsonVersion"/>
    /// attribute. Not evaluated by <see cref="JsonSerialize"/>, currently unused.
    /// </summary>
    public interface IJsonVersion
    {
        string GetAssemblyName();
        int GetTypeVersion(Type type);
    }
    /// <summary>
    /// Implemented by all objects which can be saved to and loaded from CADability's JSON based ".cdb" files by
    /// <see cref="JsonSerialize"/>: <see cref="GetObjectData"/> writes the properties of the object to the provided
    /// <see cref="IJsonWriteData"/>, <see cref="SetObjectData"/> reads them back. The type needs a parameterless constructor (it may
    /// be non-public), which is called before <see cref="SetObjectData"/>; objects which need a second pass after all objects have
    /// been read also implement <see cref="IJsonSerializeDone"/>.
    /// </summary>
    public interface IJsonSerialize
    {
        void GetObjectData(IJsonWriteData data);
        void SetObjectData(IJsonReadData data);
    }
    /// <summary>
    /// Implement this interface if your object needs a callback after the first pass of the serialisation/deserialisation.
    /// To ensure this interface of your object is called, you must call <see cref="JsonSerialize.RegisterForSerializationDoneCallback(IJsonSerializeDone)"/>,
    /// in the implementation of <see cref="IJsonSerialize.GetObjectData(IJsonWriteData)"/> or <see cref="IJsonSerialize.SetObjectData(IJsonReadData)"/>.
    /// When the object is beeing read, the properties might be empty objects in the first pass. When <see cref="SerializationDone(JsonSerialize)"/> is called
    /// all properties had their first pass, i.e. <see cref="IJsonSerialize.SetObjectData(IJsonReadData)"/> has been called on those objects.
    /// When the object is beeing written, this mechanism provides the opportunity to modify the object in <see cref="IJsonSerialize.GetObjectData(IJsonWriteData)"/> and
    /// restore it in <see cref="SerializationDone(JsonSerialize)"/>
    /// </summary>
    public interface IJsonSerializeDone
    {
        /// <summary>
        /// Will be called, when all objects are written or read.
        /// </summary>
        /// <param name="jsonSerialize"></param>
        void SerializationDone(JsonSerialize jsonSerialize);
    }
    /// <summary>
    /// The data an object receives in <see cref="IJsonSerialize.SetObjectData"/>: typed access by name to the properties which
    /// <see cref="IJsonSerialize.GetObjectData"/> wrote. Reading a missing property throws, unless <see cref="HasProperty"/>,
    /// <see cref="TryGetProperty{T}"/> or <see cref="GetPropertyOrDefault{T}"/> is used; <see cref="Version"/> is the
    /// <see cref="JsonVersion"/> of the type with which the data was written. Referenced objects may not be completely read yet when
    /// they are returned, see <see cref="IJsonSerializeDone"/>.
    /// </summary>
    public interface IJsonReadData
    {
        bool HasProperty(string name);
        object GetProperty(string name);
        string GetStringProperty(string name);
        int GetIntProperty(string name);
        double GetDoubleProperty(string name); // and more to come
        object GetProperty(string name, Type type);
        T GetProperty<T>(string name);
        bool TryGetProperty<T>(string name, out T val) where T : class;
        T GetPropertyOrDefault<T>(string name);
        int Version { get; }
        void RegisterForSerializationDoneCallback(IJsonSerializeDone toCall);
        Dictionary<string, object>.Enumerator GetEnumerator();
    }
    /// <summary>
    /// The data passed to the constructor of a type which is serialized inline as a sequence of values (see
    /// <see cref="JsonVersion.serializeAsStruct"/>, e.g. <see cref="ModOp"/> or <see cref="CoordSys"/>): each call of
    /// <see cref="GetValue{T}"/> returns the next value in the order in which <see cref="IJsonWriteData.AddValue"/> or
    /// <see cref="IJsonWriteData.AddValues"/> wrote them.
    /// </summary>
    public interface IJsonReadStruct
    {
        T GetValue<T>() where T : struct;
    }
    /// <summary>
    /// The sink an object writes to in <see cref="IJsonSerialize.GetObjectData"/>: named properties (<see cref="AddProperty"/>) for
    /// ordinary objects, or a sequence of unnamed values (<see cref="AddValue"/>, <see cref="AddValues"/>) for types serialized inline
    /// (see <see cref="JsonVersion.serializeAsStruct"/>). Values may be primitive values, strings, arrays and lists of them and other
    /// <see cref="IJsonSerialize"/> objects.
    /// </summary>
    public interface IJsonWriteData
    {
        void AddProperty(string name, object value);
        void AddValue(object value);
        void AddValues(params object[] value);
        void AddHashTable(string v, Hashtable attributeLists);
        void RegisterForSerializationDoneCallback(IJsonSerializeDone toCall);
    }
    /// <summary>
    /// Receives the progress of <see cref="JsonSerialize.FromStream(Stream, IJsonProgress)"/> and
    /// <see cref="JsonSerialize.ToStream(Stream, object, IJsonProgress, bool)"/>. The progress runs from 0 to 100 percent in
    /// phases: each phase sets the size of its steps with <see cref="SetStepIncrement"/> and then reports the steps it has
    /// done with <see cref="DoStep"/>. Reading parses the text (15 percent, a step per character), calls
    /// OnDeserialization (5 percent) and SerializationDone (80 percent); writing does a step per <see cref="IGeoObject"/>,
    /// so the caller sets the step size before writing.
    /// </summary>
    public interface IJsonProgress
    {
        /// <summary>
        /// Starts a new phase at the current position, in which each step advances the progress by
        /// <paramref name="increment"/> percent.
        /// </summary>
        /// <param name="increment">percent per step</param>
        void SetStepIncrement(double increment);
        /// <summary>
        /// Reports that <paramref name="doneSteps"/> more steps of the current phase are done.
        /// </summary>
        /// <param name="doneSteps">number of steps done since the last call</param>
        void DoStep(int doneSteps = 1);
        /// <summary>
        /// Reading or writing is finished; a progress display can be hidden. <see cref="JsonSerialize"/> does not call it,
        /// the caller does.
        /// </summary>
        void SetCompleted();
    }
    /// <summary>
    /// CADability's own JSON serializer, which writes and reads graphs of <see cref="IJsonSerialize"/> objects (a <see cref="Project"/>
    /// with all its models, objects and attributes) to and from a stream: <see cref="ToStream(Stream, object, bool)"/> writes,
    /// <see cref="FromStream(Stream)"/> reads. Each object is written once and referenced afterwards, so shared objects and
    /// cycles are preserved; types are stored by name and resolved when reading, where the <see cref="ResolveType"/> event lets
    /// an application map renamed types.
    /// <see cref="Project.ReadFromFile(string)"/> and <see cref="Project.WriteToFile(string)"/> use it for the ".cdb" project files.
    /// </summary>
    public class JsonSerialize : IJsonWriteData
    {
        Dictionary<string, Assembly> loadedAssemblies = null;
        /// <summary>
        /// Signature of the handlers of <see cref="ResolveType"/>: asked for the <see cref="Type"/> to instantiate when a type name read
        /// from a file cannot be resolved.
        /// </summary>
        /// <param name="typeName">The full name of the type as stored in the file</param>
        /// <param name="assemblyName">The name of the assembly as stored in the file</param>
        /// <returns>The type to use, or null if this handler does not know the type</returns>
        public delegate Type ResolveTypeDelegate(string typeName, string assemblyName);
        /// <summary>
        /// If a type cannot be resolved (maybe you changed the class name) on deserialization, you can return a type here.
        /// Return null, if you don't handle this type name (but another event consumer does)
        /// </summary>
        public static event ResolveTypeDelegate ResolveType;
        /// <summary>
        /// Name of the application that uses CADability (e.g. "ShapeIt"). When set together with
        /// <see cref="ApplicationVersion"/>, every saved file gets an "Application" block next to the
        /// "CADability" block: {"CADability":{...},"Application":{"Name":"ShapeIt","Version":"0.8.9"},"Entities":...}.
        /// The "CADability" block keeps the library version, which is the file format version that
        /// deserialization code compares against (see <see cref="FileVersion"/>).
        /// </summary>
        public static string ApplicationName { get; set; }
        /// <summary>
        /// Version of the application that uses CADability, see <see cref="ApplicationName"/>.
        /// </summary>
        public static string ApplicationVersion { get; set; }
        /// <summary>
        /// Force the StreamWriter to write numbers with InvariantInfo
        /// </summary>
        class FormattingStreamWriter : StreamWriter
        {
            public FormattingStreamWriter(Stream stream)
                : base(stream)
            {
            }
            public override IFormatProvider FormatProvider
            {
                get
                {
                    return NumberFormatInfo.InvariantInfo;
                }
            }
        }

        Tokenizer tk;
        /// <summary>
        /// The property in the header of a file whose strings escape backslashes (as \\). Files without it were written
        /// before, unescaped, and are read as before: only \", \n and \r are resolved, so that e.g. \\server stays.
        /// </summary>
        private const string StringEscapingProperty = "StringEscaping";
        private bool escapedBackslashes; // the file being read escapes backslashes
        /// <summary>
        /// Read JSON files token by token
        /// </summary>
        class Tokenizer : IDisposable
        {
            public enum etoken { delimited, beginObject, endObject, beginArray, endArray, nnull, number, comma, ttrue, ffalse, colon, eof, error }
            StreamReader sr;
            string currentline;
            int actind;
            int prevactind;
            IJsonProgress progress; //To keep track of the reading of the file.
            public Tokenizer(Stream stream, IJsonProgress progress)
            {
                this.progress = progress;
                sr = new StreamReader(stream);
                currentline = sr.ReadToEnd().Trim();
                SetProgressStepIncrement(15.0 / currentline.Length);
                actind = 0;
            }

            /// <summary>
            /// True if the quote at <paramref name="quote"/> is escaped, i.e. preceded by an odd number of backslashes.
            /// </summary>
            private static bool IsEscaped(string line, int quote)
            {
                int backslashes = 0;
                for (int i = quote - 1; i >= 0 && line[i] == '\\'; --i) ++backslashes;
                return backslashes % 2 == 1;
            }
            private bool EqualsAt(string value, StringComparison cmp = StringComparison.Ordinal)
            {
                if ((uint)actind > (uint)currentline.Length) return false;
                if (currentline.Length - actind < value.Length) return false;
                return currentline.AsSpan(actind, value.Length).Equals(value.AsSpan(), cmp);
            }
            public etoken NextToken(out string line, out int start, out int length)
            {
                DoProgressStep(); //It should be at the end, but it doesn't matter so much, I loose only to feedback the last token read. I put it here because there are many return and I don't want to call it in different places or refactor all the code.
                line = null;
                start = length = 0;
                if (actind >= currentline.Length)
                {
                    return etoken.eof;
                }
                while (char.IsWhiteSpace(currentline[actind]))
                {   // skip whitespace
                    ++actind;
                    if (actind >= currentline.Length)
                    {
                        return etoken.eof;
                    }
                }
                switch (currentline[actind])
                {
                    case '"':
                        {   // return string in quotes
                            int ind = currentline.IndexOf('"', actind + 1);
                            while (ind >= 0 && ind < currentline.Length - 1 && IsEscaped(currentline, ind)) ind = currentline.IndexOf('"', ind + 1); // skip \" in a string
                            if (ind < 0) return etoken.eof; // the file ends inside the string
                            start = actind + 1;
                            length = ind - start + 1 - 1;
                            line = currentline;
                            actind = ind + 1;
                            return etoken.delimited;
                        }
                    case '.':
                    case '-':
                    case '+':
                    case '0':
                    case '1':
                    case '2':
                    case '3':
                    case '4':
                    case '5':
                    case '6':
                    case '7':
                    case '8':
                    case '9':
                    case 'I':
                        {   // return a number
                            start = actind;
                            if (EqualsAt("Infinity") || EqualsAt("+Infinity") || EqualsAt("-Infinity"))
                            {
                                actind += "Infinity".Length;
                                if (currentline[start] == '+' || currentline[start] == '-') actind += 1;
                                length = actind - start;
                                line = currentline;
                                return etoken.number;
                            }
                            ++actind;
                            while (actind < currentline.Length && (char.IsDigit(currentline[actind]) || currentline[actind] == 'E' || currentline[actind] == 'e'
                                || currentline[actind] == '+' || currentline[actind] == '-' || currentline[actind] == '.')) ++actind;
                            length = actind - start;
                            line = currentline;
                            return etoken.number;
                        }
                    case 'n':
                        if (currentline.Substring(actind, 4) == "null")
                        {
                            start = actind;
                            actind += 4;
                            length = 4;
                            line = currentline;
                            return etoken.nnull;
                        }
                        break;
                    case 't':
                        if (currentline.Substring(actind, 4) == "true")
                        {
                            start = actind;
                            actind += 4;
                            length = 4;
                            line = currentline;
                            return etoken.ttrue;
                        }
                        break;
                    case 'f':
                        if (currentline.Substring(actind, 5) == "false")
                        {
                            start = actind;
                            actind += 5;
                            length = 5;
                            line = currentline;
                            return etoken.ffalse;
                        }
                        break;
                    case '[':
                        start = actind;
                        ++actind;
                        length = 1;
                        line = currentline;
                        return etoken.beginArray;
                    case ']':
                        start = actind;
                        ++actind;
                        length = 1;
                        line = currentline;
                        return etoken.endArray;
                    case '{':
                        start = actind;
                        ++actind;
                        length = 1;
                        line = currentline;
                        return etoken.beginObject;
                    case '}':
                        start = actind;
                        ++actind;
                        length = 1;
                        line = currentline;
                        return etoken.endObject;
                    case ',':
                        start = actind;
                        ++actind;
                        length = 1;
                        line = currentline;
                        return etoken.comma;
                    case ':':
                        start = actind;
                        ++actind;
                        length = 1;
                        line = currentline;
                        return etoken.colon;
                }
                return etoken.error;
            }

            private void SetProgressStepIncrement(double increment)
            {
                if (progress != null) progress.SetStepIncrement(increment);
            }

            private void DoProgressStep()
            {
                if (progress != null)
                {
                    int diff = actind - prevactind;
                    if (diff > 0)
                    {
                        //I report each new token. Who implements IJsonProgress can decide to ingore most of them or not.
                        progress.DoStep(diff);
                        prevactind = actind;
                    }
                }
            }

            #region IDisposable Support
            private bool disposedValue = false; // To detect redundant calls

            protected virtual void Dispose(bool disposing)
            {
                if (!disposedValue)
                {
                    if (disposing)
                    {
                        if (sr != null) sr.Dispose();
                    }
                    disposedValue = true;
                }
            }

            // This code added to correctly implement the disposable pattern.
            void IDisposable.Dispose()
            {
                // Do not change this code. Put cleanup code in Dispose(bool disposing) above.
                Dispose(true);
            }
            #endregion
        }

        /// <summary>
        /// Actually a Json object: a dictionary of string->value pairs, where the value is either a string, boolean, null or List&lt;object&gt; (list of objects).
        /// Numbers are kept as strings, because it depends on their usage, whether they will be parsed as double, int, long, ulong, byte etc.
        /// </summary>
        class JsonDict : Dictionary<string, object>, IJsonReadData
        {
            private JsonSerialize root;
            public JsonDict(JsonSerialize root) : base()
            {
                this.root = root;
            }
            object IJsonReadData.GetProperty(string name)
            {
                return this[name];
            }
            bool IJsonReadData.HasProperty(string name)
            {
                return ContainsKey(name);
            }
            string IJsonReadData.GetStringProperty(string name)
            {
                return this[name] as string;
            }
            int IJsonReadData.GetIntProperty(string name)
            {
                return Convert.ToInt32(this[name]);
            }
            double IJsonReadData.GetDoubleProperty(string name)
            {
                return (double)this[name];
            }
            object IJsonReadData.GetProperty(string name, Type type)
            {
                object val = this[name];
                if (val == null) return null; // a property written with the value null, e.g. an array that was not set
                if (root.typeVersions.TryGetValue(type.FullName, out int tv) && tv == -1) return val; // maybe it was ISerialize in an old version and is now SerializeAsStruct: this would fail
                return ConvertToType(val, type, root);
            }
            bool IsList(Type t)
            {
                return t.IsGenericType &&
                       t.GetGenericTypeDefinition() == typeof(List<>);
            }
            T IJsonReadData.GetProperty<T>(string name)
            {
                if (!ContainsKey(name)) return default(T);
                if (IsList(typeof(T))) { }
                return (T)(this as IJsonReadData).GetProperty(name, typeof(T));
            }
            bool IJsonReadData.TryGetProperty<T>(string name, out T val)
            {
                if (ContainsKey(name))
                {
                    val = (this as IJsonReadData).GetProperty(name, typeof(T)) as T;
                    return true;
                }
                val = default(T);
                return false;
            }
            T IJsonReadData.GetPropertyOrDefault<T>(string name)
            {
                if (ContainsKey(name))
                {
                    object o = (this as IJsonReadData).GetProperty(name, typeof(T));
                    if (o != null && o is T) return (T)o;
                }
                return default(T);
            }
            void IJsonReadData.RegisterForSerializationDoneCallback(IJsonSerializeDone toCall)
            {
                root.RegisterForSerializationDoneCallback(toCall);
            }
            Dictionary<string, object>.Enumerator IJsonReadData.GetEnumerator()
            {
                return this.GetEnumerator();
            }

            public int Version { get; set; }

            int IJsonReadData.Version => Version;

        }

        /// <summary>
        /// Calls every GetObjectData implementation of <see cref="IJsonSerialize"/> declared along the type chain of <paramref name="val"/>
        /// (for types that implement the interface explicitly on several levels). Not used by CADability itself: its classes
        /// override the virtual methods and call the base implementation, so calling every level would call the overrides
        /// several times.
        /// </summary>
        public void CallGetObjectDataAllLevels(object val)
        {
            if (val is null) return;

            var iface = typeof(IJsonSerialize);
            var runtimeType = val.GetType();

            // walk the inheritance chain from the derived type to the base type (the order does not matter)
            foreach (var t in EnumerateTypeChain(runtimeType))
            {
                if (!iface.IsAssignableFrom(t))
                    continue; // this level does not implement the interface (or not visibly)

                // get the interface map of *this* type: the only reliable way to find an explicit implementation
                InterfaceMapping map;
                try
                {
                    map = t.GetInterfaceMap(iface);
                }
                catch (ArgumentException)
                {
                    // t is assignable, but GetInterfaceMap may still fail in rare cases
                    continue;
                }

                // only the implementations declared *on this level* (not inherited ones)
                for (int i = 0; i < map.TargetMethods.Length; i++)
                {
                    MethodInfo target = map.TargetMethods[i];

                    // only the methods of this level
                    if (target.DeclaringType != t)
                        continue;

                    // only the GetObjectData method of the interface (map.InterfaceMethods[i] is the interface method)
                    if (map.InterfaceMethods[i].Name != nameof(IJsonSerialize.GetObjectData))
                        continue;

                    // target is either public (implicit) or private (explicit), Invoke works for both
                    target.Invoke(val, new object[] { this as IJsonWriteData });
                }
            }
        }

        /// <summary>
        /// Calls every SetObjectData implementation of <see cref="IJsonSerialize"/> declared along the type chain of <paramref name="val"/>
        /// (for types that implement the interface explicitly on several levels). Not used by CADability itself: its classes
        /// override the virtual methods and call the base implementation, so calling every level would call the overrides
        /// several times.
        /// </summary>
        public void CallSetObjectDataAllLevels(object val, IJsonReadData data)
        {
            if (val is null) return;

            var iface = typeof(IJsonSerialize);
            var runtimeType = val.GetType();

            foreach (var t in EnumerateTypeChain(runtimeType))
            {
                if (!iface.IsAssignableFrom(t))
                    continue;

                InterfaceMapping map;
                try
                {
                    map = t.GetInterfaceMap(iface);
                }
                catch (ArgumentException)
                {
                    continue;
                }

                for (int i = 0; i < map.TargetMethods.Length; i++)
                {
                    MethodInfo target = map.TargetMethods[i];

                    if (target.DeclaringType != t)
                        continue;

                    if (map.InterfaceMethods[i].Name != nameof(IJsonSerialize.SetObjectData))
                        continue;

                    target.Invoke(val, new object[] { data });
                }
            }
        }

        private IEnumerable<Type> EnumerateTypeChain(Type start)
        {
            for (Type? t = start; t != null && t != typeof(object); t = t.BaseType)
                yield return t;
        }

        /// <summary>
        /// Converts a value as it comes from the json parser into an instance of <paramref name="type"/>.
        /// The parser yields doubles for numbers, strings, bools, already created objects for references and
        /// List&lt;object&gt; for every json array. Arrays and lists are converted element by element, so nested
        /// collections like List&lt;List&lt;Solid&gt;&gt; or GeoPoint[][] are restored with their element types.
        /// If <paramref name="type"/> is null or object, or no conversion applies, the value is returned unchanged.
        /// </summary>
        internal static object ConvertToType(object val, Type type, JsonSerialize root = null)
        {
            if (val == null || type == null || type == typeof(object)) return val;
            if (type.IsInstanceOfType(val)) return val;
            Type underlying = Nullable.GetUnderlyingType(type);
            if (underlying != null) return ConvertToType(val, underlying, root);
            if (val is List<object> lo)
            {
                if (SerializeAsStruct(type))
                {
                    ConstructorInfo cie = type.GetConstructor(BindingFlags.CreateInstance | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, Type.DefaultBinder, new Type[] { typeof(IJsonReadStruct) }, null);
                    return cie.Invoke(new object[] { new JsonArray(lo, root) });
                }
                if (type.IsArray) return ConvertToArray(lo, type, root);
                Type eltp = CollectionElementType(type);
                IList res = CreateList(type, eltp);
                if (res == null) return val;
                foreach (object item in lo)
                {
                    object converted = ConvertToType(item, eltp, root);
                    // elements of unknown types (JsonProxyType) cannot be added to a typed list and are skipped
                    if (converted == null || eltp == null || eltp.IsInstanceOfType(converted)) res.Add(converted);
                }
                return res;
            }
            if (type.IsEnum)
            {
                if (val is string) return Parse(val, type);
                return Enum.ToObject(type, Convert.ChangeType(val, Enum.GetUnderlyingType(type), CultureInfo.InvariantCulture));
            }
            if (type.IsPrimitive && val is string) return Parse(val, type);
            if ((type.IsPrimitive || type == typeof(decimal) || type == typeof(string)) && val is IConvertible) return Convert.ChangeType(val, type, CultureInfo.InvariantCulture);
            return val;
        }
        private static Array ConvertToArray(List<object> lo, Type type, JsonSerialize root)
        {
            Type eltp = type.GetElementType();
            int rank = type.GetArrayRank();
            if (rank == 1)
            {
                Array res = Array.CreateInstance(eltp, lo.Count);
                for (int i = 0; i < lo.Count; i++)
                {
                    object converted = ConvertToType(lo[i], eltp, root);
                    if (converted == null || eltp.IsInstanceOfType(converted)) res.SetValue(converted, i);
                }
                return res;
            }
            if (rank == 2)
            {
                int columns = lo.Count > 0 && lo[0] is List<object> first ? first.Count : 0;
                Array res = Array.CreateInstance(eltp, lo.Count, columns);
                for (int i = 0; i < lo.Count; i++)
                {
                    if (!(lo[i] is List<object> row)) continue;
                    for (int j = 0; j < Math.Min(row.Count, columns); j++)
                    {
                        object converted = ConvertToType(row[j], eltp, root);
                        if (converted == null || eltp.IsInstanceOfType(converted)) res.SetValue(converted, i, j);
                    }
                }
                return res;
            }
            throw new ApplicationException("more than two dimensions for array deserialisation is not supported");
        }
        /// <summary>
        /// The element type of a generic collection type (List&lt;T&gt;, IList&lt;T&gt;, IEnumerable&lt;T&gt; ...), null if there is none.
        /// </summary>
        private static Type CollectionElementType(Type type)
        {
            IEnumerable<Type> candidates = type.IsInterface ? new[] { type }.Concat(type.GetInterfaces()) : type.GetInterfaces();
            foreach (Type t in candidates)
            {
                if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(IEnumerable<>)) return t.GetGenericArguments()[0];
            }
            return null;
        }
        /// <summary>
        /// Creates an empty list which is an instance of <paramref name="type"/>: either via its parameterless constructor
        /// or, for an interface like IList&lt;T&gt;, as a List&lt;T&gt;. Returns null if <paramref name="type"/> is no list type.
        /// </summary>
        private static IList CreateList(Type type, Type eltp)
        {
            if (type.IsInterface)
            {
                Type list = typeof(List<>).MakeGenericType(eltp ?? typeof(object));
                return type.IsAssignableFrom(list) ? (IList)Activator.CreateInstance(list) : null;
            }
            if (!typeof(IList).IsAssignableFrom(type)) return null;
            ConstructorInfo cie = type.GetConstructor(BindingFlags.CreateInstance | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, Type.DefaultBinder, Type.EmptyTypes, null);
            return cie?.Invoke(new object[0]) as IList;
        }
        /// <summary>
        /// Resolves a type name as written by <see cref="Type.FullName"/> or <see cref="Type.ToString"/>. Assembly versions
        /// in the name (e.g. of generic arguments) are ignored: the assemblies are matched by their simple name against the
        /// loaded assemblies, so files written by another CADability or .NET version can still be read. Returns null if the
        /// type cannot be found (e.g. it is defined in an assembly that is not loaded).
        /// </summary>
        internal static Type ResolveTypeName(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            name = RenamedTypes.Resolve(name);
            Type res = Type.GetType(name, false);
            if (res != null) return res;
            Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
            Type FindInLoaded(string typeName, bool ignoreCase) => loaded.Select(a => a.GetType(typeName, false, ignoreCase)).FirstOrDefault(t => t != null);
            try
            {
                res = Type.GetType(name,
                    an => loaded.FirstOrDefault(a => a.GetName().Name == an.Name),
                    (assembly, typeName, ignoreCase) => assembly != null ? assembly.GetType(typeName, false, ignoreCase) : FindInLoaded(typeName, ignoreCase),
                    false);
            }
            catch (Exception e) when (e is ArgumentException || e is TypeLoadException || e is IOException || e is BadImageFormatException)
            {
                res = null;
            }
            return res ?? FindInLoaded(name, false);
        }
        /// <summary>
        /// Replaces references ("#n", read as ulong) in a json array and all its nested arrays by the created objects.
        /// </summary>
        private void ResolveReferences(List<object> lo, List<object> entities, HashSet<ulong> underConstruction)
        {
            for (int i = 0; i < lo.Count; i++)
            {
                if (lo[i] is ulong) lo[i] = CreateEntity(entities, (ulong)lo[i], underConstruction);
                else if (lo[i] is List<object> sub) ResolveReferences(sub, entities, underConstruction);
            }
        }

        private void RegisterForSerializationDoneCallback(IJsonSerializeDone toCall)
        {
            SerializationDoneCallback.Add(toCall);
        }

        internal class JsonArray : IJsonReadStruct
        {
            private JsonSerialize root;
            List<object> list;
            int currentIndex;
            public JsonArray(List<object> list, JsonSerialize root)
            {
                this.list = list;
                currentIndex = 0;
                this.root = root;
            }
            T IJsonReadStruct.GetValue<T>()
            {
                if (SerializeAsStruct(typeof(T)) && list[currentIndex] is List<object>)
                {
                    ConstructorInfo ci = typeof(T).GetConstructor(BindingFlags.CreateInstance | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, Type.DefaultBinder, new Type[] { typeof(IJsonReadStruct) }, null);
                    return (T)ci.Invoke(new object[] { new JsonArray(list[currentIndex++] as List<object>, root) });
                }
                else return (T)Parse(list[currentIndex++], typeof(T));
            }

        }

        IJsonProgress progress; //To keep track of the reading/writing progress.
        // for serialization:
        Queue<object> queue;
        int objectCount;
        FormattingStreamWriter outStream;
        Dictionary<Type, int> serializedTypes;
        // objects of a type that was unknown when the file was read are all JsonProxyType objects: their type index is kept per original type name
        Dictionary<string, int> serializedProxyTypes;
        Stack<bool> firstEntry;
        Dictionary<object, int> objectToIndex;
        // for deserialization:
        delegate object EntityCreationDelegate(JsonDict data, List<object> entities, ulong index, HashSet<ulong> underConstruction); // maybe more parameters
        HashSet<IJsonSerializeDone> SerializationDoneCallback = new HashSet<IJsonSerializeDone>();
        List<EntityCreationDelegate> createEntity;
        Dictionary<string, int> typeVersions;
        Dictionary<int, int> typeIndexToVersion;
        Queue<Tuple<IJsonSerialize, JsonDict>> deferred;
        /// <summary>
        /// The entities of the last <see cref="FromStream(Stream, IJsonProgress)"/> that could not be created and were read
        /// as null. Each entry names the entity and its type and carries the original exception as its inner exception.
        /// </summary>
        internal List<SerializationException> ReadErrors { get; } = new List<SerializationException>();
        private bool verbose;
        private string fileVersion;
        private string fileApplicationName, fileApplicationVersion;

        public JsonSerialize()
        {
        }
        private static object Parse(object val, Type tp)
        {
            if (!tp.IsEnum && val is string s) val = double.Parse(s, NumberStyles.Any, NumberFormatInfo.InvariantInfo);
            switch (tp.Name)
            {
                case "Byte":
                    return Convert.ToByte(val);
                case "Int16":
                    return Convert.ToInt16(val);
                case "Int32":
                    return Convert.ToInt32(val);
                case "Int64":
                    return Convert.ToInt64(val);
                case "SByte":
                    return Convert.ToSByte(val);
                case "UInt16":
                    return Convert.ToUInt16(val);
                case "UInt32":
                    return Convert.ToUInt32(val);
                case "UInt64":
                    return Convert.ToUInt64(val);
                case "Double":
                    return Convert.ToDouble(val); // min and maxvalue don't work???
                case "Single":
                    return Convert.ToSingle(val);
                default:
                    if (tp.IsEnum)
                    {
                        string[] names = Enum.GetNames(tp);
                        object[] attrs = tp.GetCustomAttributes(typeof(FlagsAttribute), true);
                        if (attrs.Length > 0)
                        {
                            // a Flags attribut, the val string may be composed of multiple values
                            string[] vals = (val as string).Split(',');
                            int res = 0;
                            for (int i = 0; i < vals.Length; i++)
                            {
                                try
                                {
                                    res |= (int)Enum.Parse(tp, vals[i]);
                                }
                                catch (ArgumentException) { } // enum value probably not existant
                            }
                            return Enum.ToObject(tp, res);
                        }
                        try
                        {
                            return Enum.ToObject(tp, Enum.Parse(tp, val as string));
                        }
                        catch (ArgumentException)
                        {
                            return Enum.ToObject(tp, 0); // enum value probably not existant
                        }
                    }
                    break;
            }
            return val;
        }
        private List<object> GetArray(Tokenizer tk)
        {
            string line;
            int start, length;
            List<object> res = new List<object>();
            Tokenizer.etoken token = tk.NextToken(out line, out start, out length);
            while (token != Tokenizer.etoken.endArray)
            {
                if (token == Tokenizer.etoken.beginObject) res.Add(GetObject(tk));
                else if (token == Tokenizer.etoken.beginArray) res.Add(GetArray(tk));
                else if (token == Tokenizer.etoken.number) res.Add(ParseDouble(line.Substring(start, length)));
                else if (token == Tokenizer.etoken.nnull) res.Add(null);
                else if (token == Tokenizer.etoken.ttrue) res.Add(true);
                else if (token == Tokenizer.etoken.ffalse) res.Add(false);
                else if (token == Tokenizer.etoken.delimited) res.Add(unescape(line, start, length, false));
                else throw new ApplicationException("Syntax error in json file");
                token = tk.NextToken(out line, out start, out length);
                if (token == Tokenizer.etoken.comma) token = tk.NextToken(out line, out start, out length);
            }
            return res;
        }
        private static double ParseDouble(string toParse)
        {
            double d;
            if (!double.TryParse(toParse, NumberStyles.Any, NumberFormatInfo.InvariantInfo, out d))
            {
                if (toParse.Equals(double.MaxValue.ToString(NumberFormatInfo.InvariantInfo))) return double.MaxValue;
                else if (toParse.Equals(double.MinValue.ToString(NumberFormatInfo.InvariantInfo))) return double.MinValue;
                else return double.NaN;
            }
            return d;
        }
        private static float ParseFloat(string toParse)
        {
            float d;
            if (!float.TryParse(toParse, NumberStyles.Any, NumberFormatInfo.InvariantInfo, out d))
            {
                if (toParse.Equals(float.MaxValue)) return float.MaxValue;
                else if (toParse.Equals(float.MinValue)) return float.MinValue;
                else return float.NaN;
            }
            return d;
        }
        private object unescape(string line, int start, int length, bool propName)
        {
            string res = escapedBackslashes ? Unescape(line.Substring(start, length)) : line.Substring(start, length).Replace("\\\"", "\"").Replace("\\n", "\n").Replace("\\r", "\r");
            if (!propName)
            {
                if (res.StartsWith("##")) return res.Substring(1);
                else if (res.StartsWith("#")) return ulong.Parse(res.Substring(1)); // unsigned long is used as reference. All number values are double values
                if (res.StartsWith("$$")) return res.Substring(1);
            }
            return res;
        }
        /// <summary>
        /// Resolves the escape sequences of a string in a file that escapes backslashes ("StringEscaping" in the header):
        /// \\, \", \n and \r. Any other backslash is kept as it is.
        /// </summary>
        internal static string Unescape(string escaped)
        {
            if (escaped.IndexOf('\\') < 0) return escaped;
            StringBuilder res = new StringBuilder(escaped.Length);
            for (int i = 0; i < escaped.Length; ++i)
            {
                char c = escaped[i];
                if (c == '\\' && i + 1 < escaped.Length)
                {
                    char next = escaped[i + 1];
                    switch (next)
                    {
                        case '\\': res.Append('\\'); ++i; continue;
                        case '"': res.Append('"'); ++i; continue;
                        case 'n': res.Append('\n'); ++i; continue;
                        case 'r': res.Append('\r'); ++i; continue;
                    }
                }
                res.Append(c);
            }
            return res.ToString();
        }
        private string propName(string line, int start, int length)
        {
            return line.Substring(start, length);
        }
        private object GetValue(Tokenizer tk)
        {
            string line;
            int start, length;
            Tokenizer.etoken token = tk.NextToken(out line, out start, out length);
            if (token == Tokenizer.etoken.beginObject) return GetObject(tk);
            else if (token == Tokenizer.etoken.beginArray) return GetArray(tk);
            else if (token == Tokenizer.etoken.number) return double.Parse(line.Substring(start, length), NumberStyles.Any, NumberFormatInfo.InvariantInfo); // only here we know, it is some kind of a number, double may be converted later
            else if (token == Tokenizer.etoken.nnull) return null;
            else if (token == Tokenizer.etoken.ttrue) return true;
            else if (token == Tokenizer.etoken.ffalse) return false;
            else if (token == Tokenizer.etoken.delimited) return unescape(line, start, length, false); // unescape!
            else throw new ApplicationException("Syntax error in json file");
        }
        private JsonDict GetObject(Tokenizer tk)
        {   // tk is position after an "{".  read up to and including matching "}"
            JsonDict res = new JsonDict(this);
            string line;
            int start, length;
            string typename = null;
            string assemblyName = null;
            int typeindex = -1;
            int typeversion = -1;
            Tokenizer.etoken token = tk.NextToken(out line, out start, out length);
            while (token == Tokenizer.etoken.delimited)
            {
                string name = propName(line, start, length);
                token = tk.NextToken(out line, out start, out length);
                if (token != Tokenizer.etoken.colon) throw new ApplicationException("Syntax error in json file");
                res[name] = GetValue(tk);
                if (name == "$TypeIndex") typeindex = Convert.ToInt32(res[name]);
                // Resolved here rather than in CreateDeserializer, because typeVersions is keyed with it
                // two lines further down and FromStream looks that dictionary up by the name of the type it
                // actually created. With the old name as the key that lookup misses and OnDeserialization
                // silently stops being called for every renamed class.
                if (name == "$Type") typename = RenamedTypes.Resolve(res[name] as string);
                if (name == "$TypeVersion") typeversion = Convert.ToInt32(res[name]);
                if (name == "$Assembly") assemblyName = res[name] as string;
                // in the header: the file escapes backslashes, so they are unescaped from here on (the header comes first)
                if (name == StringEscapingProperty && res[name] is double escaping && escaping >= 1) escapedBackslashes = true;
                token = tk.NextToken(out line, out start, out length);
                if (token == Tokenizer.etoken.comma) token = tk.NextToken(out line, out start, out length);
                else if (token == Tokenizer.etoken.endObject) break;
            }
            if (typeindex >= 0 && typename != null)
            {
                typeVersions[typename] = typeversion;
                typeIndexToVersion[typeindex] = typeversion;
                CreateDeserializer(typename, assemblyName, typeindex);
            }
            if (typeversion == -1 && typeindex >= 0) res.Version = typeIndexToVersion[typeindex];
            else res.Version = typeversion;
            return res;
        }
        public object FromStream(Stream stream)
        {
            return FromStream(stream, null);
        }
        /// <summary>
        /// Reads the objects from <paramref name="stream"/> like <see cref="FromStream(Stream)"/> and reports the progress to
        /// <paramref name="progress"/>.
        /// </summary>
        /// <param name="stream">the stream to read</param>
        /// <param name="progress">receives the progress, may be null</param>
        /// <returns>the first object of the stream</returns>
        public object FromStream(Stream stream, IJsonProgress progress)
        {
            this.progress = progress;
            ReadErrors.Clear();
            escapedBackslashes = false; // files written before the escaping of backslashes
            tk = new Tokenizer(stream, progress);
            string line;
            int start, length;
            createEntity = new List<EntityCreationDelegate>();
            typeVersions = new Dictionary<string, int>();
            typeIndexToVersion = new Dictionary<int, int>();
            Tokenizer.etoken token = tk.NextToken(out line, out start, out length);
            if (token == Tokenizer.etoken.beginObject)
            {
                JsonDict allObjects = GetObject(tk);
                if (!allObjects.ContainsKey("CADability")) return null;
                JsonDict cdb = allObjects["CADability"] as JsonDict;
                if (cdb != null)
                {
                    fileVersion = cdb["Version"] as string;
                }
                if (allObjects.TryGetValue("Application", out object app) && app is JsonDict appDict)
                {
                    fileApplicationName = appDict.TryGetValue("Name", out object n) ? n as string : null;
                    fileApplicationVersion = appDict.TryGetValue("Version", out object v) ? v as string : null;
                }
                if (!allObjects.ContainsKey("Entities")) return null;
                List<object> entities = allObjects["Entities"] as List<object>;
                if (entities != null)
                {
#if DEBUG
                    for (int i = 0; i < entities.Count; i++)
                    {
                        if (entities[i] is JsonDict jd) jd["§Index"] = i;
                    }
#endif
                    CreateEntities(entities);
                    SetProgressStepIncrement(5.0 / entities.Count);
                    for (int i = 0; i < entities.Count; i++)
                    {
                        if (entities[i] != null && !(entities[i] is JsonDict) && !(entities[i] is JsonArray) && entities[i] is IDeserializationCallback && typeVersions.TryGetValue(entities[i].GetType().FullName, out int typeVersion))
                            if (typeVersion == -1) (entities[i] as IDeserializationCallback).OnDeserialization(this);
                        DoProgressStep();
                    }
                    IJsonSerializeDone item = SerializationDoneCallback.FirstOrDefault();
                    SetProgressStepIncrement(80.0 / SerializationDoneCallback.Count);
                    while (item != null)
                    {
                        SerializationDoneCallback.Remove(item);
                        item.SerializationDone(this);
                        item = SerializationDoneCallback.FirstOrDefault();
                        DoProgressStep();
                    }
                    //foreach (IJsonSerializeDone item in SerializationDoneCallback)
                    //{
                    //    item.SerializationDone();
                    //}
                    return entities[0];
                }
            }
            return null;
        }
        public void InvokeSerializationDoneCallback(object item)
        {
            if (item is IJsonSerializeDone done && SerializationDoneCallback.Contains(done))
            {
                SerializationDoneCallback.Remove(done);
                done.SerializationDone(this);
            }
        }
        public bool IsWriting
        {
            get { return outStream != null; }
        }
        public Version FileVersion { get { return new Version(fileVersion); } }
        /// <summary>
        /// Name and version of the application that wrote the file being read (the "Application" block),
        /// or null for files without that block.
        /// </summary>
        public string FileApplicationName => fileApplicationName;
        public string FileApplicationVersion => fileApplicationVersion;
        private SerializationInfo SerializationInfoFromJsonData(JsonDict data, Type tp, List<object> entities, HashSet<ulong> underConstruction)
        {
            SerializationInfo si = new SerializationInfo(tp, new FormatterConverter());
            foreach (string key in data.Keys)
            {
                if (key.StartsWith("$")) continue;
                if (data[key] is ulong)
                {   // this is a reference to an object
                    ulong index = (ulong)data[key];
                    if (entities[(int)index] is JsonDict) CreateEntity(entities, (ulong)data[key], underConstruction);
                    object created = entities[(int)index];
                    si.AddValue(key, created, created.GetType());
                }
                else if (data[key] is JsonDict && (data[key] as JsonDict).Count == 2 && (data[key] as JsonDict).ContainsKey("$Type") && (data[key] as JsonDict).ContainsKey("$Value"))
                {   // this is a typed generated from ISerialize
                    string typename = (data[key] as JsonDict)["$Type"] as string;
                    object val = (data[key] as JsonDict)["$Value"];
                    if (!typename.Contains("."))
                    {   // a primitive type
                        switch (typename)
                        {
                            case "Byte":
                                si.AddValue(key, Byte.Parse(val as string));
                                break;
                            case "Int16":
                                si.AddValue(key, Int16.Parse(val as string));
                                break;
                            case "Int32":
                                si.AddValue(key, Int32.Parse(val as string));
                                break;
                            case "Int64":
                                si.AddValue(key, Int64.Parse(val as string));
                                break;
                            case "SByte":
                                si.AddValue(key, SByte.Parse(val as string));
                                break;
                            case "UInt16":
                                si.AddValue(key, UInt16.Parse(val as string));
                                break;
                            case "UInt32":
                                si.AddValue(key, UInt32.Parse(val as string));
                                break;
                            case "UInt64":
                                si.AddValue(key, UInt64.Parse(val as string));
                                break;
                            case "Double":
                                si.AddValue(key, ParseDouble(val as string));
                                break;
                            case "Single":
                                si.AddValue(key, ParseFloat(val as string));
                                break;
                        }
                    }
                    else
                    {
                        Type tpe = Type.GetType(RenamedTypes.Resolve(typename));
                        if (tpe.IsEnum)
                        {
                            string[] names = Enum.GetNames(tpe);
                            bool isEmpty = true;
                            try
                            {
                                si.AddValue(key, Enum.Parse(tpe, val as string));
                                isEmpty = false;
                            }
                            catch { }
                            // was this before, doesn't work when Enum types have non standard numbers
                            //for (int i = 0; i < names.Length; i++)
                            //{
                            //    if (names[i] == (val as string))
                            //    {
                            //        //si.AddValue(key, Enum.ToObject(tpe, i));
                            //        isEmpty = false;
                            //        break;
                            //    }
                            //}
                            if (isEmpty) si.AddValue(key, Enum.ToObject(tpe, int.Parse(val as string)));
                        }
                        else if (tpe.IsArray)
                        {
                            // enumerableName = enumerableName.Substring(0, enumerableName.Length - 2);
                            // create an array of that type, only one-dimensional, two-dimensional and two-dimensional jagged arrays are supported, otherwise we would have to do it recursively
                            if (tpe.GetArrayRank() == 2)
                            {
                                List<object> lval = val as List<object>;
                                ConstructorInfo cie = tpe.GetConstructor(BindingFlags.CreateInstance | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, Type.DefaultBinder, new Type[] { typeof(int), typeof(int) }, null);
                                int l1 = lval.Count;
                                int l2 = 0;
                                if (lval.Count > 0) l2 = (lval[0] as List<object>).Count;
                                Array sar = cie.Invoke(new object[] { l1, l2 }) as Array;
                                for (int i = 0; i < lval.Count; i++)
                                {
                                    ConstructorInfo cielt = null;
                                    List<object> ll = lval[i] as List<object>;
                                    if (SerializeAsStruct(tpe.GetElementType()))
                                    {
                                        cielt = tpe.GetElementType().GetConstructor(BindingFlags.CreateInstance | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, Type.DefaultBinder, new Type[] { typeof(IJsonReadStruct) }, null);
                                    }
                                    for (int j = 0; j < ll.Count; j++)
                                    {
                                        if (ll[j] is ulong) sar.SetValue(CreateEntity(entities, (ulong)ll[j], underConstruction), i, j);
                                        else if (ll[j] is string && tpe.GetElementType().IsPrimitive) sar.SetValue(Parse(ll[j], tpe.GetElementType()), i, j);
                                        else if (cielt != null) sar.SetValue(cielt.Invoke(new object[] { new JsonArray(ll[j] as List<object>, this) }), i, j);
                                        else sar.SetValue(ll[j], i, j);
                                    }
                                }
                                si.AddValue(key, sar, sar.GetType());
                            }
                            else
                            {
                                ConstructorInfo cie = tpe.GetConstructor(BindingFlags.CreateInstance | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, Type.DefaultBinder, new Type[] { typeof(int) }, null);
                                Type eltp = tpe.GetElementType();
                                Array sar = cie.Invoke(new object[] { (val as List<object>).Count }) as Array;
                                if (eltp.IsArray)
                                {
                                    ConstructorInfo subci = eltp.GetConstructor(BindingFlags.CreateInstance | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, Type.DefaultBinder, new Type[] { typeof(int) }, null);
                                    ConstructorInfo cielt = null;
                                    if (SerializeAsStruct(eltp.GetElementType()))
                                    {
                                        cielt = eltp.GetElementType().GetConstructor(BindingFlags.CreateInstance | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, Type.DefaultBinder, new Type[] { typeof(IJsonReadStruct) }, null);
                                    }
                                    List<object> kve = val as List<object>;
                                    for (int i = 0; i < kve.Count; i++)
                                    {
                                        List<object> sublist = kve[i] as List<object>;
                                        Array ssar = subci.Invoke(new object[] { sublist.Count }) as Array;
                                        for (int j = 0; j < sublist.Count; j++)
                                        {
                                            if (sublist[j] is ulong) ssar.SetValue(CreateEntity(entities, (ulong)sublist[j], underConstruction), j);
                                            else if (sublist[j] is string && eltp.GetElementType().IsPrimitive) sar.SetValue(Parse(sublist[j], eltp.GetElementType()), i);
                                            else if (cielt != null) ssar.SetValue(cielt.Invoke(new object[] { new JsonArray(sublist[j] as List<object>, this) }), j);
                                            else ssar.SetValue(sublist[j], j);
                                        }
                                        sar.SetValue(ssar, i);
                                    }
                                    si.AddValue(key, sar, sar.GetType());
                                }
                                else
                                {
                                    ConstructorInfo cielt = null;
                                    if (SerializeAsStruct(eltp))
                                    {
                                        cielt = eltp.GetConstructor(BindingFlags.CreateInstance | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, Type.DefaultBinder, new Type[] { typeof(IJsonReadStruct) }, null);
                                    }
                                    List<object> kve = val as List<object>;
                                    for (int i = 0; i < kve.Count; i++)
                                    {
                                        if (kve[i] is ulong) sar.SetValue(CreateEntity(entities, (ulong)kve[i], underConstruction), i);
                                        else if (kve[i] is string && eltp.IsPrimitive) sar.SetValue(Parse(kve[i], eltp), i);
                                        else if (cielt != null) sar.SetValue(cielt.Invoke(new object[] { new JsonArray(kve[i] as List<object>, this) }), i);
                                        else sar.SetValue(Convert.ChangeType(kve[i], sar.GetType().GetElementType()), i); // das sollte kein double sein
                                    }
                                    si.AddValue(key, sar, sar.GetType());
                                }
                            }
                        }
                        else if (tpe.GetInterface("IList") != null)
                        {

                            ConstructorInfo cie = tpe.GetConstructor(BindingFlags.CreateInstance | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, Type.DefaultBinder, new Type[0], null);
                            IList ar = cie.Invoke(new object[0]) as IList;
                            List<object> kve = val as List<object>;
                            for (int i = 0; i < kve.Count; i++)
                            {
                                if (kve[i] is ulong) ar.Add(CreateEntity(entities, (ulong)kve[i], underConstruction));
                                else ar.Add(kve[i]);
                            }
                            si.AddValue(key, ar, ar.GetType());
                        }
                        else if (SerializeAsStruct(tpe))
                        {
                            ConstructorInfo cie = tpe.GetConstructor(BindingFlags.CreateInstance | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, Type.DefaultBinder, new Type[] { typeof(IJsonReadStruct) }, null);
                            IJsonSerialize str = cie.Invoke(new object[] { new JsonArray((data[key] as JsonDict)["$Value"] as List<object>, this) }) as IJsonSerialize;
                            si.AddValue(key, str);
                        }
                        else
                        {
                            throw new ApplicationException("unable to deserialize: " + tpe.FullName);
                        }
                    }
                }
                else
                {
                    if (data[key] != null) si.AddValue(key, data[key], data[key].GetType());
                    else si.AddValue(key, null);
                }
            }
            return si;
        }

        /// <summary>
        /// The values of the <see cref="JsonVersion"/> attribute of a type, or the defaults when it has none.
        /// </summary>
        private sealed class JsonVersionInfo
        {
            public readonly bool serializeAsStruct;
            public readonly int version;
            public JsonVersionInfo(bool serializeAsStruct, int version)
            {
                this.serializeAsStruct = serializeAsStruct;
                this.version = version;
            }
        }
        /// <summary>
        /// <see cref="SerializeAsStruct"/> is called for every value that is written or read, and reading the attribute by
        /// reflection each time took most of the time of <see cref="Project.WriteToJson"/>. The attribute of a type never
        /// changes, so it is read once per type. A ConditionalWeakTable is thread safe and does not keep types of collectible
        /// assemblies alive.
        /// </summary>
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Type, JsonVersionInfo> jsonVersionCache =
            new System.Runtime.CompilerServices.ConditionalWeakTable<Type, JsonVersionInfo>();
        /// <summary>
        /// For tests only: true reads the attribute by reflection on every call, as before the cache existed. Per thread, so
        /// that a test comparing both ways does not affect tests running in parallel.
        /// </summary>
        [ThreadStatic]
        internal static bool BypassAttributeCache;
        private static JsonVersionInfo ReadJsonVersion(Type type)
        {
            object[] cas = type.GetCustomAttributes(typeof(JsonVersion), true);
            if (cas != null && cas.Length > 0)
            {
                JsonVersion jv = cas[0] as JsonVersion;
                return new JsonVersionInfo(jv.serializeAsStruct, jv.version);
            }
            return new JsonVersionInfo(false, 0);
        }
        private static JsonVersionInfo GetJsonVersion(Type type)
        {
            if (type == null || BypassAttributeCache) return ReadJsonVersion(type); // null: the NullReferenceException as before
            return jsonVersionCache.GetValue(type, ReadJsonVersion);
        }
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Type, object> writesAsSerializableCache =
            new System.Runtime.CompilerServices.ConditionalWeakTable<Type, object>();
        /// <summary>Whether <paramref name="type"/> carries <see cref="JsonWriteAsSerializableAttribute"/>, cached like <see cref="GetJsonVersion"/>.</summary>
        private static bool WritesAsSerializable(Type type)
        {
            return (bool)writesAsSerializableCache.GetValue(type, t => t.IsDefined(typeof(JsonWriteAsSerializableAttribute), false));
        }
        internal static bool SerializeAsStruct(Type type)
        {
            return GetJsonVersion(type).serializeAsStruct;
        }
        /// <summary>
        /// The answers of <see cref="HasSerializableAttribute"/>, per type (the values are <see cref="hasAttribute"/> or
        /// <see cref="hasNoAttribute"/>).
        /// </summary>
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Type, object> serializableCache =
            new System.Runtime.CompilerServices.ConditionalWeakTable<Type, object>();
        private static readonly object hasAttribute = new object();
        private static readonly object hasNoAttribute = new object();
        /// <summary>
        /// Same as <c>System.Attribute.GetCustomAttribute(type, typeof(SerializableAttribute)) != null</c>, read once per type.
        /// </summary>
        internal static bool HasSerializableAttribute(Type type)
        {
            if (type == null || BypassAttributeCache) return System.Attribute.GetCustomAttribute(type, typeof(SerializableAttribute)) != null;
            return serializableCache.GetValue(type, t => System.Attribute.GetCustomAttribute(t, typeof(SerializableAttribute)) != null ? hasAttribute : hasNoAttribute) == hasAttribute;
        }
        private static int SerializeVersion(Type type)
        {
            return GetJsonVersion(type).version;
        }
        private void CreateDeserializer(string typeName, string assemblyName, int ti)
        {
            while (ti >= createEntity.Count) createEntity.Add(null);
            if (createEntity[ti] == null)
            {
                if (loadedAssemblies == null)
                {   // one time initialisation of loaded assemblies dictionary
                    Assembly[] la = AppDomain.CurrentDomain.GetAssemblies();
                    loadedAssemblies = new Dictionary<string, Assembly>();
                    for (int i = 0; i < la.Length; i++) loadedAssemblies[la[i].FullName.Split(',')[0]] = la[i];
                }

                Type tp = null;
                // a GDI+ bitmap of a picture or icon in a file of CADability 1.x: only its image file bytes are read, so that
                // the file opens without GDI+ (issue #412)
                if (LegacyImageData.IsGdiImageType(typeName)) tp = typeof(LegacyImageData);
                // the page settings in a file of CADability 1.x: their values are read into a PageSetup (issue #412)
                if (LegacyPrintingData.IsPrintingType(typeName)) tp = typeof(LegacyPrintingData);
                if (tp == null && assemblyName == null && typeName.StartsWith("System.Drawing.")) assemblyName = "System.Drawing"; // this is for old files, where System.Drawing objects where handled different
                if (tp == null && assemblyName == null) tp = Type.GetType(typeName);
                if (tp == null)
                {
                    if (loadedAssemblies.TryGetValue(assemblyName, out Assembly assembly)) tp = assembly.GetType(typeName);
                }
                if (tp == null)
                {
                    if (ResolveType != null)
                    {
                        Delegate[] ds = ResolveType.GetInvocationList();
                        foreach (Delegate d in ds)
                        {
                            tp = (d as ResolveTypeDelegate)(typeName, assemblyName);
                            if (tp != null) break;
                        }
                    }
                }
                if (tp == null)
                {
                    tp = typeof(JsonProxyType);
                }
                if (tp != null)
                {
                    if (tp.GetInterface("IJsonSerialize") != null && typeVersions[typeName] != -1) // typeVersions[typeName]==-1 means: it has been serialized via ISerializable
                    {
                        ConstructorInfo ci = tp.GetConstructor(BindingFlags.CreateInstance | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, Type.DefaultBinder, new Type[0], null);
                        createEntity[ti] = delegate (JsonDict data, List<object> entities, ulong index, HashSet<ulong> underConstruction)
                        {
                            object created = ci.Invoke(new object[0]);
                            if (created is JsonProxyType proxy) proxy.SetOriginalType(typeName, assemblyName, typeVersions[typeName]);
                            if (created is IJsonConvert cnvt)
                            {
                                // "created" is not the final object, it must be converted first
                                // so we have to construct the whole object and cannot derfer its construction
                                List<string> keys = new List<string>(data.Keys);
                                foreach (string key in keys)
                                {
                                    if (data[key] is ulong) data[key] = CreateEntity(entities, (ulong)data[key], underConstruction);
                                    else if (data[key] is List<object> lo) ResolveReferences(lo, entities, underConstruction);
                                }
                                (created as IJsonSerialize).SetObjectData(data);
                                created = cnvt.Convert(); // convert from JsonDictinary to Hashable or similar
                                entities[(int)index] = created;
                                underConstruction.Remove(index);
                                return created;
                            }
                            else
                            {
                                entities[(int)index] = created;
                                underConstruction.Remove(index); // here we allow cycles in the object graph, which is not possible when objects are deserialized with ISerializable interface
                                                                 // we defer the creation of the subentities to avoid stack overflow
                                deferred.Enqueue(new Tuple<IJsonSerialize, JsonDict>(created as IJsonSerialize, data));
                                return created;
                            }
                        };

                    }
                    else if (tp.GetInterface("ISerializable") != null)
                    {
                        ConstructorInfo ci = tp.GetConstructor(BindingFlags.CreateInstance | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, Type.DefaultBinder, new Type[] { typeof(SerializationInfo), typeof(StreamingContext) }, null);
                        createEntity[ti] = delegate (JsonDict data, List<object> entities, ulong index, HashSet<ulong> underConstruction)
                        {
                            SerializationInfo si = SerializationInfoFromJsonData(data, tp, entities, underConstruction);
                            try
                            {
                                return ci.Invoke(new object[] { si, new StreamingContext() });
                            }
                            catch (Exception e)
                            {
                                // The entity is read as null, as before, so that the rest of the file can still be read. But the cause is
                                // kept and reported, otherwise the only symptom is a NullReferenceException in the object that refers to it.
                                ReportReadError(index, tp, ci == null ? new MissingMethodException(tp.FullName, ".ctor(SerializationInfo, StreamingContext)") : e);
                                return null;
                            }
                        };
                    }
                }
            }
        }
        private void ReportReadError(ulong index, Type type, Exception error)
        {
            if (error is TargetInvocationException tie && tie.InnerException != null) error = tie.InnerException;
            SerializationException readError = new SerializationException("Entity " + index.ToString() + " of type " + type.FullName + " could not be read: "
                + error.GetType().FullName + ": " + error.Message, error);
            ReadErrors.Add(readError);
            // Debugger.Log is not removed in Release builds, unlike Trace and Debug, and costs nothing without an attached debugger
            if (System.Diagnostics.Debugger.IsLogging()) System.Diagnostics.Debugger.Log(0, nameof(JsonSerialize), readError.Message + Environment.NewLine);
        }
        private void CreateDeferred(IJsonSerialize obj, JsonDict data, List<object> entities, HashSet<ulong> underConstruction)
        {
            List<string> keys = new List<string>(data.Keys);
            foreach (string key in keys)
            {
                if (data[key] is ulong) data[key] = CreateEntity(entities, (ulong)data[key], underConstruction);
                else if (data[key] is List<object> lo) ResolveReferences(lo, entities, underConstruction);
            }
            obj.SetObjectData(data);
        }
        private void CreateEntities(List<object> entities)
        {
            deferred = new Queue<Tuple<IJsonSerialize, JsonDict>>();
            HashSet<ulong> underConstruction = new HashSet<ulong>();
            CreateEntity(entities, 0, underConstruction);
            while (deferred.Count > 0)
            {
                Tuple<IJsonSerialize, JsonDict> deq = deferred.Dequeue();
                CreateDeferred(deq.Item1, deq.Item2, entities, underConstruction);
            }
        }

        private object CreateEntity(List<object> entities, ulong index, HashSet<ulong> underConstruction)
        {
            if (!(entities[(int)index] is JsonDict)) return entities[(int)index];
            JsonDict jd = entities[(int)index] as JsonDict;
            int ti = Convert.ToInt32(jd["$TypeIndex"]);
            if (underConstruction.Contains(index)) throw new ApplicationException("Json stream contains cyclical reference");
            if (createEntity[ti] != null)
            {
                underConstruction.Add(index);
                entities[(int)index] = createEntity[ti](jd, entities, index, underConstruction);
                underConstruction.Remove(index);
            }
            else
            {
                entities[(int)index] = new Dictionary<string, object>(); // better: a class "UnknownObject" with a name and a Dictionary
            }
            return entities[(int)index];
        }

        public bool ToStream(Stream stream, object toSerialize, bool closeStream = true)
        {
            return ToStream(stream, toSerialize, null, closeStream);
        }
        /// <summary>
        /// Writes <paramref name="toSerialize"/> and all objects it refers to like <see cref="ToStream(Stream, object, bool)"/>
        /// and does a step of <paramref name="progress"/> for every <see cref="IGeoObject"/> written.
        /// </summary>
        /// <param name="stream">the stream to write to</param>
        /// <param name="toSerialize">the root object</param>
        /// <param name="progress">receives the progress, may be null</param>
        /// <param name="closeStream">true: close <paramref name="stream"/> when done</param>
        /// <returns>true</returns>
        public bool ToStream(Stream stream, object toSerialize, IJsonProgress progress, bool closeStream = true)
        {
            this.progress = progress;
            verbose = Settings.GlobalSettings.GetBoolValue("Json.Verbose", false);
#if DEBUG
            verbose = true;
#endif
            outStream = new FormattingStreamWriter(stream);
            firstEntry = new Stack<bool>();
            //using (new PerformanceTick("Json"))
            //{
            BeginObject();
            WriteProperty("CADability");
            BeginObject();
            WriteProperty("URL");
            WriteString("http://www.cadability.de");
            WriteProperty("Version");
            Assembly ass = Assembly.GetExecutingAssembly();
            AssemblyName an = ass.GetName();
            int mv = an.Version.Build;
            WriteString(an.Version.ToString());
            WriteProperty("Assembly");
            WriteString(ass.GetName().Name);
            WriteProperty(StringEscapingProperty); // strings escape backslashes, see WriteString
            outStream.Write("1");
            EndObject();
            if (!string.IsNullOrEmpty(ApplicationName) && !string.IsNullOrEmpty(ApplicationVersion))
            {   // readers that don't know this block simply ignore it
                WriteProperty("Application");
                BeginObject();
                WriteProperty("Name");
                WriteString(ApplicationName);
                WriteProperty("Version");
                WriteString(ApplicationVersion);
                EndObject();
            }
            queue = new Queue<object>();
            serializedTypes = new Dictionary<Type, int>();
            serializedProxyTypes = new Dictionary<string, int>();
            queue.Enqueue(toSerialize);
            objectToIndex = new Dictionary<object, int>();
            objectCount = 0;
            WriteProperty("Entities");
            BeginArray();
            objectToIndex[toSerialize] = 0;
            while (queue.Count > 0)
            {
                if (objectCount > 0)
                {
                    Seperator();
                    // outStream.Write("\n"); // only very small difference in size, but much better readable
                }
                object obj = queue.Dequeue();
                if (obj is IGeoObject) DoProgressStep();
                WriteObject(obj);
                ++objectCount;
            }
            EndArray();
            EndObject();
            //}
            outStream.Flush();
            if (closeStream) outStream.Close();
            IJsonSerializeDone item = SerializationDoneCallback.FirstOrDefault();
            while (item != null)
            {
                SerializationDoneCallback.Remove(item);
                item.SerializationDone(this);
                item = SerializationDoneCallback.FirstOrDefault();
            }

            return true;
        }
        private void BeginObject()
        {
            outStream.Write("{");
            firstEntry.Push(true);
        }
        private void EndObject()
        {
            outStream.Write("}");
            firstEntry.Pop();
        }
        private void BeginArray()
        {
            outStream.Write("[");
            firstEntry.Push(true);
        }
        private void EndArray()
        {
            outStream.Write("]");
            firstEntry.Pop();
        }
        private void Seperator()
        {
            outStream.Write(",");
        }
        private void Colon()
        {
            outStream.Write(":");
        }
        private void WriteNull()
        {
            outStream.Write("null");
        }
        private void WriteString(string val, bool escapePound = true)
        {
            if (val == null)
            {
                outStream.Write("null");
            }
            else
            {
                // escape backslashes (marked by StringEscapingProperty in the header), delimiters, \n and \r
                string escaped = val.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r");
                if (escapePound && escaped.StartsWith("#")) escaped = "#" + escaped; // escape starting #
                if (escapePound && escaped.StartsWith("$")) escaped = "$" + escaped; // escape starting $
                outStream.Write("\"" + escaped + "\"");
            }
        }
        private void WriteRefIndex(int index)
        {
            outStream.Write("\"#" + index.ToString() + "\"");
        }
        static bool IsValueTupleObject(object val)
        {
            if (val is null) return false;
            Type t = val.GetType();
            return t.IsValueType
                && t.IsGenericType
                && t.Namespace == "System"
                && t.Name.StartsWith("ValueTuple`", StringComparison.Ordinal);
        }

        private void WriteObject(object val)
        {
            BeginObject();

            if (verbose)
                (this as IJsonWriteData).AddProperty("$Index(Debug)", objectCount);

            Type valType = val.GetType();

            if (val is IDictionary ht && !(val is IJsonSerialize))
            {
                // a hashtable or some other kind of dictionary is serialized as 
                val = new JSonDictionary(ht, valType);
            }
            else if (val is System.Drawing.Color)
            {
                val = new JSonSubstitute(val);
            }
            else if (valType.IsValueType && valType.Namespace == "System" && valType.Name.StartsWith("ValueTuple"))
            {
                val = new JSonSubstitute(val);
            }
            else if (val is IJsonWriteSubstitute ws && ws.JsonSubstitute is object substitute)
            {   // the format older versions read, see IJsonWriteSubstitute
                val = substitute;
            }

            int typeIndex;
            bool firstTimeTypeDefinition = false;
            JsonProxyType proxy = val as JsonProxyType;
            // An object of a type that was unknown when the file was read is written again with its original type name and version.
            // All these objects are JsonProxyType objects, so they get their type index per original type name, not per Type.
            string proxyKey = proxy == null ? null : proxy.OriginalTypeName + "," + proxy.OriginalTypeAssembly;
            bool known = proxy != null ? serializedProxyTypes.TryGetValue(proxyKey, out typeIndex) : serializedTypes.TryGetValue(val.GetType(), out typeIndex);
            if (!known)
            {   // first time a object of this type is beeing written we write the type name
                typeIndex = serializedTypes.Count + serializedProxyTypes.Count + 1;
                if (proxy != null)
                {   // an unknown type: use the type name that was given on deserialisation
                    serializedProxyTypes[proxyKey] = typeIndex;
                    (this as IJsonWriteData).AddProperty("$Type", proxy.OriginalTypeName);
                    string assemblyName = proxy.OriginalTypeAssembly;
                    if (assemblyName != null) (this as IJsonWriteData).AddProperty("$Assembly", assemblyName);
                }
                else
                {
                    serializedTypes[val.GetType()] = typeIndex;
                    (this as IJsonWriteData).AddProperty("$Type", val.GetType().FullName);
                    string assemblyName = val.GetType().Assembly.GetName().Name;
                    if (assemblyName != "CADability") (this as IJsonWriteData).AddProperty("$Assembly", assemblyName);
                }
                firstTimeTypeDefinition = true;
            }
            else
            {
                if (verbose) (this as IJsonWriteData).AddProperty("$Type(Debug)", val.GetType().Name);
            }
            (this as IJsonWriteData).AddProperty("$TypeIndex", typeIndex);
            if (val is IJsonSerialize && !(val is ISerializable && WritesAsSerializable(val.GetType())))
            {
                if (firstTimeTypeDefinition)
                {
                    int version = proxy != null ? proxy.OriginalTypeVersion : SerializeVersion(val.GetType());
                    (this as IJsonWriteData).AddProperty("$TypeVersion", version);
                }
                (val as IJsonSerialize).GetObjectData(this); // calls one ore more of the AddValue methods
            }
            else if (val is ISerializable)
            {
                if (firstTimeTypeDefinition)
                {
                    (this as IJsonWriteData).AddProperty("$TypeVersion", -1);
                }
                SerializationInfo si = new SerializationInfo(val.GetType(), new FormatterConverter());
                StreamingContext sc = new StreamingContext();
                (val as ISerializable).GetObjectData(si, sc);
                foreach (SerializationEntry se in si)
                {
                    AddTypedProperty(se.Name, se.Value);
                }
            }
            else
            {
                bool serialized = false;
                SerializableAttribute sa = (SerializableAttribute)System.Attribute.GetCustomAttribute(val.GetType(), typeof(SerializableAttribute));
                if (sa != null)
                {
                    ConstructorInfo ci = val.GetType().GetConstructor(BindingFlags.CreateInstance | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, Type.DefaultBinder, new Type[] { }, null);
                    if (ci != null)
                    {
                        PropertyInfo[] pi = val.GetType().GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                        for (int i = 0; i < pi.Length; i++)
                        {
                            object[] nsa = pi[i].GetCustomAttributes(typeof(NonSerializedAttribute), true);
                            if ((nsa == null || nsa.Length == 0) && pi[i].CanRead && pi[i].CanWrite)
                            {
                                try
                                {
                                    object pval = pi[i].GetValue(val, new object[0]);
                                    (this as IJsonWriteData).AddProperty(pi[i].Name, pval);
                                    serialized = true; // at least one property can be read and written
                                }
                                catch (TargetInvocationException) { }
                            }
                        }
                    }
                }
                if (serialized)
                {
                    if (firstTimeTypeDefinition)
                    {
                        (this as IJsonWriteData).AddProperty("$TypeVersion", -1);
                    }
                }
                else
                {
                    throw new ApplicationException("Cannot serialize object" + val.ToString());
                }
            }
            EndObject();
        }

        private void AddTypedProperty(string name, object value)
        {
            WriteProperty(name);
            if (value == null)
            {
                WriteNull();
                return;
            }
            Type type = value.GetType();
            bool serializeAsStruct = SerializeAsStruct(type);
            if (value is bool)
            {
                if ((bool)value) outStream.Write("true");
                else outStream.Write("false");
            }
            else if (value is string)
            {
                WriteString((string)value);
            }
            else if (value.GetType().IsPrimitive)
            {
                BeginObject();
                WriteProperty("$Type");
                WriteString(value.GetType().Name);
                WriteProperty("$Value");
                //G17 rather than the default: without a format a double is written with 15
                //significant digits on .NET Framework and does not survive being read back.
                //G17 always does, on .NET Framework and on .NET alike - unlike "R", which has
                //known round trip failures for double on .NET Framework.
                if (value is double dbl) WriteString(dbl.ToString("G17", NumberFormatInfo.InvariantInfo));
                else if (value is float flt) WriteString(flt.ToString("G9", NumberFormatInfo.InvariantInfo));
                else WriteString(value.ToString());
                EndObject();

            }
            else if (value.GetType().IsEnum)
            {
                BeginObject();
                WriteProperty("$Type");
                WriteString(value.GetType().FullName);
                WriteProperty("$Value");
                WriteString(value.ToString());
                EndObject();

            }
            else if (serializeAsStruct)
            {
                BeginObject();
                WriteProperty("$Type");
                WriteString(value.GetType().FullName);
                WriteProperty("$Value");
                (value as IJsonSerialize).GetObjectData(this); // struct is only on a single level, no type hierarchy with multiple IJsonSerialize levels
                EndObject();
            }
            //else if (value is Hashtable) // 
            //{
            //    BeginObject();
            //    WriteProperty("$Type");
            //    WriteString(value.GetType().FullName);
            //    WriteProperty("$Value");
            //    BeginArray();
            //    bool first = true;
            //    foreach (DictionaryEntry item in value as Hashtable)
            //    {
            //        if (first) first = false;
            //        else Seperator();
            //        BeginArray();
            //        WriteValue(item.Key);
            //        Seperator();
            //        WriteValue(item.Value);
            //        EndArray();
            //    }
            //    EndArray();
            //    EndObject();
            //}
            else if (value is IJsonSerialize || value is ISerializable)
            {
                int index;
                if (!objectToIndex.TryGetValue(value, out index))
                {
                    queue.Enqueue(value);
                    index = objectCount + queue.Count;
                    objectToIndex[value] = index;
                }
                WriteRefIndex(index);
            }
            else if (value is IEnumerable)
            {
                BeginObject();
                WriteProperty("$Type");
                WriteString(value.GetType().FullName);
                WriteProperty("$Value");
                if (value.GetType().IsArray && value.GetType().GetArrayRank() == 2) // only one- or two-dimensional arrays implemented
                {
                    BeginArray();
                    bool first = true;
                    Array arr = value as Array;
                    for (int i = 0; i < arr.GetLength(0); i++)
                    {
                        if (first) first = false;
                        else Seperator();
                        bool innerfirst = true;
                        BeginArray();
                        for (int j = 0; j < arr.GetLength(1); j++)
                        {
                            if (innerfirst) innerfirst = false;
                            else Seperator();
                            WriteValue(arr.GetValue(i, j));
                        }
                        EndArray();
                    }
                    EndArray();
                }
                else
                {
                    BeginArray();
                    bool first = true;
                    foreach (object sub in value as IEnumerable)
                    {
                        if (first) first = false;
                        else Seperator();
                        WriteValue(sub);
                    }
                    EndArray();
                }
                EndObject();
            }
            else if (System.Attribute.GetCustomAttribute(value.GetType(), typeof(SerializableAttribute)) != null)
            {
                int index;
                if (!objectToIndex.TryGetValue(value, out index))
                {
                    queue.Enqueue(value);
                    index = objectCount + queue.Count;
                    objectToIndex[value] = index;
                }
                WriteRefIndex(index);
            }
            else
            {
                throw new ApplicationException("Cannot serialize value" + value.ToString());
            }
        }

        private void WriteProperty(string name)
        {
            if (firstEntry.Peek())
            {
                firstEntry.Pop();
                firstEntry.Push(false);
            }
            else
            {
                Seperator();
            }
            WriteString(name, false);
            Colon();
        }
        private void WriteValue(object value)
        {
            if (value == null)
            {
                WriteNull();
                return;
            }
            if (value is IDictionary ht && !(value is IJsonSerialize))
            {   // a hashtable or some other kind of dictionary is serialized as 
                value = new JSonDictionary(ht, value.GetType());
            }
            if (value is System.Drawing.Color)
            {
                value = new JSonSubstitute(value);
            }

            //if (value is IList lst && !(value is IJsonSerialize) && !value.GetType().IsArray)
            //{
            //    value = new JSonList(lst, value.GetType());
            //}
            Type type = value.GetType();
            bool serializeAsStruct = SerializeAsStruct(type);
            if (type.IsEnum)
            {
                WriteString(value.ToString());
            }
            else if (type.IsPrimitive)
            {
                if (value is bool)
                {
                    if ((bool)value) outStream.Write("true");
                    else outStream.Write("false");
                }
                else if (value is double dbl)
                {
                    //See the note above: the default format loses digits on .NET Framework, and
                    //this is the path every coordinate of every geometry travels through.
                    outStream.Write(dbl.ToString("G17", NumberFormatInfo.InvariantInfo));
                }
                else if (value is float flt)
                {
                    outStream.Write(flt.ToString("G9", NumberFormatInfo.InvariantInfo));
                }
                else if (value is char chr)
                {
                    //A char is primitive but no number: written as is, e.g. the '{' of an XData
                    //control string, it makes the file invalid JSON. It goes out as a one
                    //character string and comes back as one.
                    WriteString(chr.ToString());
                }
                else
                {
                    outStream.Write(value); // (S)Byte, (U)IntNn
                }
            }
            else if (value is string)
            {
                WriteString((string)value);
            }
            else if (serializeAsStruct)
            {
                (value as IJsonSerialize).GetObjectData(this); // struct is only on a single level, no type hierarchy with multiple IJsonSerialize levels
            }
            else if (value is IJsonSerialize || value is ISerializable)
            {
                int index;
                if (!objectToIndex.TryGetValue(value, out index))
                {
                    queue.Enqueue(value);
                    index = objectCount + queue.Count;
                    objectToIndex[value] = index;
                }
                WriteRefIndex(index);
            }
            else if (value is Array ar)
            {
                int dimensions = ar.Rank;
                if (dimensions == 1)
                {
                    BeginArray();
                    bool first = true;
                    foreach (object sub in value as IEnumerable)
                    {
                        if (first) first = false;
                        else Seperator();
                        WriteValue(sub);
                    }
                    EndArray();
                }
                else if (dimensions == 2)
                {
                    BeginArray();
                    bool first = true;
                    Array arr = value as Array;
                    for (int i = 0; i < arr.GetLength(0); i++)
                    {
                        if (first) first = false;
                        else Seperator();
                        bool innerfirst = true;
                        BeginArray();
                        for (int j = 0; j < arr.GetLength(1); j++)
                        {
                            if (innerfirst) innerfirst = false;
                            else Seperator();
                            WriteValue(arr.GetValue(i, j));
                        }
                        EndArray();
                    }
                    EndArray();
                }
                else throw new ApplicationException("more than two dimensions for array serialisation is not supported");
            }
            else if (value is IEnumerable)
            {
                BeginArray();
                bool first = true;
                foreach (object sub in value as IEnumerable)
                {
                    if (first) first = false;
                    else Seperator();
                    WriteValue(sub);
                }
                EndArray();
            }
            else if (System.Attribute.GetCustomAttribute(value.GetType(), typeof(SerializableAttribute)) != null)
            {
                int index;
                if (!objectToIndex.TryGetValue(value, out index))
                {
                    queue.Enqueue(value);
                    index = objectCount + queue.Count;
                    objectToIndex[value] = index;
                }
                WriteRefIndex(index);
            }
            else
            {
                WriteNull(); // no exception here, because this can happen with some properties, e.g. from System.Drawing.Common
                // throw new ApplicationException("Cannot serialize value" + value.ToString());
            }
        }
#if DEBUG
        public static void DebugRead()
        {
            Stream stream = File.Open(@"C:\Temp\json.json", FileMode.Open);
            JsonSerialize js = new JsonSerialize();
            js.FromStream(stream);
            stream.Close();
        }
        public static void DebugWrite(Project pr)
        {
            Stream stream = File.Open(@"C:\Temp\json.json", FileMode.Create);
            JsonSerialize js = new JsonSerialize();
            js.ToStream(stream, pr);
            stream.Close();
        }
#endif
        public static string ToString(object ser)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                JsonSerialize js = new JsonSerialize();
                js.ToStream(ms, ser, false); // don't close the memory stream
                ms.Seek(0, SeekOrigin.Begin);
                StreamReader sr = new StreamReader(ms);
                string res = sr.ReadToEnd();
                sr.Close();
                return res;
            }
        }
        public static object FromString(string ser)
        {
            using (var stream = new MemoryStream())
            using (var writer = new StreamWriter(stream))
            {
                writer.Write(ser);
                writer.Flush();
                stream.Position = 0;
                JsonSerialize js = new JsonSerialize();
                object res = js.FromStream(stream);
                stream.Close();
                return res;
            }
        }
        private void SetProgressStepIncrement(double increment)
        {
            if (progress != null) progress.SetStepIncrement(increment);
        }

        private void DoProgressStep(int doneSteps = 1)
        {
            if (progress != null) progress.DoStep(doneSteps);
        }

        #region IJsonWriteData implementation
        void IJsonWriteData.AddProperty(string name, object value)
        {
            WriteProperty(name);
            WriteValue(value);
        }
        void IJsonWriteData.AddValue(object value)
        {
            WriteValue(value);
        }
        void IJsonWriteData.AddValues(params object[] value)
        {
            WriteValue(value);
        }
        void IJsonWriteData.AddHashTable(string name, Hashtable ht)
        {   // key must be a string (and all keys are different)
            WriteProperty(name);
            BeginObject();
            foreach (DictionaryEntry item in ht)
            {
                (this as IJsonWriteData).AddProperty(item.Key.ToString(), item.Value);
            }
            EndObject();
        }
        void IJsonWriteData.RegisterForSerializationDoneCallback(CADability.IJsonSerializeDone toCall)
        {
            SerializationDoneCallback.Add(toCall);
        }

        public int GetTypeVersion(Type type)
        {
            if (typeVersions.TryGetValue(type.FullName, out int v)) return v;
            return -1;
        }
        #endregion
    }

    interface IJsonConvert
    {
        object Convert();
    }
    internal class JSonDictionary : Hashtable, IJsonSerialize, IJsonConvert
    {
        Type originalType;
        public JSonDictionary(IDictionary ht, Type originalType) : base(ht)
        {
            this.originalType = originalType;
        }
        protected JSonDictionary() { }
        public void GetObjectData(IJsonWriteData data)
        {
            data.AddProperty("$OriginalType", originalType.FullName);
            // we need to restore the types of keys and values when reading. Maybe they are the same for all items
            // then we create properties "$KeyType" and "$ValueType". 
            Type keyType = null;
            Type valType = null;
            bool firstItem = true;
            bool keyIsPrimitv = false;
            List<string> valTypes = new List<string>();
            foreach (DictionaryEntry item in this)
            {
                Type kt = item.Key.GetType();
                Type vt = item.Value == null ? typeof(object) : item.Value.GetType();
                valTypes.Add(vt.FullName);
                if (kt.IsPrimitive || JsonSerialize.SerializeAsStruct(kt)) keyIsPrimitv = true;
                if (firstItem)
                {
                    keyType = kt; // cannot be null
                    valType = vt;
                    firstItem = false;
                }
                else
                {
                    if (keyType != null && keyType != kt) keyType = null; // no unique key type
                    if (valType == typeof(object) && item.Value != null) valType = vt;
                    if (valType != null && item.Value != null && valType != vt) valType = null; // no unique key type
                }
            }
            List<object[]> asList = new List<object[]>();
            if (keyType == null && !keyIsPrimitv) keyType = typeof(object); // objects are read with the correct type
            else if (keyType == null) throw new ApplicationException("unable to save dictionary with different types for the key");
            // Mixed value types are always listed per value: a json array (List<Solid>, GeoPoint[] ...) or a struct
            // doesn't carry its type, only references to objects do.
            if (keyType != null) data.AddProperty("$KeyType", keyType.ToString());
            if (valType != null) data.AddProperty("$ValueType", valType.ToString());
            else data.AddProperty("$ValueTypes", valTypes.ToArray()); // the types, synchronous to the values
            foreach (DictionaryEntry item in this)
            {
                asList.Add(new object[] { item.Key, item.Value });
            }
            data.AddProperty("$Entries", asList.ToArray());
        }

        public void SetObjectData(IJsonReadData data)
        {
            Type keyType = null, valType = null;
            string[] valTypes = null;
            if (data.HasProperty("$KeyType")) keyType = JsonSerialize.ResolveTypeName(data.GetProperty<string>("$KeyType"));
            if (data.HasProperty("$ValueType")) valType = JsonSerialize.ResolveTypeName(data.GetProperty<string>("$ValueType"));
            if (data.HasProperty("$ValueTypes")) valTypes = data.GetProperty<string[]>("$ValueTypes");
            List<object> entries = data.GetProperty<List<object>>("$Entries");
            for (int i = 0; i < entries.Count; i++)
            {
                List<object> kv = entries[i] as List<object>;
                object key = kv[0];
                if (key == null) continue;
                Type vt = valTypes != null ? JsonSerialize.ResolveTypeName(valTypes[i]) : valType;
                // an unresolvable type (e.g. from an assembly which is not loaded) leaves the value as it was read
                key = JsonSerialize.ConvertToType(key, keyType);
                this[key] = JsonSerialize.ConvertToType(kv[1], vt);
            }
            originalType = JsonSerialize.ResolveTypeName(data.GetProperty<string>("$OriginalType"));
        }
        object IJsonConvert.Convert()
        {
            if (originalType == null) return new Hashtable(this); // the dictionary type is unknown here, keep the content
            ConstructorInfo construct = originalType.GetConstructor(BindingFlags.CreateInstance | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, Type.DefaultBinder, new Type[] { }, null);
            // original typenames contain version specific information: [System.String, mscorlib, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089], which we would like to avoid
            // we could strip that information, but with System.Windows.Forms.Shortcut this doesn't work. Maybe we need special handling of enums
            // Type.GetType("System.Collections.Generic.Dictionary`2[[System.String],[System.Windows.Forms.Shortcut]]"); // doesn't work, probably because System.Windows.Forms.Shortcut is an enum
            // Type.GetType("System.Collections.Generic.Dictionary`2[[System.String],[System.String]]"); // is working

            object res = construct.Invoke(new object[0]);
            IDictionary dict = res as IDictionary;
            foreach (DictionaryEntry item in this)
            {
                dict[item.Key] = item.Value;
            }
            return res;
        }
    }

    /// <summary>
    /// A ValueTuple as written by ShapeIt (flattened items with their type names). CADability itself writes value tuples
    /// with <see cref="JSonSubstitute"/>; this class is kept so that files written by ShapeIt can be read.
    /// </summary>
    internal class JsonValueTuple : IJsonSerialize, IJsonConvert
    {
        private Type originalType;
        private object[] items;
        private string[] itemTypes; // FullName per item, parallel to items

        public JsonValueTuple(object tuple, Type originalType)
        {
            if (tuple == null) throw new ArgumentNullException(nameof(tuple));
            this.originalType = originalType ?? throw new ArgumentNullException(nameof(originalType));

            // flatten all ValueTuple lengths (including Rest)
            List<object> litems = [];
            List<string> litemTypes = [];
            FlattenValueTuple(tuple, litems, litemTypes);
            items = litems.ToArray();
            itemTypes = litemTypes.ToArray();

        }

        private static bool IsValueTupleType(Type t)
        {
            if (t == null) return false;
            if (!t.IsValueType) return false;
            if (!t.IsGenericType) return false;

            var def = t.GetGenericTypeDefinition();
            return def.FullName != null && def.FullName.StartsWith("System.ValueTuple`", StringComparison.Ordinal);
        }

        private void FlattenValueTuple(object tuple, List<object> items, List<string> itemTypes)
        {
            if (tuple == null) throw new ArgumentNullException(nameof(tuple));

            Type t = tuple.GetType();
            if (!IsValueTupleType(t)) throw new ArgumentException("Not a ValueTuple.", nameof(tuple));

            // ValueTuple has the public fields Item1..Item7 and possibly Rest
            for (int i = 1; i <= 7; i++)
            {
                FieldInfo fi = t.GetField("Item" + i, BindingFlags.Public | BindingFlags.Instance);
                if (fi == null) break; // e.g. ValueTuple`2 has only Item1 and Item2

                object v = fi.GetValue(tuple);
                items.Add(v);
                itemTypes.Add((v?.GetType() ?? typeof(object)).FullName);
            }

            // arity 8 has "Rest" (ValueTuple`8<...>)
            FieldInfo restFi = t.GetField("Rest", BindingFlags.Public | BindingFlags.Instance);
            if (restFi != null)
            {
                object rest = restFi.GetValue(tuple);
                if (rest != null)
                {
                    // Rest is a ValueTuple again
                    FlattenValueTuple(rest, items, itemTypes);
                }
            }
        }


        // for deserialization
        protected JsonValueTuple() { }

        public void GetObjectData(IJsonWriteData data)
        {
            data.AddProperty("$OriginalType", originalType.FullName);
            data.AddProperty("$ItemTypes", itemTypes);
            data.AddProperty("$Items", items);
        }

        public void SetObjectData(IJsonReadData data)
        {
            originalType = JsonSerialize.ResolveTypeName(data.GetProperty<string>("$OriginalType"));

            itemTypes = data.GetProperty<string[]>("$ItemTypes");
            // "$Items" may come as List<object> or object[]
            object rawItems = data.GetProperty<object>("$Items");
            if (rawItems is List<object> lo) items = lo.ToArray();
            else if (rawItems is object[] oa) items = oa;
            else throw new ApplicationException("Unexpected $Items type in JsonValueTuple.");

            // the items are converted to their types in BuildValueTuple
        }

        object IJsonConvert.Convert()
        {
            if (originalType == null) throw new ApplicationException("Missing original type for JsonValueTuple.");
            if (items == null) items = Array.Empty<object>();

            // reconstructs ValueTuple<...> including Rest
            return BuildValueTuple(originalType, items, 0);
        }

        /// <summary>
        /// Builds a ValueTuple instance of type tupleType from items[offset..].
        /// Supports ValueTuple`1..`8 (`8 uses the Rest pattern).
        /// </summary>
        private static object BuildValueTuple(Type tupleType, object[] flatItems, int offset)
        {
            if (!tupleType.IsGenericType) throw new ArgumentException("tupleType must be generic ValueTuple type.", nameof(tupleType));

            Type gdef = tupleType.GetGenericTypeDefinition();
            Type[] gargs = tupleType.GetGenericArguments();

            int arity = gargs.Length; // 1..8
            if (arity < 1 || arity > 8) throw new NotSupportedException("Unsupported ValueTuple arity: " + arity);

            // prepare the constructor parameters
            object[] ctorArgs = new object[arity];

            if (arity < 8)
            {
                // ValueTuple`N: ctor(T1..TN)
                for (int i = 0; i < arity; i++)
                {
                    ctorArgs[i] = Coerce(flatItems[offset + i], gargs[i]);
                }

                ConstructorInfo ci = tupleType.GetConstructor(
                    BindingFlags.Instance | BindingFlags.Public,
                    binder: null,
                    types: gargs,
                    modifiers: null);

                if (ci == null)
                    throw new MissingMethodException($"No suitable ctor found for {tupleType}.");

                return ci.Invoke(ctorArgs);
            }
            else
            {
                // ValueTuple`8<T1..T7, TRest> where TRest : struct
                for (int i = 0; i < 7; i++)
                {
                    ctorArgs[i] = Coerce(flatItems[offset + i], gargs[i]);
                }

                Type restType = gargs[7];
                object rest = BuildValueTuple(restType, flatItems, offset + 7);
                ctorArgs[7] = rest;

                Type[] ctorSig = new Type[8];
                Array.Copy(gargs, ctorSig, 8);

                ConstructorInfo ci = tupleType.GetConstructor(
                    BindingFlags.Instance | BindingFlags.Public,
                    binder: null,
                    types: ctorSig,
                    modifiers: null);

                if (ci == null)
                    throw new MissingMethodException($"No suitable ctor found for {tupleType}.");

                return ci.Invoke(ctorArgs);
            }
        }

        /// <summary>
        /// Converts a tuple item to the type of its tuple component (see <see cref="JsonSerialize.ConvertToType"/>).
        /// </summary>
        private static object Coerce(object value, Type targetType)
        {
            if (value == null)
            {
                // null is fine for nullable and reference types, non-nullable value types get their default
                if (!targetType.IsValueType || Nullable.GetUnderlyingType(targetType) != null) return null;
                return Activator.CreateInstance(targetType);
            }

            return JsonSerialize.ConvertToType(value, targetType);
        }
    }

    /// <summary>
    /// Holds the data of an object whose type is unknown when a file is read (e.g. a type from an assembly that is not loaded),
    /// so that the object is written again unchanged when the file is saved.
    /// </summary>
    internal class JsonProxyType : Hashtable, IJsonSerialize, ISerializable
    {
        Dictionary<string, object> dict;
        string originalTypeName, originalTypeAssembly;
        int? originalTypeVersion;
        protected JsonProxyType()
        {
            dict = new Dictionary<string, object>();
        }
        /// <summary>
        /// Whether <paramref name="key"/> is written by the serializer itself and not part of the object's data. "§Index" is
        /// the position of the entity in the file, which the reader adds in DEBUG builds.
        /// </summary>
        private static bool IsTypeProperty(string key)
        {
            return key == "$Type" || key == "$TypeIndex" || key == "$TypeVersion" || key == "$Assembly" || key == "§Index";
        }
        public void GetObjectData(IJsonWriteData data)
        {
            foreach (KeyValuePair<string, object> item in dict)
            {   // the type properties are written by the serializer, writing them here again would duplicate them
                if (!IsTypeProperty(item.Key)) data.AddProperty(item.Key, item.Value);
            }
        }
        public void SetObjectData(IJsonReadData data)
        {
            foreach (KeyValuePair<string, object> item in data)
            {
                dict[item.Key] = item.Value;
            }
        }
        /// <summary>
        /// Called by the reader: only the first object of a type carries the type name in the file, so all other objects of that
        /// type learn it here.
        /// </summary>
        internal void SetOriginalType(string typeName, string assemblyName, int version)
        {
            originalTypeName = typeName;
            originalTypeAssembly = assemblyName;
            originalTypeVersion = version;
        }
        public string OriginalTypeName
        {
            get
            {
                if (originalTypeName != null) return originalTypeName;
                if (dict.TryGetValue("$Type", out object tname)) return tname as string;
                return null;
            }
        }
        public string OriginalTypeAssembly
        {
            get
            {
                if (originalTypeAssembly != null) return originalTypeAssembly;
                if (dict.TryGetValue("$Assembly", out object assembly)) return assembly as string;
                return null;
            }
        }
        public int OriginalTypeVersion
        {
            get
            {
                if (originalTypeVersion.HasValue) return originalTypeVersion.Value;
                // numbers are read as double, not as int
                if (dict.TryGetValue("$TypeVersion", out object ver) && ver is IConvertible) return Convert.ToInt32(ver, System.Globalization.CultureInfo.InvariantCulture);
                return 0;
            }
        }
        public override void GetObjectData(SerializationInfo info, StreamingContext context)
        {
            base.GetObjectData(info, context);
        }
        protected JsonProxyType(SerializationInfo info, StreamingContext context) : base(info, context)
        {
        }

    }
    internal class JSonSubstitute : IJsonSerialize, IJsonConvert
    {
        object toSerialize;
        string typeName;
        public JSonSubstitute(object toSerialize)
        {
            this.toSerialize = toSerialize;
        }

        object IJsonConvert.Convert()
        {
            return toSerialize; // it is already the correct object
        }
        protected JSonSubstitute()
        {

        }
        public void GetObjectData(IJsonWriteData data)
        {
            typeName = toSerialize.GetType().FullName;

            if (string.IsNullOrEmpty(typeName))
                return;

            data.AddProperty("$OriginalType", typeName);
            if (typeName == "System.Drawing.Color")
            {
                data.AddProperty("Argb", ((System.Drawing.Color)toSerialize).ToArgb());
            }
            else if (typeName.StartsWith("System.ValueTuple`"))
            {
                SerializeValueTuple(data);
            }
        }

        public void SetObjectData(IJsonReadData data)
        {
            typeName = data.GetProperty<string>("$OriginalType");

            if (typeName == "System.Drawing.Color")
            {
                toSerialize = System.Drawing.Color.FromArgb(data.GetProperty<int>("Argb"));
            }
            else if (typeName.StartsWith("System.ValueTuple`"))
            {
                DeserializeValueTuple(data);
            }
        }

        private void SerializeValueTuple(IJsonWriteData data)
        {
            Type type = toSerialize.GetType();
            // Get all Item fields (Item1, Item2, etc.)
            FieldInfo[] fields = type.GetFields(BindingFlags.Instance | BindingFlags.Public);

            // Store the generic type arguments for reconstruction
            Type[] genericArgs = type.GetGenericArguments();
            string[] typeNames = new string[genericArgs.Length];
            for (int i = 0; i < genericArgs.Length; i++)
            {
                typeNames[i] = genericArgs[i].FullName;
            }
            data.AddProperty("$GenericTypes", typeNames);

            // Store each field value
            object[] values = new object[fields.Length];
            for (int i = 0; i < fields.Length; i++)
            {
                values[i] = fields[i].GetValue(toSerialize);
            }
            data.AddProperty("Values", values);
        }

        private void DeserializeValueTuple(IJsonReadData data)
        {
            // Get the generic type arguments
            string[] typeNames = data.GetProperty<string[]>("$GenericTypes");
            Type[] genericArgs = new Type[typeNames.Length];
            for (int i = 0; i < typeNames.Length; i++)
            {
                genericArgs[i] = JsonSerialize.ResolveTypeName(typeNames[i]);
            }

            // Construct the ValueTuple type
            Type tupleType = Type.GetType(typeName);
            if (tupleType == null)
            {
                // Build the generic type manually
                string baseTypeName = typeName.Substring(0, typeName.IndexOf('`'));
                Type genericTypeDef = Type.GetType(baseTypeName + "`" + genericArgs.Length);

                if (genericTypeDef is null)
                    return;

                tupleType = genericTypeDef.MakeGenericType(genericArgs);
            }

            // Get the values
            object[] values = data.GetProperty<object[]>("Values");

            // Convert values to match constructor parameter types (json arrays come as List<object>, numbers as double)
            for (int i = 0; i < values.Length && i < genericArgs.Length; i++)
            {
                if (genericArgs[i] != null) values[i] = JsonSerialize.ConvertToType(values[i], genericArgs[i]);
            }

            // Find constructor with matching parameter types
            ConstructorInfo constructor = tupleType.GetConstructor(genericArgs);

            if (constructor is null)
                return;

            // Create the tuple instance
            toSerialize = constructor.Invoke(values);
        }
    }
    //internal class JSonList: List<object>, IJsonSerialize, IJsonConvert
    //{
    //    Type originalType;
    //    public JSonList(IList lst, Type originalType) 
    //    {
    //        foreach (var item in lst)
    //        {
    //            this.Add(item);
    //        }
    //        this.originalType = originalType;
    //    }
    //    protected JSonList() { }
    //    public void GetObjectData(IJsonWriteData data)
    //    {
    //        data.AddProperty("$OriginalType", originalType.FullName);
    //        // we need to restore the types of keys and values when reading. Maybe they are the same for all items
    //        // then we create properties "$KeyType" and "$ValueType". 
    //        Type elementType = null;
    //        bool sameType = true;
    //        foreach (object item in this)
    //        {
    //            if (elementType == null && item != null) elementType = item.GetType();
    //            if (item != null && item.GetType() != elementType) sameType = false;
    //        }
    //        if (sameType && elementType != null) data.AddProperty("$ElementType", elementType.ToString());

    //        object[] toAdd;
    //        if (sameType)
    //        {
    //            toAdd = new object[Count];
    //            for (int i = 0; i < Count; i++)
    //            {
    //                toAdd[i] = this[i];
    //            }
    //        }
    //        else
    //        {
    //            throw new NotImplementedException("JsonList with different types not implemented");
    //        }
    //        data.AddProperty("$Entries", toAdd);
    //    }

    //    public void SetObjectData(IJsonReadData data)
    //    {
    //        Type elementType = null;
    //        if (data.HasProperty("$ElementType")) elementType = Type.GetType(data.GetProperty<string>("$ElementType"));
    //        object[] entries = data.GetProperty<object[]>("$Entries");
    //        for (int i = 0; i < entries.Length; i++)
    //        {
    //            var key = entries[i];
    //            if (!key.GetType().IsSubclassOf(elementType)) key = Convert.ChangeType(key, elementType);
    //            this.Add(key);
    //        }
    //        originalType = Type.GetType(data.GetProperty<string>("$OriginalType"));
    //    }

    //    object IJsonConvert.Convert()
    //    {
    //        ConstructorInfo construct = originalType.GetConstructor(BindingFlags.CreateInstance | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, Type.DefaultBinder, new Type[] { }, null);
    //        object res = construct.Invoke(new object[0]);
    //        IList dict = res as IList;
    //        foreach (var item in this)
    //        {
    //            dict.Add(item);
    //        }
    //        return res;
    //    }

    //}
}
