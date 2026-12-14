# Installer runtime ABI repair

The December 14 development image with SHA-256 `5c5d8871db2a5605e90a7e40698e36ac53490061982dc32e4f98d9fef1bbc271` is disqualified for installation. The actual installer exits because the vendor binary needs `libkpmcore.so.13`, while the image has kpmcore 26.12.0. Passing controlled installation or diskless boot checks does not qualify the failed wizard.

The proposed repair rebuilds the pinned CachyOS installer source against current signed distribution dependencies. Source pin, recipe reference and honest upstream CMake version are recorded in `config/calamares-runtime.json`; source version 3.4.1 differs from the vendor package's 3.4.2 metadata. No ABI alias or signature-policy bypass is used. All nine audited installer configuration inputs must retain their recorded hashes.

The standalone disposable build checks every installed native installer module with the loader and invokes only the version option. Its reports and full pinned upstream source archive are retained with the package. Upstream license terms remain applicable; the owner's MIT permission covers Shoal integration only. This does not close the broader distribution source/license review.

Until compilation, loader checks, integration into a replacement image and actual wizard/install acceptance pass, the repair remains unqualified and the existing public release remains unchanged.
