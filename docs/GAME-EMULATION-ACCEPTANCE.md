# Original game emulation acceptance

The `game-emulation-acceptance.yml` workflow runs for same-repository PR changes to its harness, or by manual dispatch. [Run 48626338130](https://github.com/KailanBess/Shoal/actions/runs/48626338130) passed at source `04991f8b0ffb27bbe41686d1e334a3c85b27bbce`. Its artifact digest, structured result and three real emulator frames were independently reviewed; see the [bounded acceptance receipt](evidence/original-game-save-review.json).
It uses Ubuntu's authenticated distro mGBA package, the FishBowl source commit
verified against `config/preview.json`, and the shipped Shoal corner overlay.
No app source in the independent FishBowl repository is changed.

`generate-game-counter.py` generates an original 32 KiB Game Boy program with
MBC1 battery SRAM. Its otherwise blank logo region contains only the four-byte format-detection marker needed by mGBA. It includes no commercial game, complete console logo, BIOS, keys,
art or external game code. The emulator's BIOS is disabled. Synthetic X11 A/B
input writes distinct SRAM bytes. Clean exit, a second real emulator launch,
product snapshot capture, rejection while an emulator is open, full-file hash
restoration, a retained pre-restore backup and reopening the restored SRAM
are asserted. XDG locations and explicit product library/save paths are
disposable; the runner's HOME remains unchanged. Stable emulator window frames
after A, B and restored reopening are retained as synthetic CI screenshots.
The blank byte probe does not test commercial gameplay or rendering. A dedicated
`result.json` contains structured pass evidence; general process output goes to
`harness.log`, and the runner parses the result and asserts the final status.

The harness calls the real product `GamePlay.Prepare` and `SaveHistory` APIs.
It hosts the planned process itself. This does **not** test the FishBowl
MainWindow/LivingRoom launch button, focus restoration, save dialog, physical
controller, audio, installed Shoal or arbitrary game compatibility. Keep the
broader checklist gate open. mGBA retains its separate upstream license.

Primary emulator references: [upstream README and default keys](https://github.com/mgba-emu/mgba/blob/master/README.md)
and [upstream command-line manual](https://github.com/mgba-emu/mgba/blob/master/doc/mgba-qt.6).
The workflow records the actual distro package versions and generated ROM hash;
apt packages remain moving inputs, so this is not a reproducible package claim.
