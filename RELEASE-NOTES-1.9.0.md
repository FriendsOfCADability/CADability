# CADability 1.9.0

CADability 1.9.0 is on [nuget.org](https://www.nuget.org/packages/CADability/1.9.0). Minor release: an application that sets the language of the user interface itself can keep CADability from taking it from the global settings, and the STEP import and export get the fixes ported from the ShapeIt fork.

> **No recompilation needed.** 1.9.0 is source and binary compatible with 1.8.6: public API is only added (see *New API*), nothing is removed and no signature is changed. `HelicalCurve.ToBSpline` and `InterpolatedDualSurfaceCurve.ToBSpline` now override the new virtual `GeneralCurve.ToBSpline`; callers are not affected.
>
> **Applications that set `StepImport.Transformation`** lose the effect of that setting: the placement of assembly components is now decided for each occurrence (see *Behaviour changes*).

## New API

- `StringTable.LanguageFromGlobalSettings` (default `true`). An application that determines the language of the user interface itself, by setting `StringTable.ActiveLanguage`, sets it to `false` before it first uses `Settings`. Then loading the global settings leaves the active language as it is, the "Language" setting is neither added to the global settings nor shown in the control center, and changing it does not change the active language. Before, closing a frame released the global settings, the next access read the settings file again and switched back to the language stored there, so from the second frame on the properties appeared in that language. A "Language" setting already in the file is kept and saved unchanged, because several CADability programs of a Windows account may share the file in the local application data folder. Without the switch nothing changes.
- `GeneralCurve.ToBSpline(double precision)`, virtual: approximates the curve by a `BSpline`. `GeneralCurve` and `ISurfaceImpl` implement `IExportStep`, so curves and surfaces without their own STEP entity are exported as approximating B-splines and NURBS surfaces.
- `ExportStep.StepString(string)` escapes a text as a STEP string literal, `ImportStep.DecodeString(string)` decodes one (ISO 10303-21, `''`, `\X2\…\X0\` and similar sequences).

## Fixes

- **Language of the user interface**:
  - `StringTable.SetActiveLanguage(int)` set the first language of the table, German, for any index outside the table. A global settings file without a "Language" setting therefore switched the language to German. An index outside the table now leaves the active language unchanged; the same applies to a change of the "Language" setting to an invalid index.
  - `Settings.GlobalSettings.RemoveSetting("Language")` threw a `NullReferenceException`, because the change is reported with the value null.
- **STEP import of assemblies** (#583, #584): a component placed by a `REPRESENTATION_RELATIONSHIP_WITH_TRANSFORMATION` whose `rep_1` is the assembly, as SolidWorks writes it, was turned correctly but moved to the wrong place; in the usual order the same happened when the placement inside the component is not the identity. The import now decides from the products of the `NEXT_ASSEMBLY_USAGE_OCCURRENCE` which side is the component, as Open CASCADE does, and places the component's placement onto the assembly's placement.
- **STEP assembly placement from the ShapeIt fork** (#587): the placement is decided per occurrence instead of by the global setting `StepImport.Transformation`, which was right only for one group of exporters. `CARTESIAN_TRANSFORMATION_OPERATOR_3D` is supported. An item that cannot be created is reported in `Problems` instead of aborting the import. The unit handling of 1.8.6 is kept.
- **STEP export** (#587): exporting a helical solid (a thread from `Constr3DScrewPath`) threw a `NullReferenceException`. Curves and surfaces without their own STEP entity are now written as approximating B-splines and NURBS surfaces. Names are escaped as STEP strings, and the import decodes them.
- **Faces from STEP** (#587): the seam of a sphere is rotated away from the vertices and a rotated sphere keeps its orientation; the pole of a single open loop is chosen by the area relative to the pole line; a NURBS surface is not replaced by a canonical form when an edge curve is far off the surface; the 2d curves of reversed periodic loops are reconnected; the canonical form moves the seam away from the face.
- **BSpline caches** (#587): `Trim` kept the old extent, hull, approximation and extrema, `Modify` and `Reverse` kept the old explicit polynomial form, `GetExplicitPCurve3D` returned null for a fresh spline, and `MakeNurbsHelper` could evaluate a stale 2d curve of the old plane.

## Behaviour changes

- With `StringTable.LanguageFromGlobalSettings` left at `true`, a global settings file without a "Language" setting no longer switches the language to German; the setting is then added with the active language.
- The setting `StepImport.Transformation` no longer exists. Assembly placements no longer depend on it.
- Names in exported STEP files are escaped. String values read from STEP files are decoded.
- Helical and swept solids can be exported to STEP. They are approximated by NURBS surfaces.
- An item that cannot be created during STEP import is reported in `Problems` instead of aborting the whole import.
- Some faces imported from STEP get a different seam position or a different parameterization.

## Package

`CADability.1.9.0.nupkg` contains `CADability.dll` and `CADability.xml` for netstandard2.0, with `ACadSharp.dll` and `ACadSharp.xml` 3.8.49 (FriendsOfCADability fork) embedded, as in 1.8.6. Dependencies are unchanged from 1.8.6. Symbols are on the nuget.org symbol server (`CADability.1.9.0.snupkg`, Source Link).
