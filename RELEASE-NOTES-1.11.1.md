# CADability 1.11.1

CADability 1.11.1 is on [nuget.org](https://www.nuget.org/packages/CADability/1.11.1). Patch release with fixes of the DXF import and export, of the intersection of a plane with a cone, and the embedded ACadSharp 3.8.94.

> **No recompilation needed.** 1.11.1 is source and binary compatible with 1.11.0: no public API of CADability is added, removed or changed. Only applications that use the embedded ACadSharp directly see its changes since 3.8.49, see *Package*.

## Fixes

- **The intersection of a plane with a cone at the edge of a face** (`ConicalSurface.GetPlaneIntersection`, and `Face`, `Shell` and `Solid.GetPlaneIntersection`): when the plane passes through the circular edge of a conical face, e.g. the bottom plane of a solid at the end of a tapered hole, rounding errors put the intersection circle slightly outside the bounds of the face, and it was missing for some of the faces. The bounds are now checked with the given precision ([#606](https://github.com/FriendsOfCADability/CADability/issues/606)).
- **DXF export: group 11 of a TEXT** is now always the anchor point. For left aligned text it was written as (0,0,0); a reader that takes the group as authoritative put such a text at the origin.
- **DXF import: an MTEXT group without closing brace** (`{abc`) lost its last character, and an opening brace at the very end of the text dropped the whole MTEXT. Escaped braces (`\{`, `\}`) no longer open or close a group.

## Package

`CADability.1.11.1.nupkg` contains `CADability.dll` and `CADability.xml` for netstandard2.0, with `ACadSharp.dll` and `ACadSharp.xml` **3.8.94** embedded (3.8.49 in 1.11.0). Dependencies are unchanged. Symbols are on the nuget.org symbol server (`CADability.1.11.1.snupkg`, Source Link).

The FriendsOfCADability fork of ACadSharp is identical to DomCR/ACadSharp v3.8.94 now: its reader for DWG files of R10 to R12 went upstream (DomCR/ACadSharp#1451), and its change of TEXT group 11 is done by CADability's export (see *Fixes*). Importing the samples of ACadSharp, the R10 to R12 DWG samples and the test drawings of CADability gives the same geometry and texts as with 3.8.49, apart from:

- one more DIMENSION in an R12 DXF sample, which 3.8.49 dropped;
- the names of anonymous dimension blocks of R10 to R12 DWG drawings (`*D0` instead of `*D`).

The import is adapted to the new version, so tables look as before: a table cell whose file has no content format of its own is drawn with half the row height (ACadSharp 3.8.86 and later give such a cell AutoCAD's default height 0.18), and a cell that holds a block shows no `BLOCK_RECORD:<name>` as text.

Code that uses ACadSharp directly sees its API changes since 3.8.49, e.g. `TableEntity.Cell.MergedValue` is a `bool` now.
