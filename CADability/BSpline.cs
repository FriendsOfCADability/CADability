using CADability.Attribute;
using CADability.Curve2D;
using CADability.Substitutes;
using CADability.UserInterface;
using MathNet.Numerics.LinearAlgebra.Double;
using System;
using System.Collections.Generic;
using System.Drawing;
using Point = System.Drawing.Point;
using System.Linq;
using System.Runtime.Serialization;
using System.Threading;

namespace CADability.GeoObject
{

    /// <summary>
    /// Exception thrown when a B-spline computation fails. Currently only used by internal 2d spline computations; the
    /// public methods of <see cref="BSpline"/> report failure by returning false instead.
    /// </summary>
    public class BSplineException : ApplicationException
    {
        /// <summary>
        /// Creates the exception with a message.
        /// </summary>
        /// <param name="msg">Description of the failure</param>
        public BSplineException(string msg)
            : base(msg)
        {
        }
    }

    /* NURBS aus OpenCascade übernehmen:
     * BSplCLib::D0 in BSplCLib_CurveComputation.gxx ist die gesuchte Funktion. Verzeichnis C:\OpenCASCADE5.2\ros\inc
     * in C:\OpenCASCADE5.2\ros\src\BSplCLib befinden sich offensichtlich die wichtigen Unterfunktionen
     */

    /// <summary>
    /// A BSpline is a smooth curve defined by a set of control points. It is implemented as a NURBS - non uniform rational b-spline.
    /// </summary>
    [Serializable]
    public class BSpline : IGeoObjectImpl, IColorDef, ILineWidth, ILinePattern, ISerializable, ICurve, IExplicitPCurve3D, IExportStep
    {
        // im folgenden die wesentlichen Daten zur Darstellung:
        private GeoPoint[] poles; // die Kontrollpunkte, deren Anzahl bestimmt die Größe der anderen Arrays
        private double[] weights; // kann leer sein oder genausogroß wie poles (letzerer Fall ist rational)
        private double[] knots; // die Knotenwerte (für non uniform)
        private int[] multiplicities; // wie oft wird jeder Knotenwert verwendet
        // die Summe der multiplicities ist (Anzahl poles)-degree-1 (offen) bzw.
        // die Summe der multiplicities ohne die letzte ist (Anzahl poles) (geschlossen)
        internal int degree; // Grad (muss private sein, nur zum Debuggen internal gemacht)
        private bool periodic; // geschlossen
        private double startParam; // geht hier los
        private double endParam; // und endet da
        // im folgenden die erzeugenden Daten, die aber nicht vorhanden sein müssen
        // wenn vorhanden, werden sie trotzdem mit abgespeichert.
        private int maxDegree; // diese Angabe soll beim Erzeugen aus den Punkten verwendet werden
        // Im 3d-Fall handelt es sich um eine Kurve, die nicht (notwendig) in einer Ebene liegt.
        private GeoPoint[] throughPoints3d; // geht durch diese Punkte
        private GeoVector[] direction3D; // hat optional diese Richtungen
        private double[] throughPointsParam; // die Parameter der throughPoints3d
        // alternativ dazu liegen alle Punkte in einer Ebene
        // TODO: wieder wegmachen, wozu eigentlich?
        // Plane hat eine Methode aus vielen Punkten die Ebene zu finden
        private Plane? plane; // liegt in dieser Ebene, wenn spezifiziert
        private WeakReference explicitPCurve3D;
        // NurbsHelper Daten
        private bool nurbsHelper;
        // nur eine der 4 folgenden Variablen ist gültig, wenn nurbsHelper true ist (sonst keine)
        // es ist allemal günstiger diese 4 zu halten als alles auf 3d und homogen zu rechnen
        private Nurbs<GeoPoint, GeoPointPole> nubs3d;
        private Nurbs<GeoPointH, GeoPointHPole> nurbs3d;
        private Nurbs<GeoPoint2D, GeoPoint2DPole> nubs2d;
        private Nurbs<GeoPoint2DH, GeoPoint2DHPole> nurbs2d;
        private GeoPoint[] interpol; // Interpolation mit einer gewissen Genauigkeit
        private GeoVector[] interdir; // Interpolation mit einer gewissen Genauigkeit
        private double[] interparam; // die Parameter zur Interpolation
        private BoundingBox extent;
        private double length = double.MinValue; // cached arc length, see ICurve.Length
        private TetraederHull tetraederHull;
        private BSpline2D inOwnPlane; // see ICurve.PositionOf(GeoPoint)
        private GeoPoint[] approximation; // Interpolation mit der Genauigkeit der Auflösung
        private double approxPrecision; // Genauigkeit zu approximation
        private readonly object lockApproximationRecalc = new object();
        private readonly object planeLock = new object();
        private readonly object bSplineLock = new object();
        private WeakReference extrema;
        private GeoPoint[] GetCashedApproximation(double precision)
        {
            lock (lockApproximationRecalc)
            {
                if (((precision > 0) && (approxPrecision > precision)) || approximation == null)
                {
                    approxPrecision = precision;
                    ICurve cv = (this as ICurve).Approximate(true, precision);
                    if (cv is Path)
                    {
                        Path path = (cv as Path);
                        approximation = new GeoPoint[path.CurveCount + 1];
                        for (int i = 0; i < path.CurveCount; ++i)
                        {
                            approximation[i] = path.Curve(i).StartPoint;
                        }
                        approximation[path.CurveCount] = path.Curve(path.CurveCount - 1).EndPoint;
                    }
                    else if (cv is Polyline)
                    {
                        approximation = (cv as Polyline).Vertices;
                    }
                    else if (cv is Line)
                    {
                        approximation = new GeoPoint[2];
                        approximation[0] = cv.StartPoint;
                        approximation[1] = cv.EndPoint;
                    }
                    else
                    {
                        throw new ApplicationException("internal error BSpline.GetApproximation");
                    }
                }
                return approximation;
            }
        }

