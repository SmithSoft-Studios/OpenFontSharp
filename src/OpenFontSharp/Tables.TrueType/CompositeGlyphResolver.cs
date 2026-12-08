//Apache2, 2014-2016, Samuel Carlsson, WinterDev

namespace OpenFontSharp.Tables.TrueType
{
    using System.Buffers;
    using OpenFontSharp.Tables.Others;
    using Flags = Glyf.CompositeGlyphFlags;

    readonly record struct CompositeComponent(
        Flags Flags, ushort GlyphIndex, int Argument1, int Argument2,
        float M00, float M01, float M10, float M11)
    {
        public bool IsPointAttachment => !Glyf.HasFlag(Flags, Flags.ARGS_ARE_XY_VALUES);
        public bool HasTransform => Glyf.HasFlag(Flags, Flags.WE_HAVE_A_SCALE) ||
            Glyf.HasFlag(Flags, Flags.WE_HAVE_AN_X_AND_Y_SCALE) ||
            Glyf.HasFlag(Flags, Flags.WE_HAVE_A_TWO_BY_TWO);
    }

    static class CompositeComponentDecoder
    {
        public static CompositeComponent Read(BinaryReader reader, long end, int glyphCount)
        {
            RequireBytes(reader, end, 4);
            Flags flags = (Flags)reader.ReadUInt16();
            ushort glyphIndex = reader.ReadUInt16();
            if (glyphIndex >= glyphCount)
                throw new InvalidDataException("Composite component glyph index is out of range.");
            bool words = Glyf.HasFlag(flags, Flags.ARG_1_AND_2_ARE_WORDS);
            bool xy = Glyf.HasFlag(flags, Flags.ARGS_ARE_XY_VALUES);
            int transformBytes = Glyf.HasFlag(flags, Flags.WE_HAVE_A_SCALE) ? 2
                : Glyf.HasFlag(flags, Flags.WE_HAVE_AN_X_AND_Y_SCALE) ? 4
                : Glyf.HasFlag(flags, Flags.WE_HAVE_A_TWO_BY_TWO) ? 8 : 0;
            RequireBytes(reader, end, (words ? 4 : 2) + transformBytes);
            int arg1, arg2;
            if (words)
            {
                arg1 = xy ? reader.ReadInt16() : reader.ReadUInt16();
                arg2 = xy ? reader.ReadInt16() : reader.ReadUInt16();
            }
            else
            {
                arg1 = xy ? (sbyte)reader.ReadByte() : reader.ReadByte();
                arg2 = xy ? (sbyte)reader.ReadByte() : reader.ReadByte();
            }
            float m00 = 1, m01 = 0, m10 = 0, m11 = 1;
            if (Glyf.HasFlag(flags, Flags.WE_HAVE_A_SCALE))
                m00 = m11 = reader.ReadF2Dot14();
            else if (Glyf.HasFlag(flags, Flags.WE_HAVE_AN_X_AND_Y_SCALE))
            {
                m00 = reader.ReadF2Dot14();
                m11 = reader.ReadF2Dot14();
            }
            else if (Glyf.HasFlag(flags, Flags.WE_HAVE_A_TWO_BY_TWO))
            {
                m00 = reader.ReadF2Dot14();
                m01 = reader.ReadF2Dot14();
                m10 = reader.ReadF2Dot14();
                m11 = reader.ReadF2Dot14();
            }
            return new CompositeComponent(flags, glyphIndex, arg1, arg2, m00, m01, m10, m11);
        }

        public static void RequireBytes(BinaryReader reader, long end, int length)
        {
            if (reader.BaseStream.Position > end - length)
                throw new InvalidDataException("The composite glyph record is truncated.");
        }
    }

