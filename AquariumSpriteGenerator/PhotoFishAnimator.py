"""
Photorealistic 2D Fish Sprite Animator for Winquarium.

Takes cleaned, leveled Public Domain / CC0 photorealistic fish base PNGs from
`AquariumSpriteGenerator/PhotoBases/<species>.png` and generates seamless,
species-accurate looping animation frames (Windows 95 Plus! Underwater style)
with real-life biomechanics:
  - Labriform pectoral fin rowing (2x) + caudal sweep (butterflyfish, blue tang)
  - Flowing traveling sinusoidal wave along the dorsal streamer (moorish idol)
  - True balistiform opposing dorsal/anal fin waves (triggerfish)
  - Top-down rajiform pectoral wing undulation + whip tail (stingray)
"""

import math
import os
import numpy as np
from PIL import Image


BAYER_4X4 = (np.array([
    [ 0,  8,  2, 10],
    [12,  4, 14,  6],
    [ 3, 11,  1,  9],
    [15,  7, 13,  5],
], dtype=np.float32) / 16.0 - 0.5)


def apply_win95_sprite_style(frame_rgba, pixel_scale=0.62):
    """
    Transforms a smooth 24-bit photorealistic fish frame into an authentic
    Windows 95 Plus! Underwater digitized 2D sprite:
      1. Classic ~1995 pixel-density crunch (nearest-neighbor crisp pixel grid)
      2. Cohesive underwater contrast + deep-blue shadow tint matching the reefs
      3. Subtle 4x4 Bayer ordered dithering + 1995 RGB555 color quantization
      4. Crisp Win95 hard silhouette cutout with a subtle 1px dark-navy rim
    """
    H, W, _ = frame_rgba.shape
    low_w = max(48, int(round(W * pixel_scale)))
    low_h = max(32, int(round(H * pixel_scale)))

    # 1. Downsample to authentic 1995 sprite pixel density
    pil_img = Image.fromarray(frame_rgba, mode='RGBA')
    low = np.array(pil_img.resize((low_w, low_h), Image.BILINEAR), dtype=np.float32)

    rgb = low[..., :3]
    alpha = low[..., 3]

    # 2. Classic Win95 underwater color grade (punchier midtones + cool ocean shadow tint)
    lum = (0.299 * rgb[..., 0] + 0.587 * rgb[..., 1] + 0.114 * rgb[..., 2])[..., None]
    # Boost saturation slightly (1.16x) and contrast (1.10x)
    rgb = lum + (rgb - lum) * 1.16
    rgb = (rgb - 128.0) * 1.10 + 128.0
    # Subtle deep-water cool tint in shadows so fish sit naturally in the Win95 tank
    shadow_w = np.clip(1.0 - lum[..., 0] / 140.0, 0.0, 1.0)
    rgb[..., 0] -= shadow_w * 6.0
    rgb[..., 1] += shadow_w * 2.0
    rgb[..., 2] += shadow_w * 14.0
    rgb = np.clip(rgb, 0.0, 255.0)

    # 3. 4x4 Bayer ordered dithering + classic 1995 High-Color / 256-color quantization
    bayer = np.tile(BAYER_4X4, (low_h // 4 + 1, low_w // 4 + 1))[:low_h, :low_w, None]
    # Quantize to 24 levels per channel (~10.6 step) with ordered Bayer dither
    step = 11.0
    rgb = np.clip(np.round((rgb + bayer * step * 1.15) / step) * step, 0.0, 255.0)

    # 4. Crisp Win95 binary alpha silhouette + subtle 1px deep-navy underwater rim
    opaque = alpha >= 115.0
    # Keep 1px outer rim slightly darkened to deep reef navy (#0A1A36) for classic sprite pop
    eroded = opaque.copy()
    for dy, dx in ((-1, 0), (1, 0), (0, -1), (0, 1)):
        eroded &= np.roll(np.roll(opaque, dy, axis=0), dx, axis=1)
    rim = opaque & (~eroded)
    if np.any(rim):
        rim_col = np.array([10.0, 26.0, 54.0], dtype=np.float32)
        rgb[rim] = rgb[rim] * 0.58 + rim_col * 0.42

    out_low = np.zeros_like(low, dtype=np.uint8)
    out_low[opaque, :3] = np.clip(rgb[opaque], 0.0, 255.0).astype(np.uint8)
    out_low[opaque, 3] = 255

    # Upscale back with NEAREST so the crisp 1995 pixel grid stays razor-sharp
    return Image.fromarray(out_low, mode='RGBA').resize((W, H), Image.NEAREST)


def smoothstep(x):
    t = np.clip(x, 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def sample_bilinear(img_arr, src_x, src_y):
    """Vectorized bilinear sampling of an RGBA float32 array (H, W, 4)."""
    H, W, _ = img_arr.shape
    x0 = np.floor(src_x).astype(np.int32)
    y0 = np.floor(src_y).astype(np.int32)
    fx = (src_x - x0)[..., None]
    fy = (src_y - y0)[..., None]

    valid = (x0 >= 0) & (x0 < W - 1) & (y0 >= 0) & (y0 < H - 1)
    x0c = np.clip(x0, 0, W - 2)
    y0c = np.clip(y0, 0, H - 2)

    c00 = img_arr[y0c, x0c]
    c10 = img_arr[y0c, x0c + 1]
    c01 = img_arr[y0c + 1, x0c]
    c11 = img_arr[y0c + 1, x0c + 1]

    top = c00 * (1.0 - fx) + c10 * fx
    bot = c01 * (1.0 - fx) + c11 * fx
    out = top * (1.0 - fy) + bot * fy
    out[~valid] = 0.0
    return out


def composite_pectoral_fin(canvas, pivot_x, pivot_y, length, width, facing_right,
                           fin_phase, max_pitch_deg, base_rgb, tip_rgb, alpha_max=0.58):
    """
    Overlays a delicate, photo-matched translucent pectoral fin anchored at the
    anatomical gill pivot with realistic 3D rowing (broad power stroke, edge-on
    feathered recovery stroke, radiating fin rays, and soft alpha feathering).
    """
    H, W, _ = canvas.shape
    fin_dir = -1.0 if facing_right else 1.0

    # outward: 0 = flat against body, 1 = swung outward toward viewer
    outward = 0.5 - 0.5 * math.cos(fin_phase)
    pitch = math.sin(fin_phase) * math.radians(max_pitch_deg)
    cos_a = math.cos(pitch)
    sin_a = math.sin(pitch)

    eff_len = length * (1.0 - 0.44 * outward)
    eff_wid = width * (1.0 - 0.08 * outward)
    light = 1.05 - 0.22 * outward

    pad = int(math.ceil(max(length, width) + 6))
    x0 = max(0, int(pivot_x - pad))
    x1 = min(W, int(pivot_x + pad))
    y0 = max(0, int(pivot_y - pad))
    y1 = min(H, int(pivot_y + pad))
    if x1 <= x0 or y1 <= y0:
        return

    yy, xx = np.mgrid[y0:y1, x0:x1].astype(np.float32)
    dx = xx - pivot_x
    dy = yy - pivot_y

    lx = (dx * cos_a + dy * sin_a) * fin_dir
    ly = -dx * sin_a + dy * cos_a

    u = lx / max(1.0, eff_len)
    fan_w = eff_wid * (0.28 + 0.72 * np.sin(np.clip(u, 0.0, 1.0) * math.pi * 0.86))
    v = (ly - u * 2.2) / np.maximum(1.0, fan_w * 0.5)

    inside = (u >= -0.02) & (u <= 1.0) & (np.abs(v) <= 1.0)
    if not np.any(inside):
        return

    u_c = np.clip(u, 0.0, 1.0)
    ray_angle = np.arctan2(ly, np.maximum(1.0, lx))
    rays = (0.5 + 0.5 * np.cos(ray_angle * 22.0)) ** 2

    # Soft translucent membrane with delicate rays and feathered root/tip
    edge = np.minimum(1.0 - np.abs(v), 1.0 - u_c)
    edge_fade = smoothstep(edge / 0.22)
    root_fade = smoothstep((u_c + 0.02) / 0.14)
    tip_fade = 1.0 - 0.38 * (u_c ** 1.6)
    fin_a = np.where(inside, alpha_max * edge_fade * root_fade * tip_fade * (0.72 + 0.35 * rays), 0.0)

    # Blend base_rgb -> tip_rgb with subtle ray brightening
    b_col = np.array(base_rgb, dtype=np.float32)
    t_col = np.array(tip_rgb, dtype=np.float32)
    col = b_col * (1.0 - u_c[..., None]) + t_col * u_c[..., None]
    col = np.clip(col * light * (0.90 + 0.18 * rays[..., None]), 0.0, 255.0)

    # Standard Porter-Duff source-over onto premultiplied/straight RGBA canvas
    dst = canvas[y0:y1, x0:x1]
    sa = fin_a[..., None]
    da = dst[..., 3:4] / 255.0
    out_a = sa + da * (1.0 - sa)
    safe_a = np.maximum(out_a, 1e-5)
    out_rgb = (col * sa + dst[..., :3] * da * (1.0 - sa)) / safe_a
    dst[..., :3] = np.clip(out_rgb, 0.0, 255.0)
    dst[..., 3:4] = np.clip(out_a * 255.0, 0.0, 255.0)


def pad_base(base_arr, pad_x, pad_y):
    H, W, _ = base_arr.shape
    out = np.zeros((H + pad_y * 2, W + pad_x * 2, 4), dtype=np.float32)
    out[pad_y:pad_y + H, pad_x:pad_x + W] = base_arr
    return out


def render_swimmer(base_arr, phase, facing_right, cfg):
    """
    Renders a single frame of a side-profile swimmer (butterflyfish, tang,
    moorish idol, or triggerfish) using photorealistic mesh warping +
    species-specific fin animation.
    """
    pad_x = cfg.get('pad_x', 16)
    pad_y = cfg.get('pad_y', 18)
    padded = pad_base(base_arr, pad_x, pad_y)
    H, W, _ = padded.shape

    # Fish bounding box inside padded canvas
    fx0, fx1 = pad_x, W - pad_x
    fy0, fy1 = pad_y, H - pad_y
    fw = max(1.0, float(fx1 - fx0))
    fh = max(1.0, float(fy1 - fy0))

    yy, xx = np.mgrid[0:H, 0:W].astype(np.float32)

    # Normalized coordinates along fish body:
    # u = 0 at snout, 1 at tail tip
    # v = -1 at top edge, +1 at bottom edge
    if facing_right:
        u = (fx1 - xx) / fw
    else:
        u = (xx - fx0) / fw
    v = ((yy - fy0) / fh) * 2.0 - 1.0

    dx = np.zeros((H, W), dtype=np.float32)
    dy = np.zeros((H, W), dtype=np.float32)
    light = np.ones((H, W), dtype=np.float32)

    # Subtle gentle buoyancy bob
    bob = math.sin(phase) * cfg.get('bob_amp', 1.2)
    dy += bob

    mode = cfg['mode']

    if mode == 'subtle_tail':
        # Realistic, restrained side-profile swimming:
        # Head & trunk stay 100% rigid; ONLY the caudal tail behind the peduncle
        # sweeps left/right with true side-view horizontal foreshortening,
        # subtle 3D light/shadow turn, and a tiny natural vertical flick.
        ped_u = cfg.get('peduncle_u', 0.80)
        tail_t = smoothstep((u - (ped_u - 0.05)) / max(0.06, 1.0 - (ped_u - 0.05)))

        # Optional vertical window for deep-bodied fish (e.g. butterflyfish) whose
        # rounded dorsal/anal fins extend past peduncle_u above/below the tail notch
        tv_min = cfg.get('tail_v_min')
        tv_max = cfg.get('tail_v_max')
        if tv_min is not None and tv_max is not None:
            caudal_v = smoothstep((v - tv_min) / 0.06) * smoothstep((tv_max - v) / 0.06)
            rear_fin_mask = tail_t * (1.0 - caudal_v)
            tail_t = tail_t * caudal_v
        else:
            rear_fin_mask = 0.0

        stroke = math.sin(phase)          # -1 (away) .. +1 (toward camera)
        foreshort_amt = stroke * stroke   # both left & right swings shorten tail in side view

        # Horizontal foreshortening pulls tail tips gently inward toward peduncle
        tail_dir = -1.0 if facing_right else 1.0
        max_shorten = cfg.get('tail_shorten', 0.22)
        tail_span_px = fw * (1.0 - ped_u)
        dx -= tail_dir * foreshort_amt * max_shorten * tail_span_px * (tail_t ** 1.25)

        # Tiny vertical perspective flick (never rubbery dolphin-flapping)
        dy += stroke * cfg.get('tail_flick_y', 2.0) * (tail_t ** 1.5)

        # Subtle 3D shading as flat tail turns toward/away from overhead tank light
        light += stroke * cfg.get('tail_light', 0.14) * tail_t

        # Optional delicate trailing feather on outer rear dorsal/anal fin rims
        feather = cfg.get('rear_fin_feather', 0.0)
        if feather > 0.0 and isinstance(rear_fin_mask, np.ndarray):
            f_wave = np.sin(phase - 0.8 + np.abs(v) * 1.4)
            dy += f_wave * feather * rear_fin_mask
            light += f_wave * 0.08 * rear_fin_mask

    elif mode in ('labriform', 'carangiform', 'moorish'):
        # Traveling sinusoidal tail/posterior wave (head & eye remain rock-solid!)
        tail_start = cfg.get('tail_start', 0.42)
        tail_amp = cfg.get('tail_amp', 7.5)
        tail_wave_k = cfg.get('tail_wave_k', 2.4)

        rear_t = smoothstep((u - tail_start) / max(0.05, 1.0 - tail_start))
        wave = np.sin(phase - rear_t * tail_wave_k)
        wave_slope = np.cos(phase - rear_t * tail_wave_k)

        # Lateral tail sweep + slight realistic horizontal foreshortening
        dy += wave * tail_amp * (rear_t ** 1.35)
        foreshort = (1.0 - np.abs(wave) * 0.08 * rear_t)
        # Pull tail tip slightly inward along fish axis when swept wide
        tail_dir = -1.0 if facing_right else 1.0
        dx += tail_dir * (1.0 - foreshort) * fw * 0.16 * rear_t

        # Subtle underwater specular sheen as body/tail flexes
        light += wave_slope * 0.07 * rear_t

        # Moorish Idol: flowing traveling wave along the upper dorsal streamer!
        if mode == 'moorish':
            # Streamer occupies the upper region (v < -0.15) trailing rearward (u > 0.28)
            streamer_y = smoothstep((-0.10 - v) / 0.35)
            streamer_x = smoothstep((u - 0.24) / 0.32)
            s_mask = streamer_y * streamer_x
            s_prog = np.clip((u - 0.24) / 0.76, 0.0, 1.0)
            s_wave = np.sin(phase - s_prog * 4.2)
            dy += s_wave * 9.5 * (s_prog ** 1.15) * s_mask
            dx += tail_dir * np.cos(phase - s_prog * 4.2) * 2.5 * s_prog * s_mask
            light += np.cos(phase - s_prog * 4.2) * 0.08 * s_mask

    elif mode == 'balistiform':
        # Triggerfish: stout armored body stays 100% rigid like a submarine;
        # opposing traveling sinusoidal waves (2x) ripple STRICTLY along the
        # thin dorsal & anal fin ribbons without touching the body!
        d_lo = cfg.get('dorsal_u_start', cfg.get('fin_u_start', 0.50))
        d_hi = cfg.get('dorsal_u_end', cfg.get('fin_u_end', 0.76))
        a_lo = cfg.get('anal_u_start', cfg.get('fin_u_start', 0.54))
        a_hi = cfg.get('anal_u_end', cfg.get('fin_u_end', 0.80))
        v_top = cfg.get('dorsal_v_max', -0.50)
        v_top_slope = cfg.get('dorsal_v_slope', 0.0)
        v_bot = cfg.get('anal_v_min', 0.78)
        v_bot_slope = cfg.get('anal_v_slope', -0.60)

        dorsal_u_mask = smoothstep((u - d_lo) / 0.04) * smoothstep((d_hi - u) / 0.04)
        anal_u_mask = smoothstep((u - a_lo) / 0.04) * smoothstep((a_hi - u) / 0.04)

        dorsal_thresh = v_top + v_top_slope * np.clip(u - d_lo, 0.0, 0.35)
        anal_thresh = v_bot + v_bot_slope * np.clip(u - a_lo, 0.0, 0.35)

        dorsal_mask = dorsal_u_mask * smoothstep((dorsal_thresh - v) / 0.08)
        anal_mask = anal_u_mask * smoothstep((v - anal_thresh) / 0.08)

        d_prog = np.clip((u - d_lo) / max(0.05, d_hi - d_lo), 0.0, 1.0)
        a_prog = np.clip((u - a_lo) / max(0.05, a_hi - a_lo), 0.0, 1.0)
        wave_top = np.sin(phase * 2.0 - d_prog * math.tau * 1.45)
        wave_bot = np.sin(phase * 2.0 + math.pi - a_prog * math.tau * 1.45)

        amp = cfg.get('fin_wave_amp', 2.8)
        dy += (wave_top * dorsal_mask + wave_bot * anal_mask) * amp
        dx += (np.cos(phase * 2.0 - d_prog * math.tau * 1.45) * dorsal_mask +
               np.cos(phase * 2.0 + math.pi - a_prog * math.tau * 1.45) * anal_mask) * 1.1
        light += (wave_top * dorsal_mask + wave_bot * anal_mask) * 0.16

        # Subtle rudder tail (gentle side-view foreshortening + minimal flick)
        ped_u = cfg.get('peduncle_u', 0.80)
        rudder_t = smoothstep((u - (ped_u - 0.03)) / max(0.05, 1.0 - (ped_u - 0.03)))
        stroke = math.sin(phase)
        tail_dir = -1.0 if facing_right else 1.0
        dx -= tail_dir * (stroke * stroke) * cfg.get('tail_shorten', 0.10) * (fw * (1.0 - ped_u)) * rudder_t
        dy += stroke * cfg.get('tail_flick_y', 0.9) * (rudder_t ** 1.4)
        light += stroke * 0.09 * rudder_t

    # Localized rowing/fanning warp directly on a visible photo pectoral fin
    ppec = cfg.get('photo_pectoral')
    if ppec is not None:
        pu0 = ppec['u_hinge']
        pu1 = ppec['u_tip']
        pv_mid = ppec['v_mid']
        pv_rad = ppec['v_rad']
        # Ramp smoothly from 0 at gill hinge (pu0) to 1 near trailing edge, then taper cleanly outside
        u_prog = np.clip((u - pu0) / max(0.02, pu1 - pu0), 0.0, 1.0)
        u_in = smoothstep((u - pu0) / 0.03) * smoothstep((pu1 + 0.035 - u) / 0.035)
        v_dist = np.abs(v - pv_mid) / max(0.04, pv_rad)
        v_in = smoothstep((1.0 - v_dist) / 0.35)
        p_mask = u_in * v_in * (u_prog ** 0.75)

        p_phase = phase * ppec.get('freq', 2.0)
        tail_dir = -1.0 if facing_right else 1.0
        # Elliptical sculling stroke: opens forward/outward, sweeps back & up/down
        dx += tail_dir * math.sin(p_phase) * ppec.get('amp_x', 4.2) * p_mask
        dy += math.cos(p_phase) * ppec.get('amp_y', 3.0) * p_mask
        light += math.sin(p_phase + 0.5) * ppec.get('light_amp', 0.24) * p_mask

    # Inverse warp lookup
    frame = sample_bilinear(padded, xx - dx, yy - dy)

    # Apply subtle 3D crest/trough underwater illumination
    frame[..., :3] = np.clip(frame[..., :3] * light[..., None], 0.0, 255.0)

    # Overlay photo-matched translucent pectoral fin rowing cleanly at gill pivot
    pec = cfg.get('pectoral')
    if pec is not None:
        if facing_right:
            px = fx1 - pec['u'] * fw
        else:
            px = fx0 + pec['u'] * fw
        py = fy0 + pec['v'] * fh + bob
        composite_pectoral_fin(
            frame, px, py,
            length=fw * pec['len'],
            width=fh * pec['wid'],
            facing_right=facing_right,
            fin_phase=phase * 2.0,
            max_pitch_deg=pec.get('pitch', 17.0),
            base_rgb=pec['base_rgb'],
            tip_rgb=pec['tip_rgb'],
            alpha_max=pec.get('alpha', 0.56),
        )

    return np.clip(frame, 0, 255).astype(np.uint8)


def render_stingray(base_arr, phase):
    """
    Renders a benthic spotted stingray frame with authentic rajiform locomotion:
    a smooth, continuous front-to-back traveling S-wave ripples along the outer
    yellow-orange disc margin (with 3D crest/trough specular shading), while the
    raised head/eyes and central spotted dome stay poised and the striped tail
    trails gently behind.
    FacesRight = false (snout left, tail right).
    """
    pad_x, pad_y = 16, 20
    padded = pad_base(base_arr, pad_x, pad_y)
    H, W, _ = padded.shape
    fx0, fx1 = pad_x, W - pad_x
    fy0, fy1 = pad_y, H - pad_y
    fw = max(1.0, float(fx1 - fx0))
    fh = max(1.0, float(fy1 - fy0))

    yy, xx = np.mgrid[0:H, 0:W].astype(np.float32)
    u = (xx - fx0) / fw                 # 0 at snout (left) .. 1 at tail tip (right)
    v = ((yy - fy0) / fh) * 2.0 - 1.0   # -1 top tail tip .. +1 bottom disc rim

    # Gentle calm hover heave
    heave = math.sin(phase) * 1.2
    dy = np.full((H, W), heave, dtype=np.float32)
    dx = np.zeros((H, W), dtype=np.float32)
    light = np.ones((H, W), dtype=np.float32)

    # Outer disc margin mask:
    # Eyes & central green dome (v < v_margin) stay calm & poised;
    # the yellow-orange undulating disc rim below v_margin ripples front-to-back.
    disc_u = smoothstep((u - 0.01) / 0.07) * smoothstep((0.83 - u) / 0.07)
    v_margin = (
        0.30
        - 0.18 * smoothstep((u - 0.52) / 0.14)
        - 0.12 * smoothstep((0.16 - u) / 0.10)
    )
    rim_t = np.clip((v - v_margin) / 0.62, 0.0, 1.0)
    rim_mask = (rim_t ** 1.05) * disc_u

    # Continuous front-to-back rajiform traveling S-wave (~1.45 wavelengths along disc)
    u_disc = np.clip(u / 0.80, 0.0, 1.0)
    wave_phase = phase - u_disc * math.tau * 1.45
    wave = np.sin(wave_phase)
    wave_slope = np.cos(wave_phase)

    dy += wave * 7.8 * rim_mask
    dx += wave_slope * 1.8 * rim_mask
    light += wave_slope * 0.20 * rim_mask

    # Gentle sinuous follow-through along the raised striped tail (u = 0.66..1.00, v < +0.12)
    tail_t = smoothstep((u - 0.66) / 0.32) * smoothstep((0.14 - v) / 0.18)
    tail_wave = np.sin(phase - 2.2 + tail_t * 2.0)
    dy += tail_wave * 3.8 * (tail_t ** 1.3)
    dx -= np.cos(phase - 2.2 + tail_t * 2.0) * 1.2 * tail_t

    frame = sample_bilinear(padded, xx - dx, yy - dy)
    frame[..., :3] = np.clip(frame[..., :3] * light[..., None], 0.0, 255.0)
    return np.clip(frame, 0, 255).astype(np.uint8)


SPECIES_CONFIG = {
    'yellow-butterflyfish': {
        'frames': 30, 'facing_right': True, 'mode': 'subtle_tail',
        'peduncle_u': 0.84, 'tail_v_min': -0.28, 'tail_v_max': 0.58,
        'tail_shorten': 0.24, 'tail_flick_y': 1.8, 'tail_light': 0.15,
        'rear_fin_feather': 1.1, 'bob_amp': 0.6,
        'pectoral': {
            'u': 0.28, 'v': 0.60, 'len': 0.145, 'wid': 0.105, 'pitch': 15.0,
            'base_rgb': (232, 194, 48), 'tip_rgb': (252, 238, 152), 'alpha': 0.56,
        },
    },
    'orange-butterflyfish': {
        'frames': 30, 'facing_right': True, 'mode': 'subtle_tail',
        'peduncle_u': 0.85, 'tail_v_min': -0.44, 'tail_v_max': 0.33,
        'tail_shorten': 0.24, 'tail_flick_y': 1.8, 'tail_light': 0.15,
        'rear_fin_feather': 1.0, 'bob_amp': 0.55,
        'pectoral': {
            'u': 0.36, 'v': 0.62, 'len': 0.14, 'wid': 0.10, 'pitch': 15.0,
            'base_rgb': (168, 128, 86), 'tip_rgb': (238, 244, 250), 'alpha': 0.56,
        },
    },
    'blue-tang': {
        'frames': 30, 'facing_right': False, 'mode': 'subtle_tail',
        'peduncle_u': 0.80, 'tail_shorten': 0.24, 'tail_flick_y': 2.0, 'tail_light': 0.15,
        'bob_amp': 0.6,
        'pectoral': {
            'u': 0.28, 'v': 0.56, 'len': 0.125, 'wid': 0.115, 'pitch': 13.0,
            'base_rgb': (42, 102, 212), 'tip_rgb': (242, 216, 68), 'alpha': 0.46,
        },
    },
    'moorish-idol': {
        'frames': 30, 'facing_right': True, 'mode': 'moorish',
        'tail_start': 0.60, 'tail_amp': 4.0, 'tail_wave_k': 2.0,
        'pad_x': 18, 'pad_y': 20,
        'pectoral': {
            'u': 0.25, 'v': 0.58, 'len': 0.15, 'wid': 0.11, 'pitch': 18.0,
            'base_rgb': (54, 60, 74), 'tip_rgb': (204, 220, 234), 'alpha': 0.62,
        },
    },
    'blue-triggerfish': {
        'frames': 40, 'facing_right': True, 'mode': 'balistiform',
        'dorsal_u_start': 0.44, 'dorsal_u_end': 0.75, 'dorsal_v_max': -0.48, 'dorsal_v_slope': 1.20,
        'anal_u_start': 0.53, 'anal_u_end': 0.76, 'anal_v_min': 0.64, 'anal_v_slope': -1.95,
        'fin_wave_amp': 3.2, 'peduncle_u': 0.76, 'tail_shorten': 0.14, 'tail_flick_y': 1.2,
        'bob_amp': 0.4, 'pad_x': 16, 'pad_y': 20,
        'photo_pectoral': {
            'u_hinge': 0.29, 'u_tip': 0.42, 'v_mid': 0.23, 'v_rad': 0.23,
            'amp_x': 4.2, 'amp_y': 3.0, 'light_amp': 0.24, 'freq': 2.0,
        },
    },
    'clown-triggerfish': {
        'frames': 40, 'facing_right': False, 'mode': 'balistiform',
        'dorsal_u_start': 0.53, 'dorsal_u_end': 0.74, 'dorsal_v_max': -0.58, 'dorsal_v_slope': 1.70,
        'anal_u_start': 0.58, 'anal_u_end': 0.80, 'anal_v_min': 0.86, 'anal_v_slope': -2.60,
        'fin_wave_amp': 2.8, 'peduncle_u': 0.80, 'tail_shorten': 0.10, 'tail_flick_y': 0.8,
        'bob_amp': 0.35, 'pad_x': 16, 'pad_y': 18,
        'pectoral': {
            'u': 0.30, 'v': 0.52, 'len': 0.11, 'wid': 0.09, 'pitch': 12.0,
            'base_rgb': (178, 212, 220), 'tip_rgb': (232, 246, 250), 'alpha': 0.44,
        },
    },
    'stingray': {
        'frames': 40, 'facing_right': False, 'mode': 'rajiform',
    },
}


def export_all(output_dirs, only_species=None):
    bases_dir = os.path.join('AquariumSpriteGenerator', 'PhotoBases')
    for species, cfg in SPECIES_CONFIG.items():
        if only_species and species not in only_species:
            continue
        base_path = os.path.join(bases_dir, f'{species}.png')
        base_img = Image.open(base_path).convert('RGBA')
        base_arr = np.array(base_img, dtype=np.float32)
        n_frames = cfg['frames']

        frames = []
        for i in range(n_frames):
            phase = (i / float(n_frames)) * math.tau
            if cfg['mode'] == 'rajiform':
                fr = render_stingray(base_arr, phase)
            else:
                fr = render_swimmer(base_arr, phase, cfg['facing_right'], cfg)
            frames.append(apply_win95_sprite_style(fr))

        for out_root in output_dirs:
            sp_dir = os.path.join(out_root, 'Fish', species)
            os.makedirs(sp_dir, exist_ok=True)
            for i, img in enumerate(frames):
                img.save(os.path.join(sp_dir, f'frame-{i:02d}.png'))
            frames[0].save(os.path.join(sp_dir, 'preview.png'))

        w, h = frames[0].size
        print(f'Generated {n_frames:2d} photorealistic poses: {species:22s} ({w}x{h})')


if __name__ == '__main__':
    import sys
    only = set(sys.argv[1:]) if len(sys.argv) > 1 else None
    export_all(['Sprites', os.path.join('AquariumSpriteGenerator', 'Sprites')], only_species=only)
