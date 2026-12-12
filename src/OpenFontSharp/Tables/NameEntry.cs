//Apache2, 2017-present, WinterDev
//Apache2, 2014-2016, Samuel Carlsson, WinterDev

using System.IO;
using System.Text;
namespace OpenFontSharp.Tables
{
    /// <summary>One raw record from an OpenType name table.</summary>
    public readonly struct NameRecord
    {
        /// <summary>Initializes a name record.</summary>
        public NameRecord(ushort platformId, ushort encodingId, ushort languageId, ushort nameId, string? value)
        {
            PlatformId = platformId;
            EncodingId = encodingId;
            LanguageId = languageId;
            NameId = nameId;
            Value = value;
        }

        /// <summary>Gets the OpenType platform identifier.</summary>
        public ushort PlatformId { get; }
        /// <summary>Gets the platform-specific encoding identifier.</summary>
        public ushort EncodingId { get; }
        /// <summary>Gets the platform-specific language identifier.</summary>
        public ushort LanguageId { get; }
        /// <summary>Gets the OpenType name identifier.</summary>
        public ushort NameId { get; }
        /// <summary>Gets the decoded value, or <see langword="null"/> when it cannot be decoded safely.</summary>
        public string? Value { get; }
    }

    //https://docs.microsoft.com/en-us/typography/opentype/spec/name

    /// <summary>
    /// Contains the font's localized and canonical naming records.
    /// </summary>
    public class NameEntry : TableEntry
    {
        /// <summary>
        /// The OpenType tag identifying the naming table.
        /// </summary>
        public const string _N = "name";

        /// <inheritdoc />
        public override string Name => _N;

        /// <summary>Gets the raw name records from the table in table order.</summary>
        public IReadOnlyList<NameRecord> NameRecords { get; private set; } = Array.Empty<NameRecord>();
        //
        /// <summary>
        /// Reads the name records from the font and assigns the supported name identifiers.
        /// </summary>
        /// <param name="reader">The stream positioned at the start of the table.</param>
        protected override void ReadContentFrom(BinaryReader reader)
        {
            if (TableLength < 6)
                throw new InvalidDataException("The name table header is truncated.");
            ushort uFSelector = reader.ReadUInt16();
            ushort uNRCount = reader.ReadUInt16();
            ushort uStorageOffset = reader.ReadUInt16();
            if (uFSelector > 1)
                throw new InvalidDataException($"Unsupported name table format {uFSelector}.");
            ushort languageTagCount = 0;
            if (uFSelector == 1)
            {
                if (TableLength < 8)
                    throw new InvalidDataException("The name table format 1 header is truncated.");
                languageTagCount = reader.ReadUInt16();
            }
            ulong recordArrayEnd = (uFSelector == 1 ? 8UL : 6UL) + (ulong)uNRCount * 12UL;
            if (uNRCount == 0)
            {
                NameRecords = Array.Empty<NameRecord>();
                if (uStorageOffset > TableLength)
                    throw new InvalidDataException("The name table string-storage offset is out of range.");
                if (uFSelector == 1)
                {
                    ulong format1DataStart = recordArrayEnd + (ulong)languageTagCount * 4UL;
                    if (format1DataStart > TableLength)
                        throw new InvalidDataException("The name table format 1 data is truncated or out of range.");
                }
                return;
            }
            if (recordArrayEnd > TableLength)
                throw new InvalidDataException("The name table name-record array is truncated or out of range.");
            ulong dataStart = recordArrayEnd;
            if (uFSelector == 1)
            {
                ulong languageArrayEnd = recordArrayEnd + (ulong)languageTagCount * 4UL;
                if (languageArrayEnd > TableLength)
                    throw new InvalidDataException("The name table language-tag array is truncated.");
                dataStart = languageArrayEnd;
                reader.BaseStream.Seek(Header.Offset + 8, SeekOrigin.Begin);
            }
            if (uStorageOffset < dataStart || uStorageOffset > TableLength)
                throw new InvalidDataException("The name table string-storage offset is out of range.");

            var records = new NameRecord[uNRCount];
            NameRecords = records;
            var nameValues = new Dictionary<ushort, List<(ushort Platform, ushort Encoding, ushort Language, string Value, int Rank)>>();
            uint offset = this.Header.Offset;
            long tableEnd = Header.Offset + TableLength;
            for (int j = 0; j < uNRCount; j++)
            {
                ushort platformId = reader.ReadUInt16();
                ushort encodingId = reader.ReadUInt16();
                ushort languageId = reader.ReadUInt16();
                ushort nameId = reader.ReadUInt16();
                ushort stringLength = reader.ReadUInt16();
                ushort stringOffset = reader.ReadUInt16();
                ulong stringPos = (ulong)offset + uStorageOffset + stringOffset;
                if (stringPos > (ulong)tableEnd ||
                    stringLength > (ulong)tableEnd - stringPos)
                    throw new InvalidDataException("A name table string lies outside the table.");
                long nPos = reader.BaseStream.Position;
                reader.BaseStream.Seek((long)stringPos, SeekOrigin.Begin);
                byte[] bytes = reader.ReadBytes(stringLength);
                string? value = DecodeName(platformId, encodingId, bytes);
                records[j] = new NameRecord(platformId, encodingId, languageId, nameId, value);
                if (value is not null)
                {
                    if (!nameValues.TryGetValue(nameId, out var values))
                    {
                        values = new List<(ushort, ushort, ushort, string, int)>();
                        nameValues[nameId] = values;
                    }
                    values.Add((platformId, encodingId, languageId, value, NamePreferenceRank(platformId, languageId)));
                }
                reader.BaseStream.Seek(nPos, SeekOrigin.Begin);
            }
            ApplyPreferredNames(nameValues);
        }

