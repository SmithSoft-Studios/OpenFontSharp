# Nullable contracts and compatibility

Linux CI runs the existing deterministic Docker-isolated font-input smoke campaign in Debug and Release. This is bounded regression testing, not coverage-guided fuzzing or a guarantee that untrusted fonts are safe.

Loaded sfnt tables whose declared ranges exceed the source stream now throw `InvalidDataException` before seeking. This rejects malformed tables that previously could produce unrelated stream exceptions or be partially read; skipped tables are not checked by this change. WOFF custom table readers follow their existing validation paths.

CFF `rmoveto` now rejects an invalid operand count when evaluated in Release as well as Debug, using `InvalidDataException`. Debug reading evaluates CFF bounds eagerly; Release reading may not encounter malformed glyph programs until they are evaluated.

## Shared typefaces, corrected lookups, and performance

After a typeface is fully loaded and safely published, glyph and glyph-name lookups, `ReadSvgContent`, and `BasicLatinShaper.Shape` can run concurrently on that typeface when no caller mutates it and each operation uses its own outputs. The cmap, CFF glyph-name, and SVG glyph-index caches are safe for concurrent first use. This is not a general immutability guarantee: synchronize `TrimDown`, `RestoreUp`, `UpdateAllCffGlyphBounds`, changes to public properties, and writes to exposed glyph or table arrays against all other access. Do not share mutable interpreters, streams, or caller-owned output collections without synchronization.

`GetOriginalFontData()` now returns a detached copy; mutating it no longer modifies later typeface-based subsets. An unchanged subset returned from the typeface overload is detached too. This intentionally changes array ownership but not the method signature. Callers that need to edit font bytes should keep their own copy and use the byte-array subset overload. Exact `MemoryStream` instances are captured with `ToArray`; other seekable streams whose reported length is at most 64 MiB are read into one detached, length-sized buffer. Larger streams and streams without a usable length use the fallback copy path. If the observed byte count differs from the reported length, capture retries through that fallback; callers must still avoid concurrent source mutations. Capture restores the original position and extracts selected collection members before retention. As before, if capture fails, parsing may succeed without retained bytes and typeface-based subsetting is unavailable. Format-4 glyph-array entries now apply `idDelta` to nonzero IDs, invalid ranges are rejected, and post format-2 custom names use their shared indices. The basic shaper now warns for additional Indic blocks, including Telugu; detection is still not exhaustive and complex shaping is not implemented.

The Release profiling harness can be run from the repository root with `dotnet run --project tools/OpenFontSharp.Benchmarks -c Release`; it uses the bundled Apache-2.0 Roboto and SIL OFL Shantell Sans and Great Vibes fonts. It reports five-batch timing ranges, calling-thread allocations and an approximate post-GC retained-heap delta. It is not a substitute for application-specific profiling.

The optional `--truetype-loading` mode repeats complete reads of the bundled Apache-2.0 Roboto Regular and SIL OFL Shantell Sans Regular fonts with advanced-layout tables skipped. This isolates glyph loading from GSUB/GPOS parsing for CPU sampling; it is not a composite-only microbenchmark. Run `dotnet run --project tools\OpenFontSharp.Benchmarks -c Release -- . --truetype-loading`. Before the optimization, five warmed batches allocated about 1.394 million bytes per Roboto read and 9.842 million per Shantell Sans read. A `dotnet-trace` sampled-thread-time profile of 1,520 reads of each font attributed 28.42% inclusive sampled time to `CompositeGlyphResolver.Resolve` and 14.43% to `Glyph.TtfAppendGlyph`; `Glyf.ReadSimpleGlyph` accounted for 52.43%. These inclusive percentages overlap and combine both fonts; they are exploratory samples, not additive CPU attribution or stable timing guarantees. To reproduce the baseline CPU sample on Windows after a Release build, run `dotnet-trace collect --profile dotnet-sampled-thread-time --output composite-glyph.nettrace -- dotnet tools\OpenFontSharp.Benchmarks\bin\Release\net10.0\OpenFontSharp.Benchmarks.dll . --truetype-loading`, then `dotnet-trace report composite-glyph.nettrace topN --number 40 --inclusive`.

The optional `--alignment-loading` mode compares complete Release reads of the same bundled fonts with `AlignCompositePoints` disabled and enabled, with advanced-layout tables skipped. Run `dotnet run --project tools\OpenFontSharp.Benchmarks -c Release -- . --alignment-loading`. These fonts exercise ordinary composite loading but do not contain verified parent-phantom attachments, so the results measure general opt-in loading overhead, not the new parent-phantom branch.

On Windows/.NET 10, two alignment-loading runs measured Roboto at 1,386,176 managed bytes per read in both modes. Shantell Sans measured 3,987,673–3,987,762 bytes with alignment disabled and 3,980,842–3,980,893 with it enabled. Timings varied substantially between runs and batches, so no CPU speedup is claimed. Neither font exercises the parent-phantom path; its additional cost is not isolated by this benchmark.

