"""Verify pinned reference commits and selected source hashes without running upstream code."""
import hashlib
import json
from pathlib import Path
import subprocess

ROOT = Path(__file__).resolve().parents[1]
lock = json.loads((ROOT / 'references.lock.json').read_text())
for entry in lock['repositories']:
    path = (ROOT / entry['path']).resolve()
    path.relative_to(ROOT / 'vendor/references')
    def git(*args):
        return subprocess.check_output(['git', '-C', str(path), *args], text=True).strip()
    assert git('rev-parse', 'HEAD') == entry['commit'], f"Wrong commit: {entry['name']}"
    assert git('remote', 'get-url', 'origin') == entry['url'], f"Wrong origin: {entry['name']}"
    assert not git('status', '--porcelain'), f"Modified checkout: {entry['name']}"
    for source in entry['selectedSources']:
        target = (path / source['path']).resolve()
        target.relative_to(path)
        assert hashlib.sha256(target.read_bytes()).hexdigest() == source['sha256'], str(target)
    print(f"Verified {entry['name']} @ {entry['commit']}: {len(entry['selectedSources'])} source hashes; clean checkout.")
print('No upstream programs or game code executed.')
