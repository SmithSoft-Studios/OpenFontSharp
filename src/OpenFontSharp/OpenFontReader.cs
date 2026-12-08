//Apache2, 2017-present, WinterDev
//Apache2, 2014-2016, Samuel Carlsson, WinterDev

using System;
using System.IO;
using OpenFontSharp.AdditionalInfo;
using OpenFontSharp.Tables;
using OpenFontSharp.Tables.AdvancedLayout;
using OpenFontSharp.Tables.BitmapAndSvgFonts;
using OpenFontSharp.Tables.CFF;
using OpenFontSharp.Tables.Others;
using OpenFontSharp.Tables.TrueType;
using OpenFontSharp.Tables.Variations;

namespace OpenFontSharp
{
    /// <summary>Legacy read flags. These values do not restrict the tables loaded.</summary>
    [Flags]
    public enum ReadFlags
    {
        /// <summary>Read the complete font.</summary>
        Full = 0,
        /// <summary>Reserved name-only option; use <see cref="OpenFontReader.ReadPreview"/> for previews.</summary>
        Name = 1,
        /// <summary>Reserved metrics option.</summary>
        Metrics = 1 << 2,
        /// <summary>Reserved advanced layout option.</summary>
        AdvancedLayout = 1 << 3,
        /// <summary>Reserved variation option.</summary>
        Variation = 1 << 4
    }

    /// <summary>Reports a font parsing error.</summary>
    public class OpenFontException : Exception
    {
        /// <summary>Creates a font parsing exception.</summary>
        public OpenFontException() { }
        /// <summary>Creates a font parsing exception with a diagnostic message.</summary>
        /// <param name="msg">The error description.</param>
        public OpenFontException(string msg) : base(msg) { }
    }
    /// <summary>Reports a font format or operation not supported by the reader.</summary>
    public class OpenFontNotSupportedException : Exception
    {
        /// <summary>Creates an unsupported-font exception.</summary>
        public OpenFontNotSupportedException() { }
        /// <summary>Creates an unsupported-font exception with a diagnostic message.</summary>
        /// <param name="msg">The unsupported feature description.</param>
        public OpenFontNotSupportedException(string msg) : base(msg) { }
    }

    static class KnownFontFiles
    {
        public static bool IsTtcf(ushort u1, ushort u2)
        {
            //https://docs.microsoft.com/en-us/typography/opentype/spec/otff#ttc-header
            //check if 1st 4 bytes is ttcf or not  
            return (((u1 >> 8) & 0xff) == (byte)'t') &&
                   (((u1) & 0xff) == (byte)'t') &&
                   (((u2 >> 8) & 0xff) == (byte)'c') &&
                   (((u2) & 0xff) == (byte)'f');
        }
        public static bool IsWoff(ushort u1, ushort u2)
        {
            return (((u1 >> 8) & 0xff) == (byte)'w') && //0x77
                  (((u1) & 0xff) == (byte)'O') && //0x4f 
                  (((u2 >> 8) & 0xff) == (byte)'F') && // 0x46
                  (((u2) & 0xff) == (byte)'F'); //0x46 
        }
        public static bool IsWoff2(ushort u1, ushort u2)
        {
            return (((u1 >> 8) & 0xff) == (byte)'w') &&//0x77
            (((u1) & 0xff) == (byte)'O') &&  //0x4f 
            (((u2 >> 8) & 0xff) == (byte)'F') && //0x46
            (((u2) & 0xff) == (byte)'2'); //0x32 
        }
    }

    /// <summary>Reads font metadata, glyphs, and OpenType tables from seekable binary streams.</summary>
    public class OpenFontReader
    {
        private const uint MaxFontCollectionCount = 1024;

        class FontCollectionHeader
        {
            public ushort majorVersion;
            public ushort minorVersion;
            public uint numFonts;
            public required int[] offsetTables;
            //
            //if version 2
            public uint dsigTag;
            public uint dsigLength;
            public uint dsigOffset;
        }

        static string BuildTtcfName(PreviewFontInfo[] members)
        {
            //THIS IS MY CONVENTION for TrueType collection font name
            //you can change this to fit your need.

            var stbuilder = new System.Text.StringBuilder();
            stbuilder.Append("TTCF: " + members.Length);
            var uniqueNames = new System.Collections.Generic.Dictionary<string, bool>();
            for (uint i = 0; i < members.Length; ++i)
            {
                PreviewFontInfo member = members[i];
                string name = member.Name!;
                if (!uniqueNames.ContainsKey(name))
                {
                    uniqueNames.Add(name, true);
                    stbuilder.Append("," + name);
                }
            }
            return stbuilder.ToString();
        }


