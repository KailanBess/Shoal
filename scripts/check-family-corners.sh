#!/usr/bin/env bash
set -Eeuo pipefail
[[ $(uname -s) == Linux && $(id -u) != 0 && -n ${DISPLAY:-} ]]
mkdir -p reports/native-corners
fixture=$(mktemp -d -t fishbowl-corner-XXXXXXXX)
app_pid=
wm_pid=
tank_fixture=
cleanup() {
  if [[ -n $app_pid ]]; then kill "$app_pid" 2>/dev/null || true; wait "$app_pid" 2>/dev/null || true; fi
  if [[ -n $wm_pid ]]; then kill "$wm_pid" 2>/dev/null || true; wait "$wm_pid" 2>/dev/null || true; fi
  if [[ -n $tank_fixture ]]; then [[ $tank_fixture == /tmp/fishtank-ui-* && -d $tank_fixture && ! -L $tank_fixture ]] && rm -rf -- "$tank_fixture"; fi
  [[ $fixture == /tmp/fishbowl-corner-* && -d $fixture && ! -L $fixture ]] && rm -rf -- "$fixture"
}
trap cleanup EXIT
trap 'result=$?; echo "NATIVE_CORNER_UI_FAILED line=$LINENO exit=$result"; import -window root reports/native-corners/failure.png 2>/dev/null || true; exit "$result"' ERR
dotnet tests/FishBowl.Corner.Checks/bin/Release/net10.0/FishBowl.Corner.Checks.dll --ui-fixture "$fixture"
export XDG_DATA_HOME="$fixture" XDG_CONFIG_HOME="$fixture/config" XDG_CACHE_HOME="$fixture/cache" LIBGL_ALWAYS_SOFTWARE=1 SHOAL_CORNER_DIAGNOSTICS=1
python - "$fixture" <<'PY'
import json,pathlib,sys
root=pathlib.Path(sys.argv[1])
(root/'FishBowl/library.json').write_text(json.dumps({'Version':1,'Emulators':[],'Games':[],'Links':[], 'Converters':[], 'Collections':[], 'Theme': {'Name':'Twilight','CustomizationVersion':3,'AutoBackupDays':7,'ShowStartupAssistant':False,'StartupAssistantPreferenceSet':True,'ShowGameStorageAssistant':False,'GameStorageAssistantPreferenceSet':True,'UiScalePercent':100,'ShowBanner':True,'ShowStatusBar':True,'ShowInformationPanel':True}}))
PY
openbox --sm-disable > reports/native-corners/wm.log 2>&1 &
wm_pid=$!
sleep 1
kill -0 "$wm_pid"
dotnet .cache/fishbowl/FishBowl.Avalonia/bin/Release/net10.0/FishBowl.dll > reports/native-corners/fishbowl.log 2>&1 &
app_pid=$!
owner=$(timeout 45s xdotool search --sync --onlyvisible --name '^FishBowl$')
[[ $owner =~ ^[0-9]+$ ]]
sleep 3
xdotool windowactivate --sync "$owner"
xdotool key --window "$owner" ctrl+shift+k
dialog=$(timeout 15s xdotool search --sync --onlyvisible --name '^FishBowl corner launcher$')
[[ $dialog =~ ^[0-9]+$ ]]
sleep 1
import -window "$dialog" reports/native-corners/fishbowl-options.png
xdotool windowfocus --sync "$dialog"
xdotool key --window "$dialog" Escape
for attempt in $(seq 1 30); do
  if ! xdotool search --onlyvisible --name '^FishBowl corner launcher$' >/dev/null 2>&1; then break; fi
  sleep .1
done
! xdotool search --onlyvisible --name '^FishBowl corner launcher$' >/dev/null 2>&1
xdotool windowactivate --sync "$owner"
xdotool windowfocus --sync "$owner"
sleep .3
xdotool key --window "$owner" ctrl+shift+m
# X11 key delivery returns before Avalonia processes and saves the preference.
# Send the toggle once, then await its observable result without changing state.
for attempt in $(seq 1 100); do
  [[ -f $fixture/FishBowl/Launcher/corner-v1.json ]] && break
  kill -0 "$app_pid"
  sleep .1
done
python - "$fixture/FishBowl/Launcher/corner-v1.json" <<'PY'
import json,sys
p=json.load(open(sys.argv[1]));assert p['Version']==1 and p['Records']==[{'Enabled':True}]
PY
xdotool windowminimize "$owner"
corner=$(timeout 15s xdotool search --sync --onlyvisible --name '^FishBowl corner$')
[[ $corner =~ ^[0-9]+$ ]]
xdotool getwindowgeometry "$corner" | grep -F 'Geometry: 40x40'
sleep .08
import -window "$corner" reports/native-corners/fishbowl-frame-a.png
# Sample multiple frames: do not rely on one exact timer phase on a CI runner.
different=false
for attempt in $(seq 1 16); do
  sleep .055
  import -window "$corner" reports/native-corners/fishbowl-frame-b.png
  if compare -metric AE reports/native-corners/fishbowl-frame-a.png reports/native-corners/fishbowl-frame-b.png null: 2>/dev/null; then :
  else code=$?; [[ $code == 1 ]]; different=true; break; fi
