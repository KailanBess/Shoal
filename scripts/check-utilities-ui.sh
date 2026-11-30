#!/usr/bin/env bash
set -Eeuo pipefail
[[ $(uname -s) == Linux && -n ${DISPLAY:-} ]] || exit 1
mkdir -p reports/utilities-ui
fixture=$(mktemp -d -t shoal-utility-ui.XXXXXXXX)
app_pid=
cleanup() {
  if [[ -n $app_pid ]]; then kill "$app_pid" 2>/dev/null || true; wait "$app_pid" 2>/dev/null || true; fi
  [[ $fixture == /tmp/shoal-utility-ui.* && -d $fixture ]] && rm -rf -- "$fixture"
}
trap cleanup EXIT
export XDG_DATA_HOME="$fixture/data" LIBGL_ALWAYS_SOFTWARE=1
for mode in inventory workspaces organizer; do
  case "$mode" in inventory) title='Device Inventory';; workspaces) title='Workspace Launcher';; organizer) title='File Organizer';; esac
  before=$(xdotool search --onlyvisible --name "^$title$" 2>/dev/null || true)
  [[ -z $before ]] || exit 1
  dotnet src/Shoal.Utilities/bin/Release/net10.0/Shoal.Utilities.dll "$mode" > "reports/utilities-ui/$mode.log" 2>&1 &
  app_pid=$!
  windows=$(timeout 45s xdotool search --sync --onlyvisible --name "^$title$")
  window=${windows%%$'\n'*}
  [[ $window =~ ^[0-9]+$ && $window == "$windows" ]] || exit 1
  pid=$(xdotool getwindowpid "$window" 2>/dev/null || true)
  [[ -z $pid || $pid == "$app_pid" ]] || exit 1
  sleep 2
  kill -0 "$app_pid"
  import -window "$window" "reports/utilities-ui/$mode.png"
  colors=$(identify -format '%k' "reports/utilities-ui/$mode.png")
  [[ $colors =~ ^[0-9]+$ && $colors -gt 16 ]] || exit 1
  # Capture content reachable below the initial viewport as well.
  xdotool mousemove --window "$window" 950 650 click --repeat 15 --delay 35 5
  sleep 1
  import -window "$window" "reports/utilities-ui/$mode-bottom.png"
  kill "$app_pid"; wait "$app_pid" 2>/dev/null || true; app_pid=
  for _ in {1..30}; do
    if ! xdotool getwindowname "$window" >/dev/null 2>&1; then break; fi
    sleep 0.1
  done
  if xdotool getwindowname "$window" >/dev/null 2>&1; then echo 'Window survived process shutdown.'; exit 1; fi
  printf '%s: rendered actual native window with %s colors; ownership/lifetime checked.\n' "$title" "$colors" >> reports/utilities-ui/results.txt
done
printf 'Generated isolated profiles only. This is launch/render evidence; installed-system, screen-reader and physical-controller acceptance remain separate.\n' >> reports/utilities-ui/results.txt
