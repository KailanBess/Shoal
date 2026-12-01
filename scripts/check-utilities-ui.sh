#!/usr/bin/env bash
set -Eeuo pipefail
[[ $(uname -s) == Linux && -n ${DISPLAY:-} ]] || exit 1
mkdir -p reports/utilities-ui
fixture=$(mktemp -d -t shoal-utility-ui.XXXXXXXX)
app_pid=
wm_pid=
cleanup() {
  if [[ -n $app_pid ]]; then kill "$app_pid" 2>/dev/null || true; wait "$app_pid" 2>/dev/null || true; fi
  if [[ -n $wm_pid ]]; then kill "$wm_pid" 2>/dev/null || true; wait "$wm_pid" 2>/dev/null || true; fi
  [[ $fixture == /tmp/shoal-utility-ui.* && -d $fixture ]] && rm -rf -- "$fixture"
}
trap cleanup EXIT
export XDG_DATA_HOME="$fixture/data" LIBGL_ALWAYS_SOFTWARE=1
export XDG_CONFIG_HOME="$fixture/config" XDG_CACHE_HOME="$fixture/cache"
openbox --sm-disable > reports/utilities-ui/window-manager.log 2>&1 & wm_pid=$!
sleep 0.5; kill -0 "$wm_pid"
for mode in inventory workspaces organizer inventory; do
  case "$mode" in inventory) title='Device Inventory'; profile='AquariumDeviceInventory';; workspaces) title='Workspace Launcher'; profile='AquariumWorkspaceLauncher';; organizer) title='File Organizer'; profile='AquariumFileOrganizer';; esac
  before=$(xdotool search --onlyvisible --name "^$title$" 2>/dev/null || true)
  [[ -z $before ]] || exit 1
  dotnet src/Shoal.Utilities/bin/Release/net10.0/Shoal.Utilities.dll "$mode" > "reports/utilities-ui/$mode.log" 2>&1 &
  app_pid=$!
  windows=$(timeout 45s xdotool search --sync --onlyvisible --name "^$title$")
  window=${windows%%$'\n'*}
  [[ $window =~ ^[0-9]+$ && $window == "$windows" ]] || exit 1
  pid=$(xdotool getwindowpid "$window" 2>/dev/null || true)
  [[ -z $pid || $pid == "$app_pid" ]] || exit 1
  xdotool windowactivate --sync "$window"
  sleep 2
  kill -0 "$app_pid"
  if [[ $mode == inventory && ! -f $XDG_DATA_HOME/AquariumDeviceInventory/inventory-v1.json ]]; then
    # Exercise the actual Save button, then reopen this profile in the final pass.
    xdotool mousemove --window "$window" 200 360 click 1
    xdotool type --clearmodifiers --delay 5 'Generated UI fixture'
    xdotool mousemove --window "$window" 370 645 click 1
    sleep 1
    node --input-type=module - "$XDG_DATA_HOME/AquariumDeviceInventory/inventory-v1.json" <<'NODE'
import fs from 'node:fs';
const saved = JSON.parse(fs.readFileSync(process.argv[2], 'utf8'));
if (saved.Version !== 1 || saved.Records.length !== 1 || saved.Records[0].Name !== 'Generated UI fixture') throw new Error('Actual inventory Save did not publish the reviewed generated record.');
NODE
  fi
  import -window "$window" "reports/utilities-ui/$mode.png"
  if [[ ! -f $XDG_DATA_HOME/$profile/corner-v1.json ]]; then
    xdotool key --window "$window" ctrl+shift+m
    sleep 0.3
  fi
  node --input-type=module - "$XDG_DATA_HOME/$profile/corner-v1.json" <<'NODE'
import fs from 'node:fs';
const state = JSON.parse(fs.readFileSync(process.argv[2], 'utf8'));
if (state.Version !== 1 || state.Records[0]?.Enabled !== true) throw new Error('Utility corner option did not persist.');
NODE
  xdotool windowminimize "$window"
  corner=$(timeout 15s xdotool search --sync --onlyvisible --name "^$title corner$")
  [[ $corner =~ ^[0-9]+$ ]] || exit 1
  import -window "$corner" "reports/utilities-ui/$mode-corner.png"
  geometry=$(xdotool getwindowgeometry "$corner")
  [[ $geometry =~ Geometry:\ 40x40 && $(identify -format '%k' "reports/utilities-ui/$mode-corner.png") -gt 16 ]] || exit 1
  xdotool mousemove --window "$corner" 20 20 click 1
  sleep 0.5
  [[ $(xdotool search --onlyvisible --name "^$title") == "$window" ]] || { echo 'Corner did not restore only the existing utility window.'; exit 1; }
  colors=$(identify -format '%k' "reports/utilities-ui/$mode.png")
  [[ $colors =~ ^[0-9]+$ && $colors -gt 16 ]] || exit 1
  # Capture content reachable below the initial viewport as well.
  xdotool mousemove --window "$window" 950 650 click --repeat 15 --delay 35 5
  sleep 1
  import -window "$window" "reports/utilities-ui/$mode-bottom.png"
  xdotool windowsize "$window" 680 520
  sleep 1
  xdotool mousemove --window "$window" 630 400 click --repeat 20 --delay 25 4
  import -window "$window" "reports/utilities-ui/$mode-small.png"
  xdotool mousemove --window "$window" 630 400 click --repeat 35 --delay 25 5
  sleep 1
  import -window "$window" "reports/utilities-ui/$mode-small-bottom.png"
  xdotool key --window "$window" ctrl+q
  for _ in {1..100}; do kill -0 "$app_pid" 2>/dev/null || break; sleep 0.1; done
  if kill -0 "$app_pid" 2>/dev/null; then echo 'Utility graceful shutdown did not finish.'; exit 1; fi
  wait "$app_pid"; app_pid=
  for _ in {1..30}; do
    if ! xdotool getwindowname "$window" >/dev/null 2>&1; then break; fi
    sleep 0.1
  done
  if xdotool getwindowname "$window" >/dev/null 2>&1; then echo 'Window survived process shutdown.'; exit 1; fi
  printf '%s: rendered actual native window with %s colors; ownership/lifetime checked.\n' "$title" "$colors" >> reports/utilities-ui/results.txt
done
printf 'Generated isolated profiles only. This is launch/render evidence; installed-system, screen-reader and physical-controller acceptance remain separate.\n' >> reports/utilities-ui/results.txt
