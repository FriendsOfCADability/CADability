using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;
using ACadSharp.XData;
using CSMath;
using CADability.GeoObject;
using CADability.Shapes;
using CADability.Curve2D;
using CADability.Attribute;
using PlaneSurface = CADability.GeoObject.PlaneSurface;
using System.Drawing;
using Color = System.Drawing.Color;

namespace CADability.DXF
{
    /// <summary>
    /// Imports a DXF file, converts it to a project
    /// </summary>
    public class Import
    {
        private CadDocument doc;
        private Project project;
        private Dictionary<string, GeoObject.Block> blockTable;
        private Dictionary<string, ColorDef> layerColorTable;
        private Dictionary<string, Attribute.Layer> layerTable;
        private IDxfProgress progress;
        /// <summary>
        /// Greater than zero while the entities of a block definition are converted. A ByBlock
        /// color only has a meaning there: it is the color of the INSERT (or DIMENSION) that places
        /// the block.
        /// </summary>
        private int blockDefinitionDepth;
        /// <summary>
        /// Stand-ins for the linetype and lineweight of block contents that are only known when the
        /// block is placed: ByBlock, and ByLayer on layer "0". CADability has nothing like
        /// <see cref="ColorDef.CDfromParent"/> or <see cref="Attribute.Layer.FromParent"/> for these, so they are not part of the project's lists
        /// and are replaced in every placed copy of the block, see <see cref="ResolveLayerZero(GeoObject.Block, Entity)"/>.
        /// </summary>
        private readonly LinePattern byLayerPattern = new LinePattern("ByLayer"), byBlockPattern = new LinePattern("ByBlock");
        private readonly LineWidth byLayerWidth = new LineWidth("ByLayer", 0.0), byBlockWidth = new LineWidth("ByBlock", 0.0);
        /// <summary>
        /// Line hatch styles with a stand-in line width, for pattern hatches in block definitions. Like the stand-ins
        /// they are not part of the project.
        /// </summary>
        private readonly List<HatchStyleLines> standInHatchStyles = new List<HatchStyleLines>();
        /// <summary>
        /// Read from the setting "DxfDwg.ImportDimension" (Import Dimension in the export settings
        /// of the control center): 0, "As Block", is the default, and a DIMENSION then keeps the
        /// picture AutoCAD drew. With 1, "As Dimension", it is rebuilt as CADability's own
        /// <see cref="GeoObject.Dimension"/>, which can be measured and edited but is redrawn by
        /// CADability's style engine and will not match the original line for line.
        /// </summary>
        private bool dimensionsAsDimension;
        /// <summary>
        /// The dimension styles this import created, each with an untouched copy to compare new
        /// candidates with. The style itself cannot be compared: drawing a dimension creates
        /// its <see cref="Attribute.DimensionStyle.HatchStyleSolid"/>, which
        /// <see cref="Attribute.DimensionStyle.SameData"/> compares as well.
        /// </summary>
        private List<(Attribute.DimensionStyle pristine, Attribute.DimensionStyle used)> importedDimensionStyles;
        /// <summary>
        /// The default of the setting "DxfDwg.MaxImportObjects", see <see cref="maxImportObjects"/>. An imported object takes
        /// about 650 bytes, and up to 1.6 KB while the blocks are copied, so this allows about 1.6 GB.
        /// </summary>
        internal const int DefaultMaxImportObjects = 1000000;
        /// <summary>
        /// The most objects the INSERTs of a drawing may create, from the setting "DxfDwg.MaxImportObjects". Every INSERT gets
        /// its own copy of the block, so nested blocks multiply: a file of a few KB with 10 INSERTs per level over 8 levels
        /// expands to 10^8 objects and exhausted the memory. When the copies exceed this number, the import stops with a
        /// <see cref="DxfImportLimitException"/>.
        /// </summary>
        private long maxImportObjects;
        /// <summary>
        /// The number of objects all INSERTs and DIMENSIONs have created so far, see <see cref="maxImportObjects"/>.
        /// </summary>
        private long expandedObjects;
        /// <summary>
        /// The number of objects in each copy of a block made by <see cref="CopyBlock"/>, so that a block containing such
        /// copies is counted without visiting all their contents again.
        /// </summary>
        private Dictionary<IGeoObject, long> copiedBlockSizes;

        /// <summary>
        /// Reads the DXF file <paramref name="fileName"/> with ACadSharp. The file is read into memory first; when its OBJECTS
        /// section, which holds no geometry, is malformed, the file is read again without that section. Nothing is converted yet:
        /// get <see cref="Project"/> to convert the drawing. Reading errors propagate as the exceptions of ACadSharp. A DWG file
        /// is recognized by its content and read with the DWG reader, whatever the extension of the file name.
        /// </summary>
        /// <param name="fileName">path of the DXF or DWG file</param>
        public Import(string fileName)
            : this(fileName, null)
        {
        }
        /// <summary>
        /// Reads the DXF or DWG file <paramref name="fileName"/> like <see cref="Import(string)"/> and reports the progress of
        /// reading the file here and of converting it later in <see cref="Project"/> to <paramref name="progress"/>. Reading
        /// takes the first 60 percent, converting the model space and the paper space 20 percent each.
        /// <see cref="IDxfProgress.SetCompleted"/> is called when the conversion is done or when reading or converting fails.
        /// </summary>
        /// <param name="fileName">path of the DXF or DWG file</param>
        /// <param name="progress">receives the progress, may be null</param>
        public Import(string fileName, IDxfProgress progress)
        {
            this.progress = progress;
            try
            {
                Read(fileName);
            }
            catch
            {
                SetProcessCompleted();
                throw;
            }
        }

        private void Read(string fileName)
        {
            SetProgressStepIncrement(30);
            ACadVersion version = GetDrawingVersion(fileName, out bool isDwg);
            byte[] raw;
            using (var fs = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                raw = new byte[fs.Length];
                fs.Read(raw, 0, raw.Length);
            }
            DoProgressStep();
            using (var stream = new MemoryStream(raw))
            {
                try
                {
                    using (ICadReader reader = isDwg ? (ICadReader)new DwgReader(stream) : NewDxfReader(stream))
                    {
                        // ACadSharp leaves out an entity it cannot read and only reports it here
                        reader.OnNotification += TraceReaderError;
                        doc = reader.Read();
                    }
                }
                catch (Exception)
                {
                    if (isDwg) throw; // the OBJECTS fallback below only makes sense for DXF
                    // The OBJECTS section is the last DXF section and contains non-geometric
                    // data (dictionaries, layouts, xrecords). Geometry lives in HEADERS,
                    // TABLES, BLOCKS, and ENTITIES — all read before OBJECTS.
                    // When OBJECTS is malformed (DxfException, NullReferenceException, etc.)
                    // we fall back to a read that stops before it, so geometry still imports.
                    doc = ReadWithoutObjectsSection(raw);
                    if (doc == null) throw; // OBJECTS was not the problem — re-throw
                }
            }
            DoProgressStep();
        }

        private void SetProgressStepIncrement(double increment)
        {
            if (progress != null) progress.SetStepIncrement(increment);
        }

        private void DoProgressStep(int doneSteps = 1)
        {
            if (progress != null) progress.DoStep(doneSteps);
        }

        private void SetProcessCompleted()
        {
            if (progress != null) progress.SetCompleted();
        }

        // Retries reading by presenting the file content only up to (but not including)
        // the OBJECTS section.  Returns null if the OBJECTS section boundary cannot be
        // located (meaning something earlier in the file caused the original error).
        private static CadDocument ReadWithoutObjectsSection(byte[] raw)
        {
            // The section header is a group-0 entity followed by SECTION / group-2 / OBJECTS.
            // Match both CRLF and LF line endings.
            byte[][] markers = new byte[][]
            {
                Encoding.ASCII.GetBytes("  0\r\nSECTION\r\n  2\r\nOBJECTS\r\n"),
                Encoding.ASCII.GetBytes("  0\nSECTION\n  2\nOBJECTS\n"),
            };

            int cutAt = -1;
            foreach (byte[] marker in markers)
            {
                int pos = IndexOf(raw, marker);
                if (pos >= 0) { cutAt = pos; break; }
            }

            if (cutAt < 0) return null; // OBJECTS boundary not found — original error is elsewhere

            // Build a valid minimal DXF ending: EOF group.
            byte[] eof = Encoding.ASCII.GetBytes("  0\r\nEOF\r\n");
            byte[] truncated = new byte[cutAt + eof.Length];
            Array.Copy(raw, truncated, cutAt);
            Array.Copy(eof, 0, truncated, cutAt, eof.Length);

            using (MemoryStream ms = new MemoryStream(truncated))
            using (DxfReader reader = NewDxfReader(ms))
                return reader.Read();
        }

        private static void TraceReaderError(object sender, NotificationEventArgs e)
        {
            if (e.NotificationType != NotificationType.Error) return;
            System.Diagnostics.Trace.WriteLine("dxf: " + e.Message + (e.Exception != null ? ": " + e.Exception.Message : ""));
        }

        /// <summary>
        /// A DXF reader that keeps ACadSharp's cache of DXF maps when it is disposed. By default every reader empties
        /// that cache, which all readers and writers of the process share, and a reader or writer that is just then
        /// fetching a map on another thread gets none: it fails with a NullReferenceException, which the reader
        /// takes for a broken entity and leaves the entity out. So of two files imported at the same time, one could
        /// lose an entity or fail altogether. The cache holds one map per type of entity and table entry.
        /// </summary>
        internal static DxfReader NewDxfReader(Stream stream)
        {
            DxfReader reader = new DxfReader(stream);
            reader.Configuration.ClearCache = false;
            return reader;
        }

        private static int IndexOf(byte[] haystack, byte[] needle)
        {
            int limit = haystack.Length - needle.Length;
            for (int i = 0; i <= limit; i++)
            {
                bool match = true;
                for (int j = 0; j < needle.Length; j++)
                {
                    if (haystack[i + j] != needle[j]) { match = false; break; }
                }
                if (match) return i;
            }
            return -1;
        }

        // The drawing versions ACadSharp can read. DXF reaches back to R11/R12, DWG to R10;
        // anything older has to be converted by the writing application before CADability gets
        // to see it - DwgReader throws CadNotSupportedException for R9 and earlier. The R10 and
        // R11/R12 DWG reader exists only in the FriendsOfCADability fork of ACadSharp, upstream
        // still refuses everything older than R13 (DomCR/ACadSharp#781).
        // The compatibility table in https://github.com/DomCR/ACadSharp#compatible-dwgdxf-versions
        // marks R13 (AC1012) as unreadable, but that is the writer's limit showing through:
        // DwgWriter does throw for AC1012, DwgReader does not. Its R13 path is implemented, not
        // aliased to R14 - the header and object readers carry ~40 R13/R14 branches and two spots
        // that separate R13 from R14 (the R14-only byte in dictionaries, the R14+ leader offset).
        // It is untested though: ACadSharp ships no R13 sample, so nothing exercises it. Letting
        // it through costs nothing when it does not work, because the caller reports the reader's
        // exception either way, and gains the import when it does.
        private static readonly ACadVersion[] readableDxfVersions =
        {
            ACadVersion.AC1009, // R11, R12
            ACadVersion.AC1012, // R13
            ACadVersion.AC1014, // R14
            ACadVersion.AC1015, // 2000, 2000i, 2002
            ACadVersion.AC1018, // 2004, 2005, 2006
            ACadVersion.AC1021, // 2007, 2008, 2009
            ACadVersion.AC1024, // 2010, 2011, 2012
            ACadVersion.AC1027, // 2013 - 2017
            ACadVersion.AC1032, // 2018 - 2020
        };

        private static readonly ACadVersion[] readableDwgVersions =
        {
            ACadVersion.AC1006, // R10
            ACadVersion.AC1009, // R11, R12
            ACadVersion.AC1012, // R13 - implemented but not covered by any ACadSharp test
            ACadVersion.AC1014, // R14
            ACadVersion.AC1015, // 2000, 2000i, 2002
            ACadVersion.AC1018, // 2004, 2005, 2006
            ACadVersion.AC1021, // 2007, 2008, 2009
            ACadVersion.AC1024, // 2010, 2011, 2012
            ACadVersion.AC1027, // 2013 - 2017
            ACadVersion.AC1032, // 2018 - 2020
        };

        private static readonly byte[] acadVerMarker = Encoding.ASCII.GetBytes("$ACADVER");

        /// <summary>
        /// Tells whether <see cref="Project.ReadFromFile(string, string)"/> can read this DXF or
        /// DWG file, judged by the drawing version stored in the file itself. Which of the two
        /// formats it is comes from the content, not from the extension. Only the head of the
        /// file is looked at, so this is cheap enough to call before every import.
        /// </summary>
        /// <param name="fileName">Path of the DXF or DWG file to test</param>
        /// <returns>true if the version is one that can be read</returns>
        /// <exception cref="IOException">The file cannot be opened at all, which is not a
        /// version problem and therefore not reported as an unsupported version.</exception>
        public static bool CanImportVersion(string fileName)
        {
            return CanImportVersion(fileName, out _);
        }

        /// <summary>
        /// Same as <see cref="CanImportVersion(string)"/>, but also reports the version found in
        /// the file so that a caller can name it in an error message.
        /// </summary>
        /// <param name="fileName">Path of the DXF or DWG file to test</param>
        /// <param name="versionName">Receives the drawing version found in the file, e.g.
        /// "AC1015" for AutoCAD 2000, or an empty string when the file carries no version</param>
        /// <returns>true if the version is one that can be read</returns>
        /// <exception cref="IOException">The file cannot be opened at all, which is not a
        /// version problem and therefore not reported as an unsupported version.</exception>
        public static bool CanImportVersion(string fileName, out string versionName)
        {
            ACadVersion version = GetDrawingVersion(fileName, out bool isDwg);
            versionName = version == ACadVersion.Unknown ? "" : version.ToString().Replace('_', '.');

            if (isDwg) return Array.IndexOf(readableDwgVersions, version) >= 0;

            // A DXF without a $ACADVER header still gets its chance: ACadSharp falls back to a
            // generic reader for those instead of refusing them.
            if (version == ACadVersion.Unknown) return true;
            return Array.IndexOf(readableDxfVersions, version) >= 0;
        }

        /// <summary>
        /// Reads the drawing version out of the head of a DXF or DWG file. A DWG starts with its
        /// six character version tag, a DXF carries the tag as the value of the $ACADVER header
        /// variable - as plain ASCII in the text and in the binary encoding alike.
        /// </summary>
        private static ACadVersion GetDrawingVersion(string fileName, out bool isDwg)
        {
            isDwg = false;
            byte[] head = ReadFileHead(fileName, 0x20000);
            if (head.Length < 6) return ACadVersion.Unknown;

            // "AC" followed by a digit: a DWG version tag. No DXF starts like that, a text DXF
            // begins with a group code and a binary one with "AutoCAD Binary DXF".
            if (head[0] == (byte)'A' && head[1] == (byte)'C' && head[2] >= (byte)'0' && head[2] <= (byte)'9')
            {
                isDwg = true;
                return VersionFromName(Encoding.ASCII.GetString(head, 0, 6));
            }

            int pos = IndexOf(head, acadVerMarker);
            if (pos < 0) return ACadVersion.Unknown;
            return VersionAfterMarker(head, pos + acadVerMarker.Length);
        }

        // Scans forward from the $ACADVER marker for the version tag. What sits in between is the
        // group code - "  1" in a text DXF, two non printable bytes in a binary one - and is
        // skipped over because a version tag is at least four characters long.
        private static ACadVersion VersionAfterMarker(byte[] raw, int start)
        {
            int limit = Math.Min(raw.Length, start + 64);
            int i = start;
            while (i < limit)
            {
                if (!IsVersionChar(raw[i])) { i++; continue; }

                int tokenStart = i;
                while (i < limit && IsVersionChar(raw[i])) i++;
                if (i - tokenStart >= 4)
                {
                    ACadVersion version = VersionFromName(Encoding.ASCII.GetString(raw, tokenStart, i - tokenStart));
                    if (version != ACadVersion.Unknown) return version;
                }
            }
            return ACadVersion.Unknown;
        }

        private static bool IsVersionChar(byte b)
        {
            return (b >= (byte)'0' && b <= (byte)'9')
                || (b >= (byte)'A' && b <= (byte)'Z')
                || (b >= (byte)'a' && b <= (byte)'z')
                || b == (byte)'.' || b == (byte)'_';
        }

        // The names in the files ("AC1015", "AC1.50") differ from the enum members only in the
        // separator, which cannot be a dot in C#.
        private static ACadVersion VersionFromName(string name)
        {
            if (Enum.TryParse(name.Replace('.', '_').ToUpperInvariant(), out ACadVersion version)
                && Enum.IsDefined(typeof(ACadVersion), version))
                return version;
            return ACadVersion.Unknown;
        }

        private static byte[] ReadFileHead(string fileName, int maxBytes)
        {
            using (FileStream fs = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                int count = (int)Math.Min(maxBytes, fs.Length);
                byte[] buffer = new byte[count];
                int read = 0;
                while (read < count)
                {
                    int n = fs.Read(buffer, read, count - read);
                    if (n <= 0) break;
                    read += n;
                }
                if (read < count) Array.Resize(ref buffer, read);
                return buffer;
            }
        }

        // Converts one entity and adds the result to the model. A failing entity is traced
        // and skipped so it cannot abort the rest of the import.
        private void ConvertAndAdd(Entity item, Model model, ref int converted, ref int empty, ref int failed)
        {
            try
            {
                IGeoObject geoObject = GeoObjectFromEntity(item);
                if (geoObject != null && !geoObject.HasValidData())
                {   // e.g. a line of length 0 or a circle with radius 0, which Model.Add used to drop
                    System.Diagnostics.Trace.WriteLine("dxf: degenerate " + item.GetType().Name + " skipped (handle " + item.Handle.ToString("X") + ")");
                    empty++;
                }
                else if (geoObject != null)
                {
                    model.Add(geoObject);
                    converted++;
                }
                else
                {
                    System.Diagnostics.Trace.WriteLine("dxf: no geometry created for " + item.GetType().Name + " (handle " + item.Handle.ToString("X") + ")");
                    empty++;
                }
            }
            catch (Exception ex) when (!IsFatal(ex))
            {
                System.Diagnostics.Trace.WriteLine("dxf: failed to import " + item.GetType().Name + " (handle " + item.Handle.ToString("X") + "): " + ex.Message);
                failed++;
            }
        }

