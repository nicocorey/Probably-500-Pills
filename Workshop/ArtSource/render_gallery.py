"""Render workshop layouts from the shipped sprites with integer scaling."""
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

WORKSHOP = Path(__file__).resolve().parents[1]
SPRITES = WORKSHOP.parent / "Mods/DreamDustPackaging/Textures/Items"
FONTS = Path("C:/Windows/Fonts")
GALLERY = WORKSHOP / "Gallery"
BG, PANEL, LINE = "#101820", "#1a2630", "#344853"
WHITE, MUTED, TEAL, GOLD = "#f5eedc", "#adbec5", "#82dbc9", "#ffc67d"

MEDICINES = [
    ("梦尘", "new_dream_dust", "份", (5, 10, 30), ("2×2", "2×3", "3×3")),
    ("梦魇尘", "nightmare_dust", "份", (5, 10, 15), ("2×1", "2×2", "3×2")),
    ("咖啡因药片", "caffeine_pill", "粒", (10, 20, 50), ("2×2", "2×3", "3×3")),
    ("芬太片", "phanta_pill", "粒", (10, 20, 50), ("2×2", "2×3", "3×3")),
    ("避孕药", "birth_control_pill", "粒", (10, 20, 50), ("2×2", "2×3", "3×3")),
    ("山奈德片", "zyanide_pill", "粒", (5, 10, 15), ("2×1", "2×2", "3×2")),
    ("奥克莫吸注射器", "nomore_injector", "支", (5, 10), ("2×4", "3×4")),
]


def font(size, face):
    return ImageFont.truetype(str(FONTS / face), size)


def label(draw, point, value, size, color=WHITE, anchor="la", face="msyhbd.ttc"):
    draw.text(point, value, font=font(size, face), fill=color, anchor=anchor)


