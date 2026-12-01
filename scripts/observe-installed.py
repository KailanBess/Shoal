#!/usr/bin/env python3
"""Install a verified development ISO only onto a newly created private QEMU disk.

Installed boots without optical media exercise persistence and root recovery.
A separate live boot applies paired root/EFI recovery before one more disk-only
boot. No host disk, bridged network, USB passthrough or writable host share.
"""
import json
import os
from pathlib import Path
import shutil
import socket
import subprocess
import time
from importlib.util import module_from_spec, spec_from_file_location

spec = spec_from_file_location("shoal_observer", Path(__file__).with_name("observe-vm.py"))
observer = module_from_spec(spec)
spec.loader.exec_module(observer)


def guarded_paths(project, image, output):
    project = project.resolve()
    image = Path(image).absolute()
    output = Path(output).absolute()
    if image.is_symlink() or not image.is_file() or image.suffix != ".iso" or not image.resolve().is_relative_to(project / "out"):
        raise ValueError("Expected a regular ISO under this checkout's out directory")
    if output.exists() or not output.resolve().is_relative_to(project / "reports"):
        raise ValueError("Expected a new output directory under reports")
    for parent in [output, *output.parents]:
        if parent == project:
            break
        if parent.is_symlink():
            raise ValueError("Linked output parent")
    return image.resolve(), output


def wait_marker(process, serial, marker, limit):
    start = time.monotonic()
    while time.monotonic() - start < limit:
        text = serial.read_text(errors="replace") if serial.exists() else ""
        if "SHOAL_LAB_INSTALL_FAILED" in text or "SHOAL_LAB_BOOT_FAILED" in text:
            raise RuntimeError("Guest acceptance failed; inspect retained serial log")
        if "UEFI Interactive Shell" in text and "Shell>" in text:
            raise RuntimeError("Guest entered firmware shell instead of the requested OS; inspect retained serial log")
        if marker in text:
            return
        if process.poll() is not None:
            raise RuntimeError("Guest exited before expected acceptance marker")
        time.sleep(2)
    raise TimeoutError("Guest acceptance deadline; inspect retained serial log")


def run_phase(arguments, output, name, result, install=False):
    phase = output / name
    phase.mkdir()
    serial = phase / "serial.log"
    socket_path = phase / "qmp.sock"
    arguments = arguments + ["-serial", "file:" + str(serial), "-qmp", "unix:" + str(socket_path) + ",server=on,wait=off"]
    connection = None
    qmp = None
    phase_result = {"name": name, "frames": [], "result": "incomplete"}
    result["phases"].append(phase_result)
    with (phase / "qemu.log").open("wb") as log:
        process = subprocess.Popen(arguments, stdout=log, stderr=subprocess.STDOUT, close_fds=True)
        try:
            deadline = time.monotonic() + 30
            while not socket_path.exists():
                if process.poll() is not None or time.monotonic() > deadline:
                    raise RuntimeError("QEMU did not expose its private socket")
                time.sleep(.2)
            connection = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
            connection.settimeout(20)
            connection.connect(str(socket_path))
            qmp = observer.Qmp(connection)
            if install:
                time.sleep(90)
                observer.capture(qmp, phase, "live-before-install", phase_result)
                boot_text = serial.read_text(errors="replace") if serial.exists() else ""
                if "UEFI Interactive Shell" in boot_text and "Shell>" in boot_text:
                    raise RuntimeError("Requested live recovery media was not booted")
                observer.send_key(qmp, "ctrl", "alt", "f3")
                time.sleep(3)
                observer.type_command(qmp, "liveuser")
                time.sleep(2)
                observer.send_key(qmp, "ret")
                time.sleep(2)
                # Only fixed commands, typed into the disposable guest terminal.
                script = "recover-lab.sh" if name == "paired-recovery" else "install-lab.sh"
                for command in ("sudo mkdir /mnt/shoal-fixture", "sudo mount -t 9p -o ro fixture /mnt/shoal-fixture", "sudo bash /mnt/shoal-fixture/" + script):
                    observer.type_command(qmp, command)
                    time.sleep(3)
                wait_marker(process, serial, "SHOAL_LAB_PAIRED_RECOVERY_READY" if name == "paired-recovery" else "SHOAL_LAB_INSTALL_READY", 1500)
            else:
                marker = {"first": "SHOAL_LAB_FIRST_BOOT_PASSED", "recovery": "SHOAL_LAB_RECOVERY_BOOT_PASSED", "restored": "SHOAL_LAB_RESTORED_BOOT_PASSED", "paired-restored": "SHOAL_LAB_PAIRED_RESTORED_BOOT_PASSED"}[name]
                wait_marker(process, serial, marker, 300)
                time.sleep(40)
                observer.capture(qmp, phase, "desktop", phase_result)
                if name in ("restored", "paired-restored"):
                    observed_serial = serial.read_text(errors="replace")
                    apps = ["aquarium", "fishbowl"] + [app for app in ("fileorganizer", "deviceinventory", "workspacelauncher", "fishnet", "fishtank") if "SHOAL_LAB_APP_PRESENT=" + app + "\n" in observed_serial.replace("\r", "")]
                    phase_result["appLaunchAttempts"] = apps
                    phase_result["appOwnedWindows"] = []
                    for app in apps:
                        observer.send_key(qmp, "alt", "f2")
                        time.sleep(2)
                        observer.type_command(qmp, "shoal-lab-open " + app)
                        wait_marker(process, serial, "SHOAL_LAB_APP_READY=" + app + "\n", 65)
                        phase_result["appOwnedWindows"].append(app)
                        time.sleep(2)
                        observer.capture(qmp, phase, "attempt-" + app, phase_result)
                wait_marker(process, serial, "SHOAL_LAB_PHASE_COMPLETE=" + name, 480)
            process.wait(timeout=90)
            if process.returncode != 0:
                raise RuntimeError("QEMU reported an unsuccessful guest shutdown")
            phase_result["result"] = "guest-checks-passed-display-review-required"
        except Exception:
            if qmp is not None and process.poll() is None:
                try:
                    observer.capture(qmp, phase, "failure-state", phase_result)
                except (OSError, ValueError, RuntimeError):
                    pass
            raise
        finally:
            if process.poll() is None:
                if qmp:
                    try:
                        qmp.execute("quit")
                    except (OSError, ValueError, RuntimeError):
                        pass
                try:
                    process.wait(timeout=10)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait(timeout=10)
            if qmp:
                qmp.reader.close()
            if connection:
                connection.close()
            socket_path.unlink(missing_ok=True)
            phase_result["processExitCode"] = process.returncode


