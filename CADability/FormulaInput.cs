using CADability.Curve2D;
using CADability.GeoObject;
using CADability.Shapes;
using CdlToCSharp;
using MathNet.Numerics;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

// Taken over from ShapeIt, which declares these types in the global namespace and public. Here they are internal
// and in the namespace CADability: they are the expression evaluator of the input fields, not API of the library.
namespace CADability
{
    #region Geometry helpers (type operations)

    internal class MathStub
    {   // helps with syntax like "Math.PI"
        public MathStub() { }
        public double PI => Math.PI;
        public double E => Math.E;
        public double Sqrt(double s) => Math.Sqrt(s);
        public double Sign(double s) => Math.Sign(s);
        public double Pow(double x, double y) => Math.Pow(x, y);
        public double Abs(double x) => Math.Abs(x);
        public double Cos(double x) => Math.Cos(x);
        public double Acos(double x) => Math.Acos(x);
        public double Cosh(double x) => Math.Cosh(x);
        public double Sin(double x) => Math.Sin(x);
        public double Sinh(double x) => Math.Sinh(x);
        public double Asin(double x) => Math.Asin(x);
        public double Tan(double x) => Math.Tan(x);
        public double Tanh(double x) => Math.Tanh(x);
        public double Atan(double x) => Math.Atan(x);
        public double Atan2(double y, double x) => Math.Atan2(y, x);
        public double Ceiling(double a) => Math.Ceiling(a);
        public double Floor(double a) => Math.Floor(a);
        public double Exp(double a) => Math.Exp(a);
        public double Log(double a) => Math.Log(a);
        public double Log10(double a) => Math.Log10(a);
        public double Round(double a) => Math.Round(a);
        public double Max(double a, double b) => Math.Max(a, b);
        public double Min(double a, double b) => Math.Min(a, b);


    }
    /// <summary>
    /// The curve functions of the expression evaluator: type(x), vertices(curve[, maxError]), makepath(curves),
    /// getcommonplane(curves), getextent(curves). "Curves" is a single curve or a list of curves, 3D (ICurve) or,
    /// where it makes sense, 2D (ICurve2D, e.g. the curves of a sketch).
    /// </summary>
    internal static class CurveOps
    {
        /// <summary>A single object or every element of a list.</summary>
        private static IEnumerable<object> Items(object x)
        {
            if (x is string || x is not System.Collections.IEnumerable list)
            {
                if (x != null) yield return x;
                yield break;
            }
            foreach (object o in list) yield return o;
        }

        private static List<ICurve> Curves3D(object x, string function)
        {
            List<ICurve> res = new List<ICurve>();
            foreach (object o in Items(x))
            {
                if (o is ICurve c) res.Add(c);
                else if (o is Edge e && e.Curve3D != null) res.Add(e.Curve3D);
                else throw new Exception($"Function {function} expects curves, but got {o?.GetType().Name ?? "null"}.");
            }
            if (res.Count == 0) throw new Exception($"Function {function} got no curves.");
            return res;
        }

        /// <summary>
        /// The name of the type of x, for a list with a single element that of the element: "Line", "Ellipse" (also
        /// circles and arcs, see IsCircle and IsArc), "Polyline", "BSpline", "Path", "Line2D", "Polyline2D", "Path2D",
        /// "GeoPoint", "List" (several or no elements), "Number", "String" ...
        /// </summary>
        public static string TypeName(object x)
        {
            if (x is string) return "String";
            if (x is System.Collections.ICollection col)
            {
                if (col.Count != 1) return "List";
                foreach (object o in col) return TypeName(o);
            }
            if (x == null) return "Null";
            if (x is double || x is int || x is float || x is long) return "Number";
            return x.GetType().Name;
        }

        /// <summary>
        /// The vertices of a curve or of connected curves: exact for lines, polylines and paths of them; with
        /// maxError &gt; 0 other curves are approximated by lines first, otherwise they are refused. 3D curves give a
        /// list of GeoPoint, 2D curves (e.g. the curves of a profile's sketch) a list of GeoPoint2D. A closed
        /// polyline repeats its first point at the end.
        /// </summary>
        public static object Vertices(object x, double maxError)
        {
            List<object> items = Items(x).ToList();
            if (items.Count > 0 && items.All(o => o is ICurve2D))
            {
                List<GeoPoint2D> res2d = new List<GeoPoint2D>();
                foreach (ICurve2D c in items.Cast<ICurve2D>()) AddVertices2D(c, maxError, res2d);
                return res2d;
            }
            List<GeoPoint> res = new List<GeoPoint>();
            foreach (ICurve c in Curves3D(x, "vertices")) AddVertices(c, maxError, res);
            return res;
        }

        private static void AddPoint(List<GeoPoint> list, GeoPoint p)
        {   // connected segments share their end points
            if (list.Count == 0 || (list[list.Count - 1] | p) > CADability.Precision.eps) list.Add(p);
        }

        private static void AddPoint2D(List<GeoPoint2D> list, GeoPoint2D p)
        {
            if (list.Count == 0 || (list[list.Count - 1] | p) > CADability.Precision.eps) list.Add(p);
        }

        private static void AddVertices(ICurve c, double maxError, List<GeoPoint> res)
        {
            switch (c)
            {
                case Line line:
                    AddPoint(res, line.StartPoint);
                    AddPoint(res, line.EndPoint);
                    break;
                case Polyline pl:
                    foreach (GeoPoint p in pl.Vertices) AddPoint(res, p);
                    if (pl.IsClosed && pl.Vertices.Length > 0) res.Add(pl.Vertices[0]);
                    break;
                case Path path:
                    foreach (ICurve sub in path.Curves) AddVertices(sub, maxError, res);
                    break;
                default:
                    if (maxError <= 0) throw new Exception($"vertices: a {c.GetType().Name} has no vertices, give a maximal error to approximate it by lines, e.g. vertices(c, 0.1).");
                    ICurve approx = c.Approximate(true, maxError);
                    if (approx is not (Line or Polyline or Path)) throw new Exception($"vertices: the {c.GetType().Name} cannot be approximated by lines.");
                    AddVertices(approx, 0.0, res);
                    break;
            }
        }

        private static void AddVertices2D(ICurve2D c, double maxError, List<GeoPoint2D> res)
        {
            switch (c)
            {
                case Line2D line:
                    AddPoint2D(res, line.StartPoint);
                    AddPoint2D(res, line.EndPoint);
                    break;
                case Polyline2D pl:
                    foreach (GeoPoint2D p in pl.Vertex) AddPoint2D(res, p);
                    break;
                case Path2D path:
                    foreach (ICurve2D sub in path.SubCurves) AddVertices2D(sub, maxError, res);
                    break;
                default:
                    if (maxError <= 0) throw new Exception($"vertices: a {c.GetType().Name} has no vertices, give a maximal error to approximate it by lines, e.g. vertices(c, 0.1).");
                    ICurve2D approx = c.Approximate(true, maxError);
                    if (approx is not (Line2D or Polyline2D or Path2D)) throw new Exception($"vertices: the {c.GetType().Name} cannot be approximated by lines.");
                    AddVertices2D(approx, 0.0, res);
                    break;
            }
        }

        /// <summary>The curves connected to one path, sorted and oriented as needed; a single curve stays what it is.</summary>
        public static ICurve MakePath(object x)
        {
            List<ICurve> curves = Curves3D(x, "makepath");
            if (curves.Count == 1) return curves[0];
            // Path.Set takes the curves over: work on copies, the curves of the workspace stay untouched
            Path path = Path.FromSegments(curves.Select(c => c.Clone()), false);
            if (path == null) throw new Exception("makepath: the curves are not connected to a single path.");
            return path;
        }

        /// <summary>The plane that contains all the curves; an error when there is none.</summary>
        public static Plane CommonPlane(object x)
        {
            List<ICurve> curves = Curves3D(x, "getcommonplane");
            // GetCommonPlane looks for the plane containing most of the curves, so all of them are checked
            if (!Curves.GetCommonPlane(curves, out Plane plane) || !curves.All(c => c.IsInPlane(plane)))
                throw new Exception("getcommonplane: the curves do not lie in a common plane.");
            return plane;
        }

        /// <summary>The bounding box of 3D curves, edges or geometric objects like solids (Xmin, Xmax, ...), or the bounding rectangle of 2D curves (Left, Right, Bottom, Top).</summary>
        public static object Extent(object x)
        {
            List<object> items = Items(x).ToList();
            if (items.Count > 0 && items.All(o => o is ICurve2D))
            {
                BoundingRect br = BoundingRect.EmptyBoundingRect;
                foreach (ICurve2D c in items.Cast<ICurve2D>()) br.MinMax(c.GetExtent());
                return br;
            }
            BoundingCube ext = BoundingCube.EmptyBoundingCube;
            foreach (object o in items)
            {   // solids, faces and other geometric objects too, e.g. to tell the parts of a split apart
                if (o is IGeoObject go) ext.MinMax(go.GetExtent(0.0));
                else foreach (ICurve c in Curves3D(o, "getextent")) ext.MinMax(c.GetExtent());
            }
            if (ext.IsEmpty) throw new Exception("Function getextent got nothing to measure.");
            return ext;
        }
    }

