"""Host setup, builds, world provisioning and regression orchestration."""
from pathlib import Path
import getpass
import platform
import shutil
import uuid
from common import (ROOT, check_assets, directory, dotnet_build, dotnet_run, file, inventory, output,
                    python, require, run, tool, android_paths)

def setup(a):
    tool('git')
    tool('dotnet')
    require(output('dotnet', '--version').startswith('11.'), 'Select the .NET 11 SDK (dotnet --version)')
    if a.install_system:
        require(platform.system() == 'Linux', 'Automatic system packages are supported only on Fedora and Debian/Ubuntu')
        distro = platform.freedesktop_os_release().get('ID')
        packages = {
            'fedora': ('dnf', 'install', 'cmake', 'make', 'gcc-c++', 'pkgconf-pkg-config', 'alsa-lib-devel',
                       'pulseaudio-libs-devel', 'pipewire-devel'),
            'debian': ('apt-get', 'install', 'cmake', 'make', 'g++', 'pkg-config', 'libasound2-dev',
                       'libpulse-dev', 'libpipewire-0.3-dev'),
        }
        require(distro in ('fedora', 'debian', 'ubuntu'), 'Unsupported Linux package manager; use the native runtime README')
        require(a.target == 'desktop', '--install-system currently provisions desktop native dependencies only')
        run('sudo', *packages['debian' if distro == 'ubuntu' else distro])
        print('Install premake5 separately if not already available.')
    if a.target == 'desktop':
        if platform.system() == 'Windows':
            tool('powershell')
            print('Visual Studio C++ workload must be installed; native build validates it.')
        else:
            for name in ('bash', 'cmake', 'make', 'c++', 'premake5', 'pkg-config'):
                tool(name)
            if platform.system() == 'Linux':
                run('pkg-config', '--exists', 'alsa', 'libpulse', 'libpipewire-0.3')
            else:
                run('xcode-select', '-p')
                print('Install Vulkan SDK/MoltenVK and configure VULKAN_SDK as in the native runtime README.')
    elif a.target == 'android':
        for name in ('cmake',):
            tool(name)
        sdk, ndk, jdk = map(lambda p: Path(p).expanduser().resolve(), (a.sdk, a.ndk, a.jdk))
        directory(sdk)
        directory(jdk)
        if a.install:
            manager = file(a.sdkmanager) if a.sdkmanager else sdk / 'cmdline-tools/latest/bin' / (
                'sdkmanager.bat' if platform.system() == 'Windows' else 'sdkmanager')
            require(manager.is_file(), 'Install Android command-line tools, then pass --sdkmanager if needed')
            # Invoke the SDK's own installer; it handles licenses and installation.
            run(manager, f'--sdk_root={sdk}', 'platform-tools', 'platforms;android-36', 'platforms;android-37',
                'build-tools;37.0.0', 'ndk;27.2.12479018')
            run('dotnet', 'workload', 'install', 'android')
        android_paths(a)
        for p in (sdk / 'platforms/android-36', sdk / 'platforms/android-37',
                  sdk / 'build-tools/37.0.0', sdk / 'platform-tools'):
            directory(p)
        suffix = '.exe' if platform.system() == 'Windows' else ''
        run(jdk / 'bin' / ('java' + suffix), '-version')
        workloads = output('dotnet', 'workload', 'list')
        require(any(line.split() and line.split()[0] in ('android', 'maui-android') for line in workloads.splitlines()),
                'Android workload missing; use setup --target android --install or dotnet workload install android')
    elif a.target == 'cooker':
        if a.install:
            python('-m', 'pip', 'install', 'Pillow')
        python('-c', 'import PIL; print(PIL.__version__)')
    if a.install and a.target != 'cooker':
        run('dotnet', 'tool', 'restore')
    print('PASS: prerequisite checks (native build and physical device validation remain separate)')


