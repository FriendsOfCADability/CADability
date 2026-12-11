# CADability 1.9.2

CADability 1.9.2 is on [nuget.org](https://www.nuget.org/packages/CADability/1.9.2). Patch release: texts imported from DXF get the TrueType font their style names in its extended data instead of Arial. Texts of such styles were shown in Arial, upright and regular, and MTEXT measured with Arial could come out wider than the column the file was written for and wrap onto a second line.

> **No recompilation needed.** 1.9.2 is source and binary compatible with 1.9.1: no public API is added, removed or changed.

## Fixes

- **DXF import of TrueType text styles**: AutoCAD keeps the family of a TrueType style in the style's extended data (application `ACAD`): group 1000 is the family, e.g. "Century Gothic", group 1071 flags with `0x1000000` for italic and `0x2000000` for bold. The file name of the style (group 3) is then often empty, and the import ignored the extended data, so every text of such a style was shown in Arial, upright and regular. The family and the bold and italic flags are now taken from there; without extended data the previous rules apply. ACadSharp passes the extended data through without reading it.

## Behaviour changes

- Texts of DXF styles with TrueType extended data use that family (and bold or italic) instead of Arial or the style name. Where the family is not installed, the font provider's fallback applies as for any unknown font.

## Package

`CADability.1.9.2.nupkg` contains `CADability.dll` and `CADability.xml` for netstandard2.0, with `ACadSharp.dll` and `ACadSharp.xml` 3.8.49 (FriendsOfCADability fork) embedded, as in 1.9.1. Dependencies are unchanged from 1.9.1. Symbols are on the nuget.org symbol server (`CADability.1.9.2.snupkg`, Source Link).
