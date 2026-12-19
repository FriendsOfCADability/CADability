# CADability 1.11.2

Not released yet. Patch release with fixes of printing layouts and of the line width and pattern of curves, ported from CADability 2.0.1 and 2.0.2.

> **No recompilation needed.** 1.11.2 is source and binary compatible with 1.11.1: no public API of CADability is added, removed or changed.

## Fixes

- **Printing: the layout sits at its place on the paper** (`LayoutView.Print`, `PrintToGDI.OnPrintPage`). A printer draws from the corner of the area it can print on, which lies its hard margins inside the paper, and the whole layout was moved by them: on a printer with hard margins of 3.3 and 4.8 mm a frame 10 mm from the edges of an A4 sheet came out 6.7 mm from the right and 5.2 mm from the bottom edge, and what lay close to those edges was cut off. The hard margins are now subtracted, both for vector graphics and for patches printed as bitmaps. A print preview draws from the corner of the paper and is unchanged.
- **Printing: an object without line width is printed as a thin line** of 0.25 mm on the paper. It was printed 1 mm thick when a layout is printed as vector graphics (`Printing.PrintingMode` 1): frames, hatch lines and the like.
- **Printing a layout as bitmaps** (the default of `Printing.PrintingMode`): curves are approximated to 0.05 mm on the paper; a thousandth of the size of the model printed a circle of 50 mm in a drawing of 300 mm with visible corners. The bitmap handed to the paint interface of `Frame.UIService` has the resolution of the printer (`Bitmap.HorizontalResolution`), so that a renderer can convert widths in mm on the paper to pixels.
- **Printing: line widths of a 3D layout printed with hidden lines** (`Printing.GDICoverage`) are converted to the paper like those of a 2D layout; they were taken as mm on the paper whatever the scale of the patch.
- **A curve without line width or line pattern no longer keeps those of the object painted before it** (`Line`, `Polyline`, `Ellipse`, `BSpline` and `GeneralCurve.PaintTo3D`). Such a curve set neither on the paint interface and was painted with the width and pattern of whatever came before it: on the screen, in display lists and in prints. A line without width that followed a wide dashed line was drawn wide and dashed.

Printing a `GDI2DView` (`PrintSinglePage`) is unchanged.
