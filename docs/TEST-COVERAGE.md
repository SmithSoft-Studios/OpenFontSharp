# Test coverage matrix

This matrix maps the public features and recent fixes to the tests that exercise them.
“Synthetic” means hand-built or mutated test data; “real font” names a committed fixture.
Independent references are called out separately from the library's own reader.

## Isolated font-input smoke campaign

`tools\OpenFontSharp.FuzzSmoke` is a deterministic mutation harness, not a coverage-guided fuzzer or a guarantee of safe handling of untrusted fonts. It runs in Linux CI and can also be run locally. It uses bundled Apache-2.0 Roboto and SIL OFL 1.1 Great Vibes and Shantell Sans, with unmodified seed controls before the mutations. It exercises reader alignment on/off, CFF outline evaluation, byte and typeface subsetting, WOFF, WOFF2 conversion and variable-axis subsetting. The limited mutations include truncation, byte flips, selected sfnt table offsets and lengths, and a Roboto composite cycle; they do not cover every table or glyph. Accepted inputs are not independently validated by the harness. Separate repository tests use fontTools reference outputs for valid font operations.

The supervisor requires Docker with Linux containers, cgroup v2 for its isolation self-test, and a locally available `mcr.microsoft.com/dotnet/runtime:10.0` image. It does not pull images. From the repository root in PowerShell:

```powershell
dotnet run --project tools\OpenFontSharp.FuzzSmoke -c Release -- --self-test src\OpenFontSharp.Tests\Resources\Fonts
dotnet run --project tools\OpenFontSharp.FuzzSmoke -c Release -- src\OpenFontSharp.Tests\Resources\Fonts
```

Use the platform's path separators on other systems. Run the self-test before the campaign: it verifies timeout, process crash and container OOM detection. Each case uses a separate read-only, network-disabled container with a 1 GiB memory limit, one CPU, a 64-process limit and a 20-second watchdog. These are provisional budgets, not library limits. The log records the image ID, seed SHA-256, target, mutation, configuration and runtime; `--case <target> <seed> <mutation> <fonts>` replays a logged case. Unexpected exceptions, timeouts, process exits, OOMs and infrastructure errors fail the run; accepted malformed input is not automatically a failure.

The controls and campaign have been exercised with Docker Desktop Linux containers on Windows and on a GitHub-hosted Ubuntu runner. The CI job runs both configurations and has a 10-minute overall timeout. macOS hosts, other Docker configurations and larger seeds have not been validated. If container creation times out, the tool reports its generated name for inspection; do not remove unrelated containers.

On Windows with Docker Desktop Linux containers and .NET 10.0.15, the 78-case campaign took approximately 48 seconds in Debug and 49 seconds in Release; all baselines and isolation controls completed, with no findings after the fixes. Debug eagerly evaluates CFF bounds during reading and rejected the mutated Great Vibes case that Release reading accepted; explicit CFF evaluation rejected it in both configurations. fontTools 4.60.2 drew all 447 glyphs of the unmodified Great Vibes font and the mutated font; the latter changed the Uacute outline. That independent reader did not reject the mutation, so its acceptance is not evidence that the malformed program is valid.

## Manual coverage-guided fuzzing

The manually triggered `.github/workflows/font-fuzz.yml` workflow runs a separate SharpFuzz 2.3.0 / AFL++ campaign. It supports `read`, byte `subset`, `typeface-subset`, WOFF2 conversion and variable-instance subsetting, with 1-, 5- or 10-minute durations. Seed selection is target-specific and uses bundled Apache-2.0 Roboto, SIL OFL 1.1 Great Vibes and the SIL OFL 1.1 Assistant variable font. Seeds are checked against an uninstrumented publish before AFL++ runs the instrumented copy.

Start it from GitHub Actions with the `Bounded font fuzzing` workflow. To replay a downloaded finding locally from the repository root, run `dotnet run --project tools\OpenFontSharp.Fuzzing -c Release -- --replay <target> <path-to-input>` with the same target selected in the workflow.

