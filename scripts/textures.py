"""Prepared material and ASTC cook orchestration with independent output validation."""
import hashlib
import json
from pathlib import Path
import struct
import sys
import tempfile
from common import (ROOT, PROFILE, HEX, check_assets, directory, digest, dotnet_build, dotnet_run,
                    file, read_json, require, run)

SUMMIT_REF = '0098d752650ecd91706933b10fc71fd8f410280b'


SUMMIT_FILES = {
    'SourceCode/tools/cook_textures_dds.py': '9389de8a312d3c6ceefaafd8a19209392d78529b',
    'SourceCode/tools/README_TEXTURE_COOKER_DDS.md': 'cd35e0324820fab922e6c6d45aa4af79e2550037',
}


MAGIC = bytes.fromhex('ab4b5458203131bb0d0a1a0a')


def astc_rows(manifest, fmt):
    obj = read_json(manifest)
    require(isinstance(obj, dict), 'Invalid manifest object')
    require(obj.get('format') == fmt and obj.get('profile') == PROFILE, 'Unexpected material manifest format/profile')
    rows = obj.get('entries')
    require(isinstance(rows, list) and rows, 'Empty material manifest')
    indexed = {}
    for row in rows:
        require(isinstance(row, dict), 'Invalid manifest entry')
        key = row.get('key', '')
        require(isinstance(key, str) and HEX.fullmatch(key) and key not in indexed, 'Invalid or duplicate variant key')
        for name in ('source_sha256', 'prepared_sha256'):
            require(isinstance(row.get(name), str) and HEX.fullmatch(row[name]), f'Invalid {name}: {key}')
        w, h, n = (row.get(k) for k in ('width', 'height', 'mip_count'))
        require(all(type(v) is int for v in (w, h, n)) and 0 < w <= 8192 and 0 < h <= 8192
                and w * h <= 64_000_000 and n == max(w, h).bit_length(), f'Invalid full mip chain: {key}')
        indexed[key] = row
    return indexed


def verify_profile(profile, prepared=None):
    profile = directory(profile)
    require(profile.name == PROFILE, f'Expected profile directory named {PROFILE}')
    rows = astc_rows(profile / 'manifest.json', 'ETERVALE_TEXTURE_COOK_MANIFEST_V1')
    original = astc_rows(file(prepared), 'ETERVALE_PREPARED_RGBA_V1') if prepared else None
    require(original is None or original.keys() == rows.keys(), 'Prepared/cooked inventory differs')
    expected = {'manifest.json'}
    payload = disk = 0
    for i, (key, row) in enumerate(rows.items(), 1):
        require(row.get('format') == 'ASTC4x4', f'Not ASTC4x4: {key}')
        if original is not None:
            require(all(row[k] == original[key][k] for k in ('width', 'height', 'mip_count',
                    'source_sha256', 'prepared_sha256')), f'Prepared/cooked entry differs: {key}')
        path = profile / (key + '.ktx')
        sidecar = profile / (key + '.ktx.sha256')
        expected.update((path.name, sidecar.name))
        require(path.is_file() and not path.is_symlink() and sidecar.is_file() and not sidecar.is_symlink(),
                f'Missing or unsafe KTX/sidecar: {key}')
        data = path.read_bytes()
        w, h, n = row['width'], row['height'], row['mip_count']
        header = MAGIC + struct.pack('<13I', 0x04030201, 0, 1, 0, 0x93b0, 0x1908, w, h, 0, 0, 1, n, 0)
        require(data[:64] == header, f'Invalid KTX header: {key}')
        pos = 64
        for level in range(n):
            size = ((max(1, w >> level) + 3) // 4) * ((max(1, h >> level) + 3) // 4) * 16
            require(pos + 4 + size <= len(data) and struct.unpack_from('<I', data, pos)[0] == size,
                    f'Invalid KTX mip {level}: {key}')
            pos += 4 + size
            payload += size
        checksum = hashlib.sha256(data).hexdigest()
        require(pos == len(data) and checksum == row.get('cooked_sha256') == sidecar.read_text().strip(),
                f'KTX length/hash mismatch: {key}')
        disk += len(data)
        if i % 2000 == 0:
            print(f'Validated {i}/{len(rows)}', flush=True)
    require({p.name for p in profile.iterdir()} == expected and not (profile / 'manifest.json').is_symlink(),
            'Unexpected files in ASTC profile')
    result = dict(status='PASS', variants=len(rows), payload_bytes=payload, ktx_bytes=disk,
                  manifest_sha256=digest(profile / 'manifest.json'))
    print(json.dumps(result, indent=2), flush=True)
    return result


def prepare(a):
    assets = check_assets(a.assets)
    target = Path(a.prepared).expanduser().resolve()
    require(not target.exists() and not target.is_relative_to(assets), 'Use a new prepared directory outside assets')
    dotnet_build('tools/PristonTale.AssetDump')
    dotnet_run('tools/PristonTale.AssetDump', '--prepare-material-textures', assets, target)
    astc_rows(file(target / 'manifest.json'), 'ETERVALE_PREPARED_RGBA_V1')


def cook(a):
    manifest = file(Path(a.prepared) / 'manifest.json')
    if a.expect_manifest_sha:
        require(digest(manifest) == a.expect_manifest_sha, 'Prepared manifest differs from requested identity')
    encoder = file(a.encoder)
    require(1 <= a.jobs <= 8, 'ASTC jobs must be 1..8')
    dest = Path(a.out).expanduser().resolve()
    require(not dest.is_relative_to(manifest.parent) and not manifest.parent.is_relative_to(dest),
            'Keep cooked output and prepared data separate')
    # Use a disposable copy of the exact two upstream blobs; never patch the caller's Summit checkout.
    with tempfile.TemporaryDirectory(prefix='etervale-cooker-') as tmp:
        work = Path(tmp)
        if a.summit:
            summit = directory(a.summit)
        else:
            summit = work / 'upstream'
            run('git', 'init', summit)
            run('git', '-C', summit, 'fetch', '--depth=1', 'https://github.com/GabrielAsafe/priston_summit.git', SUMMIT_REF)
        isolated = work / 'cooker'
        isolated.mkdir()
        for name, blob in SUMMIT_FILES.items():
            content = run('git', '-C', summit, 'show', f'{SUMMIT_REF}:{name}', capture=True)
            require(hashlib.sha1(f'blob {len(content)}\0'.encode() + content).hexdigest() == blob,
                    f'Unexpected Summit blob: {name}')
            path = isolated / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(content)
        run('git', 'init', cwd=isolated)
        for name in ('summit-cooker-etervale-prepared.patch', 'summit-cooker-etervale-astc.patch'):
            patch = ROOT / 'tools/texture-cooker/patches' / name
            run('git', 'apply', '--check', '--whitespace=error', patch, cwd=isolated)
            run('git', 'apply', '--whitespace=error', patch, cwd=isolated)
        tools = isolated / 'SourceCode/tools'
        run(sys.executable, '-B', '-m', 'unittest', '-v', 'test_etervale_prepared', 'test_etervale_astc', cwd=tools)
        smoke = work / 'smoke'
        smoke.mkdir()
        run(sys.executable, '-B', ROOT / 'scripts/codec_smoke.py', tools, encoder, smoke)
        run(sys.executable, '-u', '-B', tools / 'cook_textures_dds.py', '--etervale-prepared', manifest,
            '--etervale-astcenc', encoder, '--etervale-astc-jobs', a.jobs, '--output', dest, cwd=tools)
    verify_profile(dest / PROFILE, manifest)