def main():
    import argparse
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("image")
    parser.add_argument("output")
    args = parser.parse_args()
    project = Path(__file__).resolve().parent.parent
    image, output = guarded_paths(project, args.image, args.output)
    if os.getuid() == 0 or not os.access("/dev/kvm", os.R_OK | os.W_OK):
        raise ValueError("Requires unprivileged KVM on a disposable Linux runner")
    output.mkdir(parents=True)
    fixture = output / "fixture"
    fixture.mkdir()
    for name in ("install-lab.sh", "installed-lab-phase.sh", "recover-lab.sh", "lab-app-launch.py"):
        shutil.copyfile(project / "scripts" / name, fixture / name)
    shutil.copyfile(project / "desktop/shoal-system.py", fixture / "shoal-system.py")
    shutil.copyfile(project / "desktop/shoal-recovery.py", fixture / "shoal-recovery.py")
    variables = output / "uefi-vars.fd"
    shutil.copyfile("/usr/share/OVMF/OVMF_VARS_4M.fd", variables)
    disk = output / "installed.qcow2"
    subprocess.run(["qemu-img", "create", "-f", "qcow2", str(disk), "32G"], check=True)
    base = ["qemu-system-x86_64", "-machine", "q35", "-accel", "kvm", "-cpu", "host", "-smp", "2", "-m", "8192",
            "-display", "none", "-device", "virtio-vga", "-monitor", "none", "-nic", "none", "-no-reboot",
            "-drive", "if=pflash,format=raw,readonly=on,file=/usr/share/OVMF/OVMF_CODE_4M.fd",
            "-drive", "if=pflash,format=raw,file=" + str(variables),
            "-drive", "if=none,id=system,format=qcow2,file=" + str(disk), "-device", "virtio-blk-pci,drive=system,serial=SHOAL_LAB_ONLY,bootindex=2"]
    optical = ["-boot", "strict=on", "-drive", "if=none,id=livecd,media=cdrom,readonly=on,format=raw,file=" + str(image),
               "-device", "ide-cd,drive=livecd,bootindex=1", "-virtfs", "local,path=" + str(fixture) + ",mount_tag=fixture,security_model=none,readonly=on"]
    result = {"qualification": "incomplete", "display": "manual-review-required", "physicalHardware": "not-tested",
              "fixture": "private-32GiB-qcow2-UEFI-KVM-8GiB-2cpu-network-disabled", "phases": [],
              "scope": "offline laboratory extraction and controlled paired EFI/root damage recovery; not Calamares, online kernel upgrades or interruption acceptance"}
    try:
        run_phase(base + optical, output, "install", result, install=True)
        for name in ("first", "recovery", "restored"):
            run_phase(base + ["-boot", "order=c"], output, name, result)
        # Installed OVMF variables can prioritize their discovered disk despite
        # legacy -boot order=d. Explicit device indexes and a fresh private
        # recovery firmware store model choosing the live recovery medium.
        recovery_variables = output / "recovery-uefi-vars.fd"
        shutil.copyfile("/usr/share/OVMF/OVMF_VARS_4M.fd", recovery_variables)
        normal_store = "if=pflash,format=raw,file=" + str(variables)
        recovery_base = ["if=pflash,format=raw,file=" + str(recovery_variables) if part == normal_store else part for part in base]
        run_phase(recovery_base + optical, output, "paired-recovery", result, install=True)
        run_phase(base + ["-boot", "order=c"], output, "paired-restored", result)
        result["qualification"] = "guest-checks-passed-display-review-required"
    finally:
        (output / "installed-observation.json").write_text(json.dumps(result, indent=2) + "\n")
        # Preserve the private virtual disk locally through the job, but exclude it
        # from report upload. No cleanup code enumerates or touches host disks.


if __name__ == "__main__":
    main()
