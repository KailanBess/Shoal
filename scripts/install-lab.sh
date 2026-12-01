#!/usr/bin/env bash
# Destructive ONLY inside the explicit disposable QEMU installation fixture.
# This is not a general-purpose installer and refuses physical/ordinary disks.
set -Eeuo pipefail
exec > >(tee /dev/ttyS0) 2>&1
trap 'echo "SHOAL_LAB_INSTALL_FAILED line=$LINENO"' ERR
[[ $EUID == 0 && $# == 0 && -d /sys/firmware/efi ]] || exit 1
[[ $(cat /sys/class/dmi/id/product_name) == *Q35* ]] || { echo 'Expected QEMU Q35'; exit 1; }
[[ $(cat /sys/block/vda/serial) == SHOAL_LAB_ONLY ]] || { echo 'Not the disposable fixture disk'; exit 1; }
[[ -b /dev/vda && ! -e /dev/vda1 && $(blockdev --getsize64 /dev/vda) == 34359738368 ]] || exit 1
[[ -r /mnt/shoal-fixture/install-lab.sh && -r /mnt/shoal-fixture/installed-lab-phase.sh ]] || exit 1
[[ $(findmnt -n -o FSTYPE /mnt/shoal-fixture) == 9p ]] || exit 1
[[ $(findmnt -n -o OPTIONS /mnt/shoal-fixture) == *ro* ]] || exit 1
source_image=/run/archiso/bootmnt/arch/x86_64/airootfs.sfs
source_kernel=/run/archiso/bootmnt/arch/boot/x86_64/vmlinuz-linux-cachyos
[[ -s $source_image && -s $source_kernel && -r /etc/shoal-release ]] || exit 1
[[ $(lsblk -nr -o TYPE /dev/vda | wc -l) == 1 ]] || exit 1
[[ -z $(lsblk -nr -o MOUNTPOINTS /dev/vda | tr -d '[:space:]') ]] || exit 1
[[ -z $(wipefs --noheadings --output TYPE /dev/vda) ]] || exit 1
echo SHOAL_LAB_INSTALL_BEGIN
printf 'label: gpt\nsize=1GiB,type=U\ntype=L\n' | sfdisk /dev/vda
udevadm settle
mkfs.fat -F32 -n SHOALLABEFI /dev/vda1
mkfs.btrfs -L SHOAL_LAB_ROOT /dev/vda2
mkdir /mnt/shoal-target
mount /dev/vda2 /mnt/shoal-target
btrfs subvolume create /mnt/shoal-target/@
btrfs subvolume create /mnt/shoal-target/@home
umount /mnt/shoal-target
mount -o subvol=@,compress=zstd /dev/vda2 /mnt/shoal-target
target=/mnt/shoal-target
unsquashfs -f -d "$target" "$source_image"
mount -o subvol=@home,compress=zstd /dev/vda2 "$target/home"
mkdir -p "$target/boot"
mount /dev/vda1 "$target/boot"
install -m644 "$source_kernel" "$target/boot/vmlinuz-linux-cachyos"
# Remove live-only state. These exact paths are inside the freshly formatted guest.
rm -f "$target/etc/mkinitcpio.conf.d/archiso.conf" "$target/etc/mkinitcpio.d/linux.preset"
rm -f "$target/etc/systemd/system/etc-pacman.d-gnupg.mount" "$target/etc/systemd/system/systemd-time-wait-sync.service.d/override.conf"
rm -f "$target/etc/systemd/system/systemd-gpt-auto-generator" "$target/etc/systemd/system-generators/systemd-gpt-auto-generator"
rm -f "$target/etc/systemd/system/multi-user.target.wants/pacman-init.service" "$target/etc/systemd/system/multi-user.target.wants/livecd-talk.service"
rm -f "$target/etc/systemd/system/sound.target.wants/livecd-alsa-unmuter.service"
rm -f "$target/etc/systemd/system/getty@tty1.service.d/autologin.conf"
rm -f "$target/etc/systemd/journald.conf.d/volatile-storage.conf" "$target/etc/sudoers.d/g_wheel"
rm -f "$target/etc/machine-id" "$target/var/lib/dbus/machine-id"
touch "$target/etc/machine-id"
printf 'shoal-install-lab\n' > "$target/etc/hostname"
printf 'LANG=en_US.UTF-8\n' > "$target/etc/locale.conf"
printf 'en_US.UTF-8 UTF-8\n' > "$target/etc/locale.gen"
printf 'HOOKS=(base systemd autodetect microcode modconf kms keyboard sd-vconsole block filesystems fsck)\nMODULES=(virtio_pci virtio_blk btrfs)\n' > "$target/etc/mkinitcpio.conf"
# Drop inherited drop-ins too: the installed initramfs must have no live-ISO hooks.
for file in "$target"/etc/mkinitcpio.conf.d/*.conf; do
  [[ -e $file ]] || continue
  if grep -Eq 'archiso|cowspace|archisobasedir' "$file"; then mv "$file" "$file.shoal-live-disabled"; fi
done
cat > "$target/etc/mkinitcpio.d/linux-cachyos.preset" <<'EOF'
ALL_config="/etc/mkinitcpio.conf"
ALL_kver="/boot/vmlinuz-linux-cachyos"
PRESETS=('default')
default_image="/boot/initramfs-linux-cachyos.img"
EOF
genfstab -U "$target" | awk '$2 == "/" { $4="rw,relatime,compress=zstd" } { print }' > "$target/etc/fstab"
arch-chroot "$target" /usr/bin/locale-gen
arch-chroot "$target" /usr/bin/usermod -L root
arch-chroot "$target" /usr/bin/userdel --force liveuser
mkdir -p "$target/etc/skel/.config/autostart"
printf '[Desktop Entry]\nType=Application\nName=CachyOS Hello\nHidden=true\n' > "$target/etc/skel/.config/autostart/cachyos-hello.desktop"
arch-chroot "$target" /usr/bin/useradd -m -u 1000 -G wheel -s /bin/bash shoal
printf '%%wheel ALL=(ALL:ALL) ALL\n' > "$target/etc/sudoers.d/10-shoal-wheel"
chmod 440 "$target/etc/sudoers.d/10-shoal-wheel"
arch-chroot "$target" /usr/bin/visudo --check
# Public throwaway lab account only. Never reused as a production/default password.
printf 'shoal:shoal-lab-only\n' | arch-chroot "$target" /usr/bin/chpasswd
printf '[Autologin]\nUser=shoal\nSession=plasma.desktop\nRelogin=false\n' > "$target/etc/plasmalogin.conf"
printf '[Autologin]\nUser=shoal\nSession=plasma.desktop\nRelogin=false\n' > "$target/etc/plasmalogin.conf.d/autologin.conf"
arch-chroot "$target" /usr/bin/mkinitcpio -p linux-cachyos
arch-chroot "$target" /usr/bin/bootctl --esp-path=/boot --no-variables install
root_uuid=$(blkid -s UUID -o value /dev/vda2)
mkdir -p "$target/boot/loader/entries"
printf 'default shoal.conf\ntimeout 3\n' > "$target/boot/loader/loader.conf"
for entry in shoal shoal-recovery; do
  subvolume=@
  [[ $entry == shoal ]] || subvolume=@recovery
  printf 'title Shoal installation lab %s\nlinux /vmlinuz-linux-cachyos\ninitrd /initramfs-linux-cachyos.img\noptions root=UUID=%s rootflags=subvol=%s rw console=tty0 console=ttyS0,115200\n' "$entry" "$root_uuid" "$subvolume" > "$target/boot/loader/entries/$entry.conf"
done
install -Dm755 /mnt/shoal-fixture/installed-lab-phase.sh "$target/usr/local/lib/shoal-installed-lab-phase"
if [[ -e $target/usr/bin/shoal-system ]]; then
  cmp /mnt/shoal-fixture/shoal-system.py "$target/usr/bin/shoal-system"
else
  # Preview.2 predates this helper: its source is explicit fixture injection.
  # A future packaged helper must match the exact built image, never be replaced.
  install -Dm755 /mnt/shoal-fixture/shoal-system.py "$target/usr/bin/shoal-system"
fi
cat > "$target/etc/systemd/system/shoal-installed-lab.service" <<'EOF'
[Unit]
Description=Disposable Shoal installation acceptance fixture
After=local-fs.target display-manager.service
ConditionPathExists=/home/shoal-lab-phase
[Service]
Type=oneshot
ExecStart=/usr/local/lib/shoal-installed-lab-phase
StandardOutput=journal+console
StandardError=journal+console
TimeoutStartSec=900
[Install]
WantedBy=multi-user.target
EOF
ln -s ../shoal-installed-lab.service "$target/etc/systemd/system/multi-user.target.wants/shoal-installed-lab.service"
printf 'installed\n' > "$target/etc/shoal-lab-marker"
printf 'first\n' > "$target/home/shoal-lab-phase"
install -d -m 700 -o 1000 -g 1000 "$target/home/shoal/.local" "$target/home/shoal/.local/share" "$target/home/shoal/.local/share/shoal-lab"
arch-chroot "$target" /usr/bin/runuser -u shoal -- /usr/bin/test -w /home/shoal/.local/share
arch-chroot "$target" /usr/bin/runuser -u shoal -- /usr/bin/mkdir /home/shoal/.local/share/shoal-write-probe
arch-chroot "$target" /usr/bin/runuser -u shoal -- /usr/bin/rmdir /home/shoal/.local/share/shoal-write-probe
install -Dm755 /mnt/shoal-fixture/lab-app-launch.py "$target/usr/local/bin/shoal-lab-open"
printf 'persistent-user-data\n' > "$target/home/shoal/.local/share/shoal-lab/save.txt"
chown 1000:1000 "$target/home/shoal/.local/share/shoal-lab/save.txt"
if arch-chroot "$target" /usr/bin/pacman --config /etc/aquarium/pacman-query.conf --query deviceinventory-shoal >/dev/null 2>&1; then
  install -d -o 1000 -g 1000 "$target/home/shoal/.local/share/AquariumDeviceInventory"
  printf '{"Version":1,"Records":[{"Name":"Generated installation fixture","Serial":"LAB-ONLY","Receipt":"","Warranty":null,"Maintenance":null}]}\n' > "$target/home/shoal/.local/share/AquariumDeviceInventory/inventory-v1.json"
  chown 1000:1000 "$target/home/shoal/.local/share/AquariumDeviceInventory/inventory-v1.json"
fi
# Generated, lawful package-manager fixture; no network/download or third-party payload.
mkdir "$target/home/shoal-lab-repository"
for version in 1 2; do
  fixture_root=$(mktemp -d /run/shoal-package.XXXXXX)
  mkdir -p "$fixture_root/usr/share/shoal-lab"
  printf '%s\n' "$version" > "$fixture_root/usr/share/shoal-lab/package-version"
  printf 'pkgname = shoal-lab-fixture\npkgbase = shoal-lab-fixture\npkgver = %s.0-1\npkgdesc = Generated disposable acceptance fixture\nurl = https://github.com/KailanBess/Shoal\nbuilddate = 1700000000\npackager = Shoal installation laboratory\nsize = 2\narch = any\nlicense = CC0-1.0\n' "$version" > "$fixture_root/.PKGINFO"
  bsdtar -cf "$target/home/shoal-lab-repository/fixture-$version.pkg.tar" -C "$fixture_root" .PKGINFO usr
done
arch-chroot "$target" /usr/bin/pacman --upgrade --noconfirm /home/shoal-lab-repository/fixture-1.pkg.tar
arch-chroot "$target" /usr/bin/pacman --config /etc/aquarium/pacman-query.conf --color never --query aquarium-shoal fishbowl-shoal
sync
umount -R "$target"
echo SHOAL_LAB_INSTALL_READY
systemctl poweroff
