//Apache2, 2014-2016, Samuel Carlsson, WinterDev

namespace OpenFontSharp.Tables.TrueType
{
    class Glyf : TableEntry
    {
        public const string _N = "glyf";
        public override string Name => _N;
        //
        Glyph[]? _glyphs;
        readonly GlyphLocations _glyphLocations;
        readonly bool _alignCompositePoints;
        readonly bool _useHalfAdvanceWidthForVerticalPhantomX;
        readonly HorizontalMetrics? _horizontalMetrics;
        readonly OpenFontSharp.Tables.Others.VerticalMetrics? _verticalMetrics;

        //--------------------
        //both ttf and cff
        //we don't share EmptyGlyph between typefaces
        internal readonly Glyph _emptyGlyph = new Glyph(new GlyphPointF[0], new ushort[0], Bounds.Zero, null, 0);

        public Glyf(GlyphLocations glyphLocations) : this(glyphLocations, false)
        {
        }

        public Glyf(GlyphLocations glyphLocations, bool alignCompositePoints,
            HorizontalMetrics? horizontalMetrics = null, OpenFontSharp.Tables.Others.VerticalMetrics? verticalMetrics = null,
            bool useHalfAdvanceWidthForVerticalPhantomX = false)
        {
            _glyphLocations = glyphLocations;
            _alignCompositePoints = alignCompositePoints;
            _useHalfAdvanceWidthForVerticalPhantomX = useHalfAdvanceWidthForVerticalPhantomX;
            _horizontalMetrics = horizontalMetrics;
            _verticalMetrics = verticalMetrics;
        }
        public Glyph[] Glyphs
        {
            get => _glyphs ?? throw new NullReferenceException("The glyph table has not been loaded.");
            internal set => _glyphs = value;
        }
        protected override void ReadContentFrom(BinaryReader reader)
        {
            uint tableOffset = this.Header.Offset;
            GlyphLocations locations = _glyphLocations;
            int glyphCount = locations.GlyphCount;
            Glyph[] glyphs = new Glyph[glyphCount];
            _glyphs = glyphs;
            var resolver = new CompositeGlyphResolver(reader, glyphs, locations, tableOffset, _alignCompositePoints,
                _useHalfAdvanceWidthForVerticalPhantomX, _emptyGlyph, _horizontalMetrics, _verticalMetrics);

            List<ushort> compositeGlyphs = new List<ushort>();

            for (int i = 0; i < glyphCount; i++)
            {
                if (locations.Offsets[i] > locations.Offsets[i + 1] || locations.Offsets[i + 1] > TableLength)
                    throw new InvalidDataException("Glyph locations exceed the glyf table.");
                reader.BaseStream.Seek((long)tableOffset + locations.Offsets[i], SeekOrigin.Begin);//reset
                uint length = locations.Offsets[i + 1] - locations.Offsets[i];
                if (length > 0)
                {
                    if (length < 10 || reader.BaseStream.Length - reader.BaseStream.Position < length)
                        throw new InvalidDataException("The glyph record is truncated.");
                    //https://www.microsoft.com/typography/OTSPEC/glyf.htm
                    //header, 
                    //Type 	    Name 	            Description
                    //SHORT 	numberOfContours 	If the number of contours is greater than or equal to zero, this is a single glyph; if negative, this is a composite glyph.
                    //SHORT 	xMin 	            Minimum x for coordinate data.
                    //SHORT 	yMin 	            Minimum y for coordinate data.
                    //SHORT 	xMax 	            Maximum x for coordinate data.
                    //SHORT 	yMax 	            Maximum y for coordinate data.
                    short contoursCount = reader.ReadInt16();
                    if (contoursCount >= 0)
                    {
                        Bounds bounds = Utils.ReadBounds(reader);
                        glyphs[i] = ReadSimpleGlyph(reader, contoursCount, bounds, (ushort)i, length,
                            (long)tableOffset + locations.Offsets[i + 1]);
                    }
                    else
                    {
                        //skip composite glyph,
                        //resolve later
                        compositeGlyphs.Add((ushort)i);
                    }
                }
                else
                {
                    glyphs[i] = _emptyGlyph;
                }
            }

            //--------------------------------
            //resolve composte glyphs 
            //--------------------------------

            foreach (ushort glyphIndex in compositeGlyphs)
            {

#if DEBUG
                //if (glyphIndex == 7)
                //{ 
                //}
#endif
                if (glyphs[glyphIndex] == null)
                    glyphs[glyphIndex] = resolver.Resolve(glyphIndex);


            }
        }