    internal static class GeometryOps
    {
        public static object UnaryMinus(object v)
        {
            if (v is double d)
                return -d;
            if (v is int i)
                return -i;
            if (v is GeoVector vec)
                return new GeoVector(-vec.x, -vec.y, -vec.z);
            if (v is GeoVector2D vec2)
                return new GeoVector2D(-vec2.x, -vec2.y);
            throw new InvalidOperationException($"Unary '-' is not defined for type {v.GetType()}.");
        }
        public static object Add(object a, object b)
        {
            if (a is IConvertible && b is IConvertible)
                return Convert.ToDouble(a) + Convert.ToDouble(b);
            if (a is double da && b is double db)
                return da + db;
            if (a is GeoVector va && b is GeoVector vb)
                return new GeoVector(va.x + vb.x, va.y + vb.y, va.z + vb.z);
            if (a is GeoPoint pa && b is GeoVector vbb)
                return new GeoPoint(pa.x + vbb.x, pa.y + vbb.y, pa.z + vbb.z);
            if (a is GeoPoint2D pa2 && b is GeoVector2D vb2)
                return new GeoPoint2D(pa2.x + vb2.x, pa2.y + vb2.y);
            throw new InvalidOperationException($"Operator '+' is not defined for {a.GetType()} + {b.GetType()}.");
        }
        public static object Sub(object a, object b)
        {
            if (a is IConvertible && b is IConvertible)
                return Convert.ToDouble(a) - Convert.ToDouble(b);
            if (a is GeoVector va && b is GeoVector vb)
                return new GeoVector(va.x - vb.x, va.y - vb.y, va.z - vb.z);
            if (a is GeoPoint pa && b is GeoVector vbb)
                return new GeoPoint(pa.x - vbb.x, pa.y - vbb.y, pa.z - vbb.z);
            if (a is GeoPoint2D pa2 && b is GeoVector2D vb2)
                return new GeoPoint2D(pa2.x - vb2.x, pa2.y - vb2.y);
            if (a is GeoPoint pa1 && b is GeoPoint pb1)
                return new GeoVector(pa1.x - pb1.x, pa1.y - pb1.y, pa1.z - pb1.z);
            if (a is GeoPoint2D pa12 && b is GeoPoint2D pb12)
                return new GeoVector2D(pa12.x - pb12.x, pa12.y - pb12.y);
            throw new InvalidOperationException($"Operator '-' is not defined for {a.GetType()} - {b.GetType()}.");
        }
        public static object Mul(object a, object b)
        {
            if (a is Angle anga) a = anga.Radian;
            if (b is Angle angb) b = angb.Radian;
            if (a is IConvertible && b is IConvertible)
                return Convert.ToDouble(a) * Convert.ToDouble(b);
            // an integer factor (e.g. the result of sign) scales a vector like a double
            if (a is int ia) a = (double)ia;
            if (b is int ib) b = (double)ib;
            if (a is double da2 && b is GeoVector vb)
                return new GeoVector(da2 * vb.x, da2 * vb.y, da2 * vb.z);
            if (a is double da22 && b is GeoVector2D vb2)
                return new GeoVector2D(da22 * vb2.x, da22 * vb2.y);
            if (a is GeoVector va && b is double db2)
                return new GeoVector(db2 * va.x, db2 * va.y, db2 * va.z);
            if (a is GeoVector2D va2 && b is double db22)
                return new GeoVector2D(db22 * va2.x, db22 * va2.y);
            if (a is GeoVector va3 && b is GeoVector vb3)
                return va3.x * vb3.x + va3.y * vb3.y + va3.z * vb3.z;
            if (a is ModOp m1 && b is ModOp m2)
                return m1 * m2;
            throw new InvalidOperationException($"Operator '*' is not defined for {a.GetType()} * {b.GetType()}.");
        }
        public static object Div(object a, object b)
        {
            if (a is IConvertible && b is IConvertible)
                return Convert.ToDouble(a) / Convert.ToDouble(b);
            if (a is GeoVector va && b is double db2)
                return new GeoVector(va.x / db2, va.y / db2, va.z / db2);
            if (a is GeoVector2D va2 && b is double db22)
                return new GeoVector2D(va2.x / db22, va2.y / db22);
            throw new InvalidOperationException($"Operator '/' is not defined for {a.GetType()} * {b.GetType()}.");
        }
        public static object Pow(object a, object b)
        {
            if (a is IConvertible && b is IConvertible)
                return Math.Pow(Convert.ToDouble(a), Convert.ToDouble(b));
            throw new InvalidOperationException($"Function 'pow' is not defined for {a.GetType()} * {b.GetType()}.");
        }
        public static object Cross(object a, object b)
        {
            if (a is GeoVector va && b is GeoVector vb)
                return new GeoVector(
                    va.y * vb.z - va.z * vb.y,
                    va.z * vb.x - va.x * vb.z,
                    va.x * vb.y - va.y * vb.x);
            if (a is IConvertible && b is IConvertible)
                return Math.Pow(Convert.ToDouble(a), Convert.ToDouble(b));
            throw new InvalidOperationException($"Operator '^' is only defined for GeoVector ^ GeoVector or double ^ double.");
        }

        public static object Distance(object a, object b)
        {
            if (a is GeoPoint pa && b is GeoPoint pb) return pa | pb;
            if (a is GeoPoint2D pa2 && b is GeoPoint2D pb2) return pa2 | pb2;
            throw new InvalidOperationException($"Distance is only defined for GeoPoint and GeoPoint2D");
        }
        public static object Normalize(object v)
        {
            if (v is GeoVector gv) return gv.Normalized;
            if (v is GeoVector2D gv2) return gv2.Normalized;
            throw new InvalidOperationException("Normalize is only defined for vectors.");
        }
        /// <summary>
        /// The unit normal of a face at the point of its surface closest to <paramref name="point"/>. For a face of a
        /// solid it points out of the solid, e.g. the drilling direction of a hole is -normal(face, p).
        /// </summary>
        public static object Normal(object face, object point)
        {
            if (face is IList<Face> faces && faces.Count == 1) face = faces[0]; // a selection of one face
            if (face is not Face f) throw new InvalidOperationException("normal(face, p): the first argument must be a face.");
            if (point is not GeoPoint p) throw new InvalidOperationException("normal(face, p): p must be a point.");
            GeoVector n = f.Surface.GetNormal(f.Surface.PositionOf(p));
            if (n.IsNullVector()) throw new InvalidOperationException("normal(face, p): the surface has no normal at that point.");
            return n.Normalized;
        }
        /// <summary>
        /// The point of <paramref name="points"/> with the largest distance to <paramref name="from"/>. The points may be
        /// given as GeoPoints, as vertices, or as solids or shells, which contribute their vertices.
        /// </summary>
        public static object Farthest(object points, object from) => Extreme(points, from, true, "farthest");
        /// <summary>
        /// The point of <paramref name="points"/> with the smallest distance to <paramref name="from"/>, see <see cref="Farthest"/>.
        /// </summary>
        public static object Closest(object points, object from) => Extreme(points, from, false, "closest");
        private static GeoPoint Extreme(object points, object from, bool farthest, string functionName)
        {
            if (from is not GeoPoint p) throw new InvalidOperationException($"{functionName}(points, p): p must be a point.");
            GeoPoint res = GeoPoint.Invalid;
            double best = double.NaN;
            foreach (GeoPoint candidate in PointsOf(points, functionName))
            {
                double d = candidate | p;
                if (double.IsNaN(best) || (farthest ? d > best : d < best))
                {
                    best = d;
                    res = candidate;
                }
            }
            if (double.IsNaN(best)) throw new InvalidOperationException($"{functionName}(points, p): there are no points.");
            return res;
        }
        private static IEnumerable<GeoPoint> PointsOf(object item, string functionName)
        {
            switch (item)
            {
                case GeoPoint gp: yield return gp; break;
                case Vertex vtx: yield return vtx.Position; break;
                case Solid sld:
                    foreach (Shell sh in sld.Shells)
                        foreach (Vertex v in sh.Vertices) yield return v.Position;
                    break;
                case Shell shell:
                    foreach (Vertex v in shell.Vertices) yield return v.Position;
                    break;
                case System.Collections.IEnumerable seq:
                    foreach (object o in seq)
                        foreach (GeoPoint gp in PointsOf(o, functionName)) yield return gp;
                    break;
                default: throw new InvalidOperationException($"{functionName}(points, p): {item.GetType().Name} has no points.");
            }
        }

