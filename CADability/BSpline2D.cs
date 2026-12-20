using CADability.GeoObject;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.Serialization;
using System.Threading;

/*  ITERATIONSVERFAHREN
 * Bekannt sind oft zwei Positionen für den Parameter: einer links und einer rechts von der Lösung.
 * Am einfachsten und sichersten ist halt die Bisection, die immer in der Mitte eines Intervalls teilt.
 * Die braucht aber etwa 45 Schritte um die Lösung auf die gewünschte genauigkeit zu finden.
 * Oft is ein Proportionalitätsfaktor bekannt, der eine gute Schätzung für die Lösung liefert.
 * Wenn man das Intervall an dieser Stelle aufteilt, so liegt die Lösung im neuen Intervall oft hart an der
 * Grenze, z.B. im linken Intervall ganz rechts. Bei der Aufteilung dieses Intervalls wäre es jetzt ideal
 * die Aufteilung würde im Beispiel knapp links von der Lösung stattfinden, denn dann wäre das resultierende
 * Intervall sehr klein. Findet sie aber nicht auf der guten Seite statt, so ist in diesem Schritt fast 
 * nichts gewonnen. In dem adaptiven Verfahren wird dann nicht aufgeteilt, sondern der Proportionalitätsfaktor 
 * geändert, so dass in der nächsten Runde hoffentlich ein bessere Aufteilung stattfindet. Dieses Verfahren
 * sollte in allen Iterationen verwendet werden. Es konvergiert fast immer sehr gut und es ist im Extremfall 
 * sicher, d.h. es erhöht den Proportionalitätsfaktor bis er über 0.25 ist und somit fast wie die Bisektion
 * arbeitet. Siehe "poscorrfactor". 
 * Der Effekt ist oft ein Wechsel zwischen 
 *      1. Aufteilung in etwa in der Mitte nahe der Löung (wie Bisektion)
 *      2. Aufteilung in ein neues (sehr kleines) Intervall, bei dem die Lösung in etwa in der Mitte liegt
 * Im Durchschnitt sind es weniger als 10 Schritte im Vergleich zu 45 Schritten bei der einfachen Bisektion.
 */

namespace CADability.Curve2D
{
    /// <summary>
    /// A non-uniform rational B-spline curve (NURBS) in 2d. It is mostly used as a curve in the parameter space of a surface
    /// (e.g. as part of the outline of a <see cref="Face"/>) or as the projection of a 3d <see cref="BSpline"/> onto a plane.
    /// The curve is defined by its poles (control points), optional weights (a rational spline has one weight per pole),
    /// the knots with their multiplicities, the degree and a start and end parameter. The underlying NURBS is always clamped,
    /// the periodic flag only records how the spline was created. Like every <see cref="ICurve2D"/> it is addressed by a
    /// normalized parameter running from 0.0 (start point) to 1.0 (end point).
    /// </summary>
    [Serializable()]
    public class BSpline2D : GeneralCurve2D, ISerializable, IDeserializationCallback, IDebuggerVisualizer, IExplicitPCurve2D
    {
        private GeoPoint2D[] poles; // die Kontrollpunkte, deren Anzahl bestimmt die Größe der anderen Arrays
        private double[] weights; // kann leer sein oder genausogroß wie poles (letzerer Fall ist rational)
        private double[] knots; // die Knotenwerte (für non uniform)
        private int[] multiplicities; // wie oft wird jeder Knotenwert verwendet
        // die Summe der multiplicities ist (Anzahl poles)-degree-1 (offen) bzw.
        // die Summe der multiplicities ohne die letzte ist (Anzahl poles) (geschlossen)
        private int degree; // Grad
        private bool periodic; // geschlossen. das ist nur eine Information wie der Spline entstanden ist
        // der zugrundeliegende NURBS ist immer "Clamped"
        private double startParam; // geht hier los
        private double endParam; // und endet da
        // die folgenden werden nicht gespeichert, sind nur für die HiddenLine Darstellung von Bedeutung:
        private BSpline original;
        private Plane projectionPlane;
        private double zMin, zMax;
        // die folgenden Daten sind für die schnelle Berechnung und können null sein
        private Nurbs<GeoPoint2D, GeoPoint2DPole> nubs; // nicht rational, nur einer der beiden wird gesetzt
        private Nurbs<GeoPoint2DH, GeoPoint2DHPole> nurbs; // rational
        //private GeoPoint2D[] interpol; // gewisse Stützpunkte für jeden Knoten und ggf Zwischenpunkte (Wendepunkte, zu große Dreiecke)
        //private GeoVector2D[] interdir; // Richtungen an den Stützpunkten
        //private double[] interparam; // Parameterwerte an den Stützpunkten
        //private GeoPoint2D[] tringulation; // Dreiecks-Zwischenpunkte (einer weniger als interpol)
        private double parameterEpsilon; // ein epsilon, welches sich auf den Parameter bezieht. Abbruch für Iterationen
        private double distanceEpsilon; // ein epsilon, welches sich auf die Ausdehnung bezieht. Abbruch für Iterationen
        WeakReference<ExplicitPCurve2D> explicitPCurve2D;
        // Length integrates the curve, which is far too expensive to repeat.
        // Negative means "not computed yet"; InvalidateCache resets it.
        private double length = -1.0;
        private double polygonLength = -1.0; // the length of the control polygon, see NegligibleDerivative
        private List<double> cornerKnots; // see CornerKnots
        // The parameters at which the interpolating constructor passes through its points, kept so that
        // the overload taking a throughpointsparam array can hand them back. Null otherwise.
        private double[] interpolationParameters;
        // Arc length at each knot, and the knots it belongs to, both in normalized parameter space.
        // null means "not built yet"; reset together with length.
        private double[] cumulativeLength;
        private double[] spanBoundaries;

        private void InvalidateCache()
        {
            base.ClearTriangulation();
            //interpol = null;
            //interdir = null;
            //interparam = null;
            //tringulation = null;
            nubs = null;
            nurbs = null;
            explicitPCurve2D = null;
            length = -1.0;
            cumulativeLength = null;
            Init();
        }
        private void MakeFlat()
        {
            List<double> knotslist = new List<double>();
            int dbgnumkn = 0;
            for (int i = 0; i < knots.Length; ++i)
            {
                dbgnumkn += multiplicities[i];
                for (int j = 0; j < multiplicities[i]; ++j)
                {
                    knotslist.Add(knots[i]);
                }
            }

            //Unreachable code
            /*
            if (false) // periodic ist nur eine Info, der Spline selbst ist doch immer geclampet, oder?
            // if (periodic)
            {
                double dknot = knots[knots.Length - 1] - knots[0];
                // neue Idee: 
                // 1. es werden immer "degree" poles hinten angehängt
                // 2. vor dem 2. Knoten müssen immer degree+1 Knoten sein ( siehe STEP/piece0: dort sind alle Knoten 4-fach
                //    bei degree=5 und FindSpan muss immer eine Stelle finden, an der es gerade wechselt)
                // 3. es werden soviele Knoten hinten angehängt, dass "knotslist.Length-degree-1 ==  poles.length" gilt
                int secondknotindex = multiplicities[0]; // dort ist der erste von 0 verschiedene Knoten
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
            */

            if (weights == null)
            {
                GeoPoint2D[] npoles;
                
                //Unreachable code
                /* if (false)
                //if (periodic)
                {
                    npoles = new GeoPoint2D[poles.Length + degree];
                    for (int i = 0; i < poles.Length; ++i)
                    {
                        npoles[i] = poles[i];
                    }
                    for (int i = 0; i < degree; ++i)
                    {
                        npoles[poles.Length + i] = poles[i];
                    }
                    // nach neuer idee, war vorher so:
                    //for (int i = 0; i < 2 * degree - 2; ++i)
                    //{
                    //    npoles[poles.Length + i] = poles[i];
                    //}
                    //if (knotslist.Count - degree - 1 < npoles.Length)
                    //{   // das kommt bei STEP/piece0 z.B. vor, kommt ja nur über OpenCascade
                    //    knotslist.Insert(0, knotslist[0]);
                    //}
                }*/
                //else
                //{

                    npoles = new GeoPoint2D[poles.Length];
                    for (int i = 0; i < poles.Length; ++i)
                    {
                        npoles[i] = poles[i];
                    }
                //}
                this.nubs = new Nurbs<GeoPoint2D, GeoPoint2DPole>(degree, npoles, knotslist.ToArray());
                nubs.InitDeriv1();
            }
            else
            {
                GeoPoint2DH[] npoles;
                
                //Unreachable code
                /*if (false)
                // if (periodic)
                {
                    npoles = new GeoPoint2DH[poles.Length + degree];
                    for (int i = 0; i < poles.Length; ++i)
                    {
                        npoles[i] = new GeoPoint2DH(poles[i], weights[i]);
                    }
                    for (int i = 0; i < degree; ++i)
                    {
                        npoles[poles.Length + i] = new GeoPoint2DH(poles[i], weights[i]);
                    }
                    // s.o.
                }
                else
                {*/
                    npoles = new GeoPoint2DH[poles.Length];
                    for (int i = 0; i < poles.Length; ++i)
                    {
                        npoles[i] = new GeoPoint2DH(poles[i], weights[i]);
                    }
                //}
                this.nurbs = new Nurbs<GeoPoint2DH, GeoPoint2DHPole>(degree, npoles, knotslist.ToArray());
                nurbs.InitDeriv1();
            }

            parameterEpsilon = Math.Max(Math.Abs(startParam), Math.Abs(endParam)) * 1e-14;
            BoundingRect ext = BoundingRect.EmptyBoundingRect;
            for (int i = 0; i < poles.Length; ++i)
            {
                ext.MinMax(poles[i]);
            }
            distanceEpsilon = (ext.Width + ext.Height) * 1e-14;
        }
        //        private void MakeTriangulation()
        //        {
        //            List<GeoPoint2D> tristart = new List<GeoPoint2D>();
        //            List<GeoPoint2D> triinter = new List<GeoPoint2D>();
        //            List<GeoVector2D> tridir = new List<GeoVector2D>();
        //            List<double> tripar = new List<double>();
        //            GeoPoint2D p1;
        //            GeoVector2D v1, v12;
        //            double[] tknots = knots;
        //            if (knots.Length == 2)
        //            {   // es kommen Splines vor, die nur zwei Knoten haben und geschlossene Kreise sind
        //                // (degree z.B. 14). Dann wird einfach ein Knoten dazwischengehängt
        //                tknots = new double[3];
        //                tknots[0] = knots[0];
        //                tknots[1] = (knots[0] + knots[1]) / 2.0;
        //                tknots[2] = knots[1];
        //            }
        //            PointDirAt2(tknots[0], out p1, out v1, out v12);
        //            for (int i = 0; i < tknots.Length - 1; ++i)
        //            {   // iterieren über die echten Knoten, die doppelten interessieren nicht.
        //                // Wenn zwischen zwei Knoten ein Wendepunkt ist, wird der als Stützpunkt mitgenommen
        //                // Wir gehen hier davon aus dass der ganze Bereich des knotenvektors verwendet wird
        //                // startParam und endParam werden nicht berücksichtigt. (Überhaupt: ist startParam nicht immer
        //                // knots[0] und endParam knots[letzer]?)
        //                // was noch fehlt: Kurven, die einen Knick haben sollten am Knick ein Nulldreieck einfügen
        //                // dazu müsste allerdings die Nurbs Methode in der Lage sein die Ableitungen unmittelbar VOR einem Knoten
        //                // zu berechnen. Wenn ein Knoten als Parameter eingegeben wird, dann kommt immer die Ableitung nach dem
        //                // Knoten heraus
        //                double sp = tknots[i];
        //                double ep = tknots[i + 1];
        //                GeoPoint2D p2;
        //                GeoVector2D v2, v22;
        //                PointDirAt2(ep, out p2, out v2, out v22);
        //                double ip;
        //                if (FindInflectionPoint(sp, p1, v1, v12, ep, p2, v2, v22, out ip))
        //                {
        //                    PointDirAt(sp, out p1, out v1);
        //                    PointDirAt(ip, out p2, out v2);
        //                    // Nulldreiecke machen Probleme
        //                    // und Splines mit hoherm Grad, die aber Linien sind, produzieren viele "InflectionPoints"
        //                    if (ip - sp > this.parameterEpsilon)
        //                    {
        //                        MakeTriangle(sp, ip, p1, v1, p2, v2, tristart, triinter, tridir, tripar, 0);
        //                        p1 = p2;
        //                        v1 = v2;
        //                    }
        //                    if (ep - ip > this.parameterEpsilon)
        //                    {
        //                        PointDirAt(ep, out p2, out v2);
        //                        MakeTriangle(ip, ep, p1, v1, p2, v2, tristart, triinter, tridir, tripar, 0);
        //                    }
        //                }
        //                else
        //                {
        //                    MakeTriangle(sp, ep, p1, v1, p2, v2, tristart, triinter, tridir, tripar, 0);
        //                }
        //                // Daten für die nächste Runde übernehmen
        //                p1 = p2;
        //                v1 = v2;
        //                v12 = v22;
        //            }
        //            // den letzten Punkt noch zufügen
        //            GeoPoint2D pe;
        //            GeoVector2D ve;
        //            PointDirAt(knots[knots.Length - 1], out pe, out ve);
        //            tristart.Add(pe);
        //            tridir.Add(ve);
        //            tripar.Add(knots[knots.Length - 1]);

        //            interpol = tristart.ToArray();
        //            interdir = tridir.ToArray();
        //            interparam = tripar.ToArray();
        //            tringulation = triinter.ToArray();
        //#if DEBUG
        //            for (int i = 0; i < interpol.Length; i++)
        //            {
        //                if (interpol[i].IsNan)
        //                {

        //                }
        //            }
        //            if (interpol.Length > maxTriangleCount)
        //            {
        //                maxTriangleCount = interpol.Length;
        //                //System.Diagnostics.Trace.WriteLine("MaxTraingleCount: " + maxTriangleCount.ToString());
        //            }
        //#endif
        //        }

        private bool FindInflectionPoint(double su, GeoPoint2D pl, GeoVector2D dir1l, GeoVector2D dir2l, double eu, GeoPoint2D pr, GeoVector2D dir1r, GeoVector2D dir2r, out double par)
        {
            GeoPoint2D pm;
            GeoVector2D dir1m, dir2m;

            double left = dir1l.x * dir2l.y - dir1l.y * dir2l.x;
            double right = dir1r.x * dir2r.y - dir1r.y * dir2r.x;
            bool bleft = left < 0;
            bool bright = right < 0;

            // Vorzeichenwechsel (der z-Komponente) beim Kreuzprodukt von 1. und 2. Ableitung ist Wendepunkt
            if (bleft != bright)
            {
                double mu = su;
                double poscorrfactor = 2.0;
                int cnt = 0;
                do
                {
                    double pos;
                    pos = left / (left - right);
                    if (pos < 0.25) pos *= poscorrfactor;
                    if (pos > 0.75) pos = 1 - (1 - pos) * poscorrfactor;
                    double m = su + pos * (eu - su);
                    if (m == mu) break; // es geht nicht besser
                    mu = m;
                    PointDirAt2(mu, out pm, out dir1m, out dir2m);
                    double middle = dir1m.x * dir2m.y - dir1m.y * dir2m.x;
                    bool bmiddle = middle < 0.0;
                    if (bmiddle != bright)
                    {   // linke Seite ersetzen
                        if (pos < 0.25)
                        {   // der Teilfaktor pos ist klein (oft sehr klein) und trotzdem soll links abgeschnitten werden
                            // da wäre es besser einen größeren Teilfaktor zu nehmen und rechts abzuschneiden
                            poscorrfactor *= 2;
                        }
                        else
                        {
                            su = mu;
                            left = middle;
                            poscorrfactor = 2.0;
                        }
                    }
                    else
                    {
                        if (pos > 0.75)
                        {
                            poscorrfactor *= 2;
                        }
                        else
                        {
                            eu = mu;
                            right = middle;
                            poscorrfactor = 2.0;
                        }
                    }
                    ++cnt;
                } while ((Math.Abs(eu - su) > parameterEpsilon) && (cnt < 5));
                par = mu;
                return true;
            }
            par = 0.0;
            return false;
        }
        private void MakeTriangle(double startPar, double endPar, GeoPoint2D p1, GeoVector2D v1, GeoPoint2D p2, GeoVector2D v2, List<GeoPoint2D> tristart, List<GeoPoint2D> triinter, List<GeoVector2D> tridir, List<double> tripar, int deepth)
        {
            if (deepth > 3)
            {   // da ist was schief, das sollte nicht vorkommen und muss genauer untersucht werden
                if (tristart.Count == 0 || p1 != tristart[tristart.Count - 1])
                {
                    tristart.Add(p1);
                    tridir.Add(v1);
                    tripar.Add(startPar);
                    triinter.Add(new GeoPoint2D(p1, p2));
                }
                else
                {   // nur für Breakpoint
                }
                return;
            }
            GeoPoint2D ints;
            if (Geometry.IntersectLL(p1, v1, p2, v2, out ints))
            {
                double pos1, pos2;
                if (Math.Abs(v1.x) > Math.Abs(v1.y)) pos1 = (ints.x - p1.x) / v1.x;
                else pos1 = (ints.y - p1.y) / v1.y;
                if (Math.Abs(v2.x) > Math.Abs(v2.y)) pos2 = (ints.x - p2.x) / v2.x;
                else pos2 = (ints.y - p2.y) / v2.y;
                if (pos1 > 0.0 && pos2 < 0.0)
                {   // gutes Dreieck, nur ggf. zu spitz
                    double c = v1 * v2; // cos des Winkels
                    if (c <= 0)
                    {   // über 90°, also noch einen Zwischenpunkt einfügen, damit flachere Dreiecke entstehen
                        // man kann den Winkel auch noch enger setzen, damit flachere Dreiecke entstehen
                        double middlePar = (startPar + endPar) / 2.0;
                        GeoPoint2D pm;
                        GeoVector2D vm;
                        PointDirAt(middlePar, out pm, out vm);
                        MakeTriangle(startPar, middlePar, p1, v1, pm, vm, tristart, triinter, tridir, tripar, deepth + 1);
                        MakeTriangle(middlePar, endPar, pm, vm, p2, v2, tristart, triinter, tridir, tripar, deepth + 1);
                        return;
                    }
                    else
                    {   // gutes flaches Dreieck
                        if (tristart.Count == 0 || p1 != tristart[tristart.Count - 1])
                        {
                            tristart.Add(p1);
                            tridir.Add(v1);
                            tripar.Add(startPar);
                            triinter.Add(ints);
                        }
                        else
                        {   // nur für Breakpoint
                        }
                        return;
                    }
                }
                else
                {
                    // es hat nicht geklappt: guten Zwischenpunkt suchen
                    // das sollte seit der Zufügung von Wendepunkten nicht mehr vorkommen
                    // führt zu StackOverflow
                    //double middlePar;
                    //GeoPoint2D pm;
                    //GeoVector2D vm;
                    //FindGoodTrianglePoint(startPar, endPar, p1, v1, p2, v2, out middlePar, out pm, out vm);
                    //MakeTriangle(startPar, middlePar, p1, v1, pm, vm, tristart, triinter, tridir, tripar, deepth + 1);
                    //MakeTriangle(middlePar, endPar, pm, vm, p2, v2, tristart, triinter, tridir, tripar, deepth + 1);
                    //return;
                }

            }
            // es hat nicht geklappt: degeneriert?
            if (Precision.SameDirection(v1, v2, false) && Precision.SameDirection(p2 - p1, v1, false))
            {   // zur Linie degeneriertes Dreieck einfach zufügen
                if (tristart.Count == 0 || p1 != tristart[tristart.Count - 1])
                {
                    tristart.Add(p1);
                    tridir.Add(v1);
                    tripar.Add(startPar);
                    triinter.Add(new GeoPoint2D(p1, p2));
                }
                else
                {   // nur für Breakpoint
                }
                return;
            }
            else
            {   // kein Schnitt, kommt vor bei Halbkreisen, die mit nur zwei knoten, aber hohem degree gemacht sind
                double middlePar = (startPar + endPar) / 2.0;
                GeoPoint2D pm;
                GeoVector2D vm;
                PointDirAt(middlePar, out pm, out vm);
                MakeTriangle(startPar, middlePar, p1, v1, pm, vm, tristart, triinter, tridir, tripar, deepth + 1);
                MakeTriangle(middlePar, endPar, pm, vm, p2, v2, tristart, triinter, tridir, tripar, deepth + 1);
            }
        }
        private void FindGoodTrianglePoint(double startPar, double endPar, GeoPoint2D p1, GeoVector2D v1, GeoPoint2D p2, GeoVector2D v2, out double middlePar, out GeoPoint2D pm, out GeoVector2D vm)
        {
            middlePar = (startPar + endPar) / 2.0;
            PointDirAt(middlePar, out pm, out vm);
            // Wendepunkte werden so nicht gefunden!!!            
            GeoPoint2D ints;
            bool firstok = false;
            if (Geometry.IntersectLL(p1, v1, pm, vm, out ints))
            {
                double pos1, pos2;
                if (Math.Abs(v1.x) > Math.Abs(v1.y)) pos1 = (ints.x - p1.x) / v1.x;
                else pos1 = (ints.y - p1.y) / v1.y;
                if (Math.Abs(v2.x) > Math.Abs(v2.y)) pos2 = (ints.x - p2.x) / v2.x;
                else pos2 = (ints.y - p2.y) / v2.y;
                if (pos1 > 0.0 && pos2 < 0.0)
                {   // erstes Dreieck gut, zweites testen:
                    firstok = true;
                    if (Geometry.IntersectLL(pm, vm, p2, v2, out ints))
                    {
                        if (Math.Abs(v1.x) > Math.Abs(v1.y)) pos1 = (ints.x - p1.x) / v1.x;
                        else pos1 = (ints.y - p1.y) / v1.y;
                        if (Math.Abs(v2.x) > Math.Abs(v2.y)) pos2 = (ints.x - p2.x) / v2.x;
                        else pos2 = (ints.y - p2.y) / v2.y;
                        if (pos1 > 0.0 && pos2 < 0.0)
                        {   // zweites Dreieck gut, fertig
                            return; // die Werte sind ja gesetzt
                        }
                    }
                }
            }
            if (Geometry.Dist(p1, p2) < Precision.eps * 1000 || (endPar - startPar < parameterEpsilon))
            {   // auch fertig, da zu klein
                return;
            }
            // das schlechte Dreieck wird also genauer untersucht, das andere wird ignoriert
            // die out Parameter sind ja value types, werden also beim Aufruf kopiert.
            if (firstok)
                FindGoodTrianglePoint(middlePar, endPar, pm, vm, p2, v2, out middlePar, out pm, out vm);
            else
                FindGoodTrianglePoint(startPar, middlePar, p1, v1, pm, vm, out middlePar, out pm, out vm);
        }
        private void Init()
        {
            length = -1.0; // poles, knots or the parameter range may have changed
            polygonLength = -1.0;
            cornerKnots = null;
            cumulativeLength = null;
            try
            {
                RepairHighMultiplicities();
                MakeFlat(); // es gibt immer auch die flachen
                // The second derivatives are kept. Nurbs.CurveDeriv2 rebuilds the whole pyramid of
                // derivative control points whenever they are missing and drops it again on the way out,
                // so clearing them here made every single PointDirAt2 call pay for the full setup - and
                // GetInflectionPoints asks for it on a grid over all knot spans.
                if (nubs != null) nubs.InitDeriv2();
                else nurbs.InitDeriv2();
            }
            catch (System.ArithmeticException)
            {
                // MakeSimplePolyLine();
                // Notlösung 
                BSpline2D b2d = new BSpline2D(this.poles, 1, false); // Polyline durch die Pole
                this.Copy(b2d);
            }
        }

