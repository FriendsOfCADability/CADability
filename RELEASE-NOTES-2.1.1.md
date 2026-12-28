# CADability 2.1.1

Not released yet. Patch release: public API is neither added nor changed.

## Fixes

- **DXF and DWG import: an INSERT with several rows and columns (MINSERT) is imported completely.** Only the first copy of the block arrived, without a message. The grid is now one `Block` that contains one `Block` for each cell; the spacings turn with the INSERT and are not scaled, and contents on layer "0" or ByBlock take layer and color of the INSERT as they do without a grid. Rows or columns with a spacing of 0 lie on top of each other and are imported once. The copies count for the setting "DxfDwg.MaxImportObjects". Such drawings now contain more objects than before.
- **DWG import of R13 and R14: four flags of the dimension styles were mixed up.** A style with horizontal text lost its first extension line. This concerns dimensions that are imported as CADability `Dimension` objects (setting "DxfDwg.ImportDimension"); by default a dimension is imported as the picture stored with it.
- **DWG import: damaged files of AutoCAD 2004 and later.** A file that ends in the middle of its compressed data could keep the reader in an endless loop; it is now refused with an exception. Sizes in the file are checked before memory is allocated for them (#489, in part: a section with a page size of 0 is still not refused).
- **DXF and DWG export: large dictionaries are written in linear time.**

## Packages

- ACadSharp 3.8.101 instead of 3.8.94, embedded in the package as before.
