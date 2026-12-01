# Retained public signing fixture

The unchanged CachyOS `cachyos-keyring 20240331-1` package and detached signature
are retained only as networkless signature-verification inputs. Tests load them
through a private libalpm database without installing them. They contain public
vendor keys, not machine-local private keys. `signed-input.json` records exact
bytes, SHA-256, signer fingerprint and the original builder repository record.

The package and exact upstream recipe declare **GPL-3.0-or-later**. Preserve that
license and upstream authorship; this fixture does not choose a license for
Shoal's own code. The GPL version 3 text is attached as `GPL-3.0.txt`.

Complete corresponding package sources are retained unchanged under `source/`:
the recipe, `.SRCINFO`, install script and all three public keyring inputs.
They come from [the exact upstream directory](https://github.com/CachyOS/CachyOS-PKGBUILDS/tree/bb5e46a2c4ebf0dc0f1c92a84b603bc71529f3a1/cachyos-keyring).
The package's `.BUILDINFO` recipe SHA-256 matches the retained `PKGBUILD`:
`0d3c2ecf1ec8179f79ed585ed220b1ed98007fd75f7648e3f6f9d836229593e9`.
Its installed public inputs and install script were independently compared
byte-for-byte with that source revision. No upstream script was executed to
collect this source. The license text is the unmodified GNU GPLv3 text retained
in [GCC's COPYING3](https://github.com/gcc-mirror/gcc/blob/master/COPYING3).