        private void RepairHighMultiplicities()
        {
            if (multiplicities[0] > degree + 1)
            {
                int toRemove = multiplicities[0] - degree - 1;
                GeoPoint2D[] newpoles = new GeoPoint2D[poles.Length - toRemove];
                multiplicities[0] = degree + 1;
                Array.Copy(poles, toRemove, newpoles, 0, newpoles.Length);
                poles = newpoles;
            }
            if (multiplicities[multiplicities.Length - 1] > degree + 1)
            {
                int toRemove = multiplicities[multiplicities.Length - 1] - degree - 1;
                GeoPoint2D[] newpoles = new GeoPoint2D[poles.Length - toRemove];
                multiplicities[multiplicities.Length - 1] = degree + 1;
                Array.Copy(poles, newpoles, newpoles.Length);
                poles = newpoles;
            }
        }

        /// <summary>
        /// Constructs a BSpline2D (NURBS) from its main data
        /// </summary>
        /// <param name="poles">the poles</param>
        /// <param name="weights">the weigts or null if not rational</param>
        /// <param name="knots">the knot vector</param>
        /// <param name="multiplicities">the multiplicities vector for the knot vector (same size)</param>
        /// <param name="degree">the degree</param>
        /// <param name="periodic">true for periodic (closed) false otherwise</param>
        /// <param name="startParam">startparameter</param>
        /// <param name="endParam">endparameter</param>
        public BSpline2D(GeoPoint2D[] poles, double[] weights, double[] knots, int[] multiplicities, int degree, bool periodic, double startParam, double endParam)
        {
            this.poles = (GeoPoint2D[])poles.Clone();
            if (weights == null)
            {
                this.weights = new double[poles.Length];
                for (int i = 0; i < this.weights.Length; ++i)
                {
                    this.weights[i] = 1.0;
                }
            }
            else
            {
                this.weights = (double[])weights.Clone();
            }
            this.knots = (double[])knots.Clone();
            for (int i = 1; i < knots.Length; ++i)
            {
                if (knots[i] < knots[i - 1]) throw new ApplicationException("wrong order of knots");
            }
            this.multiplicities = (int[])multiplicities.Clone();
            // es kommen manchmal Splines vor, die fast identische knoten haben. OpenCascade kann damit nicht
            // deshalb hier der test:
            double eps = (this.knots[this.knots.Length - 1] - this.knots[0]) * 1e-10;
            if (this.knots[1] - this.knots[0] < eps)
            {
                this.knots = new double[knots.Length - 1];
                Array.Copy(knots, 1, this.knots, 0, knots.Length - 1);
                this.knots[0] = knots[0];
                this.multiplicities = new int[multiplicities.Length - 1];
                Array.Copy(multiplicities, 1, this.multiplicities, 0, multiplicities.Length - 1);
                this.multiplicities[0] = multiplicities[0] + multiplicities[1];
            }
            if (this.knots[this.knots.Length - 1] - this.knots[this.knots.Length - 2] < eps && (this.poles[this.poles.Length - 1] | this.poles[this.poles.Length - 2]) < Precision.eps)
            {
                double[] newknots = new double[knots.Length - 1];
                Array.Copy(knots, 0, newknots, 0, knots.Length - 1);
                newknots[newknots.Length - 1] = knots[knots.Length - 1];
                int[] newmultiplicities = new int[multiplicities.Length - 1];
                Array.Copy(multiplicities, 0, newmultiplicities, 0, multiplicities.Length - 1);
                GeoPoint2D[] newPoles = new GeoPoint2D[this.poles.Length - 1];
                double[] newWeights = new double[this.weights.Length - 1];
                Array.Copy(this.poles, 0, newPoles, 0, this.poles.Length - 1);
                Array.Copy(this.weights, 0, newWeights, 0, this.weights.Length - 1);
                newPoles[newPoles.Length - 1] = this.poles[this.poles.Length - 1];
                newWeights[newWeights.Length - 1] = this.weights[this.weights.Length - 1];
                newmultiplicities[newmultiplicities.Length - 1] = multiplicities[multiplicities.Length - 1] + multiplicities[multiplicities.Length - 2] - 1;
                this.multiplicities = newmultiplicities;
                this.knots = newknots;
                this.poles = newPoles;
                this.weights = newWeights;
            }

            this.degree = degree;
            this.periodic = periodic;
            double sp, ep;
            if (startParam < endParam)
            {
                sp = startParam;
                ep = endParam;
            }
            else
            {
                sp = endParam;
                ep = startParam;
            }
            // den Knotenraum normieren, so dass er bei 0.0 anfängt
            // da ohnehin nur die differenzen zählen ist das ok und für opencascade besser
            for (int i = 0; i < this.knots.Length; ++i)
            {
                this.knots[i] -= sp;
            }
            // zunächst die natürlichen Grenzen nehemen
            this.startParam = this.knots[0];
            this.endParam = this.knots[this.knots.Length - 1];
            ep -= sp;
            sp = 0.0;
            if (periodic)
            {
                InitPeriodic();
                periodic = false;
            }
            try
            {
                Init();
            }
            catch (NurbsException)
            {
            }
            // sollte durch Start/Endparameter nur ein Teilbereich des Splines gelten, dann
            // wird er abgeschnitten, da das sonst an manchen Stellen zu problemen führen kann
            if (periodic)
            {
                if (ClampPeriodic(sp, ep))
                {
                    Init();
                }
            }
            else if (sp - this.startParam > parameterEpsilon || this.endParam - ep > parameterEpsilon)
            {
                if (Clamp(sp, ep))
                {
                    Init();
                }
            }
            else
            {
                this.startParam = sp;
                this.endParam = ep;
                length = -1.0; // a different parameter range is a different length
                cumulativeLength = null;
                cornerKnots = null;
            }
        }

