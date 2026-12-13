# Boolean sweep

A console tool that runs the boolean operations of pairs of solids in near-coincident positions and compares the volumes of
the results with the exact ones (issue #400). It rebuilds the sweep made for #168, which was not part of the repository.

It is not a test project: `dotnet test` does not run it, and it is not part of `CADability.sln`. A full run takes about four
minutes on four cores.

## Running it

Build it in **Release**. In a Debug build a failing `Debug.Assert` in CADability ends the process, and the case is reported as
a crash.

```
dotnet build tests/CADability.BooleanSweep -c Release
dotnet tests/CADability.BooleanSweep/bin/Release/net10.0/CADability.BooleanSweep.dll --out sweep-results --baseline tests/CADability.BooleanSweep/baseline.csv
```

Options:

| option | meaning |
|---|---|
| `--out <dir>` | where `sweep.csv` and `summary.md` are written (default `sweep-results`) |
| `--baseline <csv>` | an earlier `sweep.csv`; the summary lists the cases that were fixed or broken since |
| `--filter <text>` | only the cases whose id contains the text, e.g. `fillet-bar-box` or `/Intersect` |
| `--parallel <n>` | number of cases run at the same time (default: number of processors) |
| `--timeout <s>` | seconds after which a case is stopped and reported as `TIMEOUT` (default 120) |

`list` prints the ids of all cases, `run <id>` runs one case in the current process, which is the way to debug it.

## The cases

18 variants of a pair of solids A and B, each at 11 offsets d and with 4 operations (A − B, B − A, A ∩ B, A ∪ B): 792 cases.
d < 0 means that the solids reach into each other by |d|, d > 0 a gap, d = 0 contact. The offsets are ±2.5e-3, ±1e-5,
±1e-6, ±3e-7, ±1e-7 and 0. The precision of an operation is 1e-6 of the size of the smaller solid, about 1e-5 here, so the
small offsets lie at and below it.

- box/box: a box on the top face of a cube, inside the face, over an edge, and with flush sides
- a box near the face of a bar 3000 long (issue #168)
- cylinder/box: lying on the box, standing on it, and inside it on its bottom
- holes: a blind hole whose bottom is near the top face, and a through hole whose ends are near both faces
- cylinder/cylinder: parallel axes d apart, the same axis with the radii 5 and 5 + d, and crossing axes with the radii 5 and
  5 + d
- sphere/box: on the box and inside it on its bottom
- a bar with a rounded edge and a box near the plane the rounding is tangent to (issue #168): covering the rounding,
  starting on it, and tilted by 3e-8
- a solid of `Make3D.Rotate` with a BSpline profile (a `SurfaceOfRevolution`) and a box cutting it at the height 5 + d

`Cases.cs` gives the exact volumes of A, B and A ∩ B as functions of d, partly by numeric integration.

## Statuses

| status | meaning |
|---|---|
| `OK` | the volume of the result is the exact one within the tolerance, and the result has no open edges |
| `VOLUME` | the volume is wrong |
| `EMPTY` | no result, although the exact one is not empty |
| `OPEN` | the result has open edges |
| `EXCEPTION`, `TIMEOUT`, `CRASH` | the operation threw, did not finish, or ended the process |
| `LIMITATION` | a documented limitation, not a failure: `Solid.Unite` returns one solid, so it returns null for disjoint solids and for solids touching only in a line or a point, whose union is no manifold. Offsets up to 1e-5 count as touching here too. With the old engine (`CADABILITY_BOOLEAN_ENGINE=BRepOperation`) also a solid touching the inside of another one, which that engine does not subtract (the first one is returned unchanged). |

The tolerance is 1e-7 of the larger operand plus 1e-6 of the result. For offsets up to 1e-5 the result at d = 0 is accepted as
well, i.e. solids that are that close may be taken as touching.

The volume is that of a fine triangulation, `Solid.Volume(1e-4)`. `ShellMetrics.IntegratedVolume` is written to the CSV too
(column `integrated`) for comparison. On faces bounded by intersection curves it was up to 1e-4 relative off until #459;
on the correct results of the crossing cylinders both now agree to about 1e-9. A large difference between the two columns
shows a broken result, where some faces of it cannot be integrated and fall back to their triangles.

## baseline.csv

The latest result, with `BooleanOperation`, the default engine of the `Solid` booleans: 770 OK, 22 LIMITATION, no failures,
exceptions, timeouts or crashes. The 22 are unions which are not one solid: the six unions of solids 2.5e-3 apart
(`box-box/*`, `cylinder-box/lying-on-the-box`, `cylinder-box/standing-on-the-box` and `sphere-box/on-the-box` at 0.0025), and
the unions of a cylinder lying and of a sphere standing on the box at the offsets from -1e-6 to 1e-5, where they touch in a
line or a point within the precision.

History:
- `master` at a96f42bd (14 October 2026): 594 OK, 58 VOLUME, 63 EMPTY, 33 LIMITATION.
- Touching solids taken for nested ones, and edges ending within the precision of a face that did not intersect it: 45
  cases fixed, none broken.
- A box within the precision of the plane a rounded edge is tangent to, not split along the tangent edge: 14 cases fixed,
  none broken.
- Cylinders whose radii or axes differ by less than the precision not taken as the same surface: 18 cases fixed, none
  broken.
- Grazing contacts below the precision (#457): grazing intersection points of an edge dropped where the edge stays within
  the precision of the other shell, tangential contacts at edge ends and at borders of overlapping faces added, open edges
  connected within the precision of the operation: 20 cases fixed, none broken.
- ProjectedCurves of a reversed face approximated finely instead of coarsely (#458, #459): the union of the crossing
  cylinders of equal radius fixed, none broken.
- Crossing cylinders whose radii differ by less than the precision taken as cylinders of the same radius, and the points where
  their intersection curves meet made vertices on the edges they lie on (#458): 21 cases fixed, none broken.
- The revolved BSpline solid added (1.9.3): before the fix 22 of its 44 cases failed (A − B empty, A ∩ B the whole solid),
  because a `SurfaceOfRevolution` lost its used area when cloned and did not move it when reversed. With the fix all 44 are OK,
  and the other 748 cases are unchanged.
- `BooleanOperation` instead of `BRepOperation` as the engine of `Solid.Unite`, `Intersect` and `Subtract`: 9 cases
  fixed (a cylinder or a sphere within the precision of the bottom of the box it is subtracted from becomes a cavity), none
  broken, 722 OK and 26 LIMITATION.
- A solid touching the hull of another one from inside in a line or a point is a cavity of the difference as well, instead
  of the first solid being returned unchanged: the last 4 cases of `*/inside-on-the-bottom/*/AMinusB` fixed, none broken.

Replace it with the `sweep.csv` of a newer run when a change fixes cases, so the next comparison starts from there.

## Crossing cylinders of almost equal radius (#458)

Two cylinders whose axes meet and whose radii differ by less than the precision of the operation intersect in four half
ellipses (`CylindricalSurface.CrossingWithSameRadius`, called by `Surfaces.Intersect` with that precision), which meet in the
two points where the cylinders touch. The edges of the wider cylinder at these points only touch the narrower one, so the
edge/face intersection finds no vertex there; `BRepOperation.VertexOnBorder` splits them where the ellipses end.

The exact intersection curves of cylinders whose radii differ by more than the precision are still made of
`InterpolatedDualSurfaceCurve`s, and they turn sharply close to the points where the cylinders touch, within
sqrt(r2² - r1²) / r1 in the angle of the smaller cylinder. What is known about them:

- `CylindricalSurface.GetDualSurfaceCurves` makes base points only every 45°, so between two base points a plane
  perpendicular to the approximating polynom cuts the curve twice, and `InterpolatedDualSurfaceCurve.ApproximatePosition`
  jumps between both cuts.
- `ApproximatePosition` finds the point on the plane through the point of the polynom, but where intersecting the curves
  on that plane fails, Newton's method finds it on a parallel plane through the chord of the base points. Using the same
  plane in both made other cases break later (a face with an outline whose seam edges carried each other's 2d curves;
  `Face.RepairConnected` then merges vertices 10 apart, without a distance check, and the next `TetraederHull` does not
  finish). Inserting base points where the curve turns by more than 15° helped some cases, but the constructor of
  `InterpolatedDualSurfaceCurve` removes base points closer than a tenth of the mean distance, and keeping them broke
  others. `ShellMetrics.IntegratedVolume` evaluates the curve consistently on its own
  (`InterpolatedDualSurfaceCurve.SmoothPosition`), without changing `ApproximatePosition`.

