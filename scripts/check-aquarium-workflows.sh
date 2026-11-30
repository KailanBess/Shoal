#!/usr/bin/env bash
set -Eeuo pipefail
[[ $(uname -s) == Linux && -n ${DISPLAY:-} ]] || exit 1
mkdir -p reports/aquarium-ui
fixture=$(mktemp -d -t aquarium-ui.XXXXXXXX)
app_pid= wm_pid=
cleanup() {
  if [[ -n $app_pid ]]; then kill "$app_pid" 2>/dev/null || true; wait "$app_pid" 2>/dev/null || true; fi
  if [[ -n $wm_pid ]]; then kill "$wm_pid" 2>/dev/null || true; wait "$wm_pid" 2>/dev/null || true; fi
  [[ $fixture == /tmp/aquarium-ui.* && -d $fixture ]] && rm -rf -- "$fixture"
}
trap cleanup EXIT
export XDG_DATA_HOME="$fixture/data" XDG_CONFIG_HOME="$fixture/config" XDG_CACHE_HOME="$fixture/cache" LIBGL_ALWAYS_SOFTWARE=1
mkdir -p "$XDG_DATA_HOME/AquariumLinux"
cat > "$XDG_DATA_HOME/AquariumLinux/preferences-v1.json" <<'JSON'
{"Version":1,"Records":[{"Background":"Ocean","Accent":"Mint","Compact":false,"Favorites":["fishnet-shoal"],"FutureRecord":"preserve-me"}],"FutureRoot":true}
JSON
openbox --sm-disable > reports/aquarium-ui/window-manager.log 2>&1 & wm_pid=$!
sleep 0.5; kill -0 "$wm_pid"
dotnet src/Aquarium.Linux/bin/Release/net10.0/Aquarium.Linux.dll > reports/aquarium-ui/runtime.log 2>&1 & app_pid=$!
windows=$(timeout 45s xdotool search --sync --onlyvisible --name '^Aquarium')
window=${windows%%$'\n'*}
[[ $window =~ ^[0-9]+$ && $windows == "$window" ]] || exit 1
pid=$(xdotool getwindowpid "$window" 2>/dev/null || true)
[[ -z $pid || $pid == "$app_pid" ]] || exit 1
sleep 2
xdotool windowactivate --sync "$window"
for page in Home Library Store Updates Recovery Appearance Activity Settings; do
  sleep 0.4
  [[ $(xdotool getwindowname "$window") == "Aquarium — $page" ]] || { echo "Wrong visible section: $page"; exit 1; }
  import -window "$window" "reports/aquarium-ui/$page.png"
  [[ $(identify -format '%k' "reports/aquarium-ui/$page.png") -gt 16 ]] || exit 1
  xdotool mousemove --window "$window" 1120 400 click --repeat 35 --delay 15 5
  import -window "$window" "reports/aquarium-ui/$page-bottom.png"
  xdotool key --window "$window" ctrl+Next
done
[[ $(xdotool getwindowname "$window") == 'Aquarium — Home' ]] || exit 1
xdotool key --window "$window" ctrl+shift+m
sleep 0.5
node --input-type=module - "$XDG_DATA_HOME/AquariumLinux/corner-v1.json" <<'NODE'
import fs from 'node:fs';
const state = JSON.parse(fs.readFileSync(process.argv[2], 'utf8'));
if (state.Version !== 1 || state.Records[0]?.Enabled !== true) throw new Error('Corner option did not persist.');
NODE
xdotool windowminimize "$window"
corner=$(timeout 15s xdotool search --sync --onlyvisible --name '^Aquarium corner$')
[[ $corner =~ ^[0-9]+$ ]] || exit 1
import -window "$corner" reports/aquarium-ui/corner.png
geometry=$(xdotool getwindowgeometry "$corner")
[[ $geometry =~ Geometry:\ 40x40 ]] || exit 1
[[ $(identify -format '%k' reports/aquarium-ui/corner.png) -gt 16 ]] || exit 1
xdotool mousemove --window "$corner" 20 20 click 1
sleep 0.5
[[ $(xdotool search --onlyvisible --name '^Aquarium') == "$window" ]] || { echo 'Corner did not restore only the same existing main window.'; exit 1; }
import -window "$window" reports/aquarium-ui/restored.png
xdotool windowsize "$window" 740 540
sleep 0.5
for page in Home Library Store Updates Recovery Appearance Activity Settings; do
  [[ $(xdotool getwindowname "$window") == "Aquarium — $page" ]] || exit 1
  import -window "$window" "reports/aquarium-ui/$page-small.png"
  xdotool mousemove --window "$window" 700 400 click --repeat 50 --delay 10 5
  import -window "$window" "reports/aquarium-ui/$page-small-bottom.png"
  xdotool key --window "$window" ctrl+Next
  sleep 0.2
done
xdotool key --window "$window" ctrl+q
for _ in {1..100}; do kill -0 "$app_pid" 2>/dev/null || break; sleep 0.1; done
if kill -0 "$app_pid" 2>/dev/null; then echo 'Graceful shutdown did not finish.'; exit 1; fi
wait "$app_pid"; app_pid=
node --input-type=module - "$XDG_DATA_HOME/AquariumLinux/preferences-v1.json" <<'NODE'
import fs from 'node:fs';
const state = JSON.parse(fs.readFileSync(process.argv[2], 'utf8'));
if (!state.FutureRoot || state.Records[0].FutureRecord !== 'preserve-me' || state.Records[0].Favorites[0] !== 'fishnet-shoal') throw new Error('Existing preferences changed unexpectedly.');
NODE
printf 'Actual native Aquarium: eight routes and compact scrolling rendered; optional original-icon 40px corner persisted and restored the same window after real WM minimize; graceful shutdown and preservation of generated future preferences checked. No package installation, real-display, controller, screen-reader or physical-device acceptance claimed.\n' > reports/aquarium-ui/result.txt
