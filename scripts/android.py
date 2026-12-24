"""Device installation, verified transfers, physical probe and controlled benchmark."""
import argparse
import csv
import getpass
import json
from pathlib import Path
import re
import shlex
import shutil
import statistics
import sys
import tarfile
import tempfile
import uuid
from common import (ROOT, PROFILE, PACKAGE, REMOTE, COOKED, ACTIVE, android_paths, check_assets, directory,
                    digest, dotnet_build, dotnet_run, file, git, inventory, new_directory, output,
                    read_json, require, run, safe_name, sqlite_snapshot, tool, write_json)
from desktop import world
from textures import verify_profile

class Adb:
    def __init__(self, a):
        self.command = [tool(a.adb), '-s', a.serial]
        require(output(*self.command, 'get-state') == 'device', 'Device not authorized/connected')

    def run(self, *args, **kwargs):
        return run(*self.command, *args, **kwargs)

    def shell(self, command, capture=False):
        result = self.run('shell', command, capture=capture)
        return result.decode('utf-8', 'replace').strip() if capture else None

    def absent(self, path):
        self.shell(f'test ! -e {shlex.quote(path)} && test ! -L {shlex.quote(path)}')

    def stop(self):
        self.shell(f'am force-stop {PACKAGE}')

    def move(self, source, target):
        # Never allow mv to nest a source in an existing directory.
        s, t = map(shlex.quote, (source, target))
        self.shell(f'test -d {s} && test ! -L {s} && test ! -e {t} && test ! -L {t} && mv {s} {t}')

    def installed_hash(self):
        paths = self.shell(f'pm path {PACKAGE}', True).splitlines()
        base = [p[8:] for p in paths if p.startswith('package:') and p.endswith('/base.apk')]
        require(len(base) == 1, 'Expected one installed base.apk')
        return self.shell('sha256sum ' + shlex.quote(base[0]), True).split()[0]


def remote_verify(adb, remote, files):
    with tempfile.TemporaryDirectory(prefix='etervale-checks-') as temp:
        local = Path(temp) / 'SHA256SUMS'
        local.write_text(''.join(f'{sha}  ./{name}\n' for name, sha in files.items()), encoding='utf-8', newline='\n')
        checks = REMOTE + '/.checks-' + uuid.uuid4().hex
        adb.absent(checks)
        try:
            adb.run('push', local, checks)
            # Hash in one remote process; the remote shell's exit status is authoritative.
            q = shlex.quote(remote)
            n = adb.shell(f'cd {q} && find . -type f | wc -l', True)
            require(n.strip().isdigit() and int(n) == len(files), f'Remote file count mismatch: {n} != {len(files)}')
            links = adb.shell(f'cd {q} && find . -type l | wc -l', True)
            require(links.strip() == '0', 'Remote profile contains symlinks')
            print(f'Verifying {len(files)} remote files; this can take time.', flush=True)
            adb.shell(f'cd {q} && sha256sum -c {shlex.quote(checks)}', capture=True)
        finally:
            adb.shell('rm -f ' + shlex.quote(checks))
    print(f'PASS: remote inventory and SHA-256 ({len(files)} files)')


def transfer(adb, folder, parent, target, files, transport='push'):
    staging = parent + '/.incoming-' + uuid.uuid4().hex
    adb.shell('mkdir -p ' + shlex.quote(parent))
    adb.absent(target)
    adb.absent(staging)
    print(f'Inactive staging path: {staging}', flush=True)
    if transport == 'push':
        adb.run('push', folder, staging)
    else:
        # Experimental alternative to the baseline's individual-file ADB push.
        with tempfile.TemporaryDirectory(prefix='etervale-tar-') as temp:
            archive = Path(temp) / 'profile.tar'
            with tarfile.open(archive, 'x', format=tarfile.USTAR_FORMAT) as tar:
                for name in files:
                    tar.add(folder / name, arcname=name, recursive=False)
            remote_tar = staging + '.tar'
            adb.absent(remote_tar)
            adb.run('push', archive, remote_tar)
            try:
                require(adb.shell('sha256sum ' + shlex.quote(remote_tar), True).split()[0] == digest(archive),
                        'Remote TAR checksum differs')
                adb.shell(f'mkdir {shlex.quote(staging)} && tar -xf {shlex.quote(remote_tar)} -C {shlex.quote(staging)}')
            finally:
                adb.shell('rm -f ' + shlex.quote(remote_tar))
    remote_verify(adb, staging, files)
    adb.move(staging, target)
    print(f'PASS: published {target}')