    sealed class CompositeGlyphResolver
    {
        const int MaxCompositeDepth = 16;
        const int MaxExpandedPoints = 4 * 1024 * 1024;
        const long MaxCompositeWorkBytes = 256L * 1024 * 1024;
        readonly BinaryReader _reader;
        readonly Glyph[] _glyphs;
        readonly GlyphLocations _locations;
        readonly uint _tableOffset;
        readonly bool _alignPoints;
        readonly bool _useHalfAdvanceWidthForVerticalPhantomX;
        readonly Glyph _emptyGlyph;
        readonly bool[] _active;
        readonly int[] _depths;
        readonly HorizontalMetrics? _horizontalMetrics;
        readonly VerticalMetrics? _verticalMetrics;
        Dictionary<ushort, ushort>? _metricSources;
        HashSet<ushort>? _metricSourceActive;
        long _compositePoints;
        long _workBytes;

        public CompositeGlyphResolver(BinaryReader reader, Glyph[] glyphs, GlyphLocations locations,
            uint tableOffset, bool alignPoints, bool useHalfAdvanceWidthForVerticalPhantomX, Glyph emptyGlyph,
            HorizontalMetrics? horizontalMetrics, VerticalMetrics? verticalMetrics)
        {
            _reader = reader;
            _glyphs = glyphs;
            _locations = locations;
            _tableOffset = tableOffset;
            _alignPoints = alignPoints;
            _useHalfAdvanceWidthForVerticalPhantomX = useHalfAdvanceWidthForVerticalPhantomX;
            _emptyGlyph = emptyGlyph;
            _horizontalMetrics = horizontalMetrics;
            _verticalMetrics = verticalMetrics;
            _active = new bool[glyphs.Length];
            _depths = new int[glyphs.Length];
        }

