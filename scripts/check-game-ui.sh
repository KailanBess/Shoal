#!/usr/bin/env bash
set -Eeuo pipefail
[[ $(uname -s) == Linux && $(id -u) != 0 ]]
mkdir -p reports/game-ui
report=$(realpath reports/game-ui)
fixture=$(mktemp -d -t shoal-game-ui-XXXXXXXX)
trap '[[ $fixture == /tmp/shoal-game-ui-* && -d $fixture && ! -L $fixture ]] && rm -rf -- "$fixture"' EXIT
export XDG_CONFIG_HOME="$fixture/config" XDG_DATA_HOME="$fixture/data" XDG_CACHE_HOME="$fixture/cache" LIBGL_ALWAYS_SOFTWARE=1 QT_X11_NO_MITSHM=1 SDL_AUDIODRIVER=dummy
mkdir -p "$XDG_CONFIG_HOME" "$XDG_DATA_HOME" "$XDG_CACHE_HOME"
emulator=$(command -v mgba-qt || { test -x /usr/games/mgba-qt && echo /usr/games/mgba-qt; })
[[ -x $emulator ]]
python3 scripts/generate-game-counter.py "$fixture/counter.gb" > "$report/rom-sha256.txt"
dpkg-query -W 'mgba*' 'libmgba*' > "$report/package-versions.txt"
export SHOAL_GAME_ROOT="$fixture" SHOAL_GAME_EMULATOR="$emulator" SHOAL_GAME_REPORT="$report"
xvfb-run -a -s '-screen 0 1440x1000x24' bash -c '
  set -Eeuo pipefail
  openbox --sm-disable > "$SHOAL_GAME_REPORT/wm.log" 2>&1 &
  wm=$!
  trap "kill $wm 2>/dev/null || true" EXIT
  python3 scripts/check-game-ui.py > "$SHOAL_GAME_REPORT/harness.log" 2>&1
'
python3 - "$report/result.json" <<'PY'
import json,sys
result=json.load(open(sys.argv[1]))
assert result['status']=='passed' and len(result['observations'])==6 and len(result['actualUiClicks'])>=15
PY