        public static object FuncSin(object x)
        {
            if (x is double d) return Math.Sin(d);
            throw new InvalidOperationException("sin(x): x must be a scalar.");
        }
        public static object FuncCos(object x)
        {
            if (x is double d) return Math.Cos(d);
            throw new InvalidOperationException("cos(x): x must be a scalar.");
        }
        public static object FuncTan(object x)
        {
            if (x is double d) return Math.Tan(d);
            throw new InvalidOperationException("tan(x): x must be a scalar.");
        }
        public static object FuncAtan(object x)
        {
            if (x is double d) return Math.Atan(d);
            throw new InvalidOperationException("atan(x): x must be a scalar.");
        }
        public static object FuncAtan2(object y, object x)
        {   // atan2(y, x) like Math.Atan2: the angle of the point (x, y)
            if (y is double dy && x is double dx) return Math.Atan2(dy, dx);
            throw new InvalidOperationException("atan2(y, x): x and y must be scalar.");
        }
        public static object FuncSqrt(object x)
        {
            if (x is IConvertible) return Math.Sqrt(Convert.ToDouble(x));
            throw new InvalidOperationException("sqrt(x): x must be a scalar.");
        }

        public static object FuncAbs(object x)
        {
            if (x is IConvertible) return Math.Abs(Convert.ToDouble(x));
            throw new InvalidOperationException("abs(x): x must be a scalar.");
        }

        public static object FuncLen(object x)
        {
            if (x is GeoVector gv) return gv.Length;
            if (x is GeoVector2D gv2) return gv2.Length;
            throw new InvalidOperationException("len(v): v must be a vector.");
        }
    }

    #endregion

    #region Tokenizer

    internal enum TokenType
    {
        Number, String,
        Identifier,
        Plus, Minus, Star, Slash, Caret, Pipe,
        LParen, RParen,
        LBracket, RBracket,
        Comma,
        Dot,
        Equal, GreaterThan, GreaterThanOrEqual, LessThan, LessThanOrEqual,
        And, Or, Not, NotEqual,
    }

    internal readonly struct Token
    {
        public TokenType Type { get; }
        public string Text { get; } // für Identifier / Number

        public Token(TokenType type, string text)
        {
            Type = type;
            Text = text;
        }

        public override string ToString() => $"{Type}:{Text}";
    }

    internal static class Lexer
    {
        public static List<Token> Tokenize(string expr)
        {
            var tokens = new List<Token>();
            int i = 0;

            while (i < expr.Length)
            {
                char c = expr[i];

                if (char.IsWhiteSpace(c))
                {
                    i++;
                    continue;
                }

                // Number? (culture-invariant, nur '.' als decimal)
                if (char.IsDigit(c) || (c == '.' && i + 1 < expr.Length && char.IsDigit(expr[i + 1])))
                {
                    int start = i;
                    i++;
                    while (i < expr.Length &&
                           (char.IsDigit(expr[i]) || expr[i] == '.'))
                    {
                        i++;
                    }
                    string numText = expr.Substring(start, i - start);
                    tokens.Add(new Token(TokenType.Number, numText));
                    continue;
                }

                // Identifier? (Buchstabe oder _ am Anfang, dann Buchstabe/Ziffer/_ )
                if (char.IsLetter(c) || c == '_')
                {
                    int start = i;
                    i++;
                    while (i < expr.Length && (char.IsLetterOrDigit(expr[i]) || expr[i] == '_'))
                    {
                        i++;
                    }
                    string identText = expr.Substring(start, i - start);
                    tokens.Add(new Token(TokenType.Identifier, identText));
                    continue;
                }
                if (c == '"')
                {
                    int start = i;
                    i++;
                    while (i < expr.Length && expr[i] != '"')
                    {
                        i++;
                    }
                    string stringText = expr.Substring(start + 1, i - start - 1);
                    ++i;
                    tokens.Add(new Token(TokenType.String, stringText));
                    continue;
                }

                // Single-char operators / parentheses / comma
                switch (c)
                {
                    case '+': tokens.Add(new Token(TokenType.Plus, "+")); i++; continue;
                    case '-': tokens.Add(new Token(TokenType.Minus, "-")); i++; continue;
                    case '*': tokens.Add(new Token(TokenType.Star, "*")); i++; continue;
                    case '/': tokens.Add(new Token(TokenType.Slash, "/")); i++; continue;
                    case '^': tokens.Add(new Token(TokenType.Caret, "^")); i++; continue;
                    case '|':
                        if (expr[i + 1] == '|') { tokens.Add(new Token(TokenType.Or, "||")); i += 2; continue; }
                        else tokens.Add(new Token(TokenType.Pipe, "|")); i++; continue;
                    case '(': tokens.Add(new Token(TokenType.LParen, "(")); i++; continue;
                    case ')': tokens.Add(new Token(TokenType.RParen, ")")); i++; continue;
                    case '[': tokens.Add(new Token(TokenType.LBracket, "[")); i++; continue;
                    case ']': tokens.Add(new Token(TokenType.RBracket, "]")); i++; continue;
                    case ',': tokens.Add(new Token(TokenType.Comma, ",")); i++; continue;
                    case '.': tokens.Add(new Token(TokenType.Dot, ",")); i++; continue;
                    case '<':
                        if (expr[i + 1] == '=') { tokens.Add(new Token(TokenType.LessThanOrEqual, ",")); i += 2; continue; }
                        else tokens.Add(new Token(TokenType.LessThan, "<")); i++; continue;
                    case '>':
                        if (expr[i + 1] == '=') { tokens.Add(new Token(TokenType.GreaterThanOrEqual, ",")); i += 2; continue; }
                        else tokens.Add(new Token(TokenType.GreaterThan, ">")); i++; continue;
                    case '=':
                        if (expr[i + 1] == '=') { tokens.Add(new Token(TokenType.Equal, "==")); i += 2; continue; }
                        break;
                    case '&':
                        if (expr[i + 1] == '&') { tokens.Add(new Token(TokenType.And, "&&")); i += 2; continue; }
                        break;
                    case '!':
                        if (expr[i + 1] == '=') { tokens.Add(new Token(TokenType.NotEqual, "!=")); i += 2; continue; }
                        else tokens.Add(new Token(TokenType.Not, ",")); i++; continue;

                }

                // Unexpected character '{c}' at position {i}.
                throw new Exception($"Unexpected character '{c}' at position {i}.");
            }

            return tokens;
        }
    }

    #endregion

    #region Parser (Shunting-Yard nach Dijkstra)

    internal enum Assoc { Left, Right }

    internal static class Parser
    {
        private class OpInfo
        {
            public int Prec;
            public Assoc Assoc;
            public string Symbol;
        }

        // Operator-Prioritäten
        // ^        : 3
        // * and |  : 2
        // + and -  : 1
        private static readonly Dictionary<TokenType, OpInfo> BinaryOps = new Dictionary<TokenType, OpInfo>
        {
            { TokenType.Dot, new OpInfo { Prec = 5, Assoc = Assoc.Right, Symbol="." } },
            { TokenType.Caret, new OpInfo { Prec = 4, Assoc = Assoc.Left, Symbol="^" } },
            { TokenType.Star,  new OpInfo { Prec = 3, Assoc = Assoc.Left, Symbol="*" } },
            { TokenType.Slash,  new OpInfo { Prec = 3, Assoc = Assoc.Left, Symbol="/" } },
            { TokenType.Pipe,  new OpInfo { Prec = 3, Assoc = Assoc.Left, Symbol="|" } },
            { TokenType.Plus,  new OpInfo { Prec = 2, Assoc = Assoc.Left, Symbol="+" } },
            { TokenType.Minus, new OpInfo { Prec = 2, Assoc = Assoc.Left, Symbol="-" } },
            { TokenType.Equal, new OpInfo { Prec = 1, Assoc = Assoc.Left, Symbol="==" } },
            { TokenType.GreaterThan, new OpInfo { Prec = 1, Assoc = Assoc.Left, Symbol=">" } },
            { TokenType.GreaterThanOrEqual, new OpInfo { Prec = 1, Assoc = Assoc.Left, Symbol = ">=" } },
            { TokenType.LessThan, new OpInfo { Prec = 1, Assoc = Assoc.Left, Symbol = "<" } },
            { TokenType.LessThanOrEqual,new OpInfo { Prec = 1, Assoc = Assoc.Left, Symbol = "<=" } },
            { TokenType.And, new OpInfo { Prec = 0, Assoc = Assoc.Left, Symbol = "&&" } },
            { TokenType.Or, new OpInfo { Prec = 0, Assoc = Assoc.Left, Symbol = "||" } },
            { TokenType.Not, new OpInfo { Prec = 0, Assoc = Assoc.Left, Symbol = "!" } },
            { TokenType.NotEqual,new OpInfo { Prec = 0, Assoc = Assoc.Left, Symbol = "!=" } },
    };

        // Stack-Eintrag für eine offene Funktion: Name + wie viele Argumente bisher gezählt
        private class OpenFunctionInfo
        {
            public string Name;
            public int ArgCount;
            public bool IsObjectMehtod;
        }