def sprite(canvas, stem, capacity, x, y, scale, opened=False):
    key = f"{stem}_case_{capacity}"
    if stem != "nomore_injector":
        key += "_large"
    if opened:
        key += "_opened"
    with Image.open(SPRITES / f"{key}.png") as source:
        rgba = source.convert("RGBA")
    enlarged = rgba.resize((rgba.width * scale, rgba.height * scale), Image.Resampling.NEAREST)
    canvas.paste(enlarged, (x - enlarged.width // 2, y - enlarged.height // 2), enlarged)


def gallery(height, title, subtitle):
    im = Image.new("RGB", (1600, height), BG)
    draw = ImageDraw.Draw(im)
    draw.rectangle((70, 58, 121, 64), fill=TEAL)
    label(draw, (70, 82), title, 56)
    label(draw, (72, 157), subtitle, 25, MUTED, face="msyh.ttc")
    draw.line((70, 219, 1530, 219), fill=LINE, width=2)
    label(draw, (70, height - 48), "深空当铺：可能是500粒", 22, MUTED)
    return im, draw


def cover():
    with Image.open(WORKSHOP / "ArtSource/inspection-counter.png") as source:
        im = source.convert("RGB").resize((1024, 1024), Image.Resampling.LANCZOS)
    draw = ImageDraw.Draw(im)
    label(draw, (512, 91), "深空当铺：", 54, TEAL, anchor="ma")
    label(draw, (512, 158), "可能是500粒", 112, anchor="ma")
    label(draw, (512, 310), "7 种药物  ·  20 种包装", 31, WHITE, anchor="ma")
    layout = (
        ("caffeine_pill", 163, 523, 4),
        ("new_dream_dust", 390, 508, 5),
        ("phanta_pill", 636, 519, 4),
        ("birth_control_pill", 863, 523, 4),
        ("nightmare_dust", 213, 761, 5),
        ("nomore_injector", 512, 747, 4),
        ("zyanide_pill", 811, 761, 5),
    )
    highest_capacity = {stem: sizes[-1] for _, stem, _, sizes, _ in MEDICINES}
    assert {stem for stem, *_ in layout} == highest_capacity.keys()
    for stem, x, y, scale in layout:
        sprite(im, stem, highest_capacity[stem], x, y, scale)
    im.save(WORKSHOP / "preview.png", optimize=True)


def catalog():
    im, draw = gallery(1310, "包装规格一览", "7 种原版药物 · 20 种可分批存取的包装")
    columns = (585, 957, 1329)
    for x, name in zip(columns, ("小包装", "中包装", "大包装")):
        label(draw, (x, 239), name, 25, TEAL, anchor="ma")
    for row, (name, stem, unit, sizes, grids) in enumerate(MEDICINES):
        y = 287 + row * 132
        draw.rounded_rectangle((70, y, 1530, y + 119), radius=10, fill=PANEL)
        label(draw, (99, y + 40), name, 29)
        for index, x in enumerate(columns):
            if index >= len(sizes):
                label(draw, (x, y + 42), "—", 27, MUTED, anchor="ma")
                continue
            sprite(im, stem, sizes[index], x - 55, y + 60, 2 if stem != "nomore_injector" else 1)
            label(draw, (x + 4, y + 25), f"{sizes[index]}{unit}装", 28)
            label(draw, (x + 5, y + 70), f"{grids[index]} 格", 22, MUTED, face="msyh.ttc")
    im.save(GALLERY / "01-packaging-catalog.png", optimize=True)


def seals():
    im, draw = gallery(1000, "未开封与已开封", "查看或整理盒内物品时保留封签 · 第一次取出药物后切换外观")
    examples = [
        ("梦尘 · 30份装", "new_dream_dust", 30),
        ("咖啡因药片 · 20粒装", "caffeine_pill", 20),
        ("芬太片 · 50粒装", "phanta_pill", 50),
    ]
    for i, (name, stem, capacity) in enumerate(examples):
        left = 70 + 497 * i
        draw.rounded_rectangle((left, 261, left + 466, 724), radius=12, fill=PANEL, outline=LINE, width=2)
        label(draw, (left + 233, 292), name, 29, anchor="ma")
        sprite(im, stem, capacity, left + 122, 491, 4)
        sprite(im, stem, capacity, left + 346, 491, 4, opened=True)
        label(draw, (left + 233, 479), "→", 34, MUTED, anchor="ma", face="msyh.ttc")
        label(draw, (left + 122, 641), "未开封", 26, TEAL, anchor="ma")
        label(draw, (left + 346, 641), "已开封", 26, GOLD, anchor="ma")
    draw.rounded_rectangle((70, 765, 1530, 900), radius=12, fill="#243a3e")
    label(draw, (109, 796), "未开封整盒交易报价 +5%", 33, TEAL)
    label(draw, (110, 850), "取出后可补装，原封签不会恢复。", 25, WHITE, face="msyh.ttc")
    im.save(GALLERY / "02-sealed-and-opened.png", optimize=True)


def workflow():
    im, draw = gallery(940, "生产、搜刮与交货", "盒内装着原版药物，可以拆分取用，也可以整盒交易。")
    cards = [
        ("生产整盒", "caffeine_pill", 50, TEAL,
         ("在化学制剂成型机选择原版配方。", "包装栏装入 1–3 个模组解锁规格。", "装满 4 个，且盒内平均纯度达 99%，", "产出的整盒可获得奢侈品标签。")),
        ("搜刮与购买", "birth_control_pill", 50, GOLD,
         ("指定物资箱和部分卖家偶尔出现整盒。", "拾荒客可能带避孕药盒。", "扒手可能带咖啡因药片盒。", "搜刮和二手货的余量从 1 份到满装。")),
        ("交付梦尘", "new_dream_dust", 30, TEAL,
         ("卡特尔每周交货时可提交梦尘盒。", "按实交数量和纯度结算。", "盒内药物交完后，空盒一并收走。", "伦警官剧情模组也支持整盒交货。")),
    ]
    for i, (title, stem, count, color, copy) in enumerate(cards):
        x = 70 + i * 497
        draw.rounded_rectangle((x, 256, x + 466, 832), radius=12, fill=PANEL, outline=LINE, width=2)
        draw.rectangle((x + 30, 290, x + 79, 295), fill=color)
        label(draw, (x + 30, 315), title, 34)
        sprite(im, stem, count, x + 233, 498, 4)
        draw.line((x + 30, 625, x + 436, 625), fill=LINE, width=2)
        for j, line in enumerate(copy):
            label(draw, (x + 30, 647 + j * 38), line, 22, WHITE, face="msyh.ttc")
    im.save(GALLERY / "03-how-it-works.png", optimize=True)


def full_seal_comparison():
    english_names = ("Dream Dust", "Nightmare Dust", "Caffeine Pill", "Phanta Pill",
                     "Birth Control Pill", "Zyanide Pill", "Nomore Injector")
    english_units = {"份": "vials", "粒": "tablets", "支": "injectors"}
    im, draw = gallery(1530, "未开封与已开封 · 完整对照", "Unopened and opened package sprites · All 20 pack sizes")
    centers = (500, 890, 1280)
    for x, heading in zip(centers, ("小包装 / Small", "中包装 / Medium", "大包装 / Large")):
        label(draw, (x, 235), heading, 26, TEAL, anchor="ma")
        label(draw, (x - 81, 280), "未开封 / Unopened", 18, TEAL, anchor="ma")
        label(draw, (x + 81, 280), "已开封 / Opened", 18, GOLD, anchor="ma")

    pairs = 0
    for index, ((name, stem, unit, sizes, _), english) in enumerate(zip(MEDICINES, english_names, strict=True)):
        y = 315 + 164 * index
        draw.rounded_rectangle((70, y, 1530, y + 154), radius=10, fill=PANEL)
        label(draw, (96, y + 49), name, 28)
        label(draw, (97, y + 89), english, 21, MUTED, face="bahnschrift.ttf")
        for x, size in zip(centers, sizes):
            scale = 2 if stem == "nomore_injector" else 3
            sprite(im, stem, size, x - 81, y + 66, scale)
            sprite(im, stem, size, x + 81, y + 66, scale, opened=True)
            label(draw, (x, y + 54), "→", 19, MUTED, anchor="ma", face="msyh.ttc")
            label(draw, (x, y + 127), f"{size}{unit}装 / {size} {english_units[unit]}", 19, WHITE, anchor="ma")
            pairs += 1
    assert pairs == 20
    label(draw, (1530, im.height - 48), "Probably Stolen: Maybe 500 Pills", 22, MUTED,
          anchor="ra", face="bahnschrift.ttf")
    output = WORKSHOP / "Discord"
    output.mkdir(exist_ok=True)
    im.save(output / "all-unopened-and-opened.png", optimize=True)


if __name__ == "__main__":
    cover()
    catalog()
    seals()
    workflow()
    full_seal_comparison()