Each campaign runs offline in a read-only Linux container with one CPU, a 2 GiB cgroup memory cap, a 64-process cap, a 2-second per-input timeout and a 1 MiB input maximum. `AFL_SKIP_CPUFREQ` is set so a GitHub-hosted runner's CPU governor does not abort the campaign before fuzzing starts. AFL++ 4.x defaults to a 1 MiB maximum imported seed; the harness and generated inputs use the same cap. AFL++ does not impose a separate address-space limit (`-m none`); the container limit is the memory boundary so .NET can reserve its runtime heap. AFL++ writes its output as the container user and uses colon characters in file names. The workflow makes that output readable, prints `fuzzer_stats`, replaces characters that GitHub artifact upload rejects, and uploads the campaign directory. A missing or unreadable crash or hang directory fails the job; it is not treated as a clean result. Crashes or hangs also fail the workflow. Review each finding and replay it with the uninstrumented harness (`--replay`) before deciding whether it is a library defect. Expected malformed/unsupported exceptions and variable-target inputs without a requested `wght` axis are treated as rejected or inapplicable inputs, not findings.

The `subset`, `typeface-subset` and `variable` targets discard generated font bytes; they detect unexpected exceptions, not invalid output. They do not compare output outlines, metrics, glyph counts or checksums with an independent reader. Existing subsetting tests remain the evidence for output correctness.

This campaign is experimental and manual-only; the deterministic smoke campaign above remains the PR gate. AFL++ 4.09c completed short local runs for all five targets; seed smoke checks passed and no final run saved a crash or hang. WOFF2 seeds showed minor calibration variability in the `read`, `subset` and `typeface-subset` runs (overall stability was at least 98.6%); AFL++ continued, and separate WOFF2-target calibration was stable. The variable-instance target uses the compact Assistant variable font from `google/fonts` revision `1179807583d55291a13604e30b6affd988d08bb4`; its source and license are recorded beside the fixture. The short runs verify startup and wiring only—not meaningful fuzz coverage or an exhaustive validation of the workflow on GitHub-hosted runners. AFL++/SharpFuzz findings need reproduction, triage and focused regression tests.

## Reading and conversion

