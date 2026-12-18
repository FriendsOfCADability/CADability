using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using CADability.GeoObject;
using System.Reflection;

namespace CADability
{
    /// <summary>
    /// Stroke fonts: fonts whose glyphs are single lines instead of filled outlines, like the SHX fonts of AutoCAD. They are
    /// made from the Hershey fonts (see <c>HERSHEY-FONTS.txt</c> in the package) and come with CADability, so they are
    /// available on every platform without any installed font. <see cref="Text"/> and dimensions use them like any other
    /// font, by one of the <see cref="FamilyNames"/> or by the name of an SHX font (e.g. "txt", "romans" or "isocp.shx"),
    /// which is what a DXF or DWG file names for its texts. A stroke font is only used when <see cref="FontProvider.Current"/>
    /// does not know the name itself.
    /// <para>
    /// The Hershey fonts have the characters of ASCII. The letters of the Latin alphabets of Europe (Latin-1 and Latin
    /// Extended-A: letters with accents, ß, Æ, Ø, Ł, ...), the usual quotation marks and dashes and the symbols of technical
    /// drawings (°, ±, ⌀, ², ³, µ, ×, €, ...) are composed from them. Other characters are taken from the default font of
    /// <see cref="FontProvider.Current"/>, scaled to the same height of the capitals.
    /// </para>
    /// </summary>
    public static class StrokeFonts
    {
        /// <summary>The Hershey font "Roman Simplex", a single stroke font like the SHX fonts txt, romans and isocp.</summary>
        public const string Simplex = "Hershey Simplex";
        /// <summary>The Hershey font "Roman Duplex", with double strokes like the SHX fonts romand and isoct.</summary>
        public const string Duplex = "Hershey Duplex";
        /// <summary>The Hershey font "Times Roman", with serifs like the SHX font romanc.</summary>
        public const string Complex = "Hershey Complex";
        /// <summary>The Hershey font "Futura Light", a single stroke font like the SHX font simplex.</summary>
        public const string Sans = "Hershey Sans";
        /// <summary>The Hershey font "Script Simplex", like the SHX font scripts.</summary>
        public const string Script = "Hershey Script";
        /// <summary>The Hershey font "Cursive", like the SHX font scriptc.</summary>
        public const string Cursive = "Hershey Cursive";

        private sealed class Family
        {
            public readonly string Name, Resource, Shx;
            public StrokeFontData Data; // loaded on demand
            public readonly StrokeFontFace[] Faces = new StrokeFontFace[4]; // bold (1) and italic (2), made on demand
            public Family(string name, string resource, string shx)
            {
                Name = name;
                Resource = resource;
                Shx = shx;
            }
        }
        private static readonly Family[] families =
        {
            new Family(Simplex, "rowmans", "romans"),
            new Family(Duplex, "rowmand", "romand"),
            new Family(Complex, "timesr", "romanc"),
            new Family(Sans, "futural", "simplex"),
            new Family(Script, "scripts", "scripts"),
            new Family(Cursive, "cursive", "scriptc"),
        };
        private static readonly object sync = new object();
        private static readonly Dictionary<string, (string family, bool italic)> shxSubstitutes = DefaultShxSubstitutes();

        private static Dictionary<string, (string family, bool italic)> DefaultShxSubstitutes()
        {
            Dictionary<string, (string, bool)> res = new Dictionary<string, (string, bool)>(StringComparer.OrdinalIgnoreCase);
            foreach (string n in new[] { "txt", "romans", "monotxt", "iso", "isocp", "isocp2", "isocp3", "isocpeur", "iso3098", "iso3098b" }) res[n] = (Simplex, false);
            foreach (string n in new[] { "isocpi", "isocp2i", "isocp3i", "isocpeui", "italic" }) res[n] = (Simplex, true);
            res["simplex"] = (Sans, false);
            foreach (string n in new[] { "romand", "isoct", "isoct2", "isoct3", "isocteur" }) res[n] = (Duplex, false);
            foreach (string n in new[] { "isocti", "isoct2i", "isoct3i", "isocteui" }) res[n] = (Duplex, true);
            foreach (string n in new[] { "romanc", "romant", "complex" }) res[n] = (Complex, false);
            foreach (string n in new[] { "italicc", "italict" }) res[n] = (Complex, true);
            res["scripts"] = (Script, false);
            res["scriptc"] = (Cursive, false);
            return res;
        }

        /// <summary>
        /// The names of the stroke font families, e.g. for a list to choose from.
        /// </summary>
        public static string[] FamilyNames => families.Select(f => f.Name).ToArray();
        /// <summary>
        /// The SHX fonts that have a stroke font as substitute (see <see cref="SetShxSubstitute"/>), each with ".shx", e.g.
        /// "txt.shx" and "romans.shx", sorted. A text with one of these names as its font is drawn with the substitute and
        /// written to a DXF file with that SHX font, so a font list that offers them lets a user write with the SHX fonts of
        /// AutoCAD.
        /// </summary>
        public static string[] ShxNames
        {
            get
            {
                lock (sync)
                {
                    return shxSubstitutes.Keys.Select(k => k + ".shx").OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
                }
            }
        }

