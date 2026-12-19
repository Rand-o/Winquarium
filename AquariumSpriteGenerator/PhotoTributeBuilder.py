import os
import math
import numpy as np
from PIL import Image
from scipy.ndimage import map_coordinates, gaussian_filter

from PhotoFishAnimator import apply_win95_sprite_style


def save_fish_frame(species, frame_idx, img):
    for root in ['Sprites', os.path.join('AquariumSpriteGenerator', 'Sprites')]:
        out_dir = os.path.join(root, 'Fish', species)
        os.makedirs(out_dir, exist_ok=True)
        img.save(os.path.join(out_dir, f'frame-{frame_idx:02d}.png'))


NUM_FRAMES = 24


def render_anemone_frame(base_rgba, phase):
    """
    Generate one seamlessly looping frame of the sea anemone swaying gently in
    the ocean current. The stalk (lower ~40%) stays firmly anchored to the coral
    rock while the upper crown tentacles billow with a slow multi-harmonic wave.
    """
    h, w = base_rgba.shape[:2]
    pad_x, pad_y = 20, 16
    H, W = h + pad_y * 2, w + pad_x * 2

    padded = np.zeros((H, W, 4), dtype=np.float32)
    padded[pad_y:pad_y + h, pad_x:pad_x + w] = base_rgba.astype(np.float32)

    yy, xx = np.mgrid[0:H, 0:W].astype(np.float32)
    u = (xx - pad_x) / max(1.0, float(w))  # 0..1 left-to-right
    v = (yy - pad_y) / max(1.0, float(h))  # 0..1 top-to-bottom

    # Anchor stalk (v >= 0.64 -> weight 0), ramping smoothly up into the swaying crown (v <= 0.64)
    crown_h = np.clip((0.64 - v) / 0.64, 0.0, 1.0)
    sway_w = crown_h ** 1.55

    # Distance from crown center horizontally so outer fronds flutter more freely
    radial = np.clip(np.abs(u - 0.50) * 1.9, 0.0, 1.0)
    tip_boost = 0.65 + 0.55 * radial

    # Slow primary ocean-current sway + secondary organic frond curl (all 2*pi periodic)
    wave1 = np.sin(phase + u * 2.4 - v * 1.5)
    wave2 = np.sin(phase * 2.0 - u * 5.2 + v * 3.1) * 0.35

    dx = (wave1 * 6.5 + wave2 * 3.2) * sway_w * tip_boost
    dy = (np.cos(phase + u * 3.0) * 2.2 + np.sin(phase * 2.0 + u * 4.5) * 1.0) * sway_w * tip_boost

    src_x = xx - dx
    src_y = yy - dy

    # Premultiplied alpha warp so transparent tentacle edges stay razor clean
    a = padded[..., 3:4] / 255.0
    premul = np.concatenate([padded[..., :3] * a, padded[..., 3:4]], axis=-1)

    warped = np.zeros_like(premul)
    for c in range(4):
        warped[..., c] = map_coordinates(premul[..., c], [src_y, src_x], order=1, mode='constant', cval=0.0)

    out_a = np.clip(warped[..., 3], 0.0, 255.0)
    safe_a = np.where(out_a > 1.0, out_a / 255.0, 1.0)
    out_rgb = np.where(out_a[..., None] > 1.0, warped[..., :3] / safe_a[..., None], 0.0)

    # Subtle sunlit shimmer on swaying tentacles
    shimmer = 1.0 + 0.06 * wave1 * sway_w
    out_rgb = np.clip(out_rgb * shimmer[..., None], 0.0, 255.0)

    out = np.dstack([out_rgb, out_a]).astype(np.uint8)
    return apply_win95_sprite_style(out, pixel_scale=0.58)


