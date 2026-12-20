using CADability.Attribute;
using CADability.Curve2D;
using CADability.GeoObject;
using CADability.Shapes;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;
using ACadSharp.Types.Units;
using ACadSharp.XData;
using CSMath;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.IO;
using Color = System.Drawing.Color;
using PlaneSurface = CADability.GeoObject.PlaneSurface;

namespace CADability.DXF
{
    /// <summary>
    /// The AutoCAD version of a DXF or DWG file that <see cref="Export"/> writes. The names are the AutoCAD releases that
    /// introduced the format; each format is read by that release and all later ones.
    /// </summary>
    public enum DxfVersion
    {
        /// <summary>AutoCAD Release 13 (AC1012).</summary>
        R13,
        /// <summary>AutoCAD Release 14 (AC1014).</summary>
        R14,
        /// <summary>AutoCAD 2000, 2000i and 2002 (AC1015): the default and the most widely readable format.</summary>
        AutoCad2000,
        /// <summary>AutoCAD 2004 to 2006 (AC1018).</summary>
        AutoCad2004,
        /// <summary>AutoCAD 2007 to 2009 (AC1021).</summary>
        AutoCad2007,
        /// <summary>AutoCAD 2010 to 2012 (AC1024).</summary>
        AutoCad2010,
        /// <summary>AutoCAD 2013 to 2017 (AC1027).</summary>
        AutoCad2013,
        /// <summary>AutoCAD 2018 and later (AC1032).</summary>
        AutoCad2018,
    }

    /// <summary>
    /// Writes the model space of a <see cref="Project"/> to a DXF or DWG file with ACadSharp. Points, lines, ellipses,
    /// polylines, splines, paths, text, dimensions, hatches and blocks become the corresponding DXF entities; faces, shells and
    /// solids are written as polyface meshes (or as MESH entities when the setting "DxfImport.UseMesh" is set). Layers, line
    /// patterns, text and dimension styles are created on demand. <see cref="Project.Export"/> with the formats "dxf" and "dwg"
    /// uses this class; for direct use create an instance and call <see cref="WriteToFile(Project, string)"/> or
    /// <see cref="WriteToByteArray"/>.
    /// </summary>
    public class Export
    {
        private CadDocument doc;
        private Dictionary<CADability.Attribute.Layer, ACadSharp.Tables.Layer> createdLayers;
        private Dictionary<CADability.Attribute.LinePattern, ACadSharp.Tables.LineType> createdLinePatterns;
        private Dictionary<string, ACadSharp.Tables.TextStyle> createdTextStyles;
        private Dictionary<CADability.Attribute.DimensionStyle, ACadSharp.Tables.DimensionStyle> createdDimensionStyles;
        private HashSet<string> createdBlockNames;
        private int anonymousBlockCounter = 0;
        /// <summary>
        /// Read from the setting "DxfDwg.ExportDimension" (Export Dimension in the export settings
        /// of the control center) when the export is created: 1, "As Dimension", writes DXF
        /// DIMENSION entities. 0, "As Block", is the default and writes the picture CADability
        /// drew as an INSERT of an ordinary block, see <see cref="ExportDimension"/>.
        /// </summary>
        private readonly bool dimensionsAsDimension;
        private double triangulationPrecision = 0.1;

        /// <summary>
        /// Creates an empty drawing of the given version with counter-clockwise angles and millimeters as units. For AutoCAD 2000
        /// (AC1015) and older the objects that only later versions know are removed, so that strict readers accept the file. The
        /// setting "DxfDwg.ExportDimension" is read here; it decides whether dimensions are written as DIMENSION entities or as
        /// blocks.
        /// </summary>
        /// <param name="version">the AutoCAD version of the file; <see cref="DxfVersion.AutoCad2000"/> is the default and the most widely readable</param>
        public Export(DxfVersion version = DxfVersion.AutoCad2000) : this(ToACadVersion(version))
        {
        }

        internal Export(ACadVersion version)
        {
            doc = new CadDocument(version);
            doc.Header.AngularDirection = AngularDirection.CounterClockWise;
            doc.Header.InsUnits = UnitsType.Millimeters;
            createdLayers = new Dictionary<CADability.Attribute.Layer, ACadSharp.Tables.Layer>();
            createdLinePatterns = new Dictionary<CADability.Attribute.LinePattern, ACadSharp.Tables.LineType>();
            createdTextStyles = new Dictionary<string, ACadSharp.Tables.TextStyle>();
            createdDimensionStyles = new Dictionary<CADability.Attribute.DimensionStyle, ACadSharp.Tables.DimensionStyle>();
            createdBlockNames = new HashSet<string>();
            dimensionsAsDimension = Settings.GlobalSettings.GetIntValue("DxfDwg.ExportDimension", 0) == 1;
            if (version <= ACadVersion.AC1015)
                RemovePostR2000Objects();
        }

        private static ACadVersion ToACadVersion(DxfVersion version)
        {
            switch (version)
            {
                case DxfVersion.R13: return ACadVersion.AC1012;
                case DxfVersion.R14: return ACadVersion.AC1014;
                case DxfVersion.AutoCad2000: return ACadVersion.AC1015;
                case DxfVersion.AutoCad2004: return ACadVersion.AC1018;
                case DxfVersion.AutoCad2007: return ACadVersion.AC1021;
                case DxfVersion.AutoCad2010: return ACadVersion.AC1024;
                case DxfVersion.AutoCad2013: return ACadVersion.AC1027;
                case DxfVersion.AutoCad2018: return ACadVersion.AC1032;
                default: throw new ArgumentOutOfRangeException(nameof(version));
            }
        }

        /// <summary>
        /// ACadSharp's CadDocument always creates default objects for features that were
        /// introduced after AutoCAD 2000 (scale list, multileader/table styles, visual styles,
        /// book colors, field lists, PDF definitions), regardless of the target version.
        /// Strict readers based on the ODA libraries (DraftSight, QCAD Professional, many CAM
        /// systems) refuse AC1015 files containing these objects, while AutoCAD 2000 itself
        /// never writes them. Remove them for AC1015 and older targets. The corresponding
        /// CLASS declarations are harmless to those readers and are left untouched.
        /// </summary>
        private void RemovePostR2000Objects()
        {
            string[] postR2000Entries = new string[]
            {
                ACadSharp.Objects.CadDictionary.AcadColor,          //DBCOLOR, AutoCAD 2004
                ACadSharp.Objects.CadDictionary.AcadMaterial,       //MATERIAL, AutoCAD 2007
                ACadSharp.Objects.CadDictionary.AcadMLeaderStyle,   //MLEADERSTYLE, AutoCAD 2008
                ACadSharp.Objects.CadDictionary.AcadScaleList,      //SCALE, AutoCAD 2008
                ACadSharp.Objects.CadDictionary.AcadTableStyle,     //TABLESTYLE, AutoCAD 2005
                ACadSharp.Objects.CadDictionary.AcadVisualStyle,    //VISUALSTYLE, AutoCAD 2007
                ACadSharp.Objects.CadDictionary.AcadFieldList,      //FIELDLIST, AutoCAD 2005
                ACadSharp.Objects.CadDictionary.AcadPdfDefinitions, //PDFDEFINITION, AutoCAD 2010
            };
            foreach (string key in postR2000Entries)
                doc.RootDictionary.Remove(key);
        }

        /// <summary>
        /// Converts the model space of <paramref name="toExport"/> and returns the DXF file as bytes instead of writing it to disk,
        /// e.g. to send it over a network. The model is the only model of the project, the model named "*Model_Space", or the
        /// active model. Unlike <see cref="WriteToFile(Project, string)"/> single faces are written one by one and not combined
        /// to a shell.
        /// </summary>
        /// <param name="toExport">the project whose model space is exported</param>
        /// <returns>the content of the DXF file</returns>
        public byte[] WriteToByteArray(Project toExport)
        {
            Model modelSpace = null;
            if (toExport.GetModelCount() == 1) modelSpace = toExport.GetModel(0);
            else modelSpace = toExport.FindModel("*Model_Space");
            if (modelSpace == null) modelSpace = toExport.GetActiveModel();

            BlockRecord msBlock = doc.ModelSpace;
            for (int i = 0; i < modelSpace.Count; i++)
            {
                Entity[] entities = GeoObjectToEntity(modelSpace[i]);
                if (entities != null)
                    foreach (var e in entities)
                        msBlock.Entities.Add(e);
            }
            SetExtents(modelSpace);
            var ms = new MemoryStream();
            using (var writer = new DxfWriter(ms, doc, false))
            {
                ConfigureWriter(writer);
                writer.Write();
            }
            return ms.ToArray();
        }

