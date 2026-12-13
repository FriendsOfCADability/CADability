using CADability.GeoObject;
using CADability.UserInterface;
using System;
using System.Collections;
using System.Drawing;
using System.Drawing.Printing;

namespace CADability.Forms
{
    /// <summary>
    /// Printing with GDI+ (System.Drawing.Printing): the conversion between CADability's platform neutral
    /// <see cref="PageSetup"/> and the GDI+ page settings, and the printing of a <see cref="LayoutView"/> or a
    /// <see cref="GDI2DView"/>. Up to version 1.x this was part of the kernel; since 2.0 the kernel asks the
    /// <see cref="IUIService"/> to print (<see cref="IUIService.Print"/>), and <see cref="CadFrame"/> does it here.
    /// </summary>
    public static class GdiPrinting
    {
        // GDI+ measures paper and margins in hundredths of an inch, PageSetup in mm
        private const double HundredthInch = 0.254;

        /// <summary>
        /// The page settings of a GDI+ <see cref="PageSettings"/>.
        /// </summary>
        /// <param name="pageSettings">The GDI+ page settings, may be null</param>
        /// <returns>The page settings, null for null</returns>
        public static PageSetup ToPageSetup(this PageSettings pageSettings)
        {
            if (pageSettings == null) return null;
            PageSetup res = new PageSetup();
            res.Landscape = pageSettings.Landscape;
            PaperSize paper = pageSettings.PaperSize;
            if (paper != null)
            {
                res.PaperName = paper.PaperName;
                res.PaperKind = paper.RawKind;
                res.PaperWidth = paper.Width * HundredthInch;
                res.PaperHeight = paper.Height * HundredthInch;
            }
            Margins margins = pageSettings.Margins;
            if (margins != null)
            {
                res.MarginLeft = margins.Left * HundredthInch;
                res.MarginRight = margins.Right * HundredthInch;
                res.MarginTop = margins.Top * HundredthInch;
                res.MarginBottom = margins.Bottom * HundredthInch;
            }
            string printer = pageSettings.PrinterSettings?.PrinterName;
            res.PrinterName = string.IsNullOrEmpty(printer) ? null : printer;
            return res;
        }

        /// <summary>
        /// Applies the page settings to a GDI+ print document: the printer, if it is installed, the paper of that printer
        /// with the same kind, name or size (or a custom paper of this size), the orientation and the margins.
        /// </summary>
        /// <param name="pageSetup">The page settings to apply</param>
        /// <param name="printDocument">The print document to change</param>
        /// <exception cref="InvalidPrinterException">No printer is installed</exception>
        public static void ApplyTo(this PageSetup pageSetup, PrintDocument printDocument)
        {
            PrinterSettings printer = printDocument.PrinterSettings;
            if (!string.IsNullOrEmpty(pageSetup.PrinterName))
            {
                foreach (string installed in PrinterSettings.InstalledPrinters)
                {
                    if (installed == pageSetup.PrinterName)
                    {
                        printer.PrinterName = pageSetup.PrinterName;
                        break;
                    }
                }
            }
            PageSettings pageSettings = printDocument.DefaultPageSettings;
            if (pageSetup.PaperWidth > 0 && pageSetup.PaperHeight > 0)
            {
                int width = (int)Math.Round(pageSetup.PaperWidth / HundredthInch), height = (int)Math.Round(pageSetup.PaperHeight / HundredthInch);
                PaperSize found = null;
                foreach (PaperSize size in printer.PaperSizes)
                {
                    bool sameSize = Math.Abs(size.Width - width) <= 1 && Math.Abs(size.Height - height) <= 1;
                    if (pageSetup.PaperKind != 0 && size.RawKind == pageSetup.PaperKind && sameSize) { found = size; break; }
                    if (found == null && sameSize && (pageSetup.PaperName == null || size.PaperName == pageSetup.PaperName)) found = size;
                }
                pageSettings.PaperSize = found ?? new PaperSize(pageSetup.PaperName ?? "Custom", width, height);
            }
            pageSettings.Landscape = pageSetup.Landscape;
            pageSettings.Margins = new Margins((int)Math.Round(pageSetup.MarginLeft / HundredthInch), (int)Math.Round(pageSetup.MarginRight / HundredthInch),
                (int)Math.Round(pageSetup.MarginTop / HundredthInch), (int)Math.Round(pageSetup.MarginBottom / HundredthInch));
        }

