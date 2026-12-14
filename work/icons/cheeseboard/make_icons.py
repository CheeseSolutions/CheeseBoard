"""Draft CheeseBoard icon concepts (python with shapely: python make_icons.py <out-dir>) in the CheeseHub icon language (five colour roles, glyph cut out, no margin)."""
import math
import sys
from pathlib import Path

from shapely import affinity
from shapely.geometry import LineString, Point, Polygon, box
from shapely.ops import unary_union

OUT = Path(sys.argv[1])
OUT.mkdir(parents=True, exist_ok=True)

RIM = 34  # rim width at the 1024 canvas (> 1/32)
STYLE = """  <style>
    .body { fill: #fccc41; }
    .rim { fill: #e88a01; }
    .shadow { fill: #bd6b01; }
    .hole { fill: #f69d04; }
    .highlight { fill: #f9e5ba; }
  </style>"""


def circle(x, y, r):
    return Point(x, y).buffer(r, quad_segs=24)


def path_d(geom):
    if geom.is_empty:
        return ""
    polys = [geom] if geom.geom_type == "Polygon" else [g for g in getattr(geom, "geoms", []) if g.geom_type == "Polygon"]
    parts = []
    for p in polys:
        for ring in [p.exterior, *p.interiors]:
            pts = list(ring.coords)[:-1]
            parts.append("M" + " L".join(f"{x:.1f},{y:.1f}" for x, y in pts) + " Z")
    return " ".join(parts)


def holes_layers(body, holes):
    """Cheese holes: a rim ring, a shaded inside (upper left), the hole, a lit edge (lower right)."""
    rim, shadow, hole, light = [], [], [], []
    for (x, y, r) in holes:
        ring = circle(x, y, r + RIM * 0.7)
        rim.append(ring)
        shadow.append(circle(x, y, r))
        hole.append(circle(x, y, r).intersection(circle(x + r * 0.22, y + r * 0.22, r)))
        lit = circle(x + r * 0.12, y + r * 0.12, r + RIM * 1.25).difference(ring)
        light.append(lit.intersection(box(x - r * 0.1, y - r * 0.1, x + 2 * r, y + 2 * r)))
    clip = lambda g: unary_union(g).intersection(body) if g else Polygon()
    return clip(rim), clip(shadow), clip(hole), clip(light)


