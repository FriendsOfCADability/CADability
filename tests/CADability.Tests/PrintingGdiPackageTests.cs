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
            // the file version follows the package version, the assembly version changes only with the major version
            System.Reflection.Assembly kernel = typeof(Project).Assembly, package = typeof(GdiPrinting).Assembly;
            Assert.AreEqual(FileVersion(kernel), FileVersion(package));
            Assert.AreEqual(kernel.GetName().Version, package.GetName().Version);
        }

        [TestMethod]
        public void TheAssemblyVersionChangesOnlyWithTheMajorVersion()
        {
            // .NET Framework applications then need no new binding redirect for a minor or patch release
            System.Version file = FileVersion(typeof(Project).Assembly);
            Assert.AreEqual(new System.Version(file.Major, 0, 0, 0), typeof(Project).Assembly.GetName().Version);
            Assert.AreEqual(new System.Version(file.Major, 0, 0, 0), typeof(GdiPrinting).Assembly.GetName().Version);
        }

        private static System.Version FileVersion(System.Reflection.Assembly assembly)
        {
            return new System.Version(((System.Reflection.AssemblyFileVersionAttribute)System.Attribute.GetCustomAttribute(assembly,
                typeof(System.Reflection.AssemblyFileVersionAttribute))).Version);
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
