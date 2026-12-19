import os
import math
import numpy as np
from PIL import Image, ImageFilter, ImageEnhance

from PhotoFishAnimator import BAYER_4X4, apply_win95_sprite_style


def load_cutout(name):
    return Image.open(os.path.join('AquariumSpriteGenerator', 'ReefCutouts', f'{name}.png')).convert('RGBA')


def trim_alpha(im, thresh=25):
    arr = np.array(im)
    ys, xs = np.where(arr[:, :, 3] > thresh)
    if len(ys) == 0:
        return im
    return im.crop((max(0, xs.min() - 1), max(0, ys.min() - 1), min(arr.shape[1], xs.max() + 2), min(arr.shape[0], ys.max() + 2)))


def tint_piece(im, depth_fade=0.0, sat=1.0, bright=1.0, hue_cool=0.0):
    """Apply subtle underwater depth shading so back pieces sit naturally behind foreground corals."""
    arr = np.array(im, dtype=np.float32)
    rgb = arr[..., :3]
    # Brightness & saturation
    lum = 0.299 * rgb[..., 0:1] + 0.587 * rgb[..., 1:2] + 0.114 * rgb[..., 2:3]
    rgb = lum + (rgb - lum) * sat
    rgb *= bright
    # Subtle underwater depth fog toward deep reef teal-navy (10, 42, 74)
    if depth_fade > 0.0:
        water = np.array([12.0, 46.0, 82.0], dtype=np.float32)
        rgb = rgb * (1.0 - depth_fade) + water * depth_fade
    if hue_cool > 0.0:
        rgb[..., 0] *= (1.0 - hue_cool * 0.22)
        rgb[..., 1] *= (1.0 + hue_cool * 0.04)
        rgb[..., 2] *= (1.0 + hue_cool * 0.18)
    arr[..., :3] = np.clip(rgb, 0.0, 255.0)
    return Image.fromarray(arr.astype(np.uint8), mode='RGBA')


def paste_piece(canvas, piece, x, y, target_h, flip_x=False, rotate_deg=0.0,
                depth_fade=0.0, sat=1.0, bright=1.0, hue_cool=0.0,
                bottom_fade_px=0, shadow=True):
    """Resize, optionally flip/rotate/tint, add soft contact shadow, and composite onto canvas."""
    im = piece.copy()
    if flip_x:
        im = im.transpose(Image.Transpose.FLIP_LEFT_RIGHT)
    if abs(rotate_deg) > 0.1:
        im = im.rotate(rotate_deg, resample=Image.Resampling.BICUBIC, expand=True)
        im = trim_alpha(im)

    scale = target_h / max(1.0, float(im.height))
    tw = max(1, int(round(im.width * scale)))
    th = max(1, int(round(im.height * scale)))
    im = im.resize((tw, th), Image.Resampling.LANCZOS)
    im = tint_piece(im, depth_fade=depth_fade, sat=sat, bright=bright, hue_cool=hue_cool)

    if bottom_fade_px > 0:
        arr = np.array(im, dtype=np.float32)
        fh = arr.shape[0]
        rows = np.arange(fh, dtype=np.float32)
        fade = np.clip((fh - 1 - rows) / float(bottom_fade_px), 0.0, 1.0)
        arr[..., 3] *= fade[:, None]
        im = Image.fromarray(arr.astype(np.uint8), mode='RGBA')

    # Soft contact shadow onto already-composited corals behind it
    if shadow:
        sh = Image.new('RGBA', im.size, (4, 14, 28, 0))
        sh_a = im.split()[3].point(lambda a: int(a * 0.34)).filter(ImageFilter.GaussianBlur(radius=6))
        sh.putalpha(sh_a)
        # Only darken where canvas already has opaque reef pixels
        c_arr = np.array(canvas, dtype=np.float32)
        s_arr = np.array(sh, dtype=np.float32)
        ox, oy = int(x + 4), int(y + 6)
        x0, y0 = max(0, ox), max(0, oy)
        x1, y1 = min(canvas.width, ox + sh.width), min(canvas.height, oy + sh.height)
        if x1 > x0 and y1 > y0:
            sx0, sy0 = x0 - ox, y0 - oy
            sa = (s_arr[sy0:sy0 + (y1 - y0), sx0:sx0 + (x1 - x0), 3:4] / 255.0)
            ca = (c_arr[y0:y1, x0:x1, 3:4] / 255.0)
            darken = 1.0 - sa * ca * 0.55
            c_arr[y0:y1, x0:x1, :3] *= darken
            canvas.paste(Image.fromarray(np.clip(c_arr, 0, 255).astype(np.uint8), mode='RGBA'))

    canvas.alpha_composite(im, (int(x), int(y)))