        /// <summary>
        /// A new print document with the page settings of <paramref name="pageSetup"/>, or with the defaults of the default
        /// printer for null. When no printer is installed, the settings cannot be applied, and the document has the defaults.
        /// </summary>
        /// <param name="pageSetup">The page settings, may be null</param>
        /// <returns>The print document, which the caller disposes</returns>
        public static PrintDocument CreatePrintDocument(PageSetup pageSetup)
        {
            PrintDocument res = new PrintDocument();
            try
            {
                pageSetup?.ApplyTo(res);
            }
            catch (InvalidPrinterException) { } // no printer installed
            return res;
        }

        /// <summary>
        /// Prints <paramref name="view"/> with the page settings <paramref name="pageSetup"/>: a <see cref="LayoutView"/> with
        /// <see cref="Print(LayoutView, PrintDocument)"/>, a <see cref="GDI2DView"/> with
        /// <see cref="PrintSinglePage(GDI2DView, PrintDocument)"/>. Other views are not printed.
        /// </summary>
        /// <param name="view">The view to print</param>
        /// <param name="pageSetup">The page settings, null for the defaults of the default printer</param>
        public static void Print(IView view, PageSetup pageSetup)
        {
            using (PrintDocument printDocument = CreatePrintDocument(pageSetup))
            {
                if (view is LayoutView layoutView) layoutView.Print(printDocument);
                else if (view is GDI2DView gdiView) gdiView.PrintSinglePage(printDocument);
            }
        }

        /// <summary>
        /// Prints the layout of <paramref name="layoutView"/> on a single page with the provided print document. Depending on
        /// the global setting "Printing.PrintingMode" the patches are either output as vector graphics via
        /// <see cref="PrintToGDI"/> (mode 1, with hidden line removal and shading) or each patch is rendered with OpenGL into
        /// a bitmap at the printer resolution, which is placed on the page. The paper size of the layout is assumed to be in
        /// mm. Exceptions of the printing system are swallowed.
        /// </summary>
        /// <param name="layoutView">The view of the layout to print</param>
        /// <param name="printDocument">The print document to print to, with the printer and page settings already set</param>
        public static void Print(this LayoutView layoutView, PrintDocument printDocument)
        {
            PrintPageEventHandler onPrintPage;
            if (Settings.GlobalSettings.GetIntValue("Printing.PrintingMode", 0) == 1) onPrintPage = new PrintToGDI(layoutView).OnPrintPage;
            else onPrintPage = (sender, e) => PrintPatchesAsBitmaps(layoutView.Layout, e);
            printDocument.PrintPage += onPrintPage;
            try
            {
                printDocument.Print();
            }
            catch (Exception e) when (!(e is OutOfMemoryException))
            {
            }
            finally
            {
                printDocument.PrintPage -= onPrintPage;
            }
        }

        /// <summary>
        /// Prints the contents of <paramref name="gdiView"/> on a single page via <see cref="PrintToGDI"/>. The paper of the view
        /// (<see cref="GDI2DView.PaperWidth"/> by <see cref="GDI2DView.PaperHeight"/>) is fitted onto the page, so the paper size
        /// should be set. Exceptions of the printing system are swallowed.
        /// </summary>
        /// <param name="gdiView">The view to print</param>
        /// <param name="printDocument">The print document to print to, with the printer and page settings already set</param>
        public static void PrintSinglePage(this GDI2DView gdiView, PrintDocument printDocument)
        {
            PrintToGDI pdg = new PrintToGDI(gdiView);
            printDocument.PrintPage += pdg.OnPrintPage;
            try
            {
                printDocument.Print();
            }
            catch (Exception e) when (!(e is OutOfMemoryException))
            {
            }
            finally
            {
                printDocument.PrintPage -= pdg.OnPrintPage;
            }
        }