The composite assembly change keeps the first-component path unchanged and builds multi-component point/endpoint arrays once, instead of concatenating the accumulated outline after each component. It retains decoded component records in a pooled buffer during the first pass, avoiding a second decode while bounding scratch memory to the current composite. Against the same baseline above, optimized reads allocated 1.386 million bytes for Roboto (about 0.6% less) and 3.988 million for Shantell Sans (about 59.5% less). A sampled-thread-time trace after pooling showed `CompositeGlyphResolver.Resolve` at 25.03% inclusive, versus 28.42% in the baseline; `CompositeComponentDecoder.Read` accounted for 6.24%, and `Glyph.TtfAppendGlyph` is no longer used by this TrueType resolver. Trace samples vary, and timing ranges overlap, so no CPU speedup is claimed. The existing fontTools-derived Roboto reference compares every glyph's points, on-curve flags, contour endpoints, advances and bearings; it passes with the new resolver. Shantell Sans is the second real-font performance workload, but the independent full-glyph reference is Roboto only.

WOFF2 decoding now reuses the detached source capture for exact `MemoryStream` and `FileStream` inputs at offset zero. Other streams, collection offsets, preview and restore retain their existing decode paths; a failed capture still falls back to reading the stream. The retained source remains detached, and callers must not mutate inputs during a read. In two alternating Windows/.NET 10.0.15 runs, loading the 63,520-byte Apache-2.0 Roboto WOFF2 from a memory stream allocated 3,819,399–3,819,564 bytes per load before and 3,692,247–3,692,469 after (five-batch medians). Timing varied, so no speedup is claimed. In PowerShell, add `-- . --woff2-loading` to the benchmark command to reproduce the additional case.

On Windows/.NET 10.0.15 (Intel Core Ultra 7 270K Plus), the same exploratory Roboto workload before and after the change allocated 2,276,753 versus 2,067,289 bytes per load, and 5,448 versus 1,872 bytes per 88-character GPOS shape. Retained memory per face was approximately 1,533,386 versus 1,323,984 bytes. Timings varied substantially; no general speedup is claimed. Original-byte capture and glyph parsing remain potential costs, and `ReadFlags` remains reserved rather than changing which tables are loaded.

The Release harness also measures loading through a `BufferedStream` over a memory stream, which previously used a growable `MemoryStream` followed by `ToArray` for source capture. On the same Windows/.NET 10.0.15 machine, five-batch median allocations before versus after the sized-buffer path were 1,992,209 versus 1,823,857 bytes for Roboto Regular (168,260 source bytes), 13,162,249 versus 12,765,905 for Shantell Sans Regular (396,080 bytes), and 2,172,409 versus 2,119,393 for Great Vibes (52,928 bytes). This is a reduction of approximately one source-sized buffer per load. Timing ranges varied; no CPU speedup is claimed. Memory/file exact-stream paths already use a single detached capture buffer, so this change primarily benefits other seekable streams that expose a usable length.

Using the same harness against an isolated baseline, Shantell Sans loading allocated 14,929,561 versus 13,477,576 bytes, shaping allocated 5,488 versus 1,912 bytes, and retained memory was approximately 6,908,425 versus 5,444,577 bytes per face. Great Vibes loading allocated 2,166,993 versus 2,168,177 bytes, shaping allocated 1,672 bytes in both runs, and retained memory was approximately 369,097 versus 370,281 bytes per face. The harness also reports full versus advanced-layout-skipped load costs. These are individual exploratory measurements, not hard thresholds.

On the same Windows/.NET 10.0.15 machine, the updated harness compared full reads with `FontTableGroups.AdvancedLayout` skipped. Roboto load allocations were 2,067,297 versus 1,642,201 bytes and retained memory was approximately 1,323,992 versus 905,593 bytes per face. Shantell Sans allocated 13,477,629 versus 10,557,894 bytes and retained approximately 5,444,585 versus 2,590,185 bytes per face. Great Vibes was effectively unchanged: 2,168,185 versus 2,167,913 allocated bytes and 370,289 bytes retained in both modes. These results show the option can reduce memory materially for layout-heavy fonts, but benefit depends on font contents; timings are exploratory, not thresholds.

On the same machine, five-batch median full-load allocations before and after the source-capture change were 2,067,305 versus 1,898,953 bytes for Roboto Regular, 13,477,602 versus 13,081,393 for Shantell Sans Regular, and 2,168,193 versus 2,115,177 for Great Vibes Regular. The harness loads from memory streams; the retained source copy remains necessary for subsetting. Timing ranges overlapped and no speedup is claimed.

Direct decoding of TrueType simple-glyph coordinates removes temporary X and Y arrays without changing the API or intended valid-font outlines. On the same Windows/.NET 10.0.15 machine, two full-load benchmark runs allocated 1,905,625 versus 1,819,673 bytes for Roboto and approximately 13,090,357 versus 12,761,759–12,761,875 bytes for Shantell Sans. Great Vibes CFF stayed at 2,115,209 bytes, and retained memory was unchanged. Median load timings were 2.2730–2.3339 versus 2.2731–2.3096 ms for Roboto and 5.3619–5.7233 versus 4.3665–5.0172 ms for Shantell; these noisy measurements do not establish a general speedup. Calling-thread allocations and five warmed batches were measured; results depend on fonts and runtime.