        /// <summary>
        /// Writes the model space of <paramref name="toExport"/> as a DXF file. The model is the only model of the project, the
        /// model named "*Model_Space", or the active model; single faces in the model are combined to one shell before they are
        /// written. For a DWG file use <see cref="Project.Export"/> with the format "dwg".
        /// </summary>
        /// <param name="toExport">the project whose model space is exported</param>
        /// <param name="filename">path of the file to write; an existing file is overwritten</param>
        public void WriteToFile(Project toExport, string filename)
        {
            WriteToFile(toExport, filename, false);
        }
        /// <summary>
        /// Writes the model space of <paramref name="toExport"/> to <paramref name="filename"/>, as DWG when
        /// <paramref name="asDwg"/> is set, otherwise as DXF. ACadSharp writes DWG from AutoCAD 14 on, except
        /// AutoCAD 2007, see <see cref="Project.Export"/>.
        /// </summary>
        internal void WriteToFile(Project toExport, string filename, bool asDwg)
        {
            Model modelSpace = null;
            if (toExport.GetModelCount() == 1) modelSpace = toExport.GetModel(0);
            else modelSpace = toExport.FindModel("*Model_Space");
            if (modelSpace == null) modelSpace = toExport.GetActiveModel();

            GeoObjectList geoObjects = new GeoObjectList();
            List<Face> faces = new List<Face>();
            for (int i = 0; i < modelSpace.Count; i++)
            {
                if (modelSpace[i] is Face face) faces.Add(face.Clone() as Face);
                else geoObjects.Add(modelSpace[i]);
            }
            if (faces.Count > 0) geoObjects.Add(Shell.FromFaces(faces.ToArray()));

            BlockRecord msBlock = doc.ModelSpace;
            for (int i = 0; i < geoObjects.Count; i++)
            {
                Entity[] entities = GeoObjectToEntity(geoObjects[i]);
                if (entities != null)
                    foreach (var e in entities)
                        msBlock.Entities.Add(e);
            }
            SetExtents(modelSpace);
            if (asDwg)
            {
                using (var writer = new DwgWriter(filename, doc))
                {
                    writer.Write();
                }
                return;
            }
            using (var writer = new DxfWriter(filename, doc, false))
            {
                ConfigureWriter(writer);
                writer.Write();
            }
        }

        private void SetExtents(Model model)
        {
            try
            {
                BoundingBox ext = model.Extent;
                if (!ext.IsEmpty)
                {
                    doc.Header.ModelSpaceExtMin = new XYZ(ext.Xmin, ext.Ymin, ext.Zmin);
                    doc.Header.ModelSpaceExtMax = new XYZ(ext.Xmax, ext.Ymax, ext.Zmax);
                    doc.Header.ModelSpaceLimitsMin = new CSMath.XY(ext.Xmin, ext.Ymin);
                    doc.Header.ModelSpaceLimitsMax = new CSMath.XY(ext.Xmax, ext.Ymax);
                }
            }
            catch { }
        }

        /// <summary>
        /// ACadSharp only writes a small default set of header variables, which does not
        /// include the drawing extents. Without them a reader has no zoom-to-extents
        /// information and has to derive it from the geometry — and an infinite construction
        /// line (XLINE) throws that off completely, so unrelated geometry appears to have
        /// moved or shows up where nothing was visible before.
        /// </summary>
        private static void ConfigureWriter(DxfWriter writer)
        {
            string[] variables = new string[] { "$EXTMIN", "$EXTMAX", "$LIMMIN", "$LIMMAX", "$TILEMODE" };
            foreach (string variable in variables)
            {
                try { writer.Configuration.AddHeaderVariable(variable); }
                catch (ArgumentException) { } // not known to this ACadSharp version
            }
        }

        private Entity[] GeoObjectToEntity(IGeoObject geoObject)
        {
            if (!geoObject.HasValidData()) return null; // e.g. a circle with radius 0 would abort the export
            Entity entity = null;
            Entity[] entities = null;
            switch (geoObject)
            {
                case GeoObject.Point point: entity = ExportPoint(point); break;
                case GeoObject.ConstructionLine constructionLine: entity = ExportConstructionLine(constructionLine); break;
                case GeoObject.Line line: entity = ExportLine(line); break;
                case GeoObject.Ellipse elli: entity = ExportEllipse(elli); break;
                case GeoObject.Polyline polyline: entity = ExportPolyline(polyline); break;
                case GeoObject.BSpline bspline: entity = ExportBSpline(bspline); break;
                case GeoObject.Path path:
                    if (Settings.GlobalSettings.GetBoolValue("DxfExport.ExportPathsAsBlocks", false))
                        entity = ExportPath(path);
                    else
                        entities = ExportPathWithoutBlock(path);
                    break;
                case GeoObject.Text text: entity = ExportText(text); break;
                case GeoObject.Dimension dimension: entities = ExportDimension(dimension); break;
                case GeoObject.Hatch hatch: entity = ExportHatch(hatch); break;
                case GeoObject.Block block: entity = ExportBlock(block); break;
                case GeoObject.Face face: entity = ExportFace(face); break;
                case GeoObject.Shell shell: entities = ExportShell(shell); break;
                case GeoObject.Solid solid: entities = ExportShell(solid.Shells[0]); break;
            }
            if (entity != null)
            {
                SetAttributes(entity, geoObject);
                SetUserData(entity, geoObject);
                return new Entity[] { entity };
            }
            if (entities != null)
            {
                for (int i = 0; i < entities.Length; i++)
                {
                    entities[i].IsInvisible = !geoObject.IsVisible;
                    // each DIMENSION of a chain, or the INSERT of its picture, stands for the whole dimension
                    if (geoObject is GeoObject.Dimension) SetUserData(entities[i], geoObject);
                    if (IsLayerFromParent(geoObject)) entities[i].Layer = doc.Layers[ACadSharp.Tables.Layer.DefaultName];
                    else if (geoObject.Layer != null) entities[i].Layer = GetOrCreateLayer(geoObject.Layer);
                }
                return entities;
            }
            return null;
        }

        private void SetUserData(Entity entity, IGeoObject go)
        {
            if (entity is null || go is null || go.UserData is null || go.UserData.Count == 0)
                return;

            foreach (KeyValuePair<string, object> de in go.UserData)
            {
                // What the DXF import notes about a DIMENSION it read describes where the object
                // came from; written as XData it would be a list of values without their names.
                if (de.Key.StartsWith("CADability.DxfDimension", StringComparison.Ordinal)) continue;
                if (de.Value is ExtendedEntityData xData)
                {
                    AppId appId = GetOrCreateAppId(xData.ApplicationName);
                    ExtendedData extData = new ExtendedData();
                    foreach (var item in MergedCoordinates(xData.Data))
                    {
                        ExtendedDataRecord record = CreateXDataRecord(item.Key, item.Value);
                        if (record != null)
                        {
                            try { extData.Records.Add(record); }
                            catch { /* skip unserializable values */ }
                        }
                    }
                    if (extData.Records.Count > 0)
                    {
                        // Several UserData entries may carry XData of the same application, e.g. an
                        // "ACAD" entry from an ACadSharp import next to an "ACAD:ACAD" entry from an
                        // older netDxf import, or "CADABILITY" next to plain values that were already
                        // written to that application. An entity holds only one XData group per
                        // application, so the records are merged as netDxf did.
                        if (entity.ExtendedData.TryGet(appId, out ExtendedData existing))
                            existing.Records.AddRange(extData.Records);
                        else
                            entity.ExtendedData.Add(appId, extData);
                    }
                }
                else if (de.Value != null && !(de.Value is UserInterface.StringProperty))
                {
                    AppId appId = GetOrCreateAppId("CADABILITY");
                    ExtendedDataRecord record = null;
                    switch (de.Value)
                    {
                        case string strVal: record = new ExtendedDataString(strVal); break;
                        case short shrVal: record = new ExtendedDataInteger16(shrVal); break;
                        case int intVal: record = new ExtendedDataInteger32(intVal); break;
                        case double dblVal: record = new ExtendedDataReal(dblVal); break;
                        case byte[] bytVal: record = new ExtendedDataBinaryChunk(bytVal); break;
                        default: continue;
                    }
                    try
                    {
                        if (!entity.ExtendedData.ContainsKey(appId))
                            entity.ExtendedData.Add(appId, new ExtendedData());
                        if (entity.ExtendedData.TryGet(appId, out ExtendedData existing))
                            existing.Records.Add(record);
                    }
                    catch { /* skip */ }
                }
            }
        }

        /// <summary>
        /// Whether the object is on the layer of the block it belongs to (<see cref="CADability.Attribute.Layer.FromParent"/>).
        /// An object with that setting that is in no block is written on the layer it shows.
        /// </summary>
        private static bool IsLayerFromParent(IGeoObject go) => go is IGeoObjectImpl impl && impl.IsLayerFromParent && go.Owner is IGeoObject;

        private ACadSharp.Tables.Layer GetOrCreateLayer(CADability.Attribute.Layer cadLayer)
        {
            if (createdLayers.TryGetValue(cadLayer, out ACadSharp.Tables.Layer layer))
                return layer;
            foreach (ACadSharp.Tables.Layer existing in doc.Layers)
                if (string.Equals(existing.Name, cadLayer.Name, StringComparison.OrdinalIgnoreCase)) { createdLayers[cadLayer] = existing; return existing; }
            layer = new ACadSharp.Tables.Layer(cadLayer.Name);
            doc.Layers.Add(layer);
            createdLayers[cadLayer] = layer;
            return layer;
        }

        private ACadSharp.Tables.LineType GetOrCreateLineType(CADability.Attribute.LinePattern lp)
        {
            if (createdLinePatterns.TryGetValue(lp, out ACadSharp.Tables.LineType lt))
                return lt;
            foreach (ACadSharp.Tables.LineType existing in doc.LineTypes)
                if (string.Equals(existing.Name, lp.Name, StringComparison.OrdinalIgnoreCase)) { createdLinePatterns[lp] = existing; return existing; }
            lt = new ACadSharp.Tables.LineType(lp.Name);
            if (lp.Pattern != null)
                for (int i = 0; i < lp.Pattern.Length; i++)
                {
                    double len = (i & 1) == 0 ? lp.Pattern[i] : -lp.Pattern[i];
                    lt.AddSegment(new ACadSharp.Tables.LineType.Segment { Length = len });
                }
            doc.LineTypes.Add(lt);
            createdLinePatterns[lp] = lt;
            return lt;
        }

