#!/usr/bin/env bash
# Run under xvfb-run on a disposable Linux source-check runner.
set -Eeuo pipefail
[[ $(uname -s) == Linux && -n ${DISPLAY:-} && -f src/Aquarium.Linux/bin/Release/net10.0/Aquarium.Linux.dll ]] || exit 1
mkdir -p reports/aquarium-ui
app_pid=
cleanup() {
    if [[ -n $app_pid ]] && kill -0 "$app_pid" 2>/dev/null; then
        kill "$app_pid" 2>/dev/null || true
        wait "$app_pid" 2>/dev/null || true
    fi
}
trap cleanup EXIT
export LIBGL_ALWAYS_SOFTWARE=1
dotnet src/Aquarium.Linux/bin/Release/net10.0/Aquarium.Linux.dll > reports/aquarium-ui/runtime.log 2>&1 &
app_pid=$!
windows=$(timeout 45s xdotool search --sync --onlyvisible --name '^Aquarium$')
window=${windows%%$'\n'*}
observed_pid=$(xdotool getwindowpid "$window")
[[ $observed_pid == "$app_pid" ]] || { echo 'Observed window is not the launched Aquarium process.'; exit 1; }
sleep 3
kill -0 "$app_pid"
import -window "$window" reports/aquarium-ui/home.png
colors=$(identify -format '%k' reports/aquarium-ui/home.png)
[[ $colors =~ ^[0-9]+$ && $colors -gt 16 ]] || { echo 'The captured window did not show a rendered interface.'; exit 1; }
printf 'Native Linux Aquarium window rendered under Xvfb (%s distinct colors).\n' "$colors" | tee reports/aquarium-ui/result.txt
printf 'This checks launch/render dependencies, not controller, accessibility, installation, real-display or package-manager acceptance.\n' >> reports/aquarium-ui/result.txt
