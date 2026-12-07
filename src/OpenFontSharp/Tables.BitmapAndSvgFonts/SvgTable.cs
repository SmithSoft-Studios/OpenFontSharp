//Apache2, 2017-present, WinterDev 

namespace OpenFontSharp.Tables.BitmapAndSvgFonts
{
    class SvgTable : TableEntry
    {
        public const string _N = "SVG "; //with 1 whitespace ***
        private const uint MaxSvgDocumentLength = 64 * 1024 * 1024;
        public override string Name => _N;
        //
        //https://docs.microsoft.com/en-us/typography/opentype/spec/svg
        //OpenType fonts with either TrueType or CFF outlines may also contain an optional 'SVG ' table, 
        //which allows some or all glyphs in the font to be defined with color, gradients, or animation.


        Dictionary<ushort, int>? _dicSvgEntries;
        SvgDocumentEntry[]? _loadedEntries;
        SvgDocumentEntry[] _entries
        {
            get => _loadedEntries ?? throw new NullReferenceException("SVG data has not been loaded or has been unloaded.");
            set => _loadedEntries = value;
        }
        protected override void ReadContentFrom(BinaryReader reader)
        {
            long svgTableStartAt = reader.BaseStream.Position;
            long svgTableLength = TableLength;
            long svgTableEnd = svgTableStartAt + svgTableLength;
            if (svgTableLength < 12 || svgTableEnd > reader.BaseStream.Length)
            {
                throw new InvalidDataException("The SVG table is truncated.");
            }
            //SVG Main Header
            //Type      Name                Description
            //uint16    version             Table version(starting at 0). Set to 0.
            //Offset32  svgDocIndexOffset   Offset(relative to the start of the SVG table) to the SVG Documents Index.Must be non - zero.
            //uint32    reserved            Set to 0.
            //-----------
            ushort version = reader.ReadUInt16();
            uint offset32 = reader.ReadUInt32();
            uint reserved = reader.ReadUInt32();
            if (version != 0 || reserved != 0 || offset32 < 10 || offset32 > svgTableLength - 2)
            {
                throw new InvalidDataException("The SVG table header is invalid.");
            }
            //-------


            //-------
            //SVG Document Index
            //The SVG Document Index is a set of SVG documents, each of which defines one or more glyph descriptions.
            //Type                          Name               Description
            //uint16                        numEntries         Number of SVG Document Index Entries.Must be non - zero.
            //SVG Document Index Entry      entries[numEntries] Array of SVG Document Index Entries.
            //        
            long svgDocIndexStartAt = svgTableStartAt + offset32;
            reader.BaseStream.Seek(svgDocIndexStartAt, SeekOrigin.Begin);
            //
            ushort numEntries = reader.ReadUInt16();
            if (numEntries == 0 || numEntries > (svgTableEnd - reader.BaseStream.Position) / 12)
            {
                throw new InvalidDataException("The SVG document index is truncated or empty.");
            }
            //
            //SVG Document Index Entry
            //Each SVG Document Index Entry specifies a range[startGlyphID, endGlyphID], inclusive,
            //of glyph IDs and the location of its associated SVG document in the SVG table.
            //Type      Name            Description
            //uint16    startGlyphID    The first glyph ID in the range described by this index entry.
            //uint16    endGlyphID      The last glyph ID in the range described by this index entry. Must be >= startGlyphID.
            //Offset32  svgDocOffset    Offset from the beginning of the SVG Document Index to an SVG document.Must be non - zero.
            //uint32    svgDocLength    Length of the SVG document.Must be non - zero.

            //Index entries must be arranged in order of increasing startGlyphID.
            //
            //...this specification requires that the SVG documents be either plain-text or gzip-encoded [RFC1952]. 
            //The encoding of the (uncompressed) SVG document must be UTF-8. 
            //In both cases, svgDocLength encodes the length of the encoded data, not the decoded document.

            _entries = new SvgDocumentEntry[numEntries];
            for (int i = 0; i < numEntries; ++i)
            {
                _entries[i] = new SvgDocumentEntry()
                {
                    startGlyphID = reader.ReadUInt16(),
                    endGlyphID = reader.ReadUInt16(),
                    svgDocOffset = reader.ReadUInt32(),
                    svgDocLength = reader.ReadUInt32()
                };
            }
            long svgDocumentIndexEnd = reader.BaseStream.Position;

            //TODO: review lazy load
            for (int i = 0; i < numEntries; ++i)
            {
                //read data
                SvgDocumentEntry entry = _entries[i];

                if (entry.endGlyphID - entry.startGlyphID > 0)
                {
                    //TODO review here again
                    throw new System.NotSupportedException();
                }

                long svgDocumentStart = svgDocIndexStartAt + entry.svgDocOffset;
                if (svgDocumentStart < svgDocumentIndexEnd || svgDocumentStart > svgTableEnd ||
                    entry.svgDocLength > MaxSvgDocumentLength ||
                    entry.svgDocLength > svgTableEnd - svgDocumentStart)
                {
                    throw new InvalidDataException("An SVG document offset or length is out of range.");
                }
                reader.BaseStream.Seek(svgDocumentStart, SeekOrigin.Begin);

                if (entry.svgDocLength == 0)
                {
                    throw new System.NotSupportedException();
                }

                //
                byte[] svgData = reader.ReadBytes((int)entry.svgDocLength);
                _entries[i].svgBuffer = svgData;

                if (svgData.Length != entry.svgDocLength)
                {
                    throw new InvalidDataException("An SVG document extends beyond the SVG table data.");
                }

                if (svgData[0] == (byte)'<')
                {
                    //should be plain-text
#if DEBUG
                    //string svgDataString = System.Text.Encoding.UTF8.GetString(svgData);
                    //dbugSaveAsHtml("svg" + i + ".html", svgDataString);
#endif
                }
                else
                {
                    _entries[i].compressed = true;
                }
            }
        }

