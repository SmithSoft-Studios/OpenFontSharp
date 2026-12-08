//Apache2, 2017-present, WinterDev
//Apache2, 2014-2016, Samuel Carlsson, WinterDev

using System;
using System.Text;
using OpenFontSharp.Tables;
using OpenFontSharp.Tables.AdvancedLayout;
using OpenFontSharp.Tables.CFF;

namespace OpenFontSharp
{

    /// <summary>A glyph's metrics and optional TrueType, CFF, bitmap, or mathematical data.</summary>
    public class Glyph
    {

        /// <summary>
        /// glyph info has only essential layout detail (this is our extension)
        /// </summary>
        readonly bool _onlyLayoutEssMode;
        bool _hasOrgAdvWidth;       //FOUND in all mode

        internal Glyph(
            GlyphPointF[] glyphPoints,
            ushort[] contourEndPoints,
            Bounds bounds,
            byte[]? glyphInstructions,
            ushort index)
        {
            //create from TTF 

#if DEBUG
            this.dbugId = System.Threading.Interlocked.Increment(ref s_debugTotalId) - 1;
            if (this.dbugId == 444)
            {

            }
#endif
            this.GlyphPoints = glyphPoints;
            EndPoints = contourEndPoints;
            Bounds = bounds;
            GlyphInstructions = glyphInstructions;
            GlyphIndex = index;

        }

        /// <summary>Gets the glyph ID within its typeface.</summary>
        public ushort GlyphIndex { get; }                       //FOUND in all mode
        /// <summary>Gets the outline bounding box in font design units.</summary>
        public Bounds Bounds { get; internal set; }             //FOUND in all mode
        /// <summary>Gets the original advance width; use <see cref="HasOriginalAdvancedWidth"/> to check availability.</summary>
        public ushort OriginalAdvanceWidth { get; private set; } //FOUND in all mode
        internal ushort BitmapGlyphAdvanceWidth { get; set; }    //FOUND in all mode

        //TrueTypeFont
        /// <summary>Gets TrueType contour end-point indices, or null for other formats or trimmed glyphs.</summary>
        public ushort[]? EndPoints { get; private set; }
        /// <summary>Gets TrueType outline points, or null for other formats or trimmed glyphs.</summary>
        public GlyphPointF[]? GlyphPoints { get; private set; }
        internal byte[]? GlyphInstructions { get; set; }
        /// <summary>Gets whether a TrueType instruction buffer is loaded, including an empty buffer.</summary>
        public bool HasGlyphInstructions => this.GlyphInstructions != null; //FALSE  n _onlyLayoutEssMode 

        //
        /// <summary>Gets the glyph's GDEF classification, or zero when unclassified.</summary>
        public GlyphClassKind GlyphClass { get; internal set; } //FOUND in all mode
        internal ushort MarkClassDef { get; set; }              //FOUND in all mode

        /// <summary>Gets the minimum outline X coordinate in font design units.</summary>
        public short MinX => Bounds.XMin;
        /// <summary>Gets the maximum outline X coordinate in font design units.</summary>
        public short MaxX => Bounds.XMax;
        /// <summary>Gets the minimum outline Y coordinate in font design units.</summary>
        public short MinY => Bounds.YMin;
        /// <summary>Gets the maximum outline Y coordinate in font design units.</summary>
        public short MaxY => Bounds.YMax;


        /// <summary>Checks whether an original advance width was explicitly assigned.</summary>
        /// <param name="glyph">The glyph to inspect.</param>
        /// <returns>True when the width is available, even if it is zero.</returns>
        public static bool HasOriginalAdvancedWidth(Glyph glyph) => glyph._hasOrgAdvWidth;
        /// <summary>Stores an original advance width and marks it as available.</summary>
        /// <param name="glyph">The glyph to update.</param>
        /// <param name="advW">The advance width in font design units.</param>
        public static void SetOriginalAdvancedWidth(Glyph glyph, ushort advW)
        {
            glyph.OriginalAdvanceWidth = advW;
            glyph._hasOrgAdvWidth = true;
        }

        /// <summary>
        /// TrueType outline, offset glyph points
        /// </summary>
        /// <param name="glyph"></param>
        /// <param name="dx"></param>
        /// <param name="dy"></param>
        internal static void TtfOffsetXY(Glyph glyph, short dx, short dy)
        {

            //change data on current glyph
            GlyphPointF[] glyphPoints = glyph.GlyphPoints!;
            for (int i = glyphPoints.Length - 1; i >= 0; --i)
            {
                glyphPoints[i] = glyphPoints[i].Offset(dx, dy);
            }
            //-------------------------
            Bounds orgBounds = glyph.Bounds;
            glyph.Bounds = new Bounds(
               (short)(orgBounds.XMin + dx),
               (short)(orgBounds.YMin + dy),
               (short)(orgBounds.XMax + dx),
               (short)(orgBounds.YMax + dy));

        }

