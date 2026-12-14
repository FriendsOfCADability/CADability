# BRep regression cases

Every `*.cdb.json` in this directory is one regression case for the BRep operations. The case is described
inside the project file itself, so the very same file can be opened in ShapeIt for debugging — with the same
objects and the same hash codes, which is what makes conditional breakpoints usable.

The harness is [`BRepRegressionTests`](../../BRepRegressionTests.cs). Reading a case, running it and
summarizing the result are in [`tests/CADability.Tests/BRep`](../../BRep) (`BRepCase.cs`, `BRepRunner.cs`,
`BRepSummary.cs`, `ShellPartition.cs`, `BRepCaseManifest.cs`), a kernel-only port of the code in the ShapeIt
application, where `MainForm.AutoDebug` uses the same code. The measuring itself is the kernel's `ShellMetrics`.

The cases and baselines come from ShapeIt and were converted to the file format of CADability 1.9.2. ShapeIt
ran the boolean operations with its `BooleanOperation`; in CADability `Solid.Subtract`/`Intersect`/`Unite` use
`BRepOperation` instead, while `BooleanOperation` is used by fillets, chamfers, PushPull, MakeHollow, the offset
and the split. So every case runs twice where it can:

- `CaseMatchesBaseline` runs the operation as ShapeIt did (boolean steps with `BooleanOperation`) and compares
  the whole baseline.
- `MasterEngineMatchesBaselineVolume` runs the plain boolean cases (Union, Difference, Intersection, UniteAll)
  once more with `BRepOperation`. It asserts the status, the number of parts and, per part, consistency,
  closedness and the volume; face, edge and vertex counts, area and the surface histogram are only reported,
  since the two engines split and merge faces differently. `"MasterStatus": "KnownFail"` with a
  `"MasterComment"` marks a case `BRepOperation` does not reproduce; it is reported as skipped (inconclusive)
  with its difference and fails as soon as it matches. `"MasterUnstable": true` marks a case whose result with `BRepOperation`
  depends on the state of the process (it passes alone and fails inside the full suite); it is always reported
  as skipped, with what came out.

Cases marked `"Slow": true` run in `SlowCaseMatchesBaseline`/`SlowMasterEngineMatchesBaselineVolume`, which have
the test category `Slow`: `--filter TestCategory!=Slow` leaves them out of a quick run.

## Convention inside the project file

| what | how it is marked |
|---|---|
| first operand | style `Operand1` |
| second operand | style `Operand2` |
| edges to round/chamfer | curves with the style `EdgeMarker` (matched against the edges of `Operand1`) |
| open faces of `Hollow` | faces of `Operand1` with the style `Operand2` |
| the operation | a single text object |
| the known good result (optional) | a solid/shell with the style `Expected` |

The text object names the operation and, where needed, its parameter:

```
Difference        Unite            Intersect        UniteAll
RoundEdges: 2.5   ChamferEdges: 1  ChamferEdges: 1, 2
Expand: 2        Hollow: 1.2
```

Accepted spellings: `Difference`/`Subtract`, `Unite`/`Union`, `Intersect`/`Intersection`,
`UniteAll`/`UnionAll`, `RoundEdges`/`Fillet`, `ChamferEdges`/`Chamfer`, `Split`/`SplitByShell`,
`Expand`/`Offset`/`OffsetShell`, `Hollow`/`MakeHollow`. Numbers are always read with the invariant culture, so `2.5` is two and a half
on a German machine too.

`Expand: x` calls `ShellExtensions.GetOffset` on the solid `Operand1` with `x` as the offset. The style
`Operand1` is mandatory here (unlike round/chamfer, a single unmarked solid is not accepted), and so is the
parameter.

`Hollow: t` calls `ShellExtensions.MakeHollow` on the solid `Operand1` with the wall thickness `t`. The faces
left open are marked *inside* that solid: every face of `Operand1` whose own style is `Operand2`. At least one
such face, the style `Operand1` on the solid and the parameter are mandatory.

`UniteAll` is the exception to the operand marking: it unites *every* solid of the model, in the order of
their extent centers, so `Operand1`/`Operand2` are not needed there.