        /// <summary>
        /// Reads names, classification, and language coverage without loading glyph outlines.
        /// </summary>
        /// <param name="stream">A readable, seekable font stream. The reader closes it when finished.</param>
        /// <returns>A font or collection preview, or null when a web-font decoder cannot read it.</returns>
        /// <exception cref="InvalidDataException">The font data is truncated, malformed, or missing a required metadata table.</exception>
        /// <exception cref="NotSupportedException">The WOFF2 font is a collection or no Brotli hook is installed.</exception>
        public PreviewFontInfo? ReadPreview(Stream stream)
        {
            try
            {
                //var little = BitConverter.IsLittleEndian;
                using (var input = new ByteOrderSwappingBinaryReader(stream))
                {
                    ushort majorVersion = input.ReadUInt16();
                    ushort minorVersion = input.ReadUInt16();

                    if (KnownFontFiles.IsTtcf(majorVersion, minorVersion))
                    {
                        //this font stream is 'The Font Collection'
                        FontCollectionHeader ttcHeader = ReadTTCHeader(input);
                        PreviewFontInfo[] members = new PreviewFontInfo[ttcHeader.numFonts];
                        for (uint i = 0; i < ttcHeader.numFonts; ++i)
                        {
                            input.BaseStream.Seek(ttcHeader.offsetTables[i], SeekOrigin.Begin);
                            PreviewFontInfo member = members[i] = ReadActualFontPreview(input, false);
                            member.ActualStreamOffset = ttcHeader.offsetTables[i];
                        }
                        return new PreviewFontInfo(BuildTtcfName(members), members);
                    }
                    else if (KnownFontFiles.IsWoff(majorVersion, minorVersion))
                    {
                        //check if we enable woff or not
                        WebFont.WoffReader woffReader = new WebFont.WoffReader();
                        input.BaseStream.Position = 0;
                        return woffReader.ReadPreview(input);
                    }
                    else if (KnownFontFiles.IsWoff2(majorVersion, minorVersion))
                    {
                        return ReadPreview(new MemoryStream(DecodeWoff2(input.BaseStream)));
                    }
                    else
                    {
                        return ReadActualFontPreview(input, true);//skip version data (majorVersion, minorVersion)
                    }
                }
            }
            catch (EndOfStreamException exception)
            {
                throw new InvalidDataException("The font data is truncated.", exception);
            }
        }
        FontCollectionHeader ReadTTCHeader(ByteOrderSwappingBinaryReader input)
        {
            //https://docs.microsoft.com/en-us/typography/opentype/spec/otff#ttc-header
            //TTC Header Version 1.0:
            //Type 	    Name 	        Description
            //TAG 	    ttcTag 	        Font Collection ID string: 'ttcf' (used for fonts with CFF or CFF2 outlines as well as TrueType outlines)
            //uint16 	majorVersion 	Major version of the TTC Header, = 1.
            //uint16 	minorVersion 	Minor version of the TTC Header, = 0.
            //uint32 	numFonts 	    Number of fonts in TTC
            //Offset32 	offsetTable[numFonts] 	Array of offsets to the OffsetTable for each font from the beginning of the file

            //TTC Header Version 2.0:
            //Type 	    Name 	        Description
            //TAG 	    ttcTag 	        Font Collection ID string: 'ttcf'
            //uint16 	majorVersion 	Major version of the TTC Header, = 2.
            //uint16 	minorVersion 	Minor version of the TTC Header, = 0.
            //uint32 	numFonts 	    Number of fonts in TTC
            //Offset32 	offsetTable[numFonts] 	Array of offsets to the OffsetTable for each font from the beginning of the file
            //uint32 	dsigTag 	    Tag indicating that a DSIG table exists, 0x44534947 ('DSIG') (null if no signature)
            //uint32 	dsigLength 	    The length (in bytes) of the DSIG table (null if no signature)
            //uint32 	dsigOffset 	    The offset (in bytes) of the DSIG table from the beginning of the TTC file (null if no signature)

            ushort majorVersion = input.ReadUInt16();
            ushort minorVersion = input.ReadUInt16();
            uint numFonts = input.ReadUInt32();
            if (numFonts == 0 || numFonts > MaxFontCollectionCount ||
                numFonts > (input.BaseStream.Length - input.BaseStream.Position) / sizeof(int))
            {
                throw new InvalidDataException("The font collection count is out of range.");
            }
            int[] offsetTables = new int[numFonts];
            for (uint i = 0; i < numFonts; ++i)
            {
                offsetTables[i] = input.ReadInt32();
            }

            var ttcHeader = new FontCollectionHeader
            {
                majorVersion = majorVersion,
                minorVersion = minorVersion,
                numFonts = numFonts,
                offsetTables = offsetTables
            };
            //
            if (ttcHeader.majorVersion == 2)
            {
                ttcHeader.dsigTag = input.ReadUInt32();
                ttcHeader.dsigLength = input.ReadUInt32();
                ttcHeader.dsigOffset = input.ReadUInt32();

                if (ttcHeader.dsigTag == 0x44534947)
                {
                    //Tag indicating that a DSIG table exists
                    //TODO: goto DSIG add read signature
                }
            }
            return ttcHeader;
        }
        PreviewFontInfo ReadActualFontPreview(ByteOrderSwappingBinaryReader input, bool skipVersionData)
        {
            if (!skipVersionData)
            {
                ushort majorVersion = input.ReadUInt16();
                ushort minorVersion = input.ReadUInt16();
            }

            ushort tableCount = input.ReadUInt16();
            ushort searchRange = input.ReadUInt16();
            ushort entrySelector = input.ReadUInt16();
            ushort rangeShift = input.ReadUInt16();

            var tables = new TableEntryCollection();
            for (int i = 0; i < tableCount; i++)
            {
                tables.AddEntry(new UnreadTableEntry(ReadTableHeader(input)));
            }
            return ReadPreviewFontInfo(tables, input);
        }
        /// <summary>Reads one font, optionally at a collection member's stream offset.</summary>
        /// <param name="stream">A readable, seekable stream. The reader closes it when finished.</param>
        /// <param name="streamStartOffset">The member offset obtained from <see cref="ReadPreview"/>, or zero for a standalone font.</param>
        /// <param name="readFlags">Legacy reserved options; use <see cref="ReadWithOptions"/> to skip optional tables.</param>
        /// <returns>The parsed font, or null for a collection without a member offset or when decoding fails.</returns>
        /// <exception cref="InvalidDataException">The font data is truncated, malformed, or missing a required font table.</exception>
        /// <exception cref="OpenFontNotSupportedException">The outline format is not supported.</exception>
        /// <exception cref="NotSupportedException">The WOFF2 font is a collection or no Brotli hook is installed.</exception>
        public Typeface? Read(Stream stream, int streamStartOffset = 0, ReadFlags readFlags = ReadFlags.Full)
            => ReadCore(stream, streamStartOffset, readFlags, null);