        /// <summary>
        ///TrueType outline, transform normal
        /// </summary>
        /// <param name="glyph"></param>
        /// <param name="m00"></param>
        /// <param name="m01"></param>
        /// <param name="m10"></param>
        /// <param name="m11"></param>
        internal static void TtfTransformWith2x2Matrix(Glyph glyph, float m00, float m01, float m10, float m11)
        {

            //http://stackoverflow.com/questions/13188156/whats-the-different-between-vector2-transform-and-vector2-transformnormal-i
            //http://www.technologicalutopia.com/sourcecode/xnageometry/vector2.cs.htm

            //change data on current glyph
            float new_xmin = float.PositiveInfinity;
            float new_ymin = float.PositiveInfinity;
            float new_xmax = float.NegativeInfinity;
            float new_ymax = float.NegativeInfinity;

            GlyphPointF[] glyphPoints = glyph.GlyphPoints!;
            if (glyphPoints.Length == 0)
            {
                glyph.Bounds = new Bounds(0, 0, 0, 0);
                return;
            }

            for (int i = 0; i < glyphPoints.Length; ++i)
            {
                GlyphPointF p = glyphPoints[i];
                float x = p.P.X;
                float y = p.P.Y;

                float newX, newY;
                glyphPoints[i] = new GlyphPointF(
                   newX = (x * m00) + (y * m10),
                   newY = (x * m01) + (y * m11),
                   p.onCurve);

                if (newX < new_xmin)
                {
                    new_xmin = newX;
                }
                if (newX > new_xmax)
                {
                    new_xmax = newX;
                }
                //------
                if (newY < new_ymin)
                {
                    new_ymin = newY;
                }
                if (newY > new_ymax)
                {
                    new_ymax = newY;
                }
            }
            glyph.Bounds = new Bounds(
               (short)Math.Floor(new_xmin), (short)Math.Floor(new_ymin),
               (short)Math.Ceiling(new_xmax), (short)Math.Ceiling(new_ymax));
        }

        /// <summary>
        /// TrueType outline glyph clone
        /// </summary>
        /// <param name="original"></param>
        /// <param name="newGlyphIndex"></param>
        /// <returns></returns>
        internal static Glyph TtfOutlineGlyphClone(Glyph original, ushort newGlyphIndex)
        {
            //for true type instruction glyph***
            return new Glyph(
                Utils.CloneArray(original.GlyphPoints!),
                Utils.CloneArray(original.EndPoints!),
                original.Bounds,
                original.GlyphInstructions != null ? Utils.CloneArray(original.GlyphInstructions) : null,
                newGlyphIndex);
        }

        /// <summary>
        /// append data from src to dest, dest data will changed***
        /// </summary>
        /// <param name="src"></param>
        /// <param name="dest"></param>
        internal static void TtfAppendGlyph(Glyph dest, Glyph src)
        {
            int org_dest_len = dest.EndPoints!.Length;
#if DEBUG
            int src_contour_count = src.EndPoints.Length;
#endif
            if (org_dest_len == 0)
            {
                //org is empty glyph

                dest.GlyphPoints = Utils.ConcatArray(dest.GlyphPoints!, src.GlyphPoints!);
                dest.EndPoints = Utils.ConcatArray(dest.EndPoints, src.EndPoints!);

            }
            else
            {
                ushort org_last_point = (ushort)(dest.EndPoints[org_dest_len - 1] + 1); //since start at 0 

                dest.GlyphPoints = Utils.ConcatArray(dest.GlyphPoints!, src.GlyphPoints!);
                dest.EndPoints = Utils.ConcatArray(dest.EndPoints, src.EndPoints!);
                //offset latest append contour  end points
                int newlen = dest.EndPoints.Length;
                for (int i = org_dest_len; i < newlen; ++i)
                {
                    dest.EndPoints[i] += (ushort)org_last_point;
                }
            }



            //calculate new bounds
            Bounds destBound = dest.Bounds;
            Bounds srcBound = src.Bounds;
            short newXmin = (short)Math.Min(destBound.XMin, srcBound.XMin);
            short newYMin = (short)Math.Min(destBound.YMin, srcBound.YMin);
            short newXMax = (short)Math.Max(destBound.XMax, srcBound.XMax);
            short newYMax = (short)Math.Max(destBound.YMax, srcBound.YMax);

            dest.Bounds = new Bounds(newXmin, newYMin, newXMax, newYMax);
        }

        internal static void TtfSetOutline(Glyph glyph, GlyphPointF[] points, ushort[] endPoints, Bounds bounds)
        {
            glyph.GlyphPoints = points;
            glyph.EndPoints = endPoints;
            glyph.Bounds = bounds;
        }

#if DEBUG
        public readonly int dbugId;
        static int s_debugTotalId;
        public override string ToString()
        {
            var stbuilder = new StringBuilder();
            if (IsCffGlyph)
            {
                stbuilder.Append("cff");
                stbuilder.Append(",index=" + GlyphIndex);
                stbuilder.Append(",name=" + _cff1GlyphData.Name);
            }
            else
            {
                stbuilder.Append("ttf");
                stbuilder.Append(",index=" + GlyphIndex);
                stbuilder.Append(",class=" + GlyphClass.ToString());
                if (MarkClassDef != 0)
                {
                    stbuilder.Append(",mark_class=" + MarkClassDef);
                }
            }
            return stbuilder.ToString();
        }
#endif