        /// <summary>
        /// Returns copies of the defining data of this spline with a flat knot vector: each knot is repeated according to its
        /// multiplicity, as e.g. OpenGL evaluators and <see cref="NurbsSurface"/> expect it. See
        /// <see cref="GetData(out int, out GeoPoint[], out double[], out double[], out int[])"/> for the form with separate
        /// multiplicities.
        /// </summary>
        /// <param name="poles">The control points</param>
        /// <param name="weights">The weight of each control point, all 1.0 for a non-rational spline</param>
        /// <param name="knots">The flat knot vector; its length is the number of poles + <paramref name="degree"/> + 1</param>
        /// <param name="degree">The degree of the spline</param>
        public void GetData(out GeoPoint[] poles, out double[] weights, out double[] knots, out int degree)
        {   // nur intern für OpenGL Test
            poles = (GeoPoint[])this.poles.Clone();
            weights = (double[])this.weights.Clone();
            List<double> lknots = new List<double>();
            for (int i = 0; i < multiplicities.Length; ++i)
            {
                for (int j = 0; j < multiplicities[i]; ++j)
                {
                    lknots.Add(this.knots[i]);
                }
            }
            knots = lknots.ToArray();
            degree = this.degree;
        }
        /// <summary>
        /// true if all poles coincide, i.e. the spline degenerates to a single point.
        /// </summary>
        public bool IsSingular
        {
            get
            {
                for (int i = 1; i < poles.Length; ++i)
                {
                    if (!Precision.IsEqual(poles[0], poles[i])) return false;
                }
                return true;
            }
        }
        /// <summary>
        /// True, when all poles lie in <paramref name="pln"/> up to rounding errors, relative to the extent of the poles.
        /// </summary>
        private bool PolesLieIn(Plane pln)
        {
            BoundingBox ext = BoundingBox.Empty;
            for (int i = 0; i < poles.Length; ++i) ext.MinMax(poles[i]);
            double tolerance = ext.Size * 1e-10;
            for (int i = 0; i < poles.Length; ++i)
            {
                if (Math.Abs(pln.Distance(poles[i])) > tolerance) return false;
            }
            return true;
        }
        private void MakeNurbsHelper()
        {
            lock (bSplineLock)
            {
                if (nurbsHelper) return; // has already been calculated
                // Only one of the four helpers is built below, and the evaluation takes the first one it finds (the 2d
                // ones first). A helper kept from before - Changing(this, true) keeps them for FromNurbs - would then
                // be evaluated in the plane of the new poles: when the new poles are evaluated in 3d (see PolesLieIn
                // below), a stale nurbs2d of the trimmed curve, given in the 2d system of the old plane, was used,
                // and the trimmed curve was off by up to 1e-4 (the plane of almost collinear poles tilts).
                nubs2d = null;
                nurbs2d = null;
                nubs3d = null;
                nurbs3d = null;
                // Knotenliste ist von allem anderen unabhängig
                if (periodic)
                {   // folgendes wurde notwendig wg. "Ele_matrice.stp". Dort gibt es Splines vom Grad 9 und periodic
                    // denen ein Pol fehlt. Aber durch zufügen des ersten Pols werden Sie nicht ganz richtig.
                    int msum = 0;
                    for (int i = 0; i < multiplicities.Length; i++)
                    {
                        msum += multiplicities[i];
                    }
                    while (msum - degree - 1 < poles.Length)
                    {
                        if (multiplicities[0] < multiplicities[multiplicities.Length - 1])
                        {
                            ++multiplicities[0];
                        }
                        else
                        {
                            ++multiplicities[multiplicities.Length - 1];
                        }
                        ++msum;
                    }
                    if (msum - degree - 1 < poles.Length)
                    {
                        List<GeoPoint> lpoles = new List<GeoPoint>(poles);
                        lpoles.Add(poles[0]);
                        poles = lpoles.ToArray();
                        if (weights != null)
                        {
                            List<double> lweights = new List<double>(weights);
                            lweights.Add(weights[0]);
                            weights = lweights.ToArray();
                        }
                    }
                }
                List<double> knotslist = new List<double>();
                for (int i = 0; i < knots.Length; ++i)
                {
                    for (int j = 0; j < multiplicities[i]; ++j)
                    {
                        knotslist.Add(knots[i]);
                    }
                }
                if (periodic && poles.Length > 2)
                {
                    double dknot = knots[knots.Length - 1] - knots[0];
                    // letztlich ist es komisch, dass zwei knoten vornedran müssen
                    //for (int i = 0; i < 1; ++i) //
                    //{
                    //    knotslist.Insert(0, knotslist[knotslist.Count - degree - i] - dknot);
                    //}
                    //for (int i = 0; i < 2 * degree - 2; ++i)
                    //{
                    //    knotslist.Add(knotslist[2 * (degree - 1) + i] + dknot);
                    //}
                    // neue Idee:
                    // 1. es werden immer "degree" poles hinten angehängt
                    // 2. der 1. Knoten muss immer degree+1 mal vorkommen ( siehe STEP/piece0: dort sind alle Knoten 4-fach
                    //    bei degree=5 und FindSpan muss immer eine Stelle finden, an der es gerade wechselt
                    // 3. es werden soviele Knoten hinten angehängt, dass "knotslist.Length-degree-1 ==  poles.length" gilt
                    //for (int i = 0; i < 1; ++i) //
                    //{
                    //    knotslist.Insert(0, knotslist[knotslist.Count - degree - i] - dknot);
                    //}
                    int secondknotindex = multiplicities[0];
                    for (int i = 0; i <= degree - multiplicities[0]; ++i)
                    {
                        knotslist.Insert(0, knotslist[knotslist.Count - degree - i] - dknot);
                        ++secondknotindex;
                    }
                    while (knotslist.Count - degree - 1 < poles.Length + degree)
                    {
                        knotslist.Add(knotslist[secondknotindex] + dknot);
                        ++secondknotindex;
                    }
                }
                // PlanarState.UnderDetermined makes sometimes problems
                PlanarState planarState = (this as ICurve).GetPlanarState();
                bool evaluateIn2d = planarState == PlanarState.Planar || planarState == PlanarState.UnderDetermined;
                if (evaluateIn2d)
                {
                    if (planarState == PlanarState.UnderDetermined)
                    {
                        if (plane == null) plane = getPlane();
                        //GeoVector nrm = poles[poles.Length - 1] - poles[0];
                        //if (nrm.IsNullVector()) nrm = poles[poles.Length - 2] - poles[0];
                        //Plane tmp = new Plane(poles[0], nrm);
                        //this.plane = new Plane(tmp.Location, tmp.DirectionX, tmp.Normal);
                    }
                    // A curve counts as planar when its poles are within Precision.eps of a plane, but evaluating it in
                    // that plane moves every point by up to that distance, while PointAtParam returns the unprojected
                    // poles at the ends: the curve would jump there. So only a curve which really lies in the plane is
                    // evaluated in 2d. Periodic splines are padded differently in 3d and keep the 2d evaluation.
                    if (!periodic && plane.HasValue && !PolesLieIn(plane.Value)) evaluateIn2d = false;
                }
                if (evaluateIn2d)
                {   // really a 2d spline, only placed in space
                    if (weights == null)
                    {
                        GeoPoint2D[] npoles;
                        if (periodic)
                        {
                            npoles = new GeoPoint2D[poles.Length + degree];
                            for (int i = 0; i < poles.Length; ++i)
                            {
                                npoles[i] = plane.Value.Project(poles[i]);
                            }
                            for (int i = 0; i < degree; ++i)
                            {
                                npoles[poles.Length + i] = plane.Value.Project(poles[i]);
                            }

                        }
                        else
                        {
                            npoles = new GeoPoint2D[poles.Length];
                            for (int i = 0; i < poles.Length; ++i)
                            {
                                npoles[i] = plane.Value.Project(poles[i]);
                            }
                        }
                        this.nubs2d = new Nurbs<GeoPoint2D, GeoPoint2DPole>(degree, npoles, knotslist.ToArray());
                        nubs2d.InitDeriv1();
                    }
                    else
                    {
                        GeoPoint2DH[] npoles;
                        if (plane == null) plane = getPlane();
                        if (periodic && poles.Length > 2)
                        {
                            npoles = new GeoPoint2DH[poles.Length + degree];
                            for (int i = 0; i < poles.Length; ++i)
                            {
                                npoles[i] = new GeoPoint2DH(plane.Value.Project(poles[i]), weights[i]);
                            }
                            for (int i = 0; i < degree; ++i)
                            {
                                npoles[poles.Length + i] = new GeoPoint2DH(plane.Value.Project(poles[i]), weights[i]);
                            }
                        }
                        else
                        {
                            npoles = new GeoPoint2DH[poles.Length];
                            for (int i = 0; i < poles.Length; ++i)
                            {
                                npoles[i] = new GeoPoint2DH(plane.Value.Project(poles[i]), weights[i]);
                            }
                        }
                        this.nurbs2d = new Nurbs<GeoPoint2DH, GeoPoint2DHPole>(degree, npoles, knotslist.ToArray());
                        //int dbg = nurbs2d.CurveKnotIns(knotslist[0], degree, out double[] newkn, out GeoPoint2DH[] newpo);
                        nurbs2d.InitDeriv1();
                    }
                }
                else
                {   // echte 3d Kurve
                    if (weights == null)
                    {
                        GeoPoint[] npoles;
                        if (periodic && poles.Length > 2)
                        {
                            npoles = new GeoPoint[poles.Length + 2 * degree - 2];
                            for (int i = 0; i < poles.Length; ++i)
                            {
                                npoles[i] = poles[i];
                            }
                            for (int i = 0; i < 2 * degree - 2; ++i)
                            {
                                npoles[poles.Length + i] = poles[i];
                            }
                        }
                        else
                        {
                            npoles = new GeoPoint[poles.Length];
                            for (int i = 0; i < poles.Length; ++i)
                            {
                                npoles[i] = poles[i];
                            }
                        }
                        this.nubs3d = new Nurbs<GeoPoint, GeoPointPole>(degree, npoles, knotslist.ToArray());
                        nubs3d.InitDeriv1();
                    }
                    else
                    {
                        GeoPointH[] npoles;
                        if (periodic && poles.Length > 2)
                        {
                            npoles = new GeoPointH[poles.Length + degree];
                            for (int i = 0; i < poles.Length; ++i)
                            {
                                npoles[i] = new GeoPointH(poles[i], weights[i]);
                            }
                            for (int i = 0; i < degree; ++i)
                            {
                                npoles[poles.Length + i] = new GeoPointH(poles[i], weights[i]);
                            }
                            // war vorher so, gab aber mitunter falsch Anzahl von Poles zu knots
                            //npoles = new GeoPointH[poles.Length + 2 * degree - 2];
                            //for (int i = 0; i < poles.Length; ++i)
                            //{
                            //    npoles[i] = new GeoPointH(poles[i], weights[i]);
                            //}
                            //for (int i = 0; i < 2 * degree - 2; ++i)
                            //{
                            //    npoles[poles.Length + i] = new GeoPointH(poles[i], weights[i]);
                            //}
                        }
                        else
                        {
                            npoles = new GeoPointH[poles.Length];
                            for (int i = 0; i < poles.Length; ++i)
                            {
                                npoles[i] = new GeoPointH(poles[i], weights[i]);
                            }
                        }
                        this.nurbs3d = new Nurbs<GeoPointH, GeoPointHPole>(degree, npoles, knotslist.ToArray());
                        nurbs3d.InitDeriv1();
                    }
                }
                nurbsHelper = true;
            }
        }
        private void MakeInterpol()
        {   // die Interpolation geht mindestens durch die Knotenpunkte
            // die Abweichung von der Kurve wird erstmal auf ein Verhältnis zur Gesamtgröße festgelegt
            BoundingBox ext = new BoundingBox(poles);
            double maxError = Math.Max(ext.Size / 100.0, Precision.eps * 100); // testweise 1/100 der gesamten Ausdehnung
            // Ein Problem bleibt bestehen. Der Fehlertest in der Mitte des Segments ist unsicher, denn bei einer
            // Art Wendepunkt kann das Segment die Sehne schneiden und so fälschlicherweise einen zu kleinen
            // Fehler melden. Man müsste auch noch die mittlere Richtung betrachten, aber mit welcher Abweichung?
            List<GeoPoint> pointList = new List<GeoPoint>();
            List<GeoVector> dirList = new List<GeoVector>();
            List<double> paramList = new List<double>();
            GeoPoint sp;
            GeoVector sd;
            PointDirAtParam(startParam, out sp, out sd);
            pointList.Add(sp);
            dirList.Add(sd);
            paramList.Add(startParam);
            for (int i = 0; i < knots.Length - 1; ++i)
            {
                InsertInterpol(knots[i], knots[i + 1], pointList, dirList, paramList, maxError);
            }
            interpol = pointList.ToArray();
            interdir = dirList.ToArray();
            interparam = paramList.ToArray();
        }
        private void InsertInterpol(double sp, double ep, List<GeoPoint> pointList, List<GeoVector> dirList, List<double> paramList, double maxError)
        {
            // Der Punkt am Anfang ist schon drin
            GeoPoint point;
            GeoVector dir;
            PointDirAtParam(ep, out point, out dir);
            // jetzt überprüfen, ob der Fehler klein genug
            Plane pln;
            GeoVector dirs = dirList[dirList.Count - 1];
            GeoPoint spoint = pointList[pointList.Count - 1];
            if (plane.HasValue) pln = plane.Value;
            else
            {   // die durch die beiden Vektoren aufgespannte Ebene
                if (Precision.SameDirection(dirs, dir, false))
                {   // vermutlich eine Linie
                    if (Precision.SameDirection(dirs, GeoVector.ZAxis, false))
                    {
                        pln = new Plane(GeoPoint.Origin, dirs, GeoVector.XAxis);
                    }
                    else
                    {
                        pln = new Plane(GeoPoint.Origin, dirs, GeoVector.ZAxis);
                    }
                }
                else
                {
                    try
                    {
                        pln = new Plane(GeoPoint.Origin, dirs, dir);
                    }
                    catch (PlaneException)
                    {
                        try
                        {
                            if (Precision.SameDirection(dirs, GeoVector.ZAxis, false))
                            {
                                pln = new Plane(GeoPoint.Origin, dirs, GeoVector.XAxis);
                            }
                            else
                            {
                                pln = new Plane(GeoPoint.Origin, dirs, GeoVector.ZAxis);
                            }
                        }
                        catch (PlaneException)
                        {
                            pln = Plane.XYPlane;
                        }
                    }
                }
            }
            // jetzt in der Ebene testen
            GeoPoint mpoint;
            GeoVector mdir;
            PointDirAtParam((sp + ep) / 2.0, out mpoint, out mdir);
            double merror = Geometry.DistPL(mpoint, spoint, point);
            if (merror > maxError)
            {
                InsertInterpol(sp, (sp + ep) / 2.0, pointList, dirList, paramList, maxError);
                InsertInterpol((sp + ep) / 2.0, ep, pointList, dirList, paramList, maxError);
            }
            else
            {
                GeoVector2D dirs2d = pln.Project(dirs);
                GeoVector2D dirm2d = pln.Project(mdir);
                GeoVector2D dire2d = pln.Project(dir);
                // wenn dirm in dem von dirs und dire aufgespannten Bereich liegt, dann soll es gut sein
                // liese sich auch durch ein 2x2 lineares system lösen
                //SweepAngle sa = new SweepAngle(dirs2d, dire2d);
                //SweepAngle sm = new SweepAngle(dirs2d, dirm2d);
                //bool ok = false;
                //if (sa >= 0 && sm >= 0) ok = sm <= sa;
                //if (sa < 0 && sm < 0) ok = sm >= sa;
                // Die Frage ist, wie groß ist der Fehler. Man kann nicht einfach in der Mitte testen,
                // da der Verlauf der Kurve nicht bekannt ist, insbesondere ein Wendepunkt kann zu Fehlern
                // führen. So testen wir hier jeweils noch die 1/4 und 3/4 Punkte um einigerm´ßen sicher
                // zu gehen
                GeoPoint tmppoint = PointAtParam(sp + (ep - sp) * 0.25);
                double error1 = Geometry.DistPL(tmppoint, spoint, point);
                tmppoint = PointAtParam(sp + (ep - sp) * 0.75);
                double error2 = Geometry.DistPL(tmppoint, spoint, point);
                // bool ok = error1 <= merror && error2 <= merror; // führt zu endlosrekursion
                bool ok = error1 <= maxError && error2 <= maxError;
                if (ok)
                {
                    pointList.Add(point);
                    dirList.Add(dir);
                    paramList.Add(ep);
                }
                else
                {
                    InsertInterpol(sp, (sp + ep) / 2.0, pointList, dirList, paramList, maxError);
                    InsertInterpol((sp + ep) / 2.0, ep, pointList, dirList, paramList, maxError);
                }
            }
        }
        // private CndOCas.Edge oCasBuddy; in GeneralCurve implementiert.
        // Wenn alles von GeneralCurve implementiert ist, dann kann man diese Klasse
        // auch überspringen und IGeoObjectImpl als Basis nehmen. Hier also erstmal
        // die quick-and-dirty Implementierung.
        #region polymorph construction
        /// <summary>
        /// Signature of the <see cref="Constructor"/> hook: creates a new, still undefined <see cref="BSpline"/> or an object of
        /// a class derived from it.
        /// </summary>
        /// <returns>The newly created spline</returns>
        public delegate BSpline ConstructionDelegate();
        /// <summary>
        /// Optional hook for polymorphic construction. When set, <see cref="Construct"/> calls this delegate instead of creating
        /// a plain <see cref="BSpline"/>, so that an application can have its own derived class instantiated wherever CADability
        /// creates a spline.
        /// </summary>
        public static ConstructionDelegate Constructor;
        /// <summary>
        /// Creates a new spline. This is the only way to create one, the constructor is protected. The returned spline has no
        /// data yet; define it with one of the <see cref="ThroughPoints(GeoPoint[], int, bool, double[])"/> methods, with
        /// <see cref="SetData(int, GeoPoint[], double[], double[], int[], bool)"/> or with <see cref="Approximate(GeoPoint[], double)"/>.
        /// </summary>
        /// <returns>A new <see cref="BSpline"/>, or an object of the derived class provided by <see cref="Constructor"/></returns>
        public static BSpline Construct()
        {
            if (Constructor != null) return Constructor();
            return new BSpline();
        }
        /// <summary>
        /// Signature of the handlers of the <see cref="Constructed"/> event.
        /// </summary>
        /// <param name="justConstructed">The spline that has just been created</param>
        public delegate void ConstructedDelegate(BSpline justConstructed);
        /// <summary>
        /// Raised from the constructor whenever a new spline is created, i.e. for every <see cref="Construct"/> call, every clone
        /// and every spline read from a file. The handler gets the new object; when it comes from <see cref="Construct"/>, it has no data yet.
        /// </summary>
        public static event ConstructedDelegate Constructed;
        #endregion
        /// <summary>
        /// Creates a spline without data and raises <see cref="Constructed"/>. Protected: use <see cref="Construct"/> to create a
        /// spline.
        /// </summary>
        protected BSpline()
            : base()
        {
            if (Constructed != null) Constructed(this);
            extent = BoundingBox.Empty;
        }
        /// <summary>
        /// Approximates the provided <paramref name="curve"/> by a cubic BSpline which interpolates the curve at
        /// adaptively chosen parameters. The deviation is checked at three positions of each interval between two
        /// interpolation parameters (the middle and the inner Gauss-Lobatto points, no simple fractions of the interval),
        /// and an interval that deviates more than <paramref name="precision"/> is split
        /// into as many parts as the error order of cubic interpolation (h^4) predicts to be necessary. This is repeated
        /// until the deviation is less than <paramref name="precision"/> everywhere or <paramref name="maxCount"/>
        /// points are used, where the intervals with the largest deviation are refined first. Every curve point is
        /// calculated only once.
        /// <para>
        /// The parameter of the resulting BSpline is the parameter of the provided function, i.e. it runs from
        /// <paramref name="minPar"/> to <paramref name="maxPar"/>. <paramref name="precision"/> bounds the geometric
        /// distance between the curve and the spline, the distance between the points with the same parameter may be
        /// larger where it is mostly tangential.
        /// </para>
        /// </summary>
        /// <param name="curve">the curve to approximate, in terms of a parameter to point function</param>
        /// <param name="precision">the maximum deviation, 0.0: a small fraction of the extent of the curve</param>
        /// <param name="minPar">the parameter where the curve starts</param>
        /// <param name="maxPar">the parameter where the curve ends, must be greater than <paramref name="minPar"/></param>
        /// <param name="maxCount">the maximum number of points to use</param>
        /// <returns>the approximating BSpline, null if the parameter range is invalid or the interpolation fails</returns>
        public static BSpline Approximate(Func<double, GeoPoint> curve, double precision = 0.0, double minPar = 0, double maxPar = 1, int maxCount = 1000)
        {
            if (curve == null || !(maxPar > minPar)) return null; // an empty parameter range, the loops below would not terminate
            double range = maxPar - minPar;
            // Internally all positions are normalized to 0...1. The curve points are cached by position: all intervals
            // are checked again in every round, and the curve is not evaluated again in those which were not split.
            const int initialIntervals = 8;
            const double minInterval = 1.0 / (1L << 40); // don't split intervals any further (e.g. at a kink of the curve)
            const int maxSplit = 16; // the h^4 prediction is not reliable at kinks or with very large deviations
            // Where the deviation is checked within an interval: the middle and the inner Gauss-Lobatto points
            // (1 -/+ 1/sqrt(5))/2. They are deliberately no simple fractions: with the quarter points, all positions
            // ever looked at in the first round were multiples of 1/32 of the range, and a curve which repeats with
            // such a period (sixteen full waves) is on the first spline at all of them: a line was found to be precise.
            double[] checkPositions = new double[] { 0.5 - 0.5 / Math.Sqrt(5.0), 0.5, 0.5 + 0.5 / Math.Sqrt(5.0) };
            double Par(double s) => s == 1.0 ? maxPar : minPar + s * range;
            Dictionary<double, GeoPoint> samples = new Dictionary<double, GeoPoint>();
            GeoPoint Sample(double s)
            {
                if (!samples.TryGetValue(s, out GeoPoint p)) samples[s] = p = curve(Par(s));
                return p;
            }

            List<double> nodes = new List<double>();
            for (int i = 0; i <= initialIntervals; i++) nodes.Add((double)i / initialIntervals);
            if (precision <= 0.0)
            {
                BoundingBox ext = BoundingBox.Empty;
                foreach (double s in nodes) ext.MinMax(Sample(s));
                // the check positions as well (they are needed anyway): the nodes of a periodic curve may be on a line
                for (int i = 0; i < nodes.Count - 1; i++)
                {
                    foreach (double q in checkPositions) ext.MinMax(Sample(nodes[i] + (nodes[i + 1] - nodes[i]) * q));
                }
                precision = ext.Size * 1e-6;
                if (precision <= 0.0) precision = Precision.eps; // all points coincide
            }

            Nurbs<GeoPoint, GeoPointPole> nurbs = null;
            // The geometric distance of the curve point p at parameter t from the spline: the foot point is searched
            // near t, d is the distance to the spline point at t.
            double FootPointDistance(double t, GeoPoint p, double d)
            {
                double u = t;
                for (int i = 0; i < 8; i++)
                {
                    nurbs.CurveDeriv1(u, out GeoPoint pu, out GeoPoint du);
                    d = Math.Min(d, pu | p);
                    GeoVector dir = new GeoVector(du.x, du.y, du.z);
                    double dd = dir * dir;
                    if (dd == 0.0) break;
                    double delta = -(dir * (pu - p)) / dd;
                    u = Math.Max(minPar, Math.Min(maxPar, u + delta));
                    if (Math.Abs(delta) < range * 1e-12) break;
                }
                return Math.Min(d, nurbs.CurvePoint(u) | p);
            }
            // The total angle by which the spline tangent turns within the interval sa...sb (normalized positions),
            // estimated from the tangents at the ends and at the check positions.
            double TangentTurning(double sa, double sb)
            {
                double turning = 0.0;
                GeoVector last = GeoVector.NullVector;
                for (int j = 0; j <= checkPositions.Length + 1; j++)
                {
                    double s = j == 0 ? sa : (j > checkPositions.Length ? sb : sa + (sb - sa) * checkPositions[j - 1]);
                    nurbs.CurveDeriv1(Par(s), out GeoPoint _, out GeoPoint du);
                    GeoVector dir = new GeoVector(du.x, du.y, du.z);
                    if (dir.IsNullVector()) return Math.PI; // no tangent, assume the worst
                    dir.Norm();
                    if (j > 0) turning += Math.Acos(Math.Max(-1.0, Math.Min(1.0, last * dir)));
                    last = dir;
                }
                return turning;
            }

            while (true)
            {
                GeoPoint[] points = new GeoPoint[nodes.Count];
                double[] parameters = new double[nodes.Count];
                for (int i = 0; i < nodes.Count; i++)
                {
                    points[i] = Sample(nodes[i]);
                    parameters[i] = Par(nodes[i]);
                }
                try
                {
                    nurbs = new Nurbs<GeoPoint, GeoPointPole>(points, parameters, 3);
                }
                catch (NurbsException)
                {
                    break; // keep the last usable result, if any
                }
                // All intervals are checked in every round, not only the new ones: interpolation is not local, so
                // adding points changes the spline in the neighbouring intervals as well. The curve points of the
                // unchanged intervals are cached, so re-checking them only costs spline evaluations.
                List<(int index, double error)> failed = new List<(int index, double error)>();
                for (int i = 0; i < nodes.Count - 1; i++)
                {
                    double sa = nodes[i], sb = nodes[i + 1];
                    if (sb - sa <= minInterval) continue;
                    // The distance between the spline point and the curve point with the same parameter (the parametric
                    // deviation) is an upper bound of the geometric deviation. Between two nodes it is a smooth bump,
                    // which is sampled well enough by the three check positions.
                    double parametric = 0.0, maxSin = 0.0;
                    foreach (double q in checkPositions)
                    {
                        double s = sa + (sb - sa) * q;
                        GeoPoint p = Sample(s);
                        double d = nurbs.CurvePoint(Par(s)) | p;
                        parametric = Math.Max(parametric, d);
                        if (d > precision) maxSin = Math.Max(maxSin, FootPointDistance(Par(s), p, d) / d);
                    }
                    double error = parametric;
                    if (parametric > precision)
                    {   // The parametric deviation may be mostly tangential (the spline runs with a slightly different
                        // speed), then the geometric deviation, which is only its part perpendicular to the spline, is
                        // much smaller. It is |deviation|*sin(angle between deviation and tangent). But this sine is only
                        // known at the check positions, and where the tangent turns quickly (e.g. at the vertex of a
                        // sharp peak) the deviation becomes perpendicular in between. The sine cannot grow by more than
                        // the turning of the tangent within the interval, which gives a reliable bound.
                        error = parametric * Math.Min(1.0, maxSin + TangentTurning(sa, sb));
                    }
                    if (error > precision) failed.Add((i, error));
                }
                int budget = maxCount - nodes.Count;
                if (failed.Count == 0 || budget <= 0) break;

                // The error of cubic interpolation decreases with h^4, so splitting an interval with error e into k parts
                // leaves about e/k^4. Aiming exactly at the precision (not below) keeps the number of points small, an
                // interval that still fails is simply split again in the next round. The intervals with the largest error
                // are served first, in case the budget doesn't suffice for all.
                failed.Sort((a, b) => b.error.CompareTo(a.error));
                // When the budget doesn't suffice for the predicted number of parts, the largest number of parts is reduced:
                // many intervals split into a few parts each are better than a few intervals split into many.
                int Parts(double error, int cap) => Math.Max(2, Math.Min(cap, (int)Math.Ceiling(Math.Pow(error / precision, 0.25))));
                int maxParts = maxSplit;
                while (maxParts > 2 && failed.Sum(f => Parts(f.error, maxParts) - 1) > budget) maxParts--;
                Dictionary<int, int> splitInto = new Dictionary<int, int>();
                foreach ((int index, double error) in failed)
                {
                    int k = Parts(error, maxParts);
                    k = Math.Min(k, budget + 1);
                    if (k < 2) break; // budget exhausted
                    splitInto[index] = k;
                    budget -= k - 1;
                }
                if (splitInto.Count == 0) break;
                List<double> refined = new List<double>(maxCount);
                for (int i = 0; i < nodes.Count - 1; i++)
                {
                    refined.Add(nodes[i]);
                    if (splitInto.TryGetValue(i, out int k))
                    {
                        double sa = nodes[i], sb = nodes[i + 1];
                        for (int j = 1; j < k; j++) refined.Add(sa + (sb - sa) * j / k);
                    }
                }
                refined.Add(nodes[nodes.Count - 1]);
                nodes = refined;
            }
            if (nurbs == null) return null;
            BSpline bsp = BSpline.Construct();
            bsp.FromNurbs(nurbs, minPar, maxPar);
            return bsp;
        }
        /// <summary>
        /// Discards everything that is derived from the poles, weights and knots. Every cached value must be reset
        /// here, otherwise it describes the curve as it was before the change.
        /// </summary>
        /// <param name="keepNurbs">keep the four NURBS helpers: FromNurbs sets one of them as the new definition of
        /// the curve and builds the poles from it (see <see cref="Changing(BSpline, bool)"/>)</param>
        private void InvalidateSecondaryData(bool keepNurbs = false)
        {
            lock (bSplineLock)
            {
                nurbsHelper = false;
                if (!keepNurbs)
                {
                    nubs3d = null;
                    nurbs3d = null;
                    nubs2d = null;
                    nurbs2d = null;
                }
                explicitPCurve3D = null;
                plane = null;
                interpol = null;
                interdir = null;
                interparam = null;
                approximation = null;
                extent = BoundingBox.Empty;
                length = double.MinValue;
                tetraederHull = null;
                inOwnPlane = null;
                extrema = null;
            }
        }
        internal TetraederHull TetraederHull
        {   // alle Kurven sollte zusätzlich ein Interface implementieren ITetraederHull, die genau diese Property überschreibt
            // dann kann man immer ungeachtet der Kurvenart auf die Hülle zugreifen
            get
            {
                if (tetraederHull == null)
                {
                    tetraederHull = new TetraederHull(this);
                }
                return tetraederHull;
            }
        }
#if DEBUG
#endif
        #region Methoden zum Initialisieren/Setzen
        new private class Changing : IGeoObjectImpl.Changing
        {
            private BSpline bSpline;
            public Changing(BSpline bSpline, bool keepNurbs)
                : base(bSpline, "CopyGeometry", bSpline.Clone())
            {   // all derived data must go, also with keepNurbs: a trimmed curve kept its old extent, hull and extrema
                bSpline.InvalidateSecondaryData(keepNurbs);
                this.bSpline = bSpline;
            }
            public Changing(BSpline bSpline)
                : base(bSpline, "CopyGeometry", bSpline.Clone())
            {
                bSpline.InvalidateSecondaryData();
                this.bSpline = bSpline;
            }
            public Changing(BSpline bSpline, string PropertyName)
                : base(bSpline, PropertyName)
            {
                bSpline.InvalidateSecondaryData();
                this.bSpline = bSpline;
            }
            public Changing(BSpline bSpline, string MethodOrPropertyName, params object[] Parameters)
                : base(bSpline, MethodOrPropertyName, Parameters)
            {
                bSpline.InvalidateSecondaryData();
                this.bSpline = bSpline;
            }
            public Changing(BSpline bSpline, Type interfaceForMethod, string MethodOrPropertyName, params object[] Parameters)
                : base(bSpline, interfaceForMethod, MethodOrPropertyName, Parameters)
            {
                bSpline.InvalidateSecondaryData();
                this.bSpline = bSpline;
            }
            public override void Dispose()
            {
                base.Dispose();
            }

        }
        /// <summary>
        /// Makes this BSpline go through the given points. Previous data of this BSpline
        /// (if any) is discarded. The BSpline remembers both this points and the calculated
        /// poles, multiplicities, knots and weights values. If all points lie in a single plane
        /// it is better to use the appropriate ThroughPoints method.
        /// </summary>
        /// <param name="points">List of points to pass through</param>
        /// <param name="maxDegree">maximum degree for the BSpline. Must be between 3 an 25</param>
        /// <param name="closed">true if the resulting BSpline should be closed</param>
        /// <param name="throughPointKnots">Optional parameter values for the through points. If null, they are calculated from the distances of the points</param>
        /// <returns>success</returns>
        public bool ThroughPoints(GeoPoint[] points, int maxDegree, bool closed, double[] throughPointKnots = null)
        {
            try
            {
                if (points.Length < 2) return false;
                if (points.Length == 2 && (points[0] | points[1]) < Precision.eps) return false;

                maxDegree = Math.Min(maxDegree, points.Length - 1); // bei 2 Punkten nur 1. Grad, also Linie, u.s.w
                Nurbs<GeoPoint, GeoPointPole> tmp = new Nurbs<GeoPoint, GeoPointPole>(maxDegree, points, (points.Length > 2) && closed, out throughPointsParam, true, throughPointKnots); // Hennings neue Methode
                // kann in der Zeile vorher rausfliegen, also nubs3d dort noch nicht überschreiben
                using (new Changing(this))
                {
                    nubs3d = tmp;
                    throughPoints3d = points;
                    poles = nubs3d.Poles;
                    double[] flatknots = nubs3d.UKnots;
                    List<double> hknots = new List<double>();
                    List<int> hmult = new List<int>();
                    for (int i = 0; i < flatknots.Length; ++i)
                    {
                        if (i == 0)
                        {
                            hknots.Add(flatknots[i]);
                            hmult.Add(1);
                        }
                        else
                        {
                            if (flatknots[i] == hknots[hknots.Count - 1])
                            {
                                ++hmult[hmult.Count - 1];
                            }
                            else
                            {
                                hknots.Add(flatknots[i]);
                                hmult.Add(1);
                            }
                        }
                    }
                    // weights wieder rausschmeißen, aber z.Z. gibt es noch Probleme, wenn null
                    weights = new double[poles.Length];
                    for (int i = 0; i < weights.Length; ++i)
                    {
                        weights[i] = 1.0;
                    }
                    knots = hknots.ToArray();
                    multiplicities = hmult.ToArray();
                    this.degree = maxDegree;
                    this.periodic = closed;
                    this.startParam = knots[0];
                    this.endParam = knots[knots.Length - 1];
                    nubs3d.InitDeriv1();
                    //// DEBUG: wo sind die durchgangspunkte?
                    //for (int i = 0; i < throughPointsParam.Length; ++i)
                    //{
                    //    GeoPoint p = PointAtParam(throughPointsParam[i]);
                    //}
                    //// END DEBUG
                    return true;
                }
            }
            catch (NurbsException)
            {
                return false;
            }
        }
        //		public bool ThroughPoints(Plane p, GeoPoint2D [] points, int maxDegree, bool closed)
        //		{
        //			double [] pointarray = new double[points.Length*2];
        //			for (int i=0; i<points.Length; ++i)
        //			{
        //				pointarray[2*i] = points[i].x;
        //				pointarray[2*i+1] = points[i].y;
        //			}
        //			try
        //			{
        //				CndOCas.GeomCurve2DClass curve2d = new CndOCas.GeomCurve2DClass();
        //				curve2d.MakeBSpline(points.Length,ref pointarray[0],8);
        //				CndOCas.Edge edg = curve2d.MakeEdge(p.OCasBuddy);
        //				bSplineEdge = edg.GetBSplineEdge();
        //				int np = bSplineEdge.NumPoles;
        //				int nk = bSplineEdge.NumKnots;
        //				// hier angekommen kann man davon ausgehen, dass nichts mehr schief geht
        //				// die Erzeugungsdaten behalten, obwohl sie ja nicht von Bedeutung für die
        //				// Darstellung sind.
        //				GeoObjectChangeEvent ce = MakeChangeAllEvent();
        //				projectionData.Clear();
        //				FireWillChange(ce);
        //				plane = p;
        //				throughPoints2d = points;
        //				throughPoints3d = null;
        //
        //				gp.Pnt [] tpoles = new gp.Pnt[np];
        //				bSplineEdge.GetPoles(ref tpoles[0]);
        //				poles = new GeoPoint [np];
        //				for (int i=0; i<np; ++i) poles[i] = new GeoPoint(tpoles[i]);
        //				weights = new double[np];
        //				bSplineEdge.GetWeights(ref weights[0]);
        //
        //				knots = new double [nk];
        //				bSplineEdge.GetKnots(ref knots[0]);
        //				multiplicities = new int [nk];
        //				bSplineEdge.GetMultiplicities(ref multiplicities[0]);
        //				degree = bSplineEdge.Degree;
        //				periodic = bSplineEdge.IsPeriodic!=0;
        //				startParam = bSplineEdge.StartParameter;
        //				endParam = bSplineEdge.EndParameter;
        //				SetOcasBuddy(edg.GetGeneralEdge());
        //				FireDidChange(ce);
        //				return true;
        //			}
        //			catch (OpenCascade.Exception)
        //			{
        //				return false;
        //			}
        //		}
        /// <summary>
        /// Makes this spline interpolate the given points with prescribed tangents: the spline passes through
        /// <paramref name="points"/>[i] with the tangent direction <paramref name="directions"/>[i] (the directions should be
        /// unit vectors). Previous data is discarded; the points are remembered as through points (see
        /// <see cref="ThroughPoint"/>) and all weights are 1. The degree is <paramref name="maxDegree"/>, limited to 2·n-1 for n
        /// points; degrees 2 and 3 give the best results, high degrees behave badly near the ends. The change is undoable and
        /// raises the change events.
        /// </summary>
        /// <param name="points">The points to interpolate, at least two</param>
        /// <param name="directions">The tangent direction at each point, same length as <paramref name="points"/></param>
        /// <param name="maxDegree">The degree of the spline</param>
        /// <param name="closed">true for a closed (periodic) spline</param>
        /// <returns>true on success, false when there are less than two points or the interpolation fails; the spline is then
        /// unchanged</returns>
        public bool ThroughPoints(GeoPoint[] points, GeoVector[] directions, int maxDegree, bool closed)
        {
            try
            {
                if (points.Length < 2) return false;

                maxDegree = Math.Min(maxDegree, 2 * points.Length - 1); // bei 2 Punkten nur 1. Grad, also Linie, u.s.w
                GeoPoint[] dirs = new GeoPoint[directions.Length]; // wir brauchen Punkte statt vektoren, weil Nurbs keine Vektoren kennt
                for (int i = 0; i < dirs.Length; ++i)
                {
                    dirs[i] = GeoPoint.Origin + directions[i];
                }
                Nurbs<GeoPoint, GeoPointPole> tmp = new Nurbs<GeoPoint, GeoPointPole>(maxDegree, points, dirs, closed);
                // kann in der Zeile vorher rausfliegen, also nubs3d dort noch nicht überschreiben
                using (new Changing(this))
                {
                    nubs3d = tmp;
                    throughPoints3d = points;
                    poles = nubs3d.Poles;
                    double[] flatknots = nubs3d.UKnots;
                    List<double> hknots = new List<double>();
                    List<int> hmult = new List<int>();
                    for (int i = 0; i < flatknots.Length; ++i)
                    {
                        if (i == 0)
                        {
                            hknots.Add(flatknots[i]);
                            hmult.Add(1);
                        }
                        else
                        {
                            if (flatknots[i] == hknots[hknots.Count - 1])
                            {
                                ++hmult[hmult.Count - 1];
                            }
                            else
                            {
                                hknots.Add(flatknots[i]);
                                hmult.Add(1);
                            }
                        }
                    }
                    // weights wieder rausschmeißen, aber z.Z. gibt es noch Probleme, wenn null
                    weights = new double[poles.Length];
                    for (int i = 0; i < weights.Length; ++i)
                    {
                        weights[i] = 1.0;
                    }
                    knots = hknots.ToArray();
                    multiplicities = hmult.ToArray();
                    this.degree = maxDegree;
                    this.periodic = closed;
                    this.startParam = knots[0];
                    this.endParam = knots[knots.Length - 1];
                    nubs3d.InitDeriv1();
                    return true;
                }

                //if (points.Length < 2) return false;
                //CndHlp3D.GeoPoint3D[] hlppoints = new CndHlp3D.GeoPoint3D[points.Length];
                //for (int i = 0; i < points.Length; ++i)
                //{
                //    hlppoints[i] = (CndHlp3D.GeoPoint3D)points[i].ToCndHlp();
                //}
                //CndHlp3D.GeoVector3D[] hlpdirs = new CndHlp3D.GeoVector3D[directions.Length];
                //for (int i = 0; i < directions.Length; ++i)
                //{
                //    hlpdirs[i] = (CndHlp3D.GeoVector3D)directions[i].ToCndHlp();
                //}
                //// doppelte Punkte sollen möglich sein, die machen ggf in dem Spline einen Knick
                //using (new Changing(this))
                //{
                //    CndHlp3D.BSpline3D hlp3d = new CndHlp3D.BSpline3D(hlppoints, hlpdirs, maxDegree, closed);
                //    (this as ICndHlp3DEdge).Edge = hlp3d;
                //    throughPoints3d = points;
                //    this.maxDegree = maxDegree;
                //    this.periodic = closed;
                //    if (poles == null) return false;

                //    //					double MaxDist;
                //    //					Plane pl = Plane.FromPoints(poles,out MaxDist);
                //    //					if (MaxDist<Precision.eps) plane = pl;

                //    return true;
                //}
            }
            catch (Exception)
            {
                return false;
            }
        }
        // not a good implementaion:
        //public BSpline Extend(double atStart=0.1, double atEnd=0.1)
        //{
        //    BSpline res = BSpline.Construct();
        //    this.PointAtParam(-0.1);
        //    List<GeoPoint> newPoles = new List<GeoPoint>(Poles);
        //    List<double> newKnots = new List<double>(Knots);
        //    List<double> newWeights = null;
        //    if (weights!=null) newWeights = new List<double>(weights);
        //    List<int> newMultiplicities = new List<int>(Multiplicities);
        //    if (atStart > 0.0)
        //    {
        //        GeoPoint spole = (this as ICurve).StartPoint - atStart * (this as ICurve).StartDirection;
        //        newPoles.Insert(0, spole);
        //        newKnots.Insert(0, -atStart);
        //        newMultiplicities.Insert(0, 1);
        //        //newMultiplicities[1] = 1;
        //        if (newWeights != null) newWeights.Insert(0, 1);
        //    }
        //    if (atEnd > 0.0)
        //    {
        //        GeoPoint epole = (this as ICurve).EndPoint + atEnd * (this as ICurve).EndDirection;
        //        newPoles.Add(epole);
        //        newKnots.Add(1.0+atEnd);
        //        newMultiplicities.Add(1);
        //        //newMultiplicities[newMultiplicities.Count - 2] = 1;
        //        if (newWeights != null) newWeights.Add(1);
        //    }
        //    res.SetData(degree, newPoles.ToArray(), newWeights != null ? newWeights.ToArray() : null, newKnots.ToArray(), newMultiplicities.ToArray(), false);
        //    res.TrimParam(0.001,0.999);
        //    return res;
        //}
        /// <summary>
        /// Modifies the value of a pole. The Index must be between 0 and PoleCount.
        /// </summary>
        /// <param name="Index">Index of the pole</param>
        /// <param name="ThePoint">The new value</param>
        public void SetPole(int Index, GeoPoint ThePoint)
        {
            using (new Changing(this, "SetPole", Index, poles[Index]))
            {
                poles[Index] = ThePoint;
                // RecalcOcasBuddies();
                throughPoints3d = null; // Durchgangspunkte werden ungültig!
            }
        }
        /// <summary>
        /// Returns the control point (pole) with the given index.
        /// </summary>
        /// <param name="Index">Index of the pole, 0 to <see cref="PoleCount"/>-1</param>
        /// <returns>The pole</returns>
        public GeoPoint GetPole(int Index)
        {
            return poles[Index];
        }
        /// <summary>
        /// The number of control points (poles).
        /// </summary>
        public int PoleCount
        {
            get { return poles.Length; }
        }
        /// <summary>
        /// The control points (poles) of this spline. The returned array is the internal one and must not be modified; use
        /// <see cref="SetPole"/> or <see cref="SetData(int, GeoPoint[], double[], double[], int[], bool)"/> to change the poles.
        /// </summary>
        public GeoPoint[] Poles
        {
            get
            {
                return poles;
            }
        }
        /// <summary>
        /// The distinct knot values in ascending order; <see cref="Multiplicities"/> says how often each of them is repeated in
        /// the flat knot vector. The curve parameter (as used by <see cref="PointAtParam"/> and <see cref="TrimParam"/>) runs
        /// from the first to the last knot. The returned array is the internal one and must not be modified.
        /// </summary>
        public double[] Knots
        {
            get
            {
                return knots;
            }
        }
        /// <summary>
        /// The multiplicity of each entry of <see cref="Knots"/>. For a non-periodic spline the sum of all multiplicities is
        /// <see cref="PoleCount"/> + <see cref="Degree"/> + 1. The returned array is the internal one and must not be modified.
        /// </summary>
        public int[] Multiplicities
        {
            get
            {
                return multiplicities;
            }
        }
        /// <summary>
        /// The weight of each pole, same length as <see cref="Poles"/>; all 1.0 for a non-rational spline (see
        /// <see cref="HasWeights"/>). The returned array is the internal one and must not be modified.
        /// </summary>
        public double[] Weights
        {
            get
            {
                return weights;
            }
        }
        /// <summary>
        /// The polynomial degree of the spline: 1 for a spline that is a polyline through its poles, 3 for the usual cubic
        /// spline.
        /// </summary>
        public int Degree { get => degree; }
        /// <summary>
        /// Returns copies of the defining NURBS data of this spline: degree, poles, weights, distinct knots and their
        /// multiplicities. The same data can be passed to
        /// <see cref="SetData(int, GeoPoint[], double[], double[], int[], bool)"/> to define another spline.
        /// </summary>
        /// <param name="degree">The degree of the spline</param>
        /// <param name="poles">The control points</param>
        /// <param name="weights">The weight of each control point, all 1.0 for a non-rational spline</param>
        /// <param name="knots">The distinct knot values in ascending order</param>
        /// <param name="multiplicities">The multiplicity of each knot</param>
        public void GetData(out int degree, out GeoPoint[] poles, out double[] weights, out double[] knots, out int[] multiplicities)
        {
            degree = this.degree;
            poles = (GeoPoint[])this.poles.Clone();
            weights = (double[])this.weights.Clone();
            knots = (double[])this.knots.Clone();
            multiplicities = (int[])this.multiplicities.Clone();
        }
        /// <summary>
        /// true if this spline was defined by points it passes through (<see cref="ThroughPoints(GeoPoint[], int, bool, double[])"/>,
        /// <see cref="Approximate(GeoPoint[], double)"/>) and those points are still valid. They become invalid when the poles are changed directly
        /// (<see cref="SetPole"/>, <see cref="SetData(int, GeoPoint[], double[], double[], int[], bool)"/>). Only when this is
        /// true, <see cref="ThroughPoint"/>, <see cref="GetThroughPoint"/> and <see cref="SetThroughPoint"/> may be used.
        /// </summary>
        public bool ThroughPoints3dExist
        {
            get { return throughPoints3d != null; }
        }
        /// <summary>
        /// Defines this spline directly by its NURBS data, using the whole range from the first to the last knot. See
        /// <see cref="SetData(int, GeoPoint[], double[], double[], int[], bool, double, double)"/> for the details.
        /// </summary>
        /// <param name="degree">The degree of the spline</param>
        /// <param name="poles">The control points</param>
        /// <param name="weights">The weight of each control point, or null for a non-rational spline</param>
        /// <param name="knots">The distinct knot values in ascending order, or the flat knot vector when
        /// <paramref name="multiplicities"/> is null</param>
        /// <param name="multiplicities">The multiplicity of each knot, or null when <paramref name="knots"/> is a flat knot
        /// vector</param>
        /// <param name="periodic">true for a closed (periodic) spline</param>
        /// <returns>true if the data is consistent, false otherwise</returns>
        public bool SetData(int degree, GeoPoint[] poles, double[] weights, double[] knots, int[] multiplicities, bool periodic)
        {
            return SetData(degree, poles, weights, knots, multiplicities, periodic, knots[0], knots[knots.Length - 1]);

        }
        /// <summary>
        /// Defines this spline directly by its NURBS data, e.g. when importing from a file. The data is checked and completed
        /// where possible: null or wrongly sized <paramref name="weights"/> are replaced by weights of 1.0; when
        /// <paramref name="multiplicities"/> is null or does not match <paramref name="knots"/>, <paramref name="knots"/> is
        /// taken as a flat knot vector and the multiplicities are counted from it; for a non-periodic spline the first and last
        /// multiplicities are raised or the end poles are duplicated so that the number of poles equals the sum of the
        /// multiplicities minus <paramref name="degree"/> minus 1. If <paramref name="startParam"/> and
        /// <paramref name="endParam"/> lie inside the knot range, the spline is trimmed to that range afterwards. Through points
        /// of a previous definition are discarded. This is a low level setter: it does not raise the change events and is not
        /// recorded for undo.
        /// </summary>
        /// <param name="degree">The degree of the spline</param>
        /// <param name="poles">The control points</param>
        /// <param name="weights">The weight of each control point, or null for a non-rational spline</param>
        /// <param name="knots">The distinct knot values in ascending order, or the flat knot vector when
        /// <paramref name="multiplicities"/> is null</param>
        /// <param name="multiplicities">The multiplicity of each knot, or null when <paramref name="knots"/> is a flat knot
        /// vector</param>
        /// <param name="periodic">true for a closed (periodic) spline</param>
        /// <param name="startParam">Parameter where the curve starts, at least the first knot</param>
        /// <param name="endParam">Parameter where the curve ends, at most the last knot</param>
        /// <returns>true if the data is consistent (number of poles = sum of multiplicities - degree - 1 after the completion),
        /// false otherwise; the data is set in either case</returns>
        /// <exception cref="ApplicationException">when the knots are not in ascending order</exception>
        public bool SetData(int degree, GeoPoint[] poles, double[] weights, double[] knots, int[] multiplicities, bool periodic, double startParam, double endParam)
        {
            for (int i = 1; i < knots.Length; ++i)
            {
                if (knots[i] < knots[i - 1]) throw new ApplicationException("wrong order of knots");
            }
            InvalidateSecondaryData();
            // Bedingungen
            //-	Degree is in the range 1 to Geom_BSplineCurve::MaxDegree(),
            //-	the Poles and Weights arrays have the same dimension and this dimension is greater than or equal to 2,
            //-	the Knots and Multiplicities arrays have the same dimension and this dimension is greater than or equal to 2,
            //-	the knots sequence is in ascending order, i.e. Knots(i) is less than Knots(i+1),
            //-	the multiplicity coefficients are in the range 1 to Degree.  However, on a non-periodic curve, the first and last multiplicities
            //  may be Degree + 1 (this is recommended if you want the curve to start and finish on the first and last poles),
            //-	on a periodic curve the first and last multiplicities must be the same,
            //-	on a non-periodic curve, the number of poles is equal to the sum of the multiplicity coefficients, minus Degree, minus 1,
            //-	on a periodic curve, the number of poles is equal to the sum of knot multiplicities, excluding the last knot.
            if (weights == null || weights.Length != poles.Length)
            {
                weights = new double[poles.Length];
                for (int i = 0; i < poles.Length; ++i)
                {
                    weights[i] = 1.0;
                }
            }
            if (multiplicities == null || multiplicities.Length != knots.Length)
            {
                List<double> knlist = new List<double>();
                List<int> mulist = new List<int>();
                for (int i = 0; i < knots.Length; ++i)
                {
                    if (i == 0 || knots[i] != knots[i - 1])
                    {
                        knlist.Add(knots[i]);
                        mulist.Add(1);
                    }
                    else
                    {
                        mulist[mulist.Count - 1] += 1;
                    }
                }

                // siehe weiter unten "if (multiplicities.Length>1)"
                multiplicities = mulist.ToArray();
                knots = knlist.ToArray();
                // leider kommen in DWG periodische mit multiplicities[0] > degree vor. Die sind in OCas nicht erlaubt
                if (multiplicities[0] > degree) periodic = false;
            }

            if (periodic)
            {
#if DEBUG
                //List<double> fknot = new List<double>();
                //for (int i = 0; i < knots.Length; i++)
                //{
                //    for (int j = 0; j < multiplicities[i]; j++)
                //    {
                //        fknot.Add(knots[i]);
                //    }
                //}
                //Nurbs<GeoPoint, GeoPointPole> nbs = new Nurbs<GeoPoint, GeoPointPole>(true, degree, poles, fknot.ToArray());
                //GeoPoint dbg = nbs.CurvePoint(1.0);
                //FromNurbs(nbs, startParam, endParam);
                //return true;
#endif
            }
            else
            {
                // es kommen manchmal zu kurze knotenvektoern vor. hier wird korrigiert
                int sum = 0;
                for (int i = 0; i < multiplicities.Length; ++i) sum += multiplicities[i];
                if (degree > poles.Length) degree = poles.Length;
                int diff = poles.Length + degree + 1 - sum;
                if (diff != 0)
                {
                    int d1 = diff / 2;
                    int d2 = diff - d1;
                    multiplicities[0] += d2;
                    multiplicities[multiplicities.Length - 1] += d1;
                }
            }
            if (startParam < knots[0]) startParam = knots[0];
            if (endParam > knots[knots.Length - 1]) endParam = knots[knots.Length - 1];
            //while (multiplicities[0] <= degree)
            //{
            //    ++multiplicities[0];
            //    for (int i = 1; i < multiplicities.Length - 1; i++)
            //    {
            //        if (multiplicities[i] > 1)
            //        {
            //            --multiplicities[i];
            //            break;
            //        }
            //    }
            //}
            //while (multiplicities[multiplicities.Length - 1] <= degree)
            //{
            //    ++multiplicities[multiplicities.Length - 1];
            //    for (int i = 1; i < multiplicities.Length - 1; i++)
            //    {
            //        if (multiplicities[i] > 1)
            //        {
            //            --multiplicities[i];
            //            break;
            //        }
            //    }
            //}
            {
                int sum = 0;
                for (int i = 0; i < multiplicities.Length; ++i) sum += multiplicities[i];
                if (degree > poles.Length) degree = poles.Length;
                int diff = -(poles.Length + degree + 1 - sum);
                if (diff > 0)
                {
                    List<GeoPoint> lpoles = new List<GeoPoint>(poles);
                    List<double> lweights = new List<double>(weights);
                    for (int i = 0; i < diff; i++)
                    {
                        if ((i & 0x1) != 0) lpoles.Insert(0, lpoles[0]);
                        else lpoles.Add(lpoles[lpoles.Count - 1]);
                        if ((i & 0x1) != 0) lweights.Insert(0, 1);
                        else lweights.Add(1);
                    }
                    poles = lpoles.ToArray();
                    weights = lweights.ToArray();
                }

            }

            this.degree = degree;
            this.poles = poles;
            this.weights = weights;
            this.knots = knots;
            this.multiplicities = multiplicities;
            this.periodic = periodic;
            this.startParam = startParam;
            this.endParam = endParam;

            throughPoints3d = null; // Durchgangspunkte werden ungültig!

            {
                int sum = 0;
                for (int i = 0; i < multiplicities.Length; ++i) sum += multiplicities[i];
                if (poles.Length + degree + 1 != sum) return false;
            }
            if (startParam > knots[0] || endParam < knots[knots.Length - 1])
            {
                BSpline trimmed = TrimParam(startParam, endParam);
                CopyGeometry(trimmed);
            }
            // DEBUG:
            for (int i = 1; i < knots.Length; ++i)
            {
                if (knots[i] < knots[i - 1]) throw new ApplicationException("wrong order of knots");
            }
            return true;
        }
        /// <summary>
        /// Moves one of the through points and recomputes the spline through the modified points with the same degree and
        /// closedness (see <see cref="ThroughPoints(GeoPoint[], int, bool, double[])"/>). Only valid when
        /// <see cref="ThroughPoints3dExist"/> is true. The change is undoable and raises the change events.
        /// </summary>
        /// <param name="Index">Index of the through point, 0 to <see cref="ThroughPointCount"/>-1</param>
        /// <param name="NewValue">New position of that point</param>
        public void SetThroughPoint(int Index, GeoPoint NewValue)
        {
            GeoPoint[] copy = (GeoPoint[])throughPoints3d.Clone();
            copy[Index] = NewValue;
            ThroughPoints(copy, degree, periodic);
            //			try
            //			{
            //				CndOCas.MakeEdge me = new CndOCas.MakeEdge();
            //				gp.Pnt [] tpoints = new gp.Pnt[throughPoints3d.Length];
            //				for (int i=0; i<throughPoints3d.Length; ++i)
            //				{	// hier throughPoints3d noch nicht verändern
            //					if (i==Index) tpoints[i] = NewValue.gpPnt();
            //					tpoints[i] = throughPoints3d[i].gpPnt();
            //				}
            //				CndOCas.Edge edg = me.MakeBSplineThrough(tpoints,8,periodic);
            //				// bis hierher ist der Spline noch unverändert wg. exception
            //				GeoPoint [] tmp = throughPoints3d;
            //				using (new Changing(this,"SetThroughPoint",Index,throughPoints3d[Index]))
            //				{
            //					throughPoints3d = tmp;
            //					throughPoints3d[Index] = NewValue;
            //					RecalcFromEdge(edg);
            //				}
            //			}
            //			catch (OpenCascade.Exception)
            //			{
            //			}
        }
        /// <summary>
        /// Makes this spline a cubic spline through a subset of the given points, chosen so that none of the given points is
        /// farther than <paramref name="precision"/> from the spline: starting with the first and the last point (and the middle
        /// one for a closed polygon), points are added where the deviation is too large, until the tolerance is met. If the first
        /// and the last point coincide (within a tenth of the precision), the spline is closed. Used to simplify polylines and
        /// splines with many poles, see <see cref="Polyline.ApproximateByBSpline"/> and <see cref="ReducePoles"/>. Raises the
        /// change events.
        /// </summary>
        /// <param name="vertex">The points to approximate, in order</param>
        /// <param name="precision">Maximum allowed distance of the points from the spline</param>
        /// <returns>true on success, false when there are too few points (less than 2, or less than 3 for a closed polygon)</returns>
        public bool Approximate(GeoPoint[] vertex, double precision)
        {
            HashSet<int> selectedPoints = new HashSet<int>();
            selectedPoints.Add(0);
            selectedPoints.Add(vertex.Length - 1);
            bool closed = (vertex[0] | vertex[vertex.Length - 1]) < precision / 10.0;
            if (closed) selectedPoints.Add(vertex.Length / 2);
            if ((closed && vertex.Length < 3) || vertex.Length < 2) return false;
            // hier müsste man die "Wendepunkte" im Punktarray finden, ist ja nicht so schwer!
            while (selectedPoints.Count < vertex.Length)
            {
                GeoPoint[] tp = new GeoPoint[selectedPoints.Count];
                int i = 0;
                int[] indices = selectedPoints.ToArray();
                Array.Sort(indices);
                foreach (int k in indices) // HashSet<T>: The items are enumerated in sorted order. Stimmt aber nicht!
                {
                    tp[i] = vertex[k];
                    ++i;
                }
                ThroughPoints(tp, 3, closed);
                int lastk = -1;
                bool indexAdded = false;
                foreach (int k in indices)
                {
                    if (lastk < 0)
                    {
                        lastk = k;
                    }
                    else
                    {
                        i = (k + lastk) / 2;
                        bool added = false;
                        if (!selectedPoints.Contains(i))
                        {   // der Zwischenpunkt in einem Intervall
                            if ((this as ICurve).DistanceTo(vertex[i]) > precision)
                            {
                                selectedPoints.Add(i);
                                added = true;
                                indexAdded = true;
                            }
                        }
                        // es kann natürlich sein, dass der Zwischenpunkt gut ist, ein anderer aber schlecht
                        // deshalb wenigstens noch der Test ob i+1 auch ok ist
                        if (!added)
                        {
                            i = i + 1;
                            if (!selectedPoints.Contains(i))
                            {   // der andere Zwischenpunkt in einem Intervall
                                if ((this as ICurve).DistanceTo(vertex[i]) > precision)
                                {
                                    selectedPoints.Add(i);
                                    indexAdded = true;
                                }
                            }
                        }
                        lastk = k;
                    }
                }
                if (!indexAdded) return true;
            }
            return false; // darf nicht drankommen
        }
        /// <summary>
        /// Replaces this spline by an approximation with (usually) fewer poles: a cubic spline through a subset of its through
        /// points, or of its knot points (<see cref="KnotPoints"/>) when it has no through points, that deviates less than
        /// <paramref name="precision"/> from those points (see <see cref="Approximate(GeoPoint[], double)"/>). Useful for splines with many poles,
        /// e.g. from imported data.
        /// </summary>
        /// <param name="precision">Maximum allowed distance of the original through or knot points from the new spline</param>
        public void ReducePoles(double precision)
        {
            GeoPoint[] vertices;
            if (ThroughPoints3dExist) vertices = throughPoints3d.Clone() as GeoPoint[];
            else vertices = KnotPoints;
            Approximate(vertices, precision);
        }
        internal GeoPoint[] CreateThroughPoints()
        {
            // Versuchsstadium
            // es soll wohl soviele Durchgangspunkte wie Pole geben
            // knoten gibt es allerdings, abhängig vom Grad, mehr.
            // sicherlich gibt es mehrere Lösungen
            double di = (double)(knots.Length - 1) / (double)(poles.Length - 1);
            GeoPoint[] res = new GeoPoint[poles.Length];
            for (int i = 0; i < res.Length; i++)
            {
                int i0 = (int)Math.Floor(i * di);
                double r = i * di - i0;
                double par;
                if (i0 == knots.Length - 1) par = knots[i0];
                else par = knots[i0] + r * (knots[i0 + 1] - knots[i0]);
                res[i] = PointAtParam(par);
            }
            return res;
        }
        /// <summary>
        /// Returns the through point with the given index. Only valid when <see cref="ThroughPoints3dExist"/> is true.
        /// </summary>
        /// <param name="Index">Index of the through point, 0 to <see cref="ThroughPointCount"/>-1</param>
        /// <returns>The through point</returns>
        public GeoPoint GetThroughPoint(int Index)
        {
            return throughPoints3d[Index];
        }
        /// <summary>
        /// The number of through points, 0 when the spline has none (see <see cref="ThroughPoints3dExist"/>).
        /// </summary>
        public int ThroughPointCount
        {
            get
            {
                if (throughPoints3d == null) return 0;
                return throughPoints3d.Length;
            }
        }
        /// <summary>
        /// The points this spline was defined to pass through (see <see cref="ThroughPoints(GeoPoint[], int, bool, double[])"/>),
        /// or null when it was defined otherwise or the through points were invalidated (see
        /// <see cref="ThroughPoints3dExist"/>). The returned array is the internal one and must not be modified; use
        /// <see cref="SetThroughPoint"/> to move a point.
        /// </summary>
        public GeoPoint[] ThroughPoint
        {
            get
            {
                return throughPoints3d;
            }
        }
        /// <summary>
        /// The points of the curve at the knot values (<see cref="PointAtParam"/> of each entry of <see cref="Knots"/>), i.e. the
        /// junctions of the polynomial segments of the spline.
        /// </summary>
        public GeoPoint[] KnotPoints
        {
            get
            {
                GeoPoint[] res = new GeoPoint[knots.Length];
                for (int i = 0; i < knots.Length; ++i)
                {
                    res[i] = this.PointAtParam(knots[i]);
                }
                return res;
            }
        }
        /// <summary>
        /// true for a periodic spline: its knot vector wraps around, so the curve closes on itself smoothly. Setting it makes
        /// the spline periodic or clamped: when through points exist, the spline is recomputed through them; otherwise through
        /// points are derived from the curve first. If that fails, the knot multiplicities are adapted directly. The change is
        /// undoable and raises the change events.
        /// <para>
        /// This is not the same as being closed. A clamped spline whose end point equals its start point is closed but not
        /// periodic; <see cref="ICurve.IsClosed"/> answers whether the curve ends where it starts.
        /// </para>
        /// </summary>
        public bool IsPeriodic
        {
            get { return periodic; }
            set
            {
                if (periodic != value)
                {
                    using (new Changing(this, "IsPeriodic"))
                    {
                        bool done = false;
                        if (ThroughPoints3dExist)
                        {
                            done = ThroughPoints((GeoPoint[])throughPoints3d.Clone(), this.degree, value);
                        }
                        else
                        {   // opening only makes sense with through points: where else should the spline be opened
                            done = ThroughPoints(CreateThroughPoints(), this.degree, value);
                        }
                        if (!done)
                        {
                            if (multiplicities.Length > 1)
                            {	// whether this holds in general still has to be checked;
                                // the conditions are:
                                // 1.	the multiplicity coefficients are in the range 1 to Degree.
                                // However, on a non-periodic curve, the first and last multiplicities may be
                                // Degree + 1 (this is recommended if you want the curve to start
                                // and finish on the first and last poles),
                                // 2.	on a periodic curve the first and last multiplicities must be the same,
                                // 3.	on a non-periodic curve, the number of poles is equal to the sum of the
                                // multiplicity coefficients, minus Degree, minus 1,
                                // 4.	on a periodic curve, the number of poles is equal to the sum of knot
                                // multiplicities, excluding the last knot.
                                if (value)
                                {	// made periodic
                                    // condition 1
                                    if (multiplicities[0] >= degree) multiplicities[0] = degree - 1;
                                    // condition 2:
                                    multiplicities[multiplicities.Length - 1] = multiplicities[0];
                                    // condition 4:
                                    int sum = 0;
                                    for (int i = 0; i < multiplicities.Length - 1; ++i) sum += multiplicities[i];
                                    int j = 1;
                                    while (sum > poles.Length)
                                    {
                                        if (multiplicities[j] > 1)
                                        {
                                            --sum;
                                            --multiplicities[j];
                                        }
                                        if (sum > poles.Length)
                                        {	// the same at the other end
                                            if (multiplicities[multiplicities.Length - 1 - j] > 1)
                                            {
                                                --sum;
                                                --multiplicities[multiplicities.Length - j];
                                            }
                                        }
                                        ++j;
                                        if (j > multiplicities.Length / 2) j = 0;
                                    }
                                    while (sum < poles.Length)
                                    {
                                        ++sum;
                                        ++multiplicities[j];
                                        if (sum < poles.Length - 1)
                                        {	// the same at the other end
                                            ++sum;
                                            ++multiplicities[multiplicities.Length - j];
                                        }
                                        ++j;
                                        if (j > multiplicities.Length / 2) j = 1;
                                    }
                                    // condition 2 (as above)
                                    multiplicities[multiplicities.Length - 1] = multiplicities[0];
                                }
                                else
                                {	// made non-periodic
                                    // condition 3 must hold
                                    int sum = 0;
                                    for (int i = 0; i < multiplicities.Length; ++i) sum += multiplicities[i];
                                    // 3.	on a non-periodic curve, the number of poles is equal to the sum of the
                                    // multiplicity coefficients, minus Degree, minus 1,
                                    int dif = poles.Length - (sum - degree - 1);
                                    int j = 0; // first increase the two outer ones
                                    while (dif > 0)
                                    {
                                        --dif;
                                        ++multiplicities[j];
                                        if (dif > 0)
                                        {
                                            --dif;
                                            ++multiplicities[multiplicities.Length - 1 - j];
                                        }
                                        ++j;
                                        if (j > multiplicities.Length / 2) j = 1; // no longer the two outer ones
                                    }
                                    j = 1;
                                    while (dif < 0)
                                    {
                                        if (multiplicities[j] > 1)
                                        {
                                            ++dif;
                                            --multiplicities[j];
                                        }
                                        if (dif < 0)
                                        {
                                            if (multiplicities[multiplicities.Length - 1 - j] > 1)
                                            {
                                                ++dif;
                                                --multiplicities[multiplicities.Length - 1 - j];
                                            }
                                        }
                                        ++j;
                                        if (j > multiplicities.Length / 2) j = 0; // jetzt auch die beiden äußeren
                                    }
                                }
                            }
                        }
                        periodic = value;
                    }
                }
            }
        }
        internal double[] ThroughPointsParam
        {
            get
            {
                return throughPointsParam;
            }
        }
        internal void FromNurbs(Nurbs<GeoPoint, GeoPointPole> nbs, double startParam, double endParam)
        {
            this.InvalidateSecondaryData();
            nubs3d = nbs;
            FromNurbs(Plane.XYPlane);
            this.startParam = startParam;
            this.endParam = endParam;
        }
        internal void FromNurbs(Nurbs<GeoPointH, GeoPointHPole> nbs, double startParam, double endParam)
        {
            this.InvalidateSecondaryData();
            nurbs3d = nbs;
            FromNurbs(Plane.Invalid);
            this.startParam = startParam;
            this.endParam = endParam;
        }
        private void FromNurbs(Plane pl)
        {
            // das alles gilt nicht mehr:
            interpol = null;
            interdir = null;
            interparam = null;
            throughPoints3d = null;
            length = double.MinValue;

            if (nubs3d != null)
            {
                poles = nubs3d.Poles;
                double[] flatknots = nubs3d.UKnots;
                List<double> hknots = new List<double>();
                List<int> hmult = new List<int>();
                for (int i = 0; i < flatknots.Length; ++i)
                {
                    if (i == 0)
                    {
                        hknots.Add(flatknots[i]);
                        hmult.Add(1);
                    }
                    else
                    {
                        if (flatknots[i] == hknots[hknots.Count - 1])
                        {
                            ++hmult[hmult.Count - 1];
                        }
                        else
                        {
                            hknots.Add(flatknots[i]);
                            hmult.Add(1);
                        }
                    }
                }
                // weights wieder rausschmeißen, aber z.Z. gibt es noch Probleme, wenn null
                weights = new double[poles.Length];
                for (int i = 0; i < weights.Length; ++i)
                {
                    weights[i] = 1.0;
                }
                knots = hknots.ToArray();
                multiplicities = hmult.ToArray();
                this.degree = nubs3d.UDegree;
                this.periodic = false; // woher nehmen?
                this.startParam = knots[0];
                this.endParam = knots[knots.Length - 1];
                nubs3d.InitDeriv1();
            }
            else if (nurbs3d != null)
            {
                poles = new GeoPoint[nurbs3d.Poles.Length];
                for (int i = 0; i < poles.Length; ++i)
                {
                    poles[i] = (GeoPoint)nurbs3d.Poles[i];
                }
                weights = new double[poles.Length];
                for (int i = 0; i < weights.Length; ++i)
                {
                    weights[i] = nurbs3d.Poles[i].w;
                }
                double[] flatknots = nurbs3d.UKnots;
                List<double> hknots = new List<double>();
                List<int> hmult = new List<int>();
                for (int i = 0; i < flatknots.Length; ++i)
                {
                    if (i == 0)
                    {
                        hknots.Add(flatknots[i]);
                        hmult.Add(1);
                    }
                    else
                    {
                        if (flatknots[i] == hknots[hknots.Count - 1])
                        {
                            ++hmult[hmult.Count - 1];
                        }
                        else
                        {
                            hknots.Add(flatknots[i]);
                            hmult.Add(1);
                        }
                    }
                }
                knots = hknots.ToArray();
                multiplicities = hmult.ToArray();
                this.degree = nurbs3d.UDegree;
                this.periodic = false; // woher nehmen?
                this.startParam = knots[0];
                this.endParam = knots[knots.Length - 1];
                nurbs3d.InitDeriv1();
            }
            else if (nubs2d != null)
            {
                // Plane pl = (this as ICurve).GetPlane();
                poles = new GeoPoint[nubs2d.Poles.Length];
                for (int i = 0; i < poles.Length; ++i)
                {
                    poles[i] = pl.ToGlobal(nubs2d.Poles[i]);
                }
                weights = new double[poles.Length];
                for (int i = 0; i < weights.Length; ++i)
                {
                    weights[i] = 1.0;
                }
                double[] flatknots = nubs2d.UKnots;
                List<double> hknots = new List<double>();
                List<int> hmult = new List<int>();
                for (int i = 0; i < flatknots.Length; ++i)
                {
                    if (i == 0)
                    {
                        hknots.Add(flatknots[i]);
                        hmult.Add(1);
                    }
                    else
                    {
                        if (flatknots[i] == hknots[hknots.Count - 1])
                        {
                            ++hmult[hmult.Count - 1];
                        }
                        else
                        {
                            hknots.Add(flatknots[i]);
                            hmult.Add(1);
                        }
                    }
                }
                knots = hknots.ToArray();
                multiplicities = hmult.ToArray();
                this.degree = nubs2d.UDegree;
                this.periodic = false; // woher nehmen?
                this.startParam = knots[0];
                this.endParam = knots[knots.Length - 1];
                nubs2d.InitDeriv1();
            }
            else if (nurbs2d != null)
            {
                // Plane pl = (this as ICurve).GetPlane();
                poles = new GeoPoint[nurbs2d.Poles.Length];
                for (int i = 0; i < poles.Length; ++i)
                {
                    poles[i] = pl.ToGlobal((GeoPoint2D)nurbs2d.Poles[i]);
                }
                weights = new double[poles.Length];
                for (int i = 0; i < weights.Length; ++i)
                {
                    weights[i] = nurbs2d.Poles[i].w;
                }
                double[] flatknots = nurbs2d.UKnots;
                List<double> hknots = new List<double>();
                List<int> hmult = new List<int>();
                for (int i = 0; i < flatknots.Length; ++i)
                {
                    if (i == 0)
                    {
                        hknots.Add(flatknots[i]);
                        hmult.Add(1);
                    }
                    else
                    {
                        if (flatknots[i] == hknots[hknots.Count - 1])
                        {
                            ++hmult[hmult.Count - 1];
                        }
                        else
                        {
                            hknots.Add(flatknots[i]);
                            hmult.Add(1);
                        }
                    }
                }
                knots = hknots.ToArray();
                multiplicities = hmult.ToArray();
                this.degree = nurbs2d.UDegree;
                this.periodic = false; // woher nehmen?
                this.startParam = knots[0];
                this.endParam = knots[knots.Length - 1];
                nurbs2d.InitDeriv1();
            }

            // DEBUG:
            for (int i = 1; i < knots.Length; ++i)
            {
                if (knots[i] < knots[i - 1])
                {
                    knots[i] = knots[i - 1];
                    // throw new ApplicationException("wrong order of knots");
                }
            }
        }
#if DEBUG
        public void DebugTest()
        {
            ExplicitPCurve3D exp3d = (this as IExplicitPCurve3D).GetExplicitPCurve3D();
            for (int i = 0; i < 10000; i++)
            {
                double tst = (i * (1.0 / 10000.0)) * (knots[knots.Length - 1] - knots[0]) + knots[0];
                GeoPoint p = PointAtParam(tst);
                double pos = exp3d.PositionOf(p, tst, out double dist);
            }
        }
#endif

