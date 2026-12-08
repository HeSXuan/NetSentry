from PIL import Image, ImageDraw, ImageFilter
import math
import os

SIZE = 1024
img = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
d = ImageDraw.Draw(img)

# Rounded dark panel with a subtle diagonal gradient.
panel = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
pd = ImageDraw.Draw(panel)
for y in range(SIZE):
    t = y / (SIZE - 1)
    r = int(8 + 8 * t)
    g = int(17 + 20 * t)
    b = int(34 + 30 * t)
    pd.line([(0, y), (SIZE, y)], fill=(r, g, b, 255))
mask = Image.new("L", (SIZE, SIZE), 0)
md = ImageDraw.Draw(mask)
md.rounded_rectangle([24, 24, SIZE - 24, SIZE - 24], radius=218, fill=255)
img.alpha_composite(Image.composite(panel, Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0)), mask))

# Ambient glow.
glow = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
gd = ImageDraw.Draw(glow)
gd.ellipse([-180, 420, 760, 1220], fill=(50, 225, 196, 52))
gd.ellipse([500, -230, 1250, 500], fill=(78, 126, 255, 60))
glow = glow.filter(ImageFilter.GaussianBlur(100))
img.alpha_composite(Image.composite(glow, Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0)), mask))

# Shield body.
shield = [
    (512, 120),
    (790, 220),
    (756, 470),
    (512, 775),
    (268, 470),
    (234, 220),
]
shield_layer = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
sd = ImageDraw.Draw(shield_layer)
sd.polygon(shield, fill=(11, 27, 46, 244))

# Shield gradient outline drawn with several passes.
def edge_color(t):
    return (
        int(73 + (82 - 73) * t),
        int(220 + (143 - 220) * t),
        int(193 + (255 - 193) * t),
        255,
    )

for i in range(18):
    t = i / 17
    scale = 1 - i * 0.001
    pts = [(512 + (x - 512) * scale, 470 + (y - 470) * scale) for x, y in shield]
    sd.line(pts + [pts[0]], fill=edge_color(t), width=18 - i, joint="curve")

# Inner shield line.
inner = [(512, 192), (710, 260), (682, 456), (512, 675), (342, 456), (314, 260)]
sd.line(inner + [inner[0]], fill=(63, 132, 177, 90), width=7, joint="curve")

# Network nodes inside the shield.
nodes = {
    "a": (410, 340),
    "b": (585, 300),
    "c": (618, 455),
    "d": (452, 520),
    "e": (330, 440),
}
links = [("a", "b"), ("b", "c"), ("c", "d"), ("d", "e"), ("e", "a"), ("a", "c"), ("b", "d")]
for start, end in links:
    sd.line([nodes[start], nodes[end]], fill=(74, 202, 198, 130), width=8)

# Glowing nodes.
for key, (x, y) in nodes.items():
    radius = 20 if key in ("a", "c") else 15
    sd.ellipse([x - radius - 8, y - radius - 8, x + radius + 8, y + radius + 8], fill=(78, 225, 193, 35))
    sd.ellipse([x - radius, y - radius, x + radius, y + radius], fill=(86, 232, 202, 255))
    sd.ellipse([x - 5, y - 5, x + 5, y + 5], fill=(240, 255, 252, 255))

img.alpha_composite(shield_layer)

# A clean checkmark overlapping the lower-right of the shield.
check = [(600, 600), (676, 678), (820, 500)]
for width, alpha, color in [(46, 45, (55, 215, 185)), (32, 255, (255, 255, 255))]:
    overlay = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
    od = ImageDraw.Draw(overlay)
    od.line(check, fill=(color[0], color[1], color[2], alpha), width=width, joint="curve")
    img.alpha_composite(overlay)

# Finish and export.
img = img.filter(ImageFilter.SMOOTH)
os.makedirs("src/NetSentry/Assets", exist_ok=True)
img.resize((512, 512), Image.Resampling.LANCZOS).save("src/NetSentry/Assets/app-icon.png")
img.save(
    "src/NetSentry/Assets/app.ico",
    sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)],
)
print("icon written")