| Capability | Tests and evidence | Failure-path evidence |
|---|---|---|
| TrueType reading and previews | `OpenFontReaderTests.Read_RobotoTtf_ReturnsTypefaceWithMetrics`, `ReadPreview_RobotoTtf_ReturnsAllFonts`; real Roboto (Apache-2.0) | No general malformed-sfnt reader matrix |
| TrueType simple glyph decoding | `SimpleGlyphDecodingTests` covers repeated flags, byte and signed-word deltas, exact record boundaries, subsetting and a large-glyph allocation regression. The Roboto TTF and WOFF2 are checked against the bundled fontTools reference | Synthetic truncations at each field boundary and a `loca`-truncated Roboto glyph are rejected; invalid flag repeats and contour endpoint ordering are rejected. This is not exhaustive TrueType validation |
| TrueType composite safety and assembly | `CompositeGlyphSafetyTests`: invalid references, cycles, nested/shared components, truncation and expansion limits; `PointAttachedCompositeTests` covers accumulated-point attachment and source-outline immutability; `Woff2RealFixtureTests.RealRobotoWoff2_ConvertsToTheSameGlyphsAsTheTtf` compares every real Roboto glyph's points, flags, endpoints and metrics to a fontTools reference | Other `glyf` malformed-input cases are not exhaustive |
| TrueType `gvar` reader | `GvarReaderTests` uses a reduced Reem Kufi Fun variable font (SIL OFL 1.1) with first, middle and last empty glyph ranges; default outlines, on-curve flags, endpoints, advances and bearings are compared for every glyph against fontTools 4.60.2. A converted long-offset array is also read and compared; a typeface read-then-subset interaction preserves mapped outlines and metrics | Descending and out-of-range offsets, a truncated glyph record and a truncated offset array throw `InvalidDataException`; variation-group skipping is checked. This does not independently verify non-default variable-instance interpolation |
| Table range safety | `FuzzSmokeTests.StructuredMutationsProduceRejectedRobotoInputs` uses Roboto (Apache-2.0) with out-of-range `glyf` offsets and lengths | Checks apply when standard sfnt tables are loaded; the smoke campaign is not exhaustive |
| sfnt directory and horizontal metrics | `SfntHostileInputTests` uses Apache-2.0 Roboto and OFL-1.1 Great Vibes, including metric count boundaries and read-then-subset interaction in both alignment modes | Duplicate sfnt/WOFF tags, invalid `head` magic, missing metrics, out-of-range counts and table-local truncation are rejected; this is not a complete sfnt corruption matrix |
| GSUB/GPOS script lists | `ScriptListHostileInputTests` mutates Apache-2.0 Roboto `GSUB` and `GPOS` and checks full reads, previews, shaping, and skipped layout | Duplicate script tags, overlapping or out-of-range script and language offsets, and truncated records throw `InvalidDataException`. Feature lists, lookups, and feature variations are not covered |
| CFF move operand safety | `FuzzSmokeTests.CffMoveWithInvalidOperandsIsRejectedInEveryConfiguration` mutates Great Vibes (OFL-1.1) | Other Type 2 operator operand counts are not exhaustively checked |
| CFF hostile input | `CffHostileInputTests`: negative INDEX lengths, lengths past the CFF table or font, invalid offset size, charset overrun, short `FontBBox`, empty CharStrings, truncated charstrings, missing and out-of-range subroutine operands, and nesting above 10. A 10-level chain and Great Vibes (OFL-1.1) still load | Not an exhaustive Type 2 operator matrix; other SharpFuzz crash classes are not covered here |
| Point-attached components | `PointAttachedCompositeTests`: opt-in outline and child-phantom alignment, parent outline and all four parent-phantom targets, final-outline indexing, nested/repeated components, `USE_MY_METRICS`, transforms, empty outlines, vertical-X compatibility, subsetting/restore and invalid references; child-phantom behavior also uses modified Apache-2.0 Roboto | No naturally parent-phantom-attached real font; renderer behavior differs for tested parent index boundaries. Hinted and variable-instance attachment remain unsupported |
| Name-keyed CFF reading | `OpenFontReaderTests.Read_GreatVibesOtf_ReturnsTypeface`, `NullableContractTests.CffGlyph_HasCffDataButNoTrueTypeArrays`; real Great Vibes (OFL-1.1). `GreatVibesCff_SubroutineContoursMatchFontToolsBeforeAndAfterSubsetting` checks the complete eacute callback sequence against fontTools. `CffHostileInputTests` covers the malformed INDEX, charset, dictionary and Type 2 cases above | Not every CFF operator or table interaction is covered |
| CID-keyed CFF reading and subsetting | `RealCidCffSubsetTests.SourceHanCidFont_SubsetsOutlinesCidsWidthsAndGlyphCountAgainstFontToolsReference`; real Source Han Sans JP subset (OFL-1.1) | `SourceHanCidFont_InvalidFormat0FontDictReferenceThrowsInvalidData`; synthetic format 0/3 builder tests are in `CffSubsetBuilderTests` |
| CFF2 reading and default-instance subsetting | `Cff2DefaultInstanceTests`; synthetic CFF2, a synthetic move-operator derivative and a real Source Serif 4 variable subset (OFL-1.1). Callbacks, including contour closes, are checked against fontTools | Synthetic malformed charstrings and a truncated real CFF2 table; no non-default CFF2 instantiation |
| Collections | `NullableContractTests.CollectionPreview_HasMembersButNoMemberSpecificTables`, `SubsetFormatSupportTests.Collection_WithFontIndex_IsSubsetFaithfully`, `CollectionMember_ReadAsTypeface_IsSubsetFaithfully`; real Roboto TTC (Apache-2.0) | `Collection_WithoutFontIndex_ThrowsNotSupported`, `Collection_FontIndexOutOfRange_Throws`, `FontIndex_ForNonCollection_ThrowsNotSupported` |
| WOFF 1 | `SubsetFormatSupportTests.Woff_TrueType_IsDecodedAndSubsetFaithfully`, `Woff_Cff_IsDecodedAndSubsetFaithfully`, `Woff_ReadAsTypeface_IsSubsetFaithfully`; real Roboto and Great Vibes WOFFs (fontTools-generated from licensed fixtures) | Invalid container cases are not a complete WOFF 1 corruption matrix |
| WOFF2 reading | `SubsetFormatSupportTests.Woff2_IsDecodedAndSubsetFaithfully`, `Woff2_ReadAsTypeface_IsSubsetFaithfully`, `Woff2_Preview_MatchesTrueType`; real Roboto WOFF2 (Apache-2.0) | `Woff2ConverterTests.RejectsMalformedHeadersAndTruncation`, `MissingHookIsExplicitAndFailedOrThrowingHooksAreInvalidData` |
| Original source-byte capture | `SourceCaptureTests` checks memory/file streams, short reads, stable/changed lengths, stream-position restoration, detached ownership, a seekable `BufferedStream` single-buffer allocation bound, and collection-member read-then-subset behavior | Capture failures remain non-fatal to parsing and make typeface-based subsetting unavailable; allocation comparison uses a 4 MiB synthetic stream, with real-font memory and timing measurements recorded in compatibility notes |
| WOFF2 captured-source reuse | `SourceCaptureTests` checks memory and file streams, detached bytes, subsetting, read options and a relative allocation regression against a buffered stream using real Roboto WOFF2; `Woff2RealFixtureTests` checks the direct read against fontTools for all glyphs | Truncated input is rejected; simulated capture failure falls back to decoding without retained source bytes |
| `Woff2Converter` | `Woff2ConverterTests` synthetic transformed/simple/composite glyph and metric tests; `Woff2RealFixtureTests.RealRobotoWoff2_ConvertsToTheSameGlyphsAsTheTtf` | Cycles, depth/expansion limits, truncation, invalid directories and Brotli failures are tested in `Woff2ConverterTests` |

