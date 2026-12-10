#!/usr/bin/env python3
"""Observe an ISO in a diskless, networkless disposable UEFI VM.

Captured frames are evidence for review, never an automatic boot/readiness verdict.
"""
import argparse
import json
import os
from pathlib import Path
import shutil
import signal
import socket
import subprocess
import time

LIVE_APPS = ('aquarium', 'fishbowl', 'fishnet', 'fishtank', 'fileorganizer', 'deviceinventory', 'workspacelauncher')

DIAGNOSTIC_COMMANDS = (
    ("user-identity", "id"),
    ("login-journal", "sudo journalctl -b -u plasmalogin --no-pager -n 20"),
    ("boot-errors", "sudo journalctl -b -p err --no-pager -n 20"),
    ("package-query", "pacman --config /etc/aquarium/pacman-query.conf --color never --query aquarium-shoal fishbowl-shoal fishnet-shoal fishtank-shoal fileorganizer-shoal deviceinventory-shoal workspacelauncher-shoal"),
    ("user-journal", "journalctl --user -b --no-pager -n 20"),
    ("session-log", "tail -n 20 /home/liveuser/.local/share/plasmalogin/wayland-session.log"),
    ("memory-state", "/usr/bin/free -m"),
    ("boot-timing", "/usr/bin/systemd-analyze --no-pager time"),
)


class Qmp:
    def __init__(self, connection):
        self.connection = connection
        self.reader = connection.makefile("rb")
        self.sequence = 0
        greeting = self.read()
        if not isinstance(greeting.get("QMP"), dict):
            raise ValueError("Missing QMP greeting")
        self.execute("qmp_capabilities")

    def read(self):
        line = self.reader.readline(1024 * 1024)
        if not line or len(line) >= 1024 * 1024:
            raise ValueError("Closed or oversized QMP message")
        result = json.loads(line)
        if not isinstance(result, dict):
            raise ValueError("Invalid QMP message")
        return result

    def execute(self, command, arguments=None):
        self.sequence += 1
        identifier = self.sequence
        message = {"execute": command, "id": identifier}
        if arguments is not None:
            message["arguments"] = arguments
        self.connection.sendall(json.dumps(message).encode("utf-8") + b"\n")
        for _ in range(128):
            result = self.read()
            if "event" in result:
                continue
            if result.get("id") != identifier:
                raise ValueError("Unexpected QMP response identifier")
            if "error" in result:
                raise RuntimeError("QEMU rejected an observation command")
            if "return" not in result:
                raise ValueError("Missing QMP response")
            return result["return"]
        raise ValueError("Too many QMP events without a command response")


def send_key(qmp, *keys):
    qmp.execute("send-key", {"keys": [{"type": "qcode", "data": key} for key in keys], "hold-time": 100})
    time.sleep(0.15)


def type_command(qmp, command):
    # Fixed lab commands only; QMP never invokes a host shell.
    punctuation = {" ": "spc", "-": "minus", "/": "slash", ".": "dot"}
    if any(not (c.isascii() and (c.islower() or c.isdigit())) and c not in punctuation for c in command):
        raise ValueError("Unsupported lab command character")
    for character in command:
        send_key(qmp, punctuation.get(character, character))
    send_key(qmp, "ret")


def capture(qmp, output, name, result):
    filename = output / (name + ".ppm")
    qmp.execute("screendump", {"filename": str(filename)})
    from PIL import Image
    with Image.open(filename) as frame:
        frame.save(filename.with_suffix(".png"))
    filename.unlink()
    result["frames"].append(filename.with_suffix(".png").name)


def diagnostic_done(text, marker):
    # The typed echo command must not count as its own completion evidence.
    return any(line.strip() == marker for line in text.splitlines())


def capture_diagnostic(qmp, process, output, name, command, marker, result):
    send_key(qmp, 'ctrl', 'l')
    type_command(qmp, command)
    type_command(qmp, 'echo ' + marker)
    deadline = time.monotonic() + 120
    while time.monotonic() < deadline:
        time.sleep(3)
        capture(qmp, output, name, result)
        text = subprocess.run(['tesseract', str(output / (name + '.png')), 'stdout', '--psm', '6'],
                              capture_output=True, text=True, check=True, timeout=30).stdout
        (output / (name + '.txt')).write_text(text, encoding='utf-8')
        if diagnostic_done(text, marker):
            result.setdefault('diagnosticCompletion', {})[name] = 'visible-command-completed'
            return
        if process.poll() is not None:
            raise RuntimeError('VM exited before diagnostic completion: ' + name)
    raise TimeoutError('No visible diagnostic completion: ' + name)


