using CADability.Curve2D;
using CADability.GeoObject;
using CADability.Shapes;
using CADability.UserInterface;
using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace CADability.Attribute
{
    /// <summary>
    /// An implementation of a <see cref="HatchStyle"/>, that defines a style consisting of
    /// contours inside the shape.
    /// </summary>
    [Serializable()]
    public class HatchStyleContour : HatchStyle, ISerializable
    {
        private double lineDistance; // Abstand der Kurven untereinander
        private double firstDistance; // Abstand zum rand
        /// <summary>
        /// How to proceed with holes in the area to be filled.
        /// </summary>
        public enum EHoleMode
        {
            /// <summary>
            /// Create curves that go around the holes.
            /// </summary>
            circumscribe,
            /// <summary>
            /// Simply break the curves that fill the area
            /// </summary>
            skip,
            /// <summary>
            /// circumscribe the first curve and skip all following curves
            /// </summary>
            both
        };
        private EHoleMode holeMode; // Löcher überspringen statt umfahren
        /// <summary>
        /// Parallel or continous filling modes
        /// </summary>
        public enum ESpiralMode
        {
            /// <summary>
            /// Creates parallel contours to the inside of the enclosing contours or the outside of the holes
            /// </summary>
            Parallel,
            /// <summary>
            /// Connects the parallel contours to one ore more paths to build a continuous contour theat goes 
            /// as a kind of spiral from the outside to the inside
            /// </summary>
            ContourSpiral,
            /// <summary>
            /// Ctreates a round spiral that couvers the whole form and is clipped by the definig CompoundShape
            /// </summary>
            RoundSpiral,
            /// <summary>
            /// Same as ContourSpiral, but the outermost contour is always closed
            /// </summary>
            ContourSpiralClosed
        }
        private ESpiralMode spiralMode;
        private bool counterClock; // Richtung der Konturen
        private bool inbound; // von außen nach innen
        // Linieattribute
        private LineWidth lineWidth;
        private LinePattern linePattern;
        private ColorDef colorDef;
        // für IPropertyEntry:
        private IPropertyEntry[] subItems;
        internal override void Init(Project pr)
        {
            lineDistance = 1.0;
            firstDistance = 1.0;
            holeMode = EHoleMode.circumscribe;
            spiralMode = ESpiralMode.Parallel;
            counterClock = true;
            inbound = true;
            lineWidth = pr.LineWidthList.Current;
            linePattern = pr.LinePatternList.Current;
            colorDef = pr.ColorList.Current;
        }
        /// <summary>
        /// Creates a contour hatch style with all values at their defaults: distances 0, <see cref="EHoleMode.circumscribe"/>,
        /// <see cref="ESpiralMode.Parallel"/>, <see cref="CounterClock"/> and <see cref="Inbound"/> false, and no colour,
        /// line width or line pattern. Set at least <see cref="LineDistance"/> before the style is used; a hatch style
        /// created from the control center gets sensible defaults instead.
        /// </summary>
        public HatchStyleContour()
        {
            resourceIdInternal = "HatchStyleNameContour";
        }
        /// <summary>
        /// Gets or stes the line distance. This is the distance between adjacent contours.
        /// </summary>
        public double LineDistance
        {
            get
            {
                return lineDistance;
            }
            set
            {
                lineDistance = value;
            }
        }
        /// <summary>
        /// Gets or sets the distance to the out bounds of the area to be filled.
        /// </summary>
        public double FirstDistance
        {
            get
            {
                return firstDistance;
            }
            set
            {
                firstDistance = value;
            }
        }
        /// <summary>
        /// Gets or sets the mode how to proceed with holes inside the area to be filled
        /// </summary>
        public EHoleMode HoleMode
        {
            get
            {
                return holeMode;
            }
            set
            {
                holeMode = value;
            }
        }
        /// <summary>
        /// Selects how the contours fill the area: separate parallel contours, one or more continuous spiral paths
        /// built from them, or a round spiral clipped by the shape (see <see cref="ESpiralMode"/>).
        /// </summary>
        public ESpiralMode SpiralMode
        {
            get
            {
                return spiralMode;
            }
            set
            {
                spiralMode = value;
            }
        }
        /// <summary>
        /// Gets or sets the direction of the curves
        /// </summary>
        public bool CounterClock
        {
            get
            {
                return counterClock;
            }
            set
            {
                counterClock = value;
            }
        }
        /// <summary>
        /// Gets or sets the order of the curves: true from the outside to the inside, false from inside to outside
        /// </summary>
        public bool Inbound
        {
            get
            {
                return inbound;
            }
            set
            {
                inbound = value;
            }
        }
        /// <summary>
        /// Gets or sets the color of the lines of this hatch style
        /// </summary>
        public ColorDef ColorDef
        {
            get
            {
                return colorDef;
            }
            set
            {
                colorDef = value;
            }
        }
        /// <summary>
        /// Collects the contours of a shape that has already been shrunk by the first distance: the shape itself, the shape
        /// shrunk by <see cref="LineDistance"/> and so on until nothing is left. Each list of the result is a family of
        /// contours that <see cref="MakeSpiral(List{Border})"/> connects to a single spiral, the widest contour first: as long as
        /// shrinking leaves a single shape with the same number of holes, its outline continues the list of the outline
        /// and each of its holes the list of that hole. When the shape falls apart or the number of holes changes, new
        /// lists begin for each part. The lists of a part come before those of the parts it falls apart into, and these
        /// in the order in which <see cref="SimpleShape.Shrink"/> returns them.
        /// </summary>
        /// <remarks>
        /// This was a method that called itself for each contour, so a hatch with some thousand contours overflowed the
        /// stack. It is a loop with a stack of the parts that are still to do now; the result is the same.
        /// </remarks>
        private List<List<Border>> GenerateBorderLists(SimpleShape ss)
        {
            List<List<Border>> res = new List<List<Border>>();
            Stack<SimpleShape> todo = new Stack<SimpleShape>();
            todo.Push(ss);
            // GenerateContent has checked that the shape has room for no more than MaxContours contours. Should a shape
            // ever fail to get smaller when it is shrunk, this count ends the loop (it used to end the process).
            int steps = 0;
            while (todo.Count > 0)
            {
                SimpleShape current = todo.Pop();
                // the outline and each hole of this part begin a list
                List<Border> outlines = new List<Border>();
                List<Border>[] holes = new List<Border>[current.NumHoles];
                for (int i = 0; i < holes.Length; ++i) holes[i] = new List<Border>();
                CompoundShape shrunk;
                while (true)
                {
                    outlines.Add(current.Outline);
                    for (int i = 0; i < holes.Length; ++i) holes[i].Add(current.Hole(i));
                    if (++steps > MaxContours) return res;
                    // The next contour is made from a copy in which the pieces of a line are one line again, see JoinSegments
                    shrunk = JoinSegments(current).Shrink(lineDistance);
                    // Same structure: outline and holes belong to those before, in the hope that "Shrink" keeps the order
                    // of the holes when their number does not change.
                    if (shrunk.SimpleShapes.Length != 1 || shrunk.SimpleShapes[0].NumHoles != holes.Length) break;
                    current = shrunk.SimpleShapes[0];
                }
                res.Add(outlines);
                for (int i = 0; i < holes.Length; ++i)
                {   // the holes grow from step to step: the widest contour, which is the last one, comes first
                    holes[i].Reverse();
                    res.Add(holes[i]);
                }
                // A different structure: each part begins lists of its own. Pushed in reverse order, so that the first part
                // and everything it falls apart into is done before the second part.
                for (int i = shrunk.SimpleShapes.Length - 1; i >= 0; --i) todo.Push(shrunk.SimpleShapes[i]);
            }
            return res;
        }

        /// <summary>
        /// Returns the shape with those segments of the outline and of the holes joined that continue each other, or the
        /// shape itself when there are none. The contours are made from this copy, the shape itself is left as it is.
        /// </summary>
        /// <remarks>
        /// The parallel at a convex corner, which is every corner of a hole that grows, extended the two parallel segments
        /// by a line each up to the point where they meet, and these lines stayed segments of their own: a hole gained two
        /// segments at each corner with every contour. <see cref="Border.GetParallel"/> makes the lines longer instead now,
        /// so the contours do not grow any more. What is left to join here are the pieces that come from elsewhere: a
        /// parallel that starts in the middle of a side has that side in two pieces, and so has an outline that
        /// <see cref="SimpleShape.Shrink"/> has put together from the parallels of the outline and of a hole. Without
        /// joining them, the contours inside such a contour keep these pieces (six lines for a rectangle instead of four).
        /// <see cref="MakeSpiral(List{Border})"/> joins the segments of every contour with <see cref="Border.Reduce()"/>, which
        /// comes too late for that. Unlike there the first and the last segment are not joined here: the border keeps
        /// the point it starts at, and with it each contour starts where it did, which decides where the spiral begins.
        /// </remarks>
        private static SimpleShape JoinSegments(SimpleShape shape)
        {
            Border outline = JoinSegments(shape.Outline);
            bool joined = outline != shape.Outline;
            Border[] holes = shape.Holes;
            for (int i = 0; i < holes.Length; ++i)
            {
                Border hole = JoinSegments(holes[i]);
                if (hole != holes[i]) joined = true;
                holes[i] = hole;
            }
            if (!joined) return shape;
            return new SimpleShape(outline, holes);
        }
        private static CompoundShape JoinSegments(CompoundShape shape)
        {
            SimpleShape[] shapes = shape.SimpleShapes;
            bool joined = false;
            for (int i = 0; i < shapes.Length; ++i)
            {
                SimpleShape simple = JoinSegments(shapes[i]);
                if (simple != shapes[i]) joined = true;
                shapes[i] = simple;
            }
            if (!joined) return shape;
            return new CompoundShape(shapes);
        }
        private static Border JoinSegments(Border border)
        {
            ICurve2D[] segments = border.Segments;
            double prec = (border.Extent.Width + border.Extent.Height) * 1e-8; // as in Border.Reduce()
            List<ICurve2D> joined = null; // stays null until the first two segments are joined
            ICurve2D last = segments[0];
            for (int i = 1; i < segments.Length; ++i)
            {
                ICurve2D fused = last.GetFused(segments[i], prec);
                // the points are checked as in Border.Reduce: a line that runs back on the one before must not be joined with it
                if (fused != null && (fused.StartPoint | last.StartPoint) < prec && (fused.EndPoint | segments[i].EndPoint) < prec)
                {
                    if (joined == null)
                    {
                        joined = new List<ICurve2D>(segments.Length);
                        for (int j = 0; j < i - 1; ++j) joined.Add(segments[j].Clone());
                    }
                    fused.UserData.CloneFrom(segments[i].UserData);
                    last = fused;
                }
                else
                {
                    if (joined != null) joined.Add(last == segments[i - 1] ? last.Clone() : last);
                    last = segments[i];
                }
            }
            if (joined == null) return border;
            joined.Add(last == segments[segments.Length - 1] ? last.Clone() : last);
            return new Border(joined.ToArray(), false);
        }

        private Path2D MakeSpiral(List<Border> borders)
        {
            // die Ausdehnung von Löchern liefert oft Linien, die aus mehreren Teilstücken
            // zusammengesetzt sind. Diese werden zunächst vereinigt
            for (int i = 0; i < borders.Count; ++i)
            {
                borders[i].Reduce();
            }
#if DEBUG
            DebuggerContainer dc = new DebuggerContainer();
            for (int i = 0; i < borders.Count; ++i)
            {
                dc.Add(borders[i], System.Drawing.Color.Blue, i);
            }
#endif
            bool reverse = counterClock != inbound;
            if (borders.Count == 1)
            {
                return new Path2D(borders[0].Segments, true);
            }
            Border inner = borders[borders.Count - 1];
            Path2D finalpath = null;
            double minerror = double.MaxValue;
            // for (int i = 0; i < inner.Segments.Length; ++i)
            // for (int i = 0; i < borders[0].Segments.Length; ++i) // über die äußeren segmente iterieren
            for (int i = 0; i < inner.Segments.Length; ++i) // über die äußeren segmente iterieren
            {
#if DEBUG
                DebuggerContainer dcfunk = new DebuggerContainer();
#endif
                // Fange mit irgend einem inneren Segment an. (Probieren mit allen, nur bestes verwenden)
                Path2D last = inner.CloneAsPath(i, reverse); // Start mit einer ausgewählten inneren Kurve
                List<ICurve2D> curves = new List<ICurve2D>();
                bool ok = true;
                double error = 0.0;
                ICurve2D lastConnection = null;
                for (int k = borders.Count - 2; k >= 0; --k)
                {   // nach außen gehen
                    ICurve2D startcurve = last.SubCurves[0]; // das ist der Eintritt in die innere Kurve
                    GeoPoint2D m = startcurve.PointAt(0.5); // Mittelpunkt der inneren für Parallelensuche
                    Path2D next = null; // der nächst äußere mit dem richtigen Anfang
                    next = borders[k].CloneAsPath(0, reverse); // gefunden
                    curves.InsertRange(0, last.SubCurves); // innere Kurve schon mal zufügen (vor alles andere)
#if DEBUG
                    dcfunk.Add(last, System.Drawing.Color.Red, i);
#endif
                    ICurve2D connection = last.SubCurves[0].Clone();
                    GeoPoint2DWithParameter[] ips = next.Intersect(connection);
                    double minPar = double.MinValue;
                    double splitAt = 0.0;
                    for (int ii = 0; ii < ips.Length; ii++)
                    {
                        if (ips[ii].par2 < 0.0 && ips[ii].par2 > minPar && ips[ii].par1 >= 0.0 && ips[ii].par1 <= 1.0)
                        {
                            minPar = ips[ii].par2;
                            splitAt = ips[ii].par1;
                        }
                    }
                    if (minPar == double.MinValue && !(connection is Line2D))
                    {   // keinen Rückwärtigen Schnittpunkt gefunden
                        // versuche mit einer Linie
                        connection = new Line2D(last.StartPoint, last.StartPoint + last.StartDirection);
                        // und mache das Gleiche noch einmal
                        ips = next.Intersect(connection);
                        minPar = double.MinValue;
                        splitAt = 0.0;
                        for (int ii = 0; ii < ips.Length; ii++)
                        {
                            if (ips[ii].par2 < 0.0 && ips[ii].par2 > minPar && ips[ii].par1 >= 0.0 && ips[ii].par1 <= 1.0)
                            {
                                minPar = ips[ii].par2;
                                splitAt = ips[ii].par1;
                            }
                        }
                    }
                    if (minPar == double.MinValue)
                    {   // keinen Rückwärtigen Schnittpunkt gefunden
                        // senkrecht auf die nächste Außenkontur gehen
                        splitAt = next.InsidePositionOf(last.StartPoint);
                        connection = new Line2D(next.PointAt(splitAt), last.StartPoint);
                        error += 5 * lineDistance;
                    }
                    else
                    {
                        connection = connection.Trim(minPar, 0.0); // die rückwärtige Verlängerung der Kurve
                        if (connection == null)
                        {   // senkrecht auf die nächste Außenkontur gehen
                            splitAt = next.InsidePositionOf(last.StartPoint);
                            connection = new Line2D(next.PointAt(splitAt), last.StartPoint);
                            error += 5 * lineDistance;
                        }
                    }
                    // jetzt ein Test. ob die neue tangentiale Verlängerung verwendet werden kann:
                    // sie darf nicht nach innen gehen, zumindest nicht die weiter nach innen
                    // liegende border überschneiden. Bei der innersten Border, darf es nicht nach
                    // innen weitergehen, wenn es nur konkave Ecken gibt (Kleeblatt aus drei Halbkreisen)
                    // dann geht halt nix
                    int innerBoredIndex = k + 2;
                    if (innerBoredIndex == borders.Count) innerBoredIndex = k + 1;
                    double[] clipinside = borders[innerBoredIndex].Clip(connection, true);

                    if (clipinside.Length > 1)
                    {   // Die tangentiale Verlängerung geht durch die innere Kontur, das soll sie nicht
                        // denn sie könnte ja durch eine Insel gehen
                        // Lot auf die nächste Außenkontur ersetzt die connection
                        splitAt = next.InsidePositionOf(last.StartPoint);
                        connection = new Line2D(next.PointAt(splitAt), last.StartPoint);
                        error += 5 * lineDistance;// diese Hilfslösung besonders bestrafen
                    }
                    curves.Insert(0, connection);
#if DEBUG
                    dcfunk.Add(connection, System.Drawing.Color.Blue, i);
#endif
                    if (k > 0)
                    {   // die letzte Verbindung nicht zum Fehler zählen, da die letzen entfernten Segemente auch nicht
                        // vom Fehler abgezogen werden.
                        error += connection.Length; // möglichst kurze Verbindungsstücke hinzufügen
                    }
                    // das ist nicht die echte Länge, denn der parameter läuft mit unterschiedlicher Geschwindigkeit
                    if (k == 0)
                    {   // the outermost contour is to be closed for practical purposes: the piece that is cut off at
                        // its end is put in front of it
                        last = StartAt(next, splitAt);
                        if (last != null)
                        {
                            if (spiralMode != ESpiralMode.ContourSpiralClosed)
                            {
                                if (last.SubCurvesCount > 1 && last.SubCurves[0].Length < 2 * lineDistance)
                                {
                                    last.RemoveFirstSegment();
                                    //error -= last.SubCurves[0].Length;
                                }
                            }
                        }
                        else
                        {   // nothing is left of the contour, which should not happen
                            ok = false;
                            break;
                        }
                    }
                    else
                    {
                        if (lastConnection != null)
                        {
                            double md = Math.Min(Math.Abs(last.MinDistance(connection.StartPoint)),
                                Math.Abs(lastConnection.MinDistance(connection.StartPoint)));
                            error += 5 * md;
                        }
                        // The whole next contour, starting where the connection meets it. Its end is left out when it
                        // is short enough, see below.
                        Path2D splpath = StartAt(next, splitAt);
                        if (splpath == null)
                        {   // nothing is left of the contour, which should not happen
                            ok = false;
                            break;
                        }
                        // Everything at the beginning of the next contour that lies in a slot around the connection can be
                        // left out. The last segment stays in any case: a contour that lies in the slot as a whole would
                        // otherwise be a path without segments, which has no point to connect the next contour to.
                        Border lh = Border.MakeLongHole(connection, lineDistance * 1.0001);
                        double[] cc = lh.Clip(splpath.SubCurves[0], false);
                        while (cc.Length == 0 && splpath.SubCurvesCount > 1)
                        {
                            error -= splpath.SubCurves[0].Length; // the curves that are saved count in favour of this start
#if DEBUG
                            dcfunk.Add(splpath.SubCurves[0], System.Drawing.Color.Green, i);
#endif
                            splpath.RemoveFirstSegment();
                            cc = lh.Clip(splpath.SubCurves[0], false);
                        }
                        last = splpath;
                        //double dbg3 = Math.Abs(GeoVector2D.Area(connection.StartDirection.Normalized, last.EndDirection.Normalized));
                        //error += dbg3 * lineDistance;
                    }
                    lastConnection = connection;
                }
                if (ok && error < minerror)
                {   // nur die beste verwenden (verschiedene Anfangskurven, also wo setzt die Spirale an)
                    curves.InsertRange(0, last.SubCurves);
#if DEBUG
                    dcfunk.Add(last, System.Drawing.Color.Red, i);
#endif
                    finalpath = new Path2D(curves.ToArray(), true);
                    minerror = error;
                }
#if DEBUG
                else if (ok)
                {
                    curves.InsertRange(0, last.SubCurves);
                    Path2D debugpath = new Path2D(curves.ToArray(), true);
                }
#endif
            }
            if (minerror < borders.Count * lineDistance * 100)
            {
                return finalpath;
            }
            else
            {   // das Ergebnis ist zu schlecht, zu viel ist abgeschnitten
                return null;
            }
        }

        /// <summary>
        /// Returns the closed path of a contour as a path that starts and ends at the given position: the part behind
        /// the position followed by the part before it.
        /// </summary>
        /// <remarks>
        /// <see cref="Path2D.Split(double)"/> returns a single path for a position of exactly 0 or 1, but two for a position
        /// next to it, one of which has no segments when the position is closer than 1e-6 of a segment to the start or to
        /// the end of the path (<c>Path2D.Trim</c> leaves out such a piece). A path without segments has no start point,
        /// so combining the two parts threw an <see cref="IndexOutOfRangeException"/>. This happens when the connection to
        /// the next contour meets it where it starts, for example at the corner of the contour that is closest to the
        /// start of the inner contour. The contour starts at the position then, and is returned as it is.
        /// </remarks>
        /// <returns>The path, or null when nothing is left of it</returns>
        private static Path2D StartAt(Path2D closed, double position)
        {
            ICurve2D[] splitted = closed.Split(position);
            List<ICurve2D> parts = new List<ICurve2D>(2);
            for (int i = splitted.Length - 1; i >= 0; --i)
            {   // the part behind the position first
                if (splitted[i] is Path2D part && part.SubCurvesCount == 0) continue;
                if (splitted[i] != null) parts.Add(splitted[i]);
            }
            if (parts.Count == 0) return null;
            if (parts.Count == 1 && parts[0] is Path2D whole) return whole;
            Path2D res = new Path2D(parts.ToArray());
            res.Flatten();
            return res;
        }

        private int FindIndexOfParallelSegment(ICurve2D outerSegment, Border innerBorder)
        {
            int ind = FindSegmentIndex(outerSegment);
            for (int i = 0; i < innerBorder.Count; ++i)
            {
                // suche das erste segment mit größerem index
                int ind1 = FindSegmentIndex(innerBorder[i]);
                if (ind1 >= ind) return i;
            }
            return 0;
        }

        private int FindSegmentIndex(ICurve2D segment)
        {
            if (segment.UserData.ContainsData("CADability.Border.Index"))
            {
                return (int)segment.UserData.GetData("CADability.Border.Index");
            }
            if (segment.UserData.ContainsData("CADability.Border.Successor"))
            {
                return FindSegmentIndex((ICurve2D)segment.UserData.GetData("CADability.Border.Successor"));
            }
            if (segment.UserData.ContainsData("CADability.Border.Predecessor"))
            {
                return FindSegmentIndex((ICurve2D)segment.UserData.GetData("CADability.Border.Predecessor"));
            }
            return -1;
        }
        /// <summary>
        /// This method is used by a <see cref="Hatch"/> object to calculate its contents. It generates a
        /// set of contours parallel to the border of the shape according to <see cref="LineDistance"/>,
        /// <see cref="FirstDistance"/>, <see cref="HoleMode"/> and <see cref="SpiralMode"/>. The contours
        /// are projected into the 3D world by the given plane.
        /// </summary>
        /// <param name="shape">shape of the hatch object</param>
        /// <param name="plane">local plane of the hatch object</param>
        /// <returns></returns>
        public override GeoObjectList GenerateContent(CompoundShape shape, Plane plane)
        {
            GeoObjectList res = new GeoObjectList();
            BoundingRect ext = shape.GetExtent();
            // Without a positive line distance the shape never shrinks to nothing, and with one that is tiny compared
            // to the shape there is no end in sight: such a hatch is not drawn. The round spiral reaches from the
            // center to the corners, the contours only to the middle of the narrow side.
            if (!(lineDistance > 0.0)) return res;
            double contours = spiralMode == ESpiralMode.RoundSpiral
                ? Math.Sqrt(ext.Width * ext.Width + ext.Height * ext.Height) / 2.0 / lineDistance
                : Math.Min(ext.Width, ext.Height) / 2.0 / lineDistance;
            if (contours > MaxContours) return res;
            if (firstDistance <= 0.0) firstDistance = lineDistance;
            CompoundShape shrunk = shape.Clone();
            shrunk.Approximate(false, Settings.GlobalSettings.GetDoubleValue("Approximate.Precision", 0.01));
            shrunk.IndexSegments();
            if (this.spiralMode == ESpiralMode.ContourSpiral || spiralMode == ESpiralMode.ContourSpiralClosed)
            {
                List<List<Border>> borderlists = new List<List<Border>>();
                if (holeMode != EHoleMode.skip)
                {   // Löcher umfahren
                    for (int i = 0; i < shrunk.SimpleShapes.Length; ++i)
                    {
                        CompoundShape cs = shrunk.SimpleShapes[i].Shrink(firstDistance);
                        for (int j = 0; j < cs.SimpleShapes.Length; ++j)
                        {
                            borderlists.AddRange(GenerateBorderLists(cs.SimpleShapes[j]));
                        }
                    }
                }
                else
                {   // Löcher überspringen
                    for (int i = 0; i < shrunk.SimpleShapes.Length; ++i)
                    {
                        SimpleShape ss = new SimpleShape(shrunk.SimpleShapes[i].Outline); // ohne Loch
                        CompoundShape cs = ss.Shrink(-firstDistance);
                        for (int j = 0; j < cs.SimpleShapes.Length; ++j)
                        {
                            borderlists.AddRange(GenerateBorderLists(cs.SimpleShapes[j]));
                        }
                    }
                }
                List<ICurve2D> finalCurves = new List<ICurve2D>();
                //if (hasHoles && !inbound && holeMode != EHoleMode.skip)
                //{   // von außen nach innen und Löcher umfahren
                //    CompoundShape cs = shrunk.Shrink(firstDistance);
                //    for (int i = 0; i < cs.SimpleShapes.Length; ++i)
                //    {
                //        for (int j = 0; j < cs.SimpleShapes[i].NumHoles; ++j)
                //        {
                //            Path2D p2d = cs.SimpleShapes[i].Hole(j).AsPath();
                //            if (!counterClock) p2d.Reverse();
                //            finalCurves.Add(p2d);
                //        }
                //    }
                //}
                for (int i = 0; i < borderlists.Count; ++i)
                {
                    Path2D spiral = MakeSpiral(borderlists[i]);
                    if (spiral != null)
                    {
                        if (!inbound) spiral.Reverse();
#if DEBUG
                        DebuggerContainer dc = new DebuggerContainer();
                        dc.Add(spiral);
#endif
                        if (holeMode == EHoleMode.skip)
                        {
                            CompoundShape cs = shrunk.Shrink(firstDistance - 2.0 * Precision.eps);
                            double[] clppnts = cs.Clip(spiral, true);
                            for (int k = 0; k < clppnts.Length; k += 2)
                            {
                                if (clppnts[k] < clppnts[k + 1])
                                {
                                    ICurve2D c2d = spiral.Trim(clppnts[k], clppnts[k + 1]);
                                    finalCurves.Add(c2d);
                                }
                            }
                        }
                        else
                        {
                            finalCurves.Add(spiral);
                        }
                    }
                    else
                    {   // das Bilden der Spirale hat nicht geklappt, einfach alle Kurven zufügen
                        for (int j = 0; j < borderlists[i].Count; ++j)
                        {
                            spiral = borderlists[i][j].AsPath();
                            if (holeMode == EHoleMode.skip)
                            {
                                CompoundShape cs = shrunk.Shrink(firstDistance - 2.0 * Precision.eps);
                                double[] clppnts = cs.Clip(spiral, true);
                                for (int k = 0; k < clppnts.Length; k += 2)
                                {
                                    if (clppnts[k] < clppnts[k + 1])
                                    {
                                        ICurve2D c2d = spiral.Trim(clppnts[k], clppnts[k + 1]);
                                        finalCurves.Add(c2d);
                                    }
                                }
                            }
                            else
                            {
                                finalCurves.Add(spiral);
                            }
                        }
                    }
                }
                if (inbound && holeMode == EHoleMode.both)
                {   // von außen nach innen und Löcher überspringen aund umfahren
                    // d.h. eine Parallellkontur der Löcher zusätzlich zufügen
                    CompoundShape cs = shrunk.Shrink(firstDistance);
                    for (int i = 0; i < cs.SimpleShapes.Length; ++i)
                    {
                        for (int j = 0; j < cs.SimpleShapes[i].NumHoles; ++j)
                        {
                            Path2D p2d = cs.SimpleShapes[i].Hole(j).AsPath();
                            if (!counterClock) p2d.Reverse();
                            finalCurves.Add(p2d);
                        }
                    }
                }
                for (int i = 0; i < finalCurves.Count; ++i)
                {
                    IGeoObject go = finalCurves[i].MakeGeoObject(plane);
                    if (go != null)
                    {
                        ILineWidth lw = go as ILineWidth;
                        if (lw != null) lw.LineWidth = lineWidth;
                        ILinePattern lp = go as ILinePattern;
                        if (lp != null) lp.LinePattern = linePattern;
                        IColorDef cd = go as IColorDef;
                        if (cd != null) cd.ColorDef = colorDef;
                    }
                    res.Add(go);
                }
            }
            else if (this.spiralMode == ESpiralMode.Parallel)
            {
                shrunk = shrunk.Shrink(firstDistance);
                int dbg = 0;
                while (!shrunk.Empty)
                {
                    ++dbg;
                    // Each contour is drawn and the next one made with the pieces of a line joined to one line, see JoinSegments
                    shrunk = JoinSegments(shrunk);
                    // wenn man hier sortieren will (Nürnberger):
                    // zunächst alle Borders sammeln, der Größe nach sortieren, vom größten beginnend
                    // alle herausnehmen, die im nächstgrößeren enthalten sind. Diesen Vorgang fortsetzen, bis die Menge leer ist
                    // SortedSet: mit Min bekommt man das erste, ExceptWith ist Subtract
                    foreach (SimpleShape ss in shrunk.SimpleShapes)
                    {
                        Path2D p2d = ss.Outline.AsPath().Clone() as Path2D;
                        if (!counterClock) p2d.Reverse();
                        IGeoObject go = p2d.MakeGeoObject(plane);
                        if (go != null)
                        {
                            ILineWidth lw = go as ILineWidth;
                            if (lw != null) lw.LineWidth = lineWidth;
                            ILinePattern lp = go as ILinePattern;
                            if (lp != null) lp.LinePattern = linePattern;
                            IColorDef cd = go as IColorDef;
                            if (cd != null) cd.ColorDef = colorDef;
                        }
                        res.Add(go);
                        foreach (Border b in ss.Holes)
                        {
                            p2d = b.AsPath().Clone() as Path2D; // was ist mit der Richtung der Löcher?
                            go = p2d.MakeGeoObject(plane);
                            if (go != null)
                            {
                                ILineWidth lw = go as ILineWidth;
                                if (lw != null) lw.LineWidth = lineWidth;
                                ILinePattern lp = go as ILinePattern;
                                if (lp != null) lp.LinePattern = linePattern;
                                IColorDef cd = go as IColorDef;
                                if (cd != null) cd.ColorDef = colorDef;
                            }
                            res.Add(go);
                        }
                    }
                    shrunk = shrunk.Shrink(lineDistance);
                    // if (dbg > 100) break;
                }
                if (!inbound) res.Reverse();
            }
            else if (this.spiralMode == ESpiralMode.RoundSpiral)
            {
                double radius = Math.Sqrt(ext.Width * ext.Width / 4 + ext.Height * ext.Height / 4);
                int n = (int)Math.Ceiling(radius / lineDistance) + 1;
                BSpline2D b2d = BSpline2D.MakeSpiral(ext.GetCenter(), lineDistance, n);
                if (counterClock == inbound)
                {
                    ModOp2D m = ModOp2D.Fit(new GeoPoint2D[] { ext.GetLowerLeft(), ext.GetLowerRight(), ext.GetCenter() }, new GeoPoint2D[] { ext.GetLowerRight(), ext.GetLowerLeft(), ext.GetCenter() }, false);
                    b2d = b2d.GetModified(m) as BSpline2D;
                }
                if (inbound) b2d.Reverse();
                CompoundShape cs = shrunk.Shrink(firstDistance);
                List<ICurve2D> finalCurves = new List<ICurve2D>();
                double[] clppnts = cs.Clip(b2d, true);
#if DEBUG
                DebuggerContainer dc = new DebuggerContainer();
                dc.Add(b2d);
                for (int k = 0; k < clppnts.Length; ++k)
                {
                    Point pnt = Point.Construct();
                    pnt.Location = new GeoPoint(b2d.PointAt(clppnts[k]));
                    pnt.Symbol = PointSymbol.Cross;
                    dc.Add(pnt);
                }
#endif
                for (int k = 0; k < clppnts.Length; k += 2)
                {
                    if (clppnts[k + 1] - clppnts[k] > 1e-8)
                    {
                        ICurve2D c2d = b2d.Trim(clppnts[k], clppnts[k + 1]);
                        finalCurves.Add(c2d);
                    }
                }
                for (int i = 0; i < finalCurves.Count; ++i)
                {
                    IGeoObject go = finalCurves[i].MakeGeoObject(plane);
                    if (go != null)
                    {
                        ILineWidth lw = go as ILineWidth;
                        if (lw != null) lw.LineWidth = lineWidth;
                        ILinePattern lp = go as ILinePattern;
                        if (lp != null) lp.LinePattern = linePattern;
                        IColorDef cd = go as IColorDef;
                        if (cd != null) cd.ColorDef = colorDef;
                    }
                    res.Add(go);
                }
            }
            return res;
        }
        /// <inheritdoc/>
        public override IPropertyEntry GetPropertyEntry()
        {
            return null;
        }
        /// <inheritdoc/>
        public override HatchStyle Clone()
        {
            HatchStyleContour res = new HatchStyleContour();
            res.Name = base.Name;
            res.lineDistance = lineDistance;
            res.firstDistance = firstDistance;
            res.holeMode = holeMode;
            res.lineWidth = lineWidth;
            res.linePattern = linePattern;
            res.colorDef = colorDef;
            res.spiralMode = spiralMode;
            res.counterClock = counterClock;
            res.inbound = inbound;
            return res;
        }
        #region IPropertyEntry Members
        /// <inheritdoc/>
        public override IPropertyEntry[] SubItems
        {
            get
            {
                if (subItems == null)
                {
                    subItems = new IPropertyEntry[9];

                    LengthProperty lp = new LengthProperty(Frame, "HatchStyleContour.LineDistance");
                    lp.OnGetValue = () => lineDistance;
                    lp.OnSetValue = l => lineDistance = l;
                    lp.Refresh();
                    lp.ShowMouseButton = false;
                    subItems[0] = lp;

                    LengthProperty fd = new LengthProperty(Frame, "HatchStyleContour.FirstDistance");
                    fd.OnGetValue = () => firstDistance;
                    fd.OnSetValue = l => firstDistance = l;
                    fd.Refresh();
                    fd.ShowMouseButton = false;
                    subItems[1] = fd;

                    MultipleChoiceProperty eh = new MultipleChoiceProperty("HatchStyleContour.ExcludeHoles", (int)holeMode);
                    eh.ValueChangedEvent += ExcludeHolesValueChanged;
                    subItems[2] = eh;

                    MultipleChoiceProperty sm = new MultipleChoiceProperty("HatchStyleContour.SpiralMode", (int)spiralMode);
                    sm.ValueChangedEvent += SpiralModeValueChanged;
                    subItems[3] = sm;

                    BooleanProperty cc = new BooleanProperty("HatchStyleContour.CounterClock", "HatchStyleContour.CounterClock.Values");
                    cc.GetBooleanEvent += OnGetCounterClock;
                    cc.SetBooleanEvent += OnSetCounterClock;
                    cc.Refresh();
                    subItems[4] = cc;

                    BooleanProperty ib = new BooleanProperty("HatchStyleContour.Inbound", "HatchStyleContour.Inbound.Values");
                    ib.GetBooleanEvent += OnGetInbound;
                    ib.SetBooleanEvent += OnSetInbound;
                    ib.Refresh();
                    subItems[5] = ib;

                    Project pr = Frame.Project;
                    LineWidthSelectionProperty lws = new LineWidthSelectionProperty("HatchStyleLines.LineWidth", pr.LineWidthList, this.lineWidth);
                    lws.LineWidthChangedEvent += OnLineWidthChanged;
                    subItems[6] = lws;

                    LinePatternSelectionProperty lps = new LinePatternSelectionProperty("HatchStyleLines.LinePattern", pr.LinePatternList, this.linePattern);
                    lps.LinePatternChangedEvent += OnLinePatternChanged;
                    subItems[7] = lps;

                    ColorSelectionProperty csp = new ColorSelectionProperty("HatchStyleLines.Color", pr.ColorList, colorDef, ColorList.StaticFlags.allowUndefined);
                    csp.ShowAllowUndefinedGray = false;
                    csp.ColorDefChangedEvent += OnColorDefChanged;
                    subItems[8] = csp;

                }
                return subItems;
            }
        }

        void ExcludeHolesValueChanged(object sender, object NewValue)
        {
            holeMode = (EHoleMode)(sender as MultipleChoiceProperty).CurrentIndex;
        }
        void SpiralModeValueChanged(object sender, object NewValue)
        {
            spiralMode = (ESpiralMode)(sender as MultipleChoiceProperty).CurrentIndex;
        }
        /// <inheritdoc/>
        public override void Removed(IPropertyPage pp)
        {
            subItems = null;
            base.Removed(pp);
        }

        #endregion
        internal override void Update(bool addMissingToList)
        {
            if (Parent != null && Parent.Owner != null)
            {
                ColorList cl = Parent.Owner.ColorList;
                if (cl != null && colorDef != null)
                {
                    ColorDef cd = cl.Find(colorDef.Name);
                    if (cd != null)
                        colorDef = cd;
                    else if (addMissingToList)
                        cl.Add(colorDef);
                }
                LineWidthList ll = Parent.Owner.LineWidthList;
                if (ll != null && lineWidth != null)
                {
                    LineWidth lw = ll.Find(lineWidth.Name);
                    if (lw != null)
                        lineWidth = lw;
                    else if (addMissingToList)
                        ll.Add(lineWidth);
                }
                LinePatternList pl = Parent.Owner.LinePatternList;
                if (pl != null && linePattern != null)
                {
                    LinePattern lw = pl.Find(linePattern.Name);
                    if (lw != null)
                        linePattern = lw;
                    else if (addMissingToList)
                        pl.Add(linePattern);
                }
            }
        }
        #region ISerializable Members
        /// <summary>
        /// Constructor required by deserialization
        /// </summary>
        /// <param name="info">SerializationInfo</param>
        /// <param name="context">StreamingContext</param>
        protected HatchStyleContour(SerializationInfo info, StreamingContext context)
            : base(info, context)
        {
            lineDistance = (double)info.GetValue("LineDistance", typeof(double));
            firstDistance = (double)info.GetValue("FirstDistance", typeof(double));
            object o = info.GetValue("ExcludeHoles", typeof(object));
            if (o is bool)
            {
                if ((bool)o) holeMode = EHoleMode.circumscribe;
                else holeMode = EHoleMode.skip;
            }
            else if (o is EHoleMode) holeMode = (EHoleMode)o;
            else holeMode = EHoleMode.circumscribe;
            try
            {
                spiralMode = (ESpiralMode)info.GetValue("SpiralMode", typeof(ESpiralMode));
            }
            catch (SerializationException)
            {
                bool spiralFilling = (bool)info.GetValue("SpiralFilling", typeof(bool));
                if (spiralFilling) spiralMode = ESpiralMode.ContourSpiral;
                else spiralMode = ESpiralMode.Parallel;
            }
            try
            {
                counterClock = (bool)info.GetValue("CounterClock", typeof(bool));
                inbound = (bool)info.GetValue("Inbound", typeof(bool));
            }
            catch (SerializationException)
            {
                counterClock = true;
                inbound = true;
            }
            colorDef = ColorDef.Read("ColorDef", info, context);
            lineWidth = LineWidth.Read("LineWidth", info, context);
            linePattern = LinePattern.Read("LinePattern", info, context);
        }
        void ISerializable.GetObjectData(SerializationInfo info, StreamingContext context)
        {
            base.GetObjectData(info, context);
            info.AddValue("LineDistance", lineDistance);
            info.AddValue("FirstDistance", firstDistance);
            info.AddValue("ExcludeHoles", holeMode);
            info.AddValue("SpiralMode", spiralMode);
            info.AddValue("CounterClock", counterClock);
            info.AddValue("Inbound", inbound);
            info.AddValue("ColorDef", colorDef);
            info.AddValue("LineWidth", lineWidth);
            info.AddValue("LinePattern", linePattern);
        }

        #endregion
        private bool OnGetCounterClock()
        {
            return counterClock;
        }
        private void OnSetCounterClock(bool val)
        {
            counterClock = val;
        }
        private bool OnGetInbound()
        {
            return inbound;
        }
        private void OnSetInbound(bool val)
        {
            inbound = val;
        }
        private void OnLineWidthChanged(LineWidth selected)
        {
            lineWidth = selected;
        }
        private void OnLinePatternChanged(LinePattern selected)
        {
            linePattern = selected;
        }
        private void OnColorDefChanged(ColorDef selected)
        {
            colorDef = selected;
        }
    }
}
