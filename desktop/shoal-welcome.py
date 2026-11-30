#!/usr/bin/python3
"""Shoal's unprivileged live-preview welcome. No shell commands or silent changes."""
import json
from pathlib import Path
import shutil
import subprocess
import tkinter as tk
from tkinter import messagebox, ttk


def run_program(parent, arguments):
    executable = shutil.which(arguments[0])
    if executable is None:
        messagebox.showerror("Unavailable", "This tool is not installed in this preview: " + arguments[0], parent=parent)
        return
    try:
        subprocess.Popen([executable, *arguments[1:]], close_fds=True)
    except OSError:
        messagebox.showerror("Could not open tool", "The desktop could not start this tool. Use the application menu to try again.", parent=parent)


def main():
    root = tk.Tk()
    root.title("Shoal Welcome")
    root.geometry("740x590")
    root.minsize(600, 500)
    root.configure(background="#102630")
    style = ttk.Style(root)
    style.theme_use("clam")
    style.configure("TFrame", background="#102630")
    style.configure("TLabel", background="#102630", foreground="#e6f4f6", font=("Sans", 11))
    style.configure("TButton", padding=10, font=("Sans", 11))
    body = ttk.Frame(root, padding=24)
    body.pack(fill="both", expand=True)
    ttk.Label(body, text="Shoal OS", font=("Sans", 26, "bold")).pack(anchor="w")
    ttk.Label(body, text="Your games. One current.").pack(anchor="w", pady=(3, 14))
    try:
        info = json.loads(Path("/etc/shoal-release").read_text(encoding="utf-8"))
        version = str(info.get("version", "unknown preview"))[:80]
    except (OSError, ValueError):
        version = "Preview metadata unavailable"
    ttk.Label(body, text=version).pack(anchor="w")
    ttk.Label(body, text="Development live preview. Hardware, installation and recovery are not yet qualified.", wraplength=660).pack(anchor="w", pady=(8, 16))
    tools = [
        ("Open FishBowl", ["fishbowl"]),
        ("Open FishBowl Living Room", ["fishbowl", "--living-room"]),
        ("Display, audio, network and input settings", ["systemsettings"]),
        ("Open files", ["dolphin"]),
        ("System information", ["kinfocenter"]),
    ]
    for label, command in tools:
        ttk.Button(body, text=label, command=lambda args=command: run_program(root, args)).pack(fill="x", pady=3)

    def update():
        if messagebox.askyesno("Review full system upgrade", "Open a terminal to run sudo pacman -Syu?\n\nYou will review packages and confirm in the terminal. This changes only this live environment and does not create a save backup or qualify rollback.", parent=root):
            run_program(root, ["konsole", "--hold", "-e", "sudo", "pacman", "-Syu"])

    ttk.Button(body, text="Review a full system upgrade…", command=update).pack(fill="x", pady=3)
    ttk.Label(body, text="Aquarium and the other Linux suite ports remain in development. This welcome app is not a replacement for their complete features. Close it to use the KDE desktop; no restart loop is enabled.", wraplength=660).pack(anchor="w", pady=(16, 10))
    ttk.Button(body, text="Continue to desktop", command=root.destroy).pack(anchor="e")
    root.mainloop()


if __name__ == "__main__":
    main()