        private static string? DecodeName(ushort platformId, ushort encodingId, byte[] bytes)
        {
            Encoding? encoding = null;
            if (platformId == 0)
            {
                if (encodingId is 0 or 1 or 10)
                    encoding = Encoding.BigEndianUnicode;
            }
            else if (platformId == 3)
            {
                if (encodingId is 0 or 1 or 10)
                    encoding = Encoding.BigEndianUnicode;
            }
            else if (platformId == 1)
                encoding = TryGetMacEncoding(encodingId);
            if (encoding is null)
                return null;
            try
            {
                Encoding strictEncoding = (Encoding)encoding.Clone();
                strictEncoding.DecoderFallback = DecoderFallback.ExceptionFallback;
                return strictEncoding.GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                return null;
            }
        }

        private static Encoding? TryGetEncoding(int codePage)
        {
            try
            {
                Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
                return Encoding.GetEncoding(codePage);
            }
            catch (ArgumentException)
            {
                return null;
            }
            catch (NotSupportedException)
            {
                return null;
            }
        }

        private static Encoding? TryGetMacEncoding(ushort encodingId)
        {
            int codePage = encodingId switch
            {
                0 => 10000,
                1 => 10001,
                2 => 10002,
                3 => 10003,
                4 => 10004,
                5 => 10005,
                6 => 10006,
                7 => 10007,
                21 => 10021,
                25 => 10008,
                29 => 10029,
                _ => 0
            };
            return codePage == 0 ? null : TryGetEncoding(codePage);
        }

        private static int NamePreferenceRank(ushort platformId, ushort languageId)
        {
            if (platformId == 3 && languageId == 0x0409)
                return 400;
            if (platformId == 3 && ((languageId & 0xff) == 0x09))
                return 300;
            if (platformId == 1 && languageId == 0)
                return 200;
            return 100;
        }

        private static void SetPreferred(
            Dictionary<ushort, List<(ushort Platform, ushort Encoding, ushort Language, string Value, int Rank)>> values,
            ushort nameId,
            Action<string?> setter)
        {
            if (!values.TryGetValue(nameId, out var records) || records.Count == 0)
                return;
            string? value = records
                .OrderByDescending(record => record.Rank)
                .Select(record => record.Value)
                .FirstOrDefault();
            setter(value);
        }

        private void ApplyPreferredNames(
            Dictionary<ushort, List<(ushort Platform, ushort Encoding, ushort Language, string Value, int Rank)>> values)
        {
            SetPreferred(values, (ushort)NameIdKind.VersionString, value => VersionString = value);
            SetPreferred(values, (ushort)NameIdKind.FontFamilyName, value => FontName = value);
            SetPreferred(values, (ushort)NameIdKind.FontSubfamilyName, value => FontSubFamily = value);
            SetPreferred(values, (ushort)NameIdKind.UniqueFontIden, value => UniqueFontIden = value);
            SetPreferred(values, (ushort)NameIdKind.FullFontName, value => FullFontName = value);
            SetPreferred(values, (ushort)NameIdKind.PostScriptName, value => PostScriptName = value);
            SetPreferred(values, (ushort)NameIdKind.PostScriptCID_FindfontName, value => PostScriptCID_FindfontName = value);
            SetPreferred(values, (ushort)NameIdKind.TypographicFamilyName, value => TypographicFamilyName = value);
            SetPreferred(values, (ushort)NameIdKind.TypographyicSubfamilyName, value => TypographyicSubfamilyName = value);
        }