        private void InitPeriodic()
        {
            // kopiere einmal Poles, knots und weights vornedran und einmal hintendran
            // erweitere startParam und endParam, anschließend wird ja getrimmt
            GeoPoint2D[] ppoles = new GeoPoint2D[poles.Length * 3];
            poles.CopyTo(ppoles, 0);
            poles.CopyTo(ppoles, poles.Length);
            poles.CopyTo(ppoles, poles.Length * 2);
            double[] pweights = new double[weights.Length * 3];
            weights.CopyTo(pweights, 0);
            weights.CopyTo(pweights, weights.Length);
            weights.CopyTo(pweights, weights.Length * 2);
            List<double> pknots = new List<double>(knots.Length * 3);
            pknots.AddRange(knots); // damit es anfänglich gefüllt ist
            pknots.AddRange(knots);
            pknots.AddRange(knots);
            double period = knots[knots.Length - 1] - knots[0];
            for (int i = 0; i < knots.Length; i++)
            {
                pknots[i] -= period;
                pknots[i + knots.Length * 2] += period;
            }
            List<int> pmultiplicities = new List<int>(multiplicities.Length * 3);
            pmultiplicities.AddRange(multiplicities);
            pmultiplicities.AddRange(multiplicities);
            pmultiplicities.AddRange(multiplicities);
            pmultiplicities[0] -= (degree - 1);// das kann naoch auf multiplicities.Length-1 verteilt werden
            pmultiplicities[multiplicities.Length] -= (degree - 1);
            pmultiplicities[multiplicities.Length * 2] -= (degree - 1);
            if (pknots[knots.Length * 2 - 1] == pknots[knots.Length * 2])
            {
                pknots.RemoveAt(knots.Length * 2);
                pmultiplicities[knots.Length * 2 - 1] += pmultiplicities[knots.Length * 2];
                pmultiplicities.RemoveAt(knots.Length * 2);
            }
            if (pknots[knots.Length - 1] == pknots[knots.Length])
            {
                pknots.RemoveAt(knots.Length);
                pmultiplicities[knots.Length - 1] += pmultiplicities[knots.Length];
                pmultiplicities.RemoveAt(knots.Length);
            }
            int numflat = 0;
            for (int i = 0; i < pmultiplicities.Count; i++)
            {
                numflat += pmultiplicities[i];
            }
            numflat -= ppoles.Length;
            numflat -= degree + 1;
            while (numflat > 0)
            {
                --numflat;
                if (pmultiplicities[pmultiplicities.Count - 1] > pmultiplicities[0]) --pmultiplicities[pmultiplicities.Count - 1];
                else --pmultiplicities[0];
            }
            while (numflat < 0)
            {
                ++numflat;
                if (pmultiplicities[pmultiplicities.Count - 1] < pmultiplicities[0]) ++pmultiplicities[pmultiplicities.Count - 1];
                else ++pmultiplicities[0];
            }
            this.knots = pknots.ToArray();
            this.weights = pweights;
            this.poles = ppoles;
            this.multiplicities = pmultiplicities.ToArray();
            this.startParam = this.knots[0];
            this.endParam = this.knots[this.knots.Length - 1];
        }
        /// <summary>
        /// Creates a full circle as a rational quadratic spline with nine poles (four spans of 90 degrees), running
        /// counterclockwise from the point in the direction of the positive x-axis. For cases where a circle has to be a
        /// <see cref="BSpline2D"/>; <see cref="Circle2D"/> is the exact and faster representation.
        /// </summary>
        /// <param name="center">center of the circle</param>
        /// <param name="radius">radius of the circle</param>
        /// <returns>the spline</returns>
        public static BSpline2D MakeCircle(GeoPoint2D center, double radius)
        {
            // mit dem exakten Kreis gibts Knicke, weil der nur quadratisch ist
            GeoPoint2D[] poles = new GeoPoint2D[9];
            poles[0] = center + new GeoVector2D(radius, 0.0);
            poles[1] = center + new GeoVector2D(radius, radius);
            poles[2] = center + new GeoVector2D(0.0, radius);
            poles[3] = center + new GeoVector2D(-radius, radius);
            poles[4] = center + new GeoVector2D(-radius, 0.0);
            poles[5] = center + new GeoVector2D(-radius, -radius);
            poles[6] = center + new GeoVector2D(0.0, -radius);
            poles[7] = center + new GeoVector2D(radius, -radius);
            poles[8] = center + new GeoVector2D(radius, 0.0);
            double[] weights = new double[9];
            double s2 = Math.Sqrt(2.0) / 2.0;
            weights[0] = 1.0;
            weights[1] = s2;
            weights[2] = 1.0;
            weights[3] = s2;
            weights[4] = 1.0;
            weights[5] = s2;
            weights[6] = 1.0;
            weights[7] = s2;
            weights[8] = 1.0;
            double[] knots = new double[] { 0.0, 0.25, 0.5, 0.75, 1.0 };
            knots = new double[] { 0.0, 1.0, 2.0, 3.0, 4.0 };
            int[] mults = new int[] { 3, 2, 2, 2, 3 };
            return new BSpline2D(poles, weights, knots, mults, 2, false, 0.0, 4.0);
        }
        /// <summary>
        /// Creates a spiral around <paramref name="center"/> as a cubic spline interpolating eight points per turn: the radius grows
        /// linearly with the angle by <paramref name="offset"/> per full turn, starting with radius 0 at the center. Used for the
        /// spiral hatch style.
        /// </summary>
        /// <param name="center">center of the spiral</param>
        /// <param name="offset">growth of the radius per turn, the distance between consecutive windings</param>
        /// <param name="turns">number of full turns</param>
        /// <returns>the spline</returns>
        public static BSpline2D MakeSpiral(GeoPoint2D center, double offset, int turns)
        {
            // mit dem exakten Kreis gibts Knicke, weil der nur quadratisch ist
            //GeoPoint2D[] poles = new GeoPoint2D[9];
            //poles[0] = center + new GeoVector2D(0.0 * offset / 8, 0.0);
            //poles[1] = center + new GeoVector2D(1 * offset / 8, 1 * offset / 8);
            //poles[2] = center + new GeoVector2D(0.0, 2 * offset / 8);
            //poles[3] = center + new GeoVector2D(-3 * offset / 8, 3 * offset / 8);
            //poles[4] = center + new GeoVector2D(-4 * offset / 8, 0.0);
            //poles[5] = center + new GeoVector2D(-5 * offset / 8, -5 * offset / 8);
            //poles[6] = center + new GeoVector2D(0.0, -6 * offset / 8);
            //poles[7] = center + new GeoVector2D(7 * offset / 8, -7 * offset / 8);
            //poles[8] = center + new GeoVector2D(8 * offset / 8, 0.0);
            //double[] weights = new double[9];
            //double s2 = Math.Sqrt(2.0) / 2.0;
            //weights[0] = 1.0;
            //weights[1] = s2;
            //weights[2] = 1.0;
            //weights[3] = s2;
            //weights[4] = 1.0;
            //weights[5] = s2;
            //weights[6] = 1.0;
            //weights[7] = s2;
            //weights[8] = 1.0;
            //double[] knots = new double[] { 0.0, 0.25, 0.5, 0.75, 1.0 };
            //int[] mults = new int[] { 3, 2, 2, 2, 3 };
            //return new BSpline2D(poles, weights, knots, mults, 2, false, 0.0, 1.0);
            GeoPoint2D[] throughpoints = new GeoPoint2D[8 * turns];
            double step = Math.PI / 4.0;
            offset = offset / 8.0;
            for (int i = 0; i < throughpoints.Length; ++i)
            {
                throughpoints[i] = new GeoPoint2D(center.x + i * offset * Math.Cos(i * step), center.y + i * offset * Math.Sin(i * step));
            }
            return new BSpline2D(throughpoints, 3, false);
        }
        internal static BSpline2D MakeSpiral(GeoPoint2D center, double offset, int turns, int firstturn)
        {
            GeoPoint2D[] throughpoints = new GeoPoint2D[8 * (turns - firstturn)];
            double step = Math.PI / 4.0;
            offset = offset / 8.0;
            for (int i = 0; i < throughpoints.Length; ++i)
            {
                throughpoints[i] = new GeoPoint2D(center.x + (i + firstturn * 8) * offset * Math.Cos(i * step), center.y + (i + firstturn * 8) * offset * Math.Sin(i * step));
            }
            return new BSpline2D(throughpoints, 3, false);
        }
        /// <summary>
        /// Creates a (segment of a) hyperbola defined by its endpoints (startPoint, endPoint), the intersection-point of the tangents at the endpoints and a point
        /// located on the hyperbola where the hyperbola intersects with the line [midpoint(startPoint, endPoint), tangentIntersectionPoint]
        /// </summary>
        /// <param name="startPoint"></param>
        /// <param name="endPoint"></param>
        /// <param name="midPoint"></param>
        /// <param name="tangentIntersectionPoint"></param>
        /// <returns></returns>
        public static BSpline2D MakeHyperbola(GeoPoint2D startPoint, GeoPoint2D endPoint, GeoPoint2D midPoint, GeoPoint2D tangentIntersectionPoint)
        {   // see: The NURBS Book, p294
            GeoPoint2D[] poles = new GeoPoint2D[] { startPoint, tangentIntersectionPoint, endPoint };
            GeoPoint2D M = new GeoPoint2D(startPoint, endPoint);
            double d = (midPoint | M) / (tangentIntersectionPoint | M);
            if (d < 1)
            {
                double[] weights = new double[] { 1, d / (1 - d), 1 };
                return new BSpline2D(poles, weights, new double[] { 0, 1 }, new int[] { 3, 3 }, 2, false, 0, 1);
            }
            else return null; // this are no hyperbola points
        }
        /// <summary>
        /// Wraps an already computed non rational <see cref="Nurbs{T, C}"/> into a BSpline2D, taking over
        /// its poles, knots and degree. The parameter range of this curve becomes the knot range of the
        /// Nurbs, so <see cref="PointAt"/> at the normalized position 0...1 runs over exactly that range.
        /// </summary>
        internal BSpline2D(Nurbs<GeoPoint2D, GeoPoint2DPole> nubs)
        {
            this.nubs = nubs;
            // the Nurbs keeps its knots with repetitions, this class keeps them with multiplicities
            List<double> newknots = new List<double>();
            List<int> newmults = new List<int>();
            newknots.Add(nubs.UKnots[0]);
            newmults.Add(1);
            for (int i = 1; i < nubs.UKnots.Length; ++i)
            {
                if (nubs.UKnots[i] == newknots[newknots.Count - 1]) ++newmults[newmults.Count - 1];
                else
                {
                    newknots.Add(nubs.UKnots[i]);
                    newmults.Add(1);
                }
            }
            double[] newweights = new double[nubs.Poles.Length];
            for (int i = 0; i < newweights.Length; ++i) newweights[i] = 1.0;
            this.poles = (GeoPoint2D[])nubs.Poles.Clone();
            this.knots = newknots.ToArray();
            this.multiplicities = newmults.ToArray();
            this.weights = newweights;
            this.startParam = knots[0];
            this.endParam = knots[knots.Length - 1];
            this.periodic = false;
            this.degree = nubs.UDegree;
            Init();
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
        /// The parameter of the resulting BSpline2D is the parameter of the provided function:
        /// <c>PointAt((par - minPar) / (maxPar - minPar))</c> is close to <c>curve(par)</c>. <paramref name="precision"/>
        /// bounds the geometric distance between the curve and the spline, the distance between the points with
        /// the same parameter may be larger where it is mostly tangential.
        /// </para>
        /// </summary>
        /// <param name="curve">the curve to approximate, as a parameter to point function</param>
        /// <param name="precision">the maximum deviation, 0.0: a small fraction of the extent of the curve</param>
        /// <param name="minPar">the parameter where the curve starts</param>
        /// <param name="maxPar">the parameter where the curve ends, must be greater than minPar</param>
        /// <param name="maxCount">the maximum number of points to use</param>
        /// <returns>the approximating BSpline, null if the parameter range is invalid or the interpolation fails</returns>
        public static BSpline2D Approximate(Func<double, GeoPoint2D> curve, double precision, double minPar = 0.0, double maxPar = 1.0, int maxCount = 1000)
        {
            // This is the same algorithm as in BSpline.Approximate, see there for a more detailed explanation.
            if (curve == null || !(maxPar > minPar)) return null; // an empty range would not terminate below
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
            Dictionary<double, GeoPoint2D> samples = new Dictionary<double, GeoPoint2D>();
            GeoPoint2D Sample(double s)
            {
                if (!samples.TryGetValue(s, out GeoPoint2D p)) samples[s] = p = curve(Par(s));
                return p;
            }

            List<double> nodes = new List<double>();
            for (int i = 0; i <= initialIntervals; i++) nodes.Add((double)i / initialIntervals);
            if (precision <= 0.0)
            {
                BoundingRect ext = BoundingRect.EmptyBoundingRect;
                foreach (double s in nodes) ext.MinMax(Sample(s));
                // the check positions as well (they are needed anyway): the nodes of a periodic curve may be on a line
                for (int i = 0; i < nodes.Count - 1; i++)
                {
                    foreach (double q in checkPositions) ext.MinMax(Sample(nodes[i] + (nodes[i + 1] - nodes[i]) * q));
                }
                precision = ext.Size * 1e-6;
                if (precision <= 0.0) precision = Precision.eps; // all points coincide
            }

            Nurbs<GeoPoint2D, GeoPoint2DPole> nurbs = null;
            // The geometric distance of the curve point p at parameter t from the spline: the foot point is searched
            // near t, d is the distance to the spline point at t.
            double FootPointDistance(double t, GeoPoint2D p, double d)
            {
                double u = t;
                for (int i = 0; i < 8; i++)
                {
                    nurbs.CurveDeriv1(u, out GeoPoint2D pu, out GeoPoint2D du);
                    d = Math.Min(d, pu | p);
                    GeoVector2D dir = new GeoVector2D(du.x, du.y);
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
                GeoVector2D last = GeoVector2D.NullVector;
                for (int j = 0; j <= checkPositions.Length + 1; j++)
                {
                    double s = j == 0 ? sa : (j > checkPositions.Length ? sb : sa + (sb - sa) * checkPositions[j - 1]);
                    nurbs.CurveDeriv1(Par(s), out GeoPoint2D _, out GeoPoint2D du);
                    GeoVector2D dir = new GeoVector2D(du.x, du.y);
                    if (dir.IsNullVector()) return Math.PI; // no tangent, assume the worst
                    dir.Norm();
                    if (j > 0) turning += Math.Acos(Math.Max(-1.0, Math.Min(1.0, last * dir)));
                    last = dir;
                }
                return turning;
            }

            while (true)
            {
                GeoPoint2D[] points = new GeoPoint2D[nodes.Count];
                double[] parameters = new double[nodes.Count];
                for (int i = 0; i < nodes.Count; i++)
                {
                    points[i] = Sample(nodes[i]);
                    parameters[i] = Par(nodes[i]);
                }
                try
                {
                    nurbs = new Nurbs<GeoPoint2D, GeoPoint2DPole>(points, parameters, 3);
                }
                catch (NurbsException)
                {
                    break; // keep the last usable result, if any
                }
                // all intervals are checked in every round, because interpolation is not local
                List<(int index, double error)> failed = new List<(int index, double error)>();
                for (int i = 0; i < nodes.Count - 1; i++)
                {
                    double sa = nodes[i], sb = nodes[i + 1];
                    if (sb - sa <= minInterval) continue;
                    // the parametric deviation is an upper bound of the geometric deviation, a smooth bump between two nodes
                    double parametric = 0.0, maxSin = 0.0;
                    foreach (double q in checkPositions)
                    {
                        double s = sa + (sb - sa) * q;
                        GeoPoint2D p = Sample(s);
                        double d = nurbs.CurvePoint(Par(s)) | p;
                        parametric = Math.Max(parametric, d);
                        if (d > precision) maxSin = Math.Max(maxSin, FootPointDistance(Par(s), p, d) / d);
                    }
                    double error = parametric;
                    // the geometric deviation is |deviation|*sin(angle between deviation and tangent), and this sine
                    // cannot grow by more than the turning of the tangent within the interval
                    if (parametric > precision) error = parametric * Math.Min(1.0, maxSin + TangentTurning(sa, sb));
                    if (error > precision) failed.Add((i, error));
                }
                int budget = maxCount - nodes.Count;
                if (failed.Count == 0 || budget <= 0) break;

                // split each failing interval into as many parts as the h^4 error order predicts, the intervals with
                // the largest error first, in case the budget doesn't suffice for all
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
            return nurbs == null ? null : new BSpline2D(nurbs);
        }

        private bool ClampPeriodic(double startPar, double endPar)
        {
            if (nubs != null)
            {
                Nurbs<GeoPoint2D, GeoPoint2DPole> newnubs = nubs.Trim(startPar, endPar);
                List<double> newknots = new List<double>();
                List<int> newmults = new List<int>();
                newknots.Add(newnubs.UKnots[0]);
                newmults.Add(1);
                for (int i = 1; i < newnubs.UKnots.Length; ++i)
                {
                    if (newnubs.UKnots[i] == newknots[newknots.Count - 1])
                    {
                        ++(newmults[newmults.Count - 1]);
                    }
                    else
                    {
                        newknots.Add(newnubs.UKnots[i]);
                        newmults.Add(1);
                    }
                }
                double[] newweights = new double[newnubs.Poles.Length];
                for (int i = 0; i < newweights.Length; ++i)
                {
                    newweights[i] = 1.0;
                }
                this.poles = (GeoPoint2D[])newnubs.Poles.Clone();
                this.knots = newknots.ToArray();
                this.multiplicities = newmults.ToArray();
                this.weights = newweights;
                this.startParam = startPar;
                this.endParam = endPar;
                this.periodic = false;
                InvalidateCache();
                return true;
            }
            else
            {
                Nurbs<GeoPoint2DH, GeoPoint2DHPole> newnurbs = nurbs.Trim(startPar, endPar);
                List<double> newknots = new List<double>();
                List<int> newmults = new List<int>();
                newknots.Add(newnurbs.UKnots[0]);
                newmults.Add(1);
                for (int i = 1; i < newnurbs.UKnots.Length; ++i)
                {
                    if (newnurbs.UKnots[i] == newknots[newknots.Count - 1])
                    {
                        ++(newmults[newmults.Count - 1]);
                    }
                    else
                    {
                        newknots.Add(newnurbs.UKnots[i]);
                        newmults.Add(1);
                    }
                }
                double[] newweights = new double[newnurbs.Poles.Length];
                GeoPoint2D[] newpoles = new GeoPoint2D[newnurbs.Poles.Length];
                for (int i = 0; i < newweights.Length; ++i)
                {
                    newweights[i] = newnurbs.Poles[i].w;
                    newpoles[i] = (GeoPoint2D)newnurbs.Poles[i];
                }
                this.poles = newpoles;
                this.knots = newknots.ToArray();
                this.multiplicities = newmults.ToArray();
                this.weights = newweights;
                this.startParam = startPar;
                this.endParam = endPar;
                this.periodic = false;
                InvalidateCache();
                return true;
            }
        }
        /// <summary>
        /// Makes a sequence of points in a periodic parameter space continuous: whenever a point differs from its predecessor by
        /// more than half a period in x (or y), it is shifted by the period so that the jump disappears; the following points are
        /// compared with the shifted point, so a whole tail of the sequence moves across the seam. The array is modified in place.
        /// </summary>
        /// <param name="points">the points in their order along the curve</param>
        /// <param name="xPeriod">the period in x, or 0.0 (or less) if x is not periodic</param>
        /// <param name="yPeriod">the period in y, or 0.0 (or less) if y is not periodic</param>
        public static void AdjustPeriodic(GeoPoint2D[] points, double xPeriod, double yPeriod)
        {
            if (xPeriod > 0.0)
            {
                for (int i = 1; i < points.Length; ++i)
                {
                    if (i > 0 && Math.Abs(points[i].x - points[i - 1].x) > xPeriod / 2.0)
                    {
                        if (points[i].x - points[i - 1].x > 0)
                        {
                            points[i].x -= xPeriod;
                        }
                        else
                        {
                            points[i].x += xPeriod;
                        }
                    }
                }
            }
            if (yPeriod > 0.0)
            {
                for (int i = 1; i < points.Length; ++i)
                {
                    if (i > 0 && Math.Abs(points[i].y - points[i - 1].y) > yPeriod / 2.0)
                    {
                        if (points[i].y - points[i - 1].y > 0)
                        {
                            points[i].y -= yPeriod;
                        }
                        else
                        {
                            points[i].y += yPeriod;
                        }
                    }
                }
            }
        }
        /// <summary>
        /// Constructs a BSpline2D (NURBS) by a set of points, that will be interpolated.
        /// </summary>
        /// <param name="throughpoints">the points to be interpolated</param>
        /// <param name="degree">the degree of the BSpline2D</param>
        /// <param name="periodic">true for periodic (closed) false otherwise</param>
        /// <param name="throughpointsparam">receives the positions at which the curve passes through the
        /// provided points, normalized to 0...1 so that they can be handed to <see cref="PointAt"/>
        /// directly; the array must have the same length as <paramref name="throughpoints"/></param>
        public BSpline2D(GeoPoint2D[] throughpoints, int degree, bool periodic, double[] throughpointsparam)
            : this(throughpoints, degree, periodic)
        {
            if (throughpointsparam != null && interpolationParameters != null)
            {
                // The Nurbs computes them in knot space, PointAt expects 0...1
                double range = endParam - startParam;
                int n = Math.Min(throughpointsparam.Length, interpolationParameters.Length);
                for (int i = 0; i < n; i++)
                {
                    throughpointsparam[i] = range > 0.0 ? (interpolationParameters[i] - startParam) / range : 0.0;
                }
            }
        }
        /// <summary>
        /// Constructs a non-rational spline of the given degree that interpolates the points in their order. The degree is reduced
        /// to the number of points minus one when necessary (two points give a line). A periodic spline is closed and smooth across
        /// the first point; the first point need not be repeated at the end. The knot values at which the points are interpolated
        /// are kept for <see cref="GeneralCurve2D.PositionOf(GeoPoint2D)"/> and similar methods.
        /// </summary>
        /// <param name="throughpoints">the points to interpolate, at least two</param>
        /// <param name="degree">the degree of the spline, typically 3</param>
        /// <param name="periodic">true for a closed, periodic spline</param>
        public BSpline2D(GeoPoint2D[] throughpoints, int degree, bool periodic)
        {
            degree = Math.Min(degree, throughpoints.Length - 1); // bei 2 Punkten nur 1. Grad, also Linie, u.s.w
            double[] throughpointsparam;
            nubs = new Nurbs<GeoPoint2D, GeoPoint2DPole>(degree, throughpoints, periodic, out throughpointsparam);
            interpolationParameters = throughpointsparam;
            poles = nubs.Poles;
            double[] flatknots = nubs.UKnots;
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
            this.degree = degree;
            this.periodic = periodic;
            this.startParam = flatknots[degree];
            this.endParam = flatknots[flatknots.Length - degree - 1];

            // statt Init(); 
            nubs.InitDeriv1();

            nubs.InitDeriv2(); // kept, see Init()

            parameterEpsilon = Math.Max(Math.Abs(startParam), Math.Abs(endParam)) * 1e-14;
            BoundingRect ext = BoundingRect.EmptyBoundingRect;
            for (int i = 0; i < poles.Length; ++i)
            {
                ext.MinMax(poles[i]);
            }
            distanceEpsilon = (ext.Width + ext.Height) * 1e-14;
        }
        /// <summary>
        /// Constructs a non-rational spline of the given degree that interpolates the points and has the given tangent directions
        /// at them. Both arrays must have the same length. The degree is reduced to the number of points minus one when necessary.
        /// </summary>
        /// <param name="throughpoints">the points to interpolate</param>
        /// <param name="throughdirections">the direction of the curve at each point</param>
        /// <param name="degree">the degree of the spline</param>
        /// <param name="periodic">true for a closed, periodic spline</param>
        public BSpline2D(GeoPoint2D[] throughpoints, GeoVector2D[] throughdirections, int degree, bool periodic)
        {
            GeoPoint2D[] dirs = new GeoPoint2D[throughdirections.Length];
            for (int i = 0; i < throughdirections.Length; ++i)
            {
                dirs[i] = new GeoPoint2D(throughdirections[i].x, throughdirections[i].y);
            }
            degree = Math.Min(degree, throughpoints.Length - 1); // bei 2 Punkten nur 1. Grad, also Linie, u.s.w
            nubs = new Nurbs<GeoPoint2D, GeoPoint2DPole>(degree, throughpoints, dirs, periodic);
            poles = nubs.Poles;
            double[] flatknots = nubs.UKnots;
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
            this.degree = degree;
            this.periodic = periodic;
            this.startParam = knots[0];
            this.endParam = knots[knots.Length - 1];

            // statt Init();
            nubs.InitDeriv1();

            nubs.InitDeriv2(); // kept, see Init()

            parameterEpsilon = Math.Max(Math.Abs(startParam), Math.Abs(endParam)) * 1e-14;
            BoundingRect ext = BoundingRect.EmptyBoundingRect;
            for (int i = 0; i < poles.Length; ++i)
            {
                ext.MinMax(poles[i]);
            }
            distanceEpsilon = (ext.Width + ext.Height) * 1e-14;

        }
#if DEBUG
#endif
        //internal override int GetMinParts()
        //{
        //    return knots.Length;
        //}
        /// <summary>
        /// Gets a copy of the knots defining the BSpline (NURBS)
        /// </summary>
        public double[] Knots
        {
            get
            {
                return (double[])knots.Clone();
            }
        }
        /// <summary>
        /// Gets a copy of the weights defining the BSpline (NURBS)
        /// </summary>
        public double[] Weights
        {
            get
            {
                return (double[])weights.Clone();
            }
        }
        /// <summary>
        /// Gets a copy of the multiplicities defining the BSpline (NURBS)
        /// </summary>
        public int[] Multiplicities
        {
            get
            {
                return (int[])multiplicities.Clone();
            }
        }
        /// <summary>
        /// True for a non rational spline of degree 3: between two knots it is a cubic polynomial, see
        /// <see cref="GeneralCurve2D.SegmentHullExcess"/>.
        /// </summary>
        internal bool IsPolynomialCubic => degree == 3 && nubs != null;
        internal override BSpline2D CubicSplineOfThisCurve => IsPolynomialCubic ? this : null;
        /// <summary>
        /// Gets the degree of the BSpline (NURBS)
        /// </summary>
        public int Degree
        {
            get
            {
                return degree;
            }
        }
        /// <summary>
        /// Gets a copy of the poles defining the BSpline (NURBS)
        /// </summary>
        public GeoPoint2D[] Poles
        {
            get
            {
                return (GeoPoint2D[])poles.Clone();
            }
        }
        /// <summary>
        /// The parameter in the knot space at which the curve starts. The normalized parameter of <see cref="ICurve2D"/> maps
        /// linearly from 0.0 at <see cref="StartParam"/> to 1.0 at <see cref="EndParam"/>; <see cref="TrimParam"/> works in the knot space.
        /// </summary>
        public double StartParam
        {
            get
            {
                return startParam;
            }
        }
        /// <summary>
        /// The parameter in the knot space at which the curve ends (see <see cref="StartParam"/>).
        /// </summary>
        public double EndParam
        {
            get
            {
                return endParam;
            }
        }
        internal void SetZValues(BSpline original, Plane projectionPlane)
        {
            this.original = original;
            this.projectionPlane = projectionPlane;
            zMin = double.MaxValue;
            zMax = double.MinValue;
            // double du = 1.0/(poles.Length-1);
            // Poles bilden eine konvexe Hülle, damit so auf der sicheren Seite:
            for (int i = 0; i < original.PoleCount; i++)
            {
                GeoPoint p = projectionPlane.ToLocal(original.GetPole(i));
                if (zMin > p.z) zMin = p.z;
                if (zMax < p.z) zMax = p.z;
            }
        }
        private double[] GetTriangulationKnots()
        {
            double[] tknots = knots;
            if (knots.Length == 2)
            {   // there are splines with only two knots and degree 14 which represent a full circle. We invent an additional knot
                tknots = new double[3];
                tknots[0] = knots[0];
                tknots[1] = (knots[0] + knots[1]) / 2.0;
                tknots[2] = knots[1];
            }
            // The triangulation based HitTest relies on each span's control triangle enclosing the
            // curve, which only holds while a span turns less than ~180°. Free-form splines with few
            // knots have spans that turn too much, so the coarse triangle test rejects them and only
            // the knot points (notably the curve start/end) register as hits. Subdivide such spans by
            // turning angle so the resulting triangles stay tight enough to bound the curve.
            // GeneralCurve2D.MakeTriangulation meanwhile guarantees that enclosure for every curve
            // type, so this is no longer what carries it there. It stays because the other overload of
            // GetTriangulationPoints does NOT go through MakeTriangulation: SurfaceOfRevolution and
            // HelicalSurface take their u steps straight from these knots, and GeneralCurve takes its
            // parameter steps from them.
            const double maxSpanAngle = Math.PI / 4.0; // 45° per sub-span
            List<double> res = new List<double>(tknots.Length);
            GeoVector2D d0 = DirectionAtParam(tknots[0]);
            for (int i = 0; i < tknots.Length - 1; i++)
            {
                res.Add(tknots[i]);
                GeoVector2D d1 = DirectionAtParam(tknots[i + 1]);
                if (!d0.IsNullVector() && !d1.IsNullVector())
                {
                    double dot = d0.x * d1.x + d0.y * d1.y;
                    double cross = d0.x * d1.y - d0.y * d1.x;
                    double angle = Math.Atan2(Math.Abs(cross), dot); // [0, pi], directions are normalized
                    int sub = (int)Math.Ceiling(angle / maxSpanAngle);
                    for (int j = 1; j < sub; j++)
                    {
                        res.Add(tknots[i] + (tknots[i + 1] - tknots[i]) * j / sub);
                    }
                }
                d0 = d1;
            }
            res.Add(tknots[tknots.Length - 1]);
            return res.ToArray();
        }
        /// <summary>
        /// The length below which a first derivative counts as vanished. Coinciding poles make the derivative
        /// exactly zero where the curve passes through them: a doubled pole of a degree 2 spline, a tripled pole
        /// of a degree 3 spline. That is a common way to model a corner, and the projection of a 3d spline creates
        /// such poles as well, wherever two of its poles only differ in the direction of the projection.
        /// </summary>
        private double NegligibleDerivative()
        {
            if (polygonLength < 0.0)
            {
                double sum = 0.0;
                for (int i = 1; i < poles.Length; i++) sum += poles[i] | poles[i - 1];
                polygonLength = sum;
            }
            return 1e-9 * polygonLength / (endParam - startParam);
        }
        /// <summary>
        /// The parameter offset from a point with a vanishing derivative at which the derivative is evaluated
        /// instead. There the derivative is tiny but has the direction of the tangent on that side, which is the
        /// limit the tangent approaches at the point itself.
        /// </summary>
        private double SingularOffset => (endParam - startParam) * 1e-8;
        /// <summary>
        /// The inner knots where the curve has a corner: where the first derivative vanishes, at least on one side (see
        /// <see cref="NegligibleDerivative"/>), or where the multiplicity of the knot leaves the curve only continuous, not
        /// its tangent, and the tangents of the two sides differ. On one side only is possible there as well, e.g. between
        /// two Bézier segments of which only one starts with coinciding poles. The derivative at the knot itself is the
        /// one of a single side there. The same as <see cref="BSpline.CornerParameters"/> for a 3d spline.
        /// </summary>
        private List<double> CornerKnots()
        {
            if (cornerKnots != null) return cornerKnots;
            List<double> res = new List<double>();
            double negligible = NegligibleDerivative();
            // close to a side where the derivative vanishes, the derivative is about SingularOffset (1e-8) times
            // smaller than elsewhere, so this threshold is far from both
            double vanishingSide = 1e5 * negligible;
            for (int i = 0; i < knots.Length; i++)
            {
                if (knots[i] <= startParam || knots[i] >= endParam) continue;
                PointDerAt(knots[i], out _, out GeoVector2D dir);
                if (dir.Length <= negligible) res.Add(knots[i]);
                else if (multiplicities[i] >= degree)
                {   // here the tangent may jump, also without a vanishing derivative, as in BSpline.CornerParameters (#416)
                    PointDerAt(knots[i] - SingularOffset, out _, out GeoVector2D dirBefore);
                    PointDerAt(knots[i] + SingularOffset, out _, out GeoVector2D dirAfter);
                    bool vanishes = dirBefore.Length <= vanishingSide || dirAfter.Length <= vanishingSide;
                    if (vanishes || !Precision.SameDirection(dirBefore, dirAfter, false) || dirBefore * dirAfter <= 0.0) res.Add(knots[i]);
                }
            }
            cornerKnots = res;
            return res;
        }
        /// <inheritdoc/>
        protected override void GetTriangulationBasis(out GeoPoint2D[] points, out GeoVector2D[] directions, out double[] parameters)
        {
            double[] tknots = GetTriangulationKnots();
            double negligible = NegligibleDerivative();
            List<double> corners = CornerKnots();
            List<GeoPoint2D> lpoints = new List<GeoPoint2D>(tknots.Length);
            List<GeoVector2D> ldirections = new List<GeoVector2D>(tknots.Length);
            List<double> lparameters = new List<double>(tknots.Length);
            void add(double u, GeoPoint2D point, GeoVector2D dir)
            {
                lpoints.Add(point);
                ldirections.Add(dir);
                lparameters.Add((u - startParam) / (endParam - startParam));
            }
            for (int i = 0; i < tknots.Length; i++)
            {
                PointDerAt(tknots[i], out GeoPoint2D point, out GeoVector2D dir);
                bool isEnd = i == 0 || i == tknots.Length - 1;
                if (isEnd ? dir.Length > negligible : !corners.Contains(tknots[i]))
                {
                    add(tknots[i], point, dir);
                    continue;
                }
                // A corner: the derivative vanishes here, at least on one side, or the tangent jumps. The triangles of
                // the triangulation need the tangent though. It is the limit of the direction from either side, and at a
                // corner the two sides differ. A base point has only one direction, so an inner point like this is replaced by two base
                // points very close to it, each with the tangent of its own side. The end points keep their position
                // and get the tangent from the inside of the curve.
                double before = tknots[i] - SingularOffset;
                double after = tknots[i] + SingularOffset;
                PointDerAt(before, out GeoPoint2D pointBefore, out GeoVector2D dirBefore);
                PointDerAt(after, out GeoPoint2D pointAfter, out GeoVector2D dirAfter);
                if (i == 0 && !dirAfter.IsNullVector()) add(tknots[i], point, dirAfter);
                else if (i == tknots.Length - 1 && !dirBefore.IsNullVector()) add(tknots[i], point, dirBefore);
                else if (!isEnd && !dirBefore.IsNullVector() && !dirAfter.IsNullVector())
                {
                    add(before, pointBefore, dirBefore);
                    add(after, pointAfter, dirAfter);
                }
                else add(tknots[i], point, dir); // a whole span collapsed to a point, no tangent to be found here
            }
            points = lpoints.ToArray();
            directions = ldirections.ToArray();
            parameters = lparameters.ToArray();
        }
        internal override void GetTriangulationPoints(out GeoPoint2D[] points, out double[] parameters)
        {
            double[] tknots = GetTriangulationKnots();
            points = new GeoPoint2D[tknots.Length];
            parameters = new double[tknots.Length];
            for (int i = 0; i < tknots.Length; i++)
            {
                points[i] = PointAtParam(tknots[i]);
                parameters[i] = (tknots[i] - startParam) / (endParam - startParam);
            }
        }
        #region ICurve2D Members
        /// <inheritdoc/>
        public override ICurve2D Clone()
        {
            BSpline2D res = new BSpline2D(poles, weights, knots, multiplicities, degree, periodic, startParam, endParam);
            res.UserData.CloneFrom(this.UserData);
            return res;
        }
        /// <inheritdoc/>
        public override void Copy(ICurve2D toCopyFrom)
        {
            BSpline2D c = toCopyFrom as BSpline2D;
            poles = (GeoPoint2D[])c.poles.Clone();
            if (c.weights != null) weights = (double[])c.weights.Clone();
            else weights = null;
            knots = (double[])c.knots.Clone();
            multiplicities = (int[])c.multiplicities.Clone();
            degree = c.degree;
            periodic = c.periodic;
            startParam = c.startParam;
            endParam = c.endParam;
            UserData.CloneFrom(c.UserData);
            this.InvalidateCache();
            this.Init();
        }
        /// <inheritdoc/>
        public override void Reverse()
        {
            Array.Reverse(poles);
            if (weights != null) Array.Reverse(weights);
            if (knots != null)
            {
                double startOffset = startParam - knots[0];
                double endOffset = knots[knots.Length - 1] - endParam;
                double[] newknots = new double[knots.Length];
                newknots[0] = 0.0; // Anfang ist egal, es geht nur um die Differenzen
                for (int i = 1; i < knots.Length; ++i)
                {
                    newknots[i] = newknots[i - 1] + (knots[knots.Length - i] - knots[knots.Length - i - 1]);
                }
                knots = newknots;
                startParam = endOffset;
                endParam = knots[knots.Length - 1] - startOffset;
            }
            if (multiplicities != null) Array.Reverse(multiplicities);

            // das geht sicher effizienter, einziges problem in obigem auskommentierten Text ist
            // das Umdrehen von knots und start- und endparam.
            // hier erstmal die Lösung aus OCAS
            //CndHlp2D.BSpline2D b2d = Entity2D as CndHlp2D.BSpline2D;
            //CndHlp2D.BSpline2D rev = b2d.GetReversed();
            //BSpline2D b2drev = FromCndHlp2D(rev);
            //this.poles = b2drev.poles;
            //this.weights = b2drev.weights;
            //this.knots = b2drev.knots;
            //this.multiplicities = b2drev.multiplicities;
            //this.degree = b2drev.degree;
            //this.periodic = b2drev.periodic;
            //this.startParam = b2drev.startParam;
            //this.endParam = b2drev.endParam;

            InvalidateCache();
        }
        /// <inheritdoc/>
        public override void Move(double dx, double dy)
        {
            GeoVector2D offset = new GeoVector2D(dx, dy);
            for (int i = 0; i < poles.Length; i++)
            {
                poles[i] = poles[i] + offset;
            }
            InvalidateCache();
        }
        /// <inheritdoc/>
        public override ICurve2D CloneReverse(bool reverse)
        {
            BSpline2D res = (BSpline2D)Clone();
            if (reverse) res.Reverse();
            res.UserData.CloneFrom(this.UserData);
            return res;
        }
        /// <inheritdoc/>
        public override double Sweep
        {
            get
            {	// hier wird angenommen, dass zwischen zwei Poles der Tangentenwinkel
                // sich um weniger als 180° ändert. Stimmt das?
                double sweep = 0.0;
                double d = (endParam - startParam) / poles.Length;
                GeoVector2D lastDir = DirectionAt(startParam);
                for (int i = 1; i <= poles.Length; ++i)
                {
                    GeoVector2D nextDir = this.DirectionAtParam(startParam + i * d);
                    if (!nextDir.IsNullVector())
                    {
                        sweep += new SweepAngle(lastDir, nextDir);
                        lastDir = nextDir;
                    }
                }
                return sweep;
            }
        }
        /// <inheritdoc/>
        public override ICurve2D Project(Plane fromPlane, Plane toPlane)
        {
            BSpline2D res = (BSpline2D)this.Clone();
            for (int i = 0; i < res.poles.Length; ++i)
            {
                res.poles[i] = toPlane.Project(fromPlane.ToGlobal(res.poles[i]));
            }
            res.InvalidateCache();
            return res;
        }
        /// <inheritdoc/>
        public override ICurve2D GetModified(ModOp2D m)
        {
            BSpline2D res = (BSpline2D)this.Clone();
            for (int i = 0; i < res.poles.Length; ++i)
            {
                res.poles[i] = m * res.poles[i];
            }
            res.InvalidateCache();
            return res;
        }
        private bool Clamp(double stp, double edp)
        {
            bool ok = TrimParam(stp, edp);
            return ok;
            //BSpline2D tmp = null;
            //if (Math.Abs(stp -knots[0])<(knots[knots.Length-1]-knots[0])*1e-8) tmp = this;
            //else
            //{
            //    ICurve2D[] cvs = SplitParam(stp);
            //    if (cvs.Length > 1)
            //    {
            //        tmp = cvs[1] as BSpline2D;
            //        edp -= stp;
            //        stp = 0.0;
            //    }
            //}
            //if (tmp != null && Math.Abs(edp - knots[knots.Length - 1]) < (knots[knots.Length - 1] - knots[0]) * 1e-8)
            //{

            //    ICurve2D[] cvs = tmp.SplitParam(edp);
            //    if (cvs.Length > 1) tmp = cvs[0] as BSpline2D;
            //}
            //if (tmp != null && tmp != this)
            //{
            //    this.poles = tmp.poles;
            //    this.knots = tmp.knots;
            //    this.multiplicities = tmp.multiplicities;
            //    this.weights = tmp.weights;
            //    this.startParam = stp;
            //    this.endParam = edp;
            //    InvalidateCache();
            //    return true;
            //}
            //return false;
            //double[] newknots;
            //double[] newweights;
            //GeoPoint2D[] newpoles;
            //int startind,endind;
            //if (nubs != null)
            //{
            //    startind = nubs.CurveKnotIns(stp, degree, out newknots, out newpoles);
            //    Nurbs<GeoPoint2D, GeoPoint2DPole> nubs1 = new Nurbs<GeoPoint2D, GeoPoint2DPole>(degree, newpoles, newknots);
            //    endind = nubs1.CurveKnotIns(edp, degree, out newknots, out newpoles);
            //    newweights = new double[newpoles.Length];
            //    for (int i = 0; i < newpoles.Length; ++i)
            //    {
            //        newweights[i] = 1.0;
            //    }
            //}
            //else
            //{
            //    GeoPoint2DH[] newpolestmp;
            //    startind = nurbs.CurveKnotIns(stp, degree, out newknots, out newpolestmp);
            //    Nurbs<GeoPoint2DH, GeoPoint2DHPole> nurbs1 = new Nurbs<GeoPoint2DH, GeoPoint2DHPole>(degree, newpolestmp, newknots);
            //    endind = nurbs1.CurveKnotIns(edp, degree, out newknots, out newpolestmp);
            //    newpoles = new GeoPoint2D[newpolestmp.Length];
            //    newweights = new double[newpolestmp.Length];
            //    for (int i = 0; i < newpoles.Length; ++i)
            //    {
            //        newpoles[i] = newpolestmp[i];
            //        newweights[i] = newpolestmp[i].w;
            //    }
            //}
            //List<double> knots1 = new List<double>();
            //List<int> mults1 = new List<int>();
            //List<GeoPoint2D> poles1 = new List<GeoPoint2D>();
            //List<double> weights1 = new List<double>();
            //knots1.Add(newknots[startind+1]);
            //mults1.Add(1);
            //for (int i = startind+2; i < endind+degree; ++i)
            //{
            //    if (newknots[i] >=stp && newknots[i] <=edp)
            //    {
            //        if (knots1[knots1.Count - 1] == newknots[i]) ++mults1[mults1.Count - 1];
            //        else
            //        {
            //            knots1.Add(newknots[i]);
            //            mults1.Add(1);
            //        }
            //    }
            //}
            //++mults1[mults1.Count - 1]; // der fehlt halt noch;
            //for (int i = 0; i < newpoles.Length; ++i)
            //{
            //    if (i >startind && i<endind)
            //    {
            //        poles1.Add(newpoles[i]);
            //        weights1.Add(newweights[i]);
            //    }
            //}
            //this.poles = poles1.ToArray();
            //this.knots = knots1.ToArray();
            //this.multiplicities = mults1.ToArray();
            //this.weights = weights1.ToArray();
            //this.startParam = stp;
            //this.endParam = edp;
            //InvalidateCache();
            //Init();
        }
        /// <inheritdoc/>
        public override ICurve2D Trim(double StartPos, double EndPos)
        {
            if (StartPos == EndPos) return null;
            if (EndPos < StartPos && IsClosed)
            {
                GeoPoint2D[] newPoles = new GeoPoint2D[poles.Length * 2 - 1];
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
                double dk = knots[knots.Length - 1] - knots[0];
                for (int i = 0; i < knots.Length; i++)
                {
                    newKnots[i] = knots[i];
                    newKnots[i + knots.Length - 1] = knots[i] + dk;
                }
                BSpline2D tmp = new BSpline2D(newPoles, newWeights, newKnots, newMultiplicities, degree, true, newKnots[0], newKnots[newKnots.Length - 1]);
                return tmp.Trim(StartPos / 2.0, EndPos / 2.0 + 0.5);
            }
            try
            {
                double p1 = startParam + StartPos * (endParam - startParam);
                double p2 = startParam + EndPos * (endParam - startParam);
                double dk = (knots[knots.Length - 1] - knots[0]) * 1e-8;
                for (int i = 0; i < knots.Length; i++) // auf Knoten einrasten, wenn sehr nahe dran. Zu enge Knoten machen Probleme
                {
                    if (Math.Abs(knots[i] - p1) < dk) p1 = knots[i];
                    if (Math.Abs(knots[i] - p2) < dk) p2 = knots[i];
                }
                if (p1 == p2) return null;
                if (nubs != null)
                {
                    Nurbs<GeoPoint2D, GeoPoint2DPole> newnubs = nubs.Trim(p1, p2);
                    List<double> newknots = new List<double>();
                    List<int> newmults = new List<int>();
                    newknots.Add(newnubs.UKnots[0]);
                    newmults.Add(1);
                    for (int i = 1; i < newnubs.UKnots.Length; ++i)
                    {
                        if (newnubs.UKnots[i] == newknots[newknots.Count - 1])
                        {
                            ++(newmults[newmults.Count - 1]);
                        }
                        else
                        {
                            newknots.Add(newnubs.UKnots[i]);
                            newmults.Add(1);
                        }
                    }
                    double[] newweights = new double[newnubs.Poles.Length];
                    for (int i = 0; i < newweights.Length; ++i)
                    {
                        newweights[i] = 1.0;
                    }
                    return new BSpline2D(newnubs.Poles, newweights, newknots.ToArray(), newmults.ToArray(), degree, false, p1, p2);
                }
                else
                {
                    Nurbs<GeoPoint2DH, GeoPoint2DHPole> newnurbs = nurbs.Trim(p1, p2);
                    List<double> newknots = new List<double>();
                    List<int> newmults = new List<int>();
                    newknots.Add(newnurbs.UKnots[0]);
                    newmults.Add(1);
                    for (int i = 1; i < newnurbs.UKnots.Length; ++i)
                    {
                        if (newnurbs.UKnots[i] == newknots[newknots.Count - 1])
                        {
                            ++(newmults[newmults.Count - 1]);
                        }
                        else
                        {
                            newknots.Add(newnurbs.UKnots[i]);
                            newmults.Add(1);
                        }
                    }
                    double[] newweights = new double[newnurbs.Poles.Length];
                    GeoPoint2D[] newpoles = new GeoPoint2D[newnurbs.Poles.Length];
                    for (int i = 0; i < newweights.Length; ++i)
                    {
                        newweights[i] = newnurbs.Poles[i].w;
                        newpoles[i] = (GeoPoint2D)newnurbs.Poles[i];
                    }
                    return new BSpline2D(newpoles, newweights, newknots.ToArray(), newmults.ToArray(), degree, false, p1, p2);
                }
            }
            catch
            {
                return null; // ein winzigstes Stück, das kann Problemne machen
            }

            //CndHlp2D.BSpline2D hlp = MakeEntity2D() as CndHlp2D.BSpline2D;
            //CndHlp2D.BSpline2D trimmed = hlp.Trim(startParam + (endParam - startParam) * StartPos, startParam + (endParam - startParam) * EndPos);
            //GeoPoint2D[] poles;
            //double[] weights;
            //double[] knots;
            //int[] multiplicities;
            //int degree;
            //bool periodic;
            //double lstartParam;
            //double lendParam;
            //CndHlp2D.GeoPoint2D[] pls;
            //trimmed.GetData(out pls, out weights, out knots, out multiplicities, out degree, out periodic, out lstartParam, out lendParam);
            //poles = new GeoPoint2D[pls.Length];
            //for (int i = 0; i < pls.Length; ++i)
            //{
            //    poles[i] = new GeoPoint2D(pls[i]);
            //}
            //return new BSpline2D(poles, weights, knots, multiplicities, degree, periodic, lstartParam, lendParam);
        }
        /// <summary>
        /// Trims this spline in place to the interval from <paramref name="startPar"/> to <paramref name="endPar"/> of the knot
        /// space (see <see cref="StartParam"/>, <see cref="EndParam"/>). Poles and knots are recomputed by knot insertion, so the
        /// trimmed spline is geometrically identical to that part of the original; a periodic spline becomes non-periodic.
        /// </summary>
        /// <param name="startPar">start of the interval in the knot space</param>
        /// <param name="endPar">end of the interval in the knot space</param>
        /// <returns>true if the spline was changed, false if the interval already covers the whole spline</returns>
        public bool TrimParam(double startPar, double endPar)
        {
            if (startPar < knots[0] + parameterEpsilon && endPar > knots[knots.Length - 1] - parameterEpsilon)
            {
                return false;   // es muss nichts gemacht werden
            }
            bool adjustStartPole = false;
            bool adjustEndPole = false;
            GeoPoint2D startPole = GeoPoint2D.Origin;
            GeoPoint2D endPole = GeoPoint2D.Origin;
            for (int i = 0; i < knots.Length; ++i)
            {
                if (Math.Abs(startPar - knots[i]) < parameterEpsilon)
                {
                    adjustStartPole = startPar != knots[i];
                    if (adjustStartPole) startPole = PointAtParam(startPar);
                    startPar = knots[i];
                }
                if (Math.Abs(endPar - knots[i]) < parameterEpsilon)
                {
                    adjustEndPole = endPar != knots[i];
                    if (adjustEndPole) endPole = PointAtParam(endPar);
                    endPar = knots[i];
                }
                // ggf. diesen Fall merken und einen StartPol bzw. EndPol korrigieren
            }
            if (nubs != null)
            {
                Nurbs<GeoPoint2D, GeoPoint2DPole> newnubs = nubs.Trim(startPar, endPar);
                List<double> newknots = new List<double>();
                List<int> newmults = new List<int>();
                newknots.Add(newnubs.UKnots[0]);
                newmults.Add(1);
                for (int i = 1; i < newnubs.UKnots.Length; ++i)
                {
                    if (newnubs.UKnots[i] == newknots[newknots.Count - 1])
                    {
                        ++(newmults[newmults.Count - 1]);
                    }
                    else
                    {
                        newknots.Add(newnubs.UKnots[i]);
                        newmults.Add(1);
                    }
                }
                double[] newweights = new double[newnubs.Poles.Length];
                for (int i = 0; i < newweights.Length; ++i)
                {
                    newweights[i] = 1.0;
                }
                this.poles = (GeoPoint2D[])newnubs.Poles.Clone();
                this.knots = newknots.ToArray();
                this.multiplicities = newmults.ToArray();
                this.weights = newweights;
                this.startParam = startPar;
                this.endParam = endPar;
                this.periodic = false;
                InvalidateCache();
                return true;
            }
            else
            {
                Nurbs<GeoPoint2DH, GeoPoint2DHPole> newnurbs = nurbs.Trim(startPar, endPar);
                List<double> newknots = new List<double>();
                List<int> newmults = new List<int>();
                newknots.Add(newnurbs.UKnots[0]);
                newmults.Add(1);
                for (int i = 1; i < newnurbs.UKnots.Length; ++i)
                {
                    if (newnurbs.UKnots[i] == newknots[newknots.Count - 1])
                    {
                        ++(newmults[newmults.Count - 1]);
                    }
                    else
                    {
                        newknots.Add(newnurbs.UKnots[i]);
                        newmults.Add(1);
                    }
                }
                double[] newweights = new double[newnurbs.Poles.Length];
                GeoPoint2D[] newpoles = new GeoPoint2D[newnurbs.Poles.Length];
                for (int i = 0; i < newweights.Length; ++i)
                {
                    newweights[i] = newnurbs.Poles[i].w;
                    newpoles[i] = (GeoPoint2D)newnurbs.Poles[i];
                }
                this.poles = newpoles;
                if (adjustStartPole) poles[0] = startPole;
                if (adjustEndPole) poles[poles.Length - 1] = endPole;
                this.knots = newknots.ToArray();
                this.multiplicities = newmults.ToArray();
                this.weights = newweights;
                this.startParam = startPar;
                this.endParam = endPar;
                this.periodic = false;
                InvalidateCache();
                return true;
            }
        }
        /// <inheritdoc/>
        public override ICurve2D[] Split(double Position)
        {
            double u = startParam + (endParam - startParam) * Position;
            return SplitParam(u);
        }
        private ICurve2D[] SplitParam(double u)
        {
            if (u <= knots[0] || u >= knots[knots.Length - 1])
            {
                return new ICurve2D[] { Clone() };
            }
            else
            {
                double[] newknots;
                double[] newweights;
                GeoPoint2D[] newpoles;
                int indtosplit;
                if (nubs != null)
                {
                    indtosplit = nubs.CurveKnotIns(u, degree, out newknots, out newpoles);
                    newweights = new double[newpoles.Length];
                    for (int i = 0; i < newpoles.Length; ++i)
                    {
                        newweights[i] = 1.0;
                    }
                }
                else
                {
                    GeoPoint2DH[] newpolestmp;
                    indtosplit = nurbs.CurveKnotIns(u, degree, out newknots, out newpolestmp);
                    newpoles = new GeoPoint2D[newpolestmp.Length];
                    newweights = new double[newpolestmp.Length];
                    for (int i = 0; i < newpoles.Length; ++i)
                    {
                        newpoles[i] = newpolestmp[i];
                        newweights[i] = newpolestmp[i].w;
                    }
                }
                List<double> knots1 = new List<double>();
                List<int> mults1 = new List<int>();
                List<double> knots2 = new List<double>();
                List<int> mults2 = new List<int>();
                List<GeoPoint2D> poles1 = new List<GeoPoint2D>();
                List<GeoPoint2D> poles2 = new List<GeoPoint2D>();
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
                return new ICurve2D[]{
                    new BSpline2D(poles1.ToArray(),weights1.ToArray(),knots1.ToArray(),mults1.ToArray(),degree,false,startParam,u),
                    new BSpline2D(poles2.ToArray(),weights2.ToArray(),knots2.ToArray(),mults2.ToArray(),degree,false,u,endParam)};
            }
        }
        /// <inheritdoc/>
        public override double Length
        {
            get
            {
                //				try
                //				{
                //					CndHlp2D.Entity2D hlp = MakeEntity2D();
                //					return hlp.Length;
                //				}
                //				catch
                //				{
                if (length >= 0.0) return length; // computed before and nothing changed since
                try
                {
                    length = IntegratedLength();
                    return length;
                }
                catch (Exception e)
                {
                    if (e is ThreadAbortException) throw (e);
                    return base.Length;
                }
                //				}
            }
        }
        /// <inheritdoc/>
        public override GeoPoint2D StartPoint
        {
            get
            {
                GeoPoint2D res = PointAt(0.0);
                return res;
            }
            set
            {
                if (periodic)
                {
                    poles[0] = value;
                    InvalidateCache();
                }
                else
                {
                    if (startParam > knots[0]) Clamp(startParam, endParam);
                    poles[0] = value;
                    InvalidateCache();
                }
            }
        }
        /// <inheritdoc/>
        public override GeoPoint2D EndPoint
        {
            get
            {
                GeoPoint2D res = PointAt(1.0);
                if (res.IsNan) res = poles[poles.Length - 1];
                return res;
            }
            set
            {
                if (periodic)
                {
                    poles[poles.Length - 1] = value;
                    InvalidateCache();
                }
                else
                {
                    if (endParam != knots[knots.Length - 1]) Clamp(startParam, endParam);
                    poles[poles.Length - 1] = value;
                    InvalidateCache();
                }
            }
        }
        /// <inheritdoc/>
        public override GeoPoint2D PointAt(double Position)
        {
            if (nubs == null && nurbs == null) Init(); // nach dem Einlesen ist dies leider manchmal der Fall (Reihenfolge von IDeserializationCallback)
            GeoPoint2D res;
            double u = startParam + Position * (endParam - startParam);
            if (nubs != null) res = nubs.CurvePoint(u);
            else res = nurbs.CurvePoint(u);
#if DEBUG
            //string[] formula = nurbs.CurvePointFormula(u);
            //for (int i = 0; i < formula.Length; i++)
            //{
            //    System.Diagnostics.Trace.WriteLine(formula[i]);
            //}
            //Polynom[] plns = nurbs.CurvePointPolynom(u);
            //double x = plns[0].Eval(u) / plns[2].Eval(u);
            //double y = plns[1].Eval(u) / plns[2].Eval(u);
#endif
            if (res.IsNan)
            {
                if (Position == 0.0) res = poles[0];
                else if (Position == 1.0) res = poles[poles.Length - 1];
            }
            return res;
        }
        internal GeoPoint2D PointAtParam(double param)
        {
            GeoPoint2D res;
            if (param < startParam) param = startParam;
            if (param > endParam) param = endParam;
            if (nubs != null) res = nubs.CurvePoint(param);
            else res = nurbs.CurvePoint(param);
            return res;
        }
        internal GeoVector2D DirectionAtParam(double u)
        {
            GeoVector2D res;
            if (nubs != null)
            {
                GeoPoint2D pnt, dir;
                nubs.CurveDeriv1(u, out pnt, out dir);
                res = dir.ToVector();
            }
            else
            {
                GeoPoint2DH pnth, dirh;
                nurbs.CurveDeriv1(u, out pnth, out dirh);
                res = dirh;
            }
            if (res.Length > 0.0) res.Norm();
            return res;
        }
        /// <inheritdoc/>
        public override GeoVector2D DirectionAt(double Position)
        {
            double u = startParam + Position * (endParam - startParam);
            GeoVector2D res;
            if (nubs != null)
            {
                GeoPoint2D pnt, dir;
                nubs.CurveDeriv1(u, out pnt, out dir);
                res = dir.ToVector();
            }
            else
            {
                GeoPoint2DH pnth, dirh;
                nurbs.CurveDeriv1(u, out pnth, out dirh);
                res = dirh;
            }
            // if (res.Length > 0.0) res.Norm();
            // nicht normiert! wenn es wo normiert gebraucht wird, dann dort extra normieren!
            return (endParam - startParam) * res;
        }
        /// <summary>
        /// Overrides <see cref="CADability.Curve2D.GeneralCurve2D.StartDirection"/>. Usually the derivative at the
        /// start. Where that vanishes (coinciding first poles, see <see cref="NegligibleDerivative"/>) it says
        /// nothing about the direction, and the unit vector of the tangent there is returned instead.
        /// </summary>
        public override GeoVector2D StartDirection
        {
            get
            {
                GeoVector2D res = DirectionAt(0.0);
                if (res.Length > (endParam - startParam) * NegligibleDerivative()) return res;
                GeoVector2D tangent = DirectionAtParam(startParam + SingularOffset);
                return tangent.IsNullVector() ? res : tangent;
            }
        }
        /// <summary>
        /// Overrides <see cref="CADability.Curve2D.GeneralCurve2D.EndDirection"/>. Usually the derivative at the
        /// end. Where that vanishes (coinciding last poles, see <see cref="NegligibleDerivative"/>) it says
        /// nothing about the direction, and the unit vector of the tangent there is returned instead.
        /// </summary>
        public override GeoVector2D EndDirection
        {
            get
            {
                GeoVector2D res = DirectionAt(1.0);
                if (res.Length > (endParam - startParam) * NegligibleDerivative()) return res;
                GeoVector2D tangent = DirectionAtParam(endParam - SingularOffset);
                return tangent.IsNullVector() ? res : tangent;
            }
        }
        /// <inheritdoc/>
        public override GeoVector2D MiddleDirection
        {
            get
            {
                return DirectionAt(0.5);
            }
        }
        /// <summary>
        /// Overrides <see cref="CADability.Curve2D.GeneralCurve2D.MinDistance(GeoPoint2D)"/>. The base class looks for
        /// perpendicular foot points. A corner (see <see cref="CornerKnots"/>) has none
        /// for the points in front of it, the corner itself is the closest point there. And a point right at the
        /// corner is on the border of every test the search makes. So the corners are taken into account as well,
        /// they are points of the curve and can never make the distance too small.
        /// </summary>
        public override double MinDistance(GeoPoint2D p)
        {
            double res = base.MinDistance(p);
            foreach (double u in CornerKnots())
            {
                res = Math.Min(res, PointAtParam(u) | p);
            }
            return res;
        }
        /// <inheritdoc/>
        public override double[] GetSelfIntersections()
        {
            double[] found = base.GetSelfIntersections();
            // At a corner the triangulation has two base points very close to each other (see GetTriangulationBasis).
            // The segments on either side of them meet at the corner, which the base class may report as a self
            // intersection at two almost equal positions. A real self intersection needs a loop between the two
            // positions, while here the curve does not leave the point.
            List<double> res = new List<double>(found.Length);
            for (int i = 0; i < found.Length - 1; i += 2)
            {
                GeoPoint2D ip = PointAt(found[i]);
                bool loop = (PointAt(found[i + 1]) | ip) > Precision.eps; // not even the same point
                for (int k = 1; k < 8 && !loop; k++)
                {
                    loop = (PointAt(found[i] + (found[i + 1] - found[i]) * k / 8.0) | ip) > Precision.eps;
                }
                if (!loop) continue;
                res.Add(found[i]);
                res.Add(found[i + 1]);
            }
            return res.ToArray();
        }
        private void AddApproximateArc(double spar, double epar, double precision, List<ICurve2D> parts)
        {
            PointDirAt(spar, out GeoPoint2D sp, out GeoVector2D sd);
            PointDirAt(epar, out GeoPoint2D ep, out GeoVector2D ed);
            Arc2D a2d = Arc2D.From2PointsAndTangents(sp, sd, ep, ed);
            if (a2d == null) parts.Add(new Line2D(sp, ep));
            else
            {
                double mpar = (spar + epar) / 2.0;
                if (Math.Abs(a2d.Distance(PointAtParam(mpar))) > precision && (epar - spar) > (endParam - startParam) * 1e-6)
                {
                    AddApproximateArc(spar, mpar, precision, parts);
                    AddApproximateArc(mpar, epar, precision, parts);
                }
                else
                {
                    parts.Add(a2d);
                }
            }
        }

        /// <inheritdoc/>
        public override ICurve2D Parallel(double Dist, bool approxSpline, double precision, double roundAngle)
        {
            // Man bräuchte einen Konstruktor, der auch Knoten (und ggf. Gewichte) nimmt
            // dann könnte man versuchen den parallelen spline zu bilden
            //for (int n = 1; n < 65; n = n * 2)
            //{
            //    int l = n * (degree * knots.Length);
            //    GeoPoint2D[] throughpoints = new GeoPoint2D[l];
            //    for (int i = 0; i < l; ++i)
            //    {
            //        double par = (double)i / (double)(l - 1);
            //        GeoPoint2D p = PointAt(par);
            //        GeoVector2D dir = DirectionAt(par);
            //        throughpoints[i] = p + Dist * dir.Normalized.ToRight();
            //    }
            //    BSpline2D res = new BSpline2D(throughpoints, degree, periodic);
            //    if (this.MinDistance(res) > Math.Abs(Dist) - precision) return res;
            //}
            return base.Parallel(Dist, approxSpline, precision, roundAngle);
            // folgendes war der Versuch, eine Parallele polylinie zu den polen zu verwenden, das geht nicht
            //GeoPoint2D[] parallelPoles = new GeoPoint2D[poles.Length];
            //if (IsClosed)
            //{
            //    GeoVector2D dir0 = (poles[1] - poles[0]).Normalized.ToRight();
            //    GeoVector2D dirn = (poles[poles.Length - 1] - poles[poles.Length - 2]).Normalized.ToRight();
            //    GeoPoint2D p0 = poles[0] + Dist * dir0;
            //    GeoPoint2D p1 = poles[1] + Dist * dir0;
            //    GeoPoint2D pn0 = poles[poles.Length - 2] + Dist * dirn;
            //    GeoPoint2D pn1 = poles[poles.Length - 1] + Dist * dirn;
            //    GeoPoint2D ip;
            //    if (Geometry.IntersectLL(p0, p1, pn0, pn1, out ip))
            //    {
            //        parallelPoles[0] = ip;
            //        parallelPoles[poles.Length - 1] = ip;
            //    }
            //    else
            //    {
            //        parallelPoles[0] = p0;
            //        parallelPoles[poles.Length - 1] = pn1;
            //    }
            //}
            //else
            //{
            //    GeoVector2D dir0 = (poles[1] - poles[0]).Normalized.ToRight();
            //    GeoVector2D dirn = (poles[poles.Length - 1] - poles[poles.Length - 2]).Normalized.ToRight();
            //    parallelPoles[0] = poles[0] + Dist * dir0;
            //    parallelPoles[poles.Length - 1] = poles[poles.Length - 1] + Dist * dirn;
            //}
            //for (int i = 1; i < poles.Length - 1; ++i)
            //{
            //    GeoVector2D dir0 = (poles[i] - poles[i - 1]).Normalized.ToRight();
            //    GeoVector2D dir1 = (poles[i + 1] - poles[i]).Normalized.ToRight();
            //    GeoPoint2D p0 = poles[i - 1] + Dist * dir0;
            //    GeoPoint2D p1 = poles[i] + Dist * dir0;
            //    GeoPoint2D p2 = poles[i] + Dist * dir1;
            //    GeoPoint2D p3 = poles[i + 1] + Dist * dir1;
            //    GeoPoint2D ip;
            //    if (Geometry.IntersectLL(p0, p1, p2, p3, out ip))
            //    {
            //        parallelPoles[i] = ip;
            //    }
            //    else
            //    {
            //        parallelPoles[i] = new GeoPoint2D(p1, p2); // Mitte zwischen den beiden versetzen
            //    }
            //}
            //// der Konstruktor cloned die arrays
            //BSpline2D res = new BSpline2D(parallelPoles, weights, knots, multiplicities, degree, periodic, startParam, endParam);
            //double dbg = this.MinDistance(res);
            //return res;
        }
        /// <inheritdoc/>
        public override ICurve2D GetFused(ICurve2D toFuseWith, double precision)
        {
            if (toFuseWith is BSpline2D)
            {
                BSpline2D other = toFuseWith as BSpline2D;
                bool identical = true;
                if (other.degree == degree && other.knots.Length == knots.Length && other.poles.Length == poles.Length)
                {
                    for (int i = 0; i < poles.Length; ++i)
                    {
                        if ((poles[i] | other.poles[i]) > precision)
                        {
                            identical = false;
                            break;
                        }
                    }
                    if (identical)
                    {
                        for (int i = 0; i < knots.Length; ++i)
                        {
                            if (Math.Abs(knots[i] - other.knots[i]) > 1e-6)
                            {
                                identical = false;
                                break;
                            }
                        }
                    }
                }
                else
                {
                    return null;
                }
                if (identical) return this.Clone();
                //if ((StartPoint | EndPoint) > precision && (StartPoint | other.EndPoint) < precision && (EndPoint | other.StartPoint) < precision)
                //{
                //    other = other.CloneReverse(true);
                //}
                // umdrehen is nicht notwendig
                // jetzt einfach testen ob die Knoten und Punkte zwischen den Knoten identisch sind
                for (int i = 0; i < knots.Length; ++i)
                {
                    if (other.Distance(PointAtParam(knots[i])) > precision) return null;
                    if (i > 0 && other.Distance(PointAtParam((knots[i - 1] + knots[i]) / 2.0)) > precision) return null;
                }
                return this.Clone();
                // Brachial wäre: einen QuadTree machen bis runter zu precision, der überprüft, ob es ein Quadrat mit nur einem Spline gibt
            }
            return null;
        }
        /// <summary>
        /// Like <see cref="DirectionAt(double)"/>, but the result is not normalized: it is the first derivative of the curve
        /// (with respect to the spline's knot parameter) at the given position.
        /// </summary>
        /// <param name="Position">Normalized parameter in the range 0.0 to 1.0</param>
        /// <returns>The unnormalized derivative at that position</returns>
        internal GeoVector2D DerivativeAt(double Position)
        {
            double u = startParam + Position * (endParam - startParam);
            if (nubs != null)
            {
                nubs.CurveDeriv1(u, out GeoPoint2D pnt, out GeoPoint2D dir);
                return dir.ToVector();
            }
            else
            {
                nurbs.CurveDeriv1(u, out GeoPoint2DH pnth, out GeoPoint2DH dirh);
                return dirh;
            }
        }

        /// <inheritdoc/>
        public override GeoPoint2DWithParameter[] Intersect(ICurve2D IntersectWith)
        {
            GeoPoint2DWithParameter[] found = base.Intersect(IntersectWith);
            // An intersection point at a base point of the triangulation (a knot, or the two base points around a
            // point where the derivative vanishes) is found from the segments on either side. That is the same
            // intersection, with the same position on both curves, and is reported once.
            // Of these the more precise one is kept, the segment on one side may have found it less precisely.
            double error(GeoPoint2DWithParameter ip) => PointAt(ip.par1) | IntersectWith.PointAt(ip.par2);
            List<GeoPoint2DWithParameter> res = new List<GeoPoint2DWithParameter>(found.Length);
            foreach (GeoPoint2DWithParameter candidate in found)
            {
                int duplicate = res.FindIndex(other => Math.Abs(other.par1 - candidate.par1) < 1e-6 && Math.Abs(other.par2 - candidate.par2) < 1e-6);
                if (duplicate < 0) res.Add(candidate);
                else if (error(candidate) < error(res[duplicate])) res[duplicate] = candidate;
            }
            return res.ToArray();
        }
        private void Intersect(BSpline2D b2d, GeoPoint2D sp1, double spar1, GeoVector2D sdir1, GeoPoint2D ep1, double epar1, GeoVector2D edir1, GeoPoint2D tri1, GeoPoint2D sp2, double spar2, GeoVector2D sdir2, GeoPoint2D ep2, double epar2, GeoVector2D edir2, GeoPoint2D tri2, SortedDictionary<double, GeoPoint2DWithParameter> list)
        {   // zwei Abschnitte von zwei BSplines schneiden, es ist schon getestet dass die Dreiecke sich schneiden
            // 1. Versuch: Basislinienschnitt
            bool done = false;
            if (Geometry.SegmentIntersection(sp1, ep1, sp2, ep2))
            {
                done = Intersect(b2d, sp1, spar1, ep1, epar1, sp2, spar2, ep2, epar2, list);
            }
            // 2. Versuch: Dreieckshalbierung
            if (!done)
            {   // Dreieck halbieren und weiter probieren
                // hängt bisweilen, muss sicherer werden!
                if (TringleIntersect(sp1, tri1, ep1, sp2, tri2, ep2))
                {
                    double mpar1 = (spar1 + epar1) / 2.0;
                    double mpar2 = (spar2 + epar2) / 2.0;
                    GeoPoint2D mp1, mp2;
                    GeoVector2D mdir1, mdir2;
                    PointDirAt(mpar1, out mp1, out mdir1);
                    b2d.PointDirAt(mpar2, out mp2, out mdir2);
                    GeoPoint2D tri11, tri12, tri21, tri22;
                    if (Geometry.IntersectLL(sp1, sdir1, mp1, mdir1, out tri11) &&
                        Geometry.IntersectLL(mp1, mdir1, ep1, edir1, out tri12) &&
                        Geometry.IntersectLL(sp2, sdir2, mp2, mdir2, out tri21) &&
                        Geometry.IntersectLL(mp2, mdir2, ep2, edir2, out tri22))
                    {
                        Intersect(b2d, sp1, spar1, sdir1, mp1, mpar1, mdir1, tri11, sp2, spar2, sdir2, mp2, mpar2, mdir2, tri21, list);
                        Intersect(b2d, sp1, spar1, sdir1, mp1, mpar1, mdir1, tri11, mp2, mpar2, mdir2, ep2, epar2, edir2, tri21, list);
                        Intersect(b2d, mp1, mpar1, mdir1, ep1, epar1, edir1, tri12, sp2, spar2, sdir2, mp2, mpar2, mdir2, tri22, list);
                        Intersect(b2d, mp1, mpar1, mdir1, ep1, epar1, edir1, tri12, mp2, mpar2, mdir2, ep2, epar2, edir2, tri22, list);
                    }
                }
            }
        }
        private bool Intersect(BSpline2D b2d, GeoPoint2D sp1, double spar1, GeoPoint2D ep1, double epar1, GeoPoint2D sp2, double spar2, GeoPoint2D ep2, double epar2, SortedDictionary<double, GeoPoint2DWithParameter> list)
        {
            // Basislinienschnitt per doppelter proportionaler Bisektion:
            // die beiden basislinien (Sehnen) der beiden NURBS Abschnitte schneiden sich. Die Iteration läuft jetzt so,
            // dass beide NURBS im Schnittverhältnis aufgeteilt werden und von den beiden Teilstücken auf jedem Abschnitt
            // jeweils das bessere genommen wird. Die Auswahl des besseren ist nicht trivial, aber 
            // das iteriert auch, wenn pos1 oder pos2 außerhalb des [0..1] Intervalls liegen
            // das kommt schon mal vor
            // ---------------------
            // Schlechtes Verfahren: vielleicht so probieren: Der proportionale Sehnenschnitt liefert auf jeder Kurve
            // einen Punkt. Wir suchen auf der einen Kurve einen Punkt, der im inneren des anderen Dreiecks liegt (das 
            // könnte der Sehnenschnittpunkt sein, oder in dessen Nähe, aber es muss einen geben, da sich die 
            // Ausgangsdreicke schneiden. Dann suchen wir noch rechts und links davon einen Punkt, der außerhalb
            // des Dreiecks liegt. So haben wir ein nuese Dreieck. Jetzt gehts andersrum weiter.
            // ODER: Tangentenverfahren: Im Sehnenschnittpunkt nehmen wir die Tangenten mit ungenormtem Vektor. 
            // Die Vektorlänge geht doch irgendwie mit dem Parameter einher. Dort wo sich die beiden Tangenten schneiden
            // ist unser neuer Ausgangspunkt. Das sollte konvergieren, wir überprüfen lediglich, ob die Parameterintervalle
            // verlassen werden. Da keine Wendepunkte, sollte das ganze konvergieren.
            GeoPoint2D mp1, mp2;
            double pos1 = Geometry.IntersectLLpar(sp1, ep1, sp2, ep2);
            double pos2 = Geometry.IntersectLLpar(sp2, ep2, sp1, ep1);
            double mpar1, mpar2;
            GeoVector2D dir1, dir2;
            mpar1 = spar1 + pos1 * (epar1 - spar1);
            mpar2 = spar2 + pos2 * (epar2 - spar2);
            int dbgc = 0;
            while (mpar1 >= spar1 && mpar1 <= epar1 && mpar2 >= spar2 && mpar2 <= epar2)
            {
                PointDerAt(mpar1, out mp1, out dir1);
                b2d.PointDerAt(mpar2, out mp2, out dir2);
                Geometry.IntersectLLpar(mp1, dir1, mp2, dir2, out pos1, out pos2);
                if ((Math.Abs(pos1) < parameterEpsilon && Math.Abs(pos2) < b2d.parameterEpsilon) || Geometry.Dist(mp1, mp2) < (distanceEpsilon + b2d.distanceEpsilon))
                {
                    GeoPoint2DWithParameter gpp = new GeoPoint2DWithParameter();
                    gpp.p = new GeoPoint2D(mp1, mp2);
                    gpp.par1 = (mpar1 - startParam) / (endParam - startParam);
                    gpp.par2 = (mpar2 - b2d.startParam) / (b2d.endParam - b2d.startParam);
                    list[mpar1] = gpp;
                    return true;
                }
                mpar1 += pos1;
                mpar2 += pos2;
                ++dbgc;
            }
            //    do
            //    {
            //        if (pos1 < 0.01) pos1 *= 2;
            //        if (pos1 > 0.99) pos1 = 1 - (1 - pos1) * 2;
            //        if (pos2 < 0.01) pos2 *= 2;
            //        if (pos2 > 0.99) pos2 = 1 - (1 - pos2) * 2;
            //        if (pos1 < -0.5 || pos1 > 1.5 || pos2 < -0.5 || pos2 > 1.5)
            //        {
            //            return false; // so weit außerhalb soll es nicht liegen
            //        }
            //        mpar1 = spar1 + pos1 * (epar1 - spar1);
            //        mpar2 = spar2 + pos2 * (epar2 - spar2);
            //        mp1 = PointAtParam(mpar1);
            //        mp2 = b2d.PointAtParam(mpar2);
            //        double pos11 = Geometry.IntersectLLpar(sp1, mp1, sp2, mp2);
            //        double pos12 = Geometry.IntersectLLpar(mp1, ep1, sp2, mp2);
            //        double pos13 = Geometry.IntersectLLpar(sp1, mp1, mp2, ep2);
            //        double pos14 = Geometry.IntersectLLpar(mp1, ep1, mp2, ep2);
            //        double pos21 = Geometry.IntersectLLpar(sp2, mp2, sp1, mp1);
            //        double pos22 = Geometry.IntersectLLpar(sp2, mp2, mp1, ep1);
            //        double pos23 = Geometry.IntersectLLpar(mp2, ep2, sp1, mp1);
            //        double pos24 = Geometry.IntersectLLpar(mp2, ep2, mp1, ep1);
            //        // pos1j gehört zu pos2j. Gesucht: das paar, das bei beiden am nächsten an 0.5 liegt
            //        SortedList<double, int> caselist = new SortedList<double, int>();
            //        caselist[Math.Abs(pos11 - 0.5) + Math.Abs(pos21 - 0.5)] = 1;
            //        caselist[Math.Abs(pos12 - 0.5) + Math.Abs(pos22 - 0.5)] = 2;
            //        caselist[Math.Abs(pos13 - 0.5) + Math.Abs(pos23 - 0.5)] = 3;
            //        caselist[Math.Abs(pos14 - 0.5) + Math.Abs(pos24 - 0.5)] = 4;
            //        switch (caselist.Values[0])
            //        {
            //            case 1:
            //                pos1 = pos11;
            //                pos2 = pos21;
            //                epar1 = mpar1;
            //                epar2 = mpar2;
            //                ep1 = mp1;
            //                ep2 = mp2;
            //                break;
            //            case 2:
            //                pos1 = pos12;
            //                pos2 = pos22;
            //                spar1 = mpar1;
            //                epar2 = mpar2;
            //                sp1 = mp1;
            //                ep2 = mp2;
            //                break;
            //            case 3:
            //                pos1 = pos13;
            //                pos2 = pos23;
            //                epar1 = mpar1;
            //                spar2 = mpar2;
            //                ep1 = mp1;
            //                sp2 = mp2;
            //                break;
            //            case 4:
            //                pos1 = pos14;
            //                pos2 = pos24;
            //                spar1 = mpar1;
            //                spar2 = mpar2;
            //                sp1 = mp1;
            //                sp2 = mp2;
            //                break;
            //        }
            //        ++dbgc;
            //    }
            //    while ((Math.Abs(epar1 - spar1) > eps) && (Math.Abs(epar2 - spar2) > b2d.eps));
            //    // ein Abbruch genügt, sonst wird es keine Linie mehr
            //    GeoPoint2DWithParameter gpp = new GeoPoint2DWithParameter();
            //    gpp.p = new GeoPoint2D(mp1, mp2);
            //    gpp.par1 = (mpar1 - startParam) / (endParam - startParam);
            //    gpp.par2 = (mpar2 - b2d.startParam) / (b2d.endParam - b2d.startParam);
            //    list[mpar1] = gpp;
            //    return true;
            //}
            //catch (ArithmeticException)
            //{
            //    // IntersectLLpar kann das werfen, wenn der Nenner 0 wird, also parallel
            //}
            return false;
        }
        private bool TringleIntersect(GeoPoint2D t1, GeoPoint2D t2, GeoPoint2D t3, GeoPoint2D u1, GeoPoint2D u2, GeoPoint2D u3)
        {
            // überprüfen ob die Dreiecksspitze und das andere Dreieck auf verschiedenen Seiten der Basis liegen
            // das ist vermutlich ein häufiger Fall
            GeoVector2D dir1 = t3 - t1;
            bool l1 = Geometry.OnLeftSide(u1, t1, dir1);
            bool l2 = Geometry.OnLeftSide(u2, t1, dir1);
            if (l1 == l2)
            {
                bool l3 = Geometry.OnLeftSide(u3, t1, dir1);
                if (l3 == l1)
                {
                    bool l4 = Geometry.OnLeftSide(t2, t1, dir1);
                    if (l4 != l3) return false;
                }
            }
            GeoVector2D dir2 = u3 - u1;
            l1 = Geometry.OnLeftSide(t1, u1, dir2);
            l2 = Geometry.OnLeftSide(t2, u1, dir2);
            if (l1 == l2)
            {
                bool l3 = Geometry.OnLeftSide(t3, u1, dir2);
                if (l3 == l1)
                {
                    bool l4 = Geometry.OnLeftSide(u2, u1, dir2);
                    if (l4 != l3) return false;
                }
            }
            // jetzt testen ob irgend ein Schnitt vorliegt
            if (Geometry.SegmentIntersection(t1, t2, u1, u2)) return true;
            if (Geometry.SegmentIntersection(t1, t2, u1, u3)) return true;
            if (Geometry.SegmentIntersection(t1, t2, u2, u3)) return true;
            if (Geometry.SegmentIntersection(t1, t3, u1, u2)) return true;
            if (Geometry.SegmentIntersection(t1, t3, u1, u3)) return true;
            if (Geometry.SegmentIntersection(t1, t3, u2, u3)) return true;
            if (Geometry.SegmentIntersection(t2, t3, u1, u2)) return true;
            if (Geometry.SegmentIntersection(t2, t3, u1, u3)) return true;
            if (Geometry.SegmentIntersection(t2, t3, u2, u3)) return true;
            return false;
        }
        private void IntersectTriangle(GeoPoint2D startpoint, GeoVector2D startdir, double startpar, GeoPoint2D endpoint, GeoVector2D enddir, double endpar, Line2D l2d, SortedDictionary<double, GeoPoint2D> list)
        {
            GeoPoint2D trianglepoint;
            if (Geometry.IntersectLL(startpoint, startdir, endpoint, enddir, out trianglepoint))
            {
                // die Bedingung dass hier überhaupt was geht ist: die Linie schneidet eine der 
                // Dreiecksseiten oder sie liegt ganz im Dreieck
                // wenn die Basislinie geschnitten wird, dann ist das der einfache Fall mit nur einem Schnittpunkt
                // Es gibt aber ein Problem, wenn die basislinie in genau einem Endpunkt geschnitten wird und die gegenüberliegende Dreiecksseite:
                // dann kann es zwei Schnittpunkte geben
                bool baselineintersect = Geometry.SegmentIntersection(startpoint, endpoint, l2d.StartPoint, l2d.EndPoint);
                if (baselineintersect)
                {
                    if (Geometry.SegmentIntersection(startpoint, trianglepoint, l2d.StartPoint, l2d.EndPoint) &&
                        Geometry.SegmentIntersection(trianglepoint, endpoint, l2d.StartPoint, l2d.EndPoint))
                    {
                        baselineintersect = false;
                        // es werden nämlich beide Seiten gescnitten, d.h. der Schnitt geht durch einen Eckpunkt
                        // aber auch noch durch einen anderen Punkt
                    }
                }
                if (baselineintersect)
                {   // schneidet die Basislinie: hier können wir besser iterieren, die andere Iteration
                    // stößt auf Probleme den Dreieckspunkt zu finden, wenn die Parameterdifferenz sehr klein wird
                    // Außerdem ist die andere Iteration viel langsamer und rekursiv
                    try
                    {
                        GeoPoint2D mp = startpoint;
                        double pos = Geometry.IntersectLLpar(startpoint, endpoint, l2d.StartPoint, l2d.EndPoint);
                        double middlepar = startpar;
                        int dbgc = 0;
                        double poscorrfactor = 2.0;
                        do
                        {
                            if (pos < 0.25) pos *= poscorrfactor;
                            if (pos > 0.75) pos = 1 - (1 - pos) * poscorrfactor;
                            double m = startpar + pos * (endpar - startpar);
                            if (m == middlepar) break;
                            middlepar = m;
                            mp = PointAtParam(middlepar);
                            double pos1 = Geometry.IntersectLLpar(startpoint, mp, l2d.StartPoint, l2d.EndPoint);
                            double pos2 = Geometry.IntersectLLpar(mp, endpoint, l2d.StartPoint, l2d.EndPoint);
                            // auf welchem Abschnitt liegt der Punkt?
                            double pos1abs = Math.Abs(pos1 - 0.5);
                            double pos2abs = Math.Abs(pos2 - 0.5);
                            if (pos1abs < pos2abs)
                            {
                                if (pos > 0.75)
                                {
                                    poscorrfactor *= 2;
                                }
                                else
                                {
                                    endpoint = mp;
                                    endpar = middlepar;
                                    pos = pos1;
                                    poscorrfactor = 2.0;
                                }
                            }
                            else
                            {
                                if (pos < 0.25)
                                {
                                    poscorrfactor *= 2;
                                }
                                else
                                {
                                    startpoint = mp;
                                    startpar = middlepar;
                                    pos = pos2;
                                    poscorrfactor = 2.0;
                                }
                            }
                            ++dbgc;
                            if (dbgc > 30) { }
                        }
                        // while (Math.Abs(Geometry.DistPL(mp, l2d.StartPoint, l2d.EndPoint)) > Precision.eps);
                        while (Math.Abs(endpar - startpar) > parameterEpsilon);
                        list[middlepar] = mp;
                    }
                    catch (ArithmeticException)
                    {
                        // IntersectLLpar kann das werfen, wenn der Nenner 0 wird, also parallel
                    }
                }
                else if (Geometry.SegmentIntersection(startpoint, trianglepoint, l2d.StartPoint, l2d.EndPoint) ||
                    Geometry.SegmentIntersection(trianglepoint, endpoint, l2d.StartPoint, l2d.EndPoint) ||
                    PointInsideTriangle(l2d.StartPoint, startpoint, trianglepoint, endpoint))
                {
                    double middlepar = (startpar + endpar) / 2.0;
                    GeoPoint2D middlepoint;
                    GeoVector2D middledir;
                    PointDirAt(middlepar, out middlepoint, out middledir);
                    if ((endpar - startpar) < parameterEpsilon &&
                        Geometry.DistPL(middlepoint, l2d.StartPoint, l2d.EndPoint) < Precision.eps)
                    {
                        // gefunden!
                        list[middlepar] = middlepoint;
                    }
                    else
                    {
                        // unterteilen
                        IntersectTriangle(startpoint, startdir, startpar, middlepoint, middledir, middlepar, l2d, list);
                        IntersectTriangle(middlepoint, middledir, middlepar, endpoint, enddir, endpar, l2d, list);
                    }
                }
            }
            else
            {
                // der Dreickspunkt ist nicht mehr auffindbar, vielleicht ist es echt tangential und wir haben
                // den Berührpunkt schon
                double middlepar = (startpar + endpar) / 2.0;
                GeoPoint2D middlepoint;
                GeoVector2D middledir;
                PointDirAt(middlepar, out middlepoint, out middledir);
                if (Geometry.DistPL(middlepoint, l2d.StartPoint, l2d.EndPoint) < Precision.eps)
                {
                    // gefunden!
                    list[middlepar] = middlepoint;
                    // das liefert hunderte von Lösungen, alle fast mit dem gleichen punkt...
                    // da stimmt was nicht
                }
            }
        }
        private bool PointInsideTriangle(GeoPoint2D testpoint, GeoPoint2D startpoint, GeoPoint2D trianglepoint, GeoPoint2D endpoint)
        {
            bool l1 = Geometry.OnLeftSide(testpoint, startpoint, trianglepoint - startpoint);
            bool l2 = Geometry.OnLeftSide(testpoint, trianglepoint, endpoint - trianglepoint);
            bool l3 = Geometry.OnLeftSide(testpoint, startpoint, endpoint - startpoint);
            return (l1 == l2 && l1 != l3);
        }
        /// <summary>
        /// Calculate point and direction at a given parameter <paramref name="param"/>, <paramref name="dir"/> will be normalized upon return
        /// </summary>
        /// <param name="param"></param>
        /// <param name="point"></param>
        /// <param name="dir"></param>
        internal void PointDirAt(double param, out GeoPoint2D point, out GeoVector2D dir)
        {
            if (nubs != null)
            {
                GeoPoint2D dirp;
                nubs.CurveDeriv1(param, out point, out dirp);
                dir = dirp.ToVector();
            }
            else
            {
                GeoPoint2DH pointh, dirph;
                nurbs.CurveDeriv1(param, out pointh, out dirph);
                dir = dirph;
                point = pointh;
            }
            if (dir.Length > 0.0) dir.Norm();
        }
        /// <summary>
        /// Same as <see cref="BSpline2D.PointDirAt(double, out GeoPoint2D, out GeoVector2D)"/> but without normalizing
        /// </summary>
        /// <param name="param"></param>
        /// <param name="point"></param>
        /// <param name="dir"></param>
        internal void PointDerAt(double param, out GeoPoint2D point, out GeoVector2D dir)
        {
            if (nubs != null)
            {
                GeoPoint2D dirp;
                nubs.CurveDeriv1(param, out point, out dirp);
                dir = dirp.ToVector();
            }
            else
            {
                GeoPoint2DH pointh, dirph;
                nurbs.CurveDeriv1(param, out pointh, out dirph);
                dir = dirph;
                point = pointh;
            }
        }
        private class CompareCloseTo : IComparer<GeoPoint2D>
        {   // sortiert die Punkte im Abstand zu "ToHere"
            private GeoPoint2D ToHere;
            public CompareCloseTo(GeoPoint2D ToHere)
            {
                this.ToHere = ToHere;
            }
            #region IComparer<GeoPoint2D> Members

            int IComparer<GeoPoint2D>.Compare(GeoPoint2D x, GeoPoint2D y)
            {
                double d1 = Geometry.Dist(x, ToHere);
                double d2 = Geometry.Dist(y, ToHere);
                return d1.CompareTo(d2);
            }

            #endregion
        }

        // now using base implementation
        //public override GeoPoint2D[] TangentPoints(GeoPoint2D FromHere, GeoPoint2D CloseTo)
        //{   // wenn eine Linie vom Ausgangspunkt durch eine Dreiecksspitze nicht durch die Basislinie geht,
        //    // dann ist es eine Tangente.
        //    if (tringulation == null) MakeTriangulation();
        //    List<GeoPoint2D> res = new List<GeoPoint2D>();
        //    for (int i = 0; i < tringulation.Length; ++i)
        //    {
        //        if (Geometry.OnSameSide(interpol[i], interpol[i + 1], FromHere, tringulation[i]))
        //        {   // notwendige und hinreichende Bedingung für eine tangente. Für die Eckpunkte ggf kritisch
        //            // erstmal als Bisektion implementiert. Man könnte auch einen Ellipsenbogen durch die beiden
        //            // Punkte und Richtungen legen und die Position der Tangente nehmen...
        //            double sparam = interparam[i];
        //            double eparam = interparam[i + 1];
        //            GeoVector2D sdir = interdir[i];
        //            GeoVector2D edir = interdir[i + 1];
        //            GeoPoint2D spoint = interpol[i];
        //            GeoPoint2D epoint = interpol[i + 1];
        //            GeoVector2D tdir = tringulation[i] - FromHere;
        //            double sz = sdir.x * tdir.y - sdir.y * tdir.x;
        //            double ez = edir.x * tdir.y - edir.y * tdir.x;
        //            // sz und ez sind die ZKomponente des Vektorproduktes, d.h. der sin des Winkels
        //            // zwischen der angenäherten tangente und der NURBS Kurve. Uns interessiert nur das Vorzeichen
        //            GeoPoint2D mpoint;
        //            do
        //            {
        //                double mparam = (sparam + eparam) / 2.0;
        //                GeoVector2D mdir;
        //                PointDirAt(mparam, out mpoint, out mdir);
        //                tdir = mpoint - FromHere;
        //                double mz = mdir.x * tdir.y - mdir.y * tdir.x;
        //                if ((mz < 0 && sz < 0) || (mz >= 0 && sz >= 0))
        //                {
        //                    sz = mz;
        //                    sparam = mparam;
        //                }
        //                else
        //                {
        //                    ez = mz;
        //                    eparam = mparam;
        //                }
        //            }
        //            while (Math.Abs(eparam - sparam) > parameterEpsilon);
        //            res.Add(mpoint);
        //        }
        //    }
        //    res.Sort(new CompareCloseTo(CloseTo));
        //    return res.ToArray();
        //}

        // now using base implementation
        //public override GeoPoint2D[] TangentPointsToAngle(Angle ang, GeoPoint2D CloseTo)
        //{
        //    GeoVector2D direction = new GeoVector2D(ang);
        //    List<GeoPoint2D> res = new List<GeoPoint2D>();
        //    for (int i = 0; i < tringulation.Length; ++i)
        //    {
        //        if (Geometry.OnSameSide(interpol[i], interpol[i + 1], tringulation[i], direction))
        //        {   // notwendige und hinreichende Bedingung für eine tangente. Für die Eckpunkte ggf kritisch
        //            // erstmal als Bisektion implementiert. Man könnte auch einen Ellipsenbogen durch die beiden
        //            // Punkte und Richtungen legen und die Position der Tangente nehmen...
        //            double sparam = interparam[i];
        //            double eparam = interparam[i + 1];
        //            GeoVector2D sdir = interdir[i];
        //            GeoVector2D edir = interdir[i + 1];
        //            GeoPoint2D spoint = interpol[i];
        //            GeoPoint2D epoint = interpol[i + 1];
        //            GeoVector2D tdir = direction;
        //            double sz = sdir.x * tdir.y - sdir.y * tdir.x;
        //            double ez = edir.x * tdir.y - edir.y * tdir.x;
        //            // sz und ez sind die ZKomponente des Vektorproduktes, d.h. der sin des Winkels
        //            // zwischen der angenäherten tangente und der NURBS Kurve. Uns interessiert nur das Vorzeichen
        //            GeoPoint2D mpoint;
        //            do
        //            {
        //                double mparam = (sparam + eparam) / 2.0;
        //                GeoVector2D mdir;
        //                PointDirAt(mparam, out mpoint, out mdir);
        //                double mz = mdir.x * tdir.y - mdir.y * tdir.x;
        //                if ((mz < 0 && sz < 0) || (mz >= 0 && sz >= 0))
        //                {
        //                    sz = mz;
        //                    sparam = mparam;
        //                }
        //                else
        //                {
        //                    ez = mz;
        //                    eparam = mparam;
        //                }
        //            }
        //            while (Math.Abs(eparam - sparam) > parameterEpsilon);
        //            res.Add(mpoint);
        //        }
        //    }
        //    res.Sort(new CompareCloseTo(CloseTo));
        //    return res.ToArray();
        //}

        // now using base implementation
        //public override double[] TangentPointsToAngle(GeoVector2D direction)
        //{   // Ähnlich wie TangentPoints: Die Linie hat keinen Ausgangspunkt sondern einen festen Winkel
        //    List<double> res = new List<double>();
        //    for (int i = 0; i < tringulation.Length; ++i)
        //    {
        //        if (Geometry.OnSameSide(interpol[i], interpol[i + 1], tringulation[i], direction))
        //        {   // notwendige und hinreichende Bedingung für eine tangente. Für die Eckpunkte ggf kritisch
        //            // erstmal als Bisektion implementiert. Man könnte auch einen Ellipsenbogen durch die beiden
        //            // Punkte und Richtungen legen und die Position der Tangente nehmen...
        //            double sparam = interparam[i];
        //            double eparam = interparam[i + 1];
        //            GeoVector2D sdir = interdir[i];
        //            GeoVector2D edir = interdir[i + 1];
        //            GeoPoint2D spoint = interpol[i];
        //            GeoPoint2D epoint = interpol[i + 1];
        //            GeoVector2D tdir = direction;
        //            double sz = sdir.x * tdir.y - sdir.y * tdir.x;
        //            double ez = edir.x * tdir.y - edir.y * tdir.x;
        //            // sz und ez sind die ZKomponente des Vektorproduktes, d.h. der sin des Winkels
        //            // zwischen der angenäherten tangente und der NURBS Kurve. Uns interessiert nur das Vorzeichen
        //            GeoPoint2D mpoint;
        //            double mparam;
        //            do
        //            {
        //                mparam = (sparam + eparam) / 2.0;
        //                GeoVector2D mdir;
        //                PointDirAt(mparam, out mpoint, out mdir);
        //                double mz = mdir.x * tdir.y - mdir.y * tdir.x;
        //                if ((mz < 0 && sz < 0) || (mz >= 0 && sz >= 0))
        //                {
        //                    sz = mz;
        //                    sparam = mparam;
        //                }
        //                else
        //                {
        //                    ez = mz;
        //                    eparam = mparam;
        //                }
        //            }
        //            while (Math.Abs(eparam - sparam) > parameterEpsilon);
        //            res.Add((mparam - startParam) / (endParam - startParam));
        //            // war vorher einfach "mparam", es sollte aber der normierte Parameter geliefert werden
        //        }
        //    }
        //    return res.ToArray();
        //}

        /// <inheritdoc/>
        public override GeoPoint2DWithParameter[] Intersect(GeoPoint2D StartPoint, GeoPoint2D EndPoint)
        {
            return Intersect(new Line2D(StartPoint, EndPoint));
        }
        /// <inheritdoc/>
        public override bool IsValidParameter(double par)
        {
            double u = startParam + par * (endParam - startParam);
            return u >= knots[0] && u <= knots[knots.Length - 1];
        }
        /// <summary>
        /// Point, first and second derivative of the curve. NOTE: <paramref name="param"/> is the spline's knot parameter,
        /// not the normalized parameter 0..1. <paramref name="dir1"/> and <paramref name="dir2"/> are not normalized
        /// (<paramref name="dir2"/> may be the null vector).
        /// </summary>
        /// <param name="param">Knot parameter, between the first and the last knot</param>
        /// <param name="point">The point on the curve</param>
        /// <param name="dir1">The first derivative at that point</param>
        /// <param name="dir2">The second derivative at that point</param>
        private void PointDirAt2(double param, out GeoPoint2D point, out GeoVector2D dir1, out GeoVector2D dir2)
        {
            if (nubs != null)
            {
                GeoPoint2D ndir1, ndir2;
                nubs.CurveDeriv2(param, out point, out ndir1, out ndir2);
                dir1 = ndir1.ToVector();
                dir2 = ndir2.ToVector();
            }
            else
            {
                GeoPoint2DH npoint, ndir1, ndir2;
                nurbs.CurveDeriv2(param, out npoint, out ndir1, out ndir2);
                point = npoint;
                dir1 = (GeoVector2D)ndir1;
                dir2 = (GeoVector2D)ndir2;
            }
        }
        /// <inheritdoc/>
        public override IGeoObject MakeGeoObject(Plane p)
        {
            BSpline bsp = BSpline.Construct();
            GeoPoint[] p3d = new GeoPoint[poles.Length];
            for (int i = 0; i < poles.Length; ++i)
            {
                p3d[i] = p.ToGlobal(poles[i]);
            }
            bsp.SetData(this.degree, p3d, weights, knots, multiplicities, periodic, startParam, endParam);
            return bsp;
        }
        /// <summary>
        /// Finds the foot point of <paramref name="p"/> on this spline between the two (knot) parameters without a
        /// triangulation: Newton iterations on the squared distance, safeguarded by bisection of the interval.
        /// </summary>
        /// <param name="p">the point</param>
        /// <param name="uMin">lower bound of the parameter interval</param>
        /// <param name="uMax">upper bound of the parameter interval</param>
        /// <param name="uFoot">the parameter of the foot point</param>
        /// <param name="maxIter">maximum number of iterations</param>
        /// <param name="tolU">tolerance of the parameter</param>
        /// <param name="tolG">tolerance of the derivative of the squared distance</param>
        /// <returns>true (the last iterate is returned when the iteration does not converge)</returns>
        public bool TryFindFootPoint(GeoPoint2D p, double uMin, double uMax, out double uFoot, int maxIter = 20, double tolU = 1e-12, double tolG = 1e-12)
        {
            double u = 0.5 * (uMin + uMax);

            double Phi(double uu)
            {
                GeoPoint2D cp = PointAtParam(uu);
                GeoVector2D r = cp - p;
                return 0.5 * (r.x * r.x + r.y * r.y);
            }

            double Grad(double uu)
            {
                GeoVector2D d1;
                GeoPoint2D cp;
                if (nubs != null)
                {
                    GeoPoint2D pnt, dir;
                    nubs.CurveDeriv1(uu, out pnt, out dir);
                    d1 = dir.ToVector();
                    cp = pnt;
                }
                else
                {
                    GeoPoint2DH pnth, dirh;
                    nurbs.CurveDeriv1(uu, out pnth, out dirh);
                    d1 = dirh;
                    cp = pnth;
                }
                GeoVector2D r = cp - p;
                return r.x * d1.x + r.y * d1.y;
            }

            double Hess(double uu)
            {
                PointDirAt2(uu, out GeoPoint2D cp, out GeoVector2D d1, out GeoVector2D d2);
                GeoVector2D r = cp - p;
                return d1.x * d1.x + d1.y * d1.y + r.x * d2.x + r.y * d2.y;
            }

            for (int i = 0; i < maxIter; i++)
            {
                double g = Grad(u);
                if (Math.Abs(g) < tolG)
                {
                    uFoot = u;
                    return true;
                }

                double h = Hess(u);

                double uNew;
                if (Math.Abs(h) < 1e-18)
                {
                    // the second derivative is too small: use the middle of the (narrowed) interval
                    uNew = 0.5 * (uMin + uMax);
                }
                else
                {
                    uNew = u - g / h;
                }

                // never leave the known interval
                if (uNew <= uMin || uNew >= uMax || double.IsNaN(uNew))
                {
                    uNew = 0.5 * (uMin + uMax);
                }

                // narrow the interval by the sign of phi'(u)
                if (g > 0.0)
                    uMax = u;
                else
                    uMin = u;

                if (Math.Abs(uNew - u) < tolU)
                {
                    uFoot = uNew;
                    return true;
                }

                // only accept the step when phi decreases
                if (Phi(uNew) > Phi(u))
                {
                    uNew = 0.5 * (uMin + uMax);
                }

                u = uNew;
            }

            uFoot = u;
            return true;
        }
        /// <inheritdoc/>
        public override bool TryPointDeriv2At(double position, out GeoPoint2D point, out GeoVector2D deriv1, out GeoVector2D deriv2)
        {
            double param = startParam + position * (endParam - startParam);
            // The nurbs routines differentiate by the knot parameter, this method by the normalized
            // position, the way <see cref="DirectionAt"/> does. Chain rule: the first derivative scales
            // with the length of the knot range, the second with its square. A knot range of 0 to 1 makes
            // that factor 1, which is why the splines this library builds itself never showed the error -
            // only those that arrive with a knot vector of their own, from STEP or DXF.
            double toPosition = endParam - startParam;
            if (nubs != null)
            {
                GeoPoint2D ndir1, ndir2;
                nubs.CurveDeriv2(param, out point, out ndir1, out ndir2);
                deriv1 = toPosition * ndir1.ToVector();
                deriv2 = (toPosition * toPosition) * ndir2.ToVector();
            }
            else
            {
                GeoPoint2DH npoint, ndir1, ndir2;
                nurbs.CurveDeriv2(param, out npoint, out ndir1, out ndir2);
                point = npoint;
                deriv1 = toPosition * (GeoVector2D)ndir1;
                deriv2 = (toPosition * toPosition) * (GeoVector2D)ndir2;
            }
            return true;
        }
        /// <summary>
        /// Overrides <see cref="CADability.Curve2D.GeneralCurve2D.GetInflectionPoints"/>.
        /// <para>
        /// The points where the curvature changes its sign, found without iteration: on a knot span the curve is a
        /// polynomial of degree p, so the curvature numerator w = x'y'' - y'x'' is a polynomial too. Its leading terms
        /// cancel, which leaves the degree 2p-4. For a rational curve the numerator is taken as W^3*w = det(H, H', H''),
        /// H the homogeneous curve, a polynomial of degree 3p-6 (W > 0, so the sign is the same). Sampling it at
        /// degree+1 interior points of the span determines it exactly, and its roots are computed directly: in closed
        /// form up to degree 2 (the non-rational cubic, by far the most frequent case), with a polynomial root finder
        /// above. Quadratic and conic splines have no inflection points at all.
        /// </para>
        /// <para>
        /// A root is an inflection point only if the sign really changes there, so double roots are skipped. A sign
        /// change across a knot, where the curve may be only C1, is reported at the knot. Spans of zero curvature
        /// (straight pieces) are passed over, the change is reported where the curvature becomes non zero again.
        /// </para>
        /// </summary>
        /// <returns>the normalized positions (0..1) of the inflection points, ascending</returns>
        public override double[] GetInflectionPoints()
        {
            bool rational = nurbs != null && !HasEqualWeights();
            int wdegree = rational ? 3 * degree - 6 : 2 * degree - 4;
            if (wdegree <= 0) return new double[0];

            double umin = Math.Min(startParam, endParam), umax = Math.Max(startParam, endParam);
            List<double> inflections = new List<double>();
            int lastSign = 0; // the last non zero sign of the curvature, carried over knots and straight spans
            double[] roots = new double[wdegree];
            for (int i = 0; i < knots.Length - 1; ++i)
            {
                double u1 = Math.Max(knots[i], umin);
                double u2 = Math.Min(knots[i + 1], umax);
                if (u2 <= u1) continue;
                // the span is mapped to t in [-1, 1]
                double mid = (u1 + u2) / 2.0, half = (u2 - u1) / 2.0;
                double[] coeff; // monomial coefficients of the curvature numerator in t, constant term first
                double zero; // values up to this magnitude count as zero
                if (wdegree == 2)
                {   // non-rational cubic: sample at t = -c, 0, c (the three Chebyshev nodes) and interpolate the quadratic
                    const double c = 0.86602540378443865; // sqrt(3)/2
                    double wm = CurvatureNumerator(mid - c * half, false, out double sm);
                    double w0 = CurvatureNumerator(mid, false, out double s0);
                    double wp = CurvatureNumerator(mid + c * half, false, out double sp);
                    coeff = new double[] { w0, (wp - wm) / (2.0 * c), (wp + wm - 2.0 * w0) / (2.0 * c * c) };
                    zero = 1e-10 * Math.Max(s0, Math.Max(sm, sp));
                }
                else coeff = CurvatureNumeratorPolynomial(mid, half, wdegree, rational, out zero);

                int nroots = PolynomialRootsInOpenInterval(coeff, zero, roots);
                // check the sign on each piece between the knots and the roots, report where it changes
                double tprev = -1.0;
                for (int k = 0; k <= nroots; ++k)
                {
                    double tnext = (k < nroots) ? roots[k] : 1.0;
                    int sign = SignWithTolerance(EvaluatePolynomial(coeff, (tprev + tnext) / 2.0), zero);
                    if (sign != 0)
                    {
                        if (lastSign != 0 && sign != lastSign) inflections.Add(mid + half * tprev); // at a root or at the knot
                        lastSign = sign;
                    }
                    tprev = tnext;
                }
            }
            for (int i = 0; i < inflections.Count; ++i) inflections[i] = (inflections[i] - startParam) / (endParam - startParam);
            // At a corner the curvature numerator may change its sign as well. That is no inflection point, and as a
            // base point of the triangulation it would have no direction or the one of a single side.
            List<double> singularPositions = CornerKnots().ConvertAll(u => (u - startParam) / (endParam - startParam));
            inflections.RemoveAll(position => singularPositions.Exists(s => Math.Abs(s - position) < 1e-6));
            inflections.Sort();
            return inflections.ToArray();
        }
        /// <summary>
        /// True, if all weights are the same, i.e. the rational spline is in fact a polynomial one.
        /// </summary>
        private bool HasEqualWeights()
        {
            if (weights == null) return true;
            for (int i = 1; i < weights.Length; ++i)
            {
                if (Math.Abs(weights[i] - weights[0]) > 1e-12 * Math.Abs(weights[0])) return false;
            }
            return true;
        }
        /// <summary>
        /// The numerator of the curvature at the knot parameter <paramref name="u"/>: x'y'' - y'x'', for a rational curve
        /// multiplied by W^3. <paramref name="scale"/> is the magnitude the value is to be compared with, |C'|*|C''|
        /// (times W^3), so that numerical noise on straight pieces can be told from a true sign.
        /// </summary>
        private double CurvatureNumerator(double u, bool rational, out double scale)
        {
            GeoVector2D d1, d2;
            double w3 = 1.0;
            if (nubs != null)
            {
                nubs.CurveDeriv2(u, out GeoPoint2D p, out GeoPoint2D n1, out GeoPoint2D n2);
                d1 = n1.ToVector();
                d2 = n2.ToVector();
            }
            else
            {
                nurbs.CurveDeriv2(u, out GeoPoint2DH p, out GeoPoint2DH n1, out GeoPoint2DH n2);
                d1 = n1;
                d2 = n2;
                if (rational) w3 = p.w * p.w * p.w;
            }
            scale = Math.Abs(w3) * d1.Length * d2.Length;
            return w3 * (d1.x * d2.y - d1.y * d2.x);
        }
        /// <summary>
        /// The curvature numerator on the span mid +- half as a polynomial of degree <paramref name="n"/> in t (u = mid + t*half),
        /// monomial coefficients, constant term first. It is sampled at the n+1 Chebyshev nodes, which are interior points,
        /// so a knot at the span boundary, where the curve may switch to another polynomial, is never evaluated.
        /// </summary>
        private double[] CurvatureNumeratorPolynomial(double mid, double half, int n, bool rational, out double zero)
        {
            int m = n + 1;
            double[] values = new double[m];
            double[] theta = new double[m];
            double scale = 0.0;
            for (int k = 0; k < m; ++k)
            {
                theta[k] = Math.PI * (2 * k + 1) / (2 * m);
                values[k] = CurvatureNumerator(mid + half * Math.Cos(theta[k]), rational, out double s);
                scale = Math.Max(scale, s);
            }
            zero = 1e-10 * scale;
            // Chebyshev coefficients by the discrete cosine transform, then converted to the monomial basis
            double[] coeff = new double[m];
            double[] tprev = new double[m], tcur = new double[m], tnext = new double[m];
            tprev[0] = 1.0; // T0
            tcur[1] = 1.0; // T1
            for (int j = 0; j < m; ++j)
            {
                double cj = 0.0;
                for (int k = 0; k < m; ++k) cj += values[k] * Math.Cos(j * theta[k]);
                cj *= (j == 0 ? 1.0 : 2.0) / m;
                double[] tj = (j == 0) ? tprev : tcur;
                for (int l = 0; l <= j; ++l) coeff[l] += cj * tj[l];
                if (j >= 1)
                {   // T(j+1) = 2t*T(j) - T(j-1)
                    for (int l = 0; l < m; ++l) tnext[l] = (l > 0 ? 2.0 * tcur[l - 1] : 0.0) - tprev[l];
                    double[] tmp = tprev; tprev = tcur; tcur = tnext; tnext = tmp;
                }
            }
            return coeff;
        }
        /// <summary>
        /// The real roots of the polynomial <paramref name="coeff"/> (constant term first) in the open interval (-1, 1),
        /// ascending, written to <paramref name="roots"/>. Returns their number. Leading coefficients that are
        /// negligible against the polynomial's magnitude on [-1, 1] are dropped before solving.
        /// </summary>
        private static int PolynomialRootsInOpenInterval(double[] coeff, double zero, double[] roots)
        {
            double size = 0.0;
            for (int i = 0; i < coeff.Length; ++i) size += Math.Abs(coeff[i]); // bounds |p(t)| on [-1, 1]
            if (size <= zero) return 0; // vanishing curvature: no roots, the caller sees no sign
            int n = coeff.Length - 1;
            while (n > 0 && Math.Abs(coeff[n]) <= 1e-14 * size) --n;
            List<double> found = new List<double>(n);
            if (n == 1) found.Add(-coeff[0] / coeff[1]);
            else if (n == 2)
            {
                double a = coeff[2], b = coeff[1], c = coeff[0];
                double disc = b * b - 4.0 * a * c;
                if (disc > 0.0)
                {   // the numerically stable form, no cancellation of b and the root of the discriminant
                    double q = -0.5 * (b + Math.Sign(b == 0.0 ? 1.0 : b) * Math.Sqrt(disc));
                    found.Add(q / a);
                    if (q != 0.0) found.Add(c / q);
                }
            }
            else if (n > 2)
            {
                double[] highestFirst = new double[n + 1];
                for (int i = 0; i <= n; ++i) highestFirst[i] = coeff[n - i];
                found.AddRange(RealPolynomialRootFinder.FindRoots(highestFirst));
            }
            int cnt = 0;
            foreach (double t in found)
            {
                if (t > -1.0 && t < 1.0 && cnt < roots.Length) roots[cnt++] = t;
            }
            Array.Sort(roots, 0, cnt);
            return cnt;
        }
        private static double EvaluatePolynomial(double[] coeff, double t)
        {
            double res = 0.0;
            for (int i = coeff.Length - 1; i >= 0; --i) res = res * t + coeff[i];
            return res;
        }
        private static int SignWithTolerance(double val, double zero)
        {
            if (val > zero) return 1;
            if (val < -zero) return -1;
            return 0;
        }
        /// <inheritdoc/>
        /// <remarks>
        /// Always integrated (see <see cref="IntegratedArea"/>), no longer taken in closed form from
        /// <see cref="ExplicitPCurve2D"/>. Its polynomials are written in the global knot parameter, so on
        /// a short knot span far from zero their coefficients grow with the inverse fifth power of the span
        /// width (for a quintic) and cancel each other only in exact arithmetic. In doubles a span of width
        /// 1e-3 next to u = 1 cost 1.5 percent of the area, and one of width 5e-7 - as reversing a spline
        /// with a short first span produces - turned a contour of a few square decimetres into 4.8e33. The
        /// plausibility check against a chord polygon could not catch it: the polygon was evaluated through
        /// the same polynomials and came out just as wrong. The integration evaluates the NURBS itself and
        /// is exact for a polynomial curve, so nothing is lost by taking it always.
        /// </remarks>
        public override double GetArea()
        {
            return IntegratedArea();
        }

        /// <summary>
        /// Overrides <see cref="CADability.Curve2D.GeneralCurve2D.GetAreaFromPoint (GeoPoint2D)"/>.
        /// <para>
        /// Derived from <see cref="GetArea"/> in closed form instead of going through the base class, which
        /// would take the area of an arc approximation. Written out, the reference point enters the
        /// integrand only linearly and its contribution telescopes to the end points:
        /// <c>A(p) = A(0) - (p.x*(ey-sy) - p.y*(ex-sx)) / 2</c>. For a CLOSED curve the shift vanishes,
        /// which is the statement that an enclosed area does not depend on where it is seen from.
        /// </para>
        /// </summary>
        public override double GetAreaFromPoint(GeoPoint2D p)
        {
            GeoPoint2D sp = StartPoint, ep = EndPoint;
            return GetArea() - (p.x * (ep.y - sp.y) - p.y * (ep.x - sp.x)) / 2.0;
        }

        #region the swept area, integrated instead of approximated

        /// <summary>Abscissae and weights of the eight point Gauss-Legendre rule on [-1, 1].</summary>
        private static readonly double[] gaussAbscissae = {
            -0.9602898564975363, -0.7966664774136267, -0.5255324099163290, -0.1834346424956498,
             0.1834346424956498,  0.5255324099163290,  0.7966664774136267,  0.9602898564975363 };
        private static readonly double[] gaussWeights = {
            0.1012285362903763, 0.2223810344533745, 0.3137066458778873, 0.3626837833783620,
            0.3626837833783620, 0.3137066458778873, 0.2223810344533745, 0.1012285362903763 };

        /// <summary>Panels per knot span the integrations start at and must not exceed.</summary>
        private const int minAreaPanels = 1;
        private const int maxAreaPanels = 64;

        /// <summary>
        /// The signed area this curve sweeps out as seen from the origin: the integral of
        /// <c>(x*y' - y*x') / 2</c> over the parameter interval. That is exactly what
        /// <see cref="Line2D.GetArea"/> and <see cref="Arc2D.GetArea"/> return in closed form, so
        /// <see cref="Shapes.Border.Area"/>, which sums its segments, keeps its meaning.
        /// <para>
        /// This is the route <see cref="GetArea"/> takes for every curve. A RATIONAL curve, where
        /// <see cref="ExplicitPCurve2D.Area()"/> has no closed form and returns zero, and a curve whose
        /// closed form area failed a plausibility check used to fall through to the base class, which takes
        /// the area of <c>Approximate(false, 0.0)</c>
        /// - an arc approximation with no defined accuracy. Measured against a reference integration that
        /// costs a rational ellipse up to five percent of its area and a plain cubic spline through five
        /// points nearly fourteen percent. The error does not stay in 2d: a planar face contributes
        /// <c>1/3*d*A</c> to the volume of a solid, with d the distance of its plane from the origin, so ONE
        /// area error produces DIFFERENT volume errors at different positions.
        /// </para>
        /// <para>
        /// Composite Gauss-Legendre with panel doubling, the panels placed inside the knot spans (see
        /// <see cref="NormalizedSpanBoundaries"/>). Eight points integrate a polynomial of degree 15
        /// exactly, so the first pass is already right wherever the curve is polynomial and the second one
        /// only confirms it; a rational curve converges geometrically.
        /// </para>
        /// <para>
        /// This uses <see cref="DirectionAt"/> as the derivative of <see cref="PointAt"/>, which for this
        /// class it is. That is NOT true of every ICurve2D - <see cref="CADability.ProjectedCurve"/> takes its
        /// point from an approximating spline and its direction from the exact projection, and the two
        /// disagree by tens of percent - which is why this integration lives here and not in
        /// <see cref="GeneralCurve2D"/>.
        /// </para>
        /// </summary>
        private double IntegratedArea()
        {
            double magnitude;
            double previous = AreaOverPanels(minAreaPanels, out magnitude);
            for (int panels = minAreaPanels * 2; panels <= maxAreaPanels; panels *= 2)
            {
                double current = AreaOverPanels(panels, out magnitude);
                if (Math.Abs(current - previous) <= 1e-12 * magnitude) return current;
                previous = current;
            }
            return previous;
        }

        /// <summary>Panels per knot span the arc length integration starts at and must not exceed.</summary>
        private const int minLengthPanels = 1;
        private const int maxLengthPanels = 16;

        /// <summary>
        /// The arc length of this curve, the integral of |C'(u)| over the parameter interval.
        /// <para>
        /// <see cref="Length"/> used to build <c>Approximate(true, -poles.Length)</c> and measure THAT, so
        /// it returned the length of a chain of arcs fitted to the curve rather than the length of the
        /// curve, and it came out short: a cubic spline through five points measured 22.15 against a true
        /// 23.77, nearly seven percent.
        /// </para>
        /// <para>
        /// Same rule as <see cref="IntegratedArea"/>, but |C'(u)| carries a square root, so unlike the area
        /// integrand it is not a polynomial and the rule has to converge rather than terminate. That makes
        /// the placement of the panels inside the knot spans essential rather than merely tidy - see
        /// <see cref="NormalizedSpanBoundaries"/> for what it costs otherwise.
        /// </para>
        /// <para>
        /// Like <see cref="IntegratedArea"/> this relies on <see cref="DirectionAt"/> being the derivative
        /// of <see cref="PointAt"/>, which holds for this class but not for every ICurve2D, so it lives
        /// here rather than in <see cref="GeneralCurve2D"/>.
        /// </para>
        /// </summary>
        private double IntegratedLength()
        {
            EnsureLengthTable();
            return cumulativeLength[cumulativeLength.Length - 1];
        }

        /// <summary>
        /// Builds the table of arc lengths at the knots, once. <see cref="Length"/> is its last entry and
        /// <see cref="PositionAtLength"/> looks up the right span in it instead of integrating the whole
        /// curve per iteration.
        /// </summary>
        private void EnsureLengthTable()
        {
            if (cumulativeLength != null) return;
            spanBoundaries = NormalizedSpanBoundaries();
            double[] cumulative = new double[spanBoundaries.Length];
            for (int i = 1; i < spanBoundaries.Length; i++)
            {
                cumulative[i] = cumulative[i - 1] + LengthWithinSpan(spanBoundaries[i - 1], spanBoundaries[i]);
            }
            cumulativeLength = cumulative;
        }

        /// <summary>
        /// The arc length of a piece that lies inside ONE knot span, where the curve is a single
        /// polynomial or a quotient of two and the rule converges geometrically.
        /// </summary>
        private double LengthWithinSpan(double from, double to)
        {
            if (!(to > from)) return 0.0;
            double previous = GaussLength(from, to, minLengthPanels);
            for (int panels = minLengthPanels * 2; panels <= maxLengthPanels; panels *= 2)
            {
                double current = GaussLength(from, to, panels);
                if (Math.Abs(current - previous) <= 1e-13 * Math.Abs(current)) return current;
                previous = current;
            }
            return previous;
        }

        /// <summary>Composite Gauss-Legendre over [from, to] with a fixed number of panels.</summary>
        private double GaussLength(double from, double to, int panels)
        {
            double sum = 0.0;
            double h = (to - from) / panels;
            for (int i = 0; i < panels; i++)
            {
                double middle = from + (i + 0.5) * h;
                for (int k = 0; k < gaussAbscissae.Length; k++)
                {
                    sum += 0.5 * h * gaussWeights[k] * DirectionAt(middle + 0.5 * h * gaussAbscissae[k]).Length;
                }
            }
            return sum;
        }

        /// <summary>
        /// Overrides <see cref="CADability.Curve2D.GeneralCurve2D.PositionAtLength (double)"/>.
        /// <para>
        /// The base class answers <c>position / Length</c>, which assumes the curve is parameterized
        /// proportionally to its arc length. A line and an arc are; a spline is not. On a cubic spline
        /// through five points that assumption is off by eleven percent of the length, no matter how
        /// exactly Length itself is known - a measurement with the true arc length confirms the same
        /// eleven percent. Here the arc length integral is inverted instead.
        /// </para>
        /// </summary>
        /// <param name="position">the arc length measured from the start point</param>
        /// <returns>the parameter of the point at that arc length, clamped to 0...1</returns>
        public override double PositionAtLength(double position)
        {
            EnsureLengthTable();
            double total = cumulativeLength[cumulativeLength.Length - 1];
            if (!(total > 0.0)) return 0.0;
            if (position <= 0.0) return 0.0;
            if (position >= total) return 1.0;

            // Which knot span does that arc length fall into? The table is monotone.
            int span = 0;
            while (span < cumulativeLength.Length - 2 && cumulativeLength[span + 1] <= position) span++;
            double spanStart = spanBoundaries[span];
            double low = spanStart, high = spanBoundaries[span + 1];
            double remaining = position - cumulativeLength[span]; // measured from spanStart, which stays put
            double spanLength = cumulativeLength[span + 1] - cumulativeLength[span];
            if (!(spanLength > 0.0)) return spanStart;

            // Inside the span the arc length grows strictly monotonically with the parameter, so bisect -
            // and take a Newton step whenever it stays inside the bracket, since the derivative of the arc
            // length is just |C'(u)| and comes for free. Integrating from spanStart with the same adaptive
            // routine that filled the table keeps the residual consistent with it; inside one span that
            // routine settles after a panel or two.
            double u = spanStart + (high - spanStart) * (remaining / spanLength); // proportional start value
            for (int i = 0; i < 30; i++)
            {
                double residual = LengthWithinSpan(spanStart, u) - remaining;
                if (Math.Abs(residual) <= 1e-12 * total) return u;
                if (residual > 0.0) high = u; else low = u;
                if (high - low < 1e-15) return u;

                double derivative = DirectionAt(u).Length;
                double next = derivative > 1e-30 ? u - residual / derivative : double.NaN;
                if (double.IsNaN(next) || next <= low || next >= high) next = 0.5 * (low + high);
                u = next;
            }
            return u;
        }

        /// <summary>
        /// The knots in the normalized parameter space of <see cref="PointAt"/>, that is 0...1, with 0 and
        /// 1 as the first and last entry and multiple knots collapsed.
        /// <para>
        /// Integration panels must not straddle a knot. Only INSIDE a span is the curve a single
        /// polynomial (or a quotient of two), and only there does an eight point Gauss rule integrate it
        /// exactly or converge geometrically. Across a knot the integrand has a kink and convergence
        /// collapses to that of a general non smooth function: measured on a spline through 60 points,
        /// uniform panels were still a relative 6e-9 away from the arc length at 4096 panels, which is
        /// 32768 evaluations of the curve, while spanwise panels reach the same accuracy with two.
        /// </para>
        /// </summary>
        private double[] NormalizedSpanBoundaries()
        {
            double range = endParam - startParam;
            List<double> res = new List<double>(knots.Length + 2);
            res.Add(0.0);
            if (range > 0.0)
            {
                for (int i = 0; i < knots.Length; i++)
                {
                    double t = (knots[i] - startParam) / range;
                    if (t > res[res.Count - 1] + 1e-12 && t < 1.0 - 1e-12) res.Add(t);
                }
            }
            res.Add(1.0);
            return res.ToArray();
        }

        /// <summary>
        /// One pass of <see cref="IntegratedArea"/> with <paramref name="panelsPerSpan"/> panels inside
        /// every knot span. <paramref name="magnitude"/> returns the sum of the absolute contributions,
        /// the scale the convergence is measured against - an area near zero by cancellation must not be
        /// asked for more precision than the terms it cancels between carry.
        /// </summary>
        private double AreaOverPanels(int panelsPerSpan, out double magnitude)
        {
            double sum = 0.0;
            magnitude = 0.0;
            double[] spans = NormalizedSpanBoundaries();
            for (int span = 0; span < spans.Length - 1; span++)
            {
                double h = (spans[span + 1] - spans[span]) / panelsPerSpan;
                for (int i = 0; i < panelsPerSpan; i++)
                {
                    double middle = spans[span] + (i + 0.5) * h;
                    for (int k = 0; k < gaussAbscissae.Length; k++)
                    {
                        double position = middle + 0.5 * h * gaussAbscissae[k];
                        GeoPoint2D p = PointAt(position);
                        GeoVector2D d = DirectionAt(position);
                        double term = 0.25 * h * gaussWeights[k] * (p.x * d.y - p.y * d.x);
                        sum += term;
                        magnitude += Math.Abs(term);
                    }
                }
            }
            return sum;
        }

        #endregion
        #endregion
        #region IQuadTreeInsertable Members

        /// <inheritdoc/>
        public override BoundingRect GetExtent()
        {
            if (nubs == null && nurbs == null) Init(); // this is sometimes the case when a file is read
            return base.GetExtent();
        }

        private double FindVMax(double par1, double par2, double max)
        {   // horizontale Tangente suchen
            GeoPoint2D pleft, pright;
            GeoVector2D vleft, vright;
            PointDirAt(par1, out pleft, out vleft);
            PointDirAt(par2, out pright, out vright);
            if (vleft.y < 0) return max;
            if (vright.y > 0) return max; // sollte es nicht geben
            int counter = 0;
            do
            {
                ++counter;
                GeoPoint2D pmiddle;
                GeoVector2D vmiddle;
                double parm = (par1 + par2) / 2.0;
                PointDirAt(parm, out pmiddle, out vmiddle);
                if (vmiddle.y > 0.0) par1 = parm;
                else par2 = parm;
                if (Math.Abs(par2 - par1) < parameterEpsilon || counter > 30) return pmiddle.y;
            }
            while (true);
        }
        private double FindVMin(double par1, double par2, double min)
        {   // horizontale Tangente suchen
            GeoPoint2D pleft, pright;
            GeoVector2D vleft, vright;
            PointDirAt(par1, out pleft, out vleft);
            PointDirAt(par2, out pright, out vright);
            if (vleft.y > 0) return min;
            if (vright.y < 0) return min; // sollte es nicht geben
            int counter = 0;
            do
            {
                ++counter;
                GeoPoint2D pmiddle;
                GeoVector2D vmiddle;
                double parm = (par1 + par2) / 2.0;
                PointDirAt(parm, out pmiddle, out vmiddle);
                if (vmiddle.y < 0.0) par1 = parm;
                else par2 = parm;
                if (Math.Abs(par2 - par1) < parameterEpsilon || counter > 30) return pmiddle.y;
            }
            while (true);
        }
        private double FindHMax(double par1, double par2, double max)
        {   // vertikale Tangente suchen
            GeoPoint2D pleft, pright;
            GeoVector2D vleft, vright;
            PointDirAt(par1, out pleft, out vleft);
            PointDirAt(par2, out pright, out vright);
            if (vleft.x < 0) return max;
            if (vright.x > 0) return max; // sollte es nicht geben
            int counter = 0;
            do
            {
                ++counter;
                GeoPoint2D pmiddle;
                GeoVector2D vmiddle;
                double parm = (par1 + par2) / 2.0;
                PointDirAt(parm, out pmiddle, out vmiddle);
                if (vmiddle.x > 0.0) par1 = parm;
                else par2 = parm;
                if (Math.Abs(par2 - par1) < parameterEpsilon || counter > 30) return pmiddle.x;
            }
            while (true);
        }
        private double FindHMin(double par1, double par2, double min)
        {   // vertikale Tangente suchen
            GeoPoint2D pleft, pright;
            GeoVector2D vleft, vright;
            PointDirAt(par1, out pleft, out vleft);
            PointDirAt(par2, out pright, out vright);
            if (vleft.x > 0) return min;
            if (vright.x < 0) return min; // sollte es nicht geben
            int counter = 0;
            do
            {
                ++counter;
                GeoPoint2D pmiddle;
                GeoVector2D vmiddle;
                double parm = (par1 + par2) / 2.0;
                PointDirAt(parm, out pmiddle, out vmiddle);
                if (vmiddle.x < 0.0) par1 = parm;
                else par2 = parm;
                if (Math.Abs(par2 - par1) < parameterEpsilon || counter > 30) return pmiddle.x;
            }
            while (true);
        }

        private bool TringleHitTest(ref ClipRect clr, GeoPoint2D p1, GeoPoint2D pm, GeoPoint2D p2, GeoVector2D v1, GeoVector2D v2, double sp, double ep)
        {   // überprüft ob clr die Kurve in dem gegebenen Dreieck berührt
            if (Precision.IsEqual(p1, p2)) return false; // eigentlich sollten keine doppelten punkte vorkommen, das muss noch überprüft werden
            bool hitBasis = clr.LineHitTest(p1, p2);
            bool hitSide1 = clr.LineHitTest(p1, pm);
            bool hitSide2 = clr.LineHitTest(pm, p2);
            // wenn die Basis und eine Seite berührt wurde, dann wird auch die Kurve berührt
            if (hitBasis && (hitSide1 || hitSide2)) return true;
            if (!hitBasis && !hitSide1 && !hitSide2)
            {
                // wenn keine Seite berührt wurde, dann ist die Frage Rechteck drin oder nicht?
                // wenn man auf den Seiten um das Dreieck geht und der Mittelpunkt des rechtecks ist immer links oder immer
                // rechts, dann liegt das Rechteck im Dreieck
                // wenn einer der beiden Vektoren der Nullvektor ist, dann nähern wir uns hier einer singulären Stelle
                // und die gilt (vorläufig) als nicht getroffen, wenn nicht die Basislinie und eine der Dreiecksseiten
                // getroffen wurde
                if (Precision.IsNullVector(v1) || Precision.IsNullVector(v2)) return false;
                GeoPoint2D center = clr.Center;
                bool l1 = Geometry.OnLeftSide(center, p1, v1);
                bool l2 = Geometry.OnLeftSide(center, pm, v2);
                if (l1 != l2) return false; // garantiert draußen
                bool l3 = Geometry.OnLeftSide(center, p2, p1 - p2);
                if (l3 != l1) return false; // garantiert draußen
                // der Punkt liegt bezüglich der Dreieckseiten immer auf der selben Seite: also ist er drinnen
                // dass das Rechteck ganz im Dreieck liegt bedeutet aber nicht, dass es auch die Kurve berührt
                // es gibt insbesondere diese klitzekleinen Rechtecke, die bei der Border dazu verwendet werden
                // zu testen ob ein Punkt auf der Kurve liegt, und die sind oft im Dreieck, aber nicht auf der Kurve.
                // also nicht: return true;
            }
            // Hier ist noch offen ob berührt oder nicht, denn die Basislinie wurde nicht getroffen, wohl aber eine Seite,
            // oder das Rechteck liegt ganz im Dreieck.
            // Also Dreieck unterteilen:
            double mp = (sp + ep) / 2.0;
            GeoPoint2D pm1, pm2, pmm;
            GeoVector2D vm;
            try
            {
                SubTriangle(p1, p2, v1, v2, mp, out pm1, out pm2, out pmm, out vm);
                if (TringleHitTest(ref clr, p1, pm1, pmm, v1, vm, sp, mp)) return true;
                if (TringleHitTest(ref clr, pmm, pm2, p2, vm, v2, mp, ep)) return true;
            }
            catch (BSplineException) { }
            return false;
        }

        private void SubTriangle(GeoPoint2D p1, GeoPoint2D p2, GeoVector2D v1, GeoVector2D v2, double mp, out GeoPoint2D pm1, out GeoPoint2D pm2, out GeoPoint2D pmm, out GeoVector2D vm)
        {
            PointDirAt(mp, out pmm, out vm);
            if (!Geometry.IntersectLL(p1, v1, pmm, vm, out pm1)) throw new BSplineException("internal");
            if (!Geometry.IntersectLL(pmm, vm, p2, v2, out pm2)) throw new BSplineException("internal");
        }

        #endregion
        #region ISerializable Members
        /// <summary>
        /// Constructor required by deserialization
        /// </summary>
        /// <param name="info">SerializationInfo</param>
        /// <param name="context">StreamingContext</param>
        protected BSpline2D(SerializationInfo info, StreamingContext context)
        {
            poles = (GeoPoint2D[])info.GetValue("Poles", typeof(GeoPoint2D[]));
            weights = (double[])info.GetValue("Weights", typeof(double[]));
            knots = (double[])info.GetValue("Knots", typeof(double[]));
            multiplicities = (int[])info.GetValue("Multiplicities", typeof(int[]));
            degree = (int)info.GetValue("Degree", typeof(int));
            periodic = (bool)info.GetValue("Periodic", typeof(bool));
            startParam = (double)info.GetValue("StartParam", typeof(double));
            endParam = (double)info.GetValue("EndParam", typeof(double));
        }
        /// <summary>
        /// Writes the data of this object for the legacy binary serialization (<see cref="System.Runtime.Serialization.ISerializable"/>).
        /// Files are written in the JSON format (<see cref="IJsonSerialize"/>) now; the binary format is still read.
        /// </summary>
        /// <param name="info">receives the data</param>
        /// <param name="context">the destination of the serialization</param>
        public override void GetObjectData(SerializationInfo info, StreamingContext context)
        {
            info.AddValue("Poles", poles, typeof(GeoPoint2D[]));
            info.AddValue("Weights", weights, typeof(double[]));
            info.AddValue("Knots", knots, typeof(double[]));
            info.AddValue("Multiplicities", multiplicities, typeof(int[]));
            info.AddValue("Degree", degree);
            info.AddValue("Periodic", periodic);
            info.AddValue("StartParam", startParam);
            info.AddValue("EndParam", endParam);
        }

        #endregion
        /// <summary>
        /// Tries to replace the spline by a simpler curve that coincides with it within <paramref name="precision"/>: a
        /// <see cref="Line2D"/> when the spline has degree 1 or all poles lie on the line from the start point to the end point, an
        /// <see cref="Arc2D"/> through start, middle and end point, or a <see cref="Circle2D"/> for a closed spline.
        /// </summary>
        /// <param name="precision">the allowed deviation; 0.0 means <see cref="Precision.eps"/></param>
        /// <param name="simpleCurve">the simpler curve, null when there is none</param>
        /// <returns>true if a simpler curve was found</returns>
        public bool GetSimpleCurve(double precision, out ICurve2D simpleCurve)
        {
            if (degree == 1)
            {
                simpleCurve = new Line2D(this.StartPoint, this.EndPoint);
                return true;
            }
            // alle Pole auf einer Linie
            if (precision == 0.0) precision = Precision.eps;
            GeoPoint2D sp = this.StartPoint;
            GeoPoint2D ep = this.EndPoint;
            if ((sp | ep) > precision)
            {
                bool linear = true;
                // alle inneren Pole testen, der erste und letzte sind ja start- und endpunkt
                for (int i = 1; i < poles.Length - 1; i++)
                {
                    if (Math.Abs(Geometry.DistPL(poles[i], sp, ep)) > precision)
                    {
                        linear = false;
                        break;
                    }
                }
                if (linear)
                {
                    simpleCurve = new Line2D(this.StartPoint, this.EndPoint);
                    return true;
                }
            }
            GeoPoint2D middlePoint = PointAt(0.5);
            double d1 = StartPoint | middlePoint;
            double d2 = EndPoint | middlePoint;
            if (Math.Min(d1, d2) / Math.Max(d1, d2) > 0.5)
            {   // Problemfall war ein Spline, der alle Pole an einem Ende sehr nahe beieinander hat und den letzten Pol weit weg.
                // daraus wurde ein Kreisbogen. Deshalb testen, ob der Mittelpunkt auch ungefähr in der Mitte liegt
                Arc2D a2d = Arc2D.From3Points(StartPoint, middlePoint, EndPoint);
                if (a2d != null)
                {
                    bool ok = true;
                    if (a2d.Length > 2 * ((StartPoint | middlePoint) + (middlePoint | EndPoint))) ok = false; // der Kreisbogen kann nicht länger sein als 2* die Länge der Segmente (gilt auch bei Vollkreis)
                    if (Math.Abs(a2d.Sweep) < Math.PI / 10) ok = false; // ein Kreisbogen sollte größer als 10 Grad sein, sonst sind die ungenauigkeiten zu groß
                    if (ok) for (int i = 0; i < 10; i++)
                        {
                            if (a2d.Distance(PointAt(i / 10.0)) > precision) ok = false;
                        }
                    if (ok)
                    {
                        simpleCurve = a2d;
                        return true;
                    }
                }

                if (Precision.Equals(StartPoint, EndPoint))
                {
                    a2d = Arc2D.From3Points(StartPoint, PointAt(1.0 / 3.0), PointAt(2.0 / 3.0));
                    if (a2d != null)
                    {
                        bool ok = true;
                        Circle2D c2d = new Circle2D(a2d.Center, a2d.Radius);
                        for (int i = 0; i < 10; i++)
                        {
                            if (c2d.Distance(PointAt(i / 10.0)) > precision) ok = false;
                        }
                        if (ok)
                        {
                            simpleCurve = c2d;
                            return true;
                        }
                    }
                }
            }

            simpleCurve = null;
            return false;
        }
        //public ICurve2D IsPartOf(double precision, ICurve2D simpleCurve)
        //{
        //    if (simpleCurve.MinDistance(this.StartPoint) > precision) return null;
        //    if (simpleCurve.MinDistance(this.EndPoint) > precision) return null;
        //    if (tringulation == null) MakeTriangulation();
        //    for (int i = 0; i < interpol.Length; i++)
        //    {
        //        if (simpleCurve.MinDistance(interpol[i]) > precision) return null;
        //    }
        //    double ps = simpleCurve.PositionOf(this.StartPoint);
        //    double pe = simpleCurve.PositionOf(this.EndPoint);
        //    if (ps < pe)
        //    {
        //        return simpleCurve.Trim(ps, pe);
        //    }
        //    else
        //    {
        //        ICurve2D res = simpleCurve.Trim(pe, ps);
        //        res.Reverse();
        //        return res;
        //    }
        //}
        /// <inheritdoc/>
        public override string ToString()
        {
            return "BSpline2D: (" + StartPoint.DebugString + ") (" + EndPoint.DebugString + ")";
        }
        #region IDeserializationCallback Members

        void IDeserializationCallback.OnDeserialization(object sender)
        {
            Init();
        }

        #endregion
        #region IDebuggerVisualizer Members

        GeoObjectList IDebuggerVisualizer.GetList()
        {
            GeoObjectList res = new GeoObjectList();
            res.Add(MakeGeoObject(Plane.XYPlane));
            //if (interpol != null)
            //{
            //    ColorDef red = new ColorDef("red", Color.Red);
            //    ColorDef blue = new ColorDef("blue", Color.Blue);
            //    for (int i = 0; i < interpol.Length - 1; ++i)
            //    {
            //        Line l1 = Line.Construct();
            //        l1.StartPoint = new GeoPoint(interpol[i]);
            //        l1.EndPoint = new GeoPoint(interpol[i + 1]);
            //        l1.ColorDef = red;
            //        res.Add(l1);
            //        Line l2 = Line.Construct();
            //        l2.StartPoint = new GeoPoint(interpol[i]);
            //        l2.EndPoint = new GeoPoint(tringulation[i]);
            //        l2.ColorDef = blue;
            //        res.Add(l2);
            //        Line l3 = Line.Construct();
            //        l3.StartPoint = new GeoPoint(interpol[i + 1]);
            //        l3.EndPoint = new GeoPoint(tringulation[i]);
            //        l3.ColorDef = blue;
            //        res.Add(l3);
            //    }
            //}
            return res;
        }
#if DEBUG
        public GeoObjectList DEbugList
        {
            get
            {
                GeoObjectList res = new GeoObjectList(this.MakeGeoObject(Plane.XYPlane));
                return res;
            }
        }
        public double DistFromLine
        {
            get
            {
                return Geometry.LineFit(poles, out GeoPoint2D _loc, out GeoVector2D _dir);
            }
        }
#endif
        #endregion
        internal void reparametrize(double s, double e)
        {
            double f = (e - s) / (knots[knots.Length - 1] - knots[0]);
            double k0 = knots[0];
            for (int i = 0; i < knots.Length; i++)
            {
                knots[i] = s + (knots[i] - k0) * f;
            }
            Init();
        }
        internal bool findTangentNewton(double startPos, GeoVector2D normal, out double result)
        {   // suche Punkt auf der Kurve, wo die Kurve senkrecht zu normal ist
            // konvertiert gut, wenn in der Nähe vom Ergbenis, sonst kanns umherfliegen
            result = startPos;
            //reparametrize(-10, 1);
            //result = -5;
            GeoPoint2DH pos, pd1, pd2;
            nurbs.CurveDeriv2(result, out pos, out pd1, out pd2);
            GeoVector2D d1 = new GeoVector2D(pd1.x, pd1.y);
            GeoVector2D d2 = new GeoVector2D(pd2.x, pd2.y);
            double err = d1 * normal;
            for (int k = 0; k < 20; k++)
            {
                if (nurbs != null)
                {
                    // f(u) = u²*d22+u*d1+pos ist das angenäherte quadratische polynom (d22==1/2*d2)
                    // f'(u) = u*d2+d1
                    // f'(u)*normal==0
                    // u*d2*normal = -d1*normal
                    double sp = d1 * normal; // ist 0, wenn senkrecht
                    double u = -(d1 * normal) / (d2 * normal);
                    double te;
                    do
                    {   // falls das Ergebnis schlecht ist, dann den Schritt solange halbieren, bis das Ergebnis besser wird
                        nurbs.CurveDeriv2(result + u, out pos, out pd1, out pd2);
                        d1 = new GeoVector2D(pd1.x, pd1.y);
                        d2 = new GeoVector2D(pd2.x, pd2.y);
                        te = d1 * normal;
                        if (Math.Abs(te) < Math.Abs(err)) break;
                        u /= 2.0;
                    } while (Math.Abs(u) > 1e-10);
                    err = te;
                    result += u;
                }
            }
            return true;
        }
        ExplicitPCurve2D IExplicitPCurve2D.GetExplicitPCurve2D()
        {
            // The cached curve has to be returned as well: returning null for it made PositionOf and GetArea take another
            // way than on the first call, so their results depended on whether the garbage collector had freed it.
            if (explicitPCurve2D != null && explicitPCurve2D.TryGetTarget(out ExplicitPCurve2D cached)) return cached;
            ExplicitPCurve2D res;
            if (nurbs != null)
            {
                Polynom[] px = new Polynom[knots.Length - 1];
                Polynom[] py = new Polynom[knots.Length - 1];
                Polynom[] pz = new Polynom[knots.Length - 1];
                Polynom[] pw = new Polynom[knots.Length - 1];
                for (int i = 0; i < knots.Length - 1; i++)
                {
                    Polynom[] pn = nurbs.CurvePointPolynom((knots[i] + knots[i + 1]) / 2.0);
                    // das sind 4 Polynome, px,py,pz,pw
                    px[i] = pn[0];
                    py[i] = pn[1];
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
                if (isRational) res = new ExplicitPCurve2D(px, py, pw, knots);
                else res = new ExplicitPCurve2D(px, py, null, knots);
                explicitPCurve2D = new WeakReference<ExplicitPCurve2D>(res);
                return res;
            }
            if (nubs != null)
            {
                Polynom[] px = new Polynom[knots.Length - 1];
                Polynom[] py = new Polynom[knots.Length - 1];
                for (int i = 0; i < knots.Length - 1; i++)
                {
                    Polynom[] pn = nubs.CurvePointPolynom((knots[i] + knots[i + 1]) / 2.0);
                    // das sind 4 Polynome, px,py,pz,pw
                    px[i] = pn[0];
                    py[i] = pn[1];
                }
                res = new ExplicitPCurve2D(px, py, null, knots);
                explicitPCurve2D = new WeakReference<ExplicitPCurve2D>(res);
                return res;
            }
            return null;
        }

        //protected override void GetTriangulationBasis(out GeoPoint2D[] points, out GeoVector2D[] directions, out double[] parameters)
        //{
        //    // u/ (endParam - startParam)- startParam = Position ;
        //    parameters = new double[knots.Length];
        //    points = new GeoPoint2D[knots.Length];
        //    directions = new GeoVector2D[knots.Length];
        //    for (int i = 0; i < knots.Length; i++)
        //    {
        //        parameters[i] = knots[i] / (endParam - startParam) - startParam;
        //        directions[i] = DirectionAtParam(knots[i]);
        //        points[i] = PointAtParam(knots[i]);
        //    }
        //}

        internal bool WeirdPoles
        {
            get
            {
                for (int i = 1; i < Poles.Length - 1; i++)
                {
                    Angle a = new Angle(poles[i] - poles[i - 1], poles[i + 1] - poles[i]);
                    if (Math.Abs(a.Radian - Math.PI) < 0.2) return true; // almost opposite direction
                }
                return false;
            }
        }
    }
}