        private AppId GetOrCreateAppId(string name)
        {
            // AppId names are case-insensitive in DXF, like the AppIds table itself
            if (doc.AppIds.TryGetValue(name, out AppId existing)) return existing;
            AppId appId = new AppId(name);
            doc.AppIds.Add(appId);
            return appId;
        }

        /// <summary>
        /// The records with the point records of the netDxf era merged: netDxf split a point into the three records
        /// X, Y and Z (1010/1020/1030, and the same for 1011 to 1013) with double values, which are still found in
        /// cdb files written by older versions. The import keeps a point as one GeoPoint or GeoVector (#373).
        /// </summary>
        private static IEnumerable<KeyValuePair<XDataCode, object>> MergedCoordinates(List<KeyValuePair<XDataCode, object>> data)
        {
            for (int i = 0; i < data.Count; i++)
            {
                XDataCode code = data[i].Key;
                if (IsCoordinateX(code) && data[i].Value is double x && i + 2 < data.Count
                    && data[i + 1].Key == code + 10 && data[i + 1].Value is double y
                    && data[i + 2].Key == code + 20 && data[i + 2].Value is double z)
                {
                    object point = code == XDataCode.RealX || code == XDataCode.WorldSpacePositionX
                        ? (object)new GeoPoint(x, y, z) : new GeoVector(x, y, z);
                    yield return new KeyValuePair<XDataCode, object>(code, point);
                    i += 2;
                }
                else yield return data[i];
            }
        }

        private static bool IsCoordinateX(XDataCode code)
        {
            return code == XDataCode.RealX || code == XDataCode.WorldSpacePositionX
                || code == XDataCode.WorldSpaceDisplacementX || code == XDataCode.WorldDirectionX;
        }

        private ExtendedDataRecord CreateXDataRecord(XDataCode code, object value)
        {
            try
            {
                switch (code)
                {
                    case XDataCode.Int16:
                        short s16 = value is short sh ? sh
                            : value is int i16 ? (short)i16
                            : value is long l16 ? (short)l16
                            : (short)0;
                        return new ExtendedDataInteger16(s16);
                    case XDataCode.Int32:
                        int i32 = value is int ii ? ii
                            : value is short si ? (int)si
                            : value is long li ? (int)li
                            : 0;
                        return new ExtendedDataInteger32(i32);
                    case XDataCode.Real:
                    case XDataCode.Distance:
                    case XDataCode.ScaleFactor:
                        double d = value is double dv ? dv : Convert.ToDouble(value);
                        return new ExtendedDataReal(d);
                    case XDataCode.BinaryData:
                        return value is byte[] bytes ? new ExtendedDataBinaryChunk(bytes) : null;
                    case XDataCode.DatabaseHandle:
                        // the import gives the handle as ulong; a string is read as the hexadecimal handle DXF writes.
                        // The handle refers to an object of the document the XData came from, ACadSharp writes 0
                        // when no object of this document has it.
                        ulong hVal = value is ulong h ? h
                            : ulong.TryParse(value?.ToString() ?? "", System.Globalization.NumberStyles.HexNumber, null, out ulong hParsed) ? hParsed : 0;
                        return new ExtendedDataHandle(hVal);
                    case XDataCode.LayerName:
                        // the import gives the name of the layer (a handle of the import document in older cdb files,
                        // which refers to nothing here). ACadSharp writes the reference as the handle of the layer (1005).
                        if (value is string layerName && doc.Layers.TryGetValue(layerName, out ACadSharp.Tables.Layer layer))
                            return new ExtendedDataLayer(layer.Handle);
                        return null;
                    case XDataCode.RealX:
                        return value is GeoPoint p10 ? new ExtendedDataCoordinate(ToXYZ(p10)) : null;
                    case XDataCode.WorldSpacePositionX:
                        return value is GeoPoint p11 ? new ExtendedDataWorldCoordinate(ToXYZ(p11)) : null;
                    case XDataCode.WorldSpaceDisplacementX:
                        return value is GeoVector v12 ? new ExtendedDataDisplacement(ToXYZ(v12)) : null;
                    case XDataCode.WorldDirectionX:
                        return value is GeoVector v13 ? new ExtendedDataDirection(ToXYZ(v13)) : null;
                    case XDataCode.RealY:
                    case XDataCode.RealZ:
                    case XDataCode.WorldSpacePositionY:
                    case XDataCode.WorldSpacePositionZ:
                    case XDataCode.WorldSpaceDisplacementY:
                    case XDataCode.WorldSpaceDisplacementZ:
                    case XDataCode.WorldDirectionY:
                    case XDataCode.WorldDirectionZ:
                        return null; // only meaningful as part of a point, see MergedCoordinates
                    case XDataCode.ControlString:
                        // { = opening (isClosing=false), } = closing (isClosing=true)
                        string cs = value?.ToString() ?? "";
                        return new ExtendedDataControlString(cs == "}");
                    default:
                        return new ExtendedDataString(value?.ToString() ?? "");
                }
            }
            catch { return null; }
        }

        private Entity[] ExportShell(GeoObject.Shell shell)
        {
            if (Settings.GlobalSettings.GetBoolValue("DxfImport.SingleMeshPerFace", false))
            {
                List<Entity> res = new List<Entity>();
                for (int i = 0; i < shell.Faces.Length; i++)
                {
                    Entity mesh = ExportFace(shell.Faces[i]);
                    if (mesh != null) res.Add(mesh);
                }
                return res.ToArray();
            }
            else
            {
                List<Entity> res = new List<Entity>();
                Dictionary<int, (List<XYZ>, List<short[]>)> mesh = new Dictionary<int, (List<XYZ>, List<short[]>)>();
                for (int i = 0; i < shell.Faces.Length; i++)
                    CollectMeshByColor(mesh, shell.Faces[i]);
                foreach (var item in mesh)
                {
                    Entity pfm = BuildPolyfaceMesh(item.Value.Item1, item.Value.Item2);
                    SetColorOnEntity(pfm, item.Key);
                    res.Add(pfm);
                }
                return res.ToArray();
            }
        }

        private Entity ExportFace(GeoObject.Face face)
        {
            if (Settings.GlobalSettings.GetBoolValue("DxfImport.UseMesh", false))
            {
                if (face.Surface is PlaneSurface && face.OutlineEdges.Length == 4 &&
                    face.OutlineEdges[0].Curve3D is GeoObject.Line &&
                    face.OutlineEdges[1].Curve3D is GeoObject.Line &&
                    face.OutlineEdges[2].Curve3D is GeoObject.Line &&
                    face.OutlineEdges[3].Curve3D is GeoObject.Line)
                {
                    var mesh = new ACadSharp.Entities.Mesh();
                    for (int i = 0; i < 4; i++)
                        mesh.Vertices.Add(ToXYZ(face.OutlineEdges[i].StartVertex(face).Position));
                    mesh.Faces.Add(new int[] { 0, 1, 2, 3 });
                    SetAttributes(mesh, face);
                    return mesh;
                }
                else
                {
                    face.GetTriangulation(triangulationPrecision, out GeoPoint[] pts, out GeoPoint2D[] uvPts,
                        out int[] triIdx, out BoundingBox ext);
                    var mesh = new ACadSharp.Entities.Mesh();
                    foreach (var pt in pts) mesh.Vertices.Add(ToXYZ(pt));
                    for (int i = 0; i + 2 < triIdx.Length; i += 3)
                        mesh.Faces.Add(new int[] { triIdx[i], triIdx[i + 1], triIdx[i + 2] });
                    SetAttributes(mesh, face);
                    return mesh;
                }
            }
            else
            {
                if (face.Surface is PlaneSurface && face.OutlineEdges.Length == 4 &&
                    face.OutlineEdges[0].Curve3D is GeoObject.Line &&
                    face.OutlineEdges[1].Curve3D is GeoObject.Line &&
                    face.OutlineEdges[2].Curve3D is GeoObject.Line &&
                    face.OutlineEdges[3].Curve3D is GeoObject.Line)
                {
                    List<XYZ> verts = new List<XYZ>();
                    for (int i = 0; i < 4; i++)
                        verts.Add(ToXYZ(face.OutlineEdges[i].StartVertex(face).Position));
                    Entity pfm = BuildPolyfaceMesh(verts, new List<short[]> { new short[] { 1, 2, 3, 4 } });
                    SetAttributes(pfm, face);
                    return pfm;
                }
                else
                {
                    face.GetTriangulation(triangulationPrecision, out GeoPoint[] pts, out GeoPoint2D[] uvPts,
                        out int[] triIdx, out BoundingBox ext);
                    List<short[]> idxList = new List<short[]>();
                    for (int i = 0; i + 2 < triIdx.Length; i += 3)
                        idxList.Add(new short[] {
                            (short)(triIdx[i] + 1),
                            (short)(triIdx[i + 1] + 1),
                            (short)(triIdx[i + 2] + 1)
                        });
                    List<XYZ> verts = new List<XYZ>();
                    foreach (var pt in pts) verts.Add(ToXYZ(pt));
                    Entity pfm = BuildPolyfaceMesh(verts, idxList);
                    SetAttributes(pfm, face);
                    return pfm;
                }
            }
        }

