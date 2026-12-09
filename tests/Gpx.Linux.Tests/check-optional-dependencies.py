from contextlib import contextmanager
import json
import os
from pathlib import Path
from select import select
import socket
import subprocess
import sys
import tempfile


def run(command, **settings):
    environment = os.environ.copy()
    for key in ('DISPLAY', 'WAYLAND_DISPLAY', 'WAYLAND_SOCKET', 'XDG_RUNTIME_DIR',
                'DBUS_SESSION_BUS_ADDRESS', 'DBUS_SYSTEM_BUS_ADDRESS', 'AT_SPI_BUS_ADDRESS', 'GPX_FRIBIDI_LIB',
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
    assert result.returncode == {'pass': 0, 'fail': 1, 'skip': 4}[status], evidence
    assert len(rows) == 1 and rows[0]['status'] == status and reason in rows[0].get('error', ''), evidence


def no_bus_probe(*options):
    with private_bus('org.a11y.Bus') as address:
        result = run(['strace', '-f', '-s', '256', '-e', 'trace=connect', binary, *options], DBUS_SESSION_BUS_ADDRESS=address)
    assert result.returncode == 0, (result.stdout, result.stderr)
    attempts = [line for line in result.stderr.splitlines() if str(fixture_socket) in line]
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
        selected('live/ibus', 'fail', 'Connection refused', IBUS_ADDRESS=f'unix:path={path}')


def ready_line(process):
    assert select([process.stdout], [], [], 5)[0], 'fixture did not start within 5 seconds'
    return process.stdout.readline().strip()


@contextmanager
def private_bus(*names, atspi_reply='garbage'):
    config = scratch / 'bus.conf'
    fixture_socket.unlink(missing_ok=True)
    config.write_text(f'''<busconfig>
  <type>session</type>
  <listen>unix:path={fixture_socket}</listen>
  <auth>EXTERNAL</auth>
  <policy context="default">
    <allow send_destination="*"/>
    <allow receive_sender="*"/>
    <allow own="*"/>
  </policy>
</busconfig>''')
    with subprocess.Popen(['dbus-daemon', f'--config-file={config}', '--nofork', '--print-address=1'],
                          stdout=subprocess.PIPE, text=True) as daemon:
        try:
            address = ready_line(daemon)
            assert address.startswith('unix:'), address
            if names:
                with subprocess.Popen([fixture, address, atspi_reply if atspi_reply is not None else address, *names],
                                      stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                      text=True) as service:
                    try:
                        assert ready_line(service) == 'READY', 'fixture exited before owning its names'
                        yield address
                    finally:
                        service.terminate()
            else:
                yield address
        finally:
            daemon.terminate()


def power_case(status, reason, *names):
    with private_bus(*names) as address:
        selected('power/real system bus', status, reason, DBUS_SYSTEM_BUS_ADDRESS=address)


def atspi_case(status, reason, *names, reply='garbage'):
    with private_bus(*names, atspi_reply=reply) as address:
        selected('real-bus/org.a11y.Status', status, reason, DBUS_SESSION_BUS_ADDRESS=address)


binary, fixture = (Path(arg).resolve() for arg in sys.argv[1:])
modern = 'org.freedesktop.UPower.PowerProfiles'
legacy = 'net.hadess.PowerProfiles'
failures = []
with tempfile.TemporaryDirectory() as directory:
    scratch = Path(directory)
    results = scratch / 'results.json'
    bus_socket = scratch / 'absent.sock'
    fixture_socket = scratch / 'fixture-private.sock'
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
    check('IBus address with a missing socket skips', lambda: selected('live/ibus', 'skip', 'no IBus bus socket', IBUS_ADDRESS=missing))
    check('malformed explicit IBus address fails', lambda: selected('live/ibus', 'fail', 'no transport', IBUS_ADDRESS='garbage'))
    check('malformed explicit IBus file fails', lambda: selected('live/ibus', 'fail', 'without IBUS_ADDRESS', IBUS_ADDRESS_FILE=str(invalid_ibus)))
    check('power service absent on a live private bus skips', lambda: power_case('skip', 'no power-profiles-daemon'))
    check('legacy-only power service passes', lambda: power_case('pass', '', legacy))
    check('malformed power service response fails', lambda: power_case('fail', 'ActiveProfile is not a string', modern))
    check('valid legacy reply cannot mask malformed preferred reply', lambda: power_case('fail', f'Expected {modern}', modern, legacy))
    check('absent AT-SPI service on a live private bus skips', lambda: atspi_case('skip', 'no org.a11y.Bus'))
    check('malformed AT-SPI GetAddress fails', lambda: atspi_case('fail', 'GetAddress returned an invalid D-Bus address', 'org.a11y.Bus'))
    check('valid AT-SPI GetAddress passes', lambda: atspi_case('pass', '', 'org.a11y.Bus', reply=None))
sys.exit(bool(failures))