The Roboto WOFF2 fixture was encoded from the committed TTF by fontTools 4.68. The
converter test compares untransformed sfnt tables with the source using the independent
test-only `SfntInspector` and compares every glyph's points, on-curve flags, contour
endpoints, advances and bearings with a compact full-font FontTools reference, for both
the source TTF and converted WOFF2. It also
compares cmap mappings through the public reader. Transformed `glyf`, `loca` and `hmtx`
bytes are not expected to be byte-identical encodings.

## Subsetting

| Input or option | Tests and evidence | Independent reference / failure paths |
|---|---|---|
| Static TrueType bytes and `Typeface` | `SubsetFormatSupportTests.TrueType_IsSubsetFaithfully`, `TrueType_TypefaceOverload_MatchesBytesOverload`; real Roboto and Shantell Sans | `SubsetVerifier` compares all retained outlines, bounds, advances and bearings; `SfntInspector` checks structure/checksums |
| Variable TrueType default instance | `SubsetFormatSupportTests.VariableTrueType_IsSubsetToItsDefaultInstance`; real Shantell Sans variable (OFL-1.1) | Same-font retained glyph comparison; no independent renderer comparison |
| Axis-coordinate overload | `VariableSubsetTests.NormalizesClampsMapsAndInterpolates`, `ExistingVariableFixtureProducesReadableStaticInstance`, and the other synthetic variation tests; synthetic plus real Shantell Sans | `RealVariableFontReferenceTests.ShantellAxisInstanceMatchesFontToolsReference` checks glyph count, A/V outlines and advances against fontTools 4.68 at three coordinates; maximum point difference is 1 font unit (0 at two coordinates). No second real variable font with a different axis layout is available |
| Name-keyed CFF | `SubsetFormatSupportTests.OpenTypeCff_IsSubsetFaithfully`, `OpenTypeCff_KeepsGlyphNames`, `Woff_Cff_IsDecodedAndSubsetFaithfully`; real Great Vibes OTF/WOFF (OFL-1.1) | `SubsetVerifier` checks outlines and metrics; `SfntInspector` checks output structure |
| CID-keyed CFF | `RealCidCffSubsetTests.SourceHanCidFont_SubsetsOutlinesCidsWidthsAndGlyphCountAgainstFontToolsReference`; real Source Han Sans JP subset (OFL-1.1) | Independent fontTools 4.68 outline, CID, width and glyph-count values are encoded as test expectations |
| CFF `seac` | `CffSubsetBuilderTests.SeacComposite_RetainsStandardEncodingComponents`, `SeacComposite_SubsetIncludesComponentsInGlyphIdMap`, `SeacComposite_MissingStandardEncodingGlyphCannotBeSubset`, `SeacComposite_NotRetained_DoesNotThrow`, `EndCharWithWidthOnly_IsNotSeac`; synthetic CFF | No real `seac` fixture is included; whether a suitable redistributable real font exists was not established by this audit |
| CFF2 | `Cff2DefaultInstanceTests.RealVariableCff2_SubsetsDefaultOutlinesAndMetrics`; Source Serif 4 variable subset (OFL-1.1) | A/eacute drawing callbacks and metrics checked against fontTools 4.60.2; retained output glyphs, metrics, cmap and checksums also independently checked |
| Collection member | `SubsetFormatSupportTests.Collection_WithFontIndex_IsSubsetFaithfully`, `CollectionMember_ReadAsTypeface_IsSubsetFaithfully`; real Roboto TTC | Missing/invalid index cases are tested |
| WOFF / WOFF2 | `SubsetFormatSupportTests.Woff_TrueType_IsDecodedAndSubsetFaithfully`, `Woff_Cff_IsDecodedAndSubsetFaithfully`, `Woff2_IsDecodedAndSubsetFaithfully`, `Woff2_ReadAsTypeface_IsSubsetFaithfully`; real Roboto and Great Vibes containers | `SubsetVerifier` checks output outlines/metrics and `SfntInspector` checks the sfnt structure |
| `includeUnicodeCmap` | `SubsetUnicodeCmapTests.OptIn_RoundTripsRetainedUnicodeAndRenumberedGlyphs`, `CffAndCollectionOverloads_KeepUnicodeMappings`, `RealRobotoSubset_MapsEveryRetainedCodePointToItsOriginalOutline`; synthetic BMP/supplementary maps and real Roboto (Apache-2.0) | The real-font test checks every retained source Unicode mapping and uses `SubsetVerifier` for every retained outline; malformed source cmap and format-4 size limits are tested |
| Default cmap behavior | `SubsetUnicodeCmapTests.DefaultAndExplicitFalse_KeepLegacyEmptyCmapAndIdenticalBytes`, `AllGlyphsRetained_StillReturnsOriginalBytesAndEmptyMap` | Byte-for-byte regression checks |
| Bitmap/color-only input behavior | `ColorTableTests` verifies ordinary-outline subsetting of real Reem Kufi Fun COLR v0 and Noto COLR v1 derivatives; `BitmapTableTests.RealColorBitmap_ReadsGlyphMetricsAndPngPayloads` checks real bitmap-only input is returned whole | Color/bitmap-aware subsetting and paint-graph flattening are not implemented |
| Unknown input | `SubsetFormatSupportTests.UnrecognisedData_ThrowsNotSupported` | Synthetic unsupported bytes |

