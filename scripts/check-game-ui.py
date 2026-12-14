#!/usr/bin/env python3
"""Drive actual product UI buttons with X11 input; inspect generated data only."""
import csv
import io
import json
import os
from pathlib import Path
import re
import signal
import subprocess
import time
from PIL import Image, ImageOps

PROJECT = Path(__file__).resolve().parents[1]
ROOT = Path(os.environ['SHOAL_GAME_ROOT']).resolve(strict=True)
REPORT = Path(os.environ['SHOAL_GAME_REPORT']).resolve(strict=True)
EMULATOR = os.environ['SHOAL_GAME_EMULATOR']
HELPER = PROJECT / 'tests/GameUi.Acceptance/bin/Release/net10.0/GameUi.Acceptance.dll'
APP = PROJECT / '.cache/fishbowl/FishBowl.Avalonia/bin/Release/net10.0/FishBowl.dll'
if os.geteuid() == 0 or ROOT.parent != Path('/tmp') or not ROOT.name.startswith('shoal-game-ui-'):
    raise ValueError('Requires an isolated unprivileged game UI fixture')
clicks, observations = [], []


def command(*args, check=True):
    return subprocess.run(args, check=check, capture_output=True, text=True, timeout=20)


def helper(stage, wait=True):
    last = None
    for _ in range(120 if wait else 1):
        last = command('dotnet', str(HELPER), stage, str(ROOT), EMULATOR, str(REPORT), check=False)
        if last.returncode == 0:
            result = json.loads(last.stdout)
            observations.append(result)
            (REPORT / 'completed-stages.json').write_text(json.dumps(observations, indent=2) + '\n')
            return result
        time.sleep(0.25)
    (REPORT / (stage + '-failure.log')).write_text(last.stdout + last.stderr)
    raise RuntimeError('Generated product state did not reach ' + stage)


def pid(window):
    return int(command('xdotool', 'getwindowpid', window).stdout.strip())


def window(title, owner=None, exact=True, phrase=None):
    for _ in range(100):
        args = ['xdotool', 'search', '--onlyvisible']
        if owner is not None:
            args += ['--pid', str(owner)]
        pattern = '^' + re.escape(title) + '$' if exact else title
        result = command(*args, '--name', pattern, check=False)
        if result.returncode == 0:
            matches = result.stdout.split()
            for selected in reversed(matches):
                if selected.isdigit() and (owner is None or pid(selected) == owner):
                    geometry = command('xdotool', 'getwindowgeometry', '--shell', selected).stdout
                    dimensions = dict(line.split('=', 1) for line in geometry.splitlines() if '=' in line)
                    # Native tooltips/child surfaces can share descriptive titles;
                    # a 16px icon is not a rendered launch/review dialog.
                    if int(dimensions.get('WIDTH', 0)) >= 300 and int(dimensions.get('HEIGHT', 0)) >= 100:
                        if phrase is None or phrase_bounds(words(selected, 'window-text-' + selected), phrase):
                            return selected
        time.sleep(0.2)
    raise RuntimeError('Actual window not found: ' + title)


def capture(selected, name):
    path = REPORT / (name + '.png')
    command('import', '-window', selected, str(path))
    return path


def words(selected, name):
    path = capture(selected, name)
    text = command('tesseract', str(path), 'stdout', '--psm', '11', 'tsv').stdout
    (REPORT / (name + '.tsv')).write_text(text)
    lines = {}
    for row in csv.DictReader(io.StringIO(text), delimiter='\t'):
        if not row.get('text') or float(row['conf']) < 25:
            continue
        token = re.sub('[^a-z0-9]', '', row['text'].lower())
        if token:
            lines.setdefault(tuple(row[k] for k in ('page_num', 'block_num', 'par_num', 'line_num')), []).append((token, row))
    return list(lines.values())


def phrase_bounds(lines, phrase):
    target = phrase.lower().split()
    matches = []
    for line in lines:
        for i in range(len(line) - len(target) + 1):
            chosen = line[i:i + len(target)]
            if [word for word, _ in chosen] == target:
                rows = [row for _, row in chosen]
                left = min(int(row['left']) for row in rows)
                top = min(int(row['top']) for row in rows)
                right = max(int(row['left']) + int(row['width']) for row in rows)
                bottom = max(int(row['top']) + int(row['height']) for row in rows)
                matches.append((left, top, right, bottom))
    return sorted(matches, key=lambda item: (item[1], item[0]))