done
[[ $different == true ]]
xdotool mousemove --window "$corner" 20 20 click 1
sleep 1
[[ $(xdotool search --onlyvisible --name '^FishBowl$') == "$owner" ]]
! xdotool search --onlyvisible --name '^FishBowl corner$' >/dev/null 2>&1
import -window "$owner" reports/native-corners/fishbowl-restored.png
xdotool windowactivate --sync "$owner"
xdotool key --window "$owner" ctrl+shift+k
dialog=$(timeout 15s xdotool search --sync --onlyvisible --name '^FishBowl corner launcher$')
xdotool windowfocus --sync "$dialog"
xdotool key --window "$dialog" ctrl+alt+i
xdotool key --window "$dialog" ctrl+Return
sleep 1
if xdotool search --onlyvisible --name '^FishBowl corner launcher$' >/dev/null 2>&1; then
  import -window "$dialog" reports/native-corners/fishbowl-original-applied.png
else
  import -window "$owner" reports/native-corners/fishbowl-original-applied.png
fi
python - "$fixture/FishBowl/Launcher/character-v1.json" <<'PY'
import json,sys
p=json.load(open(sys.argv[1]));assert p['Version']==1 and p['Records'][0]['Image']==''
PY
if xdotool search --onlyvisible --name '^FishBowl corner launcher$' >/dev/null 2>&1; then
  xdotool key --window "$dialog" Escape || { ! xdotool search --onlyvisible --name '^FishBowl corner launcher$' >/dev/null 2>&1; }
fi
for attempt in $(seq 1 30); do
  if ! xdotool search --onlyvisible --name '^FishBowl corner launcher$' >/dev/null 2>&1; then break; fi
  sleep .1
done
! xdotool search --onlyvisible --name '^FishBowl corner launcher$' >/dev/null 2>&1
xdotool windowactivate --sync "$owner"
sleep .5
xdotool mousemove --sync 0 0
xdotool windowminimize "$owner"
corner=$(timeout 15s xdotool search --sync --onlyvisible --name '^FishBowl corner$')
sleep 1
import -window "$corner" reports/native-corners/fishbowl-original-icon.png
[[ $(identify -format '%k' reports/native-corners/fishbowl-original-icon.png) -gt 16 ]]
xdotool mousemove --sync --window "$corner" 20 20
sleep .2
xdotool click 1
restored=false
for attempt in $(seq 1 50); do
  observed=$(xdotool search --onlyvisible --name '^FishBowl$' 2>/dev/null || true)
  if [[ $observed == "$owner" ]]; then restored=true; break; fi
  kill -0 "$app_pid"
  sleep .1
done
[[ $restored == true ]]
sleep .5
kill "$app_pid"; wait "$app_pid" || true; app_pid=
mkdir "$fixture/tank-fixture"
# The existing test CLI requires a fresh directory named fishtank-ui-*.
tank_fixture=$(mktemp -d -t fishtank-ui-XXXXXXXX)
dotnet tests/FishTank.Linux.Checks/bin/Release/net10.0/FishTank.Linux.Checks.dll --ui-fixture "$tank_fixture"
dotnet src/FishTank.Linux/bin/Release/net10.0/FishTank.Linux.dll --recovery "$tank_fixture/record.ftrecovery" > reports/native-corners/fishtank.log 2>&1 &
app_pid=$!
owner=$(timeout 45s xdotool search --sync --onlyvisible --name '^FishTank$')
[[ $owner =~ ^[0-9]+$ ]]
sleep 2
xdotool windowactivate --sync "$owner"
xdotool type --clearmodifiers 'Generated transient passphrase'
xdotool key --window "$owner" ctrl+shift+m
xdotool windowminimize "$owner"
corner=$(timeout 15s xdotool search --sync --onlyvisible --name '^FishTank corner$')
[[ $corner =~ ^[0-9]+$ ]]
xdotool getwindowgeometry "$corner" | grep -F 'Geometry: 40x40'
sleep 1
import -window "$corner" reports/native-corners/fishtank-icon.png
[[ $(identify -format '%k' reports/native-corners/fishtank-icon.png) -gt 16 ]]
xdotool mousemove --window "$corner" 20 20 click 1
sleep 1
[[ $(xdotool search --onlyvisible --name '^FishTank$') == "$owner" ]]
xdotool key --window "$owner" alt+4
sleep 1
xdotool key --window "$owner" ctrl+shift+v
sleep 1
import -window "$owner" reports/native-corners/fishtank-cleared-restored.png
kill "$app_pid"; wait "$app_pid" || true; app_pid=
[[ $tank_fixture == /tmp/fishtank-ui-* && -d $tank_fixture && ! -L $tank_fixture ]] && rm -rf -- "$tank_fixture"
tank_fixture=
printf 'Actual Openbox minimization, 40px popups, two visibly distinct generated GIF frames, same FishBowl/FishTank windows restored; FishTank passphrase cleared across minimize/restore. Images require review. Generated isolated profiles only; Wayland placement and physical displays unqualified.\n' > reports/native-corners/scope.txt
