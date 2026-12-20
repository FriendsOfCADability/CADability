using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using CADability.GeoObject;
using CADability.UserInterface;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CADability.Tests
{
    /// <summary>
    /// The stroke fonts made from the Hershey fonts (<see cref="StrokeFonts"/>): DXF and DWG files name SHX fonts like
    /// "txt" or "romans", which no TrueType provider knows. Their texts were drawn with the default TrueType font before,
    /// too wide and filled.
    /// </summary>
    [TestClass]
    public class StrokeFontTests
    {
        private const double capHeight = 21.0 / 32.0;

        [TestMethod]
        public void the_stroke_fonts_and_the_common_shx_fonts_are_known()
        {
            CollectionAssert.AreEquivalent(new[] { StrokeFonts.Simplex, StrokeFonts.Duplex, StrokeFonts.Complex, StrokeFonts.Sans, StrokeFonts.Script, StrokeFonts.Cursive },
                StrokeFonts.FamilyNames);
            foreach (string name in StrokeFonts.FamilyNames) Assert.IsNotNull(StrokeFonts.GetFace(name, false, false), name);
            foreach (string shx in new[] { "txt", "TXT.SHX", "romans", "isocp", "simplex.shx", "romand", "isoct", "romanc", "scripts", "scriptc" })
            {
                Assert.IsTrue(StrokeFonts.IsStrokeFont(shx), shx);
                Assert.IsTrue(StrokeFonts.GetFace(shx, false, false).IsStrokeFont, shx);
            }
            Assert.AreEqual(StrokeFonts.Simplex, StrokeFonts.GetFace("txt", false, false).FamilyName);
            Assert.AreEqual(StrokeFonts.Duplex, StrokeFonts.GetFace("isoct.shx", false, false).FamilyName);
            Assert.IsTrue(StrokeFonts.GetFace("italicc", false, false).IsItalic, "an italic SHX font is always italic");
            Assert.IsNull(StrokeFonts.GetFace("no such font", false, false));
            Assert.IsNull(StrokeFonts.GetFace("Liberation Sans", false, false));
        }

        [TestMethod]
        public void the_font_list_offers_the_shx_fonts_and_the_font_of_the_text()
        {
            string[] choices = Text.FontChoices();
            foreach (string shx in new[] { "txt.shx", "romans.shx", "isocp.shx", "romand.shx", "simplex.shx", "scripts.shx" }) CollectionAssert.Contains(choices, shx);
            CollectionAssert.Contains(choices, StrokeFonts.Simplex);
            CollectionAssert.Contains(choices, "Liberation Sans");
            Assert.AreEqual("txt", StrokeFonts.ShxFileName("txt.shx"), "the DXF export names the SHX font of the list");

            // DXF files name the SHX font without ".shx", often in capitals
            string[] forTxt = Text.FontChoices("TXT");
            Assert.AreEqual(choices.Length, forTxt.Length, "TXT is txt.shx of the list, not another entry");
            Assert.AreEqual("txt.shx", Text.FontChoice(forTxt, "TXT"));
            Assert.AreEqual("Liberation Sans", Text.FontChoice(forTxt, "liberation sans"));

            // a font that is not installed stays in the list
            string[] forUnknown = Text.FontChoices("No Such Font");
            Assert.AreEqual(choices.Length + 1, forUnknown.Length);
            Assert.AreEqual("No Such Font", Text.FontChoice(forUnknown, "No Such Font"));
        }

        [TestMethod]
        public void the_shx_font_of_an_imported_text_can_be_chosen_again()
        {
            Text text = Text.Construct();
            text.TextString = "ABC";
            text.Font = "TXT";
            MultipleChoiceProperty list = (MultipleChoiceProperty)new ShowPropertyFont(text).SubItems[0];
            Assert.AreEqual("txt.shx", list.SelectedText);
            list.ListBoxSelected(list.ChoiceIndex(StrokeFonts.Complex));
            Assert.AreEqual(StrokeFonts.Complex, text.Font);
            list.ListBoxSelected(list.ChoiceIndex("txt.shx"));
            Assert.AreEqual("txt.shx", text.Font);
            Assert.AreEqual(StrokeFonts.Simplex, FontCache.GlobalFontCache.GetFace(text.Font, 0).FamilyName);

            text.Font = "No Such Font";
            list = (MultipleChoiceProperty)new ShowPropertyFont(text).SubItems[0];
            Assert.AreEqual("No Such Font", list.SelectedText);
            Assert.IsTrue(list.ChoiceIndex("No Such Font") >= 0, "a font that is not installed can be chosen again");
        }

        [TestMethod]
        [DoNotParallelize] // the substitute is global: while it is set, every font list in a test running alongside has one entry more
        public void an_shx_font_can_get_another_substitute()
        {
            Assert.IsFalse(StrokeFonts.IsStrokeFont("myfont.shx"));
            StrokeFonts.SetShxSubstitute("myfont.shx", StrokeFonts.Complex, true);
            try
            {
                Assert.IsTrue(StrokeFonts.TryGetShxSubstitute("MYFONT", out string family, out bool italic));
                CollectionAssert.Contains(StrokeFonts.ShxNames, "myfont.shx");
                Assert.AreEqual(StrokeFonts.Complex, family);
                Assert.IsTrue(italic);
                FontFace face = StrokeFonts.GetFace("myfont", false, false);
                Assert.AreEqual(StrokeFonts.Complex, face.FamilyName);
                Assert.IsTrue(face.IsItalic);
                Assert.ThrowsException<System.ArgumentException>(() => StrokeFonts.SetShxSubstitute("myfont", "Liberation Sans"));
            }
            finally
            {
                StrokeFonts.SetShxSubstitute("myfont", null);
            }
            Assert.IsFalse(StrokeFonts.IsStrokeFont("myfont.shx"));
        }

        [TestMethod]
        public void a_font_the_provider_does_not_know_may_be_a_stroke_font()
        {
            Assert.IsTrue(FontCache.GlobalFontCache.GetFace("txt", 0).IsStrokeFont);
            Assert.IsTrue(FontCache.GlobalFontCache.GetFace(StrokeFonts.Sans, 2).IsItalic);
            Assert.IsFalse(FontCache.GlobalFontCache.GetFace("Liberation Sans", 0).IsStrokeFont);
            Assert.IsFalse(FontCache.GlobalFontCache.GetFace("no such font", 0).IsStrokeFont, "an unknown font is the default TrueType font, as before");
            Assert.IsTrue(Text.FontChoices().Contains(StrokeFonts.Simplex));
            Assert.IsTrue(Text.FontChoices().Contains("Liberation Sans"));
        }

        [TestMethod]
        public void every_ascii_character_is_drawn_with_strokes_in_every_stroke_font()
        {
            foreach (string family in StrokeFonts.FamilyNames)
            {
                FontFace face = StrokeFonts.GetFace(family, false, false);
                for (int c = 33; c < 127; ++c)
                {
                    Assert.IsTrue(face.IsStrokeGlyph(c), family + " " + (char)c);
                    Assert.IsTrue(face.GetAdvanceWidth(c) > 0.0, family + " " + (char)c);
                    face.GetGlyphPath(c, false, false, out PointF[] points, out byte[] types);
                    Assert.IsTrue(points.Length >= 2, family + " " + (char)c);
                    Assert.IsTrue(types.All(t => t == 0 || t == 1), "only open lines: " + family + " " + (char)c);
                }
            }
        }

        [TestMethod]
        public void the_capitals_are_21_32_of_the_em_height_with_the_baseline_at_the_ascent()
        {
            foreach (string family in StrokeFonts.FamilyNames)
            {
                FontFace face = StrokeFonts.GetFace(family, false, false);
                Assert.AreEqual(capHeight, FontCache.GlobalFontCache.GetCapHeight(family, 0), 1e-6, family);
                face.GetGlyphPath('H', false, false, out PointF[] points, out byte[] _);
                Assert.AreEqual((double)face.CellAscent / face.EmHeight, points.Max(p => p.Y), 1e-6, "H stands on the baseline: " + family);
            }
        }

        [TestMethod]
        public void the_letters_of_the_latin_alphabets_and_the_symbols_of_drawings_are_strokes()
        {
            string chars = "ÄÖÜäöüßÀÁÂÃÅÆÇÈÉÊËÌÍÎÏÐÑÒÓÔÕØÙÚÛÝÞàáâãåæçèéêëìíîïðñòóôõøùúûýþÿ" +
                "ĀāĂăĄąĆćĈĉĊċČčĎďĐđĒēĔĕĖėĘęĚěĜĝĞğĠġĢģĤĥĦħĨĩĪīĬĭĮįİıĲĳĴĵĶķĸĹĺĻļĽľĿŀŁł" +
                "ŃńŅņŇňŉŊŋŌōŎŏŐőŒœŔŕŖŗŘřŚśŜŝŞşŠšŢţŤťŦŧŨũŪūŬŭŮůŰűŲųŴŵŶŷŸŹźŻżŽžſȘșȚț" +
                "°±²³µ×÷¼½¾¡¿«»‹›‘’‚“”„–—…•·€⌀∅≤≥≠≈ \u00A0";
            foreach (string family in StrokeFonts.FamilyNames)
            {
                FontFace face = StrokeFonts.GetFace(family, false, false);
                foreach (char c in chars) Assert.IsTrue(face.IsStrokeGlyph(c), family + " " + c + " U+" + ((int)c).ToString("X4"));
            }
        }

        [TestMethod]
        public void the_symbols_of_geometric_tolerancing_are_strokes_about_as_high_as_the_capitals()
        {
            // the symbols the SHX font gdt shows for a to z
            string symbols = "\u2220\u27C2\u23E5\u2313\u25CB\u2225\u232D\u2197\u232F\u2316\u2312\u24C1\u24C2\u2300\u25A1\u24C5\u2104\u25CE\u24C8\u2330\u23E4\u2334\u2335\u21A7\u2332\u2333";
            foreach (string family in StrokeFonts.FamilyNames)
            {
                FontFace face = StrokeFonts.GetFace(family, false, false);
                double baseline = (double)face.CellAscent / face.EmHeight;
                double middle = baseline - capHeight / 2;
                foreach (char c in symbols)
                {
                    string what = family + " U+" + ((int)c).ToString("X4");
                    Assert.IsTrue(face.IsStrokeGlyph(c), what);
                    face.GetGlyphPath(c, false, false, out PointF[] points, out byte[] _);
                    Assert.IsTrue(points.Length > 1, what);
                    double top = points.Min(p => p.Y), bottom = points.Max(p => p.Y);
                    Assert.IsTrue(bottom - top < 1.1 * capHeight, what + " not higher than the capitals");
                    Assert.AreEqual(middle, (top + bottom) / 2, 0.15 * capHeight, what + " around the middle of the capitals");
                    Assert.IsTrue(face.GetAdvanceWidth(c) > 0.3 * capHeight, what);
                }
            }
        }

        [TestMethod]
        public void a_letter_with_a_mark_is_its_base_letter_and_the_mark_above_or_below()
        {
            FontFace face = StrokeFonts.GetFace(StrokeFonts.Simplex, false, false);
            face.GetGlyphPath('A', false, false, out PointF[] a, out byte[] _);
            face.GetGlyphPath('Ä', false, false, out PointF[] ae, out byte[] _);
            Assert.AreEqual(face.GetAdvanceWidth('A'), face.GetAdvanceWidth('Ä'), 1e-9);
            CollectionAssert.AreEqual(a, ae.Take(a.Length).ToArray(), "the strokes of A come first");
            Assert.IsTrue(ae.Skip(a.Length).All(p => p.Y < a.Min(q => q.Y)), "the dots are above the A");

            face.GetGlyphPath('i', false, false, out PointF[] i, out byte[] _);
            face.GetGlyphPath('í', false, false, out PointF[] iacute, out byte[] _);
            face.GetGlyphPath('ı', false, false, out PointF[] dotless, out byte[] _);
            Assert.IsTrue(dotless.Length < i.Length, "the dot of i is gone");
            Assert.IsTrue(iacute.Length < i.Length + 3, "í has the acute instead of the dot");

            face.GetGlyphPath('ç', false, false, out PointF[] ccedil, out byte[] _);
            double baseline = (double)face.CellAscent / face.EmHeight;
            Assert.IsTrue(ccedil.Max(p => p.Y) > baseline + 0.05, "the cedilla is below the baseline");
        }

        [TestMethod]
        public void a_character_the_stroke_font_does_not_have_comes_from_the_default_font_at_the_same_size()
        {
            FontFace face = StrokeFonts.GetFace(StrokeFonts.Simplex, false, false);
            const int zhe = 0x416; // Ж, as high as the capitals
            Assert.IsFalse(face.IsStrokeGlyph(zhe));
            face.GetGlyphPath(zhe, false, false, out PointF[] points, out byte[] types);
            Assert.IsTrue(points.Length > 0, "the test fonts have Cyrillic");
            Assert.IsTrue(types.Any(t => (t & 0x80) != 0), "an outline with closed figures");
            double baseline = (double)face.CellAscent / face.EmHeight;
            Assert.AreEqual(baseline, points.Max(p => p.Y), 0.01, "on the baseline");
            Assert.AreEqual(capHeight, baseline - points.Min(p => p.Y), 0.02, "as high as the capitals of the stroke font");
            Assert.IsTrue(face.GetAdvanceWidth(zhe) > 0.3);
        }

        [TestMethod]
        public void the_jhf_parser_reads_a_glyph_that_continues_on_the_next_line()
        {
            string glyph = "  714  9MWRFRT RRYQZR[SZRY";
            string text = "    1  1JZ\n" + glyph.Substring(0, 15) + "\n" + glyph.Substring(15) + "\n";
            StrokeFontData data = StrokeFontData.Parse(new StringReader(text));
            Assert.AreEqual(0, data.GetGlyph(' ').Strokes.Length);
            StrokeGlyph exclamation = data.GetGlyph('!');
            Assert.AreEqual(-5, exclamation.Left);
            Assert.AreEqual(5, exclamation.Right);
            Assert.AreEqual(2, exclamation.Strokes.Length);
            CollectionAssert.AreEqual(new double[] { 0, -12, 0, 2 }, exclamation.Strokes[0]);
        }

        [TestMethod]
        public void a_text_in_an_shx_font_is_made_of_lines()
        {
            Text text = MakeText("txt", "HOx");
            Assert.IsTrue(text.IsStrokeFont);
            Assert.IsFalse(MakeText("Liberation Sans", "HOx").IsStrokeFont);

            GeoObjectList outline = text.GetOutline();
            Assert.IsTrue(outline.Count > 0);
            Assert.IsTrue(outline.All(go => go is Polyline || go is Line), "lines only: " + string.Join(",", outline.Select(go => go.GetType().Name).Distinct()));
            var ext = outline.GetExtent();
            Assert.AreEqual(text.Location.y, ext.Ymin, 1e-6, "baseline text: the letters stand on the location");
            Assert.AreEqual(text.TextSize * capHeight, ext.Ymax - ext.Ymin, 1e-6, "H is as high as the capitals");
            Assert.IsTrue(text.GetShapes().All(s => s.Area == 0.0), "the strokes enclose no area, not even the O");

            GeoObjectList centerLines = text.GetCenterline();
            Assert.AreEqual(3, centerLines.Count, "a block per character");
        }

        /// <summary>
        /// Records the polylines and native texts painted and the display lists a text goes to.
        /// </summary>
        public class Recorder : DispatchProxy
        {
            public bool Triangulate;
            public int Polylines, Triangles, Texts;
            protected override object Invoke(MethodInfo targetMethod, object[] args)
            {
                switch (targetMethod.Name)
                {
                    case "Polyline": ++Polylines; return null;
                    case "Triangle": ++Triangles; return null;
                    case "Text": ++Texts; return null;
                    case "get_TriangulateText": return Triangulate;
                    case "get_IsBitmap": return true; // no display lists: everything is painted directly
                    case "get_Precision": return 0.05;
                }
                System.Type ret = targetMethod.ReturnType;
                return ret == typeof(void) || !ret.IsValueType ? null : System.Activator.CreateInstance(ret);
            }
        }
        public class Lists : ICategorizedDisplayLists
        {
            public bool? Face, Linear;
            public void Add(Attribute.Layer layer, bool addToFace, bool addToLinear, IGeoObject go)
            {
                Face = addToFace;
                Linear = addToLinear;
            }
        }

        [TestMethod]
        public void a_text_in_a_stroke_font_is_painted_with_lines_by_every_renderer()
        {
            foreach (bool triangulate in new[] { true, false })
            {
                IPaintTo3D paintTo3D = DispatchProxy.Create<IPaintTo3D, Recorder>();
                Recorder recorder = (Recorder)(object)paintTo3D;
                recorder.Triangulate = triangulate;
                Text text = MakeText("romans", "HO");
                text.PaintTo3D(paintTo3D);
                Assert.IsTrue(recorder.Polylines >= 3, "triangulate " + triangulate);
                Assert.AreEqual(0, recorder.Triangles, "triangulate " + triangulate);
                Assert.AreEqual(0, recorder.Texts, "not with a font of the renderer: triangulate " + triangulate);

                Lists lists = new Lists();
                text.PaintTo3DList(paintTo3D, lists);
                Assert.AreEqual(false, lists.Face);
                Assert.AreEqual(true, lists.Linear, "with the curves");
            }
            IPaintTo3D gdi = DispatchProxy.Create<IPaintTo3D, Recorder>();
            MakeText("Liberation Sans", "HO").PaintTo3D(gdi);
            Assert.AreEqual(1, ((Recorder)(object)gdi).Texts, "a TrueType font is still painted by the renderer");
        }

        private static Text MakeText(string font, string s)
        {
            Text text = Text.Construct();
            text.Font = font;
            text.TextString = s;
            text.Location = new GeoPoint(10, 20, 0);
            text.LineDirection = GeoVector.XAxis;
            text.GlyphDirection = GeoVector.YAxis;
            text.TextSize = 3.2;
            text.Alignment = Text.AlignMode.Baseline;
            text.LineAlignment = Text.LineAlignMode.Left;
            return text;
        }
    }
}