        private static ACadSharp.Entities.PolyfaceMesh BuildPolyfaceMesh(List<XYZ> vertices, List<short[]> faceIndices)
        {
            var pfm = new ACadSharp.Entities.PolyfaceMesh();
            foreach (var v in vertices)
                pfm.Vertices.Add(new VertexFaceMesh(v));
            foreach (var idx in faceIndices)
            {
                var rec = new VertexFaceRecord
                {
                    Index1 = idx.Length > 0 ? idx[0] : (short)0,
                    Index2 = idx.Length > 1 ? idx[1] : (short)0,
                    Index3 = idx.Length > 2 ? idx[2] : (short)0,
                    Index4 = idx.Length > 3 ? idx[3] : (short)0,
                };
                pfm.Faces.Add(rec);
            }
            return pfm;
        }

        private void CollectMeshByColor(Dictionary<int, (List<XYZ>, List<short[]>)> mesh, Face face)
        {
            int argb = face.ColorDef?.Color.ToArgb() ?? Color.White.ToArgb();
            if (!mesh.TryGetValue(argb, out var mc))
                mesh[argb] = mc = (new List<XYZ>(), new List<short[]>());
            short offset = (short)(mc.Item1.Count + 1);
            face.GetTriangulation(triangulationPrecision, out GeoPoint[] pts, out GeoPoint2D[] uvPts,
                out int[] triIdx, out BoundingBox ext);
            for (int i = 0; i + 2 < triIdx.Length; i += 3)
                mc.Item2.Add(new short[] {
                    (short)(triIdx[i] + offset),
                    (short)(triIdx[i + 1] + offset),
                    (short)(triIdx[i + 2] + offset)
                });
            foreach (var pt in pts) mc.Item1.Add(ToXYZ(pt));
        }

        private Entity ExportHatch(GeoObject.Hatch hatch)
        {
            if (hatch.CompoundShape == null || hatch.CompoundShape.SimpleShapes.Length == 0)
                return null;
            if (!(hatch.HatchStyle is HatchStyleSolid)) return null;

            Plane plane = hatch.Plane;
            GeoVector normal = plane.Normal;
            // A filled area has no preferred side, and a downward normal spans a mirrored
            // OCS: its X axis is (-1,0,0). Readers that take a hatch boundary for world
            // coordinates — CreateHatch below does — then place the area mirrored about the
            // Y axis. Flipping the normal up keeps OCS and world identical for the usual
            // drawing plane and costs nothing, since the fill looks the same from either side.
            if (normal.z < 0) normal = -normal;
            // Both SOLID corners and HATCH boundary points are read in the OCS that the
            // normal spans, not in world coordinates.
            Plane ocs = Import.Plane(new XYZ(0, 0, 0), ToXYZ(normal));
            SimpleShape[] shapes = hatch.CompoundShape.SimpleShapes;

            // A single outline of three or four straight segments with no holes is what a
            // DXF SOLID can represent exactly; keep writing those back as SOLID.
            if (shapes.Length == 1 && shapes[0].Holes.Length == 0)
            {
                ICurve2D[] segs = shapes[0].Outline.Segments;
                if (segs.Length >= 3 && segs.Length <= 4 && segs.All(c => c is CADability.Curve2D.Line2D))
                {
                    GeoPoint[] pts = new GeoPoint[4];
                    for (int i = 0; i < segs.Length; i++)
                        pts[i] = plane.ToGlobal(segs[i].StartPoint);
                    // DXF SOLID requires 4 corners; duplicate last for triangles
                    if (segs.Length == 3) pts[3] = pts[2];
                    XYZ[] c4 = new XYZ[4];
                    for (int i = 0; i < 4; i++)
                    {
                        GeoPoint2D flat = ocs.Project(pts[i]);
                        c4[i] = new XYZ(flat.x, flat.y, ocs.Distance(pts[i]));
                    }
                    return new ACadSharp.Entities.Solid
                    {
                        FirstCorner = c4[0],
                        SecondCorner = c4[1],
                        // A SOLID is drawn c1->c2->c4->c3, so the third and fourth corners
                        // are swapped against the outline order. Writing them in plain
                        // order makes the area come back as a self-intersecting bowtie.
                        ThirdCorner = c4[3],
                        FourthCorner = c4[2],
                        Normal = ToXYZ(normal)
                    };
                }
            }

            // Anything else — holes, several outlines, curved or many-segment boundaries —
            // does not fit into a SOLID. Reducing it to its outer rectangle loses the
            // cut-outs (a logo's lettering, for instance), so write a real HATCH.
            var res = new ACadSharp.Entities.Hatch
            {
                IsSolid = true,
                Pattern = ACadSharp.Entities.HatchPattern.Solid,
                Normal = ToXYZ(normal),
                Elevation = ocs.Distance(plane.Location),
            };
            foreach (SimpleShape ss in shapes)
            {
                AddHatchPath(res, ss.Outline, plane, ocs, BoundaryPathFlags.External);
                foreach (Border hole in ss.Holes)
                    AddHatchPath(res, hole, plane, ocs, BoundaryPathFlags.Outermost);
            }
            return res.Paths.Count > 0 ? res : null;
        }

        /// <summary>
        /// Appends one closed boundary of a hatch as a path of line edges, converted from the
        /// hatch plane into the OCS that the written normal spans.
        /// </summary>
        private static void AddHatchPath(ACadSharp.Entities.Hatch target, Border border,
            Plane plane, Plane ocs, BoundaryPathFlags flags)
        {
            if (border == null || border.Segments == null || border.Segments.Length == 0) return;
            var path = new ACadSharp.Entities.Hatch.BoundaryPath { Flags = flags };
            foreach (ICurve2D seg in border.Segments)
            {
                // Straight segments map one to one; anything curved is approximated, which
                // is invisible in a solid fill.
                int steps = seg is CADability.Curve2D.Line2D ? 1 : 16;
                GeoPoint2D from = ocs.Project(plane.ToGlobal(seg.StartPoint));
                for (int i = 1; i <= steps; i++)
                {
                    GeoPoint2D raw = i == steps ? seg.EndPoint : seg.PointAt((double)i / steps);
                    GeoPoint2D to = ocs.Project(plane.ToGlobal(raw));
                    path.Edges.Add(new ACadSharp.Entities.Hatch.BoundaryPath.Line
                    {
                        Start = new XY(from.x, from.y),
                        End = new XY(to.x, to.y)
                    });
                    from = to;
                }
            }
            if (path.Edges.Count > 0) target.Paths.Add(path);
        }

        private Entity ExportText(GeoObject.Text text)
        {
            // Keep the line breaks: a multi-line text is exported as MTEXT further down.
            // Collapsing them into spaces (or leaving a raw '\n' in a TEXT value, which the
            // DXF writer escapes to "^J") turns multi-line texts into unreadable single lines.
            var textString = text.TextString.Replace("\r\n", "\n").Replace("\r", "\n");

            // TextSize is the em height of the font, while the DXF height (group 40) is the
            // height of the capital letters, which AutoCAD and other viewers scale the font to.
            // Writing TextSize unchanged makes the text 1.4 (Arial) to 1.6 (Consolas) times too
            // large in every other program (issue #506). The import divides by the same factor.
            double height = text.TextSize * text.CapHeightFactor;

            string fontName = text.Font ?? "Standard";
            if (!createdTextStyles.TryGetValue(fontName, out ACadSharp.Tables.TextStyle textStyle))
            {
                foreach (ACadSharp.Tables.TextStyle existing in doc.TextStyles)
                    if (string.Equals(existing.Name, fontName, StringComparison.OrdinalIgnoreCase)) { textStyle = existing; break; }
                if (textStyle == null)
                {
                    // a stroke font names the SHX font it stands for (txt, romans, ...), which every DXF program has
                    string shx = text.IsStrokeFont ? StrokeFonts.ShxFileName(fontName) : null;
                    textStyle = new ACadSharp.Tables.TextStyle(fontName) { Filename = shx != null ? shx + ".shx" : fontName + ".ttf" };
                    doc.TextStyles.Add(textStyle);
                }
                createdTextStyles[fontName] = textStyle;
            }

            // Map CADability alignment to DXF group 72/73
            TextHorizontalAlignment hAlign = TextHorizontalAlignment.Left;
            TextVerticalAlignmentType vAlign = TextVerticalAlignmentType.Baseline;
            switch (text.LineAlignment)
            {
                case GeoObject.Text.LineAlignMode.Center: hAlign = TextHorizontalAlignment.Center; break;
                case GeoObject.Text.LineAlignMode.Right:  hAlign = TextHorizontalAlignment.Right; break;
            }
            switch (text.Alignment)
            {
                case GeoObject.Text.AlignMode.Bottom:   vAlign = TextVerticalAlignmentType.Bottom; break;
                case GeoObject.Text.AlignMode.Center:   vAlign = TextVerticalAlignmentType.Middle; break;
                case GeoObject.Text.AlignMode.Top:      vAlign = TextVerticalAlignmentType.Top; break;
            }

            GeoVector lineDir = text.LineDirection.Normalized;
            GeoVector glyphDir = text.GlyphDirection.Normalized;
            GeoVector normal = lineDir ^ glyphDir;
            // DXF anchors a text aligned at the top or in the middle at its capital letters, see Text.DxfAnchorOffset;
            // the import adds the same offset again.
            GeoPoint location = text.Location - text.DxfAnchorOffset(text.Alignment) * text.TextSize * glyphDir;

            // Compute rotation in OCS using the Arbitrary Axis Algorithm.
            // ACadSharp stores angles in radians and converts them to degrees when writing
            // (DxfReferenceType.IsAngle), so hand it radians — not degrees.
            Plane ocsPlane = Import.Plane(ToXYZ(location), ToXYZ(normal));
            GeoVector2D dir2D = ocsPlane.Project(lineDir);
            double rotation = Math.Atan2(dir2D.y, dir2D.x);

            // A DXF TEXT is single-line by definition. Anything with explicit line breaks or
            // an automatic wrapping width has to go out as MTEXT, otherwise the line structure
            // is lost and the remaining lines end up merged into the first one. So does a text
            // with symbols of geometric tolerancing, which only an MTEXT can switch to the font
            // gdt for, see ToMTextValue.
            if (textString.IndexOf('\n') >= 0 || text.ColumnWidth > 0 || HasGdtSymbol(textString))
                return BuildMText(text, textString, height, textStyle, hAlign, vAlign, normal, lineDir, location);
            textString = textString.Replace(DiameterSign, "%%c");

            // Group 10 (InsertPoint) always holds the text anchor so viewers that ignore
            // group 11 still render text at the correct position.
            // Group 11 (AlignmentPoint) is set to the same anchor, for every alignment:
            // ACadSharp writes group 11 in any case, see below.
            // Both points are read in the OCS that the normal spans, not in world coordinates.
            XYZ anchor = WcsToOcs(location, normal);
            var res = new ACadSharp.Entities.TextEntity
            {
                Value = textString,
                Height = height,
                Style = textStyle,
                HorizontalAlignment = hAlign,
                VerticalAlignment = vAlign,
                InsertPoint = anchor,
                Normal = ToXYZ(normal),
                Rotation = rotation,
            };
            // Group 41: CADability stretches or compresses a text by the length of its line
            // direction relative to its glyph direction.
            double widthFactor = text.LineDirection.Length / text.GlyphDirection.Length;
            if (widthFactor > 0.0 && Math.Abs(widthFactor - 1.0) > 1e-9) res.WidthFactor = widthFactor;
            // With a non-default alignment (groups 72/73) group 11 is the authoritative point.
            // With left/baseline alignment a reader has to ignore it, but ACadSharp writes it
            // all the same, and a reader that takes its mere presence as authoritative would
            // put the text at its (0,0,0) default. So it always repeats the anchor.
            res.AlignmentPoint = anchor;
            return res;
        }

