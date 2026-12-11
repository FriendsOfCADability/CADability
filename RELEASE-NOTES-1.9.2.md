# CADability 1.9.2

CADability 1.9.2 is on [nuget.org](https://www.nuget.org/packages/CADability/1.9.2). Patch release: MTEXT imported from DXF no longer wraps a text onto a second line only because the substituted font is a few percent wider than the font the file was written with.

> **No recompilation needed.** 1.9.2 is source and binary compatible with 1.9.1: no public API is added, removed or changed.

## Fixes

- **DXF import of MTEXT column widths**: many programs write the MTEXT column width (group 41) as the width the text has in their font, which means "one line"; title blocks and exploded dimensions are typical. Measured with another font, because the font of the style is not installed or the style names none and the text falls back to Arial, the line came out a few percent wider, and CADability wrapped its last word onto a line of its own, on top of the text below. A text that is at most 15 % wider than its column now gets its own width as the column width and stays on one line. A text that needs wrapping beyond that still wraps at group 41, and a text narrower than its column keeps group 41 as its column width.

## Behaviour changes

- An imported MTEXT whose widest paragraph exceeds group 41 by up to 15 % is shown on one line, with `Text.ColumnWidth` set to the width of that paragraph instead of group 41.

## Package

`CADability.1.9.2.nupkg` contains `CADability.dll` and `CADability.xml` for netstandard2.0, with `ACadSharp.dll` and `ACadSharp.xml` 3.8.49 (FriendsOfCADability fork) embedded, as in 1.9.1. Dependencies are unchanged from 1.9.1. Symbols are on the nuget.org symbol server (`CADability.1.9.2.snupkg`, Source Link).
