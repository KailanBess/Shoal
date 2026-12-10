#!/usr/bin/env python3
"""Collect conservative Arch tracker comparisons for a retained image inventory.

This report is not a complete vulnerability audit or a release approval.
"""
import argparse
from collections import Counter
from datetime import datetime, timezone
import hashlib
import json
from pathlib import Path
import re
import subprocess
import urllib.request

FEED = 'https://security.archlinux.org/all.json'
LIMIT = 8 * 1024 * 1024
TOKEN = re.compile(r'[A-Za-z0-9][A-Za-z0-9:._+~\-]{0,255}\Z')


def inventory(text):
    result = {}
    if len(text) > LIMIT:
        raise ValueError('Oversized native inventory')
    for line in text.splitlines():
        fields = line.split()
        if len(fields) != 2 or any(not TOKEN.fullmatch(value) for value in fields):
            raise ValueError('Malformed package inventory')
        name, version = fields
        if name in result:
            raise ValueError('Duplicate package inventory entry')
        result[name] = version
    if not result or len(result) > 20000:
        raise ValueError('Empty or oversized package count')
    return result


def vercmp(left, right):
    # Exact native libalpm ordering, including epochs and package releases.
    answer = subprocess.run(['vercmp', left, right], capture_output=True, text=True,
                            check=True, timeout=5).stdout.strip()
    if answer not in ('-1', '0', '1'):
        raise ValueError('Invalid native version comparison')
    return int(answer)


def compare(packages, groups, comparator=vercmp):
    if not isinstance(groups, list) or not 1 <= len(groups) <= 20000:
        raise ValueError('Invalid tracker groups')
    matches, covered = [], set()
    for group in groups:
        if (not isinstance(group, dict) or not re.fullmatch(r'AVG-[0-9]+', group.get('name', ''))
                or not isinstance(group.get('packages'), list)
                or not 1 <= len(group['packages']) <= 100
                or not all(isinstance(p, str) and TOKEN.fullmatch(p) for p in group['packages'])
                or group.get('status') not in ('Fixed', 'Not affected', 'Vulnerable', 'Unknown')
                or not isinstance(group.get('issues'), list) or len(group['issues']) > 1000
                or not all(isinstance(c, str) and re.fullmatch(r'CVE-[0-9]{4}-[0-9]+', c) for c in group['issues'])
                or not isinstance(group.get('affected'), str) or not TOKEN.fullmatch(group['affected'])
                or (group.get('fixed') is not None and
                    (not isinstance(group['fixed'], str) or not TOKEN.fullmatch(group['fixed'])))):
            raise ValueError('Malformed tracker group')
        for name in group['packages']:
            if name not in packages:
                continue
            covered.add(name)
            fixed = group.get('fixed')
            # "Affected" records an observed version, not a proven lower bound.
            # A newer installed version or global "Not affected" label alone
            # cannot resolve a record whose fixed bound is absent.
            if fixed is None:
                classification = 'requires-upstream-review-no-fixed-bound'
            elif comparator(packages[name], fixed) >= 0:
                classification = 'at-or-after-tracker-fixed-version'
            else:
                classification = 'installed-before-tracker-fixed-version'
            matches.append({'group': group['name'], 'package': name, 'installed': packages[name],
                            'trackerStatus': group['status'], 'affected': group['affected'], 'fixed': fixed,
                            'severity': group.get('severity'), 'issues': group['issues'],
                            'classification': classification,
                            'url': 'https://security.archlinux.org/' + group['name']})
    variants = [{'package': name, 'installed': version,
                 'reason': 'Distribution variant needs upstream mapping and patch review; exact-name Arch matches do not cover it'}
                for name, version in packages.items() if 'cachyos' in name or name.endswith('-shoal')]
    return {'packageCount': len(packages), 'exactNameMatchedPackages': len(covered),
            'classificationCounts': dict(Counter(row['classification'] for row in matches)),
            'matches': matches, 'packagesWithoutExactTrackerMatches': sorted(set(packages) - covered),
            'distributionVariantsRequiringReview': variants, 'completeVulnerabilityAudit': False,
            'releaseApproved': False,
            'scope': 'Retained image inventory and bounded Arch tracker snapshot only. Missing entries, stale/absent fixed bounds, CachyOS variants, custom packages, bundled dependencies, firmware and patch provenance need independent review. A completed workflow means report collection, not an all-clear.'}


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('inventory', type=Path)
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    with args.inventory.open('rb') as stream:
        raw_inventory = stream.read(LIMIT + 1)
    if len(raw_inventory) > LIMIT:
        raise ValueError('Oversized native inventory')
    with urllib.request.urlopen(FEED, timeout=60) as response:
        if response.status != 200 or not response.url.startswith('https://'):
            raise ValueError('Tracker HTTPS retrieval failed')
        raw_feed = response.read(LIMIT + 1)
    if len(raw_feed) > LIMIT:
        raise ValueError('Oversized tracker feed')
    value = compare(inventory(raw_inventory.decode('utf-8')), json.loads(raw_feed))
    value.update({'schemaVersion': 1, 'checkedAt': datetime.now(timezone.utc).isoformat(),
                  'inventorySha256': hashlib.sha256(raw_inventory).hexdigest(),
                  'trackerUrl': FEED, 'trackerSha256': hashlib.sha256(raw_feed).hexdigest()})
    args.output.mkdir(parents=True, exist_ok=False)
    (args.output / 'arch-tracker.json').write_bytes(raw_feed)
    (args.output / 'iso-packages.txt').write_bytes(raw_inventory)
    (args.output / 'report.json').write_text(json.dumps(value, indent=2) + '\n', encoding='utf-8')
    print(json.dumps({k: value[k] for k in ('packageCount', 'exactNameMatchedPackages', 'classificationCounts', 'completeVulnerabilityAudit', 'releaseApproved')}))
