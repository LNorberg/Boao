#!/usr/bin/env python3
"""Build Boao's map assets from public-domain geodata.

Inputs
  tools/mapgen/regions_src.json   hand-authored regions: names, climate, anchor points
  Natural Earth 1:10m vectors     land, coastline, rivers, lakes (public domain)
  ETOPO1 elevation (NOAA)         2 arc-minute subset via ERDDAP (public domain)

Outputs
  data/map/regions.json           region data for the simulation (neighbours, label positions, area)
  game/assets/map/terrain.jpg     painted relief map
  game/assets/map/regions.png     region ID raster: 0 = water, 1..254 = region index + 1, 255 = out of play

Downloads are cached in tools/mapgen/.cache (git-ignored).
Requires Python 3.10+, numpy, pillow, scipy and scikit-image.

    python3 tools/mapgen/build_map.py [--preview out.png]
"""

from __future__ import annotations

import argparse
import json
import math
import sys
import urllib.request
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter
from scipy import ndimage
from skimage.graph import MCP_Geometric

ROOT = Path(__file__).resolve().parents[2]
HERE = Path(__file__).resolve().parent
CACHE = HERE / ".cache"

# --- Projection: equirectangular, longitude scaled by cos(28.5°) so shapes look right mid-map.
LON0, LON1, LAT0, LAT1 = 24.0, 54.0, 18.0, 39.0
PPD = 100                                  # pixels per degree of latitude
KX = math.cos(math.radians(28.5))
W = round((LON1 - LON0) * KX * PPD)
H = round((LAT1 - LAT0) * PPD)
SS = 2                                     # supersampling for vector line work

NE = "https://raw.githubusercontent.com/nvkelso/natural-earth-vector/master/geojson"
SOURCES = {
    "land.geojson": f"{NE}/ne_10m_land.geojson",
    "coastline.geojson": f"{NE}/ne_10m_coastline.geojson",
    "rivers.geojson": f"{NE}/ne_10m_rivers_lake_centerlines.geojson",
    "lakes.geojson": f"{NE}/ne_10m_lakes.geojson",
    "etopo.csv": "https://coastwatch.pfeg.noaa.gov/erddap/griddap/etopo180.csv"
                 "?altitude%5B(13):2:(41)%5D%5B(23):2:(55)%5D",
}

# Modern features that did not exist in antiquity.
EXCLUDED_RIVER_WORDS = ("canal", "channel")
EXCLUDED_LAKES = {"Great Bitter Lake", "Lake Razazah"}   # plus every reservoir
MAJOR_RIVERS = {"Nile", "El Bahr el Abyad", "Rosetta Branch", "Damietta Branch", "Euphrates",
                "Firat", "Al Furat", "Tigris", "Dicle", "Shatt al Arab"}

INK = (92, 74, 54)
RIVER = (64, 98, 128)


def to_px(lon, lat, scale=1.0):
    return ((lon - LON0) * KX * PPD * scale, (LAT1 - lat) * PPD * scale)


def fetch(name: str) -> Path:
    CACHE.mkdir(exist_ok=True)
    path = CACHE / name
    if not path.exists():
        print(f"  downloading {name} ...", flush=True)
        tmp = path.with_suffix(".part")
        urllib.request.urlretrieve(SOURCES[name], tmp)
        tmp.rename(path)
    return path


def load_geojson(name):
    with open(fetch(name), encoding="utf-8") as f:
        return json.load(f)["features"]


def rings(geom):
    """Yields (exterior, holes) for polygon geometries."""
    if geom is None:
        return
    if geom["type"] == "Polygon":
        yield geom["coordinates"][0], geom["coordinates"][1:]
    elif geom["type"] == "MultiPolygon":
        for poly in geom["coordinates"]:
            yield poly[0], poly[1:]


def lines(geom):
    if geom is None:
        return
    if geom["type"] == "LineString":
        yield geom["coordinates"]
    elif geom["type"] == "MultiLineString":
        yield from geom["coordinates"]


def near_bbox(coords, margin=2.0):
    return any(LON0 - margin <= c[0] <= LON1 + margin and LAT0 - margin <= c[1] <= LAT1 + margin
               for c in coords)