        public Glyph Resolve(ushort glyphIndex, int depth = 1)
        {
            if (depth > MaxCompositeDepth)
                throw new InvalidDataException("Composite glyph nesting exceeds 16 levels.");
            if (_active[glyphIndex])
                throw new InvalidDataException("Cyclic composite glyph reference.");
            _active[glyphIndex] = true;
            long end = (long)_tableOffset + _locations.Offsets[glyphIndex + 1];
            _reader.BaseStream.Seek((long)_tableOffset + _locations.Offsets[glyphIndex], SeekOrigin.Begin);
            _reader.ReadInt16();
            _ = Utils.ReadBounds(_reader);

            CompositeComponent component = CompositeComponentDecoder.Read(_reader, end, _glyphs.Length);
            bool hasInstructions = Glyf.HasFlag(component.Flags, Flags.WE_HAVE_INSTRUCTIONS);
            Glyph source = ResolveComponent(component.GlyphIndex, depth);
            int componentDepth = _depths[component.GlyphIndex] + 1;
            if (componentDepth > MaxCompositeDepth)
                throw new InvalidDataException("Composite glyph nesting exceeds 16 levels.");
            _depths[glyphIndex] = Math.Max(_depths[glyphIndex], componentDepth);
            CheckExpansion(0, 0, false, source);

            if (!Glyf.HasFlag(component.Flags, Flags.MORE_COMPONENTS))
            {
                Glyph singleResult = Glyph.TtfOutlineGlyphClone(source, glyphIndex);
                PositionComponent(null, 0, false, singleResult, component,
                    singleResult.GlyphPoints!.Length, glyphIndex);
                if (hasInstructions)
                    singleResult.GlyphInstructions = ReadCompositeInstructions(end);
                _compositePoints += singleResult.GlyphPoints!.Length;
                _active[glyphIndex] = false;
                return singleResult;
            }

            ArrayPool<CompositeComponent> componentPool = ArrayPool<CompositeComponent>.Shared;
            CompositeComponent[] components = componentPool.Rent(4);
            int componentCount = 0;
            try
            {
                components[componentCount++] = component;
                int pointCount = source.GlyphPoints!.Length;
                int contourCount = source.EndPoints!.Length;
                do
                {
                    component = CompositeComponentDecoder.Read(_reader, end, _glyphs.Length);
                    hasInstructions |= Glyf.HasFlag(component.Flags, Flags.WE_HAVE_INSTRUCTIONS);
                    source = ResolveComponent(component.GlyphIndex, depth);
                    componentDepth = _depths[component.GlyphIndex] + 1;
                    if (componentDepth > MaxCompositeDepth)
                        throw new InvalidDataException("Composite glyph nesting exceeds 16 levels.");
                    _depths[glyphIndex] = Math.Max(_depths[glyphIndex], componentDepth);
                    CheckExpansion(pointCount, contourCount, true, source);
                    if (componentCount == components.Length)
                    {
                        CompositeComponent[] larger = componentPool.Rent(checked(components.Length * 2));
                        Array.Copy(components, larger, componentCount);
                        componentPool.Return(components);
                        components = larger;
                    }
                    components[componentCount++] = component;
                    pointCount += source.GlyphPoints!.Length;
                    contourCount += source.EndPoints!.Length;
                } while (Glyf.HasFlag(component.Flags, Flags.MORE_COMPONENTS));

                Glyph? result = null;
                var combinedPoints = new GlyphPointF[pointCount];
                var combinedEndPoints = new ushort[contourCount];
                Bounds combinedBounds = Bounds.Zero;
                int pointOffset = 0;
                int contourOffset = 0;
                for (int i = 0; i < componentCount; i++)
                {
                    component = components[i];
                    source = ResolveComponent(component.GlyphIndex, depth);
                    Glyph positioned = Glyph.TtfOutlineGlyphClone(source, glyphIndex);
                    PositionComponent(combinedPoints, pointOffset, result != null, positioned, component,
                        pointCount, glyphIndex);
                    bool omitEmptyAttachment = result != null && _alignPoints &&
                        component.IsPointAttachment && positioned.GlyphPoints!.Length == 0;
                    if (result == null)
                    {
                        result = positioned;
                        combinedBounds = positioned.Bounds;
                    }
                    else if (!omitEmptyAttachment)
                    {
                        combinedBounds = UnionBounds(combinedBounds, positioned.Bounds);
                    }

                    if (!omitEmptyAttachment)
                    {
                        GlyphPointF[] positionedPoints = positioned.GlyphPoints!;
                        positionedPoints.CopyTo(combinedPoints, pointOffset);
                        pointOffset += positionedPoints.Length;

                        ushort[] positionedEndPoints = positioned.EndPoints!;
                        int endpointOffset = contourOffset == 0 ? 0 : combinedEndPoints[contourOffset - 1] + 1;
                        for (int j = 0; j < positionedEndPoints.Length; j++)
                            combinedEndPoints[contourOffset + j] = (ushort)(positionedEndPoints[j] + endpointOffset);
                        contourOffset += positionedEndPoints.Length;
                    }
                }

                if (hasInstructions)
                    result!.GlyphInstructions = ReadCompositeInstructions(end);
                Glyph finalResult = result ?? _emptyGlyph;
                Glyph.TtfSetOutline(finalResult, combinedPoints, combinedEndPoints, combinedBounds);
                _compositePoints += finalResult.GlyphPoints!.Length;
                _active[glyphIndex] = false;
                return finalResult;
            }
            finally
            {
                componentPool.Return(components);
            }
        }

        byte[] ReadCompositeInstructions(long end)
        {
            CompositeComponentDecoder.RequireBytes(_reader, end, 2);
            ushort count = _reader.ReadUInt16();
            CompositeComponentDecoder.RequireBytes(_reader, end, count);
            byte[] instructions = _reader.ReadBytes(count);
            if (instructions.Length != count)
                throw new InvalidDataException("The composite glyph instructions are truncated.");
            return instructions;
        }

        Glyph ResolveComponent(ushort glyphIndex, int depth)
        {
            if (_glyphs[glyphIndex] != null)
                return _glyphs[glyphIndex];
            long position = _reader.BaseStream.Position;
            Glyph component = Resolve(glyphIndex, depth + 1);
            _glyphs[glyphIndex] = component;
            _reader.BaseStream.Position = position;
            return component;
        }