        /// <summary>
        /// Returns the face of the stroke font <paramref name="name"/>, which is one of the <see cref="FamilyNames"/> or the
        /// name of an SHX font with a substitute (see <see cref="SetShxSubstitute"/>), with or without ".shx", not case
        /// sensitive. Returns null for any other name.
        /// </summary>
        /// <param name="name">The name of the font</param>
        /// <param name="bold">Bold requested: the strokes are drawn twice, a little apart</param>
        /// <param name="italic">Italic requested: the glyphs are slanted. An SHX font that is italic itself (e.g. "italicc")
        /// is always italic.</param>
        public static FontFace GetFace(string name, bool bold, bool italic)
        {
            Family family = Resolve(name, out bool shxItalic);
            if (family == null) return null;
            italic |= shxItalic;
            int index = (bold ? 1 : 0) | (italic ? 2 : 0);
            lock (sync)
            {
                if (family.Faces[index] == null)
                {
                    if (family.Data == null) family.Data = StrokeFontData.Load(family.Resource);
                    family.Faces[index] = new StrokeFontFace(family.Data, family.Name, bold, italic);
                }
                return family.Faces[index];
            }
        }
        /// <summary>
        /// True if <paramref name="name"/> names a stroke font, see <see cref="GetFace"/>.
        /// </summary>
        public static bool IsStrokeFont(string name)
        {
            return Resolve(name, out _) != null;
        }
        /// <summary>
        /// Sets the stroke font that is used for the SHX font <paramref name="shxName"/> (with or without ".shx", not case
        /// sensitive), or removes the substitute with <paramref name="family"/> null. By default the common SHX fonts of
        /// AutoCAD have a substitute: txt, romans, isocp and the like are drawn with <see cref="Simplex"/>, simplex with
        /// <see cref="Sans"/>, romand and isoct with <see cref="Duplex"/>, romanc with <see cref="Complex"/>, scripts with
        /// <see cref="Script"/> and scriptc with <see cref="Cursive"/>. The cached glyphs are cleared, so that texts are
        /// rebuilt with the new font, like <see cref="Text.ClearFontCache"/>.
        /// </summary>
        /// <param name="shxName">The name of the SHX font</param>
        /// <param name="family">One of the <see cref="FamilyNames"/>, or null</param>
        /// <param name="italic">True to slant the glyphs</param>
        /// <exception cref="ArgumentException">when <paramref name="family"/> is not one of the <see cref="FamilyNames"/></exception>
        public static void SetShxSubstitute(string shxName, string family, bool italic = false)
        {
            if (string.IsNullOrWhiteSpace(shxName)) throw new ArgumentException("The name of the SHX font is missing.", nameof(shxName));
            string key = WithoutShx(shxName);
            lock (sync)
            {
                if (family == null) shxSubstitutes.Remove(key);
                else
                {
                    Family f = families.FirstOrDefault(x => string.Equals(x.Name, family, StringComparison.OrdinalIgnoreCase));
                    if (f == null) throw new ArgumentException("\"" + family + "\" is not a stroke font.", nameof(family));
                    shxSubstitutes[key] = (f.Name, italic);
                }
            }
            FontCache.GlobalFontCache.Clear();
        }
        /// <summary>
        /// Returns the stroke font that is used for the SHX font <paramref name="shxName"/>, see <see cref="SetShxSubstitute"/>.
        /// </summary>
        /// <returns>false when the SHX font has no substitute</returns>
        public static bool TryGetShxSubstitute(string shxName, out string family, out bool italic)
        {
            family = null;
            italic = false;
            if (string.IsNullOrWhiteSpace(shxName)) return false;
            lock (sync)
            {
                if (!shxSubstitutes.TryGetValue(WithoutShx(shxName), out (string family, bool italic) found)) return false;
                family = found.family;
                italic = found.italic;
                return true;
            }
        }
        /// <summary>
        /// The name of the SHX font (without ".shx") a DXF file should name for the font <paramref name="fontName"/>: the
        /// name itself if it is the name of an SHX font, the SHX font that is most like a stroke font family for its family
        /// name, and null if <paramref name="fontName"/> is no stroke font.
        /// </summary>
        internal static string ShxFileName(string fontName)
        {
            if (string.IsNullOrWhiteSpace(fontName)) return null;
            string key = WithoutShx(fontName);
            Family family = families.FirstOrDefault(f => string.Equals(f.Name, key, StringComparison.OrdinalIgnoreCase));
            if (family != null) return family.Shx;
            lock (sync)
            {
                if (shxSubstitutes.ContainsKey(key)) return key;
            }
            return null;
        }
        private static Family Resolve(string name, out bool italic)
        {
            italic = false;
            if (string.IsNullOrWhiteSpace(name)) return null;
            string key = WithoutShx(name);
            Family family = families.FirstOrDefault(f => string.Equals(f.Name, key, StringComparison.OrdinalIgnoreCase));
            if (family != null) return family;
            lock (sync)
            {
                if (!shxSubstitutes.TryGetValue(key, out (string family, bool italic) found)) return null;
                italic = found.italic;
                return families.First(f => f.Name == found.family);
            }
        }
        private static string WithoutShx(string name)
        {
            name = name.Trim();
            if (name.EndsWith(".shx", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
            return name;
        }

        // The symbol the SHX font gdt shows for each small letter a to z
        private const string gdtSymbols = "\u2220\u27C2\u23E5\u2313\u25CB\u2225\u232D\u2197\u232F\u2316\u2312\u24C1\u24C2\u2300\u25A1\u24C5\u2104\u25CE\u24C8\u2330\u23E4\u2334\u2335\u21A7\u2332\u2333";
        /// <summary>
        /// True if <paramref name="name"/> is the SHX font gdt (or one of its variants gdt_iv25 and gdt_iv50), which
        /// shows the symbols of geometric tolerancing instead of the small letters, see <see cref="FromGdtFont"/>.
        /// </summary>
        internal static bool IsGdtFont(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            string key = WithoutShx(name);
            return key.Equals("gdt", StringComparison.OrdinalIgnoreCase)
                || key.StartsWith("gdt_", StringComparison.OrdinalIgnoreCase);
        }
        /// <summary>
        /// A text written in the SHX font gdt with the symbols it shows as Unicode characters: "a" is angularity (∠), "n"
        /// the diameter (⌀), "x" the depth (↧) and so on. The stroke fonts draw these characters. Capitals, digits and
        /// all other characters are the same in gdt.
        /// </summary>
        internal static string FromGdtFont(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            char[] res = text.ToCharArray();
            for (int i = 0; i < res.Length; ++i)
            {
                if (res[i] >= 'a' && res[i] <= 'z') res[i] = gdtSymbols[res[i] - 'a'];
            }
            return new string(res);
        }
        /// <summary>
        /// The small letter for which the SHX font gdt shows <paramref name="symbol"/>, the reverse of
        /// <see cref="FromGdtFont"/>.
        /// </summary>
        /// <returns>false if gdt has no such symbol</returns>
        internal static bool TryGetGdtLetter(char symbol, out char letter)
        {
            int index = gdtSymbols.IndexOf(symbol);
            letter = index >= 0 ? (char)('a' + index) : '\0';
            return index >= 0;
        }
    }

    /// <summary>
    /// A glyph of a stroke font in the coordinates of the Hershey fonts: y downwards, the baseline at 9, the capitals from
    /// -12 to 9, the advance from <see cref="Left"/> to <see cref="Right"/>. Each stroke is a polyline (x0, y0, x1, y1, ...).
    /// </summary>
    internal sealed class StrokeGlyph
    {
        public readonly double Left, Right;
        public readonly double[][] Strokes;
        public StrokeGlyph(double left, double right, IEnumerable<double[]> strokes)
        {
            Left = left;
            Right = right;
            Strokes = strokes.Where(s => s.Length >= 4).ToArray();
        }
        public double MinX => Strokes.Length == 0 ? 0.0 : Strokes.Min(s => Xs(s).Min());
        public double MaxX => Strokes.Length == 0 ? 0.0 : Strokes.Max(s => Xs(s).Max());
        public double MinY => Strokes.Length == 0 ? 0.0 : Strokes.Min(s => Ys(s).Min());
        public double MaxY => Strokes.Length == 0 ? 0.0 : Strokes.Max(s => Ys(s).Max());
        public double CenterX => (MinX + MaxX) / 2.0;
        public double CenterY => (MinY + MaxY) / 2.0;
        internal static IEnumerable<double> Xs(double[] s)
        {
            for (int i = 0; i < s.Length; i += 2) yield return s[i];
        }
        internal static IEnumerable<double> Ys(double[] s)
        {
            for (int i = 1; i < s.Length; i += 2) yield return s[i];
        }
        public IEnumerable<double[]> Moved(double dx, double dy)
        {
            return Mapped((x, y) => (x + dx, y + dy));
        }
        public IEnumerable<double[]> Mapped(Func<double, double, (double x, double y)> map)
        {
            foreach (double[] s in Strokes)
            {
                double[] res = new double[s.Length];
                for (int i = 0; i < s.Length; i += 2)
                {
                    (double x, double y) = map(s[i], s[i + 1]);
                    res[i] = x;
                    res[i + 1] = y;
                }
                yield return res;
            }
        }
        /// <summary>
        /// The x of the longest vertical line of the glyph, e.g. the stem of "l" or "D", or null if there is none.
        /// </summary>
        public double? StemX
        {
            get
            {
                double best = 0.0;
                double? res = null;
                foreach (double[] s in Strokes)
                {
                    for (int i = 2; i < s.Length; i += 2)
                    {
                        double dy = Math.Abs(s[i + 1] - s[i - 1]);
                        if (Math.Abs(s[i] - s[i - 2]) < 1e-6 && dy > best)
                        {
                            best = dy;
                            res = s[i];
                        }
                    }
                }
                return res;
            }
        }
    }

    /// <summary>
    /// The glyphs of a stroke font: the ASCII characters of a Hershey font (a jhf file) and the characters composed from them.
    /// </summary>
    internal sealed class StrokeFontData
    {
        private readonly StrokeGlyph[] ascii; // the characters 32 to 127
        private readonly Dictionary<int, StrokeGlyph> composed = new Dictionary<int, StrokeGlyph>(); // null: not in this font
        /// <summary>The top of the capitals ("H")</summary>
        public readonly double CapTop;
        /// <summary>The top of the small letters ("x")</summary>
        public readonly double XTop;
        /// <summary>The height of the hyphen</summary>
        public readonly double HyphenY;
        /// <summary>The lowest point of all glyphs below the baseline</summary>
        public readonly double Bottom;
        public const double Baseline = 9.0;

        private StrokeFontData(StrokeGlyph[] ascii)
        {
            this.ascii = ascii;
            CapTop = A('H').Strokes.Length > 0 ? A('H').MinY : -12.0;
            XTop = A('x').Strokes.Length > 0 ? A('x').MinY : -5.0;
            HyphenY = A('-').Strokes.Length > 0 ? A('-').CenterY : 0.0;
            Bottom = ascii.Where(g => g.Strokes.Length > 0).Select(g => g.MaxY).DefaultIfEmpty(16.0).Max();
        }
        /// <summary>
        /// Reads the jhf file that is embedded as resource "CADability.StrokeFonts.<paramref name="name"/>.jhf".
        /// </summary>
        public static StrokeFontData Load(string name)
        {
            using (Stream stream = typeof(StrokeFontData).Assembly.GetManifestResourceStream("CADability.StrokeFonts." + name + ".jhf"))
            {
                if (stream == null) throw new InvalidOperationException("The stroke font " + name + " is missing in CADability.");
                using (StreamReader reader = new StreamReader(stream))
                {
                    return Parse(reader);
                }
            }
        }
        /// <summary>
        /// Parses a font in James Hurt's format: per glyph a number (5 columns), the number of coordinate pairs including
        /// the pair of the left and right bounds (3 columns) and the pairs, each coordinate a character with 'R' at 0;
        /// " R" lifts the pen. A long glyph may continue on the next lines. The glyphs are the ASCII characters from 32 on.
        /// </summary>
        public static StrokeFontData Parse(TextReader reader)
        {
            List<StrokeGlyph> glyphs = new List<StrokeGlyph>();
            string pending = null;
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                pending = pending == null ? line : pending + line;
                if (pending.Trim().Length == 0)
                {
                    pending = null;
                    continue;
                }
                if (pending.Length < 8) continue;
                int count = int.Parse(pending.Substring(5, 3).Trim(), CultureInfo.InvariantCulture);
                if (pending.Length < 8 + 2 * count) continue;
                glyphs.Add(ParseGlyph(pending.Substring(8, 2 * count)));
                pending = null;
            }
            while (glyphs.Count < 96) glyphs.Add(new StrokeGlyph(-8, 8, new double[0][]));
            return new StrokeFontData(glyphs.Take(96).ToArray());
        }
        private static StrokeGlyph ParseGlyph(string data)
        {
            List<double[]> strokes = new List<double[]>();
            List<double> current = new List<double>();
            for (int i = 2; i + 1 < data.Length; i += 2)
            {
                if (data[i] == ' ' && data[i + 1] == 'R')
                {
                    strokes.Add(current.ToArray());
                    current.Clear();
                }
                else
                {
                    current.Add(data[i] - 'R');
                    current.Add(data[i + 1] - 'R');
                }
            }
            strokes.Add(current.ToArray());
            return new StrokeGlyph(data[0] - 'R', data[1] - 'R', strokes);
        }

        private StrokeGlyph A(char c)
        {
            return ascii[c - 32];
        }
        /// <summary>
        /// The glyph of the character <paramref name="codePoint"/>, or null if this font has none.
        /// </summary>
        public StrokeGlyph GetGlyph(int codePoint)
        {
            if (codePoint >= 32 && codePoint < 127) return ascii[codePoint - 32];
            lock (composed)
            {
                if (!composed.TryGetValue(codePoint, out StrokeGlyph res))
                {
                    try
                    {
                        res = Compose(codePoint);
                    }
                    catch (Exception ex) when (!(ex is System.Threading.ThreadAbortException))
                    {   // a character that cannot be composed is taken from the fallback font
                        res = null;
                    }
                    composed[codePoint] = res;
                }
                return res;
            }
        }

        // The letters with diacritical marks: the letter, its base letter and the mark: g grave, a acute, c circumflex,
        // t tilde, d diaeresis, r ring, e cedilla, v caron, m macron, o ogonek, p dot above, b breve, h double acute,
        // k comma below
        private const string Decompositions =
            "ÀAgÁAaÂAcÃAtÄAdÅArÇCeÈEgÉEaÊEcËEdÌIgÍIaÎIcÏIdÑNtÒOgÓOaÔOcÕOtÖOdÙUgÚUaÛUcÜUdÝYa" +
            "àagáaaâacãatäadåarçceèegéeaêecëedìigíiaîicïidñntòogóoaôocõotöodùugúuaûucüudýyaÿyd" +
            "ĀAmāamĂAbăabĄAoąaoĆCaćcaĈCcĉccĊCpċcpČCvčcvĎDvďdvĒEmēemĔEbĕebĖEpėepĘEoęeoĚEvěev" +
            "ĜGcĝgcĞGbğgbĠGpġgpĢGeģgeĤHcĥhcĨItĩitĪImīimĬIbĭibĮIoįioİIpĴJcĵjcĶKeķkeĹLaĺlaĻLeļle" +
            "ĽLvľlvŃNańnaŅNeņneŇNvňnvŌOmōomŎObŏobŐOhőohŔRaŕraŖReŗreŘRvřrvŚSaśsaŜScŝscŞSeşseŠSvšsv" +
            "ŢTeţteŤTvťtvŨUtũutŪUmūumŬUbŭubŮUrůurŰUhűuhŲUoųuoŴWcŵwcŶYcŷycŸYdŹZaźzaŻZpżzpŽZvžzv" +
            "ȘSkșskȚTkțtk";
        private static Dictionary<int, (char letter, char mark)> decompositions;
        private static Dictionary<int, (char letter, char mark)> DecompositionTable
        {
            get
            {
                if (decompositions == null)
                {
                    Dictionary<int, (char, char)> res = new Dictionary<int, (char, char)>();
                    for (int i = 0; i + 2 < Decompositions.Length; i += 3) res[Decompositions[i]] = (Decompositions[i + 1], Decompositions[i + 2]);
                    decompositions = res;
                }
                return decompositions;
            }
        }

        private StrokeGlyph Compose(int c)
        {
            if (DecompositionTable.TryGetValue(c, out (char letter, char mark) d)) return WithMark(d.letter, d.mark);
            double mid = (CapTop + Baseline) / 2.0; // the middle of the capitals
            double xmid = (XTop + Baseline) / 2.0; // the middle of the small letters
            switch (c)
            {
                case 0xA0: return A(' '); // no-break space
                case 0xAD: return new StrokeGlyph(0, 0, new double[0][]); // soft hyphen: only shown where a line is broken
                case 0x2010: // hyphen
                case 0x2011: // non-breaking hyphen
                case 0x2212: // minus
                    return A('-');
                case 0x2013: return new StrokeGlyph(-12, 12, new[] { L(-10, HyphenY, 10, HyphenY) }); // en dash
                case 0x2014: return new StrokeGlyph(-17, 17, new[] { L(-16, HyphenY, 16, HyphenY) }); // em dash
                case 0x2026: // horizontal ellipsis
                    return new StrokeGlyph(-10, 10, Dot(-6, Baseline).Concat(Dot(0, Baseline)).Concat(Dot(6, Baseline)));
                case 0x2022: // bullet
                    return new StrokeGlyph(-5, 5, new[] { Circle(0, xmid, 2.0), Circle(0, xmid, 1.3), Circle(0, xmid, 0.6) });
                case 0xB7: // middle dot
                case 0x2219: // bullet operator
                    return new StrokeGlyph(A('.').Left, A('.').Right, Dot(0, xmid));
                case 0x2019: return A('\''); // right single quotation mark, apostrophe
                case 0x2018: return Turned(A('\'')); // left single quotation mark
                case 0x201A: return A(','); // single low-9 quotation mark
                case 0x201D: return Twice(A('\'')); // right double quotation mark
                case 0x201C: return Twice(Turned(A('\''))); // left double quotation mark
                case 0x201E: return Twice(A(',')); // double low-9 quotation mark
                case 0x2032: return new StrokeGlyph(-4, 4, new[] { L(1, CapTop, -1, CapTop + 5) }); // prime
                case 0x2033: return new StrokeGlyph(-6, 6, new[] { L(-0.5, CapTop, -2.5, CapTop + 5), L(2.5, CapTop, 0.5, CapTop + 5) }); // double prime
                case 0x2039: return new StrokeGlyph(-5, 5, new[] { Chevron(0, xmid, 1) }); // ‹
                case 0x203A: return new StrokeGlyph(-5, 5, new[] { Chevron(0, xmid, -1) }); // ›
                case 0xAB: return new StrokeGlyph(-7, 7, new[] { Chevron(-2.5, xmid, 1), Chevron(2.5, xmid, 1) }); // «
                case 0xBB: return new StrokeGlyph(-7, 7, new[] { Chevron(-2.5, xmid, -1), Chevron(2.5, xmid, -1) }); // »
                case 0xA1: return UpsideDown(A('!')); // ¡
                case 0xBF: return UpsideDown(A('?')); // ¿
                case 0xA2: // cent
                    {
                        StrokeGlyph cc = A('c');
                        return new StrokeGlyph(cc.Left, cc.Right, cc.Strokes.Concat(new[] { L(cc.CenterX, XTop - 2.5, cc.CenterX, Baseline + 2.5) }));
                    }
                case 0xA5: // yen
                    {
                        StrokeGlyph y = A('Y');
                        double x = y.StemX ?? y.CenterX;
                        return new StrokeGlyph(y.Left, y.Right, y.Strokes.Concat(new[] { L(x - 5, mid + 1.5, x + 5, mid + 1.5), L(x - 5, mid + 5, x + 5, mid + 5) }));
                    }
                case 0xA6: // broken bar
                    return new StrokeGlyph(-4, 4, new[] { L(0, CapTop - 3, 0, mid - 2), L(0, mid + 2, 0, Baseline + 3) });
                case 0xA8: return SpacingMark('d'); // diaeresis
                case 0xAF: return SpacingMark('m'); // macron
                case 0xB4: return SpacingMark('a'); // acute accent
                case 0x2C6: return SpacingMark('c'); // modifier letter circumflex
                case 0x2C7: return SpacingMark('v'); // caron
                case 0x2D8: return SpacingMark('b'); // breve
                case 0x2D9: return SpacingMark('p'); // dot above
                case 0x2DA: return SpacingMark('r'); // ring above
                case 0x2DC: return SpacingMark('t'); // small tilde
                case 0x2DD: return SpacingMark('h'); // double acute accent
                case 0xB8: return new StrokeGlyph(-5, 5, Cedilla(0)); // cedilla
                case 0x2DB: return new StrokeGlyph(-5, 5, Ogonek(0)); // ogonek
                case 0xAA: return Ordinal(A('a')); // feminine ordinal indicator
                case 0xBA: return Ordinal(A('o')); // masculine ordinal indicator
                case 0xAC: return new StrokeGlyph(-9, 9, new[] { P(-7, xmid - 2, 7, xmid - 2, 7, xmid + 2.5) }); // not sign
                case 0xB0: return new StrokeGlyph(-5, 5, new[] { Circle(0, CapTop + 3, 3) }); // degree
                case 0xB1: return new StrokeGlyph(-9, 9, new[] { L(0, mid - 7.5, 0, mid + 4.5), L(-6, mid - 1.5, 6, mid - 1.5), L(-6, Baseline, 6, Baseline) }); // plus-minus
                case 0xD7: return new StrokeGlyph(-8, 8, new[] { L(-4.5, mid - 4.5, 4.5, mid + 4.5), L(4.5, mid - 4.5, -4.5, mid + 4.5) }); // multiplication
                case 0xF7: return new StrokeGlyph(-9, 9, new[] { L(-6, mid, 6, mid) }.Concat(Dot(0, mid - 5)).Concat(Dot(0, mid + 5))); // division
                case 0xB5: // micro
                case 0x3BC: // small mu
                    {
                        StrokeGlyph u = A('u');
                        double x = u.MinX;
                        return new StrokeGlyph(u.Left, u.Right, u.Strokes.Concat(new[] { L(x, XTop, x, Bottom) }));
                    }
                case 0xB9: return Superscript(A('1'));
                case 0xB2: return Superscript(A('2'));
                case 0xB3: return Superscript(A('3'));
                case 0xBC: return Fraction(A('1'), A('4'));
                case 0xBD: return Fraction(A('1'), A('2'));
                case 0xBE: return Fraction(A('3'), A('4'));
                case 0xA9: return Circled(A('C')); // copyright
                case 0xAE: return Circled(A('R')); // registered
                case 0x2300: // diameter sign
                case 0x2205: // empty set
                    return new StrokeGlyph(-10, 10, new[] { Circle(0, mid, 7), L(-7, mid + 8, 7, mid - 8) });
                case 0x20AC: // euro
                    {
                        StrokeGlyph cc = A('C');
                        double x = cc.MinX, y = cc.CenterY;
                        return new StrokeGlyph(cc.Left - 2, cc.Right, cc.Strokes.Concat(new[] { L(x - 2.5, y - 2, x + 8, y - 2), L(x - 2.5, y + 2, x + 7, y + 2) }));
                    }
                case 0x2264: return new StrokeGlyph(-9, 9, new[] { P(6, mid - 8, -6, mid - 3, 6, mid + 2), L(-6, mid + 6, 6, mid + 6) }); // ≤
                case 0x2265: return new StrokeGlyph(-9, 9, new[] { P(-6, mid - 8, 6, mid - 3, -6, mid + 2), L(-6, mid + 6, 6, mid + 6) }); // ≥
                case 0x2260: return new StrokeGlyph(-9, 9, new[] { L(-6, mid - 2.5, 6, mid - 2.5), L(-6, mid + 2.5, 6, mid + 2.5), L(3, mid - 7, -3, mid + 7) }); // ≠
                case 0x2248: return new StrokeGlyph(-9, 9, new[] { Wave(0, mid - 2.5, 6), Wave(0, mid + 2.5, 6) }); // ≈
                case 0xC6: // Æ
                    {
                        StrokeGlyph e = A('E');
                        double s = e.StemX ?? e.MinX;
                        double crossbar = BarY(A('A'), mid + 3.5);
                        double legX = -8.0 * (crossbar - CapTop) / (Baseline - CapTop);
                        return new StrokeGlyph(-11, e.Right - s, e.Moved(-s, 0).Concat(new[] { L(-8, Baseline, 0, CapTop), L(legX, crossbar, 0, crossbar) }));
                    }
                case 0xE6: return Ligature(A('a'), A('e'), 1.0); // æ
                case 0x152: // Œ
                    {
                        StrokeGlyph o = A('O'), e = A('E');
                        double dx = o.MaxX - 1.5 - (e.StemX ?? e.MinX);
                        return new StrokeGlyph(o.Left, e.Right + dx, o.Strokes.Concat(e.Moved(dx, 0)));
                    }
                case 0x153: return Ligature(A('o'), A('e'), 1.5); // œ
                case 0x132: return Ligature(A('I'), A('J'), -1.0, true); // Ĳ
                case 0x133: return Ligature(A('i'), A('j'), -1.0, true); // ĳ
                case 0xD8: // Ø
                case 0xF8: // ø
                    {
                        StrokeGlyph o = A(c == 0xD8 ? 'O' : 'o');
                        return new StrokeGlyph(o.Left, o.Right, o.Strokes.Concat(new[] { L(o.MinX - 0.5, o.MaxY + 1, o.MaxX + 0.5, o.MinY - 1) }));
                    }
                case 0xD0: // Ð
                case 0x110: // Đ
                    return WithBar(A('D'), mid, -2.5, 3.5);
                case 0x111: return WithBar(A('d'), CapTop + 3, -3.5, 2); // đ
                case 0x126: // Ħ
                    {
                        StrokeGlyph h = A('H');
                        return new StrokeGlyph(h.Left, h.Right, h.Strokes.Concat(new[] { L(h.MinX - 1.5, CapTop + 3.5, h.MaxX + 1.5, CapTop + 3.5) }));
                    }
                case 0x127: return WithBar(A('h'), CapTop + 3, -2.5, 3); // ħ
                case 0x166: return WithBar(A('T'), mid, -3.5, 3.5); // Ŧ
                case 0x167: return WithBar(A('t'), XTop + 4, -2.5, 2.5); // ŧ
                case 0x141: return WithStroke(A('L'), mid + 2, mid - 2, -2.5, 3); // Ł
                case 0x142: return WithStroke(A('l'), xmid - 3.5, xmid - 7.5, -2.5, 2.5); // ł
                case 0x131: return Dotless('i'); // ı
                case 0x237: return Dotless('j'); // ȷ
                case 0x13F: // Ŀ
                    {
                        StrokeGlyph l = A('L');
                        double s = l.StemX ?? l.MinX;
                        return new StrokeGlyph(l.Left, l.Right, l.Strokes.Concat(Dot(s + 5, mid)));
                    }
                case 0x140: // ŀ
                    {
                        StrokeGlyph l = A('l');
                        double s = l.StemX ?? l.MaxX;
                        return new StrokeGlyph(l.Left, Math.Max(l.Right, s + 6), l.Strokes.Concat(Dot(s + 3.5, xmid)));
                    }
                case 0x138: // ĸ, a small capital K
                    {
                        StrokeGlyph k = A('K');
                        double f = (Baseline - XTop) / (Baseline - CapTop);
                        return new StrokeGlyph(k.Left * 0.85, k.Right * 0.85, k.Mapped((x, y) => (x * 0.85, Baseline + (y - Baseline) * f)));
                    }
                case 0x149: return Ligature(A('\''), A('n'), 0.0); // ŉ
                case 0x14A: // Ŋ
                    {
                        StrokeGlyph n = A('N');
                        double x = n.MaxX;
                        return new StrokeGlyph(n.Left, n.Right, n.Strokes.Concat(new[] { P(x, Baseline, x, Baseline + 2, x - 1, Baseline + 4, x - 3, Baseline + 4.5, x - 4, Baseline + 4) }));
                    }
                case 0x14B: // ŋ
                    {
                        StrokeGlyph n = A('n');
                        double x = n.MaxX;
                        return new StrokeGlyph(n.Left, n.Right, n.Strokes.Concat(new[] { P(x, Baseline, x, Baseline + 3, x - 1, Baseline + 5.5, x - 3, Baseline + 6.5, x - 5, Baseline + 6.5) }));
                    }
                case 0xDE: // Þ: the bowl of P lowered
                    {
                        StrokeGlyph p = A('P');
                        double s = p.StemX ?? p.MinX;
                        double dy = (Baseline - CapTop) * 0.2;
                        List<double[]> strokes = new List<double[]>();
                        foreach (double[] st in p.Strokes)
                        {
                            bool stem = true;
                            for (int i = 0; i < st.Length; i += 2) if (Math.Abs(st[i] - s) > 1e-6) stem = false;
                            if (stem) strokes.Add(st);
                            else strokes.AddRange(new StrokeGlyph(0, 0, new[] { st }).Moved(0, dy));
                        }
                        return new StrokeGlyph(p.Left, p.Right, strokes);
                    }
                case 0xFE: // þ: p with an ascender
                    {
                        StrokeGlyph p = A('p');
                        double s = p.StemX ?? p.MinX;
                        return new StrokeGlyph(p.Left, p.Right, p.Strokes.Concat(new[] { L(s, XTop, s, CapTop) }));
                    }
                case 0xF0: // ð
                    {
                        StrokeGlyph o = A('o');
                        double cx = o.CenterX, r = (o.MaxX - o.MinX) / 2.0;
                        return new StrokeGlyph(o.Left, o.Right, o.Strokes.Concat(new[] {
                            P(cx + r, o.CenterY, cx + r * 0.9, XTop - 2, cx + r * 0.4, CapTop + 2, cx - r * 0.4, CapTop),
                            L(cx - r * 0.6, CapTop + 4.5, cx + r * 0.8, CapTop + 1.5) }));
                    }
                case 0x17F: // ſ: f without its bar
                    {
                        StrokeGlyph f = A('f');
                        return new StrokeGlyph(f.Left, f.Right, f.Strokes.Where(s => !(s.Length == 4 && Math.Abs(s[1] - s[3]) < 1e-6)));
                    }
                case 0xDF: return SharpS(); // ß
                case 0x1E9E: // capital sharp s
                    {
                        StrokeGlyph ss = SharpS();
                        double f = (Baseline - CapTop) / (Baseline - ss.MinY);
                        return new StrokeGlyph(ss.Left, ss.Right, ss.Mapped((x, y) => (x, Baseline + (y - Baseline) * f)));
                    }
            }
            return DrawingSymbol(c, mid);
        }

        /// <summary>
        /// The symbols of geometric tolerancing and of holes in technical drawings (ISO 1101, ASME Y14.5), which the
        /// SHX font gdt shows for its small letters, see <see cref="StrokeFonts.FromGdtFont"/>. They are about as high as
        /// the capitals and centered on their middle <paramref name="mid"/>.
        /// </summary>
        private StrokeGlyph DrawingSymbol(int c, double mid)
        {
            switch (c)
            {
                case 0x23E4: return new StrokeGlyph(-11, 11, new[] { L(-9, mid, 9, mid) }); // straightness
                case 0x23E5: return new StrokeGlyph(-11, 11, new[] { P(-9, mid + 4, -4.4, mid - 4, 9, mid - 4, 4.4, mid + 4, -9, mid + 4) }); // flatness
                case 0x25CB: return new StrokeGlyph(-10, 10, new[] { Circle(0, mid, 8) }); // circularity
                case 0x232D: // cylindricity: a circle between two tangents at 60°
                    {
                        double r = 5, ux = 0.5, uy = -Math.Sqrt(3) / 2, l = 9;
                        double nx = -uy * r, ny = ux * r;
                        return new StrokeGlyph(-12, 12, new[] { Circle(0, mid, r),
                            L(nx - l * ux, mid + ny - l * uy, nx + l * ux, mid + ny + l * uy),
                            L(-nx - l * ux, mid - ny - l * uy, -nx + l * ux, mid - ny + l * uy) });
                    }
                case 0x2312: return new StrokeGlyph(-11, 11, new[] { Arc(0, mid + 4, 9, Math.PI, 2 * Math.PI) }); // profile of a line
                case 0x2313: // profile of a surface: the arc closed by its chord
                    {
                        double[] arc = Arc(0, mid + 4, 9, Math.PI, 2 * Math.PI);
                        return new StrokeGlyph(-11, 11, new[] { arc.Concat(P(arc[0], arc[1])).ToArray() });
                    }
                case 0x2225: return new StrokeGlyph(-10, 10, new[] { L(-7.6, mid + 8, 1.6, mid - 8), L(-1.6, mid + 8, 7.6, mid - 8) }); // parallelism
                case 0x27C2: return new StrokeGlyph(-10, 10, new[] { L(0, mid - 8, 0, mid + 8), L(-8, mid + 8, 8, mid + 8) }); // perpendicularity
                case 0x2220: return new StrokeGlyph(-10, 10, new[] { P(8, mid - 4.6, -8, mid + 4.6, 8, mid + 4.6) }); // angularity, 30°
                case 0x2316: return new StrokeGlyph(-11, 11, new[] { Circle(0, mid, 5.5), L(-9, mid, 9, mid), L(0, mid - 9, 0, mid + 9) }); // position
                case 0x25CE: return new StrokeGlyph(-10, 10, new[] { Circle(0, mid, 8), Circle(0, mid, 4.5) }); // concentricity
                case 0x232F: return new StrokeGlyph(-11, 11, new[] { L(-9, mid, 9, mid), L(-5.5, mid - 4.5, 5.5, mid - 4.5), L(-5.5, mid + 4.5, 5.5, mid + 4.5) }); // symmetry
                case 0x2197: return new StrokeGlyph(-10, 10, new[] { L(-7, mid + 7, 7, mid - 7), ArrowHead(7, mid - 7, 1, -1) }); // circular runout
                case 0x2330: // total runout: two arrows standing on a line
                    return new StrokeGlyph(-13, 12, new[] { L(-11, mid + 7, -4, mid + 7),
                        L(-11, mid + 7, 3, mid - 7), ArrowHead(3, mid - 7, 1, -1),
                        L(-4, mid + 7, 10, mid - 7), ArrowHead(10, mid - 7, 1, -1) });
                case 0x24C1: return Circled(A('L')); // least material condition
                case 0x24C2: return Circled(A('M')); // maximum material condition
                case 0x24C5: return Circled(A('P')); // projected tolerance zone
                case 0x24C8: return Circled(A('S')); // regardless of feature size
                case 0x25A1: return new StrokeGlyph(-9, 9, new[] { P(-7, mid - 7, 7, mid - 7, 7, mid + 7, -7, mid + 7, -7, mid - 7) }); // square
                case 0x2104: // centerline: C and L, the stem of the L through the middle of the C
                    {
                        StrokeGlyph cc = A('C'), ll = A('L');
                        double dx = cc.CenterX - ll.MinX;
                        return new StrokeGlyph(cc.Left, Math.Max(cc.Right, ll.Right + dx), cc.Strokes.Concat(ll.Moved(dx, 0)));
                    }
                case 0x2334: return new StrokeGlyph(-10, 10, new[] { P(-8, mid - 6, -8, mid + 6, 8, mid + 6, 8, mid - 6) }); // counterbore
                case 0x2335: return new StrokeGlyph(-10, 10, new[] { P(-8, mid - 4, 0, mid + 4, 8, mid - 4) }); // countersink, 90°
                case 0x21A7: return new StrokeGlyph(-7, 7, new[] { L(-5, mid - 8, 5, mid - 8), L(0, mid - 8, 0, mid + 8), ArrowHead(0, mid + 8, 0, 1) }); // depth
                case 0x2332: return new StrokeGlyph(-11, 11, new[] { P(-7, mid - 5, 7, mid, -7, mid + 5, -7, mid - 5), L(-9, mid, 9, mid) }); // conical taper
                case 0x2333: return new StrokeGlyph(-10, 10, new[] { P(-8, mid - 6, -8, mid + 6, 8, mid + 6, -8, mid - 6) }); // slope
            }
            return null;
        }

        private static double[] P(params double[] xy)
        {
            return xy;
        }
        private static double[] L(double x0, double y0, double x1, double y1)
        {
            return new[] { x0, y0, x1, y1 };
        }
        private static double[] Circle(double cx, double cy, double r)
        {
            int n = r < 2.5 ? 8 : (r < 5 ? 12 : 20);
            double[] res = new double[2 * (n + 1)];
            for (int i = 0; i <= n; ++i)
            {
                double a = 2.0 * Math.PI * i / n;
                res[2 * i] = cx + r * Math.Cos(a);
                res[2 * i + 1] = cy + r * Math.Sin(a);
            }
            return res;
        }
        /// <summary>
        /// An arc from angle <paramref name="a0"/> to <paramref name="a1"/>; with y pointing down, angles between π and 2π
        /// are the upper half.
        /// </summary>
        private static double[] Arc(double cx, double cy, double r, double a0, double a1)
        {
            int n = Math.Max(4, (int)Math.Ceiling(Math.Abs(a1 - a0) / (2.0 * Math.PI) * 20));
            double[] res = new double[2 * (n + 1)];
            for (int i = 0; i <= n; ++i)
            {
                double a = a0 + (a1 - a0) * i / n;
                res[2 * i] = cx + r * Math.Cos(a);
                res[2 * i + 1] = cy + r * Math.Sin(a);
            }
            return res;
        }
        /// <summary>
        /// The closed head of an arrow whose tip is at (<paramref name="x"/>, <paramref name="y"/>) and which points in
        /// the direction (<paramref name="dx"/>, <paramref name="dy"/>).
        /// </summary>
        private static double[] ArrowHead(double x, double y, double dx, double dy)
        {
            const double length = 4.5, halfWidth = 1.6;
            double d = Math.Sqrt(dx * dx + dy * dy);
            dx /= d;
            dy /= d;
            double bx = x - length * dx, by = y - length * dy;
            return P(x, y, bx - halfWidth * dy, by + halfWidth * dx, bx + halfWidth * dy, by - halfWidth * dx, x, y);
        }
        private static double[] Chevron(double cx, double cy, int direction)
        {
            return P(cx + 2 * direction, cy - 3.5, cx - 2 * direction, cy, cx + 2 * direction, cy + 3.5);
        }
        private static double[] Wave(double cx, double cy, double halfWidth)
        {
            double w = halfWidth;
            return P(cx - w, cy + 0.5, cx - w * 0.7, cy - 1, cx - w * 0.3, cy - 1.2, cx + w * 0.3, cy + 1.2, cx + w * 0.7, cy + 1, cx + w, cy - 0.5);
        }
        /// <summary>
        /// The dot of the font (the period) at (<paramref name="cx"/>, <paramref name="cy"/>).
        /// </summary>
        private IEnumerable<double[]> Dot(double cx, double cy)
        {
            StrokeGlyph dot = A('.');
            return dot.Moved(cx - dot.CenterX, cy - dot.CenterY);
        }
        /// <summary>
        /// The height of the longest horizontal line of a glyph, e.g. the crossbar of "A".
        /// </summary>
        private static double BarY(StrokeGlyph g, double defaultY)
        {
            double best = 0.0, res = defaultY;
            foreach (double[] s in g.Strokes)
            {
                for (int i = 2; i < s.Length; i += 2)
                {
                    double dx = Math.Abs(s[i] - s[i - 2]);
                    if (Math.Abs(s[i + 1] - s[i - 1]) < 1e-6 && dx > best)
                    {
                        best = dx;
                        res = s[i + 1];
                    }
                }
            }
            return res;
        }
        private static StrokeGlyph Turned(StrokeGlyph g)
        {
            double cx = g.CenterX, cy = g.CenterY;
            return new StrokeGlyph(g.Left, g.Right, g.Mapped((x, y) => (2 * cx - x, 2 * cy - y)));
        }
        private static StrokeGlyph Twice(StrokeGlyph g)
        {
            double d = Math.Max(2.0, (g.MaxX - g.MinX) / 2.0 + 1.0);
            return new StrokeGlyph(g.Left - d, g.Right + d, g.Moved(-d, 0).Concat(g.Moved(d, 0)));
        }
        private StrokeGlyph UpsideDown(StrokeGlyph g)
        {
            double sum = CapTop + Baseline, down = XTop - CapTop;
            return new StrokeGlyph(-g.Right, -g.Left, g.Mapped((x, y) => (-x, sum - y + down)));
        }
        private StrokeGlyph Superscript(StrokeGlyph g)
        {
            const double f = 0.6;
            return new StrokeGlyph(g.Left * f, g.Right * f, g.Mapped((x, y) => (x * f, CapTop + (y - CapTop) * f)));
        }
        private StrokeGlyph Fraction(StrokeGlyph numerator, StrokeGlyph denominator)
        {
            const double f = 0.5;
            IEnumerable<double[]> top = numerator.Mapped((x, y) => ((x - numerator.CenterX) * f - 5.5, CapTop + (y - CapTop) * f));
            IEnumerable<double[]> bottom = denominator.Mapped((x, y) => ((x - denominator.CenterX) * f + 5.5, Baseline + (y - Baseline) * f));
            return new StrokeGlyph(-12, 12, top.Concat(bottom).Concat(new[] { L(-5, Baseline, 5, CapTop) }));
        }
        private StrokeGlyph Circled(StrokeGlyph g)
        {
            const double f = 0.5;
            double cy = (CapTop + Baseline) / 2.0;
            double gx = g.CenterX, gy = g.CenterY;
            return new StrokeGlyph(-13, 13, g.Mapped((x, y) => ((x - gx) * f, cy + (y - gy) * f)).Concat(new[] { Circle(0, cy, 10.5) }));
        }
        private StrokeGlyph Ordinal(StrokeGlyph g)
        {
            const double f = 0.6;
            double top = XTop, bottom = CapTop + (Baseline - XTop) * f;
            return new StrokeGlyph(g.Left * f, g.Right * f, g.Mapped((x, y) => (x * f, CapTop + (y - top) * f))
                .Concat(new[] { L(g.MinX * f, bottom + 2, g.MaxX * f, bottom + 2) }));
        }
        /// <summary>
        /// Two glyphs side by side, the second <paramref name="overlap"/> into the first (negative: apart).
        /// </summary>
        private static StrokeGlyph Ligature(StrokeGlyph first, StrokeGlyph second, double overlap, bool byAdvance = false)
        {
            double dx = byAdvance ? first.Right - second.Left - overlap : first.MaxX - second.MinX - overlap;
            return new StrokeGlyph(first.Left, second.Right + dx, first.Strokes.Concat(second.Moved(dx, 0)));
        }
        private static StrokeGlyph WithBar(StrokeGlyph g, double y, double from, double to)
        {
            double s = g.StemX ?? g.MinX;
            return new StrokeGlyph(g.Left, g.Right, g.Strokes.Concat(new[] { L(s + from, y, s + to, y) }));
        }
        private static StrokeGlyph WithStroke(StrokeGlyph g, double y0, double y1, double from, double to)
        {
            double s = g.StemX ?? g.MinX;
            return new StrokeGlyph(g.Left, g.Right, g.Strokes.Concat(new[] { L(s + from, y0, s + to, y1) }));
        }
        private StrokeGlyph SharpS()
        {
            return new StrokeGlyph(-10, 9, new[]
            {
                P(-6, 9, -6, -6, -5, -10, -3, -12, 0, -12, 2, -11, 3, -9, 3, -7, 2, -5, 0, -4, -2, -4),
                P(0, -4, 3, -3, 5, -1, 6, 1, 6, 4, 5, 7, 3, 8.5, 1, 9, -1, 9, -3, 8),
            }.Select(s => s.Select((v, i) => i % 2 == 1 ? Baseline + (v - 9) * (Baseline - CapTop) / 21.0 : v).ToArray()));
        }
        /// <summary>
        /// The small letter i or j without its dot.
        /// </summary>
        private StrokeGlyph Dotless(char letter)
        {
            StrokeGlyph g = A(letter);
            double limit = XTop - 0.5;
            return new StrokeGlyph(g.Left, g.Right, g.Strokes.Where(s => StrokeGlyph.Ys(s).Any(y => y >= limit)));
        }

        /// <summary>
        /// The letter <paramref name="letter"/> with the mark <paramref name="mark"/> (see <see cref="Decompositions"/>).
        /// </summary>
        private StrokeGlyph WithMark(char letter, char mark)
        {
            bool above = "gactdrmvpbh".IndexOf(mark) >= 0;
            if (mark == 'e' && letter == 'g') above = true; // ģ: a turned comma above
            StrokeGlyph g = (letter == 'i' || letter == 'j') && above ? Dotless(letter) : A(letter);
            if (g.Strokes.Length == 0) return null;
            double cx = g.CenterX;
            if (letter == 'i' || letter == 'j' || letter == 'I' || letter == 'l') cx = g.StemX ?? cx;
            double right = g.Right;
            IEnumerable<double[]> strokes;
            if (mark == 'v' && "dltL".IndexOf(letter) >= 0)
            {   // ď ľ ť Ľ: the caron is an apostrophe beside the stem
                StrokeGlyph apostrophe = A('\'');
                double x = letter == 'L' ? (g.StemX ?? g.MinX) + 4.5 : g.MaxX + 2.0;
                strokes = apostrophe.Moved(x - apostrophe.MinX, g.MinY - apostrophe.MinY);
                right = Math.Max(right, x + (apostrophe.MaxX - apostrophe.MinX) + 2.0);
            }
            else if (mark == 'e' || mark == 'k')
            {
                if (letter == 'g') strokes = TurnedCommaAbove(cx, g.MinY);
                else if (mark == 'k' || "klnrKLNRG".IndexOf(letter) >= 0) strokes = CommaBelow(cx);
                else strokes = Cedilla(BottomCenter(g));
            }
            else if (mark == 'o') strokes = Ogonek(BottomRight(g));
            else strokes = MarkAbove(mark, cx, g.MinY);
            return new StrokeGlyph(g.Left, right, g.Strokes.Concat(strokes));
        }
        private StrokeGlyph SpacingMark(char mark)
        {
            return new StrokeGlyph(-6, 6, MarkAbove(mark, 0, XTop));
        }
        private static double BottomCenter(StrokeGlyph g)
        {
            List<double> xs = new List<double>();
            double maxY = g.MaxY;
            foreach (double[] s in g.Strokes)
                for (int i = 0; i < s.Length; i += 2)
                    if (s[i + 1] >= maxY - 1.0) xs.Add(s[i]);
            return xs.Count == 0 ? g.CenterX : (xs.Min() + xs.Max()) / 2.0;
        }
        private static double BottomRight(StrokeGlyph g)
        {
            double res = double.MinValue;
            foreach (double[] s in g.Strokes)
                for (int i = 0; i < s.Length; i += 2)
                    if (s[i + 1] >= Baseline - 2.0) res = Math.Max(res, s[i]);
            return res == double.MinValue ? g.MaxX : res;
        }
        private IEnumerable<double[]> MarkAbove(char mark, double cx, double top)
        {
            bool tall = top <= (CapTop + XTop) / 2.0; // above a capital or an ascender: less room
            double h = tall ? 3.0 : 4.0;
            double yb = top - (tall ? 1.5 : 2.0); // bottom of the mark
            double w = 2.5; // half the width
            double[] M(params double[] uv)
            {   // u from -1 to 1 across, v from 0 (bottom) to 1 (top)
                double[] res = new double[uv.Length];
                for (int i = 0; i < uv.Length; i += 2)
                {
                    res[i] = cx + uv[i] * w;
                    res[i + 1] = yb - uv[i + 1] * h;
                }
                return res;
            }
            switch (mark)
            {
                case 'g': return new[] { M(-0.6, 1, 0.6, 0) };
                case 'a': return new[] { M(-0.6, 0, 0.6, 1) };
                case 'c': return new[] { M(-1, 0, 0, 1, 1, 0) };
                case 'v': return new[] { M(-1, 1, 0, 0, 1, 1) };
                case 't': return new[] { M(-1.2, 0.1, -0.9, 0.7, -0.5, 0.9, 0.5, 0.1, 0.9, 0.3, 1.2, 0.9) };
                case 'm': return new[] { M(-1.1, 0.5, 1.1, 0.5) };
                case 'b': return new[] { M(-1, 1, -0.7, 0.35, 0, 0, 0.7, 0.35, 1, 1) };
                case 'h': return new[] { M(-1.1, 0, -0.3, 1), M(0.3, 0, 1.1, 1) };
                case 'r': return new[] { Circle(cx, yb - h / 2.0, h / 2.0) };
                case 'p': return Dot(cx, yb - h / 2.0);
                case 'd': return Dot(cx - w * 0.9, yb - h / 2.0).Concat(Dot(cx + w * 0.9, yb - h / 2.0));
            }
            return new double[0][];
        }
        private IEnumerable<double[]> Cedilla(double cx)
        {
            double b = Baseline;
            return new[] { P(cx + 0.5, b, cx - 0.3, b + 2, cx + 1, b + 2, cx + 2, b + 3, cx + 2, b + 4, cx + 1, b + 5, cx - 1.5, b + 5) };
        }
        private IEnumerable<double[]> Ogonek(double x)
        {
            double b = Baseline;
            return new[] { P(x, b, x - 1.5, b + 1.5, x - 1.5, b + 3, x - 0.5, b + 4, x + 1, b + 4) };
        }
        private IEnumerable<double[]> CommaBelow(double cx)
        {
            StrokeGlyph comma = A(',');
            double dotX = comma.Strokes.Length > 0 ? StrokeGlyph.Xs(comma.Strokes[0]).Average() : comma.CenterX;
            return comma.Moved(cx - dotX, Baseline + 1.5 - comma.MinY);
        }
        private IEnumerable<double[]> TurnedCommaAbove(double cx, double top)
        {
            StrokeGlyph turned = Turned(A(','));
            return turned.Moved(cx - turned.CenterX, top - 1.5 - turned.MaxY);
        }
    }