Basic shaping uses a per-call gap in its glyph buffer during GSUB substitutions instead of repeatedly shifting the remaining glyphs. Substitution order, GPOS and legacy positioning, public APIs and supported-script limitations are unchanged. In two alternating Windows/.NET 10.0.15 runs with 32,768 ligature-heavy characters and GPOS enabled, five-batch median times were 21.52–62.49 ms before and 0.50–0.52 ms after for Roboto, and 38.17–73.65 ms before and 2.27–2.43 ms after for Shantell Sans. For a 32,768-character text without those ligatures, Roboto measured 0.98 ms before and 1.01–1.04 ms after, and Shantell 2.88–2.92 ms before and 2.95–3.15 ms after. These exploratory values are workload- and runtime-dependent; timings vary substantially. Typical GSUB-enabled runs allocated 8 additional bytes per call in this environment, while the Great Vibes control was unchanged. In PowerShell, run `dotnet run --project tools\OpenFontSharp.Benchmarks -c Release -- . --long-shaping` to include long ligature-heavy and plain-text cases.

The same harness found avoidable temporary allocations in opt-in GPOS feature selection. Replacing per-call lookup-index hash sets with a lookup-indexed flag array, avoiding the array when the feature has no lookups, and skipping the GSUB adapter when no `liga`/`clig` lookups are selected reduced GPOS-enabled allocations by 200 bytes per 88-character Roboto shape and 272 bytes per Shantell Sans shape. For 32,768-character cases, the reductions were 200 bytes for Roboto and 272 bytes for Shantell Sans. Great Vibes allocation was unchanged. These are five-batch Windows/.NET 10.0.15 measurements with GPOS enabled versus disabled; timing varied, so no CPU speedup is claimed. Output glyph and positioning arrays remain the dominant allocations for long text.

All glyph points, flags, endpoints, bounds and horizontal metrics matched pre-change snapshots for the bundled Apache-2.0 Roboto and OFL-1.1 Shantell Sans; fontTools 4.60.2 independently matched the non-composite glyph points, flags, endpoints and horizontal metrics in both fonts. The committed Roboto reference also checks composite glyphs.

For the format-4 regression, opentype.js 2.0.0 independently read the synthetic Roboto-based fixture's A/B/C mappings as 7/0/1. It also read a 14-glyph Roboto subset: all retained glyph paths and advances, 13 source character mappings, 14 table checksums and the whole-font checksum matched the original or expected values. Existing HarfBuzz reference tests cover GPOS positioning on Roboto, Shantell Sans and Lato. Selective loading preserves the full-load default and is covered on TTF, WOFF, WOFF2, and TTC-member reads; an SVG table fixture exercises concurrent cold reads. These checks are not exhaustive font interoperability or a guarantee for concurrent mutations.

## Unicode character map selection

`FontReadOptions.CharacterMapMode` defaults to `CharacterMapMode.Legacy`: existing `Read` calls and default options retain their cross-subtable lookup behavior. Set it to `CharacterMapMode.Unicode` with `ReadWithOptions` to select one Unicode subtable when the font is read. Missing Unicode characters return glyph zero rather than falling back to Macintosh, symbol, or other encodings. This changes lookups, and therefore shaping, only for callers that opt in. Invalid Unicode scalars return glyph zero. Selection is fixed for the lifetime of the loaded typeface and survives trim/restore.

The priority is Windows 3/10, Unicode 0/6, Unicode 0/4, Windows 3/1, then Unicode 0/0–3 (first record wins ties), matching the Unicode subset builder. Reader formats 0, 4, 6 and 12 are supported. If no Unicode subtable exists, or the preferred one has an unsupported format (including 10 or 13), loading throws `OpenFontNotSupportedException` instead of silently choosing another subtable. Unicode platform 0/5 format 14 can supplement the chosen map with variation sequences; other format-14 platform/encoding combinations are ignored in this mode. Existing variation-selector fallback behavior remains unchanged. `CollectUnicode` enumerates underlying subtables, not the selected lookup map, and may include non-Unicode character codes.

The bundled SIL OFL Great Vibes OTF and WOFF were compared against opentype.js 2.0.0 for all 1,112,064 Unicode scalar values: no glyph-index mismatches. This compares mappings only, not outlines, variation sequences or every font. Tests also cover a synthetic full-repertoire map, variation selectors, unsupported/missing maps, invalid options and offsets, concurrent lookups, selective loading, shaping, trim/restore, WOFF2, collection members and Unicode subsets.

## Selective table loading

The new `OpenFontReader.ReadWithOptions(Stream, FontReadOptions, int)` method opts into skipping optional groups while keeping required metadata, cmap, horizontal metrics, and the glyph source. `FontReadOptions.SkipTableGroups` defaults to `FontTableGroups.None`, so every existing `Read` overload and the legacy `ReadFlags` behavior are unchanged. Supported groups are advanced layout (`GDEF`, `GSUB`, `GPOS`, `BASE`, `JSTF`), variation tables, `COLR`/`CPAL`, `SVG `, `MATH`, hinting programs/`gasp`, and vertical metrics. Bitmap data required to construct bitmap-only glyphs is not skipped. WOFF/WOFF2 data is still decoded before table skips apply, and original source bytes are retained for subsetting.

Skipped and absent tables both leave optional APIs unavailable. `Typeface.WasTableSkipped("TAG")` reports whether a particular four-character table tag was present and intentionally omitted. Trim/restore does not reload skipped tables. Skipping advanced layout changes the information available to shaping; the basic shaper may use its normal fallbacks without those substitutions or positioning tables. Selective loading changes only the parsed model; retained original bytes remain unchanged.