        private void FillModelSpace(Model model)
        {
            int converted = 0, empty = 0, failed = 0;
            if (doc.BlockRecords.TryGetValue("*Model_Space", out BlockRecord modelSpace)
                && modelSpace.Entities.Count > 0)
            {
                SetProgressStepIncrement(20.0 / modelSpace.Entities.Count);
                foreach (Entity item in modelSpace.Entities)
                {
                    ConvertAndAdd(item, model, ref converted, ref empty, ref failed);
                    DoProgressStep();
                }
            }
            else
            {
                // Fallback for non-standard R12 files: *Model_Space absent or empty.
                // doc.Entities is ACadSharp's flat view of all drawing entities; take only
                // those whose owner is a space block (or unowned, which is model-space in R12).
                SetProgressStepIncrement(20.0 / doc.Entities.Count);
                foreach (var obj in doc.Entities)
                {
                    if (!(obj is Entity item)) continue;
                    string ownerName = (item.Owner as BlockRecord)?.Name;
                    if (ownerName != null && !ownerName.StartsWith("*"))
                        continue;
                    ConvertAndAdd(item, model, ref converted, ref empty, ref failed);
                    DoProgressStep();
                }
            }
            System.Diagnostics.Trace.WriteLine("dxf: *Model_Space: " + converted + " entities imported, " + empty + " without geometry, " + failed + " failed");
            model.Name = "*Model_Space";
        }

        private void FillPaperSpace(Model model)
        {
            if (!doc.BlockRecords.TryGetValue("*Paper_Space", out BlockRecord paperSpace)) return;
            SetProgressStepIncrement(20.0 / paperSpace.Entities.Count);
            int converted = 0, empty = 0, failed = 0;
            foreach (Entity item in paperSpace.Entities)
            {
                ConvertAndAdd(item, model, ref converted, ref empty, ref failed);
                DoProgressStep();
            }
            if (converted + empty + failed > 0)
                System.Diagnostics.Trace.WriteLine("dxf: *Paper_Space: " + converted + " entities imported, " + empty + " without geometry, " + failed + " failed");
            model.Name = "*Paper_Space";
        }

        /// <summary>
        /// Converts the drawing into a new <see cref="CADability.Project"/> and returns it. The model space becomes the first
        /// model of the project; a non-empty paper space is added as a second model named "*Paper_Space" (and shown instead when
        /// the model space is empty). Layers and the other table entries become attributes of the project. Each access converts
        /// the drawing again, so keep the result. Returns null when no document was read. Throws a
        /// <see cref="DxfImportLimitException"/> when the blocks of the drawing expand to more objects than the setting
        /// "DxfDwg.MaxImportObjects" allows.
        /// </summary>
        public Project Project { get => CreateProject(); }

        private Project CreateProject()
        {
            if (doc == null) return null;
            try
            {
                return ConvertDocument();
            }
            finally
            {
                SetProcessCompleted();
            }
        }