        /// <summary>Reads a typeface with configurable character-map selection, source-byte retention, and optional table groups.</summary>
        /// <param name="stream">A readable, seekable stream. The reader closes it when finished.</param>
        /// <param name="options">Character-map selection, source-byte retention, and optional table groups to skip; required data is always loaded.</param>
        /// <param name="streamStartOffset">The member offset obtained from <see cref="ReadPreview"/>, or zero for a standalone font.</param>
        /// <returns>The parsed font, or null for a collection without a member offset or when decoding fails.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="options"/> contains an unknown table group or character-map mode.</exception>
        /// <exception cref="InvalidDataException">The font data is truncated, malformed, or missing a required font table.</exception>
        /// <exception cref="OpenFontNotSupportedException">The outline format or requested Unicode character map is not supported.</exception>
        /// <exception cref="NotSupportedException">The WOFF2 font is a collection or no Brotli hook is installed.</exception>
        public Typeface? ReadWithOptions(Stream stream, FontReadOptions options, int streamStartOffset = 0)
        {
            ArgumentNullException.ThrowIfNull(options);
            options.Validate();
            return ReadCore(stream, streamStartOffset, ReadFlags.Full, options);
        }

        Typeface? ReadCore(Stream stream, int streamStartOffset, ReadFlags readFlags, FontReadOptions? readOptions)
        {
            Typeface typeface = new Typeface();

            // Subsetting has to copy glyph records verbatim, which the parsed model
            // cannot reproduce. Retention can be disabled for read-only typefaces.
            byte[]? originalData = (readOptions?.RetainOriginalFontData ?? true)
                ? CaptureOriginalBytes(stream, streamStartOffset)
                : null;

            try
            {
                // Only reuse a detached capture from standard streams; other streams can
                // have custom read/copy behavior, and collection captures are extracted.
                byte[]? woff2Source = streamStartOffset == 0 &&
                    (stream.GetType() == typeof(MemoryStream) || stream.GetType() == typeof(FileStream))
                    ? originalData : null;
                if (Read(typeface, null, stream, streamStartOffset, readFlags, readOptions, woff2Source))
                {
                    typeface._originalFontData = originalData;
                    return typeface;
                }
                return null;
            }
            catch (EndOfStreamException exception)
            {
                throw new InvalidDataException("The font data is truncated.", exception);
            }
        }

