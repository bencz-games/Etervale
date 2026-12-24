"""Shared operational helpers. Product behavior remains in the existing tools."""
from __future__ import annotations
import hashlib
import json
from pathlib import Path
import re
import shlex
import shutil
import sqlite3
import subprocess
import sys
from contextlib import closing

ROOT = Path(__file__).resolve().parents[1]


PROFILE = 'etervale-material-v1'


PACKAGE = 'com.etervale.game'


REMOTE = f'/sdcard/Android/data/{PACKAGE}/files'


COOKED = REMOTE + '/assets/cooked'


ACTIVE = COOKED + '/' + PROFILE


HEX = re.compile(r'[0-9a-f]{64}\Z')


class Stop(Exception):
    """An unmet precondition or validation failure."""


def require(condition, message):
    if not condition:
        raise Stop(message)


def run(*args, cwd=ROOT, capture=False, secret=False, input_bytes=None):
    command = [str(x) for x in args]
    print('+ ' + (command[0] + ' [arguments hidden]' if secret else shlex.join(command)), flush=True)
    result = subprocess.run(command, cwd=cwd, check=False, input=input_bytes,
                            stdout=subprocess.PIPE if capture else None,
                            stderr=subprocess.PIPE if capture else None)
    if result.returncode:
        if capture and not secret:
            print((result.stderr or result.stdout).decode('utf-8', 'replace')[-4000:], file=sys.stderr)
        raise Stop(f'{Path(command[0]).name} exited with status {result.returncode}')
    return result.stdout if capture else None


def output(*args, cwd=ROOT):
    return run(*args, cwd=cwd, capture=True).decode('utf-8', 'replace').strip()


def python(*args):
    run(sys.executable, '-B', *args)


def git(*args):
    return output('git', *args)


def digest(path):
    h = hashlib.sha256()
    with path.open('rb') as f:
        for chunk in iter(lambda: f.read(1024 * 1024), b''):
            h.update(chunk)
    return h.hexdigest()


def read_json(path):
    return json.loads(path.read_text(encoding='utf-8'))


def write_json(path, value):
    with path.open('x', encoding='utf-8', newline='\n') as f:
        json.dump(value, f, indent=2, ensure_ascii=False)
        f.write('\n')


def file(path):
    require(path is not None, 'A file path is required')
    path = Path(path).expanduser().resolve()
    require(path.is_file() and path.stat().st_size > 0, f'File missing or empty: {path}')
    return path


def directory(path):
    require(path is not None, 'A directory path is required')
    path = Path(path).expanduser().resolve()
    require(path.is_dir(), f'Directory missing: {path}')
    return path


def new_directory(path):
    path = Path(path).expanduser().resolve()
    path.mkdir(parents=True, exist_ok=False, mode=0o700)
    return path


def safe_name(name):
    require(re.fullmatch(r'[A-Za-z0-9][A-Za-z0-9._-]{0,100}', name) is not None,
            'Use a simple name of 1..101 letters, digits, dots, underscores or hyphens')
    return name


def tool(name):
    require(shutil.which(str(name)), f'Missing executable: {name}')
    return str(name)


def dotnet_build(project, config='Release'):
    run('dotnet', 'build', project, '-c', config, '-m:1', '-warnaserror')


def dotnet_run(project, *args, config='Release', secret=False):
    run('dotnet', 'run', '--project', project, '-c', config, '--no-build', '--', *args, secret=secret)


def check_assets(path, server=False, font=False):
    path = directory(path)
    for name in ('char', 'Field', 'Effect', 'image', 'sky', 'wav', 'Hud') + (('GameServer',) if server else ()):
        require((path / name).is_dir(), f'Missing original assets: {path / name}')
    if font:
        file(path / 'Hud/Fonts/DejaVuSans.ttf')
    return path


def android_paths(a):
    sdk, ndk, jdk = map(directory, (a.sdk, a.ndk, a.jdk))
    require(ndk.name == '27.2.12479018', 'Baseline NDK must be 27.2.12479018')
    return ['--sdk', sdk, '--ndk', ndk, '--jdk', jdk]


def inventory(folder):
    """Independent inventory for transport; exclude no files and refuse symlinks."""
    result = {}
    for p in sorted(folder.rglob('*')):
        require(not p.is_symlink(), f'Symlink in transfer source: {p}')
        if p.is_file():
            name = p.relative_to(folder).as_posix()
            require(not any(c in name for c in ('\n', '\r', '\\')), f'Unsafe checksum-list name: {name!r}')
            result[name] = digest(p)
        else:
            require(p.is_dir(), f'Unexpected file type: {p}')
    require(result, 'No files to transfer')
    return result


def sqlite_snapshot(source, dest):
    require(not dest.exists(), 'Snapshot destination already exists')
    with closing(sqlite3.connect(source.as_uri() + '?mode=ro', uri=True)) as src, closing(sqlite3.connect(dest)) as target:
        src.backup(target)
        require(target.execute('PRAGMA integrity_check').fetchall() == [('ok',)], 'SQLite integrity check failed')
        target.execute('PRAGMA journal_mode=DELETE')
    print(f'PASS: consistent SQLite snapshot: {dest}')


def checksum_list(folder, names, filename):
    require(not (folder / filename).exists(), 'Checksum file already exists')
    (folder / filename).write_text(''.join(f'{digest(file(folder / n))}  {n}\n' for n in names), encoding='utf-8', newline='\n')


def verify_checksums(folder, filename):
    require(not (folder / filename).is_symlink(), 'Checksum file must not be a symlink')
    rows = {}
    for line in file(folder / filename).read_text(encoding='utf-8').splitlines():
        sha, sep, name = line.partition('  ')
        require(sep and HEX.fullmatch(sha) and safe_name(name) and name not in rows, 'Invalid checksum entry')
        require(not (folder / name).is_symlink(), f'Unexpected symlink in backup: {name}')
        require(digest(file(folder / name)) == sha, f'Checksum mismatch: {name}')
        rows[name] = sha
    require(rows, 'Empty checksum file')
    return rows