        private Project ConvertDocument()
        {
            project = Project.CreateSimpleProject();
            blockTable = new Dictionary<string, GeoObject.Block>();
            layerColorTable = new Dictionary<string, ColorDef>();
            layerTable = new Dictionary<string, Attribute.Layer>();
            importedDimensionStyles = new List<(Attribute.DimensionStyle, Attribute.DimensionStyle)>();
            dimensionsAsDimension = Settings.GlobalSettings.GetIntValue("DxfDwg.ImportDimension", 0) == 1;
            maxImportObjects = Settings.GlobalSettings.GetIntValue("DxfDwg.MaxImportObjects", DefaultMaxImportObjects);
            if (maxImportObjects <= 0) maxImportObjects = DefaultMaxImportObjects;
            expandedObjects = 0;
            copiedBlockSizes = new Dictionary<IGeoObject, long>(new ReferenceComparer());
            foreach (var item in doc.Layers)
            {
                Attribute.Layer layer = project.LayerList.CreateOrFind(item.Name);
                layerTable[item.Name] = layer;
                Color rgb = AcadColorToDrawing(item.Color);
                if (rgb.ToArgb() == Color.White.ToArgb()) rgb = Color.Black;
                ColorDef cd = project.ColorList.CreateOrFind(item.Name + ":ByLayer", rgb);
                layerColorTable[item.Name] = cd;
            }
            foreach (var item in doc.LineTypes)
            {
                // ByLayer and ByBlock are no patterns, FindLinePattern resolves them
                if (string.Equals(item.Name, LineType.ByLayerName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(item.Name, LineType.ByBlockName, StringComparison.OrdinalIgnoreCase)) continue;
                // a shape or text segment keeps its length, only the shape or text is not drawn
                project.LinePatternList.CreateOrFind(item.Name, PatternFromDxfDashes(item.Segments.Select(seg => seg.Length)));
            }
            FillModelSpace(project.GetModel(0));
            Model paperSpace = new Model();
            FillPaperSpace(paperSpace);
            if (paperSpace.Count > 0)
            {
                project.AddModel(paperSpace);
                Model modelSpace = project.GetModel(0);
                if (modelSpace.Count == 0)
                {
                    for (int i = 0; i < project.ModelViewCount; ++i)
                    {
                        ProjectedModel pm = project.GetProjectedModel(i);
                        if (pm.Model == modelSpace) pm.Model = paperSpace;
                    }
                }
            }
            doc = null;
            return project;
        }

        private IGeoObject GeoObjectFromEntity(Entity item)
        {
            IGeoObject res = null;
            switch (item)
            {
                case ACadSharp.Entities.Line dxfLine: res = CreateLine(dxfLine); break;
                case ACadSharp.Entities.Ray dxfRay: res = CreateRay(dxfRay); break;
                case ACadSharp.Entities.XLine dxfXLine: res = CreateXLine(dxfXLine); break;
                case ACadSharp.Entities.Arc dxfArc: res = CreateArc(dxfArc); break;
                case ACadSharp.Entities.Circle dxfCircle: res = CreateCircle(dxfCircle); break;
                case ACadSharp.Entities.Ellipse dxfEllipse: res = CreateEllipse(dxfEllipse); break;
                case ACadSharp.Entities.Spline dxfSpline: res = CreateSpline(dxfSpline); break;
                case ACadSharp.Entities.Face3D dxfFace: res = CreateFace(dxfFace); break;
                case ACadSharp.Entities.PolyfaceMesh dxfPolyfaceMesh: res = CreatePolyfaceMesh(dxfPolyfaceMesh); break;
                case ACadSharp.Entities.Hatch dxfHatch: res = CreateHatch(dxfHatch); break;
                case ACadSharp.Entities.Solid dxfSolid: res = CreateSolid(dxfSolid); break;
                case ACadSharp.Entities.TableEntity dxfTable: res = CreateTable(dxfTable); break;
                case ACadSharp.Entities.Insert dxfInsert: res = CreateInsert(dxfInsert); break;
                case ACadSharp.Entities.LwPolyline dxfLwPolyline: res = CreateLwPolyline(dxfLwPolyline); break;
                case ACadSharp.Entities.Polyline2D dxfPolyline2D: res = CreatePolyline2D(dxfPolyline2D); break;
                case ACadSharp.Entities.Polyline3D dxfPolyline3D: res = CreatePolyline3D(dxfPolyline3D); break;
                case ACadSharp.Entities.MLine dxfMLine: res = CreateMLine(dxfMLine); break;
                case ACadSharp.Entities.TextEntity dxfText: res = CreateText(dxfText); break;
                case ACadSharp.Entities.Dimension dxfDimension: res = CreateDimension(dxfDimension); break;
                case ACadSharp.Entities.MText dxfMText: res = CreateMText(dxfMText); break;
                case ACadSharp.Entities.Leader dxfLeader: res = CreateLeader(dxfLeader); break;
                case ACadSharp.Entities.Point dxfPoint: res = CreatePoint(dxfPoint); break;
                case ACadSharp.Entities.Mesh dxfMesh: res = CreateMesh(dxfMesh); break;
                case ACadSharp.Entities.Wipeout dxfWipeout: res = CreateWipeout(dxfWipeout); break;
                case ACadSharp.Entities.Tolerance dxfTolerance: res = CreateTolerance(dxfTolerance); break;
                default:
                    System.Diagnostics.Trace.WriteLine("dxf: not imported: " + item.ToString());
                    break;
            }
            if (res != null)
            {
                SetAttributes(res, item);
                SetUserData(res, item);
                res.IsVisible = !item.IsInvisible;
            }
            return res;
        }

        private static GeoPoint GeoPoint(XYZ p) => new GeoPoint(p.X, p.Y, p.Z);
        private static GeoVector GeoVector(XYZ p) => new GeoVector(p.X, p.Y, p.Z);

        // Convert a 2D entity's position from OCS (Object Coordinate System) to WCS.
        // DXF stores ARC/CIRCLE centers, TEXT insert points, etc. in OCS when Normal ≠ (0,0,1).
        // The OCS axes are derived via the AutoCAD Arbitrary Axis Algorithm.
        // All three axes have to be unit vectors: Wy × N and Wz × N are only of unit length
        // for a normal of exactly ±Z or one lying in the XY plane, so without normalizing,
        // circles and arcs on tilted planes came in at a scaled, wrong center.
        private static GeoPoint OcsToWcs(XYZ ocsPoint, XYZ normal)
        {
            GeoVector n = GeoVector(normal);
            if (n.IsNullVector()) return GeoPoint(ocsPoint);
            n = n.Normalized;
            GeoVector ax = ((Math.Abs(n.x) < 1.0 / 64 && Math.Abs(n.y) < 1.0 / 64)
                ? CADability.GeoVector.YAxis ^ n
                : CADability.GeoVector.ZAxis ^ n).Normalized;
            GeoVector ay = n ^ ax;
            return new GeoPoint(
                ocsPoint.X * ax.x + ocsPoint.Y * ay.x + ocsPoint.Z * n.x,
                ocsPoint.X * ax.y + ocsPoint.Y * ay.y + ocsPoint.Z * n.y,
                ocsPoint.X * ax.z + ocsPoint.Y * ay.z + ocsPoint.Z * n.z);
        }

        internal static Plane Plane(XYZ center, XYZ normal)
        {
            // AutoCAD Arbitrary Axis Algorithm — must use this for correct plane orientation
            GeoVector n = GeoVector(normal);
            GeoVector ax = (Math.Abs(normal.X) < 1.0 / 64 && Math.Abs(normal.Y) < 1.0 / 64)
                ? CADability.GeoVector.YAxis ^ n
                : CADability.GeoVector.ZAxis ^ n;
            GeoVector ay = n ^ ax;
            return new Plane(GeoPoint(center), ax, ay);
        }

        private Color AcadColorToDrawing(ACadSharp.Color color)
        {
            if (color.IsByLayer || color.IsByBlock)
                return Color.White; // will be resolved from layer
            if (color.IsTrueColor)
                return Color.FromArgb(color.R, color.G, color.B);
            // ACI index color — approximate via the approx RGB
            try { return Color.FromArgb(color.R, color.G, color.B); }
            catch { return Color.White; }
        }

        private ColorDef FindOrCreateColor(ACadSharp.Color color, ACadSharp.Tables.Layer layer)
        {
            if (color.IsByLayer && layer != null && layerColorTable.TryGetValue(layer.Name, out ColorDef layerColor))
                return layerColor;
            Color rgb = AcadColorToDrawing(color);
            if (rgb.ToArgb() == Color.White.ToArgb()) rgb = Color.Black;
            return project.ColorList.CreateOrFind(rgb.ToString(), rgb);
        }

        private HatchStyleSolid FindOrCreateSolidHatchStyle(Color clr)
        {
            for (int i = 0; i < project.HatchStyleList.Count; i++)
            {
                if (project.HatchStyleList[i] is HatchStyleSolid hss)
                {
                    if (hss.Color != null && hss.Color.Color.ToArgb() == clr.ToArgb()) return hss;
                }
            }
            HatchStyleSolid nhss = new HatchStyleSolid();
            nhss.Name = "Solid_" + clr.ToString();
            nhss.Color = project.ColorList.CreateOrFind(clr.ToString(), clr);
            project.HatchStyleList.Add(nhss);
            return nhss;
        }

        /// <summary>
        /// A solid hatch style without a color of its own. A <see cref="GeoObject.Hatch"/> with such a
        /// style is filled with its own <see cref="GeoObject.Hatch.ColorDef"/>, which
        /// <see cref="SetAttributes"/> sets from the entity like the color of every other entity, with
        /// ByLayer, ByBlock and the handling of layer "0" in blocks.
        /// </summary>
        private HatchStyleSolid FindOrCreateSolidHatchStyle()
        {
            for (int i = 0; i < project.HatchStyleList.Count; i++)
            {
                if (project.HatchStyleList[i] is HatchStyleSolid hss && hss.Color == null) return hss;
            }
            HatchStyleSolid nhss = new HatchStyleSolid();
            nhss.Name = NewName("Solid", project.HatchStyleList);
            project.HatchStyleList.Add(nhss);
            return nhss;
        }

        /// <summary>
        /// A line hatch style without a color of its own, see <see cref="FindOrCreateSolidHatchStyle()"/>. Styles
        /// differ in angle, distance, dash pattern and line width. The line width follows the lineweight of the
        /// HATCH like that of every other entity. Inside a block definition it may be a stand-in (ByBlock, or
        /// ByLayer on layer "0"): such a style is not part of the project, and <see cref="ResolveLayerZero"/>
        /// replaces it in every placed copy of the block.
        /// </summary>
        private HatchStyleLines FindOrCreateHatchStyleLines(string name, double lineAngle, double lineDistance, LinePattern linePattern, LineWidth lineWidth)
        {
            bool standIn = lineWidth == byLayerWidth || lineWidth == byBlockWidth;
            IEnumerable<HatchStyleLines> existing = standIn ? standInHatchStyles
                : Enumerable.Range(0, project.HatchStyleList.Count).Select(i => project.HatchStyleList[i]).OfType<HatchStyleLines>();
            foreach (HatchStyleLines hsl in existing)
            {
                if (hsl.ColorDef == null && hsl.LineWidth == lineWidth && hsl.LinePattern == linePattern &&
                    hsl.LineAngle == lineAngle && hsl.LineDistance == lineDistance &&
                    hsl.MarginOffset == 0.0 && hsl.Number == 0 && !hsl.Alternate) return hsl;
            }
            HatchStyleLines nhsl = new HatchStyleLines();
            nhsl.Name = NewName(name, project.HatchStyleList);
            nhsl.LineAngle = lineAngle;
            nhsl.LineDistance = lineDistance;
            nhsl.LineWidth = lineWidth;
            nhsl.LinePattern = linePattern;
            if (standIn) standInHatchStyles.Add(nhsl);
            else project.HatchStyleList.Add(nhsl);
            return nhsl;
        }

        private string NewName(string prefix, IAttributeList list)
        {
            string name = prefix;
            while (list.Find(name) != null)
            {
                string[] parts = name.Split('_');
                if (parts.Length >= 2 && int.TryParse(parts[parts.Length - 1], out int nn))
                {
                    parts[parts.Length - 1] = (nn + 1).ToString();
                    name = parts[0];
                    for (int j = 1; j < parts.Length; j++) name += parts[j];
                }
                else name += "_1";
            }
            return name;
        }

        /// <summary>
        /// The line pattern of a pattern hatch line. Its dashes are given in drawing units, so the pattern scales
        /// with the drawing. A continuous line gets "Continuous" or another continuous pattern of the project.
        /// </summary>
        private LinePattern FindOrCreateHatchLinePattern(IEnumerable<double> dxfDashes)
        {
            double[] pattern = PatternFromDxfDashes(dxfDashes);
            if (pattern.Length == 0)
            {
                LinePattern continuous = project.LinePatternList.Find(LineType.ContinuousName);
                for (int i = 0; continuous == null && i < project.LinePatternList.Count; i++)
                {
                    if (project.LinePatternList[i].Pattern == null || project.LinePatternList[i].Pattern.Length == 0) continuous = project.LinePatternList[i];
                }
                return continuous;
            }
            return project.LinePatternList.CreateOrFind(pattern, LinePattern.Scaling.World);
        }

        /// <summary>
        /// Converts DXF dash lengths (positive: a dash, negative: a gap, 0: a dot) into the pattern of a
        /// <see cref="LinePattern"/>, which alternates dashes and gaps, starting with a dash, and has only positive
        /// lengths. Consecutive dashes or gaps are joined, a leading gap is moved to the end. A pattern without a
        /// gap is a continuous line and gives an empty pattern, as does a pattern without a dash.
        /// </summary>
        internal static double[] PatternFromDxfDashes(IEnumerable<double> dxfDashes)
        {
            List<(bool dash, double length)> segments = new List<(bool, double)>();
            void Append(bool dash, double length)
            {
                if (segments.Count > 0 && segments[segments.Count - 1].dash == dash)
                    segments[segments.Count - 1] = (dash, segments[segments.Count - 1].length + length);
                else segments.Add((dash, length));
            }
            foreach (double d in dxfDashes) Append(d >= 0.0, Math.Abs(d));
            if (!segments.Exists(sg => sg.dash) || !segments.Exists(sg => !sg.dash)) return new double[0];
            if (!segments[0].dash)
            {
                (bool, double) leading = segments[0];
                segments.RemoveAt(0);
                Append(leading.Item1, leading.Item2);
            }
            if (segments[segments.Count - 1].dash)
            {   // the last dash continues in the first one
                segments[0] = (true, segments[0].length + segments[segments.Count - 1].length);
                segments.RemoveAt(segments.Count - 1);
            }
            return segments.Select(sg => sg.length).ToArray();
        }

        private void SetAttributes(IGeoObject go, Entity entity)
        {
            if (go is IColorDef cd)
            {
                // Inside a block definition ByBlock means "the color of the placing INSERT".
                // CADability expresses exactly that with CDfromParent: the child then shows the
                // color of the Block it belongs to, and the Block gets the INSERT's color.
                if (entity.Color.IsByBlock && blockDefinitionDepth > 0) cd.ColorDef = ColorDef.CDfromParent;
                else cd.ColorDef = FindOrCreateColor(entity.Color, entity.Layer);
            }
            // An entity that the import turns into a Block of several parts (a pattern hatch with
            // several lines, a 3DFACE that is not flat, a mesh, an MLINE, a LEADER, a TABLE) leaves
            // parts without a color of their own. Those parts show the color of the entity, which
            // the Block carries, and follow it when it is resolved later (ByBlock, layer "0" in a
            // block). A Hatch is left out: its contents are generated from its style and take the
            // color of the Hatch there.
            if (go is GeoObject.Block parts && !(go is GeoObject.Hatch))
            {
                for (int i = 0; i < parts.Count; i++)
                {
                    if (parts.Item(i) is IColorDef part && part.ColorDef == null) part.ColorDef = ColorDef.CDfromParent;
                }
            }
            // Inside a block definition layer "0" means "the layer of the placing INSERT", which CADability
            // expresses with Layer.FromParent: the child is on the layer of the Block it belongs to and follows
            // it when the Block is moved to another layer. The export writes it on layer "0" again.
            if (blockDefinitionDepth > 0 && IsLayerZero(entity.Layer))
                go.Layer = Attribute.Layer.FromParent;
            else if (entity.Layer != null && layerTable.TryGetValue(entity.Layer.Name, out Attribute.Layer layer))
                go.Layer = layer;
            if (go is ILinePattern lp && entity.LineType != null)
                lp.LinePattern = FindLinePattern(entity.LineType.Name, entity.Layer);
            if (go is ILineWidth ld)
                ld.LineWidth = FindLineWidth(entity.LineWeight, entity.Layer);
        }

        private static bool IsLayerZero(ACadSharp.Tables.Layer layer) => layer != null && layer.Name == "0";

        private static bool IsDefpointsLayer(ACadSharp.Tables.Layer layer) => layer != null
            && string.Equals(layer.Name, ACadSharp.Tables.Layer.DefpointsName, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// The line pattern for a linetype on the given layer: ByLayer is the linetype of the layer.
        /// Inside a block definition ByBlock, and ByLayer on layer "0", depend on the placing entity
        /// and give a stand-in.
        /// </summary>
        private LinePattern FindLinePattern(string lineTypeName, ACadSharp.Tables.Layer layer)
        {
            bool byLayer = string.Equals(lineTypeName, LineType.ByLayerName, StringComparison.OrdinalIgnoreCase);
            if (blockDefinitionDepth > 0)
            {
                if (string.Equals(lineTypeName, LineType.ByBlockName, StringComparison.OrdinalIgnoreCase)) return byBlockPattern;
                if (byLayer && IsLayerZero(layer)) return byLayerPattern;
            }
            if (byLayer) lineTypeName = layer?.LineType?.Name ?? LineType.ContinuousName;
            // outside a block definition ByBlock is drawn continuous, and ByLayer cannot be the linetype of a layer
            if (string.Equals(lineTypeName, LineType.ByBlockName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(lineTypeName, LineType.ByLayerName, StringComparison.OrdinalIgnoreCase)) lineTypeName = LineType.ContinuousName;
            return project.LinePatternList.Find(lineTypeName);
        }

        /// <summary>
        /// The line width for a lineweight on the given layer, like <see cref="FindLinePattern"/>.
        /// </summary>
        private LineWidth FindLineWidth(LineWeightType lw, ACadSharp.Tables.Layer layer)
        {
            if (blockDefinitionDepth > 0)
            {
                if (lw == LineWeightType.ByBlock) return byBlockWidth;
                if (lw == LineWeightType.ByLayer && IsLayerZero(layer)) return byLayerWidth;
            }
            if (lw == LineWeightType.ByLayer && layer != null) lw = layer.LineWeight;
            if ((int)lw < 0) lw = LineWeightType.W0;
            return project.LineWidthList.CreateOrFind("DXF_" + lw.ToString(), ((int)lw) / 100.0);
        }

        private void SetUserData(IGeoObject go, Entity entity)
        {
            foreach (var kvp in entity.ExtendedData)
            {
                ExtendedEntityData xdata = new ExtendedEntityData();
                xdata.ApplicationName = kvp.Key.Name;
                string entryName = kvp.Key.Name;
                foreach (var record in kvp.Value.Records)
                {
                    XDataCode code = (XDataCode)(int)record.Code;
                    xdata.Data.Add(new KeyValuePair<XDataCode, object>(code, XDataValue(record)));
                }
                go.UserData.Add(entryName, xdata);
            }
        }

        /// <summary>
        /// The value of an XData record as <see cref="ExtendedEntityData"/> keeps it: ACadSharp's raw value, except that
        /// a point (1010, 1011) becomes a <see cref="GeoPoint"/>, a displacement or direction (1012, 1013) a
        /// <see cref="GeoVector"/> and a layer reference (1003) the name of the layer. So no type of ACadSharp reaches
        /// the public data, and the values survive a cdb file, which could not write ACadSharp's point (#373).
        /// </summary>
        private object XDataValue(ACadSharp.XData.ExtendedDataRecord record)
        {
            switch (record)
            {
                case ACadSharp.XData.ExtendedDataCoordinate c: return GeoPoint(c.Value);
                case ACadSharp.XData.ExtendedDataWorldCoordinate w: return GeoPoint(w.Value);
                case ACadSharp.XData.ExtendedDataDisplacement d: return GeoVector(d.Value);
                case ACadSharp.XData.ExtendedDataDirection d: return GeoVector(d.Value);
                case ACadSharp.XData.ExtendedDataLayer l: return l.ResolveReference(doc)?.Name ?? (object)l.Value;
                default: return record.RawValue;
            }
        }

        /// <summary>
        /// The converted contents of a block definition, cached per block record. With
        /// <paramref name="dimensionBlock"/> the block is the picture of a DIMENSION, and its
        /// entities on the non-plotting layer DEFPOINTS (the definition points) are left out;
        /// such a block is cached separately, so an INSERT of the same record still gets them.
        /// </summary>
        private GeoObject.Block FindBlock(BlockRecord blockRec, bool dimensionBlock = false)
        {
            if (blockRec == null) return null;
            string key = blockRec.Handle.ToString("X");
            if (dimensionBlock) key += ":DIMENSION";
            if (!blockTable.TryGetValue(key, out GeoObject.Block found))
            {
                found = GeoObject.Block.Construct();
                found.Name = blockRec.Name;
                found.RefPoint = GeoPoint(blockRec.BlockEntity?.BasePoint ?? XYZ.Zero);
                blockTable[key] = found; // register before filling (prevents infinite recursion)
                ++blockDefinitionDepth;
                try
                {
                    foreach (Entity ent in blockRec.Entities)
                    {
                        if (dimensionBlock && IsDefpointsLayer(ent.Layer)) continue;
                        try
                        {
                            IGeoObject go = GeoObjectFromEntity(ent);
                            if (go != null) found.Add(go);
                        }
                        catch (Exception ex) when (!IsFatal(ex))
                        {
                            // One unreadable entity must not cost the whole block, the same choice
                            // ConvertAndAdd makes for the model space. Letting the exception through
                            // also left the half filled block in the cache for the next INSERT.
                            System.Diagnostics.Trace.WriteLine("dxf: skipped " + ent.GetType().Name + " (handle "
                                + ent.Handle.ToString("X") + ") in block '" + blockRec.Name + "': " + ex.Message);
                        }
                    }
                }
                finally
                {
                    --blockDefinitionDepth;
                }
            }
            return found;
        }

        /// <summary>
        /// Entities on layer "0" inside a block definition are drawn on the layer of the entity
        /// that places the block, and with that layer's color when they are ByLayer. The layer
        /// needs nothing here: these children have <see cref="Attribute.Layer.FromParent"/> (see
        /// <see cref="SetAttributes"/>) and follow the layer of the block they are in. The block
        /// definition is converted once and cached, so they carry the "0:ByLayer" color; this
        /// replaces it, including in nested blocks, with the ByLayer color of the layer of
        /// <paramref name="placing"/> on the clone that belongs to this placement. Unlike the layer,
        /// the color does not follow when the block is moved to another layer later.
        /// The stand-ins for linetype and lineweight (ByLayer on layer "0" and ByBlock) are replaced
        /// with the values of that layer and of <paramref name="placing"/>. While
        /// <paramref name="placing"/> is itself part of a block definition, these values may be
        /// stand-ins again, which the placement of the enclosing block resolves.
        /// </summary>
        private void ResolveLayerZero(GeoObject.Block placed, Entity placing)
        {
            ColorDef byLayerZero = null, byLayerTarget = null;
            // placed on layer "0" the contents keep the color of that layer, and inside a block definition
            // the placement of the enclosing block decides
            if (placing.Layer != null && !IsLayerZero(placing.Layer))
            {
                layerColorTable.TryGetValue("0", out byLayerZero);
                layerColorTable.TryGetValue(placing.Layer.Name, out byLayerTarget);
            }
            LinePattern patternByLayer = FindLinePattern(LineType.ByLayerName, placing.Layer);
            LinePattern patternByBlock = FindLinePattern(placing.LineType?.Name ?? LineType.ByLayerName, placing.Layer);
            LineWidth widthByLayer = FindLineWidth(LineWeightType.ByLayer, placing.Layer);
            LineWidth widthByBlock = FindLineWidth(placing.LineWeight, placing.Layer);
            Resolve(placed);

            void Resolve(GeoObject.Block block)
            {
                for (int i = 0; i < block.Count; i++)
                {
                    IGeoObject child = block.Item(i);
                    if (byLayerZero != null && byLayerTarget != null && child is IGeoObjectImpl impl && impl.IsLayerFromParent
                        && child is IColorDef cd && cd.ColorDef == byLayerZero)
                    {
                        cd.ColorDef = byLayerTarget;
                    }
                    if (child is ILinePattern lp)
                    {
                        if (lp.LinePattern == byLayerPattern) lp.LinePattern = patternByLayer;
                        else if (lp.LinePattern == byBlockPattern) lp.LinePattern = patternByBlock;
                    }
                    if (child is ILineWidth lw)
                    {
                        if (lw.LineWidth == byLayerWidth) lw.LineWidth = widthByLayer;
                        else if (lw.LineWidth == byBlockWidth) lw.LineWidth = widthByBlock;
                    }
                    if (child is GeoObject.Hatch hatch && hatch.HatchStyle is HatchStyleLines hsl && (hsl.LineWidth == byLayerWidth || hsl.LineWidth == byBlockWidth))
                    {   // the lines of a pattern hatch are generated from its style
                        hatch.HatchStyle = FindOrCreateHatchStyleLines(hsl.Name, hsl.LineAngle, hsl.LineDistance, hsl.LinePattern,
                            hsl.LineWidth == byLayerWidth ? widthByLayer : widthByBlock);
                    }
                    if (child is GeoObject.Block nested) Resolve(nested);
                }
            }
        }

        private IGeoObject CreateLine(ACadSharp.Entities.Line line)
        {
            GeoObject.Line l = GeoObject.Line.Construct();
            l.StartPoint = GeoPoint(line.StartPoint);
            l.EndPoint = GeoPoint(line.EndPoint);
            double th = line.Thickness;
            GeoVector no = GeoVector(line.Normal);
            if (th != 0.0 && !no.IsNullVector())
            {
                if (l.Length < Precision.eps)
                {
                    l.EndPoint += th * no;
                    return l;
                }
                return Make3D.Extrude(l, th * no, null);
            }
            return l;
        }

        private IGeoObject CreateRay(ACadSharp.Entities.Ray ray)
        {
            GeoVector dir = GeoVector(ray.Direction);
            if (dir.IsNullVector()) return null;
            // ConstructionLine reports only its base point as extent, so the huge displayed
            // segment cannot ruin zoom-to-extents (like AutoCAD ignoring RAY/XLINE in ZOOM E)
            return ConstructionLine.MakeRay(GeoPoint(ray.StartPoint), dir);
        }

        private IGeoObject CreateXLine(ACadSharp.Entities.XLine xline)
        {
            GeoVector dir = GeoVector(xline.Direction);
            if (dir.IsNullVector()) return null;
            return ConstructionLine.MakeXLine(GeoPoint(xline.FirstPoint), dir);
        }

        private IGeoObject CreateArc(ACadSharp.Entities.Arc arc)
        {
            GeoObject.Ellipse e = GeoObject.Ellipse.Construct();
            GeoVector nor = GeoVector(arc.Normal);
            Plane plane = Plane(arc.Center, arc.Normal);
            GeoPoint wcsCenter = OcsToWcs(arc.Center, arc.Normal);
            double start = arc.StartAngle;
            double end = arc.EndAngle;
            double sweep = end - start;
            if (sweep < 0.0) sweep += Math.PI * 2.0;
            if (start == end) sweep = 0.0;
            if (start == Math.PI * 2.0 && end == 0.0) sweep = 0.0;
            e.SetArcPlaneCenterRadiusAngles(plane, wcsCenter, arc.Radius, start, sweep);
            if (e.IsCircle && sweep == 0.0 && Precision.IsEqual(e.StartPoint, e.EndPoint))
            {
                GeoObject.Ellipse circle = GeoObject.Ellipse.Construct();
                circle.SetCirclePlaneCenterRadius(plane, wcsCenter, arc.Radius);
                e = circle;
            }
            double th = arc.Thickness;
            if (th != 0.0 && !nor.IsNullVector())
                return Make3D.Extrude(e, th * nor, null);
            return e;
        }

        private IGeoObject CreateCircle(ACadSharp.Entities.Circle circle)
        {
            GeoObject.Ellipse e = GeoObject.Ellipse.Construct();
            Plane plane = Plane(circle.Center, circle.Normal);
            GeoPoint wcsCenter = OcsToWcs(circle.Center, circle.Normal);
            e.SetCirclePlaneCenterRadius(plane, wcsCenter, circle.Radius);
            double th = circle.Thickness;
            GeoVector no = GeoVector(circle.Normal);
            if (th != 0.0 && !no.IsNullVector())
                return Make3D.Extrude(e, th * no, null);
            return e;
        }

        private IGeoObject CreateEllipse(ACadSharp.Entities.Ellipse ellipse)
        {
            GeoObject.Ellipse e = GeoObject.Ellipse.Construct();
            GeoVector majorAxisVec = GeoVector(ellipse.MajorAxisEndPoint);
            // MinorAxisEndpoint was removed from ACadSharp; compute it from Normal × MajorAxis × RadiusRatio.
            GeoVector normalVec = GeoVector(ellipse.Normal);
            GeoVector minorDir = normalVec ^ majorAxisVec;
            if (!minorDir.IsNullVector()) minorDir.Norm();
            GeoVector minorAxisVec = (majorAxisVec.Length * ellipse.RadiusRatio) * minorDir;
            e.SetEllipseCenterAxis(GeoPoint(ellipse.Center), majorAxisVec, minorAxisVec);
            e.StartParameter = ellipse.StartParameter;
            e.SweepParameter = ellipse.EndParameter - ellipse.StartParameter;
            if (e.SweepParameter == 0.0) e.SweepParameter = Math.PI * 2.0;
            if (e.SweepParameter < 0.0) e.SweepParameter += Math.PI * 2.0;
            return e;
        }

        private IGeoObject CreateSpline(ACadSharp.Entities.Spline spline)
        {
            int degree = spline.Degree;
            if (spline.ControlPoints.Count == 0 && spline.FitPoints.Count > 0)
            {
                BSpline bsp = BSpline.Construct();
                GeoPoint[] fp = new GeoPoint[spline.FitPoints.Count];
                for (int i = 0; i < fp.Length; i++) fp[i] = GeoPoint(spline.FitPoints[i]);
                bsp.ThroughPoints(fp, spline.Degree, spline.IsClosed);
                return bsp;
            }
            else
            {
                GeoPoint[] poles = new GeoPoint[spline.ControlPoints.Count];
                double[] weights = new double[spline.ControlPoints.Count];
                for (int i = 0; i < poles.Length; i++)
                {
                    poles[i] = GeoPoint(spline.ControlPoints[i]);
                    weights[i] = (spline.Weights != null && i < spline.Weights.Count) ? spline.Weights[i] : 1.0;
                }
                double[] kn = new double[spline.Knots.Count];
                for (int i = 0; i < kn.Length; i++) kn[i] = spline.Knots[i];
                if (poles.Length == 2 && degree > 1)
                {
                    GeoObject.Line l = GeoObject.Line.Construct();
                    l.StartPoint = poles[0];
                    l.EndPoint = poles[1];
                    return l;
                }
                BSpline bsp = BSpline.Construct();
                if (bsp.SetData(degree, poles, weights, kn, null, spline.IsPeriodic))
                {
                    List<int> splitKnots = new List<int>();
                    for (int i = degree + 1; i < kn.Length - degree - 1; i++)
                    {
                        if (kn[i] == kn[i - 1])
                        {
                            bool sameKnot = true;
                            for (int j = 0; j < degree; j++)
                                if (kn[i - 1] != kn[i + j]) sameKnot = false;
                            if (sameKnot) splitKnots.Add(i - 1);
                        }
                    }
                    if (splitKnots.Count > 0)
                    {
                        List<ICurve> parts = new List<ICurve>();
                        BSpline part = bsp.TrimParam(kn[0], kn[splitKnots[0]]);
                        if (CADability.GeoPoint.Distance(part.Poles) > Precision.eps && (part as ICurve).Length > Precision.eps) parts.Add(part);
                        for (int i = 1; i < splitKnots.Count; i++)
                        {
                            part = bsp.TrimParam(kn[splitKnots[i - 1]], kn[splitKnots[i]]);
                            if (CADability.GeoPoint.Distance(part.Poles) > Precision.eps && (part as ICurve).Length > Precision.eps) parts.Add(part);
                        }
                        part = bsp.TrimParam(kn[splitKnots[splitKnots.Count - 1]], kn[kn.Length - 1]);
                        if (CADability.GeoPoint.Distance(part.Poles) > Precision.eps && (part as ICurve).Length > Precision.eps) parts.Add(part);
                        GeoObject.Path path = GeoObject.Path.Construct();
                        path.Set(parts.ToArray());
                        return path;
                    }
                    // Coinciding poles (a corner of the curve) used to make this a polyline, because the spline was
                    // displayed wrongly. That was ICurve.GetProjectedCurve, which is fixed now (issue 173).
                    return bsp;
                }
            }
            return null;
        }

        private IGeoObject CreateFace(ACadSharp.Entities.Face3D face)
        {
            List<GeoPoint> points = new List<GeoPoint>();
            GeoPoint p = GeoPoint(face.FirstCorner);
            points.Add(p);
            p = GeoPoint(face.SecondCorner);
            if (points[points.Count - 1] != p) points.Add(p);
            p = GeoPoint(face.ThirdCorner);
            if (points[points.Count - 1] != p) points.Add(p);
            p = GeoPoint(face.FourthCorner);
            if (points[points.Count - 1] != p) points.Add(p);
            if (points.Count == 3)
            {
                Plane pln = new Plane(points[0], points[1], points[2]);
                PlaneSurface surf = new PlaneSurface(pln);
                Border bdr = new Border(new GeoPoint2D[] { new GeoPoint2D(0, 0), pln.Project(points[1]), pln.Project(points[2]) });
                Face fc = Face.MakeFace(surf, new SimpleShape(bdr));
                return fc;
            }
            else if (points.Count == 4)
            {
                Plane pln = CADability.Plane.FromPoints(points.ToArray(), out double maxDist, out bool isLinear);
                if (!isLinear)
                {
                    if (maxDist > Precision.eps)
                    {
                        GeoObject.Block blk = GeoObject.Block.Construct();
                        blk.Set(new GeoObjectList(Face.MakeFace(points[0], points[1], points[2]), Face.MakeFace(points[0], points[2], points[3])));
                        return blk;
                    }
                    else
                    {
                        PlaneSurface surf = new PlaneSurface(pln);
                        Border bdr = new Border(new GeoPoint2D[] { pln.Project(points[0]), pln.Project(points[1]), pln.Project(points[2]), pln.Project(points[3]) });
                        double[] sis = bdr.GetSelfIntersection(Precision.eps);
                        if (sis.Length > 0)
                        {
                            Border[] splitted = bdr.Split(new double[] { sis[0], sis[1] });
                            foreach (var s in splitted) if (s.IsClosed) bdr = s;
                        }
                        return Face.MakeFace(surf, new SimpleShape(bdr));
                    }
                }
            }
            return null;
        }

        private IGeoObject CreatePolyfaceMesh(ACadSharp.Entities.PolyfaceMesh polyfacemesh)
        {
            // Position vertices
            List<GeoPoint> vertices = new List<GeoPoint>();
            foreach (VertexFaceMesh v in polyfacemesh.Vertices)
            {
                vertices.Add(GeoPoint(v.Location));
            }

            List<Face> faces = new List<Face>();
            foreach (VertexFaceRecord faceRec in polyfacemesh.Faces)
            {
                // Indices are 1-based; negative means invisible edge (take abs)
                int i0 = Math.Abs(faceRec.Index1) - 1;
                int i1 = Math.Abs(faceRec.Index2) - 1;
                int i2 = Math.Abs(faceRec.Index3) - 1;
                int i3 = Math.Abs(faceRec.Index4) - 1;

                if (i0 < 0 || i0 >= vertices.Count || i1 < 0 || i1 >= vertices.Count || i2 < 0 || i2 >= vertices.Count) continue;
                bool isQuad = i3 != i2 && i3 >= 0 && i3 < vertices.Count;

                if (!isQuad)
                {
                    if (i0 != i1 && i1 != i2)
                    {
                        try
                        {
                            Plane pln = new Plane(vertices[i0], vertices[i1], vertices[i2]);
                            Border bdr = new Border(new GeoPoint2D[] { new GeoPoint2D(0, 0), pln.Project(vertices[i1]), pln.Project(vertices[i2]) });
                            faces.Add(Face.MakeFace(new PlaneSurface(pln), new SimpleShape(bdr)));
                        }
                        catch { }
                    }
                }
                else
                {
                    if (i0 != i1 && i1 != i2)
                    {
                        try
                        {
                            Plane pln = new Plane(vertices[i0], vertices[i1], vertices[i2]);
                            Border bdr = new Border(new GeoPoint2D[] { new GeoPoint2D(0, 0), pln.Project(vertices[i1]), pln.Project(vertices[i2]) });
                            faces.Add(Face.MakeFace(new PlaneSurface(pln), new SimpleShape(bdr)));
                        }
                        catch { }
                    }
                    if (i2 != i3 && i3 != i0)
                    {
                        try
                        {
                            Plane pln = new Plane(vertices[i2], vertices[i3], vertices[i0]);
                            Border bdr = new Border(new GeoPoint2D[] { new GeoPoint2D(0, 0), pln.Project(vertices[i3]), pln.Project(vertices[i0]) });
                            faces.Add(Face.MakeFace(new PlaneSurface(pln), new SimpleShape(bdr)));
                        }
                        catch { }
                    }
                }
            }
            return AssembleFaces(faces);
        }

        private IGeoObject AssembleFaces(List<Face> faces)
        {
            if (faces.Count > 1)
            {
                GeoObjectList sewed = Make3D.SewFacesAndShells(new GeoObjectList(faces.ToArray() as IGeoObject[]));
                if (sewed.Count == 1) return sewed[0];
                GeoObject.Block blk = GeoObject.Block.Construct();
                blk.Set(new GeoObjectList(faces as ICollection<IGeoObject>));
                return blk;
            }
            if (faces.Count == 1) return faces[0];
            return null;
        }

        private IGeoObject CreateHatch(ACadSharp.Entities.Hatch hatch)
        {
            CompoundShape cs = null;
            bool ok = true;
            List<ICurve2D> allCurves = new List<ICurve2D>();
            Plane pln = CADability.Plane.XYPlane;
            for (int i = 0; i < hatch.Paths.Count; i++)
            {
                var boundaryPath = hatch.Paths[i];
                List<ICurve> boundaryEntities = new List<ICurve>();

                if (boundaryPath.IsPolyline && boundaryPath.Edges.Count > 0 &&
                    boundaryPath.Edges[0] is ACadSharp.Entities.Hatch.BoundaryPath.Polyline pl)
                {
                    // Polyline boundary: convert bulge segments to arcs/lines
                    IGeoObject ent = ConvertPolylineBoundary(pl, hatch.Normal, pln);
                    if (ent is ICurve crv) boundaryEntities.Add(crv);
                }
                else
                {
                    foreach (var edge in boundaryPath.Edges)
                    {
                        Entity edgeEntity = edge.ToEntity();
                        IGeoObject ent = edgeEntity != null ? GeoObjectFromEntity(edgeEntity) : null;
                        if (ent is ICurve crv) boundaryEntities.Add(crv);
                    }
                }

                if (boundaryEntities.Count == 0) continue;

                if (i == 0)
                {
                    if (!Curves.GetCommonPlane(boundaryEntities, out pln)) return null;
                }
                ICurve2D[] bdr2D = new ICurve2D[boundaryEntities.Count];
                for (int j = 0; j < bdr2D.Length; j++) bdr2D[j] = boundaryEntities[j].GetProjectedCurve(pln);
                try
                {
                    Border border = Border.FromUnorientedList(bdr2D, true);
                    allCurves.AddRange(bdr2D);
                    if (border != null)
                    {
                        SimpleShape ss = new SimpleShape(border);
                        if (cs == null) cs = new CompoundShape(ss);
                        else
                        {
                            double a = cs.Area;
                            cs = cs - new CompoundShape(ss);
                            if (cs.Area >= a) ok = false;
                        }
                    }
                }
                catch (BorderException) { }
            }

            if (cs == null) return null;
            if (cs.Area == 0.0 || !ok)
            {
                cs = CompoundShape.CreateFromList(allCurves.ToArray(), Precision.eps);
                if (cs == null || cs.Area == 0.0) return null;
            }

            GeoObject.Hatch res = GeoObject.Hatch.Construct();
            res.CompoundShape = cs;
            res.Plane = pln;

            if (hatch.IsSolid)
            {
                res.HatchStyle = FindOrCreateSolidHatchStyle();
                return res;
            }
            else
            {
                GeoObjectList list = new GeoObjectList();
                if (hatch.Pattern?.Lines != null)
                {
                    foreach (var lineDef in hatch.Pattern.Lines)
                    {
                        if (list.Count > 0) res = res.Clone() as GeoObject.Hatch;
                        double lineAngle = lineDef.Angle;
                        // the offset from one line to the next, in drawing units: only its part perpendicular to the
                        // lines is their distance, the part along them shifts the dashes
                        double distance = Math.Abs(lineDef.LineOffset);
                        HatchStyleLines hsl = FindOrCreateHatchStyleLines(hatch.Layer?.Name ?? "Default", lineAngle, distance,
                            FindOrCreateHatchLinePattern(lineDef.DashLengths ?? Enumerable.Empty<double>()), FindLineWidth(hatch.LineWeight, hatch.Layer));
                        res.HatchStyle = hsl;
                        list.Add(res);
                    }
                }
                if (list.Count == 0) { res.HatchStyle = FindOrCreateSolidHatchStyle(); return res; }
                if (list.Count > 1)
                {
                    GeoObject.Block block = GeoObject.Block.Construct();
                    block.Set(new GeoObjectList(list));
                    return block;
                }
                return res;
            }
        }

        private IGeoObject ConvertPolylineBoundary(ACadSharp.Entities.Hatch.BoundaryPath.Polyline pl, XYZ normal, Plane plane)
        {
            // Polyline boundary vertices: X,Y are coords, Z is bulge per ACadSharp docs
            // But separate Bulges array is also available
            var verts = pl.Vertices;
            double[] bulgesArr = pl.Bulges?.ToArray();
            int n = verts.Count;
            if (n < 2) return null;

            List<ICurve> curves = new List<ICurve>();
            for (int i = 0; i < n; i++)
            {
                int next = (i + 1) % n;

                XYZ v0 = verts[i];
                XYZ v1 = verts[next];
                GeoPoint p0 = plane.ToGlobal(new GeoPoint2D(v0.X, v0.Y));
                GeoPoint p1 = plane.ToGlobal(new GeoPoint2D(v1.X, v1.Y));
                // A hatch boundary loop is closed by definition, so the closing edge is added even
                // when the "is closed" flag (group code 73) is not set. It is only skipped when the
                // last vertex already repeats the first one, because it would have zero length.
                if (next == 0 && Precision.IsEqual(p0, p1)) break;

                double bulge = (bulgesArr != null && i < bulgesArr.Length) ? bulgesArr[i] : v0.Z;

                if (Math.Abs(bulge) < 1e-10)
                {
                    GeoObject.Line l = GeoObject.Line.Construct();
                    l.StartPoint = p0;
                    l.EndPoint = p1;
                    curves.Add(l);
                }
                else
                {
                    ICurve arc = BulgeToArc(p0, p1, bulge, plane);
                    if (arc != null) curves.Add(arc);
                }
            }
            if (curves.Count == 0) return null;
            if (curves.Count == 1) return curves[0];
            GeoObject.Path path = GeoObject.Path.Construct();
            path.Set(new GeoObjectList(curves), false, 1e-6);
            return path.CurveCount > 0 ? (IGeoObject)path : null;
        }

        private ICurve BulgeToArc(GeoPoint startPt, GeoPoint endPt, double bulge, Plane plane)
        {
            // DXF bulge = tan(includedAngle/4); positive = CCW, negative = CW.
            // |bulge| > 1 means the arc spans more than a half circle.
            double angle = 4.0 * Math.Atan(Math.Abs(bulge));
            double chordLen = (endPt - startPt).Length;
            if (chordLen < Precision.eps) return null;

            double radius = chordLen / (2.0 * Math.Sin(angle / 2.0));
            GeoPoint midChord = new GeoPoint(0.5 * (startPt.x + endPt.x), 0.5 * (startPt.y + endPt.y), 0.5 * (startPt.z + endPt.z));
            GeoVector perpDir = (plane.Normal ^ (endPt - startPt).Normalized).Normalized;
            // d = distance from chord midpoint to arc center
            double d = Math.Sqrt(Math.Max(0, radius * radius - (chordLen / 2.0) * (chordLen / 2.0)));
            // An arc of more than 180° wraps around its center: the center then lies on the
            // opposite side of the chord (seen from the arc's bulge side).
            if (angle > Math.PI) d = -d;
            // CCW (bulge > 0): center is to the left of the chord (Normal × chordDir)
            // CW  (bulge < 0): center is to the right
            GeoPoint center = bulge > 0
                ? midChord + d * perpDir
                : midChord - d * perpDir;

            GeoObject.Ellipse arc = GeoObject.Ellipse.Construct();
            // Use the OCS plane directly for both CCW and CW arcs.
            // Flipping the plane for CW arcs was wrong: it caused SetArcPlaneCenterStartEndPoint
            // to produce a 270° sweep instead of the correct 90° (the arc went the long way round).
            arc.SetArcPlaneCenterStartEndPoint(plane, plane.Project(center), plane.Project(startPt), plane.Project(endPt), plane, bulge > 0);
            return arc;
        }

        private IGeoObject CreateSolid(ACadSharp.Entities.Solid solid)
        {
            // ACadSharp Solid corners are XYZ; elevation is encoded in the Z of the corners
            double elevation = solid.FirstCorner.Z;
            XYZ origin = new XYZ(solid.Normal.X * elevation, solid.Normal.Y * elevation, solid.Normal.Z * elevation);
            Plane ocs = Plane(origin, solid.Normal);
            // DXF SOLID polygon order is c1→c2→c4→c3 (third and fourth corners are swapped
            // relative to their group-code order). Using c1→c2→c3→c4 produces a self-intersecting
            // bowtie that fills as an X cross rather than a rectangle.
            return BuildSolidHatch(ocs,
                new XY(solid.FirstCorner.X, solid.FirstCorner.Y),
                new XY(solid.SecondCorner.X, solid.SecondCorner.Y),
                new XY(solid.FourthCorner.X, solid.FourthCorner.Y),
                new XY(solid.ThirdCorner.X, solid.ThirdCorner.Y));
        }


        private IGeoObject BuildSolidHatch(Plane ocs, XY c1, XY c2, XY c3, XY c4)
        {
            HatchStyleSolid hst = FindOrCreateSolidHatchStyle();
            // Convert OCS corners to WCS, then remove duplicates.
            List<GeoPoint> points = new List<GeoPoint>();
            points.Add(ocs.ToGlobal(new GeoPoint2D(c1.X, c1.Y)));
            points.Add(ocs.ToGlobal(new GeoPoint2D(c2.X, c2.Y)));
            points.Add(ocs.ToGlobal(new GeoPoint2D(c3.X, c3.Y)));
            points.Add(ocs.ToGlobal(new GeoPoint2D(c4.X, c4.Y)));
            for (int i = 3; i > 0; --i)
                for (int j = 0; j < i; ++j)
                    if (Precision.IsEqual(points[j], points[i])) { points.RemoveAt(i); break; }
            if (points.Count < 3) return null;
            // Check non-collinear (throws PlaneException if degenerate)
            try { var _ = new Plane(points[0], points[1], points[2]); }
            catch (PlaneException) { return null; }
            // Project back to ocs 2D so the hatch plane keeps ocs.Normal (the SOLID's own OCS
            // normal). Using a plane derived from the cross-product of WCS points would give the
            // wrong normal direction (e.g. (0,0,-1) for CW points), causing DXF viewers to apply
            // the Arbitrary Axis Algorithm with a flipped X-axis and mirror every vertex.
            GeoPoint2D[] vertex = new GeoPoint2D[points.Count + 1];
            for (int i = 0; i < points.Count; ++i) vertex[i] = ocs.Project(points[i]);
            vertex[points.Count] = vertex[0];
            Border bdr = new Border(new Curve2D.Polyline2D(vertex));
            GeoObject.Hatch h = GeoObject.Hatch.Construct();
            h.CompoundShape = new CompoundShape(new SimpleShape(bdr));
            h.HatchStyle = hst;
            h.Plane = ocs;
            return h;
        }

        private IGeoObject CreateInsert(ACadSharp.Entities.Insert insert)
        {
            // A scale factor of 0 collapses the block and makes the transformation singular.
            // ACadSharp rejected such inserts while reading up to 3.8.35, so they never arrived here;
            // since 3.8.36 it keeps them. Skip them as before.
            if (insert.XScale == 0.0 || insert.YScale == 0.0 || insert.ZScale == 0.0) return null;
            GeoObject.Block block = FindBlock(insert.Block);
            if (block == null || block.Count == 0) return null;

            ModOp place = ModOp.Translate(GeoVector(insert.InsertPoint)) *
                ModOp.Rotate(CADability.GeoVector.ZAxis, new SweepAngle(insert.Rotation));
            ModOp scale = ModOp.Scale(insert.XScale, insert.YScale, insert.ZScale) *
                ModOp.Translate(CADability.GeoPoint.Origin - block.RefPoint);

            // Without a spacing all rows (or columns) lie on top of each other: one of them shows the same.
            int rows = insert.RowSpacing == 0.0 ? 1 : Math.Max(1, (int)insert.RowCount);
            int columns = insert.ColumnSpacing == 0.0 ? 1 : Math.Max(1, (int)insert.ColumnCount);
            GeoObject.Block res;
            if (rows == 1 && columns == 1)
            {
                res = CopyBlock(block);
                res.Modify(place * scale);
            }
            else
            {
                res = CreateInsertGrid(insert, block, rows, columns, place, scale);
            }
            ResolveLayerZero(res, insert);
            return res;
        }

        /// <summary>
        /// The block for an INSERT with several rows and columns (MINSERT): it contains one copy of <paramref name="block"/>
        /// for each cell of the grid. The copies take color and layer from the grid, which gets those of the INSERT. The
        /// spacings are turned with the INSERT, but not scaled.
        /// </summary>
        private GeoObject.Block CreateInsertGrid(ACadSharp.Entities.Insert insert, GeoObject.Block block, int rows, int columns,
            ModOp place, ModOp scale)
        {
            // Row and column count come from the file, up to 65535 each: refuse too many copies before the first one is made.
            if (expandedObjects + ObjectCount(block) * rows * columns > maxImportObjects) throw new DxfImportLimitException(maxImportObjects);
            GeoObject.Block grid = GeoObject.Block.Construct();
            grid.Name = block.Name;
            grid.RefPoint = GeoPoint(insert.InsertPoint);
            for (int row = 0; row < rows; row++)
            {
                for (int column = 0; column < columns; column++)
                {
                    GeoObject.Block cell = CopyBlock(block);
                    cell.Modify(place * ModOp.Translate(column * insert.ColumnSpacing, row * insert.RowSpacing, 0.0) * scale);
                    cell.ColorDef = ColorDef.CDfromParent;
                    cell.Layer = Attribute.Layer.FromParent;
                    grid.Add(cell);
                }
            }
            return grid;
        }

        /// <summary>
        /// A copy of the block definition <paramref name="block"/> for one INSERT or DIMENSION, counted against
        /// <see cref="maxImportObjects"/> before it is made.
        /// </summary>
        private GeoObject.Block CopyBlock(GeoObject.Block block)
        {
            long size = ObjectCount(block);
            expandedObjects += size;
            if (expandedObjects > maxImportObjects) throw new DxfImportLimitException(maxImportObjects);
            GeoObject.Block res = (GeoObject.Block)block.Clone();
            copiedBlockSizes[res] = size;
            return res;
        }

        /// <summary>
        /// The number of objects <paramref name="go"/> consists of: 1 for a simple object, a block counts itself and its
        /// contents. Copies made by <see cref="CopyBlock"/> are looked up instead of counted again.
        /// </summary>
        private long ObjectCount(IGeoObject go)
        {
            if (copiedBlockSizes.TryGetValue(go, out long known)) return known;
            if (!(go is GeoObject.Block blk)) return 1;
            long res = 1;
            for (int i = 0; i < blk.Count; i++) res += ObjectCount(blk.Child(i));
            return res;
        }

        /// <summary>
        /// Exceptions that must stop the whole import, which the handlers for a single entity let through.
        /// </summary>
        private static bool IsFatal(Exception ex) => ex is DxfImportLimitException || ex is OutOfMemoryException;

        private sealed class ReferenceComparer : IEqualityComparer<IGeoObject>
        {
            public bool Equals(IGeoObject x, IGeoObject y) => ReferenceEquals(x, y);
            public int GetHashCode(IGeoObject obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
        }

        private static string DescribeColor(ACadSharp.Color color)
        {
            if (color.IsByLayer) return "ByLayer";
            if (color.IsByBlock) return "ByBlock";
            if (color.IsTrueColor) return "RGB(" + color.R + "," + color.G + "," + color.B + ")";
            return "ACI " + color.Index + " (" + color.R + "," + color.G + "," + color.B + ")";
        }

        private IGeoObject CreateTable(ACadSharp.Entities.TableEntity table)
        {
            int numRows = table.Rows.Count;
            int numCols = table.Columns.Count;
            if (numRows == 0 || numCols == 0) return null;
            System.Diagnostics.Trace.WriteLine("dxf: table " + table.Handle.ToString("X")
                + ": entity color " + DescribeColor(table.Color)
                + ", layer '" + (table.Layer?.Name ?? "<none>") + "' color "
                + DescribeColor(table.Layer?.Color ?? default));

            // Determine the table's horizontal (X) axis in WCS.
            GeoVector xDir = GeoVector(table.HorizontalDirection);
            if (xDir.IsNullVector())
            {
                Plane ocsPlane = Plane(table.InsertPoint, table.Normal);
                xDir = ocsPlane.ToGlobal(new GeoVector2D(new Angle(table.Rotation)));
            }
            if (xDir.IsNullVector()) xDir = CADability.GeoVector.XAxis;
            xDir = xDir.Normalized;

            GeoVector normal = GeoVector(table.Normal);
            if (normal.IsNullVector()) normal = CADability.GeoVector.ZAxis;
            normal = normal.Normalized;

            // Table grows downward: yDown = xDir × normal.
            // For standard Z-up with xDir=(1,0,0): (1,0,0)×(0,0,1)=(0,-1,0) = downward ✓
            GeoVector yDown = xDir ^ normal;
            if (yDown.IsNullVector()) yDown = -CADability.GeoVector.YAxis;
            else yDown = yDown.Normalized;

            GeoPoint origin = GeoPoint(table.InsertPoint);

            // Cumulative column X offsets (rightward)
            double[] colX = new double[numCols + 1];
            colX[0] = 0.0;
            for (int c = 0; c < numCols; c++)
                colX[c + 1] = colX[c] + table.Columns[c].Width;

            // Cumulative row Y offsets (downward, stored as positive magnitude)
            double[] rowY = new double[numRows + 1];
            rowY[0] = 0.0;
            for (int r = 0; r < numRows; r++)
                rowY[r + 1] = rowY[r] + table.Rows[r].Height;

            // Build merged-cell lookup. Modern tables (TABLECONTENT object) provide
            // MergedCellRanges; the classic ACAD_TABLE entity instead stores the merge on the
            // cells themselves: the top-left cell of a merged region carries the number of
            // spanned columns/rows in BorderWidth/BorderHeight (DXF 175/176) and the covered
            // cells are marked with MergedValue = 1 (DXF 173).
            var mergedRanges = new List<ACadSharp.Entities.TableEntity.CellRange>();
            var mergedNonPrimary = new HashSet<(int r, int c)>();
            var mergedSpan = new Dictionary<(int r, int c), ACadSharp.Entities.TableEntity.CellRange>();
            void AddMergedRange(int top, int left, int bottom, int right)
            {
                top = Math.Max(0, top);
                left = Math.Max(0, left);
                bottom = Math.Min(bottom, numRows - 1);
                right = Math.Min(right, numCols - 1);
                if (bottom < top || right < left) return;
                if (bottom == top && right == left) return; // a single cell is not a merge
                var range = new ACadSharp.Entities.TableEntity.CellRange
                {
                    TopRowIndex = top,
                    LeftColumnIndex = left,
                    BottomRowIndex = bottom,
                    RightColumnIndex = right
                };
                mergedRanges.Add(range);
                for (int r = top; r <= bottom; r++)
                {
                    for (int c = left; c <= right; c++)
                    {
                        if (r == top && c == left) mergedSpan[(r, c)] = range;
                        else mergedNonPrimary.Add((r, c));
                    }
                }
            }
            foreach (var range in table.MergedCellRanges)
                AddMergedRange(range.TopRowIndex, range.LeftColumnIndex, range.BottomRowIndex, range.RightColumnIndex);
            for (int r = 0; r < numRows; r++)
            {
                var row = table.Rows[r];
                for (int c = 0; c < numCols && c < row.Cells.Count; c++)
                {
                    if (mergedSpan.ContainsKey((r, c)) || mergedNonPrimary.Contains((r, c))) continue;
                    var cell = row.Cells[c];
                    if (cell.BorderWidth > 1 || cell.BorderHeight > 1)
                        AddMergedRange(r, c, r + Math.Max(1, cell.BorderHeight) - 1, c + Math.Max(1, cell.BorderWidth) - 1);
                }
            }
            // Cells flagged as merged-away never display their own content, even when no
            // covering range was found (defensive against inconsistent span data)
            for (int r = 0; r < numRows; r++)
            {
                var row = table.Rows[r];
                for (int c = 0; c < numCols && c < row.Cells.Count; c++)
                {
                    if (row.Cells[c].MergedValue && !mergedSpan.ContainsKey((r, c)))
                        mergedNonPrimary.Add((r, c));
                }
            }

            // Convert local table 2D coordinates (right=x, down=y) to WCS point
            GeoPoint Pt(double x, double y) => origin + x * xDir + y * yDown;

            var geoList = new GeoObjectList();

            GeoObject.Line MakeBorderLine(GeoPoint p0, GeoPoint p1)
            {
                var l = GeoObject.Line.Construct();
                l.StartPoint = p0;
                l.EndPoint = p1;
                // grid lines inherit the table entity's attributes (ByLayer color resolves
                // to the layer color, plus layer, linetype and line weight)
                SetAttributes(l, table);
                return l;
            }

            // Horizontal grid lines: skip interior segments of merged ranges
            for (int r = 0; r <= numRows; r++)
            {
                double y = rowY[r];
                // A merged range suppresses the horizontal line at row position r
                // where topRow < r <= bottomRow (line is interior to the range)
                var gaps = new List<(double from, double to)>();
                foreach (var range in mergedRanges)
                {
                    if (r > range.TopRowIndex && r <= range.BottomRowIndex)
                        gaps.Add((colX[range.LeftColumnIndex], colX[Math.Min(range.RightColumnIndex + 1, numCols)]));
                }
                if (gaps.Count == 0)
                {
                    geoList.Add(MakeBorderLine(Pt(0, y), Pt(colX[numCols], y)));
                }
                else
                {
                    gaps.Sort((a, b) => a.from.CompareTo(b.from));
                    double cur = 0;
                    foreach (var gap in gaps)
                    {
                        if (cur < gap.from - 1e-10)
                            geoList.Add(MakeBorderLine(Pt(cur, y), Pt(gap.from, y)));
                        if (gap.to > cur) cur = gap.to;
                    }
                    if (cur < colX[numCols] - 1e-10)
                        geoList.Add(MakeBorderLine(Pt(cur, y), Pt(colX[numCols], y)));
                }
            }

            // Vertical grid lines: skip interior segments of merged ranges
            for (int c = 0; c <= numCols; c++)
            {
                double x = colX[c];
                var gaps = new List<(double from, double to)>();
                foreach (var range in mergedRanges)
                {
                    if (c > range.LeftColumnIndex && c <= range.RightColumnIndex)
                        gaps.Add((rowY[range.TopRowIndex], rowY[Math.Min(range.BottomRowIndex + 1, numRows)]));
                }
                if (gaps.Count == 0)
                {
                    geoList.Add(MakeBorderLine(Pt(x, 0), Pt(x, rowY[numRows])));
                }
                else
                {
                    gaps.Sort((a, b) => a.from.CompareTo(b.from));
                    double cur = 0;
                    foreach (var gap in gaps)
                    {
                        if (cur < gap.from - 1e-10)
                            geoList.Add(MakeBorderLine(Pt(x, cur), Pt(x, gap.from)));
                        if (gap.to > cur) cur = gap.to;
                    }
                    if (cur < rowY[numRows] - 1e-10)
                        geoList.Add(MakeBorderLine(Pt(x, cur), Pt(x, rowY[numRows])));
                }
            }

            // Cell text
            for (int r = 0; r < numRows; r++)
            {
                var row = table.Rows[r];
                for (int c = 0; c < numCols; c++)
                {
                    if (mergedNonPrimary.Contains((r, c))) continue;
                    if (c >= row.Cells.Count) continue;
                    var cell = row.Cells[c];

                    var content = cell.Content ?? cell.Contents?.FirstOrDefault();
                    if (content == null) continue;

                    string cellText = content.CadValue?.FormattedValue;
                    // A block cell holds its block record as the value; ToString() of a CadObject
                    // gives its object name (e.g. "BLOCK_RECORD:my_block"), which is not cell text
                    if (string.IsNullOrEmpty(cellText) && !(content.CadValue?.Value is ACadSharp.CadObject))
                        cellText = content.CadValue?.Value?.ToString();
                    if (string.IsNullOrWhiteSpace(cellText)) continue;

                    // Determine cell span (merged or single)
                    int colEnd = c + 1;
                    int rowEnd = r + 1;
                    if (mergedSpan.TryGetValue((r, c), out var span))
                    {
                        colEnd = span.RightColumnIndex + 1;
                        rowEnd = span.BottomRowIndex + 1;
                    }

                    // ACadSharp fills a content format the file does not have with AutoCAD's defaults
                    // (text height 0.18, the default text style); only a format read from the file counts
                    var format = content.Format != null && content.Format.HasData ? content.Format : null;
                    double textHeight = format?.TextHeight ?? 0;
                    if (textHeight <= 0)
                    {
                        // Fall back to half the height of the primary row — not of the whole
                        // merged span, which would double the text size in a two-row merge
                        textHeight = table.Rows[r].Height * 0.5;
                    }
                    if (textHeight < 1e-5) continue;

                    // Center of cell in table-local coordinates
                    double cx = (colX[c] + colX[colEnd]) * 0.5;
                    double cy = (rowY[r] + rowY[rowEnd]) * 0.5;
                    GeoPoint textPos = Pt(cx, cy);

                    var txt = new ACadSharp.Entities.TextEntity
                    {
                        Value = cellText,
                        Height = textHeight,
                        InsertPoint = new XYZ(textPos.x, textPos.y, textPos.z),
                        Normal = table.Normal,
                        Rotation = table.Rotation,
                        HorizontalAlignment = TextHorizontalAlignment.Center,
                        VerticalAlignment = TextVerticalAlignmentType.Middle,
                    };
                    if (format?.TextStyle != null)
                        txt.Style = format.TextStyle;
                    var geo = CreateText(txt, pointsInWcs: true);
                    if (geo != null)
                    {
                        // cell texts inherit the table entity's attributes; without an explicit
                        // ColorDef a Text renders in an undefined color
                        SetAttributes(geo, table);
                        // per-cell content color (TABLECONTENT format color or the classic
                        // cell override, DXF code 64) beats the table color when it is an
                        // explicit color and not ByBlock/ByLayer
                        ACadSharp.Color formatColor = content.Format?.Color ?? default;
                        ACadSharp.Color overrideColor = cell.StyleOverride?.ContentColor ?? default;
                        ACadSharp.Color contentColor = formatColor;
                        if (contentColor.IsByBlock || contentColor.IsByLayer)
                            contentColor = overrideColor;
                        string colorSource = "table";
                        if (!contentColor.IsByBlock && !contentColor.IsByLayer && geo is IColorDef cdef)
                        {
                            cdef.ColorDef = FindOrCreateColor(contentColor, table.Layer);
                            colorSource = "cell";
                        }
                        System.Diagnostics.Trace.WriteLine("dxf: table cell [" + r + "," + c + "]: format=" + DescribeColor(formatColor)
                            + " override=" + DescribeColor(overrideColor) + " -> " + colorSource + " color");
                        geoList.Add(geo);
                    }
                }
            }

            if (geoList.Count == 0) return null;
            if (geoList.Count == 1) return geoList[0];
            var block = GeoObject.Block.Construct();
            block.Set(geoList);
            return block;
        }

        private IGeoObject CreateLwPolyline(ACadSharp.Entities.LwPolyline polyline)
        {
            // Hand-implement bulge→arc conversion (ACadSharp has no Explode())
            Plane plane = Plane(new XYZ(0, 0, polyline.Elevation), polyline.Normal);
            int n = polyline.Vertices.Count;
            if (n < 2) return null;

            List<IGeoObject> segments = new List<IGeoObject>();
            for (int i = 0; i < n; i++)
            {
                int next = polyline.IsClosed ? (i + 1) % n : i + 1;
                if (next >= n) break;

                var v0 = polyline.Vertices[i];
                var v1 = polyline.Vertices[next];
                GeoPoint p0 = plane.ToGlobal(new GeoPoint2D(v0.Location.X, v0.Location.Y));
                GeoPoint p1 = plane.ToGlobal(new GeoPoint2D(v1.Location.X, v1.Location.Y));

                if (Math.Abs(v0.Bulge) < 1e-10)
                {
                    GeoObject.Line l = GeoObject.Line.Construct();
                    l.StartPoint = p0;
                    l.EndPoint = p1;
                    segments.Add(l);
                }
                else
                {
                    ICurve arc = BulgeToArc(p0, p1, v0.Bulge, plane);
                    if (arc != null) segments.Add(arc);
                }
            }
            if (segments.Count == 0) return null;
            if (segments.Count == 1) return segments[0];
            GeoObject.Path path = GeoObject.Path.Construct();
            path.Set(new GeoObjectList(segments), false, 1e-6);
            return path.CurveCount > 0 ? (IGeoObject)path : null;
        }

        private IGeoObject CreatePolyline2D(ACadSharp.Entities.Polyline2D polyline2D)
        {
            // Old-style 2D polyline with vertex entities
            List<IGeoObject> segments = new List<IGeoObject>();
            var verts = new List<Vertex2D>(polyline2D.Vertices);
            int n = verts.Count;
            for (int i = 0; i < n; i++)
            {
                int next = polyline2D.IsClosed ? (i + 1) % n : i + 1;
                if (next >= n) break;
                GeoPoint p0 = GeoPoint(verts[i].Location);
                GeoPoint p1 = GeoPoint(verts[next].Location);
                if (Math.Abs(verts[i].Bulge) < 1e-10)
                {
                    GeoObject.Line l = GeoObject.Line.Construct();
                    l.StartPoint = p0;
                    l.EndPoint = p1;
                    segments.Add(l);
                }
                else
                {
                    // Use the XY plane for old-style 2D polylines
                    Plane plane = Plane(new XYZ(0, 0, 0), new XYZ(0, 0, 1));
                    ICurve arc = BulgeToArc(p0, p1, verts[i].Bulge, plane);
                    if (arc != null) segments.Add(arc);
                }
            }
            if (segments.Count == 0) return null;
            GeoObject.Path go = GeoObject.Path.Construct();
            go.Set(new GeoObjectList(segments), false, 1e-6);
            return go.CurveCount > 0 ? (IGeoObject)go : null;
        }

        private IGeoObject CreateMLine(ACadSharp.Entities.MLine mLine)
        {
            // Hand-implement (ACadSharp has no Explode())
            // Create lines for each pair of consecutive vertices
            List<IGeoObject> lines = new List<IGeoObject>();
            var verts = mLine.Vertices;
            for (int i = 0; i < verts.Count - 1; i++)
            {
                GeoObject.Line l = GeoObject.Line.Construct();
                l.StartPoint = GeoPoint(verts[i].Position);
                l.EndPoint = GeoPoint(verts[i + 1].Position);
                lines.Add(l);
            }
            if (lines.Count == 0) return null;
            GeoObjectList list = new GeoObjectList(lines);
            GeoObjectList res = new GeoObjectList();
            while (list.Count > 0)
            {
                GeoObject.Path go = GeoObject.Path.Construct();
                if (go.Set(list, true, 1e-6)) res.Add(go);
                else break;
            }
            if (res.Count > 1)
            {
                GeoObject.Block blk = GeoObject.Block.Construct();
                blk.Name = "MLINE " + mLine.Handle.ToString("X");
                blk.Set(res);
                return blk;
            }
            if (res.Count == 1) return res[0];
            return null;
        }

        /// <summary>
        /// The font a DXF text style names. AutoCAD keeps the family of a TrueType style in the
        /// style's extended data (see <see cref="TryGetTrueTypeFace"/>), and that wins. Otherwise a
        /// TrueType style carries the file it was loaded from, which is not what a font is called,
        /// so the style name wins where there is one.
        /// </summary>
        private static string FontNameFromStyle(ACadSharp.Tables.TextStyle style)
        {
            if (TryGetTrueTypeFace(style, out string family, out _, out _)) return family;
            string filename = style?.Filename ?? "";
            string name = style?.Name ?? "";
            if (filename.EndsWith(".shx", StringComparison.OrdinalIgnoreCase)) filename = filename.Substring(0, filename.Length - 4);
            if (filename.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase))
            {
                if (name.Length > 1) filename = name;
                else filename = filename.Substring(0, filename.Length - 4);
            }
            return string.IsNullOrEmpty(filename) ? "Arial" : filename;
        }

        /// <summary>
        /// The TrueType face AutoCAD stores in the extended data of a text style (application
        /// ACAD): group 1000 is the font family, e.g. "Century Gothic", group 1071 flags with
        /// 0x1000000 for italic and 0x2000000 for bold. The style's file name (group 3) is then
        /// often empty, and without this the text fell back to Arial. ACadSharp passes the
        /// extended data through without reading it.
        /// </summary>
        private static bool TryGetTrueTypeFace(ACadSharp.Tables.TextStyle style, out string family, out bool bold, out bool italic)
        {
            family = null;
            bold = italic = false;
            if (style == null || !style.ExtendedData.TryGet("ACAD", out ACadSharp.XData.ExtendedData acad)) return false;
            foreach (ACadSharp.XData.ExtendedDataRecord record in acad.Records)
            {
                if (record is ACadSharp.XData.ExtendedDataString name && family == null) family = name.Value?.Trim();
                else if (record is ACadSharp.XData.ExtendedDataInteger32 flags)
                {
                    italic = (flags.Value & 0x1000000) != 0;
                    bold = (flags.Value & 0x2000000) != 0;
                }
            }
            return !string.IsNullOrEmpty(family);
        }

        private string processAcadString(string acstr)
        {
            var sb = new StringBuilder(DecodeUnicodeEscapes(acstr));
            sb.Replace("%%153", "Ø"); sb.Replace("%%127", "°"); sb.Replace("%%214", "Ö");
            sb.Replace("%%220", "Ü"); sb.Replace("%%228", "ä"); sb.Replace("%%246", "ö");
            sb.Replace("%%223", "ß"); sb.Replace("%%u", ""); sb.Replace("%%U", "");
            sb.Replace("%%D", "°"); sb.Replace("%%d", "°"); sb.Replace("%%P", "±");
            sb.Replace("%%p", "±"); sb.Replace("%%C", "Ø"); sb.Replace("%%c", "Ø");
            sb.Replace("%%%", "%");
            return sb.ToString();
        }

        /// <summary>
        /// Replaces the escape \U+XXXX, which DXF uses in any string for a character by its
        /// UTF-16 code (four hex digits), with that character. Some writers encode every
        /// character of a text this way, e.g. "\U+0035\U+0034\U+0039" for "549". ACadSharp
        /// passes the escapes through unchanged.
        /// </summary>
        internal static string DecodeUnicodeEscapes(string value)
        {
            if (string.IsNullOrEmpty(value) || value.IndexOf('\\') < 0) return value;
            var sb = new StringBuilder(value.Length);
            int i = 0;
            while (i < value.Length)
            {
                if (TryReadUnicodeEscape(value, i, out char c))
                {
                    sb.Append(c);
                    i += 7;
                }
                else sb.Append(value[i++]);
            }
            return sb.ToString();
        }

        /// <summary>
        /// True if <paramref name="value"/> holds an escape \U+XXXX at <paramref name="index"/>;
        /// <paramref name="c"/> is then the character it stands for.
        /// </summary>
        private static bool TryReadUnicodeEscape(string value, int index, out char c)
        {
            c = '\0';
            if (index + 7 > value.Length || value[index] != '\\'
                || (value[index + 1] != 'U' && value[index + 1] != 'u') || value[index + 2] != '+')
                return false;
            int code = 0;
            for (int k = index + 3; k < index + 7; k++)
            {
                int digit = HexDigit(value[k]);
                if (digit < 0) return false;
                code = code * 16 + digit;
            }
            c = (char)code;
            return true;
        }

        private static int HexDigit(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }

        /// <summary>
        /// Creates a Text from a DXF TEXT. Its points (groups 10 and 11) are read in the OCS
        /// that the normal spans; callers that build a TextEntity from points they already hold
        /// in world coordinates (MTEXT, table cells, tolerances) pass <paramref name="pointsInWcs"/>.
        /// A text in the SHX font gdt shows symbols for the small letters: they become those symbols, and the text gets
        /// the stroke font <see cref="StrokeFonts.Simplex"/>, which draws them. Callers that have already replaced
        /// the letters, as they knew where the font changes, pass <paramref name="gdtDone"/>.
        /// </summary>
        private IGeoObject CreateText(ACadSharp.Entities.TextEntity txt, bool pointsInWcs = false, bool gdtDone = false)
        {
            GeoObject.Text text = GeoObject.Text.Construct();
            string txtstring = processAcadString(txt.Value ?? "");
            if (txtstring.Trim().Length == 0) return null;

            long trueType = (long)(txt.Style?.TrueType ?? 0);
            TryGetTrueTypeFace(txt.Style, out _, out bool xdataBold, out bool xdataItalic);
            text.Font = FontNameFromStyle(txt.Style);
            if (StrokeFonts.IsGdtFont(text.Font))
            {
                if (!gdtDone) txtstring = StrokeFonts.FromGdtFont(txtstring);
                text.Font = StrokeFonts.Simplex;
            }
            text.Bold = (trueType & 2L) != 0 || xdataBold;
            text.Italic = (trueType & 1L) != 0 || xdataItalic;
            text.TextString = txtstring;

            double h = txt.Height;
            // Groups 72/73 decide which point positions the text: with anything other than
            // left/baseline alignment it is group 11 (AlignmentPoint), and group 10 is then
            // commonly left at (0,0,0). Using group 10 unconditionally piles those texts up
            // on the origin.
            XYZ anchor = txt.InsertPoint;
            if (txt.HorizontalAlignment != TextHorizontalAlignment.Left
                || txt.VerticalAlignment != TextVerticalAlignmentType.Baseline)
            {
                XYZ alignmentPoint = txt.AlignmentPoint;
                // Tolerate writers that announce a non-default alignment but never fill in
                // group 11 — fall back to the insertion point rather than the origin.
                if (alignmentPoint != XYZ.Zero || txt.InsertPoint == XYZ.Zero)
                    anchor = alignmentPoint;
            }
            Plane plane = Plane(anchor, txt.Normal);
            Angle a = new Angle(txt.Rotation);
            GeoVector2D dir2d = new GeoVector2D(a);
            GeoVector linedir = plane.ToGlobal(dir2d);
            GeoVector glyphdir = plane.ToGlobal(dir2d.ToLeft());
            // A TEXT that is mirrored or tilted out of the XY plane has a normal other than
            // (0,0,1); taking its OCS point for a world point misplaces it.
            text.Location = pointsInWcs ? GeoPoint(anchor) : OcsToWcs(anchor, txt.Normal);
            text.LineDirection = linedir;
            text.GlyphDirection = glyphdir;
            // The DXF height is the height of the capital letters, TextSize the em height of
            // the font (issue #506). The export multiplies by the same factor.
            h /= text.CapHeightFactor;
            text.TextSize = h;
            linedir.Length = h * txt.WidthFactor;
            if (!linedir.IsNullVector()) text.LineDirection = linedir;

            // Map horizontal alignment
            text.LineAlignment = GeoObject.Text.LineAlignMode.Left;
            text.Alignment = GeoObject.Text.AlignMode.Bottom;
            switch (txt.HorizontalAlignment)
            {
                case TextHorizontalAlignment.Left: text.LineAlignment = GeoObject.Text.LineAlignMode.Left; break;
                case TextHorizontalAlignment.Center: text.LineAlignment = GeoObject.Text.LineAlignMode.Center; break;
                case TextHorizontalAlignment.Right: text.LineAlignment = GeoObject.Text.LineAlignMode.Right; break;
            }
            switch (txt.VerticalAlignment)
            {
                case TextVerticalAlignmentType.Baseline: text.Alignment = GeoObject.Text.AlignMode.Baseline; break;
                case TextVerticalAlignmentType.Bottom: text.Alignment = GeoObject.Text.AlignMode.Bottom; break;
                case TextVerticalAlignmentType.Middle: text.Alignment = GeoObject.Text.AlignMode.Center; break;
                case TextVerticalAlignmentType.Top: text.Alignment = GeoObject.Text.AlignMode.Top; break;
            }
            if (text.TextSize < 1e-5) return null;
            // DXF puts the top or the middle of the capital letters at the anchor, Text the top of the em box or the
            // middle between ascent and descent: move the location so that the letters end up where AutoCAD draws them.
            double anchorOffset = text.DxfAnchorOffset(text.Alignment);
            if (anchorOffset != 0.0 && !glyphdir.IsNullVector())
                text.Location = text.Location + anchorOffset * text.TextSize * glyphdir.Normalized;
            return text;
        }

        /// <summary>
        /// Imports a DIMENSION as the anonymous block AutoCAD keeps with it, which holds the
        /// picture it drew: dimension line, extension lines, arrows and the measurement text.
        /// Like the block of an INSERT, its contents on layer "0" and ByBlock take the attributes
        /// of the DIMENSION. A DIMENSION without that block (DXF R12 and several third party
        /// writers leave it out) is drawn by ACadSharp from its definition points and style.
        /// The data that makes the block a dimension is kept in UserData, see
        /// <see cref="SetDimensionUserData"/>.
        /// With the setting "DxfDwg.ImportDimension" set to "As Dimension" the DIMENSION becomes a
        /// <see cref="GeoObject.Dimension"/> instead, where its definition points allow that.
        /// </summary>
        private IGeoObject CreateDimension(ACadSharp.Entities.Dimension dimension)
        {
            if (dimensionsAsDimension)
            {
                GeoObject.Dimension native = TryCreateNativeDimension(dimension);
                if (native != null)
                {
                    SetDimensionUserData(native, dimension);
                    return native;
                }
                // the type has no counterpart or the rebuild failed: keep the picture
            }
            BlockRecord blockRec = dimension.Block;
            if (blockRec == null || blockRec.Entities.Count == 0)
            {
                try
                {
                    dimension.UpdateBlock();
                    blockRec = dimension.Block;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.WriteLine("dxf: dimension " + dimension.Handle.ToString("X")
                        + " has no block and could not be regenerated: " + ex.Message);
                    return null;
                }
            }
            GeoObject.Block block = FindBlock(blockRec, true);
            if (block == null || block.Count == 0) return null;
            GeoObject.Block res = CopyBlock(block);
            ResolveLayerZero(res, dimension);
            SetDimensionUserData(res, dimension);
            return res;
        }

        /// <summary>
        /// Keeps what makes an imported block a dimension: the DXF dimension type under the key
        /// "CADability.DxfDimension", the measured value ("CADability.DxfDimension.Measurement"),
        /// the text override ("CADability.DxfDimension.Text") and the name of the dimension
        /// style ("CADability.DxfDimension.Style"). An application can tell imported dimensions
        /// from ordinary blocks by the first key.
        /// </summary>
        private static void SetDimensionUserData(IGeoObject go, ACadSharp.Entities.Dimension dimension)
        {
            go.UserData.Add("CADability.DxfDimension", dimension.GetType().Name);
            try
            {
                double measurement = dimension.Measurement;
                if (!double.IsNaN(measurement) && !double.IsInfinity(measurement))
                    go.UserData.Add("CADability.DxfDimension.Measurement", measurement);
            }
            catch (Exception) { /* a degenerate dimension has no measurement */ }
            if (!string.IsNullOrEmpty(dimension.Text))
                go.UserData.Add("CADability.DxfDimension.Text", dimension.Text);
            if (dimension.Style != null)
                go.UserData.Add("CADability.DxfDimension.Style", dimension.Style.Name);
        }

        /// <summary>
        /// Builds CADability's own <see cref="GeoObject.Dimension"/> from a DXF DIMENSION: a
        /// dimension that can be measured, edited and moved, instead of the frozen picture the
        /// anonymous block holds. CADability redraws it with its own style engine, so it will
        /// not look line for line like the original, which is why this is only done on request.
        /// Returns null when the type has no counterpart or the definition points describe
        /// nothing that can be drawn; the caller then keeps the block.
        /// </summary>
        private GeoObject.Dimension TryCreateNativeDimension(ACadSharp.Entities.Dimension dimension)
        {
            try
            {
                GeoObject.Dimension dim = MapDimensionGeometry(dimension);
                if (dim == null) return null;
                dim.DimensionStyle = FindOrCreateDimensionStyle(dimension);
                ApplyDimensionText(dim, dimension);
                return dim;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine("dxf: dimension " + dimension.Handle.ToString("X")
                    + " (" + dimension.GetType().Name + ") not rebuilt as a Dimension, keeping the block: "
                    + ex.Message);
                return null;
            }
        }

        /// <summary>
        /// The definition points of a DXF dimension, in the shape CADability's dimension wants
        /// them. All eight DXF types have a counterpart: the three angular ones, the arc length
        /// dimension among them, share CADability's DimAngle, and the ordinate dimension becomes
        /// a coordinate dimension. Null means the definition points do not describe a dimension
        /// that can be drawn.
        /// </summary>
        private GeoObject.Dimension MapDimensionGeometry(ACadSharp.Entities.Dimension dimension)
        {
            GeoVector normal = GeoVector(dimension.Normal);
            if (normal.IsNullVector()) normal = CADability.GeoVector.ZAxis;
            normal.Norm();
            // The rotation angles below are measured in the OCS that the normal spans.
            Plane ocs = Plane(XYZ.Zero, new XYZ(normal.x, normal.y, normal.z));
            GeoVector ocsX = ocs.DirectionX;
            GeoVector ocsY = ocs.DirectionY;

            GeoObject.Dimension dim = GeoObject.Dimension.Construct();
            dim.Normal = normal;
            switch (dimension)
            {
                // DimensionLinear derives from DimensionAligned, so it has to be asked first
                case ACadSharp.Entities.DimensionLinear linear:
                    {
                        GeoVector dir = Math.Cos(linear.Rotation) * ocsX + Math.Sin(linear.Rotation) * ocsY;
                        if (dir.IsNullVector()) return null;
                        dim.DimType = GeoObject.Dimension.EDimType.DimPoints;
                        dim.DimLineDirection = dir;
                        dim.DimLineRef = GeoPoint(linear.DefinitionPoint);
                        dim.AddPoint(GeoPoint(linear.FirstPoint));
                        dim.AddPoint(GeoPoint(linear.SecondPoint));
                    }
                    break;
                case ACadSharp.Entities.DimensionAligned aligned:
                    {
                        GeoPoint p1 = GeoPoint(aligned.FirstPoint);
                        GeoPoint p2 = GeoPoint(aligned.SecondPoint);
                        GeoVector dir = p2 - p1; // an aligned dimension runs parallel to its points
                        if (dir.IsNullVector()) return null;
                        dim.DimType = GeoObject.Dimension.EDimType.DimPoints;
                        dim.DimLineDirection = dir;
                        dim.DimLineRef = GeoPoint(aligned.DefinitionPoint);
                        dim.AddPoint(p1);
                        dim.AddPoint(p2);
                    }
                    break;
                case ACadSharp.Entities.DimensionRadius radial:
                    {
                        // a radial dimension has its center in group 10 and the point on the
                        // circle in group 15
                        GeoPoint center = GeoPoint(radial.DefinitionPoint);
                        GeoVector dir = GeoPoint(radial.AngleVertex) - center;
                        double r = dir.Length;
                        if (r < Precision.eps) return null;
                        dir.Norm();
                        dim.DimType = GeoObject.Dimension.EDimType.DimRadius;
                        dim.AddPoint(center);
                        dim.Radius = r;
                        // DimLineRef is where the dimension line ends; a leader length of zero
                        // puts it on the circle.
                        dim.DimLineRef = center + (r + Math.Max(0.0, radial.LeaderLength)) * dir;
                    }
                    break;
                case ACadSharp.Entities.DimensionDiameter diametric:
                    {
                        // group 15 is the end of the diameter where the leader and the text are,
                        // group 10 the opposite one
                        GeoPoint onCircle = GeoPoint(diametric.AngleVertex);
                        GeoPoint opposite = GeoPoint(diametric.DefinitionPoint);
                        GeoPoint center = new GeoPoint(onCircle, opposite);
                        GeoVector dir = onCircle - center;
                        double r = dir.Length;
                        if (r < Precision.eps) return null;
                        dir.Norm();
                        dim.DimType = GeoObject.Dimension.EDimType.DimDiameter;
                        dim.AddPoint(center);
                        dim.Radius = r;
                        // Without a leader AutoCAD draws the dimension line across the circle,
                        // which is what CADability does for a reference point inside it.
                        dim.DimLineRef = diametric.LeaderLength > 0.0
                            ? center + (r + diametric.LeaderLength) * dir
                            : center + 0.5 * r * dir;
                    }
                    break;
                case ACadSharp.Entities.DimensionAngular3Pt angular3:
                    {
                        GeoPoint center = GeoPoint(angular3.AngleVertex);
                        GeoPoint arcPoint = GeoPoint(angular3.DefinitionPoint);
                        if (!SetAngleDimension(dim, center, GeoPoint(angular3.FirstPoint) - center,
                                GeoPoint(angular3.SecondPoint) - center, arcPoint, normal, (arcPoint - center).Length))
                            return null;
                    }
                    break;
                case ACadSharp.Entities.DimensionAngular2Line angular2:
                    {
                        GeoPoint center = GeoPoint(angular2.Center); // where the two lines cross
                        if (double.IsNaN(center.x) || double.IsNaN(center.y) || double.IsNaN(center.z))
                            return null; // parallel lines have no vertex
                        GeoPoint arcPoint = GeoPoint(angular2.DimensionArc);
                        GeoVector leg1 = GeoPoint(angular2.SecondPoint) - GeoPoint(angular2.FirstPoint);
                        GeoVector leg2 = GeoPoint(angular2.DefinitionPoint) - GeoPoint(angular2.AngleVertex);
                        if (!SetAngleDimension(dim, center, leg1, leg2, arcPoint, normal, (arcPoint - center).Length))
                            return null;
                    }
                    break;
                case ACadSharp.Entities.DimensionArc arc:
                    {
                        // An arc length dimension is an angular dimension whose text shows the
                        // length of the arc instead of the angle, which CADability's dimension
                        // style has as its fifth way of writing an angle (see MapDimensionStyle).
                        // The legs keep the radius of the arc, because the length is read off it.
                        GeoPoint center = GeoPoint(arc.Center);
                        GeoVector leg1 = GeoPoint(arc.FirstPoint) - center;
                        GeoVector leg2 = GeoPoint(arc.SecondPoint) - center;
                        if (!SetAngleDimension(dim, center, leg1, leg2, GeoPoint(arc.DefinitionPoint), normal, leg1.Length))
                            return null;
                    }
                    break;
                case ACadSharp.Entities.DimensionOrdinate ordinate:
                    {
                        // An ordinate dimension measures one feature against the origin (group
                        // 10), along the X or the Y axis of the drawing.
                        dim.DimType = GeoObject.Dimension.EDimType.DimCoord;
                        dim.DimLineDirection = ordinate.IsOrdinateTypeX ? ocsX : ocsY;
                        dim.DimLineRef = GeoPoint(ordinate.LeaderEndpoint);
                        dim.AddPoint(GeoPoint(ordinate.DefinitionPoint));
                        dim.AddPoint(GeoPoint(ordinate.FeatureLocation));
                    }
                    break;
                default:
                    return null; // a dimension type this version of ACadSharp does not know
            }
            // Every type but the angular one spans its plane from the dimension line and the
            // normal. Where those are parallel the dimension cannot be drawn at all, and the
            // picture in the block is the better answer.
            if (dim.DimType != GeoObject.Dimension.EDimType.DimAngle)
            {
                GeoVector dimLine = dim.DimType == GeoObject.Dimension.EDimType.DimRadius
                    || dim.DimType == GeoObject.Dimension.EDimType.DimDiameter
                    ? dim.DimLineRef - dim.GetPoint(0)
                    : dim.DimLineDirection;
                if (dimLine.IsNullVector() || (normal ^ dimLine).IsNullVector()) return null;
            }
            return dim;
        }

        /// <summary>
        /// Fills an angular dimension. DXF gives the two legs as lines that may point either
        /// way and says which of the four sectors is meant by the point the dimension arc runs
        /// through. CADability sweeps counterclockwise from the first leg to the second, so the
        /// legs are turned into the pair that encloses that point. The points on the legs are
        /// placed at <paramref name="legRadius"/> from the center.
        /// </summary>
        private static bool SetAngleDimension(GeoObject.Dimension dim, GeoPoint center,
            GeoVector leg1, GeoVector leg2, GeoPoint arcPoint, GeoVector normal, double legRadius)
        {
            if (leg1.IsNullVector() || leg2.IsNullVector()) return false;
            GeoVector toArc = arcPoint - center;
            if (toArc.Length < Precision.eps || legRadius < Precision.eps) return false;
            Plane plane;
            try { plane = new Plane(center, normal); }
            catch (PlaneException) { return false; }

            double a1 = plane.Project(leg1).Angle.Radian;
            double a2 = plane.Project(leg2).Angle.Radian;
            double toArcAngle = plane.Project(toArc).Angle.Radian;
            GeoVector best1 = leg1, best2 = leg2;
            double smallestSweep = double.MaxValue;
            for (int flip1 = 0; flip1 < 2; flip1++)
            {
                for (int flip2 = 0; flip2 < 2; flip2++)
                {
                    double start = a1 + flip1 * Math.PI;
                    double sweep = Normalized(a2 + flip2 * Math.PI - start);
                    if (Normalized(toArcAngle - start) > sweep) continue; // the arc is elsewhere
                    if (sweep >= smallestSweep) continue;
                    smallestSweep = sweep;
                    best1 = flip1 == 0 ? leg1 : -leg1;
                    best2 = flip2 == 0 ? leg2 : -leg2;
                }
            }
            best1.Norm();
            best2.Norm();
            if ((best1 ^ best2).IsNullVector()) return false; // collinear legs span no plane
            dim.DimType = GeoObject.Dimension.EDimType.DimAngle;
            dim.AddPoint(center);
            dim.AddPoint(center + legRadius * best1);
            dim.AddPoint(center + legRadius * best2);
            dim.DimLineRef = arcPoint;
            return true;
        }

        /// <summary>An angle brought into [0, 2π).</summary>
        private static double Normalized(double angle)
        {
            double res = angle % (2.0 * Math.PI);
            return res < 0.0 ? res + 2.0 * Math.PI : res;
        }

        /// <summary>
        /// The CADability dimension style for a DXF dimension. Overrides of the style it names
        /// (XData "DSTYLE", the rule rather than the exception in real drawings) are applied, so
        /// such a dimension gets a style of its own, which is not written into the style its
        /// neighbours use. Dimensions that end up with the same data share one style.
        /// </summary>
        private Attribute.DimensionStyle FindOrCreateDimensionStyle(ACadSharp.Entities.Dimension dimension)
        {
            ACadSharp.Tables.DimensionStyle acad;
            try { acad = dimension.GetActiveDimensionStyle(); }
            catch (Exception) { acad = dimension.Style; }
            if (acad == null) acad = ACadSharp.Tables.DimensionStyle.Default;

            string name = dimension.Style?.Name ?? acad.Name ?? "Standard";
            Attribute.DimensionStyle style = Attribute.DimensionStyle.GetDefault();
            MapDimensionStyle(acad, style, dimension);
            foreach ((Attribute.DimensionStyle pristine, Attribute.DimensionStyle used) in importedDimensionStyles)
            {
                if (pristine.SameData(style)) return used;
            }
            style.Name = UnusedDimensionStyleName(name);
            importedDimensionStyles.Add((style.Clone(), style));
            project.DimensionStyleList.Add(style);
            return style;
        }

        private string UnusedDimensionStyleName(string name)
        {
            if (project.DimensionStyleList.Find(name) == null) return name;
            for (int i = 1; ; i++)
            {
                string candidate = name + "_" + i.ToString();
                if (project.DimensionStyleList.Find(candidate) == null) return candidate;
            }
        }

        /// <summary>
        /// Translates the DIMSTYLE variables that CADability has a counterpart for. DIMSCALE
        /// is applied to the sizes rather than kept, because CADability draws its sizes as they
        /// are. Left out are the parts CADability expresses differently or not at all:
        /// alternate units, tolerance texts, the fit rules and the text placement variables.
        /// </summary>
        private void MapDimensionStyle(ACadSharp.Tables.DimensionStyle acad,
            Attribute.DimensionStyle style, ACadSharp.Entities.Dimension owner)
        {
            double scale = acad.ScaleFactor > 0.0 ? acad.ScaleFactor : 1.0;
            style.Types = Attribute.DimensionStyle.ETypeFlag.DimAllTypes;
            style.SymbolSize = acad.ArrowSize * scale;
            style.ExtLineOffset = acad.ExtensionLineOffset * scale;
            style.ExtLineExtension = acad.ExtensionLineExtension * scale;
            style.DimLineExtension = acad.DimensionLineExtension * scale;
            style.DimensionLineGap = acad.DimensionLineGap * scale;
            style.LineIncrement = acad.DimensionLineIncrement * scale;
            style.CenterMarkSize = Math.Abs(acad.CenterMarkSize) * scale;
            style.Scale = acad.LinearScaleFactor != 0.0 ? acad.LinearScaleFactor : 1.0;
            style.ScaleAlt = acad.AlternateUnitScaleFactor != 0.0 ? acad.AlternateUnitScaleFactor : 1.0;
            style.Round = acad.Rounding > 0.0 ? acad.Rounding : DecimalsToRounding(acad.DecimalPlaces);
            style.RoundAlt = acad.AlternateUnitRounding > 0.0
                ? acad.AlternateUnitRounding : DecimalsToRounding(acad.AlternateUnitDecimalPlaces);
            // An arc length dimension is an angular one whose text is the length of the arc. Its
            // symbol has no place of its own in CADability, so it leads the text; AutoCAD puts
            // it above the text when DIMARCSYM says so.
            bool arcLength = owner is ACadSharp.Entities.DimensionArc;
            style.AngleText = arcLength
                ? Attribute.DimensionStyle.EAngleText.ArcLength
                : MapAngleText(acad.AngularUnit);
            string arcSymbol = arcLength && acad.ArcLengthSymbolPosition != ArcLengthSymbolPosition.None
                ? ArcLengthSymbol : "";
            style.TextPrefix = arcSymbol + (acad.Prefix ?? "");
            style.TextPostfix = acad.Suffix ?? "";
            style.TextFont = FontNameFromStyle(acad.Style);
            // DIMTXT is the height of the capital letters like the height of a TEXT, while
            // CADability draws the dimension text with TextSize as the em height (issue #506).
            double emHeight = acad.TextHeight * scale / GeoObject.Text.GetCapHeightFactor(style.TextFont, false, false);
            style.TextSize = emHeight;
            style.TextSizeTol = emHeight * acad.ToleranceScaleFactor;
            // DIMTAD says whether the text sits on the dimension line or above it, DIMGAP how
            // far; CADability measures that distance in multiples of TextSize.
            style.TextDist = acad.TextVerticalAlignment == DimensionTextVerticalAlignment.Centered
                || emHeight <= 0.0
                ? 0.0
                : Math.Abs(acad.DimensionLineGap) * scale / emHeight;
            style.Symbol = MapArrowSymbol(acad);
            style.DimNoExtLine1 = acad.SuppressFirstExtensionLine;
            style.DimNoExtLine2 = acad.SuppressSecondExtensionLine;
            style.DimNoDimLine = acad.SuppressFirstDimensionLine && acad.SuppressSecondDimensionLine;
            style.DimTxtInsideHor = acad.TextInsideHorizontal;
            style.DimTxtOutsideHor = acad.TextOutsideHorizontal;
            style.DimTxtOutside = acad.TextOutsideExtensions;
            style.DimLineColor = DimensionStyleColor(acad.DimensionLineColor, owner);
            style.ExtLineColor = DimensionStyleColor(acad.ExtensionLineColor, owner);
            style.FontColor = DimensionStyleColor(acad.TextColor, owner);
            style.FillColor = style.DimLineColor;
            style.DimLineWidth = DimensionStyleWidth(acad.DimensionLineWeight, owner);
            style.ExtLineWidth = DimensionStyleWidth(acad.ExtensionLineWeight, owner);
        }

        /// <summary>The symbol AutoCAD marks an arc length with.</summary>
        internal const string ArcLengthSymbol = "\u2312";

        /// <summary>
        /// DIMAUNIT, the four ways AutoCAD writes an angle. CADability knows a fifth, the length
        /// of the arc, which only an arc length dimension uses.
        /// </summary>
        private static Attribute.DimensionStyle.EAngleText MapAngleText(ACadSharp.Types.Units.AngularUnitFormat unit)
        {
            switch (unit)
            {
                case ACadSharp.Types.Units.AngularUnitFormat.DegreesMinutesSeconds:
                    return Attribute.DimensionStyle.EAngleText.DegreeMinuteSecond;
                case ACadSharp.Types.Units.AngularUnitFormat.Gradians:
                    return Attribute.DimensionStyle.EAngleText.Grade;
                case ACadSharp.Types.Units.AngularUnitFormat.Radians:
                    return Attribute.DimensionStyle.EAngleText.Radian;
                default:
                    return Attribute.DimensionStyle.EAngleText.DegreeDecimal;
            }
        }

        /// <summary>DIMDEC as the rounding increment CADability formats with.</summary>
        private static double DecimalsToRounding(short decimalPlaces)
        {
            int places = Math.Min(8, Math.Max(0, (int)decimalPlaces));
            return Math.Pow(10.0, -places);
        }

        /// <summary>
        /// A DIMSTYLE color is ByBlock by default, which for a dimension means the color of the
        /// DIMENSION itself.
        /// </summary>
        private ColorDef DimensionStyleColor(ACadSharp.Color color, Entity owner)
        {
            if (color.IsByBlock) return FindOrCreateColor(owner.Color, owner.Layer);
            return FindOrCreateColor(color, owner.Layer);
        }

        /// <summary>
        /// The same for a DIMSTYLE lineweight, which is ByBlock by default as well.
        /// </summary>
        private LineWidth DimensionStyleWidth(LineWeightType weight, Entity owner)
        {
            LineWeightType lw = weight == LineWeightType.ByBlock ? owner.LineWeight : weight;
            if (lw == LineWeightType.ByLayer && owner.Layer != null) lw = owner.Layer.LineWeight;
            if ((int)lw < 0) lw = LineWeightType.W0;
            return project.LineWidthList.CreateOrFind("DXF_" + lw.ToString(), ((int)lw) / 100.0);
        }

        /// <summary>
        /// AutoCAD names its arrow heads by block, CADability picks from a few shapes. An unknown
        /// or user defined arrow block becomes the filled arrow AutoCAD also uses when no block
        /// is named.
        /// </summary>
        private static Attribute.DimensionStyle.ESymbol MapArrowSymbol(ACadSharp.Tables.DimensionStyle acad)
        {
            BlockRecord arrow = acad.SeparateArrowBlocks ? acad.DimArrow1 : acad.ArrowBlock;
            string name = (arrow?.Name ?? "").TrimStart('_').ToUpperInvariant();
            switch (name)
            {
                case "OPEN":
                case "OPEN30":
                case "OPEN90":
                    return Attribute.DimensionStyle.ESymbol.DimOpenArrow;
                case "CLOSED":
                case "CLOSEDBLANK":
                    return Attribute.DimensionStyle.ESymbol.DimClosedArrow;
                case "DOT":
                case "DOTSMALL":
                    return Attribute.DimensionStyle.ESymbol.DimFilledCircle;
                case "DOTBLANK":
                case "ORIGIN":
                case "ORIGIN2":
                    return Attribute.DimensionStyle.ESymbol.DimCircle;
                case "OBLIQUE":
                case "ARCHTICK":
                case "INTEGRAL":
                    return Attribute.DimensionStyle.ESymbol.DimSlash;
                default:
                    return Attribute.DimensionStyle.ESymbol.DimFilledArrow;
            }
        }

        /// <summary>
        /// DXF group 1 overrides the measured text: empty means "use the measurement", a single
        /// space means "no text at all", and anything else is the text, where "&lt;&gt;" stands
        /// for the measurement. CADability has no such placeholder, so a text around it becomes
        /// prefix and postfix and the measurement keeps being computed.
        /// </summary>
        private void ApplyDimensionText(GeoObject.Dimension dim, ACadSharp.Entities.Dimension dimension)
        {
            string text = dimension.Text;
            if (string.IsNullOrEmpty(text)) return; // measured, CADability formats it itself
            text = processAcadString(StripMTextFormatCodes(text));
            if (text.Trim().Length == 0)
            {
                dim.SetDimText(0, " "); // a single space suppresses the text in AutoCAD
                return;
            }
            int placeholder = text.IndexOf("<>", StringComparison.Ordinal);
            if (placeholder < 0)
            {
                dim.SetDimText(0, text);
                return;
            }
            dim.SetPrefix(0, text.Substring(0, placeholder));
            dim.SetPostfix(0, text.Substring(placeholder + 2));
        }

        /// <summary>
        /// The text of an MTEXT value without its format codes. Where a font code (\f or \F) switches to the SHX font gdt,
        /// or <paramref name="gdt"/> says that the text starts in it, the small letters become the symbols that gdt shows
        /// for them (<see cref="StrokeFonts.FromGdtFont"/>), up to the next font code or the end of the group.
        /// </summary>
        private string StripMTextFormatCodes(string value, bool gdt = false)
        {
            if (string.IsNullOrEmpty(value)) return value;
            var sb = new StringBuilder();
            int i = 0;
            while (i < value.Length)
            {
                if (value[i] == '\\' && i + 1 < value.Length)
                {
                    char next = value[i + 1];
                    // \U+XXXX is a character, not a format code: without this branch the code
                    // below dropped "\U" and left "+XXXX" as text.
                    if (TryReadUnicodeEscape(value, i, out char unicode)) { sb.Append(unicode); i += 7; }
                    else if (next == 'P' || next == 'p') { sb.Append('\n'); i += 2; }
                    else if (next == '~') { sb.Append(' '); i += 2; }
                    else if (next == 'n' || next == 'N') { sb.Append('\n'); i += 2; }
                    else if (next == '\\') { sb.Append('\\'); i += 2; }
                    else if (next == '{') { sb.Append('{'); i += 2; }
                    else if (next == '}') { sb.Append('}'); i += 2; }
                    else if ("HWQTACc".IndexOf(next) >= 0 && SkipNumericParameter(value, i + 2) > i + 2)
                    {
                        // Codes with a number (\H2.5x;, \W0.8;, \Q15;, \C1;): some writers leave
                        // out the semicolon ("\Q10Text"), so read the number and take a
                        // semicolon after it if there is one, instead of searching for the next
                        // semicolon, which left "10Text" or swallowed text up to a later one.
                        i = SkipNumericParameter(value, i + 2);
                        if (i < value.Length && value[i] == ';') i++;
                    }
                    else
                    {
                        // Parameterized codes (\H, \W, \A, \C, \T, \Q, \S, \f, \p, etc.)
                        // end with a semicolon. Toggle codes (\L, \l, \O, \o, \K, \k) have no
                        // parameters. Skip up to and including the terminating semicolon when
                        // present; otherwise skip just the two-char sequence.
                        int semi = value.IndexOf(';', i + 2);
                        if (semi >= 0 && semi - (i + 2) <= 64 && (next == 'f' || next == 'F'))
                        {
                            // \fArial|b0|i0;, \Fgdt; or \Fgdt.shx; the font is the part before the first '|'
                            string font = value.Substring(i + 2, semi - i - 2);
                            int bar = font.IndexOf('|');
                            gdt = StrokeFonts.IsGdtFont(bar >= 0 ? font.Substring(0, bar) : font);
                        }
                        i = semi >= 0 && semi - (i + 2) <= 64 ? semi + 1 : i + 2;
                    }
                }
                else if (value[i] == '{')
                {
                    // Find the matching closing brace. An escaped brace ("\{", "\}") is text
                    // and neither opens nor closes a group.
                    int depth = 1;
                    int j = i + 1;
                    while (j < value.Length && depth > 0)
                    {
                        if (value[j] == '\\') j++;
                        else if (value[j] == '{') depth++;
                        else if (value[j] == '}') depth--;
                        j++;
                    }
                    if (j > value.Length) j = value.Length; // the text ends in a backslash
                    // Without a closing brace the group runs to the end of the text.
                    int innerEnd = depth == 0 ? j - 1 : j;
                    // Always recurse — the format codes inside (e.g. \fArial|b0;, \H2.0;)
                    // will be stripped, preserving any actual text content.
                    // A font code inside the group ends with it.
                    sb.Append(StripMTextFormatCodes(value.Substring(i + 1, innerEnd - i - 1), gdt));
                    i = j;
                }
                else if (gdt)
                    sb.Append(StrokeFonts.FromGdtFont(value[i++].ToString()));
                else
                    sb.Append(value[i++]);
            }
            return sb.ToString();
        }

        /// <summary>
        /// The index after the number of an MTEXT format code that starts at
        /// <paramref name="start"/>, including a trailing "x" (a height or width relative to the
        /// current one). Returns <paramref name="start"/> if no number starts there.
        /// </summary>
        private static int SkipNumericParameter(string value, int start)
        {
            int i = start;
            if (i < value.Length && (value[i] == '+' || value[i] == '-')) i++;
            int digitsStart = i;
            while (i < value.Length && (char.IsDigit(value[i]) || value[i] == '.')) i++;
            if (i == digitsStart) return start;
            if (i < value.Length && (value[i] == 'x' || value[i] == 'X')) i++;
            return i;
        }

        /// <summary>
        /// Reads a width code (\W, e.g. "\W0.7;") at the start of an MTEXT value, before any text, optionally inside
        /// the opening brace of a group. It stretches the whole text, as the export writes it. A width code further on
        /// changes only part of the text, which a <see cref="GeoObject.Text"/> cannot show; it is ignored.
        /// </summary>
        private static bool TryReadLeadingWidthFactor(string value, double styleWidth, out double widthFactor)
        {
            widthFactor = styleWidth;
            if (string.IsNullOrEmpty(value)) return false;
            int i = 0;
            if (value[i] == '{') i++;
            if (i + 2 >= value.Length || value[i] != '\\' || value[i + 1] != 'W') return false;
            int end = value.IndexOf(';', i + 2);
            if (end < 0) return false;
            string number = value.Substring(i + 2, end - i - 2);
            // a trailing "x" makes the factor relative to the current width, which is that of the style at the start
            bool relative = number.EndsWith("x", StringComparison.OrdinalIgnoreCase);
            if (relative) number = number.Substring(0, number.Length - 1);
            if (!double.TryParse(number, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double w) || w <= 0.0) return false;
            widthFactor = relative ? w * styleWidth : w;
            return true;
        }

        private IGeoObject CreateMText(ACadSharp.Entities.MText mText)
        {
            // The width factor of an MTEXT is that of its text style, unless the text starts with a width code (\W)
            double widthFactor = mText.Style?.Width > 0 ? mText.Style.Width : 1.0;
            if (TryReadLeadingWidthFactor(mText.Value, widthFactor, out double leadingWidth)) widthFactor = leadingWidth;
            string plainText = StripMTextFormatCodes(mText.Value ?? "", StrokeFonts.IsGdtFont(FontNameFromStyle(mText.Style)));
            // \P paragraph breaks arrive as '\n'; trim trailing empty lines (common when the
            // content ends with \P)
            string[] lines = plainText.Split('\n');
            int numLines = lines.Length;
            while (numLines > 0 && string.IsNullOrEmpty(lines[numLines - 1]))
                numLines--;
            if (numLines == 0) return null;

            // Map attachment point to horizontal/vertical alignment. The vertical alignment
            // refers to the whole text block (Text handles multi-line block alignment).
            TextHorizontalAlignment hAlign;
            switch (mText.AttachmentPoint)
            {
                case AttachmentPointType.TopCenter:
                case AttachmentPointType.MiddleCenter:
                case AttachmentPointType.BottomCenter:
                    hAlign = TextHorizontalAlignment.Center; break;
                case AttachmentPointType.TopRight:
                case AttachmentPointType.MiddleRight:
                case AttachmentPointType.BottomRight:
                    hAlign = TextHorizontalAlignment.Right; break;
                default:
                    hAlign = TextHorizontalAlignment.Left; break;
            }
            TextVerticalAlignmentType vAlign;
            switch (mText.AttachmentPoint)
            {
                case AttachmentPointType.TopLeft:
                case AttachmentPointType.TopCenter:
                case AttachmentPointType.TopRight:
                    vAlign = TextVerticalAlignmentType.Top; break;
                case AttachmentPointType.MiddleLeft:
                case AttachmentPointType.MiddleCenter:
                case AttachmentPointType.MiddleRight:
                    vAlign = TextVerticalAlignmentType.Middle; break;
                default: // Bottom
                    vAlign = TextVerticalAlignmentType.Bottom; break;
            }

            // Group 11 of an MTEXT is the text direction as a world vector; TEXT, which
            // carries the rest, wants a rotation angle in the OCS. MText.Rotation would read
            // the world X/Y components as that angle, which only holds for a normal of (0,0,1).
            double rotation = mText.Rotation;
            Plane ocsPlane = Plane(XYZ.Zero, mText.Normal);
            GeoVector2D dir2d = ocsPlane.Project(GeoVector(mText.AlignmentPoint));
            if (!dir2d.IsNullVector()) rotation = Math.Atan2(dir2d.y, dir2d.x);

            // A single Text object carries the whole (multi-line) content; it breaks the lines
            // itself at the column width, so editing the text or the width re-wraps correctly.
            var txt = new ACadSharp.Entities.TextEntity
            {
                Value = string.Join("\n", lines, 0, numLines),
                Height = mText.Height,
                WidthFactor = widthFactor,
                Rotation = rotation,
                Style = mText.Style,
                InsertPoint = mText.InsertPoint,
                // MTEXT anchors at its insertion point whatever the attachment point is;
                // mirror it into group 11 so CreateText's alignment rule picks it up.
                AlignmentPoint = mText.InsertPoint,
                Normal = mText.Normal,
                HorizontalAlignment = hAlign,
                VerticalAlignment = vAlign,
            };
            // Unlike TEXT, the MTEXT insertion point is a world point.
            IGeoObject geo = CreateText(txt, pointsInWcs: true, gdtDone: true);
            if (geo is GeoObject.Text text)
            {
                // Automatic word wrap at the MTEXT column width (DXF group code 41)
                if (mText.RectangleWidth > 0) text.ColumnWidth = mText.RectangleWidth;
                // AutoCAD spaces MTEXT baselines 5/3 of the text height apart, scaled by the
                // file's line spacing factor (DXF group code 44, default 1.0). The text height
                // is that of the capital letters, LineSpacing a factor of the em height.
                double factor = mText.LineSpacing > 0 ? mText.LineSpacing : 1.0;
                text.LineSpacing = 5.0 / 3.0 * factor * text.CapHeightFactor;
            }
            return geo;
        }

        private IGeoObject CreateTolerance(ACadSharp.Entities.Tolerance tolerance)
        {
            // DXF TOLERANCE (AcDbFcf) is a Feature Control Frame annotation.
            // The text uses GDT-font characters and %%v cell separators. Convert to a
            // readable plain-text string and import as a Text object at the insertion point.
            string raw = tolerance.Text ?? "";
            string plain = ExtractFcfText(raw, StrokeFonts.IsGdtFont(FontNameFromStyle(tolerance.Style?.Style)));
            // the empty cells at the end of each line of the frame, and the empty last line after ^J
            plain = string.Join("\n", plain.Split('\n').Select(line => line.Trim('|', ' ')).Where(line => line.Length > 0));
            if (string.IsNullOrWhiteSpace(plain)) return null;

            double height = (tolerance.Style?.TextHeight ?? 0) > 0 ? tolerance.Style.TextHeight : 2.5;
            GeoVector dir = GeoVector(tolerance.Direction);
            double rotation = dir.IsNullVector() ? 0.0 : Math.Atan2(dir.y, dir.x);

            var txt = new ACadSharp.Entities.TextEntity
            {
                Value = plain,
                Height = height,
                InsertPoint = tolerance.InsertionPoint,
                Normal = tolerance.Normal,
                Rotation = rotation,
                Style = tolerance.Style?.Style,   // DimensionStyle.Style is the TextStyle
            };
            return CreateText(txt, pointsInWcs: true, gdtDone: true);
        }

        private static string ExtractFcfText(string text, bool gdt = false)
        {
            // Convert FCF (Feature Control Frame) encoding to plain text:
            //   {\Fgdt;x}  → the symbol gdt.shx shows for x, e.g. ⏥ for c (flatness)
            //   %%v        → |  (cell separator)
            //   %%d / %%D  → °
            //   %%p / %%P  → ±
            //   %%c / %%C  → ⌀
            //   ^J         → \n (DXF FCF line break)
            //   \P / \p    → \n
            if (string.IsNullOrEmpty(text)) return text;
            var sb = new StringBuilder(text.Length);
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (c == '{')
                {
                    int depth = 1, j = i + 1;
                    while (j < text.Length && depth > 0)
                    {
                        if (text[j] == '{') depth++;
                        else if (text[j] == '}') depth--;
                        j++;
                    }
                    string inner = text.Substring(i + 1, j - i - 2);
                    // Strip leading format codes of the form \X...; a font code (\Fgdt;) sets the font of the group
                    int k = 0;
                    bool innerGdt = gdt;
                    while (k < inner.Length && inner[k] == '\\')
                    {
                        int semi = inner.IndexOf(';', k + 1);
                        if (semi < 0) { k = inner.Length; break; }
                        if (k + 1 < semi && (inner[k + 1] == 'F' || inner[k + 1] == 'f'))
                        {
                            string font = inner.Substring(k + 2, semi - k - 2);
                            int bar = font.IndexOf('|');
                            innerGdt = StrokeFonts.IsGdtFont(bar >= 0 ? font.Substring(0, bar) : font);
                        }
                        k = semi + 1;
                    }
                    sb.Append(ExtractFcfText(inner.Substring(k), innerGdt));
                    i = j;
                }
                else if (c == '%' && i + 2 < text.Length && text[i + 1] == '%')
                {
                    char code = char.ToLower(text[i + 2]);
                    if (code == 'v') { sb.Append('|'); i += 3; }
                    else if (code == 'd') { sb.Append('°'); i += 3; }
                    else if (code == 'p') { sb.Append('±'); i += 3; }
                    else if (code == 'c') { sb.Append('⌀'); i += 3; }
                    else { sb.Append(c); i++; }
                }
                else if (c == '^' && i + 1 < text.Length && text[i + 1] == 'J')
                {
                    sb.Append('\n'); i += 2;
                }
                else if (c == '\\' && i + 1 < text.Length)
                {
                    char next = char.ToLower(text[i + 1]);
                    if (next == 'p') { sb.Append('\n'); i += 2; }
                    else { i += 2; }
                }
                else
                {
                    sb.Append(gdt && c >= 'a' && c <= 'z' ? StrokeFonts.FromGdtFont(c.ToString()) : c.ToString()); i++;
                }
            }
            return sb.ToString();
        }

        private IGeoObject CreateLeader(ACadSharp.Entities.Leader leader)
        {
            Plane ocs = Plane(XYZ.Zero, leader.Normal);
            GeoObject.Block blk = GeoObject.Block.Construct();
            blk.Name = "Leader:" + leader.Handle.ToString("X");
            if (leader.AssociatedAnnotation != null)
            {
                IGeoObject annotation = GeoObjectFromEntity(leader.AssociatedAnnotation);
                if (annotation != null) blk.Add(annotation);
            }
            GeoPoint[] vtx = new GeoPoint[leader.Vertices.Count];
            for (int i = 0; i < vtx.Length; i++)
                vtx[i] = GeoPoint(leader.Vertices[i]);
            GeoObject.Polyline pln = GeoObject.Polyline.Construct();
            pln.SetPoints(vtx, false);
            blk.Add(pln);
            return blk;
        }

        private IGeoObject CreatePolyline3D(ACadSharp.Entities.Polyline3D polyline3D)
        {
            GeoObject.Polyline res = GeoObject.Polyline.Construct();
            foreach (Vertex3D v in polyline3D.Vertices)
            {
                res.AddPoint(GeoPoint(v.Location));
            }
            res.IsClosed = polyline3D.IsClosed;
            if (res.GetExtent(0.0).Size < 1e-6) return null;
            return res;
        }

        private IGeoObject CreatePoint(ACadSharp.Entities.Point point)
        {
            CADability.GeoObject.Point p = CADability.GeoObject.Point.Construct();
            p.Location = GeoPoint(point.Location);
            p.Symbol = PointSymbol.Cross;
            return p;
        }

        private IGeoObject CreateMesh(ACadSharp.Entities.Mesh mesh)
        {
            GeoPoint[] vertices = new GeoPoint[mesh.Vertices.Count];
            for (int i = 0; i < vertices.Length; i++) vertices[i] = GeoPoint(mesh.Vertices[i]);
            List<Face> faces = new List<Face>();
            foreach (var faceIndices in mesh.Faces)
            {
                int[] idx = faceIndices;
                if (idx.Length < 3) continue;
                bool isQuad = idx.Length >= 4 && idx[3] != idx[2];
                if (idx[0] != idx[1] && idx[1] != idx[2])
                {
                    try
                    {
                        Plane pln = new Plane(vertices[idx[0]], vertices[idx[1]], vertices[idx[2]]);
                        Border bdr = new Border(new GeoPoint2D[] { new GeoPoint2D(0, 0), pln.Project(vertices[idx[1]]), pln.Project(vertices[idx[2]]) });
                        faces.Add(Face.MakeFace(new PlaneSurface(pln), new SimpleShape(bdr)));
                    }
                    catch { }
                }
                if (isQuad && idx[2] != idx[3] && idx[3] != idx[0])
                {
                    try
                    {
                        Plane pln = new Plane(vertices[idx[2]], vertices[idx[3]], vertices[idx[0]]);
                        Border bdr = new Border(new GeoPoint2D[] { new GeoPoint2D(0, 0), pln.Project(vertices[idx[3]]), pln.Project(vertices[idx[0]]) });
                        faces.Add(Face.MakeFace(new PlaneSurface(pln), new SimpleShape(bdr)));
                    }
                    catch { }
                }
            }
            return AssembleFaces(faces);
        }

        private IGeoObject CreateWipeout(ACadSharp.Entities.Wipeout wipeout)
        {
            // Represent as a face in the XY plane
            try
            {
                var boundary = wipeout.ClipBoundaryVertices;
                if (boundary == null || boundary.Count < 3) return null;
                List<GeoPoint> pts = new List<GeoPoint>();
                foreach (var v in boundary) pts.Add(new GeoPoint(v.X, v.Y, 0));
                Plane pln = CADability.Plane.FromPoints(pts.ToArray(), out _, out bool isLinear);
                if (isLinear) return null;
                GeoPoint2D[] pts2D = new GeoPoint2D[pts.Count + 1];
                for (int i = 0; i < pts.Count; i++) pts2D[i] = pln.Project(pts[i]);
                pts2D[pts.Count] = pts2D[0];
                Border bdr = new Border(new Curve2D.Polyline2D(pts2D));
                GeoObject.Hatch h = GeoObject.Hatch.Construct();
                h.CompoundShape = new CompoundShape(new SimpleShape(bdr));
                h.HatchStyle = FindOrCreateSolidHatchStyle(Color.White);
                h.Plane = pln;
                h.UserData["Wipeout"] = new UserInterface.StringProperty("true", "Wipeout");
                return h;
            }
            catch { return null; }
        }
    }

    /// <summary>
    /// Receives the progress of a DXF or DWG import, see <see cref="Import(string, IDxfProgress)"/>. The progress runs
    /// from 0 to 100 percent in phases: each phase sets the size of its steps with <see cref="SetStepIncrement"/> and
    /// then reports the steps it has done with <see cref="DoStep"/>.
    /// </summary>
    public interface IDxfProgress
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
        /// The import is finished or has failed; a progress display can be hidden.
        /// </summary>
        void SetCompleted();
    }

