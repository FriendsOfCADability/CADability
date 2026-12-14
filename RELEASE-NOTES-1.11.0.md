# CADability 1.11.0

CADability 1.11.0 is on [nuget.org](https://www.nuget.org/packages/CADability/1.11.0). Minor release that prepares the move to CADability 2.0: what 2.0 removes and what an application can already stop using in 1.x is marked `[Obsolete]`, and the message names the replacement. It also brings the fixes that were found while 2.0 was prepared and that 1.10 has as well. Nothing else changes.

> **No recompilation needed, but new warnings.** 1.11.0 is source and binary compatible with 1.10.1: no public API is added, removed or changed. The only difference is that `GDI2DView`, `LayoutView` and `MultiViewProperty` override `Removed(IPropertyPage)` instead of `Removed(IPropertyTreeView)` (see Fixes), and a class derived from them that overrides either method keeps working without recompilation. Code that uses one of the marked types or members gets warning CS0618 (CS0672 for an override of a marked member). With `TreatWarningsAsErrors` such a build fails; replace the uses as the messages say, or suppress CS0618 for the time being. The version is a minor one because public API is marked as deprecated, which Semantic Versioning only allows in a minor release.

## Marked for removal in 2.0

The message of each attribute says what to use instead. Marked are only the things an application can already replace in 1.x:

| Marked in 1.11 | Use instead |
|---|---|
| `BRepOperation`, `BRepItem`, `CollisionDetection`, `Extension` (and `Extension.ContainsSameFace`), `BRepOpWith` | `Solid.Unite`, `Intersect`, `Subtract`, `SplitByPlane` or the static methods of `BooleanOperation` (the default engine since 1.10.0) |
| `GDI2DView`, `Project.GdiViews` | `ModelView` |
| `PrintToGDI(GDI2DView)` | `PrintToGDI(LayoutView)`: print a layout |
| `Gl`, `Glu`, `Wgl`, `Gdi`, `User`, `Kernel` | bindings of your own; in 2.0 they are internal types of CADability.Forms |
| `OpenGlCustomize` | nothing: its event is never raised |
| `IShowPropertyImpl` | `PropertyEntryImpl`, overriding `Flags` and `SubItems` |
| `PropertyEntryImpl.StateChangedEvent` | `PropertyEntryChangedStateEvent` |
| `FocusChangedDelegate`, `EditingDelegate`, `MouseButtonMode`, `StateChangedArgs.State.SubEntrySelected`, `StateChangedArgs.SelectedChild` | nothing: the property page does not use them |
| `IPropertyPage.ActiveView`, `GetFrame()`, `GetParent(IShowProperty)`, `IsOpen(IShowProperty)` | `IPropertyPage.Frame.ActiveView`, `IPropertyPage.Frame`, `IPropertyEntry.Parent`, `IPropertyEntry.IsOpen` |
| `Project.SerializeObject`, `DeserializeObject`, `DebuggerContainer.SerializeAndDeserialize`, `FinishDeserialization`, `IFinishDeserialization` | JSON: `JsonSerialize.ToStream` and `FromStream`, for a project `Project.WriteToFile`, `WriteToJson`, `ReadFromFile`, `ReadFromJson`; `IJsonSerializeDone` |
| `ImportCondor4Exception` | nothing: it is not thrown |
| `Make3D.ImportSTL(string)`, `Make3D.GetDtkFileType` | the class `ImportSTL`, whose `Read` returns shells (`Solid.MakeSolid` makes solids of them); there is no DTK import |
| `ISurface.GetContextMenuForParametrics` | nothing: it is not called |
| `ModelView.GetContentsAsBitmap()` | nothing: it returns null |
| `PaintTo3D.PointSymbol`, `PreparePointSymbol` | nothing: they are not used |
| `ParametricsDistanceActionOld` | `CADability.Actions.ParametricsDistanceAction`, which is created with the faces to move |
| `HashSetExtensions` and each of its methods | the methods of `HashSet<T>` and LINQ, as the message of each method says (`UnionWith`, `ExceptWith`, `IsSupersetOf`, `Count == 0`, `FirstOrDefault`, `SetEquals`; for `Intersection`, `Difference` and `SymmetricDifference` a copy of the set with `IntersectWith`, `ExceptWith` or `SymmetricExceptWith`) |
| `GaussNewtonMinimizer.ConeFitOld`, `CylinderFitOld`, `ISurfaceImpl.FitOld`, `NurbsSurface.GetCanonicalFormOld`, `SweptCircleSurface.UDirectionOld`, `Geometry.TangentCCOld`, `Plane.FromPointsOld`, `BoxedSurfaceExtension.QuadricFitOld` | the methods of the same name without `Old`; `ConeFit` takes the points as `IArray<GeoPoint>` (`points.ToIArray()`) and a precision |

Not marked, because 1.x has no replacement to switch to: the renames of 2.0 (`BoundingCube` → `BoundingBox`, `GetShowProperties` → `GetPropertyEntry`), the types that `IShowProperty` uses in its signatures (`IPropertyTreeView`, `StateChangedDelegate`, `ShowPropertyEntryType`, `ShowPropertyLabelFlags`; marking them would warn every class that implements `IShowProperty`), `Substitutes.PaintEventArgs.Graphics` (CADability does not read it, but views of an application may), the GDI+ types in `IPaintTo3D`, `IUIService`, `Picture` and `Icon` (images become `RasterImage`, page settings `PageSetup`), the members that move to the new packages `CADability.LegacyBinary` (binary files) and `CADability.Printing.Gdi` (`PrintToGDI`, `AddToGraphicsPath`, `CreateGraphicsPath`, `ModOp2D.Matrix2D`, `Picture.Clip`), and the members of the `IShowProperty` interface. The release notes of 2.0 list them in their migration table.

## Fixes

- **Splitting a solid by a plane that does not cut it**: `Solid.SplitByPlane` threw a `NullReferenceException` for a plane that touches a face or an edge of the solid (or nearly does). `BooleanOperation.SplitByPlane` returned no part at all for any plane that does not cut the solid, so the interactive split (`SplitSolidByPlane`) removed the solid from the model. Now `Solid.SplitByPlane` returns a single copy of the solid, as documented, and `BooleanOperation.SplitByPlane` returns the whole shell as the part on its side of the plane, also when the plane cuts the bounding box but not the solid (a sphere, a torus, a box that is not aligned with the axes). `Solid.SplitByPlane` uses `BooleanOperation` now, like `Unite`, `Intersect` and `Subtract` since 1.10.0; it gives the same parts in the same order as `BRepOperation`, which stays selectable with `CADABILITY_BOOLEAN_ENGINE=BRepOperation`.
- **Cloning a mirrored pipe surface** (`SweptCircleSurface`, the surface of fillets and pipes): `Clone` recalculated the normal of the plane of the spine, which defines the v parameter of the surface. After a reflection that normal may point the other way, so the clone of a face was another part of the pipe, off by its diameter: copies of such faces, solids and shells had a wrong shape, and boolean operations or measurements on copies gave wrong results. `Clone` now keeps the normal.
- **Reading a JSON file with a CADability type this version does not know** (from a newer version, or one that was removed) threw an `ArgumentNullException`. Such an object in the list of objects of a model is now skipped, like objects of other unknown types, and the rest of the file is read. Where an unknown type stands for a part of a known object, such as the surface of a face or a layer, the file still cannot be read, as with other unknown types.
- **Renaming in the property page** had no effect for a model, a layout view, a patch of a layout and a schedule: the property page reports an edited label with `IPropertyEntry.EndEdit`, which `IShowPropertyImpl` ignored, so their `LabelChanged` was never called. `IShowPropertyImpl.EndEdit` now calls `LabelChanged` when an edit of the label ended with a changed text, so overrides of `LabelChanged` in an application run as well. `PropertyEntryImpl.EndEdit` no longer throws a `NotImplementedException` for entries that do not override it.
- A handler added to `IPropertyEntry.PropertyEntryChangedStateEvent` of an entry derived from `IShowPropertyImpl` was never called and could not be removed. Such handlers now get the selection, unselection and opening of the entry, and `-=` removes them. A handler that had no effect until now runs for the first time.
- The property entries of a block reference, of a layout view, of the group of views (`MultiViewProperty`) and of a GDI view cleaned up in `Removed(IPropertyTreeView)`, which nothing calls. They now clean up in `Removed(IPropertyPage)`, when they are removed from the property page: a block reference no longer keeps its handlers for added user data, which could throw a `NullReferenceException` after the entry was removed, and the patches of a layout no longer add a further set of model event handlers each time the layout view is shown.
- A new animated view whose default name was taken got the name pattern of the GDI views ("GDI View 2" instead of "Animated view 2").

## Package

`CADability.1.11.0.nupkg` contains `CADability.dll` and `CADability.xml` for netstandard2.0, with `ACadSharp.dll` and `ACadSharp.xml` 3.8.49 (FriendsOfCADability fork) embedded, as in 1.10.1. Dependencies are unchanged. Symbols are on the nuget.org symbol server (`CADability.1.11.0.snupkg`, Source Link).