# ----------------------------------------------------------------------------- elevation

def load_elevation() -> np.ndarray:
    """ETOPO1 sampled bilinearly onto the output grid (metres; negative = sea depth)."""
    data = np.loadtxt(fetch("etopo.csv"), delimiter=",", skiprows=2, dtype=np.float64)
    lats = np.unique(data[:, 0])
    lons = np.unique(data[:, 1])
    grid = np.full((lats.size, lons.size), np.nan)
    li = np.searchsorted(lats, data[:, 0])
    lo = np.searchsorted(lons, data[:, 1])
    grid[li, lo] = data[:, 2]

    ys, xs = np.mgrid[0:H, 0:W].astype(np.float64)
    lon = LON0 + (xs + 0.5) / (KX * PPD)
    lat = LAT1 - (ys + 0.5) / PPD
    fi = (lat - lats[0]) / (lats[1] - lats[0])
    fj = (lon - lons[0]) / (lons[1] - lons[0])
    return ndimage.map_coordinates(grid, [fi, fj], order=1, mode="nearest").astype(np.float32)


# ----------------------------------------------------------------------------- masks

def rasterize_polygons(features, keep=lambda p: True, scale=1) -> np.ndarray:
    img = Image.new("L", (W * scale, H * scale), 0)
    draw = ImageDraw.Draw(img)
    for f in features:
        if not keep(f["properties"]):
            continue
        for ext, holes in rings(f["geometry"]):
            if not near_bbox(ext, margin=15):
                continue
            draw.polygon([to_px(x, y, scale) for x, y, *_ in ext], fill=255)
            for hole in holes:
                draw.polygon([to_px(x, y, scale) for x, y, *_ in hole], fill=0)
    return np.asarray(img) > 127


def lake_kept(p) -> bool:
    return p.get("featurecla") != "Reservoir" and p.get("name") not in EXCLUDED_LAKES


def river_kept(p) -> bool:
    name = (p.get("name") or "").lower()
    return not any(w in name for w in EXCLUDED_RIVER_WORDS) and "ismailiya" not in name


def smooth_noise(rng: np.random.Generator, cells: int, octaves=3) -> np.ndarray:
    """Fractal value noise in [-1, 1] at output resolution."""
    total = np.zeros((H, W), np.float32)
    amp, norm = 1.0, 0.0
    for o in range(octaves):
        n = cells * (2 ** o)
        small = rng.uniform(-1, 1, (max(2, round(n * H / W)), n)).astype(np.float32)
        big = np.asarray(Image.fromarray(small, mode="F").resize((W, H), Image.BICUBIC))
        total += amp * big
        norm += amp
        amp *= 0.5
    return np.clip(total / norm, -1, 1)


def blur(mask: np.ndarray, radius: float) -> np.ndarray:
    return ndimage.gaussian_filter(mask.astype(np.float32), radius)


# ----------------------------------------------------------------------------- regions