        #endregion
        private enum DisplayMode { showThroughPoints = 0x01, showPoles = 0x02 };
        private DisplayMode displayMode;
        /// <summary>
        /// Controls whether the through points and the poles (the control polygon) are displayed together with the curve, e.g.
        /// while the spline is being constructed interactively. This is a display setting only: it does not change the geometry
        /// and is not saved with the object.
        /// </summary>
        /// <param name="showThroughPoints">true to display the through points</param>
        /// <param name="showPoles">true to display the poles</param>
        public void ShowPoints(bool showThroughPoints, bool showPoles)
        {
            displayMode = (DisplayMode)0;
            if (showThroughPoints)
            {
                displayMode |= DisplayMode.showThroughPoints;
            }
            if (showPoles)
            {
                displayMode |= DisplayMode.showPoles;
            }
        }
        #region IGeoObject Members
        /// <inheritdoc/>
        public override void Modify(ModOp m)
        {
            using (new Changing(this, "ModifyInverse", m))
            {
                for (int i = 0; i < poles.Length; ++i)
                {
                    poles[i] = m * poles[i];
                }
                if (ThroughPoints3dExist)
                {
                    for (int i = 0; i < throughPoints3d.Length; ++i)
                    {
                        throughPoints3d[i] = m * throughPoints3d[i];
                    }
                }
            }
        }
        /// <inheritdoc/>
        public override IGeoObject Clone()
        {
            if (poles == null) return null; // es kommt ein Clone von einem noch nicht fertig initialisierten BSpline
            BSpline res = Construct();
            ++res.isChanging; // damit kine endlos rekursion entsteht
            res.poles = (GeoPoint[])this.poles.Clone(); // neues array, alte Werte
            res.weights = (double[])this.weights.Clone();
            res.knots = (double[])this.knots.Clone();
            res.multiplicities = (int[])this.multiplicities.Clone();
            res.degree = this.degree;
            res.periodic = this.periodic;
            res.startParam = this.startParam;
            res.endParam = this.endParam;
            res.maxDegree = this.maxDegree;
            if (this.throughPoints3d != null) res.throughPoints3d = (GeoPoint[])this.throughPoints3d.Clone();
            if (this.throughPointsParam != null) res.throughPointsParam = (double[])this.throughPointsParam.Clone();
            if (this.direction3D != null) res.direction3D = (GeoVector[])this.direction3D.Clone();
            res.CopyAttributes(this);
            --res.isChanging;
            return res;
        }
        /// <inheritdoc/>
        public override void CopyGeometry(IGeoObject ToCopyFrom)
        {
            using (new Changing(this))
            {
                BSpline cpy = ToCopyFrom as BSpline; // muss gehen!
                poles = (GeoPoint[])cpy.poles.Clone(); // neues array, alte Werte
                weights = (double[])cpy.weights.Clone();
                knots = (double[])cpy.knots.Clone();
                multiplicities = (int[])cpy.multiplicities.Clone();
                degree = cpy.degree;
                periodic = cpy.periodic;
                startParam = cpy.startParam;
                endParam = cpy.endParam;
                maxDegree = cpy.maxDegree;
                if (cpy.throughPoints3d != null) throughPoints3d = (GeoPoint[])cpy.throughPoints3d.Clone();
                if (cpy.direction3D != null) direction3D = (GeoVector[])cpy.direction3D.Clone();
            }
        }
        /// <inheritdoc/>
        public override IPropertyEntry GetPropertyEntry(IFrame Frame)
        {
            return new ShowPropertyBSpline(this, Frame);
        }
        /// <inheritdoc/>
        public override void CopyAttributes(IGeoObject ToCopyFrom)
        {
            base.CopyAttributes(ToCopyFrom);
        }
        /// <inheritdoc/>
        public override void FindSnapPoint(SnapPointFinder spf)
        {
            if (!spf.Accept(this)) return;
            ICurve cv = this as ICurve;
            if (spf.SnapToObjectCenter)
            {
                GeoPoint Center = cv.PointAt(0.5);
                spf.Check(Center, this, SnapPointFinder.DidSnapModes.DidSnapToObjectCenter);
            }
            if (spf.SnapToObjectSnapPoint)
            {
                spf.Check(cv.StartPoint, this, SnapPointFinder.DidSnapModes.DidSnapToObjectSnapPoint);
                spf.Check(cv.EndPoint, this, SnapPointFinder.DidSnapModes.DidSnapToObjectSnapPoint);
            }
            if (spf.SnapToDropPoint && spf.BasePointValid)
            {
                if ((this as ICurve).GetPlanarState() == PlanarState.Planar)
                {
                    Plane pl = (this as ICurve).GetPlane();
                    if (Precision.IsPointOnPlane(spf.BasePoint, pl))
                    {
                        ICurve2D prcv = cv.GetProjectedCurve(pl);
                        GeoPoint2D[] fp = prcv.PerpendicularFoot(pl.Project(spf.BasePoint));
                        for (int i = 0; i < fp.Length; ++i)
                        {
                            GeoPoint toTest = pl.ToGlobal(fp[i]);
                            spf.Check(toTest, this, SnapPointFinder.DidSnapModes.DidSnapToDropPoint);
                        }
                    }
                }
            }
            if (spf.SnapToObjectPoint)
            {
                double pos = (this as ICurve).PositionOf(spf.SourcePoint3D);
                if (pos >= 0.0 && pos <= 1.0)
                    spf.Check((this as ICurve).PointAt(pos), this, SnapPointFinder.DidSnapModes.DidSnapToObjectPoint);
                //				if (plane!=null)
                //				{
                //					Plane pl = plane;
                //					ICurve2D prcv = cv.GetProjectedCurve(plane);
                //					GeoPoint2D p2d = pl.Project(spf.SourcePoint3D);
                //					double par = prcv.PositionOf(p2d);
                //					if (prcv.IsParameterOnCurve(par))
                //					{
                //						GeoPoint toTest = pl.ToGlobal(prcv.PointAt(par));
                //						spf.Check(toTest,this,SnapPointFinder.DidSnapModes.DidSnapToObjectPoint);
                //					}
                //				}
            }
            if (spf.SnapToTangentPoint && spf.BasePointValid)
            {
                if ((this as ICurve).GetPlanarState() == PlanarState.Planar)
                {
                    Plane pl = (this as ICurve).GetPlane();
                    if (Precision.IsPointOnPlane(spf.BasePoint, pl))
                    {
                        ICurve2D prcv = cv.GetProjectedCurve(plane.Value);
                        GeoPoint2D[] fp = prcv.TangentPoints(pl.Project(spf.BasePoint), spf.SourcePoint);
                        for (int i = 0; i < fp.Length; ++i)
                        {
                            GeoPoint toTest = pl.ToGlobal(fp[i]);
                            spf.Check(toTest, this, SnapPointFinder.DidSnapModes.DidSnapToTangentPoint);
                        }
                    }
                }
            }
        }
        /// <inheritdoc/>
        public override BoundingBox GetBoundingBox()
        {
            if (extent.IsEmpty && poles != null)
            {
                extent = BoundingBox.Empty;
                double[] extx = (this as ICurve).GetExtrema(GeoVector.XAxis);
                double[] exty = (this as ICurve).GetExtrema(GeoVector.YAxis);
                double[] extz = (this as ICurve).GetExtrema(GeoVector.ZAxis);
                BoundingBox res = BoundingBox.Empty;
                for (int i = 0; i < extx.Length; ++i)
                {
                    extent.MinMax((this as ICurve).PointAt(extx[i]));
                }
                for (int i = 0; i < exty.Length; ++i)
                {
                    extent.MinMax((this as ICurve).PointAt(exty[i]));
                }
                for (int i = 0; i < extz.Length; ++i)
                {
                    extent.MinMax((this as ICurve).PointAt(extz[i]));
                }
                extent.MinMax((this as ICurve).StartPoint);
                extent.MinMax((this as ICurve).EndPoint);

                //ICurve2D xycurve = (this as ICurve).GetProjectedCurve(Plane.XYPlane);
                //BoundingRect extxy = xycurve.GetExtent();
                //ICurve2D xzcurve = (this as ICurve).GetProjectedCurve(Plane.XZPlane);
                //BoundingRect extxz = xzcurve.GetExtent();
                //extent.Xmin = extxy.Left;
                //extent.Xmax = extxy.Right;
                //extent.Ymin = extxy.Bottom;
                //extent.Ymax = extxy.Top;
                //extent.Zmin = extxz.Bottom;
                //extent.Zmax = extxz.Top;
            }
            return extent;
        }
        /// <summary>
        /// Signature of the <see cref="OnPaintTo3D"/> hook. The handler returns true when it has painted the spline itself, false
        /// to let the default painting in <see cref="PaintTo3D(IPaintTo3D)"/> proceed.
        /// </summary>
        /// <param name="toPaint">The spline to paint</param>
        /// <param name="paintTo3D">The paint interface to paint to</param>
        /// <returns>true if the painting is done, false for the default painting</returns>
        public delegate bool PaintTo3DDelegate(BSpline toPaint, IPaintTo3D paintTo3D);
        /// <summary>
        /// Static hook called at the beginning of <see cref="PaintTo3D(IPaintTo3D)"/> for every spline. Set it to replace or
        /// extend the way splines are displayed; when the handler returns true, the default painting is skipped.
        /// </summary>
        public static PaintTo3DDelegate OnPaintTo3D;
        /// <inheritdoc/>
        public override void PaintTo3D(IPaintTo3D paintTo3D)
        {
            if (poles == null) return; // gibts noch nicht
            if (OnPaintTo3D != null && OnPaintTo3D(this, paintTo3D)) return;
            if (!paintTo3D.SelectMode)
            {
                if (colorDef != null) paintTo3D.SetColor(colorDef.Color);
            }
            // always set both, null included: an object without line width or pattern must not keep those of the object painted before
            paintTo3D.SetLineWidth(lineWidth);
            paintTo3D.SetLinePattern(linePattern);
            try
            {
                GeoPoint[] points = GetCashedApproximation(paintTo3D.Precision);
                paintTo3D.Polyline(points);
            }
            catch (ApplicationException) { }
        }
        /// <inheritdoc/>
        public override void PrepareDisplayList(double precision)
        {
            GetCashedApproximation(precision);
        }
        /// <inheritdoc/>
        public override IQuadTreeInsertableZ GetQuadTreeItem(Projection projection, ExtentPrecision extentPrecision)
        {
            return new QuadTreeBSpline(this, (this as ICurve).GetProjectedCurve(projection.ProjectionPlane) as BSpline2D, projection);
        }
        /// <inheritdoc/>
        public override Style.EDefaultFor PreferredStyle
        {
            get
            {
                return Style.EDefaultFor.Curves;
            }
        }
        #endregion
        #region IOctTreeInsertable members
        /// <inheritdoc/>
        public override BoundingBox GetExtent(double precision)
        {
            return GetBoundingBox();
        }
        /// <inheritdoc/>
        public override bool HitTest(ref BoundingBox cube, double precision)
        {
            return this.TetraederHull.HitTest(cube);
        }
        /// <inheritdoc/>
        public override bool HitTest(Projection projection, BoundingRect rect, bool onlyInside)
        {
            ICurve2D c2d = (this as ICurve).GetProjectedCurve(projection.ProjectionPlane);
            if (onlyInside) return c2d.GetExtent() <= rect;
            else return c2d.HitTest(ref rect, false);
        }
        /// <inheritdoc/>
        public override bool HitTest(Projection.PickArea area, bool onlyInside)
        {
            return this.TetraederHull.HitTest(area, onlyInside);
        }
        /// <inheritdoc/>
        public override double Position(GeoPoint fromHere, GeoVector direction, double precision)
        {
            if ((this as ICurve).GetPlanarState() == PlanarState.Planar)
            {
                Plane plane = (this as ICurve).GetPlane();
                if (plane.Intersect(fromHere, direction, out GeoPoint p))
                {
                    return Geometry.LinePar(fromHere, direction, p); // nicht getestet ob BSpline auch getroffen
                }
                else
                {
                    Plane nrm = new Plane(fromHere, direction, plane.Normal);
                    double[] ips = (this as ICurve).GetPlaneIntersection(nrm);
                    double res = double.MaxValue;
                    for (int i = 0; i < ips.Length; i++)
                    {
                        GeoPoint ip = (this as ICurve).PointAt(ips[i]);
                        double d = Geometry.LinePar(fromHere, direction, ip);
                        if (d < res) res = d;
                    }
                    return res;
                }
            }
            else
            {
                GeoPoint[] vertex = GetCashedApproximation(precision);
                double res = double.MaxValue;
                for (int i = 0; i < vertex.Length - 1; ++i)
                {
                    double pos1, pos2;
                    double d = Geometry.DistLL(vertex[i], vertex[i + 1] - vertex[i], fromHere, direction, out pos1, out pos2);
                    if (pos1 >= 0.0 && pos1 <= 1.0 && pos2 < res) res = pos2;
                }
                return res;
            }
        }
        #endregion
        #region ISerializable Members
        /// <summary>
        /// Constructor required by deserialization
        /// </summary>
        /// <param name="info">SerializationInfo</param>
        /// <param name="context">StreamingContext</param>
        protected BSpline(SerializationInfo info, StreamingContext context)
            : base(context)
        {
            SerializationInfoEnumerator e = info.GetEnumerator();
            while (e.MoveNext())
            {
                switch (e.Name)
                {
                    default:
                        base.SetSerializationValue(e.Name, e.Value);
                        break;
                    case "Poles":
                        poles = (GeoPoint[])e.Value;
                        break;
                    case "Weights":
                        weights = e.Value as double[];
                        break;
                    case "Knots":
                        knots = e.Value as double[];
                        break;
                    case "Multiplicities":
                        multiplicities = e.Value as int[];
                        break;
                    case "Degree":
                        degree = info.GetInt32(e.Name);
                        break;
                    case "Periodic":
                        periodic = InfoReader.ReadBool(e.Value);
                        break;
                    case "StartParam":
                        startParam = info.GetDouble(e.Name);
                        break;
                    case "EndParam":
                        endParam = info.GetDouble(e.Name);
                        break;
                    case "ThroughPoints3d":
                        throughPoints3d = e.Value as GeoPoint[];
                        break;
                    case "Direction3D":
                        direction3D = e.Value as GeoVector[];
                        break;
                    case "ThroughPointsParam":
                        throughPointsParam = e.Value as double[];
                        break;
                    case "Plane":
                        plane = (Plane)e.Value;
                        break;
                    case "ColorDef":
                        colorDef = e.Value as ColorDef;
                        break;
                    case "LineWidth":
                        lineWidth = e.Value as LineWidth;
                        break;
                    case "LinePattern":
                        linePattern = e.Value as LinePattern;
                        break;
                }
            }
            extent = BoundingBox.Empty;
            if (Constructed != null) Constructed(this);
        }
        /// <summary>
        /// Writes the data of this object for the legacy binary serialization (<see cref="System.Runtime.Serialization.ISerializable"/>).
        /// Files are written in the JSON format (<see cref="IJsonSerialize"/>) now; the binary format is still read.
        /// </summary>
        /// <param name="info">receives the data</param>
        /// <param name="context">the destination of the serialization</param>
        public override void GetObjectData(SerializationInfo info, StreamingContext context)
        {
            base.GetObjectData(info, context);
            // zuerst die Hauptwerte
            info.AddValue("Poles", poles);
            info.AddValue("Weights", weights);
            info.AddValue("Knots", knots);
            info.AddValue("Multiplicities", multiplicities);
            info.AddValue("Degree", degree);
            info.AddValue("Periodic", periodic);
            info.AddValue("StartParam", startParam);
            info.AddValue("EndParam", endParam);
            if (throughPoints3d != null)
            {
                info.AddValue("ThroughPoints3d", throughPoints3d);
                info.AddValue("Direction3D", direction3D);
                info.AddValue("ThroughPointsParam", throughPointsParam);
            }
            //			if (throughPoints2d!=null)
            //			{
            //				info.AddValue("Plane",plane);
            //				info.AddValue("ThroughPoints2d",throughPoints2d);
            //				info.AddValue("Direction2D",direction2D);
            //			}
            info.AddValue("ColorDef", colorDef);
            info.AddValue("LineWidth", lineWidth);
            info.AddValue("LinePattern", linePattern);
        }
        #endregion
        #region ICurve Members
        /// <summary>
        /// Returns the point at the provided parameter. Unlike the <see cref="ICurve"/> method <see cref="ICurve.PointAt"/>
        /// this Method takes a parameter in the natural space of the BSpline.
        /// </summary>
        /// <param name="param">Parameter to get the point for</param>
        /// <returns>The resulting point</returns>
        public GeoPoint PointAtParam(double param)
        {
            if (param == knots[0]) return poles[0];
            if (param == knots[knots.Length - 1]) return poles[poles.Length - 1];
            lock (this)
            {
                if (!nurbsHelper) MakeNurbsHelper();
                if (plane.HasValue && (nubs2d != null | nurbs2d != null))
                {
                    if (nubs2d != null)
                    {
                        return plane.Value.ToGlobal(nubs2d.CurvePoint(param));
                    }
                    else
                    {
                        return plane.Value.ToGlobal((GeoPoint2D)nurbs2d.CurvePoint(param));
                    }
                }
                else
                {
                    if (nubs3d != null)
                    {
                        return nubs3d.CurvePoint(param);
                    }
                    else
                    {
                        return nurbs3d.CurvePoint(param);
                    }
                }
            }
        }
        private void PointDirAtParam(double param, out GeoPoint point, out GeoVector dir)
        {
            lock (bSplineLock)
            {
                if (!nurbsHelper) MakeNurbsHelper();
                if (plane.HasValue && (nubs2d != null | nurbs2d != null))
                {
                    if (nubs2d != null)
                    {
                        GeoPoint2D point2d, dir2d;
                        nubs2d.CurveDeriv1(param, out point2d, out dir2d);
                        point = plane.Value.ToGlobal(point2d);
                        dir = plane.Value.ToGlobal(dir2d.ToVector());
                        return;
                    }
                    else
                    {
                        GeoPoint2DH point2d, dir2d;
                        nurbs2d.CurveDeriv1(param, out point2d, out dir2d);
                        point = plane.Value.ToGlobal((GeoPoint2D)point2d);
                        dir = plane.Value.ToGlobal((GeoVector2D)dir2d);
                        return;
                    }
                }
                else
                {
                    if (nubs3d != null)
                    {
                        GeoPoint pdir;
                        nubs3d.CurveDeriv1(param, out point, out pdir);
                        dir = pdir.ToVector();
                        return;
                    }
                    else
                    {
                        GeoPointH pointh, dirh;
                        nurbs3d.CurveDeriv1(param, out pointh, out dirh);
                        point = (GeoPoint)pointh;
                        dir = (GeoVector)dirh;
                        return;
                    }
                }
            }
        }
        GeoPoint ICurve.StartPoint
        {
            get
            {
                return PointAtParam(startParam);
            }
            set
            {
                using (new Changing(this, typeof(ICurve), "StartPoint", poles[0]))
                {
                    poles[0] = value; // davon ausgehend, dass das auch immer der Startpunkt ist, sollte aber auch immer so sein
                }
            }
        }
        GeoPoint ICurve.EndPoint
        {
            get
            {
                return PointAtParam(endParam);
            }
            set
            {
                using (new Changing(this, typeof(ICurve), "EndPoint", poles[poles.Length - 1]))
                {
                    poles[poles.Length - 1] = value;
                }
            }
        }
        /// <summary>
        /// The derivative at the start. Where it vanishes (coinciding first poles) it says nothing about the direction,
        /// and the unit vector of the tangent there is returned instead, like <see cref="BSpline2D.StartDirection"/>.
        /// </summary>
        GeoVector ICurve.StartDirection
        {
            get
            {
                GeoPoint p;
                GeoVector v;
                PointDirAtParam(startParam, out p, out v);
                return v.Length > NegligibleDerivative() ? v : TangentInside(startParam + 1e-8 * (endParam - startParam), v);
            }
        }
        /// <summary>
        /// The derivative at the end. Where it vanishes (coinciding last poles) it says nothing about the direction,
        /// and the unit vector of the tangent there is returned instead, like <see cref="BSpline2D.EndDirection"/>.
        /// </summary>
        GeoVector ICurve.EndDirection
        {
            get
            {
                GeoPoint p;
                GeoVector v;
                PointDirAtParam(endParam, out p, out v);
                return v.Length > NegligibleDerivative() ? v : TangentInside(endParam - 1e-8 * (endParam - startParam), v);
            }
        }
        /// <summary>
        /// The length below which a first derivative counts as vanished, see <see cref="BSpline2D"/>.
        /// </summary>
        private double NegligibleDerivative()
        {
            return 1e-9 * CADability.GeoPoint.Distance(poles) / (endParam - startParam);
        }
        /// <summary>
        /// The unit vector of the derivative at <paramref name="par"/>, close to an end point where the derivative
        /// vanishes, or <paramref name="fallback"/>, when that vanishes as well.
        /// </summary>
        private GeoVector TangentInside(double par, GeoVector fallback)
        {
            PointDirAtParam(par, out _, out GeoVector v);
            return v.IsNullVector() ? fallback : v.Normalized;
        }
        GeoVector ICurve.DirectionAt(double Position)
        {
            GeoPoint p;
            GeoVector v;
            PointDirAtParam(startParam + Position * (endParam - startParam), out p, out v);
            return (endParam - startParam) * v; // Länge des Vektors auf eine Änderung von 1 im normierten Parameterraum (0..1)
        }
        GeoPoint ICurve.PointAt(double Position)
        {
            return PointAtParam(startParam + Position * (endParam - startParam));
        }
        /// <summary>
        /// Improves a position of the point of the curve closest to <paramref name="p"/> with a few Newton steps. A step
        /// is only taken when it brings the point closer, so the result is never worse than <paramref name="position"/>.
        /// </summary>
        private double RefinePosition(GeoPoint p, double position)
        {
            double par = startParam + position * (endParam - startParam);
            PointDirAtParam(par, out GeoPoint point, out GeoVector deriv);
            double dist = point | p;
            for (int i = 0; i < 8 && dist > 0.0; i++)
            {
                double d2 = deriv * deriv;
                if (d2 == 0.0) break;
                double next = Math.Max(startParam, Math.Min(endParam, par + ((p - point) * deriv) / d2));
                PointDirAtParam(next, out GeoPoint nextPoint, out GeoVector nextDeriv);
                double nextDist = nextPoint | p;
                if (nextDist >= dist) break;
                par = next;
                point = nextPoint;
                deriv = nextDeriv;
                dist = nextDist;
            }
            return (par - startParam) / (endParam - startParam);
        }
        /// <summary>
        /// Whether two consecutive poles coincide, which makes the derivative vanish where the curve passes through
        /// them, see <see cref="ICurve.PositionOf(GeoPoint)"/>.
        /// </summary>
        private bool HasCoincidingPoles()
        {
            for (int i = 1; i < poles.Length; i++)
            {
                if ((poles[i] | poles[i - 1]) < Precision.eps) return true;
            }
            return false;
        }
        double ICurve.PositionOf(GeoPoint p, Plane pl)
        {
            BSpline2D bsp2d = (this as ICurve).GetProjectedCurve(pl) as BSpline2D;
            return bsp2d.PositionOf(pl.Project(p));
        }
        /// <summary>
        /// Returns the position on the curve (0 at the start point, 1 at the end point, as used by <see cref="ICurve.PointAt"/>)
        /// of the through point with the given index. The positions are only known for splines created by
        /// <see cref="ThroughPoints(GeoPoint[], int, bool, double[])"/>, which records the parameters of its through points;
        /// for all other splines 0.0 is returned.
        /// </summary>
        /// <param name="ind">Index of the through point</param>
        /// <returns>The position of that point on the curve, or 0.0 when unknown</returns>
        public double PositionOfThroughPoint(int ind)
        {
            if (throughPointsParam != null) return (throughPointsParam[ind] - startParam) / (endParam - startParam);
            return 0.0;
        }
        double[] MultiParameterOf(GeoPoint p)
        {
            List<double> res = new List<double>();

            if (this.IsSingular) return res.ToArray();
            if (interpol == null) MakeInterpol();
            // zuerst die Sehnen der Interpolation verwenden
            for (int i = 0; i < interpol.Length - 1; ++i)
            {
                GeoPoint dr = Geometry.DropPL(p, interpol[i], interpol[i + 1]);
                double par = Geometry.LinePar(interpol[i], interpol[i + 1] - interpol[i], dr);
                if (par > -0.2 && par < 1.2)
                {
                    int notConverging = 0;
                    double pos = interparam[i] + par * (interparam[i + 1] - interparam[i]);
                    if (pos < startParam || pos > endParam) continue;
                    // pos ist jetzt ein guter Anfangswert für die Suche
                    GeoPoint pp;
                    GeoVector pdir;
                    PointDirAtParam(pos, out pp, out pdir);
                    double dist = Geometry.Dist(p, pp);
                    if (dist == 0.0)
                    {   // hit the first time exactely
                        res.Add(pos);
                    }
                    while (dist > 0.0)
                    {
                        par = Geometry.LinePar(pp, pdir, p);
                        if (Math.Abs(par) < (endParam - startParam) * 1e-10)
                        {
                            res.Add(pos);
                            break;
                        }
                        pos += par;
                        if (pos < startParam || pos > endParam) break; // rausgelaufen
                        GeoPoint ppp;
                        GeoVector ppdir;
                        PointDirAtParam(pos, out ppp, out ppdir);
                        double dd = Geometry.Dist(p, ppp);
                        if (dd >= dist)
                        {   // hier abbrechen, da nicht mehr konvergent
                            if (Math.Abs(par) < (endParam - startParam) * 1e-10)
                            {
                                res.Add(pos);
                                break;
                            }
                            else
                            {
                                if (notConverging > 3) break;
                                else
                                {
                                    ++notConverging;
                                    pdir = ppdir;
                                    pp = ppp;
                                    dist = dd;
                                }
                            }
                        }
                        else
                        {
                            pdir = ppdir;
                            pp = ppp;
                            dist = dd;
                        }
                        if (dist == 0.0)
                        {   // sonst bricht das oben ab und bestdist wird nicht gesetzt
                            res.Add(pos);
                            break;
                        }
                    }
                }
            }
            if (Geometry.Dist((this as ICurve).StartPoint, p) < Precision.eps)
            {
                res.Add(startParam);
            }
            if (Geometry.Dist((this as ICurve).EndPoint, p) < Precision.eps)
            {
                res.Add(endParam);
            }

            return res.ToArray();
        }
        double ICurve.PositionOf(GeoPoint p)
        {
            if (HasCoincidingPoles() && (this as ICurve).GetPlanarState() == PlanarState.Planar)
            {
                // The tetrahedron hull relies on the tangents at its base points and may fail where the derivative
                // vanishes (coinciding poles, issue 173). The projection of a planar spline to its plane has the same
                // parametrization (see GetProjectedCurve), the point of the curve closest to p is the one closest to
                // the projection of p, and BSpline2D handles these points.
                Plane pl = (this as ICurve).GetPlane();
                BSpline2D c2d = inOwnPlane;
                if (c2d == null) inOwnPlane = c2d = (this as ICurve).GetProjectedCurve(pl) as BSpline2D;
                if (c2d != null)
                {
                    double pos = c2d.PositionOf(pl.Project(p));
                    if (!double.IsNaN(pos) && pos != double.MaxValue) return RefinePosition(p, pos);
                }
            }
            double tpos = TetraederHull.PositionOf(p);
            if (tpos != double.MaxValue) return tpos;
            if (this.IsSingular)
            {
                return Geometry.LinePar(poles[0], poles[poles.Length - 1], p);
                // return 0.0;
            }
            if (interpol == null) MakeInterpol();
            // zuerst die Sehnen der Interpolation verwenden
            double bestdist = double.MaxValue;
            double bestpar = 0.0;
            for (int i = 0; i < interpol.Length - 1; ++i)
            {
                GeoPoint dr = Geometry.DropPL(p, interpol[i], interpol[i + 1]);
                double par = Geometry.LinePar(interpol[i], interpol[i + 1] - interpol[i], dr);
                if (par > -0.2 && par < 1.2)
                {
                    double pos = interparam[i] + par * (interparam[i + 1] - interparam[i]);
                    if (pos < startParam || pos > endParam) continue;
                    // pos ist jetzt ein guter Anfangswert für die Suche

                    // even with a cached ExplicitPCurve3D the simple Newton here is faster than the polynomial root calculation by a factor of 4!!!
                    // pos = (this as IExplicitPCurve3D).GetExplicitPCurve3D().PositionOf(p, pos, out double pdist);
                    //if (pos != double.MaxValue)
                    //{
                    //    if (pdist < bestdist)
                    //    {
                    //        bestdist = pdist;
                    //        bestpar = pos;
                    //    }
                    //}
                    //else
                    {
                        GeoPoint pp;
                        GeoVector pdir;
                        PointDirAtParam(pos, out pp, out pdir);
                        double dist = Geometry.Dist(p, pp);
                        if (dist < bestdist)
                        {
                            bestdist = dist;
                            bestpar = pos;
                        }
                        while (dist > 0.0)
                        {
                            par = Geometry.LinePar(pp, pdir, p);
                            if (Math.Abs(par) < (endParam - startParam) * 1e-10)
                            {
                                if (dist < bestdist)
                                {
                                    bestdist = dist;
                                    bestpar = pos;
                                }
                                break;
                            }
                            pos += par;
                            if (pos < startParam || pos > endParam) break; // rausgelaufen
                            GeoPoint ppp;
                            GeoVector ppdir;
                            PointDirAtParam(pos, out ppp, out ppdir);
                            double dd = Geometry.Dist(p, ppp);
                            if (dd >= dist)
                            {   // hier abbrechen, da nicht mehr konvergent
                                if (bestdist == double.MaxValue || dist > bestdist * 1.01)
                                {   // not converging, try polynomial, this is more save
                                    double pos1 = (this as IExplicitPCurve3D).GetExplicitPCurve3D().PositionOf(p, pos - par, out double dist1);
                                    if (pos1 != double.MaxValue)
                                    {
                                        pos = pos1;
                                        dist = dist1;
                                    }
                                }
                                if (dist < bestdist)
                                {
                                    bestdist = dist;
                                    bestpar = pos;
                                }
                                break;
                            }
                            else
                            {
                                pdir = ppdir;
                                pp = ppp;
                                dist = dd;
                            }
                            if (dist == 0.0)
                            {   // sonst bricht das oben ab und bestdist wird nicht gesetzt
                                bestdist = dist;
                                bestpar = pos;
                                break;
                            }
                        }
                    }
                }
            }
            if (Geometry.Dist((this as ICurve).StartPoint, p) < bestdist)
            {
                bestdist = Geometry.Dist((this as ICurve).StartPoint, p);
                bestpar = startParam;
            }
            if (Geometry.Dist((this as ICurve).EndPoint, p) < bestdist)
            {
                bestdist = Geometry.Dist((this as ICurve).EndPoint, p);
                bestpar = endParam;
            }
            if (bestdist < double.MaxValue)
            {
                return (bestpar - startParam) / (endParam - startParam);
            }
            else
            {	// geht nur, wenn der Punkt echt innerhalb. Sonst ist die
                // PolyLine aus den poles ein recht gutes Maß
                Polyline pol = Polyline.Construct();
                pol.SetPoints(poles, periodic);
                return pol.PositionOf(p);
            }
        }
        double ICurve.PositionOf(GeoPoint p, double prefer)
        {
            double[] pars = MultiParameterOf(p);
            double closest = double.MaxValue;
            double res = double.MaxValue;
            for (int i = 0; i < pars.Length; i++)
            {
                double pos = (pars[i] - startParam) / (endParam - startParam); // parameter to position
                double d = Math.Abs(pos - prefer);
                if (d < closest)
                {
                    closest = d;
                    res = pos;
                }
            }
            return res;
        }
        internal BSpline TrimOverlapping(GeoPoint here)
        {
            double sp = startParam;
            double ep = endParam;
            double[] pars = MultiParameterOf(here);
            double closestSp = double.MaxValue;
            double closestEp = double.MaxValue;
            for (int i = 0; i < pars.Length; i++)
            {
                double d = Math.Abs(pars[i] - startParam);
                if (d < closestSp)
                {
                    closestSp = d;
                    sp = pars[i];
                }
                d = Math.Abs(pars[i] - endParam);
                if (d < closestEp)
                {
                    closestEp = d;
                    ep = pars[i];
                }
            }
            if (sp == ep) return this.Clone() as BSpline;
            return TrimParam(sp, ep);
        }
        /// <summary>
        /// The arc length of this curve, the integral of |C'(u)| over the parameter interval.
        /// <para>
        /// This used to take one of two routes, and both measured a polygon rather than the curve. A planar
        /// spline was projected into its plane and the 2d curve was asked - which is exact now that
        /// <see cref="Curve2D.BSpline2D.Length"/> integrates, but the branch also returned 0.0 for a planar
        /// spline whose projection failed. A non planar spline was approximated by lines and the polygon
        /// through them measured, which comes out short: a helix of two turns measured 131.658 against a
        /// true 131.876.
        /// </para>
        /// <para>
        /// Integrating the speed covers both cases the same way. The knots go in as break points because
        /// |C'(u)| is only continuous across them, not smooth, and a quadrature rule spanning such a kink
        /// would not converge - see <see cref="ArcLength.FromSpeed"/>.
        /// </para>
        /// </summary>
        double ICurve.Length
        {
            get
            {
                if (length > 0) return length; // computed before and nothing changed since
                try
                {
                    double res = ArcLength.FromSpeed(u =>
                    {
                        PointDirAtParam(u, out GeoPoint _, out GeoVector dir);
                        return dir.Length;
                    }, startParam, endParam, knots);
                    if (!double.IsNaN(res) && !double.IsInfinity(res))
                    {
                        length = res;
                        return length;
                    }
                }
                catch (Exception e)
                {
                    if (e is ThreadAbortException) throw (e);
                }
                ICurve aprox = (this as ICurve).Approximate(true, Math.Max(GetBoundingBox().Size / 1000, Precision.eps));
                length = aprox.Length; // last resort: the polygon through an approximation
                return length;
            }
        }
        private void MakeStartEndKnotsClean()
        {
            double dkn = knots[knots.Length - 1] - knots[0];
            while (knots[1] - knots[0] < dkn * 1e-5)
            {
                List<double> knl = new List<double>(knots);
                knl.RemoveAt(1);
                knots = knl.ToArray();
                multiplicities[0] += 1;
            }
            while (knots[knots.Length - 1] - knots[knots.Length - 2] < dkn * 1e-5)
            {
                List<double> knl = new List<double>(knots);
                knl.RemoveAt(knots.Length - 2);
                knots = knl.ToArray();
                multiplicities[multiplicities.Length - 1] += 1;
            }
        }
        void ICurve.Reverse()
        {
            using (new Changing(this, typeof(ICurve), "Reverse", new object[0]))
            {
                Array.Reverse(poles);
                Array.Reverse(weights);
                double lastknot = knots[knots.Length - 1];
                for (int i = 0; i < knots.Length; ++i)
                {
                    knots[i] = lastknot - knots[i];
                }
                double tmp = this.startParam;
                this.startParam = lastknot - this.endParam;
                this.endParam = lastknot - tmp;
                Array.Reverse(knots);
                Array.Reverse(multiplicities);
                if (throughPoints3d != null) Array.Reverse(throughPoints3d);
            }
        }