        /// <summary>
        /// Font Family name. 
        /// This family name is assumed to be shared among fonts that 
        /// differ only in weight or style (italic, oblique). 
        /// 
        /// Font Family name is used in combination with Font Subfamily name (name ID 2)...
        /// </summary>
        /// <summary>
        /// Gets the family name (name ID 1), or <see langword="null"/> when the font does not provide it.
        /// </summary>
        public string? FontName { get; private set; }
        /// <summary>
        ///  	Font Subfamily name. The Font Subfamily name distinguishes the fonts in a group with the 
        ///  	same Font Family name (name ID 1).
        ///  	This is assumed to address style (italic, oblique) and weight variants only. 
        ///  	
        ///      A font with no distinctive weight or style (e.g. medium weight, not italic, and OS/2.fsSelection bit 6 set) 
        ///      should use the string “Regular” as the Font Subfamily name (for English language). 
        /// </summary>
        /// <summary>
        /// Gets the subfamily name (name ID 2), or <see langword="null"/> when the font does not provide it.
        /// </summary>
        public string? FontSubFamily { get; private set; }

        /// <summary>
        /// Gets the unique font identifier (name ID 3), or <see langword="null"/> when it is absent.
        /// </summary>
        public string? UniqueFontIden { get; private set; }
        /// <summary>
        /// Full font name that reflects all family and relevant subfamily descriptors. 
        /// The full font name is generally a combination of name IDs 1 and 2, or 
        /// of name IDs 16 and 17, or a similar human-readable variant. 
        /// </summary>
        /// <remarks>This value is <see langword="null"/> when the name record is absent.</remarks>
        public string? FullFontName { get; set; }

        /// <summary>
        /// Gets or sets the version string (name ID 5), or <see langword="null"/> when it is absent.
        /// </summary>
        public string? VersionString { get; set; }

        /// <summary>
        /// PostScript name for the font; Name ID 6 specifies a string which is used to invoke a PostScript language font that corresponds to this OpenType font.
        /// When translated to ASCII, the name string must be no longer than 63 characters and restricted to the printable ASCII subset, 
        /// codes 33 to 126, except for the 10 characters '[', ']', '(', ')', '{', '}', '&lt;', '&gt;', '/', '%'.
        /// 
        ///In a CFF OpenType font, there is no requirement that this name be the same as the font name in the CFF’s Name INDEX.Thus,
        ///the same CFF may be shared among multiple font components in a Font Collection.
        ///...
        /// </summary>
        /// <remarks>This value is <see langword="null"/> when the name record is absent.</remarks>
        public string? PostScriptName { get; set; }

        /// <summary>
        /// Gets or sets the PostScript CID findfont name (name ID 20), if present.
        /// </summary>
        public string? PostScriptCID_FindfontName { get; set; }
        //
        /// <summary>
        /// Gets or sets the typographic family name (name ID 16), if present.
        /// </summary>
        public string? TypographicFamilyName { get; set; }

        /// <summary>
        /// Gets or sets the typographic subfamily name (name ID 17), if present.
        /// </summary>
        public string? TypographyicSubfamilyName { get; set; }


        enum NameIdKind
        {
            //...
            //[A] The key information for this table for Microsoft platforms 
            //relates to the use of strings 1, 2, 4, 16 and 17.
            //...


            CopyRightNotice, //0
            FontFamilyName, //1 , [A]
            FontSubfamilyName,//2, [A]
            UniqueFontIden, //3
            FullFontName, //4, [A]
            VersionString,//5
            PostScriptName,//6
            Trademark,//7
            ManufacturerName,//8
            Designer,//9
            Description, //10
            UrlVendor, //11
            UrlDesigner,//12
            LicenseDescription, //13
            LicenseInfoUrl,//14
            Reserved,//15
            TypographicFamilyName,//16 , [A]
            TypographyicSubfamilyName,//17, [A]
            CompatibleFull,//18
            SampleText,//19
            PostScriptCID_FindfontName,//20
            //------------------            
            WWSFamilyName,//21
            WWSSubfamilyName,//22
            //------------------
            LightBackgroundPalette,//23, CPAL
            DarkBackgroundPalette,//24, CPAL
            //------------------
            VariationsPostScriptNamePrefix,//25

        }



    }

}
