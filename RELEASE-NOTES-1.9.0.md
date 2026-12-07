# CADability 1.9.0

CADability 1.9.0 is on [nuget.org](https://www.nuget.org/packages/CADability/1.9.0). This release updates the embedded ACadSharp from 3.8.49 to 3.8.70. Among other things, DWG files of AutoCAD 2004 and later that CADability writes can be opened in AutoCAD and DWG TrueView again. The release also ports STEP import and export fixes from the ShapeIt fork and places SolidWorks assemblies correctly.

> **Recompile if you use ACadSharp types directly.** CADability's own API is source and binary compatible with 1.8.6; it only gains members (see *New API*). The embedded ACadSharp is not: `TableEntity.Cell.MergedValue` is now a `bool` instead of an `int`, `CadDocument.DataStorage` and the namespace `ACadSharp.Prototype1b` are gone, and `ProxyPlotStyleType` is replaced by `PlotStyleType`. Code that only calls CADability is not affected.

> **STEP files may import differently.** Assembly placements no longer depend on the setting `StepImport.Transformation`, which no longer exists. Read the behaviour changes below before you update an application that compensated for the old results.

## Fixes

### DXF/DWG (ACadSharp)

- **DWG files of AutoCAD 2004 and later were rejected by AutoCAD and DWG TrueView.** ACadSharp wrote 0 as the id of every section of AC1018 and later files. This affects the DWG export with a version of 2004 or later in the setting "DxfDwg.Version"; the default 2000 (AC1015) was not affected. ACadSharp 3.8.61 assigns the ids.
- **A single angular dimension could stop the DWG export.** `Measurement` of an angular or arc dimension threw an exception when two of its definition points coincide. The DWG writer reads `Measurement` for every dimension, so the whole file was not written. ACadSharp 3.8.70 returns 0 for such dimensions.
- **3DSOLID and REGION entities of DWG files** now get their point instead of (0,0,0).
- Further upstream fixes that can reach the import and export:
  - DWG: R2007 and later date values and pre-R2007 string values of fields are read correctly; ACIDBLOCKREFERENCE entities are read as inserts.
  - DXF: the type of R12 dimensions is read correctly when group 70 carries bit flags; a table entry without a name no longer stops the reading; table entry names longer than 31 characters are kept from AC1015 on.
  - The DXF writer no longer writes group 7 of a TABLESTYLE twice.

### STEP

- **SolidWorks assemblies had their parts at the wrong places** (#583, #584). SolidWorks writes the relation between a part and the assembly the other way round than most exporters. The parts were turned correctly but moved to the wrong place. The import now decides per occurrence which side is the part.
- **Exporting a helical solid threw a NullReferenceException** (#587), for example a thread made with `Constr3DScrewPath`. Curves and surfaces without their own STEP entity are now written as approximating B-splines and NURBS surfaces.
- **An item that cannot be created no longer aborts the STEP import** (#587). It is listed in `Problems`, and the rest of the file is imported.
- **`CARTESIAN_TRANSFORMATION_OPERATOR_3D` is supported** in STEP assemblies (#587).
- **Faces from STEP** (#587): the seam of a sphere is moved away from the vertices, a rotated sphere keeps its orientation, the pole of a single open loop is chosen correctly, a NURBS surface is no longer replaced by a canonical form when an edge is far off the surface, and the 2d curves of reversed periodic loops are reconnected.
- **B-splines kept cached data of their old shape** after `Trim`, `Modify` or `Reverse` (#587).

## Behaviour changes

- The setting `StepImport.Transformation` no longer exists. Assembly placements are decided per occurrence.
- Names in exported STEP files are escaped as STEP strings. String values read from STEP files are decoded (`\X2\` and similar sequences).
- Helical and swept solids can be exported to STEP. They are approximated by NURBS surfaces.
- Some faces imported from STEP get a different seam position or parameterization.
- DXF and DWG files are read by ACadSharp 3.8.70 (see *ACadSharp*).

## New API

- `GeneralCurve.ToBSpline(double precision)` (virtual); `HelicalCurve` and `InterpolatedDualSurfaceCurve` override it.
- `GeneralCurve` and `ISurfaceImpl` implement `IExportStep`.
- `ExportStep.StepString(string)` and `ImportStep.DecodeString(string)`.

## ACadSharp

The embedded ACadSharp moves from 3.8.49 to **3.8.70**, built from the FriendsOfCADability fork. The fork keeps the R10–R12 DWG reader and the TEXT group 11 fix on top.

- **Why now**: 1.8.0 stayed on 3.8.49 because the DXF reader rework of 3.8.50 lost the centres of ARC entities and the definition points of linear DIMENSION entities in R12 DXF files. This is fixed in 3.8.69 (upstream #1447, #1448), together with DXF files without `$ACADVER`, which took the same code path.
- **What it means for the import**: all 27 R10–R12 sample DWG drawings, the other sample DWG files of ACadSharp and the DWG files of CADability's tests give the same entities as with 3.8.49, except for the 3DSOLID/REGION point above. The R12 DXF samples of ACadSharp and a production R12 drawing read the same as with 3.8.49. The DXF/DWG versions CADability accepts are unchanged.
- **API changes for code that uses ACadSharp directly**: `TableEntity.Cell.MergedValue` is a `bool`; `CadDocument.DataStorage` and the namespace `ACadSharp.Prototype1b` are removed; `ProxyPlotStyleType` is replaced by `PlotStyleType`, which is also the type of the new property `Entity.PlotStyle`.

ACadSharp stays embedded in the package and is not a package dependency.

## Package

`CADability.1.9.0.nupkg` contains `CADability.dll` and `CADability.xml` for netstandard2.0, with `ACadSharp.dll` and `ACadSharp.xml` 3.8.70 (FriendsOfCADability fork) embedded. Dependencies are unchanged from 1.8.6. Symbols are on the nuget.org symbol server (`CADability.1.9.0.snupkg`, Source Link).
