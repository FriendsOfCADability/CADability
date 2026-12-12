// Combined from MCPServer.cs and MCPServerDispatcher.cs.
using CADability;
using CADability.Attribute;
using CADability.Curve2D;
using CADability.GeoObject;
using CADability.Shapes;
using CADability.Substitutes;
using CdlToCSharp;
using MathNet.Numerics.LinearAlgebra.Factorization;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Reflection.Metadata.Ecma335;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Xml.Linq;
using static CADability.GeoObject.ShellExtensions;
using static System.Runtime.InteropServices.JavaScript.JSType;
using Plane = CADability.Plane;

namespace ShapeIt
{
    public partial class MCPServer
    {
        #region State, construction and named-item storage

        public IFrame frame;

        public readonly Project project;

        public class NamedItemsDictionary : IJsonSerialize
        {
            private readonly Dictionary<string, object> dict = new(StringComparer.Ordinal);
            public NamedItemsDictionary() { }
            public NamedItemsDictionary(NamedItemsDictionary other)
            {
                foreach (var item in other.dict)
                {
                    dict[item.Key] = item.Value;
                }
            }

            public IEnumerable<string> Keys => dict.Keys;
            public IEnumerable<object> Values => dict.Values;
            public IEnumerable<KeyValuePair<string, object>> Items => dict;

            public bool ContainsKey(string key) => dict.ContainsKey(key);
            public IEnumerator<KeyValuePair<string, object>> GetEnumerator() => dict.GetEnumerator();

            public Dictionary<string, object> Dict => dict;

            // Change notifications used by the MCPServer to build the result envelope of a tool call.
            // ItemSet is called after a value has been stored via the indexer (existedBefore tells whether
            // the name was already present), ItemRemoved after a name has been removed.
            internal Action<string, object, bool>? ItemSet;
            internal Action<string>? ItemRemoved;

            public object this[string key]
            {
                get => dict[key];
                set
                {
                    bool existedBefore = dict.ContainsKey(key);
                    dict[key] = value;
                    // Keep the document-side name of solids in sync with the workspace name.
                    // Operations like solid.boolean or workspace.select store their result as a
                    // list even when it contains a single solid, so lists are named here too:
                    // one solid gets the plain key, several get an index suffix following the
                    // "name_0", "name_1" convention of the suffix-generating tools. Document
                    // names need neither be unique nor non-null, so this is purely additive -
                    // but document.update_objects matches by name, and listing tools benefit
                    // from meaningful names.
                    if (value is Solid sld) sld.Name = key;
                    else if (value is IReadOnlyList<Solid> solids)
                    {
                        if (solids.Count == 1)
                        {
                            if (solids[0] != null) solids[0].Name = key;
                        }
                        else
                        {
                            for (int i = 0; i < solids.Count; i++)
                            {
                                if (solids[i] != null) solids[i].Name = $"{key}_{i}";
                            }
                        }
                    }
                    ItemSet?.Invoke(key, value, existedBefore);
                }
            }
            public bool TryGetValue(string key, out object? value) => dict.TryGetValue(key, out value);

            internal void Remove(string name)
            {
                if (dict.Remove(name)) ItemRemoved?.Invoke(name);
            }

            public void GetObjectData(IJsonWriteData data)
            {
                foreach (var item in dict) // it is currently not possible to save a List<Solid> as part of a dictionary, so we save the items expicitely
                {
                    data.AddProperty(item.Key, item.Value);
                }
            }
            public void SetObjectData(IJsonReadData data)
            {
                foreach (var item in data)
                {
                    if (item.Key.StartsWith("$") || item.Key.StartsWith("§")) continue; // skip internal properties
                    object val = item.Value; // convert to the correct typed List<>
                    if (val is List<object> lo) dict[item.Key] = MCPServer.MakeTypedList(lo);
                    else dict[item.Key] = item.Value;
                }
            }
        }

        // Named workspace items and created objects.
        // Names are chosen by the caller (LLM/client). 
        public NamedItemsDictionary namedItems = new();

        public Dictionary<string, List<JsonElement>> templates = [];
        /// <summary>The texts of the templates in other languages, read with the template files (see <see cref="TemplateTranslations"/>).</summary>
        public readonly TemplateTranslations templateTranslations = new TemplateTranslations();

        private class NamedItemOverride : IDisposable
        {
            private object? oldNamedItem;
            private string name;
            NamedItemsDictionary namedItems;
            public NamedItemOverride(NamedItemsDictionary namedItems, object temp, double inspectPrecision = 1e-4, string name = "this")
            {
                this.namedItems = namedItems;
                this.name = name;
                if (!namedItems.TryGetValue(name, out oldNamedItem)) oldNamedItem = null;
                object? wrappedItem = wrapForEvaluator(temp, inspectPrecision);
                if (wrappedItem != null) namedItems[name] = wrappedItem;
            }
            public void Dispose()
            {
                if (oldNamedItem == null) namedItems.Remove(name);
                else namedItems[name] = oldNamedItem;
            }
        }

        private class NamedItemClone : IDisposable
        {
            NamedItemsDictionary namedItems;
            MCPServer server;
            public NamedItemClone(MCPServer server)
            {
                this.server = server;
                namedItems = server.namedItems;
                server.namedItems = new NamedItemsDictionary(namedItems);
                server.AttachChangeTracking(server.namedItems);
                // this is a flat copy, so in theory we could change the values. But I cannot think of a way where values are changed
                // typically they are overwritten (in the new dictionary) with new values, which is not a problem here
            }

            public void Dispose()
            {
                server.namedItems = namedItems;
            }
        }

        private Stack<NamedItemClone> namedItemClones = new();

        private int nextId = 1;

        private int nextUndo = 1;

        public MCPServer(IFrame frame, Project project)
        {
            this.frame = frame;
            this.project = project;
            // The named items (the MCP workspace) are not stored in the project's UserData: they were never
            // restored when reading, and the plain Dictionary<string, object> could not be read back at all
            // (List<Solid> values, ShapeIt types unknown to CADability), which made the whole file unreadable.
            namedItems = new NamedItemsDictionary();
            AttachChangeTracking(namedItems);
        }

        /// <summary>
        /// Constructs a server that can access the user's selection in the application through
        /// <paramref name="selectionSource"/> (document.get_selection, selector uiSelection).
        /// </summary>
        internal MCPServer(IFrame frame, Project project, ModellingPropertyEntries? selectionSource) : this(frame, project)
        {
            this.selectionSource = selectionSource;
        }

        #endregion

        #region RPC processing and errors

        private List<JsonElement>? recordingTemplate = null;

        /// <summary>True while a recorded template step is replayed (template.instantiate, the template action),
        /// false while it is called directly, e.g. when the template is being recorded.</summary>
        private bool replayingTemplate = false;

        private string? currentTemplatName = null;

        public string currentRpcString;

        public bool stopExecution = false;

        /// <summary>
        /// Serializes everything that builds geometry. The template preview computes on a background thread
        /// while this server keeps serving calls on the UI thread; both mutate <see cref="namedItems"/> and
        /// both construct BRep objects, which is not safe concurrently.
        /// <para>
        /// Acquire it on the thread that is about to do the work, never inside a callback that is already
        /// running on the UI thread: holding it there would block the UI for the whole duration of a preview.
        /// </para>
        /// </summary>
        public readonly object GeometryLock = new object();

        /// <summary>
        /// Dispatches a JSON-RPC method call. The transport layer should parse JSON-RPC envelope and pass:
        /// - method: the method name
        /// - id: JSON-RPC id (already parsed)
        /// - parameters: the "params" object as JsonElement (may be undefined / null in the JSON)
        /// The return value is a JSON-RPC response string.
        /// </summary>
        // Maps MCP-facing tool names ("solid_box") back to JSON-RPC method names ("solid.box").
        // MCP tool names may not contain dots (see MCPHttpServer.BuildToolsList), so clients
        // call the underscore variant; internally everything keeps using the dotted names.
        private static Dictionary<string, string>? mcpToolNameToMethod;

        private static string NormalizeMethodName(string method)
        {
            if (method.IndexOf('.') >= 0) return method; // already a dotted RPC name
            if (mcpToolNameToMethod == null)
            {
                var map = new Dictionary<string, string>(StringComparer.Ordinal);
                var assembly = System.Reflection.Assembly.GetExecutingAssembly();
                using var stream = assembly.GetManifestResourceStream("ShapeIt.McpToolsetDefinition.json");
                if (stream != null)
                {
                    using var doc = JsonDocument.Parse(stream);
                    if (doc.RootElement.TryGetProperty("tools", out JsonElement tools) && tools.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var tool in tools.EnumerateArray())
                        {
                            if (tool.TryGetProperty("name", out JsonElement nameEl) && nameEl.ValueKind == JsonValueKind.String)
                            {
                                string name = nameEl.GetString()!;
                                map[name.Replace('.', '_')] = name;
                            }
                        }
                    }
                }
                mcpToolNameToMethod = map;
            }
            return mcpToolNameToMethod.TryGetValue(method, out string? rpcName) ? rpcName : method;
        }

        public string ProcessMethod(string method, int id, JsonElement parameters)
        {
            method = NormalizeMethodName(method);
            // Only the outermost call goes into the protocol: the calls inside an rpc.batch or a
            // template are already part of that request and of its response.
            bool logToProtocol = rpcNestingDepth == 0;
            long startTimestamp = Stopwatch.GetTimestamp();
            if (logToProtocol) LogRpcRequest(method, id, parameters);
            rpcNestingDepth++;
            var response = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id
            };

            // Track all named-item changes made during this call so the client gets a meaningful
            // result (created/modified/removed items) even for tools whose implementation does not
            // build an explicit result object. Declared outside the try so that warnings collected
            // before a failure can still be attached to the error.
            CallChanges changes = new CallChanges();
            try
            {
                System.Diagnostics.Trace.WriteLine($"RPC: id: {id}, method: {method}");
                if ((replayingTemplate || recordingTemplate != null) && documentChangingMethods.Contains(method))
                    throw new JsonRpcException("E_NOT_ALLOWED", $"'{method}' changes the document and is not allowed inside a template. Commit the result of template.instantiate to the document instead.");
                callChangesStack.Push(changes);
                JsonNode result;
                try
                {
                    result = DispatchGenerated(method, parameters);
                }
                finally
                {
                    callChangesStack.Pop();
                }
                WarnWhenResultMissing(changes, method, parameters, result);
                if (result is JsonObject resultObj)
                {
                    AppendCallChanges(resultObj, changes);
                    response["result"] = resultObj;
                }
                else if (result == null)
                {
                    var envelope = new JsonObject();
                    AppendCallChanges(envelope, changes);
                    response["result"] = envelope;
                }
                else
                {
                    response["result"] = result;
                }
            }
            catch (OperationCanceledException)
            {
                throw; // a cancelled template run is not a failing step: no error response, no dialog
            }
            catch (JsonRpcException jre)
            {
                response["error"] = MakeErrorObject(jre.Code, jre.Message, changes);
                if (!ReportError(jre.Message)) stopExecution = true;
            }
            catch (NotImplementedException nie)
            {
                // Explicit marker that the dispatcher knows the method but implementation isn't done yet.
                response["error"] = MakeErrorObject(-32601, nie.Message, changes);
                if (!ReportError(nie.Message)) stopExecution = true;
            }
            catch (Exception ex)
            {
                response["error"] = MakeErrorObject(-32603, ex.Message, changes);
                if (!ReportError(ex.Message)) stopExecution = true;
            }
            finally
            {
                rpcNestingDepth--;
            }

            string responseJson = response.ToJsonString();
            if (logToProtocol) LogRpcResponse(method, id, responseJson, (long)Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds);
            return responseJson;
        }

        /// <summary>
        /// Executes one complete JSON-RPC request block and returns the response.
        /// <para>
        /// The whole block is needed, not just the parameters: while a template is being recorded every
        /// request is stored verbatim so that template.instantiate can replay it. That is why this overload
        /// exists at all, and why every caller that wants recording to work has to use it. Callers that only
        /// care about the side effect can ignore the return value.
        /// </para>
        /// </summary>
        public string ProcessMethod(JsonElement root, bool executeTemplate = false)
        {
            string? method = null;
            int? id = null;
            JsonElement @params = default;
            currentRpcString = root.GetRawText(); // for error reporting, keep the original JSON string of the current method call

            if (root.TryGetProperty("method", out var m) && m.ValueKind == JsonValueKind.String)
            {
                method = m.GetString();
                // accept the MCP-facing underscore names here too, so the template.begin/commit
                // handling below works regardless of which spelling the client used
                if (method != null) method = NormalizeMethodName(method);
            }
            if (root.TryGetProperty("id", out var idEl))
            {
                if (idEl.ValueKind == JsonValueKind.Number) id = idEl.GetInt32();
                else if (idEl.ValueKind == JsonValueKind.Null) id = null;
            }

            if (root.TryGetProperty("params", out var p))
            {
                @params = p;         // JsonElement ist ein struct, aber Achtung: doc muss leben!
            }

            if (method != null)
            {
                bool wasReplaying = replayingTemplate;
                replayingTemplate = executeTemplate;
                string response;
                try
                {
                    response = ProcessMethod(method, id ?? 0, @params);
                }
                finally
                {
                    replayingTemplate = wasReplaying;
                }
                if (method == "template.begin" && !executeTemplate)
                {   // a failed template.begin starts no recording: it pushed no workspace copy for template.commit to pop
                    if (JsonRpcErrorMessage(response) != null) return response;
                    currentTemplatName = RequireString(@params, "name");
                    recordingTemplate = [root.Clone()];
                }
                else if (method == "template.commit" && !executeTemplate)
                {
                    if (recordingTemplate == null || currentTemplatName == null) throw new JsonRpcException("E_INVALID_METHOD", "'template.commit' was called with no 'template.begin' beeing called before.");
                    recordingTemplate.Add(root.Clone());
                    templates[currentTemplatName] = recordingTemplate;
                    recordingTemplate = null;
                    currentTemplatName = null;
                    TemplatesChanged?.Invoke();
                }
                else if (recordingTemplate != null && !executeTemplate)
                {   // steps replayed by a nested template.instantiate belong to the inner template:
                    // the outer recording only gets the template.instantiate call itself
                    recordingTemplate.Add(root.Clone());
                }
                return response;
            }

            // A block without "method" is not a request. Answering with an error rather than silently doing
            // nothing matters now that an HTTP caller waits for this response.
            return new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id ?? 0,
                ["error"] = new JsonObject
                {
                    ["code"] = -32600,
                    ["message"] = "Invalid request: no 'method'"
                }
            }.ToJsonString();
        }

        /// <summary>
        /// Return false, when further processing of RPC code should be canceled
        /// </summary>
        /// <param name="message"></param>
        /// <returns></returns>
        // When true (set by MCPHttpServer during HTTP calls), errors are returned in the
        // JSON-RPC response instead of showing a modal dialog.
        public bool SuppressDialogs { get; set; } = false;

        /// <summary>
        /// Receives the steps of a running template for a progress display, null when nobody watches. Set by the
        /// template preview under <see cref="GeometryLock"/>, for the time of one run.
        /// </summary>
        internal TemplateProgress? Progress { get; set; }

        // A template must not write to the document or its undo history, neither while it is recorded nor while
        // it is replayed: it is replayed in the background for previews and by the RpcTemplateAction, which puts
        // the result into the model itself. The caller of template.instantiate commits the result.
        private static readonly HashSet<string> documentChangingMethods = new HashSet<string>(StringComparer.Ordinal)
        {
            "document.commit_objects", "document.update_objects", "undo.begin", "undo.end", "undo.cancel"
        };

        public bool ReportError(string message)
        {
            if (SuppressDialogs) return true;
            return frame.UIService.ShowMessageBox(currentRpcString + "\n" + message, "Error in MCPServer", CADability.Substitutes.MessageBoxButtons.OKCancel) == CADability.Substitutes.DialogResult.OK;
        }

        // ObjectRef: { "name": "..." } or { "id": "..." }

        // Selector : { "target": "..." }, { "name": "..." }, { "id": "..." }, {names: ["name": "n1", "id": "id1"]} }, {"query": "..."}, {"op": "..." }

        private static IEnumerable<string> ReadJsonObjects(string text)
        {
            var sb = new StringBuilder();

            int braceDepth = 0;
            bool inString = false;
            bool escape = false;

            foreach (char c in text)
            {
                sb.Append(c);

                if (escape)
                {
                    escape = false;
                    continue;
                }

                if (c == '\\')
                {
                    escape = true;
                    continue;
                }

                if (c == '"')
                {
                    inString = !inString;
                    continue;
                }

                if (!inString)
                {
                    if (c == '{')
                    {
                        braceDepth++;
                    }
                    else if (c == '}')
                    {
                        braceDepth--;

                        if (braceDepth == 0)
                        {
                            yield return sb.ToString();
                            sb.Clear();
                        }
                    }
                }
            }
        }

        public void ProcessText(string text)
        {
            foreach (var jsonBlock in ReadJsonObjects(text))
            {
                if (!TryParseRpcBlock(jsonBlock)) break;
            }
        }

        bool TryParseRpcBlock(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) { return false; }
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                ProcessMethod(root);
                return !stopExecution;
            }
            catch (Exception ex) { return false; } // TODO: this exception must be integrated in the error result
        }

        /// <summary>
        /// Lightweight JSON-RPC exception used to return proper JSON-RPC error objects.
        /// </summary>
        internal sealed class JsonRpcException : Exception
        {
            public int Code { get; }
            public string CodeString;
            public JsonNode? Data { get; }

            public JsonRpcException(int code, string message, JsonNode? data = null) : base(message)
            {
                Code = code;
                CodeString = "E_UNKNOWN";
                Data = data;
            }
            public JsonRpcException(string errorCode, string message, JsonNode? data = null) : base(message)
            {
                if (!MCPServer.ErrorNumbers.TryGetValue(errorCode, out int code)) code = 9999;
                CodeString = errorCode;
                Code = code;
                Data = data;
            }
        }

        #endregion

        #region JSON parameter parsing

        // -------------------------
        // JSON helpers
        // -------------------------

        private BoundingCube ReadBoundingBox(JsonElement pointEl)
        {
            double xmin = RequireDouble(pointEl, "xmin");
            double ymin = RequireDouble(pointEl, "ymin");
            double zmin = RequireDouble(pointEl, "zmin");
            double xmax = RequireDouble(pointEl, "xmax");
            double ymax = RequireDouble(pointEl, "ymax");
            double zmax = RequireDouble(pointEl, "zmax");
            return new BoundingCube(xmin, xmax, ymin, ymax, zmin, zmax);
        }

        private static void AssertIsObject(JsonElement root)
        {
            if (root.ValueKind != JsonValueKind.Object)
                throw new JsonRpcException(-32602, $"Object expected");
        }

        private T RequireObjectRef<T>(JsonElement obj, string propName) where T : class
        {
            JsonElement el;
            if (propName != null) el = RequireProperty(obj, propName);
            else el = obj;
            var resolved = ResolveObjectRef(el);
            if (resolved is T t) return t;

            throw new JsonRpcException(1001, $"Object is not a {typeof(T).Name}: {propName}={el}");
        }

        private static JsonElement RequireProperty(JsonElement obj, string prop)
        {
            if (!obj.TryGetProperty(prop, out var el))
                throw new JsonRpcException(-32602, $"Invalid params: missing '{prop}'");
            return el;
        }

        private static string RequireString(JsonElement obj, string prop)
        {
            JsonElement el = obj;
            if (prop != null) el = RequireProperty(obj, prop);
            if (el.ValueKind != JsonValueKind.String) throw new JsonRpcException(-32602, $"Invalid params: '{prop}' must be string");
            return el.GetString() ?? throw new JsonRpcException(-32602, $"Invalid params: '{prop}' must be string");
        }

        /// <summary>
        /// Accepts the strings "true" and "false" as boolean literals. Clients - LLMs in particular -
        /// sometimes send a stringified boolean. The expression evaluator does not know these
        /// literals, so without this the caller would get a puzzling "Unknown name 'false'" error.
        /// </summary>
        private static bool? BoolFromString(string? text)
        {
            string trimmed = text?.Trim() ?? "";
            if (string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(trimmed, "false", StringComparison.OrdinalIgnoreCase)) return false;
            return null;
        }

        private bool GetOptionalBool(JsonElement obj, string? prop, bool defaultValue)
        {
            JsonElement el = obj;
            if (prop != null) if (!obj.TryGetProperty(prop, out el)) return defaultValue;
            if (el.ValueKind == JsonValueKind.True) return true;
            if (el.ValueKind == JsonValueKind.False) return false;
            string? exprStr = null;
            if (el.ValueKind == JsonValueKind.Object && el.TryGetProperty("expr", out JsonElement expr) && expr.ValueKind == JsonValueKind.String)
            {
                exprStr = expr.GetString();
            }
            if (el.ValueKind == JsonValueKind.String) exprStr = el.GetString();
            if (exprStr != null)
            {
                bool? literal = BoolFromString(exprStr);
                if (literal.HasValue) return literal.Value;
                try
                {
                    object res = Evaluator.Evaluate(exprStr, namedItems.Dict);
                    if (res is bool b) return b;
                }
                catch (Exception ex) // exception of Evaluator could be more descriptive
                {
                    throw new JsonRpcException(-32602, $"Invalid params: '{prop}', error in expression '{exprStr}': {ex.Message}");
                }
            }
            throw new JsonRpcException(-32602, $"Invalid params: '{prop}' must be boolean");
        }

        private bool RequireBool(JsonElement obj, string prop)
        {
            JsonElement el = obj;
            if (prop != null) if (!obj.TryGetProperty(prop, out el)) throw new JsonRpcException(-32602, $"Invalid params: '{prop}' must be boolean");
            if (el.ValueKind == JsonValueKind.True) return true;
            if (el.ValueKind == JsonValueKind.False) return false;
            string? exprStr = null;
            if (el.ValueKind == JsonValueKind.String)
            {
                exprStr = el.GetString();
            }
            if (el.ValueKind == JsonValueKind.Object && el.TryGetProperty("expr", out JsonElement expr) && expr.ValueKind == JsonValueKind.String)
            {
                exprStr = expr.GetString();
            }
            if (exprStr != null)
            {
                bool? literal = BoolFromString(exprStr);
                if (literal.HasValue) return literal.Value;
                try
                {
                    object res = Evaluator.Evaluate(exprStr, namedItems.Dict);
                    if (res is bool b) return b;
                }
                catch (Exception ex) // exception of Evaluator could be more descriptive
                {
                    throw new JsonRpcException(-32602, $"Invalid params: '{prop}', error in expression '{exprStr}': {ex.Message}");
                }
            }
            throw new JsonRpcException(-32602, $"Invalid params: '{prop}' must be boolean");
        }

        private static double RequireNumber(JsonElement obj, string prop)
        {
            var el = RequireProperty(obj, prop);
            if (el.ValueKind != JsonValueKind.Number) throw new JsonRpcException(-32602, $"Invalid params: '{prop}' must be number");
            return el.GetDouble();
        }

        private int RequireInteger(JsonElement obj, string? prop = null)
        {
            JsonElement el = obj;
            if (prop != null) el = RequireProperty(obj, prop);
            if (el.ValueKind == JsonValueKind.String)
            {
                object res = Evaluator.Evaluate(el.GetString()!, namedItems.Dict);
                if (res is double d) return (int)d;
                if (res is int i) return i;
            }
            if (el.ValueKind == JsonValueKind.Number) return el.GetInt32();
            throw new JsonRpcException(-32602, $"Invalid params: '{prop}' must be number or expression");
        }

        /// <summary>
        /// Try to get an optional property, return default (undefined) if not found. 
        /// try with different property names to match AI variations
        /// </summary>
        /// <param name="obj"></param>
        /// <param name="prop"></param>
        /// <returns></returns>
        private static JsonElement GetOptional(JsonElement obj, params string[] prop)
        {
            for (int i = 0; i < prop.Length; i++)
            {
                if (obj.TryGetProperty(prop[i], out var el)) return el;
            }
            return default; // which is JsonElement undefined
        }

        private static string? GetOptionalString(JsonElement obj, string prop)
        {
            if (obj.ValueKind == JsonValueKind.Null || obj.ValueKind == JsonValueKind.Undefined) return null;
            JsonElement el = obj;
            if (prop != null && !obj.TryGetProperty(prop, out el)) return null;
            if (el.ValueKind == JsonValueKind.Null) return null;
            if (el.ValueKind != JsonValueKind.String) throw new JsonRpcException(-32602, $"Invalid params: '{prop}' must be string");
            return el.GetString();
        }

        private object? GetOptionalObjectRef(JsonElement obj, string propName)
        {
            if (!obj.TryGetProperty(propName, out var el)) return null;
            if (el.ValueKind == JsonValueKind.Null) return null;
            if (el.ValueKind == JsonValueKind.Undefined) return null;
            var objRef = el;                                  // oder RequireObject(...) je nach Format
            return ResolveObjectRef(objRef);
        }

        private static double GetOptionalNumber(JsonElement obj, string prop, double def)
        {
            JsonElement el = obj;
            if (prop != null && !obj.TryGetProperty(prop, out el)) return def;
            if (el.ValueKind == JsonValueKind.Undefined) return def;
            if (el.ValueKind == JsonValueKind.Null) return def;
            if (el.ValueKind != JsonValueKind.Number) throw new JsonRpcException(-32602, $"Invalid params: '{prop}' must be number");
            return el.GetDouble();
        }

        private int GetOptionalInteger(JsonElement obj, string prop, int def)
        {
            JsonElement el = obj;
            if (prop != null && !obj.TryGetProperty(prop, out el)) return def;
            if (el.ValueKind == JsonValueKind.Null) return def;

            if (el.ValueKind == JsonValueKind.Number || el.ValueKind == JsonValueKind.String) return RequireInteger(el);
            throw new JsonRpcException(-32602, $"Invalid params: '{prop}' must be integer");
        }

        private GeoVector GetOptionalVector3D(JsonElement obj, string? prop, GeoVector defaultValue)
        {
            JsonElement el;
            if (string.IsNullOrEmpty(prop)) el = obj; // the element is already resolved
            else el = GetOptional(obj, prop);
            if (el.ValueKind == JsonValueKind.Undefined || el.ValueKind == JsonValueKind.Null) return defaultValue;
            try
            {
                return RequireVector3D(el, null);
            }
            catch (JsonRpcException)
            {
                return defaultValue;
            }
        }

        private GeoVector GetOptionalViewDirection(JsonElement el)
        {
            // Negated CADability isometric: StandardProjection.Isometric stores direction = xdir ^ ydir
            // = (1,1,2), which points from the scene towards the camera. The Projection(Direction, up)
            // constructor used by the renderer expects the opposite sense (camera towards scene).
            GeoVector defaultDir = new GeoVector(-1, -1, -2);
            if (el.ValueKind == JsonValueKind.Undefined || el.ValueKind == JsonValueKind.Null) return defaultDir;
            if (el.ValueKind == JsonValueKind.String)
            {
                return el.GetString() switch
                {
                    "top" => new GeoVector(0, 0, -1),
                    "bottom" => new GeoVector(0, 0, 1),
                    "front" => new GeoVector(0, 1, 0),
                    "back" => new GeoVector(0, -1, 0),
                    "left" => new GeoVector(1, 0, 0),
                    "right" => new GeoVector(-1, 0, 0),
                    "isometric" => new GeoVector(-1, -1, -2),
                    _ => defaultDir
                };
            }
            return RequireVector3D(el, null);
        }

        private GeoVector2D GetOptionalVector2D(JsonElement obj, string? prop, GeoVector2D defaultValue)
        {
            JsonElement el;
            if (string.IsNullOrEmpty(prop)) el = obj; // the element is already resolved
            else el = GetOptional(obj, prop);
            if (el.ValueKind == JsonValueKind.Undefined || el.ValueKind == JsonValueKind.Null) return defaultValue;
            try
            {
                return RequireVector2D(el, null);
            }
            catch (JsonRpcException)
            {
                return defaultValue;
            }
        }

        private double RequireAngle(JsonElement obj, string? prop = null)
        {
            JsonElement angleEl = obj;
            if (prop != null) angleEl = RequireProperty(obj, prop);
            string? expr = null;
            if (angleEl.ValueKind == JsonValueKind.Object)
            {   // either "expr" or "full"
                if (angleEl.TryGetProperty("expr", out JsonElement exprEl))
                {
                    expr = exprEl.GetString();
                }
                else if (angleEl.TryGetProperty("full", out JsonElement fullEl) && fullEl.ValueKind == JsonValueKind.True)
                {
                    return 360;
                }
            }
            if (angleEl.ValueKind == JsonValueKind.String) expr = angleEl.GetString();
            if (expr != null)
            {
                try
                {
                    object res = Evaluator.Evaluate(expr, namedItems.Dict);
                    if (res is double) return (double)res;
                }
                catch (Exception ex) // exception of Evaluator could be more descriptive
                {
                    throw new JsonRpcException("E_InE_INVALID_PARAMS", $"Invalid params: '{prop}', error in expression '{expr}': {ex.Message}");
                }
            }
            if (angleEl.ValueKind == JsonValueKind.Number) return angleEl.GetDouble();

            throw new JsonRpcException("E_InE_INVALID_PARAMS", $"Invalid params: '{prop}' must be number, expression or named value");
        }

        private double GetOptionalAngle(JsonElement obj, string? prop, double def)
        {
            JsonElement axisEl = obj;
            if (prop != null && !obj.TryGetProperty(prop, out axisEl)) return def;
            if (axisEl.ValueKind != JsonValueKind.Undefined) return def; // maybe undefined obj
            return RequireAngle(obj, prop);
        }

        private Axis RequireAxis3D(JsonElement obj, string? prop = null)
        {
            JsonElement axisEl = obj;
            if (prop != null) axisEl = RequireProperty(obj, prop);
            GeoPoint org = RequirePoint3D(axisEl, "origin");
            GeoVector dir = RequireVector3D(axisEl, "direction");
            if (dir.IsNullVector()) throw new JsonRpcException("E_INVALID_PARAMS", "Axis direction cannot be null vector.");
            return new Axis(org, dir);
        }

        private Axis GetOptionalAxis3D(JsonElement obj, string? prop, Axis def)
        {
            JsonElement axisEl = obj;
            if (prop != null && !obj.TryGetProperty(prop, out axisEl)) return def;
            if (axisEl.ValueKind != JsonValueKind.Undefined) return def; // maybe undefined obj
            return RequireAxis3D(obj, prop);
        }

        private Axis2D RequireAxis2D(JsonElement obj, string? prop = null)
        {
            JsonElement axisEl = obj;
            if (prop != null) axisEl = RequireProperty(obj, prop);
            GeoPoint2D org = RequirePoint2D(axisEl, "origin");
            GeoVector2D dir = RequireVector2D(axisEl, "direction");
            if (dir.IsNullVector()) throw new JsonRpcException("E_INVALID_PARAMS", "Axis direction cannot be null vector.");
            return new Axis2D(org, dir);
        }

        private Axis2D GetOptionalAxis2D(JsonElement obj, string? prop, Axis2D def)
        {
            JsonElement axisEl = obj;
            if (prop != null && !obj.TryGetProperty(prop, out axisEl)) return def;
            if (axisEl.ValueKind == JsonValueKind.Undefined) return def; // maybe undefined obj
            return RequireAxis2D(obj, prop);
        }

        private Plane GetOptionalPlane(JsonElement obj, string? prop, Plane def)
        {
            JsonElement planeEl = obj;
            if (prop != null && !obj.TryGetProperty(prop, out planeEl)) return def;
            if (planeEl.ValueKind != JsonValueKind.Undefined) return def; // maybe undefined obj
            return RequirePlane(obj, prop);
        }

        private Plane RequirePlane(JsonElement obj, string? prop = null)
        {
            JsonElement planeEl = obj;
            if (prop != null) planeEl = RequireProperty(obj, prop);
            // PlaneRef can be either {standard:"XY"|"YZ"|"XZ"} or {origin:{x,y,z}, normal:{x,y,z}, xAxis?:{x,y,z}}
            if (planeEl.TryGetProperty("standard", out JsonElement stdEl) && stdEl.ValueKind == JsonValueKind.String)
            {
                string std = stdEl.GetString()?.ToUpper() ?? "XY";
                return std switch
                {
                    "XY" => Plane.XYPlane,
                    "YZ" => Plane.YZPlane,
                    "XZ" => Plane.XZPlane,
                    _ => throw new JsonRpcException("E_INVALID_PARAMS", "Unknown standard plane.")
                };
            }

            if (planeEl.TryGetProperty("origin", out JsonElement orgEl) && planeEl.TryGetProperty("xAxis", out JsonElement xEl))
            {
                GeoPoint org = RequirePoint3D(orgEl);
                GeoVector dirx = RequireVector3D(xEl);
                //if (dirx == null) throw new JsonRpcException("E_INVALID_PARAMS", "Invalid plane xAxis.");
                GeoVector diry = GeoVector.Invalid;
                if (planeEl.TryGetProperty("yAxis", out JsonElement yEl))
                {
                    diry = RequireVector3D(yEl);
                }
                else if (planeEl.TryGetProperty("normal", out JsonElement nEl))
                {
                    GeoVector normal = RequireVector3D(nEl);
                    diry = normal ^ dirx;
                    dirx = diry ^ normal;
                }
                try
                {
                    return new Plane(org, dirx, diry);
                }
                catch (PlaneException ex)
                {
                    throw new JsonRpcException("E_INVALID_PARAMS", "Invalid plane: " + ex.Message);
                }
            }
            if (planeEl.TryGetProperty("origin", out orgEl) && planeEl.TryGetProperty("normal", out JsonElement normalEl))
            {
                GeoPoint org = RequirePoint3D(orgEl);
                GeoVector normal = RequireVector3D(normalEl);
                return new Plane(org, normal);
            }
            throw new JsonRpcException("E_INVALID_PARAMS", "Invalid plane.");
        }

        private GeoPoint2D GetOptionalPoint2D(JsonElement obj, string? prop, GeoPoint2D defaultValue)
        {
            JsonElement el;
            if (string.IsNullOrEmpty(prop)) el = obj; // the element is already resolved
            else el = GetOptional(obj, prop);
            if (el.ValueKind == JsonValueKind.Undefined || el.ValueKind == JsonValueKind.Null) return defaultValue;
            try
            {
                return RequirePoint2D(el, null);
            }
            catch (JsonRpcException)
            {
                return defaultValue;
            }
        }

        private GeoPoint2D RequirePoint2D(JsonElement obj, string? prop = null)
        {
            JsonElement el;
            if (string.IsNullOrEmpty(prop)) el = obj; // the element is already resolved
            else el = RequireProperty(obj, prop);
            string? expr = null;

            if (el.ValueKind == JsonValueKind.Array)
            {
                List<double> coords = new List<double>();
                foreach (var a in el.EnumerateArray())
                {
                    coords.Add(RequireDouble(a, null));
                }
                if (coords.Count == 2) return new GeoPoint2D(coords[0], coords[1]);
            }
            if (el.ValueKind == JsonValueKind.String)
            {
                expr = el.GetString();
            }
            else if (el.ValueKind == JsonValueKind.Object)
            {
                if (el.TryGetProperty("name", out var pname))
                {
                    if (pname.ValueKind == JsonValueKind.String)
                    {
                        string? name = pname.GetString();
                        if (name != null && namedItems.TryGetValue(name, out object? o) && o is GeoPoint2D res) return res;
                    }
                }
                else if (el.TryGetProperty("expr", out var pexpr))
                {
                    if (pexpr.ValueKind == JsonValueKind.String)
                    {
                        expr = pexpr.GetString();
                    }
                }
                else if (el.TryGetProperty("x", out _) && el.TryGetProperty("y", out _))
                {
                    return new GeoPoint2D(RequireDouble(el, "x"), RequireDouble(el, "y"));
                }
            }
            if (expr != null)
            {
                try
                {
                    object res = Evaluator.Evaluate(expr, namedItems.Dict);
                    if (res is GeoPoint2D pres2) return pres2;
                }
                catch (Exception ex) // exception of Evaluator could be more descriptive
                {
                    throw new JsonRpcException(-32602, $"Invalid params: '{prop}', error in expression '{expr}': {ex.Message}");
                }
            }
            throw new JsonRpcException(-32602, $"Invalid params: '{prop}' must be a 2d point");
        }

        private GeoPoint RequirePoint3D(JsonElement obj, string? prop = null)
        {
            JsonElement el;
            if (string.IsNullOrEmpty(prop)) el = obj; // the element is already resolved
            else el = RequireProperty(obj, prop);
            string? expr = null;

            if (el.ValueKind == JsonValueKind.Array)
            {
                List<double> coords = new List<double>();
                foreach (var a in el.EnumerateArray())
                {
                    coords.Add(RequireDouble(a, null));
                }
                if (coords.Count == 3) return new GeoPoint(coords[0], coords[1], coords[2]);
            }
            if (el.ValueKind == JsonValueKind.String)
            {
                expr = el.GetString();
            }
            else if (el.ValueKind == JsonValueKind.Object)
            {
                if (el.TryGetProperty("name", out var pname))
                {
                    if (pname.ValueKind == JsonValueKind.String)
                    {
                        string? name = pname.GetString();
                        if (name != null && namedItems.TryGetValue(name, out object? o) && o is GeoPoint res) return res;
                    }
                }
                else if (el.TryGetProperty("expr", out var pexpr))
                {
                    if (pexpr.ValueKind == JsonValueKind.String)
                    {
                        expr = pexpr.GetString();
                    }
                }
                else if (el.TryGetProperty("x", out _) && el.TryGetProperty("y", out _) && el.TryGetProperty("z", out _))
                {
                    return new GeoPoint(RequireDouble(el, "x"), RequireDouble(el, "y"), RequireDouble(el, "z"));
                }
            }
            if (expr != null)
            {
                try
                {
                    object res = Evaluator.Evaluate(expr, namedItems.Dict);
                    if (res is GeoPoint pres3) return pres3;
                }
                catch (Exception ex) // exception of Evaluator could be more descriptive
                {
                    throw new JsonRpcException(-32602, $"Invalid params: '{prop}', error in expression '{expr}': {ex.Message}");
                }
            }
            throw new JsonRpcException(-32602, $"Invalid params: '{prop}' must be a 3d point");
        }

        private GeoPoint GetOptionalPoint3D(JsonElement obj, string? prop, GeoPoint defaultValue)
        {
            JsonElement el;
            if (string.IsNullOrEmpty(prop)) el = obj; // the element is already resolved
            else el = GetOptional(obj, prop);
            if (el.ValueKind == JsonValueKind.Undefined || el.ValueKind == JsonValueKind.Null) return defaultValue;
            try
            {
                return RequirePoint3D(el, null);
            }
            catch (JsonRpcException)
            {
                return defaultValue;
            }
        }

        private BoundingCube RequireBoundingBox(JsonElement obj, string? prop)
        {
            JsonElement el;
            if (string.IsNullOrEmpty(prop)) el = obj; // the element is already resolved
            else el = RequireProperty(obj, prop);
            if (el.ValueKind != JsonValueKind.Object) throw new JsonRpcException(-32602, $"Invalid params: '{prop}' must be object");
            if (el.TryGetProperty("name", out var pname))
            {
                if (pname.ValueKind == JsonValueKind.String)
                {
                    string? name = pname.GetString();
                    if (name != null && namedItems.TryGetValue(name, out object? o) && o is BoundingCube res) return res;
                }
            }
            else if (el.TryGetProperty("xmin", out _) && el.TryGetProperty("ymin", out _) && el.TryGetProperty("zmin", out _)
                && el.TryGetProperty("xmax", out _) && el.TryGetProperty("ymax", out _) && el.TryGetProperty("zmax", out _))
            {
                return ReadBoundingBox(el);
            }
            throw new JsonRpcException(-32602, $"Invalid params: '{prop}' must be a bounding box");
        }

        private GeoVector RequireVector3D(JsonElement obj, string? prop = null)
        {
            JsonElement el;
            if (string.IsNullOrEmpty(prop)) el = obj; // the element is already resolved
            else el = RequireProperty(obj, prop);
            string? expr = null;

            if (el.ValueKind == JsonValueKind.Array)
            {
                List<double> coords = new List<double>();
                foreach (var a in el.EnumerateArray())
                {
                    coords.Add(RequireDouble(a, null));
                }
                if (coords.Count == 3) return new GeoVector(coords[0], coords[1], coords[2]);
            }
            if (el.ValueKind == JsonValueKind.String)
            {
                expr = el.GetString();
            }
            else if (el.ValueKind == JsonValueKind.Object)
            {
                if (el.TryGetProperty("name", out var pname))
                {
                    if (pname.ValueKind == JsonValueKind.String)
                    {
                        string? name = pname.GetString();
                        if (name != null && namedItems.TryGetValue(name, out object? o) && o is GeoVector res) return res;
                    }
                }
                else if (el.TryGetProperty("expr", out var pexpr))
                {
                    if (pexpr.ValueKind == JsonValueKind.String)
                    {
                        expr = pexpr.GetString();
                    }
                }
                else if (el.TryGetProperty("x", out _) && el.TryGetProperty("y", out _) && el.TryGetProperty("z", out _))
                {
                    return new GeoVector(RequireDouble(el, "x"), RequireDouble(el, "y"), RequireDouble(el, "z"));
                }
            }
            if (expr != null)
            {
                try
                {
                    object res = Evaluator.Evaluate(expr, namedItems.Dict);
                    if (res is GeoVector pres3) return pres3;
                }
                catch (Exception ex) // exception of Evaluator could be more descriptive
                {
                    throw new JsonRpcException(-32602, $"Invalid params: '{prop}', error in expression '{expr}': {ex.Message}");
                }
            }
            throw new JsonRpcException(-32602, $"Invalid params: '{prop}' must be a 3d vector");
        }

        private GeoVector2D RequireVector2D(JsonElement obj, string? prop = null)
        {
            JsonElement el;
            if (string.IsNullOrEmpty(prop)) el = obj; // the element is already resolved
            else el = RequireProperty(obj, prop);
            string? expr = null;

            if (el.ValueKind == JsonValueKind.Array)
            {
                List<double> coords = new List<double>();
                foreach (var a in el.EnumerateArray())
                {
                    coords.Add(RequireDouble(a, null));
                }
                if (coords.Count == 2) return new GeoVector2D(coords[0], coords[1]);
            }
            if (el.ValueKind == JsonValueKind.String)
            {
                expr = el.GetString();
            }
            else if (el.ValueKind == JsonValueKind.Object)
            {
                if (el.TryGetProperty("name", out var pname))
                {
                    if (pname.ValueKind == JsonValueKind.String)
                    {
                        string? name = pname.GetString();
                        if (name != null && namedItems.TryGetValue(name, out object? o) && o is GeoVector2D res) return res;
                    }
                }
                else if (el.TryGetProperty("expr", out var pexpr))
                {
                    if (pexpr.ValueKind == JsonValueKind.String)
                    {
                        expr = pexpr.GetString();
                    }
                }
                else if (el.TryGetProperty("x", out _) && el.TryGetProperty("y", out _))
                {
                    return new GeoVector2D(RequireDouble(el, "x"), RequireDouble(el, "y"));
                }
            }
            if (expr != null)
            {
                try
                {
                    object res = Evaluator.Evaluate(expr, namedItems.Dict);
                    if (res is GeoVector2D pres3) return pres3;
                }
                catch (Exception ex) // exception of Evaluator could be more descriptive
                {
                    throw new JsonRpcException(-32602, $"Invalid params: '{prop}', error in expression '{expr}': {ex.Message}");
                }
            }
            throw new JsonRpcException(-32602, $"Invalid params: '{prop}' must be a 2d vector");
        }

        private double GetOptionalDouble(JsonElement obj, string? prop, double defaultValue)
        {
            JsonElement el;
            if (string.IsNullOrEmpty(prop)) el = obj; // the element is already resolved
            else if (!obj.TryGetProperty(prop, out el)) return defaultValue;
            if (el.ValueKind == JsonValueKind.Undefined) return defaultValue;
            if (el.ValueKind == JsonValueKind.Number || el.ValueKind == JsonValueKind.String || (el.ValueKind == JsonValueKind.Object && el.TryGetProperty("expr", out var _)))
            {
                return RequireDouble(el, null);
            }
            else
            {
                return defaultValue;
            }
        }

        private double RequireDouble(JsonElement obj, string? prop)
        {
            JsonElement el;
            if (string.IsNullOrEmpty(prop)) el = obj; // the element is already resolved
            else el = RequireProperty(obj, prop);
            string? expr = null;
            if (el.ValueKind == JsonValueKind.Number) { return el.GetDouble(); }
            if (el.ValueKind == JsonValueKind.Object)
            {
                if (el.TryGetProperty("name", out var pname))
                {
                    if (pname.ValueKind == JsonValueKind.String)
                    {
                        string? name = pname.GetString();
                        if (name != null && namedItems.TryGetValue(name, out object? o) && o is double res) return res;
                    }
                }
                else if (el.TryGetProperty("expr", out var pexpr))
                {
                    if (pexpr.ValueKind == JsonValueKind.String)
                    {
                        expr = pexpr.GetString();
                    }

                }
            }
            else if (el.ValueKind == JsonValueKind.String)
            {
                expr = el.GetString();
            }
            if (expr != null)
            {
                try
                {
                    object res = Evaluator.Evaluate(expr, namedItems.Dict);
                    if (res is double) return (double)res;
                }
                catch (Exception ex) // exception of Evaluator could be more descriptive
                {
                    throw new JsonRpcException(-32602, $"Invalid params: '{prop}', error in expression '{expr}': {ex.Message}");
                }
            }
            throw new JsonRpcException(-32602, $"Invalid params: '{prop}' must be number, expression or named value");
        }

        #endregion

        #region Object references and selectors

        private string? ParseObjectRef(JsonElement objRef)
        {
            if (objRef.ValueKind == JsonValueKind.String) { return objRef.GetString(); }
            if (objRef.ValueKind == JsonValueKind.Object && objRef.TryGetProperty("name", out var nameEl)) return nameEl.GetString();
            throw new JsonRpcException(-32602, "Invalid params: ObjectRef must contain a string, or the property 'name'");
        }

        private object ResolveObjectRef(JsonElement objRef)
        {
            var name = ParseObjectRef(objRef);
            if (name != null)
            {
                if (namedItems.TryGetValue(name, out var o))
                {
                    if (o is IGeoObject go) go.UserData.Add("CADablity.MCP.Name", name);
                    return o;
                }
            }
            throw NamedItemNotFound(name);
        }

        private IEnumerable<object> ExpandResolved(JsonElement el)
        {
            if (el.ValueKind == JsonValueKind.Object && !el.TryGetProperty("name", out _))
            {   // not an ObjectRef but another Selector form (uiSelection, query, op), e.g. as 'from' of a query
                foreach (object item in IterateSelector<object>(el)) yield return item;
                yield break;
            }
            var resolved = ResolveObjectRef(el);

            if (resolved is System.Collections.IEnumerable enumerable
                && resolved is not string)
            {
                foreach (var item in enumerable)
                    yield return item;
            }
            else
            {
                yield return resolved;
            }
        }

        private IEnumerable<object> IterateObjectRefs(JsonElement a)
        {
            if (a.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in a.EnumerateArray())
                {
                    foreach (var resolved in ExpandResolved(el))
                        yield return resolved;
                }
            }
            else
            {
                foreach (var resolved in ExpandResolved(a))
                    yield return resolved;
            }
        }

        private IEnumerable<T> IterateSelector<T>(JsonElement selector) where T : class
        {
            if (selector.ValueKind == JsonValueKind.Undefined) yield break;
            if (selector.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in selector.EnumerateArray())
                {
                    foreach (var t in IterateSelector<T>(el)) yield return t;
                }
                yield break;
            }
            if (selector.ValueKind == JsonValueKind.String)
            {
                string target = selector.GetString()!;
                if (namedItems.TryGetValue(target, out object? val))
                {
                    if (val is IEnumerable<T> seq) foreach (T item in seq) yield return item;
                    else if (val is T t) yield return t;
                }
                else throw NamedItemNotFound(target);
                yield break;
            }
            if (selector.ValueKind != JsonValueKind.Object) throw new JsonRpcException(-32602, "Invalid params: Selector must be an object");
            JsonElement je;
            if (selector.TryGetProperty("name", out je) && je.ValueKind == JsonValueKind.String)
            {
                if (namedItems.TryGetValue(je.GetString()!, out object? val))
                {   // check list first: when T is object, the whole list is returned as an item
                    if (val is IEnumerable<T> seq) foreach (T item in seq) yield return item;
                    else if (val is T t) yield return t;
                }
                else throw NamedItemNotFound(je.GetString());
            }
            else if (selector.TryGetProperty("names", out je) && je.ValueKind == JsonValueKind.Array)
            {   // array of ObjectRefs
                foreach (var t in IterateObjectRefs<T>(je)) yield return t;
            }
            else if (selector.TryGetProperty("op", out je))
            {   // a boolean operation, test before "items", because it also contains "items"
                string? op = null;
                if (je.ValueKind == JsonValueKind.String) op = je.GetString();
                if (op != null && selector.TryGetProperty("items", out var booleanItems) && booleanItems.ValueKind == JsonValueKind.Array)
                {
                    List<List<T>> items = new List<List<T>>();
                    foreach (var el in booleanItems.EnumerateArray())
                    {
                        List<T> item = IterateSelector<T>(el).ToList();
                        items.Add(item);
                    }
                    HashSet<T> result = [.. items[0]];
                    switch (op)
                    {
                        case "union":
                        case "unite":
                            for (int i = 1; i < items.Count; i++)
                            {
                                result.UnionWith(items[i]);
                            }
                            break;
                        case "difference":
                        case "subtract":
                        case "except":
                            for (int i = 1; i < items.Count; i++)
                            {
                                result.ExceptWith(items[i]);
                            }
                            break;
                        case "intersect":
                            for (int i = 1; i < items.Count; i++)
                            {
                                result.IntersectWith(items[i]);
                            }
                            break;
                        default:
                            throw new JsonRpcException(-32602, $"Unknown boolean operator '{op}'");
                    }
                    foreach (var item in result) yield return item;
                }
            }
            else if (selector.TryGetProperty("items", out je) && je.ValueKind == JsonValueKind.Array)
            {   // the same as names, sometimes AI calls it items although in the definition it should be called names
                foreach (var t in IterateObjectRefs<T>(je)) yield return t;
            }
            else if (selector.TryGetProperty("query", out je))
            {   // a query
                string target = RequireString(je, "target");
                switch (target)
                {

                    case "solids":
                        foreach (Solid t in IterateQuery<Solid>(je)) if (t is T tt) yield return tt;
                        break;
                    case "faces":
                        foreach (Face t in IterateQuery<Face>(je)) if (t is T tt) yield return tt;
                        break;
                    case "edges":
                        foreach (Edge t in IterateQuery<Edge>(je)) if (t is T tt) yield return tt;
                        break;
                    case "sketch_geometry":
                        foreach (ICurve2D t in IterateQuery<ICurve2D>(je)) if (t is T tt) yield return tt;
                        foreach (CompoundShape t in IterateQuery<CompoundShape>(je)) if (t is T tt) yield return tt;
                        break;
                    default: throw new JsonRpcException(-32602, $"Unknown query target '{target}'");
                }
            }
            else if (selector.TryGetProperty("uiSelection", out je))
            {   // a part of the user's selection in the application, copied into the workspace
                foreach (T t in IterateUiSelection<T>(RequireString(selector, "uiSelection"))) yield return t;
            }
        }

        private IEnumerable<T> IterateQuery<T>(JsonElement query) where T : class
        {
            // from, filter
            if (query.ValueKind != JsonValueKind.Object) throw new JsonRpcException(-32602, "Invalid params: Query must be an object");
            JsonElement from = RequireProperty(query, "from");
            List<object> froms = IterateObjectRefs(from).ToList();
            List<T> fromsT = ExpandToType<T>(froms);
            JsonElement filter;
            if (!query.TryGetProperty("filter", out filter))
            {
                foreach (object obj in fromsT)
                {
                    if (obj is T t) yield return t;
                }
            }
            else
            {
                if (filter.ValueKind != JsonValueKind.Object) throw new JsonRpcException(-32602, "Invalid params: Filter must be an object");
                // there are different kinds of filters: edge, face, solid sketch geometry
                // we filter al properties and ignore those, which don't belong to type T
                JsonElement je;
                if (filter.TryGetProperty("extreme", out je))
                {   // here we are looking for the object with extreme coordinates. We must check all objects before
                    // yielding candidates
                    string axis = RequireString(je, "axis"); // x, y or z
                    string which = RequireString(je, "which"); // min or max
                    bool checkMin = which == "min";
                    double currentExtreme, currentMiddle = double.NaN;
                    if (checkMin) currentExtreme = double.MaxValue;
                    else currentExtreme = double.MinValue;
                    T? extremeObject = null;
                    foreach (T toTest in fromsT)
                    {
                        BoundingCube bb = BoundingCube.EmptyBoundingCube;
                        if (toTest is Face face) bb = face.GetBoundingCube();
                        if (toTest is Solid sld) bb = sld.GetBoundingCube();
                        if (toTest is Edge edge && edge.Curve3D is IGeoObject go) bb = go.GetBoundingCube();
                        switch (axis)
                        {
                            case "x":
                                if (checkMin)
                                {
                                    if (bb.Xmin < currentExtreme)
                                    {
                                        currentExtreme = bb.Xmin;
                                        currentMiddle = (bb.Xmin + bb.Xmax) / 2;
                                        extremeObject = toTest;
                                    }
                                    else if (bb.Xmin == currentExtreme)
                                    {
                                        double m = (bb.Xmin + bb.Xmax) / 2;
                                        if (double.IsNaN(currentMiddle) || m < currentMiddle)
                                        {
                                            currentMiddle = m;
                                            extremeObject = toTest;
                                        }
                                    }
                                }
                                else
                                {
                                    if (bb.Xmax > currentExtreme)
                                    {
                                        currentExtreme = bb.Xmax;
                                        currentMiddle = (bb.Xmin + bb.Xmax) / 2;
                                        extremeObject = toTest;
                                    }
                                    else if (bb.Xmax == currentExtreme)
                                    {
                                        double m = (bb.Xmin + bb.Xmax) / 2;
                                        if (double.IsNaN(currentMiddle) || m > currentMiddle)
                                        {
                                            currentMiddle = m;
                                            extremeObject = toTest;
                                        }
                                    }
                                }
                                break;
                            case "y":
                                if (checkMin)
                                {
                                    if (bb.Ymin < currentExtreme)
                                    {
                                        currentExtreme = bb.Ymin;
                                        currentMiddle = (bb.Ymin + bb.Ymax) / 2;
                                        extremeObject = toTest;
                                    }
                                    else if (bb.Ymin == currentExtreme)
                                    {
                                        double m = (bb.Ymin + bb.Ymax) / 2;
                                        if (double.IsNaN(currentMiddle) || m < currentMiddle)
                                        {
                                            currentMiddle = m;
                                            extremeObject = toTest;
                                        }
                                    }
                                }
                                else
                                {
                                    if (bb.Ymax > currentExtreme)
                                    {
                                        currentExtreme = bb.Ymax;
                                        currentMiddle = (bb.Ymin + bb.Ymax) / 2;
                                        extremeObject = toTest;
                                    }
                                    else if (bb.Ymax == currentExtreme)
                                    {
                                        double m = (bb.Ymin + bb.Ymax) / 2;
                                        if (double.IsNaN(currentMiddle) || m > currentMiddle)
                                        {
                                            currentMiddle = m;
                                            extremeObject = toTest;
                                        }
                                    }
                                }
                                break;

                            case "z":
                                if (checkMin)
                                {
                                    if (bb.Zmin < currentExtreme)
                                    {
                                        currentExtreme = bb.Zmin;
                                        currentMiddle = (bb.Zmin + bb.Zmax) / 2;
                                        extremeObject = toTest;
                                    }
                                    else if (bb.Zmin == currentExtreme)
                                    {
                                        double m = (bb.Zmin + bb.Zmax) / 2;
                                        if (double.IsNaN(currentMiddle) || m < currentMiddle)
                                        {
                                            currentMiddle = m;
                                            extremeObject = toTest;
                                        }
                                    }
                                }
                                else
                                {
                                    if (bb.Zmax > currentExtreme)
                                    {
                                        currentExtreme = bb.Zmax;
                                        currentMiddle = (bb.Zmin + bb.Zmax) / 2;
                                        extremeObject = toTest;
                                    }
                                    else if (bb.Zmax == currentExtreme)
                                    {
                                        double m = (bb.Zmin + bb.Zmax) / 2;
                                        if (double.IsNaN(currentMiddle) || m > currentMiddle)
                                        {
                                            currentMiddle = m;
                                            extremeObject = toTest;
                                        }
                                    }
                                }
                                break;
                        }
                    }
                    if (extremeObject != null) yield return extremeObject;
                }
                else
                {

                    // Filter properties that reference other objects are the same for every candidate,
                    // so resolve them once here instead of once per item.
                    List<Face>? onFaces = null, notOnFaces = null;
                    Face? sameSurfaceFace = null;
                    if (filter.TryGetProperty("onFace", out je)) onFaces = IterateSelector<Face>(je).ToList();
                    if (filter.TryGetProperty("notOnFace", out je)) notOnFaces = IterateSelector<Face>(je).ToList();
                    if (filter.TryGetProperty("sameSurface", out je)) sameSurfaceFace = IterateSelector<Face>(je).FirstOrDefault();

                    foreach (T toTest in fromsT)
                    {
                        if (toTest == null) continue;
                        if (filter.TryGetProperty("surfaceType", out je) && typeof(T) == typeof(Face))
                        {
                            if (je.ValueKind != JsonValueKind.String) throw new JsonRpcException(-32602, "Invalid params: SurfaceType must be a string");
                            if (!(toTest is Face face)) continue;
                            string? surfaceType = je.GetString();
                            {
                                switch (surfaceType!)
                                {
                                    case "planar": if (!(face.Surface is PlaneSurface)) continue; break;
                                    case "cylindrical": if (!(face.Surface is CylindricalSurface)) continue; break;
                                    case "conical": if (!(face.Surface is ConicalSurface)) continue; break;
                                    case "spherical": if (!(face.Surface is SphericalSurface)) continue; break;
                                    case "toroidal": if (!(face.Surface is ToroidalSurface)) continue; break;
                                    case "freeform": break;
                                    default: throw new JsonRpcException(-32602, $"Invalid params: 'surfaceType' = '{surfaceType}' must be one of planar, cylindrical, conical, spherical, toroidal or freeform");
                                }
                            }
                        }
                        if (filter.TryGetProperty("condition", out je))
                        {
                            string? expr = null;
                            if (je.ValueKind == JsonValueKind.String) expr = je.GetString();
                            else if (je.ValueKind == JsonValueKind.Object && je.TryGetProperty("expr", out var exprEl) && exprEl.ValueKind == JsonValueKind.String) expr = exprEl.GetString();
                            if (expr == null) throw new JsonRpcException("E_INVALID_PARAMETER", "condition not found");

                            using (new NamedItemOverride(namedItems, toTest, inspectPrecision))
                            {
                                object evalRes = Evaluator.Evaluate(expr, namedItems.Dict);
                                if (evalRes is bool b)
                                {
                                    if (!b) continue; // expression was false
                                }
                            }
                        }
                        if (filter.TryGetProperty("closeTo", out je))
                        {
                            GeoPoint p = RequirePoint3D(je, null);
                            BoundingCube pbox = new BoundingCube(p, Precision.eps);
                            if (toTest is Face face && Math.Abs(face.Distance(p)) > Precision.eps) continue;
                            if (toTest is Solid solid && !solid.HitTest(ref pbox, Precision.eps) && !solid.Shell.Contains(p)) continue;
                            if (toTest is Edge edge && edge.Curve3D is IGeoObject go && !go.HitTest(ref pbox, Precision.eps)) continue;
                        }
                        if (filter.TryGetProperty("inside", out je))
                        {
                            if (je.ValueKind != JsonValueKind.Object) throw new JsonRpcException(-32602, "Invalid params: 'inside' must be an object");
                            BoundingCube bbox = RequireBoundingBox(je, null);
                            if (toTest is Face face && !bbox.Contains(face.GetExtent(0.0))) continue;
                            if (toTest is Solid sld && !bbox.Contains(sld.GetExtent(0.0))) continue;
                            if (toTest is Edge edge && edge.Curve3D is IGeoObject go && !bbox.Contains(go.GetExtent(0.0))) continue;
                        }
                        if (filter.TryGetProperty("touchedBy", out je))
                        {
                            if (je.ValueKind != JsonValueKind.Object) throw new JsonRpcException(-32602, "Invalid params: 'touchedBy' must be an object");
                            BoundingCube bbox = RequireBoundingBox(je, null);
                            if (toTest is Face face && !face.HitTest(ref bbox, 0.0)) continue;
                            if (toTest is Solid sld && !sld.HitTest(ref bbox, 0.0)) continue;
                            if (toTest is Edge edge && edge.Curve3D is IGeoObject go && !go.HitTest(ref bbox, 0.0)) continue;
                        }
                        if (filter.TryGetProperty("contains", out je))
                        {
                            GeoPoint innerPoint = RequirePoint3D(je, null);
                            if (toTest is Solid sld && !sld.Shell.Contains(innerPoint)) continue;

                        }
                        if (filter.TryGetProperty("boundingBox", out je))
                        {
                            if (je.ValueKind != JsonValueKind.Object) throw new JsonRpcException(-32602, "Invalid params: 'boundingBox' must be an object");
                            double minValue = GetOptionalDouble(je, "minValue", double.MinValue);
                            double maxValue = GetOptionalDouble(je, "maxValue", double.MaxValue);
                            if (minValue != double.MinValue) minValue -= Precision.eps;
                            if (maxValue != double.MaxValue) maxValue += Precision.eps;
                            BoundingCube bb = BoundingCube.EmptyBoundingCube;
                            if (toTest is Face face) bb = face.GetBoundingCube();
                            if (toTest is Solid sld) bb = sld.GetBoundingCube();
                            if (toTest is Edge edge && edge.Curve3D is IGeoObject go) bb = go.GetBoundingCube();
                            string component = RequireString(je, "component");
                            switch (component.ToLower())
                            {   // face/solid style names (left, top, ...) and edge style names (xMin, zDiff, ...)
                                // are both accepted, so a filter written for one target works for the others too
                                case "left": case "xmin": if (bb.Xmin < minValue || bb.Xmin > maxValue) continue; break;
                                case "right": case "xmax": if (bb.Xmax < minValue || bb.Xmax > maxValue) continue; break;
                                case "front": case "ymin": if (bb.Ymin < minValue || bb.Ymin > maxValue) continue; break;
                                case "back": case "ymax": if (bb.Ymax < minValue || bb.Ymax > maxValue) continue; break;
                                case "bottom": case "zmin": if (bb.Zmin < minValue || bb.Zmin > maxValue) continue; break;
                                case "top": case "zmax": if (bb.Zmax < minValue || bb.Zmax > maxValue) continue; break;
                                case "centerx": if (bb.GetCenter().x < minValue || bb.GetCenter().x > maxValue) continue; break;
                                case "centery": if (bb.GetCenter().y < minValue || bb.GetCenter().y > maxValue) continue; break;
                                case "centerz": if (bb.GetCenter().z < minValue || bb.GetCenter().z > maxValue) continue; break;
                                case "xdiff": if (bb.XDiff < minValue || bb.XDiff > maxValue) continue; break;
                                case "ydiff": if (bb.YDiff < minValue || bb.YDiff > maxValue) continue; break;
                                case "zdiff": if (bb.ZDiff < minValue || bb.ZDiff > maxValue) continue; break;
                                default: throw new JsonRpcException(-32602, $"Invalid params: 'component' = '{component}' must be one of left/xMin, right/xMax, front/yMin, back/yMax, bottom/zMin, top/zMax, centerX, centerY, centerZ, xDiff, yDiff, zDiff");
                            }
                        }

                        // Edge specific filters (EdgeFilter in the toolset definition). They used to live
                        // in a separate FilterEdges path which became unreachable when the tools moved to
                        // NameRef + workspace.select; here they compose with the generic filters above.
                        if (toTest is Edge edgeToTest)
                        {
                            if (filter.TryGetProperty("isConvex", out je))
                            {   // tangential and same-surface edges are neither convex nor concave and
                                // are therefore rejected by both settings
                                AdjacencyType adjacency = edgeToTest.Adjacency();
                                bool wantConvex = je.ValueKind == JsonValueKind.True;
                                if (wantConvex && adjacency != AdjacencyType.Convex) continue;
                                if (!wantConvex && adjacency != AdjacencyType.Concave) continue;
                            }
                            if (onFaces != null && !onFaces.Any(f => edgeToTest.PrimaryFace == f || edgeToTest.SecondaryFace == f)) continue;
                            if (notOnFaces != null && notOnFaces.Any(f => edgeToTest.PrimaryFace == f || edgeToTest.SecondaryFace == f)) continue;
                            if (filter.TryGetProperty("length", out je))
                            {
                                double minLength = GetOptionalDouble(je, "minValue", double.MinValue);
                                double maxLength = GetOptionalDouble(je, "maxValue", double.MaxValue);
                                double length = edgeToTest.Curve3D != null ? edgeToTest.Curve3D.Length : 0.0;
                                if (length < minLength || length > maxLength) continue;
                            }
                        }
                        // Face specific filter: only faces lying on the same surface as a reference face
                        if (toTest is Face faceToTest && sameSurfaceFace != null)
                        {
                            if (faceToTest.Surface == null || sameSurfaceFace.Surface == null) continue;
                            if (!faceToTest.Surface.SameGeometry(faceToTest.Domain, sameSurfaceFace.Surface, sameSurfaceFace.Domain, Precision.eps, out ModOp2D _)) continue;
                        }

                        // when we arrive here, all conditions have been fullfilled
                        yield return toTest!;
                    }
                }
            }
        }

        private List<T> ExpandToType<T>(List<object> froms) where T : class
        {
            List<T> result = [];
            if (typeof(T) == typeof(Solid))
            {
                foreach (object obj in froms) if (obj is T t) { result.Add(t); }
                ;
            }
            else if (typeof(T) == typeof(Face))
            {
                foreach (object obj in froms)
                {
                    if (obj is T t) result.Add(t);
                    else if (obj is Solid sld) foreach (Face face in sld.Shells[0].Faces) result.Add(face as T);
                }
            }
            else if (typeof(T) == typeof(Edge))
            {
                foreach (object obj in froms)
                {
                    if (obj is T t) result.Add(t);
                    else if (obj is Solid sld)
                    {
                        foreach (Edge edge in sld.Shells[0].Edges) result.Add(edge as T);
                    }
                    else if (obj is Face face)
                    {
                        foreach (Edge edge in face.Edges) result.Add(edge as T);
                    }
                }
            }
            else
            {
                foreach (object obj in froms)
                {
                    if (obj is T t) result.Add(t);
                }
            }
            return result;
        }

        private IEnumerable<Face> FacesOf(List<object> objects)
        {
            foreach (object obj in objects)
            {
                if (obj is Face face) yield return face;
                if (obj is Solid sld)
                {
                    foreach (Face fc in sld.Shells[0].Faces) yield return fc;
                }
                if (obj is Shell shell)
                {
                    foreach (Face fc in shell.Faces) yield return fc;
                }
            }
        }

        private IEnumerable<T> IterateObjectRefs<T>(JsonElement a)
        {
            if (a.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in a.EnumerateArray())
                    foreach (var resolved in ExpandResolved(el))
                        if (resolved is T t)
                            yield return t;
            }
            else
            {
                foreach (var resolved in ExpandResolved(a))
                    if (resolved is T t)
                        yield return t;
            }
        }

        #endregion

        #region Named-item binding and evaluator support

        private void StoreNamed(string name, object value)
        {
            namedItems[name] = value;
        }

        private void Rebind(Shell oldShell, Shell newShell)
        {
            foreach (var item in namedItems)
            {
                if (item.Value is Edge edge && edge.Owner.Owner == oldShell)
                {
                    Edge? newEdge = newShell.FindSimilarEdge(edge);
                    if (newEdge != null) namedItems[item.Key] = newEdge;
                    else AddCallWarning($"The edge '{item.Key}' could not be rebound to the modified topology and now references stale geometry; re-select it (workspace.select) before further use.");
                }
                if (item.Value is List<Edge> ledge)
                {
                    List<Edge> newList = [];
                    int affected = 0, rebound = 0;
                    for (int i = 0; i < ledge.Count; i++)
                    {
                        if (ledge[i].Owner.Owner == oldShell)
                        {
                            affected++;
                            Edge? newEdgel = newShell.FindSimilarEdge(ledge[i]);
                            if (newEdgel != null) { newList.Add(newEdgel); rebound++; }
                            else newList.Add(ledge[i]);
                        }
                        else newList.Add(ledge[i]);
                    }
                    // only re-store when something was actually rebound, so the result envelope
                    // reports 'modified' only for real rebinds, not for untouched lists
                    if (rebound > 0) namedItems[item.Key] = newList;
                    if (rebound < affected) AddCallWarning($"{affected - rebound} of {affected} edges in '{item.Key}' could not be rebound to the modified topology and now reference stale geometry; re-select them (workspace.select) before further use.");
                }
                if (item.Value is Face face && face.Owner == oldShell)
                {
                    Face? newFace = newShell.FindSimilarFace(face);
                    if (newFace != null) namedItems[item.Key] = newFace;
                    else AddCallWarning($"The face '{item.Key}' could not be rebound to the modified topology and now references stale geometry; re-select it (workspace.select) before further use.");
                }
                if (item.Value is List<Face> lface)
                {
                    List<Face> newList = [];
                    int affected = 0, rebound = 0;
                    for (int i = 0; i < lface.Count; i++)
                    {
                        if (lface[i].Owner == oldShell)
                        {
                            affected++;
                            Face? newFacel = newShell.FindSimilarFace(lface[i]);
                            if (newFacel != null) { newList.Add(newFacel); rebound++; }
                            else newList.Add(lface[i]);
                        }
                        else newList.Add(lface[i]);
                    }
                    if (rebound > 0) namedItems[item.Key] = newList;
                    if (rebound < affected) AddCallWarning($"{affected - rebound} of {affected} faces in '{item.Key}' could not be rebound to the modified topology and now reference stale geometry; re-select them (workspace.select) before further use.");
                }
            }
        }

        private void Rebind(Solid oldSolid, Solid[] newSolids)
        {
            foreach (Solid solid in newSolids)
            {
                Rebind(oldSolid.Shell, solid.Shell);
            }
        }

        private void Rebind(IEnumerable<Solid> oldSolids, IEnumerable<Solid> newSolids)
        {
            foreach (Solid solid1 in oldSolids)
            {
                foreach (Solid solid in newSolids)
                {
                    Rebind(solid1.Shell, solid.Shell);
                }
            }
        }

        private void Rebind(IEnumerable<Solid> oldSolids, Solid newSolid)
        {
            foreach (Solid solid1 in oldSolids)
            {
                Rebind(solid1.Shell, newSolid.Shell);
            }
        }

        /// <summary>
        /// Locates the workspace entry holding the given entity. Returns its name together with the
        /// index of the entity inside that entry, or -1 when the entry is the entity itself. Entities
        /// reached through a selector are usually members of a named list, so a plain name is not
        /// enough to write a modified version back - the element has to be replaced in place.
        /// </summary>
        private (string name, int index)? FindNameAndIndex(object entity)
        {
            foreach (var item in namedItems)
            {
                if (ReferenceEquals(item.Value, entity)) return (item.Key, -1);
                if (item.Value is System.Collections.IList list)
                {
                    for (int i = 0; i < list.Count; i++)
                        if (ReferenceEquals(list[i], entity)) return (item.Key, i);
                }
            }
            return null;
        }

        /// <summary>
        /// Writes a modified entity back to the location <see cref="FindNameAndIndex"/> reported. A
        /// list entry is replaced by a new list with the one element exchanged: that keeps change
        /// tracking working and leaves the list instances of dictionary clones (templates) untouched.
        /// </summary>
        private void StoreAt((string name, int index) location, object newValue)
        {
            if (location.index < 0)
            {
                namedItems[location.name] = newValue;
                return;
            }
            if (!namedItems.TryGetValue(location.name, out object? current) || current is not System.Collections.IList list) return;
            List<object> items = new(list.Count);
            for (int i = 0; i < list.Count; i++) items.Add(i == location.index ? newValue : list[i]!);
            namedItems[location.name] = MakeTypedList(items) ?? items;
        }

        /// <summary>
        /// Enumerates the workspace names of a NameRef parameter (a single name or an array of names).
        /// Yields nothing for shapes that carry no name, so callers decide whether that is an error.
        /// </summary>
        private IEnumerable<string> AllNames(JsonElement nameRef)
        {
            if (nameRef.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in nameRef.EnumerateArray())
                    if (el.ValueKind == JsonValueKind.String && el.GetString() is string item) yield return item;
            }
            else if (nameRef.ValueKind == JsonValueKind.String)
            {
                if (nameRef.GetString() is string single) yield return single;
            }
            else if (nameRef.ValueKind == JsonValueKind.Object && nameRef.TryGetProperty("name", out var nameEl)
                     && nameEl.ValueKind == JsonValueKind.String && nameEl.GetString() is string named) yield return named;
        }

        private string? FirstName(JsonElement nameRef) => AllNames(nameRef).FirstOrDefault();

        /// <summary>
        /// Returns the single workspace name of a NameRef parameter. A NameRef may also be an array,
        /// but operations working on one shell cannot silently pick one entry out of several.
        /// </summary>
        private string RequireSingleName(JsonElement nameRef, string parameterName)
        {
            if (nameRef.ValueKind == JsonValueKind.Array)
            {
                List<string> names = [.. nameRef.EnumerateArray().Where(el => el.ValueKind == JsonValueKind.String).Select(el => el.GetString()!)];
                if (names.Count != 1) throw new JsonRpcException("E_INVALID_PARAMS", $"'{parameterName}' must reference exactly one named solid.");
                return names[0];
            }
            string? name = ParseObjectRef(nameRef);
            if (string.IsNullOrEmpty(name)) throw new JsonRpcException("E_INVALID_PARAMS", $"'{parameterName}' must reference exactly one named solid.");
            return name;
        }

        /// <summary>
        /// Verifies that the 'solid' parameter names the very solid the given shell belongs to and
        /// returns that name. Feature operations derive the shell from their edges and use 'solid'
        /// only for naming, so a mismatch would otherwise overwrite an unrelated workspace item.
        /// </summary>
        private string RequireSolidNameFor(JsonElement solidRef, Shell shell)
        {
            string solidName = RequireSingleName(solidRef, "solid");
            if (!namedItems.TryGetValue(solidName, out object? item) || item == null) throw NamedItemNotFound(solidName);
            if (UnwrapSingletonList(item) is not Solid sld || sld.Shells.Length == 0 || sld.Shells[0] != shell)
                throw new JsonRpcException("E_INVALID_PARAMS", $"'{solidName}' does not denote the single solid the given edges belong to.");
            return solidName;
        }

        private class FaceWrapperForEvaluator
        {
            Face face;
            public FaceWrapperForEvaluator(Face face)
            {
                this.face = face;
            }
            public string SurfaceType
            {
                get
                {
                    if (face.Surface is PlaneSurface) return "planar";
                    return "other";
                }
            }
            public int EdgeCount => face.AllEdges.Length;
            public BoundingCube bounds => face.GetExtent(0.0);
            public GeoPoint[] Vertices => [.. face.Vertices.Select(v => v.Position)];
        }

        private class EdgeWrapperForEvaluator
        {
            Edge edge;
            public EdgeWrapperForEvaluator(Edge edge)
            {
                this.edge = edge;
            }
            public string CurveType
            {
                get
                {
                    if (edge.Curve3D is Line) return "line";
                    if (edge.Curve3D is Ellipse elli)
                    {
                        if (elli.IsCircle)
                        {
                            if (elli.IsClosed) return "circle";
                            else return "arc";
                        }
                        else
                        {
                            if (elli.IsClosed) return "ellipse";
                            else return "ellipse arc";
                        }
                    }
                    return "other";
                }
            }
            // an edge without a 3d curve is a pole (e.g. the apex of a cone): all its points are its vertex
            public GeoPoint startPoint => edge.Curve3D?.StartPoint ?? edge.Vertex1.Position;
            public GeoPoint endPoint => edge.Curve3D?.EndPoint ?? edge.Vertex2.Position;
            public GeoPoint pointAt(double u) => edge.Curve3D?.PointAt(u) ?? edge.Vertex1.Position;
            public GeoVector directionAt(double u) => edge.Curve3D.DirectionAt(u);
            public GeoVector startDirection => edge.Curve3D.StartDirection;
            public GeoVector endDirection => edge.Curve3D.EndDirection;
            public BoundingCube bounds => edge.Curve3D.GetExtent();
        }

        private class SolidWrapperForEvaluator
        {
            Solid solid;
            double inspectPrecision;
            public SolidWrapperForEvaluator(Solid solid, double inspectPrecision)
            {
                this.solid = solid;
                this.inspectPrecision = inspectPrecision;
            }

            public double Volume => solid.Shell.Volume(bounds.Size * inspectPrecision); // reduced from 1e-5 to 1e-4 for performance reasons
            public BoundingCube bounds => solid.GetExtent(0.0);
            // positions of the topological vertices of all shells
            public GeoPoint[] Vertices => [.. solid.Shells.SelectMany(sh => sh.Vertices).Select(v => v.Position)];
        }

        private static object? wrapForEvaluator(object item, double inspectPrecision)
        {
            // A named item holding exactly one object behaves like that object: a query result with a
            // single solid must answer 'this.Volume', not the properties of a List<Solid>. The rest of
            // the server (inspect.scene, workspace listing) already follows this convention.
            item = UnwrapSingletonList(item);
            if (item is Face fc) return new FaceWrapperForEvaluator(fc);
            if (item is Edge edg) return new EdgeWrapperForEvaluator(edg);
            if (item is Solid solid) return new SolidWrapperForEvaluator(solid, inspectPrecision);
            // TODO implement other wrappers
            return item;
        }

        #endregion

        #region Document, undo and workspace operations

        private JsonNode DocumentGetStateImpl()
        {
            // list all named workspace items so a client can (re-)orient itself mid-session
            var workspace = new JsonArray();
            foreach (var item in namedItems)
            {
                workspace.Add(DescribeNamedItem(item.Key, item.Value));
            }
            var templateNames = new JsonArray();
            foreach (string templateName in templates.Keys) templateNames.Add(templateName);
            // An undo frame left open swallows every later change - including changes the user makes
            // in the GUI - into that one step, so it must be visible here.
            JsonNode? openUndoFrame = currentUndoFrame == null ? null : new JsonObject
            {
                ["undoFrameId"] = currentUndoFrame.Id,
                ["label"] = currentUndoFrame.Label
            };
            return new JsonObject
            {
                ["openUndoFrame"] = openUndoFrame,
                ["docVersion"] = stateVersion,
                ["lengthUnit"] = "mm",
                ["workspace"] = workspace,
                ["templates"] = templateNames,
                ["uiSelection"] = DescribeUiSelectionSummary()
            };
        }

        /// <summary>
        /// An undo frame opened by undo.begin. While it is open, every document change is collected
        /// into a single CADability undo step; the workspace snapshot allows undo.cancel to restore
        /// the named items as well, which the CADability undo system knows nothing about.
        /// </summary>
        private sealed class UndoFrameState
        {
            public readonly string Id;
            public readonly string Label;
            public readonly object Frame; // the object returned by UndoRedoSystem.OpenUndoFrame
            public readonly NamedItemsDictionary Workspace;
            /// <summary>True for a frame the server opened itself, e.g. for an atomic rpc.batch.</summary>
            public readonly bool IsInternal;
            public UndoFrameState(string id, string label, object frame, NamedItemsDictionary workspace, bool isInternal = false)
            {
                Id = id;
                Label = label;
                Frame = frame;
                Workspace = workspace;
                IsInternal = isInternal;
            }
        }

        // Undo frames are not nested here: CADability merges a nested frame into its parent, so a
        // cancel of the inner frame could no longer be rolled back on its own.
        private UndoFrameState? currentUndoFrame;

        private UndoRedoSystem RequireUndoSystem()
        {
            UndoRedoSystem? undo = project?.Undo;
            if (undo == null) throw new JsonRpcException("E_INTERNAL_ERROR", "Internal error: the project has no undo system.");
            return undo;
        }

        private UndoFrameState TakeUndoFrame(string undoFrameId)
        {
            if (currentUndoFrame == null)
                throw new JsonRpcException("E_INVALID_PARAMS", $"No undo frame is open, so '{undoFrameId}' cannot be closed. Open one with undo.begin first.");
            if (currentUndoFrame.Id != undoFrameId)
                throw new JsonRpcException("E_INVALID_PARAMS", $"The open undo frame is '{currentUndoFrame.Id}' (label '{currentUndoFrame.Label}'), not '{undoFrameId}'.");
            UndoFrameState frame = currentUndoFrame;
            currentUndoFrame = null;
            return frame;
        }

        /// <summary>
        /// Opens an undo frame and makes it the current one. The workspace snapshot is a flat copy:
        /// names are restored on a rollback, but objects modified in place rather than replaced keep
        /// their modified state.
        /// </summary>
        private UndoFrameState OpenUndoFrameState(string label, bool isInternal = false)
        {
            UndoRedoSystem undo = RequireUndoSystem();
            string id = "undo" + nextUndo++;
            UndoFrameState frame = new UndoFrameState(id, label, undo.OpenUndoFrame(), new NamedItemsDictionary(namedItems), isInternal);
            currentUndoFrame = frame;
            return frame;
        }

        /// <summary>
        /// Closes the frame and keeps its changes. Returns whether an undo step was created; an empty
        /// frame does not become one (see UndoRedoSystem.CloseUndoFrame).
        /// </summary>
        private bool CloseUndoFrameState(UndoFrameState frame)
        {
            bool undoStepCreated = frame.Frame is ArrayList al && al.Count > 0;
            RequireUndoSystem().CloseUndoFrame(frame.Frame);
            return undoStepCreated;
        }

        /// <summary>
        /// Closes the frame, undoes its document changes and restores the workspace snapshot.
        /// Returns whether document changes were actually undone.
        /// </summary>
        private bool RollBackUndoFrameState(UndoFrameState frame)
        {
            UndoRedoSystem undo = RequireUndoSystem();
            // Check for content BEFORE closing: only a non-empty frame is pushed onto the undo stack,
            // so undoing unconditionally would roll back an unrelated earlier step.
            bool hasDocumentChanges = frame.Frame is ArrayList al && al.Count > 0;
            undo.CloseUndoFrame(frame.Frame);
            bool documentChangesUndone = hasDocumentChanges && undo.UndoLastStep();
            if (hasDocumentChanges && !documentChangesUndone)
                AddCallWarning("The document changes could not be rolled back; the workspace was restored nevertheless.");
            // Restore the named items as they were when the frame was opened. Replacing the whole
            // dictionary fires no change notification, so bump the state counter by hand - a client
            // polling docVersion would otherwise miss the rollback.
            namedItems = frame.Workspace;
            AttachChangeTracking(namedItems);
            stateVersion++;
            return documentChangesUndone;
        }

        private JsonNode UndoBeginImpl(string label)
        {
            if (currentUndoFrame != null && currentUndoFrame.IsInternal)
                throw new JsonRpcException("E_INVALID_PARAMS", "The running rpc.batch is already a transaction, and undo frames cannot be nested. Drop the undo.begin/undo.end calls - the batch itself is rolled back on failure and becomes one undo step on success - or pass atomic=false to rpc.batch to manage the undo frame yourself.");
            if (currentUndoFrame != null)
                throw new JsonRpcException("E_INVALID_PARAMS", $"An undo frame is already open (undoFrameId '{currentUndoFrame.Id}', label '{currentUndoFrame.Label}'). Undo frames cannot be nested: close it with undo.end or undo.cancel first.");
            UndoFrameState frame = OpenUndoFrameState(label);
            return new JsonObject { ["undoFrameId"] = frame.Id, ["label"] = frame.Label };
        }

        private JsonNode UndoEndImpl(string undoFrameId)
        {
            UndoFrameState frame = TakeUndoFrame(undoFrameId);
            bool undoStepCreated = CloseUndoFrameState(frame);
            // the workspace snapshot is simply dropped: the current state is the intended result
            return new JsonObject
            {
                ["undoFrameId"] = frame.Id,
                ["label"] = frame.Label,
                ["undoStepCreated"] = undoStepCreated
            };
        }

        private JsonNode UndoCancelImpl(string undoFrameId)
        {
            UndoFrameState frame = TakeUndoFrame(undoFrameId);
            bool documentChangesUndone = RollBackUndoFrameState(frame);
            return new JsonObject
            {
                ["undoFrameId"] = frame.Id,
                ["label"] = frame.Label,
                ["documentChangesUndone"] = documentChangesUndone,
                ["workspaceRestored"] = true
            };
        }

        private void WorkspaceSetImpl(string name, JsonElement value, string? label, JsonElement input)
        {
            if (value.ValueKind == JsonValueKind.Number)
            {   // only get numbers here, expressions are evaluated below
                double d = GetOptionalDouble(value, null, double.NaN);
                if (!double.IsNaN(d))
                {
                    namedItems[name] = d;
                }
            }
            else if (value.ValueKind == JsonValueKind.String) // e.g. "v(1,2,3)" to define a vector
            {
                namedItems[name] = Evaluator.Evaluate(value.GetString(), namedItems.Dict);
            }
            else if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("expr", out var JeExpr) && JeExpr.ValueKind == JsonValueKind.String)
            {
                namedItems[name] = Evaluator.Evaluate(JeExpr.GetString(), namedItems.Dict);
            }
            else
            {
                List<object> selected = IterateSelector<object>(value).ToList();
                object? typedList = MakeTypedList(selected);
                if (typedList != null) namedItems[name] = typedList;


            }
        }

        private void WorkspaceSelectImpl(JsonElement selector, string name, string? type)
        {
            List<object> selected = IterateSelector<object>(selector).ToList();
            if (!string.IsNullOrEmpty(type))
            {   // An explicit type coerces the result and expands owners into their parts: a solid
                // yields its faces or edges, a face yields its edges. This makes it possible to name
                // a typed set without writing a query, and it fails fast when the selection contains
                // nothing of the requested type.
                selected = type switch
                {
                    "solids" => [.. ExpandToType<Solid>(selected)],
                    "faces" => [.. ExpandToType<Face>(selected)],
                    "edges" => [.. ExpandToType<Edge>(selected)],
                    "sketch_geometry" => [.. ExpandToType<ICurve2D>(selected), .. ExpandToType<CompoundShape>(selected).Cast<object>()],
                    _ => throw new JsonRpcException("E_INVALID_PARAMS", $"Unknown type '{type}'. Valid types are: solids, faces, edges, sketch_geometry.")
                };
                if (selected.Count == 0) throw new JsonRpcException("E_NOT_FOUND", $"The selection yielded no objects of type '{type}'. Nothing was stored.");
            }
            if (selected.Count > 1)
            {   // an edge or face reached through several owners must not appear twice
                HashSet<object> seen = new(ReferenceEqualityComparer.Instance);
                selected = selected.Where(seen.Add).ToList();
            }
            if (selected.Count == 0) throw new JsonRpcException("E_NOT_FOUND", "The selection yielded no objects. Nothing was stored.");
            if (selected.Count == 1)
            {   // store a single object directly so it can be used in expressions (e.g. 'e1.Length')
                namedItems[name] = selected[0];
            }
            else
            {   // store a typed list when all elements share a common type, otherwise the plain list
                namedItems[name] = MakeTypedList(selected) ?? selected;
            }
        }

        private void WorkspaceDeleteImpl(JsonElement objects)
        {
            List<string> names = [];
            if (objects.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in objects.EnumerateArray())
                {
                    string? n = ParseObjectRef(el);
                    if (n != null) names.Add(n);
                }
            }
            else
            {
                string? n = ParseObjectRef(objects);
                if (n != null) names.Add(n);
            }
            foreach (string name in names)
            {
                // deleting is idempotent: a missing name is only a warning, not an error
                if (namedItems.ContainsKey(name)) namedItems.Remove(name);
                else AddCallWarning(NamedItemNotFound(name).Message + " Nothing was deleted for this name.");
            }
        }

        private JsonNode DocumentCommitObjectsImpl(JsonElement objects)
        {
            // The live project of the application first, so that a File/New during a session is followed.
            // Without a frame - the regression harness constructs the server headless on a project of its own -
            // fall back to the project this server was constructed with. TODO: project should be property of this
            Project? project = FrameImpl.MainFrame?.Project ?? this.project;
            if (project == null) throw new JsonRpcException("E_INTERNAL_ERROR", "Internal error: no active project.");
            Model model = project.GetActiveModel();
            Style style = project.StyleList.GetDefault(Style.EDefaultFor.Solids);
            // The result envelope only reports changes to namedItems, but committing touches the
            // document model instead. Report the committed names explicitly, otherwise the client
            // cannot tell a successful commit from a selector that resolved to nothing.
            JsonArray committed = new JsonArray();
            foreach (Solid sld in IterateSelector<Solid>(objects))
            {
                if (style != null) { sld.Style = style; }
                model.Add(sld);
                committed.Add(sld.Name);
            }
            if (committed.Count == 0) AddCallWarning("Nothing was committed: the selector did not resolve to any solid.");
            return new JsonObject { ["committed"] = committed };
        }

        private JsonNode DocumentUpdateObjectsImpl(JsonElement remove, JsonElement replace, JsonElement add)
        {
            // See DocumentCommitObjectsImpl: live project first, the one this server was constructed with when
            // there is no frame. TODO: project should be property of this
            Project? project = FrameImpl.MainFrame?.Project ?? this.project;
            if (project == null) throw new JsonRpcException("E_INTERNAL_ERROR", "Internal error: no active project.");
            Model model = project.GetActiveModel();
            Style style = project.StyleList.GetDefault(Style.EDefaultFor.Solids);
            // Like document.commit_objects: report the affected names explicitly, because the
            // result envelope only covers namedItems and this tool changes the document model.
            JsonArray removedFromDocument = new JsonArray();
            JsonArray replacedInDocument = new JsonArray();
            JsonArray addedToDocument = new JsonArray();
            // remove, replace and add are one undo step (CADability merges it into an enclosing frame)
            object undoFrame = project.Undo.OpenUndoFrame();
            try
            {
                // 'replace' first: it checks everything before it changes the model, so a refused replace
                // leaves the document untouched
                if (replace.ValueKind != JsonValueKind.Undefined) replacedInDocument = ReplaceDocumentObjects(replace, model);
                RemoveDocumentObjects(remove, model, removedFromDocument);
                foreach (Solid sld in IterateSelector<Solid>(add))
                {
                    if (style != null) { sld.Style = style; }
                    model.Add(sld);
                    addedToDocument.Add(sld.Name);
                }
            }
            finally
            {
                project.Undo.CloseUndoFrame(undoFrame);
            }
            return new JsonObject
            {
                ["removedFromDocument"] = removedFromDocument,
                ["replacedInDocument"] = replacedInDocument,
                ["addedToDocument"] = addedToDocument
            };
        }

        /// <summary>
        /// The 'remove' part of document.update_objects. A workspace item with a document origin removes its
        /// originals; any other item removes its solids when they are committed, or a committed solid of the same name.
        /// </summary>
        private void RemoveDocumentObjects(JsonElement remove, Model model, JsonArray removedFromDocument)
        {
            if (remove.ValueKind == JsonValueKind.Undefined) return;
            List<string> names = AllNames(remove).ToList();
            IEnumerable<Solid> solidsToRemove;
            if (names.Count == 0) solidsToRemove = IterateSelector<Solid>(remove); // not a NameRef, accepted as before
            else
            {
                List<Solid> solids = [];
                foreach (string name in names)
                {
                    List<IGeoObject>? originals = GetDocumentOrigin(name);
                    if (originals != null)
                    {
                        bool removed = false;
                        foreach (IGeoObject original in originals)
                        {
                            if (original.Owner == model)
                            {
                                model.Remove(original);
                                removed = true;
                            }
                        }
                        if (removed) removedFromDocument.Add(name);
                        else AddCallWarning($"'{name}' was not removed: the document object it was copied from is no longer in the document.");
                        documentOrigins.Remove(name);
                        continue;
                    }
                    if (!namedItems.TryGetValue(name, out object? item) || item == null) throw NamedItemNotFound(name);
                    solids.AddRange(GeoObjectsOfItem(item).OfType<Solid>());
                }
                solidsToRemove = solids;
            }
            foreach (Solid sld in solidsToRemove)
            {
                if (sld.Owner == model)
                {
                    model.Remove(sld);
                    removedFromDocument.Add(sld.Name);
                }
                else
                {
                    bool found = false;
                    foreach (IGeoObject go in model.AllObjects)
                    {
                        if (go is Solid sld2)
                        {
                            if (sld2.Name == sld.Name)
                            {
                                model.Remove(sld2);
                                removedFromDocument.Add(sld2.Name);
                                found = true;
                                break;
                            }
                        }
                    }
                    if (!found) AddCallWarning($"'{sld.Name}' was not removed: no matching object is present in the document.");
                }
            }
        }

        #endregion

        #region Access to the user's selection (uiSelection)

        // Design (see conventions.uiSelection in McpToolsetDefinition.json):
        // - The selection comes from ModellingPropertyEntries only (CurrentSelection, LastClickPickArea/-Objects and
        //   the focused first level entry). SelectObjectsAction is being phased out and is not considered.
        // - Document objects are never handed out directly: solids are copied with Solid.Clone(edges, vertices, faces),
        //   whose maps lead from the selected faces and edges to the same faces and edges of the copy.
        // - One copy per selection state: the snapshot is cached together with the SelectionVersion, so that several
        //   uiSelection selectors in one call or batch resolve to the same objects - filters like sameSurface or onFace
        //   compare by identity.
        // - Every copied root object knows its original (copyOrigins). A workspace name that is bound to copies gets a
        //   document origin (documentOrigins), which stays when a tool replaces the item under its own name and is
        //   used by document.update_objects ('replace', 'remove').
        // - Coplanar curves are converted into a sketch, other curves are kept as 3D curves.

        /// <summary>The source of the user's selection, null when the server runs without application (tests, debug runs).</summary>
        private readonly ModellingPropertyEntries? selectionSource;

        /// <summary>Copied root object (solid, shell, curve, ...) -> its original in the document.</summary>
        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<IGeoObject, IGeoObject> copyOrigins = new();

        /// <summary>Workspace name -> the document objects this item was copied from (the document origin).
        /// A list item has one original per copied element, in the same order.</summary>
        private readonly Dictionary<string, List<IGeoObject>> documentOrigins = new(StringComparer.Ordinal);

        private UiSelectionSnapshot? cachedUiSelection;

        /// <summary>
        /// The user's selection at one SelectionVersion: the originals sorted into categories, the last pick and -
        /// created on demand by <see cref="EnsureCopies"/> - the copies handed out to the workspace.
        /// </summary>
        private sealed class UiSelectionSnapshot
        {
            public int Version;
            public string Focus = "none";
            // originals, all of them belong to the active model
            public readonly List<Solid> Solids = []; // selected solids and the solids owning selected faces or edges
            public readonly List<Shell> Shells = []; // open shells (not part of a solid) owning selected faces or edges
            public readonly List<Face> Faces = [];
            public readonly List<Edge> Edges = [];
            public readonly List<ICurve> Curves = []; // curves directly in the model, not edges
            public readonly List<IGeoObject> Others = []; // other selected objects of the model (texts, blocks, ...)
            public readonly List<IGeoObject> Roots = []; // all original root objects: Solids, Shells, Curves, Others
            // the last single click
            public bool HasPick;
            public string PickedType = "face";
            public Face? PickedFace;
            public Edge? PickedEdge;
            public ICurve? PickedCurve;
            public Solid? PickedSolid;
            public GeoPoint PickPoint;
            public GeoVector PickNormal = GeoVector.NullVector;
            public GeoVector ViewDirection;
            // the copies
            public bool Copied;
            public readonly Dictionary<IGeoObject, IGeoObject> RootCopies = new();
            public readonly Dictionary<Face, Face> FaceMap = new();
            public readonly Dictionary<Edge, Edge> EdgeMap = new();
            public Sketch? Sketch; // the copied curves as a sketch, if they are coplanar

            public int OtherCount => Shells.Count + Others.Count;
            public bool IsEmpty => Roots.Count == 0;
        }

        /// <summary>
        /// Returns the current selection. The snapshot is cached and reused as long as the SelectionVersion is the
        /// same and all its objects are still in the model, so all reads of one selection state share the copies.
        /// </summary>
        private UiSelectionSnapshot GetUiSelectionSnapshot(bool withCopies)
        {
            Project? prj = FrameImpl.MainFrame?.Project ?? this.project;
            Model? model = prj?.GetActiveModel();
            int version = selectionSource?.SelectionVersion ?? 0;
            UiSelectionSnapshot? snapshot = cachedUiSelection;
            if (snapshot == null || snapshot.Version != version || snapshot.Roots.Any(r => r.Owner != model))
            {
                snapshot = CollectUiSelection(model, version);
                cachedUiSelection = snapshot;
            }
            if (withCopies) EnsureCopies(snapshot);
            return snapshot;
        }

        /// <summary>
        /// Sorts the selection of <see cref="selectionSource"/> into categories the same way ModellingPropertyEntries
        /// composes its entries: a face also selects its solid, curves of edges stand for the edges, axis curves are
        /// ignored. Objects which are no longer part of the model are dropped.
        /// </summary>
        private UiSelectionSnapshot CollectUiSelection(Model? model, int version)
        {
            UiSelectionSnapshot s = new UiSelectionSnapshot { Version = version };
            if (selectionSource == null || model == null) return s;
            HashSet<object> seen = new HashSet<object>();
            void AddOwner(Shell? shell)
            {   // the solid or the open shell owning a selected face or edge
                if (shell == null) return;
                if (shell.Owner is Solid sld) { if (sld.Owner == model && seen.Add(sld)) s.Solids.Add(sld); }
                else if (shell.Owner == model && seen.Add(shell)) s.Shells.Add(shell);
            }
            foreach (IGeoObject go in selectionSource.CurrentSelection)
            {
                IGeoObject? root = RootInModel(go, model);
                if (root == null) continue; // removed from the model meanwhile
                switch (go)
                {
                    case Solid sld:
                        if (seen.Add(sld)) s.Solids.Add(sld);
                        break;
                    case Shell sh:
                        if (seen.Add(sh)) s.Shells.Add(sh);
                        break;
                    case Face fc:
                        if (seen.Add(fc)) s.Faces.Add(fc);
                        AddOwner(fc.Owner as Shell);
                        break;
                    case ICurve when go.Owner is Edge edge:
                        if (edge.ConnectsSameSurfaces()) break; // seams are not offered by the UI either
                        if (seen.Add(edge)) s.Edges.Add(edge);
                        AddOwner(edge.PrimaryFace?.Owner as Shell);
                        break;
                    case ICurve when go.UserData.Contains("CADability.AxisOf"):
                        break; // the axis of a face, only a display helper
                    case ICurve crv when go.Owner == model:
                        if (seen.Add(go)) s.Curves.Add(crv);
                        break;
                    default:
                        if (seen.Add(root)) s.Others.Add(root);
                        break;
                }
            }
            s.Roots.AddRange(s.Solids);
            s.Roots.AddRange(s.Shells);
            s.Roots.AddRange(s.Curves.Cast<IGeoObject>());
            foreach (IGeoObject other in s.Others) if (!s.Roots.Contains(other)) s.Roots.Add(other);

            // the property page may still show entries of objects that have been removed meanwhile
            string? category = s.Roots.Count == 0 ? null : selectionSource.FocusedCategoryResourceId;
            if (category == null) s.Focus = "none";
            else if (category.Contains("Edge")) s.Focus = "edge";
            else if (category.Contains("Face")) s.Focus = "face";
            else if (category.Contains("Solid")) s.Focus = "solid";
            else if (category.Contains("Curve")) s.Focus = "curve";
            else s.Focus = "other";

            CollectPick(s);
            return s;
        }

        /// <summary>
        /// Evaluates the last single click: the frontmost selected face, edge or curve under the click, the point
        /// where the pick beam hits it and the surface normal there.
        /// </summary>
        private void CollectPick(UiSelectionSnapshot s)
        {
            Projection.PickArea? pickArea = selectionSource?.LastClickPickArea;
            if (pickArea == null) return;
            double precision = pickArea.ToUnitBox.Determinant * 0.01; // as used by ModellingPropertyEntries
            // only what the click selected and what is still selected (a Ctrl+click may have deselected it)
            HashSet<IGeoObject> selected = new HashSet<IGeoObject>(selectionSource!.CurrentSelection);
            List<IGeoObject> clicked = selectionSource.LastClickObjects.Where(selected.Contains).ToList();
            HashSet<Face> faces = new HashSet<Face>(s.Faces);
            HashSet<Edge> edges = new HashSet<Edge>(s.Edges);
            HashSet<ICurve> curves = new HashSet<ICurve>(s.Curves);
            double faceZ = double.MaxValue, edgeZ = double.MaxValue, curveZ = double.MaxValue;
            foreach (IGeoObject go in clicked)
            {
                double z = go.Position(pickArea.FrontCenter, pickArea.Direction, precision);
                if (go is Face fc && faces.Contains(fc))
                {
                    if (z < faceZ) { faceZ = z; s.PickedFace = fc; }
                }
                else if (go is ICurve && go.Owner is Edge edge && edges.Contains(edge))
                {
                    if (z < edgeZ) { edgeZ = z; s.PickedEdge = edge; }
                }
                else if (go is ICurve crv && curves.Contains(crv))
                {
                    if (z < curveZ) { curveZ = z; s.PickedCurve = crv; }
                }
            }
            s.ViewDirection = pickArea.Direction.Normalized;
            if (s.PickedFace != null && faceZ < double.MaxValue)
            {   // the point where the beam hits the face, refined on the surface
                GeoPoint2D uv = s.PickedFace.PositionOf(pickArea.FrontCenter + faceZ * pickArea.Direction);
                s.PickPoint = s.PickedFace.Surface.PointAt(uv);
                GeoVector normal = s.PickedFace.Surface.GetNormal(uv);
                if (!normal.IsNullVector()) s.PickNormal = normal.Normalized;
                s.HasPick = true;
            }
            else if (s.PickedEdge?.Curve3D != null && edgeZ < double.MaxValue)
            {
                ICurve crv = s.PickedEdge.Curve3D;
                s.PickPoint = crv.PointAt(crv.PositionOf(pickArea.FrontCenter + edgeZ * pickArea.Direction));
                s.HasPick = true;
            }
            else if (s.PickedCurve != null && curveZ < double.MaxValue)
            {
                s.PickPoint = s.PickedCurve.PointAt(s.PickedCurve.PositionOf(pickArea.FrontCenter + curveZ * pickArea.Direction));
                s.HasPick = true;
            }
            // an edge in front of its face is what the UI pre-selects, so it is the picked type
            if (s.PickedEdge != null) s.PickedType = "edge";
            else if (s.PickedFace != null) s.PickedType = "face";
            else if (s.PickedCurve != null) s.PickedType = "curve";
            if (!s.HasPick) return;
            Shell? owner = (s.PickedFace?.Owner ?? s.PickedEdge?.PrimaryFace?.Owner) as Shell;
            s.PickedSolid = owner?.Owner as Solid;
        }

        /// <summary>
        /// Walks up the owner chain of <paramref name="go"/> (a face, the curve of an edge, ...) to the object that is
        /// directly contained in <paramref name="model"/>. Returns null when the chain does not end in that model.
        /// </summary>
        private static IGeoObject? RootInModel(IGeoObject go, Model model)
        {
            IGeoObject current = go;
            IGeoObjectOwner? owner = go.Owner;
            try
            {
                while (owner != null && !(owner is Model))
                {
                    if (owner is Edge edge) owner = edge.Owner?.Owner;
                    else if (owner is IGeoObject goo) owner = goo.Owner;
                    else owner = null;
                    if (owner is IGeoObject g) current = g;
                }
            }
            catch { return null; } // incomplete owner chain
            return owner == model ? current : null;
        }

        /// <summary>
        /// Creates the copies of the selected root objects, the face and edge maps onto the copies and the sketch of
        /// coplanar curves. Every copy is registered with its original in <see cref="copyOrigins"/>.
        /// </summary>
        private void EnsureCopies(UiSelectionSnapshot s)
        {
            if (s.Copied) return;
            s.Copied = true;
            foreach (Solid sld in s.Solids)
            {
                Dictionary<Edge, Edge> edgeMap = new Dictionary<Edge, Edge>();
                Dictionary<Face, Face> faceMap = new Dictionary<Face, Face>();
                Solid copy = sld.Clone(edgeMap, new Dictionary<Vertex, Vertex>(), faceMap);
                foreach (var kv in edgeMap) s.EdgeMap[kv.Key] = kv.Value;
                foreach (var kv in faceMap) s.FaceMap[kv.Key] = kv.Value;
                s.RootCopies[sld] = copy;
            }
            foreach (Shell sh in s.Shells)
            {
                Dictionary<Edge, Edge> edgeMap = new Dictionary<Edge, Edge>();
                Dictionary<Face, Face> faceMap = new Dictionary<Face, Face>();
                Shell copy = sh.Clone(edgeMap, new Dictionary<Vertex, Vertex>(), faceMap);
                foreach (var kv in edgeMap) s.EdgeMap[kv.Key] = kv.Value;
                foreach (var kv in faceMap) s.FaceMap[kv.Key] = kv.Value;
                s.RootCopies[sh] = copy;
            }
            foreach (ICurve crv in s.Curves) s.RootCopies[(IGeoObject)crv] = ((IGeoObject)crv).Clone();
            foreach (IGeoObject other in s.Others) s.RootCopies[other] = other.Clone();
            foreach (var kv in s.RootCopies) copyOrigins.AddOrUpdate(kv.Value, kv.Key);

            s.Sketch = SketchFromCurves(CurveCopies(s));
        }

        /// <summary>
        /// Makes a sketch of curves which lie in a common plane, null when they don't. The curves are projected into
        /// that plane and joined into paths, so that a closed chain of lines can be used as a profile.
        /// </summary>
        internal static Sketch? SketchFromCurves(IList<ICurve> curves)
        {
            // GetCommonPlane only looks for the plane containing most of the curves, so all of them are checked
            if (curves.Count == 0 || !Curves.GetCommonPlane(curves, out Plane plane) || !curves.All(c => c.IsInPlane(plane))) return null;
            Reduce2D r2d = new Reduce2D();
            r2d.Add(curves.Select(c => c.GetProjectedCurve(plane)).Where(c => c != null).ToArray());
            r2d.OutputMode = Reduce2D.Mode.Paths;
            Sketch sketch = new Sketch(plane);
            foreach (ICurve2D c2d in r2d.Reduced) sketch.Add(c2d);
            return sketch.Curves.Count > 0 ? sketch : null;
        }

        private static List<ICurve> CurveCopies(UiSelectionSnapshot s) => s.Curves.Select(c => (ICurve)s.RootCopies[(IGeoObject)c]).ToList();

        /// <summary>
        /// The copies of one part of the selection (a value of UiSelectionPart). For 'curves' and an untyped request
        /// the sketch stands for coplanar curves; a typed request (2D or 3D curves) gets the curves themselves.
        /// </summary>
        private List<object> UiSelectionPartItems(UiSelectionSnapshot s, string part, Type requested)
        {
            EnsureCopies(s);
            List<object> res = [];
            switch (part)
            {
                case "objects":
                    foreach (IGeoObject root in s.Roots)
                    {
                        if (root is ICurve && s.Sketch != null) continue; // represented by the sketch
                        res.Add(s.RootCopies[root]);
                    }
                    if (s.Sketch != null) res.Add(s.Sketch);
                    break;
                case "solids":
                    foreach (Solid sld in s.Solids) res.Add(s.RootCopies[sld]);
                    break;
                case "faces":
                    foreach (Face fc in s.Faces) if (s.FaceMap.TryGetValue(fc, out Face? copy)) res.Add(copy);
                    break;
                case "edges":
                    foreach (Edge edge in s.Edges) if (s.EdgeMap.TryGetValue(edge, out Edge? copy)) res.Add(copy);
                    break;
                case "curves":
                    if (s.Sketch != null && (requested == typeof(object) || requested == typeof(Sketch))) res.Add(s.Sketch);
                    else if (s.Sketch != null && typeof(ICurve2D).IsAssignableFrom(requested)) res.AddRange(s.Sketch.Curves);
                    else res.AddRange(CurveCopies(s));
                    break;
                case "focused":
                    switch (s.Focus)
                    {
                        case "solid": return UiSelectionPartItems(s, "solids", requested);
                        case "face": return UiSelectionPartItems(s, "faces", requested);
                        case "edge": return UiSelectionPartItems(s, "edges", requested);
                        case "curve": return UiSelectionPartItems(s, "curves", requested);
                        default: return UiSelectionPartItems(s, "objects", requested);
                    }
                case "picked_solid":
                    if (s.PickedSolid != null && s.RootCopies.TryGetValue(s.PickedSolid, out IGeoObject? pickedSolid)) res.Add(pickedSolid);
                    break;
                case "picked_face":
                    if (s.PickedFace != null && s.FaceMap.TryGetValue(s.PickedFace, out Face? pickedFace)) res.Add(pickedFace);
                    break;
                case "picked_edge":
                    if (s.PickedEdge != null && s.EdgeMap.TryGetValue(s.PickedEdge, out Edge? pickedEdge)) res.Add(pickedEdge);
                    break;
                default:
                    throw new JsonRpcException("E_INVALID_PARAMS", $"Unknown uiSelection part '{part}'. Use one of objects, solids, faces, edges, curves, focused, picked_solid, picked_face, picked_edge.");
            }
            return res;
        }

        /// <summary>
        /// Implements the selector form { "uiSelection": part }: yields the copied items of the requested part
        /// of the current selection. Throws E_NOT_FOUND when the part is empty.
        /// </summary>
        private IEnumerable<T> IterateUiSelection<T>(string part) where T : class
        {
            if (selectionSource == null) throw new JsonRpcException("E_NOT_FOUND", "The user's selection is not available: the server runs without the application.");
            UiSelectionSnapshot s = GetUiSelectionSnapshot(true);
            List<object> items = UiSelectionPartItems(s, part, typeof(T));
            if (items.Count == 0)
            {
                string hint = s.IsEmpty ? " Nothing is selected in the application; ask the user to select the objects first."
                    : $" The selection contains {s.Solids.Count} solid(s), {s.Faces.Count} face(s), {s.Edges.Count} edge(s), {s.Curves.Count} curve(s) and {s.OtherCount} other object(s); call document.get_selection for details.";
                throw new JsonRpcException("E_NOT_FOUND", $"The part '{part}' of the user's selection is empty." + hint);
            }
            foreach (object item in items)
            {
                if (item is T t) yield return t;
            }
        }

        /// <summary>The short selection summary for document.get_state.</summary>
        private JsonObject DescribeUiSelectionSummary()
        {
            UiSelectionSnapshot s = GetUiSelectionSnapshot(false);
            return new JsonObject
            {
                ["selectionVersion"] = s.Version,
                ["focus"] = s.Focus,
                ["counts"] = UiSelectionCounts(s)
            };
        }

        private static JsonObject UiSelectionCounts(UiSelectionSnapshot s) => new JsonObject
        {
            ["solids"] = s.Solids.Count,
            ["faces"] = s.Faces.Count,
            ["edges"] = s.Edges.Count,
            ["curves"] = s.Curves.Count,
            ["other"] = s.OtherCount
        };

        private static JsonObject PointJson(GeoPoint p) => new JsonObject { ["x"] = p.x, ["y"] = p.y, ["z"] = p.z };
        private static JsonObject VectorJson(GeoVector v) => new JsonObject { ["x"] = v.x, ["y"] = v.y, ["z"] = v.z };

        /// <summary>
        /// Implements document.get_selection: describes the current selection (selectionVersion, focus, counts,
        /// objects, pick). With <paramref name="store"/> the copied parts are stored in the workspace under
        /// &lt;store&gt;_objects, &lt;store&gt;_solids, &lt;store&gt;_faces, ... and listed in "stored".
        /// </summary>
        private JsonNode DocumentGetSelectionImpl(string? store)
        {
            UiSelectionSnapshot s = GetUiSelectionSnapshot(store != null);
            JsonArray objects = new JsonArray();
            foreach (IGeoObject root in s.Roots)
            {
                JsonObject description = DescribeNamedItem("", root);
                description.Remove("name");
                string? documentName = root switch { Solid sld => sld.Name, Shell sh => sh.Name, _ => null };
                if (!string.IsNullOrEmpty(documentName)) description["documentName"] = documentName;
                if (root is Shell) description["type"] = "shell";
                objects.Add(description);
            }
            JsonNode? pick = null;
            if (s.HasPick)
            {
                JsonObject p = new JsonObject
                {
                    ["point"] = PointJson(s.PickPoint),
                    ["viewDirection"] = VectorJson(s.ViewDirection),
                    ["pickedType"] = s.PickedType
                };
                if (!s.PickNormal.IsNullVector()) p["normal"] = VectorJson(s.PickNormal);
                if (!string.IsNullOrEmpty(s.PickedSolid?.Name)) p["solidName"] = s.PickedSolid!.Name;
                pick = p;
            }
            JsonObject result = new JsonObject
            {
                ["selectionVersion"] = s.Version,
                ["focus"] = s.Focus,
                ["counts"] = UiSelectionCounts(s),
                ["objects"] = objects,
                ["pick"] = pick
            };
            if (store == null) return result;

            JsonArray stored = new JsonArray();
            if (s.IsEmpty)
            {
                AddCallWarning(selectionSource == null
                    ? "Nothing was stored: the user's selection is not available, the server runs without the application."
                    : "Nothing was stored: nothing is selected in the application.");
            }
            else
            {
                void Put(string suffix, List<object> items)
                {
                    if (items.Count == 0) return;
                    string name = store + "_" + suffix;
                    namedItems[name] = items.Count == 1 ? items[0] : (MakeTypedList(items) ?? items);
                    stored.Add(name);
                }
                // Storing a solid renames it after the workspace name (see NamedItemsDictionary), so the
                // part that should give the copies their names (_solids) comes last.
                Put("objects", UiSelectionPartItems(s, "objects", typeof(object)));
                Put("picked_solid", UiSelectionPartItems(s, "picked_solid", typeof(object)));
                Put("picked_face", UiSelectionPartItems(s, "picked_face", typeof(object)));
                Put("picked_edge", UiSelectionPartItems(s, "picked_edge", typeof(object)));
                Put("faces", UiSelectionPartItems(s, "faces", typeof(object)));
                Put("edges", UiSelectionPartItems(s, "edges", typeof(object)));
                if (s.Sketch != null) Put("sketch", [s.Sketch]);
                else Put("curves", CurveCopies(s).Cast<object>().ToList());
                Put("solids", UiSelectionPartItems(s, "solids", typeof(object)));
                if (s.HasPick)
                {
                    Put("point", [s.PickPoint]);
                    if (!s.PickNormal.IsNullVector()) Put("normal", [s.PickNormal]);
                }
            }
            result["stored"] = stored;
            return result;
        }

        /// <summary>
        /// Called for every value stored in the workspace: a value consisting of copies from the user's selection
        /// gives the name a document origin. Any other value keeps the origin the name already has, so a tool that
        /// replaces the item under its own name (e.g. feature.fillet without 'name') keeps it.
        /// </summary>
        private void RegisterDocumentOrigin(string name, object value)
        {
            List<IGeoObject> originals = [];
            if (value is IGeoObject single)
            {
                if (copyOrigins.TryGetValue(single, out IGeoObject? original)) originals.Add(original);
            }
            else if (value is IEnumerable list && value is not string)
            {
                foreach (object item in list)
                {
                    if (item is IGeoObject go && copyOrigins.TryGetValue(go, out IGeoObject? original)) originals.Add(original);
                }
            }
            if (originals.Count > 0) documentOrigins[name] = originals;
        }

        /// <summary>
        /// Returns the original document objects of the workspace item <paramref name="name"/>, or null when the
        /// item has no document origin.
        /// </summary>
        private List<IGeoObject>? GetDocumentOrigin(string name)
        {
            return documentOrigins.TryGetValue(name, out List<IGeoObject>? originals) ? originals : null;
        }

        /// <summary>The geometric objects held by a workspace item: the object itself or the objects of a list.</summary>
        private static List<IGeoObject> GeoObjectsOfItem(object item)
        {
            if (item is IGeoObject go) return [go];
            if (item is IEnumerable list && item is not string) return list.OfType<IGeoObject>().ToList();
            return [];
        }

        /// <summary>
        /// Implements the 'replace' parameter of document.update_objects: either names of workspace items with a
        /// document origin, each replacing its own original, or a list of { original, with } pairs. The replacement
        /// keeps layer, style and name of the original; an item without document origin fails with E_INVALID_PARAMS.
        /// Everything is checked before the model is changed. Returns one entry { original, with } per item.
        /// </summary>
        private JsonArray ReplaceDocumentObjects(JsonElement replace, Model model)
        {
            // collect (original name, replacing objects, names of the replacing items)
            List<(string original, List<IGeoObject> with, List<string> withNames)> requests = [];
            bool pairs = replace.ValueKind == JsonValueKind.Array && replace.EnumerateArray().Any(el => el.ValueKind == JsonValueKind.Object);
            if (pairs)
            {
                foreach (JsonElement el in replace.EnumerateArray())
                {
                    if (el.ValueKind != JsonValueKind.Object) throw new JsonRpcException("E_INVALID_PARAMS", "'replace' must either be a list of names or a list of { original, with } pairs, not a mixture.");
                    string original = RequireString(el, "original");
                    JsonElement with = RequireProperty(el, "with");
                    requests.Add((original, IterateSelector<IGeoObject>(with).ToList(), AllNames(with).ToList()));
                }
            }
            else
            {
                foreach (string name in AllNames(replace))
                {
                    if (!namedItems.TryGetValue(name, out object? item) || item == null) throw NamedItemNotFound(name);
                    requests.Add((name, GeoObjectsOfItem(item), [name]));
                }
            }
            // validate and pair originals with their replacements
            List<(IGeoObject original, List<IGeoObject> replacements)> work = [];
            foreach (var (original, with, _) in requests)
            {
                List<IGeoObject>? originals = GetDocumentOrigin(original);
                if (originals == null)
                    throw new JsonRpcException("E_INVALID_PARAMS", $"'{original}' has no document origin: only items copied from the user's selection (document.get_selection with 'store', or workspace.select with a uiSelection selector) and results stored under their name can replace a document object. Use 'add' for new objects.");
                if (with.Count == 0)
                    throw new JsonRpcException("E_INVALID_PARAMS", $"Nothing to replace '{original}' with: the replacement holds no geometric object.");
                foreach (IGeoObject orig in originals)
                {
                    if (orig.Owner != model)
                        throw new JsonRpcException("E_REF_GONE", $"The document object '{original}' was copied from is no longer in the document (it was removed or replaced meanwhile).");
                }
                if (originals.Count == with.Count)
                {
                    for (int i = 0; i < originals.Count; i++) work.Add((originals[i], [with[i]]));
                }
                else if (originals.Count == 1)
                {
                    work.Add((originals[0], with));
                }
                else
                {
                    throw new JsonRpcException("E_INVALID_PARAMS", $"'{original}' was copied from {originals.Count} document objects but is to be replaced by {with.Count} objects; the assignment is ambiguous. Replace them one by one with {{ original, with }} pairs.");
                }
            }
            // apply
            foreach (var (original, replacements) in work)
            {
                bool keepOriginal = replacements.Contains(original); // modified in place after an earlier replace
                if (!keepOriginal) model.Remove(original);
                for (int i = 0; i < replacements.Count; i++)
                {
                    IGeoObject repl = replacements[i];
                    if (repl == original) continue;
                    if (original.Layer != null) repl.Layer = original.Layer;
                    if (repl.Style == null && original.Style != null) repl.Style = original.Style;
                    string? originalName = original switch { Solid sld => sld.Name, Shell sh => sh.Name, _ => null };
                    if (!string.IsNullOrEmpty(originalName))
                    {
                        string replName = replacements.Count == 1 ? originalName : $"{originalName}_{i}";
                        if (repl is Solid rs) rs.Name = replName;
                        else if (repl is Shell rsh) rsh.Name = replName;
                    }
                    model.Add(repl);
                }
            }
            // the replacements are the document objects now: a further modification can replace them again
            JsonArray replaced = new JsonArray();
            foreach (var (original, with, withNames) in requests)
            {
                if (withNames.Count == 1) documentOrigins[withNames[0]] = with;
                if (!withNames.Contains(original)) documentOrigins.Remove(original);
                JsonArray names = new JsonArray();
                foreach (string n in withNames) names.Add(n);
                replaced.Add(new JsonObject { ["original"] = original, ["with"] = names });
            }
            return replaced;
        }

        #endregion

        #region Sketch and profile operations

        private void SketchCreateImpl(Plane plane, string? name)
        {
            Sketch sketch = new Sketch(plane);
            if (name != null) namedItems[name] = sketch;
        }

        private void SketchCreateOnFaceImpl(JsonElement face, GeoPoint origin, GeoVector xAxis, string? name)
        {
            List<Face> lf = IterateSelector<Face>(face).ToList();
            if (lf.Count == 0) throw new JsonRpcException(-32602, "No face found for SketchCreateOnFace.");
            GeoVector xdir = xAxis;
            GeoPoint2D uv = lf[0].PositionOf(origin);
            GeoVector normal = lf[0].Surface.GetNormal(uv);
            GeoVector ydir = xdir ^ normal;
            Sketch? sketch = new Sketch(new Plane(origin, xdir, ydir));
            if (name != null) namedItems[name] = sketch;
        }

        private void SketchAddArcImpl(Sketch sketch, GeoPoint2D center, double radius, double startAngleDeg, double sweepAngleDeg, GeoPoint2D start, GeoPoint2D end, GeoPoint2D middle, bool ccw, string name)
        {
            ICurve2D? curve = null;
            if (center.IsValid && !double.IsNaN(radius) && !double.IsNaN(startAngleDeg) && !double.IsNaN(sweepAngleDeg))
            {
                curve = new Arc2D(center, radius, Angle.Deg(startAngleDeg), SweepAngle.Deg(sweepAngleDeg));
            }
            else if (center.IsValid && start.IsValid && end.IsValid)
            {
                curve = new Arc2D(center, center | start, start, end, ccw);
            }
            else if (middle.IsValid && start.IsValid && end.IsValid)
            {   // quick and dirty: use the existin 3d construction of an arc and project it back to 2d
                Ellipse tmp = Ellipse.Construct();
                Plane pln = sketch.Plane;
                tmp.SetArc3Points(pln.ToGlobal(start), pln.ToGlobal(middle), pln.ToGlobal(end), pln);
                curve = tmp.GetProjectedCurve(pln);
            }

            if (curve != null)
            {
                sketch.Add(curve);
                if (name != null) namedItems[name] = curve;
            }
            else throw new JsonRpcException(-32602, "Invalid parameters for sketch.add_arc (or not implemented).");
        }

        private void SketchAddCircleImpl(Sketch sketch, GeoPoint2D center, double radius, double diameter, string name)
        {
            if (double.IsNaN(radius) && double.IsNaN(diameter))
                throw new JsonRpcException(-32602, "Circle must have either radius or diameter.");
            if (double.IsNaN(radius)) radius = diameter / 2.0;
            ICurve2D curve = new Circle2D(center, radius);
            sketch.Add(curve);
            if (name != null) namedItems[name] = curve;
        }

        private object? GetSketchPointOrGeometry(JsonElement item)
        {
            string? expr = null;
            if (item.ValueKind == JsonValueKind.String) expr = item.GetString();
            if (item.ValueKind == JsonValueKind.Object)
            {
                if (item.TryGetProperty("name", out var nameEl))
                {
                    if (nameEl.ValueKind == JsonValueKind.String) expr = nameEl.GetString();
                }
                if (item.TryGetProperty("expr", out var exprEl))
                {
                    if (exprEl.ValueKind == JsonValueKind.String) expr = exprEl.GetString();
                }
                if (expr != null) return Evaluator.Evaluate(expr, namedItems.Dict);
                if (item.TryGetProperty("x", out var xEl) && item.TryGetProperty("y", out var yEl))
                {
                    return RequirePoint2D(item); // everything managed there
                }
            }
            if (item.ValueKind == JsonValueKind.Array) return RequirePoint2D(item); // everything managed there
            return null;
        }

        private void SketchAddCircleByConstraintsImpl(Sketch sketch, JsonElement constraints, double radius, GeoPoint2D center, GeoPoint2D preferredCenter, double tolerance, string name, JsonElement capture)
        {
            if (constraints.ValueKind != JsonValueKind.Array) throw new JsonRpcException("E_INVALID_PARAMETER", "constaints must be an array.");
            List<object> constaintObjects = [];
            foreach (var item in constraints.EnumerateArray())
            {
                object? constr = GetSketchPointOrGeometry(item);
                if (constr == null) throw new JsonRpcException("E_INVALID_PARAMETER", "object constraints not recognized.");
                constaintObjects.Add(constr);
            }
            Circle2D? circle = null;
            if (constaintObjects.Count == 3)
            {   // three tangents, may be curves or points
                List<ICurve2D> lc = [];
                List<GeoPoint2D> lp = [];
                List<GeoPoint2D> touchpoints = [];
                for (int i = 0; i < constaintObjects.Count; i++)
                {
                    if (constaintObjects[i] is ICurve2D c2d) lc.Add(c2d);
                    if (constaintObjects[i] is GeoPoint2D p2d) lp.Add(p2d);
                }
                if (lc.Count == 1)
                {
                    lc.Add(new Circle2D(lp[0], 0.0));
                    lc.Add(new Circle2D(lp[1], 0.0));
                }
                if (lc.Count == 2)
                {
                    lc.Add(new Circle2D(lp[0], 0.0));
                }
                if (lc.Count == 3)
                {   // tangential to 3 curves
                    GeoPoint2D[] circlePoints = Curves2D.TangentCircle(lc[0], lc[1], lc[2], GeoPoint2D.Invalid, GeoPoint2D.Invalid, GeoPoint2D.Invalid);
                    // the result is quadruples: center, point on first curve ...
                    int ind = -1;
                    if (preferredCenter.IsValid)
                    {
                        double minDist = double.MaxValue;
                        for (int j = 0; j < circlePoints.Length; j += 4)
                        {
                            double d = circlePoints[j] | preferredCenter;
                            if (d < minDist)
                            {
                                minDist = d;
                                ind = j;
                            }
                        }
                    }
                    else if (circlePoints.Length > 0) ind = 0;
                    circle = new Circle2D(circlePoints[ind], circlePoints[ind + 1] | circlePoints[ind]);
                    touchpoints.AddRange([circlePoints[ind + 1], circlePoints[ind + 2], circlePoints[ind + 3]]);
                }
                if (lp.Count == 3)
                {
                    if (Geometry.CircleFit(lp[0], lp[1], lp[2], out GeoPoint2D cnt, out double r))
                    {
                        circle = new Circle2D(cnt, r);
                    }
                    touchpoints.AddRange(lp); // 
                }
                if (circle == null) throw new JsonRpcException("E_OPERATION_FAILED", "could not construct circle from constraints.");
                sketch.Add(circle);
                if (name != null) namedItems[name] = circle;
                string? centerName = GetOptionalString(capture, "center");
                string? touch0Name = GetOptionalString(capture, "touch0");
                string? touch1Name = GetOptionalString(capture, "touch1");
                string? touch2Name = GetOptionalString(capture, "touch2");
                if (centerName != null) namedItems[centerName] = circle.Center;
                if (touch0Name != null) namedItems[touch0Name] = touchpoints[0];
                if (touch1Name != null) namedItems[touch1Name] = touchpoints[1];
                if (touch2Name != null) namedItems[touch2Name] = touchpoints[2];
            }
        }

        private void SketchAddLineByConstraintsImpl(Sketch sketch, GeoPoint2D start, JsonElement target0, JsonElement target1, GeoPoint2D preferredStart, GeoPoint2D preferredEnd, double tolerance, string name)
        {
            throw new NotImplementedException();
        }

        private void SketchSetCurveEndpointsImpl(Sketch sketch, JsonElement curve, GeoPoint2D start, GeoPoint2D end, string direction, bool projectToCurve, bool copy, string name, JsonElement capture)
        {
            List<ICurve2D> ca = IterateSelector<ICurve2D>(curve).ToList(); // should only be one
            if (ca.Count != 1) throw new JsonRpcException("E_INVALID_PARAMETER", "curve must contain exactely one curve.");
            ICurve2D crv = ca[0];
            if (copy || name != null) crv = crv.Clone();
            if (crv is Line2D l)
            {
                if (projectToCurve)
                {
                    if (start.IsValid)
                    {
                        GeoPoint2D sp = Geometry.DropPL(start, l.StartPoint, l.EndPoint);
                        l.StartPoint = sp;
                    }
                    if (end.IsValid)
                    {
                        GeoPoint2D ep = Geometry.DropPL(end, l.StartPoint, l.EndPoint);
                        l.EndPoint = ep;
                    }
                }
                else
                {
                    if (start.IsValid) l.StartPoint = start;
                    if (end.IsValid) l.EndPoint = end;
                }
            }
            if (crv is Circle2D c2d) // which is both circle and arc
            {
                if (!(c2d is Arc2D a2d))
                {
                    if (direction == null) direction = "shortest";
                    if (!start.IsValid || !end.IsValid) throw new JsonRpcException("E_INVALID_PARAMETER", "bot start and end must be set to make an arc from a circle.");
                    if ((direction == "ccw" && c2d.Sweep < 0) || (direction == "cw" && c2d.Sweep > 0)) c2d.Reverse();

                    a2d = new Arc2D(c2d.Center, c2d.Radius, start, end, c2d.Sweep > 0);
                }
                else
                {
                    if (!start.IsValid) start = a2d.StartPoint;
                    if (!end.IsValid) end = a2d.EndPoint;
                    a2d = new Arc2D(c2d.Center, c2d.Radius, start, end, direction == "cw");
                }
                if (direction == "shortest")
                {
                    if (Math.Abs(a2d.SweepAngle) > Math.PI) a2d.Complement();
                }
                if (direction == "longest")
                {
                    if (Math.Abs(a2d.SweepAngle) < Math.PI) a2d.Complement();
                }
                crv = a2d;
            }
            if (!sketch.Curves.Contains(crv)) sketch.Add(crv);
            if (name != null) namedItems[name] = crv;
        }

        private void SketchAddEllipseImpl(Sketch sketch, GeoPoint2D center, double radiusMajor, double radiusMinor, double rotationDeg, string name)
        {
            double major = radiusMajor;
            double minor = radiusMajor;
            double rotation = rotationDeg;
            ModOp2D rot = ModOp2D.Rotate(center, SweepAngle.Deg(rotation));
            GeoVector2D majAxis = rot * (major * GeoVector2D.XAxis);
            GeoVector2D minAxis = rot * (minor * GeoVector2D.YAxis);
            ICurve2D curve = new Ellipse2D(center, majAxis, minAxis);
            sketch.Add(curve);
            if (name != null) namedItems[name] = curve;
        }

        private void SketchAddEllipseArcImpl(Sketch sketch, GeoPoint2D center, double radiusMajor, double radiusMinor, double rotationDeg, double startAngleDeg, double sweepAngleDeg, string name)
        {
            throw new NotImplementedException();
        }

        private void SketchAddLineImpl(Sketch sketch, GeoPoint2D start, GeoPoint2D end, string name)
        {
            ICurve2D curve = new Line2D(start, end);
            sketch.Add(curve);
            if (name != null) namedItems[name] = curve;
        }

        private void SketchAddNurbsImpl(Sketch sketch, int degree, JsonElement controlPointsEl, JsonElement throughPointsEl, JsonElement knotsEl, JsonElement weightsEl, bool isPeriodic, JsonElement approximation, string name)
        {
            BSpline2D? curve = null;
            if (approximation.ValueKind == JsonValueKind.Object && approximation.TryGetProperty("parameter", out var _) && approximation.TryGetProperty("pointExpr", out var _))
            {
                string parameter = RequireString(approximation, "parameter");
                JsonElement pointExpr = RequireProperty(approximation, "pointExpr");
                string? xExpr = null, yExpr = null;
                if (pointExpr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var xy in pointExpr.EnumerateArray())
                    {
                        if (xy.ValueKind == JsonValueKind.String)
                        {
                            if (xExpr == null) xExpr = xy.GetString();
                            else yExpr = xy.GetString();
                        }
                    }
                }
                else if (pointExpr.ValueKind == JsonValueKind.Object)
                {
                    xExpr = RequireString(pointExpr, "x");
                    yExpr = RequireString(pointExpr, "y");
                }
                if (xExpr == null || yExpr == null) throw new JsonRpcException("E_INVALID_PARAMS", $"Point must be defined as Expression depending on {parameter}");
                double tMin = RequireDouble(approximation, "tMin");
                double tMax = RequireDouble(approximation, "tMax");
                int minSamples = GetOptionalInteger(approximation, "minSamples", 4);
                int maxSamples = GetOptionalInteger(approximation, "maxSamples", 40);
                double tolerance = GetOptionalDouble(approximation, "tolerance", Precision.eps);
                namedItems.TryGetValue(parameter, out var oldValue);
                Func<double, GeoPoint2D> crv = (d) =>
                {
                    namedItems[parameter] = d;
                    double x = (double)Evaluator.Evaluate(xExpr, namedItems.Dict);
                    double y = (double)Evaluator.Evaluate(yExpr, namedItems.Dict);
                    return new GeoPoint2D(x, y);
                };
                // curve = BSpline2D.Approximate(crv, tolerance, tMin, tMax, maxSamples);
                // a problemhere: Approximate uses the parameters and the points. When crv has a different speed at the beginning and end
                // the resulting curve has bad conditions. We need an approximate without parameter synchronisation
                GeoPoint2D[] pnts = new GeoPoint2D[20];
                for (int i = 0; i < pnts.Length; i++)
                {
                    pnts[i] = crv(tMin + i * (tMax - tMin) / (pnts.Length - 1));
                }
                curve = new BSpline2D(pnts, 3, isPeriodic);
                if (oldValue == null) namedItems.Remove(parameter);
                else namedItems[parameter] = oldValue;
            }
            else if (throughPointsEl.ValueKind == JsonValueKind.Array)
            {
                List<GeoPoint2D> throughPoints = [];
                foreach (var pnt in throughPointsEl.EnumerateArray())
                {
                    throughPoints.Add(RequirePoint2D(pnt, null));
                }
                curve = new BSpline2D(throughPoints.ToArray(), degree, isPeriodic);
            }
            else if (controlPointsEl.ValueKind == JsonValueKind.Array)
            {
                curve = NurbsFromControlPoints(degree, controlPointsEl, knotsEl, weightsEl, isPeriodic);
            }
            else
            {
                throw new JsonRpcException("E_INVALID_PARAMS", "sketch.add_nurbs needs exactly one curve definition: "
                    + "'controlPoints', 'throughPoints' or 'approximation'.");
            }
            if (curve != null)
            {
                sketch.Add(curve);
                if (name != null) namedItems[name] = curve;
            }
        }

        /// <summary>
        /// Builds a NURBS curve from explicit control points. The toolset declares the knot vector in flat form -
        /// every knot written as often as its multiplicity, the way STEP and IGES do it - while
        /// <see cref="BSpline2D"/> wants the distinct knots plus a multiplicity vector, so the flat vector is
        /// compressed here: [0,0,0,1,1,2,2,3,3,4,4,4] becomes knots [0,1,2,3,4] with multiplicities [3,2,2,2,3].
        /// </summary>
        /// <param name="degree">the degree of the curve</param>
        /// <param name="controlPointsEl">the poles, at least degree+1 of them</param>
        /// <param name="knotsEl">the flat knot vector, or undefined for a uniform one</param>
        /// <param name="weightsEl">one weight per pole, or undefined for a non rational curve</param>
        /// <param name="isPeriodic">true for a curve that closes over its seam without a clamped end</param>
        private BSpline2D NurbsFromControlPoints(int degree, JsonElement controlPointsEl, JsonElement knotsEl,
                                                 JsonElement weightsEl, bool isPeriodic)
        {
            List<GeoPoint2D> poles = new List<GeoPoint2D>();
            foreach (JsonElement pole in controlPointsEl.EnumerateArray()) poles.Add(RequirePoint2D(pole, null));
            if (degree < 1) throw new JsonRpcException("E_INVALID_PARAMS", $"'degree' must be at least 1, not {degree}.");
            if (poles.Count < degree + 1)
                throw new JsonRpcException("E_INVALID_PARAMS", $"a NURBS of degree {degree} needs at least "
                    + $"{degree + 1} control points, {poles.Count} were given.");

            double[]? weights = null;
            if (weightsEl.ValueKind == JsonValueKind.Array)
            {
                List<double> given = new List<double>();
                foreach (JsonElement weight in weightsEl.EnumerateArray()) given.Add(RequireDouble(weight, null));
                if (given.Count != poles.Count)
                    throw new JsonRpcException("E_INVALID_PARAMS", $"there must be one weight per control point: "
                        + $"{poles.Count} control points, but {given.Count} weights.");
                for (int i = 0; i < given.Count; i++)
                    if (!(given[i] > 0.0) || double.IsInfinity(given[i]))
                        throw new JsonRpcException("E_INVALID_PARAMS", $"weights must be positive and finite, "
                            + $"'weights[{i}]' is {given[i]}.");
                weights = given.ToArray();
            }

            // A clamped curve needs poles + degree + 1 knots. A periodic one needs poles + 1: its knot vector
            // covers a single period, the last knot being the wrap of the first, and BSpline2D repeats it itself.
            int required = isPeriodic ? poles.Count + 1 : poles.Count + degree + 1;
            double[] flatKnots;
            if (knotsEl.ValueKind == JsonValueKind.Array)
            {
                List<double> given = new List<double>();
                foreach (JsonElement knot in knotsEl.EnumerateArray()) given.Add(RequireDouble(knot, null));
                if (given.Count != required)
                    throw new JsonRpcException("E_INVALID_PARAMS", $"a {(isPeriodic ? "periodic" : "clamped")} NURBS "
                        + $"of degree {degree} with {poles.Count} control points needs {required} knots, "
                        + $"{given.Count} were given.");
                for (int i = 1; i < given.Count; i++)
                    if (given[i] < given[i - 1])
                        throw new JsonRpcException("E_INVALID_PARAMS", $"the knot vector must not decrease, but "
                            + $"'knots[{i}]' is {given[i]} and 'knots[{i - 1}]' is {given[i - 1]}.");
                if (given[given.Count - 1] <= given[0])
                    throw new JsonRpcException("E_INVALID_PARAMS", "the knot vector must span a parameter range "
                        + "greater than zero.");
                flatKnots = given.ToArray();
            }
            else flatKnots = UniformKnots(degree, poles.Count, isPeriodic);

            CompressKnots(flatKnots, out double[] knots, out int[] multiplicities);
            return new BSpline2D(poles.ToArray(), weights, knots, multiplicities, degree, isPeriodic,
                                 flatKnots[0], flatKnots[flatKnots.Length - 1]);
        }

        /// <summary>
        /// The knot vector the kernel chooses when the call provides none: uniform, and clamped at both ends
        /// unless the curve is periodic, so that it starts at the first and ends at the last control point.
        /// </summary>
        private static double[] UniformKnots(int degree, int poleCount, bool isPeriodic)
        {
            List<double> flat = new List<double>();
            if (isPeriodic)
            {
                for (int i = 0; i <= poleCount; i++) flat.Add(i);
            }
            else
            {
                for (int i = 0; i <= degree; i++) flat.Add(0.0);
                for (int i = 1; i < poleCount - degree; i++) flat.Add(i);
                for (int i = 0; i <= degree; i++) flat.Add(poleCount - degree);
            }
            return flat.ToArray();
        }

        /// <summary>
        /// Splits a flat knot vector into the distinct knots and their multiplicities.
        /// </summary>
        private static void CompressKnots(double[] flatKnots, out double[] knots, out int[] multiplicities)
        {
            List<double> distinct = new List<double>();
            List<int> multiplicity = new List<int>();
            for (int i = 0; i < flatKnots.Length; i++)
            {
                if (distinct.Count > 0 && flatKnots[i] == distinct[distinct.Count - 1]) ++multiplicity[multiplicity.Count - 1];
                else
                {
                    distinct.Add(flatKnots[i]);
                    multiplicity.Add(1);
                }
            }
            knots = distinct.ToArray();
            multiplicities = multiplicity.ToArray();
        }

        private void SketchAddPolycurveImpl(Sketch sketch, JsonElement verticesEl, bool isClosed, string name)
        {
            if (verticesEl.ValueKind != JsonValueKind.Array)
                throw new JsonRpcException(-32602, "vertices must be array");

            List<(double x, double y, double b)> vertices = [];

            foreach (var seg in verticesEl.EnumerateArray())
            {
                double vx = RequireDouble(seg, "x");
                double vy = RequireDouble(seg, "y");
                double vb = GetOptionalDouble(seg, "b", 0.0);
                vertices.Add((vx, vy, vb));
            }

            List<ICurve2D> curves = [];
            for (int i = 0; i < vertices.Count; i++)
            {
                GeoPoint2D pn;

                if (i == vertices.Count - 1)
                {
                    if (!isClosed) continue;
                    pn = new GeoPoint2D(vertices[0].x, vertices[0].y);
                }
                else pn = new GeoPoint2D(vertices[i + 1].x, vertices[i + 1].y);
                GeoPoint2D pi = new GeoPoint2D(vertices[i].x, vertices[i].y);
                if (vertices[i].b == 0.0)
                {
                    curves.Add(new Line2D(pi, pn));
                }
                else
                {
                    GeoVector2D d = pn - pi;
                    double b = vertices[i].b;
                    double c = d.Length;
                    double r = Math.Abs(c * (1 + b * b) / (4 * b));
                    double h = c * (1 - b * b) / (4 * b);
                    GeoVector2D n = d.ToLeft();
                    GeoPoint2D center = new GeoPoint2D(pi, pn) + h / c * n;
                    // DXF semantics: bulge = tan(sweep/4), positive means counterclockwise.
                    // The sweep is taken from the bulge directly, so |b| > 1 yields a major arc
                    // (the sign of h only tells on which side of the chord the center lies).
                    curves.Add(new Arc2D(center, r, new Angle(pi, center), new SweepAngle(4.0 * Math.Atan(b))));
                }
            }
            ICurve2D curve = new Path2D(curves.ToArray());
            sketch.Add(curve);
            if (name != null) namedItems[name] = curve;
        }

        private void SketchAddRectangleImpl(Sketch sketch, double width, double height, double cornerRadius, GeoPoint2D center, double rotationDeg, string name)
        {
            ICurve2D curve;
            if (cornerRadius == 0)
                curve = Polyline2D.MakeRectangle(center, width, height, SweepAngle.Deg(rotationDeg));
            else
                curve = Path2D.CreateRoundedRectangle(center, width, height, cornerRadius, SweepAngle.Deg(rotationDeg));
            sketch.Add(curve);
            if (name != null) namedItems[name] = curve;
        }

        private void SketchAddRegularPolygonImpl(Sketch sketch, GeoPoint2D center, double innerRadius, double outerRadius, int sides, double rotationDeg, string name)
        {
            if (double.IsNaN(outerRadius) || outerRadius == 0.0) outerRadius = innerRadius / Math.Cos(Math.PI / sides);
            ICurve2D curve = Polyline2D.MakeRegularPolygon(center, outerRadius, rotationDeg * Math.PI / 180.0, sides);
            sketch.Add(curve);
            if (name != null) namedItems[name] = curve;
        }

        private void SketchAddSlotImpl(Sketch sketch, GeoPoint2D center, double length, double width, double rotationDeg, string name)
        {
            GeoVector2D dir = GeoVector2D.XAxis;
            if (!double.IsNaN(rotationDeg)) dir = GeoVector2D.FromAngle(Angle.Deg(rotationDeg));
            double radius = width / 2;
            GeoPoint2D startPoint = center - (length / 2 - radius) * dir;
            GeoPoint2D endPoint = center + (length / 2 - radius) * dir;
            Border lh = Border.MakeLongHole(startPoint, endPoint, radius, radius);
            Path2D curve = lh.AsPath();
            sketch.Add(curve);
            if (name != null) namedItems[name] = curve;
        }

        private void SketchAddSolidSectionImpl(Sketch sketch, JsonElement solid, bool merge, string? contours, string name)
        {
            List<Solid> solids = IterateSelector<Solid>(solid).ToList(); // should only be one
            List<ICurve> curves = [];
            foreach (Solid s in solids)
            {
                curves.AddRange(s.Shell.GetPlaneIntersection(new PlaneSurface(sketch.Plane)));
            }
            List<ICurve2D> curves2d = curves.Select(c => c.GetProjectedCurve(sketch.Plane)).ToList();
            CompoundShape cs = CompoundShape.CreateFromList(curves2d.ToArray(), Precision.eps, true, out _);
            if (cs == null) throw new JsonRpcException("E_OPERATION_FAILED", "The plane of the sketch does not cut the solid in closed contours.");
            switch (contours ?? "all")
            {
                case "all":
                    break;
                case "outer":
                    {   // the outer contours only: every region with its holes filled
                        CompoundShape outer = new CompoundShape();
                        foreach (SimpleShape ss in cs.SimpleShapes) outer = outer + new CompoundShape(new SimpleShape(ss.Outline));
                        cs = outer;
                    }
                    break;
                case "holes":
                    {   // the holes of the regions as filled regions of their own
                        CompoundShape holes = new CompoundShape();
                        foreach (SimpleShape ss in cs.SimpleShapes)
                        {
                            foreach (Border hole in ss.Holes) holes = holes + new CompoundShape(new SimpleShape(hole));
                        }
                        if (holes.Empty) throw new JsonRpcException("E_OPERATION_FAILED", "The section has no holes.");
                        cs = holes;
                    }
                    break;
                case "largestHole":
                    {   // only the hole with the largest area, e.g. the opening of a box whose rim also has screw holes
                        Border? largest = null;
                        foreach (SimpleShape ss in cs.SimpleShapes)
                        {
                            foreach (Border hole in ss.Holes) if (largest == null || hole.Area > largest.Area) largest = hole;
                        }
                        if (largest == null) throw new JsonRpcException("E_OPERATION_FAILED", "The section has no holes.");
                        cs = new CompoundShape(new SimpleShape(largest));
                    }
                    break;
                default:
                    throw new JsonRpcException("E_INVALID_PARAMS", $"Unknown value '{contours}' for contours. Valid values are: all, outer, holes, largestHole.");
            }
            sketch.Add(cs);
            if (name != null) namedItems[name] = cs;
        }

        private void SketchAddEdgesImpl(Sketch sketch, JsonElement edges, bool connect, string? name)
        {
            // faces and solids stand for all their edges
            List<Edge> selected = ExpandToType<Edge>(IterateSelector<object>(edges).ToList());
            List<ICurve2D> curves2d = [];
            HashSet<Edge> seen = new(ReferenceEqualityComparer.Instance);
            foreach (Edge edge in selected)
            {
                if (!seen.Add(edge) || edge.Curve3D == null) continue; // a pole has no curve
                ICurve2D? c2d = edge.Curve3D.GetProjectedCurve(sketch.Plane);
                if (c2d != null && c2d.Length > Precision.eps) curves2d.Add(c2d);
            }
            if (curves2d.Count == 0) throw new JsonRpcException("E_NOT_FOUND", "No edges to add to the sketch.");
            if (connect)
            {
                CompoundShape? cs = CompoundShape.CreateFromList(curves2d.ToArray(), Precision.eps, true, out _);
                if (cs == null || cs.Empty) throw new JsonRpcException("E_OPERATION_FAILED", "The projected edges do not form a closed contour.");
                sketch.Add(cs);
                if (name != null) namedItems[name] = cs;
            }
            else
            {
                foreach (ICurve2D c2d in curves2d) sketch.Add(c2d);
                if (name != null) namedItems[name] = curves2d;
            }
        }

        private void SketchAddTextImpl(Sketch sketch, string text, GeoPoint2D location, double height, JsonElement font, JsonElement horizontalAlign, JsonElement verticalAlign, double characterSpacing, double wordSpacing, string name)
        {
            string fontFamily = RequireString(font, "family");
            bool bold = GetOptionalBool(font, "bold", false);
            bool italic = GetOptionalBool(font, "italic", false);
            bool underline = GetOptionalBool(font, "underline", false);
            bool strikeout = GetOptionalBool(font, "strikeout", false);


            Text goText = Text.Construct();
            goText.TextString = text;
            goText.Font = fontFamily;
            goText.Location = GeoPoint.Origin;
            goText.LineDirection = GeoVector.XAxis;
            goText.GlyphDirection = GeoVector.YAxis;

            CompoundShape[] shapes = goText.GetShapes();
            List<CompoundShape> res = [];
            for (int i = 0; i < shapes.Length; i++)
            {
                CompoundShape cs = shapes[i].GetModified(ModOp2D.Translate(location.x, location.y) * ModOp2D.Scale(height));
                res.Add(cs);
                sketch.Add(cs);
            }
            if (name != null) namedItems[name] = res;

        }

        private void SketchBooleanImpl(Sketch sketch, string op, JsonElement inputs, JsonElement subtract, string? name)
        {
            CompoundShape? result = null;
            List<CompoundShape> inputshapes = IterateSelector<CompoundShape>(inputs).ToList();
            List<ICurve2D> inputcurves = IterateSelector<ICurve2D>(inputs).ToList();
            for (int i = 0; i < inputcurves.Count; i++)
            {
                if (inputcurves[i].IsClosed)
                {
                    inputshapes.Add(new CompoundShape(new SimpleShape(new Border(inputcurves[i]))));
                }
            }
            List<CompoundShape> subtractshapes = [];
            if (subtract.ValueKind != JsonValueKind.Undefined)
            {
                subtractshapes = IterateSelector<CompoundShape>(subtract).ToList();
                List<ICurve2D> subtractcurves = IterateSelector<ICurve2D>(subtract).ToList();
                for (int i = 0; i < subtractcurves.Count; i++)
                {
                    if (subtractcurves[i].IsClosed)
                    {
                        subtractshapes.Add(new CompoundShape(new SimpleShape(new Border(subtractcurves[i]))));
                    }
                }
            }
            switch (op)
            {
                case "union":
                case "unite":
                    {
                        if (inputshapes.Count < 2) throw new JsonRpcException(-32602, "We need at least 2 shapes for union.");
                        result = inputshapes[0];
                        for (int i = 1; i < inputshapes.Count; i++)
                        {
                            result = CompoundShape.Union(result, inputshapes[i]);
                        }
                    }
                    break;
                case "intersect":
                    {
                        if (inputshapes.Count < 2) throw new JsonRpcException(-32602, "We need at least 2 shapes for intersection.");
                        result = inputshapes[0];
                        for (int i = 1; i < inputshapes.Count; i++)
                        {
                            result = CompoundShape.Intersection(result, inputshapes[i]);
                        }
                    }
                    break;
                case "subtract":
                case "difference":
                    {
                        if (inputshapes.Count != 1) throw new JsonRpcException(-32602, "We need at least 1 shape to subtract from.");
                        if (subtractshapes.Count < 1) throw new JsonRpcException(-32602, "We need at least 1 shape to subtract with.");
                        result = inputshapes[0];
                        for (int i = 0; i < subtractshapes.Count; i++)
                        {
                            result = CompoundShape.Difference(result, subtractshapes[i]);
                        }
                    }
                    break;
                default:
                    throw new JsonRpcException(-32601, $"Unknown sketch boolean operation '{op}'");
            }

            if (name != null && result != null)
            {
                result.UserData.Add("MCPServer.Sketch", sketch);
                StoreNamed(name, result);
            }

        }

        private ICurve2D ConnectToSinglePath(HashSet<ICurve2D> curves, double eps = 1e-8)
        {
            if (curves == null) throw new ArgumentNullException(nameof(curves));
            if (curves.Count == 0) throw new ArgumentException("Keine Kurven vorhanden.", nameof(curves));

            // Nicht direkt im HashSet arbeiten, falls Reverse() den Hash beeinflusst
            List<ICurve2D> work = curves.ToList();
            curves.Clear();

            while (work.Count > 1)
            {
                double bestDist = double.MaxValue;
                int bestI = -1;
                int bestJ = -1;
                int bestMode = -1;

                for (int i = 0; i < work.Count; i++)
                {
                    for (int j = i + 1; j < work.Count; j++)
                    {
                        ICurve2D a = work[i];
                        ICurve2D b = work[j];

                        Check(a.EndPoint, b.StartPoint, 0); // a -> b
                        Check(a.EndPoint, b.EndPoint, 1); // a -> reverse(b)
                        Check(a.StartPoint, b.StartPoint, 2); // reverse(a) -> b
                        Check(a.StartPoint, b.EndPoint, 3); // reverse(a) -> reverse(b)

                        void Check(GeoPoint2D p1, GeoPoint2D p2, int mode)
                        {
                            double d = p1 | p2;
                            if (d < bestDist)
                            {
                                bestDist = d;
                                bestI = i;
                                bestJ = j;
                                bestMode = mode;
                            }
                        }
                    }
                }

                ICurve2D first = work[bestI];
                ICurve2D second = work[bestJ];

                switch (bestMode)
                {
                    case 0:
                        // first.End -> second.Start
                        break;

                    case 1:
                        // first.End -> second.End
                        second.Reverse();
                        break;

                    case 2:
                        // first.Start -> second.Start
                        first.Reverse();
                        break;

                    case 3:
                        // first.Start -> second.End
                        first.Reverse();
                        second.Reverse();
                        break;
                }

                List<ICurve2D> parts = new List<ICurve2D>();
                parts.Add(first);

                if ((first.EndPoint | second.StartPoint) > eps)
                {
                    parts.Add(new Line2D(first.EndPoint, second.StartPoint));
                }

                parts.Add(second);

                ICurve2D combined = new Path2D(parts.ToArray());

                // Wichtig: höheren Index zuerst entfernen
                if (bestI > bestJ)
                {
                    work.RemoveAt(bestI);
                    work.RemoveAt(bestJ);
                }
                else
                {
                    work.RemoveAt(bestJ);
                    work.RemoveAt(bestI);
                }

                work.Add(combined);
            }

            curves.Add(work[0]);
            return work[0];
        }

        private void SketchConnectImpl(Sketch sketch, JsonElement entities, double precision, bool closeGaps, string name)
        {
            // without 'sketchGeometry' the open curves of the sketch, as the schema says: closed ones need no connecting
            List<ICurve2D> toConnect = entities.ValueKind == JsonValueKind.Undefined && sketch != null
                ? sketch.Curves.Where(c => !c.IsClosed).ToList()
                : IterateSelector<ICurve2D>(entities).ToList();
            if (toConnect.Count < 2) throw new JsonRpcException(-32602, "We need at least 2 curves to connect.");
            Reduce2D r2d = new Reduce2D();
            r2d.OutputMode = Reduce2D.Mode.Paths;
            r2d.Add(toConnect.ToArray());
            ICurve2D[] reduced = r2d.Reduced;
            if (closeGaps)
            {
                ICurve2D c2d = ConnectToSinglePath(new HashSet<ICurve2D>(reduced), precision);
                if (!c2d.IsClosed)
                {
                    c2d = new Path2D(new ICurve2D[] { c2d, new Line2D(c2d.EndPoint, c2d.StartPoint) });
                }
                reduced = new ICurve2D[] { c2d };
            }
            if (name != null) namedItems[name] = reduced.ToList();
            if (sketch != null)
            {
                foreach (ICurve2D c in reduced)
                {
                    sketch.Add(c);
                }
            }
        }

        private void ProfileFromRegionsImpl(JsonElement regions, string? name)
        {   // regins are for extracting. There is no difference between CompoundShapes from a sketch and a region.
            // Maybe we should connect open curves.
            List<CompoundShape> inputshapes = new List<CompoundShape>();
            if (regions.ValueKind == JsonValueKind.Array)
            {
                foreach (var inp in regions.EnumerateArray())
                {
                    object obj = ResolveObjectRef(inp);
                    if (obj != null)
                    {
                        if (obj is ICurve2D c2d && c2d.IsClosed)
                        {
                            Border bdr = new Border(c2d);
                            CompoundShape cs = new CompoundShape(new SimpleShape(new Border(c2d)));
                            cs.UserData.Add("MCPServer.Sketch", c2d.UserData["MCPServer.Sketch"]);
                            inputshapes.Add(cs);
                        }
                        else if (obj is CompoundShape cs)
                        {
                            inputshapes.Add(cs);
                        }
                        else throw new JsonRpcException(-32602, "All regions must be closed shapes.");
                    }
                    else throw new JsonRpcException(-32602, "All regions must be sketch shapes.");
                }
            }
            if (name != null) namedItems[name] = inputshapes;
        }

        private List<SimpleShape> GetProfiles(JsonElement profile, out Sketch? sketch)
        {
            List<object> profiles = IterateSelector<object>(profile).ToList(); // should return a single sketch or a compoundShape or a closed curve
            sketch = null;
            List<SimpleShape> simpleShapes = new List<SimpleShape>();
            foreach (object obj in profiles)
            {
                if (obj is Sketch ps)
                {
                    sketch = ps;
                    CompoundShape? pcs = sketch.GetCompoundShape();
                    if (pcs != null) simpleShapes.AddRange(pcs.SimpleShapes);
                }
                else if (obj is CompoundShape cs)
                {
                    sketch = cs.UserData["MCPServer.Sketch"] as Sketch;
                    simpleShapes.AddRange(cs.SimpleShapes);
                }
                else if (obj is List<CompoundShape> cslist)
                {
                    for (int i = 0; i < cslist.Count; i++)
                    {
                        if (sketch == null) sketch = cslist[i].UserData["MCPServer.Sketch"] as Sketch;
                        foreach (SimpleShape simpleShape in cslist[i].SimpleShapes)
                        {
                            simpleShapes.Add(simpleShape);
                        }
                    }
                }
                else if (obj is ICurve2D c2d && c2d.IsClosed)
                {
                    if (sketch == null) sketch = c2d.UserData["MCPServer.Sketch"] as Sketch;
                    simpleShapes.Add(new SimpleShape(new Border(c2d)));
                }
                else throw new JsonRpcException(-32602, "Profile must be a sketch shape.");
            }
            return simpleShapes;
        }

        List<ICurve> GetSketchCurves(JsonElement selector)
        {
            List<CompoundShape> lcs = IterateSelector<CompoundShape>(selector).ToList();
            List<ICurve2D> lc2 = IterateSelector<ICurve2D>(selector).ToList();
            List<ICurve> res = [];
            if (lc2.Count > 0)
            {
                Sketch? sketch = lc2[0].UserData["MCPServer.Sketch"] as Sketch;
                if (sketch == null) throw new JsonRpcException("E_INTERNAL_ERROR", "No sketch assoziated with curve.");

                Reduce2D r2d = new Reduce2D();
                r2d.Add(lc2.ToArray());
                r2d.OutputMode = Reduce2D.Mode.Paths;
                foreach (ICurve2D curve2D in r2d.Reduced)
                {
                    ICurve? toAdd = curve2D.MakeGeoObject(sketch.Plane) as ICurve;
                    if (toAdd != null) res.Add(toAdd);
                }
            }
            if (lcs.Count > 0)
            {
                Sketch? sketch = lcs[0].UserData["MCPServer.Sketch"] as Sketch;
                if (sketch == null) throw new JsonRpcException("E_INTERNAL_ERROR", "No sketch assoziated with profile.");
                foreach (CompoundShape cs in lcs)
                {
                    res.AddRange(cs.MakePaths(sketch.Plane));
                }
            }
            return res;
        }

        private void PatternCircularSketchImpl(Sketch sketch, JsonElement entities, GeoPoint2D center, int count, double angle, bool merge, string name, bool nameWithSuffix)
        {
            // only implemented for closed shapes for now, which we convert to CompoundShape for easier boolean operations. We can add support for open curves later if needed.
            List<CompoundShape> inputshapes = new List<CompoundShape>();
            if (entities.ValueKind == JsonValueKind.Array)
            {
                foreach (var inp in entities.EnumerateArray())
                {
                    object obj = ResolveObjectRef(inp);
                    if (obj != null)
                    {
                        foreach (object oo in IterateListOrSingleObject(obj))
                        {
                            if (oo is ICurve2D c2d && c2d.IsClosed)
                            {
                                Border bdr = new Border(c2d);
                                inputshapes.Add(new CompoundShape(new SimpleShape(new Border(c2d))));
                            }
                            else if (oo is CompoundShape cs)
                            {
                                cs.UserData.Add("MCPServer.Sketch", sketch);
                                inputshapes.Add(cs);
                            }
                            else throw new JsonRpcException(-32602, "All inputs must be closed shapes.");
                        }
                    }
                    else throw new JsonRpcException(-32602, "All inputs must be sketch shapes.");
                }
            }
            List<CompoundShape> resultshapes = new List<CompoundShape>();
            if (double.IsNaN(angle)) angle = 360;
            SweepAngle angleStep = SweepAngle.Deg(angle / count);
            ModOp2D rot = ModOp2D.Rotate(center, angleStep);
            resultshapes.AddRange(inputshapes); // first not rotatet
            for (int i = 1; i < count; i++)
            {
                List<CompoundShape> newshapes = new List<CompoundShape>();
                foreach (var s in inputshapes)
                {
                    CompoundShape copy = s.GetModified(rot);
                    newshapes.Add(copy);
                }
                inputshapes = newshapes; // already rotated for next iteration
                resultshapes.AddRange(newshapes);
            }
            if (merge)
            {
                CompoundShape? merged = null;
                foreach (var s in resultshapes)
                {
                    if (merged == null) merged = s;
                    else merged = CompoundShape.Union(merged, s);
                }
                if (name != null && merged != null) StoreNamed(name, merged);
                if (merged != null) sketch.Add(merged);
            }
            else
            {
                foreach (var s in resultshapes) sketch.Add(s);
                if (name != null) StoreNamed(name, resultshapes); // a List of CompoundShape
            }
        }

        private void SketchRoundVerticesImpl(Sketch? sketch, JsonElement entity, double radius, JsonElement nearPoints, JsonElement indices, double tolerance, string name)
        {
            if (nearPoints.ValueKind == JsonValueKind.Undefined || indices.ValueKind == JsonValueKind.Undefined)
            {
                throw new NotImplementedException("Vertex selection for sketch.round_vertices not implemented.");
            }
            List<object> entities = IterateObjectRefs(entity).ToList();
            if (entities.Count == 0 && sketch != null)
            {
                entities.Add(sketch.Curves);
                entities.Add(sketch.Shapes);
            }
            if (entities.Count == 0) throw new JsonRpcException("E_INVALID_PARAMS", "No entities provided for rounding edges.");
            for (int i = 0; i < entities.Count; i++)
            {
                Path2D? p2d = null;
                CompoundShape? cs = null;
                (string name, int index)? location = null;
                if (entities[i] is Path2D ep2d)
                {
                    if (sketch == null) sketch = ep2d.UserData["MCPServer.Sketch"] as Sketch;
                    location = FindNameAndIndex(ep2d);
                    p2d = ep2d;
                }
                else if (entities[i] is ICurve2D c2d)
                {
                    if (sketch == null) sketch = c2d.UserData["MCPServer.Sketch"] as Sketch;
                    location = FindNameAndIndex(c2d);
                    p2d = new Path2D([c2d]);
                }
                else if (entities[i] is CompoundShape ecs)
                {
                    if (sketch == null) sketch = ecs.UserData["MCPServer.Sketch"] as Sketch;
                    location = FindNameAndIndex(ecs);
                    throw new NotImplementedException("round vertices of sketch shape");
                }
                if (p2d != null)
                {
                    Path2D rounded = p2d.RoundVertices(radius);
                    if (rounded != null)
                    {
                        rounded.UserData.Add("MCPServer.Sketch", sketch);
                        StoreRoundedEntity(rounded, name, location);
                    }
                }
                if (cs != null)
                {
                    CompoundShape rounded = cs.RoundVertices(radius);
                    if (rounded != null)
                    {
                        rounded.UserData.Add("MCPServer.Sketch", sketch);
                        StoreRoundedEntity(rounded, name, location);
                    }
                }
            }

        }

        /// <summary>
        /// Stores a rounded sketch entity: under the requested name, or - following the "no name means
        /// the original is replaced" rule - back at the workspace location the source came from.
        /// </summary>
        private void StoreRoundedEntity(object rounded, string? name, (string name, int index)? location)
        {
            if (!string.IsNullOrEmpty(name)) namedItems[name] = rounded;
            else if (location != null) StoreAt(location.Value, rounded);
            else AddCallWarning("A rounded entity could not be stored: its source is not a named workspace item, and no 'name' was given to store the result under.");
        }

        private void PatternGridSketchImpl(Sketch sketch, JsonElement entities, int countX, int countY, JsonElement stepX, JsonElement stepY, bool merge, string name, bool nameWithSuffix)
        {
            throw new NotImplementedException();
        }

        private void SketchOffsetImpl(Sketch sketch, JsonElement sketchGeometry, double distance, string joinType, double miterLimit, bool makeRegion, string capType, string name)
        {
            object? pathOrShape = null;
            // a name (NameRef in the schema), a list of names or a {"name": ...} object
            if (sketchGeometry.ValueKind == JsonValueKind.Object || sketchGeometry.ValueKind == JsonValueKind.String || sketchGeometry.ValueKind == JsonValueKind.Array)
            {
                List<CompoundShape> inputshapes = IterateSelector<CompoundShape>(sketchGeometry).ToList();
                List<ICurve2D> inputcurves = IterateSelector<ICurve2D>(sketchGeometry).ToList();
                if (inputshapes.Count > 0)
                {
                    pathOrShape = inputshapes[0];
                }
                else if (inputcurves.Count > 0) pathOrShape = inputcurves[0];
            }
            else
            {   // from sketch
                if (sketch.Shapes.Count > 0) { pathOrShape = sketch.Shapes[0]; }
                else if (sketch.Curves.Count > 0)
                {
                    if (sketch.Curves.Count == 1) pathOrShape = sketch.Curves[0];
                }
                else if (sketch.Curves.Count > 1)
                {
                    // combine all curves to a path?
                }
            }
            if (pathOrShape == null) throw new JsonRpcException("E_INVALID_PARAMS", "No input found to offset.");
            if (double.IsNaN(miterLimit)) miterLimit = Math.PI;
            object? result = null;
            if (pathOrShape is ICurve2D c2d)
            {
                result = c2d.Parallel(distance, true, Precision.eps, miterLimit);
                if (makeRegion && !c2d.IsClosed && result is ICurve2D rc2d)
                {
                    rc2d.Reverse();
                    Border bdr = new Border([c2d, new Line2D(c2d.EndPoint, rc2d.StartPoint), rc2d, new Line2D(rc2d.EndPoint, c2d.StartPoint)], true, true);
                    result = new CompoundShape(new SimpleShape(bdr));
                }
            }
            else if (pathOrShape is CompoundShape cs)
            {
                // Shrink takes a positive distance (a negative one expands), so negate it for inward offsets
                if (distance > 0) result = cs.Expand(distance);
                else result = cs.Shrink(-distance);
            }
            if (result == null) throw new JsonRpcException("E_OPERATION_FAILED", "Failed to calculate offset.");
            if (name != null) namedItems[name] = result;
            if (result != null)
            {
                if (result is ICurve2D ic2d) sketch.Add(ic2d);
                if (result is CompoundShape cs) sketch.Add(cs);
            }
        }

        private void SketchGetVerticesImpl(Sketch sketch, JsonElement sketchGeometry, string name, bool suffix, bool includeEndpoints, bool unique, double tolerance)
        {
            throw new NotImplementedException();
        }

        private void SketchPerpendicularThroughImpl(Sketch sketch, JsonElement curve, GeoPoint2D point, double length, string name)
        {
            List<ICurve2D> curves = IterateSelector<ICurve2D>(curve).ToList(); // should only be one
            if (curves.Count != 1) throw new JsonRpcException("E_INVALID_PARAMS", "There must be exactly one curve in 'curve'.");
            GeoPoint2D[] ftpts = curves[0].PerpendicularFoot(point);
            if (ftpts.Length == 0) throw new JsonRpcException("E_OPERATION_FAILED", "Failed to find foot point.");
            GeoPoint2D ftpt = ftpts.MinBy(f => f | point); // in case there are multiple foot points, we take the one closest to the given point);
            GeoVector2D dir = ftpt - point;
            if (dir.IsNullVector()) dir = curves[0].DirectionAt(curves[0].PositionOf(ftpt)).Normalized.ToLeft();
            Line2D nl = new Line2D(ftpt, ftpt + length * dir.Normalized);
            sketch.Add(nl);
            if (name != null) namedItems[name] = nl;
        }

        private void SketchFootPointOnCurveImpl(Sketch sketch, GeoPoint2D point, JsonElement curve, string mode, bool clamp, string name, JsonElement captured)
        {
            List<ICurve2D> c = IterateSelector<ICurve2D>(curve).ToList(); // should only be one
            if (c.Count != 1) throw new JsonRpcException("E_INVALID_PARAMS", "There must be exactly one curve in 'curve'.");
            GeoPoint2D[] ftpts = c[0].PerpendicularFoot(point);
            if (ftpts.Length == 0) throw new JsonRpcException("E_OPERATION_FAILED", "Failed to find foot point.");
            GeoPoint2D ftpt = ftpts.MinBy(f => f | point); // in case there are multiple foot points, we take the one closest to the given point);
            if (name != null) namedItems[name] = ftpt;
        }

        private void SketchIntersectionsImpl(Sketch sketch, JsonElement a, JsonElement b, string mode, double tolerance, string name, bool suffix)
        {
            List<ICurve2D> ca = IterateSelector<ICurve2D>(a).ToList(); // should only be one
            List<ICurve2D> cb = IterateSelector<ICurve2D>(b).ToList(); // should only be one
            if (ca.Count != 1 || cb.Count != 1) throw new JsonRpcException("E_INVALID_PARAMS", "There must be exactly one curve in 'a' and one curve in 'b'.");
            GeoPoint2DWithParameter[] ips = ca[0].Intersect(cb[0]);
            if (ips == null || ips.Length == 0) throw new JsonRpcException("E_OPERATION_FAILED", "Failed to find intersection points.");
            List<GeoPoint2D> points = ips.Select(ip => ip.p).ToList();
            if (name != null)
            {
                if (points.Count == 1)
                {
                    namedItems[name] = points[0];
                }
                else
                {
                    if (suffix)
                    {
                        for (int i = 0; i < points.Count; i++)
                        {
                            namedItems[$"{name}_{i}"] = points[i];
                        }
                    }
                    namedItems[name] = points;
                }
            }
        }

        private void SketchAngleBisectorImpl(Sketch sketch, JsonElement a, JsonElement b, string which, GeoPoint2D at, double length, string name)
        {
            List<Line2D> linea = IterateSelector<Line2D>(a).ToList(); // should only be one
            List<Line2D> lineb = IterateSelector<Line2D>(b).ToList(); // should only be one
            if (linea.Count != 1 || lineb.Count != 1) throw new JsonRpcException("E_INVALID_PARAMS", "There must be one line in a and one line in b.");
            if (!Geometry.IntersectLL(linea[0].StartPoint, linea[0].StartDirection, lineb[0].StartPoint, lineb[0].StartDirection, out GeoPoint2D intersectionPoint)) throw new JsonRpcException("E_INVALID_PARAMS", "The lines don't intersect.");

            GeoVector2D dir1 = linea[0].StartDirection.Normalized + lineb[0].StartDirection.Normalized;
            GeoVector2D dir2 = linea[0].StartDirection.Normalized - lineb[0].StartDirection.Normalized;
            GeoVector2D dir = GeoVector2D.NullVector;
            if (which != null)
            {
                switch (which)
                {
                    case "acute":
                    case "inner":
                        dir = dir1.Length < dir2.Length ? dir2.Normalized : dir1.Normalized;
                        break;
                    case "obtuse":
                    case "outer":
                        dir = dir1.Length > dir2.Length ? dir2.Normalized : dir1.Normalized;
                        break;
                    case "ccw":
                        dir = GeoVector2D.Orientation(dir, dir2) > 0 ? dir1.Normalized : dir2.Normalized;
                        break;
                    case "cw":
                        dir = GeoVector2D.Orientation(dir, dir2) < 0 ? dir1.Normalized : dir2.Normalized;
                        break;
                }
            }

            Line2D res = new Line2D(intersectionPoint, intersectionPoint + length * dir);
            sketch.Add(res);
            if (name != null) namedItems[name] = res;

        }

        public class Sketch : IJsonSerialize
        {
            Plane plane;
            List<ICurve2D> curves = [];
            List<CompoundShape> shapes = [];

            public Sketch(Plane plane)
            {
                this.plane = plane;
            }
            public void Add(ICurve2D curve)
            {
                curve.UserData.Add("MCPServer.Sketch", this);
                curves.Add(curve);
            }

            public void Add(CompoundShape shape)
            {
                shape.UserData.Add("MCPServer.Sketch", this);
                shapes.Add(shape);
            }

            internal CompoundShape? GetCompoundShape()
            {
                if (curves.Count == 0 && shapes.Count == 1) return shapes[0];
                if (curves.Count == 0 && shapes.Count == 0) return null;
                if (shapes.Count > 0)
                {   // we must somhow combine the compound shapes 
                    CompoundShape? shape = shapes[0];
                    for (int i = 1; i < shapes.Count; i++)
                    {
                        shape = CompoundShape.Union(shape, shapes[i]);
                    }
                    shape.UserData.Add("MCPServer.Sketch", this);
                    return shape;
                }
                if (curves.Count == 1 && curves[0].IsClosed && shapes.Count == 0) return new CompoundShape(new SimpleShape(new Border(curves[0])));
                if (curves.Count > 1)
                {
                    List<SimpleShape> simpleShapes = new List<SimpleShape>();
                    for (int i = 0; i < curves.Count; i++)
                    {
                        if (curves[i].IsClosed) simpleShapes.Add(new SimpleShape(new Border(curves[i])));
                    }
                    // we should check all SimpleShapes against each other.
                    // but for now, quick and dirty
                    simpleShapes.Sort((a, b) => b.Area.CompareTo(a.Area));
                    CompoundShape? res = null;
                    for (int i = 0; i < simpleShapes.Count; i++)
                    {
                        if (simpleShapes[i] == null) continue;
                        CompoundShape cs = new CompoundShape(simpleShapes[i]);
                        for (int j = i + 1; j < simpleShapes.Count; j++)
                        {
                            if (simpleShapes[j] == null) continue;
                            if (SimpleShape.GetPosition(simpleShapes[i], simpleShapes[j]) == SimpleShape.Position.firstcontainscecond)
                            {
                                cs = CompoundShape.Difference(cs, new CompoundShape(simpleShapes[j]));
                                simpleShapes[j] = null; // mark as used
                            }
                        }
                        if (res == null) res = cs;
                        else res = CompoundShape.Union(res, cs);
                    }
                    res.UserData.Add("MCPServer.Sketch", this);
                    return res;
                }
                return null;
            }

            protected Sketch() { } // for IJsonSerialize
            public void GetObjectData(IJsonWriteData data)
            {
                data.AddProperty("Plane", plane);
                data.AddProperty("Curves", curves);
                data.AddProperty("Shapes", shapes);
            }

            public void SetObjectData(IJsonReadData data)
            {
                plane = data.GetProperty<Plane>("Plane");
                curves = data.GetProperty<List<ICurve2D>>("Curves");
                shapes = data.GetProperty<List<CompoundShape>>("Shapes");
            }

            public Plane Plane => plane;
            public List<ICurve2D> Curves => curves;
            public List<CompoundShape> Shapes => shapes;
        }

        #endregion

        #region Solid, surface and feature operations

        private void SolidExtrudeImpl(JsonElement profile, double length, GeoVector direction, double offset, string? name, JsonElement capture)
        {
            List<SimpleShape> simpleShapes = GetProfiles(profile, out Sketch? sketch);

            if (sketch != null)
            {
                string? startEdges = GetOptionalString(capture, "startEdges");
                string? endEdges = GetOptionalString(capture, "endEdges");
                string? startFace = GetOptionalString(capture, "startFace");
                string? endFace = GetOptionalString(capture, "endFace");
                List<Solid> solids = new List<Solid>();
                PlaneSurface ps = new PlaneSurface(sketch.Plane);
                GeoVector dir = direction.IsValid() ? direction : ps.Normal.Normalized;
                dir.Length = length;
                for (int i = 0; i < simpleShapes.Count; i++)
                {
                    Face face = Face.MakeFace(ps, simpleShapes[i]);
                    if (face != null)
                    {
                        if (offset != 0.0) face.Modify(ModOp.Translate(offset * dir.Normalized));
                        Solid? sld = Make3D.Extrude(face, dir, null) as Solid;
                        if (sld != null)
                        {
                            if (startEdges != null || startFace != null)
                            {
                                GeoPoint2D point2dOnFace = face.Area.GetSomeInnerPoint();
                                GeoPoint point3dOnFace = face.Surface.PointAt(point2dOnFace);
                                Face startFaceOfExtrusion = sld.FindFace(point3dOnFace);
                                if (!string.IsNullOrEmpty(startFace))
                                {
                                    namedItems[startFace] = startFaceOfExtrusion;
                                }
                                if (!string.IsNullOrEmpty(startEdges))
                                {
                                    namedItems[startEdges] = new List<Edge>(startFaceOfExtrusion.Edges); ;
                                }
                            }
                            if (endEdges != null || endFace != null)
                            {
                                GeoPoint2D point2dOnFace = face.Area.GetSomeInnerPoint();
                                GeoPoint point3dOnFace = face.Surface.PointAt(point2dOnFace) + dir;
                                Face endFaceOfExtrusion = sld.FindFace(point3dOnFace);
                                if (!string.IsNullOrEmpty(endFace))
                                {
                                    namedItems[endFace] = endFaceOfExtrusion;
                                }
                                if (!string.IsNullOrEmpty(endEdges))
                                {
                                    namedItems[endEdges] = new List<Edge>(endFaceOfExtrusion.Edges); ;
                                }
                            }
                            solids.Add(sld);
                        }
                    }
                }
                if (name != null) namedItems[name] = solids;
            }
        }

        private void SolidHelicalExtrudeImpl(JsonElement profile, Axis axis, double angle, double offset, double pitch, string name, JsonElement capture)
        {
            List<SimpleShape> simpleShapes = GetProfiles(profile, out Sketch? sketch);

            if (sketch != null)
            {
                string? startEdges = GetOptionalString(capture, "startEdges");
                string? endEdges = GetOptionalString(capture, "endEdges");
                string? startFace = GetOptionalString(capture, "startFace");
                string? endFace = GetOptionalString(capture, "endFace");
                List<Solid> solids = new List<Solid>();
                PlaneSurface ps = new PlaneSurface(sketch.Plane);
                for (int i = 0; i < simpleShapes.Count; i++)
                {
                    Face face = Face.MakeFace(ps, simpleShapes[i]);
                    if (face != null)
                    {
                        // "offset" is an angular offset in degrees, MakeHelicalSolid expects the corresponding
                        // travel along the axis
                        double extrOffset = double.IsNaN(offset) ? 0.0 : pitch * offset / 360;
                        Shell shl = Make3D.MakeHelicalSolid(face, axis, pitch, pitch * angle / 360, extrOffset, true);
                        if (shl != null)
                        {
                            Solid sld = Solid.MakeSolid(shl);
                            if (sld != null)
                            {
                                if (startEdges != null || startFace != null)
                                {
                                    GeoPoint2D point2dOnFace = face.Area.GetSomeInnerPoint();
                                    GeoPoint point3dOnFace = face.Surface.PointAt(point2dOnFace);
                                    Face startFaceOfExtrusion = sld.FindFace(point3dOnFace);
                                    if (!string.IsNullOrEmpty(startFace))
                                    {
                                        namedItems[startFace] = startFaceOfExtrusion;
                                    }
                                    if (!string.IsNullOrEmpty(startEdges))
                                    {
                                        namedItems[startEdges] = new List<Edge>(startFaceOfExtrusion.Edges);
                                    }
                                }
                                if (endEdges != null || endFace != null)
                                {
                                }
                                solids.Add(sld);
                            }
                        }
                    }
                }
                if (name != null) namedItems[name] = solids;
            }
        }

        private void SolidBoxImpl(GeoPoint origin, GeoVector axisX, GeoVector axisY, double sizeX, double sizeY, double sizeZ, string name)
        {
            GeoVector axisZ;
            if (axisX.IsValid() && axisY.IsValid())
            {
                axisZ = axisX ^ axisY;
                axisX.Norm();
                axisY.Norm();
                axisZ.Norm();
            }
            else
            {
                axisX = GeoVector.XAxis;
                axisY = GeoVector.YAxis;
                axisZ = GeoVector.ZAxis;
            }
            Solid res = Make3D.MakeBox(origin, sizeX * axisX, sizeY * axisY, sizeZ * axisZ);
            if (name != null) namedItems[name] = res;
        }

        private void SolidCapsuleImpl(GeoPoint start, GeoPoint end, double radius, string cap, double coneTipDistance, string name)
        {
            Solid? res = null;
            double l = end | start; // the length of the capsule
            Plane pln = new Plane(start, end - start); // to use the arbitrary axis algorithm
            Plane profilePlane = new Plane(start, end - start, pln.DirectionX); // in this plane we construct a profile for rotation along the x-axis of the plane
            GeoVector dirx = radius * pln.ToGlobal(GeoVector2D.XAxis);
            Solid cylinder = Make3D.MakeCylinder(start, dirx, end - start);
            if (double.IsNaN(coneTipDistance))
            {
                // sphericalTips
                Arc2D arcstart = new Arc2D(GeoPoint2D.Origin, radius, Angle.Deg(180), SweepAngle.Deg(90));
                Arc2D arcend = new Arc2D(new GeoPoint2D(l, 0), radius, Angle.Deg(270), SweepAngle.Deg(90));
                Line2D line1 = new Line2D(arcstart.EndPoint, arcend.StartPoint);
                Line2D line2 = new Line2D(arcend.EndPoint, arcstart.StartPoint);
                Path2D profile = new Path2D(new ICurve2D[] { arcstart, line1, arcend, line2 });
                Path? profile3D = profile.MakeGeoObject(profilePlane) as Path;
                var rotated = Make3D.Rotate(profile3D, new Axis(start, end), SweepAngle.Full, 0.0, null);
                if (rotated is Solid sld) res = sld;
            }
            else
            {
                Solid cone1 = Make3D.MakeCone(start, dirx, coneTipDistance * (start - end).Normalized, radius, 0.0);
                Solid cone2 = Make3D.MakeCone(end, dirx, coneTipDistance * (end - start).Normalized, radius, 0.0);
                res = BooleanOperation.Unite(cone1, cylinder);
                res = BooleanOperation.Unite(cone2, res);
            }
            if (res != null && name != null) namedItems[name] = res;
        }

        private void SolidConeImpl(GeoPoint start, GeoPoint end, double radiusStart, double radiusEnd, string name)
        {
            Plane pln = new Plane(start, end - start); // to use the arbitrary axis algorithm
            GeoVector dirx = pln.ToGlobal(GeoVector2D.XAxis);
            Solid res = Make3D.MakeCone(start, dirx, end - start, radiusStart, radiusEnd);
            if (res != null && name != null) namedItems[name] = res;
        }

        private void SolidCylinderImpl(GeoPoint start, GeoPoint end, double radius, string name)
        {
            Plane pln = new Plane(start, end - start); // to use the arbitrary axis algorithm
            GeoVector dirx = radius * pln.ToGlobal(GeoVector2D.XAxis);
            Solid res = Make3D.MakeCylinder(start, dirx, end - start);
            if (res != null && name != null) namedItems[name] = res;
        }

        private void SolidPipeImpl(GeoPoint start, GeoPoint end, double outerRadius, double innerRadius, string name)
        {
            if (innerRadius == 0)
            {
                SolidCylinderImpl(start, end, outerRadius, name);
                return;
            }
            Solid? res = null;
            Plane pln = new Plane(start, end - start); // to use the arbitrary axis algorithm
            GeoVector dirx = outerRadius * pln.ToGlobal(GeoVector2D.XAxis);
            Solid cylinder1 = Make3D.MakeCylinder(start, dirx, end - start);
            dirx = innerRadius * pln.ToGlobal(GeoVector2D.XAxis);
            Solid cylinder2 = Make3D.MakeCylinder(start, dirx, end - start);
            Solid[] diff = BooleanOperation.Subtract(cylinder1, cylinder2);
            if (diff != null && diff.Length == 1) res = diff[0];
            if (res != null && name != null) namedItems[name] = res;
        }

        private void SolidSphereImpl(GeoPoint center, double radius, JsonElement points, string name)
        {
            Solid? res = Make3D.MakeSphere(center, radius);
            if (res != null && name != null) namedItems[name] = res;
        }

        private void SolidTorusImpl(GeoPoint center, GeoVector axis, double majorRadius, double minorRadius, string name)
        {
            Plane pln = new Plane(center, axis); // to use the arbitrary axis algorithm
            Solid? res = Make3D.MakeTorus(center, axis, majorRadius, minorRadius);
            if (res != null && name != null) namedItems[name] = res;
        }

        private void SurfaceNurbsImpl(int degreeU, int degreeV, JsonElement controlPoints, JsonElement uKnots, JsonElement vKnots, JsonElement weights, bool uPeriodic, bool vPeriodic, string name)
        {
            throw new NotImplementedException();
        }

        private void SurfaceParametricImpl(int degreeU, int degreeV, JsonElement approximation, string name)
        {
            int minSamplesU = RequireInteger(approximation, "minSamplesU");
            int minSamplesV = RequireInteger(approximation, "minSamplesV");

            string uParameter = RequireString(approximation, "uParameter");
            string vParameter = RequireString(approximation, "vParameter");
            string xExpr = RequireString(approximation, "xExpr");
            string yExpr = RequireString(approximation, "yExpr");
            string zExpr = RequireString(approximation, "zExpr");
            double uMin = RequireDouble(approximation, "uMin");
            double uMax = RequireDouble(approximation, "uMax");
            double vMin = RequireDouble(approximation, "vMin");
            double vMax = RequireDouble(approximation, "vMax");
            double tolerance = RequireDouble(approximation, "tolerance");
            bool uPeriodic = RequireBool(approximation, "uPeriodic");
            bool vPeriodic = RequireBool(approximation, "vPeriodic");

            GeoPoint[,] throughPoints = new GeoPoint[minSamplesU, minSamplesV];
            double du = (uMax - uMin) / (minSamplesU - 1);
            double dv = (vMax - vMin) / (minSamplesV - 1);
            for (int i = 0; i < minSamplesU; i++)
            {
                for (int j = 0; j < minSamplesV; ++j)
                {
                    using var uu = new NamedItemOverride(namedItems, uMin + i * du, inspectPrecision, uParameter);
                    using var vv = new NamedItemOverride(namedItems, vMin + j * dv, inspectPrecision, vParameter);
                    double x = (double)Evaluator.Evaluate(xExpr, namedItems.Dict);
                    double y = (double)Evaluator.Evaluate(yExpr, namedItems.Dict);
                    double z = (double)Evaluator.Evaluate(zExpr, namedItems.Dict);
                    throughPoints[i, j] = new GeoPoint(x, y, z);
                }
            }
            NurbsSurface ns = new NurbsSurface(throughPoints, degreeU, degreeV, uPeriodic, vPeriodic);
            BoundingRect ext = new BoundingRect(ns.UKnots.First(), ns.VKnots.First(), ns.UKnots.Last(), ns.VKnots.Last());
            ns.Domain = ext;
            namedItems[name] = ns;
        }

        private void SolidRuledImpl(JsonElement profile1, JsonElement profile2, string synchronization, string alignment, JsonElement matchPoints1, JsonElement matchPoints2, string name)
        {
            Path path1 = RuledProfile(profile1, "profile1");
            Path path2 = RuledProfile(profile2, "profile2");
            Solid sld = Make3D.MakeRuledSolid(path1, path2, null);
            if (sld == null) throw new JsonRpcException("E_OPERATION_FAILED", "Could not create ruled solid.");
            if (name != null) namedItems[name] = sld;
        }

        /// <summary>
        /// One profile of solid.ruled as a closed 3d path: a closed sketch curve, or a sketch, which must then contain
        /// exactly one closed curve (e.g. the result of sketch.connect) or one closed shape without holes. The
        /// segments of the curve keep their order, solid.ruled connects them by index.
        /// </summary>
        private Path RuledProfile(JsonElement profile, string parameter)
        {
            ICurve2D? curve;
            Sketch? sketch;
            List<Sketch> sketches = IterateSelector<Sketch>(profile).ToList();
            if (sketches.Count > 0)
            {
                if (sketches.Count > 1) throw new JsonRpcException("E_INVALID_PARAMETER", $"'{parameter}' must be a single sketch or closed curve.");
                sketch = sketches[0];
                List<ICurve2D> closed = sketch.Curves.Where(c => c.IsClosed).ToList();
                if (closed.Count == 1 && sketch.Shapes.Count == 0) curve = closed[0];
                else
                {   // several closed curves or shapes: they must form a single outline
                    CompoundShape? cs = sketch.GetCompoundShape();
                    if (cs == null || cs.SimpleShapes.Length != 1 || cs.SimpleShapes[0].NumHoles > 0)
                        throw new JsonRpcException("E_INVALID_PARAMETER", $"The sketch of '{parameter}' must contain exactly one closed profile without holes, "
                            + $"it has {closed.Count} closed curves and {sketch.Shapes.Count} shapes. Open curves are ignored, connect them with sketch.connect.");
                    curve = cs.SimpleShapes[0].Outline.AsPath();
                }
            }
            else
            {
                List<ICurve2D> curves = IterateSelector<ICurve2D>(profile).ToList();
                if (curves.Count != 1) throw new JsonRpcException("E_INVALID_PARAMETER", $"'{parameter}' must be a single sketch or closed curve, it names {curves.Count} curves.");
                curve = curves[0];
                sketch = curve.UserData.GetData("MCPServer.Sketch") as Sketch;
                if (sketch == null) throw new JsonRpcException("E_INTERNAL_ERROR", $"Sketch not found for {parameter}.");
                if (!curve.IsClosed) throw new JsonRpcException("E_INVALID_PARAMETER", $"'{parameter}' must be closed.");
            }
            IGeoObject go = curve.MakeGeoObject(sketch.Plane);
            if (go is Path p) return p;
            if (go is ICurve crv)
            {
                Path path = Path.FromSegments(new ICurve[] { crv }, true);
                path.Flatten();
                return path;
            }
            throw new JsonRpcException("E_INVALID_PARAMETER", $"'{parameter}' must be closed.");
        }

        /// <summary>
        /// The "orientation" parameter of solid.sweep. "follow" turns the profile with the path so that it
        /// stays perpendicular to it, "fixed" keeps the orientation it starts with and only translates it.
        /// Missing means "follow", which is what the toolset declares as the default.
        /// </summary>
        private static SweepOrientation RequireSweepOrientation(string? orientation)
        {
            if (string.IsNullOrEmpty(orientation)) return SweepOrientation.Follow;
            switch (orientation.ToLowerInvariant())
            {
                case "follow": return SweepOrientation.Follow;
                case "fixed": return SweepOrientation.Fixed;
                default:
                    throw new JsonRpcException("E_INVALID_PARAMS",
                        $"'orientation' must be 'follow' or 'fixed', not '{orientation}'.");
            }
        }

        private void SolidSweepImpl(JsonElement profile, JsonElement path, string? orientation, string? name, JsonElement capture)
        {
            SweepOrientation sweepOrientation = RequireSweepOrientation(orientation);
            List<CompoundShape> profiles = GetProfiles(profile);
            List<ICurve> paths = GetSketchCurves(path);
            if (profiles.Count != 1) throw new JsonRpcException("E_INVALID_PARAMS", "There must be exactely one profile.");
            if (paths.Count != 1) throw new JsonRpcException("E_INVALID_PARAMS", "There must be exactely one path.");
            Sketch? sketch = profiles[0].UserData["MCPServer.Sketch"] as Sketch;
            if (sketch == null) throw new JsonRpcException("E_INTERNAL_ERROR", "No sketch assoziated with profile.");

            Face toSweep = Face.MakeFace(new PlaneSurface(sketch.Plane), profiles[0].SimpleShapes[0]); // the profile should not consist of multiple SimpleShapes
            // "paths" holds exactly one curve here, and neither outcome of Path.FromSegments(List) could be read
            // back out of it: that overload REMOVES the curves it consumed from the list it was given, so on
            // success the list is empty, and for a single closed curve - a circle used as the sweep path is
            // exactly that - it sorts nothing together and returns an empty list instead. A single curve already
            // is the whole path, so it is wrapped directly.
            Path? p = paths[0] as Path ?? Path.FromSegments(paths, true);
            if (p == null || p.CurveCount == 0)
                throw new JsonRpcException("E_INVALID_PARAMS", "The path must be a curve or a polycurve.");

            IGeoObject sweptSolid = Make3D.MakePipe(toSweep, p, null, sweepOrientation);
            // A failed sweep used to leave the workspace unchanged and still report success, so the client only
            // noticed when the name turned out to be missing several calls later. Make3D.MakePipe returns null
            // whenever it could not build a face for one of the path segments - today that is every segment which
            // is neither a straight line nor a circular arc.
            if (!(sweptSolid is Solid sld))
                throw new JsonRpcException("E_OPERATION_FAILED", "Could not sweep the profile along the path. "
                    + "Sweeping is implemented for paths built from straight lines and circular arcs; a segment of "
                    + "any other kind produces no face, and the sweep ends up empty.");

            if (name != null) namedItems[name] = sld;
            if (capture.ValueKind != JsonValueKind.Undefined)
            {
                string? startEdgesName = GetOptionalString(capture, "startEdges");
                string? endEdgesName = GetOptionalString(capture, "endEdges");
                string? startFaceName = GetOptionalString(capture, "startFace");
                string? endFaceName = GetOptionalString(capture, "endFace");

                // Where the end face sits follows the same law as the sweep: turned with the path for
                // "follow", only carried along for "fixed". Fitting the directions in the fixed case would
                // look for the end face in a place the sweep never put one.
                Face endFace = (toSweep.Clone() as Face)!;
                endFace.Modify(sweepOrientation == SweepOrientation.Fixed
                    ? ModOp.Translate(p.EndPoint - p.StartPoint)
                    : ModOp.Fit(p.StartPoint, [p.StartDirection], p.EndPoint, [p.EndDirection]));
                Face? startingFace = sld.Shell.FindSimilarFace(toSweep);
                Face? endingFace = sld.Shell.FindSimilarFace(endFace);
                if (startingFace != null)
                {
                    if (startFaceName != null) namedItems[startFaceName] = startingFace; // there should only be one
                    if (startEdgesName != null) namedItems[startEdgesName] = startingFace.AllEdges.ToList();
                }
                if (endingFace != null)
                {
                    if (endFaceName != null) namedItems[endFaceName] = endingFace; // there should only be one
                    if (endEdgesName != null) namedItems[endEdgesName] = endingFace.AllEdges.ToList();
                }
            }
        }

        private void SolidRotateImpl(JsonElement profile, Axis axis, double angle, string? name, JsonElement capture)
        {
            List<CompoundShape> profiles = GetProfiles(profile);
            List<Solid> res = [];
            for (int i = 0; i < profiles.Count; i++)
            {
                Sketch? sketch = profiles[i].UserData["MCPServer.Sketch"] as Sketch;
                if (sketch == null) throw new JsonRpcException("E_OPERATION_FAILED", "No suitable sketch found for profile");
                for (int j = 0; j < profiles[i].SimpleShapes.Length; j++)
                {
                    Face toRotate = Face.MakeFace(new PlaneSurface(sketch.Plane), profiles[i].SimpleShapes[j]);
                    IGeoObject go = Make3D.Rotate(toRotate, axis, SweepAngle.Deg(angle), 0, null);
                    if (go is Solid sld) res.Add(sld);
                }
            }
            if (profiles.Count == 0)
            {
                List<ICurve> crvs = GetSketchCurves(profile);
                for (int i = 0; i < crvs.Count; i++)
                {
                    // crvs[i] is not closed here, otherwise it would have been a profile in profiles
                    Line l1 = Line.TwoPoints(crvs[i].EndPoint, Geometry.DropPL(crvs[i].EndPoint, axis.Location, axis.Direction));
                    Line l3 = Line.TwoPoints(Geometry.DropPL(crvs[i].StartPoint, axis.Location, axis.Direction), crvs[i].StartPoint);
                    Line l2 = Line.TwoPoints(l1.EndPoint, l3.StartPoint);
                    Face toRotate = Face.MakeFace(new GeoObjectList(crvs[i] as IGeoObject, l1, l2, l3));
                    if (toRotate != null)
                    {
                        IGeoObject go = Make3D.Rotate(toRotate, axis, SweepAngle.Deg(angle), 0, null);
                        if (go is Solid sld) res.Add(sld);
                    }
                }
            }
            if (name != null) namedItems[name] = res;
        }

        private IEnumerable<object> IterateListOrSingleObject(object obj)
        {
            if (obj is IEnumerable<object> list)
            {
                foreach (var item in list) yield return item;
            }
            else
            {
                yield return obj;
            }
        }

        private Solid UniteWithMany(Solid a, List<Solid> b, out List<Solid> unused)
        {
            Solid accumulate = a;
            HashSet<Solid> bb = [.. b];
            // one step per attempt: a solid that touches nothing yet is tried again in the next round
            using IDisposable? progressLevel = Progress?.Level(b.Count);
            while (bb.Count > 0)
            {
                bool united = false;
                foreach (Solid sld in bb.Clone())
                {
                    Progress?.Step();
                    Solid tmp = NewBooleanOperation.Unite(sld, accumulate);
                    if (tmp != null)
                    {
                        accumulate = tmp;
                        bb.Remove(sld);
                        united = true;
                    }
                }
                if (!united) break; // there is nothing we could unite with, so we are done
            }
            unused = bb.ToList();
            return accumulate;
        }

        private List<Solid> SubtractMany(List<Solid> toSubtractFrom, List<Solid> subtractItems)
        {
            List<Solid> fragments = new List<Solid>();
            fragments.AddRange(toSubtractFrom);
            using IDisposable? progressLevel = Progress?.Level(subtractItems.Count);
            foreach (Solid sld in subtractItems)
            {
                Progress?.Step();
                List<Solid> newfragments = new List<Solid>();
                for (int i = 0; i < fragments.Count; i++)
                {
                    Solid[] res = NewBooleanOperation.Subtract(fragments[i], sld);
                    if (res != null && res.Length > 0)
                    {
                        newfragments.AddRange(res);
                    }
                }
                fragments = newfragments;
            }
            return fragments;
        }

        List<Solid> IntersectMany(Solid solid, List<Solid> other)
        {
            List<Solid> fragments = new List<Solid>();
            fragments.Add(solid);
            using IDisposable? progressLevel = Progress?.Level(other.Count);
            foreach (Solid sld in other)
            {
                Progress?.Step();
                List<Solid> newfragments = new List<Solid>();
                for (int i = 0; i < fragments.Count; i++)
                {
                    Solid[] res = NewBooleanOperation.Intersect(fragments[i], sld);
                    if (res != null && res.Length > 0)
                    {
                        newfragments.AddRange(res);
                    }
                }
                fragments = newfragments;
            }
            return fragments;
        }

        private void SolidBooleanImpl(string op, JsonElement a, JsonElement b, string? name, bool rebind, JsonElement rebindTargets)
        {
            List<Solid> slda = IterateSelector<Solid>(a).ToList();
            List<Solid> sldb = IterateSelector<Solid>(b).ToList();
            if (slda.Count == 0 || sldb.Count == 0) throw new JsonRpcException("E_INVALID_PARAMS", "Boolean operations require at least one solid 'a' and at least one other solid 'b' to operate with.");
            // Without a name the result inherits the name of operand 'a'. Take it from the parameter:
            // the name stashed in UserData is only written on the ResolveObjectRef path (IterateSelector
            // never sets it) and it goes stale as soon as the workspace entry is reassigned.
            bool nameGiven = name != null;
            if (name == null) name = FirstName(a);
            object? res = null;
            Solid s1 = slda[0];
            List<Solid> s2 = [.. sldb, .. slda.Skip(1)];
            // if there are more than one solid in a, we also treat them as solids to operate with, so we add them to the list of b solids. This is a bit unintuitive but it allows for more complex operations without needing to call boolean multiple times. For example, if you want to unite 3 solids, you can just put them all in a and leave b empty.
            var sw = Stopwatch.StartNew();
            switch (op.ToLower())
            {
                case "union":
                case "unite":
                    {
                        Solid sld = UniteWithMany(s1, s2, out List<Solid> unused);
                        if (sld != null && unused.Count > 0)
                        {
                            // we were not able to unite with all solids, so we return the result as a list of solids (the united one and the ones we could not unite with)
                            List<Solid> resList = [sld];
                            while (unused.Count > 1)
                            {
                                s1 = unused[0];
                                s2 = [.. unused.Skip(1)];
                                sld = UniteWithMany(s1, s2, out unused);
                                resList.Add(sld);
                            }
                            resList.AddRange(unused);
                            res = resList;
                        }
                        else res = sld;
                    }
                    break;
                case "difference":
                case "subtract":
                    {
                        res = SubtractMany(slda, sldb);
                    }
                    break;
                case "intersect":
                    {
                        res = IntersectMany(s1, s2);
                    }
                    break;
                default: throw new JsonRpcException("E_INVALID_PARAMS", $"'solid.boolean' unknown operator {op}");
            }
            sw.Stop();
            // An empty result is an answer, not a malfunction: "intersect" of two disjoint solids is
            // exactly the question a collision check asks, and "difference" is legitimately empty as
            // soon as 'b' completely contains 'a'. Handled once here for all operations - only union
            // can never come out empty. An empty list must never reach the workspace, though: every
            // consumer (bounding box, rendering, selectors) would have to cope with a solid-less entry.
            if (IsEmptyBooleanResult(res))
            {
                ReportEmptyBooleanResult(op, name, nameGiven);
                return;
            }
            if (res != null && name != null) namedItems[name] = res;
            if (rebind)
            {
                if (res is Solid sres)
                {
                    Rebind(slda, sres);
                    Rebind(sldb, sres);
                }
                else if (res is List<Solid> lres)
                {
                    Rebind(slda, lres);
                    Rebind(sldb, lres);
                }
            }
        }

        /// <summary>
        /// True when a boolean operation produced no solid at all. Both spellings of "nothing" count:
        /// a null result and an empty solid list.
        /// </summary>
        private static bool IsEmptyBooleanResult(object? res) => res switch
        {
            null => true,
            List<Solid> list => list.Count == 0,
            _ => false
        };

        /// <summary>
        /// Reports an empty boolean result: names the operation that came out empty, everything else
        /// is the general handling in <see cref="ReportEmptyResult"/> - nothing is stored, and 'a' is
        /// removed when the result would have replaced it.
        /// </summary>
        private void ReportEmptyBooleanResult(string op, string? name, bool nameGiven)
        {
            string cause = $"'solid.boolean' with op '{op}' produced an empty result"
                + " - a valid outcome (e.g. intersecting disjoint solids, or subtracting a solid that fully contains the target), not an error.";
            ReportEmptyResult(cause, name, nameGiven);
        }

        /// <summary>
        /// solid.offset: replaces every face of the solid by its parallel surface at the signed
        /// distance and closes the gaps with fillets and spherical patches, see
        /// ShellExtensions.GetOffset. Growing yields a single shell, shrinking may yield several
        /// shells or none at all.
        /// </summary>
        private void SolidOffsetImpl(JsonElement solid, double distance, string? name)
        {
            if (Math.Abs(distance) < Precision.eps) throw new JsonRpcException("E_INVALID_PARAMS", "'distance' must not be 0.");
            List<Solid> solidsToOffset = [];
            solidsToOffset = IterateSelector<Solid>(solid).ToList();
            if (solidsToOffset.Count == 0) throw new JsonRpcException("E_INVALID_PARAMS", "No solid found to offset.");
            // Without a name the result replaces the input under the input's own name. That name has
            // to come from the parameter: IterateSelector does not stash it in the object's UserData.
            bool nameGiven = name != null;
            if (name == null) name = FirstName(solid);
            List<Solid> offsetSolids = [];
            foreach (Solid sld in solidsToOffset)
            {
                Shell[] offsets = sld.Shell.GetOffset(distance);
                foreach (Shell shell in offsets)
                {
                    offsetSolids.AddIfNotNull(Solid.MakeSolid(shell));
                }
            }
            if (offsetSolids.Count == 0)
            {
                // Only shrinking can legitimately end in nothing, the body is then consumed by its
                // own offset. Growing always has to produce a body, so nothing coming back there is
                // a failed operation, not an answer, and must not be dressed up as an empty result.
                if (distance > 0) throw new JsonRpcException("E_OPERATION_FAILED", "Offsetting the solid failed.");
                ReportEmptyResult("'solid.offset' with a negative distance shrank the solid away completely - a valid outcome, not an error.", name, nameGiven);
                return;
            }
            if (name != null)
            {
                if (offsetSolids.Count == 1) namedItems[name] = offsetSolids[0];
                else namedItems[name] = offsetSolids;
            }
        }

        /// <summary>
        /// solid.hollow: classic shelling with a single wall thickness, the original faces stay the
        /// outer skin. The open faces bound the wall: the inner walls are extended through them, so the
        /// rim lies in the surface of the open faces. Without open faces the result is a closed body
        /// with an enclosed cavity. The result may consist of several solids or be empty.
        /// </summary>
        private void SolidHollowImpl(JsonElement solid, JsonElement openFaces, double thickness, string? name)
        {
            if (thickness < Precision.eps) throw new JsonRpcException("E_INVALID_PARAMS", "'thickness' must be greater than 0.");
            List<Solid> solids = IterateSelector<Solid>(solid).ToList();
            if (solids.Count == 0) throw new JsonRpcException("E_INVALID_PARAMS", "No solid found to hollow out.");
            if (solids.Count > 1) throw new JsonRpcException("E_INVALID_PARAMS", "'solid' must name exactly one solid.");
            Solid sld = solids[0];
            // 'openFaces' is optional: without it the result is a closed body with an enclosed cavity
            HashSet<Face> open = new HashSet<Face>(IterateSelector<Face>(openFaces));
            if (openFaces.ValueKind != JsonValueKind.Undefined && open.Count == 0) throw new JsonRpcException("E_INVALID_PARAMS", "No face found in 'openFaces'.");
            if (!open.All(f => f.Owner == sld.Shell)) throw new JsonRpcException("E_INVALID_PARAMS", "All 'openFaces' must belong to 'solid'.");
            // Without a name the result replaces the input under the input's own name.
            bool nameGiven = name != null;
            if (name == null) name = FirstName(solid);

            // The clone has new Face objects, so the open faces have to be mapped onto the clone.
            Dictionary<Face, Face> clonedFaces = new Dictionary<Face, Face>();
            Shell toHollow = sld.Shell.Clone(null, null, clonedFaces);
            HashSet<Face> openOnClone = [.. open.Select(f => clonedFaces[f])];
            Shell[] hollowShells = toHollow.MakeHollow(open.Select(f => clonedFaces[f]), thickness);
            List<Solid> hollowSolids = [];
            for (int i = 0; i < hollowShells.Length; i++)
            {
                if (hollowShells[i].OpenEdgesExceptPoles.Length == 0) hollowSolids.Add(Solid.MakeSolid(hollowShells[i]));
            }
            if (hollowSolids.Count == 0)
            {
                ReportEmptyResult("'solid.hollow' could not build a valid wall - a valid outcome, not an error.", name, nameGiven);
                return;
            }
            if (name != null)
            {
                if (hollowSolids.Count == 1) namedItems[name] = hollowSolids[0];
                else namedItems[name] = hollowSolids;
            }
        }

        private void PatternCircularSolidsImpl(JsonElement objects, Axis axis, int count, double angle, string name, bool suffix)
        {

            List<Solid> list = IterateObjectRefs<Solid>(objects).ToList(); // all objects assiziated via userdat by name
            double rotationAngle = double.IsNaN(angle) ? 360 : angle;
            if (rotationAngle <= Precision.eps) throw new JsonRpcException("E_INVALID_PARAMS", "Angle must be greater than 0.");
            double stepAngle = rotationAngle / count;
            List<Solid> current = new List<Solid>();
            foreach (Solid s in list) current.Add(s.Clone() as Solid);
            List<Solid> total = new List<Solid>(current);
            ModOp rot = ModOp.Rotate(axis.Location, axis.Direction, SweepAngle.Deg(stepAngle));
            for (int i = 1; i < count; i++)
            {
                List<Solid> next = new List<Solid>();
                foreach (Solid s in current)
                {
                    Solid clone = s.Clone() as Solid;
                    if (clone != null)
                    {
                        clone.Modify(rot);
                        next.Add(clone);
                    }
                }
                // One entry per rotation step. When several solids are patterned at once, the
                // whole step is stored as a list (the indexer then names the members
                // "<name>_<i>_0", "<name>_<i>_1", ...); a single solid is stored directly so it
                // stays usable in expressions.
                if (suffix && name != null && next.Count > 0)
                {
                    namedItems[$"{name}_{i}"] = next.Count == 1 ? (object)next[0] : next;
                }
                total.AddRange(next);
                current = next;
            }
            if (name != null) namedItems[name] = total;
        }

        private void PatternGridSolidsImpl(JsonElement objects, int countX, int countY, int countXNegative, int countYNegative, GeoVector stepX, GeoVector stepY, string? name, bool suffix)
        {
            GeoVector sx = stepX;
            if (sx.Length <= Precision.eps) throw new JsonRpcException("E_INVALID_PARAMS", "stepX must be a non-zero vector.");
            GeoVector sy = stepY.IsValid() ? stepY : GeoVector.NullVector;
            if (countXNegative > 0) countXNegative = -countXNegative; // make sure countXNegative is negative or zero (usually provided positiv)
            if (countYNegative > 0) countYNegative = -countYNegative; // make sure countYNegative is negative or zero (usually provided positiv)
            if (countY - countYNegative > 0 && sy.Length <= Precision.eps) throw new JsonRpcException("E_INVALID_PARAMS", "stepY must be a non-zero vector when y counts are provided");
            List<Solid> list = IterateObjectRefs<Solid>(objects).ToList(); // all objects to pattern
            // Resolve the workspace name of every source once, before the grid loop starts adding
            // entries: several sources may come from one named list (they then share a base name),
            // and a lookup inside the loop would have to search the entries just written as well.
            List<string?> baseNames = [.. list.Select(s => FindNameAndIndex(s)?.name)];
            bool anyUnnamedSource = false;
            List<Solid> total = new List<Solid>();
            for (int ix = countXNegative; ix <= countX; ix++)
            {
                for (int iy = countYNegative; iy <= countY; iy++)
                {
                    GeoVector moveVec = ix * sx;
                    if (iy != 0) moveVec += iy * sy;
                    ModOp move = ModOp.Translate(moveVec);
                    List<Solid> subList = [];
                    // One bucket per base name, so sources sharing a named list share their cell entry
                    // instead of overwriting each other under the same "<base>_<ix>_<iy>".
                    Dictionary<string, List<Solid>> cellByBaseName = new(StringComparer.Ordinal);
                    List<Solid> unnamedSources = [];
                    for (int i = 0; i < list.Count; i++)
                    {
                        Solid? clone = list[i].Clone() as Solid;
                        if (clone != null)
                        {
                            clone.Modify(move);
                            subList.Add(clone);
                            if (suffix)
                            {
                                string? sn = baseNames[i];
                                if (sn != null)
                                {
                                    if (!cellByBaseName.TryGetValue(sn, out List<Solid>? bucket)) cellByBaseName[sn] = bucket = [];
                                    bucket.Add(clone);
                                }
                                else
                                {
                                    anyUnnamedSource = true;
                                    if (name != null) unnamedSources.Add(clone);
                                }
                            }
                        }
                    }
                    foreach (var bucket in cellByBaseName)
                    {
                        namedItems[$"{bucket.Key}_{ix}_{iy}"] = bucket.Value.Count == 1 ? (object)bucket.Value[0] : bucket.Value;
                    }
                    // Clones of source solids without an own name share one entry per grid cell.
                    if (unnamedSources.Count > 0)
                    {
                        namedItems[$"{name}_{ix}_{iy}"] = unnamedSources.Count == 1 ? (object)unnamedSources[0] : unnamedSources;
                    }
                    total.AddRange(subList);
                }
            }
            if (suffix && anyUnnamedSource && name == null)
                AddCallWarning("'suffix' was requested but some patterned solids are not named workspace items and no 'name' was given as a base, so their instances got no individual names.");
            if (name != null) namedItems[name] = total;
        }

        private void PatternByFormulaSolidsImpl(JsonElement solids, string template, JsonElement variables, JsonElement formulas, string? condition, JsonElement arguments, string transform, bool includeSource, string? name, bool suffix, string? indexName, bool skipInvalidInstances)
        {
            List<Solid> solidsToInsert = [];
            solidsToInsert = IterateSelector<Solid>(solids).ToList();
            if (solidsToInsert.Count == 0) throw new JsonRpcException("E_INVALID_PARAMS", "No solids for the pattern found.");
            List<(string name, double start, double step, int count)> loopVariables = [];
            if (variables.ValueKind != JsonValueKind.Array) throw new JsonRpcException("E_INVALID_PARAMS", "'variables' must be an array.");
            foreach (var variable in variables.EnumerateArray())
            {
                if (!(variable.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String))
                    throw new JsonRpcException("E_INVALID_PARAMS", "'variable' must have a 'name' proerty.");
                string varname = nameEl.GetString()!;
                if (!(variable.TryGetProperty("start", out var startEl)))
                    throw new JsonRpcException("E_INVALID_PARAMS", $"'variable' {name} must have a 'start' proerty.");
                double start = double.NaN;
                if (startEl.ValueKind == JsonValueKind.Number) start = startEl.GetDouble();
                if (startEl.ValueKind == JsonValueKind.String) start = (double)Evaluator.Evaluate(startEl.GetString(), namedItems.Dict);
                if (double.IsNaN(start)) throw new JsonRpcException("E_INVALID_PARAMS", $"could not evaluate start value of variable {name}.");
                if (!(variable.TryGetProperty("step", out var stepEl)))
                    throw new JsonRpcException("E_INVALID_PARAMS", $"'variable' {name} must have a 'step' proerty.");
                double step = double.NaN;
                if (stepEl.ValueKind == JsonValueKind.Number) step = stepEl.GetDouble();
                if (stepEl.ValueKind == JsonValueKind.String) step = (double)Evaluator.Evaluate(stepEl.GetString(), namedItems.Dict);
                if (double.IsNaN(step)) throw new JsonRpcException("E_INVALID_PARAMS", $"could not evaluate step value of variable {name}.");
                if (!(variable.TryGetProperty("count", out var countEl)))
                    throw new JsonRpcException("E_INVALID_PARAMS", $"'variable' {name} must have a 'count' proerty.");
                int count = 0;
                if (countEl.ValueKind == JsonValueKind.Number) count = countEl.GetInt32();
                if (countEl.ValueKind == JsonValueKind.String)
                {
                    object eva = Evaluator.Evaluate(countEl.GetString(), namedItems.Dict);
                    if (eva is double d) count = (int)d;
                    if (eva is int i) count = i;
                }
                if (count <= 0) throw new JsonRpcException("E_INVALID_PARAMS", $"could not evaluate count value of variable {name}.");
                loopVariables.Add((varname, start, step, count));
            }
            List<Solid> result = [];
            int iterations = 1;
            foreach (var loopVariable in loopVariables) iterations *= loopVariable.count;
            using IDisposable? progressLevel = Progress?.Level(iterations);
            IterateLoops(loopVariables, () =>
            {
                Progress?.Step();
                if (formulas.ValueKind == JsonValueKind.Object)
                {
                    foreach (var item in formulas.EnumerateObject())
                    {
                        if (item.Value.ValueKind == JsonValueKind.String)
                        {
                            namedItems[item.Name] = Evaluator.Evaluate(item.Value.GetString(), namedItems.Dict);
                        }
                    }
                }
                if (condition != null)
                {
                    if (Evaluator.Evaluate(condition, namedItems.Dict) is bool ok)
                    {
                        if (!ok) return;
                    }
                }
                ModOp transforModOp = ModOp.Identity;
                if (Evaluator.Evaluate(transform, namedItems.Dict) is ModOp t) transforModOp = t;
                if (template != null)
                {
                    object? templInst = TemplateInstantiateImpl(template, arguments, transform, null, false);
                    if (templInst is Solid sld)
                    {
                        sld.Modify(transforModOp);
                        result.Add(sld);
                    }
                    else if (templInst is List<Solid> lsld)
                    {
                        foreach (Solid solid in lsld) solid.Modify(transforModOp);
                        result.AddRange(lsld);

                    }
                }
                else if (solidsToInsert.Count > 0)
                {
                    for (int i = 0; i < solidsToInsert.Count; i++)
                    {
                        var clone = solidsToInsert[i].Clone();
                        clone.Modify(transforModOp);
                        result.Add((clone as Solid)!);
                    }
                }
            });
            if (name != null) namedItems[name] = result;
            if (suffix)
            {
                string? n = indexName != null ? indexName : name;
                if (n != null)
                {
                    for (int i = 0; i < result.Count; i++)
                    {
                        namedItems[n + "_" + i.ToString()] = result[i];
                    }
                }
            }
        }

        private void FeatureHoleImpl(JsonElement solid, JsonElement face, JsonElement centerOnFace, GeoPoint center, double diameter, bool through, double depth, string? name, JsonElement capture, bool rebind, JsonElement rebindTargets)
        {
            List<Solid> solids = IterateSelector<Solid>(solid).ToList(); // should only be one
            List<Face> faces = IterateSelector<Face>(face).ToList(); // should only be one
            if (solids.Count != 1 && faces.Count != 1) throw new JsonRpcException("E_INVALID_PARAMS", "There must be one solid and one face in 'feature.hole'.");
            Face onFace = faces[0];
            Solid onSolid = solids[0];
            GeoPoint holeCenter = center;
            GeoPoint2D uv = onFace.PositionOf(holeCenter);
            holeCenter = onFace.Surface.PointAt(uv);
            GeoVector holeDir = -onFace.Surface.GetNormal(uv).Normalized;
            double holeDepth = 0.0;
            if (through)
            {
                GeoPoint[] ips = onSolid.Shells[0].GetLineIntersection(holeCenter, holeDir);
                // now the length of the cylinder to remove may be longer than the first intersection
                // the best result would be to intersect a long cylinder (bbox) with the solid and find the part
                // which is closest to holeCenter.
                double minLength = double.MaxValue;
                foreach (GeoPoint ip in ips)
                {
                    double par = Geometry.LinePar(holeCenter, holeDir, ip);
                    if (par > Precision.eps && par < minLength) minLength = par;
                }
                if (minLength != double.MaxValue) holeDepth = minLength;
                else holeDepth = onSolid.GetBoundingCube().DiagonalLength;
            }
            else
            {
                holeDepth = depth;
            }
            double radius = diameter / 2;
            Plane pln = new Plane(holeCenter, holeDir); // arbitrary axis
            Solid cyl = Make3D.MakeCylinder(holeCenter, radius * pln.DirectionX, holeDepth * holeDir);
            if (cyl != null)
            {
                // Without a name the original is replaced. Take that name from the 'solid' parameter:
                // a reverse lookup of onSolid fails whenever the workspace item is a list of solids.
                string resName = string.IsNullOrEmpty(name) ? RequireSingleName(solid, "solid") : name;
                Solid[] res = NewBooleanOperation.Subtract(onSolid, cyl);
                if (res != null && res.Length > 0)
                {
                    if (res.Length == 1)
                    {
                        namedItems[resName] = res[0];
                    }
                    else
                    {
                        namedItems[resName] = new List<Solid>(res);
                    }
                    if (capture.ValueKind != JsonValueKind.Undefined)
                    {
                        string? entryEdgesName = null, exitEdgesName = null, wallFacesName = null;
                        if (capture.TryGetProperty("entryEdges", out var entryEl)) entryEdgesName = entryEl.GetString();
                        if (capture.TryGetProperty("exitEdges", out var exitEl)) exitEdgesName = exitEl.GetString();
                        if (capture.TryGetProperty("wallFaces", out var wallEl)) wallFacesName = wallEl.GetString();

                        List<Face> cylindricalFaces = [];
                        foreach (Face fc in cyl.Shells[0].Faces)
                        {
                            if (fc.Surface is ICylinder) cylindricalFaces.Add(fc);
                        }
                        if (entryEdgesName != null || exitEdgesName != null)
                        {
                            List<Edge> entryEdges = [];
                            List<Edge> exitEdges = [];
                            foreach (Edge edge in res[0].Edges)
                            {
                                foreach (Face fc in cylindricalFaces)
                                {
                                    if (Precision.IsNull(fc.Distance(edge.Vertex1.Position))
                                        && Precision.IsNull(fc.Distance(edge.Vertex2.Position))
                                        && fc.Surface.IsCurveOnSurface(edge.Curve3D))
                                    {   // either entry or exit
                                        if (Precision.IsNull(onFace.Distance(edge.Vertex1.Position))
                                        && Precision.IsNull(onFace.Distance(edge.Vertex2.Position))
                                        && onFace.Surface.IsCurveOnSurface(edge.Curve3D))
                                            entryEdges.Add(edge);
                                        else exitEdges.Add(edge);
                                        break;
                                    }
                                }
                            }
                            if (entryEdgesName != null) namedItems[entryEdgesName] = entryEdges;
                            if (exitEdgesName != null) namedItems[exitEdgesName] = exitEdges;
                        }
                        if (wallFacesName != null)
                        {
                            List<Face> wallFaces = [];
                            foreach (Face fc in cylindricalFaces)
                            {
                                foreach (Face fc1 in res[0].Shells[0].Faces)
                                {
                                    if (fc.SameSurface(fc1)) wallFaces.Add(fc1);
                                }
                            }
                            namedItems[wallFacesName] = wallFaces;
                        }
                    }
                    if (rebind) Rebind(onSolid, res);
                }
            }
        }

        private void FeatureSplitImpl(JsonElement solid, JsonElement splitBy, string nameInner, string nameOuter, bool rebind, JsonElement rebindTargets)
        {
            List<Solid> solids = IterateSelector<Solid>(solid).ToList(); // should only be one
            Plane pln = Plane.Invalid;
            Shell? shell = null;
            // 'splitBy' is either a Plane (always an object) or a NameRef naming a surface, which may
            // be a bare string - TryGetProperty would throw on anything but an object.
            if (splitBy.ValueKind == JsonValueKind.Object
                && (splitBy.TryGetProperty("standard", out var _) || splitBy.TryGetProperty("origin", out var _)))
            {
                pln = RequirePlane(splitBy);
            }
            else
            {
                List<ISurface> surfaces = IterateSelector<ISurface>(splitBy).ToList(); // should only be one
                                                                                       // make a shell from this surface
                List<Face> faces = [];
                for (int i = 0; i < surfaces.Count; i++)
                {
                    BoundingRect ext = surfaces[i].Domain;
                    // TODO: both u and v are periodic!
                    if (surfaces[i].IsUPeriodic && ext.Width > surfaces[i].UPeriod * 0.9)
                    {
                        BoundingRect extl = new BoundingRect(ext);
                        extl.Right = ext.Left + ext.Width / 2;
                        BoundingRect extr = new BoundingRect(ext);
                        extr.Left = ext.Left + ext.Width / 2;
                        faces.Add(Face.MakeFace(surfaces[i].Clone(), extl));
                        faces.Add(Face.MakeFace(surfaces[i].Clone(), extr));
                    }
                    else if (surfaces[i].IsVPeriodic && ext.Height > surfaces[i].VPeriod * 0.9)
                    {
                        BoundingRect extb = new BoundingRect(ext);
                        extb.Top = ext.Bottom + ext.Height / 2;
                        BoundingRect extt = new BoundingRect(ext);
                        extt.Bottom = ext.Bottom + ext.Height / 2;
                        faces.Add(Face.MakeFace(surfaces[i].Clone(), extb));
                        faces.Add(Face.MakeFace(surfaces[i].Clone(), extt));
                    }
                    else
                    {
                        faces.Add(Face.MakeFace(surfaces[i].Clone(), ext));
                    }
                }
                Shell[] shells = Make3D.SewFaces(faces.ToArray());
                if (shells.Length > 0) shell = shells[0]; // should only be one
            }
            if (nameOuter != null)
            {
                List<Solid> res = [];
                for (int i = 0; i < solids.Count; i++)
                {
                    if (pln.IsValid()) res.AddRange(BooleanOperation.SplitSolidByPlane(solids[i], pln, true));
                    else if (shell != null) res.AddRange(BooleanOperation.SplitSolidByShell(solids[i], shell, true));
                }
                if (res.Count == 0) throw new JsonRpcException("E_OPERATION_FAILED", "Splitting reveald no outer part.");
                namedItems[nameOuter] = res;
            }
            if (nameInner != null)
            {
                List<Solid> res = [];
                if (pln.IsValid()) pln.Reverse();
                else if (shell != null) shell.ReverseOrientation();
                for (int i = 0; i < solids.Count; i++)
                {
                    if (pln.IsValid()) res.AddRange(BooleanOperation.SplitSolidByPlane(solids[i], pln, true));
                    else if (shell != null) res.AddRange(BooleanOperation.SplitSolidByShell(solids[i], shell, true));
                }
                if (res.Count == 0) throw new JsonRpcException("E_OPERATION_FAILED", "Splitting reveald no inner part.");
                namedItems[nameInner] = res;
            }
        }

        private void FeatureChamferImpl(JsonElement solid, JsonElement edges, double distance, JsonElement primaryFace, double secondaryDistance, string? name, bool rebind, JsonElement rebindTargets)
        {
            List<Edge> edgesToRound = IterateSelector<Edge>(edges).ToList();
            if (edgesToRound.Count == 0) throw new JsonRpcException("E_INVALID_PARAMS", "No edges found to fillet.");
            Shell? shell = edgesToRound.First().Owner.Owner as Shell;
            if (shell == null) throw new JsonRpcException("E_INVALID_PARAMS", "Edge is not part of a solid.");
            // The geometry comes from the edges, 'solid' only names the workspace item to replace when
            // no new name is given. Check it before doing the work so a mismatch fails fast.
            string solidName = RequireSolidNameFor(solid, shell);
            if (double.IsNaN(secondaryDistance)) secondaryDistance = distance;
            // maybe flip distances
            ChamferEdges ce = new ChamferEdges(shell, edgesToRound, distance, secondaryDistance);
            string? selectionProblem = ce.CheckSelection();
            if (selectionProblem != null) throw new JsonRpcException("E_INVALID_PARAMS", selectionProblem);
            Shell? rounded = ce.Execute();
            if (rounded == null) throw new JsonRpcException("E_OPERATION_FAILED", "Filletting failed.");
            namedItems[string.IsNullOrEmpty(name) ? solidName : name] = Solid.MakeSolid(rounded);
            if (rebind) Rebind(shell, rounded);
        }

        private void FeatureFilletImpl(JsonElement solid, JsonElement edges, double radius, string? name, bool rebind, JsonElement rebindTargets)
        {
            List<Edge> edgesToRound = IterateSelector<Edge>(edges).ToList();
            if (edgesToRound.Count == 0) throw new JsonRpcException("E_INVALID_PARAMS", "No edges found to fillet.");
            Shell? shell = edgesToRound.First().Owner.Owner as Shell;
            if (shell == null) throw new JsonRpcException("E_INVALID_PARAMS", "Edge is not part of a solid.");
            // The geometry comes from the edges, 'solid' only names the workspace item to replace when
            // no new name is given. Check it before doing the work so a mismatch fails fast.
            string solidName = RequireSolidNameFor(solid, shell);
#if DEBUG
            // if (name != "tiltedBossFoot") return; // debugging a specific case
#endif
            RoundEdges re = new RoundEdges(shell, edgesToRound, radius);
            string? selectionProblem = re.CheckSelection();
            if (selectionProblem != null) throw new JsonRpcException("E_INVALID_PARAMS", selectionProblem);
            Shell? rounded = re.Execute();
            if (rounded == null) throw new JsonRpcException("E_OPERATION_FAILED", "Filletting failed.");
            namedItems[string.IsNullOrEmpty(name) ? solidName : name] = Solid.MakeSolid(rounded);
            if (rebind) Rebind(shell, rounded);
        }

        #endregion

        #region Transform operations

        private void TransformScaleImpl(JsonElement objectsEl, GeoPoint center, double factor, JsonElement factorsEl, string name, string copySuffix)
        {
            throw new NotImplementedException();
        }

        private void TransformReflectImpl(JsonElement objectsEl, Plane plane, Axis axis3d, Axis2D axis2d, string name, string copySuffix)
        {
            List<object> objects = IterateObjectRefs<object>(objectsEl).ToList();
            if (objects.Count == 0) throw new JsonRpcException("E_INVALID_PARAMS", "No objects to reflect.");
            if (objects[0] is Solid)
            {   // 3d reflection

            }
            else
            {   // 2d reflection
                if (axis2d.IsValid)
                {
                    ModOp2D reflect = ModOp2D.Reflect(axis2d.Location, axis2d.Direction);
                    bool copy = !string.IsNullOrEmpty(name);
                    List<object> reflected = [];
                    foreach (object obj in objects)
                    {
                        object? clone = null;
                        if (obj is ICurve2D c2d) clone = c2d.GetModified(reflect) as ICurve2D;
                        else if (obj is CompoundShape cs) clone = cs.GetModified(reflect) as CompoundShape;
                        if (clone == null) continue;
                        reflected.Add(clone);
                        // 2D entities cannot be reflected in place - GetModified returns a new object -
                        // so without a name the source has to be replaced where it is stored.
                        if (!copy) StoreReflectedInPlace(clone, obj);
                    }
                    if (copy) namedItems[name] = MakeTypedList(reflected) ?? reflected;
                }
                else throw new JsonRpcException("E_INVALID_PARAMS", "For 2D reflection, a valid axis2d must be provided.");
            }
        }

        /// <summary>
        /// Writes a reflected 2D entity back to the workspace location its source came from. Used only
        /// when no 'name' was given, where the rule is that the originals are replaced.
        /// </summary>
        private void StoreReflectedInPlace(object reflected, object source)
        {
            var location = FindNameAndIndex(source);
            if (location != null) StoreAt(location.Value, reflected);
            else AddCallWarning("A reflected entity could not be stored: its source is not a named workspace item, and no 'name' was given to store the result under.");
        }

        private void TransformRotateImpl(JsonElement objectsEl, Axis axis, double angle, string name, string copySuffix)
        {
            List<Solid> objects = IterateObjectRefs<Solid>(objectsEl).ToList();
            GeoPoint origin = axis.Location;
            GeoVector direction = axis.Direction;
            ModOp rot = ModOp.Rotate(origin, direction, SweepAngle.Deg(angle));
            bool copy = !string.IsNullOrEmpty(name);
            List<Solid> modified = [];
            foreach (Solid s in objects)
            {
                Solid? clone;
                if (copy) clone = s.Clone() as Solid;
                else clone = s;
                if (clone != null)
                {
#if DEBUG
                    clone.Shell.CheckConsistency();
#endif
                    clone.Modify(rot);
#if DEBUG
                    clone.Shell.CheckConsistency();
#endif
                    modified.Add(clone);
                    if (copy && !string.IsNullOrEmpty(copySuffix))
                    {
                        string newName = name + copySuffix;
                        namedItems[newName] = clone;
                    }
                }
            }
            if (copy) namedItems[name] = modified;
            // Without a name the originals were rotated in place, so nothing was written to
            // namedItems; report the affected items explicitly.
            else foreach (string rotatedName in AllNames(objectsEl)) NoteModifiedInPlace(rotatedName);
        }

        private void TransformMoveImpl(JsonElement objects, GeoVector delta, string name, string copySuffix)
        {
            List<Solid> toMove = IterateSelector<Solid>(objects).ToList();
            List<Solid> modified = [];
            ModOp move = ModOp.Translate(delta);
            for (int i = 0; i < toMove.Count; i++)
            {
                if (name == null) toMove[i].Modify(move);
                else
                {
                    Solid clone = toMove[i].Clone() as Solid;
                    modified.Add(clone);
                    clone.Modify(move);
                    if (name != null && !string.IsNullOrEmpty(copySuffix))
                    {
                        string newName = name + copySuffix;
                        namedItems[newName] = clone;
                    }
                }
            }
            if (name != null) namedItems[name] = modified;
            // Without a name the originals were moved in place, so nothing was written to
            // namedItems; report the affected items explicitly.
            else foreach (string movedName in AllNames(objects)) NoteModifiedInPlace(movedName);
        }

        #endregion

        #region Inspection and assertions

        /// <summary>
        /// Replaces {expression} placeholders in a diagnostic message with their current values, so an
        /// assertion can name the numbers that made it fail: "Gesamthoehe ({height} mm) muss groesser als der
        /// halbe Durchmesser ({dPipe/2} mm) sein". Anything between the braces goes through the ordinary
        /// expression evaluator, so arithmetic on the parameters works, not just plain names.
        /// <para>
        /// A placeholder that cannot be evaluated is left standing as written: a mistyped name must not hide
        /// the assertion it belongs to. "{{" and "}}" produce a literal brace.
        /// </para>
        /// </summary>
        private string ExpandMessagePlaceholders(string message)
            => TemplateParameterRules.ExpandPlaceholders(message, namedItems.Dict);

        private void AssertCheckImpl(JsonElement objects, string? condition, int minCount, int maxCount, string message, string name)
        {
            // Expanded once, up front: every throw below uses the message, and evaluating it here means the
            // values are the ones that held when the assertion failed.
            message = ExpandMessagePlaceholders(message);
            List<object> selected = IterateSelector<object>(objects).ToList();
            // "this.", FaceWrapperForEval with properties
            if (minCount >= 0) // default: -1
            {
                if (selected.Count < minCount) throw new JsonRpcException("E_ASSERTION_FAILED", $"Assertion failed. Count={selected.Count}. {message}");
            }
            if (maxCount >= 0)
            {
                if (selected.Count > maxCount) throw new JsonRpcException("E_ASSERTION_FAILED", $"Assertion failed. Count={selected.Count}. {message}");
            }
            if (condition != null)
            {
                object? oldValue = null;
                try
                {
                    namedItems.TryGetValue("this", out oldValue);
                    foreach (var item in selected)
                    {
                        object? wrappedItem = wrapForEvaluator(item, inspectPrecision);
                        if (wrappedItem != null)
                        {
                            namedItems["this"] = wrappedItem;
                            object evalRes = Evaluator.Evaluate(condition, namedItems.Dict);
                            if (evalRes is bool b)
                            {
                                if (!b) throw new JsonRpcException("E_ASSERTION_FAILED", $"Assertion failed. {message}");
                            }
                        }
                        else throw new NotImplementedException("assert.check not yet fully implemented");
                    }
                    if (selected.Count == 0)
                    {   // a condition without objects
                        object evalRes = Evaluator.Evaluate(condition, namedItems.Dict);
                        if (evalRes is bool b)
                        {
                            if (!b) throw new JsonRpcException("E_ASSERTION_FAILED", $"Assertion failed. {message}");
                        }
                    }
                }
                finally
                {
                    if (oldValue != null) namedItems["this"] = oldValue;
                    else namedItems.Remove("this");
                }
            }
        }

        private JsonNode InspectPropertiesImpl(string target, double precision, JsonElement properties)
        {
            if (!namedItems.TryGetValue(target, out object? item) || item == null) throw NamedItemNotFound(target);
            if (properties.ValueKind != JsonValueKind.Array) throw new JsonRpcException(-32602, "Invalid params: 'properties' must be an array of property names");
            var values = new JsonObject();
            this.inspectPrecision = ClampInspectPrecision(precision);
            using (new NamedItemOverride(namedItems, item, inspectPrecision))
            {   // evaluate each property as 'this.<property>' in the expression evaluator;
                // a failing property yields an error entry instead of failing the whole call
                foreach (var propEl in properties.EnumerateArray())
                {
                    if (propEl.ValueKind != JsonValueKind.String) throw new JsonRpcException(-32602, "Invalid params: 'properties' must contain strings");
                    string prop = propEl.GetString()!;
                    try
                    {
                        object result = Evaluator.Evaluate("this." + prop, namedItems.Dict);
                        values[prop] = EvalResultToJson(result);
                    }
                    catch (Exception ex)
                    {
                        values[prop] = new JsonObject { ["error"] = ex.Message };
                    }
                }
            }
            return new JsonObject { ["values"] = values };
        }

        /// <summary>
        /// Keeps the requested inspect.properties precision inside the usable range and tells the client
        /// whenever the value it asked for was not used.
        /// </summary>
        private double ClampInspectPrecision(double precision)
        {
            if (double.IsNaN(precision) || precision <= 0.0)
            {   // A precision of 0.0 does not mean "exact": Face.AssureTriangles then reuses whatever
                // triangulation happens to exist and invents "extent size / 10" when there is none, so the
                // result would silently depend on what ran before (see ShellMetrics.PrecisionFor).
                AddCallWarning($"'precision' must be greater than 0, but {Fmt(precision)} was given;"
                    + $" the default {Fmt(DefaultInspectPrecision)} was used instead.");
                return DefaultInspectPrecision;
            }
            if (precision < MinInspectPrecision)
            {
                AddCallWarning($"'precision' {Fmt(precision)} is finer than the supported minimum and was capped"
                    + $" at {Fmt(MinInspectPrecision)}. The cost grows by about two orders of magnitude per decade"
                    + $" and a running call cannot be cancelled, so a finer value would block the application"
                    + $" for hours. Note that {Fmt(MinInspectPrecision)} already yields a relative volume error"
                    + $" of about 1e-9.");
                return MinInspectPrecision;
            }
            return precision;

            static string Fmt(double d) => d.ToString("G4", System.Globalization.CultureInfo.InvariantCulture);
        }

        private static JsonNode? EvalResultToJson(object? result) => result switch
        {
            null => null,
            double d => JsonValue.Create(d),
            int i => JsonValue.Create(i),
            bool b => JsonValue.Create(b),
            string s => JsonValue.Create(s),
            GeoPoint p => new JsonObject { ["x"] = p.x, ["y"] = p.y, ["z"] = p.z },
            GeoVector v => new JsonObject { ["x"] = v.x, ["y"] = v.y, ["z"] = v.z },
            GeoPoint2D p2 => new JsonObject { ["x"] = p2.x, ["y"] = p2.y },
            GeoVector2D v2 => new JsonObject { ["x"] = v2.x, ["y"] = v2.y },
            BoundingCube bb => BoundingBoxToJson(bb),
            BoundingRect br => BoundingRectToJson(br),
            Vertex vtx => EvalResultToJson(vtx.Position),
            // lists (e.g. Shell.Vertices) become arrays; string was handled above
            System.Collections.IEnumerable seq => new JsonArray([.. seq.Cast<object?>().Select(EvalResultToJson)]),
            _ => JsonValue.Create(result.ToString())
        };

        // Visually distinct colours for up to 8 named targets.
        // Cycles when there are more than 8 targets.
        private static readonly Color[] ScenePalette =
        [
            Color.FromArgb(204,  60,  60),  // red
            Color.FromArgb( 60, 100, 200),  // blue
            Color.FromArgb( 50, 160,  50),  // green
            Color.FromArgb(210, 130,  20),  // orange
            Color.FromArgb(130,  60, 200),  // purple
            Color.FromArgb( 20, 170, 170),  // cyan
            Color.FromArgb(180, 180,  20),  // yellow
            Color.FromArgb(200,  60, 160),  // pink
        ];

        private static string ColorToHex(Color c)
            => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

        private JsonNode InspectSceneImpl(JsonElement targets, bool includeBoundingBoxes, string? geometryFormat, bool includeImage, JsonElement imageSize, JsonElement viewDirectionEl)
        {
            // imageSize and viewDirection arrive as raw JSON because their schema types (object
            // resp. string|Vec3 union) have no direct parameter mapping in the generator
            int imageWidth = imageSize.ValueKind == JsonValueKind.Object ? GetOptionalInteger(imageSize, "width", 512) : 512;
            int imageHeight = imageSize.ValueKind == JsonValueKind.Object ? GetOptionalInteger(imageSize, "height", 512) : 512;
            // cap the image size: rendered images travel through the client's context window
            imageWidth = Math.Clamp(imageWidth, 16, 1024);
            imageHeight = Math.Clamp(imageHeight, 16, 1024);
            GeoVector viewDirection = GetOptionalViewDirection(viewDirectionEl);
            var names = new List<string>();
            if (targets.ValueKind == JsonValueKind.String)
                names.Add(targets.GetString()!);
            else if (targets.ValueKind == JsonValueKind.Array)
                foreach (var el in targets.EnumerateArray())
                    if (el.ValueKind == JsonValueKind.String && el.GetString() is string s)
                        names.Add(s);

            var objects = new JsonArray();
            var geoObjs = new List<(IGeoObject obj, Color color)>();
            var sceneBB = BoundingCube.EmptyBoundingCube;
            int colorIdx = 0;

            foreach (string name in names)
            {
                if (!namedItems.TryGetValue(name, out object? item) || item == null)
                    throw new JsonRpcException("E_NOT_FOUND", $"Workspace item '{name}' not found.");

                // Unwrap only singleton lists so multi-element lists keep their type.
                object unwrapped = UnwrapSingletonList(item);

                Color color = ScenePalette[colorIdx++ % ScenePalette.Length];

                var entry = new JsonObject { ["name"] = name };
                entry["type"] = GetItemTypeName(unwrapped);
                entry["color"] = ColorToHex(color);

                var itemGeos = ItemToRenderableGeoObjects(unwrapped).ToList();
                if (itemGeos.Count > 1)
                    entry["count"] = itemGeos.Count;

                foreach (var (go, col) in itemGeos.Select(g => (g, color)))
                    geoObjs.Add((go, col));

                var itemBB = BoundingCube.EmptyBoundingCube;
                foreach (var (go, _) in geoObjs.TakeLast(itemGeos.Count))
                    itemBB.MinMax(go.GetBoundingCube());
                if (BoundingBoxToJson(itemBB) is JsonObject bbJson)
                {
                    entry["boundingBox"] = bbJson;
                    sceneBB.MinMax(itemBB);
                }

                objects.Add(entry);
            }

            string? imageBase64 = null;
            string? imageUnavailable = "nothing to render";
            if (geoObjs.Count > 0)
                imageBase64 = WorkspaceRenderer.RenderToPngBase64(frame, geoObjs, viewDirection,
                    imageWidth, imageHeight, out imageUnavailable);

            var result = new JsonObject();
            result["objects"] = objects;
            result["sceneBoundingBox"] = BoundingBoxToJson(sceneBB); // null when nothing has an extent
            result["image"] = imageBase64;
            // Say why there is no picture instead of returning a silent null: a machine without a usable
            // OpenGL driver is a normal outcome, and the client should not keep asking for an image there.
            if (imageBase64 == null && imageUnavailable != null) result["imageUnavailable"] = imageUnavailable;
            if (imageBase64 != null)
            {
                try
                {   // debug convenience: also write the PNG to the temp directory so it can be
                    // viewed when working with the RPC debug window instead of an MCP client
                    string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ShapeIt");
                    System.IO.Directory.CreateDirectory(dir);
                    string file = System.IO.Path.Combine(dir, "inspect_scene.png");
                    System.IO.File.WriteAllBytes(file, Convert.FromBase64String(imageBase64));
                    result["imageFile"] = file;
                }
                catch (Exception) { } // never fail the call over the debug dump
            }
            return result;
        }

        private static IEnumerable<IGeoObject> ItemToRenderableGeoObjects(object item) => item switch
        {
            IGeoObject go => new[] { go },
            List<Solid> sl => sl.Cast<IGeoObject>(),
            List<Face> fl => fl.Cast<IGeoObject>(),
            List<Edge> el => el.Select(e => e.Curve3D as IGeoObject).OfType<IGeoObject>(),
            List<ICurve> cl => cl.OfType<IGeoObject>(),
            Sketch sk => SketchToGeoObjects(sk),
            ICurve2D c2d => Curve2DToGeoObject(c2d) is IGeoObject go2 ? new[] { go2 } : Array.Empty<IGeoObject>(),
            List<ICurve2D> cl2 => cl2.Select(Curve2DToGeoObject).OfType<IGeoObject>(),
            CompoundShape cs => ShapeToGeoObjects(cs),
            List<CompoundShape> csl => csl.SelectMany(ShapeToGeoObjects),
            // a point list comes from vertices() and is ordered along its curve: show it as the polyline through
            // the points. A 2d point carries no sketch plane, so it is placed in the XY plane.
            List<GeoPoint> pl => PointsToPolyline(pl),
            List<GeoPoint2D> pl2 => PointsToPolyline(pl2.Select(p => new GeoPoint(p.x, p.y, 0.0)).ToList()),
            _ => Enumerable.Empty<IGeoObject>()
        };

        private static IEnumerable<IGeoObject> PointsToPolyline(List<GeoPoint> points)
        {
            if (points.Count < 2) return Enumerable.Empty<IGeoObject>();
            Polyline polyline = Polyline.Construct();
            polyline.SetPoints(points.ToArray(), false);
            return new[] { polyline };
        }

        private static IEnumerable<IGeoObject> SketchToGeoObjects(Sketch sk)
        {
            var result = new List<IGeoObject>();
            if (sk.Curves != null)
                result.AddRange(sk.Curves.Select(c => c.MakeGeoObject(sk.Plane)).OfType<IGeoObject>());
            if (sk.Shapes != null)
                result.AddRange(sk.Shapes.SelectMany(sh => sh.MakePaths(sk.Plane)));
            return result;
        }

        private static IGeoObject? Curve2DToGeoObject(ICurve2D c2d)
        {
            Sketch? sk = c2d.UserData["MCPServer.Sketch"] as Sketch;
            return c2d.MakeGeoObject(sk?.Plane ?? Plane.XYPlane);
        }

        private static IEnumerable<IGeoObject> ShapeToGeoObjects(CompoundShape cs)
        {
            Sketch? sk = cs.UserData["MCPServer.Sketch"] as Sketch;
            return cs.MakePaths(sk?.Plane ?? Plane.XYPlane);
        }

        private JsonNode InspectSummaryImpl(JsonElement targets)
        {
            var names = new List<string>();
            if (targets.ValueKind == JsonValueKind.String)
                names.Add(targets.GetString()!);
            else if (targets.ValueKind == JsonValueKind.Array)
                foreach (var el in targets.EnumerateArray())
                    if (el.ValueKind == JsonValueKind.String && el.GetString() is string s)
                        names.Add(s);

            var objects = new JsonArray();
            foreach (string name in names)
            {
                if (!namedItems.TryGetValue(name, out object? item) || item == null)
                    throw new JsonRpcException("E_NOT_FOUND", $"Workspace item '{name}' not found.");

                item = UnwrapSingletonList(item);

                var entry = new JsonObject { ["name"] = name };
                entry["type"] = GetItemTypeName(item);
                entry["summary"] = GetItemSummary(item);
                objects.Add(entry);
            }
            return new JsonObject { ["objects"] = objects };
        }

        private static object UnwrapSingletonList(object item) => item switch
        {
            List<Solid> sl when sl.Count == 1 => sl[0],
            List<Face> fl when fl.Count == 1 => fl[0],
            List<Edge> el when el.Count == 1 => el[0],
            List<ICurve> cl when cl.Count == 1 => cl[0],
            List<ICurve2D> cl2 when cl2.Count == 1 => cl2[0],
            List<CompoundShape> csl when csl.Count == 1 => csl[0],
            List<GeoPoint> pl when pl.Count == 1 => pl[0],
            List<GeoPoint2D> pl2 when pl2.Count == 1 => pl2[0],
            // workspace.select falls back to an untyped list when MakeTypedList finds no common type
            List<object> ol when ol.Count == 1 => ol[0],
            _ => item
        };

        private static string GetItemTypeName(object item) => item switch
        {
            double => "number",
            int => "integer",
            string => "string",
            bool => "bool",
            GeoPoint => "point3",
            GeoVector => "vector3",
            GeoPoint2D => "point2",
            GeoVector2D => "vector2",
            Solid => "solid",
            Sketch => "sketch",
            Face => "face",
            Edge => "edge",
            ICurve => "curve",
            ICurve2D => "curve2d",
            CompoundShape => "shape",
            List<Solid> => "solid[]",
            List<Face> => "face[]",
            List<Edge> => "edge[]",
            List<ICurve> => "curve[]",
            List<ICurve2D> => "curve2d[]",
            List<CompoundShape> => "shape[]",
            // the formula function vertices() yields these
            List<GeoPoint> => "point3[]",
            List<GeoPoint2D> => "point2[]",
            _ => throw new JsonRpcException("E_NOT_FOUND", $"Unsupported workspace item type: {item.GetType().Name}")
        };

        private static JsonObject GetItemSummary(object item)
        {
            var s = new JsonObject();
            switch (item)
            {
                case double d:
                    s["value"] = d;
                    break;
                case int i:
                    s["value"] = i;
                    break;
                case string text:
                    s["value"] = text;
                    break;
                case bool b:
                    s["value"] = b;
                    break;
                case GeoPoint p:
                    s["x"] = p.x; s["y"] = p.y; s["z"] = p.z;
                    break;
                case GeoVector v:
                    s["x"] = v.x; s["y"] = v.y; s["z"] = v.z;
                    s["length"] = v.Length;
                    break;
                case GeoPoint2D p2:
                    s["x"] = p2.x; s["y"] = p2.y;
                    break;
                case GeoVector2D v2:
                    s["x"] = v2.x; s["y"] = v2.y;
                    s["length"] = v2.Length;
                    break;
                case Solid sld:
                    Shell shell = sld.Shells[0];
                    s["faceCount"] = shell.Faces.Length;
                    s["edgeCount"] = shell.Edges.Length;
                    SetBoundingBox(s, sld.GetBoundingCube());
                    break;
                case Sketch sk:
                    s["curveCount"] = sk.Curves.Count;
                    s["shapeCount"] = sk.Shapes.Count;
                    break;
                case Face fc:
                    SetBoundingBox(s, fc.GetBoundingCube());
                    break;
                case List<Solid> sl:
                    s["count"] = sl.Count;
                    SetBoundingBox(s, CombineBoundingBoxes(sl, x => x.GetBoundingCube()));
                    break;
                case List<Face> fl:
                    s["count"] = fl.Count;
                    SetBoundingBox(s, CombineBoundingBoxes(fl, x => x.GetBoundingCube()));
                    break;
                case List<Edge> el:
                    s["count"] = el.Count;
                    SetBoundingBox(s, CombineBoundingBoxes(el, x =>
                        x.Curve3D is IGeoObject go ? go.GetBoundingCube() : BoundingCube.EmptyBoundingCube));
                    break;
                case List<ICurve> cl:
                    s["count"] = cl.Count;
                    SetBoundingBox(s, CombineBoundingBoxes(cl, x =>
                        x is IGeoObject go ? go.GetBoundingCube() : BoundingCube.EmptyBoundingCube));
                    break;
                case List<ICurve2D> cl2:
                    s["count"] = cl2.Count;
                    SetBoundingRect(s, CombineBoundingRects(cl2, x => x.GetExtent()));
                    break;
                case List<CompoundShape> csl:
                    s["count"] = csl.Count;
                    SetBoundingRect(s, CombineBoundingRects(csl,
                        x => CombineBoundingRects(x.SimpleShapes, ss => ss.GetExtent())));
                    break;
                case List<GeoPoint> pl:
                    s["count"] = pl.Count;
                    BoundingCube pointsBox = BoundingCube.EmptyBoundingCube;
                    foreach (GeoPoint p in pl) pointsBox.MinMax(p);
                    SetBoundingBox(s, pointsBox);
                    break;
                case List<GeoPoint2D> pl2:
                    s["count"] = pl2.Count;
                    BoundingRect pointsRect = BoundingRect.EmptyBoundingRect;
                    foreach (GeoPoint2D p in pl2) pointsRect.MinMax(p);
                    SetBoundingRect(s, pointsRect);
                    break;
            }
            return s;
        }

        /// <summary>
        /// Adds the "boundingBox" property, but only for a non-empty box. An empty list of objects has
        /// no extent; "count": 0 alone says so, and a box property would have to carry infinities.
        /// </summary>
        private static void SetBoundingBox(JsonObject target, BoundingCube bb)
        {
            if (BoundingBoxToJson(bb) is JsonObject json) target["boundingBox"] = json;
        }

        /// <summary>Same as <see cref="SetBoundingBox"/> for the 2d "boundingRect" property.</summary>
        private static void SetBoundingRect(JsonObject target, BoundingRect rect)
        {
            if (BoundingRectToJson(rect) is JsonObject json) target["boundingRect"] = json;
        }

        /// <summary>
        /// Serializes a bounding box, or returns null for the empty box. The empty box is built from
        /// double.MaxValue/MinValue, so its sizes are infinite - and Infinity is not valid JSON.
        /// Serializing it would either throw or (with AllowNamedFloatingPointLiterals) hand the
        /// client an "Infinity" it has to interpret. Callers omit the property instead.
        /// </summary>
        private static JsonObject? BoundingBoxToJson(BoundingCube bb) => bb.IsEmpty ? null : new JsonObject
        {
            ["minX"] = bb.Xmin,
            ["minY"] = bb.Ymin,
            ["minZ"] = bb.Zmin,
            ["maxX"] = bb.Xmax,
            ["maxY"] = bb.Ymax,
            ["maxZ"] = bb.Zmax,
            ["sizeX"] = bb.Xmax - bb.Xmin,
            ["sizeY"] = bb.Ymax - bb.Ymin,
            ["sizeZ"] = bb.Zmax - bb.Zmin
        };

        /// <summary>Same as <see cref="BoundingBoxToJson"/> for the 2d case: null for the empty rect.</summary>
        private static JsonObject? BoundingRectToJson(BoundingRect r) => r.IsEmpty() ? null : new JsonObject
        {
            ["left"] = r.Left,
            ["bottom"] = r.Bottom,
            ["right"] = r.Right,
            ["top"] = r.Top,
            ["width"] = r.Width,
            ["height"] = r.Height
        };

        private static BoundingCube CombineBoundingBoxes<T>(IEnumerable<T> items, Func<T, BoundingCube> getBB)
        {
            var bb = BoundingCube.EmptyBoundingCube;
            foreach (var item in items)
                bb.MinMax(getBB(item));
            return bb;
        }

        private static BoundingRect CombineBoundingRects<T>(IEnumerable<T> items, Func<T, BoundingRect> getRect)
        {
            var rect = BoundingRect.EmptyBoundingRect;
            foreach (var item in items)
                rect.MinMax(getRect(item));
            return rect;
        }

        #endregion

        #region Templates and system metadata

        private static JsonObject? cachedToolsetInfo;
        private double inspectPrecision;

        /// <summary>The default for inspect.properties 'precision', mirroring the default in the toolset definition.</summary>
        private const double DefaultInspectPrecision = 1e-4;

        /// <summary>
        /// The finest precision inspect.properties accepts. The cost of the volume integration grows by
        /// roughly two orders of magnitude per decade - on a three-turn coil spring 1e-5 takes 2.5 s and
        /// 1e-6 takes 310 s, so 1e-7 would run for hours. There is no way to cancel a running call, so a
        /// single mistyped digit would block the whole application; hence the hard cap.
        /// </summary>
        private const double MinInspectPrecision = 1e-6;

        private JsonNode SystemGetInfoImpl()
        {
            if (cachedToolsetInfo == null)
            {
                cachedToolsetInfo = new JsonObject();
                var assembly = System.Reflection.Assembly.GetExecutingAssembly();
                using var stream = assembly.GetManifestResourceStream("ShapeIt.McpToolsetDefinition.json");
                if (stream != null)
                {
                    using var doc = JsonDocument.Parse(stream);
                    foreach (string prop in new[] { "toolsetId", "toolsetVersion", "schemaVersion" })
                    {
                        if (doc.RootElement.TryGetProperty(prop, out JsonElement el) && el.ValueKind == JsonValueKind.String)
                            cachedToolsetInfo[prop] = el.GetString();
                    }
                }
            }
            return cachedToolsetInfo.DeepClone();
        }

        private void TemplateBeginImpl(string name, string label, string description, string category, JsonElement tags, JsonElement parameters, JsonElement presets, JsonElement checks, string? icon, bool allowDocumentCommit)
        {
            if (parameters.ValueKind != JsonValueKind.Array) { throw new JsonRpcException("E_INVALID_PARAMETER", $"'parameters must be an array'."); }
            // before the workspace copy is pushed: a template.begin that fails here starts no recording
            if (!replayingTemplate)
            {
                TemplateParameterRules.ValidateDefinition(parameters, presets, checks);
                if (icon != null && TemplateIcon.Problem(icon) is string iconProblem) throw new JsonRpcException("E_INVALID_PARAMS", iconProblem);
            }
            namedItemClones.Push(new NamedItemClone(this));
            try
            {
                BindTemplateParameters(parameters);
                // a replay links after the arguments have replaced the defaults
                if (!replayingTemplate) LinkTemplateObjectArguments(name, parameters);
            }
            catch (Exception) when (!replayingTemplate)
            {   // no recording starts (see ProcessMethod), so nothing would pop the copy again. A replay leaves it
                // to its caller, which restores the workspace after a failing step.
                namedItemClones.Pop().Dispose();
                throw;
            }
            if (!replayingTemplate)
            {   // the construction is recorded with the defaults, so they have to be valid; a replay checks the
                // values it is given after they replaced the defaults (CheckTemplateParameterValues)
                List<ParameterProblem> problems = TemplateParameterRules.Check(parameters, checks, namedItems.Dict);
                if (problems.Count > 0)
                    AddCallWarning("The default values violate the template's own rules, the recording is built with invalid values: "
                        + string.Join(" ", problems.Select(p => p.Message)));
            }
        }

        private void BindTemplateParameters(JsonElement parameters)
        {
            foreach (var item in parameters.EnumerateArray())
            {
                string parName = RequireString(item, "name");
                if (!item.TryGetProperty("value", out JsonElement parValue)) { throw new JsonRpcException("E_INVALID_PARAMETER", $"No value found for {parName}."); }
                string? parLabel = GetOptionalString(item, "label");
                item.TryGetProperty("input", out var parInput);
                if (ObjectParameterSpec(item) is ObjectParameter objectParameter)
                {   // An object parameter (solid, profile) has no default: its 'value' names the object the template is
                    // recorded with, which does not exist when the template is replayed later. The object comes from the
                    // instantiation (argument or the user's pick); an optional one that is not given stays undefined,
                    // also when the outer workspace happens to hold an item of that name - see defined("name").
                    if (replayingTemplate) namedItems.Remove(parName);
                    else
                    {
                        try { WorkspaceSetImpl(parName, parValue, parLabel, parInput); }
                        catch (Exception ex) when (objectParameter.Optional)
                        {
                            AddCallWarning($"The optional {objectParameter.Kind} parameter '{parName}' is not defined for this recording: {ex.Message}");
                        }
                    }
                    continue;
                }
                if (parValue.ValueKind == JsonValueKind.String && TemplateParameterRules.InputString(item, "kind") == "enum"
                    && TemplateParameterRules.TryEnumLiteral(parInput, parValue.GetString()!, out object option))
                {   // "value": "sharp" is the option, not an expression naming a workspace item
                    namedItems[parName] = option;
                    continue;
                }
                if (TemplateParameterRules.InputString(item, "kind") == "curve")
                {
                    if (parValue.ValueKind == JsonValueKind.Null)
                    {   // "value": null: no default, the curve comes from the instantiation (argument or the user's
                        // pick), like an object parameter; an outer workspace item of that name must not stand in for it
                        namedItems.Remove(parName);
                        if (!replayingTemplate)
                            AddCallWarning($"The curve parameter '{parName}' has no default value, it is not defined for this recording.");
                        continue;
                    }
                    // the default may be a list of points, which WorkspaceSetImpl would take for a list of names
                    namedItems[parName] = RequireCurves(parValue, parName);
                    continue;
                }
                WorkspaceSetImpl(parName, parValue, parLabel, parInput);
            }
        }

        /// <summary>
        /// A template parameter that takes an object instead of a value (input kind "solid", "profile" or "face").
        /// <paramref name="Solid"/>: a face parameter only, the solid parameter the face belongs to.
        /// </summary>
        internal sealed record ObjectParameter(string Name, string Kind, bool Optional, bool Replace, string? Solid = null);

        internal static bool IsObjectParameterKind(string? kind) => kind == "solid" || kind == "profile" || kind == "face";

        /// <summary>
        /// The curves of a value given for a 'curve' parameter: a 3D curve, an edge (its curve), a sketch (its curves
        /// and the outlines and holes of its shapes in 3D), a list of points (the polyline through them), or a list
        /// of these. Null when something else is in it. The curves are copies, the template cannot change the curves
        /// of the document or of the workspace.
        /// </summary>
        internal static List<ICurve>? CurvesOf(object? value)
        {
            List<ICurve> res = [];
            switch (value)
            {
                case null:
                    return null;
                case ICurve curve:
                    res.Add(curve.Clone());
                    break;
                case Edge edge when edge.Curve3D != null:
                    res.Add(edge.Curve3D.Clone());
                    break;
                case Sketch sketch:
                    foreach (ICurve2D c2d in sketch.Curves)
                    {
                        if (c2d.MakeGeoObject(sketch.Plane) is ICurve c) res.Add(c);
                    }
                    foreach (CompoundShape cs in sketch.Shapes)
                    {
                        foreach (SimpleShape ss in cs.SimpleShapes)
                        {
                            foreach (Border border in ss.Holes.Prepend(ss.Outline))
                            {
                                if (border.AsPath().MakeGeoObject(sketch.Plane) is ICurve c) res.Add(c);
                            }
                        }
                    }
                    break;
                case string:
                    return null;
                case System.Collections.IEnumerable list:
                    List<object> items = list.Cast<object>().ToList();
                    if (items.Count > 0 && items.All(o => o is GeoPoint))
                    {   // a list of points is the polyline through them
                        if (items.Count < 2) return null;
                        Polyline polyline = Polyline.Construct();
                        polyline.SetPoints(items.Cast<GeoPoint>().ToArray(), false);
                        res.Add(polyline);
                    }
                    else
                    {
                        foreach (object item in items)
                        {
                            List<ICurve>? curves = CurvesOf(item);
                            if (curves == null) return null;
                            res.AddRange(curves);
                        }
                    }
                    break;
                default:
                    return null;
            }
            return res.Count > 0 ? res : null;
        }

        /// <summary>
        /// The value of a 'curve' parameter: the curve itself when there is only one, otherwise the list of curves.
        /// Expressions treat a single object and a list with one element alike (curve.Length, curve[0], count(curve)).
        /// </summary>
        internal static object CurveParameterValue(List<ICurve> curves) => curves.Count == 1 ? curves[0] : curves;

        /// <summary>
        /// The value of a 'curve' parameter given in JSON: an expression yielding curves (e.g. the name of a polyline
        /// in the workspace), an array of points ([x,y,z], {x,y,z} or point expressions) for one polyline, or an array
        /// of such arrays and curve expressions for several curves.
        /// </summary>
        private object RequireCurves(JsonElement value, string parameterName)
        {
            object? given = value.ValueKind switch
            {
                JsonValueKind.String => Evaluator.Evaluate(value.GetString(), namedItems.Dict),
                JsonValueKind.Array => CurveItems(value, parameterName),
                _ => null
            };
            List<ICurve>? curves = CurvesOf(given);
            if (curves == null) throw new JsonRpcException("E_INVALID_PARAMS", $"'{parameterName}' must be a curve: a curve, an edge or a sketch, "
                + "a list of points like [[0,0,0],[10,0,0]] for a polyline, or a list of these.");
            return CurveParameterValue(curves);
        }

        private List<object> CurveItems(JsonElement array, string parameterName)
        {
            List<object> res = [];
            foreach (JsonElement el in array.EnumerateArray())
            {
                if (el.ValueKind == JsonValueKind.Number)
                    throw new JsonRpcException("E_INVALID_PARAMS", $"'{parameterName}' must be a list of points like [[0,0,0],[10,0,0]], not a single point.");
                if (el.ValueKind == JsonValueKind.Array && el.GetArrayLength() > 0 && el[0].ValueKind == JsonValueKind.Array)
                    res.Add(CurveItems(el, parameterName)); // a nested list of points: a polyline of its own
                else if (el.ValueKind == JsonValueKind.Array || el.ValueKind == JsonValueKind.Object) res.Add(RequirePoint3D(el));
                else if (el.ValueKind == JsonValueKind.String) res.Add(Evaluator.Evaluate(el.GetString(), namedItems.Dict));
            }
            return res;
        }

        /// <summary>The object parameter described by one entry of template.begin's 'parameters', null for a value parameter.</summary>
        private static ObjectParameter? ObjectParameterSpec(JsonElement parameterSpec)
        {
            if (parameterSpec.ValueKind != JsonValueKind.Object) return null;
            if (!parameterSpec.TryGetProperty("name", out JsonElement nameEl) || nameEl.ValueKind != JsonValueKind.String) return null;
            if (!parameterSpec.TryGetProperty("input", out JsonElement input) || input.ValueKind != JsonValueKind.Object) return null;
            if (!input.TryGetProperty("kind", out JsonElement kindEl) || kindEl.ValueKind != JsonValueKind.String) return null;
            string? kind = kindEl.GetString();
            if (!IsObjectParameterKind(kind)) return null;
            bool optional = input.TryGetProperty("optional", out JsonElement o) && o.ValueKind == JsonValueKind.True;
            bool replace = input.TryGetProperty("replace", out JsonElement r) && r.ValueKind == JsonValueKind.True;
            string? solid = kind == "face" ? TemplateParameterRules.InputString(parameterSpec, "solid") : null;
            return new ObjectParameter(nameEl.GetString()!, kind!, optional, replace, solid);
        }

        /// <summary>The 'parameters' of the template.begin of a template, undefined when there are none.</summary>
        private JsonElement GetTemplateParameterSpecs(string templateName)
        {
            JsonElement prms = GetTemplateBeginParams(templateName);
            if (prms.ValueKind == JsonValueKind.Object && prms.TryGetProperty("parameters", out JsonElement parameters) && parameters.ValueKind == JsonValueKind.Array)
                return parameters;
            return default;
        }

        /// <summary>The entry of template.begin's 'parameters' with the given name, undefined when there is none.</summary>
        private JsonElement GetTemplateParameterSpec(string templateName, string parameterName)
        {
            JsonElement parameters = GetTemplateParameterSpecs(templateName);
            if (parameters.ValueKind != JsonValueKind.Array) return default;
            foreach (JsonElement item in parameters.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("name", out JsonElement n) && n.ValueKind == JsonValueKind.String && n.GetString() == parameterName)
                    return item;
            }
            return default;
        }

        /// <summary>The solid a face belongs to, null for a face of a lone shell or of no shell at all.</summary>
        public static Solid? OwningSolid(Face face) => (face.Owner as Shell)?.Owner as Solid;

        /// <summary>
        /// The face of <paramref name="copy"/> that corresponds to <paramref name="face"/> of <paramref name="original"/>,
        /// null when the face is not one of the original. Cloning a solid keeps the order of its shells and faces.
        /// </summary>
        public static Face? CorrespondingFace(Solid original, Solid copy, Face face)
        {
            for (int i = 0; i < original.Shells.Length && i < copy.Shells.Length; i++)
            {
                int index = Array.IndexOf(original.Shells[i].Faces, face);
                if (index >= 0 && index < copy.Shells[i].Faces.Length) return copy.Shells[i].Faces[index];
            }
            return null;
        }

        /// <summary>
        /// A copy of the solid of a face and the face of that copy, so that a template working on a face parameter
        /// can reach the solid (and modify it) without touching the original. A face of no solid is copied alone.
        /// </summary>
        public static (Face face, Solid? solid) CopyWithSolid(Face face)
        {
            Solid? owner = OwningSolid(face);
            if (owner != null)
            {
                Solid copy = (Solid)owner.Clone();
                if (CorrespondingFace(owner, copy, face) is Face copied) return (copied, copy);
            }
            return ((Face)face.Clone(), null);
        }

        /// <summary>The point of the surface of the face closest to p: where a point parameter with 'onFace' is put.</summary>
        public static GeoPoint PointOnFace(Face face, GeoPoint p)
        {
            return face.Surface.PointAt(face.Surface.PositionOf(p));
        }

        /// <summary>
        /// Makes the object parameters of an instantiation fit together, after the arguments have replaced the
        /// defaults: a face parameter with 'solid' fills that solid parameter with the solid the face belongs to, when
        /// it was not given, and refuses a face of another solid; a point parameter with 'onFace' is moved onto the
        /// surface of its face.
        /// </summary>
        private void LinkTemplateObjectArguments(string templateName, JsonElement parameters)
        {
            if (parameters.ValueKind != JsonValueKind.Array) return;
            foreach (JsonElement spec in parameters.EnumerateArray())
            {
                if (ObjectParameterSpec(spec) is not ObjectParameter op) continue;
                if (op.Kind != "face" || op.Solid == null) continue;
                if (!namedItems.TryGetValue(op.Name, out object? value) || UnwrapSingletonList(value) is not Face face) continue;
                Solid? owner = OwningSolid(face);
                if (!namedItems.TryGetValue(op.Solid, out object? solidValue) || solidValue == null)
                {
                    if (owner == null) throw new JsonRpcException("E_INVALID_PARAMS", $"The face parameter '{op.Name}' of template '{templateName}' got a face of no solid, so '{op.Solid}' has to be given.");
                    namedItems[op.Solid] = owner;
                }
                else if (owner == null || owner != UnwrapSingletonList(solidValue))
                    throw new JsonRpcException("E_INVALID_PARAMS", $"The face parameter '{op.Name}' of template '{templateName}' got a face that is not a face of the solid '{op.Solid}'.");
            }
            foreach (JsonElement item in parameters.EnumerateArray())
            {
                if (TemplateParameterRules.InputString(item, "onFace") is not string faceName) continue;
                string name = RequireString(item, "name");
                if (namedItems.TryGetValue(name, out object? point) && point is GeoPoint p
                    && namedItems.TryGetValue(faceName, out object? faceValue) && faceValue != null && UnwrapSingletonList(faceValue) is Face face)
                    namedItems[name] = PointOnFace(face, p);
            }
        }

        /// <summary>The object parameters of a template, in the order of their declaration.</summary>
        internal List<ObjectParameter> GetTemplateObjectParameters(string templateName)
        {
            List<ObjectParameter> res = [];
            if (templates.TryGetValue(templateName, out var jsons) && jsons.Count > 0
                && jsons[0].TryGetProperty("params", out var prms) && prms.ValueKind == JsonValueKind.Object
                && prms.TryGetProperty("parameters", out var parameters) && parameters.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in parameters.EnumerateArray())
                {
                    if (ObjectParameterSpec(item) is ObjectParameter op) res.Add(op);
                }
            }
            return res;
        }

        /// <summary>
        /// Checks the object parameters after the arguments of an instantiation have been applied: a required one must
        /// be given and of the right kind - a solid for "solid", a face for "face", a sketch or sketch geometry for "profile".
        /// </summary>
        private void CheckTemplateObjectArguments(string templateName)
        {
            List<ObjectParameter> objectParameters = GetTemplateObjectParameters(templateName);
            foreach (ObjectParameter op in objectParameters)
            {
                if (!namedItems.TryGetValue(op.Name, out object? value) || value == null)
                {
                    if (op.Optional) continue;
                    // a solid that comes with a face is missing because the face is: report the face
                    ObjectParameter? face = objectParameters.Find(f => f.Kind == "face" && f.Solid == op.Name);
                    if (face != null && (!namedItems.TryGetValue(face.Name, out object? faceValue) || faceValue == null))
                        throw new JsonRpcException("E_INVALID_PARAMS", $"Template '{templateName}' needs the face parameter '{face.Name}': pass the workspace name of a face as argument, its solid becomes '{op.Name}'.");
                    string expected = op.Kind switch { "solid" => "solid", "face" => "face", _ => "sketch" };
                    throw new JsonRpcException("E_INVALID_PARAMS", $"Template '{templateName}' needs the {op.Kind} parameter '{op.Name}': pass the workspace name of a {expected} as argument.");
                }
                object unwrapped = UnwrapSingletonList(value);
                bool ok = op.Kind switch
                {
                    "solid" => unwrapped is Solid,
                    "face" => unwrapped is Face,
                    _ => unwrapped is Sketch || unwrapped is CompoundShape || unwrapped is ICurve2D || unwrapped is IEnumerable<ICurve2D> || unwrapped is IEnumerable<CompoundShape>
                };
                if (!ok) throw new JsonRpcException("E_INVALID_PARAMS", $"The {op.Kind} parameter '{op.Name}' of template '{templateName}' got a {GetObjectTypeName(unwrapped)}.");
            }
            // a curve parameter without a default ("value": null) has to be given like an object parameter
            if (GetTemplateBeginParams(templateName) is JsonElement prms && prms.ValueKind == JsonValueKind.Object
                && prms.TryGetProperty("parameters", out JsonElement parameters) && parameters.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in parameters.EnumerateArray())
                {
                    if (TemplateParameterRules.InputString(item, "kind") != "curve") continue;
                    if (!item.TryGetProperty("value", out JsonElement value) || value.ValueKind != JsonValueKind.Null) continue;
                    if (item.TryGetProperty("input", out JsonElement input) && input.TryGetProperty("optional", out JsonElement optional)
                        && optional.ValueKind == JsonValueKind.True) continue;
                    string name = RequireString(item, "name");
                    if (!namedItems.TryGetValue(name, out object? curve) || curve == null)
                        throw new JsonRpcException("E_INVALID_PARAMS", $"Template '{templateName}' needs the curve parameter '{name}': pass the workspace name "
                            + "of a curve, an edge or a sketch, or a list of points like [[0,0,0],[10,0,0]], as argument.");
                }
            }
        }

        /// <summary>The 'params' of the template.begin of a template, undefined when there is no such template.</summary>
        internal JsonElement GetTemplateBeginParams(string templateName)
        {
            if (templates.TryGetValue(templateName, out var jsons) && jsons.Count > 0 && jsons[0].ValueKind == JsonValueKind.Object
                && jsons[0].TryGetProperty("params", out JsonElement prms) && prms.ValueKind == JsonValueKind.Object)
                return prms;
            return default;
        }

        /// <summary>
        /// Checks the parameter values of an instantiation, after they have replaced the defaults: the 'min' and 'max'
        /// of the inputs and the 'checks' of template.begin. All violations are reported in one message.
        /// </summary>
        private void CheckTemplateParameterValues(string templateName)
        {
            JsonElement prms = GetTemplateBeginParams(templateName);
            if (prms.ValueKind != JsonValueKind.Object) return;
            prms.TryGetProperty("parameters", out JsonElement parameters);
            prms.TryGetProperty("checks", out JsonElement checks);
            List<ParameterProblem> problems = TemplateParameterRules.Check(parameters, checks, namedItems.Dict);
            if (problems.Count > 0)
                throw new JsonRpcException("E_INVALID_PARAMS", $"Template '{templateName}': " + string.Join(" ", problems.Select(p => p.Message)));
        }

        private static string GetObjectTypeName(object o)
        {
            try { return GetItemTypeName(o); } catch (Exception) { return o.GetType().Name; }
        }

        /// <summary>What a template run got: copies of its input solids and the values of its value parameters.</summary>
        private sealed record TemplateRunInput(List<Solid> Solids, string Parameters);

        /// <summary>
        /// The input of a template run, right after its arguments replaced the defaults: copies of the solids of its
        /// solid and face parameters (copies, because a step might change a solid in place) and its value parameters.
        /// </summary>
        private TemplateRunInput CaptureTemplateInput(string templateName)
        {
            List<Solid> solids = new List<Solid>();
            HashSet<Solid> originals = new HashSet<Solid>(ReferenceEqualityComparer.Instance); // a solid named by a solid and a face parameter
            HashSet<string> objectNames = new HashSet<string>();
            foreach (ObjectParameter op in GetTemplateObjectParameters(templateName))
            {
                objectNames.Add(op.Name);
                if (!namedItems.TryGetValue(op.Name, out object? value) || value == null) continue;
                Solid? solid = UnwrapSingletonList(value) switch
                {
                    Solid s => s,
                    Face f => OwningSolid(f),
                    _ => null
                };
                if (solid != null && originals.Add(solid)) solids.Add((Solid)solid.Clone());
            }
            List<string> valueNames = GetTemplateParameters(templateName).Where(n => !objectNames.Contains(n)).ToList();
            string parameters = TemplateFeatures.ParameterValues(valueNames, n => namedItems.TryGetValue(n, out object? v) ? v : null);
            return new TemplateRunInput(solids, parameters);
        }

        /// <summary>Marks the new faces of the result of a template run as a feature, see <see cref="TemplateFeatures"/>.</summary>
        private void MarkTemplateFeature(string templateName, TemplateRunInput input, object? result)
        {
            List<Solid> results = result switch
            {
                Solid s => new List<Solid> { s },
                List<Solid> l => l,
                List<object> o => o.OfType<Solid>().ToList(),
                _ => new List<Solid>()
            };
            if (results.Count == 0) return;
            TemplateFeatures.Mark(results, input.Solids, templateName, GetTemplateLabel(templateName) ?? templateName, input.Parameters);
        }

        private object? TemplateCommitImpl(JsonElement result, string? resultKind, bool suffixInternalNames)
        {
            List<object> resultingObjects = IterateSelector<object>(result).ToList();
            namedItemClones.Pop().Dispose();
            return MakeTypedList(resultingObjects);
        }

        /// <summary>
        /// An object argument is the caller's workspace item: the template works on a copy, so that a step modifying
        /// it in place cannot reach outside the template. A face is copied together with its solid - the template may
        /// need the solid, and its face parameter may name a solid parameter - and a face of a solid that is an
        /// argument too becomes the face of that solid's copy.
        /// </summary>
        private static void CopyObjectArguments(List<(string name, object value)> argumentValues)
        {
            Dictionary<Solid, Solid> copies = new Dictionary<Solid, Solid>();
            for (int i = 0; i < argumentValues.Count; i++)
            {
                if (UnwrapSingletonList(argumentValues[i].value) is Solid solid)
                {
                    if (!copies.TryGetValue(solid, out Solid? copy)) copies[solid] = copy = (Solid)solid.Clone();
                    argumentValues[i] = (argumentValues[i].name, copy);
                }
            }
            for (int i = 0; i < argumentValues.Count; i++)
            {
                object value = UnwrapSingletonList(argumentValues[i].value);
                if (value is Face face)
                {
                    Solid? owner = OwningSolid(face);
                    Face? copied = null;
                    if (owner != null && copies.TryGetValue(owner, out Solid? copy)) copied = CorrespondingFace(owner, copy, face);
                    if (copied == null)
                    {
                        (copied, Solid? solidCopy) = CopyWithSolid(face);
                        if (owner != null && solidCopy != null) copies[owner] = solidCopy; // a second face of the same solid
                    }
                    argumentValues[i] = (argumentValues[i].name, copied);
                }
                else if (value is IGeoObject go && value is not Solid) argumentValues[i] = (argumentValues[i].name, go.Clone());
            }
        }

        private object? TemplateInstantiateImpl(string template, JsonElement arguments, string transform, string? name, bool explodeResult)
        {

            if (!templates.TryGetValue(template, out var jsons)) throw new JsonRpcException("E_INVALID_PARAMETER", $"Template '{template}' not found.");
            // The arguments are expressions of the caller, so they are evaluated in the caller's workspace, before
            // template.begin binds the template's own defaults: otherwise "height": "height" would see the template's
            // default instead of the caller's value, and an object parameter of the same name would not be found at all.
            List<(string name, object value)> argumentValues = [];
            if (arguments.ValueKind == JsonValueKind.Object)
            {
                foreach (var item in arguments.EnumerateObject())
                {
                    if (item.Value.ValueKind == JsonValueKind.Number) argumentValues.Add((item.Name, item.Value.GetDouble()));
                    else if (item.Value.ValueKind == JsonValueKind.String)
                    {
                        JsonElement spec = GetTemplateParameterSpec(template, item.Name);
                        if (TemplateParameterRules.InputString(spec, "kind") == "enum" && spec.TryGetProperty("input", out JsonElement input)
                            && TemplateParameterRules.TryEnumLiteral(input, item.Value.GetString()!, out object option))
                            argumentValues.Add((item.Name, option)); // "entry": "chamfer" is the option
                        else if (TemplateParameterRules.InputString(spec, "kind") == "curve")
                            argumentValues.Add((item.Name, RequireCurves(item.Value, item.Name))); // e.g. the name of a polyline
                        else argumentValues.Add((item.Name, Evaluator.Evaluate(item.Value.GetString(), namedItems.Dict)));
                    }
                    else if (item.Value.ValueKind == JsonValueKind.Array
                        && TemplateParameterRules.InputString(GetTemplateParameterSpec(template, item.Name), "kind") == "curve")
                        argumentValues.Add((item.Name, RequireCurves(item.Value, item.Name)));
                    else if (item.Value.ValueKind == JsonValueKind.True || item.Value.ValueKind == JsonValueKind.False)
                        argumentValues.Add((item.Name, item.Value.GetBoolean())); // e.g. an enum with the options true and false
                }
            }
            CopyObjectArguments(argumentValues);
            object? res = null; // the result
            TemplateRunInput? runInput = null; // what the template got, to tell its new faces from the input's
            using (Progress?.Level(CountTemplateSteps(jsons)))
            {   // use a clone of the named items dictionary during evaluation of the template
                foreach (var element in jsons)
                {
                    // templates recorded via MCP store the underscore tool names ("template_commit")
                    string methodName = NormalizeMethodName(RequireString(element, "method"));
                    if (methodName != "template.begin" && methodName != "template.commit") Progress?.Step();
                    if (methodName == "template.commit")
                    {
                        if (!element.TryGetProperty("params", out var parameters)) throw new JsonRpcException("E_INTERNAL_ERROR", $"Template '{template}' has invalid commit method.");
                        JsonElement result = RequireProperty(parameters, "result");
                        var resultKind = GetOptionalString(parameters, "resultKind");
                        var suffixInternalNames = GetOptionalBool(parameters, "suffixInternalNames", true);

                        res = TemplateCommitImpl(result, resultKind, suffixInternalNames);
                        // template.commit restored the old named items
                        if (runInput != null) MarkTemplateFeature(template, runInput, res);
                    }
                    else
                    {
                        string response = ProcessMethod(element, true);
                        // ProcessMethod turns every failure into an error response rather than throwing,
                        // so the only way to notice one is to read the response back.
                        string? failure = JsonRpcErrorMessage(response);
                        if (failure != null)
                        {
                            // template.begin pushed a clone of the named items first thing (even when it fails
                            // afterwards): restore the outer workspace
                            namedItemClones.Pop().Dispose();
                            throw new JsonRpcException("E_TEMPLATE_FAILED", failure);
                        }
                        if (stopExecution) return null;
                        if (methodName == "template.begin")
                        {   // here we overwrite the workspace values of the parameters
                            // template.begin createt a new copy of the named items, so we can safely overwrite values here without affecting the outside
                            foreach ((string parName, object value) in argumentValues) namedItems[parName] = value;
                            try
                            {
                                LinkTemplateObjectArguments(template, GetTemplateParameterSpecs(template));
                                CheckTemplateObjectArguments(template);
                                CheckTemplateParameterValues(template);
                                runInput = CaptureTemplateInput(template);
                            }
                            catch (Exception)
                            {   // like a failing step: restore the outer workspace pushed by template.begin
                                namedItemClones.Pop().Dispose();
                                throw;
                            }
                        }
                    }
                }
            }
            // now apply the transformation if there is one
            // (here the named items contain the result of the template, so the transform can refer to it)
            if (!string.IsNullOrEmpty(transform))
            {
                object m = Evaluator.Evaluate(transform, namedItems.Dict);
                if (m is ModOp mop)
                {
                    if (res is List<Solid> solids)
                    {
                        foreach (Solid s in solids)
                        {
                            s.Modify(mop);
                        }
                    }
                    else if (res is IGeoObject go)
                    {
                        go.Modify(mop);
                    }
                }
                else
                {
                    throw new JsonRpcException("E_INVALID_PARAMETER", $"Transform expression did not evaluate to a transformation.");
                }
            }

            // now save in the original named items dictionary
            if (res != null && name != null) namedItems[name] = res;
            return res;
        }

        public static readonly Dictionary<string, int> ErrorNumbers = new()
        {
            ["E_INVALID_PARAMS"] = 1001,
            ["E_NOT_FOUND"] = 1002,
            ["E_DOC_CHANGED"] = 1003,
            ["E_CENTER_OUTSIDE_FACE"] = 1203,
            ["E_REF_GONE"] = 1302,
            ["E_BOOLEAN_FAIL"] = 1401,
            ["E_NOT_IMPLEMENTED"] = 1901
        };

        public struct ParameterInfo
        {
            public string label;
            public object? defaultValue;
            public string? kind;
            public string? description;
            public string? group;
            public int order;
            /// <summary>Object parameters (kind "solid", "profile", "face") only: may be left empty.</summary>
            public bool optional;
            /// <summary>Solid parameters only: the template result takes the place of the picked document solid.</summary>
            public bool replace;
            /// <summary>Face parameters only: the solid parameter that gets the solid of the picked face.</summary>
            public string? solid;
            /// <summary>Point parameters only: the face parameter whose surface the point is put on.</summary>
            public string? onFace;
            /// <summary>Enum parameters only: the options in their order.</summary>
            public List<TemplateEnumOption>? options;
        }

        /// <summary>
        /// The 'params' of the template.begin of a template with the texts in the language of the application, for
        /// what the user sees: labels, descriptions, groups, option and preset labels, check messages. The server
        /// itself (and so every MCP client) works with the base texts of <see cref="GetTemplateBeginParams"/>.
        /// </summary>
        internal JsonElement GetLocalizedTemplateBeginParams(string templateName) => GetLocalizedTemplateBeginParams(templateName, TemplateTranslations.CurrentLanguage);

        /// <summary>Same as <see cref="GetLocalizedTemplateBeginParams(string)"/> for the given language code.</summary>
        internal JsonElement GetLocalizedTemplateBeginParams(string templateName, string language)
        {
            JsonElement prms = GetTemplateBeginParams(templateName);
            JsonElement translation = templateTranslations.ForTemplate(templateName, language);
            return translation.ValueKind == JsonValueKind.Object ? TemplateTranslations.Localize(prms, translation) : prms;
        }

        /// <summary>The label of a template in the language of the application, null when it has none.</summary>
        internal string? GetTemplateLabel(string key)
        {
            JsonElement prms = GetLocalizedTemplateBeginParams(key);
            if (prms.ValueKind == JsonValueKind.Object && prms.TryGetProperty("label", out var label) && label.ValueKind == JsonValueKind.String)
                return label.GetString();
            return null;
        }

        /// <summary>
        /// The icon of a template as SVG text, null when it has none or one that is not accepted (see
        /// <see cref="TemplateIcon.Problem"/>): template.begin checks it when recording, but a template loaded from
        /// a file was never recorded here.
        /// </summary>
        internal string? GetTemplateIcon(string key)
        {
            JsonElement prms = GetTemplateBeginParams(key);
            if (prms.ValueKind != JsonValueKind.Object || !prms.TryGetProperty("icon", out JsonElement icon) || icon.ValueKind != JsonValueKind.String) return null;
            string svg = icon.GetString()!;
            return TemplateIcon.Problem(svg) == null ? svg : null;
        }

        /// <summary>
        /// Raised when template.commit has stored a template. Whoever changes <see cref="templates"/> directly (e.g. by
        /// loading a template file) raises it with <see cref="OnTemplatesChanged"/>. On the UI thread, like all calls.
        /// </summary>
        public event Action? TemplatesChanged;

        internal void OnTemplatesChanged() => TemplatesChanged?.Invoke();

        /// <summary>The description of a template in the language of the application, null when it has none.</summary>
        internal string? GetTemplateDescription(string key)
        {
            JsonElement prms = GetLocalizedTemplateBeginParams(key);
            if (prms.ValueKind == JsonValueKind.Object && prms.TryGetProperty("description", out var description) && description.ValueKind == JsonValueKind.String)
                return description.GetString();
            return null;
        }

        public ParameterInfo GetTemplateParameterInfo(string templateName, string parameterName)
        {
            ParameterInfo res = new ParameterInfo();
            if (templates.TryGetValue(templateName, out var jsons))
            {
                if (jsons.Count > 0 && jsons[0].ValueKind == JsonValueKind.Object)
                {
                    using (new NamedItemClone(this))
                    {
                        // Replayed, not recorded: with executeTemplate false this started a recording of all later calls.
                        // template.begin pushes a workspace clone of its own, which is dropped again in the finally block.
                        int clonesBefore = namedItemClones.Count;
                        ProcessMethod(jsons[0], true); // now we should find the values of the parameters in the (temporary) namedItems
                        try
                        {
                        if (stopExecution) return res;
                        // the default comes from the replay, the texts in the language of the application
                        JsonElement prms = GetLocalizedTemplateBeginParams(templateName);
                        if (prms.ValueKind == JsonValueKind.Object)
                        {
                            if (prms.TryGetProperty("parameters", out var parameters) && parameters.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var item in parameters.EnumerateArray())
                                {
                                    if (item.ValueKind == JsonValueKind.Object)
                                    {
                                        if (item.TryGetProperty("name", out var propName) && propName.ValueKind == JsonValueKind.String)
                                        {
                                            if (propName.GetString() == parameterName)
                                            {
                                                if (item.TryGetProperty("label", out var label) && label.ValueKind == JsonValueKind.String)
                                                    res.label = label.GetString()!;
                                                namedItems.TryGetValue(parameterName, out res.defaultValue);
                                                if (item.TryGetProperty("input", out var input) && input.ValueKind == JsonValueKind.Object)
                                                {
                                                    if (input.TryGetProperty("kind", out var kind) && kind.ValueKind == JsonValueKind.String)
                                                        res.kind = kind.GetString();
                                                    if (input.TryGetProperty("description", out var description) && description.ValueKind == JsonValueKind.String)
                                                        res.description = description.GetString();
                                                    if (input.TryGetProperty("group", out var group) && group.ValueKind == JsonValueKind.String)
                                                        res.group = group.GetString();
                                                    if (input.TryGetProperty("order", out var order) && order.ValueKind == JsonValueKind.Number)
                                                        res.order = order.GetInt32();
                                                    res.optional = input.TryGetProperty("optional", out var optional) && optional.ValueKind == JsonValueKind.True;
                                                    res.replace = input.TryGetProperty("replace", out var replace) && replace.ValueKind == JsonValueKind.True;
                                                    res.solid = TemplateParameterRules.InputString(item, "solid");
                                                    res.onFace = TemplateParameterRules.InputString(item, "onFace");
                                                    if (res.kind == "enum") res.options = TemplateParameterRules.ReadEnumOptions(input);
                                                }
                                            }

                                        }
                                    }
                                }
                            }
                        }
                        }
                        finally
                        {
                            while (namedItemClones.Count > clonesBefore) namedItemClones.Pop();
                        }
                    }
                }
            }
            return res;
        }

        internal List<string> GetTemplateParameters(string templateName)
        {
            List<string> res = [];
            if (templates.TryGetValue(templateName, out var jsons))
            {
                if (jsons.Count > 0 && jsons[0].ValueKind == JsonValueKind.Object)
                {
                    if (jsons[0].TryGetProperty("params", out var prms) && prms.ValueKind == JsonValueKind.Object)
                    {
                        if (prms.TryGetProperty("parameters", out var parameters) && parameters.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var item in parameters.EnumerateArray())
                            {
                                if (item.ValueKind == JsonValueKind.Object)
                                {
                                    if (item.TryGetProperty("name", out var propName) && propName.ValueKind == JsonValueKind.String)
                                    {
                                        res.Add(propName.GetString()!);
                                    }
                                }
                            }
                        }
                    }
                }
            }
            return res;
        }

        /// <summary>
        /// Runs a template with the given parameter values. Errors are swallowed and answered with null, and
        /// a failing step only stops the run when the user cancels its dialog - that is what the interactive
        /// path has always done, so it stays that way.
        /// </summary>
        public object? ExecuteTemplate(string template, Dictionary<string, object> parameterValues)
        {
            try
            {
                return ExecuteTemplateCore(template, parameterValues, System.Threading.CancellationToken.None, stopOnError: false);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Runs a template and lets failures through, so the caller can tell "these parameters are invalid"
        /// from "the result is empty". The live preview needs that distinction to show the message of a failed
        /// assert.check instead of silently keeping the old shape.
        /// <para>
        /// Cancellation is checked between the recorded steps. A single long step - typically a boolean
        /// operation - still runs to its end, because the BRep core has no cancellation of its own.
        /// </para>
        /// </summary>
        /// <exception cref="OperationCanceledException">the token was cancelled between two steps</exception>
        /// <exception cref="JsonRpcException">a step failed; the message is the one the step reported</exception>
        public object? ExecuteTemplate(string template, Dictionary<string, object> parameterValues,
            System.Threading.CancellationToken cancellationToken)
            => ExecuteTemplateCore(template, parameterValues, cancellationToken, stopOnError: true);

        private object? ExecuteTemplateCore(string template, Dictionary<string, object> parameterValues,
            System.Threading.CancellationToken cancellationToken, bool stopOnError)
        {
            if (!templates.TryGetValue(template, out var jsons)) return null;
            int clonesBefore = namedItemClones.Count;
            TemplateRunInput? input = null;
            using (new NamedItemClone(this))
            using (Progress?.Level(CountTemplateSteps(jsons)))
            try
            {
                foreach (var element in jsons)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    // templates recorded via MCP store the underscore tool names ("template_commit")
                    string methodName = NormalizeMethodName(RequireString(element, "method"));
                    if (methodName != "template.begin" && methodName != "template.commit") Progress?.Step();
                    if (methodName == "template.commit")
                    {
                        if (!element.TryGetProperty("params", out var parameters)) throw new JsonRpcException("E_INTERNAL_ERROR", $"Template '{template}' has invalid commit method.");
                        JsonElement result = RequireProperty(parameters, "result");
                        var resultKind = GetOptionalString(parameters, "resultKind");
                        var suffixInternalNames = GetOptionalBool(parameters, "suffixInternalNames", true);

                        object? committed = TemplateCommitImpl(result, resultKind, suffixInternalNames);
                        if (input != null) MarkTemplateFeature(template, input, committed);
                        return committed;
                    }
                    else
                    {
                        string response = ProcessMethod(element, true);
                        if (stopOnError)
                        {
                            // ProcessMethod turns every failure into an error response rather than throwing,
                            // so the only way to notice one is to read the response back.
                            string? failure = JsonRpcErrorMessage(response);
                            if (failure != null) throw new JsonRpcException("E_TEMPLATE_FAILED", failure);
                        }
                        if (stopExecution) return null;
                        if (methodName == "template.begin")
                        {   // here we overwrite the workspace values of the parameters
                            foreach (var item in parameterValues)
                            {
                                namedItems[item.Key] = item.Value;
                            }
                            LinkTemplateObjectArguments(template, GetTemplateParameterSpecs(template));
                            CheckTemplateObjectArguments(template);
                            CheckTemplateParameterValues(template);
                            input = CaptureTemplateInput(template);
                        }
                    }
                }
            }
            finally
            {
                // A run that ends early - cancelled, failed or stopped - leaves the workspace copies pushed by the
                // template.begin of this template and of nested ones on the stack; template.commit would have
                // popped them. Restore them innermost first, the using above then restores the caller's workspace.
                while (namedItemClones.Count > clonesBefore) namedItemClones.Pop().Dispose();
            }
            return null;
        }

        /// <summary>The steps of a template a progress display counts: all but template.begin and template.commit.</summary>
        private static int CountTemplateSteps(List<JsonElement> jsons)
        {
            int n = 0;
            foreach (JsonElement element in jsons)
            {
                string methodName = NormalizeMethodName(RequireString(element, "method"));
                if (methodName != "template.begin" && methodName != "template.commit") n++;
            }
            return n;
        }

        /// <summary>The message of a JSON-RPC error response, null when the call succeeded.</summary>
        private static string? JsonRpcErrorMessage(string response)
        {
            try
            {
                using JsonDocument document = JsonDocument.Parse(response);
                if (!document.RootElement.TryGetProperty("error", out JsonElement error)) return null;
                return error.TryGetProperty("message", out JsonElement m) ? m.GetString() ?? "unknown error" : "unknown error";
            }
            catch (Exception)
            {
                return null;
            }
        }

        #endregion

        #region Geometry utility methods

        private Axis AxisFromJson(JsonElement axisRef)
        {
            // AxisRef can be either {standard:"X"|"Y"|"Z"} or {origin:{x,y,z}, direction:{x,y,z}}
            if (axisRef.TryGetProperty("standard", out JsonElement stdEl) && stdEl.ValueKind == JsonValueKind.String)
            {
                string std = stdEl.GetString()?.ToUpper() ?? "Z";
                return std switch
                {
                    "X" => new Axis(GeoPoint.Origin, GeoVector.XAxis),
                    "Y" => new Axis(GeoPoint.Origin, GeoVector.YAxis),
                    "Z" => new Axis(GeoPoint.Origin, GeoVector.ZAxis),
                    _ => throw new JsonRpcException("E_INVALID_PARAMS", "Unknown standard axis.")
                };
            }
            if (axisRef.TryGetProperty("origin", out JsonElement orgEl) && axisRef.TryGetProperty("direction", out JsonElement dirEl))
            {
                GeoPoint org = RequirePoint3D(orgEl, null);
                GeoVector dir = RequireVector3D(dirEl);
                try
                {
                    return new Axis(org, dir);
                }
                catch (ArgumentException ex)
                {
                    throw new JsonRpcException("E_INVALID_PARAMS", "Invalid axis: " + ex.Message);
                }
            }
            throw new JsonRpcException("E_INVALID_PARAMS", "Invalid AxisRef.");
        }

        #endregion

        #region Nested model types

        List<CompoundShape> GetProfiles(JsonElement selector)
        {
            List<CompoundShape> lcs = IterateSelector<CompoundShape>(selector).ToList();
            foreach (Sketch sketch in IterateSelector<Sketch>(selector))
            {   // a sketch name stands for the closed shapes of the sketch, as with solid.extrude
                CompoundShape? cs = sketch.GetCompoundShape();
                if (cs == null) continue;
                cs.UserData["MCPServer.Sketch"] = sketch; // not every shape GetCompoundShape returns carries it
                lcs.Add(cs);
            }
            List<ICurve2D> lc2 = IterateSelector<ICurve2D>(selector).ToList();
            List<ICurve2D> remainingCurves = [];
            for (int i = 0; i < lc2.Count; i++)
            {
                if (lc2[i].IsClosed || Precision.IsEqual(lc2[i].StartPoint, lc2[i].EndPoint))
                {
                    Border bdr = new Border(lc2[i]);
                    CompoundShape cs = new CompoundShape(new SimpleShape(bdr));
                    lcs.Add(cs);
                    cs.UserData.Add("MCPServer.Sketch", lc2[i].UserData["MCPServer.Sketch"]);
                }
                else
                {
                    remainingCurves.Add(lc2[i]);
                }
            }
            if (remainingCurves.Count > 0)
            {
                Reduce2D r2d = new Reduce2D();
                r2d.Add(remainingCurves.ToArray());
                r2d.OutputMode = Reduce2D.Mode.Paths;
                ICurve2D[] r = r2d.Reduced;
                for (int j = 0; j < r.Length; j++)
                {
                    if (r[j].IsClosed || Precision.IsEqual(r[j].StartPoint, r[j].EndPoint))
                    {
                        Border bdr = new Border(r[j]);
                        CompoundShape cs = new CompoundShape(new SimpleShape(bdr));
                        lcs.Add(cs);
                        cs.UserData.Add("MCPServer.Sketch", remainingCurves[0].UserData["MCPServer.Sketch"]);
                    }
                }
            }
            return lcs;
        }

        // Placeholder type for "profile" objects created from sketches.
        // Replace with the real CADability/ShapeIt type when you wire it up.
        internal sealed class Profile
        {
            public string? Name { get; set; }
        }

        #endregion

        #region Miscellaneous implementation helpers

        static private object? MakeTypedList(List<object> selected)
        {
            if (selected.Count == 0) return null;
            // use is-checks so that different concrete implementations of the same interface
            // (e.g. Line2D and Arc2D as ICurve2D) still yield a common typed list
            if (selected.All(x => x is Edge)) return selected.Cast<Edge>().ToList();
            if (selected.All(x => x is Face)) return selected.Cast<Face>().ToList();
            if (selected.All(x => x is Solid)) return selected.Cast<Solid>().ToList();
            if (selected.All(x => x is CompoundShape)) return selected.Cast<CompoundShape>().ToList();
            if (selected.All(x => x is ICurve2D)) return selected.Cast<ICurve2D>().ToList();
            if (selected.All(x => x is ICurve)) return selected.Cast<ICurve>().ToList();
            return null;
        }

        void IterateLoops(List<(string name, double start, double step, int count)> loopVariables, Action body)
        {
            int n = loopVariables.Count;
            int[] indices = new int[n];

            while (true)
            {
                // Aktuelle Werte setzen
                for (int i = 0; i < n; i++)
                {
                    var (name, start, step, count) = loopVariables[i];
                    double val = start + indices[i] * step;
                    namedItems[name] = val;
                }

                // Das eigentliche "Innere" der Schleife
                body();

                // "Zähler erhöhen" (wie bei verschachtelten Schleifen)
                int k = n - 1;
                while (k >= 0)
                {
                    indices[k]++;
                    if (indices[k] < loopVariables[k].count)
                        break;

                    indices[k] = 0;
                    k--;
                }

                // Wenn wir über die erste Schleife hinaus sind: fertig
                if (k < 0)
                    break;
            }
        }

        #endregion

        #region rpc.batch

        private JsonNode RpcBatchImpl(JsonElement calls, bool atomic, JsonElement repeat)
        {
            if (calls.ValueKind != JsonValueKind.Array || calls.GetArrayLength() == 0)
                throw new JsonRpcException(-32602, "Missing or empty 'calls' array");

            JsonElement[] callsArr = calls.EnumerateArray().ToArray();
            int total = callsArr.Length;
            JsonArray results = new JsonArray();
            // evaluated before the undo frame is opened: an invalid specification changes nothing
            RepeatSpec? repeatSpec = repeat.ValueKind == JsonValueKind.Undefined || repeat.ValueKind == JsonValueKind.Null
                ? null : ParseRepeatSpec(repeat);
            int iterations = 0;

            // An atomic batch runs in its own undo frame: on failure everything it did is rolled
            // back, on success it becomes a single undo step. Undo frames cannot be nested, so when
            // the caller opened one itself the batch runs inside that frame and shares its fate.
            UndoFrameState? transaction = null;
            // Not while a template is replayed: it cannot change the document, so there is nothing to roll back,
            // a failing step fails the whole template anyway, and the replay may run on a background thread,
            // where the undo system must not be touched.
            if (atomic && !replayingTemplate)
            {
                if (currentUndoFrame == null) transaction = OpenUndoFrameState("rpc.batch", isInternal: true);
                else AddCallWarning($"The batch runs inside the undo frame '{currentUndoFrame.Id}' opened with undo.begin, so a failing call is not rolled back on its own. Close that frame with undo.end or undo.cancel for a self-contained transaction.");
            }
            bool frameClosed = transaction == null;

            try
            {
                bool hasError = repeatSpec == null
                    ? RunBatchCalls(callsArr, results)
                    : RunRepeatedBatchCalls(callsArr, repeatSpec, ref results, out iterations);
                int executed = results.Count;
                string summary;
                if (repeatSpec == null)
                {
                    summary = hasError
                        ? $"Stopped at call {executed - 1} of {total} " +
                          $"({results[executed - 1]!["method"]?.GetValue<string>()}): " +
                          $"{results[executed - 1]!["error"]?.GetValue<string>()}"
                        : $"Completed all {executed} of {total} calls successfully.";
                }
                else
                {
                    summary = hasError
                        ? $"Stopped in iteration {iterations} at call {executed - 1} of {total} " +
                          $"({results[executed - 1]!["method"]?.GetValue<string>()}): " +
                          $"{results[executed - 1]!["error"]?.GetValue<string>()}"
                        : $"Completed {iterations} iteration(s) of {total} calls successfully; the results are those of the last iteration.";
                }

                if (!hasError)
                {
                    if (transaction != null)
                    {
                        currentUndoFrame = null;
                        CloseUndoFrameState(transaction);
                        frameClosed = true;
                    }
                    JsonObject batchResult = new JsonObject
                    {
                        ["summary"] = summary,
                        ["results"] = results
                    };
                    if (repeatSpec != null) batchResult["iterations"] = iterations;
                    return batchResult;
                }

                string rollbackNote = "";
                if (transaction != null)
                {
                    currentUndoFrame = null;
                    bool documentChangesUndone = RollBackUndoFrameState(transaction);
                    frameClosed = true;
                    rollbackNote = documentChangesUndone
                        ? " All changes made by this batch were rolled back."
                        : " The batch had made no document changes to roll back; the workspace was restored.";
                }
                throw new JsonRpcException(-32000, summary + rollbackNote + " Results: " + results.ToJsonString());
            }
            finally
            {
                // Safety net for an unexpected exception: an undo frame left open would collect every
                // later change into one step, including edits the user makes in the application.
                if (transaction != null && !frameClosed)
                {
                    currentUndoFrame = null;
                    try { RollBackUndoFrameState(transaction); } catch (Exception) { }
                }
            }
        }

        /// <summary>
        /// The 'repeat' specification of an rpc.batch: a loop variable, a fixed count and/or a 'while' condition.
        /// A loop over a list ('over') sets the variable to the elements instead: <see cref="OverName"/> is the
        /// workspace name of the list, <see cref="OverItems"/> the elements of any other selector, collected once.
        /// </summary>
        private sealed record RepeatSpec(string? Variable, double Start, double Step, int? Count, string? While,
            string? OverName = null, List<object>? OverItems = null, string? Index = null)
        {
            public bool IsOver => OverName != null || OverItems != null;
        }

        /// <summary>Upper bound of the iterations of a repeated batch, so that a 'while' that never fails cannot hang the application.</summary>
        internal const int MaxBatchIterations = 10000;

        private RepeatSpec ParseRepeatSpec(JsonElement repeat)
        {
            if (repeat.ValueKind != JsonValueKind.Object) throw new JsonRpcException(-32602, "Invalid params: 'repeat' must be an object.");
            string? variable = GetOptionalString(repeat, "variable");
            string? whileExpr = GetOptionalString(repeat, "while");
            string? index = GetOptionalString(repeat, "index");
            if (repeat.TryGetProperty("over", out JsonElement overEl) && overEl.ValueKind != JsonValueKind.Null)
                return ParseRepeatOver(repeat, overEl, variable, whileExpr, index);
            if (index != null) throw new JsonRpcException(-32602, "Invalid params: 'repeat.index' is only valid with 'over'; a counting loop uses 'variable' as its index.");
            double start = GetOptionalDouble(repeat, "start", 0.0);
            double step = GetOptionalDouble(repeat, "step", 1.0);
            int? count = repeat.TryGetProperty("count", out JsonElement countEl) && countEl.ValueKind != JsonValueKind.Null
                ? RequireInteger(countEl) : null;
            if (count == null && whileExpr == null)
                throw new JsonRpcException(-32602, "Invalid params: 'repeat' needs 'count', 'while', 'over' or a combination.");
            if (count < 0) throw new JsonRpcException(-32602, $"Invalid params: 'repeat.count' must not be negative, but is {count}.");
            if (count > MaxBatchIterations) throw new JsonRpcException(-32602, $"Invalid params: 'repeat.count' {count} exceeds the limit of {MaxBatchIterations} iterations.");
            return new RepeatSpec(variable, start, step, count, whileExpr);
        }

        /// <summary>
        /// Parses a loop over the elements of a list ('repeat.over'). A workspace name is read again in every
        /// iteration, so the loop sees the elements rebound after a call changed their topology; the elements of
        /// any other selector (query, names, uiSelection) are collected once before the loop.
        /// </summary>
        private RepeatSpec ParseRepeatOver(JsonElement repeat, JsonElement overEl, string? variable, string? whileExpr, string? index)
        {
            if (variable == null) throw new JsonRpcException(-32602, "Invalid params: 'repeat.over' needs 'variable', the name the current element is stored under.");
            foreach (string counting in new[] { "count", "start", "step" })
                if (repeat.TryGetProperty(counting, out JsonElement el) && el.ValueKind != JsonValueKind.Null)
                    throw new JsonRpcException(-32602, $"Invalid params: 'repeat.{counting}' cannot be combined with 'over': the loop runs once per element. Use 'index' for the position and 'while' to stop early.");
            if (variable == index) throw new JsonRpcException(-32602, $"Invalid params: 'repeat.variable' and 'repeat.index' must be different names, but both are '{variable}'.");
            string? overName = null;
            List<object>? overItems = null;
            int count;
            if (overEl.ValueKind == JsonValueKind.String)
            {
                overName = overEl.GetString()!;
                count = RepeatOverElements(overName).Count;
            }
            else
            {
                overItems = IterateSelector<object>(overEl).ToList();
                count = overItems.Count;
            }
            if (count > MaxBatchIterations) throw new JsonRpcException(-32602, $"Invalid params: 'repeat.over' has {count} elements, which exceeds the limit of {MaxBatchIterations} iterations.");
            return new RepeatSpec(variable, 0.0, 1.0, count, whileExpr, overName, overItems, index);
        }

        /// <summary>The elements of the workspace entry a 'repeat.over' loop runs over; a single object is a list of one.</summary>
        private System.Collections.IList RepeatOverElements(string name)
        {
            if (!namedItems.TryGetValue(name, out object? value)) throw NamedItemNotFound(name);
            if (value is System.Collections.IList list && value is not string) return list;
            return new object[] { value! };
        }

        /// <summary>
        /// Sets the loop variable (and the index) of iteration <paramref name="i"/>. Returns an error text when the
        /// list a 'repeat.over' loop runs over no longer has the length it had when the loop started.
        /// </summary>
        private string? SetLoopVariable(RepeatSpec spec, int i)
        {
            if (spec.IsOver)
            {
                System.Collections.IList elements = spec.OverName != null ? RepeatOverElements(spec.OverName) : spec.OverItems!;
                if (elements.Count != spec.Count)
                    return $"'repeat.over' runs over '{spec.OverName}', which had {spec.Count} element(s) when the loop started but has {elements.Count} in iteration {i + 1}. Do not change the length of the list inside the loop; collect the results under another name.";
                object element = elements[i]!;
                // the workspace names a solid after its key; the loop variable is only an alias and must not rename it
                string? solidName = (element as Solid)?.Name;
                namedItems[spec.Variable!] = element;
                if (element is Solid solid) solid.Name = solidName;
                if (spec.Index != null) namedItems[spec.Index] = (double)i;
            }
            else if (spec.Variable != null) namedItems[spec.Variable] = spec.Start + i * spec.Step;
            return null;
        }

        /// <summary>
        /// Runs the calls of a batch once per iteration of <paramref name="spec"/>. Before each iteration the loop
        /// variable (the counter or the current element of 'over') is set in the workspace and the 'while' condition is checked. <paramref name="results"/> receives
        /// the result entries of the last iteration that ran; <paramref name="iterations"/> counts the iterations
        /// started, including a failing one. Returns true when a call failed.
        /// </summary>
        private bool RunRepeatedBatchCalls(JsonElement[] callsArr, RepeatSpec spec, ref JsonArray results, out int iterations)
        {
            iterations = 0;
            int limit = spec.Count ?? MaxBatchIterations;
            // a pure 'while' loop has no known length: it shows the running iteration alone
            using IDisposable? progressLevel = Progress?.Level(spec.Count ?? TemplateProgress.Unknown);
            for (int i = 0; i < limit; i++)
            {
                string? loopError = SetLoopVariable(spec, i);
                if (loopError != null)
                {
                    results = new JsonArray { new JsonObject { ["index"] = 0, ["method"] = "repeat", ["error"] = loopError } };
                    iterations = i + 1;
                    return true;
                }
                if (spec.While != null)
                {
                    object condition;
                    try { condition = Evaluator.Evaluate(spec.While, namedItems.Dict); }
                    catch (Exception ex)
                    {
                        results = new JsonArray { new JsonObject { ["index"] = 0, ["method"] = "repeat", ["error"] = $"'while' expression '{spec.While}' could not be evaluated: {ex.Message}" } };
                        iterations = i + 1;
                        return true;
                    }
                    if (condition is not bool run)
                    {
                        results = new JsonArray { new JsonObject { ["index"] = 0, ["method"] = "repeat", ["error"] = $"'while' must evaluate to true or false, but '{spec.While}' gave {condition}." } };
                        iterations = i + 1;
                        return true;
                    }
                    if (!run) return false;
                    if (spec.Count == null && i == MaxBatchIterations - 1)
                        AddCallWarning($"The 'while' condition was still true after {MaxBatchIterations} iterations; the loop was stopped there.");
                }
                Progress?.Step();
                iterations = i + 1;
                JsonArray iterationResults = new JsonArray();
                bool hasError = RunBatchCalls(callsArr, iterationResults);
                results = iterationResults;
                if (hasError) return true;
            }
            return false;
        }

        /// <summary>
        /// Runs the calls of a batch in order and collects one result entry per call. Stops at the
        /// first failing call and returns true in that case.
        /// </summary>
        private bool RunBatchCalls(JsonElement[] callsArr, JsonArray results)
        {
            using IDisposable? progressLevel = Progress?.Level(callsArr.Length);
            for (int i = 0; i < callsArr.Length; i++)
            {
                JsonElement callEl = callsArr[i];
                Progress?.Step();

                if (!callEl.TryGetProperty("method", out var methodEl) || methodEl.ValueKind != JsonValueKind.String)
                {
                    results.Add(new JsonObject
                    {
                        ["index"] = i,
                        ["method"] = "(unknown)",
                        ["error"] = "Missing 'method' field"
                    });
                    return true;
                }

                string method = methodEl.GetString()!;
                int callId = callEl.TryGetProperty("id", out var idEl) && idEl.TryGetInt32(out int idInt) ? idInt : i;
                JsonElement paramsEl = callEl.TryGetProperty("params", out var p) ? p : default;

                if (callEl.TryGetProperty("when", out JsonElement whenEl) && whenEl.ValueKind == JsonValueKind.String)
                {   // a conditional call, typically in a template: e.g. "defined(\"hull\")" for an optional parameter
                    string? error = null;
                    bool run = false;
                    try
                    {
                        object condition = Evaluator.Evaluate(whenEl.GetString(), namedItems.Dict);
                        if (condition is bool b) run = b;
                        else error = $"'when' must evaluate to true or false, but '{whenEl.GetString()}' gave {condition}.";
                    }
                    catch (Exception ex) { error = $"'when' expression '{whenEl.GetString()}' could not be evaluated: {ex.Message}"; }
                    if (error != null)
                    {
                        results.Add(new JsonObject { ["index"] = i, ["method"] = method, ["error"] = error });
                        return true;
                    }
                    if (!run)
                    {
                        results.Add(new JsonObject { ["index"] = i, ["method"] = method, ["skipped"] = true });
                        continue;
                    }
                }

                string rpcResponse = ProcessMethod(method, callId, paramsEl);

                JsonNode? rpcDoc = null;
                try { rpcDoc = JsonNode.Parse(rpcResponse); } catch { }

                if (rpcDoc?["error"] is JsonNode errNode)
                {
                    results.Add(new JsonObject
                    {
                        ["index"] = i,
                        ["method"] = method,
                        ["error"] = errNode["message"]?.GetValue<string>() ?? "Unknown error"
                    });
                    return true;
                }

                results.Add(new JsonObject
                {
                    ["index"] = i,
                    ["method"] = method,
                    ["result"] = rpcDoc?["result"]?.DeepClone() ?? new JsonObject()
                });
            }
            return false;
        }

        #endregion

    }
}