def build_regions(src, land: np.ndarray, elev: np.ndarray, rng) -> np.ndarray:
    """Assigns land to regions by travel cost from their anchors, so ridges become borders.

    Travel costs are computed at reduced resolution for speed, then upsampled smoothly.
    """
    regions = src["regions"]
    if len(regions) > 254:
        sys.exit("At most 254 regions fit in the ID raster.")

    f = 3  # downsampling factor for the cost computation
    h, w = H // f, W // f
    land_s = np.asarray(Image.fromarray(land.astype(np.uint8) * 255).resize((w, h), Image.BILINEAR)) > 100
    land_s = ndimage.binary_closing(land_s, iterations=2) | land_s   # bridge lakes and narrow straits
    elev_s = np.asarray(Image.fromarray(np.maximum(elev, 0)).resize((w, h), Image.BILINEAR))

    # Cost of crossing a cell: flat ground is cheap, steep ground and high passes cost more,
    # open sea is very expensive (but not impossible, so islands still get an owner).
    gy, gx = np.gradient(elev_s, 111320.0 * f / PPD)
    slope = np.hypot(gx, gy)
    noise = smooth_noise(rng, 40, 3)
    noise_s = np.asarray(Image.fromarray(noise).resize((w, h), Image.BILINEAR))
    cost = (1.0 + 60.0 * slope + elev_s / 2500.0) * (1.0 + 0.35 * noise_s)
    cost = np.where(land_s, cost, 25.0).astype(np.float64)

    # Score each region at low resolution, then upsample its score smoothly (over a gently warped
    # grid) and take the minimum at full resolution, so borders are smooth curves, not stair-steps.
    yy, xx = np.mgrid[0:H, 0:W].astype(np.float32)
    gx_full = (xx + 0.5) / f - 0.5 + 2.0 * smooth_noise(rng, 60, 2)
    gy_full = (yy + 0.5) / f - 0.5 + 2.0 * smooth_noise(rng, 60, 2)
    coords = [np.clip(gy_full, 0, h - 1), np.clip(gx_full, 0, w - 1)]

    def upsample(a):
        return ndimage.map_coordinates(a.astype(np.float32), coords, order=1, mode="nearest")

    ys, xs = np.mgrid[0:h, 0:w].astype(np.float32)
    best = np.full((H, W), np.inf, np.float32)
    ids = np.zeros((H, W), np.int32)
    slack = np.full((h, w), np.inf, np.float32)    # min over regions of (distance to anchor - reach), px
    for i, r in enumerate(regions):
        starts = []
        near = np.full((h, w), np.inf, np.float32)
        for lon, lat in r["anchors"]:
            ax, ay = to_px(lon, lat, 1.0 / f)
            starts.append((min(h - 1, max(0, round(ay))), min(w - 1, max(0, round(ax)))))
            near = np.minimum(near, np.hypot(xs - ax, ys - ay))
        costs, _ = MCP_Geometric(cost).find_costs(starts)
        score = upsample(costs / r.get("pull", 1.0))
        better = score < best
        best[better] = score[better]
        ids[better] = i + 1
        slack = np.minimum(slack, near - r.get("reach", 2.0) * PPD / f)

    # In play: within reach of any region's anchors (ragged edge), with enclosed holes filled.
    warp = smooth_noise(rng, 14, 4)
    warp_s = np.asarray(Image.fromarray(warp).resize((w, h), Image.BILINEAR)) * (60.0 / f)
    in_play = upsample(ndimage.binary_fill_holes(slack + warp_s <= 0).astype(np.float32)) > 0.5
    in_play = ndimage.binary_fill_holes(in_play) & land
    ids = np.where(land, np.where(in_play, ids, 255), 0).astype(np.int32)

    # Remove stray fragments: any piece of a region that is not its largest piece and that touches
    # another region is handed to its neighbours. Detached islands (no land contact) stay.
    for rid in range(1, len(regions) + 1):
        labels, n = ndimage.label(ids == rid)
        if n <= 1:
            continue
        sizes = ndimage.sum_labels(np.ones_like(labels), labels, range(1, n + 1))
        keep = 1 + int(np.argmax(sizes))
        for comp in range(1, n + 1):
            if comp == keep:
                continue
            piece = labels == comp
            ring = ndimage.binary_dilation(piece) & ~piece
            neighbours = ids[ring]
            neighbours = neighbours[(neighbours > 0) & (neighbours != rid)]
            if neighbours.size:
                ids[piece] = np.bincount(neighbours).argmax()
    return ids


