# CADability 2.0.1

*Not released yet: these notes grow with the fixes on master until 2.0.1 is released.*

Patch release with fixes of printing with the package CADability.Printing.Gdi.

> **No recompilation needed.** 2.0.1 is source and binary compatible with 2.0.0: no public API of CADability, CADability.LegacyBinary or CADability.Printing.Gdi is added, removed or changed.

## Fixes

- **Printing: the layout sits at its place on the paper** (`GdiPrinting.Print`, `PrintToGDI.OnPrintPage`). A printer draws from the corner of the area it can print on, which lies its hard margins inside the paper, and the whole layout was moved by them: on a printer with hard margins of 3.3 and 4.8 mm a frame 10 mm from the edges of an A4 sheet came out 6.7 mm from the right and 5.2 mm from the bottom edge, and what lay close to those edges was cut off. The hard margins are now subtracted, both for vector graphics and for patches printed as bitmaps. A print preview draws from the corner of the paper and is unchanged. The bug dates back to 1.x.
- **Printing: an object without line width is printed as a thin line** of 0.25 mm on the paper. It was printed 1 mm thick in vector graphics (`Printing.PrintingMode` 1, or no `GdiPrinting.BitmapRenderer`): frames, hatch lines and the glyphs of the stroke fonts (*Hershey Simplex*, *txt* and the other SHX names), which came out as bars. The bug dates back to 1.x; with the stroke fonts of 2.0 it also hits texts.
- **Printing as bitmaps** (`GdiPrinting.BitmapRenderer`, the default of `Printing.PrintingMode`): curves are approximated to 0.05 mm on the paper; a thousandth of the size of the model printed a circle of 50 mm in a drawing of 300 mm with visible corners. The bitmap handed to the renderer has the resolution of the printer (`Bitmap.HorizontalResolution`), so that a renderer can convert widths in mm on the paper to pixels.
- **Printing: line widths of a 3D layout printed with hidden lines** (`Printing.GDICoverage`) are converted to the paper like those of a 2D layout; they were taken as mm on the paper whatever the scale of the patch.