        void CheckExpansion(int previousPoints, int previousContours, bool hasAccumulated, Glyph source)
        {
            int points = source.GlyphPoints!.Length;
            int contours = source.EndPoints!.Length;
            if (points > ushort.MaxValue - previousPoints || contours > ushort.MaxValue - previousContours ||
                _compositePoints + previousPoints + points > MaxExpandedPoints)
                throw new InvalidDataException("Composite glyph expansion exceeds the point or contour limit.");
            int pointSize = System.Runtime.CompilerServices.Unsafe.SizeOf<GlyphPointF>();
            _workBytes += 128L + points * (long)pointSize + contours * 2L + (source.GlyphInstructions?.Length ?? 0);
            if (hasAccumulated)
                _workBytes += (previousPoints + points) * (long)pointSize + (previousContours + contours) * 2L;
            if (_workBytes > MaxCompositeWorkBytes)
                throw new InvalidDataException("Composite glyph expansion exceeds the font work limit.");
        }

        void PositionComponent(GlyphPointF[]? accumulatedPoints, int accumulatedPointCount,
            bool hasAccumulated, Glyph child, CompositeComponent component, int totalPointCount,
            ushort parentGlyphIndex)
        {
            if (!component.IsPointAttachment)
            {
                // Preserve the reader's existing unscaled XY-offset behavior.
                if (Glyf.HasFlag(component.Flags, Flags.WE_HAVE_A_TWO_BY_TWO) ||
                    (component.HasTransform && (component.M00 != 1 || component.M11 != 1)))
                    Transform(child, component);
                Glyph.TtfOffsetXY(child, (short)component.Argument1, (short)component.Argument2);
                return;
            }
            if (!_alignPoints)
                return;
            if (!hasAccumulated)
                throw new InvalidDataException("The first composite component must use an XY offset.");
            GlyphPointF[] childPoints = child.GlyphPoints!;
            float parentX, parentY;
            if (component.Argument1 < accumulatedPointCount)
            {
                GlyphPointF parent = accumulatedPoints![component.Argument1];
                parentX = parent.X;
                parentY = parent.Y;
            }
            else if (component.Argument1 >= totalPointCount &&
                component.Argument1 - totalPointCount < 4)
            {
                (parentX, parentY) = GetPhantomPoint(parentGlyphIndex,
                    component.Argument1 - totalPointCount);
            }
            else
            {
                throw new InvalidDataException("Composite attachment point is out of range.");
            }
            float childX, childY;
            if (component.Argument2 < childPoints.Length)
            {
                if (component.HasTransform)
                    Transform(child, component);
                GlyphPointF selectedChild = childPoints[component.Argument2];
                childX = selectedChild.X;
                childY = selectedChild.Y;
            }
            else
            {
                int phantomIndex = component.Argument2 - childPoints.Length;
                if ((uint)phantomIndex >= 4)
                    throw new InvalidDataException("Composite attachment point is out of range.");
                (float x, float y) = GetPhantomPoint(component.GlyphIndex, phantomIndex);
                childX = x * component.M00 + y * component.M10;
                childY = x * component.M01 + y * component.M11;
                if (component.HasTransform)
                    Transform(child, component);
            }
            OffsetAttachedGlyph(child, parentX - childX, parentY - childY);
        }

        static Bounds UnionBounds(Bounds first, Bounds second)
            => new((short)Math.Min(first.XMin, second.XMin), (short)Math.Min(first.YMin, second.YMin),
                (short)Math.Max(first.XMax, second.XMax), (short)Math.Max(first.YMax, second.YMax));

        static void Transform(Glyph glyph, CompositeComponent component)
            => Glyph.TtfTransformWith2x2Matrix(glyph, component.M00, component.M01, component.M10, component.M11);

