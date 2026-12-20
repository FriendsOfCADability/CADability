# CADability 2.1.0

*Not released yet: these notes grow with the new features on master until 2.1.0 is released.*

> **No recompilation needed.** 2.1.0 is source and binary compatible with 2.0.x: public API is added, none is removed or changed. Because API is added, this is a minor release.

## New

- **The layer of a block's contents can come from the block: `Layer.FromParent`.** In AutoCAD the contents of a block that are on layer "0" are drawn on the layer of the INSERT: they are shown and hidden with that layer and move with the INSERT to another layer. CADability had this for colors only (`ColorDef.CDfromParent`). The DXF and DWG import therefore moved such contents to the layer of the INSERT for good ([#293](https://github.com/FriendsOfCADability/CADability/issues/293)): they stayed on that layer when the block was moved to another one later, and the export wrote them on that layer instead of layer "0". Now:
  - Setting `Layer.FromParent` as the `Layer` of a GeoObject makes its layer follow the object that owns it, typically the `Block` it belongs to. `IGeoObject.Layer` then returns the layer of that owner, which may again come from its owner (nested blocks resolve against the outermost block that has a layer of its own). It never returns the placeholder, so everything that reads the layer of an object (the display lists of the views, the visible layers of a view or layout, picking, filters, printing, the exports) works on the layer the object is shown on, without knowing about this. `IGeoObjectImpl.IsLayerFromParent` tells that the layer comes from the parent. Setting any other layer, or null, gives the object a layer of its own again; undo restores "from parent".
  - While such an object is not owned by another GeoObject, `Layer` returns null, or, for an object taken or copied out of a block (`Block.Remove`, `Clone`, a file, the clipboard), the layer it had there.
  - **DXF and DWG import:** contents on layer "0" of a block definition get `Layer.FromParent`. They are shown exactly as before, on the layer of the INSERT, and now move with the `Block` when its layer is changed. An INSERT on layer "0" inside another block definition follows the enclosing block in the same way.
  - **DXF and DWG export:** objects in a block with `Layer.FromParent` are written on layer "0" of the block definition, so a round trip keeps them.
  - **Exploding:** `Block.Decompose` (the *Explode* command) and `IGeoObject.PropagateAttributes` give contents with `Layer.FromParent` the layer of the block, as AutoCAD does. The contents of a nested block keep following that nested block, which itself takes the layer of the exploded block.
  - **Files:** the JSON format writes `"LayerFromParent": true` with such an object, next to the layer it is shown on. `Clone` and `CopyAttributes` keep the setting, as does pasting a block into another project; a single object pasted without its block keeps the layer it showed.

  Added public API: the static field `CADability.Attribute.Layer.FromParent` and the property `CADability.GeoObject.IGeoObjectImpl.IsLayerFromParent`. Nothing else is added, and no interface is changed.

## Behaviour changes

- **Imported block contents on layer "0" report the same layer as before, but it is not their own.** Code that reads `Layer` sees no difference. Code that changes the layer of a block now also moves these contents, which is the point of the change; code that relied on them staying behind sets their layer explicitly. A DXF or DWG file written from such a drawing has these contents on layer "0" again instead of the layer of the INSERT; AutoCAD and CADability draw both the same.
- **Only the layer follows the block.** The color, linetype and lineweight "ByLayer" of such contents are still resolved against the layer of the INSERT when the file is imported, and do not change when the block is moved to another layer afterwards: CADability has no "by layer" for these attributes.

## Compatibility of files

- Files written by 2.0.x are read unchanged.
- A file written by 2.1.0 is read by 2.0.x: it ignores `"LayerFromParent"` and finds the object on the layer it was shown on, which is what the import of 2.0.x produced. The setting is lost when 2.0.x saves the file again.
- Nothing changes for the binary files of 1.x (`CADability.LegacyBinary`).