`Split` calls `BooleanOperation.SplitSolidByShell`: the solid `Operand1` is split by the shell `Operand2`,
which is usually an open shell (a single face is enough) that cuts the solid completely. There must be exactly
one of each. The shell is subtracted as it is oriented, like the outside of a tool solid, so
only the parts on the side its normals point to are returned (`onlyInnerParts = true`); to get the parts on the other side, reverse the orientation of the shell.
The input baseline (`in1.`) then describes an open shell, so `closed` is `false` there.

A file the harness cannot understand is **reported as a failure**, never silently skipped — a case that
quietly does nothing is worse than no case at all.

## cases.json

Per-case expectations. A file that is not listed defaults to `Ok`.

| status | meaning |
|---|---|
| `Ok` | must produce a valid result and must match its baseline |
| `KnownFail` | known to be broken; must still match its baseline. If it succeeds, the test says so — promote it to `Ok` |
| `CorruptInput` | the operands already fail `Shell.CheckConsistency()`; an import/authoring bug, not a BRep bug. Never run |
| `NeedsFixup` | the file does not follow the convention yet. Never run |
| `Skip` | deliberately excluded |
| `Regression` | the kernel no longer reproduces the baseline (introduced with the merge of the ShapeIt kernel), and it is not decided whether the new result is worse; the `Comment` says what differs. Reported as skipped (inconclusive) with the difference; fails once it matches again — set it back to `Ok` then |

`cases.json` can also supply the `Operation` and its parameters for a file whose text object is missing or
ambiguous, and override `TimeoutSeconds` / `RelativeTolerance` per case.

## Baselines

`Baselines/<case>.txt` holds the invariants of the input and of the result. Deliberately *not* the topology
itself: face order, split points, seam positions and parametrization change legitimately when the algorithms
change, and comparing them would drown the real regressions in false alarms.

| key | meaning |
|---|---|
| `faces`, `edges`, `vertices` | counted over the **patches**, not over the faces as they happen to be split — see below |
| `poleVertices` | vertices carrying an edge without a 3d curve (cone apex, sphere pole). In CADability such an edge always starts and ends at the same vertex; if the two criteria ever disagree, the value says so out loud |
| `holeLoops` | number of inner loops, i.e. every boundary loop of a patch except its first |
| `euler` | `V − E + F − R` over the faces as they are, see below |
| `volume` | `ShellMetrics.IntegratedVolume()` — integrated over the parameter domain, not summed over the triangles, see below |
| `area` | 3d surface area, summed over the **triangulation** of all faces — not the 2d `Face.Area` |
| `edgeLength` | total length of the 3d curves of the counted edges; a seam inside a patch does not count |
| `extent` | bounding box, `xmin, ymin, zmin, xmax, ymax, zmax` |
| `surfaces` | histogram of surface types, one entry per patch |
| `consistent` | `Shell.CheckConsistency()` |
| `closed`, `openEdges` | from `OpenEdgesExceptPoles` — a pole edge has no secondary face, but it does not make a shell open (which is why `Shell.IsClosed` is not used here) |

### Patches: why the counts do not count faces

Where a shell is cut into faces is not part of what the shell means, so it must not be part of the
comparison. Two rules push it around all the time:

- CADability requires a periodic surface to be split as soon as the whole cycle is used — the boundary of a
  face must always span **less** than a full period. That makes many BRep operations simpler and costs
  almost nothing in data, but it means a plain cylinder is two faces, and *where* the seams sit is arbitrary.
- A boolean operation splits faces while it works and merges them back with `Shell.CombineConnectedFaces()`.
  How far that merge gets is an implementation detail: it stops at half a period and it refuses a few surface
  types it cannot combine.

So `faces`, `edges`, `vertices`, `holeLoops`, `poleVertices`, `edgeLength` and `surfaces` are counted over
**patches** instead: a patch is a maximal set of connected faces lying on one and the same surface (same
geometry, same orientation — the test `CombineConnectedFaces` uses, without the half period limit). The
edges between the faces of a patch do not exist, a chain of edges between the same two patches counts once,
and a vertex where exactly two of those chains meet is an artefact of a split and is not counted either.