        (float X, float Y) GetPhantomPoint(ushort glyphIndex, int index)
        {
            ushort source = GetMetricSource(glyphIndex, 0);
            long position = _reader.BaseStream.Position;
            try
            {
                uint length = _locations.Offsets[source + 1] - _locations.Offsets[source];
                Bounds bounds = Bounds.Zero;
                if (length != 0)
                {
                    _reader.BaseStream.Position = (long)_tableOffset + _locations.Offsets[source] + 2;
                    bounds = Utils.ReadBounds(_reader);
                }
                if (index < 2)
                {
                    if (_horizontalMetrics == null)
                        throw new OpenFontNotSupportedException("Horizontal metrics are required for phantom-point attachment.");
                    _horizontalMetrics.GetHMetric(source, out ushort advance, out short bearing);
                    return (bounds.XMin - bearing + (index == 1 ? advance : 0), 0);
                }
                if (_verticalMetrics == null)
                    throw new OpenFontNotSupportedException("Vertical metrics are required for vertical phantom-point attachment.");
                VerticalMetrics.AdvanceHeightAndTopSideBearing metric = _verticalMetrics.GetMetric(source, _reader);
                float x = 0;
                if (_useHalfAdvanceWidthForVerticalPhantomX)
                {
                    if (_horizontalMetrics == null)
                        throw new OpenFontNotSupportedException("Horizontal metrics are required for vertical phantom-point attachment.");
                    _horizontalMetrics.GetHMetric(source, out ushort advance, out _);
                    x = advance / 2f;
                }
                return (x, bounds.YMax + metric.topSideBearing - (index == 3 ? metric.advanceHeight : 0));
            }
            finally
            {
                _reader.BaseStream.Position = position;
            }
        }

        ushort GetMetricSource(ushort glyphIndex, int depth)
        {
            _metricSources ??= new Dictionary<ushort, ushort>();
            if (_metricSources.TryGetValue(glyphIndex, out ushort cached))
                return cached;
            if (depth > MaxCompositeDepth)
                throw new InvalidDataException("Composite glyph nesting exceeds 16 levels.");
            _metricSourceActive ??= new HashSet<ushort>();
            if (!_metricSourceActive.Add(glyphIndex))
                throw new InvalidDataException("Cyclic composite glyph reference.");
            long position = _reader.BaseStream.Position;
            try
            {
                ushort source = glyphIndex;
                uint length = _locations.Offsets[glyphIndex + 1] - _locations.Offsets[glyphIndex];
                if (length != 0)
                {
                    _reader.BaseStream.Position = (long)_tableOffset + _locations.Offsets[glyphIndex];
                    short contours = _reader.ReadInt16();
                    _reader.BaseStream.Position += 8;
                    if (contours < 0)
                    {
                        long end = (long)_tableOffset + _locations.Offsets[glyphIndex + 1];
                        CompositeComponent component;
                        do
                        {
                            component = CompositeComponentDecoder.Read(_reader, end, _glyphs.Length);
                            if (Glyf.HasFlag(component.Flags, Flags.USE_MY_METRICS))
                                source = GetMetricSource(component.GlyphIndex, depth + 1);
                        } while (Glyf.HasFlag(component.Flags, Flags.MORE_COMPONENTS));
                    }
                }
                _metricSources.Add(glyphIndex, source);
                return source;
            }
            finally
            {
                _metricSourceActive.Remove(glyphIndex);
                _reader.BaseStream.Position = position;
            }
        }

        static void OffsetAttachedGlyph(Glyph glyph, float dx, float dy)
        {
            GlyphPointF[] points = glyph.GlyphPoints!;
            if (points.Length == 0)
                return;
            float minX = float.PositiveInfinity, minY = float.PositiveInfinity;
            float maxX = float.NegativeInfinity, maxY = float.NegativeInfinity;
            for (int i = 0; i < points.Length; i++)
            {
                points[i] = points[i].Offset(dx, dy);
                minX = Math.Min(minX, points[i].X);
                minY = Math.Min(minY, points[i].Y);
                maxX = Math.Max(maxX, points[i].X);
                maxY = Math.Max(maxY, points[i].Y);
            }
            if (minX < short.MinValue || minY < short.MinValue || maxX > short.MaxValue || maxY > short.MaxValue)
                throw new InvalidDataException("Composite glyph bounds exceed the TrueType coordinate range.");
            glyph.Bounds = new Bounds((short)Math.Floor(minX), (short)Math.Floor(minY),
                (short)Math.Ceiling(maxX), (short)Math.Ceiling(maxY));
        }
    }
}
