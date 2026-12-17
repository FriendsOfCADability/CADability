# CADability 2.0.0

CADability 2.0.0 is on [nuget.org](https://www.nuget.org/packages/CADability/2.0.0). Major release: it cuts off what version 1.x only kept for history ([#256](https://github.com/FriendsOfCADability/CADability/issues/256)). The kernel no longer depends on GDI+ (`System.Drawing.Common`) and calls no native library, so `CADability.dll` runs on every platform .NET runs on, including Linux, macOS and WebAssembly ([#412](https://github.com/FriendsOfCADability/CADability/issues/412), [#561](https://github.com/FriendsOfCADability/CADability/issues/561)). Reading the binary file format of 1.x moves into the new package **CADability.LegacyBinary**, printing layouts with GDI+ into the new package **CADability.Printing.Gdi**. `BooleanOperation` is the only boolean engine; `BRepOperation` is gone. `BoundingCube` is renamed to `BoundingBox`, and the members marked `[Obsolete]` in 1.x are removed. Files stay exchangeable with 1.x.

> **Recompilation required, and most applications need source changes.** 2.0.0 is neither source nor binary compatible with 1.x (1.10 and 1.11). What most applications run into:
>
> - **`BoundingCube` is `BoundingBox` now**, with its members and every method that returns or takes one (`GetBoundingCube()` → `GetBoundingBox()`, ...). A compiler error names the replacements (see *Migration*).
> - **Binary `.cdb` files** are read only with the package `CADability.LegacyBinary` and a call of `BinaryProjectFormat.Register()`. Without it, `Project.ReadFromFile` throws `BinaryFormatNotSupportedException` for such a file. CADability writes only JSON.
> - **GDI+ types are gone from the public API.** Images are `RasterImage` or `byte[]` instead of `System.Drawing.Bitmap`, font styles `CADability.Substitutes.FontStyle` instead of `System.Drawing.FontStyle`, and page settings the neutral `PageSetup` instead of `PageSettings` and `PrintDocument`. This changes the interfaces `IPaintTo3D` and `IUIService`: **renderers and user interfaces outside this repository have to be adapted.** What needs GDI+ is in the package `CADability.Printing.Gdi` (Windows only). `Color`, `Point`, `Rectangle` and `Size` of `System.Drawing` stay; they are part of netstandard2.0 and work everywhere.
> - **The Win32 and OpenGL bindings are no longer public** (`CADability.Gl`, `Glu`, `Wgl`, `Gdi`, `User`, `Kernel`). Applications that call OpenGL themselves need bindings of their own.
> - **Property entries are returned by `GetPropertyEntry`.** `IGeoObject.GetShowProperties(IFrame)` and `IView.GetShowProperties(IFrame)` are named like `ISurface.GetPropertyEntry(IFrame)` now. A geo object of your own that overrides `GetShowProperties` gets a compiler error until the override is renamed. The interface `IShowProperty` and the base class `IShowPropertyImpl` of 1.x are gone; property entries derive from `PropertyEntryImpl`.
> - **The members that were `[Obsolete]` in 1.x are removed.**
>
> The packages still target netstandard2.0, so .NET Framework 4.8 keeps working.

## Migration

| 1.x | 2.0 |
|---|---|
| `BoundingCube`, `BoundingCube.EmptyBoundingCube`, `InfiniteBoundingCube`, `UnitBoundingCube` | `BoundingBox`, `BoundingBox.Empty`, `Infinite`, `UnitCube` (read-only now; it was a mutable static field) |
| `GetBoundingCube()`, `HitBoundingCube`, `AllBoundingCubes`, parameters named `boundingCube` | `GetBoundingBox()`, `HitBoundingBox`, `AllBoundingBoxes`, `boundingBox` |
| `Project.ReadFromStream(stream)` (binary) | `BinaryProjectFormat.Read(stream)` of `CADability.LegacyBinary`; or call `BinaryProjectFormat.Register()` once and keep using `Project.ReadFromFile` |
| `Project.BindToTypeEvent` | `BinaryProjectFormat.BindToType` |
| `Project.WriteToStream`, `SerializeObject`, `DeserializeObject` | none: write JSON (`Project.WriteToFile`, `WriteToJson`) |
| `IPaintTo3D.PrepareIcon`, `PrepareBitmap`, `DisplayIcon`, `DisplayBitmap`, `RectangularBitmap` with `Bitmap` | the same methods with `RasterImage` |
| `IPaintTo3D.PrepareText`, `Text` with `System.Drawing.FontStyle` | with `CADability.Substitutes.FontStyle` (same names and values) |
| `IUIService.GetBitmap` returning `Bitmap` | returns `RasterImage` |
| `IUIService.ShowPageSetupDlg(ref PrintDocument, PageSettings, ...)`, `ShowPrintDlg(ref PrintDocument)` | `PageSetup ShowPageSetupDlg(PageSetup)`, `PageSetup ShowPrintDlg(PageSetup)`: they return the chosen settings, or null when cancelled |
| `IUIService.CreatePaintInterface(Bitmap, double)` | removed; the kernel asks the new `IUIService.Print(IView, PageSetup)` to print |
| `LayoutView.Print(PrintDocument)` | `LayoutView.Print()`, with the new property `LayoutView.PageSetup` |
| `Layout.pageSettings` | `Layout.PageSetup` (and `Project.DefaultPageSetup` for the project) |
| `Picture.Bitmap`, `Picture.Set(Bitmap, ...)`, `SetBitmapNoUndo` | `Picture.ImageData`, `Picture.Set(byte[], ...)`, `SetImageDataNoUndo` (the bytes of a PNG, JPEG, GIF or BMP file) |
| `Icon.Set(Bitmap, ...)` | `Icon.Set(byte[], ...)` |
| `ICurve2D.AddToGraphicsPath`, `Border.AddToGraphicsPath`, `SimpleShape.AddToGraphicsPath`, `CompoundShape.CreateGraphicsPath`, `ModOp2D.Matrix2D` | extension methods of `CADability.Printing.Gdi.GdiGeometry` (package `CADability.Printing.Gdi`) (the last one as `ToGdiMatrix()`) |
| `Picture.Clip` | extension method `CADability.Printing.Gdi.GdiImages.Clip` (package `CADability.Printing.Gdi`); `GdiImages` also converts between `RasterImage` and GDI+ images (`ToGdiBitmap`, `ToRasterImage`) and reads other formats such as TIFF (`ReadImageFile`) |
| `PrintToGDI` | `CADability.Printing.Gdi.PrintToGDI` (package `CADability.Printing.Gdi`); `GdiPrinting` of the same package prints a layout with it |
| `CADability.Gl`, `Glu`, `Wgl`, `Gdi`, `User`, `Kernel` | internal types of CADability.Forms; no public replacement |
| `OpenGlCustomize` (`SetProjectionEvent`, `PaintToBitmap`) | removed; the event was never raised, `PaintToBitmap` threw |
| `BRepOperation`, `BRepItem`, `CollisionDetection`, `Extension.ContainsSameFace`, environment variable `CADABILITY_BOOLEAN_ENGINE` | `Solid.Unite`, `Intersect`, `Subtract`, `SplitByPlane`, or the static methods of `BooleanOperation` |
| `GDI2DView`, `Project.GdiViews`, menu id `MenuId.View.NewGDIView` | `ModelView` |
| `ParametricsDistanceActionOld` | `ParametricsDistanceAction` |
| `BRepOpWith` | `Solid.Unite`, `Intersect`, `Subtract`, `SplitByPlane` (it belonged to a context menu of the solid that was never shown) |
| `ISurface.GetContextMenuForParametrics` | removed; nothing called it. Surfaces outside CADability that implement it keep compiling; the method is just no longer part of the interface |
| `ISurface.DerivationAt`, `Derivation2At` | `DerivativeAt`, `Derivative2At` (CADability no longer called the old names since 1.10.0) |
| `Face.Intersect(Face)` | `Face.GetInnerIntersection` |
| `Shell.GetOffset(double, bool, Dictionary<Edge, Edge>)` | `ShellExtensions.GetOffset(this Shell, double)` |
| `ProjectedCurve(ICurve, ISurface, bool, BoundingRect, double precision)` | the constructor without the precision |
| `InterpolatedDualSurfaceCurve.ProjectedCurve` | `ProjectedCurve` (the nested class is internal now; it is the format in which files stay readable by 1.9.x) |
| `BSpline.IsClosed` (get and set), which was the periodic flag | `BSpline.IsPeriodic` with the same meaning, setter included; `((ICurve)spline).IsClosed` for "ends where it starts" ([#409](https://github.com/FriendsOfCADability/CADability/issues/409)). The property is removed rather than changed, so that code passing it to `ThroughPoints` or `SetData` as the periodic flag does not silently make clamped closed splines periodic |
| `Make3D.ImportSTL(string)` | the class `ImportSTL` |
| `Make3D.MakeOffset`, `Difference`, `Intersection(Shell, Solid)`, `PlaneIntersection`, `GetShape(s)`, `ImportDtk`, `GetDtkFileType`, `Curtail`, `MakePrismMiter` with a point array | removed; they were not implemented (they threw or returned nothing) |
| `GeneralCurve.MakeTetraederHull()` | removed; the hull is built on demand |
| `BoundingRect.InflateRelative` | removed |
| `DoubleProperty`, `LengthProperty`, `AngleProperty`, `GeoPointProperty`, `GeoVectorProperty`, `StringProperty`: `Set...Event`, `Get...Event`, `LabelChangedEvent`, `LockedChangedEvent`, `ModifyWithMouseEvent`, `CheckMouseButton`, the constructors with a resource id only, `DoubleProperty.DoubleValue`, `NotifyOnLostFocusOnly`, ... | the constructors with get and set delegates (`EditableProperty<T>.GetValueDelegate`, `SetValueDelegate`) or with an object and a property name, and the fields `LockedChanged`, `LabelTextChanged`, `ModifyWithMouse` |
| constructors of these properties with `autoModifyWithMouse` | the same without the parameter; it was not evaluated |
| `ModelView.GetContentsAsBitmap()` | removed; it returned null |
| `IPropertyTreeView`, `FocusChangedDelegate`, `EditingDelegate`, `IShowProperty.Added(IPropertyTreeView)`, `Removed(IPropertyTreeView)`, `OwnerDrawHeight`, `FrameImpl.FocusChanged` | `IPropertyPage` and `IPropertyEntry.Added(IPropertyPage)`, `Removed(IPropertyPage)`; no control implemented `IPropertyTreeView` any more, so these were never called |
| `IShowProperty`, `StateChangedDelegate`, `StateChangedEvent` (also that of `PropertyEntryImpl`) | `IPropertyEntry`, `PropertyEntryChangedStateDelegate`, `PropertyEntryChangedStateEvent` |
| `IShowPropertyImpl` as base class | `PropertyEntryImpl`, the one base class of the property entries now. `Flags` is abstract there; `LabelChanged` is `protected`; `propertyTreeView` is `propertyPage`, `labelTextInternal` is `LabelText`. All entries of CADability that derived from `IShowPropertyImpl` (`Project`, `Model`, `ModelView`, `Settings`, the lists of attributes and others) derive from `PropertyEntryImpl` now |
| overrides of `IShowPropertyImpl.LabelType`, `EntryType`, `SubEntriesCount`, `SubEntries` | override `Flags` and `SubItems`. `PropertyEntryType` replaces `ShowPropertyLabelFlags` and `ShowPropertyEntryType`: the label flags have the same names (`Editable` is `LabelEditable`), an entry type `GroupTitle` or `Seperator` is the flag of that name, and an entry with sub entries adds `HasSubEntries` |
| `SubEntries`, `SubEntriesCount` of the entries of CADability (e.g. `PropertyEntryImpl`, `Settings`, `DimensionStyleList`) | `SubItems`, `SubItems.Length` |
| `IShowPropertyImpl.HelpLink`; `Selected()`, `UnSelected()`; `IsSelected` | `ResourceId`; `Selected(IPropertyEntry)`, `UnSelected(IPropertyEntry)`; `IPropertyPage.SelectEntry`, `GetCurrentSelection` |
| `IShowPropertyImpl.InfoText`, `Hidden`, `SetFocus`, `OnEnterPressed`, `OnVisibilityChanged`, `ChildSelected`, `SuppressFlags`, `Concat`, `Update`; `StateChangedArgs.SelectedChild`, `StateChangedArgs.State.SubEntrySelected`; `MouseButtonMode` | removed; the property page did not use them, and nothing raised `SubEntrySelected` |
| `IPropertyPage.GetParent`, `IsOpen(IShowProperty)`, `ActiveView`, `GetFrame` | `IPropertyEntry.Parent`, `IPropertyEntry.IsOpen`, `IPropertyPage.Frame.ActiveView`, `IPropertyPage.Frame` |
| `IGeoObject.GetShowProperties(IFrame)`, `IView.GetShowProperties(IFrame)` and their overrides | `GetPropertyEntry(IFrame)`, the name `ISurface` already uses; geo objects and views of your own rename their override |
| `HatchStyle.GetShowProperty()`, `IMultiObjectUserData.GetShowProperty(GeoObjectList)` | `GetPropertyEntry()`, `GetPropertyEntry(GeoObjectList)` |
| `ConstructAction.InputContainer.GetShowProperties()`, `SetShowProperties(...)` | `GetPropertyEntries()`, `SetPropertyEntries(...)` |
| `SelectedObjectsProperty.ShowOpen`, `ShowSelected` with `IShowProperty` | the same with `IPropertyEntry` |
| `IPropertyTreeView.SetFont`, `PaintEventArgs.Graphics`, `IShowPropertyImpl.SelectedBckgColor`, `SelectedTextColor`, `UnselectedBckgColor`, `UnselectedTextColor` | removed (remnants of the control centre of 1.x) |
| `PaintTo3D.PointSymbol`, `PreparePointSymbol` | removed; they were not used |
| `GaussNewtonMinimizer.ConeFitOld`, `CylinderFitOld`, `ISurfaceImpl.FitOld`, `NurbsSurface.GetCanonicalFormOld`, `SweptCircleSurface.UDirectionOld`, `Geometry.TangentCCOld`, `Plane.FromPointsOld`, `BoxedSurfaceExtension.QuadricFitOld` | the methods of the same name without `Old`; the old implementations were kept for reference and not called |
| `FinishDeserialization`, `IFinishDeserialization` | removed (deprecated since the BinaryFormatter); JSON objects use `IJsonSerializeDone` |
| `ImportCondor4Exception` | removed (the last remainder of the CONDOR 4 import) |
| `HashSetExtensions` (`AddMany`, `RemoveMany`, `ContainsAll`, `IsEmpty`, `GetAny`, `GetAndRemoveAny`, `IsEqualTo`, `Intersection`, `Difference`, `SymmetricDifference` on `HashSet<T>`) | internal; it bridged the removal of PowerCollections. Use the methods of `HashSet<T>`: `UnionWith`, `ExceptWith`, `IsSupersetOf`, `Count == 0`, `SetEquals`, `IntersectWith`, `SymmetricExceptWith` |
| `DebuggerContainer.SerializeAndDeserialize` | removed |
| the action `Measure` | removed; it was a placeholder |
| settings `DontUse.WindowsForms`, `DontSave.System.Drawing` | removed; see *Behaviour changes* |

`CADability.Forms`, the Windows Forms user interface, is not a NuGet package: the classes moved there come with the source code of this repository. The classes that need GDI+ and that an application of its own may want to use are in the package `CADability.Printing.Gdi`. In numbers, against 1.10.1: 58 public types are removed (the renamed `BoundingCube` not counted), most of them the Win32 and OpenGL bindings, the delegates of the obsolete property events and the interfaces and base class of the property tree of 1.x, and about 330 public members of other types are removed, renamed or changed, about 190 of them members of `IShowProperty`, their overrides in the entries of CADability and the methods named after it.

### Adapting a renderer or user interface of your own

Applications with their own `IPaintTo3D` or `IUIService` (a GDI+ or OpenGL renderer, a canvas of their own) need more than the renames above. What the migration of such an application showed:

- **Images.** GDI+ renderers decode a `RasterImage` themselves: open `image.OpenRead()`, make a `Bitmap` of the stream and return a copy of it, because GDI+ needs the stream as long as a bitmap made from it lives. They keep the result per `RasterImage` instance, e.g. in a `ConditionalWeakTable<RasterImage, Bitmap>`. `IUIService.GetBitmap` should return the same `RasterImage` instance for the same name, so that the renderer's cache works. `GdiImages` of the package `CADability.Printing.Gdi` does both: `ToGdiBitmap` decodes and caches, `Share` makes a `RasterImage` of a `Bitmap` that `ToGdiBitmap` returns without decoding it again.
- **Font styles.** `CADability.Substitutes.FontStyle` has the values of `System.Drawing.FontStyle`, so a cast converts it: `(System.Drawing.FontStyle)fontStyle`. In a file that also uses `System.Drawing`, `using FontStyle = CADability.Substitutes.FontStyle;` resolves the name.
- **Matrices.** Without `ModOp2D.Matrix2D` a GDI+ matrix is built from `ModOp2D.Matrix`: `new Matrix((float)m[0, 0], (float)m[1, 0], (float)m[0, 1], (float)m[1, 1], (float)m[0, 2], (float)m[1, 2])`.
- **Printing.** `IUIService.Print(IView, PageSetup)` prints; on Windows, `GdiPrinting.Print(view, pageSetup)` of `CADability.Printing.Gdi` does it for a `LayoutView` as CADability.Forms does. `ShowPageSetupDlg` and `ShowPrintDlg` convert with `GdiPrinting.CreatePrintDocument(pageSetup)` and `PageSettings.ToPageSetup()`. Layouts are printed as vector graphics; to print with the rendered bitmaps of the patches (the global setting `Printing.PrintingMode` other than 1), set `GdiPrinting.BitmapRenderer` at start-up to a function that makes a renderer for a bitmap, e.g. an OpenGL `IPaintTo3D` rendering into it.
- **OpenGL and Win32 bindings.** `OpenGL.cs` and `Gdi.cs` of CADability.Forms can be copied into the application (MIT license) and put into its own namespace.
- **Binary files.** An application that read binary files with a `BinaryFormatter` and a binder of its own can leave both to `BinaryProjectFormat.Read(stream)`, which binds the types to the loaded CADability whatever version the file names.
- **.NET Framework.** Binding redirects of `CADability` in `app.config` have to name the new assembly version, `2.0.0.0`.

## What's new

- **New package `CADability.LegacyBinary`** for the binary `.cdb` files of CADability 1.x, which used the BinaryFormatter. `BinaryProjectFormat.Register()` once at start-up lets `Project.ReadFromFile` open them again; `BinaryProjectFormat.Read(Stream)` reads one from a stream, `IsSupported` tells whether the runtime has a BinaryFormatter, and the event `BindToType` maps renamed types. It targets netstandard2.0 and net10.0. It needs a runtime with the BinaryFormatter: .NET Framework, or .NET 5 to 8, or .NET 10 and later with `EnableUnsafeBinaryFormatterSerialization` set to true (on net10.0 the package brings the BinaryFormatter through `System.Runtime.Serialization.Formatters`). Read only files you trust. The package has the version of CADability and is always released with it.
- `BinaryFormatNotSupportedException` (a `NotSupportedException`): thrown by `Project.ReadFromFile` for a binary file when the package is not registered or the runtime has no BinaryFormatter.
- `RasterImage`: the bytes of a PNG, JPEG, GIF or BMP file with its `Format`, `Width` and `Height` (`FromFile`, `GetData`, `OpenRead`). The paint interface decodes it and caches the result per instance.
- `CADability.Substitutes.FontStyle`: the font styles with the names and values of `System.Drawing.FontStyle`.
- **New package `CADability.Printing.Gdi`** (netstandard2.0, Windows only, as `System.Drawing.Common`): what needs GDI+ and was in the kernel up to 1.x. `GdiPrinting` prints a layout (`Print(IView, PageSetup)`) and converts page settings (`CreatePrintDocument`, `ApplyTo`, `ToPageSetup`), `PrintToGDI` is the GDI+ paint interface for printing, `GdiImages` converts between `RasterImage` and GDI+ images and reads further image formats, and `GdiGeometry` makes GDI+ paths and matrices of 2D curves, shapes and `ModOp2D`. An application with a user interface of its own prints layouts with it; before, the printing needed internals of the kernel. The package has the version of CADability and is always released with it.
- `IUIService.Print(IView, PageSetup)` and `LayoutView.PageSetup`: printing without GDI+ in the kernel. The user interface prints; `CadFrame` of CADability.Forms does it with GDI+ (`CADability.Printing.Gdi`) as before.
- `RenamedTypes.NameToWrite` (the name under which a type is written, so that 1.x reads files of 2.0) and `RenamedTypes.LegacySubstitute` (the GDI+ substitutes for reading files of 1.x). `Project.LegacyBinaryReader` is the hook that `CADability.LegacyBinary` sets.
- SVG colours are parsed without `ColorTranslator`, now also in the CSS forms `#RGBA` and `#RRGGBBAA`.

## Fixes

- **Splitting a solid by a plane that does not cut it** (`Solid.SplitByPlane`, `BooleanOperation.SplitByPlane` and the interactive split, `SplitSolidByPlane`): `BooleanOperation` returned no part at all, so the interactive split removed the solid from the model, and `BRepOperation` threw a `NullReferenceException` for a plane that only touched a face. Now `Solid.SplitByPlane` returns a single copy of the solid, as documented, and `BooleanOperation.SplitByPlane` returns the whole shell as the part on its side of the plane, also when the plane cuts the bounding box but not the solid (a sphere, a torus, a box that is not aligned with the axes).
- **Cloning a mirrored pipe surface** (`SweptCircleSurface`, the surface of fillets and pipes): `Clone` recalculated the normal of the plane of the spine, which defines the v parameter of the surface. After a reflection that normal may point the other way, so the clone of a face was another part of the pipe, off by its diameter: copies of such faces, solids and shells had a wrong shape, and boolean operations or measurements on copies gave wrong results. `Clone` now keeps the normal.
- **Reading a JSON file with a type that no longer exists** threw an `ArgumentNullException` when the type was a CADability type without an assembly name. Such objects are now skipped like objects of other unknown types; this is how files with a `GDI2DView` are read.
- **Splitting and trimming a closed spline across its seam.** `ICurve.Split(double, double)` of a `BSpline` built a periodic spline of twice the poles and knots, which is invalid for a spline with clamped knots (the middle knot got a multiplicity of 2 · degree + 1). A clamped spline that ends where it starts is now split into the part between the two positions and the part across the seam, joined from the pieces on either side of it; an open spline gives no parts, as an open `Polyline` does. `ICurve.Trim` with the start after the end, which goes through it, trimmed a planar periodic spline to a wrong curve, because only the 3d form of the part across the seam was taken over: in a test the end point was 18 units off on a curve 20 units wide.
- **DXF export: group 11 of a TEXT** is now always the anchor point. For left aligned text it was written as (0,0,0); a reader that takes the group as authoritative put such a text at the origin.
- **DXF import: an MTEXT group without closing brace** (`{abc`) lost its last character, and an opening brace at the very end dropped the whole MTEXT. Escaped braces (`\{`, `\}`) no longer open or close a group.
- **DXF/DWG import: table cells** whose file has no content format of their own are drawn with half the row height again; with ACadSharp 3.8.86 and later they got AutoCAD's default height 0.18 and were drawn tiny. Block cells no longer show `BLOCK_RECORD:<name>` as text.
- `PaintToOpenGLException` no longer shows a message box from its constructor; the exception reaches the caller.
- A new animated view whose default name was taken got the name pattern of the GDI views.
- **Renaming in the property page** had no effect for a model, a layout view, a patch of a layout and a schedule: the property page reports an edited label with `IPropertyEntry.EndEdit`, which their base class ignored, so their `LabelChanged` was never called. `PropertyEntryImpl.EndEdit` now calls `LabelChanged` when an edit of the label ended with a changed text; before, it threw a `NotImplementedException` for entries that did not override it.
- A handler added to `IPropertyEntry.PropertyEntryChangedStateEvent` of an entry derived from the former `IShowPropertyImpl` was never called, because the interface event was forwarded to the old `StateChangedEvent`, which those entries did not raise. Such handlers now get the selection, unselection and opening of the entry.
- The property entries of a block reference, of a layout view and of the view group (`MultiViewProperty`) cleaned up in `Removed(IPropertyTreeView)`, which nothing called. They now clean up when they are removed from the property page: a block reference no longer keeps its handlers for added user data, which could throw a `NullReferenceException` after the entry was removed, and the patches of a layout no longer add a further set of model event handlers each time the layout view is shown.

## Behaviour changes

- **One boolean engine.** `Solid.Unite`, `Intersect` and `Subtract` have used `BooleanOperation` since 1.10.0; the fallback to `BRepOperation` with `CADABILITY_BOOLEAN_ENGINE=BRepOperation` is removed together with `BRepOperation`. `Solid.SplitByPlane` uses `BooleanOperation.SplitByPlane` now; on a box and a cylinder with horizontal, reversed and oblique planes it gives the same parts in the same order with the same volumes as before. The boolean sweep (`tests/CADability.BooleanSweep`, 792 cases) gives 770 OK and 22 documented limitations, as with 1.10.
- **One base class for property entries.** The entries that derived from `IShowPropertyImpl` take over the behaviour of `PropertyEntryImpl`: `Refresh()` redraws the entry when it is shown (it did nothing before), `Removed` ends an open undo context of the project like for all other entries, `Added` and `Removed` report `StateChangedArgs.State.Added` and `Removed`, and opening an entry makes it the `Parent` of its sub entries. `PropertyEntryImpl` itself: `LabelText` returns the string of the resource id while no text is set (it returned null), `Label` is empty instead of throwing when there is neither, `Frame` is public and falls back to `FrameImpl.MainFrame`, and an entry without sub items can be opened and closed without an exception.
- **A closed spline is closed** ([#409](https://github.com/FriendsOfCADability/CADability/issues/409)). `ICurve.IsClosed` of a `BSpline` returned whether the spline was periodic, so a spline with clamped knots whose end point equals its start point counted as open, unlike every other curve. It now tells whether the curve ends where it starts, as documented. Code that receives such splines through `ICurve` (paths, borders, faces, extrusion and rotation, the DXF export) treats them as closed; most of the kernel already checked the end points itself and behaves as before. The periodic state is `BSpline.IsPeriodic`, and the check box in the properties of a spline is labelled *Periodic* now, because that is what it switches.
- **No GDI views.** The menu entry *View → New GDI view* and the context menu of GDI views are gone. A file with GDI views is read without them.
- **Without a user interface nothing asks.** The setting `DontUse.WindowsForms` decided whether the kernel showed message boxes. Now the frame decides: `Project.SaveModified` and the question before removing an attribute that is in use only ask when `Frame.UIService` exists. Without one the project is saved and the attribute removed, as before with the setting.
- **Images.** The kernel decodes only PNG, JPEG, GIF and BMP images. A picture from a TIFF file goes through `GdiImages.ReadImageFile` of `CADability.Printing.Gdi`.
- **Printing** is done by the user interface (`IUIService.Print`). Showing a layout (`LayoutView`) no longer needs GDI+ and works on every platform ([#561](https://github.com/FriendsOfCADability/CADability/issues/561)).

## Compatibility of files

The JSON format is unchanged. 2.0 reads the files of 1.x, and 1.x reads the files of 2.0 as far as they contain geometry 1.x knows:

- every class that 1.9.x knows is written in the format 1.9.x reads (`FileFormatCompatibilityTests`);
- a bounding box is still written under the name `CADability.BoundingCube`;
- the style of a text is written as the plain name of the value, e.g. `"Bold, Italic"`, which 1.x reads as `System.Drawing.FontStyle`;
- the project still contains an empty list `"GdiViews"`, which 1.x needs.

Pictures and page settings of 1.x files, which 1.x stored as GDI+ objects, are read without GDI+. Binary files are read with `CADability.LegacyBinary` only; 2.0 writes no binary files.

## Platforms and package

- `CADability.2.0.0.nupkg` contains `CADability.dll` and `CADability.xml` for netstandard2.0, with `ACadSharp.dll` and `ACadSharp.xml` **3.8.94** embedded (3.8.49 in 1.x and in 2.0.0-preview.1). The FriendsOfCADability fork is identical to DomCR/ACadSharp v3.8.94 now: the reader for DWG files of R10 to R12 went upstream (DomCR/ACadSharp#1451), and the TEXT group 11 change of the fork is done by CADability's export. Importing the samples of ACadSharp, the R10 to R12 DWG samples and the test drawings of CADability gives the same geometry and texts as with 3.8.49, apart from one more DIMENSION in an R12 DXF sample, which 3.8.49 dropped, and the names of anonymous dimension blocks of R10 to R12 DWG drawings (`*D0` instead of `*D`). Code that uses ACadSharp directly sees its API changes since 3.8.49, e.g. `TableEntity.Cell.MergedValue` is a `bool`.
- **Dependencies:** `MathNet.Numerics.Signed` 5.0.0, `System.Memory` 4.6.3 and `System.Text.Encoding.CodePages` 9.0.6. `System.Drawing.Common` 6.0.0 is no longer a dependency; it is Windows only since .NET 7.
- **No native code:** the kernel contains no P/Invoke declarations (`KernelWithoutGdiTests` checks this).
- **New packages:** `CADability.LegacyBinary.2.0.0.nupkg` (netstandard2.0 and net10.0) and `CADability.Printing.Gdi.2.0.0.nupkg` (netstandard2.0, depends on `System.Drawing.Common` 10.0.0 or later and therefore runs on Windows only; the lowest patch as minimum, so that an application keeps the 10.0.x it already references), see *What's new*.
- **Symbols:** `.snupkg` on the nuget.org symbol server, with Source Link, for all three packages.
- **Repository projects:** CADability.Forms, CADability.App and the test projects target .NET 10 (`net10.0-windows` for Windows Forms); .NET 8 is out of support since November 2026. The CI builds with the .NET 10 SDK only.
- **Repository cleanup:** source files that were excluded from the build, `#if` branches of symbols defined nowhere, the unused `StringTable.xml` (the predecessor of the German and English string tables), and the conversion of very old files with `cdbFixFw2.exe` are removed. That program was never published, and a library should not start a program it happens to find.
