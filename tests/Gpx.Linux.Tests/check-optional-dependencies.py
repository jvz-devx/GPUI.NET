import json
import os
from pathlib import Path
import socket
import subprocess
import sys
import tempfile
from time import monotonic, sleep


def run(command, **settings):
    environment = os.environ.copy()
    for key in ('DISPLAY', 'WAYLAND_DISPLAY', 'WAYLAND_SOCKET', 'XDG_RUNTIME_DIR',
                'DBUS_SESSION_BUS_ADDRESS', 'AT_SPI_BUS_ADDRESS', 'GPX_FRIBIDI_LIB',
                'IBUS_ADDRESS', 'IBUS_ADDRESS_FILE'):
        environment.pop(key, None)
    environment.update(settings)
    return subprocess.run(command, env=environment, text=True, capture_output=True, timeout=30)


def check(label, assertion):
    try:
        assertion()
    except AssertionError as error:
        print(f'FAIL {label}: {error}', file=sys.stderr)
        failures.append(label)
    else:
        print(f'PASS {label}')


def selected(selector, status, reason='', **settings):
    results.unlink(missing_ok=True)
    result = run([binary, '--filter', selector, '--results', results], **settings)
    assert results.exists(), (result.returncode, result.stdout, result.stderr)
    rows = json.loads(results.read_text())
    evidence = (result.returncode, [(row['status'], row.get('error')) for row in rows])
    assert result.returncode == (1 if status == 'fail' else 0), evidence
    assert len(rows) == 1 and rows[0]['status'] == status and reason in rows[0].get('error', ''), evidence


def no_bus_probe(*options):
    result = run(['strace', '-f', '-e', 'trace=connect', binary, *options], DBUS_SESSION_BUS_ADDRESS=missing)
    assert result.returncode == 0, (result.stdout, result.stderr)
    attempts = [line for line in result.stderr.splitlines() if str(bus_socket) in line]
    assert not attempts, attempts


def no_text_probe(*options):
    result = run(['strace', '-f', '-e', 'trace=openat', binary, *options])
    assert result.returncode == 0, (result.stdout, result.stderr)
    libraries = ('libfontconfig.so', 'libfreetype.so', 'libharfbuzz.so', 'libfribidi.so')
    attempts = [line for line in result.stderr.splitlines() if any(library in line for library in libraries)]
    assert not attempts, attempts


def not_listening():
    path = scratch / 'bound.sock'
    with socket.socket(socket.AF_UNIX) as server:
        server.bind(str(path))
        selected('power/real system bus', 'fail', 'Connection refused', DBUS_SYSTEM_BUS_ADDRESS=f'unix:path={path}')


def malformed_power():
    with subprocess.Popen(['dbus-daemon', '--session', '--nofork', '--print-address=1'], stdout=subprocess.PIPE,
                          text=True) as daemon:
        try:
            address = daemon.stdout.readline().strip()
            assert address.startswith('unix:'), address
            selected('power/real system bus', 'skip', 'no power-profiles-daemon', DBUS_SYSTEM_BUS_ADDRESS=address)
            env = dict(os.environ, DBUS_SESSION_BUS_ADDRESS=address)
            with subprocess.Popen(['dbus-test-tool', 'echo', '--name=org.freedesktop.UPower.PowerProfiles'], env=env,
                                  stdout=subprocess.PIPE, text=True) as service:
                try:
                    deadline = monotonic() + 5
                    while True:
                        owner = run(['dbus-send', f'--bus={address}', '--print-reply', '--dest=org.freedesktop.DBus',
                                     '/org/freedesktop/DBus', 'org.freedesktop.DBus.NameHasOwner',
                                     'string:org.freedesktop.UPower.PowerProfiles'])
                        if 'boolean true' in owner.stdout:
                            break
                        assert service.poll() is None and monotonic() < deadline, owner.stderr
                        sleep(0.02)
                    selected('power/real system bus', 'fail', 'ActiveProfile is not a string', DBUS_SYSTEM_BUS_ADDRESS=address)
                finally:
                    service.terminate()
        finally:
            daemon.terminate()


binary = Path(sys.argv[1]).resolve()
failures = []
with tempfile.TemporaryDirectory() as directory:
    scratch = Path(directory)
    results = scratch / 'results.json'
    bus_socket = scratch / 'absent.sock'
    missing = f'unix:path={bus_socket}'
    invalid_ibus = scratch / 'invalid.ibus'
    invalid_ibus.write_text('IBUS_DAEMON_PID=1\n')
    check('missing system bus is a skip', lambda: selected('power/real system bus', 'skip', 'no system bus socket', DBUS_SYSTEM_BUS_ADDRESS=missing))
    check('multiple missing bus addresses are a skip',
          lambda: selected('power/real system bus', 'skip', 'absent.sock',
                           DBUS_SYSTEM_BUS_ADDRESS=f'{missing};unix:path={scratch}/has%20space.sock'))
    check('existing non-listening system bus is a failure', not_listening)
    check('AT-SPI discovery does not contact the bus', lambda: no_bus_probe('--list', '--filter', 'real-bus/org.a11y.Status'))
    check('unrelated selection does not contact the bus', lambda: no_bus_probe('--filter', 'bidi/classes'))
    check('no session bus skips the selected AT-SPI test', lambda: selected('real-bus/org.a11y.Status', 'skip', 'no session bus'))
    check('Linux discovery does not load native text libraries', lambda: no_text_probe('--list', '--filter', 'oracle/fribidi'))
    check('unrelated selection does not load native text libraries', lambda: no_text_probe('--filter', 'bidi/classes'))
    check('FriBidi oracle loads its SONAME', lambda: selected('oracle/fribidi agrees', 'pass'))
    check('missing FriBidi override skips the oracle',
          lambda: selected('oracle/fribidi agrees', 'skip', 'not loadable', GPX_FRIBIDI_LIB=str(scratch / 'absent.so')))
    check('missing IBus address skips the live test', lambda: selected('live/ibus', 'skip', 'no IBus daemon', IBUS_ADDRESS_FILE=str(scratch / 'absent.ibus')))
    check('malformed explicit IBus file fails', lambda: selected('live/ibus', 'fail', 'without IBUS_ADDRESS', IBUS_ADDRESS_FILE=str(invalid_ibus)))
    check('malformed power service response fails', malformed_power)
sys.exit(bool(failures))
