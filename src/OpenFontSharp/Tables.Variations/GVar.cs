//MIT, 2019-present, WinterDev

namespace OpenFontSharp.Tables.Variations
{
    //https://docs.microsoft.com/en-us/typography/opentype/spec/gvar


    class GlyphVariableData
    {
        public List<ushort>? _sharedPoints;
        TupleVariationHeader[]? _parsedTupleHeaders;
        public TupleVariationHeader[] tupleHeaders
        {
            get => _parsedTupleHeaders ?? throw new NullReferenceException("The glyph variation tuple headers have not been parsed.");
            set => _parsedTupleHeaders = value;
        }

    }
    class GVar : TableEntry
    {
        public const string _N = "gvar";
        public override string Name => _N;

        public ushort axisCount;
        TupleRecord[]? _parsedSharedTuples;
        internal TupleRecord[] _sharedTuples
        {
            get => _parsedSharedTuples ?? throw new NullReferenceException("The gvar shared tuples have not been parsed.");
            set => _parsedSharedTuples = value;
        }

        GlyphVariableData[]? _parsedGlyphVariations;
        internal GlyphVariableData[] _glyphVarDataArr
        {
            get => _parsedGlyphVariations ?? throw new NullReferenceException("The gvar glyph variation data has not been parsed.");
            set => _parsedGlyphVariations = value;
        }

        public GVar()
        {

        }
        //
        protected override void ReadContentFrom(BinaryReader reader)
        {
            //'gvar' header

            //The glyph variations table header format is as follows:

            //'gvar' header:
            //Type              Name                Description
            //uint16            majorVersion        Major version number of the glyph variations table — set to 1.
            //uint16            minorVersion        Minor version number of the glyph variations table — set to 0.
            //uint16            axisCount           The number of variation axes for this font.
            //                                      This must be the same number as axisCount in the 'fvar' table.
            //uint16            sharedTupleCount    The number of shared tuple records.
            //                                      Shared tuple records can be referenced within glyph variation data tables for multiple glyphs,
            //                                      as opposed to other tuple records stored directly within a glyph variation data table.
            //Offset32          sharedTuplesOffset  Offset from the start of this table to the shared tuple records.
            //uint16            glyphCount          The number of glyphs in this font.This must match the number of glyphs stored elsewhere in the font.
            //uint16            flags               Bit-field that gives the format of the offset array that follows.
            //                                      If bit 0 is clear, the offsets are uint16; 
            //                                      if bit 0 is set, the offsets are uint32.
            //Offset32          glyphVariationDataArrayOffset   Offset from the start of this table to the array of GlyphVariationData tables.
            //
            //Offset16-
            //-or- Offset32     glyphVariationDataOffsets[glyphCount + 1] Offsets from the start of the GlyphVariationData array to each GlyphVariationData table.
            //     
            //-------------


            long beginAt = reader.BaseStream.Position;

            long tableEnd = beginAt + TableLength;
            RequireRange(beginAt, 20, tableEnd);
            ushort majorVersion = reader.ReadUInt16();
            ushort minorVersion = reader.ReadUInt16();
            if (majorVersion != 1 || minorVersion != 0)
                throw new InvalidDataException("Unsupported gvar table version.");

            axisCount = reader.ReadUInt16(); //This must be the same number as axisCount in the 'fvar' table

            ushort sharedTupleCount = reader.ReadUInt16();
            uint sharedTuplesOffset = reader.ReadUInt32();
            ushort glyphCount = reader.ReadUInt16();
            ushort flags = reader.ReadUInt16();
            uint glyphVariationDataArrayOffset = reader.ReadUInt32();
            if ((flags & ~1) != 0)
                throw new InvalidDataException("Invalid gvar offset format flags.");

            int offsetCount = glyphCount + 1;
            long offsetArrayStart = reader.BaseStream.Position;
            ulong offsetArrayLength = (ulong)offsetCount * ((flags & 1) == 0 ? 2UL : 4UL);
            RequireRange(offsetArrayStart, offsetArrayLength, tableEnd);
            uint[] glyphVariationDataOffsets;
            if ((flags & 0x1) == 0)
            {
                //bit 0 is clear-> use Offset16
                glyphVariationDataOffsets = reader.ReadUInt16ArrayAsUInt32Array(offsetCount);
                //
                //***If the short format (Offset16) is used for offsets, 
                //the value stored is the offset divided by 2.
                //Hence, the actual offset for the location of the GlyphVariationData table within the font 
                //will be the value stored in the offsets array multiplied by 2.

                for (int i = 0; i < glyphVariationDataOffsets.Length; ++i)
                {
                    glyphVariationDataOffsets[i] *= 2;
                }
            }
            else
            {
                //Offset32
                glyphVariationDataOffsets = reader.ReadUInt32Array(offsetCount);
            }

            ulong offsetArrayEnd = (ulong)(reader.BaseStream.Position - beginAt);
            if (glyphVariationDataArrayOffset < offsetArrayEnd ||
                glyphVariationDataArrayOffset > TableLength)
                throw new InvalidDataException("Invalid gvar glyph variation data offset.");
            ulong sharedTupleEnd = sharedTuplesOffset;
            if (sharedTupleCount != 0)
            {
                ulong sharedTupleLength = (ulong)sharedTupleCount * axisCount * 2;
                sharedTupleEnd += sharedTupleLength;
                if (sharedTuplesOffset < offsetArrayEnd ||
                    sharedTupleEnd > glyphVariationDataArrayOffset)
                    throw new InvalidDataException("Invalid gvar shared tuple range.");
                reader.BaseStream.Position = beginAt + sharedTuplesOffset;
                ReadSharedTupleArray(reader, sharedTupleCount);
            }
            else
                _sharedTuples = Array.Empty<TupleRecord>();

            if (glyphVariationDataOffsets[0] != 0)
                throw new InvalidDataException("The first gvar glyph variation offset must be zero.");
            uint previousOffset = 0;
            ulong variationDataLength = TableLength - glyphVariationDataArrayOffset;
            for (int i = 0; i < glyphVariationDataOffsets.Length; i++)
            {
                uint offset = glyphVariationDataOffsets[i];
                if (offset < previousOffset || offset > variationDataLength)
                    throw new InvalidDataException("Invalid gvar glyph variation offsets.");
                previousOffset = offset;
            }

            long glyphVariableData_startAt = beginAt + glyphVariationDataArrayOffset;
            _glyphVarDataArr = new GlyphVariableData[glyphCount];
            for (int i = 0; i < glyphCount; ++i)
            {
                uint start = glyphVariationDataOffsets[i];
                uint end = glyphVariationDataOffsets[i + 1];
                if (start == end)
                {
                    _glyphVarDataArr[i] = new GlyphVariableData
                    {
                        tupleHeaders = Array.Empty<TupleVariationHeader>()
                    };
                    continue;
                }

                using var glyphStream = new BoundedStream(
                    reader.BaseStream, glyphVariableData_startAt + start, end - start);
                using var glyphReader = new ByteOrderSwappingBinaryReader(glyphStream);
                _glyphVarDataArr[i] = ReadGlyphVariationData(glyphReader);
            }
        }

