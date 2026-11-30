#!/usr/bin/env bash
set -Eeuo pipefail
[[ $(uname -s) == Linux && -n ${DISPLAY:-} ]] || exit 1
mkdir -p reports/fishnet-ui
fixture=$(mktemp -d -t fishnet-ui.XXXXXXXX)
app_pid=
wm_pid=
cleanup() {
  if [[ -n $app_pid ]]; then kill "$app_pid" 2>/dev/null || true; wait "$app_pid" 2>/dev/null || true; fi
  if [[ -n $wm_pid ]]; then kill "$wm_pid" 2>/dev/null || true; wait "$wm_pid" 2>/dev/null || true; fi
  [[ $fixture == /tmp/fishnet-ui.* && -d $fixture ]] && rm -rf -- "$fixture"
}
trap cleanup EXIT
export XDG_DATA_HOME="$fixture/data" LIBGL_ALWAYS_SOFTWARE=1 FISHNET_DIAGNOSTICS=1
export XDG_CONFIG_HOME="$fixture/config" XDG_CACHE_HOME="$fixture/cache"
unset FISHNET_DATA_ROOT
mkdir -p "$fixture/media" "$XDG_DATA_HOME/FishNet"
openbox --sm-disable > reports/fishnet-ui/window-manager.log 2>&1 &
wm_pid=$!
sleep 0.5
kill -0 "$wm_pid"
convert -size 32x24 gradient:blue-cyan "$fixture/media/generated.png"
ffmpeg -nostdin -v error -f lavfi -i anullsrc=r=8000:cl=mono -t 2 "$fixture/media/generated.wav"
ffmpeg -nostdin -v error -f lavfi -i color=c=blue:s=80x64:r=10 -t 1 -c:v libx264 -threads 1 -pix_fmt yuv420p "$fixture/media/generated.mp4"
python - "$fixture" <<'PY'
import json, pathlib, sys, uuid
root = pathlib.Path(sys.argv[1])
content = b'0 0 1 rg 0 0 100 100 re f\n'
objects = [b'<< /Type /Catalog /Pages 2 0 R >>', b'<< /Type /Pages /Kids [3 0 R] /Count 1 >>', b'<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 4 0 R >>', b'<< /Length '+str(len(content)).encode()+b' >>\nstream\n'+content+b'endstream']
pdf = bytearray(b'%PDF-1.4\n'); offsets=[]
for index, obj in enumerate(objects, 1):
    offsets.append(len(pdf)); pdf += f'{index} 0 obj\n'.encode()+obj+b'\nendobj\n'
xref=len(pdf); pdf += b'xref\n0 5\n0000000000 65535 f \n'
for offset in offsets: pdf += f'{offset:010} 00000 n \n'.encode()
pdf += f'trailer\n<< /Size 5 /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n'.encode()
(root/'media/generated.pdf').write_bytes(pdf)
records=[]
for extension, kind in [('wav','Music'),('mp4','Videos'),('png','Photos'),('pdf','Documents')]:
    records.append(dict(Id=uuid.uuid4().hex, Path=str(root/f'media/generated.{extension}'), Name=f'Generated {kind}', Kind=kind, Position=0, Album=''))