    /// <summary>
    /// Thrown by the DXF/DWG import when the INSERTs and DIMENSIONs of the drawing would create more objects than the
    /// global setting "DxfDwg.MaxImportObjects" allows (1,000,000 by default; a value of 0 or less also means the default).
    /// Every INSERT gets its own copy of its block, so nested blocks multiply, and a small or crafted file could exhaust
    /// the memory.
    /// </summary>
    /// <remarks>
    /// It is thrown while the drawing is converted, by <see cref="Import.Project"/>, and reaches the caller of
    /// <see cref="Project.ReadFromFile(string, string, bool, bool)"/> for "dxf" and "dwg" files directly, never wrapped in
    /// another exception. No project is returned.
    /// <para>
    /// A caller can catch this type to tell the user that the drawing is too large, using <see cref="Limit"/>. To import
    /// such a drawing on purpose, raise the setting, e.g. <c>Settings.GlobalSettings.SetValue("DxfDwg.MaxImportObjects", 5000000)</c>,
    /// and import the file again; an imported object takes about 650 bytes of memory, and up to 1.6 KB during the import.
    /// </para>
    /// <para>
    /// It derives from <see cref="ApplicationException"/>, so handlers written for that type keep catching it.
    /// </para>
    /// </remarks>
    public sealed class DxfImportLimitException : ApplicationException
    {
        internal DxfImportLimitException(long limit)
            : base("The drawing expands to more than " + limit.ToString(System.Globalization.CultureInfo.InvariantCulture)
                  + " objects through its nested blocks and is not imported (setting DxfDwg.MaxImportObjects).")
        {
            Limit = limit;
        }

        /// <summary>
        /// The limit that was exceeded: the value of the setting "DxfDwg.MaxImportObjects" when the import ran, or its
        /// default of 1,000,000.
        /// </summary>
        public long Limit { get; }
    }
}
