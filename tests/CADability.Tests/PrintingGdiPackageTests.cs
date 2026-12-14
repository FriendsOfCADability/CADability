using CADability.Printing.Gdi;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CADability.Tests
{
    /// <summary>
    /// The package CADability.Printing.Gdi prints layouts with GDI+ for applications that use CADability as a NuGet package:
    /// the kernel leaves printing to <see cref="UserInterface.IUIService.Print"/>, and the implementation needs internals of
    /// the kernel, so an application could not copy it from CADability.Forms.
    /// </summary>
    [TestClass]
    public class PrintingGdiPackageTests
    {
        [TestMethod]
        public void ThePackageHasTheVersionOfCADability()
        {
            Assert.AreEqual(typeof(Project).Assembly.GetName().Version, typeof(GdiPrinting).Assembly.GetName().Version);
        }

        [TestMethod]
        public void ThePackageNeedsNeitherWindowsFormsNorOpenGL()
        {
            // an application with a user interface of its own references the package without CADability.Forms
            string[] referenced = typeof(GdiPrinting).Assembly.GetReferencedAssemblies().Select(a => a.Name).ToArray();
            CollectionAssert.DoesNotContain(referenced, "System.Windows.Forms");
            CollectionAssert.DoesNotContain(referenced, "CADability.Forms");
            Assert.IsNull(typeof(GdiPrinting).Assembly.GetType("CADability.Printing.Gdi.PaintToOpenGL"));
        }

        [TestMethod]
        public void TheKernelLetsThePackageUseItsInternals()
        {
            // PrintToGDI uses the quad tree, the font cache and the patches of a layout, which are internal
            System.Runtime.CompilerServices.InternalsVisibleToAttribute[] friends = typeof(Project).Assembly
                .GetCustomAttributes(typeof(System.Runtime.CompilerServices.InternalsVisibleToAttribute), false)
                .Cast<System.Runtime.CompilerServices.InternalsVisibleToAttribute>().ToArray();
            Assert.IsTrue(friends.Any(f => f.AssemblyName.StartsWith("CADability.Printing.Gdi, PublicKey=")));
        }

#if WINDOWS
        [TestMethod]
        public void CADabilityFormsPrintsWithOpenGLBitmaps()
        {
            // without a bitmap renderer the package prints as vector graphics; CADability.Forms provides its OpenGL renderer
            System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(CADability.Forms.CadFrame).TypeHandle);
            Assert.IsNotNull(GdiPrinting.BitmapRenderer);
        }
#endif
    }
}