        public static List<object> ToRpn(List<Token> tokens)
        {
            var output = new List<object>();
            var opStack = new Stack<object>();
            var funcStack = new Stack<OpenFunctionInfo>();

            bool expectUnary = true;
            Stack<bool> paranIsFunc = new Stack<bool>();

            for (int i = 0; i < tokens.Count; i++)
            {
                Token t = tokens[i];
                switch (t.Type)
                {
                    case TokenType.Number:
                        output.Add(t);
                        expectUnary = false;
                        break;

                    case TokenType.String:
                        output.Add(t);
                        expectUnary = false;
                        break;

                    case TokenType.Identifier:
                        {
                            bool isFunction = (i + 1 < tokens.Count && tokens[i + 1].Type == TokenType.LParen);
                            bool isProperty = (i > 0 && tokens[i - 1].Type == TokenType.Dot);
                            if (isProperty)
                            {
                                // Wir erlauben auch "p1.x" als Zugriff auf Eigenschaften von Punkten/Vektoren.
                                // In diesem Fall ist "p1" die Variable, und "x" die Eigenschaft.
                                // Wir markieren das im Output entsprechend, damit der Evaluator das später weiß.
                                output.Add(new FunctionOrVariableMarker
                                {
                                    Name = t.Text,
                                    IsFunction = isFunction, // a method of the property? not implemented yet
                                    IsProperty = true
                                });
                                if (opStack.Count > 0 && opStack.Peek() is Token tt && tt.Type == TokenType.Dot)
                                {   // we need to add the dot here because of chains of properties a.x.y to apper in the correct order.
                                    output.Add(opStack.Pop());
                                }
                                expectUnary = false; // nach "p1.x" kommt ja kein '(' mehr, sondern vielleicht ein Operator oder Ende
                            }
                            else
                            {
                                if (isFunction)
                                {
                                    // Wir legen uns die Funktion erstmal im Output ab als Marker,
                                    // und merken sie uns parallel auf funcStack, sobald die '(' kommt.
                                    output.Add(new FunctionOrVariableMarker
                                    {
                                        Name = t.Text,
                                        IsFunction = true
                                    });
                                }
                                else
                                {
                                    // Variable
                                    output.Add(new FunctionOrVariableMarker
                                    {
                                        Name = t.Text,
                                        IsFunction = false
                                    });
                                }
                            }

                            expectUnary = isFunction; // nach Funktionsnamen kommt '(' -> noch kein fertiger Operand
                        }
                        break;

                    case TokenType.LParen:
                        {
                            // Prüfen, ob das '(' zu einer gerade gesehenen Funktions-ID gehört:
                            // Das ist der Fall, wenn der letzte Output-Eintrag ein FunctionOrVariableMarker mit IsFunction==true ist,
                            // und wir haben noch keinen OpenFunctionInfo dafür erzeugt.
                            bool isFunction = (i > 0 && tokens[i - 1].Type == TokenType.Identifier);
                            FunctionOrVariableMarker? function = null;
                            if (output.Count > 1 && output[output.Count - 1] is Token tk && tk.Type == TokenType.Dot && output[output.Count - 2] is FunctionOrVariableMarker m && m.IsFunction) function = m; // .func(x)
                            else
                                if (isFunction && output.Count > 0 && output[output.Count - 1] is FunctionOrVariableMarker m1 && m1.IsFunction) function = m1;
                            if (function.HasValue)
                            {
                                // Neue offene Funktion
                                funcStack.Push(new OpenFunctionInfo
                                {
                                    Name = function.Value.Name,
                                    ArgCount = 1, // sobald wir in Klammern sind, erwarten wir mindestens 1 Argument
                                    IsObjectMehtod = function.Value.IsProperty // there was a dot left of the name
                                });
                                if (function.Value.IsProperty && opStack.Count > 0 && opStack.Peek() is Token ptk && ptk.Type == TokenType.Dot) opStack.Pop(); // pop the dot operand, because it is not needed after the function call (usually it was already moved to the output, and the stack may be empty)
                                paranIsFunc.Push(true);
                            }
                            else
                            {
                                paranIsFunc.Push(false);
                            }

                            // Push '(' auf den Operator-Stack
                            opStack.Push(t);

                            // Wichtig: wenn es KEINE Funktion ist (also nur normale Klammergruppe),
                            // dann ist expectUnary = true (z.B. "(-3)")
                            // Wenn es eine Funktion ist, erwarten wir das erste Argument, also auch unary möglich.
                            expectUnary = true;
                        }
                        break;

                    case TokenType.RParen:
                        {
                            bool foundLParen = false;
                            while (opStack.Count > 0)
                            {
                                var obj = opStack.Pop();
                                if (obj is Token tok && tok.Type == TokenType.LParen)
                                {
                                    foundLParen = true;
                                    break;
                                }
                                if (obj is Token tokb && tokb.Type == TokenType.LBracket) throw new Exception("Missing ']'.");
                                output.Add(obj);
                            }
                            if (!foundLParen)
                                throw new Exception("Missing '('.");

                            // Jetzt prüfen: War das eine Funktion?
                            // Falls ja, holen wir die Funktionsinfo und erzeugen FunctionCallMarker
                            if (output.Count > 0 && output[output.Count - 1] is FunctionOrVariableMarker fm && fm.IsFunction)
                            {
                                // Sonderfall: leere Argumentliste erlaubt? z.B. foo()
                                // Ja/nein? In unserem Fall brauchen wir das nicht, aber
                                // falls jemand p() tippt -> ist Unsinn. ArgCount=1 wäre falsch.
                                // Wir lösen das so: wenn direkt "func(" dann ")" ohne Arg -> ArgCount=0
                                // Das erkennen wir aber nur über funcStack.
                            }
                            bool isFunc = paranIsFunc.Pop();
                            // "f()": the count starts at 1 when the '(' is read, but there is no argument at all
                            if (isFunc && funcStack.Count > 0 && i > 0 && tokens[i - 1].Type == TokenType.LParen) funcStack.Peek().ArgCount = 0;
                            if (funcStack.Count > 0 && isFunc)
                            {
                                // Aber Achtung: Wir wissen NICHT sicher, ob dieses ')' wirklich zu der obersten Funktion gehört
                                // oder nur eine normale Klammer war. Das sehen wir so:
                                // Die oberste '(' auf opStack wurde gerade gepoppt. Wenn NACH dieser '('
                                // eine FunctionOrVariableMarker mit IsFunction==true direkt vor den Argument-Token stand,
                                // dann muss das diese Funktion gewesen sein.
                                // Praxis-Heuristik: wir schauen, ob am Output irgendwo hinten
                                // ein FunctionOrVariableMarker(IsFunction=true) existiert,
                                // der noch "offen" ist.
                                // Wir machen es pragmatisch:
                                //   - Hol die oberste FunctionInfo aus funcStack
                                //   - Versuche, im Output von hinten den letzten FunctionOrVariableMarker
                                //     mit demselben Namen und IsFunction==true zu finden.
                                //   - Wenn gefunden: dann war das wirklich ein Funktionsaufruf.
                                var topFunc = funcStack.Peek();
                                int idx = FindLastFunctionMarker(output, topFunc.Name);
                                if (idx >= 0)
                                {
                                    // Dann committen wir den Funktionscall:
                                    funcStack.Pop();
                                    fm = (FunctionOrVariableMarker)output[idx];

                                    // Entferne den Marker aus output
                                    if (fm.IsProperty)
                                    {
                                        // this is a function call where the function is already on the stack
                                        // since the funtion is a method of an object
                                        output.Add(new FunctionCallMarker
                                        {
                                            Name = topFunc.Name,
                                            ArgCount = topFunc.ArgCount,
                                            IsObjectMember = fm.IsProperty // a dot left of the name
                                        });
                                    }
                                    else
                                    {
                                        output.RemoveAt(idx);

                                        // Erzeuge Call-Marker mit ArgCount:
                                        output.Add(new FunctionCallMarker
                                        {
                                            Name = topFunc.Name,
                                            ArgCount = topFunc.ArgCount,
                                            IsObjectMember = fm.IsProperty // a dot left of the name
                                        });
                                    }
                                }
                                // Sonst: war wohl doch nur eine normale Klammergruppe, also keine Funktion.
                            }

                            expectUnary = false;
                        }
                        break;

                    case TokenType.Comma:
                        {
                            // Komma trennt Funktionsargumente.
                            // Also: poppe Operatoren bis zur letzten '('.
                            bool hitParen = false;
                            while (opStack.Count > 0)
                            {
                                if (opStack.Peek() is Token tok && tok.Type == TokenType.LParen)
                                {
                                    hitParen = true;
                                    break;
                                }
                                if (opStack.Peek() is Token tokb && tokb.Type == TokenType.LBracket) throw new Exception("Unexpected ',' inside '[...]': an index takes a single value.");
                                output.Add(opStack.Pop());
                            }
                            if (!hitParen)
                                throw new Exception("Unexpected ',' outside of a function call?");

                            // Erhöhe ArgCount der aktuellen Funktion
                            if (funcStack.Count == 0)
                                throw new Exception("',' found, but no open function.");

                            funcStack.Peek().ArgCount++;

                            // Nach Komma erwarten wir wieder einen neuen Operand
                            expectUnary = true;
                        }
                        break;
                    case TokenType.Dot:
                        {
                            opStack.Push(t);
                        }
                        break;

                    case TokenType.LBracket:
                        {   // an index "list[i]": a postfix operator on the operand just read, the index is a sub-expression
                            if (expectUnary) throw new Exception("'[' must follow a list, e.g. faces[0].");
                            opStack.Push(t);
                            expectUnary = true;
                        }
                        break;

                    case TokenType.RBracket:
                        {
                            if (i > 0 && tokens[i - 1].Type == TokenType.LBracket) throw new Exception("Missing index inside '[]'.");
                            bool foundLBracket = false;
                            while (opStack.Count > 0)
                            {
                                var obj = opStack.Pop();
                                if (obj is Token tok && tok.Type == TokenType.LBracket)
                                {
                                    foundLBracket = true;
                                    break;
                                }
                                if (obj is Token tokp && tokp.Type == TokenType.LParen) throw new Exception("Missing ')'.");
                                output.Add(obj);
                            }
                            if (!foundLBracket) throw new Exception("Missing '['.");
                            output.Add(new IndexMarker());
                            expectUnary = false;
                        }
                        break;

                    case TokenType.Plus:
                    case TokenType.Minus:
                    case TokenType.Star:
                    case TokenType.Slash:
                    case TokenType.Caret:
                    case TokenType.Pipe:
                    case TokenType.Equal:
                    case TokenType.GreaterThan:
                    case TokenType.GreaterThanOrEqual:
                    case TokenType.LessThan:
                    case TokenType.LessThanOrEqual:
                    case TokenType.And:
                    case TokenType.Or:
                    case TokenType.NotEqual:
                    case TokenType.Not: // only as unary operator, handled right below
                        {
                            if (expectUnary && t.Type == TokenType.Not)
                            {
                                opStack.Push(new UnaryNotMarker());
                                // expectUnary bleibt true (wir erwarten weiter Operand)
                            }
                            else if (expectUnary && t.Type == TokenType.Minus)
                            {
                                opStack.Push(new UnaryMinusMarker());
                                // expectUnary bleibt true (wir erwarten weiter Operand)
                            }
                            else if (expectUnary && t.Type == TokenType.Plus)
                            {
                                opStack.Push(new UnaryPlusMarker());
                                // expectUnary bleibt true (wir erwarten weiter Operand)
                            }
                            else
                            {
                                var thisOp = BinaryOps[t.Type];

                                while (opStack.Count > 0)
                                {
                                    if (opStack.Peek() is UnaryMinusMarker)
                                    {
                                        output.Add(opStack.Pop());
                                        continue;
                                    }
                                    if (opStack.Peek() is UnaryNotMarker)
                                    {
                                        output.Add(opStack.Pop());
                                        continue;
                                    }
                                    if (opStack.Peek() is UnaryPlusMarker)
                                    {
                                        output.Add(opStack.Pop());
                                        continue;
                                    }
                                    if (opStack.Peek() is Token topTok &&
                                        BinaryOps.TryGetValue(topTok.Type, out var topOp))
                                    {
                                        bool popIt =
                                            (topOp.Prec > thisOp.Prec) ||
                                            (topOp.Prec == thisOp.Prec && thisOp.Assoc == Assoc.Left);

                                        if (popIt)
                                        {
                                            output.Add(opStack.Pop());
                                            continue;
                                        }
                                    }
                                    break;
                                }

                                opStack.Push(t);
                                expectUnary = true;
                            }
                        }
                        break;

                    default:
                        throw new Exception($"Unexpected token {t} in parser.");
                }
            }

            // Stack leeren
            while (opStack.Count > 0)
            {
                var obj = opStack.Pop();
                if (obj is Token tok2 &&
                    (tok2.Type == TokenType.LParen || tok2.Type == TokenType.RParen))
                {
                    throw new Exception("Mismatched parentheses.");
                }
                if (obj is Token tok3 && tok3.Type == TokenType.LBracket) throw new Exception("Missing ']'.");
                output.Add(obj);
            }

            if (funcStack.Count > 0)
            {
                throw new Exception("Missing ')' in function call.");
            }

            return output;
        }