        private static byte[]? CaptureOriginalBytes(Stream stream, int streamStartOffset)
        {
            if (!stream.CanSeek)
                return null;

            long resumePosition = stream.Position;
            try
            {
                stream.Position = 0;
                byte[] all;
                if (stream.GetType() == typeof(MemoryStream))
                {
                    all = ((MemoryStream)stream).ToArray();
                }
                else
                {
                    long length = -1;
                    try
                    {
                        length = stream.Length;
                    }
                    catch (NotSupportedException)
                    {
                        length = -1;
                    }
                    catch (IOException)
                    {
                        length = -1;
                    }

                    all = length is >= 0 and <= 64 * 1024 * 1024
                        ? CaptureKnownLengthBytes(stream, (int)length)
                        : CopyOriginalBytes(stream);
                }

                if (streamStartOffset <= 0)
                    return all;

                // A font inside a collection: its table offsets are relative to the
                // start of the collection, so the bytes from streamStartOffset onward are
                // not a font on their own. Copy the member out into a standalone font.
                return Subsetting.SfntContainers.ExtractSfntAt(all, streamStartOffset);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return null;
            }
            finally
            {
                stream.Position = resumePosition;
            }
        }

        private static byte[] CaptureKnownLengthBytes(Stream stream, int length)
        {
            byte[] all = new byte[length];
            int count = 0;
            while (count < all.Length)
            {
                int read = stream.Read(all, count, all.Length - count);
                if (read == 0)
                    break;
                count += read;
            }
            if (count != all.Length || stream.ReadByte() != -1)
            {
                stream.Position = 0;
                return CopyOriginalBytes(stream);
            }
            return all;
        }

        private static byte[] CopyOriginalBytes(Stream stream)
        {
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            return buffer.ToArray();
        }

        private static byte[] DecodeWoff2(Stream stream)
        {
            stream.Position = 0;
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            return WebFont.Woff2Converter.ToSfnt(buffer.ToArray());
        }

        internal bool Read(Typeface typeface, RestoreTicket? ticket, Stream stream, int streamStartOffset = 0, ReadFlags readFlags = ReadFlags.Full, FontReadOptions? readOptions = null, byte[]? woff2Source = null)
        {
            readOptions ??= FontReadOptions.Default;
            readOptions.Validate();

            if (streamStartOffset > 0)
            {
                //eg. for ttc
                stream.Seek(streamStartOffset, SeekOrigin.Begin);
            }
            using (var input = new ByteOrderSwappingBinaryReader(stream))
            {
                ushort majorVersion = input.ReadUInt16();
                ushort minorVersion = input.ReadUInt16();

                if (KnownFontFiles.IsTtcf(majorVersion, minorVersion))
                {
                    //this font stream is 'The Font Collection'                    
                    //To read content of ttc=> one must specific the offset
                    //so use read preview first=> you will know that what are inside the ttc.                    
                    return false;
                }
                else if (KnownFontFiles.IsWoff(majorVersion, minorVersion))
                {
                    //check if we enable woff or not
                    WebFont.WoffReader woffReader = new WebFont.WoffReader();
                    input.BaseStream.Position = 0;
                    return woffReader.Read(typeface, input, ticket, readOptions);
                }
                else if (KnownFontFiles.IsWoff2(majorVersion, minorVersion))
                {
                    byte[] sfnt = woff2Source != null
                        ? WebFont.Woff2Converter.ToSfnt(woff2Source)
                        : DecodeWoff2(input.BaseStream);
                    return Read(typeface, ticket, new MemoryStream(sfnt), 0, readFlags, readOptions);
                }
                //-----------------------------------------------------------------


                ushort tableCount = input.ReadUInt16();
                ushort searchRange = input.ReadUInt16();
                ushort entrySelector = input.ReadUInt16();
                ushort rangeShift = input.ReadUInt16();
                //------------------------------------------------------------------ 
                var tables = new TableEntryCollection();
                for (int i = 0; i < tableCount; i++)
                {
                    tables.AddEntry(new UnreadTableEntry(ReadTableHeader(input)));
                }
                //------------------------------------------------------------------ 

                return ReadTableEntryCollection(typeface, ticket, tables, input, readOptions);
            }
        }


