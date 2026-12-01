#!/usr/bin/env python3
"""Unprivileged, opt-in Shoal desktop/living-room startup preferences.

Plasma remains the session. No login bypass, shell replacement, restart loop,
driver/power changes or existing FishBowl library edits are performed.
"""
import argparse
from contextlib import contextmanager
from datetime import datetime, timezone
import json
import os
from pathlib import Path
import stat
import subprocess
import tempfile

PROFILES = ("desktop", "living-room", "handheld")
MAXIMUM = 16384
DESKTOP = "[Desktop Entry]\nType=Application\nName=Shoal gaming startup\nComment=Open the selected FishBowl mode after normal desktop login\nExec=/usr/bin/shoal-session start\nTryExec=/usr/bin/fishbowl\nTerminal=false\nHidden={hidden}\n"


def refuse_links(path):
    for parent in [path, *path.parents]:
        if parent.is_symlink():
            raise ValueError("Linked profile/configuration paths are unsupported")


def roots():
    home = Path.home()
    data = Path(os.environ.get("XDG_DATA_HOME") or str(home / ".local/share"))
    configuration = Path(os.environ.get("XDG_CONFIG_HOME") or str(home / ".config"))
    if not data.is_absolute() or not configuration.is_absolute():
        raise ValueError("XDG profile paths must be absolute")
    data = data / "ShoalSession"
    entry = configuration / "autostart/shoal-session.desktop"
    refuse_links(data)
    refuse_links(entry)
    return data, entry


def read_file(path, limit=MAXIMUM):
    refuse_links(path)
    descriptor = os.open(path, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK)
    with os.fdopen(descriptor, "rb") as stream:
        observed = os.fstat(stream.fileno())
        if not stat.S_ISREG(observed.st_mode) or observed.st_uid != os.getuid() or observed.st_mode & 0o022 or observed.st_size > limit:
            raise ValueError("Expected a bounded current-user-owned profile file")
        value = stream.read(limit + 1)
        if len(value) > limit:
            raise ValueError("Profile file grew beyond its supported size")
        return value


def unique_object(pairs):
    value = {}
    for key, content in pairs:
        if key in value:
            raise ValueError("Duplicate profile fields were preserved")
        value[key] = content
    return value


def preferences(data):
    path = data / "session-v1.json"
    refuse_links(path)
    if not path.exists():
        return {"Version": 1, "Profile": "desktop", "AutoStart": False}
    value = json.loads(read_file(path), object_pairs_hook=unique_object)
    if not isinstance(value, dict) or type(value.get("Version")) is not int or value["Version"] != 1 or value.get("Profile") not in PROFILES or type(value.get("AutoStart")) is not bool:
        raise ValueError("Unsupported profile settings were preserved without editing")
    if value["Profile"] == "desktop" and value["AutoStart"]:
        raise ValueError("Desktop mode must not enable a gaming startup")
    return value


def entry_state(entry):
    refuse_links(entry)
    if not entry.exists():
        return "absent"
    content = read_file(entry).decode("utf-8")
    for enabled in (True, False):
        if content == DESKTOP.format(hidden="false" if enabled else "true"):
            return "enabled" if enabled else "disabled"
    return "externally-modified"