## Issue #9: nullable and XML documentation cleanup

The cleanup preserves public CLR member signatures and valid-font behavior. It enables XML documentation generation so the NuGet package includes API descriptions rather than relying only on source comments.

**Source-compatibility notice:** nullable reference annotations are caller-visible metadata. Code compiled with nullable analysis can receive new warnings when it dereferences a result that was always capable of being null, even though the runtime return value has not changed. Projects treating those warnings as errors must update their guards. These annotations do not change reference types into `Nullable<T>`, rename members, or remove overloads.

The initial Release library build had 422 compiler warnings, including 306 `CS8618` warnings. Enabling XML generation additionally exposed 591 `CS1591` warnings and malformed/incomplete documentation warnings. The regression test was first run against that baseline and failed. The library now generates XML documentation on normal builds; the quality test independently rebuilds it with `CS8618` and `CS1591` treated as errors.

### Verification results

- The Release library build has zero nullable warnings and zero XML documentation warnings, including `CS8618` and `CS1591`.
- All 62 solution tests pass, including the initially failing quality test and optional-data/trim/restore checks.
- A reflection comparison against the pulled `main` assembly matched all 1,681 public/protected API surface entries, including signatures, generic constraints, parameter names, and default values. Nullable reference metadata is deliberately excluded from that CLR-signature comparison.
- The package installs into a clean consumer project, contains the XML API documentation, reads a font, creates a smaller subset, and reads that subset back.

The remaining 14 compiler warnings predate this cleanup and are not suppressed:

| Diagnostic | Count | Explanation |
|---|---:|---|
| `CS0219` | 2 | Unused `useMatrix` and `hasScale` locals in the legacy WOFF2 outline decoder (not used by the standalone converter) |
| `CS0414` | 1 | The assigned but unused `Glyph._onlyLayoutEssMode` marker |
| `CS0649` | 11 | Unassigned fields in legacy bitmap glyph-format/component records |

Implementing incomplete decoders or removing legacy state is outside this contract/documentation cleanup.

## Optional data is not an empty value

| Surface | When null is meaningful | Caller guidance |
|---|---|---|
| `OpenFontReader.Read` / web-font preview decoding | A collection was supplied without selecting a member, or decoding could not complete | Check the returned value; select collection offsets from `ReadPreview` |
| `Typeface.Filename` | No application filename was assigned | Assign it yourself or show an explicit placeholder |
| `Typeface` / `NameEntry` name strings | The corresponding name record is absent | Check for null before using it; do not assume every font declares every name |
| `PreviewFontInfo.NameEntry` / `OS2Table` | The preview represents a whole collection | Check `IsFontCollection` and inspect individual members |
| `Glyph.GlyphPoints` / `EndPoints` | The glyph is CFF, bitmap, or layout-only after trimming | Use both arrays only when present; null is different from an empty TrueType outline |
| `Glyph.GetCff1GlyphData` / CFF names | The glyph is not a loaded CFF glyph, or its name is absent | Check the result; do not invent TrueType data for CFF glyphs |
| `Glyph.MathGlyphInfo` / `Typeface.MathConsts` | Mathematical layout data is absent | Check availability before accessing MATH data |
| `Typeface.GSUBTable` / `GPOSTable` | The font lacks the corresponding layout table | Treat the feature as unavailable; a missing table is not a parsed empty table |
| `Typeface.COLRTable` / `CPALTable` | Color tables are absent or unloaded by trimming | Check actual table values and trim state, not only cached availability flags |
| `Languages` language arrays / script lists | Metadata or layout script lists were not declared | Distinguish undeclared coverage from an explicitly empty declaration |
| Versioned/optional low-level table records and CFF metadata | A format, version, flag, or zero offset omits the data | Follow each member's XML documentation and the owning table's format |
| Web-font decompression delegates | The host has not configured a decoder | Configure the appropriate callback before reading compressed web-font data |
| `TrimDown` result | The typeface is already trimmed | Keep the first non-null ticket; do not replace it with the result of a second trim |

Collection previews retain their existing convenience defaults: for example, `PostScriptName` is an empty string and `WeightClass` is zero on the collection itself. This differs deliberately from raw optional name-table records.

## Safe migration example

```csharp
using OpenFontSharp;

var font = new OpenFontReader().Read(File.OpenRead("Font.ttf"))
    ?? throw new InvalidOperationException("The font could not be read.");
var glyph = font.GetGlyph(font.GetGlyphIndex('A'));
if (glyph.GlyphPoints is { } points && glyph.EndPoints is { } ends)
{
    Console.WriteLine($"{points.Length} points in {ends.Length} contours");
}
else if (glyph.GetCff1GlyphData() is { } cff)
{
    Console.WriteLine(cff.Name ?? "(unnamed CFF glyph)");
}
```

Avoid adding `!` at all call sites just to silence the new warnings. Check the format and presence of data, and keep existing error handling for unreadable fonts.

## Required parser and interpreter state

Some internal members are populated only during table loading or interpreter setup. Nullable backing storage and guarded access express this lifecycle instead of initializing the members to fabricated tables, strings, or arrays. Format-specific operations retain their preconditions and failure paths; guards on already-loaded API state preserve the prior `NullReferenceException` category while providing a diagnostic message. Missing required tables during font parsing are reported as `InvalidDataException`.