        internal void Clamp()
        {
            while (multiplicities[0] <= degree) InsertKnot(knots[0]);
        }
        private void InsertKnot(double u)
        {
            // u = knots[0] + (knots[1] - knots[0]) / 2.0; // erstmal...
            if (u <= knots[0] || u >= knots[knots.Length - 1])
            {
                return;
            }
            else
            {
                if (!nurbsHelper) MakeNurbsHelper();
                double[] newknots;
                double[] newweights;
                GeoPoint[] newpoles;
                int indtosplit;
                if (nubs2d != null)
                {
                    GeoPoint2D[] newpoles2d;
                    indtosplit = nubs2d.CurveKnotIns(u, 1, out newknots, out newpoles2d);
                    newpoles = new GeoPoint[newpoles2d.Length];
                    newweights = new double[newpoles.Length];
                    for (int i = 0; i < newpoles.Length; ++i)
                    {
                        newweights[i] = 1.0;
                        newpoles[i] = plane.Value.ToGlobal(newpoles2d[i]);
                    }
                }
                else if (nurbs2d != null)
                {
                    GeoPoint2DH[] newpolestmp;
                    indtosplit = nurbs2d.CurveKnotIns(u, 1, out newknots, out newpolestmp);
                    newpoles = new GeoPoint[newpolestmp.Length];
                    newweights = new double[newpolestmp.Length];
                    for (int i = 0; i < newpoles.Length; ++i)
                    {
                        newpoles[i] = plane.Value.ToGlobal((GeoPoint2D)newpolestmp[i]);
                        newweights[i] = newpolestmp[i].w;
                    }
                }
                else if (nubs3d != null)
                {
                    indtosplit = nubs3d.CurveKnotIns(u, 1, out newknots, out newpoles);
                    newweights = new double[newpoles.Length];
                    for (int i = 0; i < newpoles.Length; ++i)
                    {
                        newweights[i] = 1.0;
                    }
                }
                else //if (nubrs3d != null) immer
                {
                    GeoPointH[] newpolestmp;
                    indtosplit = nurbs3d.CurveKnotIns(u, 1, out newknots, out newpolestmp);
                    newpoles = new GeoPoint[newpolestmp.Length];
                    newweights = new double[newpolestmp.Length];
                    for (int i = 0; i < newpoles.Length; ++i)
                    {
                        newpoles[i] = (GeoPoint)newpolestmp[i];
                        newweights[i] = newpolestmp[i].w;
                    }
                }
                BSpline res1 = BSpline.Construct();
                List<double> knots1 = new List<double>();
                List<int> mults1 = new List<int>();
                knots1.Add(newknots[0]);
                mults1.Add(1);
                for (int i = 1; i < newknots.Length; ++i)
                {
                    if (knots1[knots1.Count - 1] == newknots[i]) ++mults1[mults1.Count - 1];
                    else
                    {
                        knots1.Add(newknots[i]);
                        mults1.Add(1);
                    }
                }

                interpol = null;
                interdir = null;
                interparam = null;

                this.SetData(degree, newpoles, newweights, knots1.ToArray(), mults1.ToArray(), periodic);
            }
        }
        private int FindIndex(double u)
        {
            if (nubs2d != null)
            {
                return nubs2d.FindIndex(u);
            }
            else if (nurbs2d != null)
            {
                return nurbs2d.FindIndex(u);
            }
            else if (nubs3d != null)
            {
                return nubs3d.FindIndex(u);
            }
            else //if (nubrs3d != null) immer
            {
                return nurbs3d.FindIndex(u);
            }
        }
        internal GeoPoint InsertPole(int index, bool insertAfter)
        {   // liefert den neuen Pol, aber darum herumliegende Pole werden auch beeinträchtigt
            // 1. das Kontenintervall feststellen, in dem ein Knoten eingefügt werden soll
            // poles == knots-degree-1, also echte knots mit multiplicities aufgelöst
            if (!nurbsHelper) MakeNurbsHelper();
            if (!insertAfter) --index; // immer insertAfter
            for (int i = 0; i < knots.Length - 1; i++)
            {
                int ind = FindIndex((knots[i] + knots[i + 1]) / 2.0) - degree + 2;
                if (ind >= index)
                {
                    using (new Changing(this))
                    {
                        InsertKnot((knots[i] + knots[i + 1]) / 2.0);
                        return poles[index + 1];
                    }
                }
            }
            // sollte nicht hier hin kommen
            using (new Changing(this))
            {
                InsertKnot((knots[knots.Length - 1] + knots[knots.Length - 2]) / 2.0);
                return poles[index + 1];
            }
        }
        private BSpline[] SplitParam(double u)
        {   // noch nicht getestet, sieht aber gut aus
            // siehe aber auch Split, dort wirds von der allgemeinen NurbsKlasse gemacht.
            if (u <= knots[0] || u >= knots[knots.Length - 1])
            {
                return new BSpline[] { Clone() as BSpline };
            }
            else
            {
                if (!nurbsHelper) MakeNurbsHelper();
                double[] newknots;
                double[] newweights;
                GeoPoint[] newpoles;
                int indtosplit;
                if (nubs2d != null)
                {
                    GeoPoint2D[] newpoles2d;
                    indtosplit = nubs2d.CurveKnotIns(u, degree, out newknots, out newpoles2d);
                    newpoles = new GeoPoint[newpoles2d.Length];
                    newweights = new double[newpoles.Length];
                    for (int i = 0; i < newpoles.Length; ++i)
                    {
                        newweights[i] = 1.0;
                        newpoles[i] = plane.Value.ToGlobal(newpoles2d[i]);
                    }
                }
                else if (nurbs2d != null)
                {
                    GeoPoint2DH[] newpolestmp;
                    indtosplit = nurbs2d.CurveKnotIns(u, degree, out newknots, out newpolestmp);
                    newpoles = new GeoPoint[newpolestmp.Length];
                    newweights = new double[newpolestmp.Length];
                    for (int i = 0; i < newpoles.Length; ++i)
                    {
                        newpoles[i] = plane.Value.ToGlobal((GeoPoint2D)newpolestmp[i]);
                        newweights[i] = newpolestmp[i].w;
                    }
                }
                else if (nubs3d != null)
                {
                    indtosplit = nubs3d.CurveKnotIns(u, degree, out newknots, out newpoles);
                    newweights = new double[newpoles.Length];
                    for (int i = 0; i < newpoles.Length; ++i)
                    {
                        newweights[i] = 1.0;
                    }
                }
                else //if (nubrs3d != null) immer
                {
                    GeoPointH[] newpolestmp;
                    indtosplit = nurbs3d.CurveKnotIns(u, degree, out newknots, out newpolestmp);
                    newpoles = new GeoPoint[newpolestmp.Length];
                    newweights = new double[newpolestmp.Length];
                    for (int i = 0; i < newpoles.Length; ++i)
                    {
                        newpoles[i] = (GeoPoint)newpolestmp[i];
                        newweights[i] = newpolestmp[i].w;
                    }
                }
                List<double> knots1 = new List<double>();
                List<int> mults1 = new List<int>();
                List<double> knots2 = new List<double>();
                List<int> mults2 = new List<int>();
                List<GeoPoint> poles1 = new List<GeoPoint>();
                List<GeoPoint> poles2 = new List<GeoPoint>();
                List<double> weights1 = new List<double>();
                List<double> weights2 = new List<double>();
                knots1.Add(newknots[0]);
                mults1.Add(1);
                knots2.Add(u);
                mults2.Add(1);
                int kn1 = 0;
                for (int i = 1; i < newknots.Length; ++i)
                {
                    if (newknots[i] <= u)
                    {
                        if (knots1[knots1.Count - 1] == newknots[i]) ++mults1[mults1.Count - 1];
                        else
                        {
                            knots1.Add(newknots[i]);
                            mults1.Add(1);
                        }
                        ++kn1;
                    }
                    if (newknots[i] >= u)
                    {
                        if (knots2[knots2.Count - 1] == newknots[i]) ++mults2[mults2.Count - 1];
                        else
                        {
                            knots2.Add(newknots[i]);
                            mults2.Add(1);
                        }
                    }
                }
                ++mults1[mults1.Count - 1]; // der fehlt halt noch;
                indtosplit = kn1 - degree; // kleine Nachbesserung, manchmal Probleme, wenn genau auf einem Knoten geschnitten wird
                for (int i = 0; i < newpoles.Length; ++i)
                {
                    if (i <= indtosplit)
                    {
                        poles1.Add(newpoles[i]);
                        weights1.Add(newweights[i]);
                    }
                    if (i >= indtosplit)
                    {
                        poles2.Add(newpoles[i]);
                        weights2.Add(newweights[i]);
                    }
                }
                BSpline res1 = BSpline.Construct();
                BSpline res2 = BSpline.Construct();
                res1.SetData(degree, poles1.ToArray(), weights1.ToArray(), knots1.ToArray(), mults1.ToArray(), false);
                res2.SetData(degree, poles2.ToArray(), weights2.ToArray(), knots2.ToArray(), mults2.ToArray(), false);
                return new BSpline[] { res1, res2 };
            }
        }
        ICurve[] ICurve.Split(double Position)
        {
            if (!nurbsHelper) MakeNurbsHelper();
            BSpline res1 = this.Clone() as BSpline;
            BSpline res2 = this.Clone() as BSpline;
            bool ok = false;
            double p = startParam + Position * (endParam - startParam);
            if (nubs3d != null)
            {
                Nurbs<GeoPoint, GeoPointPole>[] res = nubs3d.Split(p);
                if (res.Length == 2)
                {
                    res1.nubs3d = res[0];
                    res2.nubs3d = res[1];
                    ok = true;
                }
            }
            else if (nurbs3d != null)
            {
                Nurbs<GeoPointH, GeoPointHPole>[] res = nurbs3d.Split(p);
                if (res.Length == 2)
                {
                    res1.nurbs3d = res[0];
                    res2.nurbs3d = res[1];
                    ok = true;
                }
            }
            else if (nubs2d != null)
            {
                Nurbs<GeoPoint2D, GeoPoint2DPole>[] res = nubs2d.Split(p);
                if (res.Length == 2)
                {
                    res1.nubs2d = res[0];
                    res2.nubs2d = res[1];
                    ok = true;
                }
            }
            else if (nurbs2d != null)
            {
                Nurbs<GeoPoint2DH, GeoPoint2DHPole> tmp = nurbs2d.Trim(startParam, endParam);
                Nurbs<GeoPoint2DH, GeoPoint2DHPole>[] res = tmp.Split(p);
                if (res.Length == 2)
                {
                    res1.nurbs2d = res[0];
                    res2.nurbs2d = res[1];
                    ok = true;
                }
            }
            if (ok)
            {
                res1.FromNurbs(getPlane());
                res2.FromNurbs(getPlane());
                return new ICurve[] { res1, res2 };
            }
            else
            {
                return new ICurve[] { this.Clone() as BSpline };
            }

            //if (bSplineEdge == null) RecalcOcasBuddies();
            //CndOCas.BSplineEdge [] bes = bSplineEdge.Split(p);
            //// BSplines mit weniger als 2 Punkten machen Probleme (bei OpenCascade)
            //// die werden deshalb ausgefiltert. Hoffentlich können die Aufrufer damit umgehen
            //// dass es weniger als 2 Teilergebnisse sind
            //ArrayList a = new ArrayList();
            //for (int i=0; i<bes.Length; ++i)
            //{
            //    if (bes[i].NumPoles >= 2)
            //    {
            //        BSpline bsp = new BSpline();
            //        bsp.RecalcFromEdge(bes[i]);
            //        a.Add(bsp);
            //    }
            //}
            //return (ICurve[])a.ToArray(typeof(ICurve));
        }
        ICurve[] ICurve.Split(double Position1, double Position2)
        {
            if (Math.Abs(Position1 - Position2) < Precision.eps) return new ICurve[0];
            // Doubling poles and knots below builds a periodic spline, which is only valid for a periodic one: for
            // clamped knots the middle knot gets multiplicity 2 * degree + 1 (issue 409).
            if (!periodic) return SplitClampedClosed(Position1, Position2);
            GeoPoint[] newPoles = new GeoPoint[poles.Length * 2 - 1];
            double[] newWeights = new double[weights.Length * 2 - 1];
            double[] newKnots = new double[knots.Length * 2 - 1];
            int[] newMultiplicities = new int[multiplicities.Length * 2 - 1];
            for (int i = 0; i < poles.Length; i++)
            {
                newPoles[i] = poles[i];
                newPoles[i + poles.Length - 1] = poles[i];
            }
            for (int i = 0; i < weights.Length; i++)
            {
                newWeights[i] = weights[i];
                newWeights[i + weights.Length - 1] = weights[i];
            }
            for (int i = 0; i < multiplicities.Length; i++)
            {
                newMultiplicities[i] = multiplicities[i];
                newMultiplicities[i + multiplicities.Length - 1] = multiplicities[i];
            }
            newMultiplicities[multiplicities.Length - 1] -= 1; // necessary, because tmp.SetData would throw an exception otherwise
            double dk = knots[knots.Length - 1] - knots[0];
            for (int i = 0; i < knots.Length; i++)
            {
                newKnots[i] = knots[i];
                newKnots[i + knots.Length - 1] = knots[i] + dk;
            }
            BSpline tmp = BSpline.Construct(); // nochmal der gleiche hintendrangehängt
            tmp.SetData(degree, newPoles, newWeights, newKnots, newMultiplicities, true);
            ICurve part1 = tmp.Clone() as ICurve;
            part1.Trim(Position1 / 2.0, Position2 / 2.0);
            (tmp as ICurve).Trim(Position2 / 2.0, Position1 / 2.0 + 0.5);
            return new ICurve[] { part1, tmp as ICurve };

        }
        /// <summary>
        /// <see cref="ICurve.Split(double, double)"/> of a spline that is closed but not periodic: the part from the smaller
        /// to the greater position, and the part from the greater position across the seam (end and start point) to the
        /// smaller one, joined from the two pieces on either side of the seam. An open spline cannot be split like this
        /// (no parts, as for an open <see cref="Polyline"/>).
        /// </summary>
        private ICurve[] SplitClampedClosed(double position1, double position2)
        {
            if (!(this as ICurve).IsClosed) return new ICurve[0];
            if (position1 > position2)
            {
                double tmp = position1;
                position1 = position2;
                position2 = tmp;
            }
            position1 = Math.Max(0.0, position1);
            position2 = Math.Min(1.0, position2);
            double span = endParam - startParam;
            double par1 = startParam + position1 * span;
            double par2 = startParam + position2 * span;
            double negligible = span * 1e-10;
            BSpline inside = TrimParam(par1, par2);
            BSpline across;
            if (par1 - startParam <= negligible) across = TrimParam(par2, endParam);
            else if (endParam - par2 <= negligible) across = TrimParam(startParam, par1);
            else across = JoinClamped(TrimParam(par2, endParam), TrimParam(startParam, par1));
            if (inside == null || across == null) return new ICurve[0];
            inside.CopyAttributes(this);
            across.CopyAttributes(this);
            return new ICurve[] { inside, across };
        }
        /// <summary>
        /// The clamped spline that runs along <paramref name="first"/> and then along <paramref name="second"/>, which must
        /// start where <paramref name="first"/> ends and have the same degree. The joint is a knot of multiplicity degree,
        /// so the curve is only continuous there, which is exact for any two pieces. The weights of
        /// <paramref name="second"/> are scaled so that both pieces have the same weight at the shared pole; scaling all
        /// weights of a piece does not change its curve. Null when the pieces do not fit.
        /// </summary>
        private static BSpline JoinClamped(BSpline first, BSpline second)
        {
            if (first == null || second == null || first.degree != second.degree || first.periodic || second.periodic) return null;
            int degree = first.degree;
            bool rational = first.HasWeights || second.HasWeights;
            List<GeoPoint> poles = new List<GeoPoint>(first.poles);
            List<double> weights = new List<double>();
            if (rational)
            {
                for (int i = 0; i < first.poles.Length; i++) weights.Add(first.weights != null ? first.weights[i] : 1.0);
            }
            double firstLastWeight = rational ? weights[weights.Count - 1] : 1.0;
            double secondFirstWeight = rational && second.weights != null ? second.weights[0] : 1.0;
            double scale = secondFirstWeight != 0.0 ? firstLastWeight / secondFirstWeight : 1.0;
            for (int i = 1; i < second.poles.Length; i++)
            {
                poles.Add(second.poles[i]);
                if (rational) weights.Add((second.weights != null ? second.weights[i] : 1.0) * scale);
            }
            List<double> knots = new List<double>(first.knots);
            List<int> multiplicities = new List<int>(first.multiplicities);
            multiplicities[multiplicities.Count - 1] = degree;
            double shift = first.knots[first.knots.Length - 1] - second.knots[0];
            for (int i = 1; i < second.knots.Length; i++)
            {
                knots.Add(second.knots[i] + shift);
                multiplicities.Add(second.multiplicities[i]);
            }
            BSpline res = BSpline.Construct();
            if (!res.SetData(degree, poles.ToArray(), rational ? weights.ToArray() : null, knots.ToArray(), multiplicities.ToArray(), false)) return null;
            return res;
        }
        void ICurve.Trim(double StartPos, double EndPos)
        {
            Plane pln = getPlane(); // we need this for FromNurbs
            if (!nurbsHelper) MakeNurbsHelper();
            if (StartPos < Precision.eps * 0.01) StartPos = 0.0;
            if (EndPos > 1.0 + Precision.eps * 0.01) EndPos = 1.0;
            if (StartPos == 0.0 && EndPos == 1.0) return;
            if (EndPos > StartPos)
            {
                double p1 = startParam + StartPos * (endParam - startParam);
                double p2 = startParam + EndPos * (endParam - startParam);
                double du = (knots[knots.Length - 1] - knots[0]) * 1e-7;
                for (int i = 0; i < knots.Length; i++)
                {
                    if (Math.Abs(knots[i] - p1) < du) p1 = knots[i];
                    if (Math.Abs(knots[i] - p2) < du) p2 = knots[i];
                }
                if (nubs3d != null) nubs3d = nubs3d.Trim(p1, p2);
                else if (nurbs3d != null) nurbs3d = nurbs3d.Trim(p1, p2);
                else if (nubs2d != null) nubs2d = nubs2d.Trim(p1, p2);
                else if (nurbs2d != null) nurbs2d = nurbs2d.Trim(p1, p2);
                using (new Changing(this, true))
                {
                    FromNurbs(pln);
                }
            }
            else
            {
                ICurve[] parts = (this as ICurve).Split(EndPos, StartPos); // the second part runs across the seam
                if (parts.Length < 2 || !(parts[1] is BSpline across)) return; // an open curve has no seam to trim across
                using (new Changing(this, true))
                {
                    // copied through its data: FromNurbs(BSpline) takes only the 3d nurbs helpers and only when they exist,
                    // so a planar spline (2d helpers) kept its old helper and the trimmed curve was wrong
                    SetData(across.degree, across.poles, across.weights, across.knots, across.multiplicities, across.periodic, across.startParam, across.endParam);
                }
            }
        }
        private Plane getPlane()
        {
            return (this as ICurve).GetPlane();
        }
        /// <summary>
        /// The parameters of the inner knots where the curve has a corner: knots where the first derivative vanishes,
        /// typically because poles coincide (issue 173), and knots with a multiplicity of at least the degree, which
        /// leaves the curve only continuous, when the tangents of the two sides differ there or the derivative vanishes
        /// on one side. Two Bézier segments that meet smoothly, the usual form of DXF and STEP splines, are no corner.
        /// </summary>
        internal List<double> CornerParameters()
        {
            List<double> res = new List<double>();
            double negligible = NegligibleDerivative();
            // close to a side where the derivative vanishes, the derivative is about singularOffset times smaller than
            // elsewhere, so this threshold is far from both (as in BSpline2D.CornerKnots)
            double singularOffset = (endParam - startParam) * 1e-8;
            double vanishingSide = 1e5 * negligible;
            for (int i = 0; i < knots.Length; i++)
            {
                if (knots[i] <= startParam || knots[i] >= endParam) continue;
                PointDirAtParam(knots[i], out _, out GeoVector dir);
                if (dir.Length <= negligible)
                {
                    res.Add(knots[i]);
                    continue;
                }
                if (multiplicities[i] < degree) continue; // the tangent is continuous there
                PointDirAtParam(knots[i] - singularOffset, out _, out GeoVector dirBefore);
                PointDirAtParam(knots[i] + singularOffset, out _, out GeoVector dirAfter);
                bool vanishes = dirBefore.Length <= vanishingSide || dirAfter.Length <= vanishingSide;
                if (vanishes || !Precision.SameDirection(dirBefore, dirAfter, false) || dirBefore * dirAfter <= 0.0) res.Add(knots[i]);
            }
            return res;
        }
        /// <summary>
        /// This curve split at its corners (see <see cref="CornerParameters"/>) into exact pieces, which are smooth
        /// inside. Pieces that are straight are lines. A surface made from a curve, e.g. by extruding or rotating it,
        /// needs this: a kink inside a face makes its normal undefined there. Without corners the result is this curve
        /// alone.
        /// </summary>
        internal ICurve[] SplitAtCorners()
        {
            List<double> corners = CornerParameters();
            if (corners.Count == 0) return new ICurve[] { this };
            List<ICurve> parts = new List<ICurve>();
            List<double> bounds = new List<double> { startParam };
            bounds.AddRange(corners);
            bounds.Add(endParam);
            for (int i = 0; i < bounds.Count - 1; i++)
            {
                BSpline part = TrimParam(bounds[i], bounds[i + 1]);
                if (part == null || GeoPoint.Distance(part.Poles) <= Precision.eps || (part as ICurve).Length <= Precision.eps) continue;
                ICurve piece = (ICurve)StraightPieceAsLine(part) ?? part;
                (piece as IGeoObject).CopyAttributes(this);
                parts.Add(piece);
            }
            return parts.Count > 0 ? parts.ToArray() : new ICurve[] { this };
        }
        /// <summary>
        /// A line, if <paramref name="part"/> is a straight piece: all poles on the line through the first and the last
        /// one, in this order. A spline only moves back and forth along its line when its poles do (variation
        /// diminishing property), so then it is exactly this line. Otherwise null.
        /// </summary>
        private static Line StraightPieceAsLine(BSpline part)
        {
            GeoPoint[] partPoles = part.Poles;
            GeoPoint sp = partPoles[0], ep = partPoles[partPoles.Length - 1];
            GeoVector dir = ep - sp;
            if (dir.Length <= Precision.eps) return null;
            double last = 0.0;
            for (int i = 0; i < partPoles.Length; i++)
            {
                if (Geometry.DistPL(partPoles[i], sp, dir) > Precision.eps) return null;
                double position = (partPoles[i] - sp) * dir / (dir * dir);
                if (position < last - 1e-9) return null;
                last = position;
            }
            Line line = Line.Construct();
            line.SetTwoPoints(sp, ep);
            return line;
        }
        /// <summary>
        /// Returns a new spline that is the part of this spline between the two parameters. The parameters are given in the
        /// parameter space of the knots (see <see cref="Knots"/>, <see cref="PointAtParam"/>), not as positions in [0, 1] like
        /// <see cref="ICurve.Trim"/> expects them. If <paramref name="spar"/> is greater than <paramref name="epar"/>, the result
        /// is reversed. This spline is not changed; only the geometry is copied, not the attributes.
        /// </summary>
        /// <param name="spar">Parameter where the new spline starts</param>
        /// <param name="epar">Parameter where the new spline ends</param>
        /// <returns>The trimmed spline</returns>
        public BSpline TrimParam(double spar, double epar)
        {
            BSpline clone = BSpline.Construct();
            bool reverse = false;
            if (spar > epar)
            {
                double tmp = spar;
                spar = epar;
                epar = tmp;
                reverse = true;
            }
            MakeNurbsHelper();
            if (nubs3d != null) clone.nubs3d = nubs3d.Trim(spar, epar);
            else if (nurbs3d != null) clone.nurbs3d = nurbs3d.Trim(spar, epar);
            else if (nubs2d != null) clone.nubs2d = nubs2d.Trim(spar, epar);
            else if (nurbs2d != null) clone.nurbs2d = nurbs2d.Trim(spar, epar);
            clone.FromNurbs(getPlane());
            if (reverse) (clone as ICurve).Reverse();
            return clone;
        }
        ICurve ICurve.Clone() { return (ICurve)this.Clone(); }
        ICurve ICurve.CloneModified(ModOp m)
        {
            IGeoObject clone = Clone();
            clone.Modify(m);
            return (ICurve)clone;
        }
        /// <summary>
        /// True when the curve ends where it starts: a periodic spline (<see cref="IsPeriodic"/>), or a clamped one whose end
        /// point equals its start point. A spline without data yet (<see cref="Construct"/> before <see cref="ThroughPoints(GeoPoint[], int, bool, double[])"/>
        /// or <see cref="SetData(int, GeoPoint[], double[], double[], int[], bool)"/>) is not evaluated.
        /// </summary>
        bool ICurve.IsClosed
        {
            get
            {
                if (periodic) return true;
                if (poles == null || poles.Length < 2 || knots == null) return false;
                return Precision.IsEqual((this as ICurve).StartPoint, (this as ICurve).EndPoint);
            }
        }
        PlanarState ICurve.GetPlanarState()
        {
            lock (planeLock)
            {
                if (this.IsSingular) return PlanarState.UnderDetermined;
                double MaxDist;
                bool isLinear;
                Plane pln = Plane.FromPoints(poles, out MaxDist, out isLinear);
                if (isLinear) return PlanarState.UnderDetermined;
                if (MaxDist < Precision.eps)
                {
                    plane = pln;
                    return PlanarState.Planar;
                }
                else
                {
                    plane = null;
                    if (poles.Length == 2) return PlanarState.UnderDetermined;
                    return PlanarState.NonPlanar;
                    // es gäbe noch den Spezialfall, dass alle poles auf einer Linie liegen
                    // es aber mehr als zwei poles gibt. Dann wäre man hier auch UnderDetermined
                    // es wird aber NonPlanar geliefert.
                    // Wichtig ist es hier nicht auf nurbs3d oder so zurückzugreifen, da MakeNurbsHelper
                    // auf Planarstate sich bezieht
                }
            }
        }