        /// <summary>
        /// Renders each patch of the layout with OpenGL into a bitmap at the resolution of the printer and draws it on the
        /// page.
        /// </summary>
        private static void PrintPatchesAsBitmaps(Layout layout, PrintPageEventArgs e)
        {
            double fctpap = 100 / 25.4; // the page is always in hundredths of an inch
            double fct = e.Graphics.DpiX / 25.4; // the real resolution of the printer
            e.Graphics.PageScale = 1.0f;
            for (int i = 0; i < layout.PatchCount; ++i)
            {
                LayoutPatch lp = layout.Patches[i];
                e.Graphics.Transform = new System.Drawing.Drawing2D.Matrix((float)fctpap, 0.0f, 0.0f, (float)-fctpap, 0.0f, (float)(layout.PaperHeight * fctpap));
                BoundingRect ext;
                if (lp.Area != null) ext = lp.Area.Extent;
                else ext = new BoundingRect(0.0, 0.0, layout.PaperWidth, layout.PaperHeight);
                // a too big bitmap runs out of memory in OpenGL, a too small one prints too coarse
                GeoPoint2D ll = ext.GetLowerLeft();
                GeoPoint2D ur = ext.GetUpperRight();
                Rectangle clipRectangle = Rectangle.FromLTRB((int)ll.x, (int)ll.y, (int)ur.x, (int)ur.y);
                using (Bitmap paintToBitmap = new Bitmap((int)(clipRectangle.Width * fct), (int)(clipRectangle.Height * fct)))
                {
                    PaintToOpenGL paintTo3D = new PaintToOpenGL(lp.Model.Extent.Size / 1000);
                    paintTo3D.Init(paintToBitmap);
                    IPaintTo3D ipaintTo3D = paintTo3D;
                    ipaintTo3D.MakeCurrent();
                    ipaintTo3D.Clear(Color.White);
                    ipaintTo3D.AvoidColor(Color.White);

                    Projection pr = lp.Projection.Clone();
                    pr.SetUnscaledProjection(new ModOp(1, 0, 0, 0, 0, -1, 0, 0, 0, 0, 1, 0) * pr.UnscaledProjection);
                    pr.GetPlacement(out double factor, out double dx, out double dy);
                    pr.SetPlacement(fct * factor, fct * (dx - ext.Left), fct * (dy - ext.Bottom));
                    ipaintTo3D.SetProjection(pr, lp.Model.Extent);
                    ipaintTo3D.UseZBuffer(true);
                    ipaintTo3D.PaintFaces(PaintTo3D.PaintMode.All);
                    ipaintTo3D.UseLineWidth = true;
                    // no display lists here: they do not work when painting to a bitmap
                    foreach (IGeoObject go in lp.Model)
                    {
                        PaintFlatVisibleLayer(ipaintTo3D, go, lp.visibleLayers);
                    }
                    ipaintTo3D.Dispose();

                    paintToBitmap.MakeTransparent(Color.White);
                    PointF[] dest = new PointF[3];
                    dest[0].X = (float)ll.x;
                    dest[0].Y = (float)ur.y;
                    dest[1].X = (float)ur.x;
                    dest[1].Y = (float)ur.y;
                    dest[2].X = (float)ll.x;
                    dest[2].Y = (float)ll.y;
                    RectangleF src = new RectangleF(new PointF(0.0f, 0.0f), paintToBitmap.Size);
                    e.Graphics.DrawImage(paintToBitmap, dest, src, GraphicsUnit.Pixel);
                }
            }
        }

        /// <summary>
        /// Paints the object without display lists, if it is on a visible layer; blocks are broken down to their children,
        /// which may be on different layers.
        /// </summary>
        private static void PaintFlatVisibleLayer(IPaintTo3D paintTo3D, IGeoObject go, Hashtable visibleLayers)
        {
            if (go is Block blk)
            {
                for (int i = 0; i < blk.Count; ++i) PaintFlatVisibleLayer(paintTo3D, blk.Child(i), visibleLayers);
            }
            else if (go is BlockRef blockRef)
            {
                PaintFlatVisibleLayer(paintTo3D, blockRef.Flattened, visibleLayers);
            }
            else if (go.Layer == null || visibleLayers.ContainsKey(go.Layer))
            {
                go.PrePaintTo3D(paintTo3D);
                go.PaintTo3D(paintTo3D);
            }
        }
    }
}
