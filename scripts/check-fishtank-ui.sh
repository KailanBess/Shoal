#!/usr/bin/env bash
set -Eeuo pipefail
[[ $(uname -s) == Linux && $(id -u) != 0 && -n ${DISPLAY:-} ]] || exit 1
mkdir -p reports/fishtank-ui
fixture=$(mktemp -d -t fishtank-ui-XXXXXXXX)
app_pid=
cleanup() {
  if [[ -n $app_pid ]]; then kill "$app_pid" 2>/dev/null || true; wait "$app_pid" 2>/dev/null || true; fi
  [[ $fixture == /tmp/fishtank-ui-* && -d $fixture && ! -L $fixture ]] && rm -rf -- "$fixture"
}
trap cleanup EXIT
export XDG_DATA_HOME="$fixture/data" LIBGL_ALWAYS_SOFTWARE=1
dotnet run --project tests/FishTank.Linux.Checks -c Release -- --ui-fixture "$fixture"
dotnet src/FishTank.Linux/bin/Release/net10.0/FishTank.Linux.dll --recovery "$fixture/record.ftrecovery" > reports/fishtank-ui/runtime.log 2>&1 &
app_pid=$!
windows=$(timeout 45s xdotool search --sync --onlyvisible --name '^FishTank$')
window=${windows%%$'\n'*}
[[ $window =~ ^[0-9]+$ && $window == "$windows" ]] || exit 1
pid=$(xdotool getwindowpid "$window" 2>/dev/null || true)
[[ -z $pid || $pid == "$app_pid" ]] || exit 1
sleep 2
xdotool type --clearmodifiers --delay 5 'Incorrect generated fixture passphrase'
xdotool key --window "$window" ctrl+shift+v
sleep 2
import -window "$window" reports/fishtank-ui/recovery-refused.png
xdotool key --window "$window" alt+4
sleep 1
xdotool type --clearmodifiers --delay 5 'Generated isolated fixture passphrase 2026'
xdotool key --window "$window" ctrl+shift+v
sleep 2
import -window "$window" reports/fishtank-ui/recovery-verified.png
for number in 1 2 3 4 5 6; do
  xdotool key --window "$window" "alt+$number"
  sleep 1
  if [[ $number == 1 ]]; then xdotool key --window "$window" ctrl+r; sleep 3; fi
  kill -0 "$app_pid"
  import -window "$window" "reports/fishtank-ui/page-$number.png"
  colors=$(identify -format '%k' "reports/fishtank-ui/page-$number.png")
  [[ $colors =~ ^[0-9]+$ && $colors -gt 16 ]] || exit 1
done
xdotool key --window "$window" alt+4
xdotool windowsize "$window" 680 520
sleep 1
import -window "$window" reports/fishtank-ui/recovery-compact.png
xdotool mousemove --window "$window" 600 350 click --repeat 20 --delay 25 5
sleep 1
import -window "$window" reports/fishtank-ui/recovery-compact-bottom.png
printf 'Actual unprivileged native window, six routes, wrong/correct passphrase action attempts and compact scrolling. Images require review; generated data only.\n' > reports/fishtank-ui/scope.txt
