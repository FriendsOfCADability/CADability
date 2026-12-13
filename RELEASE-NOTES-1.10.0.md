# CADability 1.10.0

CADability 1.10.0 is on [nuget.org](https://www.nuget.org/packages/CADability/1.10.0). Minor release: the geometric kernel of ShapeIt is merged into CADability ([#595](https://github.com/FriendsOfCADability/CADability/pull/595)). It brings rounding (fillets), chamfering, push/pull of faces and hollowing out of solids, as API and as actions with menu entries, swept surfaces, and ShapeIt's boolean engine, which is now the engine of `Solid.Unite`, `Solid.Intersect` and `Solid.Subtract`. The window layout menu (*View → Split window*) works now ([#597](https://github.com/FriendsOfCADability/CADability/pull/597)). Files stay exchangeable with 1.9.x in both directions, as long as they contain only geometry that 1.9.x knows.

> **Recompile, and check the list below if you implement CADability interfaces.** 1.10.0 mostly adds public API, but it is not fully binary compatible with 1.9.3:
>
> - **Members added to public interfaces** (source break for classes outside CADability that implement them; callers are not affected):
>   - `ISurface`: `Domain` (get/set), `HasDomain`, `IsCurveOnSurface(ICurve)`, `MayIntersectSegment(GeoPoint, GeoPoint)`, `DerivativeAt(...)`, `Derivative2At(...)`. A surface derived from `ISurfaceImpl` inherits all of them and is not affected, except as described for `DerivationAt` below.
>   - `IDualSurfaceCurve`: `Trim(GeoPoint, GeoPoint)` and `Reverse()`.
>   - `IView`: `LastSnapPlane` (get).
> - **Removed or changed signatures** (binary break: code compiled against 1.9.x throws `MissingMethodException` where it calls them; recompile):
>   - `ISurface.SetBounds(BoundingRect)` is no longer a member of the interface. It is replaced by the property `ISurface.Domain`; the extension method `SurfaceExtension.SetBounds(this ISurface, BoundingRect)` keeps such calls compiling (namespace `CADability.GeoObject`). Calls on a concrete surface class (`ISurfaceImpl.SetBounds`) are not affected.
>   - `Shell.GetOffset(double dist, bool allowOpenEdges = true, Dictionary<Edge, Edge> parallelEdges = null)` is replaced by the extension method `ShellExtensions.GetOffset(this Shell, double)`. `shell.GetOffset(d)` compiles unchanged; the parameters `allowOpenEdges` and `parallelEdges` have no replacement. The algorithm is ShapeIt's (see *Behaviour changes*).
>   - `ProjectedCurve`: the constructor `(ICurve, ISurface, bool forward, BoundingRect domain, double precision = 0.0)` is now `(ICurve, ISurface, bool forward, BoundingRect domain)`, and the constructor `(ICurve, ISurface, double startParam, double endParam, BoundingRect domain)` is gone (trim the 3d curve before projecting it).
>   - `GeneralCurve.MakeTetraederHull()` (protected) is gone.
>   - `InterpolatedDualSurfaceCurve` no longer implements `IDeserializationCallback`.
> - **Newly `[Obsolete]`** (they still work; a build that treats warnings as errors fails on CS0618):
>   - `ISurface.DerivationAt` and `ISurface.Derivation2At` (and the same members of `ISurfaceImpl`) are renamed to `DerivativeAt` and `Derivative2At`; the old names forward to the new ones and will be removed in 2.0. **A class derived from a CADability surface that overrides `DerivationAt` or `Derivation2At` must override `DerivativeAt` and `Derivative2At` instead: CADability no longer calls the old names, so such an override is silently ignored.**
>   - `InterpolatedDualSurfaceCurve.ProjectedCurve` is now a thin subclass of `CADability.ProjectedCurve`, kept for reading and writing 1.9.x files. Use `ProjectedCurve`.

## What's new

### Modelling: fillets, chamfers, push/pull, hollow out

- `ShellExtensions.RoundEdges(this Shell, IEnumerable<Edge> edges, double radius)` rounds the given edges, convex and concave, and returns the new shell, or null when the rounding cannot be made. The shell itself is not changed. The work is done by the new class `RoundEdges` (`new RoundEdges(shell, edges, radius).Execute()`). The rounding of 1.9.3 (`BRepOperation.RoundEdges`, still there) returned null for a cylinder edge, a concave edge and the chamfers measured; `RoundEdges` gives them, and all edges of a box with the eight corner patches, with the exact volume.
- `ShellExtensions.ChamferEdges(this Shell, IEnumerable<Edge> edges, double length1, double length2)` and the class `ChamferEdges` (with an optional reference face that `length1` is measured on) chamfer edges in the same way.
- `ShellExtensions.PushPull(this Shell, IEnumerable<Face> faces, double distance)` moves faces along their normals and extends or shortens the adjacent faces. It is all or nothing: when something cannot be computed, the shell stays unchanged and the method returns false.
- `ShellExtensions.MakeHollow(this Shell, IEnumerable<Face> openFaces, double innerOffset)` hollows out a solid with the wall thickness `innerOffset`, open at `openFaces` (none for a closed cavity). `ShellExtensions.Thicken(this Shell, double outerOffset, double innerOffset)` makes a solid from a shell.
- `Make3D.MakeSphereWithoutPoles(GeoPoint, double)` and `(GeoPoint, GeoVector)`: a sphere whose faces are cut like the cover of a tennis ball, with no edge or vertex at a pole. Rounding, chamfering and push/pull work better on it. `Make3D.MakeSphere` is unchanged (two half spheres meeting at the poles).
- Actions, with German and English texts:
  - *Construct → Tools*: "Fillet" (`Constr3DFillet`, new property `Radius`) and "Chamfer" (`Constr3DChamfer`, now public, properties `Length1`, `Length2`, `ReferenceFace`) use `RoundEdges` and `ChamferEdges`. They work on all picked edges of a shell at once, all or nothing, show the new faces as a preview and replace the shell in one undo step. The chamfer is symmetric unless the second distance is entered.
  - New "Push/pull faces" (`Constr3DPushPull`, property `Distance`, menu id `MenuId.PushPull`) and "Hollow out solid" (`Constr3DMakeHollow`, property `WallThickness`, menu id `MenuId.MakeHollow`) next to them. A solid hollowed out without openings becomes a solid with a cavity, as `Solid.Subtract` makes it, and can be hollowed again, e.g. to open it.
  - The context menu of selected edges, faces or a solid, and the *Solids* submenu of the main menu offer the four functions (`MenuId.Constr.Solid.SelectedFillet`, `SelectedChamfer`, `SelectedPushPull`, `SelectedMakeHollow`).

### Swept surfaces

- New surfaces `SweptCurveSurface` (a curve swept along a curve), `SweptCircleSurface` (a circle swept along a spine, the surface of a fillet along a curved edge) and `HelicalSweepSurface`, with `SweepFrame`, `SweepAxes`, `SweepLaw` and `SweepOrientation`.
- `Make3D.ExtrudeCurveToFace(ICurve, ICurve)` and `Make3D.MakePipe(IGeoObject, Path, Project)` handle any profile along any path now; 1.9.3 returned null for the general case. New overloads with a `SweepOrientation` choose whether the profile turns with the path (`Follow`, the default) or keeps its orientation (`Fixed`). `Make3D.MakeHelicalSolid(Face, Axis, ...)` makes a helical solid on `HelicalSweepSurface`.

### Boolean engine

- `Solid.Unite`, `Solid.Intersect` and `Solid.Subtract` use ShapeIt's `BooleanOperation`, the engine of the fillets, chamfers and push/pull, instead of `BRepOperation`. In the boolean sweep (`tests/CADability.BooleanSweep`, 792 cases of solids in near-coincident positions) it gives 770 OK and 22 documented limitations, against 757 and 35 with `BRepOperation` on the same cases: 13 cases fixed, none broken. The 22 are unions that are not one solid (solids touching in a line or a point, or 2.5e-3 apart), for which `Solid.Unite` returns null as documented. A full run of the sweep takes about 17 % longer.
- **Fallback for this release:** the environment variable `CADABILITY_BOOLEAN_ENGINE=BRepOperation`, set before CADability is loaded, brings back the old engine. It will be removed in a later release together with `BRepOperation`; please report any case that needs it. `Solid.SplitByPlane` still uses `BRepOperation`.
- `BooleanOperation` is public, with the static methods `Unite`, `Intersect`, `Subtract`, `SplitSolidByPlane`, `SplitSolidByShell`, `SplitByPlane`, `SplitByFace` and `ClipFace`.

### Window layout

- *View → Split window* (`MenuId.View.Split`: single view, two panes side by side or one above the other, three panes horizontal or vertical, four panes) and its tool bar button had never been implemented; they work now. The extra panes show the same model from the standard directions (four panes: top, isometric, front, right); the clicked pane becomes `Frame.ActiveView`, and zoom and view commands act on it. The layout is not saved in the file.
- New core API for hosts: `enum SplitViewLayout`, `interface ISplitViewHost` (`ArrangePanes`, `MarkActivePane`), and on `FrameImpl` the members `SplitViewHost`, `SplitLayout`, `PaneCanvases` and `SetSplitLayout`. A host without an `ISplitViewHost` shows the menu entries greyed out. The WinForms host of the repository (`CADability.Forms`, not part of the package) implements it; other hosts, such as Avalonia, can implement it too. `IFrame` is unchanged.

### Other new API

- `ImportSTL.Read(Stream)` reads ASCII or binary STL from a seekable stream.
- `ISurface.Domain` / `HasDomain`: the parameter area a surface is used in, which replaces `SetBounds`; `SurfaceExtension` adds `SetBounds`, `SetDomainTo`, `ExtendDomainTo`, `AlignIfPole` and `ToNurbs`.
- Surface intersection: `Surfaces.GetIntersectionCurves`, `GetIntersectionLoops`, `IntersectThreeSurfaces`, `TangentialContacts`, `ContactAt` (with `SurfaceContact`, `ContactType`), `SurfaceIntersectionSolvers`, `SurfaceIntersectionNewton`; `InterpolatedDualSurfaceCurve` can be tangential (`IsTangential`) and has new constructors.
- `Shell`: `CheckConsistency`, `Distance(GeoPoint)`, `OrientConsistently`, `FindSimilarEdge`, `FindSimilarFace`, `GlueShells`, `TangentiallyConnectedEdges`, feature recognition (`FeatureOfFace`, `NamedFeature`) and `FeatureAxisVisible`; `Solid.FindFace(GeoPoint)` and `Solid.Clone` with maps of the cloned edges, vertices and faces; `Face.MakeFace` overloads and `Face.MakeNonPolarSphere`.
- `Edge.Curve3D` and the `Label` of `IShowPropertyImpl` and `PropertyEntryImpl` got setters; `Edge` implements `IOctTreeInsertable`.
- `Polyline`: regular polygons (`SetRegularPolygon`, `IsRegularPolygon`, `PolygonInnerRadius`, `PolygonOuterRadius`, `PolygonPlane`, `Center`), with the new menu entry *Construct → Rectangle → Regular polygon* (`MenuId.Constr.Polygon`).
- Drawing plane from a location and a normal point (*Drawing Plane → Location and normal*, `MenuId.Plane.OriginNormalPoint`).
- *Snap mode → Show axes* (`MenuId.Snap.ShowAxis`, `FrameImpl.OnShowFeatureAxis`) switches the display of the feature axes of shells (axes of holes and cylinders) on and off for all shells; the state is kept in the global settings.
- `JsonSerialize.ApplicationName` and `ApplicationVersion`: when set, every saved file gets an "Application" block with them, which readers that do not know it, 1.9.x included, ignore. `FileApplicationName` and `FileApplicationVersion` return those of a file read.
- UI building blocks from ShapeIt: `ConstructAction.ButtonInput`, `ConstructAction.FinishOnLastInput`, `CurrentMouseBeam`, `GeoPointProperty.CustomTextToValue` (`TextToValueEventArgs<T>`), `UndoRedoSystem.Suspend()`, `MenuResource.SetDynamicPopup`, `SvgIconRegistry` and `IIconPropertyEntry`.
- Further helpers: `CurveExtensions` (`CurvatureAt`, `RadiusAt`, `CurvatureExtrema`), `Curves.FindCommonPoint`, `TangentialContact`, `MinDist(Axis, ICurve, ...)`, `Plane.Invalid`, `Plane.Explicit()`, `Axis.Normalized`, `Text.GlyphToWorld`, `BVH<T>`/`BVHTree`, `Axis2D`, `CompoundShape.RoundVertices`.
- Some further public types came with the kernel and serve its own work, debugging or tests (for example `DebugBreak`, `SolverTrace`, `DomainDiagnostics`, `DualSurfaceCurveDiagnostics`, `CDTriangulation`, `ShellExtensions.RoundEdgesOld` and `RoundEdgesX`). They are not documented as API and may change.

In numbers, against 1.9.3: 58 new public types and 658 new public or protected members.

## Fixes

- **Solid booleans** (with the new engine): a cylinder or a sphere lying within the precision of the bottom of a box it is subtracted from, or touching it from inside in a line or a point, now becomes a cavity; before, the box was returned unchanged in a narrow band of offsets around the contact, although a gap of 1e-7 or an overlap of 1e-6 already gave the cavity.
- **Booleans on coaxial and NURBS faces**: the BRep regression case DifferenceBug18 (a difference on coaxial surfaces that 1.9.x never got right) is correct now, and a line touching a torus tangentially gives one intersection point instead of two 3e-6 apart.
- **Fillet and chamfer actions**: "Fillet" no longer fails on the edges it should round (see *What's new*); "Chamfer" no longer throws when a chamfer cannot be made, and replaces the shell of the solid instead of adding a loose shell next to it.
- **BSpline caches**: changing a `BSpline` (`Modify`, `Reverse`, `Trim`) discards all derived data, including the explicit polynomial form, which before still described the curve as it was before the change.
- **Tool bar update**: a command state updater that rebuilt the tool bars during start-up threw "Collection was modified".
- **STEP import speed**: the fallback of `PositionOf` on NURBS surfaces no longer builds the curves along the bounds anew for every point; `cup.step` (FreeCAD library) imports in 24 s instead of 26 s with 1.9.2, with the identical result.
- The merged kernel was checked against the test suite of master (all tests pass with either boolean engine), 113 import tests, a corpus of 210 STEP files (198 equal, 3 better, 9 neutral, 0 worse) and ShapeIt's BRep regression cases (no case worse than 1.9.x with master's engine). The bug fixes master had made since the common ancestor of the two kernels were checked one by one and carried over (among them #389, #515, #525, #567).

## Behaviour changes

- **A solid touching the hull of another one from inside in a line or a point** now becomes a cavity of `Solid.Subtract`, instead of the first solid being returned unchanged. This reverses the rule of #449 ("a cavity must not touch the hull"). Contact in a face still opens a pocket. With `CADABILITY_BOOLEAN_ENGINE=BRepOperation` the old behaviour applies.
- **The results of `Solid.Unite`, `Intersect` and `Subtract` come from another engine** and can differ in their faces and edges (how faces are split or merged, which edges are combined), with the same volume within the precision.
- **`Shell.GetOffset`** uses ShapeIt's algorithm (the offset of every face, fillets along the edges and spherical patches at the corners, trimmed by a boolean operation), and so does *Offset* of a shell (`ConstructShellOffset`). Results differ from 1.9.3; for ruled solids and solids of revolution it can return nothing or take minutes.
- **Feature axes** (the axis lines of holes and cylinders of a shell) are painted, and can be picked, only while *Snap mode → Show axes* is on. It is off by default and kept in the global settings (`KeepState.ShowFeatureAxis`).
- An override of `DerivationAt`/`Derivation2At` in a class derived from a CADability surface is no longer called (see the box at the top).
- `Plane.IsValid()` returns false for a plane with an invalid location (such as `Plane.Invalid`). `Plane.Interfere(sp, ep)` with `sp` equal to `ep` returns that point when it lies on the plane and an empty array otherwise. `Plane.Intersect(GeoPoint, GeoVector)` still throws a `PlaneException` for a parallel line, as in 1.9.
- New menu entries (see *What's new*). Existing menu ids are unchanged, `MenuID.Constr.BSpline.Points` included.
- The package depends on `System.Collections.Immutable` 9.0.6 in addition (used by `BooleanOperation`).

## Compatibility of files

Files stay exchangeable with 1.9.x in both directions: 1.10.0 reads the files of 1.9.x with the same geometry, and writes every class that 1.9.x knows in the format 1.9.x reads, in JSON (`.cdb.json`) and binary (`.cdb`). `FileFormatCompatibilityTests` checks this with files written by 1.9.2. Objects of the new classes (the swept surfaces, so for example fillets along curved edges, and the edges on them) cannot be read by 1.9.x. ShapeIt's own file format is not read.

## Known limitations

- `MakeHollow` of a sphere (radius 20, wall 2) takes about 8 s; the action computes it on the click, and the window does not respond meanwhile. Boxes and cylinders take well below a second.
- In a Debug build of CADability, `BooleanOperation` stops at a `Debug.Assert` for some hollows, and a wall of exactly half the width of a box throws in the debug consistency check. Release builds give the correct result or none.

## Package

`CADability.1.10.0.nupkg` contains `CADability.dll` and `CADability.xml` for netstandard2.0, with `ACadSharp.dll` and `ACadSharp.xml` 3.8.49 (FriendsOfCADability fork) embedded, as in 1.9.3. New dependency: `System.Collections.Immutable` 9.0.6; the other dependencies are unchanged from 1.9.3. The assembly carries nullable annotations (`?`) on members taken over from ShapeIt, e.g. `Shell? RoundEdges(...)`. Symbols are on the nuget.org symbol server (`CADability.1.10.0.snupkg`, Source Link).
