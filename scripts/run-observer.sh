#!/usr/bin/env bash
# Select only an already exposed KVM device on a disposable Linux runner.
set -Eeuo pipefail
[[ $(id -u) != 0 ]] || { echo 'Run the observer as an unprivileged disposable-runner account.'; exit 1; }
observer=(/usr/bin/python3)
if [[ -r /dev/kvm && -w /dev/kvm ]]; then
    echo 'KVM already accessible to the runner identity.'
elif [[ -c /dev/kvm ]] && command -v setpriv >/dev/null && group_record=$(getent group kvm); then
    IFS=: read -r group_name group_password kvm_gid group_members <<< "$group_record"
    [[ $kvm_gid =~ ^[0-9]+$ ]] || exit 1
    runner_uid=$(id -u)
    runner_gid=$(id -g)
    runner_groups=$(id -G)
    candidate=(sudo -n setpriv --reuid="$runner_uid" --regid="$runner_gid"
        --groups="${runner_groups// /,},$kvm_gid" --no-new-privs /usr/bin/python3)
    if "${candidate[@]}" -c 'import os; assert os.getuid() != 0; assert os.access("/dev/kvm", os.R_OK | os.W_OK); print("Verified unprivileged observer with process-scoped KVM group")'; then
        observer=("${candidate[@]}")
    else
        echo 'Process-scoped KVM unavailable; retaining unprivileged software emulation.'
    fi
else
    echo 'KVM unavailable; using unprivileged software emulation.'
fi
if [[ ${1:-} == --check && $# == 1 ]]; then
    exit 0
fi
script=scripts/observe-vm.py
if [[ ${1:-} == --installed ]]; then
    script=scripts/observe-installed.py
    shift
fi
if [[ ${1:-} == --calamares ]]; then
    script=scripts/observe-calamares.py
    shift
fi
exec "${observer[@]}" "$script" "$@"
