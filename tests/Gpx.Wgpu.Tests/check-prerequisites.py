import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile


def run(command, *, timeout=120, **settings):
    environment = os.environ.copy()
    for key in ('DISPLAY', 'WAYLAND_DISPLAY', 'WAYLAND_SOCKET', 'DBUS_SESSION_BUS_ADDRESS',
                'AT_SPI_BUS_ADDRESS', 'XDG_RUNTIME_DIR', 'GPX_REQUIRE_WGPU', 'GPX_SKIP_WINDOW',
                'GPX_RENDERER', 'GPX_LINUX_BACKEND', 'WGPU_NATIVE_LIB'):
        environment.pop(key, None)
    environment.update(settings)
    return subprocess.run(command, env=environment, text=True, capture_output=True, timeout=timeout)


def exe(suite):
    name = f'Gpx.{suite}.Tests'
    return artifacts / 'bin' / name / 'debug_linux-x64' / name


def expect(label, check):
    try:
        check()
    except AssertionError as error:
        failures.append(label)
        print(f'FAIL {label}: {error}', file=sys.stderr)
    else:
        print(f'PASS {label}')


def selected(suite, selector, status, reason='', *, exact=False, **settings):
    allowlist.write_text(selector + '\n')
    results.unlink(missing_ok=True)
    result = run([exe(suite), '--only' if exact else '--filter', allowlist if exact else selector,
                  '--results', results], **settings)
    evidence = f'exit={result.returncode} {result.stdout.splitlines()[:2]} {result.stderr}'
    assert result.returncode == {'pass': 0, 'fail': 1, 'skip': 4}[status], evidence
    rows = json.loads(results.read_text())
    assert len(rows) == 1 and rows[0]['status'] == status, evidence
    assert reason in rows[0].get('error', '') and ('KNOWN GAP' not in rows[0].get('error', '')), evidence


