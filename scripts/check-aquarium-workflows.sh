#!/usr/bin/env bash
set -Eeuo pipefail
[[ $(uname -s) == Linux && -n ${DISPLAY:-} ]] || exit 1
mkdir -p reports/aquarium-ui
fixture=$(mktemp -d -t aquarium-ui.XXXXXXXX)
app_pid= wm_pid=
cleanup() {
  result=$?
  if [[ $result -ne 0 ]]; then import -window root reports/aquarium-ui/failure.png 2>/dev/null || true; fi
  if [[ -n $app_pid ]]; then kill "$app_pid" 2>/dev/null || true; wait "$app_pid" 2>/dev/null || true; fi
  if [[ -n $wm_pid ]]; then kill "$wm_pid" 2>/dev/null || true; wait "$wm_pid" 2>/dev/null || true; fi
  [[ $fixture == /tmp/aquarium-ui.* && -d $fixture ]] && rm -rf -- "$fixture"
}
trap cleanup EXIT
export XDG_DATA_HOME="$fixture/data" XDG_CONFIG_HOME="$fixture/config" XDG_CACHE_HOME="$fixture/cache" LIBGL_ALWAYS_SOFTWARE=1
mkdir -p "$XDG_DATA_HOME/AquariumLinux"
dotnet run --project tests/Aquarium.Linux.Checks -c Release -- --ui-fixture "$fixture"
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
timeout 10s xdotool windowactivate --sync "$window"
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
# The observed full-size Recovery frame places Restore at (350,424).
for _ in {1..4}; do xdotool key --window "$window" ctrl+Next; sleep 0.2; done
[[ $(xdotool getwindowname "$window") == 'Aquarium — Recovery' ]] || exit 1
choose_folder() {
  local caption=$1 path=$2 picker still geometry
  echo "Native picker: $caption"
  picker=$(timeout 20s xdotool search --sync --onlyvisible --name "^$caption$")
  [[ $picker =~ ^[0-9]+$ ]] || exit 1
  import -window "$picker" reports/aquarium-ui/last-folder-picker.png
  timeout 10s xdotool windowactivate --sync "$picker"
  # Leave GTK's empty Recent view using its observed Home sidebar item.
  xdotool mousemove --window "$picker" 55 60 click 1
  sleep 0.5
  xdotool key --clearmodifiers ctrl+l
  sleep 0.3
  xdotool type --clearmodifiers --delay 2 "$path"
  sleep 1
  xdotool key Return
  sleep 0.7
  still=$(xdotool search --onlyvisible --name "^$caption$" 2>/dev/null || true)
  if [[ $still == "$picker" ]]; then
    xdotool key Return
    sleep 0.7
    still=$(xdotool search --onlyvisible --name "^$caption$" 2>/dev/null || true)
  fi
  if [[ $still == "$picker" ]]; then
    import -window "$picker" reports/aquarium-ui/last-folder-picker-selected.png
    geometry=$(xdotool getwindowgeometry "$picker")
    [[ $geometry =~ Geometry:\ ([0-9]+)x([0-9]+) ]] || exit 1
    xdotool mousemove --window "$picker" "$((BASH_REMATCH[1]-140))" "$((BASH_REMATCH[2]-23))" click 1
  fi
  for _ in {1..50}; do
    if ! xdotool search --onlyvisible --name "^$caption$" >/dev/null 2>&1; then echo 'Native folder picker accepted'; return 0; fi
    sleep 0.1
  done
  echo 'Native folder picker did not accept the generated existing directory.'; exit 1
}
xdotool mousemove --window "$window" 350 424 click 1
wait_dialog() {
  local caption=$1 handles=
  for _ in {1..150}; do
    handles=$(xdotool search --onlyvisible --name "^$caption$" 2>/dev/null || true)
    if [[ $handles =~ ^[0-9]+$ ]]; then printf '%s\n' "$handles"; return 0; fi
    sleep 0.1
  done
  echo "Expected one visible native dialog: $caption; observed handles: $handles" >&2
  return 1
}
for attempt in incorrect correct; do
  echo "Native suite authentication: $attempt generated passphrase attempt"
  choose_folder 'Choose the encrypted suite backup folder' "$fixture/encrypted-fixture"
  choose_folder 'Choose a parent for recovered records' "$fixture"
  review=$(wait_dialog 'Review new directory')
  echo "Native new-directory review handles: $review"
  [[ $review =~ ^[0-9]+$ ]] || exit 1
  echo 'Native new-directory review opened'
  timeout 10s xdotool windowactivate --sync "$review"
  sleep 0.3
  xdotool key --clearmodifiers shift+Tab Return
  prompt=$(wait_dialog 'Authenticate suite recovery')
  [[ $prompt =~ ^[0-9]+$ ]] || exit 1
  echo 'Native suite passphrase prompt opened'
  timeout 10s xdotool windowactivate --sync "$prompt"
  sleep 0.3
  if [[ $attempt == incorrect ]]; then password='Wrong generated UI passphrase'; else password='Generated UI fixture passphrase'; fi
  xdotool type --clearmodifiers --delay 2 "$password"
  xdotool key Tab Return
  sleep 2
  if [[ $attempt == incorrect ]]; then
    [[ ! -f $XDG_DATA_HOME/AquariumLinux/recovery-profiles-v1.json && -z $(find "$fixture" -maxdepth 1 -type d -name 'aquarium-recovered-*' -print -quit) ]] || { echo 'Wrong passphrase published a recovered profile.'; exit 1; }
    import -window "$window" reports/aquarium-ui/recovery-authentication-refusal.png
    # Async action restores focus to its invoking button after the refused attempt.
    xdotool key --clearmodifiers Return
  fi