        Plane ICurve.GetPlane()
        {
            if (plane.HasValue)
                return plane.Value;

            lock (planeLock)
            {
                if (plane.HasValue)
                    return plane.Value;

                double MaxDist;
                bool isLinear;
                Plane res = Plane.FromPoints(poles, out MaxDist, out isLinear);
                if (MaxDist < Precision.eps)
                {
                    plane = res;
                    return res;
                }
                else if (isLinear)
                {
                    GeoVector nrm = poles[poles.Length - 1] - poles[0];
                    if (nrm.IsNullVector())
                    {
                        for (int i = 0; i < poles.Length - 1; i++)
                        {
                            nrm = poles[poles.Length - i - 2] - poles[0];
                            if (!nrm.IsNullVector()) break;
                        }
                    }
                    if (nrm.IsNullVector()) return Plane.XYPlane; // allpoles identical, singular object!
                    Plane tmp = new Plane(poles[0], nrm);
                    this.plane = new Plane(tmp.Location, tmp.DirectionX, tmp.Normal);
                    return plane.Value;

                    // don't use any methods that require the nurbs object to be already created, because this make an infinite recursion
                    // as in this old code:
                    //GeoVector v = (this as ICurve).DirectionAt(0.5);
                    //if (Precision.IsNullVector(v))
                    //{   // Länge ist 0.0
                    //    return new Plane(poles[0], GeoVector.ZAxis);
                    //}
                    //Angle xy = new Angle(v, GeoVector.ZAxis);
                    //Angle xz = new Angle(v, GeoVector.YAxis);
                    //Angle yz = new Angle(v, GeoVector.XAxis);
                    //xy = Math.Min(xy, Math.PI - xy);
                    //xz = Math.Min(xz, Math.PI - xz);
                    //yz = Math.Min(yz, Math.PI - yz);
                    //if (xy < xz)
                    //{
                    //    if (xy < yz) return new Plane(poles[0], GeoVector.XAxis, v);
                    //    else return new Plane(poles[0], GeoVector.YAxis, v);
                    //}
                    //else
                    //{
                    //    if (xz < yz) return new Plane(poles[0], GeoVector.XAxis, v);
                    //    else return new Plane(poles[0], GeoVector.YAxis, v);
                    //}
                }
                else
                {
                    // there is no plane, so this should not be called, we return some arbitrary plane
                    GeoVector nrm = poles[poles.Length - 1] - poles[0];
                    if (nrm.IsNullVector())
                    {
                        for (int i = 0; i < poles.Length - 1; i++)
                        {
                            nrm = poles[poles.Length - i - 2] - poles[0];
                            if (!nrm.IsNullVector()) break;
                        }
                    }
                    if (nrm.IsNullVector()) return Plane.XYPlane; // allpoles identical, singular object!
                    Plane tmp = new Plane(poles[0], nrm);
                    this.plane = new Plane(tmp.Location, tmp.DirectionX, tmp.Normal);
                    return plane.Value;
                }
            }
        }
        bool ICurve.IsInPlane(Plane p)
        {
            for (int i = 0; i < poles.Length; i++)
            {
                if (Math.Abs(p.Distance(poles[i])) > Precision.eps) return false;
            }
            return true;
            // alter Text, der macht Probleme wenn der Spline eine Linie ist
            // if ((this as ICurve).GetPlanarState() != PlanarState.Planar) return false;
            // return Precision.IsEqual(plane.Value, p);
        }
        CADability.Curve2D.ICurve2D ICurve.GetProjectedCurve(Plane p)
        {
            if (poles == null || poles.Length == 0) return null;
            GeoPoint2D[] poles2d = new GeoPoint2D[poles.Length];
            for (int i = 0; i < poles.Length; ++i) poles2d[i] = p.Project(poles[i]);
            // A parallel projection is an affine map, and a NURBS curve is invariant under affine maps (The NURBS
            // Book): the 2d spline with the projected poles and the same weights and knots IS the projected curve,
            // even with the same parametrization. That still holds where poles coincide after the projection (or
            // already did before). The derivative vanishes there, which BSpline2D takes care of. These splines
            // used to be replaced by a spline through some points of the curve, which can be far off: at a corner
            // modelled by coinciding poles it rounds the corner and overshoots next to it (issue 173).
            // Only when all poles coincide the projection is a single point, there is nothing to make a spline from.
            bool allPolesIdentical = true;
            for (int i = 0; i < poles.Length - 1; i++)
            {
                if (!Precision.IsEqual(poles2d[i], poles2d[i + 1]))
                {
                    allPolesIdentical = false;
                    break;
                }
            }
            if (!allPolesIdentical)
            {
                BSpline2D bsp2d = new BSpline2D(poles2d, weights, knots, multiplicities, degree, false, startParam, endParam);
                // closed auf false gesetzt, damit nicht initperiodic drankommt
                bsp2d.SetZValues(this, p); // sollte vielleicht in das IVisibleSegments Interface um dort die Werte zu setzen
                return bsp2d;
            }
            else
            {
                List<GeoPoint2D> throughPoints2d = new List<GeoPoint2D>();
                if (ThroughPoints3dExist)
                {
                    for (int i = 0; i < throughPoints3d.Length; i++)
                    {
                        GeoPoint2D p2d = p.Project(poles[i]);
                        if (throughPoints2d.Count > 0)
                        {
                            if (!Precision.IsEqual(throughPoints2d[throughPoints2d.Count - 1], p2d)) throughPoints2d.Add(p2d);
                        }
                        else
                        {
                            throughPoints2d.Add(p2d);
                        }
                    }
                }
                else
                {
                    double[] spos = (this as ICurve).GetSavePositions();
                    for (int i = 0; i < spos.Length; i++)
                    {
                        GeoPoint2D p2d = p.Project((this as ICurve).PointAt(spos[i]));
                        if (throughPoints2d.Count > 0)
                        {
                            if (!Precision.IsEqual(throughPoints2d[throughPoints2d.Count - 1], p2d)) throughPoints2d.Add(p2d);
                        }
                        else
                        {
                            throughPoints2d.Add(p2d);
                        }
                    }
                    if (throughPoints2d.Count < 2)
                    {
                        return new Line2D(p.Project((this as ICurve).StartPoint), p.Project((this as ICurve).EndPoint));

                        //Unreachable code
                        /*
                        return null;
                        double prec = this.GetExtent(Precision.eps).Size * 1e-4;
                        ICurve approx = (this as ICurve).Approximate(false, prec);
                        ICurve2D res = approx.GetProjectedCurve(p);
                        if (res is Path2D)
                        {
                            Path2D p2d = res as Path2D;
                            p2d.Reduce(prec);   // vereinfacht den Pfad selbst, also res
                            if (p2d.SubCurvesCount == 1) return p2d.SubCurves[0];
                        }
                        return res;*/
                    }
                }
                try
                {
                    BSpline2D bsp2d = new BSpline2D(throughPoints2d.ToArray(), degree, this.periodic);
                    return bsp2d;
                }
                catch
                {
                    return null; // kommt vor, wenn nicht genügend poles gefunden werden
                }
            }
        }
        bool ICurve.IsComposed
        {
            get { return false; }
        }
        bool ICurve.IsSingular
        {
            get
            {
                if (poles == null) return true;
                return poles.Length == 0;
            }
        }
        ICurve[] ICurve.SubCurves
        {
            get { return new ICurve[0]; }
        }
        ICurve ICurve.Approximate(bool linesOnly, double maxError)
        {
#if DEBUG
            //for (int i = 0; i < poles.Length - 1; i++)
            //{
            //    if (Precision.IsEqual(poles[i], poles[i + 1]))
            //    {
            //    }
            //}
            //for (int i = 0; i < knots.Length - 1; i++)
            //{
            //    if (knots[i + 1] - knots[i] < Precision.eps)
            //    {
            //    }
            //}
            //double[] dbgpos = (this as ICurve).GetSavePositions();
            //GeoVector[] dirs = new GeoVector[dbgpos.Length];

            //for (int i = 0; i < dbgpos.Length; i++)
            //{
            //    dirs[i] = (this as ICurve).DirectionAt(dbgpos[i]);
            //}
            //Polyline dbgpl = Polyline.Construct();
            //dbgpl.SetPoints(poles, false);
            //TetraederHull dbgTetraederHull = this.TetraederHull;
            //GeoObjectList dd = dbgTetraederHull.Debug;
#endif
            PlanarState ps = (this as ICurve).GetPlanarState();
            if (PlanarState.Planar == ps || PlanarState.UnderDetermined == ps)
            {
                Plane pl = (this as ICurve).GetPlane();
                ICurve2D c2d = (this as ICurve).GetProjectedCurve(pl);
                if (c2d == null || c2d.Length < maxError)
                {   // zu kurze machen u.U. Probleme
                    Line line = Line.Construct();
                    line.SetTwoPoints((this as ICurve).StartPoint, (this as ICurve).EndPoint);
                    return line;
                }
                if (linesOnly)
                {
                    ICurve2D approx = c2d.Approximate(linesOnly, maxError);
                    return approx.MakeGeoObject(pl) as ICurve;
                }
                else
                {
                    try
                    {
                        ArcLineFitting2D alf = new ArcLineFitting2D(c2d, maxError, false, true, poles.Length + degree);
                        return alf.Approx.MakeGeoObject(pl) as ICurve;
                    }
                    catch (Exception e)
                    {
                        if (e is ThreadAbortException) throw (e);
                        ICurve2D approx = c2d.Approximate(false, maxError);
                        return approx.MakeGeoObject(pl) as ICurve;

                    }
                }
            }
            else
            {
                if (linesOnly)
                {
                    //double[] pos = new double[knots.Length];
                    //for (int i = 0; i < pos.Length; ++i)
                    //{
                    //    pos[i] = (knots[i] - startParam) / (endParam - startParam);
                    //}
                    //return Curves.ApproximateLinear(this, pos, maxError);
                    List<double> pos = new List<double>();
                    pos.Add(0.0); // Startpunkt
                    GeoPoint lastPoint = (this as ICurve).StartPoint;
                    for (int i = 1; i < knots.Length - 1; ++i)
                    {
                        double pi = (knots[i] - startParam) / (endParam - startParam);
                        GeoPoint current = (this as ICurve).PointAt(pi);
                        double pm = (pi + pos[pos.Count - 1]) / 2.0;
                        GeoPoint middlePoint = (this as ICurve).PointAt(pm);
                        if (Geometry.DistPL(middlePoint, current, lastPoint) > maxError)
                        {
                            pos.Add(pi);
                            lastPoint = current;
                        }
                    }
                    pos.Add(1.0);
                    return Curves.ApproximateLinear(this, pos.ToArray(), maxError);
                }
                else
                {
                    try
                    {
                        ArcLineFitting3D alf = new ArcLineFitting3D(this, maxError, true, PoleCount + degree);
                        return alf.Approx;
                    }
                    catch (Exception e)
                    {
                        if (e is ThreadAbortException) throw (e);
                        return TetraederHull.Approximate(false, maxError);
                        //double[] pos = new double[knots.Length];
                        //for (int i = 0; i < pos.Length; ++i)
                        //{
                        //    pos[i] = (knots[i] - startParam) / (endParam - startParam);
                        //}
                        //return Curves.ApproximateLinear(this, pos, maxError);
                    }
                }
            }
        }