Nothing is merged for real — this is counting only. `CombineConnectedFaces()` would be the obvious way to
canonicalize, but it performs real geometry surgery, it can fail on exactly the broken data this harness
exists for, and it is itself only canonical up to half a period.

The test **`CountsDoNotDependOnHowFacesAreSplit`** holds this against real data: for every operand it
compares the counts of the shell as read with the counts of the same shell after `CombineConnectedFaces()`.
Those two are split differently by construction, so any count that still depends on the splitting shows up.

`euler` is the exception — it is read off the faces as they are, because it is *already* invariant: cutting
a face in two adds one face and one edge, or one face, three edges and two vertices, and `V − E + F − R`
does not move either way. It is also the one number a patch complex cannot always express, since a closed
patch such as a whole sphere has no boundary at all.

Two places where `V − E + F − R` over the patches therefore does *not* reproduce `euler`, both harmless
and both deterministic:

- a **closed patch** — a whole sphere is one patch with no boundary, so it contributes 1 instead of 2.
- **boundary loops that touch at a vertex** are one connected component and are counted as one loop, so
  `holeLoops` comes out short. That is the union of touching rings in `UniteBug4/5/6`, one or two short.
  The raw `euler` has the same blind spot, because `Face.HoleCount` counts a pinched outline as one loop
  as well. Telling them apart would mean walking the boundary in order rather than by connectivity.

**`euler`** is `V − E + F − R` with `E` counting real edges only and `R` the number of inner loops.
Subtracting `R` is what makes the number usable for faces with holes — the plain `V − E + F` needs every
face to be a disk. For a single closed shell the result is `2 − 2·genus`: 2 for anything sphere-like, 0 with
one through hole, −2 with two. It is a topology fingerprint, not an assertion; a change in the diff means
faces, edges or loops got lost or duplicated.

Integers and strings are compared exactly, floating point numbers with a relative tolerance
(`RelativeTolerance`, default `1e-4`), using the size of the input as the absolute floor.

### Why the numbers used to move between runs

`volume`, `area` and `extent` come from the triangulation, and `Face.AssureTriangles(0.0)` — the precision the
rest of the code passes — **reuses whatever triangulation happens to exist**, however coarse it was made, and
invents `extent size / 10` when there is none. So the values depended on what had run before in the same
process: `DifferenceBug3` produced a 10% different area depending on whether it ran alone or in a full suite,
and its area was understated by 58% in both cases.

`ShellMetrics.PrecisionFor` therefore derives an explicit precision from the exact geometry — vertex positions
and edge curves, never from a triangulation — and passes that to the volume, `GetExtent` and
`GetTriangulation`. Same number in every run, at the price of roughly a third more runtime.

That fixed *which* mesh is used, but not the fact that a mesh decided the answer at all. Replacing
`Triangulation.cs` with the CDT triangulator made the point: the same **unchanged** operand measured 3.6e-3
differently, because a different mesh is a different set of flat triangles. `UniteBug6` showed it on `in1`, an
input the operation never touches. Three things were done about it on 2026-09-07:

- **`volume` is integrated, not summed.** `ShellMetrics.IntegratedVolume` evaluates
  `1/3 ∫∫ S·(Sᵤ×Sᵥ) du dv` over the parameter domain of each face. Only `PointAt` and `DerivativeAt` appear
  under the integral — the 3d boundary curves never do, they only decide the region, and that region lives in
  the parameter plane. So an `InterpolatedDualSurfaceCurve` costs nothing here and a NURBS face is no
  different from a plane. It is **exact** for a planar face (the integrand is constant there) and for one whose
  domain is the full rectangle (cylinder, cone and torus mantles); a patch with a curved uv outline keeps a
  first order correction. Held against closed forms in `VolumeTests`: the cone frustum and the torus segment
  come out bit identical on five different meshes, the hemisphere within 6.5e-4 against 0.77% for the triangle
  sum.