        //--------------------

        //cff  

        internal readonly Cff1GlyphData? _cff1GlyphData;

        internal Glyph(Cff1GlyphData cff1Glyph, ushort glyphIndex)
        {
#if DEBUG
            this.dbugId = System.Threading.Interlocked.Increment(ref s_debugTotalId) - 1;
            cff1Glyph.dbugGlyphIndex = glyphIndex;
#endif
            //create from CFF 
            _cff1GlyphData = cff1Glyph;
            this.GlyphIndex = glyphIndex;
        }

        /// <summary>Gets whether CFF outline data is currently loaded.</summary>
        public bool IsCffGlyph => _cff1GlyphData != null;
        /// <summary>Gets CFF outline data for this glyph.</summary>
        /// <returns>The CFF data, or null for other formats or trimmed glyphs.</returns>
        public Cff1GlyphData? GetCff1GlyphData() => _cff1GlyphData;

        //TODO: review here again
        /// <summary>Gets mathematical layout data, or null when the font has no such data.</summary>
        public MathGlyphInfo? MathGlyphInfo { get; internal set; }  //FOUND in all mode (if font has this data)

        uint _streamLen;            //FOUND in all mode (if font has this data)
        ushort _imgFormat;          //FOUND in all mode (if font has this data)
        internal Glyph(ushort glyphIndex, uint streamOffset, uint streamLen, ushort imgFormat)
        {
            //_bmpGlyphSource = bmpGlyphSource;
            BitmapStreamOffset = streamOffset;
            _streamLen = streamLen;
            _imgFormat = imgFormat;
            this.GlyphIndex = glyphIndex;
        }
        internal uint BitmapStreamOffset { get; private set; }
        internal uint BitmapFormat => _imgFormat;

        private Glyph(ushort glyphIndex)
        {
            //for Clone_NO_BuildingInstructions()
            _onlyLayoutEssMode = true;
            GlyphIndex = glyphIndex;
        }

        internal static void CopyExistingGlyphInfo(Glyph src, Glyph dst)
        {
            dst.Bounds = src.Bounds;
            dst._hasOrgAdvWidth = src._hasOrgAdvWidth;
            dst.OriginalAdvanceWidth = src.OriginalAdvanceWidth;
            dst.BitmapGlyphAdvanceWidth = src.BitmapGlyphAdvanceWidth;
            dst.GlyphClass = src.GlyphClass;
            dst.MarkClassDef = src.MarkClassDef;

            //ttf: NO EndPoints, GlyphPoints, HasGlyphInstructions

            //cff:  NO _cff1GlyphData

            //math-font:
            dst.MathGlyphInfo = src.MathGlyphInfo;
            dst.BitmapStreamOffset = src.BitmapStreamOffset;
            dst._streamLen = src._streamLen;
            dst._imgFormat = src._imgFormat;
        }

        internal static Glyph Clone_NO_BuildingInstructions(Glyph src)
        {
            //a new glyph has only detail about glyph layout
            //NO information about glyph building instructions
            //1. if src if ttf
            //2. if src is cff
            //3. if src is svg
            //4. if src is bitmap

            Glyph newclone = new Glyph(src.GlyphIndex);
            CopyExistingGlyphInfo(src, newclone);
            return newclone;
        }
    }


    //https://docs.microsoft.com/en-us/typography/opentype/spec/gdef
    /// <summary>Glyph classifications defined by the OpenType GDEF table.</summary>
    public enum GlyphClassKind : byte
    {
        //1 	Base glyph (single character, spacing glyph)
        //2 	Ligature glyph (multiple character, spacing glyph)
        //3 	Mark glyph (non-spacing combining glyph)
        //4 	Component glyph (part of single character, spacing glyph)
        //
        // The font developer does not have to classify every glyph in the font, 
        //but any glyph not assigned a class value falls into Class zero (0). 
        //For instance, class values might be useful for the Arabic glyphs in a font, but not for the Latin glyphs. 
        //Then the GlyphClassDef table will list only Arabic glyphs, and-by default-the Latin glyphs will be assigned to Class 0. 
        //Component glyphs can be put together to generate ligatures. 
        //A ligature can be generated by creating a glyph in the font that references the component glyphs, 
        //or outputting the component glyphs in the desired sequence. 
        //Component glyphs are not used in defining any GSUB or GPOS formats.
        //
        /// <summary>No classification was assigned by the font.</summary>
        Zero = 0,//class0, classZero
        /// <summary>
        /// Base glyph (single character, spacing glyph)
        /// </summary>
        Base,
        /// <summary>
        /// Ligature glyph (multiple character, spacing glyph)
        /// </summary>
        Ligature,
        /// <summary>
        /// Mark glyph (non-spacing combining glyph)
        /// </summary>
        Mark,
        /// <summary>
        /// Component glyph (part of single character, spacing glyph)
        /// </summary>
        Component
    }
}
