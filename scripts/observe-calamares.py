#!/usr/bin/env python3
"""Observe the packaged installer in a networkless VM with a new private disk.

This initial navigation probe deliberately stops before partition selection.
It does not extract an installed root or replace any packaged installer source.
"""
import csv
import io
import json
import os
from pathlib import Path
import shutil
import socket
import subprocess
import time
from importlib.util import module_from_spec, spec_from_file_location

spec = spec_from_file_location("shoal_installed", Path(__file__).with_name("observe-installed.py"))
installed = module_from_spec(spec)
spec.loader.exec_module(installed)
observer = installed.observer


def click_text(qmp, output, label, name, result):
    """Click one actually rendered lower navigation button, never guess a disk."""
    observer.capture(qmp, output, name, result)
    frame = output / (name + ".png")
    text = subprocess.run(["tesseract", str(frame), "stdout", "--psm", "11", "tsv"],
                          check=True, capture_output=True, text=True, timeout=30).stdout
    (output / (name + ".tsv")).write_text(text)
    from PIL import Image
    with Image.open(frame) as image:
        width, height = image.size
    matches = []
    for word in csv.DictReader(io.StringIO(text), delimiter="\t"):
        if word["text"].strip().strip("&>") == label and float(word["conf"]) >= 50:
            x = int(word["left"]) + int(word["width"]) // 2
            y = int(word["top"]) + int(word["height"]) // 2
            if y > height // 2:
                matches.append((x, y))
    if len(matches) != 1:
        raise ValueError("Expected one rendered installer navigation button: " + label)
    x, y = matches[0]
    qmp.execute("input-send-event", {"events": [
        {"type": "abs", "data": {"axis": "x", "value": round(x * 32767 / (width - 1))}},
        {"type": "abs", "data": {"axis": "y", "value": round(y * 32767 / (height - 1))}}]})
    time.sleep(.5)
    for down in (True, False):
        qmp.execute("input-send-event", {"events": [{"type": "btn", "data": {"down": down, "button": "left"}}]})
        time.sleep(.15)
    time.sleep(4)


def main():
    import argparse
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("image")
    parser.add_argument("output")
    args = parser.parse_args()
    project = Path(__file__).resolve().parent.parent
    image, output = installed.guarded_paths(project, args.image, args.output)
    if os.getuid() == 0 or not os.access("/dev/kvm", os.R_OK | os.W_OK):
        raise ValueError("Requires unprivileged KVM on the disposable runner")
    output.mkdir(parents=True)
    variables = output / "uefi-vars.fd"
    shutil.copyfile("/usr/share/OVMF/OVMF_VARS_4M.fd", variables)
    disk = output / "calamares.qcow2"
    subprocess.run(["qemu-img", "create", "-f", "qcow2", str(disk), "40G"], check=True)
    sock = output / "qmp.sock"
    arguments = ["qemu-system-x86_64", "-machine", "q35", "-accel", "kvm", "-cpu", "host", "-smp", "2", "-m", "8192",
                 "-display", "none", "-device", "virtio-vga", "-monitor", "none", "-nic", "none", "-no-reboot",
                 "-device", "qemu-xhci,id=pointerbus", "-device", "usb-tablet,bus=pointerbus.0",
                 "-drive", "if=pflash,format=raw,readonly=on,file=/usr/share/OVMF/OVMF_CODE_4M.fd",
                 "-drive", "if=pflash,format=raw,file=" + str(variables),
                 "-drive", "if=none,id=system,format=qcow2,file=" + str(disk),
                 "-device", "virtio-blk-pci,drive=system,serial=SHOAL_CALAMARES_LAB,bootindex=2",
                 "-drive", "if=none,id=livecd,media=cdrom,readonly=on,format=raw,file=" + str(image),
                 "-device", "ide-cd,drive=livecd,bootindex=1",
                 "-serial", "file:" + str(output / "serial.log"),
                 "-qmp", "unix:" + str(sock) + ",server=on,wait=off"]
    result = {"scope": "packaged Calamares navigation only; no partition selection or install yet",
              "qualification": "incomplete", "physicalHardware": "not-tested", "frames": []}
    connection = None
    qmp = None
    with (output / "qemu.log").open("wb") as log:
        process = subprocess.Popen(arguments, stdout=log, stderr=subprocess.STDOUT, close_fds=True)
        try:
            deadline = time.monotonic() + 30
            while not sock.exists():
                if process.poll() is not None or time.monotonic() > deadline:
                    raise RuntimeError("QEMU did not expose its private socket")
                time.sleep(.2)
            connection = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
            connection.settimeout(20)
            connection.connect(str(sock))
            qmp = observer.Qmp(connection)
            time.sleep(120)
            observer.capture(qmp, output, "live-desktop", result)
            observer.send_key(qmp, "alt", "f2")
            time.sleep(2)
            observer.type_command(qmp, "shoal-installer")
            time.sleep(35)
            # Only ordinary visible UI navigation. The disk stays unselected.
            click_text(qmp, output, "Next", "installer-welcome", result)
            click_text(qmp, output, "Next", "installer-location", result)
            click_text(qmp, output, "Next", "installer-keyboard", result)
            observer.capture(qmp, output, "installer-partition-review", result)
            result["qualification"] = "navigation-observed-manual-review-required-no-install"
        finally:
            if qmp and process.poll() is None:
                try:
                    observer.capture(qmp, output, "final-state", result)
                    qmp.execute("quit")
                except (OSError, ValueError, RuntimeError):
                    pass
            try:
                process.wait(timeout=10)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait(timeout=10)
            result["processExitCode"] = process.returncode
            (output / "calamares-observation.json").write_text(json.dumps(result, indent=2) + "\n")
            if qmp:
                qmp.reader.close()
            if connection:
                connection.close()
            sock.unlink(missing_ok=True)


if __name__ == "__main__":
    main()
