"""Generate the launcher's .ico (a rounded blue/teal tile with a white play mark)."""

from __future__ import annotations

from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter


ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT / "src" / "LocalModelLauncher" / "Assets"
ASSETS.mkdir(parents=True, exist_ok=True)

S = 1024


def build_icon() -> Image.Image:
    # Diagonal blue -> teal gradient.
    y, x = np.mgrid[0:S, 0:S].astype(np.float32)
    mix = np.clip((x + y) / (2 * (S - 1)), 0.0, 1.0)
    start = np.array([59, 130, 246], dtype=np.float32)
    end = np.array([8, 145, 178], dtype=np.float32)
    rgb = start[None, None, :] * (1.0 - mix[..., None]) + end[None, None, :] * mix[..., None]
    rgb = np.clip(rgb, 0, 255).astype(np.uint8)
    gradient = Image.fromarray(rgb, "RGB").convert("RGBA")

    # Rounded-square mask.
    mask = Image.new("L", (S, S), 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, S - 1, S - 1), radius=int(S * 0.28), fill=255)

    icon = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    icon.paste(gradient, (0, 0), mask)

    # Soft glow in the upper-left, clipped to the rounded tile.
    glow = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    ImageDraw.Draw(glow).ellipse((-S * 0.28, -S * 0.50, S * 0.86, S * 0.64), fill=(255, 255, 255, 34))
    glow = glow.filter(ImageFilter.GaussianBlur(S * 0.035))
    icon = Image.alpha_composite(icon, Image.composite(glow, Image.new("RGBA", (S, S), (0, 0, 0, 0)), mask))

    # Play mark with a soft shadow.
    points = [(S * 0.375, S * 0.285), (S * 0.375, S * 0.715), (S * 0.715, S * 0.50)]
    shadow = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    ImageDraw.Draw(shadow).polygon([(px, py + S * 0.030) for px, py in points], fill=(0, 45, 75, 105))
    shadow = shadow.filter(ImageFilter.GaussianBlur(S * 0.015))
    icon = Image.alpha_composite(icon, shadow)
    ImageDraw.Draw(icon).polygon(points, fill=(255, 255, 255, 255))

    return icon


def main() -> None:
    icon = build_icon()
    icon.save(ASSETS / "app.png")
    sizes = [(256, 256), (128, 128), (64, 64), (48, 48), (40, 40), (32, 32), (24, 24), (20, 20), (16, 16)]
    # Pillow resizes the base image for each ICO entry with high-quality Lanczos filtering.
    icon.save(ASSETS / "app.ico", format="ICO", sizes=sizes)
    print(f"wrote {ASSETS / 'app.ico'}")


if __name__ == "__main__":
    main()