        /// <summary>
        /// Returns a copy of this closed spline that starts and ends at <paramref name="pos"/> (a position in [0, 1]) and
        /// runs through the same points in the same direction. This spline is not changed. The caller must make sure that
        /// start and end point are equal.
        /// </summary>
        internal BSpline SetCyclicalStartPoint(double pos)
        {
            // A periodic spline keeps an extended knot vector in its nurbs helper, so splitting it yields parts that do not
            // fit together below. The clamped copy of the full range is the same curve and splits correctly.
            if (periodic) return TrimParam(startParam, endParam).SetCyclicalStartPoint(pos);
            double par = startParam + pos * (endParam - startParam);
            BSpline[] parts = SplitParam(par);
            List<GeoPoint> tp = new List<GeoPoint>();
            if (parts.Length == 2)
            {
                List<double> sknots = new List<double>();
                List<GeoPoint> spoles = new List<GeoPoint>();
                List<double> sweights = new List<double>();
                List<int> smults = new List<int>();
                sknots.AddRange(parts[1].knots);
                spoles.AddRange(parts[1].poles);
                smults.AddRange(parts[1].multiplicities);
                smults[smults.Count - 1] -= 1;
                if (parts[1].weights != null) sweights.AddRange(parts[1].weights);
                double lkn = sknots[sknots.Count - 1];
                for (int i = 1; i < parts[0].knots.Length; i++)
                {
                    sknots.Add(lkn + parts[0].knots[i] - parts[0].knots[0]);
                    smults.Add(parts[0].multiplicities[i]);
                }
                for (int i = 1; i < parts[0].poles.Length; i++)
                {
                    spoles.Add(parts[0].poles[i]);
                    if (parts[0].weights != null) sweights.Add(parts[0].weights[i]);
                }
                BSpline res = BSpline.Construct();
                if (sweights.Count > 0) res.SetData(this.degree, spoles.ToArray(), sweights.ToArray(), sknots.ToArray(), smults.ToArray(), false);
                else res.SetData(this.degree, spoles.ToArray(), null, sknots.ToArray(), smults.ToArray(), false);
#if DEBUG
                GeoPoint pm = (res as ICurve).PointAt(0.001);
                ICurve dbg = (res as ICurve).Approximate(true, 0.1);
#endif
                return res;
            }
            return this.Clone() as BSpline;
        }

