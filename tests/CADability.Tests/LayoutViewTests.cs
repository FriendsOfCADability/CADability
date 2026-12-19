using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Runtime.CompilerServices;
using Path = System.IO.Path;

namespace CADability.Tests
{
    /// <summary>
    /// A <see cref="LayoutView"/> can be shown on every platform (issue #561). Since version 2.0 the kernel has no GDI+
    /// printing at all: the view only knows the neutral <see cref="CADability.PageSetup"/> it is printed with, and the
    /// user interface (<see cref="UserInterface.IUIService.Print"/>) does the printing.
    /// </summary>
    [TestClass]
    public class LayoutViewTests
    {
        private static string CdbFile(string name, [CallerFilePath] string thisFile = "")
            => Path.Combine(Path.GetDirectoryName(thisFile), "Files", "CDB", name);

        [TestMethod]
        public void ANewLayoutCanBeShownWithoutPrinting()
        {
            Project project = Project.CreateSimpleProject();
            Layout layout = new Layout(project) { PaperWidth = 297, PaperHeight = 210 };
            LayoutView view = new LayoutView(layout, project);
            Assert.AreSame(layout, view.Layout);
            if (project.DefaultPageSetup == null)
            {
                // no page settings anywhere: the default paper in the orientation of the layout
                Assert.IsTrue(view.PageSetup.Landscape);
            }
        }

        [TestMethod]
        public void ALayoutWithPageSettingsCanBeShownWithoutPrinting()
        {
            // the layouts of a 1.x file with GDI+ page settings, read into the neutral PageSetup
            Project project = Project.ReadFromFile(CdbFile("pagesettings-1x-net48.cdb.json"), "cdb");
            Assert.IsNotNull(project);
            Assert.IsTrue(project.LayoutCount > 0);
            for (int i = 0; i < project.LayoutCount; ++i)
            {
                Layout layout = project.GetLayout(i);
                PageSetup expected = layout.PageSetup ?? project.DefaultPageSetup;
                Assert.IsNotNull(expected, layout.Name);
                LayoutView view = new LayoutView(layout, project);
                PageSetup printedWith = view.PageSetup;
                Assert.AreNotSame(expected, printedWith, layout.Name + ": a copy, printing must not change the layout");
                Assert.AreEqual(expected.Landscape, printedWith.Landscape, layout.Name);
                Assert.AreEqual(expected.PaperName, printedWith.PaperName, layout.Name);
            }
        }
    }
}