Constructing a low-level table directly does not load it. Likewise, `GetMathGlyphInfo` requires a loaded MATH table, `UnderlinePosition` and non-CFF glyph-name enumeration require a post table, and bitmap reading requires loaded bitmap data. Nullable annotations do not make those operations valid for every format.

Trimming keeps glyph IDs, bounds, and advance metrics but removes outline and related data. `RestoreUp` still attempts restoration only when trimmed; a header mismatch leaves the typeface trimmed. Check the resulting state and use the original font stream and the first restoration ticket.

## Malformed input and parser limits

The reader now requires complete byte-order reads and reports truncated font data and missing required tables as `InvalidDataException`. Format 12 cmap group counts must fit both the declared subtable and the Unicode range. Font-collection previews are limited to 1,024 members, and SVG documents are limited to 64 MiB; malformed counts and document ranges are rejected before allocation. These checks do not claim exhaustive validation of every OpenType table or font.

TrueType simple-glyph contour endpoints, instructions, flags and coordinate streams must fit within the glyph's `loca` interval; flag repeats must fit the declared point count and contour endpoints must strictly increase. Malformed records now throw `InvalidDataException` rather than reading following glyph data or accepting invalid ordering. Zero-contour glyphs retain their existing handling, including a one-byte padding record. This check is not exhaustive validation of all TrueType constraints.

TrueType composite glyph references are checked for invalid indices, cycles, and component records crossing their `loca` boundaries. Nesting is limited to 16 composite levels, expanded composites to 65,535 points and contours per glyph, and all expanded composites together to 4,194,304 points per font (excluding standalone simple glyphs). An additional per-font 256 MiB estimated composite-work budget counts component cloning and repeated point/contour concatenations, with a fixed charge per component; it is not a measurement of peak memory. Inputs exceeding these limits, including otherwise valid fonts, now throw `InvalidDataException`. Callers must avoid concurrent stream mutation.

The hardening was exercised with synthetic cycles, invalid indices, nesting and resource boundaries, truncated components and shared components used in subsetting. A one-off comparison with merged main matched glyph points, on-curve flags, contour endpoints, bounds, instructions, advances and bearings for all 39,675 glyphs across the 31 bundled TTF files. The existing fontTools reference test independently compares Roboto WOFF2 outlines and metrics against Roboto TTF; it does not cover every font or malformed input.

`FontReadOptions.AlignCompositePoints` opts into alignment of TrueType composite components using child or parent outline or phantom points. Child phantom points are derived from glyph bounds and metrics, transformed before alignment, and never appended to contours. Parent outline indices must refer to points from already incorporated components. The four parent phantom points are indexed immediately after the complete visible outline of the composite, including components that follow the current attachment; they are resolved from the parent's unhinted default-instance metrics. For nested composites with `USE_MY_METRICS`, the last flagged component supplies its untransformed phantom positions; layout metrics remain those in `hmtx`. References into current or future component outlines, and parent point numbers beyond the four phantoms, are rejected with `InvalidDataException`.

The `glyf` specification permits references to parent phantoms but does not state their point-number boundary in its component-assembly discussion. This implementation uses the complete-outline boundary, consistent with the normal numbering of phantom points after a glyph's outline. In the tested synthetic probes, HarfBuzz 15.0.0 and Windows GDI appeared to resolve tested intermediate parent indices to newly appended child points, while FreeType 2.13.2 rejected parent-phantom probes. These implementations do not agree on the tested boundary cases; OpenFontSharp's selected indexing is explicit and opt-in rather than a claim of universal renderer compatibility.

