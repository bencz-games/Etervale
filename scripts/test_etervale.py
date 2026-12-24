"""Offline tests for orchestration; no phone, original assets, credentials or uploads required."""
import argparse
import contextlib
import csv
import hashlib
import io
import json
from pathlib import Path
import shutil
import sqlite3
import struct
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch, MagicMock

import android
import common
import desktop
import etervale
import publication
import textures


class OperationTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix='etervale-operation-test-')
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        quiet = contextlib.redirect_stdout(io.StringIO())
        quiet.__enter__()
        self.addCleanup(quiet.__exit__, None, None, None)

    def fixture_profile(self):
        p = self.root / common.PROFILE
        p.mkdir()
        key = 'a' * 64
        row = dict(key=key, width=7, height=5, mip_count=3, source_sha256='b' * 64, prepared_sha256='c' * 64)
        prepared = self.root / 'prepared.json'
        prepared.write_text(json.dumps(dict(profile=common.PROFILE, format='ETERVALE_PREPARED_RGBA_V1', entries=[row])))
        ktx = textures.MAGIC + struct.pack('<13I', 0x04030201, 0, 1, 0, 0x93b0, 0x1908, 7, 5, 0, 0, 1, 3, 0)
        for size in (64, 16, 16):
            ktx += struct.pack('<I', size) + bytes(size)
        path = p / (key + '.ktx')
        path.write_bytes(ktx)
        sha = hashlib.sha256(ktx).hexdigest()
        path.with_suffix('.ktx.sha256').write_text(sha + '\n')
        cooked = dict(row, format='ASTC4x4', cooked_sha256=sha)
        (p / 'manifest.json').write_text(json.dumps(dict(profile=common.PROFILE,
            format='ETERVALE_TEXTURE_COOK_MANIFEST_V1', entries=[cooked])))
        return p, prepared, path

    def test_valid_npot_profile(self):
        p, manifest, _ = self.fixture_profile()
        r = textures.verify_profile(p, manifest)
        self.assertEqual((r['variants'], r['payload_bytes'], r['ktx_bytes']), (1, 96, 172))

    def test_truncated_ktx_rejected(self):
        p, manifest, ktx = self.fixture_profile()
        ktx.write_bytes(ktx.read_bytes()[:-1])
        with self.assertRaises(common.Stop):
            textures.verify_profile(p, manifest)

    def test_wrong_hash_rejected(self):
        p, _, ktx = self.fixture_profile()
        ktx.with_suffix('.ktx.sha256').write_text('0' * 64)
        with self.assertRaises(common.Stop):
            textures.verify_profile(p)

    def test_extra_file_rejected(self):
        p, _, _ = self.fixture_profile()
        (p / 'extra').touch()
        with self.assertRaises(common.Stop):
            textures.verify_profile(p)

    def test_prepared_identity_required(self):
        p, m, _ = self.fixture_profile()
        data = common.read_json(m)
        data['entries'][0]['source_sha256'] = 'f' * 64
        m.write_text(json.dumps(data))
        with self.assertRaises(common.Stop):
            textures.verify_profile(p, m)

    def test_duplicate_entry_rejected(self):
        p, _, _ = self.fixture_profile()
        m = p / 'manifest.json'
        data = common.read_json(m)
        data['entries'].append(data['entries'][0])
        m.write_text(json.dumps(data))
        with self.assertRaises(common.Stop):
            textures.verify_profile(p)

    def test_invalid_key_rejected(self):
        p, _, _ = self.fixture_profile()
        m = p / 'manifest.json'
        data = common.read_json(m)
        data['entries'][0]['key'] = '../escape'
        m.write_text(json.dumps(data))
        with self.assertRaises(common.Stop):
            textures.verify_profile(p)

    def test_checksum_tamper(self):
        f = self.root / 'data.bin'
        f.write_bytes(b'data')
        common.checksum_list(self.root, ['data.bin'], 'SHA256SUMS.local')
        self.assertEqual(len(common.verify_checksums(self.root, 'SHA256SUMS.local')), 1)
        f.write_bytes(b'changed')
        with self.assertRaises(common.Stop):
            common.verify_checksums(self.root, 'SHA256SUMS.local')

    def test_checksum_path_escape(self):
        (self.root / 'SHA256SUMS.local').write_text('0' * 64 + '  ../secret\n')
        with self.assertRaises(common.Stop):
            common.verify_checksums(self.root, 'SHA256SUMS.local')

    def test_sqlite_snapshot_includes_wal(self):
        source, target = self.root / 'source.db', self.root / 'copy.db'
        with contextlib.closing(sqlite3.connect(source)) as conn:
            conn.execute('PRAGMA journal_mode=WAL')
            conn.execute('CREATE TABLE t(v INTEGER)')
            conn.execute('INSERT INTO t VALUES (7)')
            conn.commit()
            common.sqlite_snapshot(source, target)
            with contextlib.closing(sqlite3.connect(target)) as db:
                self.assertEqual(db.execute('SELECT v FROM t').fetchall(), [(7,)])
            with self.assertRaises(common.Stop):
                common.sqlite_snapshot(source, target)

    def test_world_refuses_existing_database(self):
        db = self.root / 'existing.db'
        db.write_bytes(b'existing')
        a = argparse.Namespace(assets=self.root, sqlite=db, postgres=None, allow_existing=False, vfx=False)
        with patch.object(desktop, 'check_assets', return_value=self.root), patch.object(desktop, 'run') as command:
            with self.assertRaises(common.Stop):
                desktop.world(a)
            command.assert_not_called()
        self.assertEqual(db.read_bytes(), b'existing')

    def test_staged_transfer_does_not_activate_when_verification_fails(self):
        p, _, _ = self.fixture_profile()
        adb = MagicMock()
        with patch.object(android, 'remote_verify', side_effect=common.Stop('corrupt')):
            with self.assertRaises(common.Stop):
                android.transfer(adb, p, android.COOKED, android.ACTIVE, common.inventory(p))
        adb.move.assert_not_called()
        adb.run.assert_called_once()
        self.assertIn('.incoming-', adb.run.call_args.args[-1])

    def test_staged_transfer_activates_only_after_verified(self):
        p, _, _ = self.fixture_profile()
        adb = MagicMock()
        order = []
        adb.move.side_effect = lambda *a: order.append('move')
        with patch.object(android, 'remote_verify', side_effect=lambda *a: order.append('verify')):
            android.transfer(adb, p, android.COOKED, android.ACTIVE, common.inventory(p))
        self.assertEqual(order, ['verify', 'move'])

    def test_remote_verify_rejects_wrong_count(self):
        adb = MagicMock()
        adb.shell.return_value = '2'
        with self.assertRaises(common.Stop):
            android.remote_verify(adb, '/path', {'file': '0' * 64})
        self.assertFalse(any('sha256sum -c' in c.args[0] for c in adb.shell.call_args_list))

    def test_benchmark_restores_profile_after_failed_second_trial(self):
        p, _, _ = self.fixture_profile()
        apk = self.root / 'test.apk'
        apk.write_bytes(b'test')
        adb = MagicMock()
        adb.installed_hash.return_value = common.digest(apk)
        a = argparse.Namespace(apk=apk, profile=p, remote_profile='saved', adb='adb', serial='test',
            account='test', character='test', startup_timeout=300, warmup=15, seconds=60, interval=5, out=self.root / 'out')
        with patch.object(android, 'Adb', return_value=adb), patch.object(android, 'remote_verify'), \
             patch.object(android.getpass, 'getpass', return_value='password'), patch.object(android, 'git', return_value='abc'), \
             patch.object(android, 'run', side_effect=[None, common.Stop('B failed')]):
            with self.assertRaises(common.Stop):
                android.benchmark(a)
        self.assertEqual(adb.move.call_args_list[0].args, (android.COOKED + '/saved', android.ACTIVE))
        self.assertEqual(adb.move.call_args_list[1].args, (android.ACTIVE, android.COOKED + '/saved'))

    def fixture_metrics(self, root, enabled, scale):
        folder = root / 'device'
        (folder / 'steady').mkdir(parents=True)
        events = [{'kind':'sky', 'texture_bytes': 25 if enabled else 100},
                  {'kind':'cooked_sky','enabled':enabled,'astc_hits':1 if enabled else 0,'misses':0,'rejected':0},
                  {'stage':'gameplay_first_draw','elapsed_s': 1 if enabled else 2}]
        (folder / 'loading.json').write_text(json.dumps(events))
        with (folder / 'steady/frames.csv').open('w', newline='') as f:
            writer = csv.DictWriter(f, fieldnames=[*android.SETTINGS, 'fps'])
            writer.writeheader()
            row = {k:'1' for k in android.SETTINGS}
            row.update(scale=str(scale), fps='30')
            writer.writerow(row)
        (folder / 'steady/memory.csv').write_text('pss_kib,rss_kib,graphics_pss_kib\n100,120,70\n')

    def test_matched_comparison(self):
        self.fixture_metrics(self.root / 'baseline', False, 100)
        self.fixture_metrics(self.root / 'astc', True, 100)
        android.compare_runs(self.root, 'device')
        data = common.read_json(self.root / 'comparison.json')
        self.assertEqual(data['status'], 'PASS')
        self.assertEqual(data['astc']['memory_medians']['graphics_pss_kib'], 70)
        self.assertFalse(data['world_astc_observed'])

    def test_confounded_comparison_rejected(self):
        self.fixture_metrics(self.root / 'baseline', False, 100)
        self.fixture_metrics(self.root / 'astc', True, 50)
        with self.assertRaises(common.Stop):
            android.compare_runs(self.root, 'device')
        self.assertEqual(common.read_json(self.root / 'comparison.json')['status'], 'FAIL')

    def test_probe_unsupported_not_pass(self):
        result = android.probe_result(['Dxt5 supported=True', 'Astc4X4Rgba supported=False',
            'Astc4X4RgbaSRgb supported=False', 'SKIP Astc4X4Rgba unsupported; construction rejected',
            'SKIP Astc4X4RgbaSRgb unsupported; construction rejected', 'RESULT=PASS'])
        self.assertEqual(result['status'], 'UNSUPPORTED')
        self.assertEqual(android.probe_result(['RESULT=PASS'])['status'], 'FAIL')

    def test_probe_pass_requires_every_mip(self):
        lines = ['Dxt5 supported=False', 'PASS Dxt5 unsupported construction rejected', 'RESULT=PASS']
        for fmt in ('Astc4X4Rgba','Astc4X4RgbaSRgb'):
            lines += [f'{fmt} supported=True', f'PASS {fmt} invalid copies rejected']
            lines += [f'PASS {fmt} mip={i} bytes and sampled pixels' for i in range(3)]
        self.assertEqual(android.probe_result(lines)['status'], 'PASS')
        self.assertEqual(android.probe_result(lines[:-1])['status'], 'FAIL')

    def test_cli_rejects_missing_android_paths(self):
        with contextlib.redirect_stderr(io.StringIO()):
            self.assertEqual(etervale.main(['build', '--target', 'android']), 1)

    @unittest.skipUnless(shutil.which('git'), 'Git not available')
    def test_real_bundle_recovery(self):
        repo = self.root / 'repo'
        repo.mkdir()
        def git(*args):
            return subprocess.check_output(['git', '-C', str(repo), *map(str,args)], stderr=subprocess.STDOUT).decode().strip()
        git('init', '-b', 'main')
        git('config', 'user.name', 'Fixture')
        git('config', 'user.email', 'fixture@example.invalid')
        (repo / 'source.txt').write_text('baseline')
        git('add', 'source.txt')
        git('commit', '-m', 'fixture')
        git('tag', '-a', 'fixture', '-m', 'fixture')
        out = self.root / 'backup'
        args = argparse.Namespace(ref='refs/tags/fixture', all_refs=False, out=out, profile=None,
            prepared_manifest=None, prepared_issues=None, apk=None, telemetry=None, data_archive=None, sqlite=None)
        def run(*cmd, **kwargs):
            return common.run(*cmd, cwd=repo, **kwargs)
        with patch.object(publication, 'git', side_effect=git), patch.object(publication, 'run', side_effect=run):
            publication.backup(args)
            publication.restore_bundle(argparse.Namespace(backup=out, checksums='SHA256SUMS.local',
                bundle='source.bundle', ref='fixture', out=self.root / 'restored'))
        self.assertEqual((self.root / 'restored/source.txt').read_text(), 'baseline')

    def test_release_refuses_all_refs_backup(self):
        folder = self.root / 'backup'
        folder.mkdir()
        (folder / 'backup.json').write_text(json.dumps({'all_refs': True, 'commit':'commit'}))
        (folder / 'source.bundle').write_bytes(b'not public')
        common.checksum_list(folder, ['source.bundle', 'backup.json'], 'SHA256SUMS.local')
        a = argparse.Namespace(repo='owner/repo', tag='v1', backup=folder, notes=self.root/'notes',
                                include_apk=False, include_telemetry=False, publish=True)
        with patch.object(publication, 'git', side_effect=['tag', 'tag\trefs/tags/v1']), patch.object(publication, 'run') as command:
            with self.assertRaises(common.Stop):
                publication.release(a)
        command.assert_not_called()


    def test_release_allowlist_and_draft_verification(self):
        folder = self.root / 'backup'
        folder.mkdir()
        for name in ('source.bundle', 'etervale-android.apk', 'telemetry.zip', 'world.db', 'etervale-material-v1-astc.tar'):
            (folder / name).write_bytes(name.encode())
        (folder / 'backup.json').write_text(json.dumps({'all_refs': False, 'commit':'commit'}))
        common.checksum_list(folder, sorted(p.name for p in folder.iterdir()), 'SHA256SUMS.local')
        notes = self.root / 'notes.md'
        notes.write_text('fixture')
        args = argparse.Namespace(repo='owner/repo', tag='v1', backup=folder, notes=notes, include_apk=True,
                                  include_telemetry=False, publish=True)
        public = {}
        calls = []
        def execute(*cmd, **kwargs):
            calls.append(cmd)
            if cmd[:3] == ('gh', 'release', 'create'):
                for path in cmd[cmd.index('--notes-file') + 2:]:
                    public[path.name] = path.read_bytes()
            if cmd[:3] == ('gh', 'release', 'download'):
                for name, data in public.items():
                    (cmd[-1] / name).write_bytes(data)
        def query(*cmd):
            if cmd[:2] == ('gh', 'api'):
                return ''
            if 'assets,isDraft,tagName,url' in cmd:
                return json.dumps(dict(isDraft=True, tagName='v1', url='https://example.invalid/release',
                    assets=[dict(name=n,size=len(data)) for n,data in public.items()]))
            return json.dumps(dict(isDraft=False, tagName='v1', url='https://example.invalid/release'))
        with patch.object(publication, 'git', side_effect=['tag', 'tag\trefs/tags/v1', 'commit', 'tag refs/tags/v1']), \
             patch.object(publication, 'run', side_effect=execute), patch.object(publication, 'output', side_effect=query):
            publication.release(args)
        self.assertEqual(set(public), {'source.bundle', 'etervale-android.apk', 'SHA256SUMS.release'})
        self.assertTrue(any(c[:3] == ('gh', 'release', 'edit') for c in calls))

    def test_tar_transport_validates_archive_and_extracted_files(self):
        p, _, _ = self.fixture_profile()
        adb = MagicMock()
        checksum = None
        def pushed(*args):
            nonlocal checksum
            checksum = common.digest(args[1])
            import tarfile
            with tarfile.open(args[1]) as archive:
                self.assertEqual(set(archive.getnames()), set(common.inventory(p)))
        adb.run.side_effect = pushed
        def shell(command, capture=False):
            if command.startswith('sha256sum '):
                return checksum + '  archive.tar'
        adb.shell.side_effect = shell
        with patch.object(android, 'remote_verify') as check:
            android.transfer(adb, p, android.COOKED, android.ACTIVE, common.inventory(p), 'tar')
        check.assert_called_once()
        adb.move.assert_called_once()


if __name__ == '__main__':
    unittest.main()
