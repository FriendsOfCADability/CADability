using CADability.GeoObject;
using CADability.UserInterface;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Printing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using CADability.Printing.Gdi;
using Action = CADability.Actions.Action;

namespace CADability.Forms
{
    /* TODO: change IFrame for "KernelOnly" KO
     * Step by Step implement missing methods (copy implementation from SingleDocumentFrame) 
     * and remove interface methods from IFrame with "#if KO" ...
     */
    /// <summary>
    /// Implementation of the abstract FrameImpl, doing things, you cannot do in .NET Core
    /// </summary>
    public class CadFrame : FrameImpl, IUIService
    {
        // texts get their fonts from GDI as before issue #412, unless the application has chosen a font provider
        static CadFrame()
        {
            GdiFontProvider.MakeDefault();
            // layouts are printed patch by patch, each rendered with OpenGL into a bitmap at the printer's resolution
            GdiPrinting.BitmapRenderer = (bitmap, precision) =>
            {
                PaintToOpenGL paintTo3D = new PaintToOpenGL(precision);
                paintTo3D.Init(bitmap);
                return paintTo3D;
            };
        }

        #region PRIVATE FIELDS

        private ICommandHandler commandHandler;

        #endregion PRIVATE FIELDS

        #region PUBLIC PROPERTIES

        /// <summary>
        /// The parent form menu
        /// </summary>
        public MenuStrip FormMenu { set; private get; }

        /// <summary>
        /// Action that delegate the progress.
        /// In this way we can use a custom progress ui.
        /// </summary>
        public Action<bool, double, string> ProgressAction { get; set; }

        #endregion PUBLIC PROPERTIES

        /// <summary>
        /// Constructor without form dependency.
        /// </summary>
        /// <param name="propertiesExplorer"></param>
        /// <param name="cadCanvas"></param>
        /// <param name="commandHandler"></param>
        public CadFrame(PropertiesExplorer propertiesExplorer, CadCanvas cadCanvas, ICommandHandler commandHandler) 
            : base(propertiesExplorer, cadCanvas)
        {
            this.commandHandler = commandHandler;
            if (cadCanvas != null) SplitViewHost = new SplitCanvasHost(cadCanvas, this); // the menu "View" → "Split window"
        }
        /// <summary>
        /// Constructor without form dependency.
        /// </summary>        
        /// <param name="cadCanvas"></param>
        /// <param name="commandHandler"></param>
        public CadFrame(CadCanvas cadCanvas, ICommandHandler commandHandler)
            : base(cadCanvas)
        {
            this.commandHandler = commandHandler;
            if (cadCanvas != null) SplitViewHost = new SplitCanvasHost(cadCanvas, this); // the menu "View" → "Split window"
        }

        #region FrameImpl override

        public override bool OnCommand(string MenuId)
        {
            if (commandHandler != null && commandHandler.OnCommand(MenuId)) return true;
            return base.OnCommand(MenuId);
        }

        public override bool OnUpdateCommand(string MenuId, CommandState CommandState)
        {
            if (commandHandler != null && commandHandler.OnUpdateCommand(MenuId, CommandState)) return true;
            return base.OnUpdateCommand(MenuId, CommandState);
        }

        public override void UpdateMRUMenu(string[] mruFiles)
        {
            if (this.FormMenu != null)
            {
                foreach (ToolStripItem item in this.FormMenu.Items)
                {
                    if (item is ToolStripMenuItem mi) UpdateMRUMenu(mi, mruFiles);
                }
            }
        }

        private void UpdateMRUMenu(ToolStripMenuItem mi, string[] mruFiles)
        {
            if (mi.HasDropDownItems)
            {
                foreach (ToolStripItem item in mi.DropDownItems)
                {
                    if (item is ToolStripMenuItem mmi) UpdateMRUMenu(mmi, mruFiles);
                }
            }
            else
            {
                MenuItemWithHandler mid = mi as MenuItemWithHandler;
                if (mid != null)
                {
                    MenuWithHandler mwh = mid.Tag as MenuWithHandler;
                    if (mwh != null)
                    {
                        string MenuId = mwh.ID;
                        if (MenuId.StartsWith("MenuId.File.Mru.File"))
                        {
                            string filenr = MenuId.Substring("MenuId.File.Mru.File".Length);
                            try
                            {
                                int n = int.Parse(filenr);
                                if (n <= mruFiles.Length && n > 0)
                                {
                                    string[] parts = mruFiles[mruFiles.Length - n].Split(';');
                                    if (parts.Length > 1)
                                        mid.Text = parts[0];
                                }
                            }
                            catch (FormatException) { }
                            catch (OverflowException) { }
                        }
                    }
                }
            }
        }