        double[] ICurve.TangentPosition(GeoVector direction)
        {
            // hier hilft nur interpolieren
            // oder die Tangenten in einer Projektion bestimmen, wobei die Ebene durch direction und eine
            // zweite gute Wahl gegeben ist. Die gefundenen Punkte gilt es in 3D dann zu überprüfen.
            if ((this as ICurve).GetPlanarState() == PlanarState.Planar)
            {
                Plane pl = (this as ICurve).GetPlane();
                if (Precision.IsDirectionInPlane(direction, pl))
                {
                    ICurve2D c2d = (this as ICurve).GetProjectedCurve(pl);
                    double[] res = c2d.TangentPointsToAngle(pl.Project(direction));
                    return res;
                }
                return null;
            }
            else
            {   // finde eine gute Ebene durch direction und die Kurve
                // folgendes ist sehr primitiv, bessere Lösung ist noch gesucht:
                GeoPoint p1 = (this as ICurve).PointAt(0.25);
                GeoPoint p2 = (this as ICurve).PointAt(0.75);
                try
                {
                    Plane pl = new Plane(p1, direction, p2 - p1);
                    ICurve2D c2d = (this as ICurve).GetProjectedCurve(pl);
                    double[] res = c2d.TangentPointsToAngle(pl.Project(direction));
                    List<double> resres = new List<double>();
                    for (int i = 0; i < res.Length; i++)
                    {
                        if (Precision.SameDirection((this as ICurve).DirectionAt(res[i]), direction, false))
                        {
                            resres.Add(res[i]);
                        }
                    }
                    return resres.ToArray();
                }
                catch (PlaneException)
                {
                    return null;
                }
            }
        }
        double[] ICurve.GetSelfIntersections()
        {
            if ((this as ICurve).GetPlanarState() == PlanarState.Planar)
            {
                return (this as ICurve).GetProjectedCurve((this as ICurve).GetPlane()).GetSelfIntersections();
            }
            else
            {
                double maxDist;
                bool isLinear;
                Plane pln = Plane.FromPoints(poles, out maxDist, out isLinear);
                if (!isLinear)
                {
                    return (this as ICurve).GetProjectedCurve(pln).GetSelfIntersections();
                }
            }
            return new double[0];
        }
        bool ICurve.SameGeometry(ICurve other, double precision)
        {
            if (other is BSpline)
            {
                BSpline c2 = other as BSpline;
                if (c2.poles.Length == poles.Length && c2.degree == degree)
                {
                    double df = (c2.poles[0] | poles[0]) + (c2.poles[c2.poles.Length - 1] | poles[poles.Length - 1]);
                    double dr = (c2.poles[0] | poles[poles.Length - 1]) + (c2.poles[c2.poles.Length - 1] | poles[0]);
                    bool reverse = df > dr;
                    if (df < precision && dr < precision)
                    {
                        reverse = (this as ICurve).StartDirection * (c2 as ICurve).StartDirection < 0;
                    }
                    if (!reverse)
                    {
                        for (int i = 0; i < poles.Length; i++)
                        {
                            if ((c2.poles[i] | poles[i]) > precision) return false;
                        }
                    }
                    else
                    {
                        for (int i = 0; i < poles.Length; i++)
                        {
                            if ((c2.poles[i] | poles[poles.Length - i - 1]) > precision) return false;
                        }
                    }
                    return true; // genaugenommen müsste man noch die Knoten überprüfen
                }
                for (int i = 0; i < KnotPoints.Length; i++)
                {
                    if ((c2 as ICurve).DistanceTo(KnotPoints[i]) > precision) return false;
                }
                for (int i = 0; i < c2.KnotPoints.Length; i++)
                {
                    if ((this as ICurve).DistanceTo(c2.KnotPoints[i]) > precision) return false;
                }
                if (KnotPoints.Length <= 2 && c2.KnotPoints.Length <= 2)
                {   // maybe same start and endpoint
                    if ((c2 as ICurve).DistanceTo((this as ICurve).PointAt(0.5)) > precision) return false;
                    if ((this as ICurve).DistanceTo((c2 as ICurve).PointAt(0.5)) > precision) return false;
                }
                return true;
            }
            return this.TetraederHull.SameGeometry(other, precision);
        }
        double ICurve.PositionAtLength(double position)
        {   // sehr ineffizient:
            ICurve aprox = (this as ICurve).Approximate(true, GetBoundingBox().Size / 1000);
            GeoPoint p = aprox.PointAt(aprox.PositionAtLength(aprox.Length / (this as ICurve).Length * position));
            return (this as ICurve).PositionOf(p);
        }
        double ICurve.ParameterToPosition(double parameter)
        {
            return (parameter - startParam) / (endParam - startParam);
        }
        double ICurve.PositionToParameter(double position)
        {
            return startParam + position * (endParam - startParam);
        }
        bool ICurve.Extend(double atStart, double atEnd)
        {
            return false;
        }
        BoundingBox ICurve.GetExtent()
        {
            return GetExtent(0.0);
        }
        bool ICurve.HitTest(BoundingBox cube)
        {
            return this.TetraederHull.HitTest(cube);
        }
        double[] ICurve.GetSavePositions()
        {
            // der Versuch ist noch nicht abgeschlossen, deshalb vorläufig ausklammern:
            //List<int> usplit = new List<int>();
            //GeoVector n0 = GeoVector.NullVector;
            //for (int i = 0; i < poles.Length-2; i++)
            //{
            //    if (i == 0)
            //    {
            //        n0 = (poles[i + 1] - poles[i]) ^ (poles[i + 2] - poles[i + 1]);
            //    }
            //    else
            //    {
            //        GeoVector n1 = (poles[i + 1] - poles[i]) ^ (poles[i + 2] - poles[i + 1]);
            //        if (Math.Sign(n0 * n1)<0) usplit.Add(i);
            //        n0 = n1;
            //    }
            //}

            //List<double> lres = new List<double>();
            //lres.Add(knots[0]);
            //for (int i = 0; i < usplit.Count; i++)
            //{
            //    // lineare Aufteilung der Pole auf die Knoten, ist das OK? Wenn man flatknots berücksichtigen will, muss man auch span verwenden
            //    double pos = (usplit[i]) / (double)poles.Length * knots.Length;
            //    int ind = (int)Math.Floor(pos);
            //    double rem = pos - ind;
            //    double u = knots[ind] + (knots[ind + 1] - knots[ind]) * rem;
            //    lres.Add(u);
            //}
            //lres.Add(knots[knots.Length - 1]);
            //for (int i = 0; i < lres.Count; i++)
            //{
            //    lres[i] = (lres[i] - knots[0]) / (knots[knots.Length - 1] - knots[0]);
            //}
            //for (int i = lres.Count - 1; i > 0; --i)
            //{
            //    if (lres[i] == lres[i - 1]) lres.RemoveAt(i);
            //}
            //return lres.ToArray();

            double[] res = new double[knots.Length];
            for (int i = 0; i < knots.Length; ++i)
            {
                // res[i] = (knots[i] - startParam) / (endParam - startParam); bringt u.U. negative Werte, fatal!
                res[i] = (knots[i] - knots[0]) / (knots[knots.Length - 1] - knots[0]);
            }
            return res;
        }
        double[] ICurve.GetExtrema(GeoVector direction)
        {
            Dictionary<GeoVector, double[]> dict = null;
            if (extrema == null)
            {
                extrema = new WeakReference(null);
            }
            try
            {
                if (extrema.Target != null)
                {
                    dict = extrema.Target as Dictionary<GeoVector, double[]>;
                }
            }
            catch (InvalidOperationException) { }
            if (dict == null) dict = new Dictionary<GeoVector, double[]>();
            double[] res;
            if (dict.TryGetValue(direction, out res))
            {
                return res;
            }
            res = TetraederHull.GetExtrema(direction);
            dict[direction] = res;
            extrema.Target = dict;
            return res;
        }
        double[] ICurve.GetPlaneIntersection(Plane plane)
        {
            GeoPoint[] ips;
            GeoPoint2D[] uvOnPlane;
            double[] uOnCurve;
            TetraederHull.PlaneIntersection(new PlaneSurface(plane), out ips, out uvOnPlane, out uOnCurve);
            return uOnCurve;
        }
        double ICurve.DistanceTo(GeoPoint p)
        {
            double pos = (this as ICurve).PositionOf(p);
            if (pos >= 0.0 && pos <= 1.0)
            {
                GeoPoint pCurve = (this as ICurve).PointAt(pos);
                return pCurve | p;
            }
            else
            {
                return Math.Min(p | (this as ICurve).StartPoint, p | (this as ICurve).EndPoint);
            }
        }
        bool ICurve.TryPointDeriv2At(double position, out GeoPoint point, out GeoVector deriv1, out GeoVector deriv2)
        {
            double param = startParam + position * (endParam - startParam);
            // The nurbs routines differentiate by the KNOT parameter, while this method is asked for the
            // derivatives by the normalized position, as ICurve.DirectionAt is. Chain rule: the first
            // derivative scales with the length of the knot range, the second with its square. Without this
            // the values were too small by that factor - invisible for a spline whose knots happen to run
            // from 0 to 1, which is what ThroughPoints produces, and wrong by 4 for the nine pole circle,
            // whose knots run from 0 to 4.
            double toPosition = endParam - startParam;
            lock (bSplineLock)
            {
                // Same shape as PointDirAtParam, and for the same two reasons. The nurbs helper is built
                // lazily, and this method used to read those fields without asking for it - on a spline that
                // had not been evaluated yet all four are null. And which of them is set has to be TESTED:
                // the 2d branches were reached through a bare else, so a planar RATIONAL spline, where only
                // nurbs2d is set, ran into plane being null. Together that made the method throw on a fresh
                // rational planar spline and work on the same spline after any call to PointAt.
                if (!nurbsHelper) MakeNurbsHelper();
                if (plane.HasValue && (nubs2d != null | nurbs2d != null))
                {
                    if (nubs2d != null)
                    {
                        GeoPoint2D ndir1, ndir2, point2d;
                        nubs2d.KeepDeriv2(); // see there: otherwise every call sets up the second derivative anew
                        nubs2d.CurveDeriv2(param, out point2d, out ndir1, out ndir2);
                        point = plane.Value.ToGlobal(point2d);
                        deriv1 = toPosition * plane.Value.ToGlobal(ndir1.ToVector());
                        deriv2 = toPosition * toPosition * plane.Value.ToGlobal(ndir2.ToVector());
                        return true;
                    }
                    else
                    {
                        GeoPoint2DH ndir1, ndir2, point2d;
                        nurbs2d.KeepDeriv2(); // see there: otherwise every call sets up the second derivative anew
                        nurbs2d.CurveDeriv2(param, out point2d, out ndir1, out ndir2);
                        point = plane.Value.ToGlobal((GeoPoint2D)point2d);
                        deriv1 = toPosition * plane.Value.ToGlobal((GeoVector2D)ndir1);
                        deriv2 = toPosition * toPosition * plane.Value.ToGlobal((GeoVector2D)ndir2);
                        return true;
                    }
                }
                if (nubs3d != null)
                {
                    GeoPoint ndir1, ndir2;
                    nubs3d.KeepDeriv2(); // see there: otherwise every call sets up the second derivative anew
                    nubs3d.CurveDeriv2(param, out point, out ndir1, out ndir2);
                    deriv1 = toPosition * ndir1.ToVector();
                    deriv2 = toPosition * toPosition * ndir2.ToVector();
                    return true;
                }
                if (nurbs3d != null)
                {
                    GeoPointH npoint, ndir1, ndir2;
                    nurbs3d.KeepDeriv2(); // see there: otherwise every call sets up the second derivative anew
                    nurbs3d.CurveDeriv2(param, out npoint, out ndir1, out ndir2);
                    point = npoint;
                    deriv1 = toPosition * (GeoVector)ndir1;
                    deriv2 = toPosition * toPosition * (GeoVector)ndir2;
                    return true;
                }
                // nothing to evaluate with. The callers all have a numerical fallback for this.
                point = (poles != null && poles.Length > 0) ? poles[0] : GeoPoint.Origin;
                deriv1 = deriv2 = GeoVector.NullVector;
                return false;
            }
        }
        #endregion
        #region IOcasEdge Members
        #endregion
        #region IColorDef Members
        private ColorDef colorDef;
        /// <summary>
        /// The color of this spline, null if it has none of its own. Setting it is an undoable attribute change that raises the
        /// change events; a "color from parent" value is resolved against the <see cref="Block"/> that owns this object.
        /// </summary>
        public ColorDef ColorDef
        {
            get => colorDef;
            set
            {
                using (ChangingAttribute.Create(this, colorDef))
                {
                    colorDef = ColorDefForOwner(value);
                }
            }
        }
        void IColorDef.SetTopLevel(ColorDef newValue)
        {
            colorDef = newValue;
        }
        void IColorDef.SetTopLevel(ColorDef newValue, bool overwriteChildNullColor)
        {
            (this as IColorDef).SetTopLevel(newValue);
        }
        #endregion
        #region ILineWidth Members
        private LineWidth lineWidth;
        /// <summary>
        /// The line width used to display this spline, null for the default. Setting it is an undoable attribute change that
        /// raises the change events.
        /// </summary>
        public LineWidth LineWidth
        {
            get => lineWidth;
            set
            {
                using (ChangingAttribute.Create(this, lineWidth))
                {
                    lineWidth = value;
                }
            }
        }
        #endregion
        #region ILinePattern Members
        private LinePattern linePattern;
        /// <summary>
        /// The line pattern (dashes) used to display this spline, null for a solid line. Setting it is an undoable attribute
        /// change that raises the change events.
        /// </summary>
        public LinePattern LinePattern
        {
            get => linePattern;
            set
            {
                using (ChangingAttribute.Create(this, linePattern))
                {
                    linePattern = value;
                }
            }
        }
        #endregion
        #region ICndHlp3DEdge Members
#if DEBUG
#endif
        private void GetPeriodicPoles(out GeoPoint[] ppoles, out double[] pweights, out double[] pknots, out int[] pmultiplicities)
        {
            List<double> knotslist = new List<double>();
            for (int i = 0; i < knots.Length; ++i)
            {
                for (int j = 0; j < multiplicities[i]; ++j)
                {
                    knotslist.Add(knots[i]);
                }
            }
            double dknot = knots[knots.Length - 1] - knots[0];
            int secondknotindex = multiplicities[0];
            for (int i = 0; i <= degree - multiplicities[0]; ++i)
            {
                knotslist.Insert(0, knotslist[knotslist.Count - degree - i] - dknot);
                ++secondknotindex;
            }
            while (knotslist.Count - degree - 1 < poles.Length + degree)
            {
                knotslist.Add(knotslist[secondknotindex] + dknot);
                ++secondknotindex;
            }
            List<double> lpknots = new List<double>();
            lpknots.Add(knotslist[0]);
            List<int> lmult = new List<int>();
            lmult.Add(1);
            for (int i = 1; i < knotslist.Count; ++i)
            {
                if (knotslist[i] == lpknots[lpknots.Count - 1])
                {
                    ++lmult[lmult.Count - 1];
                }
                else
                {
                    lpknots.Add(knotslist[i]);
                    lmult.Add(1);
                }
            }
            pknots = lpknots.ToArray();
            pmultiplicities = lmult.ToArray();
            ppoles = new GeoPoint[poles.Length + degree];
            pweights = new double[poles.Length + degree];
            for (int i = 0; i < poles.Length; ++i)
            {
                ppoles[i] = poles[i];
                if (weights != null) pweights[i] = weights[i];
                else pweights[i] = 1.0;
            }
            for (int i = 0; i < degree; ++i)
            {
                ppoles[poles.Length + i] = poles[i];
                if (weights != null) pweights[poles.Length + i] = weights[i];
                else pweights[i] = 1.0;
            }
        }
        #endregion
        internal bool GetSimpleCurve(double precision, out ICurve simpleCurve)
        {
            simpleCurve = null;
            if (degree == 1)
            {
                if (this.poles.Length == 2)
                {
                    Line l = Line.Construct();
                    l.SetTwoPoints((this as ICurve).StartPoint, (this as ICurve).EndPoint);
                    simpleCurve = l;
                    return true;
                }
                else if (poles.Length > 2)
                {
                    bool isLine = true;
                    for (int i = 1; i < poles.Length - 1; i++)
                    {
                        if (Geometry.DistPL(poles[i], (this as ICurve).StartPoint, (this as ICurve).EndPoint) > precision)
                        {
                            isLine = false;
                            break;
                        }
                    }
                    if (isLine)
                    {
                        Line l = Line.Construct();
                        l.SetTwoPoints((this as ICurve).StartPoint, (this as ICurve).EndPoint);
                        simpleCurve = l;
                        return true;
                    }
                    else
                    {
                        try
                        {
                            Polyline pl = Polyline.Construct();
                            pl.SetPoints(poles, false);
                            simpleCurve = pl;
                            return true;
                        }
                        catch (PolylineException) { }
                    }
                }
            }
            GeoPoint p1 = (this as ICurve).StartPoint;
            GeoPoint p2 = (this as ICurve).PointAt(1.0 / 3.0);
            GeoPoint p3 = (this as ICurve).PointAt(2.0 / 3.0);
            GeoPoint p4 = (this as ICurve).EndPoint;
            GeoVector v1 = (this as ICurve).StartDirection;
            GeoVector v2 = (this as ICurve).DirectionAt(1.0 / 3.0);
            GeoVector v3 = (this as ICurve).DirectionAt(2.0 / 3.0);
            GeoVector v4 = (this as ICurve).EndDirection;
            if (Precision.SameDirection(v1, v2, false) && Precision.SameDirection(v3, v4, false))
            {   // Kreis- und Ellipse(nbogen) sind hier ausgeschlossen, möglicherweise Linie
                if (Geometry.DistPL(p2, p1, p4) < Precision.eps && Geometry.DistPL(p3, p1, p4) < Precision.eps)
                {
                    bool ok = true;
                    int n = Math.Max(poles.Length - degree + 2, 4); // mindestens 4 Punkte, weil ggf aus 3 entstanden, die ja schon stimmen
                    double du = 1.0 / n;
                    for (int i = 1; i < n; i++)
                    {
                        GeoPoint pp = (this as ICurve).PointAt(i * du);
                        if (Geometry.DistPL(pp, p1, p4) > Precision.eps)
                        {
                            ok = false;
                            break;
                        }
                    }
                    if (ok)
                    {
                        Line l = Line.Construct();
                        l.SetTwoPoints(p1, p4);
                        simpleCurve = l;
                        return true;
                    }
                }
            }
            Ellipse e = Ellipse.Construct();
            try
            {
                if (Geometry.Dist(p1, p4) < Geometry.Dist(p2, p3))
                {
                    e.SetCircle3Points(p1, p2, p3, Plane.XYPlane);
                }
                else
                {
                    e.SetCircle3Points(p1, p2, p4, Plane.XYPlane);
                }
                // jetzt ist ein Kreis bestimmt. Wie gut ist dieser?
                bool ok = true;
                int n = Math.Max(poles.Length - degree + 2, 5); // mindestens 4 Punkte, weil ggf aus 3 entstanden, die ja schon stimmen
                double du = 1.0 / n;
                for (int i = 1; i < n; i++)
                {
                    GeoPoint pp = (this as ICurve).PointAt(i * du);
                    if (Math.Abs(Geometry.Dist(pp, e.Center) - e.Radius) > precision)
                    {
                        ok = false;
                        break;
                    }
                }
                if (ok)
                {
                    if (Precision.IsEqual(p1, p4))
                    {   // der Kreis muss auch beim Startpunkt der Kurve beginnen
                        GeoPoint2D sp = e.Plane.Project(p1);
                        GeoVector2D sdir = sp - GeoPoint2D.Origin;
                        Plane pln = new Plane(e.Center, e.Plane.ToGlobal(sdir), e.Plane.ToGlobal(sdir.ToLeft()));
                        e.Plane = pln;
                        if (e.StartDirection * v1 < 0.0)
                        {
                            pln = new Plane(e.Center, e.Plane.DirectionX, -e.Plane.DirectionY);
                            e.Plane = pln;
                        }
                        // bool dbg = Precision.SameNotOppositeDirection(e.StartDirection, v1);
                        simpleCurve = e;
                        return true;
                    }
                    else
                    {
                        e.SetArc3Points(p1, (this as ICurve).PointAt(0.5), p4, Plane.XYPlane);
                        if (Math.Abs(e.SweepParameter) > 0.01)
                        {   // wenn der Bogen weniger als 5° hat, ist die Berechnung zu gewagt
                            simpleCurve = e;
                            return true;
                        }
                    }
                }
            }
            catch (EllipseException)
            {
                // ist doch kein Kreis
            }
            // ein anderer Test, möglicherweise sind die Tangenten nicht ok
            // noch 3 weitere Punkte
            {
                GeoPoint p5 = (this as ICurve).PointAt(1.0 / 6.0);
                GeoPoint p6 = (this as ICurve).PointAt(3.0 / 6.0);
                GeoPoint p7 = (this as ICurve).PointAt(5.0 / 6.0);
                double md;
                bool isLine;
                Plane pln = Plane.FromPoints(new GeoPoint[] { p1, p2, p3, p4, p5, p6, p7 }, out md, out isLine);
                if (md < precision)
                {
                    GeoPoint2D[] pp2d = new GeoPoint2D[7];
                    pp2d[0] = pln.Project(p1);
                    pp2d[1] = pln.Project(p2);
                    pp2d[2] = pln.Project(p3);
                    pp2d[3] = pln.Project(p4);
                    pp2d[4] = pln.Project(p5);
                    pp2d[5] = pln.Project(p6);
                    pp2d[6] = pln.Project(p7);
                    GeoPoint2D center;
                    double radius;
                    double dd = Geometry.CircleFitLs(pp2d, out center, out radius) / pp2d.Length;
                    // dd = Math.Sqrt(dd / pp2d.Length);
                    if (dd < precision)
                    {
                        e = Ellipse.Construct();
                        if ((p1 | p4) < precision)
                        {
                            e.SetCirclePlaneCenterRadius(pln, pln.ToGlobal(center), radius);
                        }
                        else
                        {
                            GeoPoint c3d = pln.ToGlobal(center);
                            GeoVector cross = pln.ToLocal((p1 - c3d) ^ (p4 - c3d));
                            e.SetArcPlaneCenterStartEndPoint(pln, center, pp2d[0], pp2d[3], pln, cross.z > 0); // direction muss noch getestet werden
#if DEBUG
                            try
                            {
                                GeoObjectList dbg = new GeoObjectList(e);
                                Polyline pl3d = Polyline.Construct();
                                pl3d.SetPoints(new GeoPoint[] { p1, p5, p2, p6, p3, p7, p4 }, false);
                                dbg.Add(pl3d);
                            }
                            catch { }
#endif
                        }
                        simpleCurve = e;
                        return true;
                    }
                }

            }
            return false;
        }
        internal void MoveParameterSpace(double offset)
        {   // wird benötigt um den Parameterraum für Opencascade passend herzustellen
            startParam += offset;
            endParam += offset;
            for (int i = 0; i < knots.Length; i++)
            {
                knots[i] += offset;
            }
            InvalidateSecondaryData();
        }
        internal void reparametrize(double s, double e)
        {
            double f = (e - s) / (knots[knots.Length - 1] - knots[0]);
            double k0 = knots[0];
            for (int i = 0; i < knots.Length; i++)
            {
                knots[i] = s + (knots[i] - k0) * f;
            }
            startParam = s;
            endParam = e;
            InvalidateSecondaryData();
            MakeNurbsHelper();
        }