        private static int FindLastFunctionMarker(List<object> output, string funcName)
        {
            for (int i = output.Count - 1; i >= 0; i--)
            {
                if (output[i] is FunctionOrVariableMarker m &&
                    m.IsFunction &&
                    m.Name == funcName)
                {
                    return i;
                }
            }
            return -1;
        }
    }

    internal struct FunctionOrVariableMarker
    {
        public string Name;
        public bool IsFunction; // true = "sin(...)", false = "p1"
        public bool IsProperty;
    }

    internal struct FunctionCallMarker
    {
        public string Name;
        public int ArgCount;
        public bool IsObjectMember;
        public FunctionCallMarker(string name, int argCount, bool isObjectMember = false)
        {
            Name = name;
            IsObjectMember = isObjectMember;
            ArgCount = argCount;
        }
    }

    internal struct UnaryMinusMarker { }
    internal struct UnaryNotMarker { }
    internal struct UnaryPlusMarker { }
    /// <summary>The postfix index operator "list[i]"; the list and the index are on the stack.</summary>
    internal struct IndexMarker { }

    #endregion

    #region Evaluator (RPN auswerten)

    internal static class Evaluator
    {
        static bool TryCoerceArg(object? arg, ParameterInfo p, out object? coerced)
        {
            coerced = arg;

            // ref/out: ParameterType ist z.B. Double& -> ElementType ist Double
            var pt = p.ParameterType;
            var targetType = pt.IsByRef ? pt.GetElementType()! : pt;

            // null-Handling
            if (arg is null)
            {
                // null ist ok bei Referenztypen oder Nullable<T>
                if (!targetType.IsValueType || Nullable.GetUnderlyingType(targetType) != null)
                    return true;

                return false;
            }

            // Schon passend?
            if (targetType.IsInstanceOfType(arg))
                return true;

            // Nullable<T> behandeln
            var nonNullTarget = Nullable.GetUnderlyingType(targetType) ?? targetType;

            try
            {
                // Enum: z.B. "Red" oder 1
                if (nonNullTarget.IsEnum)
                {
                    if (arg is string s)
                    {
                        coerced = Enum.Parse(nonNullTarget, s, ignoreCase: true);
                        return true;
                    }
                    coerced = Enum.ToObject(nonNullTarget, Convert.ChangeType(arg, Enum.GetUnderlyingType(nonNullTarget), CultureInfo.InvariantCulture)!);
                    return true;
                }

                // string -> Guid
                if (nonNullTarget == typeof(Guid) && arg is string gs)
                {
                    if (Guid.TryParse(gs, out var g))
                    {
                        coerced = g;
                        return true;
                    }
                    return false;
                }

                // IConvertible-Konvertierung (Zahlen, bool, DateTime je nach Eingabe)
                if (arg is IConvertible && typeof(IConvertible).IsAssignableFrom(nonNullTarget))
                {
                    coerced = Convert.ChangeType(arg, nonNullTarget, CultureInfo.InvariantCulture);
                    return true;
                }
            }
            catch
            {
                // Konvertierung fehlgeschlagen -> passt nicht
            }

            return false;
        }
        private class ObjectMethodPair
        {
            public MethodInfo method;
            public object obj;
            public ObjectMethodPair(MethodInfo method, object obj)
            {
                this.method = method;
                this.obj = obj;
            }
        }
        /// <summary>
        /// Evaluates <paramref name="expr"/> with the named values of a project (<see cref="NamedValuesProperty.Table"/>).
        /// </summary>
        public static object Evaluate(string expr, System.Collections.Hashtable namedValues)
        {
            Dictionary<string, object> dict = new Dictionary<string, object>();
            if (namedValues != null) foreach (System.Collections.DictionaryEntry de in namedValues) dict[de.Key.ToString()] = de.Value;
            return Evaluate(expr, dict);
        }
        public static object Evaluate(string expr, Dictionary<string, object> namedValues)
        {
            if (string.IsNullOrWhiteSpace(expr)) return null;
            if (Regex.IsMatch(expr, @"^\s*-?\d+(,\d*)?\s*$"))
            {   // replace "," by "." when there is only numbers and a single comma
                // this should not happen, but there might be some cases left, where while typing a string like "2," occures
                expr = expr.Replace(',', '.');
            }
            var tokens = Lexer.Tokenize(expr);
            var rpn = Parser.ToRpn(tokens);
            if (rpn.Count==1 && rpn[0] is UnaryMinusMarker)
            {   // special case: unary minus without operand, e.g. "-". This is not a valid expression, but we return 0 for it, to enable typing "-3" in the input box without having to type "0-3"
                return 0.0;
            }

            var stack = new Stack<object>();