def compose(name, silhouette, glyph, holes, bite=None, rationale=""):
    """silhouette: the cheese; glyph: the transparent cut-out; holes: (x, y, r); bite: (x, y, r) taken off the left."""
    if bite:
        silhouette = silhouette.difference(circle(*bite))
    glyph_rim = glyph.buffer(RIM, quad_segs=16) if not glyph.is_empty else Polygon()
    outer = silhouette.difference(glyph)
    body = silhouette.buffer(-RIM, quad_segs=16).difference(glyph_rim)
    # The cheese's side: a darker band along the bottom-right edges, under the body.
    side = silhouette.difference(affinity.translate(silhouette, -RIM * 0.9, -RIM * 0.9)).buffer(0).difference(glyph)
    side = side.intersection(silhouette.buffer(-RIM * 0.3))
    hrim, hshadow, hhole, hlight = holes_layers(body, holes)
    lights = [hlight]
    if bite:
        bx, by, br = bite
        lit = circle(bx, by, br + RIM * 2.1).difference(circle(bx, by, br + RIM * 1.0))
        lights.append(lit.intersection(body).intersection(box(bx, by - 2 * br, bx + 2 * br, by + 2 * br)))
    light = unary_union(lights)
    layers = [("rim", outer), ("shadow", side), ("body", body), ("highlight", light), ("rim", hrim), ("shadow", hshadow), ("hole", hhole)]
    # Fit: the artwork fills the canvas along its longer side, centred along the other.
    minx, miny, maxx, maxy = silhouette.bounds
    scale = 1024 / max(maxx - minx, maxy - miny)
    dx = (1024 - (maxx - minx) * scale) / 2 - minx * scale
    dy = (1024 - (maxy - miny) * scale) / 2 - miny * scale
    out = [f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1024 1024" width="1024" height="1024">', STYLE]
    for role, geom in layers:
        g = affinity.translate(affinity.scale(geom, scale, scale, origin=(0, 0)), dx, dy)
        d = path_d(g)
        if d:
            out.append(f'  <path class="{role}" fill-rule="evenodd" d="{d}"/>')
    out.append("</svg>\n")
    (OUT / f"{name}.svg").write_text("\n".join(out))
    return name, rationale


def rounded(poly, r):
    return poly.buffer(-r, quad_segs=16).buffer(r, quad_segs=16)


concepts = []

# 1. Trace: a CheeseGit-like diamond slice with a perfboard trace cut out (two pads, a 45° bend).
diamond = rounded(affinity.rotate(box(0, 0, 720, 720), 45, origin=(360, 360)), 60)
trace = unary_union([
    LineString([(250, 470), (360, 360), (360, 150)]).buffer(30, cap_style="round", join_style="mitre"),
    circle(250, 470, 66), circle(360, 150, 66), circle(470, 470, 66),
    LineString([(360, 360), (470, 470)]).buffer(30, cap_style="round"),
])
concepts.append(compose("concept-1", diamond, trace, [(160, 360, 44), (560, 340, 52), (520, 560, 40)], bite=(-150, 360, 140),
                        rationale="Trace: the suite's diamond slice (like CheeseGit) with a perfboard trace cut out: three pads, one 45° bend."))

# 2. Resistor: the classic wedge with a resistor cut out diagonally; its colour bands are cheese bridges.
wedge = rounded(Polygon([(0, 640), (1000, 640), (1000, 380), (760, 120), (0, 300)]), 40)
resistor = unary_union([
    rounded(box(330, 360, 690, 500), 60),
    box(170, 418, 340, 442), box(680, 418, 860, 442),
])
bands = unary_union([box(x, 340, x + 34, 520) for x in (420, 500, 580)])
resistor = resistor.difference(bands)
concepts.append(compose("concept-2", wedge, resistor, [(150, 520, 48), (880, 520, 38), (820, 270, 34)], bite=(-60, 420, 120),
                        rationale="Resistor: the classic wedge with a resistor cut out; its colour bands are bridges of cheese."))

# 3. Perfboard: a slice whose holes are a perfboard grid, two of them joined by a cut-out wire.
slab = rounded(Polygon([(0, 120), (1000, 0), (1000, 760), (0, 880)]), 60)
grid = [(x, y, 46) for x in (250, 450, 650, 850) for y in (300, 560)]
grid = [g for g in grid if (g[0], g[1]) not in {(250, 560), (650, 300)}]
wire = unary_union([
    LineString([(250, 560), (450, 760 - 200 + 0), (650, 300)]).buffer(28, cap_style="round", join_style="round"),
    circle(250, 560, 62), circle(650, 300, 62),
])
concepts.append(compose("concept-3", slab, wire, [(x, y, r) for (x, y, r) in grid if Point(x, y).distance(wire) > 110],
                        bite=(-120, 520, 150),
                        rationale="Perfboard: a slab of cheese whose holes are a perfboard grid; two of them joined by a cut-out wire."))

# 4. Chip: the cheese is a DIP chip: legs along both sides, the bite is pin 1's notch, a cheese hole or two.
chip = rounded(box(160, 120, 864, 904), 50)
legs = unary_union([box(40, y, 200, y + 90) for y in (200, 380, 560, 740)] + [box(824, y, 984, y + 90) for y in (200, 380, 560, 740)])
dip = unary_union([chip, legs])
notch = Point(512, 120).buffer(110, quad_segs=24)
concepts.append(compose("concept-4", dip.difference(notch), Polygon(), [(400, 420, 70), (640, 640, 56), (420, 720, 40)],
                        rationale="Chip: the cheese is a DIP chip: legs along both sides, pin 1's notch is the bite, cheese holes on top."))

(OUT / "README.md").write_text("# CheeseBoard icon concepts\n\nDrafts for sign-off (the `design-icon` skill); none is in the app.\n\n" +
                               "\n".join(f"- `{n}.svg`: {r}" for n, r in concepts) + "\n")
print("\n".join(n for n, _ in concepts))