The [`vmtx` specification](https://learn.microsoft.com/en-us/typography/opentype/spec/vmtx) defines the vertical origin's Y coordinate but not its X coordinate. By default, child vertical phantom points use X = 0, preserving the existing opt-in alignment behavior. `FontReadOptions.UseHalfAdvanceWidthForVerticalPhantomX` optionally uses half the effective horizontal advance instead, matching the observed DirectWrite convention; it requires `AlignCompositePoints` and remains a compatibility choice, not a normative OpenType rule. FreeType 2.13.2's [loader notes](https://github.com/freetype/freetype/blob/VER-2-13-2/src/truetype/ttgload.c) describe half the horizontal advance as the usual vertical phantom X coordinate, with compatibility exceptions. In a modified Apache-2.0 Roboto probe, OpenFontSharp, HarfBuzz 15.0.0 and Windows GDI placed a child outline start at `(10,70)` for top-phantom attachment, while WPF's DirectWrite-backed outline API placed it at `(-50,70)` with a 120-unit horizontal advance. Additional DirectWrite-backed probes changed the X result by half the horizontal-advance change. These observations cover synthetic probes, not naturally phantom-attached real fonts or all DirectWrite configurations.

Horizontal phantom attachment requires `hmtx`. Vertical phantom attachment requires both `vhea` and `vmtx`, and throws `OpenFontNotSupportedException` if they are absent or skipped. Invalid metric counts and truncated metric data used for attachment throw `InvalidDataException`. When a typeface is read with alignment enabled, reduced TrueType subsets produced from that typeface retain remapped vertical metrics; raw-byte and default typeface subsets retain their previous behavior. The choice survives trim/restore.

Alignment uses unhinted default-instance outlines, not component hinting or variable-instance deltas. Existing reads and default options continue the historical behavior of not aligning point-attached components, including not applying their transform. XY offsets retain the existing unscaled, unrounded behavior, including when scaled-offset or rounding flags are present. This does not claim complete support for hinted or variable point attachments.

Composite instructions are now read when any component sets `WE_HAVE_INSTRUCTIONS`, including in default mode; truncated instruction data is rejected. This is a correction to previous default behavior for affected fonts. Composite hinting remains incomplete: children are not hinted individually before assembly, and a composite without its own instructions can retain its first child's instructions. Layout metrics continue to come from `hmtx`; `USE_MY_METRICS` is not applied by the outline resolver to hinted composite metrics.

Automated tests use synthetic components and a modified Apache-2.0 Roboto Regular glyph, comparing the modified glyph's points, on-curve flags, contour endpoints and advance with fontTools 4.60.2. fontTools also independently checked synthetic rotation, negative and non-uniform scaling, general matrices, and a three-level off-curve attachment fixture. All five glyphs in that fixture and all four in its subset matched OpenFontSharp's points, flags, contour endpoints and horizontal metrics; source and subset checksums were verified. A separate fontTools check compared all four glyphs retained in a subset of modified Roboto, including outlines, horizontal metrics and checksums. No naturally point-attached real font was found among the successfully scanned local TrueType and collection faces; some fonts failed the independent scan, and the modified Roboto test is not a real-world attachment fixture.

HarfBuzz 15.0.0 independently matched the paths of modified Apache-2.0 Roboto glyphs and synthetic child-phantom fixtures using the zero-X convention, including vertical metrics, a general matrix and nested `USE_MY_METRICS`, before and after subsetting. fontTools 4.60.2 checked phantom coordinates, all other subset glyphs, horizontal and vertical subset metrics, and table checksums. WOFF and WOFF2 conversions of the modified Roboto fixture matched the TTF through loading, subsetting and restore. FreeType 2.13.2 rejected the phantom-attachment probes; Windows GDI and HarfBuzz differed on a scaled nested `USE_MY_METRICS` probe. No naturally phantom-attached real font was found among the successfully scanned fonts.

Release profiling of Roboto and Shantell Sans showed variable timings; a modified Roboto phantom fixture allocated approximately 352 additional managed bytes per load with alignment enabled. These measurements do not establish a speedup or a general performance guarantee.

Cmap formats 0, 6, 12 and 14 now enforce their declared lengths within the enclosing cmap table. Format 6 checks its character range; format 12 rejects reversed, overlapping, unordered and out-of-Unicode-range groups. Format 14 checks selector and mapping counts, offsets and duplicate selectors or non-default mappings, and caps selector records at 4,096 and the combined number of parsed default ranges and non-default mappings at 1,114,112 per subtable. Shared offsets count each time they are parsed. Inputs exceeding these limits or failing these checks now throw `InvalidDataException`, in both legacy and Unicode lookup modes. Variation-selector lookup behavior itself is unchanged.

The checks are exercised with valid and deliberately malformed synthetic cmap tables and the 38 previously bundled font faces, including Roboto (Apache-2.0) and Great Vibes (SIL OFL). For format 14, the external [Noto Sans CJK JP Regular](https://github.com/notofonts/noto-cjk/blob/f8d157532fbfaeda587e826d4cd5b21a49186f7c/Sans/OTF/Japanese/NotoSansCJKjp-Regular.otf) (SIL OFL 1.1; SHA-256 `68a3fc98800b2a27b371f2fb79991daf3633bd89309d4ffaa6946fd587f375b5`) was compared with opentype.js 2.0.0. Glyph IDs matched for all 13,319 default and 1,468 non-default variation sequences in both lookup modes; OpenFontSharp consumed each selector. A renamed, licensed subset is bundled for automated tests of all eight retained variation sequences and a malformed subtable; fontTools 4.60.2 independently compared its glyph outlines, metrics, mappings and checksums with the source. These checks do not cover variation rendering or every font.

The unsynchronized `MacPostFormat1` lazy cache is now initialized under a lock and published only after all names are populated. Truncated CFF Type 2 operands and hint masks encountered during `seac` scanning are rejected as malformed data. Unsupported GSUB contextual/reverse-chaining paths now raise `OpenFontNotSupportedException` rather than `NotImplementedException`; the operations remain unsupported.

Regression tests use the bundled Roboto Regular font (Apache-2.0) at 64 truncation offsets and with one byte flipped in each sfnt table. They also cover missing required tables, malformed format 12 cmap fields, truncated and oversized SVG documents, malformed CFF charstrings, unsupported GSUB stubs, and concurrent first use of the Macintosh glyph-name cache. This is a focused regression corpus, not exhaustive fuzzing of every table or font.

## WOFF2 conversion and subsetting

`Woff2Converter.ToSfnt` converts standalone WOFF2 fonts to plain sfnt bytes, including transformed TrueType `glyf`/`loca` and `hmtx` tables. `FontSubsetter.Subset` and `OpenFontReader` use this converter. Supply `Woff2DefaultBrotliDecompressFunc.DecompressHandler` at startup, or pass a decoder directly to the converter. Without a decoder, conversion throws `NotSupportedException`; malformed data throws `InvalidDataException`. Input, declared sfnt size, and reconstructed output are limited to 128 MiB; the decompressed table-data stream is limited to 64 MiB. The converter bounds decompression and reconstruction rather than trusting file-declared allocation sizes. WOFF2 collections remain unsupported.

Transformed composite graphs are checked for cycles and limited to 16 nesting levels, 65,535 expanded points/contours per glyph, and 4,194,304 expanded points across the font.

TrueType composite component transforms preserve fractional design-unit point coordinates; bounds floor minima and ceil maxima to enclose transformed points. The real Roboto WOFF2 check compares every converted glyph's coordinates, on-curve flags, contour endpoints and metrics against a fontTools 4.68 reference.

Verification includes synthetic glyph streams, composite glyphs, horizontal metrics, malformed input, faithful subsetting of the existing Roboto WOFF2 fixture against its TTF counterpart, and a Brotli-compressed WOFF2 wrapper built in the test from the existing Great Vibes OTF. This is not a claim of exhaustive real-world font coverage.

## Colour and bitmap tables

The read-only `Typeface.GetColorLayers(ushort)` API exposes COLR v0 layer glyph IDs and palette entry indices in painting order. Palette index `0xFFFF` denotes the foreground colour. `PaletteCount` and `GetPalette(int)` expose CPAL v0/v1 colour records in BGRA order with sRGB colour components. Absent or trimmed layers give an empty list; absent, trimmed, or out-of-range palette access throws `ArgumentOutOfRangeException`. Returned lists and their value-type entries cannot be modified, and changing the legacy low-level table arrays does not change these views.

COLR v1 fonts load supported outlines, metrics, cmap and other supported tables normally. `Typeface.ColorTableVersion` reports `0` or `1`, or `null` when COLR is absent or trimmed. `GetColorLayers` exposes only compatible v0 base/layer records, if present, and otherwise returns an empty list. The v1 `BaseGlyphList`, `LayerList`, `ClipList`, `VarIndexMap` and `VarStore` contents are ignored, not interpreted, rendered or recursively validated. The complete v1 header and its non-null extension references are bounds-checked; ignored paint graphs cannot cause recursion or allocations. Ordinary base glyph outlines may be empty: paint graphs are not flattened into outlines.

Reduced subsets of COLR v0/v1 fonts retain requested ordinary outlines and metrics and drop both `COLR` and `CPAL`. As before, retaining every glyph returns the original font unchanged, including colour tables.

COLR and CPAL versions other than 0/1 throw `OpenFontNotSupportedException` naming the table and version. CPAL v1 optional metadata is bounds-checked but not exposed. Compatible v0 colour record and base/layer counts are bounded by their 16-bit fields (65,535); shared palette and layer ranges are not expanded into copies. Invalid table-local offsets, truncated records, invalid layer ranges, unordered base glyphs, and out-of-range v0 glyph/palette references throw `InvalidDataException`.

Bitmap-only EBLC/EBDT (version 2.0) and CBLC/CBDT (version 3.0) fonts support index subtable formats 1–5, including sparse ranges and shared metrics. Horizontal strikes are supported; vertical layouts throw a specific `OpenFontNotSupportedException`, and reserved layout flags throw `InvalidDataException`. The existing glyph API selects the first strike; every strike is validated. Hybrid fonts continue to use outlines instead of bitmap strikes. EBDT image formats 1, 2, 5, 6, 7 and CBDT image formats 17, 18, 19 expose metrics and encoded image bytes through `GetGlyph` / `ReadBitmapContent`. EBDT bytes remain packed pixels; CBDT 17–19 bytes are the embedded PNG payload, not decoded pixels.

Unsupported bitmap index/image formats (including composite EBDT image formats 8/9), versions, or bit depths throw a specific `OpenFontNotSupportedException`. Invalid ranges, truncated images, offsets outside their own tables, and excessive counts throw `InvalidDataException`, not array-index exceptions. Location tables are capped at 64 MiB, data tables at 256 MiB, strikes at 1,024, index subtables per strike at 65,536, and indexed glyph slots across strikes at 1,048,576. Per-strike glyph IDs are 16-bit and must fit `maxp.numGlyphs`.

Colour/bitmap rendering and colour/bitmap-aware subsetting remain out of scope. Outline subsets drop these tables; bitmap-only fonts are returned whole by the subsetter. A Noto Color Emoji Flags CBLC/CBDT subset checks bitmap metrics and PNG payloads against fontTools; synthetic tests cover other formats and malformed data. This does not verify visual rendering.

## Subset Unicode cmap

The existing subsetting overloads still write an empty cmap for glyph-addressed embedding. Opt in with `includeUnicodeCmap: true` on the byte, collection-member, or `Typeface` overload to write Windows Unicode BMP format 4 and full-repertoire format 12 subtables. Format 12 includes the BMP mappings as well as supplementary scalars; format 4 reserves U+FFFF for its terminal missing-glyph segment (a source mapping for this noncharacter survives in format 12). Mappings to removed glyphs or glyph zero, and surrogate code points, are omitted. All aliases of retained glyphs are included; callers need not provide a separate code-point list. Fonts returned whole retain their original cmap and empty ID map.

The builder selects a source Unicode subtable, preferring full repertoire over BMP (Windows 3/10, Unicode 0/6, Unicode 0/4, Windows 3/1, then legacy Unicode encodings). Source formats 0, 4, 6, 10, 12 and 13 are supported. Other selected formats throw `NotSupportedException`; absent Unicode mappings produce empty subtables. Symbol and legacy non-Unicode encodings are not reinterpreted as Unicode. Variation sequences (format 14) are not retained. Malformed selected subtables throw `InvalidDataException`, with offsets/counts bounded by their table and ranges bounded by Unicode. A BMP mapping too large for format 4's 65,535-byte length limit throws `NotSupportedException` rather than silently dropping mappings.

Synthetic tests re-read BMP and supplementary mappings through `OpenFontReader`, check both output subtables independently, non-monotonic remapping, aliases, dense BMP arrays, malformed input, and byte-identical default output. CFF and collection paths are also checked. External renderer interoperability is untested. Layout and kerning tables remain dropped.

## TrueType variable instances

The byte-based `FontSubsetter.Subset` overload accepting `IReadOnlyDictionary<string, float> axisCoordinates` produces a static TrueType instance before subsetting. Keys are four-character `fvar` axis tags and values are user coordinates. Unspecified axes use their defaults; out-of-range values clamp to the axis range before `fvar` normalization and `avar` version 1.0 segment mapping. Unknown axes and non-finite coordinates are rejected. Existing overloads continue to use default outlines without applying a requested instance.

Instantiation applies `gvar` deltas, interpolates untouched simple-glyph points with IUP, updates horizontal advances using `HVAR` when present (otherwise `gvar` phantom points), and applies `cvar` to the hinting control values. Variation tables are removed even if every glyph is retained. This overload does not instantiate CFF2 outlines, apply MVAR global metric changes, or preserve variable layout, colour, or vertical-metric behavior.

Malformed variation data throws `InvalidDataException`. The `gvar` reader validates the full `glyphCount + 1` offset array, permits equal offsets for glyphs without variation records, and bounds tuple parsing to each offset-defined glyph range. A reduced Reem Kufi Fun variable font (SIL OFL 1.1) checks all glyph outlines and horizontal metrics against fontTools 4.60.2, including both empty ranges and a converted long-offset array. The instancer rejects overlapping tables, caps input, aggregate table bytes and rebuilt output at 128 MiB, and limits expanded glyph points across the font to 4,194,304. Tuple processing has a shared work budget; cyclic or excessively nested composites are rejected. `avar` versions other than 1.0 are unsupported.

Synthetic tests verify known coordinates and advances, IUP, shared and intermediate tuples, composite offsets and inherited metrics, HVAR mappings, cvar and malformed input. Tests also re-read non-default static instances of the existing Shantell Sans fixture, with and without glyph removal. `RealVariableFontReferenceTests` compares glyph count, A/V outlines and advances against fontTools 4.68 at three axis coordinates; the largest point difference is 1 font unit for the mixed-axis instance and 0 for the other two. The Reem Kufi Fun fixture adds independent default-instance reading coverage for a single-axis variable font; non-default instancing of that font and exhaustive renderer interoperability remain untested. Hinting programs are copied, not executed or rewritten.

## Other existing limitations

- The basic shaper applies GPOS PairPos (`kern`) and MarkBasePos (`mark`) positioning only when explicitly enabled. It remains a basic Latin/Cyrillic/Greek shaper, not a complex-script, bidi, supplementary-plane, or Indic-reordering engine.
- The `FontInfo` text measurement overload is a legacy character-indexed width helper; use the `Typeface` overload for cmap-based measurement.
- Subset output has no normal Unicode cmap coverage unless explicitly enabled as above, and always drops layout tables.
- CFF1 subsetting supports name-keyed and CID-keyed fonts (FDSelect formats 0 and 3) and glyphs using the deprecated `seac` operator (components are retained); CFF2 fonts are subset to their default instance and written as static CFF1; Type 1 charstrings are not subset.
- CFF outline translation closes a nonempty contour before any subsequent moveto and at glyph end. Unlike earlier releases it no longer sends an initial spurious close or omits closes before horizontal or vertical moves.

`ToUnicodeCMapBuilder` accepts a Unicode scalar or a non-empty scalar sequence per CID, including supplementary-plane characters. Destinations are written as UTF-16BE without a BOM, and valid consecutive mappings may be emitted as `bfrange`; CMap blocks are limited to 100 entries.

See the [README examples](../README.md) for choosing an appropriate workflow. These remaining limitations are not changed by WOFF2 conversion support.

## Test evidence and remaining fixture gaps

The [test coverage matrix](TEST-COVERAGE.md) records the current test methods and distinguishes
synthetic coverage from real-font and independent-reference evidence. It includes a real
Source Han CID-keyed CFF subset, HarfBuzz positioning expectations, and a real-font Unicode
cmap subset test. A small Noto Emoji COLR v1 subset (SIL OFL 1.1) covers outline/metrics/cmap loading and outline-only subsetting; its COLR version, base counts and v0 section were inspected with fontTools 4.60.2. A static default-instance subset of Reem Kufi Fun (SIL OFL 1.1) adds COLR v0 layer and palette evidence. Real Source Serif 4 CFF2 and Noto Color Emoji CBLC/CBDT subsets add default-instance and bitmap-data evidence. The repository has no real `seac` or EBLC/EBDT
fixture; those paths are covered with synthetic data only. The real TrueType variable-font fixture set
does not contain a second font with a different axis layout. CI runs the suite in both Debug
and Release.