        static bool HasFlag(SimpleGlyphFlag target, SimpleGlyphFlag test)
        {
            return (target & test) == test;
        }
        internal static bool HasFlag(CompositeGlyphFlags target, CompositeGlyphFlags test)
        {
            return (target & test) == test;
        }
        static void RequireSimpleBytes(BinaryReader reader, long end, int length)
        {
            if (reader.BaseStream.Position > end - length)
                throw new InvalidDataException("The simple glyph record is truncated.");
        }

        static SimpleGlyphFlag[] ReadFlags(BinaryReader input, int flagCount, long end, out int coordinateBytes)
        {
            var result = new SimpleGlyphFlag[flagCount];
            coordinateBytes = 0;
            int i = 0;
            int repeatCount = 0;
            var flag = (SimpleGlyphFlag)0;
            while (i < flagCount)
            {
                if (repeatCount > 0)
                {
                    repeatCount--;
                }
                else
                {
                    RequireSimpleBytes(input, end, 1);
                    flag = (SimpleGlyphFlag)input.ReadByte();
                    if (HasFlag(flag, SimpleGlyphFlag.Repeat))
                    {
                        RequireSimpleBytes(input, end, 1);
                        repeatCount = input.ReadByte();
                        if (repeatCount > flagCount - i - 1)
                            throw new InvalidDataException("Simple glyph flag repeat exceeds the point count.");
                    }
                }
                result[i++] = flag;
                coordinateBytes += HasFlag(flag, SimpleGlyphFlag.XByte) ? 1 :
                    HasFlag(flag, SimpleGlyphFlag.XSignOrSame) ? 0 : 2;
                coordinateBytes += HasFlag(flag, SimpleGlyphFlag.YByte) ? 1 :
                    HasFlag(flag, SimpleGlyphFlag.YSignOrSame) ? 0 : 2;
            }
            return result;
        }

