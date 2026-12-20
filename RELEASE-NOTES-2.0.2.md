# CADability 2.0.2

*Not released yet: these notes grow with the fixes on master until 2.0.2 is released.*

> **No recompilation needed.** 2.0.2 is source and binary compatible with 2.0.1: no public API of CADability, CADability.LegacyBinary or CADability.Printing.Gdi is added, removed or changed.

## Fixes

- **A curve without line width or line pattern is painted without them** (`Line`, `Polyline`, `Ellipse`, `BSpline` and `GeneralCurve.PaintTo3D`). These curves set the line width and the pattern of the `IPaintTo3D` only when they had one, so a curve without them was painted with the width and pattern of whatever was painted before it: on the screen, in display lists and when printing. They now always pass their own, `null` included, which every `IPaintTo3D` paints as the thinnest line, without a pattern. Drawings in which objects without line width happened to look wide because of a neighbour now show them thin. The bug dates back to 1.x.
- **Boolean operations of solids in near-coincident positions.** Five wrong results found with new cases of the boolean sweep (`tests/CADability.BooleanSweep`, now 2332 cases instead of 792) are fixed:
  - Two spheres with the same centre and the same radius, or radii closer than the precision of the operation (1e-6 of the size of the solids), threw a `NullReferenceException` in `Solid.Unite`, `Intersect` and `Subtract`. They are taken as the same sphere now.
  - A cylinder standing in a cube and reaching through its sides by very little (1e-5 to 1e-4 for a radius of 5) had no intersection and no union with the cube, and cylinder − cube returned the whole cylinder.
  - A torus around a cylinder which it does not touch: torus − cylinder was empty, and the union returned the cylinder alone instead of `null`. The same could happen to any solid whose face normals happen to pass through edges of the other solid.
  - A cylinder standing on a cube with its bottom circle touching the edges of the top face, 1e-5 or less inside the cube, had no union with it.
  - Two cylinders side by side, one reaching 1e-5 into the other: a narrow face of the difference was triangulated as a band around the whole cylinder, so the result was drawn wrongly and `Solid.Volume` was off. The same could happen on any cylindrical face bounded by an arc of another cylinder that touches it from outside.

  Results that were already right do not change.
- **Twisted ruled faces are triangulated in strips** (`Face.GetTriangulation` and what uses it: the display, the export of triangles, `ShellMetrics`). A face between two curves whose normal turns along the rulings, made by `Make3D.MakeRuledShell` or `MakeRuledSolid` or imported from STEP as a B-spline surface of degree (n, 1), got triangles that spanned it from curve to curve. Their edges were on the surface, the triangles were not: they overlapped, and the triangulated area of the face was too large, by 5 to 10 % at a precision of a thousandth of its size and by 46 % for a strongly twisted band at a hundredth, however fine the precision was chosen. Such a face is now cut across the rulings into strips in which the normal turns only a little; the area is within 0.5 % at a thousandth and within 3 % at a hundredth of the size. These faces get more triangles than before, 5 to 30 times as many when the twist is strong. Faces without twist, among them all developable ruled faces, and all other surfaces triangulate exactly as before. `Face.GetSimpleTriangulation` is unchanged.