            foreach (var item in rpn)
            {
                switch (item)
                {
                    case Token t when t.Type == TokenType.Number:
                        {
                            // double mit invariant culture
                            double d = double.Parse(t.Text, CultureInfo.InvariantCulture);
                            stack.Push(d);
                            break;
                        }
                    case Token t when t.Type == TokenType.String:
                        {
                            stack.Push(t.Text);
                            break;
                        }
                    case Token t when t.Type == TokenType.Dot:
                        {
                            if (stack.Count < 2)
                                throw new Exception("Too few operands for binary operator.");

                            object b = stack.Pop(); // the property name
                            object a = stack.Pop(); // the object with the property
                            if (!(b is string bs))
                                throw new Exception("Expected property name as string on the right side of '.' operator.");
                            object aa = a;
                            if (a is IEnumerable<object> seq && seq.Count() == 1)
                            {   // MCP Server makes no difference between a List<T> of a single object and
                                // the object itself, when the list only contains a single object
                                aa = seq.First();
                            }

                            PropertyInfo pi = FindProperty(aa.GetType(), bs);
                            if (pi != null)
                            {
                                object propValue = pi.GetValue(aa);
                                stack.Push(propValue);
                                break;
                            }
                            FieldInfo fi = aa.GetType().GetField(bs, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.IgnoreCase);
                            if (fi != null)
                            {
                                object f = fi.GetValue(aa);
                                stack.Push(f);
                                break;
                            }
                            // GetMethod must also be implemented, what about number and type of parameters?
                            MethodInfo[] methods = CandidateMethods(aa.GetType());
                            bool found = false;
                            for (int i = 0; i < methods.Length; i++)
                            {
                                if (methods[i].Name.Equals(bs, StringComparison.OrdinalIgnoreCase))
                                {
                                    stack.Push(new ObjectMethodPair(methods[i], aa)); // target object and method
                                    found = true;
                                    break;
                                }
                            }
                            if (found) break;

                            // for List<T> we want to accept a few properties here
                            if (a is IEnumerable<object> seqa)
                            {
                                if (bs.Equals("count", StringComparison.OrdinalIgnoreCase))
                                {
                                    stack.Push(seqa.Count());
                                    break;
                                }
                                if (bs.Equals("bounds"))
                                {
                                    BoundingRect br = BoundingRect.EmptyBoundingRect;
                                    BoundingCube bc = BoundingCube.EmptyBoundingCube;
                                    foreach (object obj in seqa)
                                    {
                                        if (obj is CompoundShape cs) br.MinMax(cs.GetExtent());
                                        else if (obj is ICurve2D c2) br.MinMax(c2.GetExtent());
                                        else if (obj is IGeoObject go) bc.MinMax(go.GetExtent(0.0));
                                    }
                                    if (!br.IsEmpty()) { stack.Push(br); break; }
                                    else if (!bc.IsEmpty) { stack.Push(bc); break; }
                                }
                            }
                            // Property '{b}' not found on type {a.GetType()}.
                            throw new Exception($"Property '{b}' not found on type {a.GetType()}.");

                        }
                        break;

                    case Token t when t.Type == TokenType.Plus ||
                                       t.Type == TokenType.Minus ||
                                       t.Type == TokenType.Star ||
                                       t.Type == TokenType.Slash ||
                                       t.Type == TokenType.Caret ||
                                       t.Type == TokenType.Pipe ||
                                        t.Type == TokenType.Equal ||
                                        t.Type == TokenType.GreaterThan ||
                                        t.Type == TokenType.GreaterThanOrEqual ||
                                        t.Type == TokenType.LessThan ||
                                        t.Type == TokenType.LessThanOrEqual ||
                                        t.Type == TokenType.And ||
                                         t.Type == TokenType.Or ||
                                        t.Type == TokenType.Not ||
                                        t.Type == TokenType.NotEqual:
                        {
                            if (stack.Count < 2)
                                throw new Exception("Too few operands for binary operator.");

                            object b = stack.Pop();
                            object a = stack.Pop();

                            object res;
                            switch (t.Type)
                            {
                                case TokenType.Plus:
                                    res = GeometryOps.Add(a, b);
                                    break;
                                case TokenType.Minus:
                                    res = GeometryOps.Sub(a, b);
                                    break;
                                case TokenType.Star:
                                    res = GeometryOps.Mul(a, b);
                                    break;
                                case TokenType.Slash:
                                    res = GeometryOps.Div(a, b);
                                    break;
                                case TokenType.Caret:
                                    res = GeometryOps.Cross(a, b);
                                    break;
                                case TokenType.Pipe:
                                    res = GeometryOps.Distance(a, b);
                                    break;
                                case TokenType.Equal:
                                    if (IsNumeric(a) && IsNumeric(b)) res = Convert.ToDouble(a) == Convert.ToDouble(b);
                                    else res = a.Equals(b);
                                    break;
                                case TokenType.GreaterThan:
                                    {
                                        res = false;
                                        if (IsNumeric(a) && IsNumeric(b)) res = Convert.ToDouble(a) > Convert.ToDouble(b);
                                    }
                                    break;
                                case TokenType.GreaterThanOrEqual:
                                    {
                                        res = false;
                                        if (IsNumeric(a) && IsNumeric(b)) res = Convert.ToDouble(a) >= Convert.ToDouble(b);
                                    }
                                    break;
                                case TokenType.LessThan:
                                    {
                                        res = false;
                                        if (IsNumeric(a) && IsNumeric(b)) res = Convert.ToDouble(a) < Convert.ToDouble(b);
                                    }
                                    break;
                                case TokenType.LessThanOrEqual:
                                    {
                                        res = false;
                                        if (IsNumeric(a) && IsNumeric(b)) res = Convert.ToDouble(a) <= Convert.ToDouble(b);
                                    }
                                    break;
                                case TokenType.And:
                                    {
                                        res = false;
                                        if (a is bool aa && b is bool bb) res = aa && bb;
                                    }
                                    break;
                                case TokenType.Or:
                                    {
                                        res = false;
                                        if (a is bool aa && b is bool bb) res = aa || bb;
                                    }
                                    break;
                                case TokenType.NotEqual:
                                    res = !a.Equals(b);
                                    break;
                                default:
                                    throw new Exception("Unexpected operator.");
                            }

                            stack.Push(res);
                            break;
                        }

                    case IndexMarker _:
                        {
                            if (stack.Count < 2)
                                throw new Exception("Too few operands for '[...]'.");
                            object index = stack.Pop();
                            object list = stack.Pop();
                            stack.Push(ElementAt(list, index));
                            break;
                        }

                    case UnaryMinusMarker _:
                        {
                            if (stack.Count < 1)
                                throw new Exception("Too few operands for unary '-'.");
                            var v = stack.Pop();
                            stack.Push(GeometryOps.UnaryMinus(v));
                            break;
                        }
                    case UnaryPlusMarker _:
                        {
                            if (stack.Count < 1)
                                throw new Exception("Too few operands for unary '+'.");
                            // stack remains unchanged
                            break;
                        }
                    case UnaryNotMarker _:
                        {
                            if (stack.Count < 1)
                                throw new Exception("Too few operands for unary '!='.");
                            var v = stack.Pop();
                            stack.Push(!(bool)(v));
                            break;
                        }
                    case FunctionOrVariableMarker marker:
                        {
                            if (marker.IsProperty)
                            {
                                stack.Push(marker.Name);
                            }
                            else
                            {
                                if (marker.IsFunction)
                                {
                                    // Funktionsaufruf wird nicht hier,
                                    // sondern durch FunctionCallMarker behandelt.
                                    // Hier machen wir NICHTS, denn der echte Call
                                    // kommt später.
                                    // ABER: für ein nacktes "sin" ohne () wäre das falsch,
                                    // aber so etwas wollen wir eh nicht erlauben.
                                }
                                else
                                {
                                    // Variable
                                    if (namedValues.TryGetValue(marker.Name, out object obj))
                                    {
                                        stack.Push(obj);
                                    }
                                    else if (marker.Name == "pi")
                                    {
                                        stack.Push(Math.PI);
                                    }
                                    else if (marker.Name == "e")
                                    {
                                        stack.Push(Math.E);
                                    }
                                    else if (marker.Name == "Math")
                                    {
                                        stack.Push(new MathStub());
                                    }
                                    else throw new Exception($"Unknown name '{marker.Name}'.");

                                }
                            }
                            break;
                        }

                    case FunctionCallMarker call:
                        {
                            if (stack.Count < call.ArgCount)
                                throw new Exception(
                                    $"Function {call.Name} expects {call.ArgCount} argument(s), but only {stack.Count} are present.");

                            // Argumente rückwärts vom Stack holen
                            var argsReversed = new List<object>();
                            for (int k = 0; k < call.ArgCount; k++)
                                argsReversed.Add(stack.Pop());

                            // wieder in richtige Reihenfolge bringen (erstes Argument zuerst)
                            argsReversed.Reverse();
                            var args = argsReversed.ToArray();

                            object fres = null;

                            if (call.IsObjectMember)
                            {
                                object toCallWith = stack.Pop();
                                // The '.' operator only knows the name, so it hands over the first method of that name.
                                // Choose among all overloads the one whose parameters accept the arguments.
                                object target = toCallWith is ObjectMethodPair om ? om.obj : toCallWith;
                                MethodInfo? toCall = null;
                                object?[]? coercedArgs = null;
                                MethodInfo[] methods = CandidateMethods(target.GetType());
                                for (int i = 0; i < methods.Length && toCall == null; i++)
                                {
                                    if (!string.Equals(methods[i].Name, call.Name, StringComparison.OrdinalIgnoreCase))
                                        continue;
                                    var parameters = methods[i].GetParameters();
                                    if (parameters.Length != call.ArgCount)
                                        continue;
                                    object?[] coerced = new object?[parameters.Length];
                                    bool ok = true;
                                    for (int j = 0; j < parameters.Length; j++)
                                    {
                                        if (!TryCoerceArg(args[j], parameters[j], out var c))
                                        {
                                            ok = false;
                                            break;
                                        }
                                        coerced[j] = c;
                                    }
                                    if (!ok) continue;
                                    toCall = methods[i];
                                    coercedArgs = coerced;
                                }
                                if (toCall == null)
                                    throw new Exception($"{target.GetType().Name} has no method {call.Name} accepting {call.ArgCount} argument(s) of the given types.");
                                fres = toCall.Invoke(target, coercedArgs);
                            }
                            else
                            {

                                switch (call.Name.ToLowerInvariant()) // GetExtent and getextent are the same function
                                {
                                    // 1-Argument-Funktionen (wie vorher)
                                    case "sin":
                                        CheckArgCount(call, args, 1);
                                        fres = GeometryOps.FuncSin(args[0]);
                                        break;

                                    case "cos":
                                        CheckArgCount(call, args, 1);
                                        fres = GeometryOps.FuncCos(args[0]);
                                        break;

                                    case "tan":
                                        CheckArgCount(call, args, 1);
                                        fres = GeometryOps.FuncTan(args[0]);
                                        break;

                                    case "sinh":
                                        CheckArgCount(call, args, 1);
                                        fres = Math.Sinh((double)args[0]);
                                        break;
                                    case "cosh":
                                        CheckArgCount(call, args, 1);
                                        fres = Math.Cosh((double)args[0]);
                                        break;
                                    case "tanh":
                                        CheckArgCount(call, args, 1);
                                        fres = Math.Tanh((double)args[0]);
                                        break;
                                    case "asin":
                                        CheckArgCount(call, args, 1);
                                        fres = Math.Asin((double)args[0]);
                                        break;
                                    case "acos":
                                        CheckArgCount(call, args, 1);
                                        fres = Math.Acos((double)args[0]);
                                        break;

                                    case "atan":
                                        CheckArgCount(call, args, 1);
                                        fres = GeometryOps.FuncAtan(args[0]);
                                        break;

                                    case "atan2":
                                        CheckArgCount(call, args, 2);
                                        fres = GeometryOps.FuncAtan2(args[0], args[1]);
                                        break;

                                    case "sqrt":
                                        CheckArgCount(call, args, 1);
                                        fres = GeometryOps.FuncSqrt(args[0]);
                                        break;

                                    case "pow":
                                        CheckArgCount(call, args, 2);
                                        fres = GeometryOps.Pow(args[0], args[1]);
                                        break;
                                    case "abs":
                                        CheckArgCount(call, args, 1);
                                        fres = GeometryOps.FuncAbs(args[0]);
                                        break;
                                    case "sign":
                                        CheckArgCount(call, args, 1);
                                        if (args[0] is IConvertible) fres = Math.Sign(Convert.ToDouble(args[0]));
                                        else throw new InvalidOperationException("sign(x): x must be a scalar.");
                                        break;
                                    case "len":
                                        CheckArgCount(call, args, 1);
                                        fres = GeometryOps.FuncLen(args[0]);
                                        break;
                                    case "defined":
                                        {   // defined("name"): whether a value with this name exists, e.g. an optional template parameter
                                            CheckArgCount(call, args, 1);
                                            if (args[0] is not string definedName) throw new Exception($"Function {call.Name} expects a name in quotes as argument.");
                                            fres = namedValues.ContainsKey(definedName);
                                        }
                                        break;
                                    case "ceil":
                                        CheckArgCount(call, args, 1);
                                        fres = (int)Math.Ceiling(Convert.ToDouble(args[0]));
                                        break;
                                    case "floor":
                                        CheckArgCount(call, args, 1);
                                        fres = (int)Math.Floor(Convert.ToDouble(args[0]));
                                        break;
                                    case "round":
                                        CheckArgCount(call, args, 1);
                                        fres = (int)Math.Round(Convert.ToDouble(args[0]));
                                        break;
                                    case "p":
                                        fres = MakePoint(args);
                                        break;
                                    case "v":
                                        fres = MakeVector(args);
                                        break;
                                    case "translate":
                                    case "move":
                                        {
                                            if (args.Length == 3) fres = ModOp.Translate((double)args[0], (double)args[1], (double)args[2]);
                                            else if (args.Length == 1 && args[0] is GeoVector v) fres = ModOp.Translate(v);
                                            else throw new Exception($"Function {call.Name} expects a vector or thre double values as argument.");
                                        }
                                        break;
                                    case "rotate":
                                        {
                                            if (args.Length == 3 && args[0] is GeoPoint p && args[1] is GeoVector v && args[2] is double d)
                                                fres = ModOp.Rotate(p, v, new SweepAngle(d));
                                            else throw new Exception($"Function {call.Name} expects a point (fixpoint), a vector (axis direction) and a double (rotation angle in radiants) as arguments.");
                                        }
                                        break;
                                    case "scale":
                                        {
                                            if (args.Length == 3 && args[0] is double fx && args[1] is double fy && args[2] is double fz) fres = ModOp.Scale(fx, fy, fz);
                                            else if (args.Length == 2 && args[0] is GeoPoint p && args[1] is double f) fres = ModOp.Scale(p, f);
                                            // and more configurations
                                            else throw new Exception($"Function {call.Name} expects a vector or three double values as argument.");
                                        }
                                        break;
                                    case "reflect":
                                        {
                                            if (args.Length == 2 && args[0] is GeoPoint origin && args[1] is GeoVector normal) 
                                                fres = ModOp.ReflectPlane(new Plane(origin,normal));
                                            // and more configurations
                                            else throw new Exception($"Function {call.Name} expects a point and a vector as argument.");
                                        }
                                        break;
                                    case "distance":
                                        CheckArgCount(call, args, 2);
                                        fres = GeometryOps.Distance(args[0], args[1]);
                                        break;
                                    case "normalize":
                                        CheckArgCount(call, args, 1);
                                        fres = GeometryOps.Normalize(args[0]);
                                        break;
                                    case "normal":
                                        CheckArgCount(call, args, 2);
                                        fres = GeometryOps.Normal(args[0], args[1]);
                                        break;
                                    case "farthest":
                                        CheckArgCount(call, args, 2);
                                        fres = GeometryOps.Farthest(args[0], args[1]);
                                        break;
                                    case "closest":
                                        CheckArgCount(call, args, 2);
                                        fres = GeometryOps.Closest(args[0], args[1]);
                                        break;
                                    case "min":
                                        {
                                            if (args.Length < 2) throw new Exception($"Function {call.Name} expects at least 2 argument(s), got: {args.Length}.");
                                            double min = double.MaxValue;
                                            bool intResult = true;
                                            for (int i = 0; i < args.Length; i++)
                                            {
                                                double ai = Convert.ToDouble(args[i], CultureInfo.InvariantCulture); // int arguments too, e.g. round(x)
                                                if (ai < min) min = ai;
                                                if (!(args[i] is int)) intResult = false;
                                            }
                                            if (intResult) fres = (int)min;
                                            else fres = min;
                                        }
                                        break;
                                    case "max":
                                        {
                                            if (args.Length < 2) throw new Exception($"Function {call.Name} expects at least 2 argument(s), got: {args.Length}.");
                                            double max = double.MinValue;
                                            bool intResult = true;
                                            for (int i = 0; i < args.Length; i++)
                                            {
                                                double ai = Convert.ToDouble(args[i], CultureInfo.InvariantCulture); // int arguments too, e.g. round(x)
                                                if (ai > max) max = ai;
                                                if (!(args[i] is int)) intResult = false;
                                            }
                                            if (intResult) fres = (int)max;
                                            else fres = max;
                                        }
                                        break;
                                    case "random":
                                        fres = FuncRandom(call, args);
                                        break;
                                    case "count":
                                        // a single object counts as a list with one element, like in '[...]'
                                        CheckArgCount(call, args, 1);
                                        if (args[0] is System.Collections.ICollection collection && args[0] is not string) fres = collection.Count;
                                        else if (args[0] != null && args[0] is not string && !IsNumeric(args[0])) fres = 1;
                                        else throw new Exception($"Function {call.Name} expects a list or an object as argument.");
                                        break;
                                    case "type":
                                        CheckArgCount(call, args, 1);
                                        fres = CurveOps.TypeName(args[0]);
                                        break;
                                    case "vertices":
                                        if (args.Length < 1 || args.Length > 2) throw new Exception($"Function {call.Name} expects 1 or 2 argument(s), got: {args.Length}.");
                                        fres = CurveOps.Vertices(args[0], args.Length == 2 ? Convert.ToDouble(args[1], CultureInfo.InvariantCulture) : 0.0);
                                        break;
                                    case "getcommonplane":
                                        CheckArgCount(call, args, 1);
                                        fres = CurveOps.CommonPlane(args[0]);
                                        break;
                                    case "makepath":
                                        CheckArgCount(call, args, 1);
                                        fres = CurveOps.MakePath(args[0]);
                                        break;
                                    case "getextent":
                                        CheckArgCount(call, args, 1);
                                        fres = CurveOps.Extent(args[0]);
                                        break;
                                    case "arclength":
                                        fres = FuncArcLength(call, args);
                                        break;
                                    case "near":
                                        {
                                            if (args.Length < 2 || args.Length > 3) throw new Exception($"Function {call.Name} expects at least 2 argument(s), got: {args.Length}.");
                                            if (args.Length == 2) fres = Math.Abs(((double)args[0]) - ((double)args[1])) < 1e-6;
                                            else if (args.Length == 3) fres = Math.Abs(((double)args[0]) - ((double)args[1])) < (double)args[2];
                                        }
                                        break;
                                    default:
                                        throw new Exception($"Unknown function '{call.Name}'.");
                                }
                            }

                            stack.Push(fres);
                            break;
                        }

                    default:
                        throw new Exception($"Unexpected RPN element: {item}");
                }
            }