        static void ReadCoordinates(BinaryReader input, GlyphPointF[] points, SimpleGlyphFlag[] flags, SimpleGlyphFlag isByte, SimpleGlyphFlag signOrSame, bool isX)
        {
            //https://docs.microsoft.com/en-us/typography/opentype/spec/glyf
            //Note: In the glyf table, the position of a point is not stored in absolute terms but as a vector relative to the previous point. 
            //The delta-x and delta-y vectors represent these (often small) changes in position.

            //Each flag is a single bit. Their meanings are shown below.
            //Bit	Flags  	        Description
            //0     ON_CURVE_POINT  If set, the point is on the curve; otherwise, it is off the curve.
            //1     X_SHORT_VECTOR  If set, the corresponding x-coordinate is 1 byte long. If not set, 2 bytes.
            //2     Y_SHORT_VECTOR 	If set, the corresponding y-coordinate is 1 byte long. If not set, 2 bytes.
            //3     REPEAT_FLAG     If set, the next byte specifies the number of additional times this set of flags is to be repeated.
            //                      In this way, the number of flags listed can be smaller than the number of points in a character.

            //4     X_IS_SAME_OR_POSITIVE_X_SHORT_VECTOR
            //                      This flag has two meanings, depending on how the x-Short Vector flag is set.
            //                      If x-Short Vector is set, this bit describes the sign of the value, 
            //                      with 1 equalling positive and 0 negative. 
            //                      If the x-Short Vector bit is not set and this bit is set, then the current x-coordinate is the same as the previous x-coordinate. 
            //                      If the x-Short Vector bit is not set and this bit is also not set, the current x-coordinate is a signed 16-bit delta vector.

            //5     Y_IS_SAME_OR_POSITIVE_Y_SHORT_VECTOR
            //                      This flag has two meanings,
            //                      depending on how the y-Short Vector flag is set. 
            //                      If y-Short Vector is set, this bit describes the sign of the value,
            //                      with 1 equalling positive and 0 negative. 
            //                      If the y-Short Vector bit is not set and this bit is set, then the current y-coordinate is the same as the previous y-coordinate.
            //                      If the y-Short Vector bit is not set and this bit is also not set,
            //                      the current y-coordinate is a signed 16-bit delta vector.  
            //6     OVERLAP_SIMPLE 	This bit is reserved. Set it to zero. (not used in OpenType)
            //7     Reserved 	 	This bit is reserved. Set it to zero.

            int coordinate = 0;
            for (int i = 0; i < points.Length; i++)
            {
                int delta;
                if (HasFlag(flags[i], isByte))
                {
                    byte b = input.ReadByte();
                    delta = HasFlag(flags[i], signOrSame) ? b : -b;
                }
                else
                {
                    if (HasFlag(flags[i], signOrSame))
                    {
                        delta = 0;
                    }
                    else
                    {
                        delta = input.ReadInt16();
                    }
                }
                coordinate += delta;
                if (isX)
                    points[i].UpdateX((short)coordinate);
                else
                    points[i].UpdateY((short)coordinate);
            }
        }
        [Flags]
        enum SimpleGlyphFlag : byte
        {
            OnCurve = 1,
            XByte = 1 << 1,
            YByte = 1 << 2,
            Repeat = 1 << 3,
            XSignOrSame = 1 << 4,
            YSignOrSame = 1 << 5
        }

        static Glyph ReadSimpleGlyph(BinaryReader reader, int contourCount, Bounds bounds, ushort index, uint length, long end)
        {
            //https://docs.microsoft.com/en-us/typography/opentype/spec/glyf
            //Simple Glyph Description
            //This is the table information needed if numberOfContours is greater than zero, 
            //that is, a glyph is not a composite.

            //Type 	    Name 	                                Description
            //uint16 	endPtsOfContours[numberOfContours] 	    Array of last points of each contour; 
            //uint16 	instructionLength 	                    Total number of bytes for instructions.
            //uint8 	instructions[instructionLength] 	    Array of instructions for each glyph;
            //uint8 	flags[variable] 	                    Array of flags for each coordinate in outline; variable is the number of flags.
            //uint8 or int16 	xCoordinates[variable] 	        First coordinates relative to (0,0); others are relative to previous point.
            //uint8 or int16 	yCoordinates[variable] 	        First coordinates relative to (0,0); others are relative to previous point.

            if (contourCount == 0)
            {
                if (length < 12)
                    return new Glyph([], [], bounds, null, index);

                ushort instructionLength = reader.ReadUInt16();
                if (instructionLength > length - 12)
                    throw new InvalidDataException("The zero-contour glyph instructions are truncated.");
                byte[] glyphInstructions = reader.ReadBytes(instructionLength);
                if (glyphInstructions.Length != instructionLength)
                    throw new InvalidDataException("The zero-contour glyph instructions are truncated.");
                return new Glyph([], [], bounds, glyphInstructions, index);
            }

            RequireSimpleBytes(reader, end, contourCount * 2 + 2);
            ushort[] endPoints = Utils.ReadUInt16Array(reader, contourCount);
            for (int i = 1; i < endPoints.Length; i++)
                if (endPoints[i] <= endPoints[i - 1])
                    throw new InvalidDataException("Simple glyph contour endpoints are not strictly increasing.");
            //-------------------------------------------------------
            ushort instructionLen = reader.ReadUInt16();
            RequireSimpleBytes(reader, end, instructionLen);
            byte[] instructions = reader.ReadBytes(instructionLen);
            if (instructions.Length != instructionLen)
                throw new InvalidDataException("The simple glyph instructions are truncated.");
            //-------------------------------------------------------
            // TODO: should this take the max points rather?
            int pointCount = endPoints[contourCount - 1] + 1; // TODO: count can be zero?
            SimpleGlyphFlag[] flags = ReadFlags(reader, pointCount, end, out int coordinateBytes);
            RequireSimpleBytes(reader, end, coordinateBytes);
            GlyphPointF[] glyphPoints = new GlyphPointF[pointCount];
            for (int i = pointCount - 1; i >= 0; --i)
            {
                glyphPoints[i] = new GlyphPointF(0, 0, HasFlag(flags[i], SimpleGlyphFlag.OnCurve));
            }
            ReadCoordinates(reader, glyphPoints, flags, SimpleGlyphFlag.XByte, SimpleGlyphFlag.XSignOrSame, true);
            ReadCoordinates(reader, glyphPoints, flags, SimpleGlyphFlag.YByte, SimpleGlyphFlag.YSignOrSame, false);
            //-----------
            //lets build GlyphPoint set
            //-----------
            return new Glyph(glyphPoints, endPoints, bounds, instructions, index);
        }