        /// <summary>
        /// Builds an MTEXT for a text that a DXF TEXT cannot represent: one with explicit line
        /// breaks or an automatic wrapping width.
        /// </summary>
        private ACadSharp.Entities.MText BuildMText(GeoObject.Text text, string textString, double height,
            ACadSharp.Tables.TextStyle textStyle, TextHorizontalAlignment hAlign,
            TextVerticalAlignmentType vAlign, GeoVector normal, GeoVector lineDir, GeoPoint location)
        {
            // MTEXT anchors the whole text block at one of nine attachment points, which is
            // exactly what CADability's Alignment/LineAlignment pair describes.
            int column;
            switch (hAlign)
            {
                case TextHorizontalAlignment.Center: column = 1; break;
                case TextHorizontalAlignment.Right: column = 2; break;
                default: column = 0; break;
            }
            int row;
            switch (vAlign)
            {
                case TextVerticalAlignmentType.Top: row = 0; break;
                case TextVerticalAlignmentType.Middle: row = 1; break;
                default: row = 2; break; // Bottom and Baseline
            }
            // MTEXT has no width factor of its own; a width code at the start stretches the whole text, and the
            // import reads it from there.
            string value = ToMTextValue(textString);
            double widthFactor = text.LineDirection.Length / text.GlyphDirection.Length;
            if (widthFactor > 0.0 && Math.Abs(widthFactor - 1.0) > 1e-9)
                value = "\\W" + widthFactor.ToString("0.##########", System.Globalization.CultureInfo.InvariantCulture) + ";" + value;
            var res = new ACadSharp.Entities.MText
            {
                Value = value,
                Height = height,
                Style = textStyle,
                InsertPoint = ToXYZ(location),
                Normal = ToXYZ(normal),
                AttachmentPoint = (AttachmentPointType)(row * 3 + column + 1),
            };
            // For MTEXT group 11 is the X-axis direction vector, not a point, and it is what
            // carries the rotation (group 50 is not written for MTEXT). Unlike the TEXT
            // rotation it is a world vector; building it from the OCS angle mirrors the text
            // direction of every MTEXT whose normal is not (0,0,1). The insertion point of an
            // MTEXT is a world point as well, so it needs no OCS conversion.
            res.AlignmentPoint = ToXYZ(lineDir.Normalized);
            if (text.ColumnWidth > 0) res.RectangleWidth = text.ColumnWidth;
            if (text.LineSpacing > 0)
            {
                // AutoCAD spaces MTEXT baselines 5/3 * factor of the DXF height apart, and the
                // import converts that into a factor of TextSize; invert that here and keep it
                // inside the DXF range.
                double factor = text.LineSpacing * 3.0 / 5.0 / text.CapHeightFactor;
                res.LineSpacing = Math.Max(0.25, Math.Min(4.0, factor));
                // Group 73 must name a real spacing style, otherwise the factor in group 44
                // is ignored; the default (None/0) is not one the DXF reference allows here.
                res.LineSpacingStyle = LineSpacingStyleType.AtLeast;
            }
            return res;
        }

        // The diameter sign, which AutoCAD writes as the control code %%c and draws in every font
        private const string DiameterSign = "\u2300";

        /// <summary>
        /// True if <paramref name="value"/> has a symbol of geometric tolerancing other than the diameter sign: the
        /// fonts of other programs mostly lack these characters, the SHX font gdt has them, see
        /// <see cref="StrokeFonts.TryGetGdtLetter"/>.
        /// </summary>
        private static bool HasGdtSymbol(string value)
        {
            foreach (char c in value)
            {
                if (c != DiameterSign[0] && StrokeFonts.TryGetGdtLetter(c, out _)) return true;
            }
            return false;
        }