def primary_button(selected, phrase, name):
    # The seeded public theme uses orange primary buttons. Sparse OCR can miss
    # black text on those accents while recognizing the same word in prose.
    # Segment visible accent rectangles and OCR their actual label crops. All
    # crop images/text and original coordinates remain in the review artifact.
    path = capture(selected, name)
    with Image.open(path) as source:
        image = source.convert('RGB')
    width, _ = image.size
    points = {(index % width, index // width) for index, (r, g, b) in enumerate(image.getdata())
              if r > 220 and 90 < g < 220 and b < 170 and r - g > 25}
    rectangles = []
    while points:
        first = points.pop()
        pending, component = [first], [first]
        while pending:
            x, y = pending.pop()
            for neighbor in ((x-1, y), (x+1, y), (x, y-1), (x, y+1)):
                if neighbor in points:
                    points.remove(neighbor)
                    pending.append(neighbor)
                    component.append(neighbor)
        left, top = min(p[0] for p in component), min(p[1] for p in component)
        right, bottom = max(p[0] for p in component) + 1, max(p[1] for p in component) + 1
        w, h = right-left, bottom-top
        if w >= 50 and 20 <= h <= 70 and len(component) >= w*h*0.55:
            rectangles.append((left, top, right, bottom))
    target = phrase.lower().split()
    for index, bounds in enumerate(sorted(rectangles, key=lambda b: (b[1], b[0]))):
        left, top, right, bottom = bounds
        # The narrow right-hand crop separates a play icon from its short label.
        variants = [bounds] + ([(left + (right-left)*35//100, top, right, bottom)] if phrase == 'Play' else [])
        for variant, crop_bounds in enumerate(variants):
            crop = ImageOps.grayscale(image.crop(crop_bounds))
            crop = crop.resize((crop.width*3, crop.height*3))
            filename = REPORT / (name + '-primary-' + str(index) + '-' + str(variant) + '.png')
            crop.save(filename)
            recognized = command('tesseract', str(filename), 'stdout', '--psm', '7').stdout
            filename.with_suffix('.txt').write_text(recognized)
            tokens = re.sub('[^a-z0-9 ]', ' ', recognized.lower()).split()
            if any(tokens[i:i+len(target)] == target for i in range(len(tokens)-len(target)+1)):
                return bounds
    return None


def click(selected, phrase, name, scroll=False):
    if pid(selected) != app.pid:
        raise RuntimeError('Product action target belongs to a different process')
    command('xdotool', 'windowactivate', '--sync', selected)
    for attempt in range(8):
        primary = primary_button(selected, phrase, name)
        matches = [primary] if primary else ([] if phrase == 'Play' else phrase_bounds(words(selected, name), phrase))
        if matches:
            # Close/restore/review prose can contain the same single word as a
            # footer action. Prefer the lowest rendered label for these known
            # dialog controls, then verify the resulting state independently.
            left, top, right, bottom = matches[-1] if not primary and phrase in ('Close', 'Restore', 'Continue', 'OK') else matches[0]
            x, y = (left + right) // 2, (top + bottom) // 2
            clicks.append({'windowTitle': command('xdotool', 'getwindowname', selected).stdout.strip(),
                           'phrase': phrase, 'x': x, 'y': y, 'pid': app.pid,
                           'evidence': 'primary-button-label-crop' if primary else 'visible-text-line'})
            (REPORT / 'clicks.json').write_text(json.dumps(clicks, indent=2) + '\n')
            command('xdotool', 'mousemove', '--window', selected, str(x), str(y), 'click', '1')
            time.sleep(0.4)
            return
        if scroll:
            command('xdotool', 'mousemove', '--window', selected, '700', '500', 'click', '--repeat', '3', '--delay', '100', '5')
        time.sleep(0.3)
    raise RuntimeError('Visible product action was not found: ' + phrase)


def launch(key, stage):
    main = window('FishBowl', app.pid)
    # A prior save-timeline action may have scrolled the Home cards.
    command('xdotool', 'windowactivate', '--sync', main)
    command('xdotool', 'mousemove', '--window', main, '700', '400', 'click', '--repeat', '15', '--delay', '50', '4')
    click(main, 'Play', stage + '-play')
    confirm = window('Launch game', app.pid)
    capture(confirm, stage + '-launch-review')
    click(confirm, 'Yes', stage + '-launch-confirm')
    emulator_window = window('SHOAL PROBE', exact=False)
    emulator_pid = pid(emulator_window)
    status = Path('/proc/' + str(emulator_pid) + '/status').read_text()
    if int(re.search(r'^PPid:\s+(\d+)$', status, re.M)[1]) != app.pid:
        raise RuntimeError('The emulator must be launched by the actual FishBowl UI process')
    command('xdotool', 'windowactivate', '--sync', emulator_window)
    if key:
        command('xdotool', 'keydown', key)
        time.sleep(1.5)
        command('xdotool', 'keyup', key)
    time.sleep(1)
    capture(emulator_window, stage + '-emulator')
    command('xdotool', 'key', '--clearmodifiers', 'ctrl+q')
    for _ in range(100):
        if command('xdotool', 'getwindowname', emulator_window, check=False).returncode != 0:
            break
        time.sleep(0.1)
    else:
        raise RuntimeError('Emulator did not close cleanly')
    return helper(stage)


helper('seed', wait=False)
runtime = (REPORT / 'fishbowl-runtime.log').open('w')
app = subprocess.Popen(['dotnet', str(APP)], stdout=runtime, stderr=subprocess.STDOUT, start_new_session=True)
try:
    main = window('FishBowl', app.pid)
    capture(main, 'initial-product')
    launch('x', 'after-a')
    click(window('FishBowl', app.pid), 'Save timeline', 'open-snapshot-timeline', scroll=True)
    timeline = window('Game saves and snapshot history', app.pid)
    click(timeline, 'Live link', 'select-live-save')
    click(timeline, 'Create snapshot', 'create-snapshot')
    helper('snapshot')
    capture(timeline, 'snapshot-created')
    click(timeline, 'Close', 'close-snapshot-timeline')
    launch('z', 'after-b')
    click(window('FishBowl', app.pid), 'Save timeline', 'open-restore-timeline', scroll=True)
    timeline = window('Game saves and snapshot history', app.pid)
    click(timeline, 'Manual snapshot', 'select-ui-snapshot')
    click(timeline, 'Restore', 'request-restore')
    review = window('Review save file changes', app.pid)
    capture(review, 'restore-file-review')
    click(review, 'Continue', 'accept-file-review')
    review = window('Review save restore', app.pid)
    capture(review, 'restore-destination-review')
    click(review, 'Yes', 'accept-restore')
    helper('after-restore')
    # Openbox can keep _NET_ACTIVE_WINDOW on the owner while its native modal
    # is visibly rendered. Find the owned dialog by its actual visible text.
    active = window('FishBowl', app.pid, phrase='Save restored')
    capture(active, 'restore-result')
    click(active, 'OK', 'close-restore-result')
    click(timeline, 'Close', 'close-restore-timeline')
    launch('', 'after-reopen')
    main = window('FishBowl', app.pid)
    capture(main, 'final-product')
    command('xdotool', 'windowclose', main)
    app.wait(timeout=20)
    if app.returncode != 0:
        raise RuntimeError('Product UI did not exit cleanly')
    (REPORT / 'result.json').write_text(json.dumps({'status': 'passed', 'observations': observations, 'actualUiClicks': clicks,
        'scope': 'Actual pinned FishBowl UI launch button, launch confirmation, snapshot creation and two-stage save restore; real original mGBA program and synthetic X11 input. Not installed Shoal, physical controller/audio, commercial gameplay or broad app parity.'}, indent=2) + '\n')
finally:
    if app.poll() is None:
        capture('root', 'failure-desktop')
    try:
        os.killpg(app.pid, signal.SIGTERM)
    except ProcessLookupError:
        pass
    try:
        app.wait(timeout=5)
    except subprocess.TimeoutExpired:
        os.killpg(app.pid, signal.SIGKILL)
        app.wait(timeout=5)
    runtime.close()
