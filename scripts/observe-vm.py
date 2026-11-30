#!/usr/bin/env python3
"""Observe an ISO in a diskless, networkless disposable UEFI VM.

Captured frames are evidence for review, never an automatic boot/readiness verdict.
"""
import argparse
import json
import os
from pathlib import Path
import shutil
import socket
import subprocess
import time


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


def observe(image, output, duration):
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
                 "-smp", "2", "-m", "8192", "-display", "none", "-device", "virtio-vga",
                 "-monitor", "none", "-serial", "file:" + str(output / "serial.log"),
                 "-qmp", "unix:" + str(socket_path) + ",server=on,wait=off", "-nic", "none",
                 "-no-reboot", "-boot", "order=d", "-cdrom", str(image),
                 "-drive", "if=pflash,format=raw,readonly=on,file=" + str(code),
                 "-drive", "if=pflash,format=raw,file=" + str(output / "uefi-vars.fd")]
    result = {"observation": "incomplete", "bootQualification": "manual-review-required",
              "installedSystem": "not-tested", "physicalHardware": "not-tested",
              "network": "disabled", "writableSystemDisk": "none", "frames": []}
    result["fixture"] = {"accelerator": accelerator, "memoryMiB": 8192,
                         "graphics": "virtio-vga", "processors": 2}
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
                filename = output / ("frame-%03d.ppm" % second)
                qmp.execute("screendump", {"filename": str(filename)})
                from PIL import Image
                with Image.open(filename) as frame:
                    frame.save(filename.with_suffix(".png"))
                filename.unlink()
                result["frames"].append(filename.with_suffix(".png").name)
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
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("image")
    parser.add_argument("output")
    parser.add_argument("--seconds", type=int, default=360, choices=range(30, 601))
    options = parser.parse_args()
    print(json.dumps(observe(options.image, options.output, options.seconds), indent=2))