        /// <summary>
        /// Escapes a plain string for use as an MTEXT value: the MTEXT format characters have
        /// to be escaped and line breaks become the paragraph code "\P". The diameter sign becomes
        /// the control code %%c, and the other symbols of geometric tolerancing the letters for
        /// which the SHX font gdt shows them, in a group with that font: "{\Fgdt;x}" for the depth
        /// (↧). The import turns them back into the symbols.
        /// </summary>
        private static string ToMTextValue(string value)
        {
            var sb = new System.Text.StringBuilder(value.Length + 8);
            for (int i = 0; i < value.Length; ++i)
            {
                char c = value[i];
                if (c != DiameterSign[0] && StrokeFonts.TryGetGdtLetter(c, out char letter))
                {
                    // one group for symbols that follow each other
                    sb.Append("{\\Fgdt;").Append(letter);
                    while (i + 1 < value.Length && value[i + 1] != DiameterSign[0] && StrokeFonts.TryGetGdtLetter(value[i + 1], out letter))
                    {
                        sb.Append(letter);
                        ++i;
                    }
                    sb.Append('}');
                    continue;
                }
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '{': sb.Append("\\{"); break;
                    case '}': sb.Append("\\}"); break;
                    case '\n': sb.Append("\\P"); break;
                    case '\r': break;
                    case '\u2300': sb.Append("%%c"); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// Writes a CADability dimension. By default (setting "DxfDwg.ExportDimension" is
        /// "As Block") the picture CADability drew becomes an ordinary, named block placed by an
        /// INSERT: every reader shows exactly what the user saw, and reading the file back gives
        /// the same geometry, but the dimension is no longer a dimension.
        /// With "As Dimension" it becomes a real DXF DIMENSION: the definition points and the
        /// dimension style go into the entity, and the picture CADability drew goes into the
        /// anonymous block that every DIMENSION carries. A reader that shows the block sees what
        /// the user saw, one that regenerates still has a dimension it can measure.
        /// Dimensions over more than two points become a chain of DXF dimensions, one per
        /// measured section, because DXF has no multi point dimension. Labels and coordinate
        /// dimensions have no DXF counterpart and keep their drawing as a block in either case.
        /// </summary>
        private Entity[] ExportDimension(GeoObject.Dimension dim)
        {
            if (dim.DimensionStyle == null)
            {   // CADability cannot draw it either
                System.Diagnostics.Trace.WriteLine("dxf: dimension without a dimension style not exported");
                return null;
            }
            List<Entity> result = new List<Entity>();
            if (dimensionsAsDimension)
            {
                try
                {
                    if (dim.DimType == GeoObject.Dimension.EDimType.DimPoints && dim.PointCount > 2)
                    {
                        // Drawing the dimension establishes its plane, which GetDimText in
                        // MakeSectionDimension measures in.
                        dim.GetList();
                        for (int i = 0; i < dim.PointCount - 1; i++)
                        {
                            Entity e = ExportSingleDimension(MakeSectionDimension(dim, i));
                            if (e != null) result.Add(e);
                        }
                    }
                    else
                    {
                        Entity e = ExportSingleDimension(dim);
                        if (e != null) result.Add(e);
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.WriteLine("dxf: dimension not written as DIMENSION ("
                        + ex.Message + "), falling back to a block");
                    // the blocks of the sections already written would stay in the file unreferenced
                    foreach (Entity e in result)
                    {
                        if (e is ACadSharp.Entities.Dimension written && written.Block != null)
                            doc.BlockRecords.Remove(written.Block.Name);
                    }
                    result.Clear();
                }
            }
            if (result.Count == 0)
            {
                // "As Block", or a dimension that has no DXF DIMENSION or could not be written as
                // one. GetList does not throw, but the conversion of what it drew may.
                try
                {
                    BlockRecord blockRec = MakeDimensionBlock(dim.GetList(), false);
                    if (blockRec == null) return null;
                    return new Entity[] { new ACadSharp.Entities.Insert(blockRec) };
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.WriteLine("dxf: dimension not exported: " + ex.Message);
                    return null;
                }
            }
            return result.ToArray();
        }

        /// <summary>
        /// One CADability dimension, holding exactly one measurement, as one DXF DIMENSION.
        /// Returns null for the types DXF has no entity for.
        /// </summary>
        private Entity ExportSingleDimension(GeoObject.Dimension dim)
        {
            // GetList draws the dimension and, on the way, establishes its plane, which the
            // definition points below and GetDimText rely on. An empty result is no reason to
            // give up: the definition points still describe the dimension, and a reader
            // regenerates the picture from them.
            GeoObjectList drawn = dim.GetList();

            ACadSharp.Entities.Dimension entity;
            GeoVector normal = dim.Normal;
            if (normal.IsNullVector()) normal = GeoVector.ZAxis;
            normal.Norm();
            OcsAxes(normal, out GeoVector ocsX, out GeoVector ocsY);
            switch (dim.DimType)
            {
                case GeoObject.Dimension.EDimType.DimPoints:
                    {
                        if (dim.PointCount < 2) return null;
                        GeoVector dir = dim.DimLineDirection;
                        if (dir.IsNullVector()) return null;
                        GeoPoint second = dim.GetPoint(1);
                        // The definition point is where the dimension line meets the second
                        // extension line, that is the second measured point projected onto the
                        // dimension line, which runs through DimLineRef along DimLineDirection.
                        GeoPoint onDimLine = dim.DimLineRef + ProjectOnto(second - dim.DimLineRef, dir);
                        var linear = new ACadSharp.Entities.DimensionLinear();
                        linear.FirstPoint = ToXYZ(dim.GetPoint(0));
                        linear.SecondPoint = ToXYZ(second);
                        linear.DefinitionPoint = ToXYZ(onDimLine);
                        linear.Rotation = Math.Atan2(dir * ocsY, dir * ocsX);
                        entity = linear;
                    }
                    break;
                case GeoObject.Dimension.EDimType.DimAngle:
                    {
                        if (dim.PointCount < 3) return null;
                        GeoPoint center = dim.GetPoint(0);
                        // A dimension whose style writes the angle as the length of the arc is
                        // an arc length dimension. DXF has ARC_DIMENSION for it from AutoCAD
                        // 2010 on; older targets get the angular dimension, whose text carries
                        // the length anyway, because the text is written out below.
                        if (dim.DimensionStyle.AngleText == CADability.Attribute.DimensionStyle.EAngleText.ArcLength
                            && doc.Header.Version >= ACadVersion.AC1024)
                        {
                            GeoVector leg1 = dim.GetPoint(1) - center;
                            GeoVector leg2 = dim.GetPoint(2) - center;
                            var arc = new ACadSharp.Entities.DimensionArc();
                            arc.Center = ToXYZ(center);
                            arc.FirstPoint = ToXYZ(dim.GetPoint(1));
                            arc.SecondPoint = ToXYZ(dim.GetPoint(2));
                            arc.DefinitionPoint = ToXYZ(dim.DimLineRef);
                            arc.StartAngle = Math.Atan2(leg1 * ocsY, leg1 * ocsX);
                            arc.EndAngle = Math.Atan2(leg2 * ocsY, leg2 * ocsX);
                            entity = arc;
                        }
                        else
                        {
                            var angular = new ACadSharp.Entities.DimensionAngular3Pt();
                            angular.AngleVertex = ToXYZ(center);
                            angular.FirstPoint = ToXYZ(dim.GetPoint(1));
                            angular.SecondPoint = ToXYZ(dim.GetPoint(2));
                            angular.DefinitionPoint = ToXYZ(dim.DimLineRef); // the dimension arc runs through it
                            entity = angular;
                        }
                    }
                    break;
                case GeoObject.Dimension.EDimType.DimRadius:
                case GeoObject.Dimension.EDimType.DimDiameter:
                    {
                        if (dim.PointCount < 1 || dim.Radius <= 0.0) return null;
                        GeoPoint center = dim.GetPoint(0);
                        GeoVector dir = dim.DimLineRef - center;
                        if (dir.IsNullVector()) dir = ocsX;
                        dir.Norm();
                        GeoPoint onCircle = center + dim.Radius * dir; // on the side of the text
                        double leader = Math.Max(0.0, (dim.DimLineRef - center).Length - dim.Radius);
                        if (dim.DimType == GeoObject.Dimension.EDimType.DimRadius)
                        {
                            // a radial dimension has its center in group 10 and the point on the
                            // circle in group 15
                            var radial = new ACadSharp.Entities.DimensionRadius();
                            radial.DefinitionPoint = ToXYZ(center);
                            radial.AngleVertex = ToXYZ(onCircle);
                            radial.LeaderLength = leader;
                            entity = radial;
                        }
                        else
                        {
                            // a diameter dimension has the point on the circle where the leader
                            // starts (the chord point) in group 15 and the opposite one in group 10
                            var diametric = new ACadSharp.Entities.DimensionDiameter();
                            diametric.AngleVertex = ToXYZ(onCircle);
                            diametric.DefinitionPoint = ToXYZ(center - dim.Radius * dir);
                            diametric.LeaderLength = leader;
                            entity = diametric;
                        }
                    }
                    break;
                default:
                    // DimCoord and DimLocation have no DXF entity that carries their meaning
                    return null;
            }

            entity.Normal = ToXYZ(normal);
            entity.Style = GetOrCreateDimensionStyle(dim.DimensionStyle);
            // The text CADability shows wins over what the reader would compute from its own
            // dimension style: the number on the drawing must not change on the way. Prefix
            // and postfix are part of it.
            string prefix = dim.GetPrefix(0) ?? "";
            // The import puts the arc symbol of an arc length dimension into the prefix. An
            // ARC_DIMENSION draws it itself (DIMARCSYM), and a file before AutoCAD 2007 is written
            // in a code page that does not have it, where it would arrive as '?'.
            if ((entity is ACadSharp.Entities.DimensionArc || doc.Header.Version < ACadVersion.AC1021)
                && prefix.StartsWith(DXF.Import.ArcLengthSymbol, StringComparison.Ordinal))
                prefix = prefix.Substring(DXF.Import.ArcLengthSymbol.Length);
            string text = prefix + dim.GetDimText(0) + dim.GetPostfix(0);
            // the text of a DIMENSION is formatted like an MTEXT
            if (!string.IsNullOrEmpty(text)) entity.Text = ToMTextValue(text);
            try
            {
                // group 11 is a point in the OCS
                entity.TextMiddlePoint = WcsToOcs(dim.FindTextPosition(0), normal);
            }
            catch (Exception) { /* leave it to the reader */ }
            entity.Block = MakeDimensionBlock(drawn, true); // null when there was nothing to draw
            return entity;
        }

        /// <summary>
        /// The i-th section of a dimension over more than two points, as a dimension of its own,
        /// so CADability's own renderer draws the block for it.
        /// </summary>
        private static GeoObject.Dimension MakeSectionDimension(GeoObject.Dimension dim, int index)
        {
            GeoObject.Dimension section = GeoObject.Dimension.Construct();
            section.DimType = dim.DimType;
            section.DimensionStyle = dim.DimensionStyle;
            section.Normal = dim.Normal;
            section.DimLineRef = dim.DimLineRef;
            section.DimLineDirection = dim.DimLineDirection;
            section.AddPoint(dim.GetPoint(index));
            section.AddPoint(dim.GetPoint(index + 1));
            section.SetDimText(0, dim.GetDimText(index));
            section.SetPrefix(0, dim.GetPrefix(index));
            section.SetPostfix(0, dim.GetPostfix(index));
            return section;
        }

        /// <summary>
        /// Puts what CADability drew into a block. For a DIMENSION (<paramref name="anonymous"/>)
        /// it is the anonymous block that carries its picture; ACadSharp renames it to the *D
        /// name AutoCAD uses once the DIMENSION is added to the document. Otherwise it is an
        /// ordinary block for an INSERT.
        /// </summary>
        private BlockRecord MakeDimensionBlock(GeoObjectList drawn, bool anonymous)
        {
            if (drawn == null || drawn.Count == 0) return null;
            List<Entity> entities = new List<Entity>();
            for (int i = 0; i < drawn.Count; i++)
            {
                Entity[] ents = GeoObjectToEntity(drawn[i]);
                if (ents != null) entities.AddRange(ents);
            }
            if (entities.Count == 0) return null;
            string name = GetNextAnonymousBlockName();
            createdBlockNames.Add(name);
            BlockRecord blockRec = new BlockRecord(name) { IsAnonymous = anonymous };
            foreach (Entity e in entities) blockRec.Entities.Add(e);
            doc.BlockRecords.Add(blockRec);
            return blockRec;
        }

        /// <summary>
        /// Translates the part of a CADability dimension style that DXF has a variable for.
        /// What is left out (the DIN specific text flags, tolerance texts, alternate units)
        /// does not change the picture, because that comes from the block.
        /// </summary>
        private ACadSharp.Tables.DimensionStyle GetOrCreateDimensionStyle(CADability.Attribute.DimensionStyle style)
        {
            if (createdDimensionStyles.TryGetValue(style, out ACadSharp.Tables.DimensionStyle found))
                return found;
            string name = IsValidBlockName(style.Name) ? style.Name : "CADability";
            // Two CADability styles may carry the same name; each needs a DIMSTYLE of its own.
            string candidate = name;
            for (int i = 1; ; i++)
            {
                found = null;
                foreach (ACadSharp.Tables.DimensionStyle existing in doc.DimensionStyles)
                    if (string.Equals(existing.Name, candidate, StringComparison.OrdinalIgnoreCase)) { found = existing; break; }
                if (found == null || !createdDimensionStyles.ContainsValue(found)) break;
                candidate = name + "_" + i.ToString();
            }
            if (found == null)
            {
                found = new ACadSharp.Tables.DimensionStyle(candidate);
                doc.DimensionStyles.Add(found);
            }
            // DIMTXT is the height of the capital letters like the height of a TEXT, while
            // CADability draws the dimension text with TextSize as the em height (issue #506).
            if (style.TextSize > 0.0)
                found.TextHeight = style.TextSize * GeoObject.Text.GetCapHeightFactor(style.TextFont, false, false);
            found.ArrowSize = Math.Max(0.0, style.SymbolSize);
            found.ExtensionLineOffset = style.ExtLineOffset;
            found.ExtensionLineExtension = style.ExtLineExtension;
            found.DimensionLineExtension = style.DimLineExtension;
            found.DimensionLineGap = style.DimensionLineGap;
            found.DimensionLineIncrement = style.LineIncrement;
            found.CenterMarkSize = style.CenterMarkSize;
            found.LinearScaleFactor = style.Scale != 0.0 ? style.Scale : 1.0;
            // Round > 1 is CADability's fractional denominator, which DIMRND cannot express
            if (style.Round > 0.0 && style.Round <= 1.0)
            {
                found.Rounding = style.Round;
                found.DecimalPlaces = (short)Math.Min(8, Math.Max(0, (int)Math.Round(-Math.Log10(style.Round))));
            }
            found.SuppressFirstExtensionLine = style.DimNoExtLine1 || style.DimNoExtLine;
            found.SuppressSecondExtensionLine = style.DimNoExtLine2 || style.DimNoExtLine;
            found.SuppressFirstDimensionLine = style.DimNoDimLine;
            found.SuppressSecondDimensionLine = style.DimNoDimLine;
            found.TextInsideHorizontal = style.DimTxtInsideHor;
            found.TextOutsideHorizontal = style.DimTxtOutsideHor;
            found.TextOutsideExtensions = style.DimTxtOutside;
            if (style.DimLineColor != null) found.DimensionLineColor = ToAcadColor(style.DimLineColor.Color);
            if (style.ExtLineColor != null) found.ExtensionLineColor = ToAcadColor(style.ExtLineColor.Color);
            if (style.FontColor != null) found.TextColor = ToAcadColor(style.FontColor.Color);
            createdDimensionStyles[style] = found;
            return found;
        }

        /// <summary>The part of <paramref name="v"/> that runs along <paramref name="dir"/>.</summary>
        private static GeoVector ProjectOnto(GeoVector v, GeoVector dir)
        {
            GeoVector d = dir;
            d.Norm();
            return (v * d) * d;
        }

        private ACadSharp.Entities.Insert ExportBlock(GeoObject.Block blk)
        {
            List<Entity> entities = new List<Entity>();
            for (int i = 0; i < blk.Children.Count; i++)
            {
                Entity[] ents = GeoObjectToEntity(blk.Child(i));
                if (ents != null) entities.AddRange(ents);
            }
            string name = blk.Name;
            if (name == null || createdBlockNames.Contains(name) || !IsValidBlockName(name) || doc.BlockRecords.Contains(name))
                name = GetNextAnonymousBlockName();
            createdBlockNames.Add(name);
            var blockRec = new BlockRecord(name);
            foreach (var e in entities) blockRec.Entities.Add(e);
            doc.BlockRecords.Add(blockRec);
            return new ACadSharp.Entities.Insert(blockRec);
        }

        private ACadSharp.Entities.Insert ExportPath(GeoObject.Path path)
        {
            List<Entity> entities = new List<Entity>();
            for (int i = 0; i < path.Curves.Length; i++)
            {
                Entity[] ents = GeoObjectToEntity(path.Curves[i]);
                if (ents != null) entities.AddRange(ents);
            }
            string name = GetNextAnonymousBlockName();
            var blockRec = new BlockRecord(name);
            foreach (var e in entities) blockRec.Entities.Add(e);
            doc.BlockRecords.Add(blockRec);
            return new ACadSharp.Entities.Insert(blockRec);
        }

        private Entity[] ExportPathWithoutBlock(GeoObject.Path path)
        {
            List<Entity> entities = new List<Entity>();
            for (int i = 0; i < path.Curves.Length; i++)
            {
                Entity[] ents = GeoObjectToEntity(path.Curves[i]);
                if (ents != null) entities.AddRange(ents);
            }
            return entities.ToArray();
        }

        private ACadSharp.Entities.Spline ExportBSpline(BSpline bspline)
        {
            List<XYZ> poles = new List<XYZ>(bspline.Poles.Length);
            for (int i = 0; i < bspline.Poles.Length; i++)
                poles.Add(ToXYZ(bspline.Poles[i]));

            List<double> knots = new List<double>();
            for (int i = 0; i < bspline.Knots.Length; i++)
                for (int j = 0; j < bspline.Multiplicities[i]; j++)
                    knots.Add(bspline.Knots[i]);

            var spline = new ACadSharp.Entities.Spline();
            spline.Degree = bspline.Degree;
            // The flags are what follows from the curve: closed when it ends where it starts (ICurve.IsClosed, which also
            // holds for a clamped spline, issue 409), planar (with the normal of its plane) or even linear, rational with
            // weights. What the writing program merely declared, e.g. periodic for a spline with clamped knots, is not part
            // of the curve and cannot be written back (issue 173).
            ICurve curve = bspline;
            spline.IsClosed = curve.IsClosed;
            if (bspline.HasWeights) spline.Flags |= SplineFlags.Rational;
            switch (curve.GetPlanarState())
            {
                case PlanarState.Planar:
                    spline.Flags |= SplineFlags.Planar;
                    GeoVector normal = curve.GetPlane().Normal;
                    // the sign is arbitrary, prefer the one pointing to positive z (then y, then x)
                    if (normal.z < 0 || (normal.z == 0 && (normal.y < 0 || (normal.y == 0 && normal.x < 0)))) normal = -normal;
                    spline.Normal = ToXYZ(normal);
                    break;
                case PlanarState.UnderDetermined: // all poles on a line
                    spline.Flags |= SplineFlags.Planar | SplineFlags.Linear;
                    break;
            }
            foreach (var pt in poles) spline.ControlPoints.Add(pt);
            foreach (var k in knots) spline.Knots.Add(k);
            if (bspline.HasWeights)
                foreach (var w in bspline.Weights) spline.Weights.Add(w);
            return spline;
        }

        private ACadSharp.Entities.Polyline3D ExportPolyline(GeoObject.Polyline polyline)
        {
            var poly = new ACadSharp.Entities.Polyline3D();
            for (int i = 0; i < polyline.Vertices.Length; i++)
                poly.Vertices.Add(new Vertex3D(ToXYZ(polyline.Vertices[i])));
            if (polyline.IsClosed)
                poly.Vertices.Add(new Vertex3D(ToXYZ(polyline.Vertices[0])));
            return poly;
        }

        private ACadSharp.Entities.Point ExportPoint(GeoObject.Point point)
        {
            return new ACadSharp.Entities.Point(ToXYZ(point.Location));
        }

        private ACadSharp.Entities.Line ExportLine(GeoObject.Line line)
        {
            return new ACadSharp.Entities.Line
            {
                StartPoint = ToXYZ(line.StartPoint),
                EndPoint = ToXYZ(line.EndPoint)
            };
        }

        private Entity ExportConstructionLine(GeoObject.ConstructionLine constructionLine)
        {
            if (constructionLine.IsRay)
            {
                return new ACadSharp.Entities.Ray
                {
                    StartPoint = ToXYZ(constructionLine.BasePoint),
                    Direction = ToXYZ(constructionLine.Direction)
                };
            }
            return new ACadSharp.Entities.XLine
            {
                FirstPoint = ToXYZ(constructionLine.BasePoint),
                Direction = ToXYZ(constructionLine.Direction)
            };
        }

        // ARC and CIRCLE centers and TEXT points are stored in OCS, unlike ELLIPSE centers and
        // the MTEXT insertion point (WCS).
        private static XYZ WcsToOcs(GeoPoint point, GeoVector normal)
        {
            GeoVector n = normal.Normalized;
            OcsAxes(n, out GeoVector x, out GeoVector y);
            return new XYZ(point.x * x.x + point.y * x.y + point.z * x.z,
                point.x * y.x + point.y * y.y + point.z * y.z,
                point.x * n.x + point.y * n.y + point.z * n.z);
        }

        /// <summary>
        /// The X and Y axes of the OCS that a (normalized) normal spans, by AutoCAD's arbitrary
        /// axis algorithm.
        /// </summary>
        private static void OcsAxes(GeoVector n, out GeoVector x, out GeoVector y)
        {
            x = (Math.Abs(n.x) < 1.0 / 64 && Math.Abs(n.y) < 1.0 / 64)
                ? GeoVector.YAxis ^ n
                : GeoVector.ZAxis ^ n;
            x.Norm();
            y = n ^ x;
        }
        private Entity ExportEllipse(GeoObject.Ellipse elli)
        {
            if (elli.IsCircle)
            {
                if (elli.IsArc)
                {
                    // Always keep the arc's own normal (never flip for CW arcs).
                    // CW arcs are represented as CCW by swapping start/end endpoints,
                    // so an arc drawn in the XY plane keeps Normal=(0,0,1) and works in
                    // viewers that don't implement the OCS transformation.
                    GeoVector normal = elli.Plane.Normal;
                    Plane dxfPlane = Import.Plane(ToXYZ(elli.Center), ToXYZ(normal));
                    GeoObject.Ellipse aligned = GeoObject.Ellipse.Construct();
                    if (elli.CounterClockwise)
                    {
                        aligned.SetArcPlaneCenterStartEndPoint(dxfPlane, dxfPlane.Project(elli.Center),
                            dxfPlane.Project(elli.StartPoint), dxfPlane.Project(elli.EndPoint), dxfPlane, true);
                    }
                    else
                    {
                        // Swap start/end to get the equivalent CCW arc covering the same geometric portion
                        aligned.SetArcPlaneCenterStartEndPoint(dxfPlane, dxfPlane.Project(elli.Center),
                            dxfPlane.Project(elli.EndPoint), dxfPlane.Project(elli.StartPoint), dxfPlane, true);
                    }
                    if (Math.Abs(elli.SweepParameter) > Math.PI && Precision.IsEqual(elli.StartPoint, elli.EndPoint))
                    {
                        return new ACadSharp.Entities.Circle
                        {
                            Center = WcsToOcs(aligned.Center, normal),
                            Radius = aligned.Radius,
                            Normal = ToXYZ(normal)
                        };
                    }
                    else
                    {
                        return new ACadSharp.Entities.Arc
                        {
                            Center = WcsToOcs(aligned.Center, normal),
                            Radius = aligned.Radius,
                            StartAngle = aligned.StartParameter,
                            EndAngle = aligned.StartParameter + aligned.SweepParameter,
                            Normal = ToXYZ(normal)
                        };
                    }
                }
                else
                {
                    return new ACadSharp.Entities.Circle
                    {
                        Center = WcsToOcs(elli.Center, elli.Plane.Normal),
                        Radius = elli.Radius,
                        Normal = ToXYZ(elli.Plane.Normal)
                    };
                }
            }
            else
            {
                // True ellipse. DXF group 11 must carry the real major axis (RadiusRatio ≤ 1),
                // readers derive the minor axis direction as Normal × MajorAxis, and the arc
                // always runs counterclockwise around the normal from StartParameter to
                // EndParameter.
                double majorRadius = elli.MajorRadius;
                double minorRadius = elli.MinorRadius;
                GeoVector majorDir = elli.Plane.DirectionX;
                double paramOffset = 0.0;
                if (minorRadius > majorRadius)
                {
                    // The longer radius sits on DirectionY: use that axis as the DXF major
                    // axis. In the DXF parameterization this shifts every parameter by -π/2
                    // (cos(t-π/2) = sin(t), sin(t-π/2) = -cos(t), minor dir = Normal × Y = -X).
                    majorDir = elli.Plane.DirectionY;
                    double tmp = majorRadius; majorRadius = minorRadius; minorRadius = tmp;
                    paramOffset = -Math.PI / 2.0;
                }

                double startParam, endParam;
                if (elli.IsArc)
                {
                    // A clockwise arc (negative sweep) covers the same point set as the
                    // counterclockwise arc from its end parameter to its start parameter, so
                    // only the parameters are exchanged. The normal must stay the ellipse's
                    // own normal: writing the flipped normal (as done before) mirrors the arc
                    // across the major axis, which shattered logos made of elliptical arcs.
                    startParam = elli.SweepParameter < 0
                        ? elli.StartParameter + elli.SweepParameter
                        : elli.StartParameter;
                    endParam = startParam + Math.Abs(elli.SweepParameter);
                    startParam += paramOffset;
                    endParam += paramOffset;
                    double nearStart = Periodic.Near(startParam, 0.0, 2.0 * Math.PI);
                    if (nearStart != startParam && !double.IsNaN(nearStart))
                    {   // a parameter far out (e.g. from a file): the loops below would take forever
                        endParam += nearStart - startParam;
                        startParam = nearStart;
                    }
                    while (startParam < 0.0) { startParam += 2.0 * Math.PI; endParam += 2.0 * Math.PI; }
                    while (startParam >= 2.0 * Math.PI) { startParam -= 2.0 * Math.PI; endParam -= 2.0 * Math.PI; }
                }
                else
                {
                    startParam = 0.0;
                    endParam = 2.0 * Math.PI;
                }

                GeoVector majorAxisEnd = majorRadius * majorDir.Normalized;
                return new ACadSharp.Entities.Ellipse
                {
                    Center = ToXYZ(elli.Center),
                    MajorAxisEndPoint = ToXYZ(majorAxisEnd),
                    RadiusRatio = minorRadius / majorRadius,
                    Normal = ToXYZ(elli.Plane.Normal),
                    StartParameter = startParam,
                    EndParameter = endParam
                };
            }
        }

        private void SetColorOnEntity(Entity entity, int argb)
        {
            entity.Color = ToAcadColor(System.Drawing.Color.FromArgb(argb));
        }

        /// <summary>
        /// Converts a GDI color to an ACadSharp color. White and black become ByLayer.
        /// Colors that exactly match an entry of the AutoCAD Color Index palette are written
        /// as indexed colors (DXF group code 62, e.g. yellow -> 2): indexed colors are
        /// understood by every DXF reader, while true colors (group code 420) are ignored
        /// by older readers and many CAM systems (e.g. Trumpf TruTops), which would then
        /// fall back to the layer color and lose the technological meaning of the color.
        /// When the target version is AC1015 or older - a format that does not support true
        /// colors at all - colors without an exact palette match are converted to the nearest
        /// ACI color (squared RGB distance), exactly as AutoCAD 2000 itself stores them. This
        /// matters for GDI named colors like Color.Green (0,128,0), which are close to but not
        /// identical with a palette entry and would otherwise be invisible to ACI-only readers.
        /// Newer target versions keep the exact RGB value as a true color.
        /// </summary>
        private ACadSharp.Color ToAcadColor(Color clr)
        {
            if (clr.ToArgb() == Color.White.ToArgb() || clr.ToArgb() == Color.Black.ToArgb())
                return ACadSharp.Color.ByLayer;
            int bestIndex = 7;
            int bestDist = int.MaxValue;
            for (short i = 1; i < 256; i++)
            {
                ReadOnlySpan<byte> rgb = ACadSharp.Color.GetIndexRGB((byte)i);
                int dr = rgb[0] - clr.R;
                int dg = rgb[1] - clr.G;
                int db = rgb[2] - clr.B;
                int dist = dr * dr + dg * dg + db * db;
                if (dist == 0)
                    return new ACadSharp.Color(i);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    bestIndex = i;
                }
            }
            if (doc.Header.Version <= ACadVersion.AC1015)
                return new ACadSharp.Color((short)bestIndex);
            return new ACadSharp.Color(clr.R, clr.G, clr.B);
        }

        private void SetAttributes(Entity entity, IGeoObject go)
        {
            // DXF group 60 carries the visibility flag. Import maps it to IsVisible, so it
            // has to be written back here — otherwise objects that were deliberately hidden
            // in the source drawing (construction lines, reference points) reappear on export.
            entity.IsInvisible = !go.IsVisible;
            if (go is IColorDef cd && cd.ColorDef != null)
            {
                entity.Color = ToAcadColor(cd.ColorDef.Color);
            }
            // The layer of the parent is what layer "0" means inside a block definition: the entity is drawn on the
            // layer of the INSERT. Written on the layer it resolves to, it would stay there when the INSERT is moved.
            if (IsLayerFromParent(go))
                entity.Layer = doc.Layers[ACadSharp.Tables.Layer.DefaultName];
            else if (go.Layer != null)
                entity.Layer = GetOrCreateLayer(go.Layer);
            if (go is ILinePattern ilp && ilp.LinePattern != null)
                entity.LineType = GetOrCreateLineType(ilp.LinePattern);
            if (go is ILineWidth lw && lw.LineWidth != null)
            {
                LineWeightType found = LineWeightType.Default;
                double minError = double.MaxValue;
                foreach (LineWeightType lwe in Enum.GetValues(typeof(LineWeightType)))
                {
                    int val = (int)lwe;
                    if (val < 0) continue; // skip Default, ByLayer, ByBlock
                    double err = Math.Abs(val / 100.0 - lw.LineWidth.Width);
                    if (err < minError) { minError = err; found = lwe; }
                }
                entity.LineWeight = found;
            }
        }

        private static XYZ ToXYZ(GeoPoint p) => new XYZ(p.x, p.y, p.z);
        private static XYZ ToXYZ(GeoVector v) => new XYZ(v.x, v.y, v.z);

        private static bool IsValidBlockName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            foreach (char c in name)
                if (c < 0x20 || "<>/\\\":;?*|,=`".IndexOf(c) >= 0) return false;
            return true;
        }

        /// <summary>
        /// A name for a block that has none of its own. It must not be taken yet: a block that
        /// a previous export named this way comes back with that name when the file is read.
        /// </summary>
        private string GetNextAnonymousBlockName()
        {
            string name;
            do name = "AnonymousBlock" + (++anonymousBlockCounter);
            while (createdBlockNames.Contains(name) || doc.BlockRecords.Contains(name));
            return name;
        }
    }
}
