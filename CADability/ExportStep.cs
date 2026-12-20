using CADability.Attribute;
using CADability.Curve2D;
using CADability.GeoObject;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace CADability
{

    /*


#1=APPLICATION_CONTEXT('automotive design');
#2=PRODUCT_CONTEXT(' ',#1,'mechanical');
#3=PRODUCT_DEFINITION_CONTEXT('part definition',#1,' ');
#4=APPLICATION_PROTOCOL_DEFINITION('international standard','automotive_design',2001,#1);
#5=PRODUCT('%6','','',(#2));
#6=PRODUCT_DEFINITION_FORMATION_WITH_SPECIFIED_SOURCE('',' ',#5,.NOT_KNOWN.);
#7=PRODUCT_CATEGORY('part','specification');
#8=PRODUCT_RELATED_PRODUCT_CATEGORY('part',$,(#5));
#9=PRODUCT_CATEGORY_RELATIONSHIP(' ',' ',#7,#8);
#10=PRODUCT_DEFINITION('',' ',#6,#3);
#11=PRODUCT_DEFINITION_SHAPE(' ',' ',#10);
#12=(LENGTH_UNIT()NAMED_UNIT(*)SI_UNIT(.MILLI.,.METRE.));
#13=(NAMED_UNIT(*)PLANE_ANGLE_UNIT()SI_UNIT($,.RADIAN.));
#15=(NAMED_UNIT(*)SI_UNIT($,.STERADIAN.)SOLID_ANGLE_UNIT());
#16=UNCERTAINTY_MEASURE_WITH_UNIT(LENGTH_MEASURE(0.000001),#12,'distance_accuracy_value','CONFUSED CURVE UNCERTAINTY');
#17=(GEOMETRIC_REPRESENTATION_CONTEXT(3)GLOBAL_UNCERTAINTY_ASSIGNED_CONTEXT((#16))GLOBAL_UNIT_ASSIGNED_CONTEXT((#12,#13,#15))REPRESENTATION_CONTEXT(' ',' '));
#18=CARTESIAN_POINT(' ',(0.,0.,0.));
#19=AXIS2_PLACEMENT_3D(' ',#18,$,$);
#20=SHAPE_REPRESENTATION(' ',(#19),#17);
#21=SHAPE_DEFINITION_REPRESENTATION(#11,#20);";

#22=ADVANCED_BREP_SHAPE_REPRESENTATION('',(%3),#17);
#23=SHAPE_REPRESENTATION_RELATIONSHIP(' ',' ',#20, #22);
#24=MECHANICAL_DESIGN_GEOMETRIC_PRESENTATION_REPRESENTATION(' ',(%5),#17);
     */

    /// <summary>
    /// Implemented by the objects (solids, shells, faces, curves, blocks...) and the surfaces that can be written to a
    /// STEP file by <see cref="ExportStep"/>.
    /// </summary>
    public interface IExportStep
    {
        /// <summary>
        /// Writes the STEP entities for this object with <see cref="ExportStep.WriteDefinition"/> and returns the number
        /// of the entity that represents the object.
        /// </summary>
        /// <param name="export">the export to write to</param>
        /// <param name="topLevel">true when the object is written as an object of the model, false when it is written as
        /// part of another object (e.g. a face of a shell, or an edge's curve)</param>
        /// <returns>the number of the STEP entity</returns>
        int Export(ExportStep export, bool topLevel);
    }
    /// <summary>
    /// Writes the active model of a project to a STEP file (ISO 10303-21, AP214). Solids are written as
    /// <c>MANIFOLD_SOLID_BREP</c>, open shells as <c>SHELL_BASED_SURFACE_MODEL</c>, curves as <c>GEOMETRIC_CURVE_SET</c>,
    /// blocks as assemblies of their contents; the colours of the objects become <c>STYLED_ITEM</c>s and the names of
    /// solids and blocks are kept. Objects that do not implement <see cref="IExportStep"/> (e.g. text and dimensions)
    /// are skipped. <see cref="Project.Export"/> with the format "step" uses this class.
    /// </summary>
    public class ExportStep
    {
        readonly string header =
@"ISO-10303-21;
HEADER;
FILE_DESCRIPTION(('CADability STEP Exchange'),'2;1');
FILE_NAME(%0,%1, ('none'),('none'),'CADability Version %2','CADability STEP AP214','none');
 FILE_SCHEMA(('AUTOMOTIVE_DESIGN { 1 0 10303 214 1 1 1 1 }'));
ENDSEC;
/* file written by CADability (see http://www.cadability.de) */
DATA;
#1 = APPLICATION_CONTEXT( 'core data for automotive mechanical design processes' );
#2 = PRODUCT_CONTEXT( '', #1, 'mechanical' );
#3 = PRODUCT_DEFINITION_CONTEXT( '', #1, 'design' );
#4 =  ( GEOMETRIC_REPRESENTATION_CONTEXT( 3 )GLOBAL_UNCERTAINTY_ASSIGNED_CONTEXT( ( #5 ) )GLOBAL_UNIT_ASSIGNED_CONTEXT( ( #6, #7, #8 ) )REPRESENTATION_CONTEXT( 'NONE', 'WORKSPACE' ) );
#5 = UNCERTAINTY_MEASURE_WITH_UNIT( LENGTH_MEASURE( 0.00100000000000000 ), #6, '', '' );
#6 =  ( CONVERSION_BASED_UNIT( 'MILLIMETRE', #11 )LENGTH_UNIT(  )NAMED_UNIT( #9 ) );
#7 =  ( NAMED_UNIT( #10 )PLANE_ANGLE_UNIT(  )SI_UNIT( $, .RADIAN. ) );
#8 =  ( NAMED_UNIT( #10 )SI_UNIT( $, .STERADIAN. )SOLID_ANGLE_UNIT(  ) );
#9 = DIMENSIONAL_EXPONENTS( 1.00000000000000, 0.000000000000000, 0.000000000000000, 0.000000000000000, 0.000000000000000, 0.000000000000000, 0.000000000000000 );
#10 = DIMENSIONAL_EXPONENTS( 0.000000000000000, 0.000000000000000, 0.000000000000000, 0.000000000000000, 0.000000000000000, 0.000000000000000, 0.000000000000000 );
#11 = LENGTH_MEASURE_WITH_UNIT( LENGTH_MEASURE( 1.00000000000000 ), #12 );
#12 = ( LENGTH_UNIT( )NAMED_UNIT( #9 )SI_UNIT( .MILLI., .METRE. ) );";
        readonly string footer =
@"ENDSEC;
END-ISO-10303-21;"; // %0: filename, %1: date, %2: version, %3: List of MANIFOLD_SOLID_BREP, %5: List of STYLED_ITEM, %6: part name
        // #14=PLANE_ANGLE_MEASURE_WITH_UNIT(PLANE_ANGLE_MEASURE(0.0174532925199),#13); removed


        private StreamWriter stream;
        private int currentItem { get; set; }
        /// <summary>
        /// The precision written to the file as the <c>UNCERTAINTY_MEASURE_WITH_UNIT</c>, 1e-6 by default: two points
        /// closer than this are the same point for a reader of the file.
        /// </summary>
        public double Precision { get; internal set; }

        /// <summary>
        /// The numbers of the <c>VERTEX_POINT</c> entities already written, so that a vertex shared by several edges is
        /// written only once. Filled while writing.
        /// </summary>
        public Dictionary<Vertex, int> VertexToDefInd;
        /// <summary>
        /// The numbers of the <c>EDGE_CURVE</c> entities already written, so that an edge shared by two faces is written
        /// only once. Filled while writing.
        /// </summary>
        public Dictionary<Edge, int> EdgeToDefInd;
        /// <summary>
        /// The numbers of the <c>STYLED_ITEM</c> entities written for each colour. Filled while writing.
        /// </summary>
        public Dictionary<ColorDef, int> StyledItems;
        /// <summary>
        /// The PRESENTATION_STYLE_ASSIGNMENT for curves of each color
        /// </summary>
        internal Dictionary<ColorDef, int> CurveStyles;
        /// <summary>
        /// The COLOUR_RGB of each color
        /// </summary>
        internal Dictionary<ColorDef, int> Colours;
        private List<int> styledItemList; // the STYLED_ITEMs written by WriteStyledItem
        // Vertices which are written as the VERTEX_POINT of another vertex, see FindSeams
        private readonly Dictionary<Vertex, Vertex> mergedVertices = new Dictionary<Vertex, Vertex>();
        // Edges which are written as the EDGE_CURVE of another edge, and whether in the opposite direction, see FindSeams
        private readonly Dictionary<Edge, (Edge seam, bool reversed)> mergedEdges = new Dictionary<Edge, (Edge, bool)>();
        private readonly HashSet<Edge> seamEdges = new HashSet<Edge>();

        /// <summary>
        /// A face which goes all the way around a periodic surface, as <see cref="Face.MakeFace(ISurface, BoundingRect)"/>
        /// makes it, has no seam edge: where it meets itself there are two edges on the same curve, each with a vertex of
        /// its own at both ends, so that the closed curves across the seam start and end in two vertices at the same point.
        /// A reader of the file which does not merge by position gets a face with a slit. Here the two edges of such a
        /// pair and the vertices at their ends are found, so that they are written as STEP expects a seam: one
        /// <c>EDGE_CURVE</c>, which the loop uses in both directions, and one <c>VERTEX_POINT</c> at each end.
        /// Must be called for all faces of a shell before the first one is written, because the vertices are shared.
        /// </summary>
        internal void FindSeams(Face face)
        {
            ISurface surface = face.Surface;
            if (surface == null || (!surface.IsUPeriodic && !surface.IsVPeriodic)) return;
            Edge[] outline = face.OutlineEdges;
            for (int i = 0; i < outline.Length; i++)
            {
                if (!MayBeHalfOfSeam(outline[i])) continue;
                for (int k = i + 1; k < outline.Length; k++)
                {
                    if (!MayBeHalfOfSeam(outline[k]) || outline[k] == outline[i]) continue;
                    if (!IsSeamPair(surface, outline[i].Curve2D(face), outline[k].Curve2D(face), out _)) continue;
                    // the 2d curves run in opposite directions, so the 3d curves do unless exactly one of them is reversed on the face
                    mergedEdges[outline[k]] = (outline[i], outline[i].Forward(face) == outline[k].Forward(face));
                    seamEdges.Add(outline[i]);
                    MergeVertices(outline[k].StartVertex(face), outline[i].EndVertex(face));
                    MergeVertices(outline[k].EndVertex(face), outline[i].StartVertex(face));
                    break;
                }
            }
        }
        private bool MayBeHalfOfSeam(Edge edge)
        {
            return edge.Curve3D != null && edge.SecondaryFace == null && !mergedEdges.ContainsKey(edge) && !seamEdges.Contains(edge);
        }
        /// <summary>
        /// Is <paramref name="second"/> the reversed <paramref name="first"/>, moved by exactly one period of
        /// <paramref name="surface"/>, and so the same curve in space? <paramref name="acrossU"/> tells whether the period
        /// between them is the one in u (the seam is a line of constant u) or the one in v.
        /// </summary>
        internal static bool IsSeamPair(ISurface surface, ICurve2D first, ICurve2D second, out bool acrossU)
        {
            acrossU = false;
            if (first == null || second == null) return false;
            GeoVector2D offset = second.EndPoint - first.StartPoint;
            double uperiod = surface.IsUPeriodic ? surface.UPeriod : 0.0, vperiod = surface.IsVPeriodic ? surface.VPeriod : 0.0;
            bool byU = uperiod > 0.0 && Math.Abs(Math.Abs(offset.x) - uperiod) < uperiod * 1e-8 && Math.Abs(offset.y) < (vperiod > 0.0 ? vperiod : uperiod) * 1e-8;
            bool byV = vperiod > 0.0 && Math.Abs(Math.Abs(offset.y) - vperiod) < vperiod * 1e-8 && Math.Abs(offset.x) < (uperiod > 0.0 ? uperiod : vperiod) * 1e-8;
            if (!byU && !byV) return false;
            acrossU = byU;
            double eps2d = (byU ? uperiod : vperiod) * 1e-8;
            for (int i = 0; i <= 4; i++)
            {
                GeoPoint2D p1 = first.PointAt(i / 4.0), p2 = second.PointAt(1.0 - i / 4.0);
                if (((p1 + offset) | p2) > eps2d) return false;
                // the surface says that it is periodic, but only what it returns makes the two curves the same one
                if ((surface.PointAt(p1) | surface.PointAt(p2)) > CADability.Precision.eps) return false;
            }
            return true;
        }
        private void MergeVertices(Vertex vertex, Vertex with)
        {
            vertex = WrittenAs(vertex);
            with = WrittenAs(with);
            if (vertex != with) mergedVertices[vertex] = with;
        }
        /// <summary>The vertex whose <c>VERTEX_POINT</c> is written for <paramref name="vertex"/>, see <see cref="FindSeams"/>.</summary>
        internal Vertex WrittenAs(Vertex vertex)
        {
            while (mergedVertices.TryGetValue(vertex, out Vertex with)) vertex = with;
            return vertex;
        }
        /// <summary>
        /// The edge whose <c>EDGE_CURVE</c> is written for <paramref name="edge"/>, see <see cref="FindSeams"/>;
        /// <paramref name="reversed"/> if it runs in the opposite direction.
        /// </summary>
        internal Edge WrittenAs(Edge edge, out bool reversed)
        {
            reversed = false;
            if (!mergedEdges.TryGetValue(edge, out (Edge seam, bool reversed) merged)) return edge;
            reversed = merged.reversed;
            return merged.seam;
        }
        /// <summary>Is <paramref name="edge"/> written as a seam, an edge which its face uses twice, see <see cref="FindSeams"/>?</summary>
        internal bool IsWrittenAsSeam(Edge edge)
        {
            return seamEdges.Contains(edge) || mergedEdges.ContainsKey(edge);
        }
        /// <summary>
        /// Creates an export with the default <see cref="Precision"/>. Each instance writes one file or byte array.
        /// </summary>
        public ExportStep()
        {
            VertexToDefInd = new Dictionary<Vertex, int>();
            EdgeToDefInd = new Dictionary<Edge, int>();
            StyledItems = new Dictionary<ColorDef, int>();
            CurveStyles = new Dictionary<ColorDef, int>();
            Colours = new Dictionary<ColorDef, int>();
            styledItemList = new List<int>();
            Precision = 1e-6;
        }

        /// <summary>
        /// Writes a STYLED_ITEM, which is collected in the MECHANICAL_DESIGN_GEOMETRIC_PRESENTATION_REPRESENTATION
        /// at the end of the file.
        /// </summary>
        internal int WriteStyledItem(int presentationStyleAssignment, int item)
        {
            int styledItem = WriteDefinition("STYLED_ITEM('',(#" + presentationStyleAssignment.ToString() + "),#" + item.ToString() + ")");
            styledItemList.Add(styledItem);
            return styledItem;
        }

        /// <summary>
        /// Writes the MECHANICAL_DESIGN_GEOMETRIC_PRESENTATION_REPRESENTATION with the STYLED_ITEMs written by
        /// <see cref="WriteStyledItem"/>, if there are any.
        /// </summary>
        private void WriteStyledItems()
        {
            if (styledItemList.Count > 0)
            {
                WriteDefinition("MECHANICAL_DESIGN_GEOMETRIC_PRESENTATION_REPRESENTATION('',(" + ToString(styledItemList.ToArray(), true) + "),#4)");
            }
        }

        /// <summary>
        /// Writes the active model of the project as a STEP file into memory, see <see cref="WriteToFile"/>.
        /// </summary>
        /// <param name="pr">the project to export</param>
        /// <returns>the contents of the STEP file</returns>
        public byte[] WriteToByteArray(Project pr)
        {
            var memoryStream = new MemoryStream();
            stream = new StreamWriter(memoryStream);
            stream.WriteLine(Header(pr));
            currentItem = 25;
            StringBuilder lst = new StringBuilder();
            int mainAxis = WriteAxis2Placement3d(GeoPoint.Origin, GeoVector.ZAxis, GeoVector.XAxis);
            List<int> representationItems = new List<int>();
            foreach (IGeoObject go in pr.GetActiveModel())
            {
                if (go is IExportStep && go.HasValidData()) // e.g. an empty polyline would abort the export
                {
                    int n = (go as IExportStep).Export(this, true);
                    if (lst.Length == 0) lst.Append("#" + n.ToString());
                    else lst.Append(",#" + n.ToString());

                    int axis = WriteAxis2Placement3d(GeoPoint.Origin, GeoVector.ZAxis, GeoVector.XAxis);
                    int repMap = WriteDefinition("REPRESENTATION_MAP(#" + mainAxis.ToString() + ",#" + n.ToString() + ")");
                    int mappedItem = WriteDefinition("MAPPED_ITEM( '', #" + repMap.ToString() + ",#" + axis.ToString() + ")");
                    representationItems.Add(mappedItem);

                }
            }
            representationItems.Add(mainAxis);
            string Name = pr.FileName;
            Name = "";
            int sr = WriteDefinition("SHAPE_REPRESENTATION(" + StepString(Name) + ",(" + ToString(representationItems.ToArray(), true) + "),#4)");
            int product = WriteDefinition("PRODUCT( " + StepString(Name) + "," + StepString(Name) + ",'',(#2))");
            int pdf = WriteDefinition("PRODUCT_DEFINITION_FORMATION_WITH_SPECIFIED_SOURCE( ' ', 'NONE', #" + product.ToString() + ", .NOT_KNOWN. )");
            int pd = WriteDefinition("PRODUCT_DEFINITION( 'NONE', 'NONE', #" + pdf.ToString() + ", #3 )");
            int pds = WriteDefinition("PRODUCT_DEFINITION_SHAPE( 'NONE', 'NONE', #" + pd.ToString() + " )");
            WriteDefinition("SHAPE_DEFINITION_REPRESENTATION( #" + pds.ToString() + ", #" + sr.ToString() + ")");

            StringBuilder ssi = new StringBuilder();
            foreach (int item in StyledItems.Values)
            {
                if (ssi.Length == 0) ssi.Append("#");
                else ssi.Append(",#");
                ssi.Append(item.ToString());
            }
            WriteStyledItems();
            stream.WriteLine(footer); //.Replace("%3", lst.ToString()).Replace("%5", ssi.ToString()));
            stream.Close();

            return memoryStream.ToArray();
        }

        /// <summary>
        /// Writes the active model of the project to a STEP file. The file is created or overwritten; the name of the
        /// project's file and the current date go into the header.
        /// </summary>
        /// <param name="fileName">Path of the STEP file to write</param>
        /// <param name="pr">the project to export</param>
        public void WriteToFile(string fileName, Project pr)
        {

            stream = File.CreateText(fileName);
            stream.WriteLine(Header(pr));
            currentItem = 25;
            StringBuilder lst = new StringBuilder();
            int mainAxis = WriteAxis2Placement3d(GeoPoint.Origin, GeoVector.ZAxis, GeoVector.XAxis);
            List<int> representationItems = new List<int>();
            foreach (IGeoObject go in pr.GetActiveModel())
            {
                if (go is IExportStep && go.HasValidData()) // e.g. an empty polyline would abort the export
                {
                    int n = (go as IExportStep).Export(this, true);
                    if (lst.Length == 0) lst.Append("#" + n.ToString());
                    else lst.Append(",#" + n.ToString());

                    int axis = WriteAxis2Placement3d(GeoPoint.Origin, GeoVector.ZAxis, GeoVector.XAxis);
                    int repMap = WriteDefinition("REPRESENTATION_MAP(#" + mainAxis.ToString() + ",#" + n.ToString() + ")");
                    int mappedItem = WriteDefinition("MAPPED_ITEM( '', #" + repMap.ToString() + ",#" + axis.ToString() + ")");
                    representationItems.Add(mappedItem);

                }
            }
            representationItems.Add(mainAxis);
            string Name = pr.FileName;
            Name = "";
            int sr = WriteDefinition("SHAPE_REPRESENTATION(" + StepString(Name) + ",(" + ToString(representationItems.ToArray(), true) + "),#4)");
            int product = WriteDefinition("PRODUCT( " + StepString(Name) + "," + StepString(Name) + ",'',(#2))");
            int pdf = WriteDefinition("PRODUCT_DEFINITION_FORMATION_WITH_SPECIFIED_SOURCE( ' ', 'NONE', #" + product.ToString() + ", .NOT_KNOWN. )");
            int pd = WriteDefinition("PRODUCT_DEFINITION( 'NONE', 'NONE', #" + pdf.ToString() + ", #3 )");
            int pds = WriteDefinition("PRODUCT_DEFINITION_SHAPE( 'NONE', 'NONE', #" + pd.ToString() + " )");
            WriteDefinition("SHAPE_DEFINITION_REPRESENTATION( #" + pds.ToString() + ", #" + sr.ToString() + ")");

            StringBuilder ssi = new StringBuilder();
            foreach (int item in StyledItems.Values)
            {
                if (ssi.Length == 0) ssi.Append("#");
                else ssi.Append(",#");
                ssi.Append(item.ToString());
            }
            WriteStyledItems();
            stream.WriteLine(footer); //.Replace("%3", lst.ToString()).Replace("%5", ssi.ToString()));
            stream.Close();
        }
        /// <summary>
        /// The header of the file with the name of the project's file and the current date, written as STEP strings.
        /// </summary>
        private string Header(Project pr)
        {   // %1 first: a file name containing "%1" must not be changed
            return header.Replace("%1", StepString(DateTime.Now.ToString("O"))).Replace("%0", StepString(pr.FileName));
        }
        /// <summary>
        /// Returns <paramref name="s"/> as a STEP string literal including the quotes (ISO 10303-21): apostrophe and backslash
        /// are doubled, characters outside of the printable ASCII range are encoded as \X2\...\X0\ (or \X4\...\X0\ for
        /// characters outside of the basic multilingual plane). Names must be written this way, an apostrophe in a name
        /// would end the string and break the file. <see cref="ImportStep.DecodeString"/> decodes it.
        /// </summary>
        /// <param name="s">the text, null is written as an empty string</param>
        /// <returns>the quoted and escaped string</returns>
        public static string StepString(string s)
        {
            StringBuilder res = new StringBuilder("'");
            if (s != null)
            {
                int i = 0;
                while (i < s.Length)
                {
                    char c = s[i];
                    if (c == '\'')
                    {
                        res.Append("''");
                        ++i;
                    }
                    else if (c == '\\')
                    {
                        res.Append("\\\\");
                        ++i;
                    }
                    else if (c >= ' ' && c <= '~')
                    {
                        res.Append(c);
                        ++i;
                    }
                    else
                    {   // a sequence of characters which must be encoded
                        int start = i;
                        bool surrogates = false;
                        while (i < s.Length && (s[i] < ' ' || s[i] > '~'))
                        {
                            if (char.IsSurrogate(s[i])) surrogates = true;
                            ++i;
                        }
                        if (surrogates)
                        {
                            res.Append("\\X4\\");
                            for (int j = start; j < i; j++)
                            {
                                int codePoint;
                                if (char.IsHighSurrogate(s[j]) && j + 1 < i && char.IsLowSurrogate(s[j + 1]))
                                {
                                    codePoint = char.ConvertToUtf32(s[j], s[j + 1]);
                                    ++j;
                                }
                                else codePoint = s[j];
                                res.Append(codePoint.ToString("X8"));
                            }
                        }
                        else
                        {
                            res.Append("\\X2\\");
                            for (int j = start; j < i; j++) res.Append(((int)s[j]).ToString("X4"));
                        }
                        res.Append("\\X0\\");
                    }
                }
            }
            res.Append("'");
            return res.ToString();
        }
        /// <summary>
        /// Writes one entity instance <c>#n=s;</c> to the file and returns its number n. The numbers are assigned in sequence;
        /// <see cref="IExportStep.Export"/> implementations write the entities they refer to first and use the returned numbers
        /// as <c>#n</c> references in their own definition.
        /// </summary>
        /// <param name="s">the entity, e.g. <c>CARTESIAN_POINT('',(0.,0.,0.))</c>, without the leading <c>#n=</c> and the trailing semicolon</param>
        /// <returns>the number of the entity</returns>
        public int WriteDefinition(string s)
        {
            int nr = currentItem;
            ++currentItem;
            stream.WriteLine("#" + nr.ToString() + "=" + s + ";"); // maybe split the line when s is too long?
            return nr;
        }
        /// <summary>
        /// Formats a number the way STEP requires it: invariant culture and always with a decimal point (<c>1.</c>, <c>1.5E-5</c>),
        /// because a number without a point is read as an integer.
        /// </summary>
        /// <param name="d">the number</param>
        /// <returns>the text of the number for use in an entity</returns>
        public string ToString(double d)
        {
            string res = d.ToString("G", CultureInfo.InvariantCulture);
            if (res.IndexOf('.') == -1)
            {
                int ind;
                if ((ind = res.IndexOf('E')) >= 0) res = res.Insert(ind, ".");
                else res = res + ".";
            }
            return res;
        }
        /// <summary>
        /// Writes an <c>AXIS2_PLACEMENT_3D</c>, the coordinate system that elementary surfaces, circles and ellipses are defined
        /// in, together with its point and its two directions. The directions are normalized before they are written.
        /// </summary>
        /// <param name="location">the origin of the placement</param>
        /// <param name="normal">the axis (z direction) of the placement</param>
        /// <param name="xdir">the reference direction (x direction) of the placement; should be perpendicular to <paramref name="normal"/></param>
        /// <returns>the number of the placement entity</returns>
        public int WriteAxis2Placement3d(GeoPoint location, GeoVector normal, GeoVector xdir)
        {
            int nl = (location as IExportStep).Export(this, false);
            int n = (normal.Normalized as IExportStep).Export(this, false);
            int nx = (xdir.Normalized as IExportStep).Export(this, false);
            return WriteDefinition("AXIS2_PLACEMENT_3D('',#" + nl.ToString() + ",#" + n.ToString() + ",#" + nx.ToString() + ")");
        }
        /// <summary>
        /// Writes an <c>AXIS1_PLACEMENT</c>, an axis given by a point and a direction as used by <c>SURFACE_OF_REVOLUTION</c>,
        /// together with its point and direction. The direction is normalized before it is written.
        /// </summary>
        /// <param name="location">a point on the axis</param>
        /// <param name="normal">the direction of the axis</param>
        /// <returns>the number of the placement entity</returns>
        public int WriteAxis1Placement3d(GeoPoint location, GeoVector normal)
        {
            int nl = (location as IExportStep).Export(this, false);
            int n = (normal.Normalized as IExportStep).Export(this, false);
            return WriteDefinition("AXIS1_PLACEMENT('',#" + nl.ToString() + ",#" + n.ToString() + ")");
        }
        /// <summary>
        /// Writes the geometry of <paramref name="curve"/> (not as a top level object) and returns its entity number.
        /// A curve that cannot write itself, e.g. a <see cref="GeoObject.Path"/> or a curve that is only defined numerically,
        /// is written as a B_SPLINE_CURVE_WITH_KNOTS, which represents lines and arcs exactly and approximates other curves
        /// within <see cref="Precision"/>, see <see cref="ToBSpline"/>.
        /// </summary>
        internal int WriteCurve(ICurve curve)
        {
            if (curve is IExportStep exportable) return exportable.Export(this, false);
            BSpline bsp = ToBSpline(curve, Precision);
            if (bsp != null) return (bsp as IExportStep).Export(this, false);
            return (Line.TwoPoints(curve.StartPoint, curve.EndPoint) as IExportStep).Export(this, false); // a degenerate curve
        }
        /// <summary>
        /// Converts <paramref name="curve"/> into a single BSpline. If the curve consists of lines and circular or elliptical arcs
        /// only (e.g. a <see cref="GeoObject.Path"/> of such segments), the result is an exact rational quadratic BSpline, see
        /// <see cref="ExactBSpline"/>. Otherwise the curve is approximated by a cubic BSpline with the maximum deviation <paramref name="precision"/>:
        /// the segments of a <see cref="GeoObject.Path"/> are approximated one by one and joined with knots of multiplicity 3 (the degree),
        /// so the BSpline passes through all vertices of the path and keeps its corners, and a segment which is a line is
        /// reproduced exactly. A single BSpline is used rather than a COMPOSITE_CURVE, because an EDGE_CURVE needs a single
        /// curve geometry, and BSplines are supported by STEP readers far more widely than composite curves.
        /// Returns null, if the curve cannot be approximated (e.g. it has no length).
        /// </summary>
        internal static BSpline ToBSpline(ICurve curve, double precision)
        {
            const int degree = 3;
            List<ICurve> segments = new List<ICurve>();
            void Flatten(ICurve c)
            {
                if (c is GeoObject.Path path) foreach (ICurve sub in path.Curves) Flatten(sub);
                else if (c is Polyline polyline)
                {   // a polyline has corners, which a single cubic piece cannot follow
                    GeoPoint[] v = polyline.Vertices;
                    for (int i = 0; i < v.Length - 1; i++) Flatten(Line.TwoPoints(v[i], v[i + 1]));
                    if (polyline.IsClosed) Flatten(Line.TwoPoints(v[v.Length - 1], v[0]));
                }
                else if (c.Length > CADability.Precision.eps) segments.Add(c); // omit degenerate segments, the neighbours touch each other
            }
            Flatten(curve);
            BSpline exact = ExactBSpline(segments);
            if (exact != null) return exact;
            List<BSpline> pieces = new List<BSpline>();
            foreach (ICurve segment in segments)
            {
                BSpline piece = BSpline.Approximate(segment.PointAt, precision);
                if (piece == null || piece.Degree != degree || piece.HasWeights) { pieces = null; break; }
                pieces.Add(piece);
            }
            if (pieces == null || pieces.Count == 0)
            {   // a degenerate curve or a segment, which cannot be approximated: approximate the curve as a whole
                return BSpline.Approximate(curve.PointAt, precision);
            }
            if (pieces.Count == 1) return pieces[0];
            // Concatenate the clamped pieces: the last pole of a piece and the first pole of the next one coincide, so it is
            // used only once. The knots of a piece are mapped to an interval as long as the segment, so that the parameter
            // runs roughly proportional to the arc length.
            List<GeoPoint> poles = new List<GeoPoint>();
            List<double> knots = new List<double>();
            List<int> multiplicities = new List<int>();
            double offset = 0.0;
            for (int i = 0; i < pieces.Count; i++)
            {
                double[] kn = pieces[i].Knots;
                int[] mu = pieces[i].Multiplicities;
                double factor = segments[i].Length / (kn[kn.Length - 1] - kn[0]);
                for (int j = 0; j < kn.Length - 1; j++)
                {
                    if (j == 0 && i > 0) multiplicities[multiplicities.Count - 1] = degree; // the joint, the knot is already there
                    else
                    {
                        knots.Add(offset + (kn[j] - kn[0]) * factor);
                        multiplicities.Add(mu[j]);
                    }
                }
                offset += segments[i].Length;
                knots.Add(offset);
                multiplicities.Add(mu[mu.Length - 1]);
                GeoPoint[] pl = pieces[i].Poles;
                for (int j = i == 0 ? 0 : 1; j < pl.Length; j++) poles.Add(pl[j]);
            }
            BSpline res = BSpline.Construct();
            res.SetData(degree, poles.ToArray(), null, knots.ToArray(), multiplicities.ToArray(), false);
            return res;
        }
        /// <summary>
        /// Joins <paramref name="segments"/> into a single quadratic BSpline, which represents them exactly, if they are all
        /// lines or circular or elliptical arcs (<see cref="Ellipse"/>). An arc is split into pieces of at most 90 degrees, each
        /// of which is a rational quadratic piece (the standard conic representation, the middle weight is the cosine of half the
        /// sweep of the piece); a line is a quadratic piece with its middle pole in the middle of the line. The pieces are joined
        /// with knots of multiplicity 2 (the degree), so the BSpline passes through the vertices and keeps the corners. The knot
        /// spans are the lengths of the pieces. The result has weights only if there is an arc.
        /// Returns null, if there is a segment of another type.
        /// </summary>
        private static BSpline ExactBSpline(List<ICurve> segments)
        {
            if (segments.Count == 0) return null;
            foreach (ICurve segment in segments)
            {
                if (!(segment is Line) && !(segment is Ellipse)) return null;
            }
            List<GeoPoint> poles = new List<GeoPoint>();
            List<double> weights = new List<double>();
            List<double> knots = new List<double>() { 0.0 };
            List<int> multiplicities = new List<int>() { 3 };
            bool rational = false;
            void AddPiece(GeoPoint start, GeoPoint middle, double weight, GeoPoint end, double span)
            {   // the start of a piece is the end of the previous piece
                if (poles.Count == 0)
                {
                    poles.Add(start);
                    weights.Add(1.0);
                }
                poles.Add(middle);
                weights.Add(weight);
                poles.Add(end);
                weights.Add(1.0);
                knots.Add(knots[knots.Count - 1] + span);
                multiplicities.Add(2);
            }
            foreach (ICurve segment in segments)
            {
                if (segment is Line line)
                {
                    AddPiece(line.StartPoint, new GeoPoint(line.StartPoint, line.EndPoint), 1.0, line.EndPoint, line.Length);
                }
                else if (segment is Ellipse elli)
                {
                    int n = Math.Max(1, (int)Math.Ceiling(Math.Abs(elli.SweepParameter) / (Math.PI / 2.0) - 1e-9));
                    double step = elli.SweepParameter / n;
                    double w = Math.Cos(step / 2.0);
                    rational = true;
                    for (int i = 0; i < n; i++)
                    {   // the middle pole is the intersection of the tangents at both ends of the piece
                        double mp = elli.StartParameter + (i + 0.5) * step;
                        GeoPoint middle = elli.Center + (Math.Cos(mp) / w) * elli.MajorAxis + (Math.Sin(mp) / w) * elli.MinorAxis;
                        GeoPoint start = i == 0 ? elli.StartPoint : elli.PointAt(i / (double)n);
                        GeoPoint end = i == n - 1 ? elli.EndPoint : elli.PointAt((i + 1) / (double)n);
                        AddPiece(start, middle, w, end, elli.Length / n);
                    }
                }
            }
            multiplicities[multiplicities.Count - 1] = 3;
            BSpline res = BSpline.Construct();
            if (!res.SetData(2, poles.ToArray(), rational ? weights.ToArray() : null, knots.ToArray(), multiplicities.ToArray(), false)) return null;
            return res;
        }

        internal string ToString(int[] ints, bool makeReference)
        {
            StringBuilder res = new StringBuilder();
            for (int i = 0; i < ints.Length; i++)
            {
                if (i == 0)
                {
                    if (makeReference) res.Append("#");
                }
                else
                {
                    if (makeReference) res.Append(",#");
                    else res.Append(",");
                }
                res.Append(ints[i].ToString());
            }
            return res.ToString();
        }
        internal string ToString(double[] vals)
        {
            StringBuilder res = new StringBuilder();
            for (int i = 0; i < vals.Length; i++)
            {
                if (i != 0)
                {
                    res.Append(",");
                }
                res.Append(ToString(vals[i]));
            }
            return res.ToString();
        }

        internal string Write(GeoPoint[] p)
        {
            StringBuilder res = new StringBuilder();
            for (int i = 0; i < p.Length; i++)
            {
                if (i == 0) res.Append("#");
                else res.Append(",#");
                res.Append((p[i] as IExportStep).Export(this, false).ToString());
            }
            return res.ToString();
        }
    }
}