## Shaping, mapping, metrics and lifecycle

| Capability | Tests and evidence | Independent reference / failure paths |
|---|---|---|
| Basic Latin defaults and glyph substitution | `ShapingTests` covers real Roboto and Shantell Sans, long repeated ligatures with and without GPOS, and mixed glyph-buffer edits including expansion and compaction | Roboto `office` glyph IDs and advances match static HarfBuzz 0.57.0 reference values; long-text timing is not asserted in tests |
| Opt-in GPOS PairPos 1/2 | `SyntheticGposShapingTests.PairPositionFormat1_AppliesBothValueRecordsWhenEnabled`, `PairPositionFormat2_AppliesClassPairAdjustmentsWhenEnabled`, `DuplicateFeatureLookupIndicesApplyPositioningOnce`; synthetic tables | `RealFontGposShapingTests.GposPairMatchesHarfBuzzReference`, `GposPairPositionFormat2MatchesHarfBuzzReference`; static uharfbuzz 0.57.0 AV references for Roboto, Shantell Sans and the Lato subset, plus the Shantell Sans PairPos-format-2 quote pair, with GSUB disabled to match the basic shaper's scope |
| Opt-in MarkBasePos and extension lookups | `SyntheticGposShapingTests.MarkToBasePositionsCombiningMarkWhenEnabled`; synthetic table; real Shantell Sans and Lato subset | `RealFontGposShapingTests.MarkBaseMatchesHarfBuzzReference`; static uharfbuzz 0.57.0 references for A + combining cedilla; Shantell's extension lookups are exercised by `Gpos_KernsAVAndToOnRealFonts` |
| GPOS default-off behavior | `RealFontGposShapingTests.Gpos_IsOffByDefault`; real Roboto and Shantell Sans | `SyntheticGposShapingTests.FontWithoutGposAndMalformedLookupOffsetDoNotChangeLegacyShaping` |
| Script detection | `ShapingTests.ScriptDetector_LatinText_DoesNotRequireComplexShaping`, `ScriptDetector_CyrillicText_DoesNotRequireComplexShaping`, `ScriptDetector_ArabicText_RequiresComplexShaping` | Synthetic text input; complex-script shaping itself is out of scope |
| Unicode-to-glyph mapping | `SubsetUnicodeCmapTests.RealRobotoSubset_MapsEveryRetainedCodePointToItsOriginalOutline`; real Roboto | Iterates every retained Unicode code point; `SubsetVerifier` compares outlines and advances |
| Unicode variation sequences (cmap format 14) | `UnicodeCmapSelectionTests.RealFontVariationSequencesMatchIndependentReference` and `RealFontVariationSubtableRejectsTruncatedDeclaredLength`; renamed Noto Sans CJK JP subset (OFL-1.1) | opentype.js 2.0.0 provided glyph IDs for all eight retained default and non-default sequences; fontTools 4.60.2 compared outlines, metrics, mappings and checksums to the source |
| `ToUnicodeCMapBuilder` | `ToUnicodeCMapBuilderTests` scalar, sequence, supplementary-plane, range/block and validation cases; synthetic CID-to-Unicode mappings | Exact CMap syntax and scalar encoding expectations; no second CMap implementation is invoked |
| COLR/CPAL | `ColorTableTests`; synthetic COLR v0/v1 and CPAL v0/v1 tables; real-font-derived Reem Kufi Fun COLR v0 and Noto Emoji COLR v1 subsets (OFL-1.1) | fontTools 4.60.2 checked the Reem layers, palette, default-instance layer outlines and metrics against the source, and the six-glyph OpenFontSharp subset's outlines, metrics, cmap and checksums. Noto evidence includes glyph and subset comparisons; malformed records and ignored recursive paints are tested. No color rendering |
| EBLC/CBLC bitmap strikes | `BitmapTableTests`; synthetic EBLC/EBDT and CBLC/CBDT formats, plus real Noto Color Emoji Flags CBLC/CBDT subset (OFL-1.1) | All five retained PNG hashes and metrics match fontTools; real CBLC truncation and synthetic malformed cases tested. No real EBLC/EBDT fixture or visual rendering comparison |
| Kerning and metrics | `RealFontGposShapingTests.Gpos_KernsAVAndToOnRealFonts`, `MetricsTests` `FontLoader_*`, `TextMeasurer_*`, and `Typeface_GetAllKerningPairs_DoesNotThrow`; real Roboto and Shantell Sans | HarfBuzz references cover GPOS pair positioning; legacy `kern` extraction has only a non-null smoke check |
| Trim and restore | `NullableContractTests.TrimAndRestore_PreservesMetricsAndRestoresFormatSpecificOutlines`; real Roboto, Great Vibes and Roboto WOFF2; color/bitmap trim tests use synthetic tables | Matching restoration preserves metrics/outlines; mismatched restore is not covered by a real-font test |
| Adobe Glyph List first-use thread safety | `AdobeGlyphListConcurrencyTests.ConcurrentFirstUse_ReturnsConsistentResults`; concurrent synthetic calls | 64 workers over repeated lookups; no external implementation is needed |

## Verification commands

CI and local verification run both configurations:

```shell
dotnet test SmithSoftStudios.OpenFontSharp.sln -c Debug
dotnet test SmithSoftStudios.OpenFontSharp.sln -c Release
```

The committed Lato positioning subset is derived from Lato 2.015 (OFL-1.1); the
Source Han CID subset is derived from Source Han Sans JP Regular at the pinned upstream
revision (OFL-1.1). Each fixture directory records its source, generation details and
license. The Noto Emoji COLR v1 and Noto Sans CJK JP cmap format-14 subsets also include their pinned sources, generation
commands and OFL-1.1 licenses. The Source Serif 4 CFF2 and Noto Color Emoji Flags bitmap subsets
likewise document their sources, modifications and licenses. The Reem Kufi Fun COLR v0
fixture documents its source, default instantiation and subset generation; its `gvar`
fixture records its pinned source, generation details and license. The `seac` and EBLC
gaps above are intentional evidence
limitations, not claims of interoperability with unsupported real fonts.
