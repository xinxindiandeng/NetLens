#!/usr/bin/env python3
"""生成 NetLens 应用图标（纯标准库，无第三方依赖）。

输出：
  assets/netlens.ico  多尺寸 Windows 图标（16/24/32/48/64/128/256，32bpp BMP 帧）
  assets/netlens.png  256×256 RGBA PNG（Avalonia 窗口图标 / 文档用）

图形语义：蓝色圆角方块 + 白色放大镜（Lens）+ 镜片内三节点网络拓扑（抓包 / 网络分析）。
所有形状用 SDF 解析求值 + 4×4 超采样抗锯齿，保证小尺寸仍清晰。
"""
from __future__ import annotations

import math
import pathlib
import struct
import zlib

ROOT = pathlib.Path(__file__).resolve().parent.parent
OUT_DIR = ROOT / "assets"
ICO_SIZES = (16, 24, 32, 48, 64, 128, 256)
SUPERSAMPLE = 4


def _clamp(value: float, low: float = 0.0, high: float = 1.0) -> float:
    return low if value < low else high if value > high else value


def _mix(a: float, b: float, t: float) -> float:
    return a + (b - a) * t


def _smoothstep(edge0: float, edge1: float, x: float) -> float:
    if edge0 == edge1:
        return 1.0 if x >= edge1 else 0.0
    t = _clamp((x - edge0) / (edge1 - edge0))
    return t * t * (3.0 - 2.0 * t)


def _sdf_round_rect(px: float, py: float, cx: float, cy: float, half_w: float, half_h: float, radius: float) -> float:
    dx = abs(px - cx) - (half_w - radius)
    dy = abs(py - cy) - (half_h - radius)
    outside = math.hypot(max(dx, 0.0), max(dy, 0.0))
    inside = min(max(dx, dy), 0.0)
    return outside + inside - radius


def _sdf_circle(px: float, py: float, cx: float, cy: float, radius: float) -> float:
    return math.hypot(px - cx, py - cy) - radius


def _sdf_segment(px: float, py: float, ax: float, ay: float, bx: float, by: float) -> float:
    abx = bx - ax
    aby = by - ay
    length_sq = abx * abx + aby * aby
    if length_sq == 0.0:
        return math.hypot(px - ax, py - ay)
    t = _clamp(((px - ax) * abx + (py - ay) * aby) / length_sq)
    return math.hypot(px - (ax + abx * t), py - (ay + aby * t))


def _blend(dst: list[float], src_rgb: tuple[float, float, float], alpha: float) -> None:
    if alpha <= 0.0:
        return
    inv = 1.0 - alpha
    dst[0] = dst[0] * inv + src_rgb[0] * alpha
    dst[1] = dst[1] * inv + src_rgb[1] * alpha
    dst[2] = dst[2] * inv + src_rgb[2] * alpha
    dst[3] = dst[3] * inv + alpha


def _sample(x: float, y: float) -> tuple[float, float, float, float]:
    """在 256 设计坐标系内采样一点，返回直通 RGBA（0–1）。"""
    color = [0.0, 0.0, 0.0, 0.0]

    # 圆角方块背景：左上深蓝 → 右下亮蓝，带轻微左上高光。
    bg_d = _sdf_round_rect(x, y, 128.0, 128.0, 118.0, 118.0, 54.0)
    if bg_d < 1.2:
        bg_alpha = _smoothstep(0.8, -0.8, bg_d)
        t = _clamp((x + y) / 512.0)
        r = _mix(8.0 / 255.0, 64.0 / 255.0, t)
        g = _mix(82.0 / 255.0, 186.0 / 255.0, t)
        b = _mix(196.0 / 255.0, 255.0 / 255.0, t)
        highlight = _smoothstep(230.0, 0.0, math.hypot(x - 74.0, y - 58.0)) * 0.16
        r = _clamp(r + highlight)
        g = _clamp(g + highlight)
        b = _clamp(b + highlight)
        _blend(color, (r, g, b), bg_alpha)

    # 放大镜与网络节点（白色，带轻微底部投影增强层次）。
    ring_d = abs(math.hypot(x - 110.0, y - 108.0) - 56.0) - 15.0
    handle_d = _sdf_segment(x, y, 155.0, 153.0, 198.0, 196.0) - 14.0
    nodes = ((92.0, 92.0), (136.0, 84.0), (114.0, 132.0))
    edges = ((0, 1), (1, 2), (0, 2))
    edge_d = min(
        _sdf_segment(x, y, nodes[a][0], nodes[a][1], nodes[b][0], nodes[b][1]) for a, b in edges
    ) - 5.5
    node_d = min(_sdf_circle(x, y, cx, cy, 10.0) for cx, cy in nodes)

    symbol_d = min(ring_d, handle_d, edge_d, node_d)
    if symbol_d < 4.0:
        shadow_d = min(
            abs(math.hypot(x - 110.0, y - 104.0) - 56.0) - 15.0,
            _sdf_segment(x, y, 155.0, 149.0, 198.0, 192.0) - 14.0,
        )
        shadow_alpha = _smoothstep(4.0, -3.0, shadow_d) * 0.20
        _blend(color, (0.0, 0.10, 0.25), shadow_alpha)
        symbol_alpha = _smoothstep(1.1, -1.1, symbol_d)
        _blend(color, (1.0, 1.0, 1.0), symbol_alpha)

    return color[0], color[1], color[2], color[3]