(root/'data/FishNet/media-v1.json').write_text(json.dumps(dict(Version=1, Records=records)))
PY
before=$(xdotool search --onlyvisible --name '^FishNet — Home$' 2>/dev/null || true)
[[ -z $before ]] || exit 1
dotnet src/FishNet.Linux/bin/Release/net10.0/FishNet.Linux.dll > reports/fishnet-ui/runtime.log 2>&1 &
app_pid=$!
windows=$(timeout 45s xdotool search --sync --onlyvisible --name '^FishNet')
window=${windows%%$'\n'*}
[[ $window =~ ^[0-9]+$ && $windows == "$window" ]] || exit 1
xdotool getwindowname "$window" | tee reports/fishnet-ui/startup-title.txt
import -window "$window" reports/fishnet-ui/startup.png
[[ $(xdotool getwindowname "$window") == 'FishNet — Home' ]] || { cat reports/fishnet-ui/runtime.log; exit 1; }
pid=$(xdotool getwindowpid "$window" 2>/dev/null || true)
[[ -z $pid || $pid == "$app_pid" ]] || exit 1
xdotool windowfocus --sync "$window"
for page in 'Home' 'Music' 'Videos' 'Photos' 'PDF documents' 'Services & apps' 'Podcasts' 'Internet radio' 'Playlists' 'Play queue' 'Converter' 'Playback tools' 'Now playing' 'Customize'; do
  sleep 0.4
  [[ $(xdotool getwindowname "$window") == "FishNet — $page" ]] || { echo "Wrong visible section: $page"; exit 1; }
  slug=${page// /-}; slug=${slug//&/and}
  import -window "$window" "reports/fishnet-ui/$slug.png"
  colors=$(identify -format '%k' "reports/fishnet-ui/$slug.png")
  [[ $colors =~ ^[0-9]+$ && $colors -gt 16 ]] || exit 1
  xdotool mousemove --window "$window" 1150 400 click --repeat 25 --delay 15 5
  import -window "$window" "reports/fishnet-ui/$slug-bottom.png"
  xdotool key --window "$window" ctrl+Next
done
[[ $(xdotool getwindowname "$window") == 'FishNet — Home' ]] || exit 1
photo_before=$(sha256sum "$fixture/media/generated.png")
xdotool mousemove --window "$window" 300 95 click 1
picker=$(timeout 20s xdotool search --sync --onlyvisible --name '^Open local audio')
[[ $picker =~ ^[0-9]+$ ]] || { echo 'Expected one actual local-media picker.'; exit 1; }
import -window "$picker" reports/fishnet-ui/local-file-picker.png
xdotool windowfocus --sync "$picker"
xdotool key ctrl+l
sleep 0.3
xdotool type --clearmodifiers --delay 2 "$fixture/media/generated.png"
sleep 1
xdotool key Return
sleep 0.6
still=$(xdotool search --onlyvisible --name '^Open local audio' 2>/dev/null || true)
if [[ $still == "$picker" ]]; then
  import -window "$picker" reports/fishnet-ui/local-file-picker-selected.png
  geometry=$(xdotool getwindowgeometry "$picker")
  [[ $geometry =~ Geometry:\ ([0-9]+)x([0-9]+) ]] || exit 1
  xdotool mousemove --window "$picker" "$((BASH_REMATCH[1]-140))" "$((BASH_REMATCH[2]-23))" click 1
fi
viewer=$(timeout 30s xdotool search --sync --onlyvisible --name '^generated.png$')
[[ $viewer =~ ^[0-9]+$ ]] || { echo 'Expected the actual selected-photo viewer.'; exit 1; }
sleep 1
import -window "$viewer" reports/fishnet-ui/selected-photo-viewer.png
xdotool windowactivate --sync "$viewer"
xdotool key --clearmodifiers Escape
for _ in {1..50}; do
  if ! xdotool search --onlyvisible --name '^generated.png$' >/dev/null 2>&1; then break; fi
  sleep 0.1
done
if xdotool search --onlyvisible --name '^generated.png$' >/dev/null 2>&1; then
  import -window root reports/fishnet-ui/escape-failure.png
  cat reports/fishnet-ui/runtime.log
  echo 'Escape did not close the actual selected-photo viewer.'; exit 1
fi
[[ $photo_before == "$(sha256sum "$fixture/media/generated.png")" ]] || { echo 'Viewing changed source bytes.'; exit 1; }
xdotool windowactivate --sync "$window"
xdotool key --clearmodifiers ctrl+Prior
sleep 0.5
[[ $(xdotool getwindowname "$window") == 'FishNet — Customize' ]] || { import -window "$window" reports/fishnet-ui/navigation-failure.png; cat reports/fishnet-ui/runtime.log; echo 'Navigation remained blocked after viewer closure.'; exit 1; }
xdotool key --clearmodifiers ctrl+Next
sleep 0.3
xdotool key --window "$window" ctrl+shift+m
sleep 0.3
node --input-type=module - "$XDG_DATA_HOME/FishNet/corner-v1.json" <<'NODE'
import fs from 'node:fs';
const preference = JSON.parse(fs.readFileSync(process.argv[2], 'utf8'));
if (preference.Version !== 1 || preference.Records.length !== 1 || preference.Records[0].Enabled !== true) throw new Error('Actual corner option did not persist.');
NODE
xdotool windowminimize "$window"
corner=$(timeout 15s xdotool search --sync --onlyvisible --name '^FishNet corner$')
[[ $corner =~ ^[0-9]+$ ]] || exit 1
geometry=$(xdotool getwindowgeometry "$corner")
[[ $geometry =~ Geometry:\ ([0-9]+)x([0-9]+) && ${BASH_REMATCH[1]} == 40 && ${BASH_REMATCH[2]} == 40 ]] || { echo 'Corner size differs from 40 logical pixels at fixture scaling.'; exit 1; }
import -window "$corner" reports/fishnet-ui/corner.png
[[ $(identify -format '%k' reports/fishnet-ui/corner.png) -gt 16 ]] || { echo 'Corner artwork did not render.'; exit 1; }
xdotool mousemove --window "$corner" 20 20 click 1
for _ in {1..50}; do
  visible=$(xdotool search --onlyvisible --name '^FishNet' 2>/dev/null || true)
  [[ $visible == "$window" ]] && break
  sleep 0.1
done
[[ $visible == "$window" ]] || { echo 'Corner did not restore the existing main window.'; exit 1; }
sleep 1
import -window "$window" reports/fishnet-ui/restored-main.png
xdotool windowsize "$window" 760 560
sleep 0.5
import -window "$window" reports/fishnet-ui/Home-small.png
xdotool key --window "$window" ctrl+Prior
sleep 0.5
[[ $(xdotool getwindowname "$window") == 'FishNet — Customize' ]] || { echo 'Navigation did not resume after closing the viewer.'; exit 1; }
import -window "$window" reports/fishnet-ui/Customize-small.png
kill -0 "$app_pid"
xdotool key --window "$window" ctrl+q
for _ in {1..100}; do kill -0 "$app_pid" 2>/dev/null || break; sleep 0.1; done
if kill -0 "$app_pid" 2>/dev/null; then echo 'Graceful app shutdown did not finish.'; exit 1; fi
wait "$app_pid"; app_pid=
for _ in {1..30}; do
  if ! xdotool getwindowname "$window" >/dev/null 2>&1; then break; fi
  sleep 0.1
done
if xdotool getwindowname "$window" >/dev/null 2>&1; then echo 'Window survived process shutdown.'; exit 1; fi
printf 'Actual native FishNet: 14 user-visible sections navigated via keyboard, title/state and rendered frames checked; actual local-media picker opened generated photo in real viewer, Escape closure and resumed navigation verified, original bytes preserved; persisted optional 40px corner restored the same existing window after real WM minimization; compact window and graceful process shutdown observed. Isolated generated media/profile only. No network, account, physical output or installed-system acceptance claimed.\n' > reports/fishnet-ui/result.txt