        [Flags]
        internal enum CompositeGlyphFlags : ushort
        {
            //These are the constants for the flags field:
            //Bit   Flags 	 	            Description
            //0     ARG_1_AND_2_ARE_WORDS  	If this is set, the arguments are words; otherwise, they are bytes.
            //1     ARGS_ARE_XY_VALUES 	  	If this is set, the arguments are xy values; otherwise, they are points.
            //2     ROUND_XY_TO_GRID 	  	For the xy values if the preceding is true.
            //3     WE_HAVE_A_SCALE 	 	This indicates that there is a simple scale for the component. Otherwise, scale = 1.0.
            //4     RESERVED 	        	This bit is reserved. Set it to 0.
            //5     MORE_COMPONENTS 	    Indicates at least one more glyph after this one.
            //6     WE_HAVE_AN_X_AND_Y_SCALE 	The x direction will use a different scale from the y direction.
            //7     WE_HAVE_A_TWO_BY_TWO 	  	There is a 2 by 2 transformation that will be used to scale the component.
            //8     WE_HAVE_INSTRUCTIONS 	 	Following the last component are instructions for the composite character.
            //9     USE_MY_METRICS 	 	        If set, this forces the aw and lsb (and rsb) for the composite to be equal to those from this original glyph. This works for hinted and unhinted characters.
            //10    OVERLAP_COMPOUND 	 	    If set, the components of the compound glyph overlap. Use of this flag is not required in OpenType — that is, it is valid to have components overlap without having this flag set. It may affect behaviors in some platforms, however. (See Apple’s specification for details regarding behavior in Apple platforms.)
            //11    SCALED_COMPONENT_OFFSET 	The composite is designed to have the component offset scaled.
            //12    UNSCALED_COMPONENT_OFFSET 	The composite is designed not to have the component offset scaled.

            ARG_1_AND_2_ARE_WORDS = 1,
            ARGS_ARE_XY_VALUES = 1 << 1,
            ROUND_XY_TO_GRID = 1 << 2,
            WE_HAVE_A_SCALE = 1 << 3,
            RESERVED = 1 << 4,
            MORE_COMPONENTS = 1 << 5,
            WE_HAVE_AN_X_AND_Y_SCALE = 1 << 6,
            WE_HAVE_A_TWO_BY_TWO = 1 << 7,
            WE_HAVE_INSTRUCTIONS = 1 << 8,
            USE_MY_METRICS = 1 << 9,
            OVERLAP_COMPOUND = 1 << 10,
            SCALED_COMPONENT_OFFSET = 1 << 11,
            UNSCALED_COMPONENT_OFFSET = 1 << 12
        }

    }
}
