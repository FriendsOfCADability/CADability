# Issue triage — open items

Result of going through all open issues on 2026-10-09 against master
`17f949e`. Issue #173 was skipped because it was already being worked on; it
is fixed in #374, see below.

Closed during this triage, because they were already solved on master:

- #63 Parallel STEP import: merged in 64b5e4eb and enabled by default through
  `StepImport.Parallel`.
- #238 MText support: fixed by the ACadSharp migration (#315) and by b7bb425d
  and 9573342d.
- #295 Make3D.MakePipe with a straight path: fixed in #307 (a75ce094).

Closed as answered: #297 (WPF hosting of `CadControl`) and #165 (OctTree
`GetObjectsCloseTo` is not a distance query).

Fixed by porting branch `claude/ecstatic-fermat-uml5l3`: #167 (a DXF
DIMENSION without its block is drawn instead of dropped; CADability
dimensions are exported, as a block by default or as DIMENSION entities;
optional import as CADability `Dimension` objects; both chosen by the
existing settings `DxfDwg.ExportDimension` and `DxfDwg.ImportDimension`, and
the DXF version by `DxfDwg.Version`).

Fixed during this triage (#369): #251 (dead `objectPointSav` code removed
from ToolsRoundIn) and #294 (README links and the repository website now
point to friendsofcadability.github.io).

Fixed in the follow-up pull request: #347 (`NurbsSurface.GetPars` no longer
loops forever on tiny domains), #287 (hatch polyline boundaries are always
closed on DXF import), #204 and #147 (`Plane.FromPoints` fits relative to the
centroid and orients the normal by a fixed rule).

Fixed later: #308 (`ActionFeedBack.Repaint` paints the feedback once per view
call into one display list), #253 (opt-in `CapturesMouse` on
`BooleanInput` and `MultipleChoiceInput`; new public API, so the next release
is a minor one), #254 (`MultipleChoiceInput.SetChoices`, also new public API),
#249 (an approximated curve keeps its colour), #65 (changing the colour or
another attribute of an edge is reported by its solid, shell or face, so the
view is repainted and the change can be undone), #303 (every `Model.Add`
overload adds invalid objects; construct actions and the DXF import check
`HasValidData` themselves, and the DXF and STEP exports skip invalid
objects).

Fixed from the list below: `ImportSTL.Read` closes the file,
`Border.UnsplittedOutline` is saved, an empty `Polyline` can be cloned, moved,
reversed and saved (the JSON reader accepts a property written as null), an
arc without sweep can be approximated, `Project.Export` returns whether it
wrote the file, and `Shell.OpenEdgesExceptPoles` no longer takes a closed
curve for a pole (a STEP `CLOSED_SHELL` with a single disc became a solid).
A sphere and a plane intersect in the parts of a circle that lie on each
face of the sphere: the whole circle was returned for every face, so a box
minus a sphere returned the box unchanged. The same holds for a sphere and a
cone, cylinder or torus on an axis through its centre (a cylinder first
returned every circle on every face of the sphere, a cone divided by a null
vector). Two spheres intersect in an exact circle: the general intersection
approximated it, and the union of two spheres of radius 5 whose centres are
6 apart did not return. Spheres side by side work as well: where the seams of
both spheres cross on the intersection circle, the parts of the seams between
the crossing points were taken for an edge both faces already have, and a
circle that crosses no edge was dropped, because the exact intersection
returns it in two halves. Solids that touch without a common volume give
correct results: `Solid.Intersect` threw a `NullReferenceException` whenever
they touched in a face, solids touching in an edge or a point had a whole box
as intersection, and two boxes touching in a whole face had empty
differences. DXF pattern hatches: line hatch styles are told apart by their
dashes, which become positive dash and gap lengths in drawing units (the
negative gaps of DXF were kept, and the patterns were not added to the
project), the lines are as far apart as the perpendicular part of the pattern
offset, and in a block they take the lineweight of the INSERT for ByBlock and
of its layer for ByLayer on layer "0". The linetype ByBlock outside of blocks
is "Continuous", and the project gets no line patterns "ByLayer" and
"ByBlock". A cylinder standing on a box, its bottom circle touching the sides
of the top face, is no longer lost in the union: where an intersection curve
touches the outline of a face, the loop takes the edge that turns most to the
left, and the top face is split into its four corners instead of getting a
hole that touches the outline. A cylinder lying on a box no longer has empty
differences: a tangential intersection curve along which the surfaces only
touch, without crossing, is no intersection edge.

The documentation is generated again: the package contains the XML
documentation (`CADability.xml`), and the Pages workflow builds the libraries
and runs docfx on them, under the old paths `/CADabilityDoc` and
`/CADabilityFormsDoc`. The generated HTML of 2021 is no longer in the
repository, and `docs/index.html` is a start page instead of the Jekyll
template.

A `PrecisionOverride` applies only to the thread that creates it.
`Border.Clip` overrides `Precision.eps` for every call, and every other thread
computed with that precision in the meantime, e.g. in the parallel STEP import
and in parallel tests. `Precision.eps` and `Precision.epsa` are properties now
instead of fields: source code compiles unchanged, but binaries compiled
against 1.5.0 or earlier that read them have to be recompiled (release notes
of 1.6.0).

Fixed in the next pull request: #194 (`Border.UnsplittedOutline` survives
`CompoundShape.CreateFromList`), #293 (DXF block contents on layer 0 or
ByBlock take the layer and colour of the INSERT; `CDfromParent` children keep
the block colour after cloning and loading) and #66 (STEP export writes a
`Path` edge curve, or any curve without its own STEP entity, as a B-spline).
The reporters' files are now regression test data. The same pull request
also fixes the problems found on the way: holes are exported as `FACE_BOUND`,
paths of lines and arcs are exported as exact rational B-splines,
`Shell.CloseEdgeLoop` no longer covers a face by a coincident face, DXF block
contents also take linetype and lineweight of the INSERT, hatches and solids
take the colour of their entity, `CDfromParent` works for objects that are
already in a block, files that are only read are opened with `FileShare.Read`,
a degenerate sphere fit in `NurbsSurface.GetSimpleSurface` is detected, and
`Border.UnsplittedOutline` survives `ChangeCyclicalStart`, `Clone`,
`GetModified` and `Move`.

Fixed in #374: #173 (splines with coinciding poles, the usual way to model a
corner). `BSpline.GetProjectedCurve` returns the exact projection instead of a
spline through some points that rounded the corners, `BSpline2D` handles
points where the derivative vanishes, and the DXF import keeps such a spline
as one `BSpline` instead of a polyline, so the export writes it back with the
same poles and knots. Extrude, Rotate, MakePipe and faces made from curves
split the spline at its corners, and these faces keep splines and ellipses
exact instead of approximating them by thousands of arcs.

Fixed from the list below: the export dialog writes DWG through ACadSharp
and no longer offers HTML, which nothing wrote; the settings `DxfDwg.Format`
and `DxfDwg.Text`, which were read nowhere, are removed.

Fixed in the review before 1.6.0: #373 (XData points are `GeoPoint`s,
displacements and directions `GeoVector`s and layer references the name of
the layer, so no ACadSharp type is in `ExtendedEntityData.Data`; points,
binary data and layer names survive a cdb file; the DXF export writes points
as points, merges the X/Y/Z triples of the netDxf era into one point and
takes a database handle as the `ulong` the import gives). Also: a helix from a
file of 1.5.0 or earlier is read with an empty `UserData` instead of null
(`HelicalCurve` did not write its base attributes before, and
`IGeoObjectImpl.SetObjectData` took the missing entry for null);
`Make3D.Rotate` of a face whose edge is a spline with corners no longer runs
out of the face's edges (`IndexOutOfRangeException`), the path of a face is
not split; a spline in Bézier form (every inner knot with the multiplicity of
the degree) is split only at real corners, where the tangents differ or the
derivative vanishes on one side, so extruding or rotating it or making a face
from it gives one face per smooth piece and not one per segment; the
intersection circle of a sphere is split at the seam wherever the domain of
the face lies (the seam was looked for at the natural bounds, which are the
used area of a face or unbounded, so a face straddling the seam got a part
that jumped by the period); `Shell.CloseOpenEdges` no longer dereferences the
curve of a pole edge; `IGeoObjectImpl.UniqueIdCounter` is incremented with
`Interlocked`, like the hash code counters of #389.

Closed as not reproducible: #265 (the STEP round trip gives an identical solid
on master and on the commit from the time of the report, 0fb61554).

Closed as stale: #185 (designer exception from the net48 era; CADability.Forms
targets net8.0-windows since 517d643f, untested in the designer).

Closed as not planned: #192 (the DebuggerVisualizers project was removed in
d3db7052; a rewrite is not planned, prototype on branch `ShapeItProgress`).

## Confirmed — still present on master

Each of these was reproduced, or confirmed by reading the code, on `17f949e`.
All issues that could not be verified at first have since been checked.

None left: all of them have been fixed.

## Found while fixing (not yet addressed)