def render_rgba(size: int) -> bytes:
    """渲染 size×size RGBA（自上而下逐行），4×4 超采样。"""
    out = bytearray(size * size * 4)
    scale = 256.0 / size
    sub = SUPERSAMPLE
    inv = 1.0 / (sub * sub)
    for py in range(size):
        base_y = py * scale
        for px in range(size):
            base_x = px * scale
            r = g = b = a = 0.0
            for sy in range(sub):
                y = base_y + (sy + 0.5) * scale / sub
                for sx in range(sub):
                    x = base_x + (sx + 0.5) * scale / sub
                    sr, sg, sb, sa = _sample(x, y)
                    r += sr * sa
                    g += sg * sa
                    b += sb * sa
                    a += sa
            a *= inv
            if a > 1e-6:
                r = r * inv / a
                g = g * inv / a
                b = b * inv / a
            idx = (py * size + px) * 4
            out[idx] = int(_clamp(r) * 255.0 + 0.5)
            out[idx + 1] = int(_clamp(g) * 255.0 + 0.5)
            out[idx + 2] = int(_clamp(b) * 255.0 + 0.5)
            out[idx + 3] = int(_clamp(a) * 255.0 + 0.5)
    return bytes(out)


def encode_png(size: int, rgba_top_down: bytes) -> bytes:
    def chunk(kind: bytes, payload: bytes) -> bytes:
        return struct.pack(">I", len(payload)) + kind + payload + struct.pack(">I", zlib.crc32(kind + payload) & 0xFFFFFFFF)

    stride = size * 4
    raw = bytearray()
    for row in range(size):
        raw.append(0)
        raw.extend(rgba_top_down[row * stride : (row + 1) * stride])
    ihdr = struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0)
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", ihdr) + chunk(b"IDAT", zlib.compress(bytes(raw), 9)) + chunk(b"IEND", b"")


def encode_ico_frame(size: int, rgba_top_down: bytes) -> bytes:
    """32bpp BMP 帧（BITMAPINFOHEADER + 自下而上 BGRA + 1bpp AND 掩码）。"""
    pixels = bytearray()
    for y in range(size - 1, -1, -1):
        row = rgba_top_down[y * size * 4 : (y + 1) * size * 4]
        for x in range(size):
            r, g, b, a = row[x * 4], row[x * 4 + 1], row[x * 4 + 2], row[x * 4 + 3]
            pixels.extend((b, g, r, a))
    mask_stride = ((size + 31) // 32) * 4
    mask = bytearray(mask_stride * size)
    for y in range(size):
        src_y = size - 1 - y
        for x in range(size):
            if rgba_top_down[(src_y * size + x) * 4 + 3] == 0:
                mask[y * mask_stride + x // 8] |= 0x80 >> (x % 8)
    header = struct.pack("<IiiHHIIiiII", 40, size, size * 2, 1, 32, 0, len(pixels) + len(mask), 0, 0, 0, 0)
    return header + bytes(pixels) + bytes(mask)


def encode_ico(frames: list[tuple[int, bytes]]) -> bytes:
    count = len(frames)
    directory = bytearray(struct.pack("<HHH", 0, 1, count))
    offset = 6 + 16 * count
    payload = bytearray()
    for size, frame in frames:
        directory.extend(
            struct.pack(
                "<BBBBHHII",
                0 if size >= 256 else size,
                0 if size >= 256 else size,
                0,
                0,
                1,
                32,
                len(frame),
                offset,
            )
        )
        payload.extend(frame)
        offset += len(frame)
    return bytes(directory) + bytes(payload)


def main() -> None:
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    frames: list[tuple[int, bytes]] = []
    png_256 = b""
    for size in ICO_SIZES:
        rgba = render_rgba(size)
        frames.append((size, encode_ico_frame(size, rgba)))
        if size == 256:
            png_256 = encode_png(size, rgba)
        print(f"rendered {size}x{size}")
    ico_path = OUT_DIR / "netlens.ico"
    png_path = OUT_DIR / "netlens.png"
    ico_path.write_bytes(encode_ico(frames))
    png_path.write_bytes(png_256)
    print(f"wrote {ico_path} ({ico_path.stat().st_size} bytes)")
    print(f"wrote {png_path} ({png_path.stat().st_size} bytes)")


if __name__ == "__main__":
    main()
