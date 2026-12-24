#!/usr/bin/env python3
"""Portable orchestration of the repository's existing build, import and test tools."""
import argparse
from pathlib import Path
import sqlite3
import subprocess
import sys
from common import ROOT, Stop, check_assets, dotnet_run, require
from desktop import setup, build, world, vfx, account, test, install_assets
from textures import prepare, cook, verify_profile
from android import (android_install, android_assets, local_world, deploy, profile_switch, benchmark, probe, probe_collect)
from publication import backup, release, verify_backup, restore_bundle

def parser():
    p = argparse.ArgumentParser(description=__doc__)
    sub = p.add_subparsers(dest='command', required=True)
    def command(name, handler, help):
        x = sub.add_parser(name, help=help, description=help)
        x.set_defaults(handler=handler)
        return x
    def android(x):
        for name in ('sdk', 'ndk', 'jdk'):
            x.add_argument('--' + name, type=Path)
    def device(x):
        x.add_argument('--adb', default='adb')
        x.add_argument('--serial', required=True)
    def assets(x):
        x.add_argument('--assets', type=Path, default=ROOT / 'assets')
    def out(x):
        x.add_argument('--out', type=Path, required=True)
    def profile(x):
        x.add_argument('--profile', type=Path, required=True)
        x.add_argument('--prepared-manifest', type=Path)
    x = command('setup', setup, 'Check prerequisites; explicitly install .NET tools/Android components with --install')
    x.add_argument('--target', choices=('desktop', 'server', 'android', 'cooker'), default='desktop')
    x.add_argument('--install', action='store_true')
    x.add_argument('--install-system', action='store_true', help='Explicitly install documented Fedora/Debian/Ubuntu desktop packages with sudo')
    x.add_argument('--sdkmanager', type=Path)
    android(x)
    x = command('build', build, 'Build desktop, server or Android through existing build tools')
    x.add_argument('--target', choices=('desktop', 'server', 'android'), default='desktop')
    x.add_argument('--configuration', choices=('Debug', 'Release'))
    x.add_argument('--local-server', action='store_true')
    x.add_argument('--reuse-native', action='store_true')
    x.add_argument('--jobs', type=int, default=2)
    android(x)
    x = command('install-assets', install_assets, 'Copy an extracted original data directory into a fresh checkout')
    x.add_argument('--source', type=Path, required=True)
    x = command('setup-world', world, 'Import and verify the world catalog; optionally generate VFX')
    assets(x)
    db = x.add_mutually_exclusive_group(required=True)
    db.add_argument('--sqlite', type=Path)
    db.add_argument('--postgres')
    x.add_argument('--allow-existing', action='store_true')
    x.add_argument('--vfx', action='store_true')
    x = command('vfx', lambda a: vfx(check_assets(a.assets)), 'Build and generate VFX using VfxImport')
    assets(x)
    x = command('create-account', account, 'Create a dedicated development account using DevAccounts')
    x.add_argument('--account', required=True)
    x.add_argument('--sqlite', type=Path, default=ROOT / 'data/pristontale.db')
    for name, project in (('run-server', 'Server/PristonTale.Server'), ('run-client', 'Client/PristonTale')):
        x = command(name, lambda a, project=project: dotnet_run(project, *a.extra, secret=bool(a.extra)), 'Run an existing Release build')
        x.add_argument('extra', nargs=argparse.REMAINDER, help='Arguments to the application, after --')
    x = command('test', test, 'Run script, managed and optional native/Java regression suites')
    x.add_argument('--scope', choices=('scripts', 'managed', 'all'), default='all')
    x.add_argument('--jdk', type=Path)
    x.add_argument('--compiler', default='c++')
    x = command('prepare-textures', prepare, 'Prepare all legacy material mip chains with AssetDump')
    assets(x)
    x.add_argument('--prepared', required=True, type=Path)
    x = command('cook-textures', cook, 'Encode prepared textures with the pinned Summit adapter and explicit astcenc')
    x.add_argument('--prepared', required=True, type=Path)
    x.add_argument('--encoder', required=True, type=Path)
    x.add_argument('--summit', type=Path)
    x.add_argument('--jobs', type=int, default=4)
    x.add_argument('--expect-manifest-sha')
    out(x)
    x = command('verify-textures', lambda a: verify_profile(a.profile, a.prepared_manifest), 'Validate KTX inventory, mip sizes and hashes')
    profile(x)
    x = command('android-install', android_install, 'Install and verify an APK without clearing application data')
    device(x)
    x.add_argument('--apk', type=Path, required=True)
    x.add_argument('--sha256')
    x.add_argument('--assets', type=Path, help='Optional fresh originals-only assets directory; no existing tree may be overwritten')
    x = command('android-assets', android_assets, 'Deploy original assets into a fresh application directory')
    device(x)
    assets(x)
    x = command('android-local-world', local_world, 'Import and provision a fresh local SQLite catalog (Debug run-as)')
    device(x)
    assets(x)
    out(x)
    x = command('deploy-textures', deploy, 'Transfer and verify ASTC before activating or retaining it')
    device(x)
    profile(x)
    x.add_argument('--transport', choices=('push', 'tar'), default='push')
    x.add_argument('--activate', action='store_true')
    x.add_argument('--name')
    x = command('profile-switch', profile_switch, 'Activate an independently verified retained profile or disable it')
    device(x)
    x.add_argument('--name', required=True)
    x.add_argument('--profile', type=Path)
    x.add_argument('--activate', action='store_true')
    x = command('benchmark', benchmark, 'Run same-APK original/ASTC A/B on one device; restore retained profile')
    device(x)
    x.add_argument('--apk', type=Path, required=True)
    x.add_argument('--profile', type=Path, required=True)
    x.add_argument('--remote-profile', required=True)
    x.add_argument('--account', required=True)
    x.add_argument('--character', required=True)
    x.add_argument('--startup-timeout', type=int, default=300)
    x.add_argument('--warmup', type=int, default=15)
    x.add_argument('--seconds', type=int, default=60)
    x.add_argument('--interval', type=int, default=5)
    out(x)
    x = command('probe-astc', probe, 'Run desktop probe or build isolated diagnostic Android APK')
    x.add_argument('--target', choices=('desktop', 'android'), default='desktop')
    x.add_argument('--out', type=Path)
    x.add_argument('--reuse-native', action='store_true')
    x.add_argument('--jobs', type=int, default=2)
    android(x)
    x = command('probe-collect', probe_collect, 'Verify diagnostic APK and collect its allowlisted ASTC checks')
    device(x)
    out(x)
    x = command('backup', backup, 'Create a verified local source bundle and explicitly selected private backups')
    x.add_argument('--ref', required=True, help='Use refs/tags/TAG for a release bundle')
    x.add_argument('--all-refs', action='store_true', help='Private backup only: include every ref')
    for name in ('profile', 'prepared-manifest', 'prepared-issues', 'apk', 'telemetry', 'data-archive', 'sqlite'):
        x.add_argument('--' + name, type=Path)
    out(x)
    x = command('verify-backup', verify_backup, 'Verify an existing local backup or release checksum list')
    x.add_argument('--backup', type=Path, required=True)
    x.add_argument('--checksums', choices=('SHA256SUMS.local', 'SHA256SUMS.release'), default='SHA256SUMS.local')
    x = command('restore-bundle', restore_bundle, 'Restore a verified Git bundle to a new directory')
    x.add_argument('--backup', type=Path, required=True)
    x.add_argument('--checksums', choices=('SHA256SUMS.local', 'SHA256SUMS.release'), default='SHA256SUMS.local')
    x.add_argument('--bundle', default='source.bundle')
    x.add_argument('--ref', required=True, help='Branch or tag name as accepted by git clone --branch')
    out(x)
    x = command('release', release, 'Create verified GitHub release draft for an existing remote tag; --publish makes it public')
    x.add_argument('--repo', required=True)
    x.add_argument('--tag', required=True)
    x.add_argument('--backup', type=Path, required=True)
    x.add_argument('--notes', type=Path, required=True)
    x.add_argument('--include-apk', action='store_true')
    x.add_argument('--include-telemetry', action='store_true')
    x.add_argument('--publish', action='store_true')
    return p


def main(argv=None):
    a = parser().parse_args(argv)
    try:
        if getattr(a, 'target', None) == 'android':
            require(a.sdk and a.ndk and a.jdk, 'Specify --sdk, --ndk and --jdk')
            if a.command == 'probe-astc':
                require(a.out, 'Specify a new --out directory for the Android probe')
        if a.command == 'profile-switch' and a.activate:
            require(a.profile, '--activate requires the local --profile for verification')
        if a.command in ('run-server', 'run-client') and a.extra[:1] == ['--']:
            a.extra = a.extra[1:]
        a.handler(a)
        return 0
    except (Stop, OSError, ValueError, KeyError, TypeError, sqlite3.Error, subprocess.SubprocessError) as error:
        print(f'STOP: {error}', file=sys.stderr)
        return 1
    except KeyboardInterrupt:
        print('STOP: interrupted; inspect any printed staging paths before retrying', file=sys.stderr)
        return 130


if __name__ == '__main__':
    sys.exit(main())