def adjacency(ids: np.ndarray, min_border_px=8):
    pairs = {}
    for a, b in ((ids[:, :-1], ids[:, 1:]), (ids[:-1, :], ids[1:, :])):
        m = (a != b) & (a > 0) & (a < 255) & (b > 0) & (b < 255)
        lo = np.minimum(a[m], b[m])
        hi = np.maximum(a[m], b[m])
        keys, counts = np.unique(lo * 256 + hi, return_counts=True)
        for k, c in zip(keys, counts):
            pairs[int(k)] = pairs.get(int(k), 0) + int(c)
    return {(k // 256 - 1, k % 256 - 1) for k, c in pairs.items() if c >= min_border_px}


def label_points(ids, count):
    """Pole of inaccessibility per region: the interior pixel farthest from its border."""
    out = {}
    for rid in range(1, count + 1):
        mask = ids == rid
        if not mask.any():
            continue
        sl = ndimage.find_objects(mask.astype(np.int8))[0]
        sub = np.pad(mask[sl], 1)
        dist = ndimage.distance_transform_edt(sub)
        y, x = np.unravel_index(np.argmax(dist), dist.shape)
        out[rid - 1] = (int(x - 1 + sl[1].start), int(y - 1 + sl[0].start))
    return out


def areas_km2(ids, count):
    lat = LAT1 - (np.arange(H) + 0.5) / PPD
    km_y = 111.32 / PPD
    km_x = 111.32 * np.cos(np.radians(lat)) / (KX * PPD)
    px_area = (km_y * km_x)[:, None] * np.ones((1, W))
    sums = ndimage.sum_labels(px_area, ids, range(1, count + 1))
    return [round(float(s)) for s in sums]


# ----------------------------------------------------------------------------- painting

def lerp_palette(values: np.ndarray, stops) -> np.ndarray:
    xs = [s[0] for s in stops]
    out = np.empty(values.shape + (3,), np.float32)
    for c in range(3):
        out[..., c] = np.interp(values, xs, [s[1][c] / 255 for s in stops])
    return out


def paint_terrain(elev, land, lakes, rivers_mask, rng) -> Image.Image:
    sea = ~land
    lat = (LAT1 - (np.arange(H) + 0.5) / PPD)[:, None] * np.ones((1, W))
    lon = (LON0 + (np.arange(W) + 0.5) / (KX * PPD))[None, :] * np.ones((H, 1))

    # Relief shading, light from the north-west.
    e = ndimage.gaussian_filter(np.where(land, np.maximum(elev, -50), 0), 0.8)
    step = 111320.0 / PPD
    gy, gx = np.gradient(e, step)
    exaggeration = 6.0
    nx, ny_north, nz = -gx * exaggeration, gy * exaggeration, np.ones_like(e)
    norm = np.sqrt(nx ** 2 + ny_north ** 2 + nz ** 2)
    alt, az = math.radians(40), math.radians(315)
    light = (math.cos(alt) * math.sin(az), math.cos(alt) * math.cos(az), math.sin(alt))
    shade = (nx * light[0] + ny_north * light[1] + nz * light[2]) / norm
    flat = light[2]

    # Land colour: arid hypsometric tints...
    land_rgb = lerp_palette(np.maximum(elev, 0), [
        (0, (226, 206, 160)), (300, (217, 190, 140)), (800, (198, 166, 118)),
        (1500, (172, 140, 100)), (2500, (150, 126, 98)), (3500, (205, 196, 182)),
    ])

    # ...greened where water allows: river banks, the Mediterranean rain belt, northern and eastern uplands.
    river_green = np.clip(blur(rivers_mask, 4.0) * 5.0, 0, 1)
    # Rain-bearing sea: the eastern Mediterranean off the Levant, Cyprus and southern Anatolia.
    # The Egyptian and Libyan coasts stay arid.
    med = sea & (lon < 36.5) & (lat < 37.5) & (((lon > 33.6) & (lat > 31.0)) | (lat > 34.6))
    med_belt = np.clip(blur(med, 45.0) * 2.4, 0, 1) * np.clip((lat - 30.6) / 0.8, 0, 1)
    north = np.clip((lat - 35.6) / 1.5, 0, 1) * np.clip((elev - 200) / 600, 0, 1)
    zagros = np.clip((elev - 900) / 700, 0, 1) * (lon > 44.5) * np.clip((lat - 30.5) / 2, 0, 1)
    green = np.clip(np.maximum.reduce([river_green, med_belt * 0.75, north * 0.6, zagros * 0.55]), 0, 1)
    green *= 0.75 + 0.25 * smooth_noise(rng, 30, 2)
    olive = np.array([142, 150, 96], np.float32) / 255
    lush = np.array([112, 136, 80], np.float32) / 255
    green_rgb = olive + (lush - olive) * river_green[..., None]
    land_rgb = land_rgb + (green_rgb - land_rgb) * np.clip(green, 0, 0.85)[..., None]

    land_rgb *= np.clip(1 + 1.1 * (shade - flat), 0.45, 1.25)[..., None]

    # Sea: depth tint, with the pale coastal band of old charts.
    depth = np.clip(-elev, 0, 3000)
    sea_rgb = lerp_palette(np.sqrt(depth / 3000), [(0, (182, 199, 184)), (1, (122, 151, 152))])
    coast_band = np.clip(blur(land, 6.0) * 2.5, 0, 1)
    sea_rgb = sea_rgb + (np.array([214, 219, 196], np.float32) / 255 - sea_rgb) * (coast_band * 0.55)[..., None]
    lake_rgb = np.array([150, 176, 170], np.float32) / 255

    rgb = np.where(land[..., None], land_rgb, sea_rgb)
    rgb = np.where(lakes[..., None], lake_rgb, rgb)

    # Paper: low-frequency mottling, fine grain, faint vignette.
    mottle = smooth_noise(rng, 6, 4)
    grain = rng.normal(0, 1, (H, W)).astype(np.float32)
    rgb *= (1 + 0.045 * mottle + 0.018 * grain)[..., None]
    yy, xx = np.mgrid[0:H, 0:W]
    vignette = 1 - 0.12 * (((xx / W - 0.5) * 2) ** 2 + ((yy / H - 0.5) * 2) ** 2) ** 1.5
    rgb *= vignette[..., None]
    rgb = rgb * 0.9 + np.array([0.93, 0.88, 0.76], np.float32) * 0.1   # warm the whole sheet

    return Image.fromarray((np.clip(rgb, 0, 1) * 255).astype(np.uint8), "RGB")


def draw_vectors(img: Image.Image, coast, lakes, rivers) -> Image.Image:
    big = img.resize((W * SS, H * SS), Image.BICUBIC)
    draw = ImageDraw.Draw(big)

    for f in rivers:
        p = f["properties"]
        if not river_kept(p):
            continue
        name = p.get("name") or ""
        width = 5 if name in MAJOR_RIVERS else (3.4 if (p.get("scalerank") or 10) <= 6 else 2.4)
        for line in lines(f["geometry"]):
            if near_bbox(line):
                draw.line([to_px(x, y, SS) for x, y, *_ in line], fill=RIVER, width=round(width), joint="curve")

    for f in lakes:
        if not lake_kept(f["properties"]):
            continue
        for ext, _ in rings(f["geometry"]):
            if near_bbox(ext):
                draw.line([to_px(x, y, SS) for x, y, *_ in ext] + [to_px(*ext[0][:2], SS)], fill=RIVER, width=2)

    for f in coast:
        for line in lines(f["geometry"]):
            if near_bbox(line):
                draw.line([to_px(x, y, SS) for x, y, *_ in line], fill=INK, width=3, joint="curve")

    return big.resize((W, H), Image.LANCZOS)


def rivers_raster(rivers) -> np.ndarray:
    img = Image.new("L", (W, H), 0)
    draw = ImageDraw.Draw(img)
    for f in rivers:
        if not river_kept(f["properties"]):
            continue
        for line in lines(f["geometry"]):
            if near_bbox(line):
                draw.line([to_px(x, y) for x, y, *_ in line], fill=255, width=2)
    return np.asarray(img) > 127


# ----------------------------------------------------------------------------- main

def check_settlements(ids, regions):
    """Every settlement in data/world/settlements.json must lie in (or within 4 px of) its region."""
    path = ROOT / "data/world/settlements.json"
    if not path.exists():
        return
    index = {r["id"]: i + 1 for i, r in enumerate(regions)}
    errors = []
    for s in json.loads(path.read_text(encoding="utf-8"))["settlements"]:
        x, y = (int(v) for v in to_px(*s["lonLat"]))
        window = ids[max(0, y - 4):y + 5, max(0, x - 4):x + 5]
        if index.get(s["region"]) not in window:
            errors.append(f"{s['id']} at {s['lonLat']} is not in region {s['region']}")
    if errors:
        sys.exit("Settlement check failed:\n  " + "\n  ".join(errors))
    print("Settlements: all inside their regions")


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--seed", type=int, default=7, help="noise seed for borders and paper texture")
    ap.add_argument("--preview", help="also write a terrain + borders preview PNG here")
    args = ap.parse_args()

    src = json.loads((HERE / "regions_src.json").read_text(encoding="utf-8"))
    regions = src["regions"]
    rng = np.random.default_rng(args.seed)
    print(f"Map {W}x{H} px, {len(regions)} regions")

    print("Loading geodata ...")
    land_f, coast_f = load_geojson("land.geojson"), load_geojson("coastline.geojson")
    river_f, lake_f = load_geojson("rivers.geojson"), load_geojson("lakes.geojson")
    elev = load_elevation()

    land = rasterize_polygons(land_f)
    lakes = rasterize_polygons(lake_f, keep=lake_kept)
    land &= ~lakes
    rivers = rivers_raster(river_f)

    print("Painting terrain ...")
    terrain = paint_terrain(elev, land, lakes, rivers, rng)
    terrain = draw_vectors(terrain, coast_f, lake_f, river_f)

    print("Building regions ...")
    ids = build_regions(src, land, elev, rng)
    index = {r["id"]: i for i, r in enumerate(regions)}
    links = adjacency(ids)
    for a, b in src.get("seaLinks", []):
        links.add(tuple(sorted((index[a], index[b]))))
    labels = label_points(ids, len(regions))
    areas = areas_km2(ids, len(regions))

    check_settlements(ids, regions)
    missing = [r["id"] for i, r in enumerate(regions) if i not in labels]
    if missing:
        sys.exit(f"Regions with no land: {missing}")

    out_regions = []
    for i, r in enumerate(regions):
        x, y = labels[i]
        neighbours = sorted({b if a == i else a for a, b in links if i in (a, b)})
        out_regions.append({
            "id": r["id"], "name": r["name"], "terrain": r["terrain"], "water": r["water"],
            "fertility": r["fertility"], "moisture": r["moisture"], "moistureVariance": r["moistureVariance"],
            "farmCapacity": r.get("farmCapacity", 0), "herdCapacity": r.get("herdCapacity", 0),
            "pos": [x, y],
            "lonLat": [round(LON0 + (x + 0.5) / (KX * PPD), 2), round(LAT1 - (y + 0.5) / PPD, 2)],
            "areaKm2": areas[i],
            "neighbours": [regions[n]["id"] for n in neighbours],
        })

    out = {
        "version": 2,
        "generatedBy": "tools/mapgen/build_map.py from tools/mapgen/regions_src.json. Do not edit by hand.",
        "canvas": {"width": W, "height": H},
        "projection": {"type": "equirectangular", "lon": [LON0, LON1], "lat": [LAT0, LAT1],
                       "pixelsPerDegree": PPD, "lonScale": round(KX, 6)},
        "regions": out_regions,
    }
    (ROOT / "data/map").mkdir(parents=True, exist_ok=True)
    (ROOT / "data/map/regions.json").write_text(json.dumps(out, indent=2) + "\n", encoding="utf-8")

    assets = ROOT / "game/assets/map"
    assets.mkdir(parents=True, exist_ok=True)
    terrain.save(assets / "terrain.jpg", quality=90, optimize=True, progressive=True)
    Image.fromarray(ids.astype(np.uint8), "L").save(assets / "regions.png", optimize=True)

    if args.preview:
        prev = np.asarray(terrain).astype(np.float32)
        border = np.zeros((H, W), bool)
        border[:, 1:] |= (ids[:, 1:] != ids[:, :-1]) & (ids[:, 1:] > 0) & (ids[:, :-1] > 0)
        border[1:, :] |= (ids[1:, :] != ids[:-1, :]) & (ids[1:, :] > 0) & (ids[:-1, :] > 0)
        prev[ids == 255] = prev[ids == 255] * 0.55 + 255 * 0.45
        prev[border] = (60, 40, 30)
        img = Image.fromarray(prev.astype(np.uint8))
        d = ImageDraw.Draw(img)
        for i, r in enumerate(out_regions):
            d.text(tuple(r["pos"]), r["name"], fill=(30, 20, 10), anchor="mm")
        img.save(args.preview)

    print(f"Wrote data/map/regions.json, {assets.relative_to(ROOT)}/terrain.jpg and regions.png")
    print(f"{len(links)} neighbour links; areas km2: min {min(areas)}, max {max(areas)}")


if __name__ == "__main__":
    main()