- **Since 2026-09-24 the mesh does not enter the volume at all.** The domain integral is turned into an
  integral over the 2d boundary of the face by Green's theorem (`ShellMetrics.GreenFaceIntegral`), with
  adaptive Gauss-Kronrod along the boundary and along lines of constant v. The uv triangles are no longer the
  partition, so the switch between "scale by domain/covered" and "fall back to the triangle sum" at 2% is
  gone for the volume. That switch was what made trimmed **pointed cones** jump: the triangulation drops the
  triangles next to the apex, 2 to 23% of the domain went uncovered depending on the mesh, and the recorded
  volume moved by up to 1.8%. A pole needs no special case now - it is a line of constant v and contributes
  nothing to a `dv` integral. The integral also refers to the center of the shell instead of the origin, which
  keeps the terms of the single faces small. `VolumeTests.IntegratedVolumeOfPointedConeIsMeshIndependent`
  holds it against closed forms (pointed cone, cone with a box cut away, cone with a bore through the mantle):
  within 1.2e-8 and bit identical on five meshes. The triangulation still decides the orientation of each face,
  and it is the fallback for a face whose boundary curves do not deliver a usable derivative. Since the
  volume is now exact enough for mirror images to tie, `ShellMetrics.SortCanonically` compares volume and
  area with a relative tolerance of 1e-6 and breaks the tie by position. Since the same day `area` is the
  same boundary integral of |Su x Sv| (`VolumeTests.SurfaceAreaOfPointedConeIsExact`).
- **The area quadrature is no longer switched off by accident.** It refused any over-coverage beyond `1e-6`
  while allowing a 2% shortfall; the uv triangles of a trimmed face routinely stick out by a few parts per
  million, so all eight cylindrical faces of `DifferenceBug9` fell back to the flat sum. Its area was 0.79%
  short and never converged. The limit is now 2% in both directions.
- **The mesh is four times finer** (`size / 4000`), which is what the remaining first order paths need.

The tolerance stays at `1e-4`. Counts, the Euler characteristic, the surface histogram and the status are
compared exactly and were never affected; they are what actually catches regressions.

## Marking a result as correct

Once you have judged a result correct, say so in a comment line at the top of its baseline:

```
# verified 2026-08-01: the subtraction leaves exactly the two expected parts
```

Comment lines (anything starting with `#`) are ignored by the comparison and are **carried over when the
baseline is regenerated**, so the note survives `BREP_REGEN=1`. Debugging never touches these files anyway.

A baseline marked this way is treated as more than a snapshot: a difference is reported separately and
first, as a regression rather than just a change, and regenerating one produces an explicit warning.

```bash
dotnet test tests/CADability.Tests/CADability.Tests.csproj --filter FullyQualifiedName~BRepRegressionTests
```

In Visual Studio: *Test → Test Explorer*, filter for `BRepRegressionTests`, run.

### The two switches for a manual run

They live in `cases.json`, so they work from the Visual Studio test explorer without setting anything up:

```json
"Run": {
  "Only": "",
  "Regenerate": false
}
```

- **`Only`** — run just this one case, e.g. `"UniteBug14"`. Empty means all cases.
- **`Regenerate`** — write the baselines from the current behaviour instead of comparing against them. Only
  after you judged a difference to be an improvement; review the changed files under `Baselines/` afterwards.
  Hand written `#` comments (the `# verified` notes) are carried over.

Set one, run the tests, set it back. As long as either is set, the test **`BaselineSwitchesAreTurnedOff`
fails** — on purpose: a half finished manual run must not look green, and must not slip into a commit.

The environment variables `BREP_REGEN=1` and `BREP_CASE=<name>` still work and take precedence, for command
line runs. Note that the `VAR=value command` prefix is bash syntax; in PowerShell it is `$env:BREP_REGEN = "1"`
on a line of its own, and `$env:BREP_REGEN = $null` to switch it off again.

Note that the tests run against a **Release** build by default and the baselines are recorded from Release (see
`tests/CADability.Tests/readme.md`). In a Debug build (`-c Debug`) `Debug.Assert` failures are additionally turned
into exceptions by the test host, and some of the known failures there are assertion hits rather than wrong results.