        #endregion FrameImpl override

        #region IUIService implementation
        public override IUIService UIService => this;
        GeoObjectList IUIService.GetDataPresent(object data)
        {
            if (data is IDataObject idata)
            {
                if (idata.GetDataPresent(System.Windows.Forms.DataFormats.Serializable))
                {
                    return idata.GetData(System.Windows.Forms.DataFormats.Serializable) as GeoObjectList;
                }
            }
            return null;
        }
        Substitutes.Keys IUIService.ModifierKeys => (Substitutes.Keys)Control.ModifierKeys;
        System.Drawing.Point IUIService.CurrentMousePosition => System.Windows.Forms.Control.MousePosition;
        private static Dictionary<string, string> directories = new Dictionary<string, string>();
        Substitutes.DialogResult IUIService.ShowOpenFileDlg(string id, string title, string filter, ref int filterIndex, out string fileName)
        {
            OpenFileDialog openFileDialog = new OpenFileDialog();
            openFileDialog.Filter = filter;
            openFileDialog.FilterIndex = filterIndex;
            if (!string.IsNullOrWhiteSpace(title)) openFileDialog.Title = title;
            if (!string.IsNullOrWhiteSpace(id) && directories.TryGetValue(id, out string directory))
            {
                openFileDialog.InitialDirectory = directory;
            }
            else
            {
                openFileDialog.RestoreDirectory = true;
            }

            Substitutes.DialogResult res = (Substitutes.DialogResult)openFileDialog.ShowDialog(Application.OpenForms[0]);
            if (res == Substitutes.DialogResult.OK)
            {
                filterIndex = openFileDialog.FilterIndex;
                fileName = openFileDialog.FileName;
                if (!string.IsNullOrWhiteSpace(id))
                {
                    directory = System.IO.Path.GetDirectoryName(fileName);
                    directories[id] = directory;
                }
            }
            else
            {
                fileName = null;
            }
            return res;
        }
        Substitutes.DialogResult IUIService.ShowSaveFileDlg(string id, string title, string filter, ref int filterIndex, ref string fileName)
        {
            SaveFileDialog saveFileDialog = new SaveFileDialog();
            saveFileDialog.Filter = filter;
            saveFileDialog.FilterIndex = filterIndex;
            if (!string.IsNullOrWhiteSpace(title)) saveFileDialog.Title = title;
            if (!string.IsNullOrWhiteSpace(id) && directories.TryGetValue(id, out string directory))
            {
                saveFileDialog.InitialDirectory = directory;
            }
            else
            {
                saveFileDialog.RestoreDirectory = true;
            }

            Substitutes.DialogResult res = (Substitutes.DialogResult)saveFileDialog.ShowDialog(Application.OpenForms[0]);
            if (res == Substitutes.DialogResult.OK)
            {
                filterIndex = saveFileDialog.FilterIndex;
                fileName = saveFileDialog.FileName;
                if (!string.IsNullOrWhiteSpace(id))
                {
                    directory = System.IO.Path.GetDirectoryName(fileName);
                    directories[id] = directory;
                }
            }
            return res;
        }
        Substitutes.DialogResult IUIService.ShowMessageBox(string text, string caption, Substitutes.MessageBoxButtons buttons)
        {
            return (Substitutes.DialogResult)MessageBox.Show(Application.OpenForms[0], text, caption, (System.Windows.Forms.MessageBoxButtons)buttons);
        }
        Substitutes.DialogResult IUIService.ShowColorDialog(ref System.Drawing.Color color)
        {
            ColorDialog colorDialog = new ColorDialog();
            colorDialog.Color = color;
            Substitutes.DialogResult dlgres = (Substitutes.DialogResult)colorDialog.ShowDialog(Application.OpenForms[0]);
            color = colorDialog.Color;
            return dlgres;
        }
        void IUIService.ShowProgressBar(bool show, double percent, string title)
        {
            this.ProgressAction?.Invoke(show, percent, title);
        }
        // Images handed out by IUIService.GetBitmap, keyed by "filename:index". Hotspot icons are requested on every repaint,
        // and the paint interfaces cache per RasterImage instance, so the same name must always yield the same instance.
        private static readonly Dictionary<string, RasterImage> stripBitmapCache = new Dictionary<string, RasterImage>();
        /// <summary>
        /// Returns an image of a bitmap strip of the embedded resources; the name is in the form filename:index.
        /// The image is cached and shared between all callers.
        /// </summary>
        /// <param name="name">filename:index</param>
        /// <returns>The image, null if there is none with this name</returns>
        RasterImage IUIService.GetBitmap(string name)
        {
            lock (stripBitmapCache)
            {
                if (stripBitmapCache.TryGetValue(name, out RasterImage cached)) return cached;
            }
            string[] parts = name.Split(':');
            if (parts.Length == 2)
            {
                using (ImageList il = BitmapTable.GetImageList(parts[0], 15, 15))
                {
                    if (il != null)
                    {
                        try
                        {
                            int ind = int.Parse(parts[1]);
                            // ImageList.Images[ind] creates a new Bitmap that does not depend on the ImageList, so it survives disposing the list
                            if (il.Images[ind] is Bitmap bitmap)
                            {
                                lock (stripBitmapCache)
                                {
                                    if (stripBitmapCache.TryGetValue(name, out RasterImage other))
                                    {
                                        bitmap.Dispose();
                                        return other;
                                    }
                                    RasterImage res = GdiImages.Share(bitmap); // painted with this bitmap, which therefore lives as long as the image
                                    stripBitmapCache[name] = res;
                                    return res;
                                }
                            }
                        }
                        catch (FormatException) { }
                        catch (OverflowException) { }
                        catch (ArgumentOutOfRangeException) { }
                    }
                }
            }
            return null;
        }
        PageSetup IUIService.ShowPageSetupDlg(PageSetup pageSetup)
        {
            using (PrintDocument printDocument = GdiPrinting.CreatePrintDocument(pageSetup))
            using (PageSetupDialog psd = new PageSetupDialog())
            {
                psd.AllowPrinter = true;
                psd.EnableMetric = true;
                psd.Document = printDocument;
                try
                {
                    if (psd.ShowDialog() != DialogResult.OK) return null;
                    return psd.PageSettings.ToPageSetup();
                }
                catch (InvalidPrinterException)
                {
                    return null; // no printer installed
                }
            }
        }
        PageSetup IUIService.ShowPrintDlg(PageSetup pageSetup)
        {
            using (PrintDocument printDocument = GdiPrinting.CreatePrintDocument(pageSetup))
            using (PrintDialog printDialog = new PrintDialog())
            {
                printDialog.Document = printDocument;
                printDialog.AllowSomePages = false;
                printDialog.AllowCurrentPage = false;
                printDialog.AllowSelection = false;
                printDialog.AllowPrintToFile = false;
                try
                {
                    if (printDialog.ShowDialog() != DialogResult.OK) return null;
                    return printDocument.DefaultPageSettings.ToPageSetup();
                }
                catch (InvalidPrinterException)
                {
                    return null; // no printer installed
                }
            }
        }
        void IUIService.Print(IView view, PageSetup pageSetup)
        {
            GdiPrinting.Print(view, pageSetup);
        }
        void IUIService.SetClipboardData(GeoObjectList objects, bool copy)
        {
            if (objects != null && objects.Count > 0)
            {
                using (MemoryStream ms = new MemoryStream())
                {
                    JsonSerialize js = new JsonSerialize();
                    try
                    {
                        js.ToStream(ms, objects);
                        Clipboard.SetDataObject(ms.ToArray(), copy);
                    }
                    catch { }
                }
            }
        }
        GeoObjectList IUIService.GetClipboardData()
        {
            try
            {
                IDataObject data = Clipboard.GetDataObject();
                if (data == null) return null;
                byte[] bytes = data.GetData(typeof(byte[])) as byte[];
                if (bytes != null)
                {
                    using (MemoryStream ms = new MemoryStream(bytes))
                    {
                        JsonSerialize js = new JsonSerialize();
                        return js.FromStream(ms) as GeoObjectList;
                    }
                }
            }
            catch { }
            return null;
        }
        bool IUIService.HasClipboardData()
        {
            try
            {
                IDataObject data = Clipboard.GetDataObject();
                return data != null && data.GetDataPresent(typeof(byte[]));
            }
            catch { }
            return false;
        }
        event EventHandler IUIService.ApplicationIdle
        {
            add
            {
                Application.Idle += value;
            }

            remove
            {
                Application.Idle -= value;
            }
        }
        #endregion
    }
}