def add_reef_rock_base(canvas, side='left', foreground=False):
    """
    Generate a craggy underwater coralline-encrusted limestone reef-rock hill
    anchoring the corner behind (or tucking along the front foot of) the corals
    so every gap between colonies is filled with solid natural reef rock and
    the hill slopes cleanly down to the seabed well before the inner edge.
    """
    W, H = canvas.size
    yy, xx = np.mgrid[0:H, 0:W].astype(np.float32)
    u = xx / float(W)
    v = yy / float(H)

    ux = u if side == 'left' else (1.0 - u)
    # Organic craggy hill silhouette rising from the corner and tapering to v=1.0
    # before ux=0.90 so the inner slope never hits the vertical canvas boundary.
    if not foreground:
        t = np.clip(ux / 0.89, 0.0, 1.0)
        ridge_v = (
            0.38
            + 0.64 * (t ** 1.55)
            - 0.040 * np.sin(ux * 11.0 + (0.4 if side == 'left' else 1.2)) * (1.0 - t)
            - 0.022 * np.sin(ux * 25.0 + 1.8) * (1.0 - t * 0.75)
            - 0.012 * np.cos(ux * 47.0 + 0.5) * (1.0 - t * 0.55)
        )
    else:
        t2 = np.clip(ux / 0.80, 0.0, 1.0)
        ridge_v = (
            0.84
            + 0.18 * (t2 ** 1.45)
            - 0.018 * np.sin(ux * 18.0 + 2.3) * (1.0 - t2)
            - 0.010 * np.cos(ux * 39.0 + 0.9) * (1.0 - t2 * 0.6)
        )

    alpha = np.clip((v - ridge_v) / 0.014, 0.0, 1.0)

    # Multi-octave craggy rock relief (boulders + porous limestone crevices + fine grain)
    seed = (42 if side == 'left' else 99) + (17 if foreground else 0)
    rng = np.random.default_rng(seed)

    def octave(div):
        n = rng.normal(0.0, 1.0, (max(4, H // div + 2), max(4, W // div + 2))).astype(np.float32)
        return np.array(Image.fromarray(n).resize((W, H), Image.Resampling.BILINEAR))

    n_macro = octave(36)
    n_mid = octave(14)
    n_fine = octave(5)
    height_map = 0.50 + 0.24 * n_macro + 0.16 * n_mid + 0.08 * n_fine
    tex = np.clip(height_map, 0.0, 1.0)

    # Directional top-left / top-down underwater rock shading from height gradient
    gy, gx = np.gradient(height_map)
    slope_light = np.clip(0.55 - gy * 18.0 - gx * (6.0 if side == 'left' else -6.0), 0.18, 1.35)

    depth_in = np.clip((v - ridge_v) / 0.42, 0.0, 1.0)
    rim_hi = np.exp(-((v - ridge_v) / 0.055) ** 2) * 0.28
    crevice = np.clip((0.46 - tex) * 2.4, 0.0, 1.0)

    top_light = (0.95 - depth_in * 0.54 + rim_hi) * (0.62 + 0.55 * tex) * (0.72 + 0.34 * slope_light)
    top_light *= (1.0 - crevice * 0.45)
    if foreground:
        top_light *= 0.82

    # Warm-olive limestone + subtle dusty-purple coralline algae patches + deep navy crevices
    moss = np.clip((tex - 0.56) * 2.4, 0.0, 1.0) * (1.0 - depth_in * 0.55)
    coralline = np.clip((n_macro - 0.35) * 1.6, 0.0, 1.0) * (1.0 - depth_in * 0.45)

    r = np.clip(48.0 * top_light + 22.0 * moss + 20.0 * coralline, 8, 128)
    g = np.clip(58.0 * top_light + 24.0 * moss + 6.0 * coralline, 14, 136)
    b = np.clip(68.0 * top_light + 10.0 * depth_in + 18.0 * coralline, 20, 138)

    rock = np.stack([r, g, b, alpha * 255.0], axis=-1).astype(np.uint8)
    canvas.alpha_composite(Image.fromarray(rock, mode='RGBA'))


def clean_blue_rim(im):
    """Suppress cyan/blue water halo on top edges of underwater cutouts like tube_sponge_red."""
    arr = np.array(im, dtype=np.float32)
    r, g, b, a = arr[..., 0], arr[..., 1], arr[..., 2], arr[..., 3]
    blue_halo = (b > r + 25) & (b > 90) & (a > 10)
    arr[blue_halo, 3] *= 0.0
    return Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), mode='RGBA')


def apply_win95_reef_style(im):
    """
    Matches PhotoFishAnimator.apply_win95_sprite_style exactly, calibrated for
    reef sprite dimensions (~640px wide, rendered ~0.75x) so reef pixel blocks,
    4x4 Bayer dithering, underwater shadows, and 1px navy rim match the fish 1:1.
    """
    arr = np.array(im, dtype=np.uint8)
    return apply_win95_sprite_style(arr, pixel_scale=0.46)


def build_left_reef():
    """
    Windows 98 Plus! inspired bottom-left coral reef outcrop built from real
    photographed Great Barrier Reef bommie (flynn_outcrop), Caribbean barrel
    sponge, golden tube sponge, elkhorn coral, gorgonian sea fan, and kelp,
    anchored on a solid craggy limestone reef-rock hill filling all gaps.
    """
    W, H = 720, 560
    canvas = Image.new('RGBA', (W, H), (0, 0, 0, 0))

    flynn = load_cutout('flynn_outcrop')
    red_seafan = load_cutout('red_seafan')
    barrel = load_cutout('barrel_sponge')
    tube_sponge = load_cutout('tube_sponge')
    elkhorn = load_cutout('elkhorn_coral')
    kelp = load_cutout('kelp_flora')

    # 1. Back crest: delicate gorgonian sea fan & slender kelp rising behind the rock hill
    paste_piece(canvas, red_seafan, x=-20, y=76, target_h=300, flip_x=False, rotate_deg=-10,
                depth_fade=0.22, sat=1.10, bright=0.96, hue_cool=0.10, shadow=False)
    paste_piece(canvas, kelp, x=235, y=170, target_h=215, flip_x=False, rotate_deg=12,
                depth_fade=0.26, sat=1.12, bright=0.90, hue_cool=0.18, shadow=False)

    # 2. Anchoring reef-rock hill behind all corals so zero transparent gaps peek through
    add_reef_rock_base(canvas, side='left', foreground=False)

    # 3. Core photographed coral reef bommie shifted down flush to the bottom of the scene
    paste_piece(canvas, flynn, x=-62, y=184, target_h=442, flip_x=False, rotate_deg=3,
                depth_fade=0.05, sat=1.08, bright=1.02, shadow=True)

    # 4. Classic Win98 left-reef accents tucked tightly INTO the outcrop crevices down to the base
    paste_piece(canvas, barrel, x=76, y=258, target_h=198, flip_x=False, rotate_deg=-6,
                depth_fade=0.12, sat=0.96, bright=0.92, hue_cool=0.06, bottom_fade_px=42, shadow=True)
    paste_piece(canvas, tube_sponge, x=4, y=366, target_h=198, flip_x=False, rotate_deg=5,
                depth_fade=0.12, sat=0.94, bright=0.90, hue_cool=0.05, shadow=True)

    # 5. Lower-right reef shelf extension: sunlit elkhorn coral resting flush on the seabed
    paste_piece(canvas, elkhorn, x=250, y=434, target_h=152, flip_x=False, rotate_deg=5,
                depth_fade=0.12, sat=0.98, bright=0.92, hue_cool=0.04, shadow=True)

    # 6. Lush kelp fronds weaving across the bottom junctions down to the seabed
    paste_piece(canvas, kelp, x=78, y=414, target_h=168, flip_x=False, rotate_deg=10,
                depth_fade=0.14, sat=1.16, bright=0.92, shadow=True)
    paste_piece(canvas, kelp, x=322, y=444, target_h=142, flip_x=True, rotate_deg=14,
                depth_fade=0.14, sat=1.14, bright=0.90, shadow=True)

    return apply_win95_reef_style(canvas)


def build_right_reef():
    """
    Windows 98 Plus! inspired bottom-right coral reef wall built from real
    photographed coral outcrop, branching sea fan arching into the tank,
    sunlit elkhorn coral, fiery orange-red soft coral, amber tube sponges,
    and emerald marine flora, anchored on a solid reef-rock hill.
    """
    W, H = 640, 580
    canvas = Image.new('RGBA', (W, H), (0, 0, 0, 0))

    flynn = load_cutout('flynn_outcrop')
    sea_whip = load_cutout('sea_whip')
    red_seafan = load_cutout('red_seafan')
    elkhorn = load_cutout('elkhorn_coral')
    tube_red = trim_alpha(clean_blue_rim(load_cutout('tube_sponge_red')))
    soft_coral = load_cutout('soft_coral')
    kelp = load_cutout('kelp_flora')

    # 1. Back crest: arching sea fan & tall tube sponge rising from behind the rock hill
    paste_piece(canvas, sea_whip, x=240, y=72, target_h=305, flip_x=True, rotate_deg=-52,
                depth_fade=0.20, sat=1.12, bright=0.98, hue_cool=0.08, shadow=False)
    paste_piece(canvas, tube_red, x=465, y=144, target_h=245, flip_x=False, rotate_deg=-6,
                depth_fade=0.10, sat=1.06, bright=0.96, hue_cool=0.08, shadow=False)

    # 2. Anchoring reef-rock hill behind all corals so zero gaps peek through
    add_reef_rock_base(canvas, side='right', foreground=False)

    # 3. Core photographed coral reef outcrop shifted down flush to the bottom of the scene
    paste_piece(canvas, flynn, x=135, y=212, target_h=420, flip_x=True, rotate_deg=-4,
                depth_fade=0.04, sat=1.14, bright=1.04, shadow=True)

    # 4. Sunlit elkhorn coral (kept cleanly inside left edge), rooted fiery soft coral colony & lower sea fan
    paste_piece(canvas, elkhorn, x=46, y=456, target_h=152, flip_x=True, rotate_deg=-6,
                depth_fade=0.08, sat=1.04, bright=0.95, shadow=True)

    # Foreground orange soft coral colony: upper crown + lower rooted base overlapping its stub
    # so it reads as one continuous orange coral tree growing straight up from the seabed (y=580)
    fg_mask_canvas = Image.new('RGBA', (W, H), (0, 0, 0, 0))
    paste_piece(canvas, soft_coral, x=395, y=322, target_h=165, flip_x=False, rotate_deg=-8,
                depth_fade=0.03, sat=1.22, bright=1.00, shadow=True)
    paste_piece(canvas, soft_coral, x=388, y=434, target_h=162, flip_x=True, rotate_deg=5,
                depth_fade=0.05, sat=1.20, bright=0.94, shadow=True)

    paste_piece(fg_mask_canvas, soft_coral, x=395, y=322, target_h=165, flip_x=False, rotate_deg=-8,
                depth_fade=0.03, sat=1.22, bright=1.00, shadow=False)
    paste_piece(fg_mask_canvas, soft_coral, x=388, y=434, target_h=162, flip_x=True, rotate_deg=5,
                depth_fade=0.05, sat=1.20, bright=0.94, shadow=False)

    paste_piece(canvas, red_seafan, x=485, y=408, target_h=195, flip_x=True, rotate_deg=15,
                depth_fade=0.08, sat=1.18, bright=0.96, shadow=True)

    # Note: emerald kelp flora is animated separately in Sprites/Reef/kelp-right/
    # so it sways slowly in the current and the red shrimp can crawl behind it.

    reef_right = apply_win95_reef_style(canvas)

    # Build pixel-exact foreground overlay from reef_right using the soft coral colony's 2x2 grid mask
    rr_arr = np.array(reef_right)
    mask_small = fg_mask_canvas.resize((W // 2, H // 2), Image.BILINEAR)
    mask_grid = np.array(mask_small.resize((W, H), Image.NEAREST))[:, :, 3]
    fg_arr = rr_arr.copy()
    fg_arr[:, :, 3] = np.where(mask_grid > 110, rr_arr[:, :, 3], 0)
    reef_right_fg = Image.fromarray(fg_arr, 'RGBA')

    return reef_right, reef_right_fg


def build_right_kelp_frames(num_frames=24):
    """
    Generate 24 seamlessly looping Win95 frames of the right reef's emerald kelp
    slowly swaying in the ocean current, anchored at its bottom base.
    Returns (frames, bbox_in_reef_640x580) so Scene.cs draws it at the exact reef spot.
    """
    from scipy.ndimage import map_coordinates

    W, H = 640, 580
    kelp = load_cutout('kelp_flora')
    base_canvas = Image.new('RGBA', (W, H), (0, 0, 0, 0))
    paste_piece(base_canvas, kelp, x=155, y=428, target_h=175, flip_x=False, rotate_deg=-14,
                depth_fade=0.10, sat=1.22, bright=0.98, shadow=False)

    # Crop to a tight padded sub-rectangle around the kelp so dirty-rect blitting is tiny
    arr = np.array(base_canvas)
    ys, xs = np.where(arr[:, :, 3] > 20)
    x0 = max(0, int(xs.min()) - 22)
    y0 = max(0, int(ys.min()) - 14)
    x1 = min(W, int(xs.max()) + 23)
    y1 = H  # flush to bottom edge of the reef canvas
    crop = arr[y0:y1, x0:x1].astype(np.float32)
    ch, cw = crop.shape[:2]

    yy, xx = np.mgrid[0:ch, 0:cw].astype(np.float32)
    u = xx / max(1.0, float(cw))
    v = yy / max(1.0, float(ch))  # 0 = top blade tips, 1 = rooted bottom edge

    # Root anchored firmly at the bottom (v >= 0.90), ramping smoothly up to the swaying tips
    tip_h = np.clip((0.92 - v) / 0.92, 0.0, 1.0)
    sway_w = tip_h ** 1.55

    a = crop[..., 3:4] / 255.0
    premul = np.concatenate([crop[..., :3] * a, crop[..., 3:4]], axis=-1)

    frames = []
    for i in range(num_frames):
        phase = (i / float(num_frames)) * 2.0 * math.pi
        wave1 = np.sin(phase + u * 2.1 - v * 2.4)
        wave2 = np.sin(phase * 2.0 - u * 4.5 + v * 3.8) * 0.30
        dx = (wave1 * 9.0 + wave2 * 3.5) * sway_w
        dy = (np.cos(phase + u * 2.6) * 2.0) * sway_w

        src_x = xx - dx
        src_y = yy - dy

        warped = np.zeros_like(premul)
        for c in range(4):
            warped[..., c] = map_coordinates(premul[..., c], [src_y, src_x], order=1, mode='constant', cval=0.0)

        out_a = np.clip(warped[..., 3], 0.0, 255.0)
        safe_a = np.where(out_a > 1.0, out_a / 255.0, 1.0)
        out_rgb = np.where(out_a[..., None] > 1.0, warped[..., :3] / safe_a[..., None], 0.0)
        shimmer = 1.0 + 0.06 * wave1 * sway_w
        out_rgb = np.clip(out_rgb * shimmer[..., None], 0.0, 255.0)

        out = Image.fromarray(np.dstack([out_rgb, out_a]).astype(np.uint8), 'RGBA')
        frames.append(apply_win95_reef_style(out))

    return frames, (x0, y0, cw, ch)


def main():
    left = build_left_reef()
    right, right_fg = build_right_reef()
    kelp_frames, kelp_rect = build_right_kelp_frames(24)

    out_dirs = [
        os.path.join('Sprites', 'Reef'),
        os.path.join('AquariumSpriteGenerator', 'Sprites', 'Reef'),
    ]
    for d in out_dirs:
        os.makedirs(d, exist_ok=True)
        left.save(os.path.join(d, 'reef-left.png'))
        right.save(os.path.join(d, 'reef-right.png'))
        right_fg.save(os.path.join(d, 'reef-right-fg.png'))
        kelp_dir = os.path.join(d, 'kelp-right')
        os.makedirs(kelp_dir, exist_ok=True)
        for idx, kf in enumerate(kelp_frames):
            kf.save(os.path.join(kelp_dir, f'frame-{idx:02d}.png'))

    print(f'Generated reef-left.png     {left.size}')
    print(f'Generated reef-right.png    {right.size}')
    print(f'Generated reef-right-fg.png {right_fg.size}')
    print(f'Generated kelp-right/ (24)  rect_in_reef={kelp_rect}')


if __name__ == '__main__':
    main()
