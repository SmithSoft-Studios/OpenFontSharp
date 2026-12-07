import sys
from fontTools.ttLib import TTFont

font = TTFont(sys.argv[1])
names = {
    1: "OpenFontSharp Cmap14 Test",
    3: "OpenFontSharp Cmap14 Test Regular",
    4: "OpenFontSharp Cmap14 Test Regular",
    6: "OpenFontSharp-Cmap14-Test",
    16: "OpenFontSharp Cmap14 Test",
    18: "OpenFontSharp Cmap14 Test Regular",
    21: "OpenFontSharp Cmap14 Test",
    25: "OpenFontSharp-Cmap14-Test",
}
for record in font["name"].names:
    if record.nameID in names:
        record.string = names[record.nameID].encode(record.getEncoding())
cff = font["CFF "].cff
cff.fontNames[0] = "OpenFontSharp-Cmap14-Test"
top = cff.topDictIndex[0]
top.FullName = "OpenFontSharp Cmap14 Test Regular"
top.FamilyName = "OpenFontSharp Cmap14 Test"
font.save(sys.argv[2])