        private static void RequireRange(long start, ulong length, long end)
        {
            if (start < 0 || start > end || length > (ulong)(end - start))
                throw new InvalidDataException("A gvar data range is outside its table.");
        }

        private sealed class BoundedStream(Stream source, long start, long length) : Stream
        {
            private long _position;

            public override bool CanRead => source.CanRead;
            public override bool CanSeek => source.CanSeek;
            public override bool CanWrite => false;
            public override long Length => length;
            public override long Position
            {
                get => _position;
                set
                {
                    if (value < 0 || value > length)
                        throw new InvalidDataException("A gvar glyph variation read exceeded its declared range.");
                    _position = value;
                }
            }

            public override int Read(byte[] buffer, int offset, int count) =>
                Read(buffer.AsSpan(offset, count));

            public override int Read(Span<byte> buffer)
            {
                int count = (int)Math.Min(buffer.Length, length - _position);
                if (count == 0) return 0;
                source.Position = start + _position;
                int read = source.Read(buffer[..count]);
                _position += read;
                return read;
            }

            public override int ReadByte()
            {
                if (_position >= length) return -1;
                source.Position = start + _position;
                int value = source.ReadByte();
                if (value >= 0) _position++;
                return value;
            }

            public override long Seek(long offset, SeekOrigin origin)
            {
                long position = origin switch
                {
                    SeekOrigin.Begin => offset,
                    SeekOrigin.Current => _position + offset,
                    SeekOrigin.End => length + offset,
                    _ => throw new ArgumentOutOfRangeException(nameof(origin))
                };
                Position = position;
                return position;
            }