done
node --input-type=module - "$XDG_DATA_HOME/AquariumLinux/recovery-profiles-v1.json" "$fixture" <<'NODE'
import fs from 'node:fs'; import path from 'node:path';
const profiles = JSON.parse(fs.readFileSync(process.argv[2], 'utf8'));
if (profiles.Version !== 1 || profiles.Records.length !== 1) throw new Error('Actual suite restore did not register one recovered profile.');
const root = profiles.Records[0].Root;
if (path.dirname(root) !== process.argv[3] || !path.basename(root).startsWith('aquarium-recovered-')) throw new Error('Unexpected recovered directory.');
if (!fs.readFileSync(path.join(root,'AquariumLinux/preferences-v1.json')).equals(fs.readFileSync(path.join(process.argv[3],'capture-source/AquariumLinux/preferences-v1.json')))) throw new Error('Actual restore changed the source record bytes.');
NODE
import -window "$window" reports/aquarium-ui/recovered-profile.png
xdotool key --window "$window" ctrl+Next
sleep 0.4
[[ $(xdotool getwindowname "$window") == 'Aquarium — Appearance' ]] || exit 1
# Positions measured in the actual post-recovery full-size frame. Keyboard
# traversal keeps Apply/Undo stable when preview changes spacing/status height.
xdotool mousemove --window "$window" 1100 350 click --repeat 40 --delay 10 4
import -window "$window" reports/aquarium-ui/appearance-before-actions.png
xdotool mousemove --window "$window" 300 225 click 1
xdotool key --clearmodifiers Home Down Return
xdotool mousemove --window "$window" 578 225 click 1
xdotool mousemove --window "$window" 274 284 click 1
sleep 0.5
import -window "$window" reports/aquarium-ui/appearance-preview.png
node --input-type=module - "$XDG_DATA_HOME/AquariumLinux/preferences-v1.json" <<'NODE'
import fs from 'node:fs';
const state = JSON.parse(fs.readFileSync(process.argv[2], 'utf8')).Records[0];
if (state.Background !== 'Ocean' || state.Compact !== false) throw new Error('Unsaved preview changed persisted preferences.');
NODE
xdotool key --clearmodifiers Tab Tab Return
sleep 0.5
node --input-type=module - "$XDG_DATA_HOME/AquariumLinux/preferences-v1.json" <<'NODE'
import fs from 'node:fs';
const state = JSON.parse(fs.readFileSync(process.argv[2], 'utf8')).Records[0];
if (state.Background !== 'Midnight' || state.Compact !== true) throw new Error('Actual appearance Apply did not persist chosen settings.');
NODE
import -window "$window" reports/aquarium-ui/appearance-applied.png
xdotool key --clearmodifiers Tab Return
sleep 0.5
node --input-type=module - "$XDG_DATA_HOME/AquariumLinux/preferences-v1.json" <<'NODE'
import fs from 'node:fs';
const state = JSON.parse(fs.readFileSync(process.argv[2], 'utf8')).Records[0];
if (state.Background !== 'Ocean' || state.Compact !== false) throw new Error('Actual appearance Undo did not restore prior settings.');
NODE
import -window "$window" reports/aquarium-ui/appearance-after-undo.png
xdotool key --window "$window" ctrl+Next
xdotool key --window "$window" ctrl+Next
xdotool key --window "$window" ctrl+Next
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
# X11 maps the popup before Avalonia's first rendered frame. Retain the
# actual image and wait for its content, rather than sampling a black buffer.
for _ in {1..50}; do
  import -window "$corner" reports/aquarium-ui/corner.png
  if [[ $(identify -format '%k' reports/aquarium-ui/corner.png) -gt 16 ]]; then break; fi
  sleep 0.1
done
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
printf 'Actual native Aquarium: eight routes and compact scrolling rendered; actual GTK folder selection, wrong-passphrase refusal, correct authenticated suite restore with exact bytes and separate profile shortcut; unsaved appearance preview, persisted Apply and Undo; optional original-icon40px corner restored the same existing window after WM minimize; graceful shutdown and future preference preservation checked. No package transaction, real-display, controller, screen-reader or physical-device acceptance claimed.\n' > reports/aquarium-ui/result.txt

