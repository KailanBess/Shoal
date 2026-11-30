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
before=$(xdotool search --onlyvisible --name '^Aquarium$' 2>/dev/null || true)
[[ -z $before ]] || { echo 'The test display already has an Aquarium window.'; exit 1; }
dotnet src/Aquarium.Linux/bin/Release/net10.0/Aquarium.Linux.dll > reports/aquarium-ui/runtime.log 2>&1 &
app_pid=$!
windows=$(timeout 45s xdotool search --sync --onlyvisible --name '^Aquarium$')
window=${windows%%$'\n'*}
[[ $windows == "$window" && $window =~ ^[0-9]+$ ]] || { echo 'Expected exactly one newly visible Aquarium window.'; exit 1; }
observed_pid=$(xdotool getwindowpid "$window" 2>/dev/null || true)
if [[ -n $observed_pid && $observed_pid != "$app_pid" ]]; then echo 'Observed window has a different process owner.'; exit 1; fi
sleep 3
kill -0 "$app_pid"
import -window "$window" reports/aquarium-ui/home.png
colors=$(identify -format '%k' reports/aquarium-ui/home.png)
[[ $colors =~ ^[0-9]+$ && $colors -gt 16 ]] || { echo 'The captured window did not show a rendered interface.'; exit 1; }
# Some Avalonia/X11 combinations omit _NET_WM_PID. Check ownership through
# lifecycle correlation as well: the fresh server had no matching window and
# this exact window must disappear when only the launched process is stopped.
kill "$app_pid"
wait "$app_pid" 2>/dev/null || true
app_pid=
gone=no
for _ in {1..30}; do
    if ! xdotool getwindowname "$window" >/dev/null 2>&1; then gone=yes; break; fi
    sleep 0.1
done
[[ $gone == yes ]] || { echo 'The observed window survived the launched process shutdown.'; exit 1; }
printf 'Native Linux Aquarium window rendered under Xvfb (%s distinct colors).\n' "$colors" | tee reports/aquarium-ui/result.txt
printf 'Window ownership was checked against the fresh-display baseline and launched-process lifetime; optional X11 PID metadata: %s.\n' "${observed_pid:-not-advertised}" >> reports/aquarium-ui/result.txt
printf 'This checks launch/render dependencies, not controller, accessibility, installation, real-display or package-manager acceptance.\n' >> reports/aquarium-ui/result.txt
