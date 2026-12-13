# CADability 1.11.0

CADability 1.11.0 is on [nuget.org](https://www.nuget.org/packages/CADability/1.11.0). Minor release: the 2d chamfer gets back what it lost in 1.10.0. *Construct → Tools → Chamfer* and *Chamfer multiple* have the angle and the method again (the length on the first object, the length of the chamfer, or the distance along the bisector), and chamfer and fillet work again on two curves that cross or that would meet when extended. Behaviour stays as in 1.10.0 otherwise.

> **No recompilation needed.** 1.11.0 is source and binary compatible with 1.10.0: nothing public is removed or changed. It is a minor release because it adds public API (`CornerGeometry.ChamferMethod` and two overloads).

## What's new

- `CornerGeometry.ChamferMethod` with the values `OnFirstCurve`, `ChamferLength` and `Bisector`, in the order of the choices of the chamfer tool and of `ConstrDefaults.DefaultCutOffMethod`.
- `CornerGeometry.TryComputeChamfer(ICurve, ICurve, GeoPoint pick, double size, ChamferMethod, Angle, Plane, out Line, out GeoPoint)` computes a chamfer whose size and angle refer to the first curve:
  - `OnFirstCurve`: the chamfer starts at the given distance from the corner on the first curve and leaves it at the given angle.
  - `ChamferLength`: the chamfer has the given length and leaves the first curve at the given angle (closed form for two lines, by bisection when a curved side is involved).
  - `Bisector`: the chamfer crosses the bisector at the given distance from the corner; the angle tilts it against the symmetric chamfer (0°, which only this method allows; an angle above 180° counts as negative).
- `CornerGeometry.AllCorners(IReadOnlyList<ICurve>, bool closed, double size, ChamferMethod, Angle, Plane)` does this at every corner of a chain of segments; at each corner the segment before it is the first curve.
- The existing `TryComputeChamfer` and `AllCorners` without a method keep the symmetric chamfer with the given edge length of 1.10.0.

## Fixes

- **Chamfer angle and method** (regression of 1.10.0): 1.10.0 replaced the chamfer tools (`ToolsCutOff`, `ToolsCutOffMultiple`) by ShapeIt's corner tool (`CornerCurvesAction`), which only made a symmetric chamfer with the length of the chamfer edge. The inputs *Angle* (`ToolsCutOff.Angle`) and *Method* (`ToolsCutOff.Method`) are back, preset with the values of the last use (`ConstrDefaults.DefaultCutOffAngle`, `DefaultCutOffMethod`) as before, and optional, so that pointing at the corner and entering the length are still enough. The first object, which the length and the angle refer to, is the one of the two curves the cursor is closer to; in *Chamfer multiple* it is the segment before each corner. The single-corner and all-corners modes and the preview of 1.10.0 stay.
- **Crossing curves and curves that do not meet** (regression of 1.10.0, chamfer and fillet): the corner tool found corners only where two curves share an endpoint. It now also finds the corner of two curves that cross, of a curve ending on another one, and of two lines that would meet when extended, as the tools before 1.10 did. Each curve keeps the part on the side of the cursor; the parts beyond the crossing are removed, and lines are extended up to the chamfer or fillet. Curves other than lines are not extended.

## Behaviour changes

- The chamfer tool starts with the method and the angle of its last use, by default *On object* with 45°. In 1.10.0 it always made a symmetric chamfer with the entered length as the length of the chamfer edge. For a right-angled corner, 45° with *Chamfer length* gives the same chamfer as 1.10.0; for any corner, *Center line* with 0° gives a symmetric chamfer at the entered distance from the corner.
- The help texts of *Angle* and *Method* (`ToolsCutOff.Angle`, `ToolsCutOff.Method`, German and English) say which object is the first one and what the angle means for *Center line*.

## Known limitations

- Unlike the tools before 1.10, the second curve of a corner cannot be picked in a second step; the corner is found from the curves near the cursor. A corner between a segment in the middle of a path and another curve is not found.

## Package

`CADability.1.11.0.nupkg` contains `CADability.dll` and `CADability.xml` for netstandard2.0, with `ACadSharp.dll` and `ACadSharp.xml` 3.8.49 (FriendsOfCADability fork) embedded, as in 1.10.0. Dependencies are unchanged from 1.10.0. Symbols are on the nuget.org symbol server (`CADability.1.11.0.snupkg`, Source Link).