def android_install(a):
    apk = file(a.apk)
    if a.sha256:
        require(digest(apk) == a.sha256, 'APK checksum differs')
    adb = Adb(a)
    assets = check_assets(a.assets) if a.assets else None
    if assets:
        require((assets / 'Effect/Vfx').is_dir(), 'Generate VFX before asset deployment')
        require(not (assets / 'cooked').exists(), 'Use originals without cooked/; publish ASTC separately')
        # Avoid installing an APK before detecting a conflicting asset tree.
        adb.absent(REMOTE + '/assets')
        files = inventory(assets)
    adb.run('install', '-r', apk)
    require(adb.installed_hash() == digest(apk), 'Installed APK hash differs')
    if assets:
        adb.stop()
        transfer(adb, assets, REMOTE, REMOTE + '/assets', files)
    print('PASS: installed APK verified; launcher/login must be tested separately')


def android_assets(a):
    folder = check_assets(a.assets)
    require((folder / 'Effect/Vfx').is_dir() and not (folder / 'cooked').exists(), 'Require generated VFX and original-only assets')
    files = inventory(folder)
    adb = Adb(a)
    adb.stop()
    transfer(adb, folder, REMOTE, REMOTE + '/assets', files)


def deploy(a):
    profile = directory(a.profile)
    verify_profile(profile, a.prepared_manifest)
    files = inventory(profile)
    adb = Adb(a)
    adb.shell('test -d ' + shlex.quote(REMOTE + '/assets'))
    target = ACTIVE if a.activate else COOKED + '/' + safe_name(a.name or PROFILE + '-' + uuid.uuid4().hex[:12])
    require(a.activate or target != ACTIVE, 'Use --activate to enable a profile')
    adb.stop()
    transfer(adb, profile, COOKED, target, files, a.transport)


def profile_switch(a):
    adb = Adb(a)
    name = safe_name(a.name)
    require(name != PROFILE, 'Choose an inactive profile name')
    adb.stop()
    retained = COOKED + '/' + name
    if a.activate:
        profile = directory(a.profile)
        verify_profile(profile)
        remote_verify(adb, retained, inventory(profile))
        adb.move(retained, ACTIVE)
    else:
        adb.move(ACTIVE, retained)
    print('PASS: profile ' + ('enabled' if a.activate else 'disabled and retained'))


def local_world(a):
    # Only a newly imported catalog is transferred. No account DB crosses shared storage.
    assets = check_assets(a.assets, server=True)
    out = new_directory(a.out)
    adb = Adb(a)
    db_path = 'files/local-server/pristontale.db'
    def private(command):
        return adb.shell(f'run-as {PACKAGE} sh -c {shlex.quote(command)}')
    adb.stop()
    private('id && mkdir -p files/local-server && ' + ' && '.join(f'test ! -e {db_path}{s} && test ! -L {db_path}{s}' for s in ('', '-wal', '-shm', '-journal')))
    db = out / 'android-local.db'
    world(argparse.Namespace(assets=assets, sqlite=db, postgres=None, allow_existing=False, vfx=False))
    snapshot = out / 'android-local-transfer.db'
    sqlite_snapshot(db, snapshot)
    remote = REMOTE + '/.local-world-' + uuid.uuid4().hex + '.db'
    candidate = db_path + '.' + uuid.uuid4().hex + '.new'
    adb.absent(remote)
    adb.run('push', snapshot, remote)
    try:
        expected = digest(snapshot)
        private(f'umask 077; test ! -e {candidate} && cp {shlex.quote(remote)} {candidate}')
        result = adb.shell(f'run-as {PACKAGE} sha256sum {candidate}', True).split()[0]
        require(result == expected, 'Private database copy differs; retained inactive')
        private(' && '.join(f'test ! -e {db_path}{s} && test ! -L {db_path}{s}' for s in ('', '-wal', '-shm', '-journal')) + f' && mv {candidate} {db_path}')
        require(adb.shell(f'run-as {PACKAGE} sha256sum {db_path}', True).split()[0] == expected,
                'Installed database checksum differs')
    finally:
        adb.shell('rm -f ' + shlex.quote(remote))
    print('PASS: fresh SQLite world provisioned. Offline/LAN physical acceptance remains required.')


