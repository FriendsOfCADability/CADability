# CADability 1.9.3

CADability 1.9.3 is on [nuget.org](https://www.nuget.org/packages/CADability/1.9.3). Patch release: surfaces of revolution (`SurfaceOfRevolution`) are read correctly again from files. Versions 1.8.4 to 1.9.2 read them wrongly, from their own files and from older ones. A solid made by `Make3D.Rotate` from a face with a BSpline in its outline came back with the wrong volume, 942.35 instead of 3529.23, and computing with it, such as a boolean operation, took minutes.

> **No recompilation needed.** 1.9.3 is source and binary compatible with 1.9.2: no public API is added, removed or changed.

## Fixes

- **Reading surfaces of revolution**: the v parameter of a `SurfaceOfRevolution` runs over a range that the 2d curves of its faces refer to. Since 1.8.4 the surface maps v to the rotated curve through that range, but the range was in neither file format. The JSON format (`.cdb.json`) and the binary format (`.cdb`) contained only the rotated curve and the axis, and reading left the range empty (0 to 0). Every v was then mapped to an infinite position on the curve. The 2d curves of the faces no longer matched the surface (they were about 10 off in the reported case), the volume was wrong, and boolean operations with the solid did not finish in reasonable time. Now the reader takes the range from the curve when the file has none, which is the range the surface was made with. Files written by 1.9.2 and earlier, in either format, now read correctly.

## Behaviour changes

- The JSON and the binary format write the range of a `SurfaceOfRevolution` as well, as `CurveStartParameter` and `CurveEndParameter`. The binary format already used these names before the 3d representation. With them, a range that is not the parameter range of the curve also survives saving and reading, for example on a surface converted from the old 2d representation. The format is otherwise unchanged. Older versions can still open files written by 1.9.3: 1.9.2 reads the binary format correctly with these properties, and ignores them in the JSON format, so there it reads the surface as wrongly as it reads its own files.

## Known limitation

- Boolean operations with a solid of `Make3D.Rotate` with a BSpline profile are still wrong when the solid is the first operand, for example when it is cut by a box. This has nothing to do with reading or writing files. It is listed in `TODO.md`.

## Package

`CADability.1.9.3.nupkg` contains `CADability.dll` and `CADability.xml` for netstandard2.0, with `ACadSharp.dll` and `ACadSharp.xml` 3.8.49 (FriendsOfCADability fork) embedded, as in 1.9.2. Dependencies are unchanged from 1.9.2. Symbols are on the nuget.org symbol server (`CADability.1.9.3.snupkg`, Source Link).
