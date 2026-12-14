# CADability 1.11.0

CADability 1.11.0 is on [nuget.org](https://www.nuget.org/packages/CADability/1.11.0). Minor release that prepares the move to CADability 2.0: what 2.0 removes and what an application can already stop using in 1.x is marked `[Obsolete]`, and the message names the replacement. It also brings the fixes that were found while 2.0 was prepared and that 1.10 has as well. Nothing else changes.

> **No recompilation needed, but new warnings.** 1.11.0 is source and binary compatible with 1.10.1: no public API is added, removed or changed. Code that uses one of the marked types or members gets warning CS0618 (CS0672 for an override of a marked member). With `TreatWarningsAsErrors` such a build fails; replace the uses as the messages say, or suppress CS0618 for the time being. The version is a minor one because public API is marked as deprecated, which Semantic Versioning only allows in a minor release.

## Marked for removal in 2.0

The message of each attribute says what to use instead. Marked are only the things an application can already replace in 1.x:

| Marked in 1.11 | Use instead |
|---|---|
| `BRepOperation`, `BRepItem`, `CollisionDetection`, `Extension`, `BRepOpWith` | `Solid.Unite`, `Intersect`, `Subtract`, `SplitByPlane` or the static methods of `BooleanOperation` (the default engine since 1.10.0) |
| `GDI2DView`, `Project.GdiViews` | `ModelView` |
| `Gl`, `Glu`, `Wgl`, `Gdi`, `User`, `Kernel` | bindings of your own; in 2.0 they are internal types of CADability.Forms |
| `OpenGlCustomize` | nothing: its event is never raised |
| `IShowPropertyImpl` | `PropertyEntryImpl`, overriding `Flags` and `SubItems` |
| `ShowPropertyEntryType`, `ShowPropertyLabelFlags` | `PropertyEntryType` (`IPropertyEntry.Flags`) |
| `StateChangedDelegate`, `PropertyEntryImpl.StateChangedEvent` | `PropertyEntryChangedStateDelegate`, `PropertyEntryChangedStateEvent` |
| `IPropertyTreeView`, `FocusChangedDelegate`, `EditingDelegate`, `MouseButtonMode`, `StateChangedArgs.State.SubEntrySelected`, `StateChangedArgs.SelectedChild` | `IPropertyPage`; the others are not used by the property page |
| `IPropertyPage.ActiveView`, `GetFrame()`, `GetParent(IShowProperty)`, `IsOpen(IShowProperty)` | `IPropertyPage.Frame.ActiveView`, `IPropertyPage.Frame`, `IPropertyEntry.Parent`, `IPropertyEntry.IsOpen` |
| `Substitutes.PaintEventArgs.Graphics` | nothing: CADability does not read it |
| `Project.SerializeObject`, `DeserializeObject`, `DebuggerContainer.SerializeAndDeserialize`, `FinishDeserialization`, `IFinishDeserialization` | JSON: `Project.WriteToFile`, `WriteToJson`, `ReadFromFile`, `ReadFromJson`, and `IJsonSerializeDone` |
| `ImportCondor4Exception` | nothing: it is not thrown |
| `Make3D.ImportSTL(string)`, `Make3D.GetDtkFileType` | the class `ImportSTL`; there is no DTK import |
| `ISurface.GetContextMenuForParametrics` | nothing: it is not called |
| `ModelView.GetContentsAsBitmap()` | nothing: it returns null |
| `PaintTo3D.PointSymbol`, `PreparePointSymbol` | nothing: they are not used |
| `ParametricsDistanceActionOld` | `ParametricsDistanceAction` |
| `HashSetExtensions` | the methods of `HashSet<T>` (`UnionWith`, `ExceptWith`, `IsSupersetOf`, `Count == 0`, `SetEquals`, `IntersectWith`, `SymmetricExceptWith`) |
| `GaussNewtonMinimizer.ConeFitOld`, `CylinderFitOld`, `ISurfaceImpl.FitOld`, `NurbsSurface.GetCanonicalFormOld`, `SweptCircleSurface.UDirectionOld`, `Geometry.TangentCCOld`, `Plane.FromPointsOld`, `BoxedSurfaceExtension.QuadricFitOld` | the methods of the same name without `Old` |

Not marked, because 1.x has no replacement to switch to: the renames of 2.0 (`BoundingCube` → `BoundingBox`, `GetShowProperties` → `GetPropertyEntry`), the GDI+ types in `IPaintTo3D`, `IUIService`, `Picture` and `Icon` (images become `RasterImage`, page settings `PageSetup`), the members that move to the new packages `CADability.LegacyBinary` (binary files) and `CADability.Printing.Gdi` (`PrintToGDI`, `AddToGraphicsPath`, `CreateGraphicsPath`, `ModOp2D.Matrix2D`, `Picture.Clip`), and the members of the `IShowProperty` interface. The release notes of 2.0 list them in their migration table.

## Fixes

- **Splitting a solid by a plane that does not cut it**: `Solid.SplitByPlane` threw a `NullReferenceException` for a plane that misses the solid or only touches a face, and `BooleanOperation.SplitByPlane` returned no part at all, so the interactive split (`SplitSolidByPlane`) removed the solid from the model. Now `Solid.SplitByPlane` returns a single copy of the solid, as documented, and `BooleanOperation.SplitByPlane` returns the whole shell as the part on its side of the plane. `Solid.SplitByPlane` uses `BooleanOperation` now, like `Unite`, `Intersect` and `Subtract` since 1.10.0; it gives the same parts in the same order as `BRepOperation`, which stays selectable with `CADABILITY_BOOLEAN_ENGINE=BRepOperation`.
- **Reading a JSON file with a CADability type this version does not know** (from a newer version, or one that was removed) threw an `ArgumentNullException`. Such objects are now read as unknown objects and skipped, like objects of other unknown types, and the rest of the file is read. This lets 1.11 open files of 2.0 that contain types 1.x does not have.
- **Renaming in the property page** had no effect for a model, a layout view, a patch of a layout and a schedule: the property page reports an edited label with `IPropertyEntry.EndEdit`, which `IShowPropertyImpl` ignored, so their `LabelChanged` was never called. `IShowPropertyImpl.EndEdit` now calls `LabelChanged` when an edit of the label ended with a changed text. `PropertyEntryImpl.EndEdit` no longer throws a `NotImplementedException` for entries that do not override it.
- A handler added to `IPropertyEntry.PropertyEntryChangedStateEvent` of an entry derived from `IShowPropertyImpl` was never called and could not be removed. Such handlers now get the selection, unselection and opening of the entry, and `-=` removes them.
- The property entries of a block reference, of a layout view, of the group of views (`MultiViewProperty`) and of a GDI view cleaned up in `Removed(IPropertyTreeView)`, which nothing calls. They now clean up in `Removed(IPropertyPage)`, when they are removed from the property page: a block reference no longer keeps its handlers for added user data, which could throw a `NullReferenceException` after the entry was removed, and the patches of a layout no longer add a further set of model event handlers each time the layout view is shown.
- A new animated view whose default name was taken got the name pattern of the GDI views ("GDI View 2" instead of "Animated view 2").

## Package

`CADability.1.11.0.nupkg` contains `CADability.dll` and `CADability.xml` for netstandard2.0, with `ACadSharp.dll` and `ACadSharp.xml` 3.8.49 (FriendsOfCADability fork) embedded, as in 1.10.1. Dependencies are unchanged. Symbols are on the nuget.org symbol server (`CADability.1.11.0.snupkg`, Source Link).