            public override void Flush() { }
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
        void ReadSharedTupleArray(BinaryReader reader, ushort sharedTupleCount)
        {
            //-------------
            //Shared tuples array
            //-------------
            //The shared tuples array provides a set of variation-space positions
            //that can be referenced by variation data for any glyph. 
            //The shared tuples array follows the GlyphVariationData offsets array
            //at the end of the 'gvar' header.
            //This data is simply an array of tuple records, each representing a position in the font’s variation space.

            //Shared tuples array:
            //Type            Name                            Description
            //TupleRecord     sharedTuples[sharedTupleCount]  Array of tuple records shared across all glyph variation data tables.

            //Tuple records that are in the shared array or
            //that are contained directly within a given glyph variation data table 
            //use 2.14 values to represent normalized coordinate values.
            //See the Common Table Formats chapter for details.

            //

            //Tuple Records
            //https://docs.microsoft.com/en-us/typography/opentype/spec/otvarcommonformats
            //The tuple variation store formats make reference to regions within the font’s variation space using tuple records. 
            //These references identify positions in terms of normalized coordinates, which use F2DOT14 values.
            //Tuple record(F2DOT14):
            //Type Name    Description
            //F2DOT14     coordinates[axisCount]  Coordinate array specifying a position within the font’s variation space.
            //                                    The number of elements must match the axisCount specified in the 'fvar' table.


            TupleRecord[] tupleRecords = new TupleRecord[sharedTupleCount];
            for (int t = 0; t < sharedTupleCount; ++t)
            {
                tupleRecords[t] = TupleRecord.ReadTupleRecord(reader, axisCount);
            }

            _sharedTuples = tupleRecords;
        }


        static void ReadPackedPoints(BinaryReader reader, List<ushort> packPoints, long end)
        {
            byte b0 = ReadByte(reader, end);
            if (b0 == 0)
            {
                //If the first byte is 0, then a second count byte is not used. 
                //This value has a special meaning: the tuple variation data provides deltas for all glyph points (including the “phantom” points), or for all CVTs.

            }
            else if (b0 > 0 && b0 <= 127)
            {
                //If the first byte is non-zero and the high bit is clear (value is 1 to 127), 
                //then a second count byte is not used. 
                //The point count is equal to the value of the first byte. 
                ReadPackedPoints(reader, b0, packPoints, end);
            }
            else
            {
                //If the high bit of the first byte is set, then a second byte is used.
                //The count is read from interpreting the two bytes as a big-endian uint16 value with the high-order bit masked out.  

                //Thus, if the count fits in 7 bits, it is stored in a single byte, with the value 0 having a special interpretation.
                //If the count does not fit in 7 bits, then the count is stored in the first two bytes with the high bit of the first byte set as a flag 
                //that is not part of the count — the count uses 15 bits.

                byte b1 = ReadByte(reader, end);
                ReadPackedPoints(reader, ((b0 & 0x7F) << 8) | b1, packPoints, end);
            }
        }
        static void ReadPackedPoints(BinaryReader reader, int point_count, List<ushort> packPoints, long end)
        {

            int point_read = 0;
            //for (int n = 0; n < point_count ; ++n)
            while (point_read < point_count)
            {
                //Point number data runs follow after the count.

                //Each data run begins with a control byte that specifies the number of point numbers defined in the run,
                //and a flag bit indicating the format of the run data. 
                //The control byte’s high bit specifies whether the run is represented in 8-bit or 16-bit values. 
                //The low 7 bits specify the number of elements in the run minus 1.
                //The format of the control byte is as follows:

                byte controlByte = ReadByte(reader, end);

                //Mask 	Name 	                Description
                //0x80 	POINTS_ARE_WORDS 	    Flag indicating the data type used for point numbers in this run.
                //                              If set, the point numbers are stored as unsigned 16-bit values (uint16); 
                //                              if clear, the point numbers are stored as unsigned bytes (uint8).
                //0x7F 	POINT_RUN_COUNT_MASK 	Mask for the low 7 bits of the control byte to give the number of point number elements, minus 1.


                int point_run_count = (controlByte & 0x7F) + 1;
                //In the first point run, the first point number is represented directly (that is, as a difference from zero). 
                //Each subsequent point number in that run is stored as the difference between it and the previous point number. 
                //In subsequent runs, all elements, including the first, represent a difference from the last point number.

                if (((controlByte & 0x80) == 0x80)) //point_are_uint16
                {
                    for (int i = 0; i < point_run_count; ++i)
                    {
                        point_read++;
                        packPoints.Add(ReadUInt16(reader, end));
                    }
                }
                else
                {
                    for (int i = 0; i < point_run_count; ++i)
                    {
                        point_read++;
                        packPoints.Add(ReadByte(reader, end));
                    }
                }
            }
        }

