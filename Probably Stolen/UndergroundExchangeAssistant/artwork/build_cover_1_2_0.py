from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

SIZE = 512
SCALE = 2
img = Image.new('RGB', (SIZE, SIZE), '#20212a')
d = ImageDraw.Draw(img)

# Restrained, hand-authored palette matching the mod's paper and ink.
ink = '#292331'
ink_light = '#514455'
rose = '#bd9f9e'
rose_light = '#dfbfad'
paper = '#e2c99e'
paper_dark = '#bd9d78'
teal = '#416d68'
teal_light = '#649083'
teal_dark = '#294b4a'
metal = '#7f8580'
metal_light = '#c2bca7'
blue = '#547990'
green = '#73885e'
cream = '#f1d9a5'

# Frame and dark shop wall.
d.rectangle((0, 0, 511, 511), fill='#171820')
d.rectangle((12, 12, 499, 499), fill='#22232c', outline='#8a604a', width=4)
d.rectangle((19, 19, 492, 492), outline='#453642', width=2)
# Sparse block-built shelves and wall panels.
for rect, color in [
    ((30, 142, 112, 158), '#34323a'), ((30, 162, 100, 174), '#3b3538'),
    ((400, 143, 478, 156), '#363139'), ((414, 163, 478, 176), '#3d3539'),
    ((34, 185, 97, 194), '#39343a'), ((417, 186, 476, 195), '#38333b'),
    ((28, 126, 116, 130), '#856145'), ((397, 126, 481, 130), '#856145'),
]:
    d.rectangle(rect, fill=color)
# A few pixel-like stock silhouettes on the shelves.
for x, y, w, h, color in [
    (45, 117, 21, 28, '#4f665e'), (73, 121, 28, 24, '#566d63'),
    (432, 116, 17, 29, '#5a6770'), (455, 120, 21, 25, '#786149'),
    (46, 166, 18, 8, '#b58a56'), (84, 165, 12, 9, '#73865a'),
    (438, 165, 19, 10, '#75865b'), (464, 166, 12, 9, '#b88855'),
]:
    d.rectangle((x, y, x + w, y + h), fill=color)