        public void UnloadSvgData()
        {
            if (_dicSvgEntries != null)
            {
                _dicSvgEntries.Clear();
                _dicSvgEntries = null;
            }

            _loadedEntries = null;
        }

        public bool ReadSvgContent(ushort glyphIndex, System.Text.StringBuilder outputStBuilder)
        {
            Dictionary<ushort, int>? entries = System.Threading.Volatile.Read(ref _dicSvgEntries);
            if (entries == null)
            {
                var createdEntries = new Dictionary<ushort, int>();
                for (int i = 0; i < _entries.Length; ++i)
                {
                    createdEntries.Add(_entries[i].startGlyphID, i);
                }
                System.Threading.Interlocked.CompareExchange(ref _dicSvgEntries, createdEntries, null);
                entries = System.Threading.Volatile.Read(ref _dicSvgEntries);
            }

            if (entries!.TryGetValue(glyphIndex, out int entryIndex))
            {
                SvgDocumentEntry docEntry = _entries[entryIndex];

                if (docEntry.compressed)
                {
                    throw new OpenFontNotSupportedException();
                    //TODO: decompress this
                }

                outputStBuilder.Append(System.Text.Encoding.UTF8.GetString(docEntry.svgBuffer));
                return true;
            }
            return false;
        }
#if DEBUG
        static void dbugSaveAsHtml(string filename, string originalGlyphSvg)
        {
            //xmlns=\"http://www.w3.org/2000/svg\" version=\"1.1\"
            //test save the svg
            //save as html document for test 
            System.Text.StringBuilder stbuilder = new System.Text.StringBuilder();
            stbuilder.Append("<html><body>");

            //TODO: add exact SVG reader here
            //to view in WebBrowser -> we do Y-flip
            string modified = originalGlyphSvg.Replace("xmlns=\"http://www.w3.org/2000/svg\" version=\"1.1\">",
                 "xmlns=\"http://www.w3.org/2000/svg\" version=\"1.1\" width=\"800\" height=\"1600\"><g transform=\"scale(1,-1)\">"
                 ).Replace("</svg>", "</g></svg>");
            stbuilder.Append(modified);
            stbuilder.Append("</body></html>");
            File.WriteAllText(filename, stbuilder.ToString());
        }
#endif
        struct SvgDocumentEntry
        {
            public ushort startGlyphID;
            public ushort endGlyphID;
            public uint svgDocOffset;
            public uint svgDocLength;

            public byte[] svgBuffer;
            public bool compressed;

#if DEBUG
            public override string ToString()
            {
                return "startGlyphID:" + startGlyphID + "," +
                        "endGlyphID:" + endGlyphID + "," +
                        "svgDocOffset:" + svgDocOffset + "," +
                        "svgDocLength:" + svgDocLength;
            }
#endif
        }

    }
}