def build(a):
    require(a.target == 'android' or a.configuration in (None, 'Release'), 'Desktop/server build is Release only')
    require(a.target == 'android' or not a.local_server, '--local-server is Android-only')
    require(not a.local_server or a.configuration == 'Release', '--local-server requires --configuration Release')
    require(a.jobs > 0, 'Build jobs must be positive')
    if a.target == 'android':
        check_assets(ROOT / 'assets', font=True)
        paths = android_paths(a)
        if not a.reuse_native:
            python('Android/tools/build_native.py', *paths, '--jobs', a.jobs)
        args = ['--configuration', a.configuration or 'Debug']
        if a.local_server:
            args += ['--local-server']
        python('Android/tools/build_apk.py', *paths, *args)
    elif a.target == 'server':
        for project in ('Server/PristonTale.Server', 'tools/PristonTale.WorldImport', 'tools/PristonTale.DevAccounts'):
            dotnet_build(project)
    else:
        check_assets(ROOT / 'assets', font=True)
        if not a.reuse_native:
            if platform.system() == 'Windows':
                run('powershell', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', 'monogame/runtime/build-windows.ps1')
            else:
                run('bash', 'monogame/runtime/build.sh')
        run('dotnet', 'tool', 'restore')
        run('dotnet', 'restore', 'PristonTale.sln', '-warnaserror')
        dotnet_build('PristonTale.sln')
        for project in ('tools/PristonTale.WorldImport', 'tools/PristonTale.VfxImport', 'tools/PristonTale.DevAccounts'):
            dotnet_build(project)


def world(a):
    assets = check_assets(a.assets, server=True)
    db = Path(a.sqlite).expanduser().resolve() if a.sqlite else None
    if db:
        require(a.allow_existing or not any(Path(str(db) + suffix).exists() for suffix in ('', '-wal', '-shm', '-journal')),
                'Database or sidecar exists; back it up and explicitly use --allow-existing')
        db.parent.mkdir(parents=True, exist_ok=True)
        backend = ['--sqlite', db]
    else:
        require(a.postgres, 'PostgreSQL connection string required')
        backend = ['--postgres', a.postgres]
        require(a.allow_existing, 'PostgreSQL import requires --allow-existing acknowledgement')
    project = 'tools/PristonTale.WorldImport'
    dotnet_build(project)
    # Connection strings can contain credentials. Do not echo them.
    base = ['dotnet', 'run', '--project', project, '-c', 'Release', '--no-build', '--']
    run(*base, 'import', *backend, '--source', assets / 'GameServer', '--assets', assets, secret=not db)
    run(*base, 'verify', *backend, secret=not db)
    if a.vfx:
        vfx(assets)


def vfx(assets):
    dotnet_build('tools/PristonTale.VfxImport')
    dotnet_run('tools/PristonTale.VfxImport', 'import', assets)


def account(a):
    db = file(a.sqlite)
    password = getpass.getpass('Development account password: ')
    require(password and password == getpass.getpass('Repeat password: '), 'Passwords do not match')
    dotnet_build('tools/PristonTale.DevAccounts')
    # Existing account tool uses positional credentials. It does not get logged by this wrapper.
    run('dotnet', 'run', '--project', 'tools/PristonTale.DevAccounts', '-c', 'Release', '--no-build', '--',
        '--sqlite', db, 'create-account', a.account, password, secret=True)


def test(a):
    python('-m', 'unittest', 'discover', '-s', 'scripts', '-p', 'test_*.py', '-v')
    python('-m', 'unittest', 'discover', '-s', 'tests/android', '-p', 'test_*.py', '-v')
    python('-m', 'unittest', 'discover', '-s', 'Android/tools/tests', '-v')
    if a.scope == 'scripts':
        return
    if a.scope == 'all':
        require(a.jdk, '--jdk required for the Java session test')
        python('Android/tools/test_android_wsi.py', '--compiler', a.compiler)
        python('Android/tools/test_managed_session.py', '--jdk', directory(a.jdk))
    dotnet_build('tests/PristonTale.Tests')
    dotnet_run('tests/PristonTale.Tests')
    dotnet_build('tests/PristonTale.Tests', 'Debug')
    dotnet_run('tests/PristonTale.Tests', '--filter', 'android benchmark request', config='Debug')
    run('git', 'diff', '--check')


def install_assets(a):
    source = check_assets(a.source, server=True, font=True)
    target = ROOT / 'assets'
    require(not target.exists() and not target.is_symlink(), 'Repository assets already exist; do not overwrite')
    require(not source.is_relative_to(target), 'Source and target must be separate')
    require(not (source / 'cooked').exists(), 'Install originals separately from cooked profiles')
    files = inventory(source)
    staging = ROOT.parent / (ROOT.name + '.incoming-assets-' + uuid.uuid4().hex)
    print(f'Copying into inactive staging: {staging}', flush=True)
    shutil.copytree(source, staging)
    require(inventory(staging) == files, 'Copied original assets differ')
    require(not target.exists() and not target.is_symlink(), 'Assets appeared during copying')
    staging.rename(target)
    print('PASS: original assets installed; run vfx if generated data is absent')
