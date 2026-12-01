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
    outer = ttk.Frame(root)
    outer.pack(fill="both", expand=True)
    canvas = tk.Canvas(outer, background="#102630", highlightthickness=0)
    scrollbar = ttk.Scrollbar(outer, orient="vertical", command=canvas.yview)
    scrollbar.pack(side="right", fill="y")
    canvas.pack(side="left", fill="both", expand=True)
    canvas.configure(yscrollcommand=scrollbar.set)
    body = ttk.Frame(canvas, padding=24)
    body_window = canvas.create_window((0, 0), window=body, anchor="nw")
    body.bind("<Configure>", lambda _: canvas.configure(scrollregion=canvas.bbox("all")))

    def resize(event):
        canvas.itemconfigure(body_window, width=event.width)
        for child in body.winfo_children():
            if isinstance(child, ttk.Label):
                child.configure(wraplength=max(240, event.width - 48))

    def reveal_focus(event):
        if event.widget not in body.winfo_children():
            return
        y = event.widget.winfo_rooty() - body.winfo_rooty()
        top = canvas.canvasy(0)
        if y < top or y + event.widget.winfo_height() > top + canvas.winfo_height():
            canvas.yview_moveto(max(0, y - 20) / max(1, body.winfo_height()))

    canvas.bind("<Configure>", resize)
    root.bind_all("<FocusIn>", reveal_focus)
    root.bind("<Button-4>", lambda _: canvas.yview_scroll(-1, "units"))
    root.bind("<Button-5>", lambda _: canvas.yview_scroll(1, "units"))
    root.bind("<MouseWheel>", lambda event: canvas.yview_scroll(-int(event.delta / 120), "units"))
    root.bind("<Prior>", lambda _: canvas.yview_scroll(-1, "pages"))
    root.bind("<Next>", lambda _: canvas.yview_scroll(1, "pages"))
    ttk.Label(body, text="Shoal OS", font=("Sans", 26, "bold")).pack(anchor="w")
    ttk.Label(body, text="Your games. One current.").pack(anchor="w", pady=(3, 14))
    try:
        info = json.loads(Path("/etc/shoal-release").read_text(encoding="utf-8"))
        version = str(info.get("version", "unknown preview"))[:80]
    except (OSError, ValueError):
        version = "Preview metadata unavailable"
    ttk.Label(body, text=version).pack(anchor="w")
    live_session = Path("/run/archiso/bootmnt").exists()
    session_text = "Development live preview. Hardware and installation acceptance remain separate." if live_session else "Development installed environment. Hardware and update/recovery acceptance remain separate."
    ttk.Label(body, text=session_text, wraplength=660).pack(anchor="w", pady=(8, 16))
    tools = [
        ("Open Aquarium", ["aquarium"]),
        ("Open FishBowl", ["fishbowl"]),
        ("Open FishNet", ["fishnet"]),
        ("Open FishBowl Living Room", ["fishbowl", "--living-room"]),
        ("Desktop, living-room and handheld startup profiles", ["shoal-session", "gui"]),
        ("Open FishTank", ["fishtank"]),
        ("Open File Organizer", ["fileorganizer"]),
        ("Open Device Inventory", ["deviceinventory"]),
        ("Open Workspace Launcher", ["workspacelauncher"]),
        ("Display, audio, network and input settings", ["systemsettings"]),
        ("Open files", ["dolphin"]),
        ("System information", ["kinfocenter"]),
        ("Open terminal for native pacman", ["konsole"]),
    ]
    for label, command in tools:
        ttk.Button(body, text=label, command=lambda args=command: run_program(root, args)).pack(fill="x", pady=3)
    ttk.Label(body, text="Pacman is the native command-line package manager: pacman -Ss searches repositories; pacman -Qi reviews an installed package; sudo pacman -Syu performs a full system upgrade. The optional shoal-system wrapper adds an installed-system checkpoint before the same native transaction.", wraplength=660).pack(anchor="w", pady=(8, 8))
    if live_session:
        ttk.Button(body, text="Open the offline Shoal installer…", command=lambda: run_program(root, ["shoal-installer"])).pack(fill="x", pady=3)

    def update():
        explanation = "Open a terminal to review a full upgrade of this live session? This does not create a save backup or qualify installed-system recovery." if live_session else "Open a terminal to prepare a system checkpoint and review a full upgrade? The checkpoint requires installed Btrfs with separate /boot and /home. User saves require their own backup; no automatic rollback or reboot follows."
        if messagebox.askyesno("Review full system upgrade", explanation, parent=root):
            arguments = ["sudo", "pacman", "-Syu"] if live_session else ["sudo", "shoal-system", "upgrade"]
            run_program(root, ["konsole", "--hold", "-e", *arguments])

    ttk.Button(body, text="Review a full system upgrade…", command=update).pack(fill="x", pady=3)
    ttk.Label(body, text="Linux capabilities and remaining acceptance gates are recorded separately from Windows. Close this welcome app to use the KDE desktop; no restart loop is enabled.", wraplength=660).pack(anchor="w", pady=(16, 10))
    ttk.Button(body, text="Continue to desktop", command=root.destroy).pack(anchor="e")
    root.mainloop()


if __name__ == "__main__":
    main()