def render_clownfish_frame(base_rgba, phase, faces_right=False, pec_u=(0.24, 0.44), pec_v=(0.30, 0.72)):
    """
    Generate one seamlessly looping Win95 frame for a clownfish.
    Real clownfish swim with a lively rounded tail waggle and fluttering
    pectoral fins while keeping their head steady.
    Input image is normalized to face LEFT internally, then flipped back if faces_right.
    """
    work = base_rgba[:, ::-1, :].copy() if faces_right else base_rgba.copy()
    h, w = work.shape[:2]
    pad_x, pad_y = 14, 14
    H, W = h + pad_y * 2, w + pad_x * 2

    padded = np.zeros((H, W, 4), dtype=np.float32)
    padded[pad_y:pad_y + h, pad_x:pad_x + w] = work.astype(np.float32)

    yy, xx = np.mgrid[0:H, 0:W].astype(np.float32)
    u = (xx - pad_x) / max(1.0, float(w))  # 0 = nose, 1 = tail tip
    v = (yy - pad_y) / max(1.0, float(h))  # 0 = top, 1 = bottom

    # 1. Lively clownfish tail & rear body waggle (head u < 0.56 stays rigid)
    tail_t = np.clip((u - 0.56) / 0.44, 0.0, 1.0)
    tail_w = tail_t ** 1.65
    tail_wave = np.sin(phase - u * 2.2)

    dx = -np.abs(tail_wave) * 2.8 * tail_w
    dy = tail_wave * 4.8 * tail_w

    # 2. Direct photo pectoral fin flutter (elliptical rowing stroke)
    u0, u1 = pec_u
    v0, v1 = pec_v
    cu, cv = (u0 + u1) * 0.5, (v0 + v1) * 0.5
    ru, rv = max(0.05, (u1 - u0) * 0.5), max(0.05, (v1 - v0) * 0.5)
    pec_dist = np.sqrt(((u - cu) / ru) ** 2 + ((v - cv) / rv) ** 2)
    pec_mask = np.clip(1.0 - pec_dist, 0.0, 1.0) ** 1.35
    # Hinge at front edge of pectoral fin (u = u0)
    pec_reach = np.clip((u - u0) / max(0.05, u1 - u0), 0.0, 1.0)
    pec_w = pec_mask * pec_reach

    pec_phase = phase + 0.9
    dx += np.sin(pec_phase) * 3.8 * pec_w
    dy += np.cos(pec_phase) * 3.0 * pec_w

    src_x = xx - dx
    src_y = yy - dy

    a = padded[..., 3:4] / 255.0
    premul = np.concatenate([padded[..., :3] * a, padded[..., 3:4]], axis=-1)

    warped = np.zeros_like(premul)
    for c in range(4):
        warped[..., c] = map_coordinates(premul[..., c], [src_y, src_x], order=1, mode='constant', cval=0.0)

    out_a = np.clip(warped[..., 3], 0.0, 255.0)
    safe_a = np.where(out_a > 1.0, out_a / 255.0, 1.0)
    out_rgb = np.where(out_a[..., None] > 1.0, warped[..., :3] / safe_a[..., None], 0.0)

    # Subtle 3D tail & pectoral catchlight shading
    shade = 1.0 + 0.08 * tail_wave * tail_w + 0.10 * np.sin(pec_phase) * pec_w
    out_rgb = np.clip(out_rgb * shade[..., None], 0.0, 255.0)

    out = np.dstack([out_rgb, out_a]).astype(np.uint8)
    if faces_right:
        out = out[:, ::-1, :]

    return apply_win95_sprite_style(out, pixel_scale=0.62)


def save_anemone_frame(img, frame_idx):
    for root in ['Sprites', os.path.join('AquariumSpriteGenerator', 'Sprites')]:
        out_dir = os.path.join(root, 'Reef', 'anemone')
        os.makedirs(out_dir, exist_ok=True)
        img.save(os.path.join(out_dir, f'frame-{frame_idx:02d}.png'))


def main():
    # 1. Swaying sea anemone (24 frames)
    anem_base = np.array(Image.open('AquariumSpriteGenerator/PhotoBases/sea-anemone.png').convert('RGBA'))
    for i in range(NUM_FRAMES):
        phase = (i / float(NUM_FRAMES)) * 2.0 * math.pi
        im = render_anemone_frame(anem_base, phase)
        save_anemone_frame(im, i)
    print(f'Generated {NUM_FRAMES} swaying frames: Reef/anemone       {im.size}')

    # 2. Clownfish 1 (Black/White Snowflake, faces RIGHT in base photo)
    c1_base = np.array(Image.open('AquariumSpriteGenerator/PhotoBases/clownfish-1.png').convert('RGBA'))
    for i in range(NUM_FRAMES):
        phase = (i / float(NUM_FRAMES)) * 2.0 * math.pi
        im = render_clownfish_frame(c1_base, phase, faces_right=True, pec_u=(0.26, 0.44), pec_v=(0.38, 0.72))
        save_fish_frame('clownfish-1', i, im)
    print(f'Generated {NUM_FRAMES} swimming frames: Fish/clownfish-1   {im.size}')

    # 3. Clownfish 2 (Classic Orange/White Ocellaris, faces LEFT in base photo)
    c2_pil = Image.open('AquariumSpriteGenerator/PhotoBases/clownfish-2.png').convert('RGBA')
    if c2_pil.width > 180:
        c2_pil = c2_pil.resize((180, max(1, int(round(c2_pil.height * 180 / c2_pil.width)))), Image.LANCZOS)
    c2_base = np.array(c2_pil)
    for i in range(NUM_FRAMES):
        phase = (i / float(NUM_FRAMES)) * 2.0 * math.pi
        im = render_clownfish_frame(c2_base, phase, faces_right=False, pec_u=(0.20, 0.44), pec_v=(0.26, 0.74))
        save_fish_frame('clownfish-2', i, im)
    print(f'Generated {NUM_FRAMES} swimming frames: Fish/clownfish-2   {im.size}')


if __name__ == '__main__':
    main()
