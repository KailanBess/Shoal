#!/usr/bin/env python3
"""Observe the packaged installer in a networkless VM with a new private disk.

The optional install scenario uses only this new private disk and the visible
wizard. It never extracts an installed root or replaces packaged product code.
"""
import csv
from contextlib import contextmanager
import hashlib
import io
import json
import os
from pathlib import Path
import re
import shutil
import socket
import subprocess
import time
from importlib.util import module_from_spec, spec_from_file_location

spec = spec_from_file_location("shoal_installed", Path(__file__).with_name("observe-installed.py"))
installed = module_from_spec(spec)
spec.loader.exec_module(installed)
observer = installed.observer


def locate_text(qmp, output, label, name, result, lower=True, navigation=False, bounds=None):
    """Locate one actually rendered label; retain OCR and the original frame."""
    qmp.execute("input-send-event", {"events": [
        {"type": "abs", "data": {"axis": "x", "value": 0}},
        {"type": "abs", "data": {"axis": "y", "value": 0}}]})
    time.sleep(.2)
    observer.capture(qmp, output, name, result)
    frame = output / (name + ".png")
    from PIL import Image
    with Image.open(frame) as image:
        width, height = image.size
        # The actual 1280x800 wizard frames place its navigation row here.
        # Isolate it from the keyboard drawing and underline-sized OCR noise.
        if bounds is not None:
            if image.size != (1280,800) or navigation:
                raise ValueError('Display differs from the reviewed bounded UI region')
            left,top,right,bottom = bounds
        else:
            left, top = (width // 2, round(height * .82)) if navigation else (0, 0)
            right,bottom = width,round(height * .92) if navigation else height
        region = image.crop((left, top, right, bottom))
        scaled = region.resize((region.width * 3, region.height * 3), Image.Resampling.LANCZOS)
        ocr = output / (name + "-ocr.png")
        scaled.save(ocr)
    text = subprocess.run(["tesseract", str(ocr), "stdout", "--psm", "11", "tsv"],
                          check=True, capture_output=True, text=True, timeout=30).stdout
    (output / (name + ".tsv")).write_text(text)
    matches = []
    for word in csv.DictReader(io.StringIO(text), delimiter="\t"):
        if word["text"].strip().strip("&>").casefold() == label.casefold() and float(word["conf"]) >= 50:
            x = left + round((int(word["left"]) + int(word["width"]) / 2) / 3)
            y = top + round((int(word["top"]) + int(word["height"]) / 2) / 3)
            if not lower or y > height // 2:
                matches.append((x, y))
    if len(matches) != 1:
        raise ValueError("Expected one rendered UI label: " + label)
    x, y = matches[0]
    return width, height, x, y


def click_at(qmp, width, height, x, y):
    if not 0 <= x < width or not 0 <= y < height:
        raise ValueError("Pointer target is outside the captured guest display")
    qmp.execute("input-send-event", {"events": [
        {"type": "abs", "data": {"axis": "x", "value": round(x * 32767 / (width - 1))}},
        {"type": "abs", "data": {"axis": "y", "value": round(y * 32767 / (height - 1))}}]})
    time.sleep(.5)
    for down in (True, False):
        qmp.execute("input-send-event", {"events": [{"type": "btn", "data": {"down": down, "button": "left"}}]})
        time.sleep(.15)
    time.sleep(4)


def click_text(qmp, output, label, name, result, lower=True, navigation=False):
    click_at(qmp, *locate_text(qmp, output, label, name, result, lower, navigation))


def type_text(qmp, text, enter=False):
    # Fixed generated fixture fields only; no host shell or clipboard channel.
    if len(text) > 128 or any(not (character.isascii() and character.isalnum()) and character not in " -./" for character in text):
        raise ValueError("Unsupported fixture field")
    punctuation = {" ": "spc", "-": "minus", ".": "dot", "/": "slash"}
    qmp.execute("input-send-event", {"events": [
        {"type": "key", "data": {"down": False, "key": {"type": "qcode", "data": key}}}
        for key in ("ctrl", "alt", "shift")]})
    time.sleep(.3)
    for character in text:
        code = punctuation.get(character, character.lower())
        observer.send_key(qmp, *(["shift", code] if character.isupper() else [code]))
        time.sleep(.2)
    if enter:
        observer.send_key(qmp, "ret")


@contextmanager
def guest(arguments, output, result):
    output.mkdir()
    serial = output / "serial.log"
    sock = output / "qmp.sock"
    arguments = arguments + ["-serial", "file:" + str(serial), "-qmp", "unix:" + str(sock) + ",server=on,wait=off"]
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
            yield qmp, process, serial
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
            if qmp:
                qmp.reader.close()
            if connection:
                connection.close()
            sock.unlink(missing_ok=True)


def wait_check(process, serial, marker, seconds=360):
    deadline = time.monotonic() + seconds
    while time.monotonic() < deadline:
        text = serial.read_text(errors="replace") if serial.exists() else ""
        if "SHOAL_CALAMARES_CHECK_FAILED" in text:
            raise RuntimeError("Installed guest check failed; inspect retained serial log")
        if marker in text:
            return
        if process.poll() is not None:
            raise RuntimeError("Guest exited before its actual acceptance marker")
        time.sleep(2)
    raise TimeoutError("Installed guest check deadline")


PASSWORD = "m7zq4v-n9pl2xr8c"  # Public generated fixture; no Shift chords, no real credential.


def console_text(qmp, output, name, result):
    observer.capture(qmp, output, name, result)
    from PIL import Image
    with Image.open(output / (name + '.png')) as image:
        ocr = output / (name + '-ocr.png')
        image.resize((image.width * 2, image.height * 2), Image.Resampling.LANCZOS).save(ocr)
    observations = []
    # The retained authenticated console proves PSM6 reads /home as /hone,
    # while sparse-text mode reads the exact path correctly. Keep both actual
    # outputs for diagnosis; expected prompt/path assertions stay unchanged.
    for mode in (6, 11):
        text = subprocess.run(['tesseract', str(ocr), 'stdout', '--psm', str(mode)],
                              capture_output=True, text=True, check=True, timeout=30).stdout
        (output / (name + '-psm%d.txt' % mode)).write_text(text)
        observations.append(text)
    return '\n'.join(observations)


def wait_console(qmp, process, output, name, pattern, result):
    for attempt in range(12):
        text = console_text(qmp, output, name + '-%02d' % attempt, result)
        if re.search(pattern, text, re.IGNORECASE):
            return
        if process.poll() is not None:
            raise RuntimeError('Guest exited before visible console prompt: ' + name)
        time.sleep(2)
    raise TimeoutError('Expected visible console prompt: ' + name)


def login_console(qmp, process, output, result):
    observer.send_key(qmp, 'ctrl', 'alt', 'f3')
    wait_console(qmp, process, output, 'console-login', r'\bshoal\s+login\s*[:;]', result)
    type_text(qmp, 'shoal', enter=True)
    wait_console(qmp, process, output, 'console-password', r'\bpassword\s*[:;]', result)
    type_text(qmp, PASSWORD, enter=True)
    time.sleep(8)
    type_text(qmp, 'pwd', enter=True)
    wait_console(qmp, process, output, 'console-authenticated', r'/home/shoal\b', result)


def authenticate_command(qmp, command, process, output, result):
    observer.send_key(qmp, 'ctrl', 'l')
    observer.type_command(qmp, command)
    wait_console(qmp, process, output, 'sudo-password-' + str(len(result['frames'])),
                 r'\bpassword(?:\s+for\s+shoal)?\s*[:;]', result)
    type_text(qmp, PASSWORD, enter=True)
    time.sleep(4)



def bootstrap_fixture(qmp, process, output, result):
    # sudo -k with a command does not renew its credential cache. Authenticate
    # each fixed privileged step instead of typing later commands at a prompt.
    for command in ('sudo -k mkdir /mnt/shoal-fixture',
                    'sudo -k mount -t 9p -o ro fixture /mnt/shoal-fixture',
                    'sudo -k cp -r /mnt/shoal-fixture /var/lib/shoal-calamares-check',
                    'sudo -k umount /mnt/shoal-fixture'):
        authenticate_command(qmp, command, process, output, result)


def require_successful_completion_text(text):
    if re.search(r'\b(?:installation\s*failed|with\s*errors)\b', text, re.IGNORECASE):
        raise RuntimeError('The actual installer reported failure; Done is not success')
    if not re.search(r'\ball\s+done\b|\binstallation\s+(?:is\s+)?complet(?:e|ed)\b|\bhas\s+been\s+installed\b', text, re.IGNORECASE):
        raise ValueError('No explicit successful installer completion was observed')


def verify_completion_frame(output):
    from PIL import Image
    image_path = output / 'installation-complete.png'
    ocr = output / 'installation-result-ocr.png'
    with Image.open(image_path) as frame:
        frame.resize((frame.width * 2, frame.height * 2), Image.Resampling.LANCZOS).save(ocr)
    readings = []
    for mode in (6, 11):
        text = subprocess.run(['tesseract', str(ocr), 'stdout', '--psm', str(mode)],
                              capture_output=True, text=True, check=True, timeout=30).stdout
        (output / ('installation-result-psm' + str(mode) + '.txt')).write_text(text)
        readings.append(text)
    require_successful_completion_text('\n'.join(readings))


def install_ui(qmp, process, output, result):
    click_text(qmp, output, "Erase", "partition-choice", result, lower=False)
    observer.capture(qmp, output, "partition-selected", result)
    click_text(qmp, output, "Next", "partition-review", result, navigation=True)
    observer.capture(qmp, output, "users-empty", result)
    from PIL import Image
    with Image.open(output / "users-empty.png") as image:
        if image.size != (1280, 800):
            raise ValueError('User-form geometry differs from the reviewed actual frames')
    # Grounded in both actual Calamares user-form captures: five real fields.
    # Pointer focus and a settled clear avoid asynchronous Tab/validation races
    # and OCR guesses on the low-contrast Repeat Password placeholder.
    fields = ((426,163,"shoal"),(426,223,"shoal"),(426,283,"shoal"),
              (426,343,PASSWORD),(632,343,PASSWORD))
    for index, (x, y, value) in enumerate(fields):
        click_at(qmp, 1280, 800, x, y)
        observer.send_key(qmp, "ctrl", "a")
        time.sleep(.5)
        type_text(qmp, value)
        time.sleep(2)
        observer.capture(qmp, output, 'users-field-%d' % index, result)
    time.sleep(2)
    observer.capture(qmp, output, 'users-complete', result)
    with Image.open(output / 'users-complete.png') as image:
        for name, box, expected in (('full-name',(329,153,520,173),'shoal'),
                                    ('login-name',(329,213,520,233),'shoal'),
                                    ('host-name',(329,273,520,293),'shoal')):
            region=image.crop(box)
            filename=output/('assert-'+name+'.png')
            region.resize((region.width*3,region.height*3),Image.Resampling.LANCZOS).save(filename)
            observed=subprocess.run(['tesseract',str(filename),'stdout','--psm','7','-c',
                                      'tessedit_char_whitelist=abcdefghijklmnopqrstuvwxyz0123456789-'],
                                     capture_output=True,text=True,check=True,timeout=30).stdout.strip()
            if observed!=expected:
                raise ValueError('Generated user field did not match: '+name)
    click_text(qmp, output, "Next", "users-populated", result, navigation=True)
    observer.capture(qmp, output, "installation-summary", result)
    click_text(qmp, output, "Install", "summary-reviewed", result, navigation=True)
    click_text(qmp, output, "now", "final-confirmation", result)
    deadline = time.monotonic() + 1500
    for index in range(100):
        if time.monotonic() >= deadline or process.poll() is not None:
            break
        time.sleep(15)
        name = "install-progress-%02d" % index
        try:
            locate_text(qmp, output, "Done", name, result, navigation=True)
        except ValueError:
            continue
        observer.capture(qmp, output, "installation-complete", result)
        verify_completion_frame(output)
        result["installer"] = "explicit-success-visible-ui-manual-review-required"
        return
    raise TimeoutError("Calamares did not expose its actual completion button; inspect progress frames")


def installed_ui(qmp, process, serial, output, result, phase, native_recovery=False):
    time.sleep(100)
    observer.capture(qmp, output, "password-login", result)
    type_text(qmp, PASSWORD, enter=True)
    time.sleep(35)
    observer.capture(qmp, output, "user-desktop", result)
    # The actual first desktop can show Plasma's keyboard-settings polkit
    # dialog. Dismiss that optional request before testing app launch.
    observer.send_key(qmp, 'esc')
    time.sleep(2)
    # Authenticate normally on a real VT before mounting our acceptance-only
    # scripts. This neither changes packaged apps nor fixes installed profiles.
    login_console(qmp, process, output, result)
    if phase == "first":
        observer.type_command(qmp, "mkdir -p /home/shoal/.local/share/shoal-lab")
        time.sleep(2)
        bootstrap_fixture(qmp, process, output, result)
    authenticate_command(qmp, "sudo -k python /var/lib/shoal-calamares-check/monitor.py " + phase, process, output, result)
    wait_check(process, serial, "SHOAL_CALAMARES_GUI_VT=", seconds=30)
    import re
    matches = re.findall(r"^SHOAL_CALAMARES_GUI_VT=([1-9][0-2]?)\s*$", serial.read_text(errors="replace"), re.MULTILINE)
    if len(matches) != 1 or not 1 <= int(matches[0]) <= 12:
        raise ValueError('Actual graphical VT was not observed')
    observer.send_key(qmp, "ctrl", "alt", "f" + matches[0])
    time.sleep(4)
    observer.send_key(qmp, "alt", "f2")
    time.sleep(2)
    observer.type_command(qmp, "python /var/lib/shoal-calamares-check/open.py deviceinventory")
    wait_check(process, serial, "SHOAL_CALAMARES_APP_READY=deviceinventory", seconds=65)
    time.sleep(2)
    if phase == "first":
        # Actual retained-ISO Device Inventory frame: the 1040x760 owner is at
        # x119/y0, with the name textbox spanning x144..1136/y387..420.
        # Require its normal active title, then focus the reviewed textbox;
        # avoid relying on low-contrast placeholder OCR again.
        locate_text(qmp, output, "Inventory", "inventory-empty", result, lower=False, bounds=(320,0,960,40))
        click_at(qmp, 1280,800,640,403)
        type_text(qmp, "calamares saved device")
        observer.capture(qmp, output, "inventory-entered", result)
        # Exact installed-image frame from run46918134502 shows the real Save
        # button at x446..504/y680..718. Whole-window sparse OCR missed its
        # visible label. Click that reviewed control; the actual saved record
        # and unchanged hash on the next disk-only boot remain mandatory.
        click_at(qmp, 1280,800,475,699)
    observer.capture(qmp, output, "inventory-persisted", result)
    observer.send_key(qmp, "ctrl", "q")
    time.sleep(3)
    if phase in ("first", "online-reboot", "native-restored"):
        for app in ("aquarium", "fileorganizer", "workspacelauncher", "fishnet", "fishtank", "fishbowl"):
            observer.send_key(qmp, "alt", "f2")
            time.sleep(2)
            observer.type_command(qmp, "python /var/lib/shoal-calamares-check/open.py " + app)
            wait_check(process, serial, "SHOAL_CALAMARES_APP_READY=" + app, seconds=65)
            time.sleep(2)
            observer.capture(qmp, output, "app-" + app, result)
            observer.send_key(qmp, "alt", "f4")
            time.sleep(2)
        # A clean FishBowl profile can have a first-run dialog above its owner.
        observer.send_key(qmp, "alt", "f4")
        time.sleep(2)
    observer.send_key(qmp, "ctrl", "alt", "f3")
    time.sleep(3)
    wait_check(process, serial, "SHOAL_CALAMARES_OWNED_WINDOWS_PASSED=" + phase, seconds=30)
    authenticate_command(qmp, "sudo -k bash /var/lib/shoal-calamares-check/check.sh " + phase, process, output, result)
    wait_check(process, serial, "SHOAL_CALAMARES_INSTALLED_CHECK_PASSED=" + phase)
    observer.capture(qmp, output, "installed-checks", result)
    result["checks"] = "actual-serial-marker-passed"
    if phase == 'reboot' and native_recovery:
        authenticate_command(qmp, 'sudo -k python /var/lib/shoal-calamares-check/native-recovery.py mutate',
                             process, output, result)
        wait_check(process, serial, 'SHOAL_CALAMARES_NATIVE_DAMAGE_PASSED')
        observer.capture(qmp, output, 'native-damage-observed', result)
    authenticate_command(qmp, "sudo -k " + ("reboot" if phase == "first" else "poweroff"), process, output, result)
    process.wait(timeout=90)
    if process.returncode != 0:
        raise RuntimeError("Installed guest did not shut down cleanly")


def online_arguments(arguments):
    # Opt-in only. User-mode NAT has no host forwarding, host disk or share.
    if arguments.count('-nic') != 1:
        raise ValueError('Expected the private networkless VM argument template')
    result = list(arguments)
    index = result.index('-nic') + 1
    if result[index] != 'none':
        raise ValueError('Online test refuses an already configured network')
    result[index] = 'user,model=virtio-net-pci'
    return result


def native_recovery_ui(qmp, process, serial, output, result):
    time.sleep(120)
    observer.capture(qmp, output, 'live-recovery-desktop', result)
    observer.send_key(qmp, 'ctrl', 'alt', 'f3')
    time.sleep(3)
    observer.type_command(qmp, 'liveuser')
    time.sleep(2)
    observer.send_key(qmp, 'ret')
    time.sleep(2)
    for command in ('sudo mkdir /mnt/shoal-fixture',
                    'sudo mount -t 9p -o ro fixture /mnt/shoal-fixture',
                    'sudo python /mnt/shoal-fixture/native-recovery.py restore'):
        observer.type_command(qmp, command)
        time.sleep(3)
    wait_check(process, serial, 'SHOAL_CALAMARES_NATIVE_RESTORE_PASSED=', seconds=900)
    observer.capture(qmp, output, 'actual-product-restore-complete', result)
    result['checks'] = 'actual-packaged-native-root-and-efi-restore-marker-passed'
    observer.type_command(qmp, 'sudo poweroff')
    process.wait(timeout=90)
    if process.returncode != 0:
        raise RuntimeError('Native recovery guest did not shut down cleanly')


def native_recovery_firmware(arguments, normal_variables, recovery_variables):
    normal = 'if=pflash,format=raw,file=' + str(normal_variables)
    replacement = 'if=pflash,format=raw,file=' + str(recovery_variables)
    if (normal == replacement or arguments.count(normal) != 1
            or arguments.count('-nic') != 1 or arguments[arguments.index('-nic') + 1] != 'none'):
        raise ValueError('Expected distinct private recovery firmware and the networkless VM template')
    return [replacement if part == normal else part for part in arguments]


def online_ui(qmp, process, serial, output, result):
    time.sleep(100)
    observer.capture(qmp, output, 'password-login', result)
    type_text(qmp, PASSWORD, enter=True)
    time.sleep(35)
    observer.send_key(qmp, 'esc')
    login_console(qmp, process, output, result)
    authenticate_command(qmp, 'sudo -k bash /var/lib/shoal-calamares-check/online.sh', process, output, result)
    wait_check(process, serial, 'SHOAL_CALAMARES_ONLINE_UPGRADE_PASSED', seconds=2100)
    observer.capture(qmp, output, 'online-upgrade-complete', result)
    result['checks'] = 'actual-native-pacman-full-upgrade-marker-passed'
    authenticate_command(qmp, 'sudo -k reboot', process, output, result)
    process.wait(timeout=90)
    if process.returncode != 0:
        raise RuntimeError('Online guest did not shut down cleanly')


def main():
    import argparse
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("image")
    parser.add_argument("output")
    parser.add_argument("--install", action="store_true", help="Use visible Calamares only on the newly created private disk, then check disk-only boots")
    parser.add_argument('--online-upgrade', action='store_true', help='After networkless acceptance, opt into a private NAT full-upgrade and networkless reboot test')
    parser.add_argument('--native-recovery', action='store_true', help='Damage only the new private installed root/kernel, restore with the unchanged product, then verify a disk-only seven-app reboot')
    parser.add_argument('--kernel-maintenance-package', action='store_true', help='Explicitly install the newly built Shoal maintenance package before the disposable public-preview upgrade')
    args = parser.parse_args()
    if args.online_upgrade and not args.install:
        raise ValueError('Online upgrade requires actual disposable Calamares installation')
    if args.kernel_maintenance_package and not args.online_upgrade:
        raise ValueError('Kernel maintenance package requires the explicit online disposable upgrade scenario')
    if args.native_recovery and (not args.install or args.online_upgrade):
        raise ValueError('Native recovery requires actual disposable Calamares installation in a separate offline run')
    project = Path(__file__).resolve().parent.parent
    image, output = installed.guarded_paths(project, args.image, args.output)
    if os.getuid() == 0 or not os.access("/dev/kvm", os.R_OK | os.W_OK):
        raise ValueError("Requires unprivileged KVM on the disposable runner")
    output.mkdir(parents=True)
    variables = output / "uefi-vars.fd"
    shutil.copyfile("/usr/share/OVMF/OVMF_VARS_4M.fd", variables)
    disk = output / "calamares.qcow2"
    subprocess.run(["qemu-img", "create", "-f", "qcow2", str(disk), "40G"], check=True)
    arguments = ["qemu-system-x86_64", "-machine", "q35", "-accel", "kvm", "-cpu", "host", "-smp", "2", "-m", "8192",
                 "-display", "none", "-device", "virtio-vga", "-monitor", "none", "-nic", "none", "-no-reboot",
                 "-device", "qemu-xhci,id=pointerbus", "-device", "usb-tablet,bus=pointerbus.0",
                 "-drive", "if=pflash,format=raw,readonly=on,file=/usr/share/OVMF/OVMF_CODE_4M.fd",
                 "-drive", "if=pflash,format=raw,file=" + str(variables),
                 "-drive", "if=none,id=system,format=qcow2,file=" + str(disk),
                 "-device", "virtio-blk-pci,drive=system,serial=SHOAL_CALAMARES_LAB,bootindex=2"]
    optical = ["-drive", "if=none,id=livecd,media=cdrom,readonly=on,format=raw,file=" + str(image),
               "-device", "ide-cd,drive=livecd,bootindex=1"]
    with image.open("rb") as source:
        image_sha = hashlib.file_digest(source, "sha256").hexdigest()
    result = {"scope": "visible packaged Calamares on a new private 40GiB disk; generated user/app fixtures only",
              "qualification": "incomplete", "physicalHardware": "not-tested", "imageSha256": image_sha,
              "image": image.name, "installRequested": args.install, "nativeRecoveryRequested": args.native_recovery, "phases": []}
    try:
        phase = {"name": "live-installer", "frames": []}
        result["phases"].append(phase)
        directory = output / phase["name"]
        with guest(arguments + optical, directory, phase) as (qmp, process, serial):
            time.sleep(120)
            observer.capture(qmp, directory, "live-desktop", phase)
            observer.send_key(qmp, "alt", "f2")
            time.sleep(2)
            observer.type_command(qmp, "shoal-installer")
            time.sleep(35)
            for page in ("welcome", "location", "keyboard"):
                click_text(qmp, directory, "Next", "installer-" + page, phase, navigation=True)
            observer.capture(qmp, directory, "installer-partition-review", phase)
            if args.install:
                install_ui(qmp, process, directory, phase)
        if args.install:
            fixture = output / "fixture"
            fixture.mkdir()
            shutil.copyfile(project / "scripts/calamares-installed-check.sh", fixture / "check.sh")
            for name, alias in (('lab-app-launch.py', 'open.py'), ('calamares-app-monitor.py', 'monitor.py'), ('check-installed-signatures.py', 'check-installed-signatures.py'), ('calamares-online-check.sh', 'online.sh'), ('check-native-checkpoint.py', 'checkpoint.py')):
                shutil.copyfile(project / "scripts" / name, fixture / alias)
            for name in ('signed-input.json', 'cachyos-keyring-20240331-1-any.pkg.tar.zst', 'cachyos-keyring-20240331-1-any.pkg.tar.zst.sig'):
                shutil.copyfile(project / 'tests/SigningFixtures' / name, fixture / name)
            if args.kernel_maintenance_package:
                package = project / 'out/kernel-maintenance/shoal-installer-0.1.0pre3-7-any.pkg.tar.zst'
                if package.is_symlink() or not package.is_file() or not 0 < package.stat().st_size < 1024 * 1024:
                    raise ValueError('Expected the new bounded maintenance package')
                shutil.copyfile(package, fixture / package.name)
                (fixture / 'kernel-maintenance-package.json').write_text(json.dumps({
                    'file': package.name, 'bytes': package.stat().st_size,
                    'sha256': hashlib.sha256(package.read_bytes()).hexdigest(),
                    'identity': 'shoal-installer 0.1.0pre3-7',
                    'scope': 'Explicit package installation on the disposable old-preview VM before native signed repository upgrade; not unchanged-public-image acceptance'}))
            if args.native_recovery:
                shutil.copyfile(project / 'scripts/calamares-native-recovery.py', fixture / 'native-recovery.py')
                (fixture / 'native-recovery-enabled').write_text('Explicit disposable native recovery scenario\n')
            for name in ("first", "reboot"):
                phase = {"name": "installed-" + name, "frames": [], "opticalMedia": "detached",
                         "hostFixture": "read-only acceptance script only" if name == "first" else "detached"}
                result["phases"].append(phase)
                directory = output / phase["name"]
                # No optical medium. The second boot has no host share at all;
                # the first exposes only our read-only check script, not apps.
                share = ["-virtfs", "local,path=" + str(fixture) + ",mount_tag=fixture,security_model=none,readonly=on"] if name == "first" else []
                with guest(arguments + share, directory, phase) as (qmp, process, serial):
                    installed_ui(qmp, process, serial, directory, phase, name, native_recovery=args.native_recovery)
            result["qualification"] = "actual-install-and-reboot-checks-passed-display-review-required"
            if args.native_recovery:
                for name in ('native-live-recovery', 'native-restored'):
                    phase = {'name': name, 'frames': [], 'network': 'none',
                             'opticalMedia': 'read-only recovery ISO' if name == 'native-live-recovery' else 'detached',
                             'hostFixture': 'read-only acceptance script only' if name == 'native-live-recovery' else 'detached'}
                    result['phases'].append(phase)
                    directory = output / name
                    selected = arguments
                    if name == 'native-live-recovery':
                        # Model explicit selection of the recovery medium. The
                        # installed private firmware can otherwise prioritize a
                        # discovered disk entry over QEMU's optical boot index.
                        recovery_variables = output / 'native-recovery-uefi-vars.fd'
                        if recovery_variables.exists() or recovery_variables.is_symlink():
                            raise ValueError('Private recovery firmware store already exists')
                        shutil.copyfile('/usr/share/OVMF/OVMF_VARS_4M.fd', recovery_variables)
                        selected = native_recovery_firmware(arguments, variables, recovery_variables)
                        selected += ['-boot', 'strict=on'] + optical + ['-virtfs', 'local,path=' + str(fixture) + ',mount_tag=fixture,security_model=none,readonly=on']
                    with guest(selected, directory, phase) as (qmp, process, serial):
                        if name == 'native-live-recovery':
                            native_recovery_ui(qmp, process, serial, directory, phase)
                        else:
                            installed_ui(qmp, process, serial, directory, phase, name)
                result['qualification'] = 'actual-native-root-and-efi-restore-and-seven-app-reboot-passed-display-review-required'
            if args.online_upgrade:
                # The fixture share and ISO stay detached. Only this explicit
                # upgrade boot gets NAT; the final verification is offline again.
                for name in ('online-upgrade', 'online-reboot'):
                    phase = {'name': name, 'frames': [], 'opticalMedia': 'detached',
                             'hostFixture': 'detached', 'network': 'private user-mode NAT' if name == 'online-upgrade' else 'none'}
                    result['phases'].append(phase)
                    directory = output / name
                    selected = online_arguments(arguments) if name == 'online-upgrade' else arguments
                    with guest(selected, directory, phase) as (qmp, process, serial):
                        if name == 'online-upgrade':
                            online_ui(qmp, process, serial, directory, phase)
                        else:
                            installed_ui(qmp, process, serial, directory, phase, name)
                result['qualification'] = 'actual-install-online-upgrade-and-reboot-checks-passed-display-review-required'
        else:
            result["qualification"] = "navigation-observed-manual-review-required-no-install"
    finally:
        (output / "calamares-observation.json").write_text(json.dumps(result, indent=2) + "\n")


if __name__ == "__main__":
    main()