# Header sign with crisp editorial typography.
d.rectangle((28, 27, 484, 112), fill=ink, outline='#936a4a', width=3)
d.rectangle((34, 33, 478, 106), outline='#65505b', width=2)
font_path = 'C:/Windows/Fonts/msyhbd.ttc'
title_font = ImageFont.truetype(font_path, 38)
sub_font = ImageFont.truetype(font_path, 13)
title = '地下交易材料单'
b = d.textbbox((0, 0), title, font=title_font, stroke_width=0)
tw = b[2] - b[0]
d.text(((SIZE - tw) // 2, 42), title, font=title_font, fill=cream)
sub = '黑市委托  /  夜间清洁结算'
b = d.textbbox((0, 0), sub, font=sub_font)
sw = b[2] - b[0]
d.text(((SIZE - sw) // 2, 88), sub, font=sub_font, fill=rose_light)
# Header divider.
d.rectangle((40, 122, 472, 125), fill='#9b7250')

# Floor and background shadows.
d.rectangle((25, 455, 487, 484), fill='#302934')
d.rectangle((25, 455, 487, 459), fill='#77553f')
d.rectangle((36, 472, 108, 476), fill='#77553f')
d.rectangle((398, 472, 474, 476), fill='#77553f')

# Industrial trash bin, built from flat pixel-art blocks.
d.rectangle((143, 179, 370, 207), fill=teal_dark, outline='#182d30', width=3)
d.rectangle((132, 194, 381, 219), fill=teal, outline='#182d30', width=3)
d.rectangle((142, 219, 371, 442), fill=teal, outline='#182d30', width=3)
d.rectangle((153, 229, 360, 433), fill='#47746c')
# Lid seams and side panels.
d.rectangle((151, 202, 362, 208), fill=teal_light)
d.rectangle((156, 236, 164, 423), fill=teal_dark)
d.rectangle((349, 236, 357, 423), fill=teal_dark)
d.rectangle((173, 237, 180, 419), fill='#548176')
d.rectangle((333, 237, 340, 419), fill='#548176')
d.rectangle((198, 215, 315, 222), fill='#2d4c4b')
d.rectangle((210, 181, 303, 188), fill='#6f8278')
# Rivets and small worn pixels.
for x, y in [(145, 205), (366, 205), (151, 229), (361, 229), (151, 428), (360, 428)]:
    d.rectangle((x, y, x + 5, y + 5), fill='#c09059')
for x, y in [(167, 250), (340, 264), (167, 369), (339, 395), (185, 427), (327, 228)]:
    d.rectangle((x, y, x + 5, y + 4), fill='#985b42')

# Paper list taped to the bin front.
d.rectangle((188, 241, 326, 389), fill=ink, outline='#253334', width=3)
d.rectangle((194, 247, 320, 383), fill=paper, outline=paper_dark, width=2)
d.rectangle((203, 238, 219, 251), fill=rose)
d.rectangle((295, 378, 313, 391), fill=rose)
d.rectangle((204, 257, 310, 278), fill=rose)
label_font = ImageFont.truetype(font_path, 14)
d.text((218, 259), '材料清单', font=label_font, fill=ink)
# Three rows, each with a checked square and a simple material glyph.
for y in (290, 320, 350):
    d.rectangle((204, y, 216, y + 12), outline=ink_light, width=2)
    d.rectangle((224, y + 4, 232, y + 8), fill=ink_light)
# Filter cartridge glyph.
d.rectangle((240, 287, 253, 304), fill=metal_light, outline=ink, width=2)
d.rectangle((238, 287, 255, 292), fill=blue)
d.rectangle((242, 300, 251, 304), fill=metal)
# Green electronic module glyph.
d.rectangle((239, 317, 255, 331), fill=green, outline=ink, width=2)
d.rectangle((243, 320, 248, 325), fill='#252a30')
for x in (241, 247, 253): d.rectangle((x, 330, x + 2, 334), fill='#c39250')
# A generic damaged module / parts glyph.
d.rectangle((239, 347, 255, 360), fill='#68704f', outline=ink, width=2)
d.rectangle((242, 350, 248, 353), fill='#c18b58')
d.rectangle((251, 355, 254, 359), fill=rose)
# Paper footer rules.
d.rectangle((264, 291, 307, 294), fill='#998568')
d.rectangle((264, 300, 300, 303), fill='#b49b77')
d.rectangle((264, 321, 307, 324), fill='#998568')
d.rectangle((264, 331, 294, 334), fill='#b49b77')
d.rectangle((264, 351, 307, 354), fill='#998568')
d.rectangle((264, 361, 298, 364), fill='#b49b77')

# Two recognizable supplies staged at the bin's base.
# Water filter cartridge on the left.
d.rectangle((70, 382, 103, 434), fill=metal, outline=ink, width=3)
d.rectangle((75, 374, 98, 387), fill=blue, outline=ink, width=2)
d.rectangle((75, 391, 98, 395), fill=metal_light)
d.rectangle((77, 402, 96, 405), fill='#686d6c')
d.rectangle((77, 417, 96, 421), fill='#686d6c')
d.rectangle((75, 432, 98, 438), fill=ink_light)
# Circuit board on the right.
d.rectangle((407, 389, 451, 429), fill=green, outline=ink, width=3)
d.rectangle((416, 396, 431, 407), fill='#272a31', outline='#b68c51', width=2)
for x in (411, 423, 435, 447): d.rectangle((x, 429, x + 3, 435), fill='#c59653')
d.rectangle((413, 405, 418, 416), fill='#8e9a63')
d.rectangle((433, 400, 443, 405), fill='#8e9a63')
# Small material arrows point toward the checklist.
d.rectangle((112, 402, 125, 406), fill=rose_light)
d.polygon([(125, 398), (132, 404), (125, 410)], fill=rose_light)
d.rectangle((379, 406, 390, 410), fill=rose_light)
d.polygon([(378, 402), (371, 408), (378, 414)], fill=rose_light)

# Bottom label strip.
d.rectangle((94, 447, 418, 475), fill=ink, outline='#9b7250', width=2)
footer_font = ImageFont.truetype(font_path, 13)
footer = '投入垃圾桶  →  夜间结算'
b = d.textbbox((0, 0), footer, font=footer_font)
fw = b[2] - b[0]
d.text(((SIZE - fw) // 2, 452), footer, font=footer_font, fill=cream)

# Scale with nearest-neighbour to keep intentionally crisp pixel clusters.
img = img.resize((SIZE * SCALE, SIZE * SCALE), Image.Resampling.NEAREST)
out = Path(__file__).with_name('preview-1.2.0.png')
img.save(out, format='PNG', optimize=True)
print(f'{out} {img.width}x{img.height} {out.stat().st_size} bytes')

