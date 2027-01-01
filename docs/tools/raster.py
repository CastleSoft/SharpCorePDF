"""Raster helpers shared by the Python validators, built on NumPy and raw renderer samples.

Pillow is deliberately not a validation dependency: PDFium and MuPDF hand back raw samples, and NumPy
compares and writes them without a second image library in the pinned validator environment. The luma
weights, the 5 x 5 minimum filter and the bicubic resize coefficients reproduce the Pillow operations the
validators used before, so the calibrated thresholds and report images do not move.
"""

from __future__ import annotations

import math
import struct
import zlib
from pathlib import Path

import numpy as np

_PRECISION_BITS = 22
_HALF = 1 << (_PRECISION_BITS - 1)
_SCALE = 1 << _PRECISION_BITS


def from_pdfium_rgb(bitmap) -> np.ndarray:
    """Returns a PDFium bitmap as an (H, W, 3) RGB copy, matching ``to_pil().convert("RGB")``."""
    samples = bitmap.to_numpy()
    mode = bitmap.mode

    if samples.ndim == 2:
        return np.repeat(samples[:, :, None], 3, axis=2).copy()

    if mode.startswith("BGR"):
        return samples[:, :, [2, 1, 0]].copy()

    if mode.startswith("RGB"):
        return samples[:, :, :3].copy()

    raise ValueError(f"the PDFium bitmap mode {mode} is not one this validation compares")


def rgb_to_luma(rgb: np.ndarray) -> np.ndarray:
    """Returns 8-bit luma with the integer weights and rounding Pillow's ``convert("L")`` uses."""
    values = rgb.astype(np.int32)
    luma = (values[:, :, 0] * 19595 + values[:, :, 1] * 38470 + values[:, :, 2] * 7471 + 32768) >> 16
    return luma.astype(np.uint8)


def from_mupdf_pixmap(pixmap) -> np.ndarray:
    """Returns a MuPDF pixmap's 1 or 3 samples as an (H, W) or (H, W, 3) uint8 copy."""
    channels = pixmap.n
    if channels not in (1, 3):
        raise ValueError(f"the MuPDF pixmap has {channels} channels, which this validation does not compare")

    rows = np.frombuffer(pixmap.samples, dtype=np.uint8).reshape(pixmap.height, pixmap.stride)
    pixels = rows[:, : pixmap.width * channels].copy()

    if channels == 1:
        return pixels

    return pixels.reshape(pixmap.height, pixmap.width, 3)


def erode_5(mask: np.ndarray) -> np.ndarray:
    """Returns the boolean erosion of a mask by a 5 x 5 window, edges replicated as Pillow's MinFilter."""
    padded = np.pad(mask.astype(bool), 2, mode="edge")
    height, width = mask.shape
    result = np.ones_like(mask, dtype=bool)

    for dy in range(5):
        for dx in range(5):
            result &= padded[dy : dy + height, dx : dx + width]

    return result


def _bicubic(x: float) -> float:
    x = abs(x)
    a = -0.5

    if x < 1.0:
        return ((a + 2.0) * x - (a + 3.0)) * x * x + 1.0

    if x < 2.0:
        return (((x - 5.0) * x + 8.0) * x - 4.0) * a

    return 0.0


def _coeff_matrix(in_size: int, out_size: int) -> np.ndarray:
    """Builds Pillow's quantized bicubic coefficients for one axis, with the same support and rounding."""
    scale = in_size / out_size
    filterscale = max(scale, 1.0)
    support = 2.0 * filterscale
    ksize = math.ceil(support) * 2 + 1
    inv = 1.0 / filterscale
    weights = np.zeros((out_size, in_size), dtype=np.int64)

    for xx in range(out_size):
        center = (xx + 0.5) * scale
        xmin = int(center - support + 0.5)
        if xmin < 0:
            xmin = 0
        xmax = int(center + support + 0.5)
        if xmax > in_size:
            xmax = in_size
        xmax -= xmin

        raw = np.zeros(ksize, dtype=np.float64)
        total = 0.0
        for x in range(xmax):
            w = _bicubic((x + xmin - center + 0.5) * inv)
            raw[x] = w
            total += w

        if total != 0.0:
            raw[:xmax] /= total

        for x in range(xmax):
            w = raw[x] * _SCALE
            quantized = math.trunc(w - 0.5) if raw[x] < 0 else math.trunc(w + 0.5)
            weights[xx, xmin + x] = quantized

    return weights


def _resample_axis(array: np.ndarray, weights: np.ndarray, axis: int) -> np.ndarray:
    moved = np.moveaxis(array, axis, 0)
    values = moved.reshape(moved.shape[0], -1).astype(np.int64)
    accumulated = weights @ values + _HALF
    result = np.clip(accumulated >> _PRECISION_BITS, 0, 255).astype(np.uint8)
    result = result.reshape((weights.shape[0],) + moved.shape[1:])
    return np.moveaxis(result, 0, axis)


def resize(array: np.ndarray, height: int, width: int) -> np.ndarray:
    """Resizes an (H, W) or (H, W, 3) uint8 array like Pillow's default bicubic ``Image.resize``."""
    in_height, in_width = array.shape[:2]

    if (in_height, in_width) == (height, width):
        return array.copy()

    horizontal = in_width != width
    vertical = in_height != height
    horizontal_first = not ((in_height - height) > 0 and (in_height - height) > (in_width - width) * 2)
    result = array

    if horizontal_first:
        if horizontal:
            result = _resample_axis(result, _coeff_matrix(in_width, width), axis=1)
        if vertical:
            result = _resample_axis(result, _coeff_matrix(result.shape[0], height), axis=0)
    else:
        if vertical:
            result = _resample_axis(result, _coeff_matrix(in_height, height), axis=0)
        if horizontal:
            result = _resample_axis(result, _coeff_matrix(result.shape[1], width), axis=1)

    return result


def _png_chunk(tag: bytes, data: bytes) -> bytes:
    checksum = zlib.crc32(tag + data) & 0xFFFFFFFF
    return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", checksum)


def write_png(path: Path, pixels: np.ndarray) -> None:
    """Writes an 8-bit grayscale or RGB uint8 array as a PNG without an image library."""
    if pixels.ndim == 2:
        color_type, channels = 0, 1
    elif pixels.ndim == 3 and pixels.shape[2] == 3:
        color_type, channels = 2, 3
    else:
        raise ValueError(f"a PNG writer for 8-bit grayscale or RGB cannot write shape {pixels.shape}")

    height, width = pixels.shape[:2]
    rows = pixels.reshape(height, width * channels)
    raw = b"".join(b"\x00" + row.tobytes() for row in rows)
    header = struct.pack(">IIBBBBB", width, height, 8, color_type, 0, 0, 0)
    png = (
        b"\x89PNG\r\n\x1a\n"
        + _png_chunk(b"IHDR", header)
        + _png_chunk(b"IDAT", zlib.compress(raw, 9))
        + _png_chunk(b"IEND", b"")
    )

    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(png)