- [x] Boolean operations of solids which share faces (found 2026-12-21 with #683, fixed 2026-12-22). Two cases,
  both avoided in `ShellExtensions.ThickenOpenAsUnion` by the order of the operations, which stays as it is:
  - The union of a solid with a part which lies inside it and shares faces with it returned no solid: the wall of the
    pyramid thickened by 2 to the outside (from `ThickenOpen`) with the prism of one face between 0 and 2. The same
    for the wall of an open box with the slab over its bottom, the wall of a cup with half the ring between its
    cylinders, a tube with its half; a cone with its half gave the half as union and an empty intersection. Causes:
    - Two faces on the same surface which only touch along an edge or a seam (the halves of a cylinder, the side of
      the slab and the inner side of the wall next to it) were taken as overlapping. On a periodic surface, faces which
      lie on different sides of each of their common edges are now only overlapping when their areas overlap
      (`BooleanOperation.AreasOverlap`). Without the condition of the common edges, tori and cylinders on the same
      axis with their seams turned or a little apart were no longer taken as overlapping (46 cases of the boolean
      sweep and 13 tests); planes are left out, since neighbours in a plane taken as touching lost the result of
      UniteBug14, and the planar cases are solved by the next point.
    - Where faces of both solids meet along the same edge, the result continued into an arbitrary one of them, or
      into none. Now the face reached first when turning around the edge through the material is taken
      (`InnermostContinuation`), both for an open edge and for an edge that a common face took over.
    - Faces with the same vertices were taken as the same face when one contains an inner point of the other: the two
      halves of a cylinder or a cone (only sphere halves, with two vertices, were checked), and the triangle through
      the axis of a half cone, whose inner point projected onto the cone lies inside the half mantle. The point must
      now lie on the surface too, and `IdenticalFaces` compares the geometry of every edge, not only where several
      edges connect the same vertices.
  - The difference of the wall of the pyramid thickened by 1 to the inside and the wall thickened by 1 to the outside,
    which share the faces of the sheet and overlap in four small pieces near the apex, returned the first wall
    unchanged; the union as well. Simplest case: a cube on a slab with a pin into the cube. Where an edge of the hole
    in the shared face (which removes the covered part) and the intersection edge of the pin lay reverse on each
    other, both were removed and the face looked untouched; it is now discarded, since neither side of the two edges
    belongs to the result. With the pin inside the face nothing is trimmed at all, and the union, made of the faces
    which are left, was dropped because the top of the pin had open edges; the closed parts are taken now, for a
    union only (for a difference they took a cylinder inside another one, touching it in a line, for the result).

  Tests: `BooleanSharedFacesTests`.

- [x] `Make3D.Rotate` by more than half a turn (found 2026-12-21 with #683, fixed the same day). Every rotation by
  more than 180° and less than 360° was broken, for every profile tried: of 5 profiles (rectangle, trapezoid,
  triangle with its apex on the axis, circle, half circle on the axis), 9 angles (45° to 359°, -90°, -270°) and 3
  start angles, 66 of 135 solids had a wrong volume, open edges or faces pointing inward. Three causes:
  - `Face.MakeFace(ISurface, IEnumerable<ICurve>)` took each point of the outline (the start and middle of each
    curve) in the period closest to the middle of the domain found so far. On a cylinder rotated by 330° the
    domain was 0° to 165° after the first arc, and the line at 330° was taken at -30°. It now walks along the
    outline (four points on each curve) and takes each point in the period closest to the point before it
    (`Face.ExtendDomainAlong`).
  - At a pole the parameter around the axis jumps, so the point after a pole must not follow the point before it:
    the walk begins after a pole. A part between two poles (a lune of a sphere, which `Rotate` does not make, as
    it splits an arc from pole to pole) is taken in the period closest to the domain as before.
  - `Shell.AssertOutwardOrientation` inverted the first face when no ray decided the orientation, a guess. A flat
    ring rotated by 359° is such a case: its faces all see another face along their normals, and the rays from the
    corners of its extent pass through the hole. The sign of the volume decides now.

  All 135 solids are right now. Tests: `RotatePartialTests`.

- [x] Port the printing fixes of 2.0.1 to `release/1.x` (wrong results since
  1.x, see *Maintenance of 1.x* in `CLAUDE.md`): the layout moved by the
  hard margins of the printer, and lines without line width printed 1 mm
  thick (`RELEASE-NOTES-2.0.1.md`). In 1.x the code is
  `CADability/PrintToGDI.cs` and the printing of `LayoutView`. Found
  2026-12-19 with a test page on a Canon GX6500 (hard margins 3.3/4.8 mm).
  Port the fix of 2.1.0 as well: a curve without line width or pattern kept
  those of the object painted before (`Line`, `Polyline`, `Ellipse`,
  `BSpline`, `GeneralCurve.PaintTo3D`; the same code in 1.x).
  Ported in #615, together with the precision and resolution of bitmap
  printing; goes out with 1.11.2 (`RELEASE-NOTES-1.11.2.md` on
  `release/1.x`), which collects further 1.x fixes before it is released.

- [x] In the Debug configuration nine tests of `CADability.Tests` failed on a
  `Debug.Assert` or `Debug.Fail` of the kernel, which MSTest turns into a
  failure, while they passed in Release, which the CI runs (found 2026-12-17,
  solved 2026-12-20). One result was really inconsistent, the other
  assertions were wrong:
  - `TinyBoxOnABigBox (10000, 0.0001)`: the pocket and the part on top had a
    single vertex for all their edges. `Shell.RecalcVertices`, called by
    `CombineConnectedFaces` for the result of every boolean operation, merged
    all vertices within 1e-8 of the size of the shell; it now merges only
    vertices closer than half the shortest edge. The case with 100000 and
    1e-5 was wrong as well, below the 1e-4 of the check. The test now checks
    the consistency and the number of vertices in Release.
  - four cases of `a_small_cube_at_an_imprecise_edge_of_an_imported_part`:
    the vertex where a face of the cube crosses an edge which is 7e-3 off
    its surfaces lies on the curve of the edge, the new edges lie on the
    surfaces and end up to 1.3e-2 from it. That is the imprecision of the
    file, not of the operation. The assertion in `BooleanOperation.Result`
    now allows at these vertices (`vertexTolerance`) what the operation
    accepted when it connected the curves, and 1e-4 everywhere else; the
    test limits the gap in Release. `Shell.CheckConsistency` with its fixed
    1e-4 still says no to these results.
  - `make_hollow_with_a_fillet_at_the_open_face` ("loops.Count should never
    be 0"): a face of the raw offset whose outline lost an edge to a reverse
    intersection edge is an open chain of edges and correctly yields no
    part of the result. The assertion now fails only if the edges contain a
    closed path which `FindLoops` did not find.
  - `import_step_issue153_succeeds`: a `Debug.Assert` of the test itself,
    with a tolerance of 1e-6 on a volume of 5.5e5 from a triangulation; now
    an `Assert` of the unit the test is about.
  - `SlowCaseMatchesBaseline` (`DifferenceTest3`, `UniteBug25`): timeouts
    only, a Debug build takes three to four times as long. The timeouts of
    `cases.json` count four times in a Debug build.
  - `MakeHollow` with a wall of exactly half the width of a box threw a
    `NullReferenceException` in the DEBUG check of the faces
    (`Face.Area`): when no face of the offset is left, `Result` went on with
    all faces, also those it had disconnected from their edges. Release
    returned nothing, as it should, by way of open edges.

  `Face.FindInconsistency` and `Shell.FindInconsistency` (internal) say what
  `CheckConsistency` found; the assertion shows it. Not done: a complete
  Debug run of `CADability.Tests` on a free machine to see that nothing else
  is left.
- [x] Vertices merged by a distance which depends only on the size of the
  whole collapse tiny features: after `Shell.RecalcVertices` (entry above)
  the other places which merge vertices by distance were examined with a box
  of 10000 with a pocket of 0.0001 (found and solved 2026-12-20,
  `TinyFeatureVertexTests`). All of them now take
  `Edge.VertexMergeDistance` (internal): the given precision, but less than
  half the distance between the ends of the shortest edge; edges shorter
  than 1e-12 of the size are degenerate and do not count.
  - `Make3D.SewFaces` (1e-6 of the extent of all faces): the sewn pocket
    came back in three shells with one vertex each, a tiny box sewn in one
    call with a big one fell into pieces, and `Make3D.MakeFillet` on a long
    edge of the box returned the pocket with one vertex.
  - `BooleanOperation` (precision 1e-6 of the size of both shells, or of the
    smaller one if they differ by more than a factor of ten): a second
    operation on the box with the pocket merged the vertices of the pocket
    (`combineVertices`, `AddToVertexOctTree`), or lost the pocket where it
    belongs to the result (intersection with a block around it,
    `SplitByPlane`). The precision of the operation as a whole is now
    limited by the shortest edge of the operands (`FeaturePrecision`), not
    only the merging of the vertices: the pocket was also lost without any
    vertex being merged.
  - `Shell.ConnectFaces` merges within the precision of the caller, which is
    1e-5 of the size in `SplitPeriodicFaces`/`ReplaceFace`.
  - `Edge.RecalcVertices` (1e-8 of the extent), used by `Make3D.Rotate`: the
    revolution of a square with a tiny notch returned null (a quarter turn)
    or a solid without the notch vertices (a full turn).
  - Fine as they are: `Face.MakeFacesFromStepAdvancedFace` (already limits
    its tolerance by a tenth of the shortest curve; the STEP round trip of
    the box with the pocket keeps its 16 vertices), the JSON round trip,
    `Shell.Clone`, `Modify`, `Make3D.MakePrism` (uses
    `Shell.RecalcVertices`), `Shell.FromFaces`, and the octrees of
    `MakeHollow`, which only look vertices up.
  - Consequence for ordinary models: none while the shortest edge is longer
    than 2e-6 of the size (boolean sweep and BRep cases unchanged). A solid
    with a shorter edge, e.g. a sliver edge of an imported part, used to get
    the two ends of that edge merged by a boolean operation and now gets a
    smaller precision instead. If such a part turns up which worked before
    and fails now, that is the place to look.
  - Left open, found on the way, none of them a matter of merged vertices:
    `Shell.GetOffset(10)` and `MakeHollow` of the box with the tiny pocket
    throw a `NullReferenceException` (`Face.UseEdge` in `GetOffsetParts`),
    with a pocket of 1000 they work. `Shell.MakeThick(0, 10)` throws a
    `KeyNotFoundException` in `GetRawOffset` also for the pocket of 1000.
    `Make3D.MakeRevolution` of a face with a hole ignores the hole (full
    turn) or returns null (quarter turn), whatever the size of the hole.
    `Make3D.SewFaces` with the faces of a cloned shell, which still share
    their edges, returns an inconsistent shell ("the two faces of an edge
    use it in the same direction"); with independent clones of the faces it
    is right. A box smaller than `Precision.eps` (5e-7) has a single vertex
    from `Make3D.MakeBox` on: below the global precision the kernel does not
    tell points apart, which is by design.
- [ ] Boolean operations in near-coincident configurations. The sweep of 267
  configurations made for #168, with 71 wrong results and 2 crashes, was
  never part of the repository; `tests/CADability.BooleanSweep` (#453)
  replaced it and has had no crash or timeout since. Its 792 cases were
  770 OK and 22 documented limitations (unions of solids which are apart or
  touch only in a line or a point) when 35 more variants were added in
  December 2026 (cones, tori, spheres in spheres, solids turned in space,
  flush and tangent positions, 2332 cases): they showed the five bugs of the
  following entries, now 2235 OK and 97 documented limitations. What the
  sweep does not cover: BSpline and offset surfaces other than the one
  revolved solid, more than two solids, imported solids with imprecise
  edges, and solids with cavities. Tools much smaller than the other solid: a
  box of 10000 or 100000 with a box, cylinder or sphere of 1 down to 1e-5
  on its top face gives the exact result in all four operations, after
  `PlaneSurface.GetPlaneIntersection` no longer inverts a combined ModOp
  (it threw for 10000 against 0.0001) and `Shell.Volume` spans its
  tetrahedra from the middle of a shell far from the origin (why the volume
  of the results still depends slightly on that point, see the entry on the
  meshes of neighbouring faces below). Solids touching only in
  an edge, a line or a point have no union (`Solid.Unite` returns null, the
  result would not be a manifold). A solid inside another one becomes a
  cavity (#416), also where it touches the hull from inside in a line or a
  point (with `BRepOperation` the other solid is returned unchanged then), but
  the boolean operations take only the outer shell of a solid into account.
  The unions of spheres with offset axes, which measured 0.03 to 0.05 % off,
  are exact since the sphere fixes of #525 to #528 (3.7e-6 for the
  triangulation at 1e-4, below 1e-6 integrated); `SphereBooleanTests` checks
  them to 1e-4 (triangulated at 1e-3) and 2e-6 (integrated) now instead of
  2e-3.
- [x] Two spheres with the same centre whose radii differ by less than the
  precision of the operation (0 to 1e-5 for a radius of 5) threw a
  `NullReferenceException` in all four operations. The halves of the spheres
  overlap, and `BooleanOperation.ProcessOverlappingFaces` asked the poles,
  edges without a 3d curve, for their curve. Behind it: the common face of
  two overlapping faces got no poles (`SplitPoleEdges` looked for them in the
  original edges only), an edge along the outline of the other face in the
  opposite direction was taken as a border of the common face
  (`LiesOnOutlineOfNeighbour`), `IdenticalFaces` could not tell two faces
  apart which share two vertices connected by several edges (both halves of
  a sphere), and `Result` compared duplicates with the first face only.
  `BooleanNearlyCoincidentTests.concentric_spheres_whose_radii_differ_by_less_than_the_precision`.
- [x] A cylinder standing in a cube and reaching through its four sides by
  1e-5 to 1e-4 (radius 5 + d in a cube of 10): no intersection, the
  difference cylinder - cube was the whole cylinder, no union. The plane of
  a side cuts the cylinder in two lines 2e-2 apart; `GetOrientation` probed
  1e-1 beside one of them, beyond the other one, found both faces on the
  same side and dropped the lines as a touching contact (it probes closer
  now before it decides so). And the circle of the cylinder in the plane of
  the top face was kept as an edge between two points on the border of that
  face where it is 1e-5 outside of it (`LeavesFaceBetweenBorderPoints`; a
  curve running along the border at the same distance, as beside the seam of
  a cylinder whose axis lies in a face, stays an edge).
  `a_cylinder_reaching_through_the_sides_of_a_cube_by_the_precision`,
  `a_cylinder_whose_axis_lies_in_a_face_of_a_cube_within_the_precision`.
- [x] A torus around a cylinder on its axis, not touching it: torus -
  cylinder was empty and the union was the cylinder alone. Nothing to do
  with near coincidence: `BooleanOperation.IsInsideShell` shoots a ray along
  the normal in the middle of a face, and for both faces of the torus it
  passes through the axis and hits the seam of the cylinder and the edge
  opposite of it. Undecided for all faces meant "not inside". It tries four
  skew directions now before it gives up.
  `a_torus_around_a_cylinder_on_its_axis`.
- [x] A cylinder standing on a cube with its bottom circle touching the four
  top edges from inside, 1e-5 or less into the cube: no union. The vertices
  at the four points are merged with the precision of the operation and
  then lie up to 1e-5 beside the circle, but
  `BooleanOperation.AddFaceFaceIntersection` asked with `Precision.eps`
  whether a vertex splits a known intersection curve, did not split the
  circle and made it a second time from the surfaces.
  `a_cylinder_standing_flush_with_the_edges_of_a_cube_and_reaching_into_it_by_less_than_the_precision`.
- [x] Two cylinders side by side, one reaching 1e-5 into the other and
  beyond its top: the difference had the right faces, but its volume was
  0.2 off (282.54 instead of 282.74) and it was drawn with a band around the
  thicker cylinder. The strip of the thicker cylinder ends at the top in an
  arc of the thinner one (the lens between the circles is 2.5e-6 wide),
  which is curved the other way round, and
  `CylindricalSurface.GetProjectedCurve` took the sense of rotation of any
  arc perpendicular to the axis for its direction around the cylinder: the
  2d curve went the long way round. It asks the middle point of an arc now
  whose centre is not on the axis.
  `the_arc_of_a_cylinder_touching_another_one_from_outside`.
- [x] A cube of 10 and a sphere whose axis lies in a face of the cube had
  neither a union nor a difference: the sphere of radius 3 centred on the
  middle of an edge, (10, 5, 10), and the sphere of radius 4 centred on a
  corner, (10, 10, 10). Fixed by the exact `HitTest(BoundingCube)` of #521:
  the old one of `SphericalSurface` missed slabs through the sphere and lost
  faces in the octtree. With the axis tilted in the face, the sphere on the
  middle of the face still failed (a pole widened the bounds of a half sphere
  in `Surfaces.Intersect`), fixed in `claude/sphere-boolean-axis-in-face`.
- [x] The union of the cube with a sphere centred on a corner, whose axis is
  tilted in the face x = 10, gave only the sphere: the edge of the cube along
  x crosses the seam of the sphere exactly, at (10 - r, 10, 10), and the
  intersection curves on one half sphere form a loop that touches its outline
  there. Fixed in `claude/boolean-edge-crosses-seam` (`MergeTouchingHole`).
- [x] The difference of the cube and a sphere centred on the middle of an
  edge, tilted by 1.2 about x, was 0.08 % too small: `CombineConnectedFaces`
  merged the two parts of the sphere across its seam, and the pole edge of
  one part shrank to a point. Faces with a pole edge are no longer combined.
- [x] The union of the cube with a sphere on a corner, rotated by 0.7 about
  (1, 2, 3), was 1e-4 too large: `Face.ReverseOrientation` kept the arc
  approximation of a 2d curve close to the pole of the sphere, 0.16 off its
  edge, because it compared the exact curve with that approximation.
- [x] `ShellMetrics.IntegratedVolume` was wrong for sphere faces bounded at
  a pole: by 2.8 for the difference of the cube and a sphere of radius 3 on
  an edge, rotated by 1.2 about x. `Face.Area` joined the 2d curves at the
  pole by a line across the face; fixed in #528 (`ConnectAtSingularities`).
- [x] A face triangulation stops refining at 100000 triangles, in the middle
  of a round of edge splits. A precision that needs more (1e-6 on a sphere of
  radius 3) gave a worse mesh than a coarser one, and since a face kept its
  finest triangulation, `Solid.Volume` depended on which precision was asked
  before. Fixed in #527: an incomplete triangulation is no longer reused for a
  coarser precision, and `Shell.Volume` retriangulates coarser while a face is
  incomplete. The cap itself stays.

- [x] `Face.MakeRegularSurface` did not simplify exact rational NURBS
  cylinders, cones, spheres and tori, because it maps the edges with the
  reparametrisation of `NurbsSurface.GetSimpleSurface`, which cannot follow a
  rational parametrisation. It now recomputes the 2d curves from the 3D
  curves of the edges, as `Shell.MakeRegularSurfaces` does, and puts a pole
  edge on the singular line; faces with a seam are still left as they are.
- [x] The meshes of neighbouring faces do not always meet exactly after a
  boolean operation with near-coincident faces, so the volume of the result
  depends slightly on the point the tetrahedra are spanned from (up to 2e-8
  relative in the boolean sweep). The cause is the geometry, not the
  triangulation: when two faces are taken as coincident within the
  precision (a box 1e-5 beside a face of a long bar), the remaining part of
  one face is bounded by edges of the other shell, which keep their vertices
  and 3d curves 1e-5 off its plane, while its own 2d curves are projections.
  Fixed (#620) for planar faces and for curves that
  are lines in the parameter space of one of their surfaces:
  `SeamAlignment.Align`, called at the end of `BooleanOperation.Result` when
  the operation found coincident faces, moves each vertex on these faces to
  the point where the surfaces of all its faces meet (Newton on the tangent
  planes) and makes the 3d and 2d curves of its edges anew. Two more things
  were needed. `Shell.CombineConnectedFaces` gave the merged face the surface
  of whichever face was the secondary one of the common edge: the face of the
  bar (3000 x 80) took the plane of the box and moved by 1e-5, a volume of
  2.4; the bigger face keeps its surface now when the two differ. And where
  two parallel planes meet at a vertex without a step between them (a box
  standing on a cube and reaching over its edge), no point lies on both: the
  smaller face is moved into the plane of the bigger one. bar - box at 1e-5
  is 9576000 from any point now (before 9576000.008 from the origin,
  9575999.16 from beside the bar); in the sweep 301 of 792 results had edges
  more than 1e-8 off a face, 123 are left.
- [x] Left of the entry above: edges between faces on nearly coincident
  cylinders stayed off one of their faces by the difference (in the sweep
  `cylinder-cylinder/crossing-radius-5+d` at all small offsets,
  `parallel-axes-apart-by-d` and the unions of `same-axis-radius-5+d`, 1e-7
  to 1e-5). Measured: the edges are off by exactly the difference d of the
  radii or axes, the meshes of the two faces do not meet there, and the
  volume of the result depends on the point the tetrahedra are spanned from
  by up to 8e-3 of 785 (parallel axes, d = 1e-5) and 4e-3 of 452 (crossing).
  A vertex there lies on two cylinders which are the same within the
  precision, or which are intersected like crossing cylinders of the same
  radius (`CylindricalSurface.CrossingWithSameRadius`), so no point lies on
  both. `SeamAlignment.UnifyCylinders` makes the cylinders what the operation
  took them for: the faces on the cylinder with the smaller extent get the
  axis and radius of the other one, with crossing axes its radius, in their
  own parameter system; all faces of the result on that cylinder follow.
  `BooleanOperation` hands the faces on such crossing cylinders to
  `SeamAlignment.Align` like the coincident ones. Curves that are a line in
  neither parameter space are made anew now where they are the ellipse of a
  cylinder with a plane or with a crossing cylinder of the same radius
  (`SeamAlignment.PlaneSection`). Three more things showed up with the 1540
  newer cases of the sweep: a curve whose ends are off its vertices was only
  made anew when it was a line (the circles of two cones, the circles of two
  tori and the meridians of two spheres that are the same within the
  precision stayed on the other solid); a vertex at a pole was never moved,
  because the pole has no normal and its edge no curve; and
  `CylindricalSurface.GetProjectedCurve` calculated the phase of the sine
  curve of an elliptical arc with an arc cosine, which was 5e-8 off where
  the arc starts at a zero of the sine (an end of the minor axis). The result of crossing
  cylinders is that of cylinders of one radius now, so its volume differs
  from the exact one by up to the area of a cylinder times d (2e-3 of 904 at
  d = 1e-5, 0.65 of the tolerance of the sweep). In the sweep no status
  changed; 260 of the 2332 results had an edge more than 1e-8 off a face,
  176 are left (of the first 792: 123, 71 left).
- [x] Left of the two entries above: 176 results of the sweep still had an
  edge up to 1e-5 off one of its faces, none of them with coincident faces
  at the vertex or crossing cylinders of almost the same radius. 140 are
  fixed, in four groups by cause:
  - A face touching another surface in a line or a point within the
    precision (`cylinder-box/axis-in-the-face` 24, `sphere-sphere/touching`
    12, `sphere-box/in-a-corner` 8,
    `sphere-cylinder/sphere-radius-5+d-in-the-cylinder` 6, 12 of
    `sphere-sphere/inside-touching-in-a-point`, 5 of
    `tangent-to-the-sides-radius-5+d`, 1 of `lying-on-the-box`): the
    operation makes the vertex on one of the two surfaces (the end of the
    line between the halves of the cylinder, which is taken as the
    intersection with the face) or between them (`CreateOrFindVertex` of a
    contact point). A point on all surfaces exists right beside it, but
    `SeamAlignment.Align` was not called without coincident faces, and only
    looked at vertices on them. `BooleanOperation` collects the vertices it
    makes, reuses for an intersection point or merges (`operationVertices`)
    and hands them to `Align`. A line of a cylinder one end of which moves
    along the cylinder gets the line between its vertices as 2d curve
    (`SeamAlignment.Reproject`); the projection took it for the line of the
    cylinder.
  - Two shells of a result sharing a vertex (the 6 differences of
    `sphere-sphere/inside-touching-in-a-point`: the cavity touches the hull
    within the precision): one vertex cannot lie on both spheres.
    `SeamAlignment.SeparateSharedVertices` gives each shell its own.
  - `fillet-bar-box/covering-the-rounding` and `starting-on-the-rounding`
    (11 each): the bottoms of box and bar are taken as coincident and
    disappear where they overlap, but the rounding, tangent to the bottom of
    the bar, is left and meets the bottom of the box in the result. The edge
    is the tangent line; the plane of the box d above it cuts the rounding
    sqrt(2 r d) away from there (2.4e-3 for r = 3 and d = 1e-6) or not at
    all. Where no point lies on all surfaces of a vertex, a planar face now
    takes the plane of the face it was taken as coincident with, if the
    vertex can lie on all surfaces then (step 0 of `Align`). The price: the
    rest of the bottom of the box moves by d, so box − bar at d = 1e-5 is
    0.011 of 10858 off the exact volume (0.6 of the tolerance of the sweep,
    before 0.03).
  - `covering-the-rounding-tilted-3e-8` (44): besides the cause above, the
    side of the tilted box is 3e-8 from perpendicular to the axis of the
    rounding, and `CylindricalSurface.GetPlaneIntersection` took every plane
    within `Precision.epsa` of perpendicular as perpendicular: the edge was
    the circle of the cylinder, 9e-8 (radius times angle) off the plane, at
    every d. It makes the ellipse in the plane now, with the sine curve on
    the cylinder calculated from the equation of the plane (the fit to the
    major axis used for other planes is not stable for an almost circular
    ellipse: 2.6e-8 off at 3e-8, 8e-5 at 1e-11).
- [x] Left of the entry above: 36 results of the sweep with an edge more
  than 1e-8 off one of its faces. Decided 2026-12-20: option (a), they are
  documented limitations. 28 are left (the 8 of the spheres are fixed, see
  below); the column `seam` of the sweep enters the status now, an edge
  more than 1e-8 off one of its faces is `SEAM` unless the variant
  tolerates it up to |d| (`Variant.ToleratedSeam`), and these 28 are
  `LIMITATION`. Option (b) changes surfaces the user made and covers only
  the tangent cylinders, and only symmetric cases of them; option (c) is
  the honest model, but a rework of everything that reads an edge, which
  only a major version could take on if CADability is to handle data with
  tolerances from other kernels. No point lies on all surfaces of the
  vertex in any of them, so nothing can be moved:
  - A cylinder tangent to a plane within the precision, taken as touching
    it in a line: `cylinder-box/tangent-to-the-sides-radius-5+d` (14, up to
    1e-5), `tangent-to-the-sides-seam-turned` and `hole-tangent-to-a-side`
    (4 each, 5e-8). For d < 0 cylinder and plane are |d| apart, for d > 0
    they cross sqrt(2 r d) away from the line (3.2e-3 for d = 1e-6), and the
    sliver between is dropped. The vertex is on the cylinder (or between
    both), so the edges of the box through it are off the side of the box.
    Options: (a) leave it; (b) make the surfaces what they were taken for,
    as for crossing cylinders of almost the same radius: give the cylinder
    the radius (and, with one plane, the axis) which makes it tangent. That
    changes a whole cylinder for a contact, and with several planes
    (tangent to four sides) only a symmetric case can be met exactly;
    (c) vertices and edges with a tolerance of their own, as in STEP and
    other kernels: the honest model of such a result, but a rework of
    everything that reads an edge.
  - Faces narrower than the precision which collapsed into an edge, all at
    d = -1e-5: `cylinder-box/lying-on-the-box` (2), `inside-on-the-bottom`
    (2), `cylinder-cylinder/side-by-side` (2). The segment of a circle
    1e-5 high at the end of the cut is no face of the result; its chord and
    its arc are one edge, a line, which is 1e-5 off the cylinder. Only (c)
    above would describe this.
  - [x] `sphere-sphere/same-centre-radius-5+d`, A − B or B − A where the result
    is a shell thinner than the precision (8): the result was one shell made
    of one half of A and the same half of B reversed, half the volume of the
    shell between the spheres, also for two identical spheres (volume 0,
    returned or dropped by the sign of the noise of its mesh). Three causes
    (`BooleanNearlyCoincidentTests.concentric_spheres_within_the_precision_are_one_sphere`):
    - `SphericalSurface.SameGeometry` returned the identity as `firstToSecond`
      for every sphere with parallel axes. `Precision.SameDirection` is true for
      opposite vectors too, and `ReverseOrientation` reverses the y-axis: in
      A − B the halves of A and the reversed halves of B counted as overlapping
      faces with the same orientation. It returns the real mapping now (turned
      about the axis, mirrored, upside down), its determinant has the sign.
    - With the second sphere turned about another axis and radii 1e-6 to 5e-6
      apart, the intersection was empty and the union both spheres (twice the
      volume): the points where the seams cross were found only within
      `Precision.eps`, not within the precision of the operation, and the
      halves were not split (`IntersectEdgesOfCoincidentFaces`).
    - A closed part of a shell whose faces all lie on overlapping faces of the
      other shell is no "untouched part inside the other shell": the ray test
      found the smaller sphere inside the bigger one from 1e-5 on, which gave
      the right volume by accident and the sphere twice once the halves were
      split (`LiesOnOverlappingFaces`).
    Now, below the precision (3e-5 for radius 5, between 2e-5 and 4e-5
    measured), both differences are empty, the intersection is the smaller
    sphere and the union the bigger one, with the seams in any position
    (72 combinations of d and rotation probed).
  - [x] Cylinders, cones and tori that coincide within the precision, with the
    seams of the two in different places, the axes also opposite, with the
    same orientation and reversed (a pin in a hole, a conical plug in a
    conical hole, a ring in a groove): 22 new variants of the sweep
    (`Cases.CoincidentRevolvedVariants`, 968 cases) and
    `BooleanCoincidentRevolvedTests`. `SameGeometry` of the three surfaces
    calculates the mapping from points and has the right sign for a reversed
    surface (tested); the reversed pairs were right at every offset of the
    sweep except the unions below. 48 of the new cases were wrong, from three
    causes in `BooleanOperation`, none of them in the surfaces (the two
    sphere variants were added after the first fix and are right):
    - Two tori on the same centre line, one turned about the axis: the
      intersection was empty and the union both tori (twice the volume), for
      every d below the precision including 0 (36 cases). All faces of both
      overlap, and faces with the same surface are not intersected; an edge
      of one ending on an edge of the other was skipped ("the vertex
      exists"), which is right only where a neighbour with another surface
      splits that edge. Such ends split the edge now
      (`SplitAtEndsOfOtherEdge`).
    - A pin or conical plug longer than its hole and 1e-6 to 1e-5 thicker,
      and two frustums of the same height on cones 1e-5 apart, had no union
      (10 cases): the circle where the plug meets the plane of the plate lies
      d beside the edge of the hole, both connect the same vertices, but
      `ConnectOpenEdges` took edges for the same only within `Precision.eps`.
      It uses the precision of the operation now.
    - Cylinders on the same axis with the seam turned, the longer one thinner
      by 1e-5: the intersection was empty (2 cases). Each half overlaps both
      halves of the other cylinder, which gives four common faces, but the
      halves themselves (or their parts between the planes of the other
      cylinder) were kept besides them unless they had the same vertices as a
      common face, and no closed shell came out. The result was right at the
      other offsets only because the short cylinder as a whole was found
      inside the long one by a ray. Parts of an overlapping face which are
      covered by its common faces are discarded now (`Result`).
    - Edges off their faces (status SEAM of the sweep, 56 of the new cases,
      volume and topology right): faces on two cones or two tori which are d
      apart were connected by edges on one of them or between them, d·cos of
      the half angle off for cones (9.58e-6 at d = 1e-5, growing with d), d
      for tori. Such surfaces do not meet, so no vertex can lie on both. The
      cone cases (a plug longer than its hole, plate minus a shorter plug, the
      union of frustums on the same cone) were the same before the fixes
      above; the ring in a groove was new with them, because ring − plate now
      takes the lower half of the ring from the groove instead of leaving the
      ring as it is. `SeamAlignment` did this for planes and cylinders only
      and now makes the faces on the cone or torus with the smaller extent
      take the other surface (`Unify`, `ToroidalSurface.AdaptedTo`), and
      moves the vertices of a circle between two faces on the same cone to
      one height (`LevelCirclesOfCones`): the operation makes some of them at
      the foot of a point of one cone on the other one, which is at another
      height, and a circle through them was no circle of the cone.
- [ ] Left of the entry above, surfaces further apart than the precision
  p of the operation (1e-6 of the size, 2e-5 to 4e-5 for the solids of the
  sweep), which is beyond the offsets of the sweep (1e-5, then 2.5e-3). Probed
  with 44 offsets from 2e-5 to 2e-4 for seven of the new variants; all of this
  was wrong before the fixes above as well:
  - Solids with a cavity as operands: only the outer shell takes part
    (documented at `Solid.Unite`, `Intersect` and `Subtract`), so a ring in
    a toroidal cavity of a block gives block − ring with the ring as the
    only cavity, and block ∩ ring is the ring. Not a matter of coincident
    surfaces; the sweep has no such variant.
- [x] A pin slightly thicker than its hole, the reproduction of #688 (a pin
  of radius 2 + d through a hole of radius 2 in a cube of 10, both seams at
  the x-axis): for 1e-5 < d < p (p is 3.6e-5 here) the intersection was the
  whole pin. The intersection edges which the plate cuts on the pin and those
  which the wall of the hole leaves on it are reverse duplicates of each
  other and cancel, so the pin was left whole and taken for an untouched
  part of its shell. Whether such a part belongs to the result is decided by
  a ray from an inner point of one of its faces (`IsInsideShell`), here the
  side of the pin, d outside the wall: the ray started in the material of
  the plate and found the pin inside. Below 1e-5 the ray met the wall within
  `Precision.eps` and decided nothing, so the caps decided, right. A ray
  which meets the other shell within the precision of the operation decides
  nothing now (`IsInsideShell(faces, shell, precision)` for the untouched
  parts). With the seam of the pin turned by 17°, as in the sweep, master
  was right already. Test:
  `BooleanNearlyCoincidentTests.a_pin_thicker_than_its_hole_by_less_than_the_precision`.
- [x] Surfaces between p and 10 p apart (#688): an edge in the surface of
  a face counted as on its outline up to 10 p away (`OverlapsOutline`, the
  vertices snapped to the outline in `AddFaceFaceIntersection` and the edges
  split there), and a piece of an intersection curve as inside a face up to
  1e-5 of the size of its domain beside it (`CreateIntersectionEdges`,
  some 1e-4 for the solids of the sweep), while surfaces are the same only
  within p. A ring in a groove whose tube is thicker by d (ring − plate
  empty, upside down no union) and a short pin in a hole with a gap of p
  (plate − pin empty, the intersection the pin) were wrong. The decision:
  a point is on the outline of a face, or on an edge, only where it also
  lies on the surface on the other side of the outline within p
  (`OnNeighbour`, `NearOutline`, `OnEdge`, `IsOutside`); up to 10 p from
  the edge remain, for faces which meet tangentially, where the position
  along the outline is ill conditioned. So an edge between p and 10 p
  beside a face that meets it at an angle is beside it, and the strip
  between is a face of its own. With p instead of 10 p everywhere, as
  probed before, a gap broke: the 2d test in `CreateIntersectionEdges` kept
  the equator of the ring in the opening of the groove as a curve on the
  plate. Probed with the opposite-normal variants of the sweep (pins,
  conical plugs, ring in a groove, upside down too) and the frustums on the
  same cone at ±2e-5, ±3e-5, ±5e-5, ±1e-4 and ±2e-4: 28 of 560 results not
  right instead of 42, nothing broken, and of these 28 all but 4 are unions
  of solids with a gap, which are rightly `null`. The sweep is unchanged.
  Tests: `BooleanNearlyCoincidentTests.a_ring_in_a_groove_with_a_tube_thicker_or_thinner_than_the_groove`,
  `a_short_pin_in_a_hole_with_a_gap_of_the_precision`. Left: d equal to p
  within rounding for two variants, see the next entry.
- [x] d equal to p within rounding (#688): surfaces at an angle α to the
  face between them are the same for p when their normal distance is below
  p, but their edges in that face are then up to p / cos α apart, so for
  p ≤ d < p / cos α the decisions disagreed. The frustums on the same cone
  3e-5 apart with the seams turned (A ∩ B empty, no union): a vertex on the
  seam of one cone, 3.00000000004e-5 beside a circle of the other one,
  split that circle (`IntersectEdgesOfCoincidentFaces` in
  `AddFaceFaceIntersection`, no distance test), while the intersection edge
  along the circle took only vertices within p of it and was not split
  there; the two did not match. An edge of coincident faces is now split
  only at a vertex within p. The short conical plug 5e-5 thicker than its
  hole, p = 5e-5 (no union, also upside down, and the same for 5.1e-5,
  while 4.9e-5 and 6e-5 were right): the circle where the top of the plug
  cuts the wall of the hole was not split at the vertex on the seam of the
  plug, 5e-5 radially beside it, while the circle of the plug in the same
  face was split at the vertices of the hole. A vertex within p of both
  surfaces is a point of their intersection, but up to deviation / sin of
  their angle away from the exact curve; `CreateIntersectionEdges` now
  takes that as the tolerance of such a vertex (`DistanceToIntersection`,
  as for the vertices of imprecise edges, `vertexTolerance`). Probe: 24 of
  560 not right instead of 28, all of them unions of solids with a gap,
  which are rightly not one solid. Tests:
  `BooleanNearlyCoincidentTests.two_frustums_on_the_same_cone_the_precision_apart`,
  `a_short_conical_plug_thicker_than_its_hole_by_the_precision`.
- [x] CADability had no "floating" layer 0 in blocks. The DXF import
  resolved block contents on layer 0 to the layer of the INSERT (#293), so
  they were displayed and hidden like in AutoCAD, but the information was
  lost: moving the block to another layer later left those contents on the old
  layer, and the DXF export wrote them on that layer instead of layer 0.
  Solved with `Layer.FromParent`, the counterpart of `ColorDef.CDfromParent`
  (new public API, so it belongs to 2.1.0, see `RELEASE-NOTES-2.1.0.md`).
  Design:
  - *Representation.* A flag in `IGeoObjectImpl`, set by assigning the
    placeholder `Layer.FromParent` to `Layer` and cleared by assigning any
    other layer. The getter resolves it: it returns the `Layer` of the owner
    when the owner is a GeoObject (a `Block`, but also the `Path`, `Hatch`,
    `Solid` or `Shell` the object is a part of), so nested blocks resolve
    against the outermost block with a layer of its own. The placeholder is
    never returned; `IGeoObjectImpl.IsLayerFromParent` tells. A placeholder
    instance per block, as `CDfromParent` does it, is not possible for
    layers: views, filters and display lists use the `Layer` instance as key.
  - *Readers.* Because the getter resolves, the display lists per layer
    (`ICategorizedDisplayLists`), `visibleLayers` in the pick methods of
    `Model`, `IsLayerVisible`, layouts, filters, printing and the exports need
    no change. A change of the block's layer marks the display lists of the
    model dirty like any attribute change, and they are rebuilt.
  - *Without a parent* the getter returns the field, which is a fallback
    then: the layer the object had in the block it was taken from (`Owner`
    setter), copied from (`CopyAttributes`, so `Clone`) or read with (JSON).
    Temporary copies of block contents therefore still show their layer.
  - *Persistence.* JSON writes `"LayerFromParent": true` next to the resolved
    layer; a 2.0.x reader ignores the flag and sees what its own import
    produced. No new type, so the allow-list of the reader is untouched, and
    nothing changes in CADability.LegacyBinary. `Project.PrepareForPaste`
    keeps the flag for the contents of a pasted block and gives a single
    object pasted without its block the layer it showed.
    `LayerList.Update` and the unification of layers by name skip such
    objects, their layer is handled with the owner.
  - *Explode.* `PropagateAttributes` (so `Block.Decompose`) gives an object
    without parent the layer of the block; objects that still have a parent
    keep following it, which also keeps `GeoObjectList.DecomposeBlocks` from
    changing the blocks it only looks into.
  - *DXF/DWG.* The import sets `Layer.FromParent` for entities on layer "0"
    of a block definition instead of moving them to the layer of the INSERT
    in every placed copy; the export writes them on layer "0".
  Open:
  - Only the layer floats. ByLayer color, linetype and lineweight of such
    contents are still resolved once at import (`ResolveLayerZero`), because
    CADability has no "by layer" for these attributes: after moving the block
    they keep the values of the old layer.
  - The control center offers no "of the block" entry in the layer selection
    (`LayerSelectionProperty`): it shows the resolved layer, and choosing a
    layer gives the object a layer of its own. `ColorList` has such an entry
    for colors (`StaticFlags.allowFromParent`).
  - A file written with such contents and saved again by 2.0.x loses the
    setting (2.0.x reads them on the layer they were shown on).
  Tests: `BlockLayerTests` (import, display lists and picking per layer,
  moving the block, nested blocks, DXF and DWG round trip, JSON, explode,
  undo, paste, `Path`, `Hatch` and `BlockRef`).
- [x] A DXF SPLINE comes back without the periodic flag when its knots are
  clamped (the issue 173 file has flags 11, the export writes 9), and with the
  default knot and control point tolerances (42, 43). Closed as working as
  intended (#408): the file declares a periodic spline but its knots are
  clamped, so the flag contradicts the curve; the export writes the flags that
  follow from the curve, and the tolerances are not part of it. Reopen only if
  another program treats such a spline differently because of the flag.
- [x] `BSpline.IsClosed` means periodic, so a closed spline with clamped knots
  (start point equal to end point) counts as open. Fixed in 2.0 (#409), see
  the 2.0 section.
- [x] The triangulation of a ruled surface between two splines
  (`Make3D.MakeRuledShell`) overestimates its area by up to 3.7 % at a
  precision of a thousandth of its size: long thin triangles along the rulings
  overlap their neighbours while their edges stay within the deflection.
  `Triangulation.FlipToDelaunay` leaves them, because a ruling is exact and the
  other diagonal is not. Measured again against the integrated area: 2.9 %
  too large at 1e-3 for an ellipse ruled to a turned circle, and 14 to 71 %
  at 1e-2 to 1e-3 for a flat band (height 5, radius 50) twisted by 1.2 rad,
  whose height is within the inner deflection (5 times the precision), so
  any triangle passes. Comparing the area of each triangle with the area of
  the surface over its parameter triangle catches them, but does not help:
  the triangles at the border cannot get better than their border edge,
  which is never split, so splitting their other edges only made slivers
  (up to 214000 triangles instead of 1000), and without them nothing
  changed at coarse precisions. The same geometry as a NURBS of degree
  (3, 1), the form in which STEP files bring ruled faces, triangulates with
  exactly the same errors. ShapeIt's `CDTriangulation` is no way out: as a
  drop-in replacement (branch `claude/cdtriangulation-trial`) a sphere
  became 9.2 % too large at 1e-3, 13 kernel tests failed and one hung, and
  for the ruled faces alone it helps only while the twist is mild: the
  twisted band ran into its limit of vertices (78000 triangles) and was
  still 0.8 to 14.6 % off.
  Fixed in `claude/ruled-surface-triangulation`. The cause is not the border
  and not the deflection, it is the twist: along a ruling the normal of the
  surface turns (in the band by almost 180 degrees), and a triangle that
  spans the ruling from curve to curve has one normal only. Its edges are on
  the surface, the triangle is not, and no sampling of the two curves,
  however fine, makes the area converge (the Schwarz lantern). A face on a
  `RuledSurface`, or on a `NurbsSurface` that is linear with a single span in
  u or in v, whose normal turns along the rulings is now cut across the
  rulings into strips, and each strip is triangulated by `Triangulation` as
  before (`RuledFaceStrips`, called from `Face.Triangulate`). The normal turns
  by at most `4 * sqrt(precision / size of the face)` in a strip, the angle
  between two points of a circle as large as the face at this precision
  (0.4 rad at 1e-2, 0.13 rad at 1e-3). The cuts are sampled by the
  deflection, by the same turn of the normal (a straight parameter line of a
  twisted surface has no deflection) and, where a strip is narrow, so that a
  chord deviates by at most an eighth of the height of the strip: at the
  waist of the band the strips are 0.5 high, and chords within the precision
  of 0.2 still left tilted triangles and 1.4 % too much area.
  The points of the outline are untouched, a cut only adds a point where it
  crosses the outline; holes and outlines of any shape are cut with it.
  Area errors before and after, against the integrated area, at a precision
  of 1e-2, 1e-3 and 1e-4 of the size (the same for `RuledSurface`, NURBS
  (3, 1) and NURBS (1, 3) with the same poles):
  - band twisted by 1.2 rad: 45.8 %, 9.7 %, 11.5 % -> -2.7 %, -0.24 %,
    0.03 % (22, 112, 768 -> 490, 3192, 24824 triangles)
  - two different waves: 7.9 %, 4.9 %, 1.5 % -> 0.94 %, 0.10 %, 0.01 %
    (26, 80, 686 -> 72, 612, 6566 triangles)
  - half an ellipse ruled to a turned half circle: 10.0 %, 9.1 %, 2.0 % ->
    0.46 %, 0.01 %, 0.00 % (20, 56, 546 -> 54, 518, 4710 triangles)
  - two skew lines (hyperbolic paraboloid): 5.0 %, 0.96 %, 0.17 % -> 1.7 %,
    0.45 %, 0.05 % (6, 48, 514 -> 28, 220, 2200 triangles)
  - closed band of two splines through 24 points: 53.8 %, 8.0 %, 23.3 % ->
    -0.8 %, -0.06 %, 0.12 % (48, 192, 2304 -> 368, 2272, 17024 triangles)
  For comparison, a sphere is 5.7 %, 0.36 % and 0.03 % too small at these
  precisions with 260, 6128 and 127704 triangles. A twisted face takes 10 to
  50 microseconds per triangle (the band at 1e-4: 0.25 s), a sphere 4.
  Faces without twist are not cut and triangulate exactly as before: one
  comparison of the normals at the two ends of nine rulings decides it.
  That holds for developable ruled faces (cylinders, cones, tangent
  surfaces, the only ones of a sheet metal part) and, compared triangle by
  triangle before and after, for spheres, cylinders, cones, tori, boxes,
  revolved splines, B-spline faces of degree (3, 3) and all faces of the 75
  STEP and BRep files of the tests (2478 faces, 312000 triangles at 1e-2 to
  1e-4); of those only the four twisted faces of `RuledSurface1.cdb.json`
  changed. `Shell.Volume` hardly depends on any of this, it corrects each
  triangle by the distance of the surface.
  Left as it is:
  - [x] `Face.GetSimpleTriangulation`, the triangulation of the WebGL
    export, had the old errors on twisted faces. It promises the points of
    the boundary polygons first and unchanged (`edgeIndizes`), and it can
    keep that: the points of the polygons stay where they are in the
    arrays, and what the strips add (the crossings of the cuts with the
    polygons, the points on the cuts, the inner points) follows them, each
    point of a cut once for the two strips beside it, so the mesh stays
    connected. Nobody reads `edgeIndizes`: the WebGL export, the only
    caller in the kernel, uses points, normals and indices and draws the
    edges from the curves, and ShapeIt has the same single caller. With
    `noInnerPoints` the polygons are triangulated as they are, as before.
    Area errors at 1e-2 and 1e-3 of the size (`RuledSurface`): band 45.8 %,
    8.7 % -> -2.7 %, -0.24 %; waves 7.9 %, 4.9 % -> 0.94 %, 0.10 %; ellipse
    10.0 %, 8.5 % -> 0.46 %, 0.02 %; skew lines 7.8 %, 5.1 % -> 1.1 %,
    0.25 %. Compared before and after, bit by bit, on the 3329 faces of 138
    STEP, BRep and JSON files of the tests and the primitives (9987
    triangulations): only the 8 twisted ruled faces of
    `RuledSurface1.cdb.json` and `ruled-solid-minus-box.cdb.json` changed.
  - [x] Boundary polygons that intersect each other or themselves (two
    edges that touch or come closer than the precision, sampled at
    different points). The note that was here ("the face is triangulated
    region by region and `edgeIndizes` does not describe the points") was
    wrong about what happened: that fallback is behind a
    `catch (ApplicationException)`, and `Triangulation` does not throw for
    such polygons, it sets `innerIntersection` and leaves the holes
    unconnected. `Face.Triangulate` reads the flag,
    `GetSimpleTriangulation` did not and returned what the ear clipping
    makes of unconnected loops: all points of the polygons with a correct
    `edgeIndizes`, but few and partly reversed triangles. Of the 3299 faces
    of the 128 STEP, BRep and JSON files under `tests/CADability.Tests/Files`
    at 1e-2, 1e-3 and 1e-4 of their size (9897 triangulations, each with and
    without inner points) 8 triangulations of 4 planar faces have such
    polygons and none reaches the `catch`: face 228 of `UniteBug6.cdb.json`
    (67 loops) got 116 triangles covering 258 of 1792 square units, now 640
    covering 1728; `TriangulationBug.cdb.json` 18 triangles and 166 of 397,
    now 69 and 393; `TriangulationBug1.cdb.json` 1.5 square units of
    reversed triangles, now none; face 12 of `DifferenceBug6.cdb.json`, a
    sliver of 0.15 square units, 27.5, now 0.07. Now
    `GetSimpleTriangulation` reads the flag and triangulates the region
    part by part (`SimpleTriangulationOfIntersectingPolygons`, also used
    behind the `catch`), and keeps its promise there too: the points of the
    polygons first and unchanged, `edgeIndizes` describing them, then the
    crossings (each once for the parts that meet there, so the mesh is
    connected; they are added with `noInnerPoints` as well, the polygons
    cannot be triangulated without them), then the inner points. A point of
    a polygon outside the region stays in the arrays unused. All other
    triangulations are bit for bit the same (hash over points, u/v, indices
    and `edgeIndizes`).
    Seen on the way, fixed since (see the entry on the order dependence
    of the triangulation below): the triangulation with inner points
    of some faces depends on what was triangulated before in the same
    process. With the files in another order, 64 triangulations of
    `ChamferBug1.cdb.json` and `ChamferBug2.cdb.json` (the first files) had
    other hashes, with the same order every run gives the same result.
  - [x] `Face.Triangulate` replaces the points whose u/v a surface with a
    restricted domain (`IRestrictedDomain`) reports as outside by
    `RestrictedPointAt`; `GetSimpleTriangulation` does not. It does not
    need to, and the correction did harm instead. Two classes implement the
    interface. `CylindricalSurfaceNP.PointAt` restricts the point itself,
    with the same code as `RestrictedPointAt`: the correction changes
    nothing there. `NonPeriodicSurface.PointAt` continues the periodic
    surface beyond the domain, and a point of a triangulation is outside by
    no more than the chords of the inner circle of the ring are away from
    it (the crossings of intersecting polygons, 2e-4 to 9e-3 in 3d for a
    ring 5e-4 to 5e-5 wide on a torus at a precision of 0.1) or by rounding
    (the points of the polygons on the rim, 1e-15). In the branch for
    intersecting polygons, for which the correction was written, it was dead
    code: it changed the array of the part after its points were
    copied (see below). But for a `NonPeriodicSurface` with a pole (the unit disc with
    the pole in its center, e.g. a cone from its apex or a NURBS cap, made
    by the STEP import with `StepImport.PreferNonPeriodic` or by a caller)
    `IsInside` returned true outside the disc and false inside, and
    `RestrictedPointAt` moved the points of the disc to its rim. So
    `GetTriangulation` put all the inner points of such a face on the unit
    circle (a cone of 157 square units: 97, a hemisphere of 157: 88, a
    small disc beside the pole 0.05 instead of 14.1), and the hull of the
    surface left out the patches inside the disc, so that
    `GetLineIntersection` found nothing there. `GetSimpleTriangulation` was
    right all the time. Both methods are corrected
    (`NonPeriodicSurfaceDomainTests`); ShapeIt has the same two lines.
    Seen on the way, not followed up:
    - [x] A `NonPeriodicSurface` of a periodic surface whose pole is at the
      upper end of the bounds (`sv[0] == periodicBounds.Top`, likewise
      `su[0] == periodicBounds.Right`) mapped the pole to the unit circle and
      the other end to the origin, where the pole belongs: a face around
      the pole could not be made (the upper half of a sphere as a disc had no
      edges and no triangles), and a whole circle of the surface was a single
      point of the u/v system. `NurbsSurface.GetNonPeriodicSurface` (STEP
      import with `StepImport.PreferNonPeriodic`) makes such a surface for
      every face on a NURBS surface with a pole at the end of its range,
      because it extends the bounds to the pole; the other creators are
      `ToroidalSurface.GetNonPeriodicSurface` (no pole) and callers of the
      public constructor. Fixed in `claude/nonperiodic-pole-top`: the radius
      is reversed as in the branch without a period, the orientation stays
      the one of the periodic surface. The file format stores only the
      periodic surface and the bounds, so a surface with the pole in the
      center now writes `PoleAtCenter` (only then; all other surfaces are
      written as before), and a surface read without it keeps the old system
      with its clones and modifications: a face which touches neither the
      pole nor the lower end worked before and has its 2d curves stored in
      that system. Versions up to 2.0.1 and ShapeIt ignore the property and
      read such a surface in the old system, in which its faces are wrong
      (`NonPeriodicSurfaceUpperPoleTests`). Left open: the binary format
      (`ISerializable`) has the same property but no test, there is no
      binary serialization in the tests; `ReverseOrientation` reverses the
      periodic surface and keeps the bounds, which is only right while the
      reversal leaves the pole at the same end; and by the same computation
      a surface periodic in u with its pole at the lower end has the normal
      opposite to the periodic surface, all other cases have the same.
    - [x] The dead correction in the branch for intersecting polygons of
      `Face.Triangulate` was a bug, not a leftover: the branch without
      intersections applies the same correction to the array it then
      stores, here the points were copied first. It is applied before the
      copy now. For a ring on a torus 5e-4 to 5e-3 wide at precision 1 the
      16 points inside the inner circle were 0.03 to 0.05 off the domain,
      for a ring 5e-5 wide at 0.01 144 points by 2e-4.
    - `torus.ToNurbs(1e-4)` (`SurfaceExtension.ToNurbs`) of a full
      `ToroidalSurface` (radii 10 and 3) did not return within two minutes.
  - [x] Twisted surfaces of other kinds: a `SurfaceOfRevolution` of a line
    skew to the axis (hyperboloid), a helicoid (`HelicalSweepSurface`,
    `HelicalSurface` of a line), a NURBS surface with several linear spans.
    Done in `claude/twisted-surfaces-triangulation`. In all of them the
    rulings are a parameter direction, they were only not recognised:
    `RuledFaceStrips` now takes every surface with straight parameter lines
    (also a `SweptCurveSurface` with a line as profile) and cuts it in the
    same way. Area errors of `GetTriangulation` and `GetSimpleTriangulation`
    (the same) at 1e-2, 1e-3, 1e-4 of the size, before -> after:
    - hyperboloid (line 30 from the axis, half a turn): 41.8 %, 9.9 %,
      6.5 % -> -2.7 %, -0.28 %, -0.03 % (74, 800, 5986 triangles instead
      of 10, 64, 980); with the line 3 from the axis -1.3 %, 2.7 %, 9.8 %
      -> -3.8 %, -0.43 %, -0.04 %;
    - helicoid through the axis (pitch 40, radius 50): 88.4 %, 7.7 %,
      1.3 % -> -0.14 %, 0.05 %, -0.02 % (84, 900, 7220 instead of 20, 136,
      1320); from radius 5 to 50: 0.95 %, 0.32 %, 0.16 % -> -0.95 %,
      0.08 %, -0.02 %; a quarter turn with pitch 400: 4.1 %, 0.87 %,
      0.15 % -> 1.0 %, 0.28 %, 0.02 %;
    - NURBS of degree (3, 1) or (1, 3) with two twisted spans (each like
      the band above): -21.4 %, -6.2 %, 1.7 % -> -5.4 %, -1.0 %, 0.14 %
      (942, 6254, 47248 instead of 26, 322, 4148); turned forth and back,
      so that the normals at the ends of a ruling are equal: 9.6 %, -2.0 %,
      -0.12 % -> -4.7 %, -0.46 %, 0.02 %.
    A linear NURBS surface with several spans is a ruled surface from knot
    to knot only: the twist is measured per span, and where the surface has
    a kink at a knot (the normal jumps by more than half the strip limit),
    the face is cut exactly along the kink, also without any twist. Two
    cones in one such surface were 16.5 %, -1.9 %, -0.30 % off and are
    0.31 %, 0.05 %, -0.004 % off now, with fewer triangles (46, 108, 532
    instead of 44, 268, 2308). For that the cuts can go through points of
    the polygons that lie on the kink (`RuledFaceStrips.Cut`).
    Not affected, measured: a `SweptCurveSurface` of a line along a helix
    (-1.6 %, -0.44 %, -0.02 %, the error of the coarse boundary; the frame
    does not turn the line enough to reach the strip limit), offsets of
    ruled surfaces (their parameter lines are not straight, the deflection
    sees them), `SurfaceOfLinearExtrusion` (developable). The 3354 faces of
    the 138 STEP and JSON files of the tests and the primitives triangulate
    bit by bit as before in both triangulations at 1e-2, 1e-3 and 1e-4
    (20124 triangulations); none of these files has a surface of the new
    kinds, the tests make them.
    Left open: a hole that touches a kink from the side above it with a
    single point stays a hole of the strip whose boundary it touches (a
    face that is hardly valid).
  - [x] A curve that is a polyline or a path of lines was not taken as
    straight, and the kinks of a NURBS surface that is linear in both
    directions were followed in one direction only. Done in
    `claude/twisted-leftovers`. Both cost area, measured against the area
    of a grid of 600 x 600 points of the surface at 1e-2, 1e-3, 1e-4 of the
    size, before -> after (`GetTriangulation` and `GetSimpleTriangulation`
    are the same):
    - `SurfaceOfRevolution` of a polyline or a path of two lines: two cones
      -8.7 %, 1.4 %, 0.07 % -> -3.9 %, -0.67 %, -0.04 % (what is left is
      the error of the half circles of the border); the skew line of the
      hyperboloid above in two pieces 3.0 %, 9.5 %, 6.6 % -> -2.7 %,
      -0.28 %, -0.03 %, exactly as for the single line;
    - `HelicalSweepSurface` of a path through the axis that bends there:
      6.2 %, 4.2 %, 1.5 % -> -0.13 %, 0.06 %, -0.02 %;
    - `HelicalSurface` of a path (a thread with a triangular profile):
      -5.9 %, 3.4 %, 5.2 % -> -1.5 %, -0.37 %, -0.01 %;
    - `SweptCurveSurface` of a V profile along an arc: -5.5 %, -0.08 %,
      -0.007 % -> -0.64 %, -0.08 %, -0.006 %, with 28, 68, 260 triangles
      instead of 14, 136, 1216;
    - NURBS of degree (1, 1): a roof with its ridge along the direction
      that was not followed -2.4 %, -1.0 %, 0.50 % -> exact with 10
      triangles; two cones over a polygon -2.5 % at all three -> exact;
      three rows of a polygon turned against each other 0.8 %, 3.6 %,
      4.5 % -> 0.9 %, 0.20 %, 0.02 %; an egg box of 4 x 4 twisted patches
      1.5 %, 0.61 %, 0.73 % -> 2.9 %, 0.68 %, 0.11 %. A pyramid of four
      mildly twisted patches stays as it was (1.1 %, 0.39 %, 0.04 % ->
      1.2 %, 0.47 %, 0.05 %): its error is the twist below the limit of a
      strip, as for the two skew lines above.
    The curve: `RuledFaceStrips.StraightPieces` takes a `Line`, a
    `Polyline` and a `Path` of these (in 2d for `HelicalSurface`) as
    straight and returns the positions of the corners. They are what the
    inner knots are for a linear NURBS surface: the twist is measured from
    corner to corner, and where the normal jumps at a corner, the face is
    cut exactly along it. For that the normal must be right beside a
    corner. `Polyline.TryPointDeriv2At` returned false, and
    `SurfaceOfRevolution` then takes the difference of two points 1e-5 of
    the curve apart, which mixes the two segments within this distance of
    a corner: the normals a little below and above the corner were the
    same, and no kink was seen. It returns the derivative of the segment
    now (`SurfaceOfLinearExtrusion.Derivative2At` ignored the false and
    returned the origin and null vectors for a polyline).
    Both directions: the strips are made as before, along one direction.
    Then every region is cut along the kinks at the knots of the other
    direction that lie in it (`CutAcross`, the same `Cut` with the frame
    turned). So that the regions still share their points, the cuts of the
    strips get a point exactly on each of these kinks and are sampled from
    kink to kink, and the tolerance for a point on a kink is that of the
    whole face.
    Faces of these kinds without twist and kink are not cut. The 3354
    faces of the 138 STEP and JSON files of the tests and the primitives
    triangulate bit by bit as before in both triangulations at 1e-2, 1e-3
    and 1e-4 (20124 triangulations, one process per file).
    Found on the way, not part of this:
    - [x] `Polyline.DirectionAt(1.0)` of an open polyline was the direction
      from the last to the first vertex (fixed on master with
      `claude/path-polyline-directionat`). `HelicalSweepSurface` and
      `SweptCurveSurface` take their derivatives from `DirectionAt`, so
      with a polyline as curve the normal at the end of the face was
      wrong: the strips were still right, but there were five times as
      many triangles as with a path. Checked in `claude/helical-polyline`
      on this branch merged with master: the bent helicoid and the groove
      give the same triangles for a polyline and a path (86, 870, 7022 and
      28, 68, 260 at 1e-2, 1e-3, 1e-4), `APolylineIsTriangulatedLikeAPath`.
    - [x] `Face.GetTriangulation` did not return for a `HelicalSweepSurface`
      of a straight polyline whose inner vertex lies on the axis
      ((-50, 0, 0), (0, 0, 0), (50, 0, 0), pitch 40, half a turn); since
      `Ellipse.StartParameter` checks its value it threw instead. Done in
      `claude/helical-polyline`. It was not the radius 0:
      `HelicalSweepSurface.PositionOf` intersects the curve with a
      cylinder about the axis through the point, and this cylinder had no
      domain (the domain of the helical surface was passed as the extent
      to look at, which means nothing on the cylinder). A planar curve and
      a B-spline are intersected without it, but a straight polyline is
      neither planar nor a line, goes to the general method and that asks
      for the hull of the cylinder, which has no bounds along the axis.
      Every point of the face failed that way, not only the one on the
      axis. The cylinder now gets the part that can meet the curve as
      domain: all the way round and as far along the axis as the curve
      reaches. The polyline gives the same 1558 triangles as the path.
    - [x] A face on a `HelicalSurface` of a `Polyline` (a `Polyline2D` inside)
      is triangulated over half of its parameter area only: -4 %, -7 %,
      -22 % of the area for a thread with a triangular profile and -43 %,
      -46 %, -47 % for a line in two pieces at 1e-2, 1e-3, 1e-4. Cause
      found in `claude/helical-polyline`, fixed by `claude/directionat-2d`:
      `Polyline2D.DirectionAt` is the vector of the segment, not the
      derivative by the position (which runs by the length over the whole
      polyline), so `HelicalSurface.VDirection` is too short by the number
      of segments for equal ones. With two segments the Newton steps of
      `PositionOf` are twice as long as they should be and jump from one
      side of the point to the other for ever; `PositionOf` then returns
      (0, 0) for almost every point of the surface, and the points of the
      edges of the face end up there. With `DirectionAt` of that branch the
      polyline gives the areas of the path (-1.5 %, -0.39 %, -0.03 % and
      1.0 %, 0.28 %, 0.02 %) and covers the whole parameter area. The same
      holds, less visibly, for a `Path2D`, whose `DirectionAt` was the
      derivative by the position in its piece: the points of the edges were
      a little off the border (the reason for the tolerance of 1e-4 for the
      area in the parameter space in the tests; a path of three lines
      missed 1.5 % of it at 1e-3). Making the corners of the curve steps of
      `HelicalSurface.GetSafeParameterSteps` was tried and changes nothing.
      Tested since that branch was merged: the rows `threadPolyline`,
      `helicalSteepPolyline` and `helicalCylinderPolyline` of
      `PiecewiseRuledTriangulationTests`.
    - The edge of a face on a `HelicalSurface` of a polyline that follows
      the curve (`HelicalSurface.FixedU`) is a `Polyline` in 3d, whose
      position runs by the segment, while its 2d curve is a line along v,
      which runs by the length: at the same position the two are different
      points unless the segments are equally long. Nothing was seen to
      depend on it.
    - Kinks across the rulings of a surface that is not linear there are
      not followed: a NURBS surface of degree (3, 1) with a knot of full
      multiplicity in u, a `RuledSurface` between two paths with corners.
      `CutAcross` would do it, given the positions of these kinks.
  - Done since: `RuledSurface.MakeNurbsSurface`, the surface a face on a
    `RuledSurface` is written with to a STEP file (its only use), was a
    different surface for most pairs of curves. It interpolated both curves
    at 2, 4, 8, ... 128 points and stopped when the splines were close to
    the curves, with three faults: (1) for two points it compared the middle
    of the curves only, so curves passing the middle of their chords (a full
    sine wave, an S curve) became lines and the surface a bilinear patch;
    for more points the compared position `i/(n-1) + 1/n` moved towards the
    next interpolation point, where there is nothing to see, and the
    deviations were averaged. (2) The splines were parametrized by the chord
    length, not by the parameter of the curve, so the comparison at the same
    parameter never succeeded for other curves and all 128 points were used.
    (3) The knots of the first spline were used for the poles of both, which
    distorted the second curve, and the rulings connected other points than
    those of the ruled surface (0.3 to 2.3 off in the tests with curves 10
    long, 1.4e-3 with a line as first curve, 1.7e-5 for an arc and a line).
    Now both curves are interpolated at the same parameters, their own, with
    shared knots, so the NURBS surface has the uv system of the ruled
    surface, and the deviation is checked at three positions of each
    interval (the middle and the inner Gauss-Lobatto points, deliberately no
    simple fractions) and refined where it exceeds the precision of the
    export, as `BSpline.Approximate` and `ISurfaceImpl.Approximate` do. Two
    lines make a bilinear patch, a sine wave and a line 77 poles at 1e-6.
    `RuledSurfaceNurbsTests`.
    Corners are kept: a curve with corners (a `Path`, a `Polyline`) was at
    first only rounded off within the precision by clustering interpolation
    points at the corner (357 poles for the two corners of a Z), and with
    more corners the 1000 points allowed ran out: a polyline with 50 corners
    was 0.17 off with curves 10 long, a path of 9 segments 8e-5. Now the
    parameter range is split where either curve may have a break of its
    derivative (`RuledSurface.TangentBreaks`: the joints of a `Path`, the
    vertices of a `Polyline`, the knots of a `BSpline` with the multiplicity
    of its degree, the same within the segments of a path; a corner of one
    curve is a knot of both), each piece is approximated on its own, and the
    pieces are joined with knots of the multiplicity of the degree, as
    `ExportStep.ToBSpline` does it for a curve. Where both curves are lines
    in their parameter in all pieces (two polylines, a polyline and a line),
    the surface is of degree 1 in u and exact: 4 poles for the Z, 52 for 50
    corners, 502 for 500. With a curved piece it is cubic: a piece of lines
    takes 3 poles (50 corners against a sine wave: 154 poles, 500: 1504), a
    curved piece what the precision needs. Each piece may use 64
    interpolation points and all pieces together 1000 more.
    Arcs opposite to arcs are exact: where both curves are circular or
    elliptical arcs with the same sweep angle (two circles, the rounded
    corners of an outline and of its offset in a loft), the piece is written
    as rational quadratic Bézier segments of at most 90 degrees
    (`RuledSurface.NurbsPiece.Arcs`). The weights of an arc depend on its
    sweep only, so both arcs get the same ones, and the rulings connect the
    same angles as those of the ruled surface; only the parameter u within
    a segment is not proportional to the angle (up to 1 % of a segment of
    90 degrees), which no reader sees, STEP has no uv curves here. The
    surface has the highest degree of its pieces (lines and arcs: 2, raised
    to 3 beside an approximated piece): two circles of radius 50 and 30
    take 9 x 2 poles instead of 133 x 2, the four corner faces of a loft
    between two rounded rectangles 3 x 2 instead of 25 x 2.
    Not possible, and so left as it is: an arc opposite to any other curve
    (a line, a spline, an arc with another sweep angle). The ruled surface
    pairs the angle of the arc with the parameter of the other curve
    linearly, and a rational curve cannot have the angle as its parameter
    (cos and sin of a rational function are not rational): this surface is
    no NURBS surface at all, whatever the parametrisation. It stays an
    approximation within the precision of the export, a half circle against
    a line at a relative precision of 1e-6 with 40 poles (a path of 50 half
    circles 1301, of 500 very small ones 7501). Exact would only be another
    surface, with other rulings (the arc by its rational parameter): that
    changes the model and was not done.
    Corners of other curves are found as well: a curve of constant v of
    another ruled surface (`IntermediateCurve`) passes on the breaks of its
    two curves, and in a curve of any other type (curves of applications,
    curves on surfaces) a corner is found where the splines do not converge
    as on a smooth curve: an interval which was refined and still fails is
    searched for a jump of `ICurve.DirectionAt` by bisection down to 1e-13
    of the parameter range, and the piece is split there. Over that width
    the derivative of a smooth curve does not change, however narrow a bend
    is (a bend of radius 1e-4 in a curve 10 long is no corner), so only
    real jumps (1e-5 of the length of the derivative, also a jump of the
    speed alone) are taken. Before, such a corner was rounded off with 165
    poles, and with twenty of them or with the 50 corners of a polyline
    behind an `IntermediateCurve` the 1000 points ran out (5e-3 and 0.09
    off with curves 10 long); now 35 poles for one corner, 3 for a corner
    between two lines, 154 for the 50 corners.
    Left: a break of the second derivative only (a spline with a knot of
    multiplicity degree - 1, tangential joints of an unknown curve) is not
    a break for `TangentBreaks`; the cubic splines converge there, with
    more poles nearby.
    Seen with it: (1) Done: `RuledSurface.FixedV` returned an
    `IntermediateCurve` also for v = 0 and v = 1, so the edges of a face made
    by `Face.MakeFace(ruled, rect)` on curves with corners were written with
    `BSpline.Approximate` over the corners (1000 poles, rounded); faces of
    `Make3D.MakeRuledShell` have the curves themselves as edges. Now
    `FixedV` returns the curve itself there (`BoundaryCurve`: a clone,
    trimmed to the u range, reversed for umin > umax; the blend as before
    when u leaves 0..1 or the trimmed curve does not end at the points of
    the surface). The STEP file of the face between two polylines of 50 and
    36 corners has 274 points instead of 2184. `FixedU` always was a line.
    The parameter of a trimmed `Path` or `Polyline` is not linear in u (it
    counts segments), like the edges of `MakeRuledShell`; nothing relies on
    it. Found with it and fixed: `Polyline.DirectionAt(1.0)` of an open
    polyline was the direction from the last to the first vertex, and with
    it `RuledSurface.UDirection` at u = 1. The blended edge had the same
    wrong direction, so `Face.CheckConsistency` agreed; with the exact edge
    it failed and a boolean with such a solid was empty
    (`RuledSurfaceBoundaryEdgeTests`). Other callers of `Face.MakeFace` with
    a ruled surface (`ShellExtensions`, chamfers, `Shell` offset) pass 3d
    curves or projected curves and never came through `FixedV`.
    Left: (2)
    `NurbsSurface.PositionOf` misses the foot point on a surface with creases
    (0.05 to 0.11 off for points on the strip of a polyline with 50 corners
    read from STEP). (3) Done in `claude/path-polyline-directionat`:
    `Path.DirectionAt` was the derivative by the parameter of the segment,
    not of the path (the factor `CurveCount` was missing, which
    `Path.TryPointDeriv2At` had), and `Polyline.DirectionAt` was the unit
    direction of the segment times the length of the whole polyline, the
    derivative only for segments of equal length (12.7 instead of 4 on the
    short first segment of a polyline in the tests). `Line`, `Ellipse`,
    `BSpline` and the general curves return the derivative of `PointAt` by
    the position, and the Newton iterations take it as that
    (`Curves.NewtonMinDist` and the other iterations of `Curves`,
    `GeneralCurve`, the curve/surface intersection in `Surface` and
    `ParallelepipedHull`, `SweptCircleSurface.PositionOf`), as do the
    surfaces made from curves (`RuledSurface.UDirection` and `DerivativeAt`,
    `SurfaceOfLinearExtrusion`, the sweeps); now both curves return it, and
    `ICurve.DirectionAt` says so. At a joint it is the derivative of the
    following segment, at position 1 that of the last. No caller relied on
    the old lengths: all others normalize the vector or use its sign or
    direction only. `PathPolylineDirectionTests`.
    The 2d curves, done in `claude/directionat-2d`: `Path2D.DirectionAt` had
    the same missing factor, and `Polyline2D.DirectionAt` returned the
    vector of the segment although its position runs by the length (the
    derivative is the unit direction of the segment times the length of the
    polyline). Both return the derivative now, and `ICurve2D.DirectionAt`
    says so. All callers were reviewed: the Newton iterations of
    `GeneralCurve2D` (intersection of two curves, foot points), the 3d
    curves on a surface (`SurfaceCurve`, `ProjectedCurve` in `GeneralCurve`),
    `HelicalSurface.VDirection` and `Derivative2At`, the transformation of
    `NonPeriodicCylindricalSurface` and the curvature in `ArcLineFitting`
    take the vector as the derivative and got wrong lengths from these two
    curves; all others (`Border`, `BorderOperation`, `ShapeMiddleLine`,
    `CornerGeometry`, the constructions, `Face`, the tangent polygon of
    `GeneralCurve2D`) normalize it or use its direction or sign only. One
    caller depended on the old length: the self-intersections in
    `Border.GetParallel` scale the directions of a `Path2D` by 1/length and
    compare their cross product with a fixed limit; it divides by the
    number of segments now and gets the values it had.
    `Path2DPolyline2DDirectionTests`. Done in `claude/path2d-deriv2`:
    `Path2D.TryPointDeriv2At` returned false with the origin as point and no
    derivatives; it returns the point and the derivatives of the segment at
    the position now, times the number of segments and its square, at a joint
    those of the following segment as `PointAt` and `DirectionAt` do (false,
    with point and first derivative, where the segment has no second
    derivative). `Polyline2D` had none of its own (the base returned point,
    direction and false) and returns true with the null vector as second
    derivative. Found with it: `EllipseArc2D` inherited `TryPointDeriv2At` and
    `TryPointDeriv3At` of the full ellipse and returned true with the point
    and the derivatives of another position (at 0.3 of a quarter of an ellipse
    the point at 0.3 of the whole ellipse); both are overridden. The
    implementations which fail (`ProjectedCurve` of a curve that is not an
    intersection, the projected curve in `GeneralCurve`, `Curve2DAspect`,
    `TransformedCurve2D` of a curve without second derivative) return the
    point and the direction like the base class instead of the origin.
    `ArcLineFitting2D` with the option `kruemmung` ignored the return value
    and took the ratio of the two curvatures also where one of them is 0: with
    NaN as ratio no biarc was ever accepted, and the curve was split until an
    arc and a line fitted each piece. The result kept the precision but had
    far more segments (a spline in a `Path2D` 28 instead of 18, a polyline on
    half an ellipse 92 instead of 65). It uses the iteration of the mode
    without `kruemmung` for such a piece now. No caller in the kernel sets
    `kruemmung` (`BSpline` and `Ellipse.Approximate` pass false), so only the
    internal class was affected. The other callers of `TryPointDeriv2At` on 2d
    curves check the return value (`GeneralCurve2D.FindPerpendicularFoot`,
    `Curves2D.TangentLines`, `HelicalSurface.Derivative2At`); two that do not
    are dead code (`GeneralCurve2D.NewtonMaximum`,
    `BoxedSurfaceExtension.CurveIntersection2D`) and were left.
    `Path2DPolyline2DDeriv2Tests`, `ArcLineFittingCurvatureTests`.
    Done afterwards (branch `claude/ellipsearc2d-direction`):
    `EllipseArc2D.DirectionAt` was the derivative by the angle, not by the
    position (the factor |sweep| was missing: (-4, 0) instead of (-6.28, 0) at
    the end of a quarter of an ellipse with the axes 4 and 1; the sign for a
    negative sweep was right), the same error `Path2D` and `Polyline2D` had.
    It returns the derivative now, the same vector as `TryPointDeriv2At` and
    `TryPointDeriv3At`. No caller compensated for the missing factor: those
    which use the length take it as the derivative (the Newton iterations of
    `GeneralCurve2D`, whose steps on an ellipse arc were off by the factor
    |sweep|, the 3d curves on a surface, `Border.GetParallel`, which divides
    by the length of the segment), the others use the direction only. Found
    with the same test: `Circle2D.EndDirection` of a clockwise full circle was
    the y axis instead of its negative. `EllipseArc2DDirectionTests`.
    `Curves2D.TangentLines` divided by the curvature, which is 0 on a line, a
    polyline and the straight segments of a path: the center of the osculating
    circle became infinite or NaN, no exception, the search ended without a
    result for that start; two straight curves gave the same point twice (the
    origin for two polylines), because every point of them lies on the first
    approximation of the tangent. Two more errors were behind it:
    `Geometry.TangentCC` had the sign of the normal reversed, so its lines
    were tangents only for the outer tangents of two circles of the same
    radius (also in `TangentLines` of two circles or arcs, the construction of
    a line tangential to two circles, `Border.MakeLongHole` with two radii and
    `Surfaces.ModifyTangential`), and the iteration took the inner tangents of
    the osculating circles where it looked for an outer one and vice versa. A
    path with straight segments and an ellipse got no tangent, an arc and an
    ellipse one that touched the circle beside the arc. Now a straight piece
    ends the search from that start, the families are taken by their place in
    the result of `TangentCC`, and a result is returned only if it is a line
    between points on the two curves with their direction there.
    `TangentLinesGeneralCurveTests`. Left: `TangentLines` of general curves
    still returns the first tangent it finds, not all of them, and none
    through a vertex of a polyline; for two circles or arcs it returns the
    tangents of the full circles. `StartDirection` and `EndDirection` of a
    path and a polyline are still the vectors of the first and last segment
    without the factor, as documented; of a `Line`, `Ellipse` and `BSpline`
    they are the derivative. `GeneralSweptCurve.UDirection` builds its frame
    from the unnormalized direction of the spine, wrong for any spine whose
    speed is not 1; nothing in the kernel creates this surface any more.
    Seen with it and left: `BSpline.Approximate` starts with 8 intervals
    and checks their quarter points, i.e. the multiples of 1/32: a curve
    which is on its chord at all of them, sixteen full waves over the
    parameter range, comes out as a line (the fixture `sine16` of the tests
    had to avoid that). `ISurfaceImpl.Approximate` checks the middles of
    its 8 intervals in the same way; not tried.
- [x] `PositionOf` on a NURBS surface with creases (pieces that meet at an
  angle in knots of the multiplicity of the degree: a strip of degree 1
  through a polyline, cubic or rational pieces with corners, e.g. the
  surface a ruled surface between two polylines is written with to STEP)
  missed the point. Measured on strips 10 long with 5 to 50 pieces: points
  of the surface were found up to 0.04 away (0.23 on a strip of arcs), most
  often next to a crease; for points up to 0.3 off the surface the result
  was up to 2.5 further away than the closest point (10 to 30 % of the
  points). Found with the STEP test of `RuledSurface.MakeNurbsSurface`.
  Three causes in `ParallelepipedHull.PositionOf`: (1) of the positions
  found from the patches near the point, the one with the smallest residual
  of the Newton iteration was taken (the distance of the point from the
  normal there), not the closest one. In a concave crease a point has a
  foot point on both sides, both with a residual of about 0, so a point of
  one piece next to the crease was answered with its foot point on the
  other piece. (2) The iteration with the tangent plane steps across a
  crease, where the tangent plane jumps: it was thrown back and forth and
  given up. (3) A point beyond a convex crease has no foot point at all,
  its closest point is on the crease: no patch converged, and the fallback
  for points outside of the surface answered with a position on the border
  of the surface.
  Fixed for surfaces with creases only (`NurbsSurface.GetCreases`: knots of
  at least the multiplicity of the degree where the tangent really turns,
  by more than 1e-3; smooth joints of Bezier pieces are none, such surfaces
  and all others take the old path unchanged): `PositionOfWithCreases`
  searches the closest point with an iteration on the distance that stays
  inside the piece between the creases, continues on the other side of a
  crease only while the distance decreases there and ends on the crease
  when both sides send it there; the closest of the candidates is the
  result, and for a point off the surface the other pieces within that
  distance are tried too. A point beyond the border of the surface is
  handled as before. Now exact to 1e-8 in all fixtures, at the same or a
  shorter time per call (on the surface 4 to 7 us instead of 6 to 10, off
  the surface 30 to 75 us instead of 34 to 150). `NurbsSurfaceCreaseTests`.
  Cause (1) on smooth surfaces and the seam of periodic surfaces with
  creases: see the next entry.
- [x] `PositionOf` for a point off a smooth NURBS surface with more than one
  foot point nearby or a strong curvature (left by the entry above).
  Measured with `PositionOfClosestCandidateTests` (2000 points each, up to
  the given distance off the surface along the normal): a fold with a gap
  of 0.2 (points up to 0.15 off) 146 points with a result up to 0.105
  further away than the closest point, a fold with a gap of 0.05 (0.04
  off) 65 points, up to 0.66; a round tube of radius 1 (0.98 off, i.e. up
  to the axis and almost a radius outside) 191 points, up to 0.50; a cone
  51 points, up to 0.33. Points of the surface itself were always found.
  Three causes, only the first one was known:
  (1) The candidate with the smallest residual was taken, not the closest
  one (7 of the 146 points of the fold).
  (2) The closer side of a fold is often not among the candidates at all:
  the cubes are those the point is in or the first ones a growing box
  meets (120 of the 146).
  (3) The largest part, all points of the tube: the iteration with the
  tangent plane ignores the curvature. Its error shrinks per step by the
  factor distance / radius of curvature only; it is given up as "converges
  poorly" above 0.9 and diverges above 1. So a point further off than 0.9
  times the radius of curvature (closer to the axis of a tube than a tenth
  of its radius, or 0.9 radii outside of it, or in the bend of a fold) had
  no result from any cube, and the fallback of `ISurfaceImpl.PositionOf`
  for points beyond the border answered with a position somewhere.
  Fixed in `ParallelepipedHull.PositionOf`: of the converged candidates
  the closest one is taken (the residual decides only between positions of
  the same distance within `Precision.eps`, which is the same foot point
  found from several cubes, so those results are bitwise the same as
  before); for a point off the surface the cubes within the distance found
  which may hold a closer point (`ParEpi.DistanceEstimate`) are tried as
  well; and when no cube converges on a NURBS surface, the closest point is
  searched with the iteration on the distance of the surfaces with creases
  (`PositionOfWithCreases`, with the whole surface as a single piece),
  which estimates the curvature. That iteration now also continues across
  the seam of a periodic surface (first and last piece meet there like two
  pieces at a crease) and uses its curvature estimate down to 1 % of the
  first-order term (was 10 %: within a tenth of the radius around the axis
  of a tube it fell back to steps without curvature and did not arrive
  within its 200 steps). All fixtures: 0 misses. Time per call (us, before
  -> after): point of the surface 0.90 -> 0.91; 1e-4 off a tube 0.90 ->
  1.27, 0.01 off 1.02 -> 1.44, 0.1 off 1.97 -> 2.53 (the query for closer
  cubes, 0.4 to 0.6 us for every point further off than `Precision.eps`);
  up to 0.98 off the tube 17.4 -> 15.7; folds 7.8 -> 8.9 and 3.7 -> 4.4;
  surfaces with creases 2 to 9 us, within 10 % (one fixture 3.9 -> 4.7).
  Results on the fixtures with creases moved by up to 2e-9 in uv.
  Left: (a) no fixture shows a miss that the step across the seam cures:
  with it switched off the periodic fixtures (tube, cone, lens, prisms with
  the seam at a corner, on a side, in a concave corner) are found all the
  same, because a cube on the other side of the seam is among the
  candidates or is tried as a closer cube. (b) Cause (3) remains for
  surfaces that are not NURBS and use `ParallelepipedHull.PositionOf`
  (surfaces of revolution and extrusion of a curve, offset surfaces):
  there is no iteration on the distance for them. `ClosestPointAcrossCreases`
  needs only the point and the first derivatives, so it could serve every
  surface with finite bounds; not tried. (c) A point exactly on the axis of
  a tube has no closest point; within 2 % of the radius around the axis
  the position is exact to about 1e-8 in distance only.
- [x] `SurfaceExtension.ToNurbs` did not return for a full torus
  (`torus.ToNurbs(1e-4)`, radii 10 and 3, found by a test that timed out
  after two minutes). Three defects, none of them an exponential refinement:
  - A surface without a `Domain` has the empty rectangle
    (±`double.MaxValue`), and `ToNurbs` sampled it: `FixedV` set
    `Ellipse.StartParameter = double.MaxValue`, and the setter reduces the
    value by 2π in a loop, which does not change a value that large: an
    endless loop (the same for sphere, cylinder and cone; a
    `SurfaceOfRevolution` threw). `ToNurbs` now uses the natural bounds, one
    period for a periodic direction without bounds, and returns null when
    the surface has no bounds; the setter takes the remainder beyond 1000
    (values up to there are stored bit for bit as before) and throws an
    `ArgumentOutOfRangeException` for an infinite value.
  - With a domain, the number of points was the length of the border curves
    divided by the precision, i.e. the points were one precision apart:
    6·10^9 points for a patch of 1.3 × 1 in uv of the torus at 1e-4 (out of
    memory), 12 s and 1679 × 338 poles at 1e-2.
  - The domain is extended by 1 % of the period on each side, and an arc
    over more than a full turn is a short arc for `Ellipse`: a domain of a
    full period got 3 × 3 poles at precision 1 and a deviation of 6.5 (torus),
    4.7 (cylinder), 7.5 (surface of revolution), and still 6·10^7 points
    at 1e-4 (no result within a minute).
  `ToNurbs` now leaves the sampling to `ISurface.Approximate`, which refines
  until the deviation is below the precision: the full torus takes 50 ms at
  1e-4 (43 × 33 poles) and 0.3 s at 1e-6 (161 × 87 poles); the result has the
  uv system of the surface instead of 0..1 (`SurfaceToNurbsTests`). Nothing
  in the kernel calls `ToNurbs`; ShapeIt has the same method, called from a
  debug menu entry only.
- [ ] The DXF writer of ACadSharp needs gigabytes for nested blocks: a
  document with one line in block L7 and 10 INSERTs of the next level in
  each of L1 to L6 (10^6 lines when expanded) took 5.7 GB to write a file
  of 21 KB. Not investigated yet; it probably evaluates the nested inserts
  recursively. The DXF export of CADability uses this writer.
- [x] DXF files imported at the same time lost entities or failed.
  `ProjectTest.import_dxf_Z273_succeeds` found 32 instead of 33 objects in
  one of a dozen runs of all tests. ACadSharp keeps the DXF maps of entities
  and table entries in a static cache (`DxfMap`), and every `DxfReader`
  empties it in `Dispose` (`DxfReaderConfiguration.ClearCache`, on by
  default). `DxfMap.Create` adds its map and reads it back with a second
  lookup; when another reader is disposed in between it returns null, and
  the reader or writer that asked fails with a `NullReferenceException`. In
  the tables that ends the import, in the entities ACadSharp reports a
  broken entity and leaves it out. Reproduced with ACadSharp alone: 8
  threads reading `Z273.dxf` lose an entity or fail about once in 10000
  reads. The import now reads with `ClearCache = false` (`Import.NewDxfReader`)
  and traces the errors ACadSharp reports (`DxfParallelImportTests`; the
  reader of `BlockLayerTests` does the same).
- [ ] The same in ACadSharp itself: an application, or a test, that reads
  DXF with a `DxfReader` of its own and the default configuration still
  empties the cache under the import and the export of CADability
  (`DxfTextHeightTest`, `DxfShxFontTest` and `DxfDimensionTest` of
  `CADability.ImportTests` read that way). `DxfMap.Create` should return a
  copy of what `_cache.GetOrAdd` gives instead of looking the map up again;
  with that change the 8 threads read for three times 20 s without a
  failure, where there were about two in every 20 s before. To be done in
  the fork, then the submodule moves.
- [x] `StepAssemblyTests` and `StepRepresentationRelationshipTests` set the
  global setting "StepImport.Parallel" without `[DoNotParallelize]` (#691),
  and so did `StepUnitContextTests`. They are marked now. The "Collection
  was modified" seen once with an import running in a loop beside the tests
  does not come from them: "StepImport" is always among the global settings,
  and `SetValue` of "StepImport.Parallel" only changes its `BooleanProperty`
  (87000 projects created beside a thread that switched the setting all the
  time, without an error). What the tests really did wrong: a test with
  `parallel` true could run its import serially because another test had
  just set false, and the other way round; and none of them restored the
  setting. They kept the object `GetValue` returns, which is the
  `BooleanProperty` that `SetValue` changes in place, so "restoring" it
  wrote back the value just set, and the last test with `false` left the
  STEP import of all later tests in the process serial.
  `StepImportDeterminismTests` and `StepCyclicReferenceTest` (in
  `CADability.ImportTests`, which runs its tests one after the other) had
  the same restore. All of them keep the `bool` now, as `WithChoice` in
  `DxfDimensionTest` keeps the selection.
- [x] `Settings` is not safe against a change of a top level entry of
  `Settings.GlobalSettings` while another thread creates a `Project`: the
  constructor of `Project` enumerates the global settings
  (`IAttributeListContainer.ListCount`, `List`, `ListKeyName`), and every
  `SetValue` of a top level value (also overwriting an existing `int` or
  `string`, e.g. "MRUFileList") or `AddSetting`/`RemoveSetting` there changes
  the version of their `Hashtable`. A test thread setting a top level `int`
  beside `Project.CreateSimpleProject` in a loop fails after a few projects
  with "Collection was modified" (found while checking #691). No test does
  that; an application could, when its user interface changes a setting
  while a background task creates a project. #673 locked only the loading
  of the global settings. Fixed: every change of the entries of a
  `Settings` object and every enumeration of them holds one lock
  (`entriesSync`); reading a value by its name does without it, because
  `Hashtable` allows readers beside a single writer. No event is raised and
  no property object is changed under the lock. The constructor of
  `Project` takes the attribute lists with their keys in one step
  (`Settings.AttributeLists`): with `ListCount`, `List(i)` and
  `ListKeyName(i)` a setting added in between, which may reorder the
  table, could give it a list under the key of another one. `SetValue` of
  a dotted name adds missing sub settings only if no other thread did, so
  that two threads do not each make their own and lose the value of one.
  `SettingsThreadSafetyTests`.
- [ ] The DXF writer of ACadSharp writes every handle reference of XData,
  a layer reference (1003) included, as a database handle (1005), see
  `DxfSectionWriterBase.writeExtendedData`. The export therefore writes a
  layer name as the handle of the layer, which comes back as a handle, not
  as a name (#373 left this as it is). A database handle (1005) refers to
  the document the XData came from; ACadSharp writes 0 when no object of the
  exported document has it.
- [x] `dotnet build tests/CADability.Tests` and `dotnet test
  tests/CADability.Tests` (the folder, which means `CADability.Tests.slnx`)
  built Debug, although `Directory.Build.props` there makes Release the
  default of the tests (found 2026-12-20 with the build of the kernel twice
  at the same time). A solution build chooses its configuration before any
  project is evaluated, "Debug" whenever the solution has it, and passes it
  to the projects as a global property, so the default of
  `Directory.Build.props` (only when no configuration is set) never applied.
  `tests/CADability.Tests/Directory.Solution.props` sets the same default
  for the solution build; `-c Debug` still selects Debug. CI and the
  documented commands name the project file with `-c Release` and are not
  affected. Check: `dotnet msbuild tests/CADability.Tests
  -t:ValidateSolutionConfiguration -v:n` prints the configuration chosen.
- [x] The triangulation of a face depended on what had been triangulated
  before in the same process (seen while fixing `GetSimpleTriangulation`:
  with the test files in another order, the triangulations of
  `ChamferBug1.cdb.json` and `ChamferBug2.cdb.json` had other hashes).
  `Triangulation` limits the exchanges of diagonals to 10000 checks, against
  exchanges that never end, and counted them in a static field.
  `GetSimpleTriangles` (`Face.GetSimpleTriangulation`) never reset it: after
  10000 checks in the process, no face got a diagonal exchanged any more, a
  rectangle kept the other diagonal and curved faces kept the triangles of
  the ear clipping. `GetTriangles` (`Face.GetTriangulation`, the display)
  reset it only before the refinement, so its first round of exchanges
  worked with what the face before had left; and two threads triangulating
  at the same time shared the counter. Now the counter belongs to the
  `Triangulation` object: each face has the full limit, and its triangles
  are those it got as the first face of a process before. Checked with
  the 88 JSON files of the tests, each loaded and triangulated twice at
  1e-2, 1e-3 and 1e-4 of its size with both methods (17268 triangulations,
  hash over points, u/v and indices): all the same; before, 78 of 84
  (`GetSimpleTriangulation`) and 36 of 84 (`GetTriangulation`) of
  `ChamferBug1.cdb.json` differed already the second time
  (`TriangulationHistoryTests`). The two `HashSet<Edge>` the refinement
  iterates (`MakeDelaunay`, `Approximate`) hash by identity, but are
  enumerated in the order of insertion as long as nothing is added after a
  removal, which is the case; the test moves the identity hash codes
  between the runs to keep it that way.
  Boolean operations read triangles too (`BooleanOperation` calls
  `AssureTriangles`), and each face after the first of a process changes its
  first round of exchanges. Boolean sweep: 2235 OK and 97 LIMITATION as in
  `baseline.csv`, nothing fixed or broken; 798 volumes differ in the last
  digits (1e-14). Two spheres with the same centre and radii 1e-7 apart
  (below the precision, any result near 0 is OK): the difference that should
  be the thin shell (3.1e-5) was empty and the opposite one had a volume of
  -1.6e-5; now the first has 1.6e-5 and the opposite one is empty.
- [x] Loops that normalise an angle or a periodic parameter by adding or
  subtracting the period step by step (`while (u < umin) u += period;`) never
  end with `double.MaxValue` (the bounds of a surface without domain) or
  infinity and take hours with a value like 1e15. Found 2026-12-20 with the
  setter of `Ellipse.StartParameter` (fixed separately with `ToNurbs` of a
  torus). The whole kernel was searched for such loops. `Periodic`
  (`CADability/Periodic.cs`, internal) is called before the loops that a
  caller can reach with such values: `Near` reduces a value that is more
  than 1024 periods away with `Math.IEEERemainder` and returns everything
  else bit for bit, `Closest` does the same for the loops that search the
  closest period (they ended by themselves where the period is lost, and
  still leave the value alone there), `LimitInterval` replaces a range
  without end by one period for the loops that list every position in a
  range. Infinity, and a reference so large that a double does not resolve a
  period there, give NaN, with which the loops end at once. Changed:
  `NurbsSurface` (all evaluations, `Make3dCurve`, `GetProjectedCurve`),
  `SurfaceOfLinearExtrusion.PointAt`/`Derivative2At`, the `AdjustPeriodic`
  family of `SurfaceHelper`, `BoundingRect.ContainsPeriodic`,
  `ParallelepipedHull` (`AdjustPeriodic` of an intersection point),
  `GetTangentCurves` of cylinder, sphere and torus, `GetZMinMax` and
  `GetPlaneIntersection` of cylinder and cone,
  `ToroidalSurface.GetSelfIntersections`, `ShellExtensions.FilletArea`,
  `SineCurve2D` (throws for a range of more than 1e7 half periods) and the
  DXF export of an elliptical arc. Tests: `PeriodicNormalisationTests`.
  Left alone, because both operands are positions the surface computed
  itself or angles of `Math.Atan2`: `Face.SetPeriodicStartPoint`/`EndPoint`
  and `GetLineIntersection2D`, `InterpolatedDualSurfaceCurve.AdjustPeriodic`,
  `Edge.FindPeriodicPosition`, `ConicalSurface.ParameterMappingTo`,
  `CylindricalSurface.GetProjectedCurve`, `ShellExtensions.MakeOffsetFillet`,
  `RangeCounter`. Not periodic, but seen on the way and still open: loops
  whose step can be negative, zero or lost in the value: `HatchStyleLines`
  with a negative or tiny line distance, `Triangulation.InsertLengthEdge`
  (`d += maxDeflection / 1000`), `ShapeMiddleLine.GetMiddlePathAlt`
  (`maxpstep` of a curve of infinite length).
- [x] A face all the way around a ruled surface between two full circles
  (`Face.MakeFace(ruled, new BoundingRect(0, 0, 1, 1))`) was written to STEP
  and read back as no face at all ("face not imported"), unless the circles
  are coaxial in parallel planes (then the import recognizes a cone or a
  cylinder). Fixed in `claude/step-ruled-full-circle`, two causes:
  (1) The writer (`NurbsSurface`'s `IExportStep.Export`) wrote `u_closed` and
  `v_closed` from the periodic flags of the `NurbsSurface`, and the surface
  made for the export (`RuledSurface.MakeNurbsSurface`, also
  `ISurfaceImpl.Approximate` for surfaces without a STEP entity) is never
  flagged, so a closed surface went out with `.F.`. Now a clamped surface
  whose first and last row of poles coincide (weights up to a common factor)
  is written as closed (`NurbsSurface.IsClosedByPoles`).
  (2) The reader (`ImportStep.MakeNurbsSurface`) made the surface periodic
  only when the file said `.T.`, although the flags are for information
  only and may be `.U.`. `Face.MakeFacesFromStepAdvancedFace` removes the
  seam of the loop first; what remains are the two circles, which on a
  surface that is not periodic are open lines without area in the parameter
  space, and the face was dropped as empty. This hit every face with a seam
  on a closed B-spline surface that is not a cone, cylinder, sphere or torus
  and comes with `.F.` or `.U.`, from any system. Now the reader decides by
  the poles as well. `StepClosedNurbsFaceTests` (with
  `Files/Step/closed_bspline_face_seam.stp`: one vertex per circle and one
  seam edge used twice, `u_closed` = `.F.`). Arcs that are not closed and
  `Make3D.MakeRuledShell` (two half cones, written as conical surfaces)
  were not affected.
- [x] Left from the item above: `Face.MakeFace(ISurface, SimpleShape)` (and
  so `MakeFace(ISurface, BoundingRect)`) on a periodic surface over the
  whole period makes four independent edges with four vertices: the start
  and the end of each closed boundary curve are two vertices at the same
  point, and the seam is two edges on the same line instead of one edge
  used twice (no `PrimaryFace == SecondaryFace`). The STEP export wrote it
  like that (two `VERTEX_POINT`s 1e-14 apart, two `EDGE_CURVE`s on the same
  line). Solved in `claude/makeface-seam` in the export, not in `MakeFace`:
  a real seam edge was tried in `MakeFace` and is not safe. `Face.Area`
  takes `Curve2D(this)` of each outline edge, which is the same curve for
  both uses of a seam (area 0; its comment says seam edges "don't exist any
  more"), and the clone of such a face is not consistent; the kernel's rule
  is faces without seams, split at half the period (`Make3D`, the STEP
  import, `Shell.OrientAndSplit`). So the face stays as it is, and
  `ExportStep.FindSeams` (called by the shell for all its faces before the
  first vertex is written) finds the pairs of outline edges with only this
  face whose 2d curves are exactly one period apart and reversed and whose
  points coincide in space; `Edge` and `Vertex` write the second edge as the
  `EDGE_CURVE` of the first one in the opposite direction and the vertices
  at its ends as one `VERTEX_POINT`. A shell whose only open edges are such
  pairs is a `CLOSED_SHELL` (the whole sphere or torus as one face). Found
  on the way: the import did not read a face bounded by nothing but its
  seams, the whole sphere (the meridian used twice) or the whole torus (two circles used twice):
  "face not imported", before and after the change of the export. The loop
  is empty once the seams are removed, and that was taken for a sliver. Now
  `Face.FacesOfSurfaceBoundedBySeams` returns the surface in two (sphere)
  or four (torus) faces, if the removed edges were one `EDGE_CURVE` used in
  both directions (not two edges on the same curve), the seam of the
  sphere runs from pole to pole and those of the torus are closed. Tests:
  `MakeFaceSeamTests`. The other observation, `NurbsSurface.PositionOf` on
  the half that does not contain the point being 0.03 to 0.07 off: not a
  bug of the half faces, but what `PositionOf` does for a point outside the
  `Domain` of a surface. `ISurfaceImpl.HullExtent` builds the hull of a
  `NurbsSurface` for its domain only, so on the other half either nothing
  converges and the fallback of `ISurfaceImpl.PositionOf` extrapolates with
  the tangential plane from the nearest bound of the surface (the seam:
  50 * (2 * pi * 0.009)^2 / 2 = 0.08, the 0.03 to 0.07 seen; up to 0.3 on
  the hyperboloid), or the hull finds a foot point inside its own half (19
  away across the waist of the hyperboloid between the rotated circles,
  and that position is inside the face). The half which contains the point
  is exact, also at the seam. Documented at `ISurface.PositionOf`;
  `a_point_is_found_on_the_half_which_contains_it_and_only_there` pins that
  exactly one half has the point when the distance is checked. Left open,
  as a design decision and not started: an exact answer outside the domain
  would need a second hull over the natural bounds (built when the first
  one fails, which costs time and memory for every surface that is asked
  for a point off its face), or callers which never ask outside the domain.
  Also left: `Make3D.SewFacesAndShells` does connect the two edges on the
  seam of such a face into one seam edge (`PrimaryFace == SecondaryFace`),
  the kind of edge `Face.Area` and `Face.Clone` do not support; and with a
  disc of `Border.MakeCircle` (two arcs) against the full circle of the
  face it leaves one of the arcs open. `Solid.Subtract` of a solid made
  from that shell threw an `EllipseException` in `Shell.RecalcEdges`.
- [x] Left from the item above: `Make3D.SewFaces` (and `SewFacesAndShells`)
  with a face all the way around a cylinder and discs of
  `Border.MakeCircle`. Three faults, solved in `claude/sew-disc`. (1) A
  closed edge starts and ends in one vertex, and
  `Vertex.ConnectingEdges(v, v)` is every edge at that vertex: `SewFaces`
  took an arc of the disc which starts there for an edge between "the same
  two vertices", the test of the middle point passed (the arc is a part of
  the circle), the arc replaced the full circle, and `Face.ReplaceEdge`
  merged the vertex at the far end of the arc into the one at its start,
  20 away. The shell was not consistent, the other arc stayed open, and
  `Shell.RecalcEdges` threw the `EllipseException` where it had to move the
  end of an arc onto its start: the exception came from this broken edge,
  not from valid input, and `RecalcEdges` is unchanged. Now a closed edge
  is only connected to a closed edge. (2) Edges were only connected one to
  one: with the disc turned, so that none of its vertices is where the
  circle starts, nothing was connected at all (three shells). Now the edges
  which are still open after the first pass are split at the vertices of
  open edges of other faces that lie on them (`SplitOpenEdgesAtVertices`,
  with `Edge.Split`) and connected in a second pass; this is general (a
  long line against two short ones) and costs nothing for a set of faces
  that closes in the first pass. (3) The two edges where the face meets
  itself became one seam edge (`PrimaryFace == SecondaryFace`), with an
  `Area` of 0 and one uv position for a vertex that has two. Decided:
  split, not two edges (two edges leave the shell open): `SewFaces`
  replaces such a face by its halves (`Face.SplitAllAround`, found with
  `ExportStep.IsSeamPair`, split at the middle of the period like
  `SplitPeriodicFace`; four faces for the whole torus) with the attributes
  of the face, so the face that was given is not in the shell. Faces whose
  seam is not exactly one period apart in 2d are sewn as before. Tests:
  `SewDiscTests` (cylinder with discs turned by five angles, cone, whole
  torus and sphere, two cylinders turned against each other, booleans,
  plate with two walls).
- [x] The loops with a step that can be negative, zero or lost in the value
  (left open by the entry above) and what else of that kind was found on
  2026-12-20. `HatchStyleLines.GenerateContent` never returned with a
  negative `LineDistance` and filled the memory with a tiny one (a distance
  of 0 or NaN drew nothing already); `HatchStyleContour.GenerateContent`
  never returned in the mode `Parallel` with a distance <= 0, which is what
  the public constructor leaves, threw an `OverflowException` in
  `RoundSpiral` and recursed until the stack overflowed in `ContourSpiral`.
  Both draw nothing now without a positive distance, and nothing when the
  hatch would need more than `HatchStyle.MaxLines` (1e6, all directions of
  `Number` together) lines or `MaxContours` (1e5) contours, counted before
  anything is made; ordinary hatches are generated by the unchanged loops.
  The DXF import passes `Math.Abs` of the pattern offset and the hatch
  dialog whatever is typed, so both are covered by the check in the styles.
  `NurbsSurface.Make3dCurve` of a line of constant v: the second
  `while (xm > ...)` was meant to be `while (xm < uKnots[0]) xm += UPeriod`
  as in the branch for constant u; a line one or more periods below the
  knots returned the whole closed curve instead of the arc (not a hang).
  `Face.Contains(ref GeoPoint2D, bool)` reduced the point with a cast to
  int, which is int.MinValue beyond 2^31 periods, and then walked back
  period by period (forever from -1e300 or -infinity): `Math.Truncate`
  now, the same value for everything a cast can hold.
  `Triangulation.InsertLengthEdge` belongs to `ApproximateAlt`, which
  nothing calls; its loop now goes to the next number when the step is
  lost. `ShapeMiddleLine.GetMiddlePathAlt` gives up with a step below 1e-6
  (not reachable with a shape that has an extent). Tests:
  `EndlessLoopTests`. Checked and left alone: the grid of `ModelView`
  (already guards a distance of 0 and doubles it to at most 200 lines), line
  patterns (handed to GDI or OpenGL as they are), `EncodedImage` and
  `TrueTypeFont` (the position always advances). Still open: the recursion
  of `HatchStyleContour.GenerateBorderLists` is as deep as there are
  contours, so `ContourSpiral` with some thousand contours can still
  overflow the stack. (Done, see the next entry.)
- [x] The recursion of `HatchStyleContour.GenerateBorderLists` (left open by
  the entry above). The modes `ContourSpiral` and `ContourSpiralClosed`
  collected their contours with a method that called itself for every
  contour; a stack overflow ends the process and cannot be caught. A thread
  with a stack of 256 KB survived the 500 contours of a square of 100 with a
  distance of 0.1 and not the 1000 of a distance of 0.05, so the 1 MB of a
  main thread on Windows is good for 2000 to 4000 contours, far below
  `MaxContours` (1e5). It is a loop with a stack of the parts still to do
  now, and returns the same lists in the same order: the outline and each
  hole continue their list as long as shrinking leaves one shape with the
  same number of holes, and the parts a shape falls apart into follow in the
  order of `Shrink`. The loop also ends after `MaxContours` steps, should a
  shape ever fail to get smaller. `Parallel` and `RoundSpiral` never
  recursed. Removed with it: `GenerateTree`, `TreeToLists`,
  `MakeSpiral(BorderTree)` and the class `BorderTree`, which nothing called
  and which recursed the same way, and a container for the debugger in
  `MakeSpiral` that copied all curves collected so far for each contour (a
  Debug build took 105 s for 1250 contours, now 18 s for 5000). Tests: `HatchStyleContourTests`
  (`ManyContoursNeedNoDeepStack` on a thread with 256 KB: 5000 contours of a
  square in the spiral modes ended the test host before;
  `OrdinaryHatchIsGeneratedAsBefore`: number, length and order of the curves
  of 112 hatches of seven shapes in all modes as recorded with the
  recursion).
- [x] A contour spiral around a hole was slow: the rectangle 100 x 60 with a
  hole of 20 x 20 took 6 s with a distance of 0.05 (500 contours) and 60 s
  with 0.02 (1250 contours), more than quadratic, while a square without a
  hole takes 3 s for 5000 contours. Cause: `Border.GetParallel` extends the
  two parallels at a convex corner by a line each up to the point where
  they meet (`InsertParallelConnection`), and these lines stay segments of
  their own. Every corner of a growing hole is such a corner (and every
  inward corner of an outline, as in an L), so the next parallel was made of
  three lines for each side and added two more: the hole gained eight
  segments with every contour, the 200th contour was the parallel of a
  border with 1600 segments, and `GetParallel` takes about quadratic time
  in the number of segments. `MakeSpiral` joined the pieces
  (`Border.Reduce`), but only after all contours were made. Now
  `HatchStyleContour` makes each contour from a copy of the one before in
  which the segments that continue each other are joined (`JoinSegments`,
  the first and the last are not joined, so the border keeps its starting
  point); the same in the mode `Parallel`, which had the same growth (5.4 s
  for a distance of 0.05, and 232692 lines in the 798 contours; now 0.17 s
  and 3391 lines). Measured (Release, .NET 10, Linux, whole
  `GenerateContent`): spiral around the hole 0.2 / 0.1 / 0.05 / 0.02 / 0.01:
  0.70 / 1.6 / 6.4 / 60 / - s before, 0.17 / 0.24 / 0.46 / 0.83 / 1.4 s now.
  `SimpleShape.Shrink` and `Border.GetParallel` are unchanged, so nothing
  else is affected.
  What changed in the result, compared for 6 shapes, 8 distances and all
  modes: in the mode `Parallel` each side of a contour is one line instead
  of its pieces, and a closed contour may start at another corner. A spiral
  may start at another corner of the innermost contour too (`MakeSpiral`
  takes the first of the equally good ones), in 168 of 576 cases. And
  contours that were lost before are there now: of the rectangle with a
  square and a round hole (`two holes` of the tests) the contours 16 and
  more away from the border were missing or too short (distance 1: 100.4
  instead of 133.8 at 16, 25.4 instead of 33.8 at 17; checked against the
  lines of equal distance counted on a grid), in no case the other way
  round. Tests: `HatchStyleContourTests`
  (`ContoursAroundAHoleDoNotGainSegments` and
  `ParallelContoursAroundAHoleDoNotGainSegments` count the segments instead
  of measuring time: at most 13 and 5 where there were 316;
  `InnermostContoursAreNotLost`; ten of the 112 lines of
  `OrdinaryHatchIsGeneratedAsBefore` recorded anew, see there).
  Left then, done now (next entry): `Border.GetParallel` itself returned
  the extensions as separate segments.
- [x] `Border.GetParallel` returned the extensions at a corner as segments
  of their own, so whoever called it or `SimpleShape.Shrink` / `Expand` in
  a loop got borders that grew with every step (left over from the entry
  above, where `HatchStyleContour` worked around it). Now
  `InsertParallelConnection` moves the end of a line instead of adding a
  line; only a curve that is not a line (an arc) gets a line as extension,
  as before, and that only once: the next parallel moves it. Where a
  closed border closes, the extension of its first segment stays a line of
  its own, so the parallel starts at the same point as before (a square
  has five lines, not four; the fifth does not multiply).
  Measured (Release, .NET 10, Linux), a square of 20 made 200 times the
  parallel of itself at 0.05: 12, 20, 28 ... 1604 segments and 1.5 s
  before, 5 segments and 0.02 s now. The rectangle 100 x 60 with the hole
  of 20 x 20, `Shrink(0.05)` 199 times until the hole meets the outline:
  hole with up to 1596 segments and 1.6 s before, outline and hole
  together 9 segments and 0.04 s now.
  Callers looked at: `SimpleShape.Shrink` / `Expand` (and through them
  `CompoundShape.Shrink` / `Expand`, `HatchStyleLines` with a margin,
  `HatchStyleContour`, `SplitShellWithCurves`), `Border.MakeLongHole`,
  `ConstructAequidist`. None of them looks at the extensions; only
  `HatchStyleContour.FindSegmentIndex` reads the `UserData` of a segment,
  and an extended line is the parallel itself, which carries the index of
  its side (the extension line of an arc still names the arc). The
  geometry is the same in all of them, with fewer segments.
  `HatchStyleContour.JoinSegments` stays: without it the result is the
  same curves (896 hatches compared: 7 shapes, 8 distances, all modes),
  but in 54 of them contours keep pieces that come from elsewhere, a side
  with the start of the border in it or an outline put together by
  `Shrink` (a rectangle of 6 lines instead of 4, not growing).
  The connecting of the pieces of a parallel (`GetParallel`, "the longest
  first") sorted all pieces anew for each connection, by `Border.Length`,
  which sums up the segments at each comparison, and with a sort that
  leaves equally long pieces in any order. The first piece is where the
  parallel starts, and equally long pieces are the rule (the opposite
  sides of a rectangle), so the last bits of their lengths decided at
  which corner a parallel started: of 300 squares at random places 288
  started at the lower left corner and 12 at the upper left. Now the
  length is kept with the piece, and of equally long pieces (closer than
  the precision of the parallel) the first along the border comes first
  (`BorderInQuadTree.SortLongestFirst`). A saw with 800 teeth (1604
  segments): 1.2 s and 0.6 s (outwards, inwards) before, 0.25 s now.
  What changed in the hatches, 896 compared with the state before: no
  curve is missing or added and all have the same length; in 22 only the
  number of segments differs (the first contour around a hole in the hole
  mode `both`: 5 lines instead of 12); in 104 a contour or a spiral starts
  at another corner (58 by the corners alone, where the old sort came to
  another order with the other pieces, the rest by the new order).
  Tests: `BorderParallelCornersTests` (13 of its 14 cases failed before;
  `ParallelsOfRectanglesStartAtTheSameCorner` passed for the wide
  rectangles, by chance); six lines of
  `HatchStyleContourTests.OrdinaryHatchIsGeneratedAsBefore` recorded
  anew, explained there.
  Left: `GetParallel` is still quadratic in the number of segments of a
  real border, with small factors (2000 segments: about 1 s):
  `Path2D.GetSelfIntersections` and the intersection of the raw parallels
  test every pair, and the pieces are sorted for each connection. The
  parallel of an open border is cut at the distance from both of its ends
  (where the circles around the ends cross it), so a line there is in two
  pieces; these do not multiply either.

- [x] `HatchStyleContour.GenerateContent` threw an
  `IndexOutOfRangeException` for some shapes in the spiral modes
  (`Path2D.StartPoint` of a path without segments, from `MakeSpiral`): a
  circle of radius 45 around (50, 50) with a slot from (35, 45) to (60, 55)
  of radius 6 made by `Border.MakeLongHole(new Line2D(...), 6)` and a
  square hole (60..70, 25..35), `ContourSpiral` or `ContourSpiralClosed`,
  `circumscribe` or `both`, `CounterClock` different from `Inbound`,
  distance 0.2, 1.3 or 3. The cause was not the loop that removes the first
  segments in the slot around the connection, as first noted here, but the
  line before it: `MakeSpiral` lets each contour start where the connection
  from the inner contour meets it, by splitting its path there and putting
  the second part first. `Path2D.Split` returns one path for a position of
  exactly 0 or 1, but for a position within 1e-6 of a segment of the start
  or the end it returns two, one of them without segments (`TrimOff`
  leaves out so short a piece), and `new Path2D(...)` of the two reads the
  start point of the empty one. The position was that close to the start
  when the connection met the contour in the point where its border
  starts. Such a contour already starts where
  it should; `MakeSpiral` takes it as it is now (`StartAt`), and does the
  same for the outermost contour at a position of exactly 0 or 1, where
  this start of the spiral was given up before ("cannot split"). The loop
  that removes the segments in the slot keeps the last segment now; no case
  was found in which it removed all (a contour would have to lie within
  one distance of the connection as a whole), so this is a precaution
  without a test. Tests: `HatchStyleContourTests.SpiralAroundASlotIsComplete`
  (the shape with the slot made in three ways, both spiral modes, all hole
  modes, both directions, four distances: 504 cases, 40 of which threw).
  It also checks that the hatch is complete: no curve closer to the
  border than the first distance, no point of the shape further than 1.2
  distances from a curve (measured at most 0.94), total length 0.9 to 1.2
  times that of the parallel contours (measured 1.005 to 1.055 with the
  holes circumscribed). `OrdinaryHatchIsGeneratedAsBefore` is unchanged.
  Left: `Path2D.Split(double)` itself still returns a path without
  segments for such a position (and `Path2D.Trim` for a short interval);
  other callers that use both parts have the same problem. Not changed
  here, because every caller of `ICurve2D.Split` would have to be checked
  for what it does with one part instead of two.

- [x] `PositionOf` of a spline was only as precise as `Precision.eps`: a point
  on a `BSpline` through a sine wave (10 long) came back up to 1e-6 away
  from itself, and on a spline of the size 0.01 the result was off by 1e-4
  of the size. Found with `RuledSurfaceBoundaryEdgeTests`, which needed a
  tolerance of 2e-6. The search in a piece of the tetrahedron hull
  (`TetraederHull.FindClosestPoint`, also behind `GeneralCurve.PositionOf`
  and `InterpolatedDualSurfaceCurve`) stopped as soon as the distance was
  below `Precision.eps`; it runs until the parameter stands still now, for a
  spline with the real Newton step (second derivative), which also finds
  the foot of a point on the convex side of a bend tighter than its
  distance, where the step to the foot on the tangent swings up.
  `BSpline.TryPointDeriv2At` keeps the control points of the second
  derivative, so the speed is the same or better
  (`BSplinePositionOfPrecisionTests`). Left: curves other than `BSpline`
  still step to the foot on the tangent and can miss the foot in such a
  bend (their second derivative is a difference quotient that costs three
  more evaluations); `BSpline2D.PositionOf` and the other curves with their
  own `PositionOf` were not measured.

- [x] `StringTable` wrote a file in a Debug build (2026-12-20): `C:\Temp\MissingString.txt` was deleted when the
  class was initialised, and every string id without a text was appended to it. A library does not write to a fixed
  path (on Linux it created a file with the literal name `C:\Temp\MissingString.txt` in the working directory), and
  neither the file nor the `HashSet` in front of it was made for two threads: tests running in parallel in Debug
  failed now and then with `IOException: The process cannot access the file` or a corrupted `HashSet`
  (`ConstructActionInputTests`, which asks for the made-up ids `Test.First` and `Test.Copy` on purpose; no string was
  missing in the tables). Now a Debug build keeps the ids in a `ConcurrentDictionary`, reports each once with
  `Debug.WriteLine`, and offers them as `StringTable.MissingStringIds` and, as entries to paste into a string table,
  `StringTable.MissingStringsTemplate` (both internal, look at them in the debugger). A Release build is unchanged.
  Also removed: `JsonSerialize.DebugRead`/`DebugWrite` (Debug builds only, never called), which read and wrote
  `C:\Temp\json.json`. Nothing else in the kernel, CADability.Forms or CADability.Printing.Gdi writes to a fixed
  path; the two such lines that were commented out (`PaintToOpenGL.cs`, `PrintToGDI.cs`) are deleted. Tests:
  `StringTableMissingStringTests`.

## ShapeIt fork: changes not yet ported

The kernel in the ShapeIt repository (FriendsOfCADability/ShapeIt, branch
`develop`) was compared with master on 2026-11-04 (ShapeIt 3319b34, master
ad7062c4). The small fixes up to then are ported in
`claude/shapeit-port-geometry-fixes`. Left for later:

- [x] Worth porting with some adaptation, done in
  `claude/shapeit-port-curves`: typed lists and arrays when reading JSON
  (a4adab2), and the touching points of `GeneralCurve2D.Intersect`
  (8a54652). Of 8a54652 only the 2d part: the end points of an edge added
  in `Face.IntersectAndPosition` broke two cases of the boolean sweep (a
  sphere touching the bottom of a box from inside). The inflection points
  of `BSpline2D` as polynomial roots (9d8fcd0) are not needed: master's
  scan passes all tests of ShapeIt and takes 17 to 106 us per curve; the
  tests are taken over. Snapping curve/surface intersections to the curve
  ends (fbdad96) does not apply: it makes a snapping safer that only
  ShapeIt's rewritten `Surface.Intersect` does. The feature names of faces
  survive cloning and saving, but a clone shared the sets with the original
  (fixed).
- [ ] Larger self-contained parts: the formula evaluator of `FormulaInput.cs`
  for length, angle and point properties, `BVH`, `StlSurfaceReconstruction`
  (analytic surfaces from STL). They only need ShapeIt's `BoundingBox`
  struct. (`Shell.PushPull` is not self-contained, see below.)
- [x] Fillets, chamfers and hollow solids, decided on 2026-12-12 to port
  (see the policy in `CLAUDE.md` and the measurements of 2026-12-12 below):
  `BlendEdges`, `RoundEdges`, `ChamferEdges`, `PipeContactCurve`,
  `SweptCircleSurface`, `Shell.PushPull` and `MakeHollow`. They depend on
  ShapeIt's `ISurface.Domain`, `ParallelepipedHull`, `Surfaces`, the
  `SurfaceIntersection*` solvers and its rewritten `BooleanOperation` (the
  fillets pass hints for it in the user data of the tool shells), about
  25,000 lines. `BooleanOperation` comes along as the engine of these
  operations only; `Solid.Subtract`, `Intersect` and `Unite` stay on master's
  `BRepOperation`, which is better and faster in the boolean sweep.
  `CDTriangulation` is not part of it, see the ruled faces above.
  Done: merged with the ShapeIt kernel (#595, branch `claude/shapeit-fillets`,
  see "Merge of the ShapeIt kernel" below), with their UI in
  `claude/ui-modelling-functions`, and released in 1.10.0. Since 2.0
  `BooleanOperation` is also the engine of `Solid.Subtract`, `Intersect` and
  `Unite`; `BRepOperation` is gone (see the 2.0 section).

Compared again on 2026-11-17 with ShapeIt 282ea58 (27 commits since
3319b34, master 77d8d5f6):

- [x] Ported: saving a project with objects of a type that was unknown when
  it was read (a8d3261; master threw an InvalidCastException, and the type
  properties were written twice, so the fix goes further than ShapeIt's: one
  type index per original type name), a `SerializableHashSetString` without
  strings, and `Ellipse.SameGeometry` comparing two arcs by their points
  instead of their centers (the `Ellipse.cs` part of c6c3df9).
- [ ] Worth porting once a test case shows that they help: the
  parallelepipeds of NURBS patches enclosing the Bézier control points
  (0c87d51; master's `BoxedSurfaceEx.calcParallelEpiped` has the same
  estimate from corners and borders), and `PositionOfNormal` with a Newton
  iteration together with `PlaneSurface.GetExtremePositions` no longer
  discarding the positions it found (74aa94b; in master `PositionOfNormal`
  is an empty stub, and `GetExtremePositions` breaks out and returns -1).
  The extra side-of-chord test of `GeneralCurve2D.MakeTriangulation`
  (b42c9ca) is optional: master's inflection scan already separates two
  inflections in one interval in most cases.
- [ ] Depend on the rewritten kernel: tracing inner intersections as closed
  loops (2c31ab7), reusing known intersection curves (57d257b), the
  `OverlapsOutline` test of c6c3df9, ec50238, 0ab10f7, 78126c9, 890a257,
  the fillet checks (8469f08) and `random()` in the formula evaluator
  (3b8c418).
- Not needed: the touching-faces special case of the difference (c36812e,
  501e0c9; master gives the right result in all cases tried) and
  `Curves2D.IsLinear` (269f03c, only used by ShapeIt's seeds).
- [x] Found while comparing: a solid of `Make3D.Rotate` with a BSpline
  profile (`SurfaceOfRevolution`) gives wrong results as the first operand
  of `Solid.Subtract` and `Solid.Intersect` with a box: cut in half by a
  box above z = 5, the difference is empty and the intersection is the
  whole solid. ShapeIt gives the right volumes, except where the cut is a
  closed loop inside the face, which both kernels miss. Cylinders, cones
  and tori made the same way are fine. Wrong since at least 1.0.18. Still
  wrong after the `SurfaceOfRevolution` fixes of 1.8.4 (checked on
  2026-11-23 with a BSpline profile from r = 10 to 12, cut at z = 5).
  Fixed in 1.9.3: `Make3D.Rotate` reverses the faces once, and
  `SurfaceOfRevolution.ReverseOrientation` maps u to -u, so the faces lie
  at u from -2π to 0. The surface kept its used area from before the
  reversal (0 to 2π), and `Clone`, which the boolean operation applies to
  both shells, dropped it. The plane, curve and surface intersections that
  run on the `BoxedSurfaceEx` (built over the used area, or over the
  natural bounds 0 to 2π without one) then found nothing on these faces.
  As the second operand of a difference, or in a union, the solid is
  reversed once more, back to 0 to 2π, which is why those were right.
  Now `Clone` keeps the used area, as the other surfaces do, and
  `ReverseOrientation` moves it along. With it the closed loop inside the
  face is right in master too. `RevolvedBSplineBooleanTests` (7 boxes,
  all four operations, a JSON round trip) and a sweep variant
  `revolved-bspline-box` (22 of 44 cases failed before).
  Also fixed in 1.9.3: `Clone` built the surface from the curve, so a v
  range that is not the parameter range of the curve (a surface converted
  from the old 2d representation) was lost in the clone; `PositionOf`, the
  natural bounds, `VPeriod`, the safe parameter steps and the v
  singularities took the parameter of the curve for v as well
  (`SurfaceOfRevolutionCloneTests`). Left: the used area of other surfaces
  is not moved by `Face.ReverseOrientation` (harmless for them so far,
  their intersections with planes do not use the `BoxedSurfaceEx`;
  ShapeIt's kernel moves the `Domain` there for all surfaces).
- [x] Found while checking the file compatibility of the ShapeIt merge
  (2026-12-12): reading a `SurfaceOfRevolution` left its v range empty
  (0 to 0), because neither the JSON nor the binary format contained it and
  the reader did not take it from the curve. Since 1.8.4 the surface maps v
  through that range, so a solid of `Make3D.Rotate` with a BSpline profile
  came back with the volume 942.35 instead of 3529.23 and computing with it
  took minutes. Fixed in 1.9.3: the reader takes the range from the curve
  when the file has none, and the range is written as well
  (`SurfaceOfRevolutionSerializationTests`).

Compared again on 2026-11-23 with ShapeIt 570d479 (master 29b4c21 plus
#565), ported in 1.8.4:

- [x] `SurfaceOfRevolution` (888e54c): `Orientation` threw a
  NullReferenceException and `Intersect` did so for a planar curve in a plane
  through the axis (both fell through into the old 2d implementation);
  `SameGeometry` missed reversed curves, a reversed axis and copies rotated
  about the axis; a `Path` profile had wrong derivatives and `PositionOf`,
  because v was mapped with `ParameterToPosition`. Together with it
  `Path.TryPointDeriv2At`, the mixed derivative of `RuledSurface`, the
  orientation of open shells in `Make3D.SewFaces` (58207c9) and
  `ConicalSurface.SameGeometry` for a reversed or scaled cone (5dbdbe1).
- Not ported: the undo copy left out of `Shell.CombineConnectedFaces`
  (a071124), no measurable gain in master's booleans (0.3 ms per clone,
  16 ms per operation). The hash of the long keys of `CDTriangulation`
  (9de7ec9) has the same pattern in master's `PolygonRegion`, which is not
  used. The extreme positions of `PlaneSurface` stay as described above.

Compared again on 2026-12-07 with ShapeIt 9036b1e (34 commits since
570d479, master 85a40e6). Nothing of it is a speed improvement for master.

- [x] Port now, small and verified: `BSpline` kept stale cached data (52937f9
  and the `MakeNurbsHelper` part of a5f9fd3). In master `Trim` keeps the old
  extent, hull, approximation and extrema, `Modify`/`Reverse` keep the old
  explicit polynomial form, `GetExplicitPCurve3D` returns null for a fresh
  spline, `MakeNurbsHelper` can evaluate a stale `nurbs2d` of the old plane,
  and `FromNurbs` calls `nurbs3d.InitDeriv1()` in the `nubs2d` branch.
  ShapeIt's `BSplineCacheTests` (4 tests) all fail on master and pass with
  the fix; the whole suite stays green (995 passed). Done in
  `claude/shapeit-port-step-fixes` (4f2f7f0).
- [x] Port now, small: STEP import faces of `Face.MakeFacesFromStepAdvancedFace`
  share the code with ShapeIt: the seam rotation of real spheres (9e25609),
  the orientation of the rotated sphere and the choice of the pole of a
  single open loop (`RotatedSphere`, area relative to the pole line, from
  6222fb6), no canonical form when an edge curve is far off the surface and
  reconnecting the 2d curves of reversed periodic loops (08e317b). Needs the
  test files of these commits. Done in `claude/shapeit-port-step-fixes`
  (3cb08da) with `MoveSeamAway` of 08e317b in master's `GetCanonicalForm`,
  ShapeIt's `StepFaceTests` and a test of the seam of the canonical form
  (sphere and cone; master's torus fit throws for a quarter torus before the
  seam is moved).
- [x] Port with adaptation: the STEP export of a solid with a surface that
  does not implement `IExportStep` throws a NullReferenceException in
  `Face.IExportStep.Export` (reproduced with `Make3D.MakeHelicalSolid`, i.e.
  a screw thread from `Constr3DScrewPath`; also `GeneralSweptCurve`,
  `NonPeriodicSurface` and the `*SurfaceNP` classes). 4c8ca2f exports such
  curves and surfaces as approximating BSplines/NURBS (`ISurfaceImpl.Approximate`
  is still `NotImplementedException` in master). Together with it the
  escaping of names in the export (`ExportStep.StepString` from dc50dbd):
  master writes names unescaped, an apostrophe breaks the file. Done in
  `claude/shapeit-port-step-fixes` (e79f7bc). Deviation: master has no
  `ISurface.Domain`, so a face approximates its surface over the extent of
  its 2d area (`ISurfaceImpl.ExportApproximation`), a surface exported on its
  own over its natural bounds. Edges already wrote such curves as BSplines
  through `ExportStep.WriteCurve`. Strings are decoded on import
  (`ImportStep.DecodeString`).
- [x] Port with adaptation: assembly placement per occurrence (92a68c9,
  `OccurrenceTransformation`) instead of the global setting
  `StepImport.Transformation`, which is only right for one group of
  exporters (SolidWorks writes the parent first, Inventor, Creo, CATIA the
  child first); `CARTESIAN_TRANSFORMATION_OPERATOR_3D` (7c71046, master
  places such occurrences at the identity); one failing item no longer
  aborts the import (392c7c0). The units part of 10afa3d is done in master
  (#574, #581) and must not be taken twice. Done in
  `claude/shapeit-port-step-fixes` (41af6de, 39d1215, 0719fca), with
  `GetContextLengthFactor` for the placements and `ReportProblem` for the
  problems. Not taken over: the tests of the product structure (shared
  contexts, root block, occurrence names) and those of mapped items in other
  units than the outer representation (`box_mapped_inch`,
  `box_mapped_outer_m`, `box_mapped_cto_scaled`); a millimetre variant of the
  last one is added.
- [x] Found while porting: master imported a mapped item at a wrong place or
  size when the mapped representation or the representation with the
  `MAPPED_ITEM` is not in millimetres (ShapeIt's `box_mapped_inch.stp`,
  `box_mapped_outer_m.stp` and `box_mapped_cto_scaled.stp` failed; the latter
  gave x from -6.06 instead of 90): the placements of the mapping were fitted
  in the units of the file without conversion. Solved in master's way, not
  with ShapeIt's units rework (10afa3d, `InitUnits`): master has its own unit
  handling since #574 and #581 (`LengthUnitInMillimetres`,
  `GetContextLengthFactor`, a context per thread). The mapping origin is now
  converted with the length unit of the mapped representation, the mapping
  target with that of the representation that has the mapped item in its items
  (`RepresentationOfMappedItem`); `FitPlacements` has ShapeIt's name and
  signature and also serves `OccurrenceTransformation`. Found with it and
  fixed: after a mapped item the import went on with the units of the mapped
  representation (left open in #581), so geometry following it in the same
  representation was scaled by the wrong unit (`box_mapped_nested_units.stp`).
  Still open, part of the product structure below: geometry beside a mapped
  item in the representation of the product is not in the result when the file
  has mapped items (only the root mapped items are returned).
- [ ] Wait: the rewrite of `NurbsSurface.Init`/`GetCanonicalForm` (6222fb6,
  master still widens the precision to 1e-3 of the size), the exact clamping
  of unclamped closed NURBS surfaces (8b65733, master trims to one period
  since #578), the product structure of the import (fd8c81c, 9f8a724) and
  the single-part export (dc50dbd). Large, overlapping with master's own
  STEP fixes; worth it only with a STEP corpus comparison.
- [x] The offset of the inner part of a spindle torus
  (`ToroidalSurface.GetOffsetSurface`, 727d583): came with the merge of the
  ShapeIt kernel, whose `ToroidalSurface` has the face domain. The BRep case
  OffsetBug2 runs with every test run (checked 2026-12-21).
- Not needed: trimming closed circles across the start point (04fd6c2,
  master's `Ellipse.Trim` already runs in curve direction), the
  `RuledSurface` plane intersection (a5f9fd3, master already uses `SameDirection`
  in `ConstantVPlaneIntersection`; only the check that the plane is inside the v range is
  missing), picking hidden feature axes (c9a4615, master hides them with
  `IsVisible`), the fillet and chamfer changes (bbcf5cf, a0ceb51), the
  feature axis and `PositionAction` UI (617fa71 to 6505eff), the version
  block in JSON files (7aa8def) and the Avalonia changes (75062cc, 9036b1e).

Compared again on 2026-12-12: ShapeIt `develop` is still at 9036b1e, so
there are no new commits. PR #5 (Avalonia UI, last commit 2026-02-23) does not
touch the kernel. Branch `ccr-74c1ab40-ufp3n3` (22fdd78, arc lengths) is a
port from master to ShapeIt. Two measurements were made to decide on the
larger parts, both with ShapeIt 9036b1e against master d319e02:

- Boolean sweep (`tests/CADability.BooleanSweep`, Release, 4 cores) with
  ShapeIt's kernel in place of master's: 659 OK, 37 VOLUME, 22 EMPTY,
  30 LIMITATION in 159 s. Master gives 713 OK and 35 LIMITATION in 83 s.
  ShapeIt fails even at the offset 2.5e-3, which is not near-coincident
  (`long-bar-box`, `cylinder-cylinder/crossing-radius-5+d`,
  `fillet-bar-box`). It fixes 13 of master's limitations: subtracting a
  cylinder or sphere that touches the bottom of a box from inside
  (`*/inside-on-the-bottom/*/AMinusB`). That case is worth a fix of its own
  in `BRepOperation`. ShapeIt's boolean operation is therefore not taken
  over for `Solid`.
- Fillets and chamfers (both kernels compared with the exact volumes):
  master rounds edges of a box correctly (one edge, three at a vertex, all
  twelve, the four top ones) and 5 to 20 times faster (3 to 82 ms against
  51 to 1851 ms). But it returns null for the top edge of a cylinder and for
  a concave edge, and the wrong volume when a convex and a concave edge are
  rounded together. All its chamfers return null. ShapeIt gets every one
  of these cases right, and `MakeHollow` too (box open at the top, wall 1).

### Merge of the ShapeIt kernel (branch `claude/shapeit-fillets`, 2026-12-12)

Decided on 2026-12-12 (option C): the geometric core of ShapeIt (develop 9036b1e) is merged three-way into master
(common ancestor v1.0.22, 2b5bc19), limited to `CADability/` and its tests. Policy in `CLAUDE.md`. ShapeIt's renames of
public names (`BoundingBox`, `DerivativeAt`, `Derivative2At`) were reverted before the merge, its removal of
`System.Drawing` (82d54ba6) was not taken over, `Solid.Subtract`/`Intersect`/`Unite`/`SplitByPlane` stay on master's
`BRepOperation` (until 2.0, which removed it), display triangulation, STEP, DXF and serialization stay master's. After the merge the 755 lines master
had added since the base and that were missing were audited one by one; lost fixes were restored.

State: all 1398 tests of `CADability.Tests` run in parallel without a crash, 1382 pass, 16 skipped (master: 1063
tests); `CADability.ImportTests` 113 pass. Boolean sweep: 711 OK, 37 LIMITATION in 85 s (master 713/35 in 83 s; the
two new limitations are a sphere touching the bottom of a box from inside within 1e-6 and 1e-5, which ShapeIt's
`Face.AddCurveEndsOnSurface` counts as touching). New: `Shell.RoundEdges` for cylinder and concave edges,
`ChamferEdges`, `PushPull`, `MakeHollow` give the exact volumes in all cases measured (master returned null).

- [x] Released as 1.10.0 with release notes (7db8c9d), followed by 1.10.1. Before a release (1.10.0, first as a preview tested with an application): release notes. Breaking for
  implementers of interfaces: `ISurface` got `Domain`, `HasDomain`, `IsCurveOnSurface`, `IDualSurfaceCurve` got
  `Trim(GeoPoint, GeoPoint)` and `Reverse()`. `InterpolatedDualSurfaceCurve.ProjectedCurve` is kept as an
  `[Obsolete]` subclass of the one `ProjectedCurve`. New API: `Shell.RoundEdges`/`ChamferEdges`/`PushPull`/
  `MakeHollow`, `Make3D.MakeSphereWithoutPoles`, `ImportSTL.Read(Stream)`, the swept surfaces, ...
- [x] UI for the new modelling functions (branch `claude/ui-modelling-functions`, 2026-12-13), in CADability's own
  action framework, menus and string tables (German and English): "Fillet" (`Constr3DFillet`) and "Chamfer"
  (`Constr3DChamfer`, now public) use `RoundEdges`/`ChamferEdges` per shell, all edges of a shell at once, with a
  preview of the new faces; new "Push/pull faces" (`Constr3DPushPull`, `MenuId.PushPull`) and "Hollow out solid"
  (`Constr3DMakeHollow`, `MenuId.MakeHollow`) in Construct > Tools next to fillet and chamfer; the context menu of a
  selection (and Edit > Solid) offers all four for selected edges, faces or a solid
  (`MenuId.Constr.Solid.Selected...`). The chamfer is symmetric unless the second distance is entered. New public
  API: the two action classes, `Constr3DChamfer`, and the value properties `Radius`, `Length1`, `Length2`,
  `ReferenceFace`, `Distance`, `WallThickness`. Tested headless in `ModifyShellActionTests`; the GUI was not tried.
  The sphere construction keeps `Make3D.MakeSphere` (see the decision on `MakeSphereWithoutPoles` below).
- [x] Decided 2026-12-12: files stay exchangeable with 1.9.x in both directions, ShapeIt's file format is not read.
  Every type known to 1.9.2 is written in its format (BSpline, ProjectedCurve, NurbsSurface, RuledSurface,
  OffsetSurface, ... are ISerializable-only again; intersection 2d curves are written as the nested class);
  reading 1.9.2 files keeps the stored uv periods of intersection curves (they came back a period off). Test files
  written by ShapeIt were converted once. `FileFormatCompatibilityTests` and `Files/Compat192` check both directions.
- [ ] Found with it: CADability 1.9.2 misreads its own files with a surface of revolution from a BSpline profile
  (942.35 instead of 3529.23) and hangs on such a solid minus a box. Needs a fix in 1.9.x if files are exchanged.
- [x] Decided 2026-12-12: `Make3D.MakeSphere` stays (two half spheres with poles); `Make3D.MakeSphereWithoutPoles`
  is ShapeIt's sphere, used by `RoundEdges`. `Plane.Intersect` throws for a parallel line as in 1.9. The STL surface
  recognition of ShapeIt is internal and off by default (30 to 60 times slower).
- [ ] Not taken over: ShapeIt's `System.Drawing` removal (2.0 dropped `System.Drawing.Common` from the kernel its own
  way and keeps `Color`, `Point`, `Rectangle`, see the 2.0 section), the single
  part STEP export and product structure of the import, `CDTriangulation` for display, the ShapeIt application and
  its tests (RPC, BRep runner). ShapeIt's BRep regression cases (`tests/CADability.Tests/Files/BRep`) run in
  `BRepRegressionTests` (kernel-only port of ShapeIt's runner, `tests/CADability.Tests/BRep`).
- [ ] BRep cases (`BRepRegressionTests`, details in `Files/BRep/cases.json`). Fixed with the runner: `BooleanOperation`
  got closed edges from `CombineConnectedFaces` again (master combines two halves of a circle into one edge, ShapeIt's
  boolean operation cannot handle that; now only `BRepOperation` and the parametrics get them), and two 20-fold slowdowns
  from master's exact arc lengths (`ProjectedCurve.Length`, `InterpolatedDualSurfaceCurve.ApproximateLength`). Open:
  - [x] master's `BRepOperation` regressed by the merge on DifferenceBug2, DifferenceBug7, DifferenceTest4 and UniteBug10;
    fixed 2026-12-12. ShapeIt's surfaces intersect coaxial surfaces in full circles (`Surfaces.IntersectOnCommonAxis`),
    `Surfaces.Intersect` splits them at the intersection points, and `BRepOperation` made edges of both halves:
    it now drops a trimmed part whose middle is outside of a face, as `BooleanOperation` does (also fixes DifferenceBug18,
    which master never did). A line touching a torus in exactly one point (master found two) was dropped as a grazing
    contact across a vertex, because the edge lies in a face overlapping the other shell all the way to the vertex:
    `DropGrazingIntersections` no longer takes such an edge for a grazing contact. A clone of a `NurbsSurface` took over
    the `ParallelepipedHull` of the original built for a provisional domain (a single point while a face without stored
    domain is read): it now takes it over only when it covers the extent it needs (also a ShapeIt bug).
  - [x] The six cases marked "MasterUnstable" (UniteBug8, 17, 20, 24, 25, 27) are not unstable: the same result alone,
    repeated, after other cases and in repeated full runs, before and after the merge. They are master's limitations
    ("MasterStatus": "KnownFail"), UniteBug17 and UniteBug20 give what master 3f59b15 gave again.
  - ShapeIt's `BooleanOperation` no longer reproduces UniteBug1 (+5.2e-4 volume, euler 2 instead of 1, maybe better)
    and ChamferBug2 (-0.12 % volume). DifferenceTest3 and DifferenceTest4 pass again since the `NurbsSurface` hull fix.
- [x] One boolean engine (branch `claude/one-boolean-engine`): `Solid.Unite`, `Intersect` and `Subtract` use ShapeIt's
  `BooleanOperation` by default (`Solid.UseBooleanOperation`). Measured at a0015a03 with both engines: test suite
  1544 passed with each; boolean sweep 722 OK / 26 LIMITATION against 713 / 35 with `BRepOperation`, 9 cases fixed,
  none broken, about 17 % longer run. `SplitByPlane` still uses `BRepOperation`.
- [x] `CADABILITY_BOOLEAN_ENGINE=BRepOperation` brought the old engine back for one release (1.10) as a fallback;
  version 2.0 removed it together with `BRepOperation`, see the 2.0 section.
- [x] The 26 LIMITATION cases of the sweep with `BooleanOperation` (branch `claude/sweep-limitations`): 4 fixed, none
  broken, 726 OK / 22 LIMITATION. None of the 26 was a wrong computation, all were results that are not one manifold
  solid, in three groups:
  - Fixed, 4 cases (`cylinder-box/inside-on-the-bottom` at 0, -1e-7 and -3e-7, `sphere-box/inside-on-the-bottom` at 0,
    A - B): a solid touching the hull of the other one from inside in a line or a point. `BooleanOperation.Subtract`
    threw the cavity away and returned the first solid unchanged (the rule of #449, "a cavity must not touch the hull"),
    while a gap of 1e-7 and an overlap of 1e-6 already gave the cavity: a band of offsets far below the precision lost
    the whole volume of the subtracted solid. The contact is a cavity now; contact in a face still opens a pocket.
    `SubtractCavityTests` covers cylinder, sphere, box on an edge and cone on its tip.
  - Remaining by design, 6 cases (all unions at the offset 2.5e-3: the three `box-box` variants,
    `cylinder-box/lying-on-the-box`, `cylinder-box/standing-on-the-box`, `sphere-box/on-the-box`): the gap is 250 times
    the precision, the solids are disjoint, and `Solid.Unite` returns one solid or null. null is the documented and
    right answer; the sweep counts it as LIMITATION only because it compares with the volume of both solids.
  - Remaining, 16 cases (unions of `cylinder-box/lying-on-the-box` and `sphere-box/on-the-box` at the offsets from
    -1e-6 to 1e-5): contact in a line or a point. At 0 the union is no manifold, above 0 the solids are disjoint, and
    an overlap of up to 1e-6 is below the precision (about 1e-5) and taken as contact on purpose
    (`DropGrazingIntersections`; at -1e-5 the union is one solid). Nothing to fix in the engine; they would only go
    away with a union that may return several solids, which is a change of the API of `Solid.Unite`.
- [x] `BSpline.Approximate(Func...)`, `BSpline2D.Approximate(Func...)`,
  `ISurfaceImpl.Approximate` and `OffsetSurface.Approximate` did not see
  periodic shapes (branch `claude/approximate-sampling`; found with
  `RuledSurface.MakeNurbsSurface` on `claude/ruled-make-nurbs-surface`, which
  got the same scheme there and records this as left open in its own entry).
  All four interpolate at a grid of parameters that starts with 8 intervals
  and refine where the deviation between the grid parameters is too large.
  The deviation was checked at simple fractions of the intervals only: the
  quarter points for the curves, the middles for the surfaces, so every
  position looked at in the first round was a multiple of 1/32 (curves) or
  1/16 (surfaces) of the range. A shape that repeats with such a period is on
  the first spline at all of them and was returned as precise: a sine curve
  with 16, 32 or 48 waves, or the square of one, as a line with 9 poles (off
  by the amplitude), a helix with 32 turns as a line beside its axis, a
  surface with 8 or 16 waves in u, in v, in both or along the diagonal as a
  plane with 9 x 9 poles.
  The default precision (a fraction of the extent of the first grid points)
  was wrong for them as well. Callers: `ExportStep.ToBSpline` (curves without
  a STEP entity), `ISurfaceImpl.ExportApproximation` (surfaces without one:
  `HelicalSurface`, `SweptCircleSurface`, `OffsetSurface`, ...),
  `OffsetSurface.GetModified` (scaling that is not uniform), `ProjectedCurve`
  (2d curves of edges, used by the STEP import and the boolean operations),
  `InterpolatedDualSurfaceCurve`, `ConicalSurface.GetPlaneIntersection`,
  `PipeContactCurve` and `ShellMetrics`.
  Now the deviation is checked at the middle and at the inner Gauss-Lobatto
  points (1 -/+ 1/sqrt(5))/2 of each interval, for the surfaces at these three
  positions on each edge of a grid cell and at five positions inside it (the
  middle and the four combinations of the two outer ones), and the default
  precision takes the extent from these points too. As before the largest
  deviation counts and a failing interval is split by the h^4 prediction.
  Two faults of the budgets came out with the new tests and are fixed with it:
  `ISurfaceImpl.Approximate` returned the grid as it was before the step that
  would have exceeded 400 intervals in a direction (the surface with 16 waves
  in u: 113 x 9 poles and 1.3e-3 off, where 401 x 9 poles reach 1.2e-6), and
  refined the
  other direction with the deviation inside the cells when one direction could
  not be refined any more; and all of them gave the intervals with the largest
  deviation all the parts they asked for until the points were used up, so the
  rest of the curve was not refined at all (a circle with 32 radial waves at
  1e-6: 1000 poles and 0.03 off, now 1000 poles and 6e-6). Now the number of
  parts per interval is reduced until the budget suffices for all failing
  intervals. `ApproximateSamplingTests`.
  Measured on ordinary inputs, each call logged before and after with the
  real deviation at nine (curves) or sixteen (surfaces) further positions per
  interval, in the STEP export, import and round trip tests, the offset,
  projection, intersection curve, pipe, helix and ruled surface tests and
  nine classes of boolean tests (24750 calls for curves, 30 for surfaces):
  the number of poles is the same within 0.04 % (curves in 2d 652406 ->
  652373 in total, in 3d 95531 -> 95567), the
  largest deviation stays at the precision (the 41 of 12955 2d curves of the
  STEP tests that were up to 8 % over it are now within it), the surfaces get
  the same or slightly fewer poles (`HelicalSurface` 109 x 9 unchanged,
  `SweptCircleSurface` 130 x 34 -> 129 x 26, 139 x 30 -> 141 x 28, all within
  the precision). The price: the new check positions do not become
  interpolation points when an interval is halved, so a curve is evaluated 11
  to 15 % more often, and a surface 3.3 times as often (11 instead of 3
  positions per cell); the approximation of a swept circle surface with
  130 x 34 poles takes 1.6 times as long.
  The boolean sweep (2332 cases) is unchanged against `baseline.csv`: 2235 OK,
  97 LIMITATION, nothing fixed or broken, 20 volumes differ by at most 2e-7 of
  their value.
  Left: a shape with a feature narrower than a quarter of an interval between
  two check positions (a single narrow bump) can still be missed, as by any
  sampling; nothing in the kernel produces such curves. `Path2D.Approximate`
  and `GeneralCurve2D.Approximate` (arcs and lines) use other schemes and were
  not examined (done since, next entry).
- [x] What the entry above left open (branch `claude/approximate-budget-ruled`):
  the point budget of `RuledSurface.MakeNurbsSurface` and the two
  approximations by lines and arcs. `ApproximateBudgetTests`.
  `RuledSurface.MakeNurbsSurface` already checks the deviation at the middle
  and the inner Gauss-Lobatto points, but its budget (64 interpolation points
  for each piece between two corners and 1000 more for all pieces together)
  was used up by whoever came first, twice: within a piece the intervals with
  the largest deviation got all the parts they asked for, and the pieces took
  from the pool in their order. Now the number of parts per interval is
  reduced until the budget covers all failing intervals, as #636 did it for
  the `Approximate` methods, and when the pool did not suffice for the pieces,
  they are made once more with the pool shared: a piece that needs less than
  its share gets what it needs, the others share the rest equally (the points
  of the curves are cached). Measured at 19998 positions, curves about 10
  long: two splines around a circle with 32 radial waves at 1e-7, one piece,
  1064 poles: 8.6e-4 -> 6.7e-7 off; a path of 4 wavy splines opposite to a
  line at 1e-8, 1253 poles: 3.8e-5 -> 2.4e-8 (the first three pieces had 357
  points each, the last one 185; now 314 each); a path of 8 such splines, 1505
  poles: 1.0e-4 -> 3.8e-7 (491, 491, 210 and five times 64 points; now 189
  each).
  `GeneralCurve2D.Approximate(linesOnly, maxError)` halves the intervals of
  the triangulation until the point in the middle of an interval is close to
  the chord (`approxLin`) or to the joint of two arcs (`approxArc`). Two
  faults. (1) Only the middle was looked at, and the intervals are simple
  fractions of the parameter range. A curve with the default base points
  (0, 1/4, 1/2, 3/4, 1) whose crests are there, a cosine with 16, 32 or 64
  waves or the square of a sine with 16, came back as 4 lines, off by twice
  the amplitude: all base points are on a line with the same tangent, so
  neither the triangulation nor the search for inflection points
  (`GetInflectionPoints` returns nothing for colinear base points) subdivide,
  and all middles are crests too. Now an interval that is precise in its
  middle is also checked at the inner Gauss-Lobatto points
  (1 -/+ 1/sqrt(5))/2: their distance from the chord or from the two arcs.
  (2) `approxArc` first tries a single line and compared the signed distance
  `Geometry.DistPL` of the middle from the chord with `maxError` without the
  absolute value. A curve that turns to the left is on the right side of its
  chord, its distance is negative and passed, so only the distances from the
  two tangents decided: a corner rounded with a radius below the precision
  (a hyperbola), in the middle of an interval, became a line 1.0 away from the
  corner at a precision of 1e-3; the mirrored curve, turning to the right, was
  correct. Now the absolute value is compared.
  `Path2D.Approximate` of a path without lines, splines or (when arcs are
  allowed) arcs approximates the path as a whole and measured it at 16
  equidistant points per sub-curve: a path of two curves with 16 or 32 sine
  waves each came back as one line. Now a part that fits at these points is
  measured at one more point inside each of the 16 intervals, alternately at
  the two inner Gauss-Lobatto points.
  The additional checks are made only where the old ones passed, so nothing is
  accepted that was rejected before, and results change only where they were
  wrong. Measured on ordinary inputs: the 2d fixtures of the tests (ellipses,
  an elliptical arc, a circle, a `SineCurve2D`, splines and functions: sine,
  spiral, parabola, exponential, S curve, with lines and with arcs, 46
  results) keep their number of segments and their deviation; over 573 tests
  (STEP export, import and round trip, ruled surfaces, `Path2D`, `Arc2D`,
  parallels and offsets, borders, hatches, glyphs and text) every call was
  logged before and after: 4637 calls of `GeneralCurve2D.Approximate` (42549
  segments), 29 of `Path2D.Approximate` (2134 segments) and 75 of
  `MakeNurbsSurface` (20162 poles) return exactly the same counts. The price:
  two more evaluations of the curve for each segment of the result (5 instead
  of 3 for a line), 16 more per sub-curve of a path. The approximation with
  `maxError` 0 (the base points of the triangulation only, used for lengths
  and areas) is not touched. The boolean operations do not use these methods.
  Left: the triangulation itself (`MakeTriangulation`, `GetInflectionPoints`),
  which `HitTest`, `Intersect` and `PositionOf` of a `GeneralCurve2D` use, still
  takes such a periodic curve with the default base points for a line; classes
  of the kernel supply base points that fit their shape
  (`GetTriangulationBasis`), so this needs a class of an application that does
  not. The line test of `approxArc` still compares the signed distances from
  the two tangents, which is right for a curve that turns to the left and no
  test at all for one that turns to the right (there the chord decides, as in
  `approxLin`, and the result is within the precision).
- [ ] Minor: an intersection 2d curve moved by a period or trimmed reaches 1.9.2 as a plain projection, a plane
  projection with a non-isometric modification as a BSpline2D; the binary (BinaryFormatter) writer does not
  substitute.

- [x] `Shell.GetOffset` of ruled solids and solids of revolution "takes from several seconds to over a minute" (#689,
  also noted above as "returns nothing or takes minutes"). Measured, it was not `GetOffset`: that takes 0.05 to 1.4 s in
  Release for the four solids of the issue, to both sides, and every result is a closed shell with the right volume (the
  trapezoid offset by -1: 701.125, exactly 701.1246; the 701.118 in the issue was miscalculated). The seconds and
  minutes were `Shell.Volume(1e-6)` of the solid and of the result, as with `MakeHollow` of a sphere below: at 1e-6 each
  ruled face of a solid of size 10 takes about 10 s until its triangulation stops at the maximum number of triangles
  (here after 922442 of them), and `Volume` triangulated all faces like that before it went to the coarser precision. It goes to the coarser
  precision as soon as one face is incomplete now; the volumes are the same to the last bit, and `Volume(1e-6)` takes
  a seventh to a half of the time (the ruled solid of a square and a circle 23 s instead of 57 s, its offset by 1 7 s
  instead of 51 s, the trapezoid offset by 1 8 s instead of 24 s). What is left is the time the first incomplete face
  takes; `Volume(1e-3)` of these solids takes 0.04 to 0.7 s and gives the same volume to three decimals.

- [x] Seven menu ids of context menus had no text in the string tables, also in 1.9.x, and showed "missing string".
  `MenuId.GeoObjectList.Remove` and `.Show` (context menu of an object in the list of moved objects of a drive, the
  only reachable one) and `MenuId.Navigate.Index` (the popup `MenuId.Navigate` of the former help browser, loaded
  nowhere in the kernel, its other items have texts) got their texts in both languages. The popup `MenuId.LayerEntry`
  with the other four was removed: nothing loads it and nothing handles its commands, the context menu of a layer is
  `MenuId.LayerListEntry`. `StringTableResourceTests.EveryMenuIdHasATextInBothLanguages` has no known gaps any more.

- [x] `MakeHollow` of a sphere (radius 20, wall 2) "takes about 8 s in Release (55 s in Debug)" (2026-12-20). Measured,
  it was not `MakeHollow`: that took 0.2 to 0.4 s in Release (2 to 3.5 s in Debug), the action included. The 8 s and 55 s
  were `Shell.Volume(1e-4)` of the result, the precision the tests of the actions use (4 to 5 s in Release, 47 s in Debug):
  at that precision each of the four spherical faces is triangulated up to the limit of 100000 triangles. What both
  have in common is the triangulation of the faces of `Make3D.MakeSphere`: 88 % of `MakeHollow` of a sphere is
  triangulation too (`Shell.Volume` in `BooleanOperation.Result`, `Face.PreCalcTriangulation` in `SetFaces`), and a
  face with a pole needed 2.5 times as many triangles as necessary: its outline had one point on the pole, so ear
  clipping started with strips from one meridian to the other. The outline now gets a point for every eighth of a
  turn on the 2d curve of a pole (`Face.PoleEdgeSegments`): sphere of radius 20 at the precision 0.007 48684 -> 19216
  triangles, at 0.001 417324 -> 219936, a cone with apex 4328 -> 1798; `MakeHollow` of the sphere 220 -> 110 ms of CPU
  time, box, cylinder, cone, torus, filleted boxes and HollowBug1 unchanged (`PoleOutlineTriangulationTests`). Left open:
  - `Shell.Volume(1e-4)` of the hollow sphere itself still takes seconds (Release: about 4 s before, 3 s after): below
    a precision of about 0.001 a spherical face of this size stops at 100000 triangles, `Volume` then triangulates all
    faces again ten times coarser, and the first attempt is wasted. Tests should not ask for 1e-4 on curved faces of
    this size; an estimate of the number of triangles before triangulating would avoid the wasted attempt.
  - The sphere without poles (`Make3D.MakeSphereWithoutPoles`) still needs less than half the triangles of the sphere
    with poles (8056 at 0.007). The refinement only splits the edges it starts with, so the mesh inside a large face
    depends on the first triangles from the outline; a start mesh with points inside the face would help all faces.
  - `BooleanOperation.Result` triangulates every result with a precision of 1e-4 of its size only for the sign of
    its volume (and `SetFaces` all faces in advance). A coarser mesh is no way out: the sign of the shell between two
    spheres closer than the precision of the operation (boolean sweep, `sphere-sphere/same-centre-radius-5+d` at
    1e-6) was right only thanks to the too dense meshes and came out wrong with the new ones. `Result` now computes a
    volume below what the mesh resolves again with a ten times finer mesh (`EnclosesNegativeVolume`). A sign that
    does not come from a mesh at all (an integral over the faces, as `ShellMetrics.IntegratedVolume` of the sweep
    computes it) would be exact and cheaper.
  - Solved 2026-12-20: the hollow action (`Constr3DMakeHollow`) computed on the UI thread, and twice when it started
    with a solid (the default thickness of the input and the end of `OnSetAction` each ran `Recalc`; 0.1 to 0.4 s per
    computation for a sphere, 1 to 2 s for HollowBug1). Now it computes once for each state of the input (nothing
    before the action is set, and not again for an input set to the value it has, as when the mouse leaves the view or
    the action is finished), and in a background task of `ConstructAction` (`StartBackgroundTask`): the shell and its
    cavities are copied on the thread of the action, the copy is hollowed out in the task, and the preview follows with
    the posted callback; `OnDone` waits for the result. Without a `SynchronizationContext` (tests, no user interface)
    it computes on the calling thread. A superseded computation cannot be stopped (no `Thread.Abort`); the next one
    waits for it, and one that is superseded while waiting is skipped. Tests: `ModifyShellActionTests`
    (`the_hollow_action_computes_once_at_start`, `the_hollow_action_computes_in_the_background`). The kernel had
    static state that is not made for two threads in a Debug build (`BooleanOperation.collectConnected`,
    `Shell.orienting`), which a boolean operation started on the UI thread while the task runs would have shared:
    solved (2026-12-20), see "Static state of the kernel shared by all threads" below.
  - `MakeHollow` of a sphere with a wall as thick as or thicker than the radius, and the volume of the hollow sphere
    without poles, 6.9e-6 short at every precision: solved, see the next entry.
  The two failures of a Debug build noted with this entry before, "loops.Count should never be 0" and the throw
  in `Face.Area` for a wall of half the width of a box, are solved, see "In the Debug configuration nine tests" above.

- [x] Static state of the kernel shared by all threads (2026-12-20), left over from the hollow action above. All
  mutable static fields of `CADability/` were listed and classified.
  - Debug-only diagnostics, fixed: `BooleanOperation.collectConnected` is removed. Every boolean operation of a Debug
    build added the faces of its result to this static `HashSet`; nothing read it and nothing cleared it, so it kept
    every face ever produced alive, and two operations adding at once corrupted it. `Shell.orienting` (the stack of
    the private `OrientFace`, which has no caller) and `Triangulation.trcount` are `[ThreadStatic]`; the instance
    numbers of `InterpolatedDualSurfaceCurve`, `CylindricalSurfaceNP`, `ProjectedCurve`, `ISurfaceImpl` and
    `NDimTree.Node` are counted with `Interlocked.Increment` and so unique; the timer tables of `PerfTimer` and
    `PerformanceTimer` (both without a user at present) are locked.
  - Debug-only, left as they are, a lost update only makes a statistic or an id for the debugger inexact:
    `RuledSurface.hitcount`, `ParallelepipedHull.maxCnt`/`dbgcnt`, `TetraederHull.maxCount`,
    `IGeoObjectImpl.InstanceCounter`, `UndoRedoSystem.InstanceCounter`, `ModelView.dbg`, `ProjectedModel.dbgcnt`,
    `ImportStep.faceCount`/`dbgfc`, and `LinkedIntersectionPoint.idCounter`, which the intersection of two surfaces
    resets (in Debug the hash code of such a point is its id, a duplicate only costs a collision).
  - Release code: nothing reachable from boolean operations, offsets, triangulation or PushPull needed a change.
    The counters of faces, edges, vertices, borders and geometric objects already use `Interlocked`, `Precision` is
    thread-static under a `PrecisionOverride`, the font cache, the JSON type lists, the stroke fonts and the
    diagnostics (`DomainDiagnostics`, `DualSurfaceCurveDiagnostics`, `SolverTrace`, `ShellMetrics`) are locked or
    concurrent. Not changed: `GeneralCurve2D.mtCount` (a counter nobody reads), the lazily built
    `ExplicitPCurve3D.UnitCircle`/`ExplicitPCurve2D.UnitCircle` and `StrokeFontData.decompositions` (two threads may
    build the same value twice), and `ComplexPolynomialRootFinder`, whose scratch arrays are static: it has no
    caller, `RealPolynomialRootFinder` works on local arrays. It must not be used from two threads as it is.
  - Global settings and state of the user interface, left: `Settings.GlobalSettings` (loaded at the first access,
    without a lock), `Precision.eps`, `BooleanOperation.PrecalculateInParallel`, `NurbsSurface.CanonicalTolerance`,
    `Solid.octTreeAlsoCheckInside`, `FontProvider.Current`, `Text.GlobalFontCache`, `StringTable`, `DebugBreak`,
    `Frame`/`MainFrame`, the `Constructor`/`Constructed`/`OnPaintTo3D` hooks of the geometric objects,
    `ConstrDefaults` and the values the construct actions keep from one use to the next.
  - Follow-up (2026-12-20), the three notes above that were left open:
    - [x] Dead code found here is removed, all of it private or internal, so no public API changes: the private
      `Shell.OrientFace` with its Debug-only stack `Shell.orienting` (`OrientFaces` is what orients the faces), the
      internal `ComplexPolynomialRootFinder` with its static scratch arrays, the Debug-only internal `PerfTimer` in
      `OctTree.cs`, and the counter `GeneralCurve2D.mtCount`. `PerformanceTimer`/`PerformanceTick` stay: no compiled
      code uses them, but the measurement in `ParallelepipedHull.PositionOf` under `#if DEBUGx` does, and they are
      the tool for such measurements.
    - [x] `Settings.GlobalSettings` is loaded under a lock. The getter loaded the settings when the field was null,
      and loading assigns the field first and then adds some forty settings to it. That matters after the settings
      were released (`Settings.Dispose` when a frame closes, `UseGlobalSettingsFile`, `ShutDown`); the first load
      runs in the static constructor. A second thread coming meanwhile got the object half filled
      (`GetValue` of a setting not yet added returns null), or loaded a second object. Now loading runs inside a lock
      that the loading thread enters again (what it calls reads `GlobalSettings`), and the other threads see the
      settings only when they are complete (`loadedGlobalSettings`); a completed object is still read without a
      lock. `LoadGlobalSettings` and `UseGlobalSettingsFile` take the same lock. When and from which file the
      settings are read is unchanged. Test:
      `SettingsLanguageTests.ThreadsUsingTheSettingsAtOnceGetTheSameCompleteSettings` (16 threads, 20 rounds; it
      failed in the first round before).
    - [x] The commented-out lines that wrote to `C:\Temp` in `PaintToOpenGL.CheckError` and
      `PrintToGDI.OnPrintPage` are deleted, and so are the lines of the Maxima scripts quoted in comments of
      `GaussNewtonMinimizer.cs` and `TestsWithMathNet.cs` that wrote their results to `C:/Temp`
      (`stringout`, `openw`); the one script that printed into such a file prints to the console now. The scripts
      themselves stay, they document where the formulas come from. Left: the example paths in the documentation
      of `DomainDiagnostics` and `DualSurfaceCurveDiagnostics`. No live code uses a fixed path.
    - [x] Seen in the same files and removed afterwards (2026-12-21): the parameter `dontDebug` of the private
      `PaintToOpenGL.CheckError`, which had no effect any more, with the commented-out call that passed it and the
      commented-out stack trace dump in the method; the unused `using System.Threading.Tasks` in `OctTree.cs` with the
      commented-out `Parallel.For` around the loop; the commented-out finalizer of `Settings` and the commented-out
      lines in `Settings.ShutDown`.
  Tests: `KernelThreadSafetyTests`. `the_kernel_has_no_unguarded_static_collections` goes through the static fields
  of the assembly and fails for a collection that is neither thread-static nor listed there with the reason why it
  may be shared, in Debug and Release; `a_boolean_operation_keeps_no_faces_in_static_fields`;
  `operations_on_several_threads_do_not_disturb_each_other` runs three boolean operations, an offset and
  `MakeHollow` on eight threads and compares the volumes.

- [x] Wrong results of `MakeHollow` on spheres (2026-12-20), found while measuring the entry above. `MakeHollow`
  returns nothing when no cavity is left, as for a box with a wall of half its width:
  - A wall as thick as the radius or thicker: the sphere with poles returned nothing, `Make3D.MakeSphereWithoutPoles`
    the whole sphere (wall = radius) or a sphere of the radius wall - radius (wall 25 on radius 20: volume 523.6). Two
    causes in the offset (`ShellExtensions.GetOffset`, `GetOffsetParts`). When every offset surface vanishes
    (`GetOffsetSurface` returns null), the offset was a shell without faces, which has no open edges and passed as a
    closed shell; `MakeHollow` subtracted it and kept the whole solid. `GetOffset` returns nothing now. And a sphere
    offset beyond its centre is a sphere turned inside out that keeps the direction of its normals (both curvatures
    change sign, the normal with the same (u,v) belongs to the opposite point), so the test for reversed faces, a
    flipped normal as for a cylinder, did not see it; it compares `ISphere.OutwardOriented` in addition. The sphere
    with poles was right only because its offset went through the boolean operation, which drops a shell with a
    negative volume.
  - The same for a torus (not reported before): a wall of the radius of the tube threw a `PlaneException`
    (`ToroidalSurface.GetOffsetSurface` returned a torus with a tube of radius 0, it returns null now like the sphere
    and the cylinder), a thicker wall returned the whole torus (the shell without faces above). Cylinder, cone,
    frustum, box and a cylinder cut by a tilted plane already returned nothing.
  - The hollow sphere without poles was 6.9e-6 short of the exact volume at every precision (9081.2345 instead of
    9081.2972; now 9081.29708 at 0.001). Not the triangulation: the two faces of the cavity did not have the same
    outline. The offset face takes over the 2d curves of the face, and for two of the four seams of this sphere that
    is a `ProjectedCurve` of the seam of radius 20, for which `Make3dCurve` on the offset sphere can only interpolate
    a spline through a few points: 2.4e-3 off the curve it was made from, and after connecting the faces up to
    3.4e-3 off the 2d curve (a latitude) of the other face. `GetOffsetParts` now projects the edge scaled about the
    centre of the sphere (`OffsetAsModification`), so the edges of the offset of a spherical face are exact arcs. A
    curve of an intersection (`InterpolatedDualSurfaceCurve`) on a sphere, and a `ProjectedCurve` on a cone or torus,
    whose offset is no modification of space, were still interpolated: see the entry on interpolated offset edges
    below.
  Tests: `MakeHollowCurvedSolidsTests`.
  - Open faces of a sphere, a torus or a cone with its apex (decided: option (c), the meaning of "open faces" stays
    as it is). `Shell.PushPull`, which `MakeHollow` uses to move the open faces out by the wall first, only handled
    vertices where exactly three edges and three faces meet and treated a pole as an open edge (sphere with poles:
    two seams and two pole edges per vertex; without poles: two edges per vertex; torus: four). It now also moves a
    vertex whose faces are all moved and whose offsets still pass through one point (`OffsetOfVertex`): faces which
    are tangential there (the vertex moves by the distance along the common normal: sphere without poles, torus; the
    rule also covers the corner of a box with rounded edges when all its faces are moved, which is not tested) or which have their pole there (the poles of a
    sphere; the apex of a cone, which moves along the axis to the apex of the offset cone and not to the offset of
    the old apex, which is a circle). A tangential edge between two such vertices keeps its 2d curves and gets the
    3d curve they describe on the offset surface, on a sphere the edge scaled about the centre (`OffsetOfEdge`); a
    pole edge stays a pole (an edge without 3d curve between the ends of its neighbours). Vertices with three edges
    and three faces take the old path unchanged; faces meeting at an angle in a vertex of four (a pyramid) and an
    offset which turns a face inside out (a sphere pushed in by more than its radius) are rejected as before.
    Results: pushing or pulling a sphere (with or without poles), a torus and the mantle of a cone with its apex
    works; `MakeHollow` of a cone with its apex and an open mantle gives the disc at its base, like the frustum.
    `MakeHollow` with an open face of a sphere or a torus still returns nothing, and now says so before computing
    anything: every face in the same surface is open as well, which is the whole solid, as when all faces of a
    cylinder are opened. Tests: `ShellPushPullTangentVerticesTests`.
    Left: (1) solved 2026-12-20: the hollow action (`Constr3DMakeHollow`) says why there is no result. An internal
    overload `ShellExtensions.MakeHollow(..., out MakeHollowFailure)` tells the reason (everything open, `PushPull`
    of the openings failed, no cavity left, nothing left); the action adds "not closed" and "failed" (an exception).
    The reason is shown in a line below the inputs (`ConstructAction.MessageInput`, internal: the label of the string
    `Constr.MakeHollow.Error.<reason>` in the highlight colour, its info text as tooltip) and in a message box when
    the action is finished without a result. An empty inward offset is always reported as "the wall is too thick",
    although `GetOffset` may also return nothing because it failed. Tests: `ModifyShellActionTests`. (2) Option (b), opening only
    the selected half of a sphere (a bowl), is not implemented. (3) `PushPull` still rejects a pole whose faces are
    not all moved, and a vertex with other than three faces where only some are moved or which meet at an angle.
    (4) `PushPull` computes the offset of a tangential edge at a three-face vertex with the unshifted 2d curve also
    on a cone, whose offset surface has a shifted v (`GetOffsetSurface(offset, out mod)`); that is harmless for the
    seams of a cone (lines through the apex, trimmed afterwards) but wrong for any other curve on a cone.
  - Found on the way, fixed 2026-12-20 (`ConeApexOffsetTests`): the offset of a cone with its apex (`GetOffset`, and so
    the cavity of `MakeHollow`) had no pole edges: each half of the mantle had three edges and its outline was open at
    the apex in 2d, and `Shell.Volume` of it was 5.2 % short at every precision (the mesh of a face whose outline is
    open in 2d; with the pole edge the same shape gives 648.1214 for the exact 648.1213). Root cause: the offset of a
    conical surface is the cone with its apex moved along the axis, and towards the axis the outline of the mantle,
    which ends in the old apex, is moved beyond the new one. `GetOffsetParts` built the face across the apex, on both
    nappes, and left it to the boolean operation to remove the part on the other nappe, which cannot make a pole. Now
    `ClipAtApex` cuts the 2d outline at v = 0 and closes it with the pole edge. This also gives a result where there
    was none (apex down, an offset by nearly the radius of the inscribed sphere) and repairs a frustum whose small top
    vanishes in the offset. Away from the axis the pole becomes a circle and left a hole, so that `GetOffset` returned
    nothing: the hole is closed by a cap of the sphere around the apex, one piece with its own pole for each half of
    the mantle (also for a conical cavity, with a left-handed sphere). Three things were left open and are done
    (2026-12-20, `ConeApexOffsetTests`, `ShellPushPullTangentVerticesTests`):
    (1) A cone cut through its apex (half a cone, a quarter, a cut by a plane through the apex and a chord of the base)
    had no offset to the outside. Three causes, all from the cone having no normal in its apex: `Adjacency` decides at
    the start vertex of the edge, and an edge which starts in the apex came out concave (the normal is the null vector
    there), `SampleConvexity` sampled the apex with whatever u `PositionOf` finds and called the edge mixed, so one of
    the two edges to the apex got no fillet (and a fillet for an offset to the inside); the cylinder and the end arc of
    the fillet of such an edge were laid out with the normal in the apex (`MakeOffsetFillet`, `EndArc`); and no face
    was made at the apex. Now both decide in the middle of such an edge or skip the sample in the pole
    (`IsPoleOfFacesOf`), and the pole arc of the mantle is a side of the spherical face at the apex like the arcs of the
    fillets (a small circle between great circles). The arcs are sorted to a loop, and the sphere is laid out by them
    (`SphereForPatch`): the normals at an apex spread too widely for their sum to be the middle. Volumes agree with the
    Steiner formula to 2e-8 (half 2954.16829 for 2954.16835).
    Left: an apex in which a concave edge ends as well (three quarters of a cone, a cone with a groove to its apex) still
    has no offset to the outside. The face at the apex would be bounded by the pole arc and by great circles through
    the normal of the plane spanned by the two rulings at the sides of the groove, which belong to no fillet, and the
    fillets of the convex edges would have to be trimmed against it.
    (2) The offset which makes a cavity smaller returned nothing, for every cavity, not only the cone: no edge gets a
    fillet then, the faces are trimmed by the boolean operation, and `BooleanOperation.Execute` drops every shell of a
    negative volume at its end (for the offset of a solid these are the overhanging parts). The offset which makes a
    cavity larger only worked because all its edges get fillets and no boolean operation is needed. `GetOffset` of a
    closed shell with a negative volume is now the offset of the solid which fills it by the opposite distance,
    turned inside out again.
    (3) `Shell.ConnectFaces` (and `CloseEdgeLoop`) merge the pole edges of two faces at the same pole into one edge
    with two faces, `Make3D` leaves each face its own open pole edge. `PushPull` and `GetOffsetParts` took only the
    open one as a pole: `PushPull` of an offset cone or sphere returned false, the offset to the outside of an offset
    cone found no cap. `IsPoleEdge` accepts both forms now, and the 2d curve of the pole is set on both faces. Not
    changed: `ConnectFaces` merges any two pole edges in the same vertex, whichever faces they belong to; two cones
    which touch in their apexes would get their poles paired at random (solved, see the next entry).

- [x] Pole edges of bodies which touch in a pole (2026-12-20), left open by the entry above. Constructed: two cones apex
  to apex, the apex of a cone on the pole of a sphere, two spheres pole to pole, three cones with a common apex, and
  three faces around one apex; each as independent faces through `Shell.ConnectFaces`, `Shell.FromFaces(faces, true)`,
  `Make3D.SewFaces`, `Solid.Unite`/`Subtract`/`Intersect`, `GetOffset` and `PushPull`. Who pairs poles: only
  `Shell.ConnectFaces` (for the vertices it merges), `Shell.CloseEdgeLoop` (through `CloseOpenEdges`) and the
  reconnecting loop of `Shell.ReplaceFace`. `Make3D.SewFaces` and the boolean operations
  (`BooleanOperation.ConnectOpenEdges`) never connect poles, each face keeps its own; the STEP import makes a pole edge
  for each face (`VERTEX_LOOP`) and its vertices are shared from the start, so `ConnectFaces` does not get to them
  (`StepEdgeCollection`, which would pair them, is not used). These were fine: sewing gives one shell for each body, the
  boolean operations of the touching bodies give the expected results (no union, the first body, no intersection).
  What was wrong was worse than a random pairing: `ConnectFaces` took the first open pole edge in the vertex and gave it
  every other open pole edge there. Two bodies have four pole edges in the common point (two halves each), so the first
  edge got a third face, which `Face.ReplaceEdge` cannot set: the third and fourth face were left with an edge which
  did not know them, and `ConnectFaces` ended in a `NullReferenceException` (`Face.Area` of such a face). The same with
  three faces around a single apex. With exactly two pole edges of different bodies in a point they would have been
  connected. Now the poles are connected after all other edges of the merged vertices, and only two pole edges which are
  the same pole (`Shell.SamePole`): their two faces surround the pole alone, i.e. the edges before and after the pole
  in one face are the edges after and before it in the other (the two seams between the halves of a mantle). All other
  pole edges stay open, each with its face, which is the form `Make3D` makes and everything accepts (`IsPoleEdge`,
  `OpenEdgesExceptPoles`). `CloseEdgeLoop` and `ReplaceFace` use the same test; `ReplaceFace` also dereferenced the
  missing curve of a pole when only one of two edges was a pole. Tests: `PolePairingTests`.
  Left as it is: (1) a shell of bodies which touch in a point is no manifold. `PushPull` of the mantle of one of two
  cones with a common apex returns false (the apex is a vertex of faces which are not moved; moving the base works),
  and `GetOffset` of such a shell is only right where the offsets of the bodies do not meet: to the inside of cones the
  result is a cone for each, to the outside the offsets overlap around the common point and are not united, and the
  offset by -1 of a cone on a sphere returned the cone only. Offset the shells of `Make3D.SewFaces` one by one instead.
  (2) Three or more faces around one pole keep their own pole edges; nothing connects them into one edge, an edge has
  two faces.

- [x] Interpolated edges of offset faces (2026-12-20), left open by the entry above. Measured with `Shell.GetOffset`
  (2 and -2) and `MakeHollow` (wall 2) of a sphere (radius 20, with and without poles), a frustum and a torus (50/20),
  each with a slanted cylindrical hole, with a cylindrical boss, and cut by a tilted plane. Every edge of an offset
  face whose 2d curve is no line or arc was a spline through eleven points (`ISurfaceImpl.Make3dCurve`; through the
  knots of the 2d spline on a cone, whose offset moves the 2d curve): the curve of an intersection on any curved
  surface, also on a cylinder, and a `ProjectedCurve` on a cone or torus. Distance from the offset surface: 2e-5 to
  4e-4 on sphere and cylinder (1.6e-3 on the sphere without poles), 2e-4 to 2.2e-3 on cone and cylinder, 4e-4 to 2.6e-3
  on torus and cylinder, and 2.3e-2 for the edge of the length 200 between the torus and the plane. What it costs
  depends on the edge. A convex edge of an inner offset (concave of an outer one) is cut away by the boolean operation
  of the offset, which intersects the surfaces anew: the hollow sphere with a hole was right before (11114.670006 at
  0.001, exact 11114.669939). Where the offset has a fillet along the edge, the fillet is connected to this very
  curve, and the edge stays in the result with its faces meshed up to it: the offset by 2 of the torus under a plane
  had a volume of 362322.448 or 362317.919 depending on where the seams of the torus are (1.2e-5), the sphere with a
  hole 43340.8990 without and 43340.8838 with poles; the other offsets with a fillet changed by 3e-8 to 2.3e-7 with the fix
  (no exact value to compare with), the hollow frustum with a boss by 3.4e-7, the other hollow solids by less than 1e-9. All results were closed
  shells. Fix: `GetOffsetParts` replaces such a 3d curve by a spline which follows the 2d curve on the offset surface
  within a tenth of the precision (`MakeOffsetEdgePrecise`, `BSpline.Approximate`, 30 to 230 poles instead of 13); the
  2d curves stay as they are. Now at most 9e-8 off the surface, the torus 362318.9723 and 362318.9732, the sphere
  43340.8848 and 43340.8838; no systematic change in CPU time (0.2 to 12 s per offset, measured on a shared machine). Not exact: the offset of such an edge is no curve
  CADability has a class for, and the intersection of the two offset surfaces is a different curve unless the faces
  are tangential. Tests: `OffsetEdgesOnCurvedFacesTests`. Left open:
  - `Shell.PushPull` builds the offset of an edge between two moved faces the same way (`OffsetCurve` in
    `ShellExtensions.PushPull`: `Make3dCurve` of the old 2d curve on the offset surface), not measured and not changed
    here.
  - The intersection curves themselves are up to 1e-5 off their faces between their base points (7e-5 on the torus
    cut by the plane, 3d curve against the torus), which is now more than the offset edges are.

- [x] Cavities in the other entries which offset a shell (2026-12-20), left open by "the offset which makes a cavity
  smaller" above, where only `Shell.GetOffset` of a single cavity was done. Checked with a box-shaped, a conical and a
  spherical cavity, made larger and smaller: `GetOffsetParts`, `Thicken`, `GetOffset` and `MakeHollow` of a solid
  which has a cavity already, the offset action (`ConstructShellOffset`, which calls `GetOffset`).
  - `GetOffsetParts` of a cavity was right and is unchanged: its faces are those of the solid which fills the
    cavity for the opposite distance, turned inside out. Only the trimming must not be left to
    `BooleanOperation.SetFaces`, which is what `GetOffset` takes care of.
  - `Thicken` of a closed shell, solid or cavity, was wrong for every input: a closed shell has no open edges at
    which the two offsets could be connected, the two closed shells went to `BooleanOperation.SetFaces`, and one of
    them came back as a solid (the box thickened by 2 to the outside was the offset 11187.49 instead of the wall
    5187.49), or nothing, or a `NullReferenceException` at the pole edges of a cone or a sphere. Now the wall is the
    difference of the two offsets (`ThickenClosed`): for a solid the outer offset with the inner one as its
    cavity, for a cavity the larger cavity, filled, without the smaller one. Also: the two distances given in the
    wrong order were exchanged as numbers, which mirrors the wall (-3 and -1 became the offsets -1 and 3 instead of 1
    and -3).
  - `GetOffset` of a solid with a cavity in one shell (hull and cavity as connected parts, as a boolean operation
    returns it) handed all faces to one boolean operation: to the inside the cavity was lost (76³ instead of
    76³ - 11187.49 for the cube of 80 with the box-shaped cavity), to the outside there was no result when the
    cavity needs trimming (box, cone). Now each part is offset on its own, the hull as a solid and each cavity as a
    cavity, and the cavities are subtracted from the offset of the hull, so that a cavity which reaches the hull opens
    a pocket (`HullAndCavities`). A shell of several solids or of cavities only is offset as a whole, as before.
  - `MakeHollow` of such a shell is unchanged in its result, now on purpose: the wall follows the hull only and the
    existing cavity stays as it is, as the hollow action does with the further shells of a solid.
  Tests: `CavityOffsetTests`, exact volumes. Left open:
  - [x] `Thicken` of an open shell, which is what it was written for (2026-12-20). It did not work for most inputs
    and had no tests: of the 62 cases of the new tests (13 sheets, distances on either or both sides) 33 had no
    result or threw a `NullReferenceException` at a pole (`edg.Curve3D` in the loop over `shell.OpenEdges`): every
    case of two faces at an angle, of a step and of the mantle of a cone, the tube and the cup to the inside, and
    every wall whose two sides are on the same side of the sheet. Causes: the side
    faces along the open edges were made from the untrimmed offsets and found by the positions of their vertices, so
    on the concave side of an edge the side faces of two neighbouring faces overlapped in a common plane, which the
    boolean operation that should trim everything at once cannot resolve; a wall with the sheet inside needs side
    faces with a corner where one side is rounded and the other one trimmed, which were not made; the sector at the
    end of a fillet was only made for some configurations; and trimming one side with `BooleanOperation.SetFaces` and
    `AllowOpenEdges` lost the side whenever the open shell happened to have a negative "volume".
    Now (`ThickenOpen`): each side is the offset by `GetOffsetParts`, trimmed on its own where faces run into each
    other (`ThickenSide`, the same boolean operation as `GetOffset`, but the result stays open). Only then the sides
    are connected along what is left of their open edges: for each open edge of the sheet the part of the ruled
    surface between its two offsets, i.e. the surface which the normals sweep (`ThickenStrip`, a plane, cylinder or
    cone where the offsets are lines or coaxial circles), with straight ends between the trimmed ends, and a sector of
    a circle or a ring where a fillet ends at the border, in the plane perpendicular to its edge. A wall with the
    sheet inside is made in two layers which meet in the border of the sheet. The open edges of a trimmed side are
    recognised by their geometry (a point of the offset of an edge is at the distance along the normal from its
    perpendicular foot on the edge). `BooleanOperation` keeps an open shell when it trims faces with `AllowOpenEdges`
    (only `SetFaces`; operations on two shells and `ClipFace` are unchanged).
    Tests: `ThickenOpenShellTests`, exact volumes for a rectangle, an L-shaped sheet, a sheet with a hole, an angle,
    a step, the mantles of two pyramids, a box and a cylinder without the top, a tube, a single cylindrical face, the
    mantle of a cone and half a sphere. Found on the way and fixed: the spherical face of `GetOffsetParts` at a vertex
    of four or more faces (the apex of a pyramid) took the arcs of the fillets in the order they were found, not in
    the order of its outline, and was not connected to them. Left open:
    - [x] No result (empty, by design) where the side faces of two neighbouring faces do not meet in a common line
      on the concave side: a border which is not cut square to the edge that ends there (the mantle of a pyramid
      whose apex is not above the centre, thickened to the inside), or a wall thicker than a face is wide; and a
      wall which ended at the line where the trimmed offsets meet instead of square to each face where such an edge
      reaches the border (#683, 2026-12-21). A first attempt (the union of simpler walls, used only where
      `ThickenOpen` finds none) was left on the same day, because the union is not the wall which `ThickenOpen`
      makes where it works: at a vertex of the border on the concave side of an edge the prism of each face ends
      square to its own face, while `ThickenOpen` trims the two sides at the line where their offsets meet, so the
      results would have jumped as soon as the apex of the pyramid moves off the centre. Then the maintainer decided
      for the union as the definition (`ShellExtensions.ThickenOpenAsUnion`): the wall is the space which the normals
      sweep, the union of a prism over each face, square to it, and of the roundings on the side where the faces move
      apart, without what passes through the sheet to its other side. Where no edge with trimmed offsets reaches the
      border, the wall of `ThickenOpen` is exactly that and is kept. Otherwise each side of the sheet is the union of
      its parts (`PartsOfSide`: the prism of each face, the wall of the two faces of each rounded edge and of the
      faces around each vertex with two or more rounded edges, all made by `ThickenOpen`); from each part what lies
      within the thickness on the other side of the sheet is removed first (the prism of a face of a vee below 90°
      passes through the other face, near the apex of a pyramid the prisms reach through the opposite faces); a wall
      with both distances on the same side is what the farther offset sweeps without what the nearer one sweeps.
      Changed results: the regular pyramid thickened by 2 to the inside 1071.50 instead of 1067.47 (the prisms reach
      beyond the bisector at the corners of the base and below the base), by 2 and 1 2003.22. New results where there
      were none: the skew pyramid to the inside, the angle thickened by 12 into the angle 3600 and the box without top
      by 6 to the inside 6000 (the faces pass each other), walls on top of them, and the band (a ring open on one side
      without top and bottom) thickened to the outside where its ends meet (`OffsetSelfIntersectionTests`, exact). Unchanged: walls without such an
      edge, and the angle, the step and the box where the faces are square to each other, so that the square ends of
      the prisms coincide with the trimmed ones. Slower where the union is needed (up to half a second instead of a few milliseconds).
      Tests: `ThickenOpenShellTests` with exact volumes for all of these, the pyramids by inclusion and exclusion of
      convex polyhedra (`ConvexVolume`, independent of the kernel), and a vee of 45°. Found on the way, see "Boolean
      operations of solids which share faces" under "Found while fixing".
    - [x] Offsets of faces which are not neighbours and run into each other were not detected, in `Thicken` as in
      `GetOffset` when all edges are connected (#683, 2026-12-21). Example: a ring open on one side (radius 8 to
      12, height 4, 330°, all edges convex), offset by 3 or 4: the two ends run into each other across the gap,
      and `GetOffset` returned the untrimmed closed shell, which intersected itself (volume 5749.91 and 8300.96
      instead of 5705.82 and 8102.06, the overlap counted twice). The trimming (`BooleanOperation.SetFaces`) is
      skipped for a closed offset because it takes about ten times as long (200 to 380 ms instead of 30 ms for a box,
      a cylinder or the ring). Now `OffsetSelfIntersection.NonNeighboursMeet` checks the parts first, by their
      triangulations with a thousandth of the size (10 to 20 ms for the triangulation, 2 to 3 ms for the test, about
      1 ms for a box): faces which share a vertex are not compared; faces which share a vertex with a common third
      face (the two faces of an edge with the fillet between them, the faces around a spherical patch) must not
      intersect; all other faces must keep twice the precision apart. The second rule is needed because the
      offsets of the two faces of an almost flat edge are very close across the fillet; requiring a distance of
      them would trim every such offset. Only if the check finds something, the parts are trimmed. `ThickenSide`
      uses the same check: the side of the wall is trimmed then, and the wall was empty instead of a solid which
      intersects itself; since the point above it is the union of its parts. Tests: `OffsetSelfIntersectionTests`, the ring for the offsets 1
      to 4 (the volume by the formula without overlap, where the ends stay apart, and as the union of the offsets
      of two overlapping halves of the ring, where they meet) and the band thickened. Not found: faces which share a
      vertex and run into each other far from it, and an intersection of faces with a common neighbour which is
      shallower than the deviation of the triangulations. Found on the way: the same ring made by `Make3D.Rotate`
      by 330° has a wrong volume (-1069 instead of 921.5): its two cylindrical faces are triangulated with 393 and
      807 instead of 184 and 276 square units. Fixed afterwards, see "`Make3D.Rotate` by more than half a turn"
      under "Found while fixing".
    - [x] A border which runs through the apex of a cone or the pole of a sphere (half a cone, a quarter of a
      sphere) was not tested (#683, 2026-12-21). New cases in `ThickenOpenShellTests`: half and a quarter of the
      mantle of the cone, a quarter and an eighth of the sphere, each cut by planes through the axis, so the
      expected volumes are the parts of those of the whole mantle. 8 of the 16 failed:
      - Half and a quarter of the cone to the outside had no result. `GetOffsetParts` put a piece of a sphere at the
        apex only where the pole arcs of the cone form a full circle or fillets end there; at an apex on the border
        of an open shell the offset was open. It now gets the same cap as a full cone, one piece for each face with
        its pole on the axis: a curve on a cone through the apex arrives along a ruling, and the normals along a
        ruling lie in the plane of the ruling and the axis, so the sides of the cap are arcs in the planes of the
        side faces of the wall. `ThickenOpen` matched the arcs of the two sides at such a vertex by their plane only,
        and the two arcs of half a cone are in the same plane: now the closer one.
      - A quarter of the sphere with both sides offset was a closed solid, but inconsistent: `CombineConnectedFaces`
        joined the two quarter rings of the side face in the plane through the pole, and with them their two arcs,
        which on the spherical face have the pole edge between them. `Face.combineEdges` checked only that the two
        edges are in the same loop of the other face, not that they follow each other there.
    - [x] `GetOffset` of the closed pyramid (square base 20, height 12) by 2 to the outside threw a
      `GeoVectorException` in `BooleanOperation.FindLoops` (`GeneralCurve2D.GetTriangulationBasis`), with and
      without the fix of the spherical face; its mantle alone was right. Later it returned nothing (#681). The
      spherical face at a corner of the base reaches 104° from its middle, and one of its poles, laid out
      perpendicular to the middle in an arbitrary direction (`ArbitraryNormals`), lay inside the face, about 10°
      from its nearest arc, at all four corners. At the two corners with y = 10 the outline in (u,v) did not
      close: a projected arc started and ended in the same point, two of the three arcs were not taken as edges
      of the face, and the boolean operation got edges with one vertex at both ends (an assertion in
      `SplitEdges` on a debug build). `GetOffsetParts` now lays out a spherical face with `SphereForPatch`, which
      puts the poles as far from the arcs as possible (it did so only at the apex of a cone before), when one of
      its arcs is further than 80° from its middle (`ReachesPoleCircle`); otherwise a pole can be neither inside
      the face nor close to an arc, and the face stays as it was. (Laying out every spherical face that way
      changed the triangulation of the corners of a box slightly and broke the exact comparison in
      `CavityOffsetTests`.) Tests: `PyramidOffsetTests`, the volumes by the Steiner formula, also for an apex
      off the centre and a turned pyramid; 6 of the 8 failed before.
  - [x] A shell with more than one solid part (an island inside a cavity) or with cavities only was still offset as
    a whole by `GetOffset` (#682, 2026-12-21): an island in a cavity had no result to the outside and lost the
    island or the cavity to the inside, of two cavities one was lost. `GetOffset` now nests the parts of any such
    shell (`NestedParts`: a part is inside the smallest other part which contains a point of it; a cavity inside a
    solid, an island inside a cavity) and combines their offsets (`OffsetOfNestedParts`): a solid is its offset
    without the holes of its cavities, a hole is the offset of the solid which fills the cavity by the opposite
    distance without the offsets of the islands inside it. This is the offset of the material for both signs, also
    where offsets of different parts run into each other: an island which grows into the wall of its cavity becomes
    a part of the hull, cavities which grow into each other become one. A solid with cavities is offset exactly as
    before (`HullAndCavities` was this for one solid). Shells nested otherwise (a solid inside a solid, solids
    beside cavities) are still offset as a whole. Tests: `CavityOffsetTests`, exact volumes; the 8 new cases
    failed before.

- [x] Regression of 1.10.0 fixed for 1.10.1 (2026-12-13): the 2d chamfer of ShapeIt's `CornerCurvesAction`, which
  replaced `ToolsCutOff` and `ToolsCutOffMultiple` in the menu, had only a symmetric chamfer with the length of the
  chamfer edge. The angle and the method of the old tools (`ToolsCutOff.Angle`, `ToolsCutOff.Method`: length on the
  first object, chamfer length, distance along the bisector) are back, in the internal `CornerGeometry.ChamferMethod`
  and overloads `TryComputeChamfer(..., ChamferMethod, Angle, ...)` and `AllCorners(..., ChamferMethod, Angle, ...)`; the
  first object is the one the cursor is closer to, in "all corners" the segment before each corner. The corner tools
  (fillet and chamfer) also find corners of two curves that cross, of a curve ending on another one, and of two lines
  that would meet when extended again, as the old tools did. Tests: `ChamferMethodTests`, `CornerCurvesActionTests`.
  - [x] Make `ChamferMethod` and the two overloads public in the next minor release (internal in 1.10.1 to keep it
    a patch release). Done in 2.0 (2026-12-18); `ChamferMethodTests` calls them directly now.
  - [ ] ShapeIt (develop 1853b8c) has the same `CornerCurvesAction` and `CornerGeometry` without these; port them
    there.
  - [ ] Not taken over from the old tools (#684; compared class by class on 2026-12-22). The maintainer decided that
    every function of the old tools comes back before they are removed:
    - [x] Trim, split and extend (`TrimObjectsAction`, `ExpandObjectsAction`; done 2026-12-22, tests:
      `TrimAndExpandTests`): trimming and splitting at self intersections of the curve; a curve without any
      intersection is removed by trimming; an intersection at the seam of a closed curve counts; the stop curve of
      trim and extend is kept when the tool repeats (the copy constructor; `ExpandObjectsAction` has no parameterless
      constructor any more, so that `ActionStack` takes it); extend has the distance from the target again
      (`ToolsExpand.Distance`, perpendicular to the target, positive beyond it and negative before it as the string
      tables describe it; the old code did the opposite of its own description), and with a distance it also shortens
      a curve back to a chosen stop curve. Found on the way: an intersection with the stop curve on the extension of
      the trimmed curve gave a trim parameter beyond its end and wrong geometry; such intersections no longer count.
    - [x] Corners (`CornerCurvesAction`; done 2026-12-22, tests: `CornerCurvesActionTests`): the second curve can be
      picked in a step of its own (`ToolsRound.Object2`, `ToolsCutOff.Object2`; asked for when the first pick finds no
      corner, optional otherwise): each curve keeps the part on the side where it was picked, and the first one is the
      curve the chamfer length and angle refer to; a path picked twice gets the corner between its first and its last
      segment, which closes it. Corners between a segment in the middle of a path and another curve (`SidePart`).
      Corners where a path crosses itself: the loop is cut off or kept alone, by the side of the pick (the tool before
      1.10 inserted the crossing as vertices). A tangential arc of a path between two segments is an existing fillet:
      picking it replaces it with the new radius. A fillet of radius 0 trims or extends both curves to their corner,
      and removes an existing fillet. Circular arcs are extended along their circle where they meet the other curve
      only when extended (`ExtendArc`); other curves than lines and arcs are still not extended, as before 1.10, where
      only lines and arcs could be. "All corners" of a path or polyline also takes the curves attached to its ends.
      Not tested in the running application: the order of the inputs when the first pick finds no corner.
    - [ ] Left as designed, unless the maintainer decides otherwise: several curves under the cursor are all
      trimmed, split or extended (the old tools offered a choice); every part of a corner gets the attributes of the
      first curve; a vertex where a third curve ends gets no corner (picking both curves will cover it).
  - [x] `ToolsCutOff`, `ToolsCutOffMultiple`, `ToolsRoundOff`, `ToolsRoundMultiple`, `ToolsTrim`, `ToolsTrimSplit` and
    `ToolsExpand` (internal, no longer started from the menu since 1.10) are removed (2026-12-22), after their
    functions came back in the actions above. Their texts stay in the string tables; of them only
    `ToolsCutOff.Object` and `ToolsTrimSplit.Object` are no longer used.

### Compared again on 2026-12-14 (ShapeIt develop 144a231, master b18aaf2)

29 commits since 9036b1e. Five of them (2026-12-04/05) were on a side branch and only reached `develop` with
1853b8c, so the merge of 2026-12-12 does not contain them. Every kernel change below is missing in master, and master
has the same code before the fix. ShapeIt's new BRep case files (OffsetBug4, OffsetBug5, HollowBug1, UniteBug29,
UniteBug30) are in ShapeIt's file format, which master does not read (NullReferenceException), so they have to be
converted like the earlier cases before they can run in `BRepRegressionTests`. Master's harness has no MakeHollow
operation yet (b34c416 adds it to ShapeIt's runner). Both are done since, see the second item below.

- [x] Port now, small, verified on master (2026-12-14, branch `claude/shapeit-kernel-fixes`). Each comes with a test that
  fails on master and passes with the fix:
  - `Arc2D.HitTest` (dc41b297, `Arc2DTests.HitTest_ArcEndingJustBelowTwoPi_...`). `Arc2D.GetExtent` has the same
    quadrant computation but handles a quadrant of 4 (`case 4`), so it needs no change; ShapeIt left it as well.
  - `ConicalSurface.GetOffsetSurface` and the shared 3d curve (2cff918e, `ConicalOffsetSurfaceTests` for both
    handednesses and both signs, `ConePlaneIntersectionTests.ReversingTheIntersectionReversesTheCurveOnTheSurfaceOnce`
    for an ellipse arc, a hyperbola, a parabola and the non-periodic cylinder).
  - `TetraederHull.Position` (d70926a6). Of ShapeIt's `PickDepthFilterTests` only `HelixPosition_IsDepthAlongTheBeam` is
    kernel code; the tests of ShapeIt's `PickDepthFilter` (part of the application, 751be30) are replaced by
    `HelixBehindSolid_IsBehindTheTopFace`, which compares the depths that filter compares.

  As found:
  - `Arc2D.HitTest` for arcs ending just below 2π (68c38ae): `Angle.Quadrant` yields 4 there and the switches fall
    into the default case. Reproduced on master: the arc from 180° to 360° - 1e-14 is hit by a rectangle at 45°;
    passes with `% 4`. Feeds `Border.GetPosition`/`Border.Clip`, so it can make boolean operations wrong (UniteBug30).
  - `ConicalSurface.GetOffsetSurface` for left-handed cones (the `ConicalSurface.cs` part of 71260e0). Reproduced on
    master: a cone with x, -y, z, offset 1, the offset point lies 2.0 off the offset surface (right-handed: 1e-15).
    Master's method is its own (with `out ModOp2D`), the fix is the same sign flip for a negative determinant.
    Affects `ShellExtensions.GetOffset`, `MakeHollow` and every offset of imported (often left-handed) cones.
  - The plane intersections of `ConicalSurface` and `NonPeriodicCylindricalSurface` give the `ProjectedCurve` the
    same 3d curve object as the `DualSurfaceCurve` (1e99c97): reversing the edge reverses the curve on the cone twice.
    Master has the identical three/one lines. One `Clone()` each.
  - `TetraederHull.Position` uses `DistLLWrongPar2`, whose beam parameter has the wrong sign (aab9d38; master's own
    comment says so): helices, `PipeContactCurve`s and surface curves behind a solid are picked as if in front.
    Port with ShapeIt's `PickDepthFilterTests`.
- [x] Port with the fillet/offset code, adapting to master: the rest of 71260e0 (`SweptCircleSurface.GetProjectedCurve`
  on the v seam, inner offset fillets, `OffsetCurve2D` as one curve), 1e99c97 (`OffsetCurve2D` returns a `Line2D` when
  straight in uv) and 2d5d046 (`TangentialPipeIntersection` of a pipe offset onto its spine hung forever in the
  `ParallelepipedHull`; exact pipe offset; exact end arcs of fillets). They fix offsets and `MakeHollow` that returned
  nothing or hung. Needs the converted case files as tests.

  Done on 2026-12-14 (branch `claude/shapeit-kernel-fixes`), the patches applied to master unchanged:
  - The case files (c5366f7c) are converted like the earlier ones: read with a kernel that still has ShapeIt's read
    paths (bf12479c, plus ShapeIt's `IJsonSerialize` read of `BSpline`, which 02bdb348 removed; ShapeIt writes 3D
    BSplines in that format, so they read as null without it), written with `Project.WriteToFile`, read back, and the
    metrics of every object compared; master reads the converted files with the same metrics. MakeHollow is in the
    harness (b34c416, text `Hollow: t`, open faces are the faces of `Operand1` with the style `Operand2`).
  - UniteBug30 comes from ShapeIt 68c38ae with its baseline: d3cb992 replaced the file by one without operands and
    text, which no longer matches that baseline. Red on master, green since the `Arc2D.HitTest` fix.
  - UniteBug29 (d3cb992) has no baseline in ShapeIt and gives no shell there. Here it is `KnownFail` with the same
    result; master's `BRepOperation` gives an inverted shell (volume -338), `MasterStatus` `KnownFail`.
  - The rest of 71260e0 (ba5a92e8): OffsetBug4 and HollowBug1 give no shell before and match ShapeIt's baselines after
    (to the tenth digit). Each of its three changes is needed for both cases.
  - The `Line2D` of 1e99c97 (2fc98114): master's boolean operation copes with the `BSpline2D` (HollowBug1 gives the
    same result without it, unlike in ShapeIt), but the offset curves on the cones were 0.054 off the offset cone.
    `MakeHollowOffsetArcTests` checks the curves.
  - 2d5d046 (28f10e74): OffsetBug5 ran 77 s and gave no shell, now 1 s and the baseline. Without the exact end arcs
    there is no shell, without the exact pipe offset two fillets are `OffsetSurface`s. The guard in
    `TangentialPipeIntersection` is not needed for this case in master (the exact pipe offset already returns null for
    the degenerate radius); kept as ShapeIt has it.
  - Found on the way, **also a bug in ShapeIt**: `SweptCircleSurface.Clone` recalculated the normal of the plane of the
    spine, which defines v. After a reflection that normal may point the other way, and the clone of a mirrored pipe
    face was another part of the pipe, off by the diameter (5e9c4d64, `SweptCircleSurfaceCloneTests`, which fail in
    ShapeIt develop 144a231 as well). Master's `BSpline.GetPlane` returns the opposite orientation for one pipe of
    OffsetBug5 and UniteBug29, ShapeIt's happens not to, so ShapeIt's cases do not show it. With the wrong clone the
    summary measured the input of OffsetBug5 as 25.5327 instead of 25.5383, and UniteBug29 threw
    `NotImplementedException` in `SweptCircleSurface.GetModified`. Worth porting back to ShapeIt.
- [x] Speed, port together with the above: `SurfaceIntersectionNewton.FootPoint` instead of MathNet's
  Levenberg-Marquardt in `SweptCircleSurface`/`HelicalSweepSurface.PositionOf` (682286a, ~6x per call, MakeHollow of
  HollowBug1 555 to 420 ms) and skipping the minimizer at an analytic foot point (2f241c2, 83 % fewer calls, ~13 %).
  Only fillets, offsets and hollows gain; the boolean operations do not use these surfaces.

  Done on 2026-12-14 (a0e2995d, 73bf26b5). `FootPoint` is `internal` here, not `public` as in ShapeIt:
  `SurfaceIntersectionNewton` is public in 1.10.1, and a new public method would be new API in a patch release.
  Measured in Release, net8.0, three alternating rounds of 15 runs in one process after a warm-up run, median of the
  medians, master before both -> after 2f241c2 -> after 682286a: MakeHollow of HollowBug1 1130 -> 1046 -> 813 ms,
  `GetOffset` of OffsetBug4 822 -> 607 -> 459 ms, of OffsetBug5 403 -> 368 -> 328 ms. The volumes of the results are
  identical to ten digits, the BRep baselines unchanged.
- [x] Checked after part 2 (Release, net8.0): `CADability.Tests` 1640 passed, 28 skipped, 0 failed. Against master
  b18aaf2 no test changed its outcome; the 32 new test cases pass, apart from the one skipped
  `MasterEngineMatchesBaselineVolume` of UniteBug29 (`MasterStatus` `KnownFail`). The boolean sweep gives 770 OK and
  22 LIMITATION again, 0 fixed, 0 broken, 0 changed. Fixes and speed only, no public API added: a patch release.
- [x] Port, master bug on .NET 8+: `ConstructAction` background tasks (f1028d6), ported unchanged (94b09f38) with the
  new `ConstructActionBackgroundTaskTests` (cancel, callback in the starting context with the result, wait, superseded
  task); all four fail on master. As in ShapeIt, `WaitForBackgroundTask` no longer sets the wait cursor, which needed a
  view and threw without one.
- [x] Checked after these ports (Release, net8.0): `CADability.Tests` 1624 passed, 27 skipped, 0 failed (master b18aaf2:
  1609 passed, 27 skipped); the difference is exactly the 15 new tests, no other test changed its outcome. The boolean
  sweep gives 770 OK and 22 LIMITATION on both, 0 fixed, 0 broken, 0 changed. Fixes only, no public API added: a patch
  release. Master calls `Thread.Abort`, which
  throws `PlatformNotSupportedException` on .NET Core/.NET 5+, in `CancelBackgroundTask`, `WaitForBackgroundTask` and
  `OnRemoveAction`, and `CopyMatrixObjects.BlockDone` sets the active object and property entries from the background
  thread. Changing a count of "copy as matrix" while the block is computed throws there. ShapeIt posts the callback to
  the starting `SynchronizationContext` and cancels cooperatively.
- [x] Worth porting, small: `Project.PrepareForPaste` (8630816): a face copied out of a solid keeps edges shared with
  its old faces, so after pasting its edges belong to phantom faces without a layer and cannot be snapped; master's
  paste in `SelectObjectsAction` has the old loop. Comes with `PasteTests`. Ported on 2026-12-14 (234cf2e1) with
  ShapeIt's `PasteTests` unchanged. `PrepareForPaste` is `internal` here (public in ShapeIt), so the patch release
  adds no API. Like ShapeIt, only the paste in `SelectObjectsAction` uses it; drag and drop in `ModelView` and the
  other places that insert copied objects are unchanged.
- [ ] Optional: `GeoObjectInput.SortByDepth` (935856b, off by default, picks the frontmost solid; useful together with
  the pick depth fix), `ISelectionAction` (fd99c50, only needed when an application replaces `SelectObjectsAction`;
  its null-safe casts are a small gain), the switch between global and drawing plane coordinates in point and vector
  properties (031acf5, a UI feature with new strings), hotspots drawn above the highlighting (70c9460).
- Not needed: the commented-out assertion in `Face.ReplaceEdge` (d3cb992, Debug only), the ShapeIt and Avalonia UI
  commits (SelectAction, ModellingPropertyEntries, Feedback, shortcuts, MainForm).

### Compared again on 2026-12-21 (ShapeIt develop a422e9b, master 0270299)

13 commits since 144a231, the last one from 2026-12-16. Six kernel changes in five files, all missing in master, and
master has the same code before each fix. No speed changes. Checked in a scratch tree: ShapeIt's kernel diff
(`CADability/` of 144a231..a422e9b) applies to master unchanged, and ShapeIt's new tests in
`HelicalSweepSurfaceTests` and `MakeHelicalSolidTests` were taken over (both files exist in master with fewer tests).
Release, net10.0: 18 of their 38 cases fail on master, all 38 pass with the diff. The full `CADability.Tests` run with
the diff alone: 3424 passed, 15 skipped, 8 failed (four of master's helicoid cases, see the `PositionOf` item, and
the new BRep cases before they were converted and their baselines set).

- [x] Ported on 2026-12-21 (same branch), ShapeIt's diff of `CADability/` unchanged except for `PositionOf`, with
  ShapeIt's new tests in `HelicalSweepSurfaceTests` and `MakeHelicalSolidTests`; fixes only, no public API added (released with 2.1.0, see the release entry):
  - `SweptCircleSurface.SameGeometry` compares the absolute radii (a5e9e7b). UniteBug29, `KnownFail` here since
    2026-12-14, gives one closed shell now and is `Ok`, baseline regenerated: 72 faces, volume 2538.8097 against
    2538.8085 in ShapeIt's baseline of d574291 (5e-7 relative).
  - `Make3D.MakeHelicalSolid(Face, ...)` with a negative pitch, a negative height or `rightHanded == false`
    (bfe3461), wrong or inverted shell before (`AllSignsOfPitchAndHeight_GiveTheExactSolid`,
    `RightHandedFalse_IsTheSameAsTheNegativePitch`); a pitch or height of 0 returns null. Master's own UI does not
    call it (`Constr3DScrewPath` uses the internal `Solid` overloads without `HelicalSweepSurface`).
  - `HelicalSweepSurface.GetModified` scales the pitch and flips it for a reflection (2cd5b11), and `SameGeometry`
    respects a reversed profile (da9c788).
  - `Ellipse.PositionOf` normalizes a start parameter several periods away (c443959). No test of its own in ShapeIt;
    covered by the helical tests.
  - `FilletChains` connects edges where more than two tangential fillet edges meet in one vertex (5c59a1e).
    ExpandBug1 converted from ShapeIt's file format (read once with a temporary read path for the plain array
    `PeriodsBeyondStoredUv` of ShapeIt's `ProjectedCurve`, written with `Project.WriteToFile`; master reads the
    converted file, input and result match ShapeIt's baseline). Throws without the fix, `Ok` with it.
- [x] Ported with an adaptation: the `PositionOf` part of da9c788 (foot points of a point beside the surface, e.g. on
  the spine of a fillet, preferring positions on the profile over its extension). Taken over as it is, it broke
  master's `PiecewiseRuledTriangulationTests`: for "helicoidStraightPolyline" the point at (0.125, π) was found at
  (0.8735, 0.0885), off the surface. The intersection of the cylinder through the point with a straight polyline
  through the axis finds only one of the two points, and the start position ShapeIt computes from the angle then
  leads the foot point astray, while the old start position (v from the distance along the axis alone) reaches the
  point. Now both kinds of start positions are made for every intersection and tried in the order of ShapeIt's rank
  until one ends on the profile and on the surface; otherwise the best result is taken, ranked the same way
  (`RankOfPosition`). The usual case still needs one foot point. **Probably a bug in ShapeIt as well** (it has no such
  test); worth reporting back.
  The triangle counts of `APolylineIsTriangulatedLikeAPath("helicoidBent", ...)` (85 instead of 86) had another cause:
  the helicoid touches itself in (50, 0, 20), which is both the corner (1, 0) and the corner (0, π) of the face.
  `Edge.GetTriangulationBasis` found the corners of an edge whose 3d curve is a `Path` or `Polyline` with
  `Surface.PositionOf`, and the old `PositionOf` returned the right corner only by the rounding noise. Now a corner
  that `PositionOf` puts off the edge is taken from the parameter of the 3d curve.
- [x] RoundEdgesBug2 (fillet of radius 1 on the ten half turns of a thread, from ShapeIt, was `Skip` in
  `cases.json` with ShapeIt's baseline; #679). ShapeIt's kernel (develop a422e9b) gives the baseline in 19 s (measured
  here with master's `BRepCase` compiled against ShapeIt's kernel). Master with all the ports above ran 4 min 14 s and
  then threw `EllipseException` (`SetStartPointFailed`) in `Ellipse.set_EndPoint`, from `Shell.RecalcEdges` in the
  `BooleanOperation` of `BlendEdges.createDeadEndExtension`. Cause: `OffsetSurface.Derivative2At` returned the point
  and the derivatives of the base surface instead of those of the offset surface. `RoundEdges.MakeFilletPiece` finds
  the ends of the spine with `SurfaceIntersectionFootPoint.TryFootPointOnIntersectionCurveLM` on the two offset
  surfaces of the flanks, and that iteration evaluates its residual with `Derivative2At`: started at the crest of the
  thread, where the two base surfaces meet, it saw a residual of 0 and reported convergence, while the offset points
  (`PointAt`) were 1.9 apart. The spine end was the crest moved by the radius along one normal, the contact point on
  that flank was the crest itself, the side curves of the end faces had no length, and the fillet tools were sewn
  without them (end faces with a single edge). The boolean operation then merged distinct vertices. Now
  `OffsetSurface.Derivative2At` returns `PointAt`, `UDirection` and `VDirection` of the offset surface, and as
  second derivatives central differences of `UDirection` and `VDirection` (the second differences of points that
  `ISurfaceImpl.Derivative2At` makes were 0.006 off on the thread, see `OffsetSurfaceDerivativeTests`): the spine end
  is 1 from both flanks, and the case gives the baseline in 18 s.
  The slow `AssertOutwardOrientation` noted before was a consequence of the broken tools (points off the
  `SweptCircleSurface` near the ends of the spine, which `ProjectedCurve.PointAt` cannot project); with correct tools
  master's exact projection costs nothing noticeable here, so `ProjectedCurve.PointAt` stays as it is (#525).
- [x] `PropertyPage.Remove` in `CADability.Forms` removed `rootProperties[toRemove.Index]`, but `Index` is the index
  among the visible entries: with an expanded root entry before it, the wrong root entry was removed (de56db1/d8f0a30).
  Ported (master's only caller removes the single root entry of the action page, so master's own UI was not
  affected). Builds; not tested, `CADability.Forms` runs on Windows only. Setting `Selected = null` (the other part
  of those commits) needs no change here.
- [x] Checked after the ports (Release, net10.0): `CADability.Tests` 3621 passed, 15 skipped, 0 failed. The boolean
  sweep gives 3163 OK and 137 LIMITATION, 0 fixed, 0 broken, 0 changed against `baseline.csv`. Fixes only, no public
  API added: meant for a patch release 2.0.2, released with 2.1.0 instead because master had new public API from #619.
- Not needed: the ShapeIt and Avalonia UI commits (modelling property page, hotspot tooltips, subtracted solids
  entry, a2449fc: master has no modelling page that extrudes a closed path), and the removal of UniteBug30 in ShapeIt
  (26425b6): master keeps it, it is green here since the `Arc2D.HitTest` fix.

### Compared again on 2026-12-28 (ShapeIt develop ca56330, master d0c6d868)

7 commits since a422e9b, the last one from 2026-12-21. No speed changes.

- [x] Ported on 2026-12-28 with ShapeIt's tests, fixes only, no public API added:
  - `SweptCircleSurface.GetModified` and `Modify` keep the uv parametrization (2ce166b). `GetModified` recalculated the
    normal of the plane of the spine, which may come out reversed, and a reflection reversed the sense of rotation of the
    circles, while the 2d curves of the edges stayed as they were. Two united cylinders with a fillet of radius 4 along the
    intersection were inconsistent after a rotation or reflection, with a volume 1 to 5 % off. A reflection now makes the
    radius negative; not in ShapeIt: `SweptCircleSurface.GetDualSurfaceCurves` and the test for a tangential intersection in
    `Surfaces` compared the distance of the spine with the signed radius and now use the absolute one.
    `SweptCircleSurfaceModifyTests`.
  - `ISurfaceImpl.Approximate` limits the number of grid points instead of the 400 intervals per direction (8826579).
    Adapted, because master refines up to a budget instead of giving up: a direction gets more than 400 intervals from what
    the other one leaves of 401 x 401 points. The flank of a thread with 50 turns was 4.5e-3 off in the STEP export, now
    within 1e-6. `ApproximateUsesTheAllowedIntervals` uses a surface that needs both directions now.
- [ ] `release/1.x` has the same code in both places (read, not run). The fillet fix gives wrong results without it, so it
  qualifies for a 1.11.x patch release.
- [ ] `Settings.AddSetting` and `RemoveSetting` don't refresh the cached sub-entries, so a setting added after the property
  page was built is not shown (36ce6c3, the kernel part is two calls of `RefreshSubentries`).
- [ ] `Make3D.MakeRuledSolid` and `MakeRuledShell` modify the paths they are given; ShapeIt works on clones (ca56330).
- Left as it is: the pairing of paths with different numbers of segments by the smallest area (ca56330). Master pairs them
  by their relative length since #411; both give valid solids of a different shape, and a change would alter existing
  results. The correction at the poles in `NurbsSurface.GetProjectedCurve` of the same commit: the STEP file of ShapeIt's
  test solid, which has a cone with a pole, is imported correctly by master (6 faces, closed, consistent, exact volume).
- Not needed: the automatic backup of the Avalonia application (356566a) and the RPC commands (1f3b7d8, c2f125c).

## CADability 1.11 (preparing 2.0)

- [x] `[Obsolete]` markers (2026-12-14) on what 2.0 removes and what an
  application can already replace in 1.x, with the replacement in the
  message: 22 types and 38 members, listed in `RELEASE-NOTES-1.11.0.md`. Not
  marked: the renames of 2.0 (`BoundingCube`, `GetShowProperties`), the
  GDI+ types in `IPaintTo3D`, `IUIService`, `Picture` and `Icon`,
  `PaintEventArgs.Graphics`, and the types that `IShowProperty` uses in its
  signatures (`IPropertyTreeView`, `StateChangedDelegate`,
  `ShowPropertyEntryType`, `ShowPropertyLabelFlags`), because 1.x has no
  replacement, so the warning could not be fixed. `HashSetExtensions` and
  `Extension` are marked at each method as well, because the compiler does not
  warn about a call in extension syntax to a method of an obsolete class. The
  review of PR #600 found these. The kernel suppresses
  CS0612, CS0618 and CS0672 for its own uses, CADability.Forms CS0618 for the
  Win32 and OpenGL bindings it takes over in 2.0, and the tests that test the
  marked code disable CS0618 in their file.
- [x] Fixes found while preparing 2.0 that 1.10 has too (2026-12-14), each
  with a test that fails on 1.10.1: `SplitByPlane` with a plane that only
  touches the solid (now with `BooleanOperation`, which also keeps a solid
  whose bounding box the plane cuts, but not the solid), a JSON file with a CADability
  type this version does not know, renaming in the property page
  (`IShowPropertyImpl.EndEdit`, `PropertyEntryImpl.EndEdit` no longer throws),
  `PropertyEntryChangedStateEvent` of `IShowPropertyImpl` entries, the clean-up
  of entries in the `Removed` that nothing called, and the name of a new
  animated view. Not taken over: the message box in the constructor of
  `PaintToOpenGLException` stays, since 1.x switches it off with the setting
  `DontUse.WindowsForms`.
- [x] `SweptCircleSurface.Clone` keeps the normal (2026-12-14, from
  `claude/shapeit-kernel-fixes` 5e9c4d64, where the ShapeIt case OffsetBug5
  showed it): the clone of a mirrored pipe was off by its diameter.
  `SweptCircleSurfaceCloneTests` fail on 1.10.1. ShapeIt has the same bug.
- [x] Release 1.11.0 from master before the 2.0 pull request is merged
  (2026-12-14: tag `v1.11.0` on 9ee4ffcf, on nuget.org with symbols, GitHub
  release with the text of `RELEASE-NOTES-1.11.0.md`).
- [x] Master (with 1.11) merged into the 2.0 branch (2026-12-14). 2.0's
  version won in every conflict: it already had each fix of 1.11 in its own
  form, and the `[Obsolete]` markers, the warning suppressions for them and
  `PropertyEntryEditTests` (which tests `IShowPropertyImpl`) do not apply to
  2.0. `ForwardCompatibilityTests` and `RELEASE-NOTES-1.11.0.md` came over.
- [x] `claude/shapeit-kernel-fixes` (the ShapeIt ports of 2026-12-14 above) merged into the 2.0 branch
  (2026-12-18) instead of a 1.11.1. The BRep cases came over without the `MasterStatus` markers, which 2.0 no longer
  has; the fixes are in `RELEASE-NOTES-2.0.0.md`.
- [x] Release 1.11.1 from master (#609, merged 2026-12-19): the fixes on
  master since 1.11.0, #603 to #607, and ACadSharp 3.8.94 instead of 3.8.49.
  Published 2026-12-19: tag `v1.11.1` on d797a3ca, on nuget.org with
  symbols, GitHub release with the text of `RELEASE-NOTES-1.11.1.md`. Master merged into the 2.0 branch
  (2026-12-19): only the version and this file conflicted, 2.0 keeps its
  version.

## Documentation

- [x] The about 440 broken doc comments (wrong `param` names, unresolved
  `cref`s, malformed XML) are fixed and the warnings CS1570 to CS1587 and
  CS1734 are no longer suppressed; only CS1591 (no doc comment) stays in
  `NoWarn`. There is a "Getting started" article with code for the main
  entry points, and `Make3D`, the boolean operations of `Solid`, the import
  and export methods of `Project`, `Model.Add` and the STEP and STL classes
  are documented (#403).
- [x] Content, see #403: the 116 empty and the 136 German summaries are
  written and translated, the public members that only had `param` tags have
  a summary, and the about 1,200 "Overrides ..." / "Implements ..." summaries
  are `<inheritdoc/>` now, so the pages of the overrides show the description
  of the base member (docfx resolves it, also over two levels; the base
  members in `IGeoObject`, `IGeoObjectImpl`, `ISurface`, `IShowProperty` and
  `IPropertyEntry` were documented for that). The 76 `GetObjectData`
  implementations say what the binary serialization is still for.
- [x] Coverage, see #403: the GeoObject types, the attributes and their
  lists, `Model`, `Project`, the views, the geometry basics, the surfaces,
  the 2d curves and shapes, the import and export classes, the property
  classes and the actions are documented, the about 900 overrides without a
  comment are `<inheritdoc/>`, and every public type has a summary. Of the
  about 14,500 public types and members docfx lists, about 850 (6 %) have no
  doc comment now, down from about 9,100 (63 %). They are members of
  internal helpers (`Polynom`, `BRepIntersection`, `QuadTree`,
  `JsonSerialize`, `ExtendedEntityData`...), so CS1591 stays in `NoWarn`;
  the Win32 constants in `FormsSubst.cs` mirror the C headers and suppress
  CS1591 with a pragma (the about 4,400 OpenGL constants of `OpenGL.cs` left
  the kernel with version 2.0).
  CADability.Forms still has 139 members without a comment.

## CADability 2.0 (breaking changes)

Collected for the next major version; #256 is the public discussion. Version
2.0 is meant to cut off old habits: what is only kept for history goes. Items
marked "proposed" are candidates found on the way and still need a decision.

- [x] Reading the binary format of CADability 1.x (BinaryFormatter) is moved
  into the separate package `CADability.LegacyBinary` (branch
  `claude/pensive-turing-m8yw1g`). CADability itself reads and writes only
  JSON. Removed from CADability: `Project.WriteToStream`, `ReadFromStream`,
  `SerializeObject`, `DeserializeObject`, `SerializeDeserialize` (DEBUG),
  `BindToTypeEvent`/`BindToTypeDelegate`, `DebuggerContainer.SerializeAndDeserialize`
  and the internal binders and placeholder classes. New in CADability:
  `Project.LegacyBinaryReader` (the hook the package sets),
  `BinaryFormatNotSupportedException` (thrown by `Project.ReadFromFile` for a
  binary file when the package is not registered or the runtime has no
  BinaryFormatter) and `RenamedTypes.LegacySubstitute` (the GDI+ substitutes
  of #412, shared by both readers). The package: `BinaryProjectFormat.Register()`,
  `Read(Stream)`, `IsSupported`, `BindToType`; it binds the types of
  CADability to the loaded assembly whatever version a file names (the
  FileLoadException detour of strong-named assemblies on .NET Framework is
  gone) and keeps the second attempt with the old type names (`Condor.*`,
  the attribute classes before their namespace). The conversion of very old
  files with `cdbFixFw2.exe` is dropped: CADability started that program when
  it found it next to `CADability.dll`, but it was never published, and a
  library should not start a program it happens to find.
  `ISerializable` stays: the JSON format writes 20 types through it.
  Migration for applications: reference the package, call `Register()` once,
  replace `Project.ReadFromStream` by `BinaryProjectFormat.Read` and
  `Project.BindToTypeEvent` by `BinaryProjectFormat.BindToType`.
- [x] Renamed `BoundingCube` to `BoundingBox` (decided 2026-12-13: an axis
  parallel box, not a cube), together with `EmptyBoundingCube` ->
  `BoundingBox.Empty`, `InfiniteBoundingCube` -> `BoundingBox.Infinite`,
  `UnitBoundingCube` -> `BoundingBox.UnitCube` (read-only now, it was a
  mutable public static field), `GetBoundingCube()` -> `GetBoundingBox()`,
  `HitBoundingCube` -> `HitBoundingBox`, `AllBoundingCubes` ->
  `AllBoundingBoxes`, and the parameters named `boundingCube`. An
  `[Obsolete(..., error: true)] struct BoundingCube` stays so that code of 1.x
  gets a compiler error that names the replacements. Files: `RenamedTypes`
  maps the old name when reading, now also as element type and as argument
  of a generic type (JSON and the binary reader of `CADability.LegacyBinary`),
  and `RenamedTypes.NameToWrite` makes the JSON writer keep writing
  `CADability.BoundingCube`, so that 1.x reads files of 2.0. Drop that entry
  of `writtenAs` once 1.x no longer matters. Tests: `BoundingBoxRenameTests`.

- [x] Cleanup without a break (2026-12-13): removed the eight source files
  that were excluded from the build (`SelectActionContextMenu.cs`, the three
  `Parametrics*Action.cs`, `Scripting.cs`, `Tangulation.cs`, the core's unused
  `OpenGlList.cs`, `TriangulationSmoothing.cs`, about 2,900 lines) and their
  exclusions in the csproj, the dead `#if` branches of symbols that are
  defined nowhere (`PARALLEL`, `NET_45`, `USENONPRIODICSURFACES`, `DEBUGT`,
  `MATHNET` in `ToroidalSurface`) and the never queried defines `NET4X` and
  `x...` placeholders, the checked in `CADability.xml` (the build writes its
  own), `CADability.Forms/CADability - Backup.Forms.csproj`,
  `CADability.Forms/log.txt`, `OffsetSurface.max.txt`, the Jekyll
  `_config.yml`, and the REUSE annotations and the EPL license of netDxf and
  PowerCollections, whose code is gone. Kept on purpose: the manual debug
  switches `DEBUGCURVE`, `DEBUG_OPENGL`, `DEBUGx`, and in code taken over from
  ShapeIt `MATHNET`, `MATHNETx` and `WEBASSEMBLY` (defined in ShapeIt), so
  that later ports stay simple. The release build still defines no `TRACE`.
- [x] `CADability.LegacyBinary` no longer maps the classes
  `ErsaCAD.EDC_ProzessPunkt` and `ErsaCAD.EDC_PositionierBahn` of one
  customer onto a placeholder block; an application that needs this uses
  `BinaryProjectFormat.BindToType`.
- [x] Removed `ImportCondor4Exception` (`ImportCondor4.cs`), the last public
  remainder of the CONDOR 4 import, used nowhere, and `FinishDeserialization`
  with `IFinishDeserialization`, "[Deprecated]" in their own documentation and
  from the era of the BinaryFormatter; only comments still named them.
- [x] .NET 10 (2026-12-13; .NET 8 is out of support since 2026-11-10): the
  packages stay `netstandard2.0`, so that .NET Framework 4.8 keeps working;
  CADability.Forms, CADability.App and the test projects target `net10.0`
  (`net10.0-windows`), the CI installs only the .NET 10 SDK.
  `CADability.LegacyBinary` targets `netstandard2.0;net10.0`: for net10.0 it
  depends on `System.Runtime.Serialization.Formatters`, which brings the
  BinaryFormatter back, so binary files are read on .NET 10 as on .NET 8 when
  the application sets `EnableUnsafeBinaryFormatterSerialization`. The new
  WinForms analyzer of .NET 10 (WFO1000) required designer serialization
  attributes on the public properties of the controls; `CadForm` overrides
  `OnFormClosing` instead of the obsolete `OnClosing`.
- [x] Removed the setting `DontUse.WindowsForms` (2026-12-13), a switch from
  the time the kernel used Windows Forms itself. Whether there is a user
  interface is now decided by the frame: `Project.SaveModified` and the
  question before removing an attribute that is in use ask only when
  `Frame?.UIService` exists (without one, as before with the setting, the
  project is saved and the attribute removed without asking); the progress
  bar of reading a file already does nothing without a frame.
  `PaintToOpenGLException` no longer shows a message box from its
  constructor; the exception reaches the caller.
- [x] Removed the 92 `[Obsolete]` members (2026-12-13): the old event and
  delegate API of the property entries (`DoubleProperty`, `LengthProperty`,
  `AngleProperty`, `GeoPointProperty`, `GeoVectorProperty`, `StringProperty`:
  `Set...Event`/`Get...Event`, `LockedChangedEvent`, `LabelChangedEvent`,
  `CheckMouseButton`, the constructors with `autoModifyWithMouse`, ...), the
  unimplemented members of `Make3D` (`MakeOffset`, `Difference`,
  `Intersection(Shell, Solid)`, `PlaneIntersection`, `GetShape(s)`,
  `ImportDtk`, `Curtail`, `RemoveBoundaryOffset`, `MakePrismMiter` with a
  point array), `ISurface.DerivationAt`/`Derivation2At` (use
  `DerivativeAt`/`Derivative2At`), the GDI+ members of `Picture` and `Icon`
  (`Bitmap`, `Set(Bitmap, ...)`, `SetBitmapNoUndo`), `Layout.pageSettings`,
  `Face.Intersect(Face)` (use `GetInnerIntersection`),
  `BoundingRect.InflateRelative`, `Shell.GetOffset` with `parallelEdges`, the
  `ProjectedCurve` constructor with a precision,
  `GeneralCurve.MakeTetraederHull`, the placeholder action `Measure`, and an
  unused private method of `BRepOperation`.
  `InterpolatedDualSurfaceCurve.ProjectedCurve` is internal now instead of
  obsolete: it is the format in which files stay readable by 1.9.2.
- [x] Removed `Make3D.ImportSTL(string)`, which read the header of the file
  and threw (use the class `ImportSTL`), with its private helpers, and the
  parameter `autoModifyWithMouse` of the constructors of `AngleProperty`,
  `DoubleProperty`, `GeoPointProperty`, `GeoVectorProperty` and
  `LengthProperty`, which was not evaluated.
- [x] Removed `Make3D.GetDtkFileType`, which always returned "error: dtk is
  not installed", the last remainder of an import through the external DTK
  library (presumably Datakit), which was never part of CADability.
- [x] Removed `Picture.SetImageDataNoUndo` (2026-12-17), the byte[] successor
  of `SetBitmapNoUndo` since 1.8.0. Its name hid that it also skipped the
  change events, so views did not repaint the picture, nothing called it,
  and it was the only public `...NoUndo` setter. The setter of `ImageData`
  replaces it. The migration table of the release notes now names an
  alternative for every removed member.
- [x] Removed `BRepOperation` (2026-12-13): `BRepIntersection.cs` (about
  11,900 lines, with the public classes `BRepOperation`, `BRepItem`,
  `CollisionDetection` and `BRepTester`, all unused or only used by
  `BRepOperation`), `Graph.cs`, the environment variable
  `CADABILITY_BOOLEAN_ENGINE` and the internal methods only the old engine
  called (`Shell.DisconnectSingularEdges`/`SplitSingularFaces`,
  `Face.SplitSeam`/`SplitUv`/`SeperateEdge`/`FindEdgeChain`/
  `HitTestWithoutEdges`/`CloneWithVertices`, `Edge.FindLoop`/
  `SurfaceChanged`, `Surfaces.IntersectInnerLoops`,
  `Border.OutlineContainsPoint`, `InterpolatedDualSurfaceCurve.
  CheckSurfaceParameters`). `Solid.SplitByPlane` uses
  `BooleanOperation.SplitByPlane` now; measured before the switch on a box
  and a cylinder with horizontal, reversed and oblique planes: the same parts
  in the same order with the same volumes. Fixed on the way:
  `BooleanOperation.SplitByPlane` with a plane that does not cut the shell
  returned no part at all, so the interactive split (`SplitSolidByPlane`)
  removed the solid from the model; it returns the whole shell as the part of
  its side now, and `Solid.SplitByPlane` a single copy as documented (the old
  engine threw a NullReferenceException for a plane touching a face). A plane
  that cuts the bounding box but not the solid (a sphere, a torus, a rotated
  box) still returned nothing until the review of the 1.11 pull request #600
  found it; such a shell is now classified by points on its vertices, edges
  and faces. The regression suite lost `MasterEngineMatchesBaselineVolume` and the
  `MasterStatus`/`MasterComment`/`MasterUnstable` markers of cases.json, the
  boolean sweep its `LIMITATION` for the old engine's untouched difference.
  Public methods that only the old engine called stay as API:
  `Edge.CloneReplaceFace`, `Face.GetInnerIntersection`,
  `Face.SplitSingularFace`, `BoundingBox.IsOnBounds`,
  `GaussNewtonMinimizer.ThreeCurveIntersection`.
- [x] `SweptCircleSurface.Clone` keeps the normal (2026-12-14, from
  `claude/shapeit-kernel-fixes` 5e9c4d64, where the ShapeIt case OffsetBug5
  showed it): the clone of a mirrored pipe was off by its diameter.
  `SweptCircleSurfaceCloneTests` fail without the fix. ShapeIt has the same
  bug.
- [x] Moved `OpenGL.cs` (52,000 lines of Win32 and OpenGL bindings: `Gl`,
  `Glu`, `Wgl`, `User`, `Kernel`) and `Gdi.cs` out of the kernel into
  CADability.Forms (2026-12-13). They are `internal` types of namespace
  `CADability.Forms` now, not public types of `CADability`: P/Invoke
  bindings are no CADability API, and only the OpenGL display of
  CADability.Forms uses them. Applications that called `CADability.Gl` and
  the others (LogiCAL's own `PaintToOpenGL` and `OpenGLRendererBackend`
  do) need bindings of their own. `Gdi` lost its unused copies of
  `GetCharABCWidths`, `GetCharWidth32`, `GetKerningPairs` and their
  structures, which `GdiFontProvider` declares itself. Removed
  `OpenGlCustomize` with its `SetProjectionEvent`: the event was never raised,
  the call in the OpenGL display had been commented out. The kernel file with
  `IPaintTo3D` is `PaintTo3D.cs` now (was `PaintToOpenGl.cs`), it has no
  OpenGL left.
- [ ] Proposed: a modern renderer. The OpenGL renderer of CADability.Forms is
  OpenGL 1.1 (fixed function, display lists); a modern `IPaintTo3D` could
  take the design of the Direct3D 11 renderer of LogiCAL (vertex buffers,
  line patterns in the pixel shader, WARP fallback) and get an OpenGL
  3.3/WebGL backend.
- [x] Dropped `System.Drawing.Common` 6.0.0 from the kernel (2026-12-13; it
  is Windows only since .NET 7). `Color`, `Point(F)`, `Rectangle(F)` and
  `Size(F)` stay: they are part of netstandard2.0 and work everywhere (ShapeIt
  replaced them too in 82d54ba, which master does not follow). Changed:
  images are `RasterImage` (the bytes of a PNG, JPEG, GIF or BMP file with
  their size; the paint interface decodes them and caches per instance) in
  `IPaintTo3D` (`PrepareIcon`, `PrepareBitmap`, `RectangularBitmap`,
  `DisplayIcon`, `DisplayBitmap`), `IUIService.GetBitmap` and the hot spot
  icons of the actions; the style of a text is `Substitutes.FontStyle` (the
  values and names of System.Drawing: a text writes its style as the plain
  name, e.g. `"Bold, Italic"`, which 1.x parses as before; where a type name
  is written, `RenamedTypes` keeps `System.Drawing.FontStyle`).
  `IUIService` prints with the neutral `PageSetup`: `ShowPageSetupDlg` and
  `ShowPrintDlg` take and return one, the new `Print(IView, PageSetup)`
  replaces `CreatePaintInterface`, `LayoutView.Print(PrintDocument)` became
  `Print()` with the new property `LayoutView.PageSetup`, and
  `GDI2DView.PrintSinglePage(PrintDocument)` became `PrintSinglePage()`
  (`GDI2DView` was removed afterwards, see below).
  Moved to CADability.Forms (namespace `CADability.Forms`; later on into
  the package `CADability.Printing.Gdi`, see below): `PrintToGDI`,
  the GDI+ printing of layouts (`GdiPrinting`, with `PageSetup`
  <-> `PageSettings`), `AddToGraphicsPath` of the 2d curves, `Border` and
  `SimpleShape`, `CompoundShape.CreateGraphicsPath` and
  `ModOp2D.Matrix2D` as extension methods (`GdiGeometry`, the latter as
  `ToGdiMatrix()`), and `Picture.Clip` (`GdiImages`, which also converts
  between `RasterImage` and GDI+ images and reads other image formats such as
  TIFF). Removed: `ICurve2D.AddToGraphicsPath`, the dead helpers
  `PaintTo3D.PointSymbol`/`PreparePointSymbol` and `OpenGlCustomize.PaintToBitmap`
  (which threw), `ModelView.GetContentsAsBitmap` (returned null),
  `IPropertyTreeView.SetFont`, `PaintEventArgs.Graphics`, the
  `IShowPropertyImpl.Selected...Color` remnants of the old control centre,
  `Project.PrintDocument` and the setting `DontSave.System.Drawing` (layouts
  and GDI views no longer contain GDI+ objects). The kernel reads PNG, JPEG,
  GIF and BMP images only; a picture from a TIFF file goes through
  `GdiImages.ReadImageFile` of CADability.Forms. SVG hex colours are parsed
  without `ColorTranslator` (also `#RGBA` and `#RRGGBBAA` as in CSS).
  Renderers outside this repository (e.g. the Direct3D renderer of LogiCAL)
  have to adapt to the new `IPaintTo3D` signatures. Tests:
  `KernelWithoutGdiTests`, `PictureImageTests`, `PageSetupTests` (Windows).
- [x] Removed `GDI2DView`, the 2D view of version 1.x drawn with GDI+
  instead of OpenGL (1,754 lines). Its display in `CadCanvas` (`PaintToGDI`)
  was incomplete (no points, no bitmaps, NURBS threw), it duplicated the
  logic of `ModelView`, and nothing referred to it except the menu entry
  "New GDI view". Removed with it: `Project.GdiViews`, the menu entries
  `MenuId.View.NewGDIView` and `MenuId.GDI2DView.*` with their strings, the
  `PrintToGDI(GDI2DView)` constructor, `PrintToGDI.PrintSinglePage` and
  `GdiPrinting.PrintSinglePage`. Files that contain such views are still
  read; the views are dropped (JSON skips the unknown type, the legacy binary
  reader maps it to a placeholder). A written JSON file still contains an
  empty `"GdiViews":[]`, because CADability 1.x uses the list without a null
  check. The JSON reader threw an
  `ArgumentNullException` for any CADability type without `$Assembly` that
  no longer exists; it now reads such an object as a `JsonProxyType` like
  other unknown types. Test: `GDI2DViewRemovalTests`. Also
  fixed on the way: `Project.GetNewAnimatedViewName` used the name pattern of
  the GDI views on a name collision.
- [x] Removed `ParametricsDistanceActionOld` (776 lines, "should be replaced
  by ParametricsDistanceAction" in its own documentation) and the context
  menus that created it, none of which was called since the merge of the
  ShapeIt kernel: the internal `GetContextMenu(IFrame)` of `Face`, `Edge`,
  `Shell` and `Solid`, with the helper classes only they used (`SetSelection`,
  `Shell.ShellToSolid`, `Solid.BRepOpAction` and the public `BRepOpWith`),
  their six texts (`MenuId.Solid.Hide`, `MenuId.MakeTransparent`,
  `MenuId.MakeOpaque`, `MenuId.Remove`, `MenuId.Selection.Set`,
  `MenuId.Selection.Add`), and `ISurface.GetContextMenuForParametrics`,
  which nothing called (the default returned an empty menu,
  `ScaledSurface` threw). The context menu that offered the parametric
  actions, ShapeIt's `SelectActionContextMenu.cs`, was never compiled in
  master (ShapeIt excludes it as well) and was deleted with the dead files.
  ShapeIt does not use the old action either. "Shell to solid" keeps working
  through `MenuId.Solid.ShellToSolid` of `Shell`.
- [x] Removed the dead `IPropertyTreeView` (the interface of the property
  tree of 1.x, implemented by nothing since `PropertyPage`) with everything
  that only existed for it: `FocusChangedDelegate`, `EditingDelegate`,
  `IShowProperty.Added(IPropertyTreeView)` and `Removed(IPropertyTreeView)`,
  `FrameImpl.FocusChanged`, `IShowProperty.OwnerDrawHeight` (never read) and
  the internal tool tip inhibition of `IShowPropertyImpl`, which had no
  effect. `BlockRef`, `LayoutView` and `MultiViewProperty` overrode
  `Removed(IPropertyTreeView)` to unsubscribe their handlers, which therefore
  never happened; they override `Removed(IPropertyPage)` now.
- [x] Removed the interface `IShowProperty` of 1.x. `IShowPropertyImpl`
  stays as a base class under its old name, so that derived classes need few
  changes, but implements only `IPropertyEntry`: the 38 classes derived from
  it override `Flags` and `SubItems` instead of `LabelType`, `EntryType`,
  `SubEntriesCount` and `SubEntries` (converted by script; the flags are the
  same bit for bit, `ShowPropertyLabelFlags.Editable` is
  `PropertyEntryType.LabelEditable`). Removed with it: `ShowPropertyLabelFlags`,
  `ShowPropertyEntryType`, `StateChangedDelegate`, `MouseButtonMode`, the
  dummy implementation in `PropertyEntryImpl` (with `SubEntries` and the
  `StateChangedEvent` forwarder of #432), `StateChangedArgs.SelectedChild`
  and `State.SubEntrySelected` (never raised), and the adapters
  `IPropertyPage.GetParent`, `IsOpen`, `ActiveView` and `GetFrame`.
  `IView.GetShowProperties`, `HatchStyle.GetShowProperty` and the other
  methods that returned `IShowProperty` return `IPropertyEntry` (and were
  renamed afterwards, see below). Fixed on
  the way: renaming a model, a layout view, a layout patch or a schedule in
  the property page did nothing (`IShowPropertyImpl` ignored `EndEdit`), and
  handlers added through `IPropertyEntry.PropertyEntryChangedStateEvent` to
  these entries were never called. Tests: `ShowPropertyImplTests`. Not tried
  by hand: the Windows Forms property page (no Windows in the cloud).
- [x] Removed `IShowPropertyImpl` as well: the 37 classes derived from it
  derive from `PropertyEntryImpl` now, so there is one base class for
  property entries (a 38th, `LayerListEntry`, was commented out and is
  deleted). `PropertyEntryImpl` got what they needed: `LabelChanged` called
  from `EndEdit` after an edited label (before, `EndEdit` threw), `ShowOpen`,
  a public `Frame` with `FrameImpl.MainFrame` as last fallback, and a
  `LabelText` that falls back to the string table; `Label` no longer throws
  without text and resource id. Behaviour that changes for the moved
  classes: `Refresh()` redraws, `Removed` ends the undo context, `Added`
  and `Removed` raise their state events. The file `IShowProperty.cs` is
  `PropertyEntryTypes.cs` now. Tests: `PropertyEntryImplTests`. Not tried by
  hand: the Windows Forms property page.
- [x] Renamed the methods named after `IShowProperty`: `IGeoObject` and
  `IView.GetShowProperties(IFrame)` are `GetPropertyEntry(IFrame)`, as
  `ISurface` already had it; `HatchStyle.GetShowProperty()`,
  `IManageUserData` and `IMultiObjectUserData.GetShowProperty` are
  `GetPropertyEntry`, `ConstructAction.InputContainer.Get/SetShowProperties`
  are `Get/SetPropertyEntries`. The classes `ShowProperty...` (e.g.
  `ShowPropertyPoint`) keep their names. LogiCAL calls none of the renamed
  methods.
- [x] Removed the public `...Old` methods that nothing called, the old
  implementations kept for reference: `GaussNewtonMinimizer.ConeFitOld` and
  `CylinderFitOld`, `ISurfaceImpl.FitOld`, `NurbsSurface.GetCanonicalFormOld`,
  `SweptCircleSurface.UDirectionOld`, `Geometry.TangentCCOld`,
  `Plane.FromPointsOld`, `BoxedSurfaceExtension.QuadricFitOld`, and the
  internal `ModOp.FitOld` and `CompoundShape.SignatureOld`. Kept:
  `ParallelepipedHull.IntersectOld` and `ShellExtensions.RoundEdgesOld`,
  ported from ShapeIt, which has them too. Also removed: the code under
  `#if MATHNET` in `GaussNewtonMinimizer` (the symbol was never defined;
  `ApproxCurve2D` and `ApproxDualSurfaceCurve` were empty without it),
  the empty `SymbolView.cs`, the internal aliases `BoundingRect.MakeInvalid`
  and `IsInvalid` "for old CONDOR code", and commented-out code that still
  used the names of CONDOR (`condorCtrl`, `Condor.*` delegates). Left as
  they are: `#if DEBUGx` in `ParallelepipedHull` (ShapeIt's code) and the
  developer switch `DEBUGCURVE`.
- [ ] Proposed, not for 2.0: the parametric actions (`ParametricsDistanceAction`,
  `ParametricsAngleAction`, `ParametricsCenterAction`) are public API but no
  menu of CADability offers them. ShapeIt creates them from its own user
  interface (`ModellingPropertyEntries`, with a further developed copy of
  `ParametricsDistanceAction` in the app project); a context menu for
  selected faces and edges could follow that.

- [x] Migration test with LogiCAL (2026-12-14): LogiCAL master (on 1.10.1)
  built against local 2.0.0 packages, net48 and net10.0-windows, LogiCalTest
  included. 0 errors after the changes the release notes describe, in 24
  files: four `IPaintTo3D` implementations (images, font style,
  `BoundingBox`), `IUIService` of its frame (`GetBitmap`, the page setup
  and print dialogs, `CreatePaintInterface` removed), the adapters of its
  `IPropertyPage`, `StyleList.SubEntries`, `PaintEventArgs.Graphics`,
  `BoundingCube`, `ReadFromStream`/`WriteToStream`, the OpenGL bindings it
  took from CADability (copied from CADability.Forms) and the binding
  redirect. What was missing from the release notes is in their new section
  "Adapting a renderer or user interface of your own". A drawing written by
  CADability 1.7.1 as JSON reads the same with 1.10.1 and 2.0, and each
  version reads what the other writes. Not run: the tests of LogiCAL (they
  need Windows).
- [x] `HashSetExtensions` internal (2026-12-14). The extension methods with
  the names of PowerCollections' `Set<T>` were public only to bridge its
  removal; nothing outside the kernel uses them (LogiCAL does not, ShapeIt has
  its own kernel). `IsEqualTo` and `SymmetricDifference`, which nothing
  called, are removed. German comments from the CONDOR days in `Dimension`,
  `DimensionStyle`, `EllipseArc2D` and `MenuResource` translated, the
  commented-out conversion of user icon indices removed.
- [x] Printing layouts from a NuGet consumer (2026-12-14). 2.0 leaves
  printing to `IUIService.Print`, but the only implementation (`GdiPrinting`
  with `PrintToGDI`) was in CADability.Forms, which is no package, and it
  cannot be copied into an application: it uses internals of the kernel
  (`LayoutPatch`, `Layout.Patches`, conversions of `GeoPoint`,
  `Border.Segments`). In 1.x the kernel printed itself. Now the new package
  `CADability.Printing.Gdi` (netstandard2.0, signed, version of
  CADability.csproj like `CADability.LegacyBinary`, InternalsVisibleTo in the
  kernel) holds `GdiPrinting`, `PrintToGDI`, `GdiImages` and `GdiGeometry`,
  namespace `CADability.Printing.Gdi`. The OpenGL renderer it used for
  printing patches as bitmaps stays in CADability.Forms and is injected with
  `GdiPrinting.BitmapRenderer` (set by the static constructor of `CadFrame`);
  without it layouts are printed as vector graphics. Packed and pushed by
  `nuget.yml`; `PrintingGdiPackageTests` checks the version, the references
  and the registration by CadFrame (Windows). Before the first release check
  that the trusted-publishing login of `nuget.yml` may push a new package ID.
- [x] #409, a closed spline is closed (2026-12-15). `ICurve.IsClosed` of a
  `BSpline` is geometric now: periodic, or a clamped spline whose end point
  equals its start point. The periodic flag is the new `BSpline.IsPeriodic`.
  The public `BSpline.IsClosed` is removed instead of being flipped: LogiCAL,
  like the property page of CADability, passes it to `ThroughPoints` as the
  periodic flag, and a silent change would have made clamped closed splines
  periodic when their points are edited. 1.11 marked nothing for it, so the
  release notes name it in the migration table. Internal callers that meant
  periodic (`ShowPropertyBSpline`, `ImportStep`, `SurfaceOfLinearExtrusion`,
  the knot insertion) use `IsPeriodic`, the DXF export asks `ICurve.IsClosed`.
  The checks of start and end point next to `IsClosed` in `NurbsSurface`,
  `SurfaceOfLinearExtrusion`, `Surfaces` and `Make3D` stay: they also cover
  a `Polyline`, whose `IsClosed` is its flag. The property page shows the
  check box as "Periodic" (new string ids `BSpline.Periodic`, English and
  German). With it: `ICurve.Split(double, double)` of a clamped closed spline
  (new `SplitClampedClosed`, `JoinClamped` with matched weights) and
  `ICurve.Trim` across the seam, which copied the part with `FromNurbs`
  (3d helpers only, so a planar periodic spline was trimmed wrongly; removed,
  the part is copied with `SetData`). `BSplineIsClosedTests` (16 cases).
  Checked: CADability.Tests 1648 passed, ImportTests 113, WebAssembly smoke
  test, boolean sweep 770 OK and 22 limitations as before (0 fixed, 0 broken
  against the branch without the change). #408 (writing the declared
  periodic flag back to DXF) was closed as working as intended.
- [x] Pre-release `2.0.0-preview.1` from this branch, before #599 is merged,
  so that LogiCAL can migrate against a real package: published 2026-12-17
  from 0c521e2f (ACadSharp 3.8.49), all three packages on nuget.org, tag
  `v2.0.0-preview.1`, GitHub release marked as pre-release.
  `RELEASE-NOTES-2.0.0-preview.1.md` is its snapshot of the 2.0.0 notes,
  section *Pre-releases* in `CLAUDE.md`.
- [x] Pre-release `2.0.0-preview.2` from this branch: published 2026-12-17
  from 52f9244e (tag `v2.0.0-preview.2`, all three packages and their
  symbols on nuget.org), notes in `RELEASE-NOTES-2.0.0-preview.2.md`.
  Changed since preview.1: ACadSharp 3.8.94 and the DXF fixes of master
  (#603 to #605); `CADability.Printing.Gdi` depends on
  `System.Drawing.Common` 10.0.0 or later instead of 10.0.16 or later; MTEXT
  width factor, top/middle anchor of DXF texts and the hotspots of a text
  (branch `claude/dxf-mtext-width-and-top`, for master as well); stroke fonts
  from the Hershey fonts for the SHX fonts of DXF and DWG files
  (`StrokeFonts`, only in 2.0). GitHub release published as pre-release.
  A further pre-release is `preview.3`; before 2.0.0: set the
  version to `2.0.0`.
- [x] Pre-release `2.0.0-preview.3` from this branch: published 2026-12-18
  from 22db7edf (tag `v2.0.0-preview.3`, all three packages and their
  symbols on nuget.org), notes in `RELEASE-NOTES-2.0.0-preview.3.md`. Changed since preview.2: the breaking
  changes of the API review (settings file on request, JSON type allow-list,
  `IPaintTo3D` pruned, foreign types internal, readonly static values, dead
  members removed, typos in public names, geometry interface contract), the
  symbols of the SHX font gdt, `Picture.SetImageDataNoUndo` removed, assembly
  version `2.0.0.0` and `CADability.Printing.Gdi` pinned to the exact kernel
  version. GitHub release published as pre-release.
- [x] Pre-release `2.0.0-preview.4` from this branch: published 2026-12-18
  from 1ec2eaad (tag `v2.0.0-preview.4`, all three packages and their
  symbols on nuget.org), notes in `RELEASE-NOTES-2.0.0-preview.4.md` (the
  changes since preview.3 below). LogiCAL builds against it after renaming
  `UnsplittedOutline`, `CounterClockWise` and `GetSplittedStrings`. The GitHub
  releases of preview.3 and preview.4 are published as pre-releases.
- [x] Support of 1.x after 2.0.0 (decided 2026-12-19): patch releases 1.11.x
  for six months after 2.0.0, then none at all, not even security fixes.
  Rules in `CLAUDE.md`, *Maintenance of 1.x*; also in `SECURITY.md` and
  in *Support of 1.x* of `RELEASE-NOTES-2.0.0.md`. 2.0.0 went out on
  19 December 2026 as assumed, so the end date stays **19 June 2027**.
  `release/1.x` was created from `master` at 1.11.1 (d797a3ca), before the
  merge of 2.0, with `linux-ci.yml` running on pushes to it, and is
  protected like `master`: it was added to both branch rulesets ("Protect
  Master": no deletion, no force push; "Require Review": the same and a
  pull request with one approval). Fixes for 1.x go there by pull request.
- [x] Release 2.0.0: published 2026-12-19. #599 merged into `master` as
  52d7b59a; *Publish NuGet Package* started by hand on `master` (run
  50490998101), all three packages and their symbols logged `Your package
  was pushed.`; tag `v2.0.0` on 52d7b59a; GitHub release "CADability 2.0.0"
  with `RELEASE-NOTES-2.0.0.md`, marked as latest. Tested before: Linux CI,
  the Windows tests of CADability and the tests of LogiCAL on Windows
  against preview.4 (see above). LogiCAL moved from preview.4 to 2.0.0 the
  same day: the public API is unchanged since preview.4, its tests pass on
  Windows (unit tests 3478 passed / 0 failed / 11 skipped).
- [x] Release 2.1.0: published 2026-12-22, `Layer.FromParent` (#402, #619,
  new public API) and all fixes on master since 2.0.1, which had been
  collected for a patch release 2.0.2 in `RELEASE-NOTES-2.0.2.md`. A patch
  release was not possible any more: #619 added public API on master on
  2026-12-19, and `ApiCompat` in strict mode (2.0.1 against master) lists
  exactly `Layer.FromParent` and `IGeoObjectImpl.IsLayerFromParent` as
  added, nothing removed or changed, nothing in CADability.LegacyBinary and
  CADability.Printing.Gdi. The 2.0.2 notes are merged into
  `RELEASE-NOTES-2.1.0.md`; the assembly version stays 2.0.0.0. #706 merged
  into `master` as a2f51b02; tag `v2.1.0` on it, pushed from a normal clone,
  which started *Publish NuGet Package* (run 51015406548): all three
  packages and their symbols logged `Your package was pushed.`; GitHub
  release "CADability 2.1.0" with `RELEASE-NOTES-2.1.0.md`, marked as
  latest. Tested before: the full suite on Windows on the code of #705
  (3795 passed, 0 failed).
- [x] Release 2.0.1: published 2026-12-19, the printing fixes of #611 (hard
  margins, thin lines, bitmaps with 0.05 mm and the printer resolution).
  #612 merged into `master` as b0124313; tag `v2.0.1` on it, pushed from a
  normal clone, started *Publish NuGet Package* (run 50512837577): all
  three packages and their symbols logged `Your package was pushed.`;
  GitHub release "CADability 2.0.1" with `RELEASE-NOTES-2.0.1.md`, marked
  as latest. LogiCAL moves to 2.0.1: its Direct3D bitmap printing needs
  the printer resolution of the bitmap for thin lines.
- [x] Changed since preview.3 (in preview.4):
  the font lists of texts and dimension styles offer the SHX fonts with a
  stroke font substitute (`StrokeFonts.ShxNames`, "txt.shx", ...), and the
  font of the text stays in the list even if it is not installed. Found in
  LogiCAL: an imported text in "TXT" showed the font but it could not be
  chosen again. Merged from `claude/shapeit-kernel-fixes` (f8e6be69), the
  ShapeIt ports from develop 144a231 (section *ShapeIt fork*): offsets of
  left-handed cones, the shared 3d curve of plane/cone and plane/cylinder
  intersections, offsets and hollow solids with pipe fillets (OffsetBug4,
  OffsetBug5, HollowBug1), `Arc2D.HitTest` near 2π (UniteBug30), the pick
  depth of curves behind a solid, pasting faces copied out of a solid,
  background tasks of construct actions without `Thread.Abort`, and Newton's
  method for the foot points of pipes and helical sweeps. They are in the
  *Fixes* and *Behaviour changes* of `RELEASE-NOTES-2.0.0.md`. German and
  British spellings in public names are American English now (2026-12-18):
  `SplitFaces`, `GetSplitStrings`, `UnsplitOutline` (the file key stays
  `UnsplittedOutline`), `GetNeighbors`, `GetNeighborNodes`,
  `NormalizeParameter`, and `IsCongruent`, `Ellipse.CounterClockwise`. Ports
  from ShapeIt, which keeps the old names, have to rename them. And
  `CornerGeometry.ChamferMethod` with its two overloads is public. LogiCAL
  uses `Border.UnsplittedOutline` and `Ellipse.CounterClockWise`: adapt it
  with the next preview. Merged from master (2026-12-18): the cone/plane
  intersection on the edge of a face (#606); in *Fixes*.
- [x] LogiCAL turns texts into Hershey strokes for marking with its own copy
  of the Hershey data (`LogiCal/CADModule/HersheyFont`, ASCII only). After
  the next pre-release it can use `Text.GetOutline` of a text in a stroke
  font instead, which also knows umlauts and accents. Done 2026-12-17 in
  LogiCAL against preview.2; its copy of the Hershey data is gone.
- [x] Symbols of the SHX font gdt (2026-12-17): the DXF import replaces the
  small letters of a text in gdt (MTEXT and dimension font groups
  `{\fGDT;x}`, TOLERANCE, styles with gdt.shx) with the Unicode characters
  of the symbols (`StrokeFonts.FromGdtFont`), and the stroke fonts draw them
  (`StrokeFontData.DrawingSymbol`). Found with a SolidWorks drawing whose
  hole callouts showed "x" for the depth. Its dimension blocks draw the
  symbols as blocks of lines, so only the texts of dimensions rebuilt as
  `Dimension` (`DxfDwg.ImportDimension`) and the feature control frames
  were affected.
- [x] The DXF export writes these symbols back as `{\Fgdt;x}` (2026-12-17):
  a TEXT with one becomes an MTEXT, the text of a DIMENSION is escaped like
  an MTEXT now (braces, backslashes and line breaks were written raw), and
  ⌀ goes out as `%%c`. The import reads `%%c` as "Ø" (U+00D8), as before,
  because the TrueType fonts mostly lack "⌀" (U+2300); a text with ⌀ comes
  back with Ø.
- [x] Review of what else has to go into 2.0 as a breaking change, so that it
  need not wait for 3.0 (2026-12-17). Seven points, all done:
  1. A JSON file creates only the types meant to be read
     (`JsonSerialize.IsTypeAllowed`, `RegisterType`, `RegisterAssembly`).
  2. The global settings file is read and written only after
     `Settings.UseGlobalSettingsFile`; CADability.Forms chooses
     `DefaultGlobalSettingsFileName` when the application did not.
  3. `IPaintTo3D` without the members CADability never calls; both paint
     interfaces derive from `IDisposable`.
  4. No foreign types in the public API: `MathNet.Numerics.Trig` and
     `CdlToCSharp.Input` removed, `DXF.Export(DxfVersion)`, MathNet-typed
     members internal.
  5. Shared static values (`BoundingRect.EmptyBoundingRect`,
     `GeoPoint2D.Origin`, `SweepAngle.Full`, ...) are `readonly`.
  6. The geometry interfaces are implemented by deriving from their base
     classes, so minor releases may add members; `ISurface` got
     `MayIntersectSegment`, `IView` got `LastSnapPlane` (as in ShapeIt).
  7. Members that did nothing removed, helper types internal.
  Also done on request: the assembly version of all three packages stays
  `2.0.0.0` for every 2.x release, `CADability.Printing.Gdi` depends on
  exactly the same version of `CADability` (`[2.0.0]`, it uses internals),
  and public names with typos are corrected (`InfinitBoundingRect`,
  `SeperatorProperty`, `ShapeMiddelLine`, `ContextMenue`, `Continous`,
  `Extentedable`, `DislayLists`, `MaxDeepth`, `LengthSqared`, ...; list in
  the migration table). `ConstructTangetialPlane`, an unused copy of
  `ConstructTangentialPlane`, is removed.
  Left for later on purpose: `BoundingRect.Empty`/`Infinite` names like
  `BoundingBox` (only a rename), `polynom`/`monom` (`Polynom` enumerates
  `monom` publicly, and ShapeIt shares the names), the DEBUG-only counters,
  German names of internal members (`Tetraeder`, `Kruemmung`, can be renamed
  in any release), and the
  global state (`FrameImpl.MainFrame`, `Settings.GlobalSettings`), which
  would need an instance passed through the whole kernel.
  - [ ] German names of internal members, decided 2026-12-18: no commit of
    their own. `Tetraeder` (`TetraederHull`, `CurveTetraeder`,
    `MakeTetraeder`, ...; 238 uses in 16 files) stays as long as ShapeIt
    keeps the name: the same 16 files are in ShapeIt's kernel, and fixes of
    the curve intersections are ported from there regularly (last
    `TetraederHull.Position`), which a rename would turn into manual work.
    `ArcLineFitting2D`/`ArcLineFitting3D` are German throughout
    (`kruemmung`, `anzahlGitter`, comments): translate names and comments
    of that file together the next time it is changed anyway.
- [x] LogiCAL with preview.3: call
  `Settings.UseGlobalSettingsFile(Settings.DefaultGlobalSettingsFileName)` at
  start-up (it relied on the automatic loading), adapt `CadLanguageTest`
  (uses `SettingsGlobalFileName`), and delete the removed `IPaintTo3D`
  members from its renderers. Done 2026-12-18; LogiCAL builds against the
  published preview.3. Its tests on Windows ran 2026-12-19 against
  preview.4: unit tests 3477 passed, 0 failed (11 skipped: no database
  server, customer dumps missing), UI tests against LocalDB 1338 passed,
  0 failed (9 skipped: the license server dialog).
- [x] Tests of the 2.0 branch on Windows (net10.0-windows), first run
  2026-12-19: 1737 passed, 2 failed, both depending on the machine.
  `APageSetupIsAppliedToAPrinterAndReadBack` expected the paper name "A3",
  the driver calls its A3 paper "A3 (Skaliert)": the test now expects the
  printer's name, and `GdiPrinting.ApplyTo` prefers the paper with the same
  kind, size and name if a driver offers several of a kind.
  `AllInstalledFontsMatchGdi` failed for Lato and Lato Light: two versions
  were installed with the same family names, Lato 2.015 as
  `LatoWeb-*.ttf` (typographic metrics 1610/-390/400 with
  USE_TYPO_METRICS) and Lato 1.104 as `Lato-*.ttf` (cell 1974/426), both
  registered. The reader gives GDI's metrics for the file GDI takes, but
  the managed provider took the other one. The test now compares with the
  file of GDI when several are installed and names them. Second run on the
  same machine with df5506d4: 1739 passed, 0 failed, 3 skipped (the
  boolean cases UniteBug1 and ChamferBug2, and the glyph report, which runs
  on request only).
  - [x] Which file wins, decided 2026-12-19: left as it is. GDI takes the
    file loaded first, whatever its version (checked by loading both Lato
    versions privately under another name in both orders), and Windows
    loads the installed fonts in the order of the registry (key `Fonts` in
    HKLM, then HKCU). The managed provider takes the first file it finds in
    the font directories, so with a face installed twice it may take
    another file than GDI, and texts in that font sit differently (with
    Lato the baseline moves by 18 % of the height). Following the registry
    would need either P/Invoke, which breaks the rule that the kernel calls
    no native library (`TheKernelCallsNoNativeLibrary`), the package
    `Microsoft.Win32.Registry` as a new dependency, or a hook the
    application sets. Not worth it for a rare case: it needs two versions
    of one font installed, and with CADability.Forms the GDI provider is
    the default anyway. An attempt with P/Invoke was on the branch
    `claude/font-registry-order` (deleted).

## Open discussions / feature requests (no action from triage)

- #256 CADability 2.0 ideas: an ongoing discussion. NuGet package and
  removal of PowerCollections (ebf1007f) are done.
- #367 Progress bar during file open: being worked on by davidebazzi
  (cc76c2e and review comments).
