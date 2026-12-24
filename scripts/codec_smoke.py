#!/usr/bin/env python3
"""Exercise the patched cooker's real encoder before a long ASTC run."""
import subprocess
import sys
from pathlib import Path


def main():
    tools, encoder, work = map(Path, sys.argv[1:])
    sys.path.insert(0, str(tools))
    from PIL import Image
    from etervale_astc import encode_level
    colors = [(224, 32, 64, 200), (32, 224, 64, 144), (32, 64, 224, 80), (180, 160, 40, 255)]
    pixels = bytes(c for y in range(8) for x in range(8) for c in colors[(y // 4) * 2 + x // 4])
    if len(encode_level(encoder, work, pixels, 8, 8)) != 64:
        raise ValueError('Unexpected ASTC block size')
    subprocess.run([str(encoder), '-dl', str(work / 'level.astc'), str(work / 'decoded.png'), '-j', '1'], check=True)
    with Image.open(work / 'decoded.png') as image:
        image = image.convert('RGBA')
        if image.size != (8, 8):
            raise ValueError('Unexpected decoded dimensions')
        for y in range(8):
            for x in range(8):
                expected = colors[(y // 4) * 2 + x // 4]
                if max(abs(a - b) for a, b in zip(image.getpixel((x, y)), expected)) > 8:
                    raise ValueError(f'ASTC round-trip differs at {x},{y}')
    print('PASS: real encoder, orientation, RGBA and payload')


if __name__ == '__main__':
    main()