SETTINGS = ('width', 'height', 'scene_w', 'scene_h', 'scale', 'msaa', 'cap', 'vsync', 'shadows', 'sky', 'quality', 'aa')


def metrics(folder):
    events = read_json(folder / 'loading.json')
    sky = next((e for e in events if e.get('kind') == 'sky'), None)
    cache = next((e for e in events if e.get('kind') == 'cooked_sky'), None)
    ready = next((e['elapsed_s'] for e in events if e.get('stage') == 'gameplay_first_draw'), None)
    require(sky is not None and cache is not None and ready is not None, 'Missing sky/gameplay evidence')
    with (folder / 'steady/frames.csv').open(newline='', encoding='utf-8') as f:
        frames = list(csv.DictReader(f))
    with (folder / 'steady/memory.csv').open(newline='', encoding='utf-8') as f:
        memory = list(csv.DictReader(f))
    require(frames and memory, 'Missing frame/memory samples')
    configurations = {tuple(r.get(k, '') for k in SETTINGS) for r in frames}
    require(len(configurations) == 1 and all(next(iter(configurations))), 'Graphics configuration changed or unavailable')
    config = dict(zip(SETTINGS, next(iter(configurations))))
    def median(rows, fields):
        return {key: statistics.median(values) if (values := [float(r[key]) for r in rows if r.get(key)]) else None
                for key in fields}
    return dict(sky=sky, cooked_sky=cache, gameplay_ready_s=ready, configuration=config,
                world_cache=[e for e in events if e.get('kind') == 'world_cache'],
                stream_cache=[e for e in events if e.get('kind') == 'stream_cache'],
                frame_medians=median(frames, ('fps', 'frame_p50', 'frame_p95', 'frame_p99', 'work_p95', 'present_p95')),
                memory_medians=median(memory, ('pss_kib', 'rss_kib', 'graphics_pss_kib')),
                frame_samples=len(frames), memory_samples=len(memory))


def compare_runs(out, label):
    a, b = [metrics(out / variant / label) for variant in ('baseline', 'astc')]
    valid = (a['configuration'] == b['configuration'] and a['cooked_sky']['enabled'] is False
             and b['cooked_sky']['enabled'] is True and b['cooked_sky'].get('astc_hits', 0) > 0
             and b['cooked_sky'].get('misses') == 0 and b['cooked_sky'].get('rejected') == 0
             and b['sky']['texture_bytes'] < a['sky']['texture_bytes'])
    result = dict(status='PASS' if valid else 'FAIL', baseline=a, astc=b,
                  world_astc_observed=any(e.get('astc_textures', 0) > 0 for e in b['world_cache']) or
                  any(e.get('cooked_astc_hits', 0) > 0 for e in b['stream_cache']),
                  note='One A/B pair; reported frame percentiles are rolling-window indicators, not raw-frame percentiles.')
    write_json(out / 'comparison.json', result)
    print(json.dumps(result, indent=2))
    require(valid, 'A/B did not demonstrate matched settings and ASTC sky usage')