        internal double CurvatureAt(double pos)
        {
            GeoPoint point;
            GeoVector deriv1;
            GeoVector deriv2;
            if ((this as ICurve).TryPointDeriv2At(pos, out point, out deriv1, out deriv2))
            {
                double d1l = deriv1.Length;
                return (deriv1 ^ deriv2).Length / (d1l * d1l * d1l);
            }
            return 0;
        }
        internal BoundingBox GetIntervalExtent(double pmin, double pmax)
        {   // liefert die Ausdehnung eines Abschnitts der Kurve in 3D
            BoundingBox res = BoundingBox.Empty;
            res.MinMax(PointAtParam(pmin));
            res.MinMax(PointAtParam(pmax));
            if (!nurbsHelper) MakeNurbsHelper();
            if (degree <= 3 && (nubs3d != null || (nubs2d != null && plane.HasValue)))
            {   // non rational and degree <= 3: the extrema can be computed directly (quadratic formula)
                // instead of the approximating bisection of TetraederHull.GetExtrema
                AddSpanExtremaExact(pmin, pmax, ref res);
                return res;
            }
            foreach (GeoVector dir in GeoVector.MainAxis)
            {
                double[] par = (this as ICurve).GetExtrema(dir);
                for (int i = 0; i < par.Length; ++i)
                {
                    double p = startParam + par[i] * (endParam - startParam);
                    if (p > pmin && p < pmax) res.MinMax(PointAtParam(p));
                }
            }
            return res;
        }
        /// <summary>
        /// Adds the extrema of the curve in the main axis directions on the knot interval [pmin, pmax] to res.
        /// Only for non rational curves of degree &lt;= 3: on each knot span the curve is a single polynomial
        /// segment, so the derivative of each coordinate is a polynomial of degree &lt;= 2 in the local Bézier
        /// parameter, whose roots are found directly with the quadratic formula. In contrast to the
        /// TetraederHull based ICurve.GetExtrema this is exact and complete (extrema without a sign change of
        /// the derivative at the tetraeder base points cannot be missed) and needs no iteration.
        /// </summary>
        private void AddSpanExtremaExact(double pmin, double pmax, ref BoundingBox res)
        {
            for (int i = 0; i < knots.Length - 1; ++i)
            {
                if (knots[i + 1] <= pmin || knots[i] >= pmax) continue;
                // knots inside the interval are candidates, too: at knots with reduced continuity an extremum
                // does not need a vanishing derivative
                if (knots[i] > pmin) res.MinMax(PointAtParam(knots[i]));
                if (knots[i + 1] < pmax) res.MinMax(PointAtParam(knots[i + 1]));
                if (degree < 2) continue; // linear segments have no inner extrema
                GeoPoint[] bez; // the Bézier poles of this knot span
                double k0, k1;
                if (nubs3d != null)
                {
                    bez = nubs3d.GetSpanBezier(0.5 * (knots[i] + knots[i + 1]), out k0, out k1);
                }
                else
                {
                    GeoPoint2D[] bez2d = nubs2d.GetSpanBezier(0.5 * (knots[i] + knots[i + 1]), out k0, out k1);
                    bez = new GeoPoint[bez2d.Length];
                    for (int j = 0; j < bez.Length; ++j) bez[j] = plane.Value.ToGlobal(bez2d[j]);
                }
                for (int axis = 0; axis < 3; ++axis)
                {
                    // derivative of this coordinate in Bernstein form; the constant factor degree/(k1-k0)
                    // is irrelevant for the roots
                    double t1 = 0.0, t2 = 0.0;
                    int cnt;
                    if (degree == 3)
                    {
                        double d0 = Component(bez[1], axis) - Component(bez[0], axis);
                        double d1 = Component(bez[2], axis) - Component(bez[1], axis);
                        double d2 = Component(bez[3], axis) - Component(bez[2], axis);
                        // d0*(1-t)² + 2*d1*t*(1-t) + d2*t² == 0 in monomial form:
                        cnt = SolveQuadratic(d0 - 2 * d1 + d2, 2 * (d1 - d0), d0, out t1, out t2);
                    }
                    else
                    {   // degree == 2: the derivative is linear
                        double d0 = Component(bez[1], axis) - Component(bez[0], axis);
                        double d1 = Component(bez[2], axis) - Component(bez[1], axis);
                        t2 = 0.0;
                        if (d0 == d1) cnt = 0; // constant derivative: no inner extremum
                        else
                        {
                            t1 = d0 / (d0 - d1);
                            cnt = 1;
                        }
                    }
                    for (int k = 0; k < cnt; ++k)
                    {
                        double t = (k == 0) ? t1 : t2;
                        if (t > 0.0 && t < 1.0)
                        {
                            double p = k0 + t * (k1 - k0);
                            if (p > pmin && p < pmax) res.MinMax(PointAtParam(p));
                        }
                    }
                }
            }
        }
        private static double Component(GeoPoint p, int axis)
        {
            return (axis == 0) ? p.x : (axis == 1) ? p.y : p.z;
        }
        /// <summary>
        /// Real roots of a*t² + b*t + c == 0. Numerically stable (the second root is computed as c/q to avoid
        /// cancellation) and scale invariant (no absolute epsilon: a tiny leading coefficient simply produces
        /// a root far outside any interval of interest). Returns the number of roots (0, 1 or 2).
        /// </summary>
        private static int SolveQuadratic(double a, double b, double c, out double t1, out double t2)
        {
            t1 = t2 = 0.0;
            if (a == 0.0)
            {
                if (b == 0.0) return 0;
                t1 = -c / b;
                return 1;
            }
            double disc = b * b - 4.0 * a * c;
            if (disc < 0.0) return 0;
            double sq = Math.Sqrt(disc);
            double q = (b >= 0.0) ? -0.5 * (b + sq) : -0.5 * (b - sq);
            t1 = q / a;
            if (q != 0.0) t2 = c / q;
            else t2 = t1; // b == 0 && c == 0: double root at 0
            if (t1 == t2) return 1;
            return 2;
        }

        ExplicitPCurve3D IExplicitPCurve3D.GetExplicitPCurve3D()
        {
            if (!nurbsHelper) MakeNurbsHelper();
            ExplicitPCurve3D res = null;
            //if (explicitPCurve3D != null && explicitPCurve3D.TryGetTarget(out res))
            if (explicitPCurve3D != null && explicitPCurve3D.IsAlive)
            {
                res = explicitPCurve3D.Target as ExplicitPCurve3D;
                if (res != null) return res;
            }
            if (nurbs3d != null)
            {
                Polynom[] px = new Polynom[knots.Length - 1];
                Polynom[] py = new Polynom[knots.Length - 1];
                Polynom[] pz = new Polynom[knots.Length - 1];
                Polynom[] pw = new Polynom[knots.Length - 1];
                for (int i = 0; i < knots.Length - 1; i++)
                {
                    Polynom[] pn = nurbs3d.CurvePointPolynom((knots[i] + knots[i + 1]) / 2.0);
                    // das sind 4 Polynome, px,py,pz,pw
                    px[i] = pn[0];
                    py[i] = pn[1];
                    pz[i] = pn[2];
                    pw[i] = pn[3];
                }
                bool isRational = false;
                for (int i = 0; i < weights.Length; i++)
                {
                    if (weights[i] != 1.0)
                    {
                        isRational = true;
                        break;
                    }
                }
                if (isRational) res = new ExplicitPCurve3D(px, py, pz, pw, knots);
                else res = new ExplicitPCurve3D(px, py, pz, null, knots);
            }
            if (nubs3d != null)
            {
                Polynom[] px = new Polynom[knots.Length - 1];
                Polynom[] py = new Polynom[knots.Length - 1];
                Polynom[] pz = new Polynom[knots.Length - 1];
                for (int i = 0; i < knots.Length - 1; i++)
                {
                    Polynom[] pn = nubs3d.CurvePointPolynom((knots[i] + knots[i + 1]) / 2.0);
                    // das sind 4 Polynome, px,py,pz,pw
                    px[i] = pn[0];
                    py[i] = pn[1];
                    pz[i] = pn[2];
                }
                res = new ExplicitPCurve3D(px, py, pz, null, knots);
            }
            if (nurbs2d != null)
            {
                Polynom[] px = new Polynom[knots.Length - 1];
                Polynom[] py = new Polynom[knots.Length - 1];
                Polynom[] pz = new Polynom[knots.Length - 1];
                Polynom[] pw = new Polynom[knots.Length - 1];
                for (int i = 0; i < knots.Length - 1; i++)
                {
                    Polynom[] pn = nurbs2d.CurvePointPolynom((knots[i] + knots[i + 1]) / 2.0);
                    // das sind 4 Polynome, px,py,pw
                    px[i] = pn[0];
                    py[i] = pn[1];
                    pz[i] = new Polynom(0.0, 1);
                    pw[i] = pn[2];
                }
                bool isRational = false;
                for (int i = 0; i < weights.Length; i++)
                {
                    if (weights[i] != 1.0)
                    {
                        isRational = true;
                        break;
                    }
                }
                if (isRational) res = new ExplicitPCurve3D(px, py, pz, pw, knots);
                else res = new ExplicitPCurve3D(px, py, pz, null, knots);
                res = res.GetModified((this as ICurve).GetPlane().ModOpToGlobal);
            }
            if (nubs2d != null)
            {
                Polynom[] px = new Polynom[knots.Length - 1];
                Polynom[] py = new Polynom[knots.Length - 1];
                Polynom[] pz = new Polynom[knots.Length - 1];
                for (int i = 0; i < knots.Length - 1; i++)
                {
                    Polynom[] pn = nubs2d.CurvePointPolynom((knots[i] + knots[i + 1]) / 2.0);
                    // das sind 4 Polynome, px,py,pz,pw
                    px[i] = pn[0];
                    py[i] = pn[1];
                    pz[i] = new Polynom(0.0, 1);
                }
                res = new ExplicitPCurve3D(px, py, pz, null, knots);
                res = res.GetModified((this as ICurve).GetPlane().ModOpToGlobal);
            }
            explicitPCurve3D = new WeakReference(res);
            return res;
        }

        /// <inheritdoc/>
        public override BoundingRect GetExtent(Projection projection, ExtentPrecision extentPrecision)
        {
            return (this as ICurve).GetProjectedCurve(projection.ProjectionPlane).GetExtent();
        }

        /// <summary>
        /// true if this spline is rational, i.e. at least one weight differs from 1.0. Non-rational splines can be exported in
        /// simpler forms (e.g. without the rational flag in DXF, as a plain B_SPLINE_CURVE_WITH_KNOTS in STEP).
        /// </summary>
        public bool HasWeights
        {
            get
            {
                if (weights != null)
                {
                    for (int i = 0; i < weights.Length; i++)
                    {
                        if (weights[i] != 1.0) return true;
                    }
                }
                return false;
            }
        }

        int IExportStep.Export(ExportStep export, bool topLevel)
        {
            //#12410=(BOUNDED_CURVE() B_SPLINE_CURVE(4,(#12360,#12370,#12380,#12390,#12400),.UNSPECIFIED.,.F.,.F.) B_SPLINE_CURVE_WITH_KNOTS((5,5),(0.,
            //            0.70616683187357),.UNSPECIFIED.) CURVE() GEOMETRIC_REPRESENTATION_ITEM() RATIONAL_B_SPLINE_CURVE((1., 1., 0.99999757396074, 1., 1.)) REPRESENTATION_ITEM(''));
            string spoles = export.Write(poles);
            int bsp;
            if (HasWeights)
            {
                bsp = export.WriteDefinition("(BOUNDED_CURVE() B_SPLINE_CURVE(" + degree.ToString() + ",(" + spoles + "),.UNSPECIFIED.,.F.,.F.) B_SPLINE_CURVE_WITH_KNOTS(("
                    + export.ToString(multiplicities, false) + "),(" + export.ToString(knots) + "),.UNSPECIFIED.) CURVE() GEOMETRIC_REPRESENTATION_ITEM() RATIONAL_B_SPLINE_CURVE(("
                    + export.ToString(weights) + ")) REPRESENTATION_ITEM(''))");
            }
            else
            {
                //#113 = B_SPLINE_CURVE_WITH_KNOTS('',4,(#114,#115,#116,#117,#118,#119,
                //#120,#121,#122,#123,#124,#125,#126,#127,#128,#129,#130,#131,#132,
                //#133,#134,#135,#136,#137,#138,#139),.UNSPECIFIED.,.F.,.F.,(5,3,3,3,3
                //,3,3,3,5),(0.E + 000, 7.638112305017E-002, 0.1527622461, 0.229143369151,
                //0.305524492201, 0.381905615251, 0.458286738301, 0.534667861351,
                //0.611048984401),.UNSPECIFIED.);
                bsp = export.WriteDefinition("B_SPLINE_CURVE_WITH_KNOTS(''," + degree.ToString() + ",(" + spoles + "),.UNSPECIFIED.,.F.,.F.,("
                    + export.ToString(multiplicities, false) + "),(" + export.ToString(knots) + "),.UNSPECIFIED.)");
            }
            if (topLevel)
            {
                int gcs = export.WriteDefinition("GEOMETRIC_CURVE_SET('',(#" + bsp.ToString() + "))");
                ColorDef cd = ColorDef;
                if (cd == null) cd = new ColorDef("Black", Color.Black);
                cd.MakeStepStyle(gcs, export);
                int product = export.WriteDefinition("PRODUCT( '','','',(#2))");
                int pdf = export.WriteDefinition("PRODUCT_DEFINITION_FORMATION_WITH_SPECIFIED_SOURCE( ' ', 'NONE', #" + product.ToString() + ", .NOT_KNOWN. )");
                int pd = export.WriteDefinition("PRODUCT_DEFINITION( 'NONE', 'NONE', #" + pdf.ToString() + ", #3 )");
                int pds = export.WriteDefinition("PRODUCT_DEFINITION_SHAPE( 'NONE', 'NONE', #" + pd.ToString() + " )");
                int sr = export.WriteDefinition("SHAPE_REPRESENTATION('', ( #" + gcs.ToString() + "), #4 )");
                export.WriteDefinition("SHAPE_DEFINITION_REPRESENTATION( #" + pds.ToString() + ", #" + sr.ToString() + ")");
                return sr;
            }
            else
            {
                return bsp;
            }

        }
        /// <inheritdoc/>
        public IReadOnlyList<GeoVector> PointAndDerivativesAt(double position, int grad)
        {
            return GeneralCurve.PointAndDerivativesAt(this, position, grad);
        }
#if DEBUG
        internal Polyline DebugSegments
        {
            get
            {
                int dbglen = 1000;
                List<GeoPoint> vtx = new List<GeoPoint>();
                for (int i = 0; i < dbglen; i++)
                {
                    GeoPoint v = (this as ICurve).PointAt(i * 1.0 / dbglen);
                    if (vtx.Count > 0)
                    {
                        if ((vtx[vtx.Count - 1] | v) > Precision.eps) vtx.Add(v);
                    }
                    else
                    {
                        vtx.Add(v);
                    }
                }
                if (vtx.Count > 0)
                {
                    Polyline res = Polyline.Construct();
                    res.SetPoints(vtx.ToArray(), false);
                    return res;
                }
                else return null;
            }
        }
#endif
    }

    internal class QuadTreeBSpline : IQuadTreeInsertableZ
    {
        BSpline bspline;
        BSpline2D bspline2d;
        Projection projection; // wenn gesetzt, dann nicht eben
        double fx, fy, c;
        bool zInitialized;
        public QuadTreeBSpline(BSpline bspline, BSpline2D bspline2d, Projection projection)
        {
            this.bspline = bspline;
            this.bspline2d = bspline2d;
            zInitialized = false;
            this.projection = projection;
        }
        #region IQuadTreeInsertableZ Members

        double IQuadTreeInsertableZ.GetZPosition(GeoPoint2D p)
        {
            if (!zInitialized)
            {
                if ((bspline as ICurve).GetPlanarState() == PlanarState.Planar)
                {
                    Plane plane = (bspline as ICurve).GetPlane();
                    GeoPoint p1 = projection.UnscaledProjection * plane.Location;
                    GeoPoint p2 = projection.UnscaledProjection * (plane.Location + plane.DirectionX);
                    GeoPoint p3 = projection.UnscaledProjection * (plane.Location + plane.DirectionY);
                    // die Werte fx, fy und c bestimmen die Z-Position
                    double[,] m = new double[3, 3];
                    m[0, 0] = p1.x;
                    m[0, 1] = p1.y;
                    m[0, 2] = 1.0;
                    m[1, 0] = p2.x;
                    m[1, 1] = p2.y;
                    m[1, 2] = 1.0;
                    m[2, 0] = p3.x;
                    m[2, 1] = p3.y;
                    m[2, 2] = 1.0;
                    double[] b = new double[] { p1.z, p2.z, p3.z };
                    Matrix mx = DenseMatrix.OfArray(m);
                    Vector s = (Vector)mx.Solve(new DenseVector(b));
                    if (s != null)
                    {
                        fx = s[0];
                        fy = s[1];
                        c = s[2];
                        this.projection = null; // da es geklappt hat
                    }
                }
                zInitialized = true;
            }
            if (projection != null)
            {
                double pos = bspline2d.PositionOf(p);
                GeoPoint p3d = (bspline as ICurve).PointAt(pos);
                GeoPoint p1 = projection.UnscaledProjection * p3d;
                return p3d.z;
            }
            else
            {
                return fx * p.x + fy * p.y + c;
            }
        }

        #endregion

        #region IQuadTreeInsertable Members

        BoundingRect IQuadTreeInsertable.GetExtent()
        {
            return bspline2d.GetExtent();
        }

        bool IQuadTreeInsertable.HitTest(ref BoundingRect rect, bool includeControlPoints)
        {
            return bspline2d.HitTest(ref rect, includeControlPoints);
        }

        object IQuadTreeInsertable.ReferencedObject
        {
            get { return bspline; }
        }

        #endregion
    }
}
