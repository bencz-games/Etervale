"""Local backups, verified source recovery and explicit release publication."""
import json
from pathlib import Path
import re
import shutil
import tarfile
import tempfile
from common import (checksum_list, directory, file, git, new_directory, output, read_json, require,
                    run, safe_name, sqlite_snapshot, verify_checksums, write_json, PROFILE)
from textures import verify_profile

def backup(a):
    require(not git('status', '--porcelain', '--untracked-files=normal'), 'Commit/review tracked and untracked source first')
    ref = a.ref
    require(not ref.startswith('-'), 'Invalid ref')
    git('rev-parse', '--verify', ref + '^{commit}')
    if a.profile:
        profile = directory(a.profile)
        verify_profile(profile, a.prepared_manifest)
    out = new_directory(a.out)
    names = ['source.bundle']
    run('git', 'bundle', 'create', out / 'source.bundle', '--all' if a.all_refs else ref)
    run('git', 'bundle', 'verify', out / 'source.bundle')
    if a.profile:
        with tarfile.open(out / 'etervale-material-v1-astc.tar', 'x', format=tarfile.USTAR_FORMAT) as tar:
            tar.add(profile, arcname=PROFILE)
        names.append('etervale-material-v1-astc.tar')
    for supplied, dest in ((a.prepared_manifest, 'prepared-manifest.json'), (a.prepared_issues, 'prepared-issues.json'),
                           (a.apk, 'etervale-android.apk'), (a.telemetry, 'telemetry.zip'),
                           (a.data_archive, 'original-data.archive')):
        if supplied:
            shutil.copyfile(file(supplied), out / dest)
            names.append(dest)
    if a.sqlite:
        sqlite_snapshot(file(a.sqlite), out / 'world.db')
        names.append('world.db')
    write_json(out / 'backup.json', dict(ref=ref, commit=git('rev-parse', ref + '^{commit}'), all_refs=a.all_refs,
                                        artifacts=names, private=True))
    names.append('backup.json')
    checksum_list(out, names, 'SHA256SUMS.local')
    verify_checksums(out, 'SHA256SUMS.local')
    print(f'PASS: verified local backup: {out}. Keep private; may contain game or account data.')


def release(a):
    # Explicit target, existing immutable tag, explicit public attachments. Never upload local data or --all bundle.
    require(re.fullmatch(r'[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+', a.repo) is not None, 'Expected owner/repository')
    require(re.fullmatch(r'[A-Za-z0-9][A-Za-z0-9._/-]*', a.tag) is not None and '..' not in a.tag, 'Invalid tag')
    tag = 'refs/tags/' + a.tag
    local = git('rev-parse', '--verify', tag)
    remote = git('ls-remote', f'https://github.com/{a.repo}.git', tag)
    require(remote.split() == [local, tag], 'Remote tag does not match local tag')
    folder = directory(a.backup)
    rows = verify_checksums(folder, 'SHA256SUMS.local')
    require('backup.json' in rows and 'source.bundle' in rows, 'Verified source bundle and backup metadata required')
    meta = read_json(file(folder / 'backup.json'))
    require(not meta['all_refs'] and meta['commit'] == git('rev-parse', tag + '^{commit}'), 'Backup must target this tag only')
    heads = git('bundle', 'list-heads', folder / 'source.bundle').splitlines()
    require(heads == [f'{local} {tag}'], 'Release bundle must contain only the selected tag ref')
    run('git', 'bundle', 'verify', folder / 'source.bundle')
    notes = file(a.notes)
    selected = ['source.bundle'] + (['etervale-android.apk'] if a.include_apk else []) + (['telemetry.zip'] if a.include_telemetry else [])
    for name in selected:
        require(name in rows and (folder / name).stat().st_size < 2 * 1024**3, f'Missing or oversized release asset: {name}')
    existing = output('gh', 'api', '--paginate', f'repos/{a.repo}/releases', '--jq', '.[].tag_name').splitlines()
    require(a.tag not in existing, 'Release already exists; refusing to replace it')
    with tempfile.TemporaryDirectory(prefix='etervale-release-') as tmp:
        public = Path(tmp)
        for name in selected:
            shutil.copyfile(folder / name, public / name)
        checksum_list(public, selected, 'SHA256SUMS.release')
        # Creating a draft refuses to overwrite an existing release. Verify attachments before publishing.
        run('gh', 'release', 'create', a.tag, '--repo', a.repo, '--verify-tag', '--draft', '--title', a.tag,
            '--notes-file', notes, *(public / n for n in selected + ['SHA256SUMS.release']))
        report = json.loads(output('gh', 'release', 'view', a.tag, '--repo', a.repo, '--json', 'assets,isDraft,tagName,url'))
        require(report['isDraft'] and report['tagName'] == a.tag and
                {v['name'] for v in report['assets']} == set(selected + ['SHA256SUMS.release']), 'Draft assets differ')
        for asset in report['assets']:
            require(asset['size'] == (public / asset['name']).stat().st_size, 'Draft asset size differs')
        downloaded = public / 'verified-download'
        downloaded.mkdir()
        run('gh', 'release', 'download', a.tag, '--repo', a.repo, '--dir', downloaded)
        require((downloaded / 'SHA256SUMS.release').read_bytes() == (public / 'SHA256SUMS.release').read_bytes(),
                'Downloaded checksum list differs; draft retained')
        require(verify_checksums(downloaded, 'SHA256SUMS.release') == verify_checksums(public, 'SHA256SUMS.release'),
                'Downloaded release artifacts differ; draft retained')
        if a.publish:
            run('gh', 'release', 'edit', a.tag, '--repo', a.repo, '--draft=false')
            report = json.loads(output('gh', 'release', 'view', a.tag, '--repo', a.repo, '--json', 'isDraft,tagName,url'))
            require(report['isDraft'] is False and report['tagName'] == a.tag, 'Release publication not confirmed')
        print(report['url'])


def verify_backup(a):
    folder = directory(a.backup)
    rows = verify_checksums(folder, a.checksums)
    print(f'PASS: {len(rows)} backup/release artifacts verified')


def restore_bundle(a):
    folder = directory(a.backup)
    rows = verify_checksums(folder, a.checksums)
    require(a.bundle in rows and safe_name(a.bundle), 'Bundle must be listed in the verified checksums')
    bundle = file(folder / a.bundle)
    target = Path(a.out).expanduser().resolve()
    require(not target.exists(), 'Restore destination already exists')
    require(not a.ref.startswith('-'), 'Invalid restore ref')
    run('git', 'clone', '--branch', a.ref, bundle, target)
    run('git', '-C', target, 'bundle', 'verify', bundle)
    print('PASS: source restored; original assets, native libraries and world data are separate')