        GlyphVariableData ReadGlyphVariationData(BinaryReader reader)
        {
            //https://docs.microsoft.com/en-gb/typography/opentype/spec/otvarcommonformats#tuple-records
            //------------
            //The glyphVariationData table array
            //The glyphVariationData table array follows the 'gvar' header and shared tuples array.
            //Each glyphVariationData table describes the variation data for a single glyph in the font.

            //GlyphVariationData header:
            //Type                  Name                    Description
            //uint16                tupleVariationCount     A packed field.
            //                                              The high 4 bits are flags, 
            //                                              and the low 12 bits are the number of tuple variation tables for this glyph.
            //                                              The number of tuple variation tables can be any number between 1 and 4095.
            //Offset16              dataOffset              Offset from the start of the GlyphVariationData table to the serialized data
            //TupleVariationHeader  tupleVariationHeaders[tupleCount]   Array of tuple variation headers.

            GlyphVariableData glyphVarData = new GlyphVariableData();

            long beginAt = reader.BaseStream.Position;
            long glyphDataEnd = reader.BaseStream.Length;
            if (glyphDataEnd < 4)
                throw new InvalidDataException("A gvar glyph variation record is truncated.");
            ushort tupleVariationCount = reader.ReadUInt16();
            ushort dataOffset = reader.ReadUInt16();


            //The tupleVariationCount field contains a packed value that includes flags and the number of 
            //logical tuple variation tables — which is also the number of physical tuple variation headers.
            //The format of the tupleVariationCount value is as follows:
            //Table 4
            //Mask 	    Name 	            Description
            //0x8000 	SHARED_POINT_NUMBERS 	Flag indicating that some or all tuple variation tables reference a shared set of “point” numbers.
            //                                  These shared numbers are represented as packed point number data at the start of the serialized data.***
            //0x7000 	Reserved 	        Reserved for future use — set to 0.
            //0x0FFF 	COUNT_MASK 	        Mask for the low bits to give the number of tuple variation tables.            


            if ((tupleVariationCount & 0x7000) != 0)
                throw new InvalidDataException("Reserved gvar tuple variation flags are set.");
            int tupleCount = tupleVariationCount & 0xFFF;//low 12 bits are the number of tuple variation tables for this glyph
            if (tupleCount > (glyphDataEnd - 4) / 4)
                throw new InvalidDataException("The gvar tuple headers exceed their glyph record.");

            TupleVariationHeader[] tupleHaders = new TupleVariationHeader[tupleCount];
            glyphVarData.tupleHeaders = tupleHaders;

            for (int i = 0; i < tupleCount; ++i)
            {
                tupleHaders[i] = TupleVariationHeader.Read(reader, axisCount);
            }

            //read glyph serialized data (https://docs.microsoft.com/en-gb/typography/opentype/spec/otvarcommonformats#serialized-data)

            long tupleHeadersEnd = reader.BaseStream.Position;
            if (dataOffset < tupleHeadersEnd - beginAt || dataOffset > glyphDataEnd)
                throw new InvalidDataException("Invalid gvar serialized data offset.");
            reader.BaseStream.Position = beginAt + dataOffset;
            //
            //If the sharedPointNumbers flag is set,
            //then the serialized data following the header begins with packed “point” number data. 

            //In the context of a GlyphVariationData table within the 'gvar' table, 
            //these identify outline point numbers for which deltas are explicitly provided.
            //In the context of the 'cvar' table, these are interpreted as CVT indices rather than point indices. 
            //The format of packed point number data is described below.
            //....

            int flags = tupleVariationCount >> 12;//The high 4 bits are flags, 
            if ((flags & 0x8) == 0x8)//check the flags has SHARED_POINT_NUMBERS or not
            {

                //The serialized data block begins with shared “point” number data, 
                //followed by the variation data for the tuple variation tables.
                //The shared point number data is optional:
                //it is present if the corresponding flag is set in the tupleVariationCount field of the header.
                //If present, the shared number data is represented as packed point numbers, described below.

                //https://docs.microsoft.com/en-gb/typography/opentype/spec/otvarcommonformats#packed-point-numbers

                //...
                //Packed point numbers are stored as a count followed by one or more runs of point number data.

                //The count may be stored in one or two bytes.
                //After reading the first byte, the need for a second byte can be determined. 
                //The count bytes are processed as follows: 

                glyphVarData._sharedPoints = new List<ushort>();
                ReadPackedPoints(reader, glyphVarData._sharedPoints, glyphDataEnd);
            }

            for (int i = 0; i < tupleCount; ++i)
            {
                TupleVariationHeader header = tupleHaders[i];

                ushort dataSize = header.variableDataSize;
                long expect_endAt = reader.BaseStream.Position + dataSize;
                if (expect_endAt > glyphDataEnd)
                    throw new InvalidDataException("The gvar tuple data exceeds its glyph record.");
                //The variationDataSize value indicates the size of serialized data for the given tuple variation table that is contained in the serialized data. 
                //It does not include the size of the TupleVariationHeader.

                if ((header.flags & ((int)TupleIndexFormat.PRIVATE_POINT_NUMBERS >> 12)) == ((int)TupleIndexFormat.PRIVATE_POINT_NUMBERS) >> 12)
                {
                    List<ushort> privatePoints = new List<ushort>();
                    ReadPackedPoints(reader, privatePoints, expect_endAt);
                    header.PrivatePoints = privatePoints.ToArray();
                }
                else if (header.flags != 0)
                {

                }

                //Packed Deltas
                //Packed deltas are stored as a series of runs. Each delta run consists of a control byte followed by the actual delta values of that run.
                //The control byte is a packed value with flags in the high two bits and a count in the low six bits.
                //The flags specify the data size of the delta values in the run. The format of the control byte is as follows:
                //Packed Deltas
                //Mask 	Name 	            Description
                //0x80 	DELTAS_ARE_ZERO 	Flag indicating that this run contains no data (no explicit delta values are stored), and that all of the deltas for this run are zero.
                //0x40 	DELTAS_ARE_WORDS 	Flag indicating the data type for delta values in the run. If set, the run contains 16-bit signed deltas (int16); if clear, the run contains 8-bit signed deltas (int8).
                //0x3F 	DELTA_RUN_COUNT_MASK 	Mask for the low 6 bits to provide the number of delta values in the run, minus one.

                List<short> packedDeltasXY = new List<short>();
                while (reader.BaseStream.Position < expect_endAt)
                {
                    byte controlByte = reader.ReadByte();
                    int number_in_run = (controlByte & 0x3F) + 1;

                    int flags01 = (controlByte >> 6) << 6;

                    if (flags01 == 0x80)
                    {
                        for (int nn = 0; nn < number_in_run; ++nn)
                        {
                            packedDeltasXY.Add(0);
                        }
                    }
                    else if (flags01 == 0x40)
                    {
                        //DELTAS_ARE_WORDS Flag indicating the data type for delta values in the run.If set,
                        //the run contains 16 - bit signed deltas(int16);
                        //if clear, the run contains 8 - bit signed deltas(int8).

                        RequireRange(reader.BaseStream.Position, (ulong)number_in_run * 2, expect_endAt);
                        for (int nn = 0; nn < number_in_run; ++nn)
                        {
                            packedDeltasXY.Add(reader.ReadInt16());
                        }
                    }
                    else if (flags01 == 0)
                    {
                        RequireRange(reader.BaseStream.Position, (ulong)number_in_run, expect_endAt);
                        for (int nn = 0; nn < number_in_run; ++nn)
                        {
                            packedDeltasXY.Add(reader.ReadByte());
                        }
                    }
                    else
                    {
                        throw new InvalidDataException("Invalid gvar packed delta run flags.");
                    }
                }
                if (reader.BaseStream.Position != expect_endAt)
                    throw new InvalidDataException("The gvar tuple data size does not match its payload.");
                //---
                header.PackedDeltasXY = packedDeltasXY.ToArray();

            }

            return glyphVarData;
        }

        private static byte ReadByte(BinaryReader reader, long end)
        {
            if (reader.BaseStream.Position >= end)
                throw new InvalidDataException("Packed gvar points exceed their declared range.");
            return reader.ReadByte();
        }

        private static ushort ReadUInt16(BinaryReader reader, long end)
        {
            RequireRange(reader.BaseStream.Position, 2, end);
            return reader.ReadUInt16();
        }
    }
}