def publish(path, content):
    if len(content) > 65536:
        raise ValueError("Oversized session record")
    refuse_links(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    refuse_links(path)
    parent = path.parent.stat()
    if parent.st_uid != os.getuid() or parent.st_mode & 0o022:
        raise ValueError("Profile destination must be owned by this user and protected from other writers")
    if path.exists():
        read_file(path, 65536)
    descriptor, temporary = tempfile.mkstemp(prefix=".shoal-new-", dir=path.parent)
    try:
        with os.fdopen(descriptor, "wb") as stream:
            os.fchmod(stream.fileno(), 0o600)
            stream.write(content)
            stream.flush()
            os.fsync(stream.fileno())
        refuse_links(path)
        os.replace(temporary, path)
    finally:
        if Path(temporary).exists():
            Path(temporary).unlink()


@contextmanager
def operation(data, name):
    import fcntl
    refuse_links(data)
    data.mkdir(mode=0o700, parents=True, exist_ok=True)
    identity = data.stat()
    if identity.st_uid != os.getuid() or identity.st_mode & 0o077:
        raise ValueError("ShoalSession storage must be private and owned by this user")
    descriptor = os.open(data / name, os.O_CREAT | os.O_RDWR | os.O_NOFOLLOW, 0o600)
    identity = os.fstat(descriptor)
    if not stat.S_ISREG(identity.st_mode) or identity.st_uid != os.getuid():
        os.close(descriptor)
        raise ValueError("Unexpected profile-operation lock")
    with os.fdopen(descriptor, "w") as stream:
        fcntl.flock(stream, fcntl.LOCK_EX | fcntl.LOCK_NB)
        yield


def configure(profile, autostart):
    if profile not in PROFILES or type(autostart) is not bool or profile == "desktop" and autostart:
        raise ValueError("Choose a supported profile and explicit startup preference")
    data, entry = roots()
    with operation(data, "settings.lock"):
        value = preferences(data)
        if entry_state(entry) == "externally-modified":
            raise ValueError("Existing startup entry was modified outside Shoal; its bytes were preserved")
        value.update(Profile=profile, AutoStart=autostart)
        encoded = (json.dumps(value, indent=2) + "\n").encode()
        if len(encoded) > MAXIMUM:
            raise ValueError("Expanded profile exceeds its supported size; existing bytes were kept")
        # The launcher checks both records. A partial save cannot enable startup
        # when either the preference or the owned desktop entry is disabled.
        publish(data / "session-v1.json", encoded)
        publish(entry, DESKTOP.format(hidden="false" if autostart else "true").encode())
    return value


def launch_arguments(profile, executable="/usr/bin/fishbowl"):
    if profile not in PROFILES:
        raise ValueError("Unknown session profile")
    return None if profile == "desktop" else [executable, "--living-room"]


def launch(profile, data, executable="/usr/bin/fishbowl"):
    arguments = launch_arguments(profile, executable)
    if arguments is None:
        return 0
    value = {"Version": 1, "Profile": profile, "StartedUtc": datetime.now(timezone.utc).isoformat(),
             "State": "starting", "ExitCode": None, "DesktopFallback": "existing-desktop-retained-no-restart-loop"}
    with operation(data, "startup.lock"):
        publish(data / "last-start-v1.json", (json.dumps(value, indent=2) + "\n").encode())
        try:
            # One fixed app invocation only. The profile never supplies an
            # executable/command. The optional Python parameter is used solely
            # by isolated generated integration tests, never read from settings.
            process = subprocess.Popen(arguments, stdin=subprocess.DEVNULL, stdout=subprocess.PIPE,
                                       stderr=subprocess.STDOUT, close_fds=True)
            output = bytearray()
            with process.stdout:
                while chunk := process.stdout.read(8192):
                    output.extend(chunk[:max(0, 65536 - len(output))])
            code = process.wait()
            value.update(State="exited" if code == 0 else "failed-desktop-retained", ExitCode=code)
            publish(data / "last-start.log", bytes(output))
        except OSError as error:
            value.update(State="unavailable-desktop-retained", Error=type(error).__name__)
            publish(data / "last-start.log", ("Startup I/O error: " + type(error).__name__ + "\n").encode())
            code = 1
        publish(data / "last-start-v1.json", (json.dumps(value, indent=2) + "\n").encode())
        return code


def status():
    data, entry = roots()
    return {"Version": 1, "Preferences": preferences(data), "StartupEntry": entry_state(entry),
            "Desktop": "Plasma remains available", "Pacman": "native-package-manager",
            "Hardware": "not-qualified; no power, driver or login changes"}


def graphical():
    import tkinter as tk
    from tkinter import messagebox, ttk
    observed = status()
    root = tk.Tk()
    root.title("Shoal desktop and gaming profiles")
    root.geometry("690x620")
    root.minsize(580, 520)
    viewport = ttk.Frame(root)
    viewport.pack(fill="both", expand=True)
    canvas = tk.Canvas(viewport, highlightthickness=0)
    scrollbar = ttk.Scrollbar(viewport, orient="vertical", command=canvas.yview)
    canvas.configure(yscrollcommand=scrollbar.set)
    scrollbar.pack(side="right", fill="y")
    canvas.pack(side="left", fill="both", expand=True)
    body = ttk.Frame(canvas, padding=20)
    body_window = canvas.create_window((0, 0), window=body, anchor="nw")
    body.bind("<Configure>", lambda _: canvas.configure(scrollregion=canvas.bbox("all")))
    def resize(event):
        canvas.itemconfigure(body_window, width=event.width)
        for child in body.winfo_children():
            if isinstance(child, ttk.Label):
                child.configure(wraplength=max(300, event.width - 45))
    canvas.bind("<Configure>", resize)
    root.bind("<Button-4>", lambda _: canvas.yview_scroll(-1, "units"))
    root.bind("<Button-5>", lambda _: canvas.yview_scroll(1, "units"))
    root.bind("<MouseWheel>", lambda event: canvas.yview_scroll(-int(event.delta / 120), "units"))
    root.bind("<Prior>", lambda _: canvas.yview_scroll(-1, "pages"))
    root.bind("<Next>", lambda _: canvas.yview_scroll(1, "pages"))
    def reveal_focus(event):
        widget = event.widget
        if widget == root or not str(widget).startswith(str(body) + "."):
            return
        y = widget.winfo_rooty() - body.winfo_rooty()
        top = canvas.canvasy(0)
        if y < top or y + widget.winfo_height() > top + canvas.winfo_height():
            canvas.yview_moveto(max(0, y - 20) / max(1, body.winfo_height()))
    root.bind_all("<FocusIn>", reveal_focus)
    ttk.Label(body, text="Your desktop, your startup", font=("Sans", 22, "bold")).pack(anchor="w")
    ttk.Label(body, text="Choose how FishBowl opens after normal desktop login. Plasma stays available; nothing replaces your login session.", wraplength=630).pack(anchor="w", pady=12)
    profile = tk.StringVar(value=observed["Preferences"]["Profile"])
    auto = tk.BooleanVar(value=observed["Preferences"]["AutoStart"])
    labels = {"desktop": "Desktop — normal Plasma desktop", "living-room": "Living Room — full-screen game library", "handheld": "Handheld — full-screen library and device setup checklist"}
    checkbox = ttk.Checkbutton(body, text="Open FishBowl after I log in", variable=auto)
    def selected():
        if profile.get() == "desktop":
            auto.set(False)
            checkbox.state(["disabled"])
        else:
            checkbox.state(["!disabled"])
    for key in PROFILES:
        ttk.Radiobutton(body, text=labels[key], variable=profile, value=key, command=selected).pack(anchor="w", pady=5)
    checkbox.pack(anchor="w", pady=12)
    selected()
    note = tk.StringVar(value="Startup entry: " + observed["StartupEntry"])
    ttk.Label(body, textvariable=note, wraplength=630).pack(anchor="w", pady=8)
    def save():
        try:
            configure(profile.get(), bool(auto.get()))
            note.set("Saved. This affects future logins; current apps were kept.")
        except (OSError, ValueError) as error:
            messagebox.showerror("Profile was not fully applied", str(error), parent=root)
    def open_mode():
        arguments = launch_arguments(profile.get())
        if arguments is None:
            root.destroy()
            return
        try:
            subprocess.Popen(arguments, close_fds=True)
        except OSError:
            messagebox.showerror("FishBowl unavailable", "The desktop remains available. Install FishBowl through the native package manager, then try again.", parent=root)
    ttk.Button(body, text="Apply for future logins", command=save).pack(fill="x", pady=4)
    for number, name in enumerate(PROFILES, 1):
        def choose(_, value=name):
            profile.set(value)
            selected()
            return "break"
        root.bind("<Control-Key-" + str(number) + ">", choose)
    root.bind("<Control-Return>", lambda _: (save(), "break")[1])
    ttk.Button(body, text="Open selected mode now", command=open_mode).pack(fill="x", pady=4)
    ttk.Label(body, text="Living Room: B/Escape returns to FishBowl; F11 toggles full screen. Arrow keys, Enter and mouse remain available without a controller.\nHandheld checklist: review display scale/rotation, touch keyboard, controller mapping, audio and suspend in desktop settings. Physical controllers, battery/power tuning and docking require device-specific qualification.", wraplength=630).pack(anchor="w", pady=12)
    def desktop_tool(arguments):
        try:
            subprocess.Popen(arguments, close_fds=True)
        except OSError:
            messagebox.showerror("Tool unavailable", "This desktop tool is not installed.", parent=root)
    ttk.Button(body, text="Open desktop device settings", command=lambda: desktop_tool(["/usr/bin/systemsettings"])).pack(fill="x", pady=3)
    ttk.Button(body, text="Open terminal for native pacman", command=lambda: desktop_tool(["/usr/bin/konsole"])).pack(fill="x", pady=3)
    ttk.Button(body, text="Continue to desktop", command=root.destroy).pack(anchor="e", pady=8)
    root.mainloop()


def main():
    if os.getuid() == 0:
        raise ValueError("Open Shoal profiles as your normal desktop user")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", nargs="?", default="gui", choices=("gui", "status", "set", "start", "launch"))
    parser.add_argument("--profile", choices=PROFILES)
    parser.add_argument("--autostart", action="store_true")
    arguments = parser.parse_args()
    if arguments.action not in ("set", "launch") and (arguments.profile is not None or arguments.autostart):
        parser.error("This action accepts no profile/startup operands")
    if arguments.action in ("set", "launch") and arguments.profile is None:
        parser.error("Select an explicit profile")
    if arguments.action == "launch" and arguments.autostart:
        parser.error("Launch does not change startup preferences")
    if arguments.action == "gui":
        graphical()
    elif arguments.action == "status":
        print(json.dumps(status(), indent=2))
    elif arguments.action == "set":
        print(json.dumps(configure(arguments.profile, arguments.autostart), indent=2))
    else:
        data, entry = roots()
        if arguments.action == "start":
            value = preferences(data)
            if not value["AutoStart"] or entry_state(entry) != "enabled":
                return 0
            profile = value["Profile"]
        else:
            profile = arguments.profile
        return launch(profile, data)
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except (OSError, ValueError, json.JSONDecodeError) as error:
        import sys
        print("Shoal profile action failed; desktop retained: " + str(error), file=sys.stderr)
        raise SystemExit(1)
