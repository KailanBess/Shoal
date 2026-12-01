#!/usr/bin/env bash
set -Eeuo pipefail
[[ $(uname -s) == Linux && $(id -u) != 0 && -n ${DISPLAY:-} ]]
mkdir -p reports/session-ui
fixture=$(mktemp -d -t shoal-session-ui-XXXXXXXX)
app_pid=
session_pid=
wm_pid=
cleanup() {
  for pid in "$app_pid" "$session_pid" "$wm_pid"; do
    if [[ -n $pid ]]; then kill "$pid" 2>/dev/null || true; wait "$pid" 2>/dev/null || true; fi
  done
  [[ $fixture == /tmp/shoal-session-ui-* && -d $fixture && ! -L $fixture ]] && rm -rf -- "$fixture"
}
trap cleanup EXIT
trap 'result=$?; echo "SHOAL_SESSION_UI_FAILED line=$LINENO exit=$result"; import -window root reports/session-ui/failure.png 2>/dev/null || true; exit "$result"' ERR
export XDG_DATA_HOME="$fixture/data" XDG_CONFIG_HOME="$fixture/config" XDG_CACHE_HOME="$fixture/cache" LIBGL_ALWAYS_SOFTWARE=1
python desktop/shoal-session.py set --profile handheld --autostart
python desktop/shoal-session.py status > reports/session-ui/initial-status.json
openbox --sm-disable > reports/session-ui/wm.log 2>&1 &
wm_pid=$!
sleep 1
python desktop/shoal-session.py gui > reports/session-ui/profiles.log 2>&1 &
app_pid=$!
window=$(timeout 30s xdotool search --sync --onlyvisible --name '^Shoal desktop and gaming profiles$')
[[ $window =~ ^[0-9]+$ ]]
sleep 1
import -window "$window" reports/session-ui/profile-handheld.png
xdotool windowsize "$window" 680 520
xdotool windowactivate --sync "$window"
xdotool key --window "$window" ctrl+1
xdotool key --window "$window" ctrl+Return
sleep 1
python - "$XDG_DATA_HOME/ShoalSession/session-v1.json" "$XDG_CONFIG_HOME/autostart/shoal-session.desktop" <<'PY'
import json,pathlib,sys
p=json.load(open(sys.argv[1]));assert p['Profile']=='desktop' and p['AutoStart'] is False
assert 'Hidden=true\n' in pathlib.Path(sys.argv[2]).read_text()
PY
import -window "$window" reports/session-ui/profile-desktop-applied.png
xdotool key --window "$window" Next
sleep .5
import -window "$window" reports/session-ui/profile-compact-bottom.png
xdotool windowactivate --sync "$window"
xdotool key alt+F4
wait "$app_pid"; app_pid=
python desktop/shoal-session.py set --profile living-room --autostart
mkdir -p "$XDG_DATA_HOME/FishBowl" "$fixture/bin"
python - "$fixture" "$(pwd -P)" <<'PY'
import json,pathlib,shutil,sys
fixture,project=map(pathlib.Path,sys.argv[1:])
(fixture/'data/FishBowl/library.json').write_text(json.dumps({'Version':1,'Emulators':[],'Games':[],'Links':[], 'Converters':[], 'Collections':[], 'Theme':{'Name':'Twilight','CustomizationVersion':3,'AutoBackupDays':7,'ShowStartupAssistant':False,'StartupAssistantPreferenceSet':True,'ShowGameStorageAssistant':False,'GameStorageAssistantPreferenceSet':True,'UiScalePercent':100,'ShowBanner':True,'ShowStatusBar':True,'ShowInformationPanel':True}}))
dotnet=shutil.which('dotnet');dll=str(project/'.cache/fishbowl/FishBowl.Avalonia/bin/Release/net10.0/FishBowl.dll')
wrapper=fixture/'bin/fishbowl'
wrapper.write_text('#!/usr/bin/python3\nimport os,sys\nos.execv('+repr(dotnet)+',['+repr(dotnet)+','+repr(dll)+',*sys.argv[1:]])\n')
wrapper.chmod(0o700)
(fixture/'launch.py').write_text('import importlib.util,pathlib,sys\ns=importlib.util.spec_from_file_location("session",'+repr(str(project/'desktop/shoal-session.py'))+')\nm=importlib.util.module_from_spec(s);s.loader.exec_module(m)\nraise SystemExit(m.launch(sys.argv[1],pathlib.Path('+repr(str(fixture/'data/ShoalSession'))+'),executable='+repr(str(wrapper))+'))\n')
PY
python "$fixture/launch.py" living-room > reports/session-ui/living-room.log 2>&1 &
session_pid=$!
room=$(timeout 45s xdotool search --sync --onlyvisible --name '^Living-room Library$')
[[ $room =~ ^[0-9]+$ ]]
app_pid=$(xdotool getwindowpid "$room")
sleep 3
import -window "$room" reports/session-ui/living-room.png
xdotool windowactivate --sync "$room"
xdotool key --window "$room" Escape
for attempt in $(seq 1 50); do
  if ! xdotool search --onlyvisible --name '^Living-room Library$' >/dev/null 2>&1; then break; fi
  sleep .1
done
! xdotool search --onlyvisible --name '^Living-room Library$' >/dev/null 2>&1
owner=$(timeout 15s xdotool search --sync --onlyvisible --name '^FishBowl$')
sleep 1
import -window "$owner" reports/session-ui/desktop-fallback.png
xdotool windowactivate --sync "$owner"
xdotool key alt+F4
wait "$session_pid"; session_pid=
app_pid=
python - "$XDG_DATA_HOME/ShoalSession/last-start-v1.json" <<'PY'
import json,sys
p=json.load(open(sys.argv[1]));assert p['State']=='exited' and p['ExitCode']==0
PY
python "$fixture/launch.py" handheld > reports/session-ui/crash-fallback.log 2>&1 &
session_pid=$!
room=$(timeout 45s xdotool search --sync --onlyvisible --name '^Living-room Library$')
native_pid=$(xdotool getwindowpid "$room")
[[ $native_pid =~ ^[0-9]+$ && $(ps -o uid= -p "$native_pid" | tr -d ' ') == $(id -u) ]]
tr '\0' ' ' < "/proc/$native_pid/cmdline" | grep -F "$(pwd -P)/.cache/fishbowl/FishBowl.Avalonia/bin/Release/net10.0/FishBowl.dll"
app_pid=$native_pid
kill -KILL "$native_pid"
if wait "$session_pid"; then echo 'Unexpected successful crash exit'; exit 1; fi
session_pid=
app_pid=
sleep 2
kill -0 "$wm_pid"
! xdotool search --onlyvisible --name '^FishBowl$' >/dev/null 2>&1
! xdotool search --onlyvisible --name '^Living-room Library$' >/dev/null 2>&1
python - "$XDG_DATA_HOME/ShoalSession/last-start-v1.json" <<'PY'
import json,sys
p=json.load(open(sys.argv[1]));assert p['State']=='failed-desktop-retained' and p['ExitCode']==-9
PY
import -window root reports/session-ui/desktop-after-crash.png
cp "$XDG_DATA_HOME/ShoalSession/last-start-v1.json" reports/session-ui/crash-result.json
printf 'Unprivileged profile GUI Apply disables generated autostart; compact scrolling captured; actual FishBowl Living Room launched and Escape returned to same main app; normal exit journal then actual owned child SIGKILL produced one failed exit with desktop WM retained and no restart loop. Generated isolated profiles only, no physical gamepad/power/docking acceptance.\n' > reports/session-ui/scope.txt