def gpu_cases():
    wgpu = exe('Wgpu')
    managed = 'abi/scene primitive sizes match the WGSL storage layouts'
    version = 'abi/loaded wgpu-native is the pinned release'
    required = {'GPX_REQUIRE_WGPU': '1'}
    native_path = os.environ.get('LD_LIBRARY_PATH', '')

    def stub(label, function):
        directory = scratch / label
        directory.mkdir()
        subprocess.run(['clang', '-shared', '-fPIC', '-x', 'c', '-', '-o',
                        directory / 'libwgpu_native.so'], input=function, text=True, check=True)
        return {'LD_LIBRARY_PATH': os.pathsep.join(filter(None, (str(directory), native_path)))}

    no_export = stub('no-version', 'unsigned not_wgpu_version(void) { return 1; }')
    wrong_version = stub('wrong-version', 'unsigned wgpuGetVersion(void) { return 1; }')
    version_only = stub('version-only', 'unsigned wgpuGetVersion(void) { return 0x1d000101; }')

    def stable_ids():
        missing = run([wgpu, '--list'], GPX_SKIP_WINDOW='1', **required)
        incompatible = run([wgpu, '--list'], **no_export)
        assert missing.returncode == incompatible.returncode == 0, (missing.stderr, incompatible.stderr)
        def ids_in(result):
            return [line for line in result.stdout.splitlines() if not line.startswith('== ')]

        ids = ids_in(missing)
        assert ids == ids_in(incompatible) and len(ids) == len(set(ids)), 'unstable or duplicate IDs'
        assert managed in ids and version in ids and 'wgpu/all' not in ids, ids[:5]
        assert any(test.startswith('window/NSWindow renders') for test in ids), ids[-8:]

    expect('stable GPU catalog', stable_ids)

    def full_portable_run():
        result = run([wgpu, '--results', results], GPX_SKIP_WINDOW='1')
        rows = {row['name']: row['status'] for row in json.loads(results.read_text())}
        assert result.returncode == 0 and 'fail' not in rows.values(), result.stdout[-350:]
        assert rows.get(managed) == 'pass' and rows.get('gate/Windows present gate decision table') == 'pass', rows
        assert rows.get(version) == 'skip', rows.get(version)

    expect('full portable Wgpu suite', full_portable_run)
    expect('managed WGSL layout without a library', lambda: selected('Wgpu', managed, 'pass', **required))
    expect('managed WGSL layout with incompatible library',
           lambda: selected('Wgpu', managed, 'pass', **required, **no_export))
    expect('missing wgpu is optional', lambda: selected('Wgpu', version, 'skip', 'not found'))
    expect('missing wgpu is required', lambda: selected('Wgpu', version, 'fail', 'not found', **required))
    expect('missing version export is incompatible',
           lambda: selected('Wgpu', version, 'fail', 'wgpuGetVersion', **no_export))
    expect('wrong library version is incompatible',
           lambda: selected('Linux', 'wgpu/library loads', 'fail', '29.0.1.1', **required, **wrong_version))
    expect('version-only stub fails offscreen preflight',
           lambda: selected('Linux', 'wgpu/library loads', 'fail', 'wgpuSetLogCallback', **required, **version_only))
    expect('version-only stub fails Style preflight',
           lambda: selected('Style', 'preflight/wgpu-native', 'fail', 'wgpuSetLogCallback', **required, **version_only))
    resize = 'wgpu/X11 resize presents matching swapchain pixels at three sizes'
    expect('required X11 test via filter', lambda: selected('Linux', 'wgpu/X11 resize presents', 'fail', 'no DISPLAY', **required))
    expect('required X11 test via allowlist', lambda: selected('Linux', resize, 'fail', 'no DISPLAY', exact=True, **required))
    expect('optional X11 test via allowlist', lambda: selected('Linux', resize, 'skip', 'no DISPLAY', exact=True))
    expect('required Wayland GPU test', lambda: selected('Linux', 'wayland-live/wgpu-window', 'fail', 'WAYLAND', **required))
    expect('required Wayland skipped-draw retry test',
           lambda: selected('Linux', 'wayland-integration/wgpu-skipped-draw-retry', 'fail', 'not found', **required))
    expect('required Metal parity test', lambda: selected('Wgpu', 'parity/shadows', 'fail', 'macOS', **required))
    expect('required Mac window despite GPX_SKIP_WINDOW',
           lambda: selected('Wgpu', 'window/NSWindow renders', 'fail', 'GPX_SKIP_WINDOW=1', GPX_SKIP_WINDOW='1', **required))
    expect('Style missing wgpu is not a known gap',
           lambda: selected('Style', 'wgpu: checkerboard background', 'skip', 'not found'))
    expect('Style incompatible wgpu is not a known gap',
           lambda: selected('Style', 'wgpu: checkerboard background', 'fail', 'wgpuGetVersion', **no_export))
    expect('Style missing frame remains a failure',
           lambda: selected('Style', 'gpu gap boundary preserves setup failures', 'pass'))

    def aggregate(selector, status, code, suite_status, console, *options, **settings):
        directory = scratch / f'gx-{status}'
        result = run(['dotnet', 'run', '--artifacts-path', artifacts, '--file', 'scripts/gx.cs', '--',
                      'wrapper-test', Path.cwd(), '--suite', 'Gpx.Wgpu.Tests',
                      '--results-dir', directory, '--filter', selector, *options],
                     timeout=900, GPX_ARTIFACTS_PATH=str(artifacts), GPX_MAXCPU='2',
                     MSBUILDDISABLENODEREUSE='1', DOTNET_CLI_USE_MSBUILD_SERVER='0', **settings)
        assert (directory / 'summary.json').exists(), (result.stdout, result.stderr)
        summary = json.loads((directory / 'summary.json').read_text())
        assert result.returncode == code and summary.get('status') == status and summary['ok'] is (code == 0), (result.returncode, summary)
        assert summary['suites'][0]['status'] == suite_status, summary
        assert f'overall {console}' in result.stderr, result.stderr
        if status == 'pass':
            rows = json.loads((directory / 'Gpx.Wgpu.Tests.json').read_text())
            assert {row['status'] for row in rows} == {'pass', 'skip'}, rows

    expect('all-skipped gx suite and aggregate', lambda: aggregate('parity/shadows', 'skipped', 4, 'skipped', 'SKIPPED'))
    expect('gx aggregate with a pass and a skip', lambda: aggregate('abi/', 'pass', 0, 'pass', 'PASS'))
    expect('gx aggregate fails for required GPU coverage', lambda: aggregate('parity/shadows', 'fail', 1, 'fail', 'FAIL', **required))
    expect('gx discovery succeeds without running tests', lambda: aggregate('parity/shadows', 'listed', 0, 'pass', 'PASS', '--list', **required))


