# Custom-PC qualification

The first physical target is a custom x86-64 PC. The requested behavior is a lightweight baseline with useful scaling on stronger hardware. Physical handhelds are unavailable and their qualification is deferred. No existing host disk or installation is changed by these tests.

## Measured and planned configurations

| Configuration | Evidence | Status |
| --- | --- | --- |
| Q35/KVM, 2 virtual CPUs, 8 GiB RAM, virtio graphics, UEFI, private 40 GiB disk | Preview.3 actual Calamares, installed app/data/trust, and online pacman receipts | Measured VM scenarios; no physical GPU/input qualification |
| Q35/KVM, 2 virtual CPUs, 4 GiB RAM, virtio graphics, diskless/networkless | Opt-in `shoal-pc-resource-lab` workflow | Pending actual run and frame review; target, not a declared minimum |
| Q35/KVM, 4 virtual CPUs, 8 GiB RAM, virtio graphics, diskless/networkless | Same resource workflow, independent job | Pending actual run and frame review; no gaming-performance claim |
| Owner's custom PC: Ryzen 7 3800X, RTX 3060, approximately 16 GiB RAM | Read-only Windows hardware observations, 2026-12-03; no serial numbers collected | Planned Linux test target; Shoal has not booted on this hardware |
| Physical handhelds | No test device available | Deferred; no compatibility claim |

The resource workflow reuses the exact preview.3 image, changes only QEMU CPU/RAM allocation, attempts all seven native app windows, captures memory/boot observations, and retains the real frames for review. A successful workflow by itself is not proof of usable app bodies, startup speed, minimum hardware, graphics acceleration or game frame rates.

[CachyOS's preparation guide](https://wiki.cachyos.org/installation/installation_prepare/) describes requirements for its upstream distribution. Those figures are context, not measured requirements for Shoal's different seven-app image. Optimized CPU repositories must match the actual processor; stronger-hardware performance cannot be inferred from a package name or VM allocation.

## Physical acceptance still required

For each named PC, record the exact released image/hash, firmware/boot mode, CPU feature support, memory, GPU and observed Linux driver. Check live desktop and installation only on explicitly selected disposable media, seven apps, audio, wired/wireless networking, display scaling, keyboard/mouse, optional controller, storage, repeated cold boot and suspend/resume. Preserve user data and existing OS installations. Installation or partition changes require their own explicit target selection.

Collect actual idle memory, app-launch time and a fixed reproducible workload before tuning. Compare the same workloads across baseline and stronger systems; report failures and resource limits. Do not change clocks, voltages, power limits, firmware keys or security settings automatically. Secure Boot, encryption and physical NVIDIA/AMD/Intel rendering each need their own measured evidence.
