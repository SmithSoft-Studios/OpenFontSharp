import gzip
import struct
import sys

from fontTools import subset
from fontTools.ttLib import TTFont
from fontTools.varLib.instancer import instantiateVariableFont

font = TTFont(sys.argv[1], recalcTimestamp=False)
options = subset.Options()
options.name_IDs = ["*"]
options.name_legacy = True
options.name_languages = ["*"]
options.drop_tables += ["GSUB", "GPOS", "GDEF"]
subsetter = subset.Subsetter(options)
subsetter.populate(unicodes=[0x0069, 0x064B, 0x0653])
subsetter.subset(font)
for record in font["name"].names:
    replacement = {
        1: "OpenFontSharp Gvar Test",
        4: "OpenFontSharp Gvar Test Regular",
        6: "OpenFontSharp-Gvar-Test",
        16: "OpenFontSharp Gvar Test",
        17: "Regular",
        21: "OpenFontSharp Gvar Test",
        25: "OpenFontSharp-Gvar-Test",
    }.get(record.nameID)
    if replacement is not None:
        record.string = replacement.encode(record.getEncoding())
font.save(sys.argv[2], reorderTables=True)
instantiateVariableFont(font, {"wght": 400}, inplace=True)
with open(sys.argv[3], "wb") as output:
    with gzip.GzipFile(fileobj=output, mode="wb", mtime=0) as reference:
        reference.write(b"GVF1")
        glyph_order = font.getGlyphOrder()
        reference.write(struct.pack(">H", len(glyph_order)))
        for name in glyph_order:
            coordinates, endpoints, flags = font["glyf"][name].getCoordinates(font["glyf"])
            advance, bearing = font["hmtx"][name]
            reference.write(struct.pack(">HhHH", advance, bearing, len(endpoints), len(coordinates)))
            for endpoint in endpoints:
                reference.write(struct.pack(">H", endpoint))
            for (x, y), flag in zip(coordinates, flags):
                reference.write(struct.pack(">hhB", x, y, flag & 1))