def benchmark(a):
    require(15 <= a.seconds <= 3600 and 1 <= a.interval <= 60 and 0 <= a.warmup <= 120
            and 30 <= a.startup_timeout <= 900, 'Invalid benchmark durations')
    apk = file(a.apk)
    profile = directory(a.profile)
    verify_profile(profile)
    name = safe_name(a.remote_profile)
    require(name != PROFILE, 'Select an inactive device profile')
    remote = COOKED + '/' + name
    adb = Adb(a)
    adb.absent(ACTIVE)
    require(adb.installed_hash() == digest(apk), 'Install the chosen Debug APK first')
    adb.shell(f'run-as {PACKAGE} test -s files/online-address.txt')
    remote_verify(adb, remote, inventory(profile))
    password = getpass.getpass('Dedicated test-account password (not logged): ')
    require(re.fullmatch(r'[A-Za-z0-9._-]{1,20}', password) is not None, 'Invalid test password')
    out = new_directory(a.out)
    label = 'device'
    revision = git('rev-parse', '--short', 'HEAD')
    def trial(variant):
        run(sys.executable, '-u', '-B', 'tests/android/benchmark_e2e.py', '--adb', a.adb, '--cold-start',
            '--device', label, a.serial, '--login', label, a.account, a.character, '--password', password,
            '--apk', apk, '--build-id', revision + '-' + variant, '--startup-timeout', a.startup_timeout,
            '--warmup', a.warmup, '--seconds', a.seconds, '--interval', a.interval, '--out', out / variant, secret=True)
    # Refuse to overwrite any active profile; return the retained profile to its original name after B.
    trial('baseline')
    adb.stop()
    adb.move(remote, ACTIVE)
    try:
        trial('astc')
        compare_runs(out, label)
    finally:
        adb.stop()
        adb.move(ACTIVE, remote)
        print(f'PASS: inactive profile restored at {remote}')


def probe(a):
    if a.target == 'desktop':
        project = 'monogame/runtime/repro/AstcTextureRepro'
        dotnet_build(project)
        dotnet_run(project)
        return
    paths = android_paths(a)
    out = new_directory(a.out)
    tag = uuid.uuid4().hex
    revision = git('rev-parse', 'HEAD')
    font = file(ROOT / 'assets/Hud/Fonts/DejaVuSans.ttf')
    # The diagnostic sources live only in a dedicated detached worktree, never in the caller's source.
    work = out / 'diagnostic-worktree'
    run('git', 'worktree', 'add', '--detach', work, revision)
    try:
        dst = work / 'assets/Hud/Fonts/DejaVuSans.ttf'
        dst.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(font, dst)
        game = work / 'Client/PristonTale/Game1.cs'
        text = game.read_text(encoding='utf-8')
        anchor = '    protected override void Draw(GameTime gameTime)\n    {\n'
        require(text.count(anchor) == 1, 'Diagnostic hook anchor changed')
        # Insert a first-draw diagnostic using the existing production probe body.
        text = text.replace(anchor, '''    private bool _astcProbeRan;

    protected override void Draw(GameTime gameTime)
    {
        if (!_astcProbeRan)
        {
            _astcProbeRan = true;
            const string prefix = "[ASTC-RUN:RUN_TAG] ";
            try
            {
                bool passed = EtervaleGpuRepro.AstcTextureProbe.Run(GraphicsDevice, message => ConsoleClientLog.Instance.Info(prefix + message));
                ConsoleClientLog.Instance.Info(prefix + (passed ? "RESULT=PASS" : "RESULT=FAIL"));
            }
            catch (Exception exception)
            {
                ConsoleClientLog.Instance.Info(prefix + "[ASTC-PROBE] FAIL " + exception);
                ConsoleClientLog.Instance.Info(prefix + "RESULT=FAIL");
            }
            Exit();
            return;
        }
'''.replace('RUN_TAG', tag))
        game.write_text(text, encoding='utf-8', newline='\n')
        shutil.copyfile(work / 'monogame/runtime/repro/AstcTextureRepro/AstcTextureProbe.cs',
                        work / 'Client/PristonTale.Engine3D/Rendering/AstcTextureProbe.LocalDiagnostic.cs')
        if a.reuse_native:
            require(not git('status', '--porcelain', '--', 'monogame/runtime/src', 'Android/EtervaleNativeRuntime',
                            'Android/EtervaleSDL2Java'), 'Native source changed; rebuild the probe runtime')
            for relative in ('monogame/runtime/bin/android-arm64/libmgruntime.so',
                             'Android/EtervaleSDL2Java/sdl2-android.jar', 'Android/build/native-build.json'):
                target = work / relative
                target.parent.mkdir(parents=True, exist_ok=True)
                shutil.copyfile(file(ROOT / relative), target)
        else:
            run(sys.executable, '-B', 'Android/tools/build_native.py', *paths, '--jobs', a.jobs, cwd=work)
        run(sys.executable, '-B', 'Android/tools/build_apk.py', *paths, '--configuration', 'Debug', cwd=work)
        apk = out / 'ASTC-Probe-Debug.apk'
        shutil.copyfile(file(work / 'Android/build/apk/com.etervale.game-Debug.apk'), apk)
        write_json(out / 'probe.json', dict(tag=tag, revision=revision, apk_sha256=digest(apk)))
        print(f'Diagnostic only: {apk}. Install explicitly, start online mode, then run probe-collect.')
    finally:
        # This force removal is restricted to the worktree created immediately above; no other worktree is touched.
        run('git', 'worktree', 'remove', '--force', work)