def suite_option_cases():
    validation = artifacts / 'bin/Gpx.Testing.Validation/debug_linux-x64/Gpx.Testing.Validation'

    def rejected(binary, name, args, message):
        directory = scratch / name
        directory.mkdir()
        command = [binary, *(arg.replace('@', str(directory) + '/') for arg in args), '--results', directory / 'results.json']
        result = run(command, GPX_TESTING_ARTIFACTS=str(directory / 'ui-artifacts'),
                     GPX_LINUX_REPORT=str(directory / 'linux-report.json'))
        assert result.returncode == 2 and message in result.stderr, (result.returncode, result.stdout, result.stderr)
        assert not list(directory.iterdir()), list(directory.iterdir())

    for suite in ('Linux', 'Windows'):
        binary = exe(suite)
        expect(f'{suite} rejects duplicate environment output', lambda: rejected(binary, f'{suite}-duplicate-env',
               ['--env-json', '@first.json', '--env-json', '@second.json', '--list'], 'duplicate option --env-json'))
        expect(f'{suite} rejects a flag as the environment path', lambda: rejected(binary, f'{suite}-missing-env',
               ['--env-json', '--list'], '--env-json requires a value'))
        expect(f'{suite} does not write evidence when runner args are invalid', lambda: rejected(binary, f'{suite}-invalid-runner',
               ['--env-json', '@environment.json', '--bogus'], "unknown argument '--bogus'"))

    windows = exe('Windows')
    expect('Windows rejects duplicate evidence before writing environment output', lambda: rejected(windows, 'duplicate-evidence',
           ['--env-json', '@environment.json', '--evidence', '@first.json', '--evidence', '@second.json'], 'duplicate option --evidence'))
    expect('Windows rejects a flag as the evidence path', lambda: rejected(windows, 'missing-evidence',
           ['--env-json', '@environment.json', '--evidence', '--list'], '--evidence requires a value'))
    expect('Windows rejects malformed child invocation', lambda: rejected(windows, 'malformed-child',
           ['--gpx-child', '--list'], '--gpx-child requires exactly one scenario'))
    expect('Validation rejects duplicate real-window mode', lambda: rejected(validation, 'duplicate-real-window',
           ['--real-window', '--real-window', '--list'], 'duplicate option --real-window'))
    expect('Validation rejects real-window as a filter value', lambda: rejected(validation, 'malformed-real-window',
           ['--filter', '--real-window', 'unmatched', '--list'], '--filter requires a value'))


artifacts = Path(sys.argv[1]).resolve()
failures = []
with tempfile.TemporaryDirectory(dir=os.environ.get('TMPDIR')) as directory:
    scratch = Path(directory)
    results = scratch / 'results.json'
    allowlist = scratch / 'only.txt'
    if sys.argv[2:] == ['rid']:
        expect('Linux wgpu fetch hint',
               lambda: selected('Wgpu', 'abi/loaded wgpu-native', 'skip', 'native/wgpu/fetch.sh linux-x64'))
    elif sys.argv[2:] == ['suite-options']:
        suite_option_cases()
    else:
        gpu_cases()
sys.exit(bool(failures))