    /// <summary>
    /// A face of a stroke font, see <see cref="StrokeFonts"/>. The em square is 32 units of the Hershey fonts high, with the
    /// baseline 25 units below its top, so that the capitals (21 units) are 21/32 of the em height like those of most
    /// TrueType fonts. Characters the font does not have come from the default face of <see cref="FontProvider.Current"/>,
    /// scaled to the same height of the capitals.
    /// </summary>
    internal sealed class StrokeFontFace : FontFace
    {
        private const int em = 32, ascent = 25;
        private const double cellTop = StrokeFontData.Baseline - ascent; // -16 in the coordinates of the Hershey fonts
        private const double slant = 0.2; // of italic
        private const double boldOffset = 0.9;
        private readonly StrokeFontData data;
        private readonly string familyName;
        private readonly bool bold, italic;
        private readonly int descent;
        private readonly object sync = new object();
        private FontProvider fallbackProvider; // the provider the fallback face comes from
        private FontFace fallback;
        private double fallbackScale, fallbackAscent;

        public StrokeFontFace(StrokeFontData data, string familyName, bool bold, bool italic)
        {
            this.data = data;
            this.familyName = familyName;
            this.bold = bold;
            this.italic = italic;
            descent = Math.Max(em - ascent, (int)Math.Ceiling(data.Bottom - StrokeFontData.Baseline));
        }
        public override string FamilyName => familyName;
        public override bool IsBold => bold;
        public override bool IsItalic => italic;
        public override int EmHeight => em;
        public override int CellAscent => ascent;
        public override int CellDescent => descent;
        public override int LineSpacing => ascent + descent + 8;
        public override bool IsStrokeFont => true;
        public override bool IsStrokeGlyph(int codePoint)
        {
            return data.GetGlyph(codePoint) != null;
        }
        public override double GetAdvanceWidth(int codePoint)
        {
            StrokeGlyph g = data.GetGlyph(codePoint);
            if (g != null) return (g.Right - g.Left) / em;
            FontFace f = Fallback(out double scale, out _);
            if (f == null) return 0.5;
            return f.GetAdvanceWidth(codePoint) * scale;
        }
        public override double GetKerning(int left, int right)
        {
            return 0.0;
        }
        public override void GetGlyphPath(int codePoint, bool underline, bool strikeout, out PointF[] points, out byte[] types)
        {
            StrokeGlyph g = data.GetGlyph(codePoint);
            List<PointF> pts = new List<PointF>();
            List<byte> tps = new List<byte>();
            if (g != null)
            {
                foreach (double[] s in g.Strokes)
                {
                    AddStroke(pts, tps, s, g.Left, 0.0);
                    if (bold) AddStroke(pts, tps, s, g.Left, boldOffset);
                }
                double width = g.Right - g.Left;
                if (underline) AddStroke(pts, tps, new[] { 0.0, StrokeFontData.Baseline + 3, width, StrokeFontData.Baseline + 3 }, 0.0, 0.0, false);
                if (strikeout)
                {
                    double y = (data.XTop + StrokeFontData.Baseline) / 2.0;
                    AddStroke(pts, tps, new[] { 0.0, y, width, y }, 0.0, 0.0, false);
                }
            }
            else
            {
                FontFace f = Fallback(out double scale, out double fbAscent);
                if (f != null)
                {   // an outline from the fallback face: same baseline, same height of the capitals
                    f.GetGlyphPath(codePoint, underline, strikeout, out PointF[] fp, out byte[] ft);
                    double baseline = (double)ascent / em;
                    for (int i = 0; i < fp.Length; ++i)
                    {
                        pts.Add(new PointF((float)(fp[i].X * scale), (float)(baseline + (fp[i].Y - fbAscent) * scale)));
                    }
                    tps.AddRange(ft);
                }
            }
            points = pts.ToArray();
            types = tps.ToArray();
        }
        private void AddStroke(List<PointF> pts, List<byte> tps, double[] s, double left, double dx, bool slanted = true)
        {
            for (int i = 0; i < s.Length; i += 2)
            {
                double x = s[i] - left + dx, y = s[i + 1];
                if (italic && slanted) x += (StrokeFontData.Baseline - y) * slant;
                pts.Add(new PointF((float)(x / em), (float)((y - cellTop) / em)));
                tps.Add(i == 0 ? (byte)0 : (byte)1);
            }
        }
        /// <summary>
        /// The face for the characters this font does not have, and the factor to scale it to the height of the capitals
        /// of this font.
        /// </summary>
        private FontFace Fallback(out double scale, out double fbAscent)
        {
            lock (sync)
            {
                FontProvider provider = FontProvider.Current;
                if (!ReferenceEquals(provider, fallbackProvider))
                {
                    fallbackProvider = provider;
                    fallback = null;
                    try
                    {
                        FontFace f = provider.GetDefaultFace(bold, italic);
                        if (f != null && f.EmHeight > 0)
                        {
                            double capHeight = 0.7;
                            f.GetGlyphPath('H', false, false, out PointF[] hp, out byte[] _);
                            double a = (double)f.CellAscent / f.EmHeight;
                            if (hp.Length > 0)
                            {
                                double h = a - hp.Min(p => p.Y);
                                if (h > 0.05 && h <= 2.0) capHeight = h;
                            }
                            fallback = f;
                            fallbackAscent = a;
                            fallbackScale = (StrokeFontData.Baseline - data.CapTop) / em / capHeight;
                        }
                    }
                    catch (Exception ex) when (!(ex is System.Threading.ThreadAbortException))
                    {   // no fallback: characters this font does not have are left out
                    }
                }
                scale = fallbackScale;
                fbAscent = fallbackAscent;
                return fallback;
            }
        }
    }
}