            if (stack.Count != 1)
                throw new Exception("Expression incomplete or overdetermined.");

            return stack.Pop();
        }

        /// <summary>
        /// The property <paramref name="name"/> (case insensitive) of <paramref name="type"/>, looked up in the interfaces
        /// first: many curves implement ICurve explicitly (e.g. BSpline.StartPoint, Line.Length), and a public member of
        /// the same name may mean something else (BSpline.PointAt takes a knot parameter, ICurve.PointAt a position in
        /// [0, 1]). For implicitly implemented members both are the same.
        /// </summary>
        private static PropertyInfo? FindProperty(Type type, string name)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase;
            foreach (Type itf in type.GetInterfaces())
            {
                PropertyInfo? pi = itf.GetProperty(name, flags);
                if (pi != null && pi.GetIndexParameters().Length == 0) return pi;
            }
            return type.GetProperty(name, flags | BindingFlags.NonPublic);
        }

        /// <summary>The methods an expression may call on an object of <paramref name="type"/>: those of its interfaces
        /// first (see <see cref="FindProperty"/>), then those of the type itself.</summary>
        private static MethodInfo[] CandidateMethods(Type type)
        {
            List<MethodInfo> res = new List<MethodInfo>();
            foreach (Type itf in type.GetInterfaces()) res.AddRange(itf.GetMethods(BindingFlags.Public | BindingFlags.Instance));
            res.AddRange(type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance));
            return res.ToArray();
        }

        /// <summary>
        /// The element <paramref name="index"/> of <paramref name="list"/>, zero-based; a negative index counts from the
        /// end, -1 is the last element. A single object counts as a list with one element, like everywhere in the
        /// MCP server, where a list of one object and the object itself are the same.
        /// </summary>
        private static object ElementAt(object list, object index)
        {
            if (!IsNumeric(index)) throw new Exception($"The index in '[...]' must be a number, but is {index ?? "null"}.");
            double d = Convert.ToDouble(index, CultureInfo.InvariantCulture);
            if (d != Math.Floor(d)) throw new Exception($"The index in '[...]' must be a whole number, but is {d.ToString(CultureInfo.InvariantCulture)}.");
            if (list is string || list is not System.Collections.IList items)
            {
                if (list == null) throw new Exception("'[...]' cannot index null.");
                items = new object[] { list };
            }
            int i = (int)d;
            if (i < 0) i += items.Count;
            if (i < 0 || i >= items.Count)
                throw new Exception($"Index {d.ToString(CultureInfo.InvariantCulture)} is out of range: the list has {items.Count} element(s).");
            return items[i];
        }

        /// <summary>
        /// arclength(points) is the length of the polyline through a list of points, arclength(points, i) the length
        /// from the first point to point i (zero-based, a negative index counts from the end like in '[...]'). With
        /// arclength(points, i) / arclength(points) a value can change linearly along a polyline, independent of the
        /// lengths of its segments.
        /// </summary>
        private static object FuncArcLength(FunctionCallMarker call, object[] args)
        {
            if (args.Length < 1 || args.Length > 2) throw new Exception($"Function {call.Name} expects 1 or 2 argument(s), got: {args.Length}.");
            if (args[0] is string || args[0] is not System.Collections.IList items) throw new Exception($"Function {call.Name}: the first argument must be a list of points.");
            int end = items.Count - 1;
            if (args.Length == 2)
            {
                if (!IsNumeric(args[1])) throw new Exception($"Function {call.Name}: the index must be a number, but is {args[1] ?? "null"}.");
                double d = Convert.ToDouble(args[1], CultureInfo.InvariantCulture);
                if (d != Math.Floor(d)) throw new Exception($"Function {call.Name}: the index must be a whole number, but is {d.ToString(CultureInfo.InvariantCulture)}.");
                end = (int)d;
                if (end < 0) end += items.Count;
                if (end < 0 || end >= items.Count) throw new Exception($"Function {call.Name}: index {d.ToString(CultureInfo.InvariantCulture)} is out of range, the list has {items.Count} element(s).");
            }
            double length = 0.0;
            for (int i = 1; i <= end; i++)
            {
                if (items[i - 1] is GeoPoint p1 && items[i] is GeoPoint p2) length += p1 | p2;
                else if (items[i - 1] is GeoPoint2D q1 && items[i] is GeoPoint2D q2) length += q1 | q2;
                else throw new Exception($"Function {call.Name}: the list must contain points only.");
            }
            return length;
        }

        private static readonly Random sharedRandom = new Random();

        /// <summary>
        /// random() and random(min, max) return a different value on every evaluation; random(seed) and
        /// random(min, max, seed) are pure functions of the seed: the same seed always yields the same value, on every
        /// machine and in every run, so templates stay reproducible. Use different seeds (e.g. seed + i) for independent
        /// values. The result lies in [0, 1) or [min, max).
        /// </summary>
        private static object FuncRandom(FunctionCallMarker call, object[] args)
        {
            if (args.Length > 3) throw new Exception($"Function {call.Name} expects 0 to 3 argument(s), got: {args.Length}.");
            for (int i = 0; i < args.Length; i++)
            {
                if (!IsNumeric(args[i])) throw new Exception($"Function {call.Name}: all arguments must be numbers, argument {i + 1} is {args[i] ?? "null"}.");
            }
            double unit;
            if (args.Length == 1 || args.Length == 3)
            {
                double seed = Convert.ToDouble(args[args.Length - 1], CultureInfo.InvariantCulture);
                unit = SeededUnitRandom(seed);
            }
            else
            {
                lock (sharedRandom) unit = sharedRandom.NextDouble();
            }
            if (args.Length < 2) return unit;
            double min = Convert.ToDouble(args[0], CultureInfo.InvariantCulture);
            double max = Convert.ToDouble(args[1], CultureInfo.InvariantCulture);
            return min + unit * (max - min);
        }

        /// <summary>
        /// A value in [0, 1) that depends only on <paramref name="seed"/>. Uses the SplitMix64 finalizer on the bits of the
        /// seed instead of System.Random, whose sequence is not guaranteed to stay the same across .NET versions and which
        /// only takes integer seeds.
        /// </summary>
        private static double SeededUnitRandom(double seed)
        {
            if (seed == 0.0) seed = 0.0; // -0.0 and 0.0 are the same seed
            ulong z = unchecked((ulong)BitConverter.DoubleToInt64Bits(seed) + 0x9E3779B97F4A7C15UL);
            z = unchecked((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL);
            z = unchecked((z ^ (z >> 27)) * 0x94D049BB133111EBUL);
            z ^= z >> 31;
            return (z >> 11) * (1.0 / (1UL << 53)); // the upper 53 bits give an evenly spaced double in [0, 1)
        }

        private static bool IsNumeric(object b)
        {
            return b is byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal;
        }

        private static void CheckArgCount(FunctionCallMarker call, object[] args, int expected)
        {
            if (args.Length != expected)
                throw new Exception($"Function {call.Name} expects {expected} argument(s), got: {args.Length}.");
        }

        private static object MakePoint(object[] args)
        {
            if (args.Length == 2)
            {
                if (!(args[0] is double a0) || !(args[1] is double a1))
                    throw new Exception("p(x,y): all arguments must be scalar.");
                return new GeoPoint2D(a0, a1);
            }
            else
            {
                // alle müssen Skalar sein
                if (!(args[0] is double a0) || !(args[1] is double a1) || !(args[2] is double a2))
                    throw new Exception("p(x,y,z): all arguments must be scalar.");

                return new GeoPoint(a0, a1, a2);
            }
        }

        private static object MakeVector(object[] args)
        {
            if (args.Length == 2)
            {
                if (!(args[0] is double a0) || !(args[1] is double a1))
                    throw new Exception("v(x,y): all arguments must be scalar.");
                return new GeoVector2D(a0, a1);
            }
            else
            {
                // alle müssen Skalar sein
                if (!(args[0] is double a0) || !(args[1] is double a1) || !(args[2] is double a2))
                    throw new Exception("v(x,y,z): all arguments must be scalar.");

                return new GeoVector(a0, a1, a2);
            }
        }

    }

    #endregion
}