        readonly struct EntriesReaderHelper
        {
            //a simple helper class
            readonly TableEntryCollection _tables;
            readonly BinaryReader _input;
            public EntriesReaderHelper(TableEntryCollection tables, BinaryReader input)
            {
                _tables = tables;
                _input = input;
            }
            /// <summary>
            /// Reads a table if it exists.
            /// </summary>
            /// <typeparam name="T">The expected table type.</typeparam>
            /// <param name="resultTable">The table instance to populate.</param>
            /// <returns>The loaded table, or null when absent.</returns>
            public T? Read<T>(T resultTable) where T : TableEntry
            {
                if (_tables.TryGetTable(resultTable.Name, out TableEntry? found))
                {
                    //found table name
                    //check if we have read this table or not
                    if (found is UnreadTableEntry unreadTableEntry)
                    {
                        //set header before actal read 
                        resultTable.Header = found.Header;
                        if (unreadTableEntry.HasCustomContentReader)
                        {
                            resultTable = unreadTableEntry.CreateTableEntry(_input, resultTable);
                        }
                        else
                        {
                            resultTable.LoadDataFrom(_input);
                        }
                        //then replace
                        _tables.ReplaceTable(resultTable);
                        return resultTable;
                    }
                    else
                    {
#if DEBUG
                        System.Diagnostics.Debug.WriteLine("this table is already loaded");
                        if (!(found is T))
                        {
                            throw new OpenFontNotSupportedException();
                        }
#endif
                        return found as T;
                    }
                }
                //not found
                return null;
            }

            public T ReadRequired<T>(T resultTable) where T : TableEntry =>
                Read(resultTable) ?? throw new InvalidDataException($"Required font table '{resultTable.Name}' is missing.");
        }


        internal PreviewFontInfo ReadPreviewFontInfo(TableEntryCollection tables, BinaryReader input)
        {
            var rd = new EntriesReaderHelper(tables, input);

            NameEntry nameEntry = rd.ReadRequired(new NameEntry());
            OS2Table os2Table = rd.ReadRequired(new OS2Table());
            //for preview, read ONLY  script list from gsub and gpos (set OnlyScriptList).
            Meta? metaTable = rd.Read(new Meta());

            GSUB? gsub = rd.Read(new GSUB() { OnlyScriptList = true });
            GPOS? gpos = rd.Read(new GPOS() { OnlyScriptList = true });
            Cmap? cmap = rd.Read(new Cmap());
            //gsub and gpos contains actual script_list that are in the typeface

            Languages langs = new Languages();
            langs.Update(os2Table, metaTable, cmap, gsub, gpos);

            return new PreviewFontInfo(
              nameEntry,
              os2Table,
              langs);
        }

