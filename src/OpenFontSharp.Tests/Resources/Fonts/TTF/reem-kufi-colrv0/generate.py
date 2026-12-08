import sys

from fontTools import subset
from fontTools.ttLib import TTFont
from fontTools.varLib.instancer import instantiateVariableFont

font = TTFont(sys.argv[1], recalcTimestamp=False)
instantiateVariableFont(font, {"wght": 400}, inplace=True)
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
        1: "OpenFontSharp COLRv0 Test",
        4: "OpenFontSharp COLRv0 Test Regular",
        6: "OpenFontSharp-COLRv0-Test",
        16: "OpenFontSharp COLRv0 Test",
        17: "Regular",
        21: "OpenFontSharp COLRv0 Test",
        25: "OpenFontSharp-COLRv0-Test",
    }.get(record.nameID)
    if replacement is not None:
        record.string = replacement.encode(record.getEncoding())
font.save(sys.argv[2], reorderTables=True)
