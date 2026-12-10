using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using CADability;
using CADability.GeoObject;

namespace CADability.ImportTests
{
    /// <summary>
    /// DXF writes a character as \U+XXXX (its UTF-16 code in four hex digits) in any string, and
    /// some programs encode every character of a text that way. The import dropped "\U" as an
    /// unknown MTEXT format code and showed "+0035+0034+0039" instead of "549", which made
    /// exploded dimensions unreadable. A format code with a number but without its semicolon
    /// ("\Q10Text") left the number in front of the text.
    /// </summary>
    [TestClass]
    public class DxfUnicodeEscapeTest
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public void import_dxf_mtext_decodes_unicode_escapes()
        {
            string[] texts = ImportTexts(MText(@"\W1;\U+0035\U+0034\U+0039"));
            CollectionAssert.AreEqual(new[] { "549" }, texts);
        }

        [TestMethod]
        public void import_dxf_mtext_decodes_unicode_escapes_beside_format_codes_and_plain_text()
        {
            string[] texts = ImportTexts(MText(@"{\fArial|b0;\U+00B1}0,1\P\U+0052z 6.3"));
            CollectionAssert.AreEqual(new[] { "±0,1\nRz 6.3" }, texts);
        }

        // The same writer leaves out the semicolon after the obliquing angle: "\Q10" must not
        // leave "10" in front of the text.
        [TestMethod]
        public void import_dxf_mtext_skips_a_numeric_format_code_without_semicolon()
        {
            string[] texts = ImportTexts(MText(@"\W1;\Q10\U+0047\U+0045\U+0057\U+0049\U+0043\U+0048\U+0054"));
            CollectionAssert.AreEqual(new[] { "GEWICHT" }, texts);
        }

        [TestMethod]
        public void import_dxf_mtext_numeric_format_codes_with_semicolon_keep_the_text_after_them()
        {
            string[] texts = ImportTexts(MText(@"\H2.5x;\T1.1;5;6"));
            CollectionAssert.AreEqual(new[] { "5;6" }, texts);
        }

        [TestMethod]
        public void import_dxf_text_decodes_unicode_escapes()
        {
            string[] texts = ImportTexts(Text(@"\U+00D8\u+0031\U+0030 H7"));
            CollectionAssert.AreEqual(new[] { "Ø10 H7" }, texts);
        }

        [TestMethod]
        public void import_dxf_text_keeps_an_incomplete_escape()
        {
            string[] texts = ImportTexts(Text(@"A\U+00G1"));
            CollectionAssert.AreEqual(new[] { @"A\U+00G1" }, texts);
        }

        private string[] ImportTexts(string entities)
        {
            string file = this.TestContext.TestName + ".dxf";
            File.WriteAllText(file, "  0\nSECTION\n  2\nHEADER\n  9\n$ACADVER\n  1\nAC1027\n  0\nENDSEC\n"
                + "  0\nSECTION\n  2\nENTITIES\n" + entities + "  0\nENDSEC\n  0\nEOF\n");
            Project project = Project.ReadFromFile(file, "dxf");
            Assert.IsNotNull(project);
            return project.GetActiveModel().AllObjects.OfType<Text>().Select(t => t.TextString).ToArray();
        }

        private static string MText(string value)
        {
            return "  0\nMTEXT\n  8\n0\n 10\n10.0\n 20\n20.0\n 30\n0.0\n 40\n2.5\n 41\n50.0\n 71\n1\n  1\n" + value + "\n";
        }

        private static string Text(string value)
        {
            return "  0\nTEXT\n  8\n0\n 10\n10.0\n 20\n20.0\n 30\n0.0\n 40\n2.5\n  1\n" + value + "\n";
        }
    }
}