        bool ReadTableEntryCollectionOnRestoreMode(Typeface typeface, RestoreTicket ticket, TableEntryCollection tables, BinaryReader input)
        {
            //RESTORE MODE
            //check header matches

            if (!typeface.IsTrimmed() ||
                !typeface.CompareOriginalHeadersWithNewlyLoadOne(tables.CloneTableHeaders()))
            {
                return false;
            }


            var rd = new EntriesReaderHelper(tables, input);
            //PART 1: basic information
            //..
            //------------------------------------
            //PART 2: glyphs detail 
            //2.1 True type font
            GlyphLocations? glyphLocations = ticket.HasTtf ? rd.ReadRequired(new GlyphLocations(typeface.MaxProfile.GlyphCount, typeface.Head.WideGlyphLocations)) : null;
            VerticalMetrics? restoredVerticalMetrics = null;
            if (ticket.HasTtf && typeface._alignCompositePoints && !typeface.WasTableSkipped(VerticalHeader._N))
            {
                VerticalHeader? restoredVerticalHeader = rd.Read(new VerticalHeader());
                if (restoredVerticalHeader != null && !typeface.WasTableSkipped(VerticalMetrics._N))
                    restoredVerticalMetrics = rd.Read(new VerticalMetrics(restoredVerticalHeader.NumOfLongVerMetrics, typeface.MaxProfile.GlyphCount));
            }
            Glyf? glyf = ticket.HasTtf ? rd.ReadRequired(new Glyf(glyphLocations!, typeface._alignCompositePoints,
                typeface.CompositeHorizontalMetrics, restoredVerticalMetrics,
                typeface._useHalfAdvanceWidthForVerticalPhantomX)) : null;

            typeface.GaspTable = ticket.GaspTable ? rd.Read(new Gasp()) : null;

            typeface.SetColorAndPalTable(
                ticket.COLRTable ? rd.Read(new COLR()) : null,
                ticket.CPALTable ? rd.Read(new CPAL()) : null);


            //2.2 Cff font             
            CFFTable? cff = ticket.HasCff ? rd.Read(new CFFTable()) ?? rd.Read(new CFF2Table()) : null;

            bool isPostScriptOutline = false;
            bool isBitmapFont = false;

            if (glyf == null)
            {
                //check if this is cff table ?
                if (cff == null)
                {
                    //check  cbdt/cblc ?
                    if (ticket.HasBitmapSource)
                    {
                        // Reload the data table matching the retained bitmap locations.
                        CBDT cbdt = typeface._bitmapFontGlyphSource!.IsMonochrome
                            ? rd.Read(new EBDT()) ?? throw new InvalidDataException("EBLC requires an EBDT table.")
                            : rd.Read(new CBDT()) ?? throw new InvalidDataException("CBLC requires a CBDT table.");
                        typeface._bitmapFontGlyphSource!.LoadCBDT(cbdt);
                        typeface._bitmapFontGlyphSource.BuildGlyphList();
                        //just clone existing glyph 
                        isBitmapFont = true;
                    }
                    else
                    {
                        //?
                        throw new OpenFontNotSupportedException();
                    }
                }
                else
                {
                    isPostScriptOutline = true;
                    typeface.SetCffFontSet(cff.Cff1FontSet);
                }
            }
            else
            {
                typeface.SetTtfGlyphs(glyf.Glyphs);
            }

            if (!isPostScriptOutline && !isBitmapFont)
            {
                //for true-type font outline
                FpgmTable? fpgmTable = ticket.FpgmProgramBuffer ? rd.Read(new FpgmTable()) : null;
                //control values table
                CvtTable? cvtTable = ticket.ControlValues ? rd.Read(new CvtTable()) : null;
                PrepTable? propProgramTable = ticket.PrepProgramBuffer ? rd.Read(new PrepTable()) : null;

                typeface.ControlValues = cvtTable?._controlValues;
                typeface.FpgmProgramBuffer = fpgmTable?._programBuffer;
                typeface.PrepProgramBuffer = propProgramTable?._programBuffer;
            }

            if (ticket.HasSvg)
            {
                typeface.SetSvgTable(rd.Read(new SvgTable()));
            }


#if DEBUG
            //test
            //int found = typeface.GetGlyphIndexByName("Uacute");
            if (typeface.IsCffFont)
            {
                //optional???
                typeface.UpdateAllCffGlyphBounds();
            }
#endif
            typeface._typefaceTrimMode = TrimMode.Restored;
            return true;
        }
        static void RecordSkippedTables(Typeface typeface, TableEntryCollection tables, FontReadOptions options)
        {
            if (options.SkipTableGroups == FontTableGroups.None)
            {
                typeface.SetSkippedTableTags(Array.Empty<string>());
                return;
            }

            var skipped = new System.Collections.Generic.List<string>();
            AddSkippedTableTags(skipped, tables, options, FontTableGroups.AdvancedLayout,
                GDEF._N, GSUB._N, GPOS._N, BASE._N, JSTF._N);
            AddSkippedTableTags(skipped, tables, options, FontTableGroups.Variation,
                STAT._N, FVar._N, GVar._N, CVar._N, HVar._N, MVar._N, AVar._N);
            AddSkippedTableTags(skipped, tables, options, FontTableGroups.Color, COLR._N, CPAL._N);
            AddSkippedTableTags(skipped, tables, options, FontTableGroups.Svg, SvgTable._N);
            AddSkippedTableTags(skipped, tables, options, FontTableGroups.Math, MathTable._N);
            AddSkippedTableTags(skipped, tables, options, FontTableGroups.Hinting,
                Gasp._N, FpgmTable._N, CvtTable._N, PrepTable._N);
            AddSkippedTableTags(skipped, tables, options, FontTableGroups.VerticalMetrics,
                VerticalHeader._N, VerticalMetrics._N, VerticalDeviceMetrics._N);
            typeface.SetSkippedTableTags(skipped.ToArray());
        }

        static void AddSkippedTableTags(
            System.Collections.Generic.List<string> skipped,
            TableEntryCollection tables,
            FontReadOptions options,
            FontTableGroups group,
            params string[] tags)
        {
            if ((options.SkipTableGroups & group) == 0)
                return;
            foreach (string tag in tags)
            {
                if (tables.TryGetTable(tag, out _))
                    skipped.Add(tag);
            }
        }