def probe_result(lines):
    checks = {}
    for fmt in ('Dxt5', 'Astc4X4Rgba', 'Astc4X4RgbaSRgb'):
        supported = any(f'{fmt} supported=True' in s for s in lines)
        unsupported = any(f'{fmt} supported=False' in s for s in lines)
        checks[f'{fmt}_reported'] = supported != unsupported
        if fmt == 'Dxt5':
            if unsupported:
                checks['Dxt5_rejected'] = any('PASS Dxt5 unsupported construction rejected' in s for s in lines)
        elif supported:
            checks[fmt + '_invalid_copies'] = any(f'PASS {fmt} invalid copies rejected' in s for s in lines)
            for level in range(3):
                checks[f'{fmt}_mip_{level}'] = any(f'PASS {fmt} mip={level} bytes and sampled pixels' in s for s in lines)
        else:
            checks[fmt + '_unsupported_rejected'] = any(f'SKIP {fmt} unsupported; construction rejected' in s for s in lines)
    failed = any('[ASTC-PROBE] FAIL' in s or 'RESULT=FAIL' in s for s in lines)
    checks['completed'] = any('RESULT=PASS' in s for s in lines)
    astc = all(any(f'{fmt} supported=True' in s for s in lines) for fmt in ('Astc4X4Rgba', 'Astc4X4RgbaSRgb'))
    status = 'FAIL' if failed or not all(checks.values()) else 'PASS' if astc else 'UNSUPPORTED'
    return dict(status=status, checks=checks, astc_linear_and_srgb=astc, explicit_failure=failed)


def probe_collect(a):
    out = directory(a.out)
    metadata = read_json(file(out / 'probe.json'))
    apk = file(out / 'ASTC-Probe-Debug.apk')
    adb = Adb(a)
    require(adb.installed_hash() == digest(apk) == metadata['apk_sha256'], 'Installed diagnostic APK differs')
    prefix = '[ASTC-RUN:' + metadata['tag'] + ']'
    raw = adb.run('logcat', '-d', '-v', 'brief', capture=True)
    lines = [line for line in raw.decode('utf-8', 'replace').splitlines() if prefix in line]
    result = probe_result(lines)
    # Keep only allowlisted test results, not raw device logcat.
    write_json(out / 'probe-result.json', result)
    print(json.dumps(result, indent=2))
    require(result['status'] == 'PASS', 'ASTC capability not demonstrated; do not activate cache based on this probe')
