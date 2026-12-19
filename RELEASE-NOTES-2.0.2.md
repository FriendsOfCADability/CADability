# CADability 2.0.2

*Not released yet: these notes grow with the fixes on master until 2.0.2 is released.*

> **No recompilation needed.** 2.0.2 is source and binary compatible with 2.0.1: no public API of CADability, CADability.LegacyBinary or CADability.Printing.Gdi is added, removed or changed.

## Fixes

- **A curve without line width or line pattern is painted without them** (`Line`, `Polyline`, `Ellipse`, `BSpline` and `GeneralCurve.PaintTo3D`). These curves set the line width and the pattern of the `IPaintTo3D` only when they had one, so a curve without them was painted with the width and pattern of whatever was painted before it: on the screen, in display lists and when printing. They now always pass their own, `null` included, which every `IPaintTo3D` paints as the thinnest line, without a pattern. Drawings in which objects without line width happened to look wide because of a neighbour now show them thin. The bug dates back to 1.x.
