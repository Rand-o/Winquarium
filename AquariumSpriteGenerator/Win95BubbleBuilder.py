import os
import numpy as np
from PIL import Image

from PhotoFishAnimator import BAYER_4X4


BUBBLE_SPECS = [
    ('bubble-12.png', 12, 24),
    ('bubble-18.png', 18, 30),
    ('bubble-26.png', 26, 38),
    ('bubble-36.png', 36, 48),
    ('bubble-52.png', 52, 64),
]


def render_win95_bubble(diameter, canvas_size):
    """
    Generate a photorealistic Windows 95/98 pixelated underwater air bubble.
    Models real air-in-water optics (outer dark TIR meniscus, bright silvery-cyan
    Fresnel rim, sunlit top-left specular catchlight, lower-right refracted
    caustic crescent, and clear translucent interior) with 4x4 Bayer dithering
    and crisp pixel quantization matching the fish and reef sprites.
    """
    # Larger bubbles are rendered on a slightly coarser pixel grid (nearest-up)
    # so their pixel block size matches the ~1.5px Win95 sprites on screen.
    if diameter >= 36:
        grid = max(24, int(round(canvas_size * 0.68)))
    elif diameter >= 26:
        grid = max(22, int(round(canvas_size * 0.78)))
    else:
        grid = canvas_size

    yy, xx = np.mgrid[0:grid, 0:grid].astype(np.float32)
    cx = (grid - 1) * 0.5
    cy = (grid - 1) * 0.5

    # Preserve exact diameter-to-canvas ratio (6px margin at native canvas_size)
    radius_px = (diameter * 0.5) * (grid / float(canvas_size))

    # Larger rising air bubbles flatten slightly from water drag
    oblate = 0.045 if diameter >= 36 else (0.025 if diameter >= 26 else 0.0)
    nx = (xx - cx) / max(1.0, radius_px * (1.0 + oblate))
    ny = (yy - cy) / max(1.0, radius_px * (1.0 - oblate))
    r = np.sqrt(nx * nx + ny * ny)

    inside = r <= 1.02

    # Normalized spherical surface normal (pointing toward viewer)
    nz = np.sqrt(np.clip(1.0 - np.minimum(r, 1.0) ** 2, 0.0, 1.0))

    # Fresnel reflectivity: transparent in the center, glassy silvery-cyan toward the edge
    fresnel = np.power(1.0 - nz, 2.2)

    # Top-left sunlight direction (-0.58, -0.68, 0.45)
    ndotl = np.clip(-0.58 * nx - 0.68 * ny + 0.45 * nz, 0.0, 1.0)

    # Opposite lower-right refracted caustic arc (sunlight passing through bubble)
    caustic_dir = np.clip(0.55 * nx + 0.65 * ny, 0.0, 1.0)
    caustic_band = np.exp(-((r - 0.78) / 0.14) ** 2) * (caustic_dir ** 2.0)

    # Upper-left bright rim arc
    top_rim = np.exp(-((r - 0.84) / 0.12) ** 2) * np.clip(-0.55 * nx - 0.75 * ny + 0.30, 0.0, 1.0)

    # Sharp glossy top-left specular catchlight (slightly curved kidney/oval highlight)
    sx = (nx + 0.36) / 0.20
    sy = (ny + 0.38) / 0.14
    # Tilt highlight along the bubble curve (~38 deg)
    rot_sx = sx * 0.78 + sy * 0.62
    rot_sy = -sx * 0.62 + sy * 0.78
    spec_main = np.exp(-(rot_sx * rot_sx + rot_sy * rot_sy) * 1.45)

    # Tiny crisp secondary pinhole glint lower-right on medium/large bubbles
    gx = (nx - 0.34) / 0.10
    gy = (ny - 0.36) / 0.10
    spec_small = np.exp(-(gx * gx + gy * gy) * 1.8) * (0.55 if diameter >= 26 else 0.0)

    # Outer dark total-internal-reflection meniscus ring (gives bubbles 3D depth)
    dark_outer = np.exp(-((r - 0.96) / 0.065) ** 2)

    # Base underwater color inside bubble: cool ocean teal-cyan shifting brighter on lit arcs
    base_r = 28.0 + 135.0 * fresnel + 95.0 * top_rim + 70.0 * caustic_band
    base_g = 96.0 + 128.0 * fresnel + 65.0 * top_rim + 92.0 * caustic_band
    base_b = 148.0 + 98.0 * fresnel + 42.0 * top_rim + 78.0 * caustic_band

    # Subtle dark meniscus rim along the outermost perimeter (stronger on shadowed lower-left/right)
    rim_shade = dark_outer * (0.68 - 0.22 * ndotl)
    base_r = base_r * (1.0 - rim_shade) + 8.0 * rim_shade
    base_g = base_g * (1.0 - rim_shade) + 34.0 * rim_shade
    base_b = base_b * (1.0 - rim_shade) + 68.0 * rim_shade

    # Add pure sunlit ice-white specular highlights
    spec = np.clip(spec_main * 1.15 + spec_small, 0.0, 1.0)
    rgb_r = base_r * (1.0 - spec) + 248.0 * spec
    rgb_g = base_g * (1.0 - spec) + 253.0 * spec
    rgb_b = base_b * (1.0 - spec) + 255.0 * spec

    # Alpha: crystal clear translucent center (~26), bright glassy rim (~215), solid specular (~245)
    alpha = (
        24.0
        + 175.0 * fresnel
        + 65.0 * top_rim
        + 60.0 * caustic_band
        + 130.0 * dark_outer
        + 225.0 * spec
    )
    alpha = np.where(inside, np.clip(alpha, 0.0, 248.0), 0.0)

    # Smooth cutoff only right at the very outer silhouette
    edge_mask = np.clip((1.03 - r) / 0.06, 0.0, 1.0)
    alpha *= edge_mask

    # Win95 4x4 Bayer ordered dithering + 24-level RGB quantization
    bayer = np.tile(BAYER_4X4, (grid // 4 + 1, grid // 4 + 1))[:grid, :grid] - 0.5
    levels = 22.0
    rgb = np.stack([rgb_r, rgb_g, rgb_b], axis=-1)
    rgb = np.clip(rgb + bayer[..., None] * (255.0 / levels) * 0.65, 0.0, 255.0)
    rgb = np.round(rgb / (255.0 / levels)) * (255.0 / levels)

    # Slight Bayer dither on alpha for authentic 90s retro translucency
    alpha = np.where(alpha > 18.0, np.clip(alpha + bayer * 14.0, 0.0, 255.0), 0.0)
    alpha = np.round(alpha / 16.0) * 16.0

    rgba = np.dstack([
        np.clip(rgb[..., 0], 0, 255),
        np.clip(rgb[..., 1], 0, 255),
        np.clip(rgb[..., 2], 0, 255),
        np.clip(alpha, 0, 255),
    ]).astype(np.uint8)

    im = Image.fromarray(rgba, mode='RGBA')
    if grid != canvas_size:
        im = im.resize((canvas_size, canvas_size), Image.Resampling.NEAREST)
    return im


def main():
    out_dirs = [
        os.path.join('Sprites', 'Bubbles'),
        os.path.join('AquariumSpriteGenerator', 'Sprites', 'Bubbles'),
    ]
    for d in out_dirs:
        os.makedirs(d, exist_ok=True)

    for filename, diameter, canvas_size in BUBBLE_SPECS:
        im = render_win95_bubble(diameter, canvas_size)
        for d in out_dirs:
            im.save(os.path.join(d, filename))
        print(f'Generated {filename:14s} {im.size}')


if __name__ == '__main__':
    main()
