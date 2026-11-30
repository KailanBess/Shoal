# Aquarium Linux: first native subset

Windows reference: `KailanBess/Aquarium` at `036ab36a5b595563b348117bc457c0d6f304fd1e` (0.15.0). This work stays in Shoal and does not change the Windows application. Existing Aquarium name, icon, dark aquatic palette, sidebar/card layout and app identities are retained. Avalonia is the Linux-capable UI adapter; it is already used by FishBowl Linux.

This is an initial native subset, not feature parity or a finished Linux edition. Its functionality must be built and observed in the live preview before acceptance. No Windows profile is imported or overwritten.

| Existing capability | Linux implementation in this increment | State / acceptance still required |
| --- | --- | --- |
| Home and suite app cards | Native sidebar/cards with actual pacman observations and fixed Linux launch routes | Source implementation; compile/tests and live GUI acceptance required |
| Installed library | Show only suite packages actually observed as installed; missing/unavailable/unsupported observations remain distinct | Parser/refusal tests plus live package-query acceptance required |
| Updates | Explicit checkupdates review; system updates delegated to an interactive `pacman -Syu` terminal | No ZIP replacement, automatic update, rollback or reboot-readiness claim; live acceptance required |
| Settings | Launch existing KDE settings and system information; explain package/update ownership | No forced changes to existing app themes/settings |
| Store, public release installation, downloads, offline packages and pins | Requires Linux package/repository policy and platform adapter | Planned; Windows release ZIP installer is not reused |
| Package repair, rollback, encrypted record backups/restore and support export | Requires Linux record boundaries, authentication and recovery design | Planned; no Windows-account-protected secrets are migrated |
| Appearance Apply/Undo, family themes, local activity and optional tools | Requires compatible Linux settings implementation and preservation tests | Planned; this subset writes no app profile |

Other suite editions remain explicitly absent unless their package is actually installed. An app entry or a launch button is not a claim that its port exists. FishBowl remains an independent package/process; Aquarium is not required to keep it running.

Package status commands use a fixed executable and argument arrays, bounded output/time and fixed package identifiers. They run as the desktop user. A query failure does not become “not installed”; an update failure does not become “up to date”. Only the existing terminal/pacman authorization path performs a requested full upgrade.

The shared process/parser layer is separate from Avalonia. Tests cover malformed/oversized observations, missing-vs-failed package queries and the documented [checkupdates exit codes](https://man.archlinux.org/man/checkupdates.8.en). GUI/controller/screen-reader, mixed-DPI and installed-system persistence checks remain separate.

Source CI also launches the actual Linux Avalonia build under Xvfb, verifies the visible window belongs to the launched process, captures its rendered Home screen and retains the runtime log. This surfaces native library/display failures before ISO testing. It is a launch/render smoke check, not a real-display, controller, screen-reader, pacman-on-CachyOS or installation pass.

The Aquarium icon is retained from the exact Windows reference above. Its owner/dependency redistribution review remains part of Shoal's existing release gate; this source increment does not select a new license for the original apps.
