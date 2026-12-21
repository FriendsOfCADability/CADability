# Boolean sweep

A console tool that runs the boolean operations of pairs of solids in near-coincident positions and compares the volumes of
the results with the exact ones (issue #400). It rebuilds the sweep made for #168, which was not part of the repository.

It is not a test project: `dotnet test` does not run it, and it is not part of `CADability.sln`. A full run takes about four
minutes on four cores for the first 792 cases and about three times as long for all 2332.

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
`seams <id>` does the same and lists the edges of the result which are more than 1e-8 off one of their faces.

## The cases

53 variants of a pair of solids A and B, each at 11 offsets d and with 4 operations (A − B, B − A, A ∩ B, A ∪ B): 2332 cases.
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

Added in December 2026 (`Cases.MoreVariants`), to find what the first 18 variants did not show:

- cones: standing on the box, with the apex on it, and two cones on the same axis whose radii differ by d
- tori: lying on the box, two tori with the same centre line and the radii 1 and 1 + d, and a torus around a cylinder of the
  radius 2 + d, which touches it from inside at d = 0
- spheres: the same centre with the radii 5 and 5 + d, touching each other from outside and from inside, in a cylinder of the
  same radius, and in a corner of the box
- box/box: in a corner, a window through the cube, a pocket down to the bottom, the same box of the size 10 + d, crossing with
  a flush top, an edge on the face, and inside the face tilted by 1e-6
- cylinder/box: tangent to the four sides with the radius 5 + d (also with the seam turned away from the points of contact),
  a hole tangent to a side, the axis in the top face, standing flush with the edges of the top face, lying on the box with the
  seam turned
- cylinder/cylinder: end to end with the same and with a smaller radius, side by side, inside and touching in a line, and a
  pin flush in a hole of the radius 2 + d
- the first box/box and cylinder/box variants turned in space, so that no face is parallel to a coordinate plane

Added for surfaces of revolution which coincide within the precision (`Cases.CoincidentRevolvedVariants`, 22 variants, 968
cases), each with the seam of B turned by 17° about the axis and again with B upside down as well:

- the same orientation: cylinders on the same axis with the radii 5 and 5 + d, two frustums on the same cone (of the same
  height and B longer at both ends), tori with the same centre line, and spheres with the same centre whose seams meet only
  in the poles
- opposite normals: a pin of the radius 2 + d in a hole of the radius 2, shorter and longer than the hole; a conical plug in a
  conical hole with the radii bigger by d, shorter than the hole, flush with the plate and longer; a ring in a groove (half
  of a torus) whose tube is thicker by d

A variant says where its solids are apart (`Variant.Disjoint`, by default d > 0; some overlap at every d, the cylinder in the
torus is apart for d < 0). Where faces of the size F lie within 1e-5 of each other, the result may take them as the same
face, and the tolerance grows by F · |d| (`Variant.NearCoincidentArea`).

`Cases.cs` gives the exact volumes of A, B and A ∩ B as functions of d, partly by numeric integration.

## Statuses

| status | meaning |
|---|---|
| `OK` | the volume of the result is the exact one within the tolerance, the result has no open edges, and no edge is more than 1e-8 off one of its faces (column `seam`) |
| `SEAM` | an edge of the result is more than 1e-8 off one of its faces, more than the variant tolerates (`Variant.ToleratedSeam`) |
| `VOLUME` | the volume is wrong |
| `EMPTY` | no result, although the exact one is not empty |
| `OPEN` | the result has open edges |
| `EXCEPTION`, `TIMEOUT`, `CRASH` | the operation threw, did not finish, or ended the process |
| `LIMITATION` | a documented limitation, not a failure: `Solid.Unite` returns one solid, so it returns null for disjoint solids and for solids touching only in a line or a point, whose union is no manifold. Offsets up to 1e-5 count as touching here too. Also a result with the right volume and an edge more than 1e-8 off one of its faces, where the variant tolerates it (`Variant.ToleratedSeam`): a cylinder taken as tangent to a plane within the precision, and a face narrower than the precision collapsed into an edge, both up to \|d\|. No point lies on all surfaces of such a vertex; only vertices and edges with a tolerance of their own could describe it (decided 2026-12-20, see `TODO.md`). |

The tolerance is 1e-7 of the larger operand plus 1e-6 of the result. For offsets up to 1e-5 the result at d = 0 is accepted as
well, i.e. solids that are that close may be taken as touching.

The column `seam` of the CSV is the greatest distance of a vertex or of a point of the 3d curve of an edge of the result from
the surfaces of the faces of the edge. Above 1e-8 it makes the status `SEAM`, or `LIMITATION` where the variant tolerates it.

The volume is that of a fine triangulation, `Solid.Volume(1e-4)`. `ShellMetrics.IntegratedVolume` is written to the CSV too
(column `integrated`) for comparison. On faces bounded by intersection curves it was up to 1e-4 relative off until #459;
on the correct results of the crossing cylinders both now agree to about 1e-9. A large difference between the two columns
shows a broken result, where some faces of it cannot be integrated and fall back to their triangles.

## baseline.csv

The latest result: 3163 OK, 137 LIMITATION, no failures, exceptions, timeouts or crashes. The first 792 cases are 766 OK and
26 LIMITATION, the 968 cases of the coincident surfaces of revolution 956 OK and 12 LIMITATION (the unions at d = -2.5e-3,
where the plug, the pin or the ring is thinner than its hole and does not touch it); the paragraph below is about the 2332 cases before them. 28 of the limitations are results with an edge off one of its faces (see the table of the statuses): the
cylinder tangent to the four sides of the box and the hole tangent to a side within the precision, and the cylinder lying
on the box, lying inside it on its bottom and the two cylinders side by side at d = -1e-5. The other 97 are unions which
are not one solid: the unions of solids which are apart (2.5e-3, and the cylinder
inside the torus without touching it), and the unions of solids which touch in a line or a point within the precision (a
cylinder, a torus or a box with an edge lying on the box, a sphere or the apex of a cone standing on it, two spheres, two
cylinders side by side, the torus around the cylinder), at the offsets from -1e-6 to 1e-5.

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
- Version 2.0 removed `BRepOperation` and with it the `LIMITATION` status for a solid touching the inside of another one,
  which only that engine returned unchanged.
- 35 variants added (December 2026), 1540 cases. On the code before, 36 of them threw (the spheres with the same centre) and others
  were wrong or empty (the cylinder tangent to the sides of the cube at 1e-5, the torus around the cylinder for every d
  where they do not touch, the cylinder standing flush with the edges at -1e-5, the cylinders side by side at -1e-5). All
  fixed, none of the 792 cases before changed.
- Edges and vertices moved onto the surfaces of both of their faces after an operation with almost coincident faces
  (`SeamAlignment`), and the bigger face keeping its surface in `Shell.CombineConnectedFaces`: no status changed, but 164
  of the 792 volumes did, within the tolerance (479 of the 2235 OK volumes of all 2332 cases, 267 closer to the expectation
  and 183 further away; mean |volume - expected| / tolerance 0.0394 instead of 0.0448). Solids less than the precision apart come out as touching now, e.g. bar − box at 1e-5 as
  9576000 instead of 9576000.008, and the volume no longer depends on the point the tetrahedra are spanned from. 301 of the 792 results
  had an edge more than 1e-8 off one of its faces, 123 are left, all with almost coincident cylinders or a tilted box.
- Cylinders which are the same within the precision, and crossing cylinders of almost the same radius, made the same cylinder
  or given the same radius in the result (`SeamAlignment.UnifyCylinders`); curves which do not end in their vertices made anew
  also when they are no lines, vertices at poles moved, and the sine curve of an elliptical arc on a cylinder calculated without
  an arc cosine: no status changed. 66 volumes changed within the tolerance: the 32 results of the crossing cylinders are those
  of cylinders of one radius now, up to 0.65 of the tolerance from the exact volume (before 0.08), the cones on the same axis
  are closer to it. The column `seam` was added: 260 of the 2332 results had an edge more than 1e-8 off one of its faces (123
  of the first 792), 176 are left (71). They are listed in `TODO.md`.
- Vertices which the operation made or merged moved onto all of their surfaces also where no faces are coincident (a face
  touching another surface in a line or a point), a planar face taking the plane it was taken as coincident with where that
  plane is gone and a face tangent to it is left (the box on the bar with the rounded edge), shells of a result which
  touch in a point given vertices of their own, and a plane tilted by less than 1e-6 against the perpendicular of a cylinder
  cut in the exact ellipse instead of the circle of the cylinder: no status changed. 148 volumes changed within the tolerance,
  68 closer to the exact volume and 80 further away; the box on the bar with the rounded edge at 1e-5 is 0.55 to 0.7 of the
  tolerance off now (before 0.02 to 0.24), because its bottom lies in the plane of the bottom of the bar. Of the 176 results
  with an edge more than 1e-8 off one of its faces 36 are left (4 of the first 792), see `TODO.md`.

- The column `seam` enters the status (2026-12-20): an edge more than 1e-8 off one of its faces is `SEAM`, unless the variant
  tolerates it. The 28 results left with such an edge (the 8 of the spheres of the same centre were fixed in the meantime)
  are `LIMITATION` now: 2207 OK, 125 LIMITATION. The baseline was renewed with it, so it has the volumes of the current
  `master` as well.

- 22 variants of coincident surfaces of revolution added (`Cases.CoincidentRevolvedVariants`, 968 cases, 2026-12-20).
  Before the fix 56 of them had an edge more than 1e-8 off one of its faces (the cones and frustums on the same cone, the
  conical plug, the ring in the groove), and booleans of reversed cones and tori lost or duplicated faces. Cones and tori
  which are the same within the precision are now made the same surface in the result (`SeamAlignment`), as cylinders
  were before, and the vertices of a circle between two faces of one cone are moved to one height: 956 OK, 12 LIMITATION,
  no SEAM. None of the 2332 cases before changed its status; 27 volumes changed in the last digits, and
  `cylinder-box/standing-flush-with-the-edges/-1E-05/BMinusA` is exact now (7.85e-4 off before, within the tolerance). This
  baseline was made on Linux; a run on Windows differs from it in the last digits of about 800 volumes, without any
  status changing.

Replace it with the `sweep.csv` of a newer run when a change fixes cases, so the next comparison starts from there.

## Crossing cylinders of almost equal radius (#458)

Two cylinders whose axes meet and whose radii differ by less than the precision of the operation intersect in four half
ellipses (`CylindricalSurface.CrossingWithSameRadius`, called by `Surfaces.Intersect` with that precision), which meet in the
two points where the cylinders touch. The edges of the wider cylinder at these points only touch the narrower one, so the
edge/face intersection finds no vertex there, and the boolean operation has to split them where the ellipses end.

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

