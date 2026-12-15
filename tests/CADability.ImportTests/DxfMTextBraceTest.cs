using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using CADability;
using CADability.GeoObject;

namespace CADability.ImportTests
{
    /// <summary>
    /// Braces group a part of an MTEXT. When the closing brace was missing, the import cut the
    /// last character off the group ("{abc" became "ab"), and an opening brace at the very end
    /// of the text threw, so that the whole text was missing in the model. An escaped brace
    /// inside a group ("\}") was counted as the end of the group.
    /// </summary>
    [TestClass]
    public class DxfMTextBraceTest
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public void import_dxf_mtext_keeps_the_text_before_an_opening_brace_at_the_end()
        {
            string[] texts = ImportTexts(MText(@"abc{"));
            CollectionAssert.AreEqual(new[] { "abc" }, texts);
        }

        [TestMethod]
        public void import_dxf_mtext_keeps_the_whole_text_of_a_group_without_closing_brace()
        {
            string[] texts = ImportTexts(MText(@"{abc"));
            CollectionAssert.AreEqual(new[] { "abc" }, texts);
        }

        [TestMethod]
        public void import_dxf_mtext_strips_format_codes_in_a_group_without_closing_brace()
        {
            string[] texts = ImportTexts(MText(@"M8 {\fArial|b1;x 25"));
            CollectionAssert.AreEqual(new[] { "M8 x 25" }, texts);
        }

        [TestMethod]
        public void import_dxf_mtext_keeps_a_backslash_at_the_end_of_a_group_without_closing_brace()
        {
            string[] texts = ImportTexts(MText(@"{abc\"));
            CollectionAssert.AreEqual(new[] { @"abc\" }, texts);
        }

        [TestMethod]
        public void import_dxf_mtext_escaped_closing_brace_does_not_end_the_group()
        {
            string[] texts = ImportTexts(MText(@"{a\}b}c"));
            CollectionAssert.AreEqual(new[] { "a}bc" }, texts);
        }

        [TestMethod]
        public void import_dxf_mtext_escaped_opening_brace_does_not_open_a_group()
        {
            string[] texts = ImportTexts(MText(@"{a\{b}c"));
            CollectionAssert.AreEqual(new[] { "a{bc" }, texts);
        }

        [TestMethod]
        public void import_dxf_mtext_nested_and_empty_groups_stay_as_they_were()
        {
            string[] texts = ImportTexts(MText(@"{}a{b{\H2x;c}d}e"));
            CollectionAssert.AreEqual(new[] { "abcde" }, texts);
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
    }
}