def observe(image, output, duration, inspect_session=False, memory_mib=8192, processors=2):
    if type(memory_mib) is not int or memory_mib not in (4096, 8192) or type(processors) is not int or processors not in (2, 4):
        raise ValueError('Choose a bounded 4096/8192 MiB and 2/4 CPU disposable resource fixture')
    project = Path(__file__).resolve().parent.parent
    image = Path(image)
    if image.is_symlink() or not image.is_file() or image.suffix != ".iso":
        raise ValueError("Expected a regular ISO file")
    image = image.resolve()
    if not image.is_relative_to(project / "out"):
        raise ValueError("ISO must be under this checkout's out directory")
    output = Path(output).absolute()
    if output.exists() or not output.resolve().is_relative_to(project / "reports"):
        raise ValueError("Output must be a new directory below reports")
    # Refuse linked parents before creating any files.
    for parent in [output, *output.parents]:
        if parent == project:
            break
        if parent.is_symlink():
            raise ValueError("Linked observation output")
    output.mkdir(parents=True)
    qemu = shutil.which("qemu-system-x86_64")
    code = Path("/usr/share/OVMF/OVMF_CODE_4M.fd")
    variables = Path("/usr/share/OVMF/OVMF_VARS_4M.fd")
    if qemu is None or not code.is_file() or not variables.is_file():
        raise ValueError("Requires QEMU and OVMF on the disposable Linux observer")
    shutil.copyfile(variables, output / "uefi-vars.fd")
    socket_path = output / "qmp.sock"
    accelerated = os.access("/dev/kvm", os.R_OK | os.W_OK)
    accelerator = "kvm" if accelerated else "tcg,thread=multi"
    arguments = [qemu, "-machine", "q35", "-accel", accelerator, "-cpu", "host" if accelerated else "max",
                 "-smp", str(processors), "-m", str(memory_mib), "-display", "none", "-device", "virtio-vga",
                 "-monitor", "none", "-serial", "file:" + str(output / "serial.log"),
                 "-qmp", "unix:" + str(socket_path) + ",server=on,wait=off", "-nic", "none",
                 "-no-reboot", "-boot", "order=d", "-cdrom", str(image),
                 "-drive", "if=pflash,format=raw,readonly=on,file=" + str(code),
                 "-drive", "if=pflash,format=raw,file=" + str(output / "uefi-vars.fd")]
    result = {"observation": "incomplete", "bootQualification": "manual-review-required",
              "installedSystem": "not-tested", "physicalHardware": "not-tested",
              "network": "disabled", "writableSystemDisk": "none", "frames": []}
    result["fixture"] = {"accelerator": accelerator, "memoryMiB": memory_mib,
                         "graphics": "virtio-vga", "processors": processors}
    (output / "observation.json").write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    process = None
    connection = None
    qmp = None
    try:
        with (output / "qemu.log").open("wb") as log:
            process = subprocess.Popen(arguments, stdout=log, stderr=subprocess.STDOUT, close_fds=True)
            start = time.monotonic()
            while not socket_path.exists():
                if process.poll() is not None or time.monotonic() - start > 30:
                    raise RuntimeError("QEMU did not expose its observation socket")
                time.sleep(0.25)
            connection = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
            connection.settimeout(20)
            connection.connect(str(socket_path))
            qmp = Qmp(connection)
            for second in sorted(set([min(60, duration), min(180, duration), duration])):
                while time.monotonic() - start < second:
                    if process.poll() is not None:
                        raise RuntimeError("The observed VM exited before the capture completed")
                    time.sleep(1)
                capture(qmp, output, "frame-%03d" % second, result)
            if inspect_session:
                # Attempt normal KDE launch routes, preserving images as evidence rather
                # than calling a keystroke sequence a successful application launch.
                result["inputAttempts"] = [*("KRunner " + app for app in LIVE_APPS), "virtual terminal diagnostics"]
                for app in LIVE_APPS:
                    send_key(qmp, "alt", "f2")
                    time.sleep(2)
                    type_command(qmp, app)
                    time.sleep(30)
                    capture(qmp, output, "attempt-" + app, result)
                    send_key(qmp, "alt", "f4")
                    time.sleep(2)
                    if app == "fishbowl":
                        # A fresh profile can show its normal setup dialog over
                        # the owner. Close that owner before the next app.
                        send_key(qmp, "alt", "f4")
                        time.sleep(2)
                send_key(qmp, "ctrl", "alt", "f3")
                time.sleep(3)
                capture(qmp, output, "virtual-terminal-before-login", result)
                type_command(qmp, "liveuser")
                time.sleep(2)
                send_key(qmp, "ret")
                time.sleep(2)
                # This goes only to the freshly booted, diskless guest. No personal data
                # or persistent host configuration is involved.
                type_command(qmp, "systemctl --failed --no-pager")
                time.sleep(3)
                capture(qmp, output, "virtual-terminal-status", result)
                for index, (name, command) in enumerate(DIAGNOSTIC_COMMANDS):
                    capture_diagnostic(qmp, process, output, name, command,
                                       'ready' + chr(ord('a') + index) + 'end', result)
            result["qemuState"] = qmp.execute("query-status")
            result["observation"] = "captured"
    finally:
        if qmp is not None and process is not None and process.poll() is None:
            try:
                qmp.execute("quit")
            except (OSError, ValueError, RuntimeError):
                pass
        if connection is not None:
            if qmp is not None:
                qmp.reader.close()
            connection.close()
        if process is not None:
            try:
                process.wait(timeout=10)
            except subprocess.TimeoutExpired:
                process.terminate()
                try:
                    process.wait(timeout=10)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait(timeout=10)
            result["processExitCode"] = process.returncode
        socket_path.unlink(missing_ok=True)
        (output / "observation.json").write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    return result


if __name__ == "__main__":
    def stop_observer(_signal, _frame):
        raise KeyboardInterrupt("Observer cancellation requested")
    signal.signal(signal.SIGTERM, stop_observer)
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("image")
    parser.add_argument("output")
    parser.add_argument("--seconds", type=int, default=360, choices=range(30, 601))
    parser.add_argument("--inspect-session", action="store_true")
    parser.add_argument('--memory-mib', type=int, default=8192, choices=(4096, 8192))
    parser.add_argument('--processors', type=int, default=2, choices=(2, 4))
    options = parser.parse_args()
    print(json.dumps(observe(options.image, options.output, options.seconds, options.inspect_session,
                             options.memory_mib, options.processors), indent=2))
