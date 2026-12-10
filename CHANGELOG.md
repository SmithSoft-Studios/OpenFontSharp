# Changelog

All notable changes are recorded here. Versions follow [Semantic Versioning](https://semver.org) and are set by git tags (`vMAJOR.MINOR.PATCH[-prerelease]`, matching `<Version>` in `src/OpenFontSharp/OpenFontSharp.csproj`).

## [Unreleased]

### Added
- Add an optional `--truetype-loading` benchmark mode that isolates real-font glyph loading from advanced-layout table parsing.
- Add `FontReadOptions.RetainOriginalFontData` as an opt-in way to skip retaining source bytes when typeface-based subsetting is not needed.
- Add an optional `--source-retention` benchmark mode comparing load allocations and retained memory with source retention enabled and disabled.
- Add an optional `--shaping-scaling` benchmark mode for GPOS and non-GPOS text sizes with plain and ligature-heavy inputs.
- A licensed real-font-derived COLR v0/CPAL fixture with fontTools comparisons, including layer order, foreground color, palette and subset interactions.
- Linux CI runs the Docker-isolated font-input smoke campaign and its isolation controls in Debug and Release.
- Add a separate, manually triggered SharpFuzz/AFL++ campaign for bounded coverage-guided font-input testing; it does not change the deterministic PR smoke gate.
- Real OFL-licensed Source Serif 4 CFF2 and Noto Color Emoji CBLC/CBDT subsets with independent-reference tests.
- An optional Docker-isolated deterministic font-input smoke harness for reader, subsetting, WOFF/WOFF2 and variable-instance paths; it is not coverage-guided fuzzing.
- Opt-in `FontReadOptions.AlignCompositePoints` aligns TrueType components using outline or phantom points from the child or parent; default reads retain their prior behavior. Parent phantom indices follow the complete composite outline, and child vertical phantoms require loaded vertical metrics. `UseHalfAdvanceWidthForVerticalPhantomX` optionally selects the observed DirectWrite-compatible coordinate while preserving the previous zero-X default.
- Reduced TrueType subsets produced from a typeface read with composite alignment preserve and remap loaded vertical metrics. Raw-byte and default typeface subsetting retain their previous behavior.
- A licensed real-font format-14 cmap fixture and independent-reference tests for default and non-default variation sequences.
- Opt-in `CharacterMapMode.Unicode` selects one Unicode cmap and avoids interpreting Macintosh character codes as Unicode. Existing reads and default options preserve legacy lookup behavior; missing or unsupported preferred Unicode subtables raise `OpenFontNotSupportedException`.
- Opt-in `FontReadOptions` can skip advanced layout, variation, color, SVG, MATH, hinting, or vertical-metric groups while retaining required typeface data. Existing read overloads and reserved `ReadFlags` behavior are unchanged; `Typeface.WasTableSkipped` distinguishes skipped tables from absent ones.

### Fixed
- Retain GDEF GlyphClassDef format 1/2 in opt-in layout subsets with remapped glyph IDs and reject reversed, overlapping or out-of-range class ranges with `InvalidDataException`.
- Add opt-in CBLC/CBDT partial-subset rebuilding for CBDT PNG image formats 17, 18 and 19, with remapped glyph IDs and preserved per-glyph or shared metrics.
- Add opt-in EBLC/EBDT partial-subset rebuilding for index formats 1 and 2/5 with EBDT image formats 1 and 5, including remapped glyph IDs and preserved metrics.
- CBLC partial bitmap subsetting now supports index formats 2, 3, 4 and 5 with CBDT format-17 PNG payloads. EBLC/EBDT and composite bitmap formats remain unsupported.
- Support CBLC index format 4 sparse glyph-ID/offset pairs for format-17 CBDT partial bitmap subsets; EBLC/EBDT and composite formats remain unsupported.
- Support CBLC index formats 2, 3 and 5 for format-17 CBDT partial bitmap subsets. Fixed-size, 16-bit offset and sparse glyph arrays are remapped; format 4 and other EBLC/EBDT cases remain unsupported.
- Extend CBLC/CBDT partial bitmap subsetting to index formats 2, 3 and 5 with CBDT image format 17. Format 4, EBLC/EBDT and composite/image formats remain unsupported.
- Support CBLC index format 3 for format-17 CBDT partial bitmap subsets. Formats 2 and 5 remain unsupported; EBLC/EBDT and composite formats are unchanged.
- Add avar 2.0 segment-map and VarStore normalization support for TrueType variable-font instancing, including VarIdxMap-backed delta indices. Synthetic and FontTools avar2 fixtures are covered; real-font coverage remains limited.
- Add CBLC/CBDT format-1/index-format-1 format-17 partial bitmap subsets for licensed real-font fixtures. Retained PNG payloads, metrics and glyph ranges are rebuilt with remapped IDs; other bitmap index/image formats remain unsupported.
- Complete opt-in bitmap subsetting behavior remains limited: CBLC/CBDT bitmap fonts are returned whole when every glyph is retained, while partial subsets reject strike rewriting explicitly.
- Add an opt-in bitmap-table subsetting control. Bitmap-only fonts remain whole by default; `includeBitmapTables: true` explicitly rejects partial strike rewriting instead of emitting stale CBLC/CBDT offsets.
- Retain supported GPOS PairPos format 1 kern lookups in opt-in layout subsets, with remapped first/second glyph IDs and basic positioning ValueRecords.
- Add Mark-to-Mark GPOS positioning coverage fallback so Mark2 glyphs are found from Mark2 coverage even when GDEF mark classification is absent. Synthetic lookup-type-6 behavior is pinned.
- Add opt-in COLR v0/CPAL subset retention. The five-boolean overload with `includeColourTables: true` remaps base/layer glyph IDs for retained records and copies CPAL palettes; COLR v1 remains unsupported as an output table.
- Apply supported MVAR font-wide metric records when instancing TrueType variable fonts. hhea caret-slope fields are no longer overwritten by recomputed xMaxExtent logic; unknown private MVAR tags remain ignored.
- Add opt-in GSUB ligature lookup retention for reduced subfonts. `FontSubsetter.Subset` overloads with `includeLayoutTables: true` remap supported ligature coverage and component glyph IDs; GPOS, GDEF and unsupported GSUB lookup types remain omitted. Default subsetting behavior is unchanged.
- Reduce TrueType composite-glyph subsetting allocations by reading component records directly from spans instead of copying glyph records while collecting composite dependencies.
- Cache GSUB ligature and GPOS feature lookup resolution so repeated shaping threads reuse immutable lookup indices. Valid shaping output is unchanged.
- Reject WOFF table ranges and original lengths outside representable bounds, CFF negative or out-of-range String IDs, and horizontal-metric glyph indices outside the glyph count with `InvalidDataException` (related to #58).
- Subsetting rejects a short `hhea` table and table directory entries whose offset plus length overflows 32 bits with `InvalidDataException` instead of `ArgumentException` (related to #58). Valid subset output is unchanged.
- Reject WOFF 1 files with no tables, implausible or overflowing declared table lengths, and truncated zlib table data with `InvalidDataException` before building output; valid WOFF decoding is unchanged. Relates to #58.
- The font-input smoke memory control treats container exit 137 as the expected limit signal when Docker does not set `OOMKilled`. Campaign cases killed the same way still fail.
- Reject malformed `GSUB`/`GPOS` script lists, script offsets, and language-system records with `InvalidDataException`, including font previews.
- Reject duplicate table tags, invalid `head` magic, missing `hmtx`, and invalid or truncated horizontal metrics with `InvalidDataException` in default and composite-alignment reads.
- Reject malformed CFF INDEX lengths, charset ranges, dictionary operands, and Type 2 charstrings with `InvalidDataException`. Type 2 subroutine nesting is limited to 10. Unrecognized dictionary operators are ignored.
- Make SharpFuzz campaign output readable by the workflow runner, fail the job when crash or hang results cannot be inspected, sanitize artifact names that GitHub upload rejects, and skip the AFL++ CPU-governor check on hosted runners.
- Reject TrueType simple glyphs whose endpoints, instructions, flags or coordinates exceed their `loca` record, and reject invalid contour endpoint ordering and flag repeat counts.
- CFF outline translation now emits contour-close callbacks before horizontal, vertical and relative moves as needed, without a spurious close before the first move.
- Reject malformed CFF `rmoveto` operand counts when evaluated in both Debug and Release instead of accepting them in Release.
- Reject loaded sfnt tables whose declared offset or length extends beyond the source stream with `InvalidDataException`, before seeking.
- Read the complete `gvar` glyph-offset array, including its terminal entry, accept empty glyph variation ranges, and reject offsets or tuple payloads outside their declared table and glyph boundaries.
- Capture source bytes for seekable streams other than exact `MemoryStream` instances, when reported length is up to 64 MiB, into a single detached buffer; this reduces allocations for wrappers such as `BufferedStream` while preserving fallback for unavailable or changing lengths.
- Read composite glyph instructions when any component sets `WE_HAVE_INSTRUCTIONS`, including in default mode; truncated instruction streams are rejected.
- Reject cyclic, out-of-range, truncated, or excessively expanded TrueType composite glyphs with `InvalidDataException`; nesting and resource limits also apply to otherwise valid fonts.
- Use binary search for ordered ClassDef format 2 ranges and reject reversed, overlapping, or unordered ranges.
- Bound cmap formats 0, 6, 12 and 14 to their declared tables; reject invalid format-12 ranges and excessive, duplicate or out-of-range format-14 records with `InvalidDataException`. Valid lookup behavior is unchanged.
- SVG glyph-index caches are safely published for concurrent first reads.
- Concurrent cmap and CFF glyph-name lookup caches are safely published; CFF name lookups continue to work after the first lookup and across trim/restore. Debug TrueType and CFF glyph IDs are assigned atomically.
- Format-4 cmap glyph-array deltas and bounds, and post format-2 custom name indices, are handled correctly. The complex-shaping warning now includes additional Indic blocks.
- `GetOriginalFontData()` returns a copy, and unchanged typeface-based subset results cannot expose the retained source array. Callers that previously mutated the returned array must retain and modify their own font bytes instead.

### Performance
- Reuse captured WOFF2 bytes for decoding standard memory and file streams, avoiding an extra source copy without changing source ownership.
- Avoid repeated accumulated-outline array copying when assembling multi-component TrueType glyphs; the one-component path and composite safety budgets remain unchanged.
- Reduce repeated glyph-buffer copying during basic shaping of long ligature-heavy text, preserving substitution order and positioning.
- Reduce temporary allocations in opt-in GPOS feature selection and skip constructing the GSUB glyph adapter when no `liga`/`clig` lookups are selected; shaping results are unchanged.
- Reuse the initial shaping glyph buffer as the returned glyph array when substitutions do not change its length, avoiding an intermediate list and result copy.
- Decode TrueType simple-glyph coordinates directly into point storage, reducing temporary loading allocations without changing valid-font outlines.
- Reduce source-byte capture allocations for standard memory streams and files up to 64 MiB, retaining existing subsetting and stream ownership behavior.
- GPOS records use compact value storage and the basic shaper reuses its glyph-list adapter. A reproducible three-font profiling harness compares full and advanced-layout-skipped reads under `tools/OpenFontSharp.Benchmarks`.

## [1.4.1]

### Fixed
- TrueType simple glyph records with zero contours are read as empty glyphs instead of failing; optional hinting instructions are preserved and truncated records are rejected.

## [1.4.0]

### Added
- `Typeface.ColorTableVersion` reports the loaded COLR version, or null when absent or trimmed.
- A per-feature [test coverage matrix](docs/TEST-COVERAGE.md), real CID-keyed CFF, GPOS and variable-instance references, Unicode-cmap checks on a real font, and Debug test execution in CI.
- CFF2 (variable `.otf`) fonts can be read and subset: the default instance is computed (`blend` / `vsindex` applied) and written as static CFF1 inside an `OTTO` font; variation tables are dropped.
- CFF subsetting handles the deprecated `seac` form of `endchar`: the base and accent glyphs are retained and remapped, and `GlyphIdMap` covers them.
- Opt-in axis-coordinate overload for `FontSubsetter.Subset` instantiates variable TrueType fonts using `fvar`/`avar`, `gvar` with IUP, `HVAR` advances (or phantom-point fallback), and `cvar`, clamping user values to each axis range and producing static subsets.
- Opt-in `includeUnicodeCmap` overloads for `FontSubsetter.Subset` write format 4 (BMP) and format 12 (full Unicode) cmaps mapping retained characters to renumbered glyph IDs. Existing overloads and default output are unchanged; layout tables and variation sequences remain omitted.

### Fixed
- CFF1 reading now accepts CID-keyed FDSelect format 0, converting its per-glyph Font DICT selectors to ranges and rejecting invalid Font DICT references as `InvalidDataException`.
- GPOS PairPos lookups with multiple subtables now stop at the first matching subtable for each glyph pair, instead of accumulating duplicate positioning adjustments (verified against HarfBuzz on Shantell Sans).
- TrueType composite transforms preserve fractional design-unit point coordinates and compute enclosing bounds instead of rounding transformed points to integer units.
- Fonts with COLR v1 now load supported outlines and metrics instead of failing. Compatible v0 layers remain available; v1 paint graphs are ignored. Reduced subsets continue to drop COLR/CPAL without flattening colour glyphs. Includes a SIL OFL 1.1 Noto Emoji fixture and malformed-header regression tests.
- `MacPostFormat1` now publishes its standard glyph-name cache only after synchronized initialization; Debug-only `Typeface` IDs increment atomically. Truncated byte-order reads and missing required tables produce `InvalidDataException`; format 12 cmap counts, TTC member counts, and SVG document lengths are validated before allocation, with SVG documents capped at 64 MiB.
- Truncated Type 2 charstring operands and hint masks are rejected during CFF `seac` scanning. Unsupported GSUB paths now throw `OpenFontNotSupportedException` instead of `NotImplementedException`.

## [1.3.0]

### Added
- `FontSubsetter.Subset` now accepts standalone WOFF2 bytes and typefaces read from WOFF2. `OpenFontReader` uses the standalone converter for WOFF2 fonts.
- GPOS positioning through the basic shaper also applies lookups wrapped in extension lookups (type 9), as large fonts use; checked on Roboto and Shantell Sans.
- Opt-in GPOS PairPos format 1/2 kerning and MarkBasePos positioning in `BasicLatinShaper`, with per-glyph placement offsets. The default shaping behavior is unchanged.
- Standalone WOFF2-to-sfnt conversion via `Woff2Converter.ToSfnt`, including transformed TrueType `glyf`/`loca` and `hmtx`, bounded decoding, table checksums, and `head.checkSumAdjustment`. Brotli remains host-supplied; WOFF2 collections are not supported.
- CID-keyed CFF1 subsetting retains the CIDs, remaps FDSelect formats 0/3, and keeps only the Font DICTs used by retained glyphs; subroutines are kept whole.
- `ToUnicodeCMapBuilder` now accepts Unicode scalar sequences per CID, including supplementary code points, and emits valid `bfchar`/`bfrange` blocks.
- Read-only COLR v0 layers and CPAL v0/v1 BGRA palettes via `Typeface.GetColorLayers`, `PaletteCount`, and `GetPalette`, with table-local bounds and glyph/palette reference validation. COLR v1 paint graphs and CPAL v1 metadata APIs remain unsupported.

### Fixed
- CBLC/CBDT and EBLC/EBDT bitmap lookup is keyed by glyph ID. The previous reader returned the bitmap of a different glyph (checked with Noto Color Emoji 2.051: U+1F600 returned the sweat-smile emoji and U+1F355 a bowl of rice); `Typeface.GlyphCount` now follows `maxp.numGlyphs` for these fonts.
- Bitmap-only EBLC/EBDT and CBLC/CBDT reading supports index subtable formats 1–5, sparse glyph IDs and shared metrics instead of unconditional or placeholder throws. Bitmap counts, offsets and image lengths are bounded; unsupported image formats and vertical layouts report specific `OpenFontNotSupportedException` messages. Rendering, composite EBDT images (8/9), and strike selection remain out of scope.
- `BasicLatinShaper` applied every GSUB lookup in the font, not only the `liga` and `clig` ligature features, so ordinary letters were replaced by unrelated alternate glyphs (for example Roboto "Hello" shaped to different glyphs than the cmap). It now applies only lookups of those two features.

## [1.2.3]

### Fixed
- `AdobeGlyphList` lazy initialisation is now thread-safe. Concurrent first use could read half-built dictionaries or throw on a duplicate key.

## [1.2.2]

### Licensing
- Added `THIRD-PARTY-NOTICES.md` and the Apache-2.0, MIT, FreeType and Adobe Glyph List licence texts under `licenses/`, with a statement of changes to imported files, and ship them in the NuGet package.
- `LICENSE.md` now distinguishes SmithSoft original code (MIT) from code imported from Typography.OpenFont and the projects it credits, which keep the licences in their file headers. The README licence section was corrected to match.

### Fixed
- ToUnicode CMap destinations encode supplementary Unicode scalars as UTF-16BE surrogate pairs without a BOM instead of overlong scalar hex values. Source IDs must fit the declared two-byte codespace, and invalid Unicode scalars are explicitly rejected. Existing BMP mappings and 100-entry blocks are retained (SmithSoft-Studios/TrinePDF#341 E7).

## [1.2.0]

### Added
- XML API documentation shipped with the library, product workflows and examples in the README, and nullable migration guidance in [compatibility notes](docs/COMPATIBILITY.md).
- Regression checks for Release nullable/XML warning cleanliness, optional font data, trim/restore, and documentation examples.
- Subsetting of OpenType fonts with CFF outlines (`.otf`), WOFF 1.0 fonts, and one font of a collection (`FontSubsetter.Subset(fontData, fontIndex, usedGlyphIds)`). The README has a table of the formats the subsetter supports.

### Changed
- **Source compatibility:** genuinely optional reference results and fields now advertise nullable metadata. This can produce new warnings in callers using nullable analysis (including build failures with warnings-as-errors); add presence/format guards. Public CLR signatures and valid-font behavior are preserved. See [nullable migration guidance](docs/COMPATIBILITY.md).
- `FontSubsetter` throws `NotSupportedException` for formats it cannot subset (WOFF2, CFF2, CID-keyed CFF, a collection without a font index, unrecognised data, a typeface without its original bytes). Before, it returned the input unchanged.

### Fixed
- Uninitialized-state nullable warnings and missing/incomplete XML API documentation tracked by #9, without fabricated defaults or broad warning suppression.
- A font read from a collection with `OpenFontReader.Read(stream, offset)` kept bytes that were not a valid standalone font, so subsetting it silently produced a broken font. `GetOriginalFontData()` now returns the member as a standalone font.
- Subset fonts now carry a valid `head.checkSumAdjustment` (it was left at zero).

## [1.1.1]

### Fixed
- `FontSubsetter` generated its random subset-tag prefix from a shared, non-thread-safe `Random`; concurrent subsetting could corrupt it and produce a constant prefix. It now uses `Random.Shared`.

## [1.1.0]

First release since the 2024 `1.0.0` package. Targets .NET 10.

### Added
- Font subsetting (`OpenFontSharp.Subsetting.FontSubsetter`, `SubsetResult`) that copies real glyph outlines.
- Basic Latin text shaping (`OpenFontSharp.Shaping`).
- Font metrics utilities and ToUnicode CMap building (`OpenFontSharp.Metrics`).
- GitHub Actions CI on Linux, Windows and macOS, and a tag-driven NuGet release pipeline (see `docs/RELEASING.md`).

### Changed
- Target framework is now `net10.0` (the 2024 package targeted `net8.0`).

## 1.0.0
Published to nuget.org on 2024-01-17.