        internal bool ReadTableEntryCollection(Typeface typeface, RestoreTicket? ticket, TableEntryCollection tables, BinaryReader input, FontReadOptions? readOptions = null)
        {
            if (ticket != null)
            {
                return ReadTableEntryCollectionOnRestoreMode(typeface, ticket, tables, input);
            }
            readOptions ??= FontReadOptions.Default;
            readOptions.Validate();

            typeface.SetTableEntryCollection(tables.CloneTableHeaders());
            RecordSkippedTables(typeface, tables, readOptions);

            var rd = new EntriesReaderHelper(tables, input);
            //PART 1: basic information
            OS2Table os2Table = rd.ReadRequired(new OS2Table());
            Meta? meta = rd.Read(new Meta());
            NameEntry? nameEntry = rd.Read(new NameEntry());
            Head head = rd.ReadRequired(new Head());
            MaxProfile maxProfile = rd.ReadRequired(new MaxProfile());
            if (maxProfile.GlyphCount == 0)
                throw new InvalidDataException("maxp.numGlyphs must be greater than zero.");
            HorizontalHeader horizontalHeader = rd.ReadRequired(new HorizontalHeader());
            HorizontalMetrics? horizontalMetrics = rd.Read(new HorizontalMetrics(horizontalHeader.NumberOfHMetrics,
                maxProfile.GlyphCount, readOptions.AlignCompositePoints));
            VerticalHeader? vhea = null;
            VerticalMetrics? verticalMetrics = null;
            if ((readOptions.SkipTableGroups & FontTableGroups.VerticalMetrics) == 0)
            {
                vhea = rd.Read(new VerticalHeader());
                if (vhea != null)
                {
                    verticalMetrics = rd.Read(new VerticalMetrics(vhea.NumOfLongVerMetrics,
                        readOptions.AlignCompositePoints ? maxProfile.GlyphCount : (ushort)0));
                }
            }

            OS2FsSelection os2Select = new OS2FsSelection(os2Table.fsSelection);
            typeface._useTypographicMertic = os2Select.USE_TYPO_METRICS;

            Cmap cmaps = rd.ReadRequired(new Cmap());
            if (readOptions.CharacterMapMode == CharacterMapMode.Unicode)
                cmaps.SelectUnicodeMap();
            if ((readOptions.SkipTableGroups & FontTableGroups.VerticalMetrics) == 0)
                _ = rd.Read(new VerticalDeviceMetrics());
            Kern? kern = rd.Read(new Kern());
            //------------------------------------
            //PART 2: glyphs detail 
            //2.1 True type font

            GlyphLocations? glyphLocations = rd.Read(new GlyphLocations(maxProfile.GlyphCount, head.WideGlyphLocations));
            Glyf? glyf = rd.Read(new Glyf(glyphLocations!, readOptions.AlignCompositePoints, horizontalMetrics,
                verticalMetrics, readOptions.UseHalfAdvanceWidthForVerticalPhantomX));
            typeface._alignCompositePoints = readOptions.AlignCompositePoints;
            typeface._useHalfAdvanceWidthForVerticalPhantomX = readOptions.UseHalfAdvanceWidthForVerticalPhantomX;
            Gasp? gaspTable = (readOptions.SkipTableGroups & FontTableGroups.Hinting) == 0 ? rd.Read(new Gasp()) : null;
            COLR? colr = (readOptions.SkipTableGroups & FontTableGroups.Color) == 0 ? rd.Read(new COLR()) : null;
            CPAL? cpal = (readOptions.SkipTableGroups & FontTableGroups.Color) == 0 ? rd.Read(new CPAL()) : null;

            //2.2 Cff font
            PostTable? postTable = rd.Read(new PostTable());
            CFFTable? cff = rd.Read(new CFFTable()) ?? rd.Read(new CFF2Table());

            //additional math table (if available)
            MathTable? mathtable = (readOptions.SkipTableGroups & FontTableGroups.Math) == 0 ? rd.Read(new MathTable()) : null;
            //------------------------------------

            //PART 3: advanced typography             
            GDEF? gdef = null;
            GSUB? gsub = null;
            GPOS? gpos = null;
            BASE? baseTable = null;
            if ((readOptions.SkipTableGroups & FontTableGroups.AdvancedLayout) == 0)
            {
                gdef = rd.Read(new GDEF());
                gsub = rd.Read(new GSUB());
                gpos = rd.Read(new GPOS());
                baseTable = rd.Read(new BASE());
                _ = rd.Read(new JSTF());
            }

            if ((readOptions.SkipTableGroups & FontTableGroups.Variation) == 0)
            {
                STAT? stat = rd.Read(new STAT());
                if (stat != null)
                {
                    //variable font
                    FVar? fvar = rd.Read(new FVar());
                    if (fvar != null)
                    {
                        _ = rd.Read(new GVar());
                        _ = rd.Read(new CVar());
                        _ = rd.Read(new HVar());
                        _ = rd.Read(new MVar());
                        _ = rd.Read(new AVar());
                    }
                }
            }

            bool isPostScriptOutline = false;
            bool isBitmapFont = false;

            typeface.SetBasicTypefaceTables(os2Table, nameEntry, head, horizontalMetrics);
            if (glyf == null)
            {
                //check if this is cff table ?
                if (cff == null)
                {
                    //check  cbdt/cblc ?
                    CBLC? cblcTable = rd.Read(new CBLC());
                    if (cblcTable != null)
                    {
                        CBDT cbdtTable = rd.Read(new CBDT()) ??
                            throw new InvalidDataException("CBLC requires a CBDT table.");
                        //read cbdt 
                        //bitmap font

                        BitmapFontGlyphSource bmpFontGlyphSrc = new BitmapFontGlyphSource(cblcTable);
                        bmpFontGlyphSrc.LoadCBDT(cbdtTable);
                        Glyph[] glyphs = bmpFontGlyphSrc.BuildGlyphList(maxProfile.GlyphCount);
                        typeface.SetBitmapGlyphs(glyphs, bmpFontGlyphSrc);
                        isBitmapFont = true;
                    }
                    else
                    {
                        EBLC? fontBmpTable = rd.Read(new EBLC());
                        if (fontBmpTable == null)
                            throw new OpenFontNotSupportedException("The font has no supported outline or bitmap location table.");
                        EBDT bitmapData = rd.Read(new EBDT()) ??
                            throw new InvalidDataException("EBLC requires an EBDT table.");
                        var bitmapSource = new BitmapFontGlyphSource(fontBmpTable);
                        bitmapSource.LoadCBDT(bitmapData);
                        typeface.SetBitmapGlyphs(bitmapSource.BuildGlyphList(maxProfile.GlyphCount), bitmapSource);
                        isBitmapFont = true;
                    }
                }
                else
                {
                    isPostScriptOutline = true;
                    typeface.SetCffFontSet(cff.Cff1FontSet);
                }
            }
            else
            {
                typeface.SetTtfGlyphs(glyf.Glyphs);
            }

            //----------------------------
            typeface.CmapTable = cmaps;
            typeface.KernTable = kern;
            typeface.MaxProfile = maxProfile;
            typeface.HheaTable = horizontalHeader;
            //----------------------------
            typeface.GaspTable = gaspTable;

            if (!isPostScriptOutline && !isBitmapFont)
            {
                //for true-type font outline
                if ((readOptions.SkipTableGroups & FontTableGroups.Hinting) == 0)
                {
                    FpgmTable? fpgmTable = rd.Read(new FpgmTable());
                    //control values table
                    CvtTable? cvtTable = rd.Read(new CvtTable());
                    PrepTable? propProgramTable = rd.Read(new PrepTable());

                    typeface.ControlValues = cvtTable?._controlValues;
                    typeface.FpgmProgramBuffer = fpgmTable?._programBuffer;
                    typeface.PrepProgramBuffer = propProgramTable?._programBuffer;
                }
            }

            //-------------------------
            typeface.LoadOpenFontLayoutInfo(
                gdef,
                gsub,
                gpos,
                baseTable,
                colr,
                cpal);
            //------------

            typeface.SetSvgTable((readOptions.SkipTableGroups & FontTableGroups.Svg) == 0 ? rd.Read(new SvgTable()) : null);
            typeface.PostTable = postTable;

            if (mathtable != null)
            {
                MathGlyphLoader.LoadMathGlyph(typeface, mathtable);
            }
#if DEBUG
            //test
            //int found = typeface.GetGlyphIndexByName("Uacute");
            if (typeface.IsCffFont)
            {
                //optional
                typeface.UpdateAllCffGlyphBounds();
            }
#endif
            typeface.UpdateLangs(meta);
            typeface.UpdateFrequentlyUsedValues();
            return true;
        }

        static TableHeader ReadTableHeader(BinaryReader input)
        {
            return new TableHeader(
                input.ReadUInt32(),
                input.ReadUInt32(),
                input.ReadUInt32(),
                input.ReadUInt32());
        }
    }

}
