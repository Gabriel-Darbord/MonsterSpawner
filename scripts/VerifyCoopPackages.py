"""Verify staged controls and preserved stable bytes without deploying anything."""
import json
from pathlib import Path
from spawner import ROOT, load, save, sha

stable = load(ROOT/'artifacts/stable-release.json')
stable_manifest = load(load(stable['packagePointer'])['manifest'])
release = Path(stable['release'])
assert sha((release/'source.zip').read_bytes()) == load(release/'release.json')['sourceZipSha256']
reports = []
contents = {}
for name,pointer in [('stable',stable['packagePointer']),
                     ('coop-lab',ROOT/'artifacts/coop-lab/package.json'),
                     ('coop-lab-observer',ROOT/'artifacts/coop-lab-observer/package.json')]:
    manifest = load(load(pointer)['manifest'])
    files = manifest['files']
    assert len({f['relative'].lower() for f in files}) == len(files)
    for entry in files:
        assert sha(Path(entry['source']).read_bytes()) == entry['hash'], entry['relative']
    contents[name] = {entry['relative']: entry for entry in files}
    if name != 'stable':
        settings_entry = next(f for f in files if f['relative'].endswith('/CoopLab.settings.json'))
        settings = load(settings_entry['source'])
        assert settings['NativeSerializerHooks'] == (name=='coop-lab-observer')
        assert settings['GuardLateJoinDropPop'] is True
        dll = next(f for f in files if f['relative'].endswith('/MonsterSpawner.dll'))
        assert dll['hash'] == sha((ROOT/'artifacts/coop-lab/runtime/MonsterSpawner.dll').read_bytes())
    reports.append(dict(name=name,version=manifest['version'],files=len(files),hashesVerified=True))
a,b=contents['coop-lab'],contents['coop-lab-observer']
assert a.keys()==b.keys()
different = [name for name in a if a[name]['hash']!=b[name]['hash']]
assert different==['nativePC/plugins/CSharp/MonsterSpawner/CoopLab.settings.json']
report=dict(packages=reports,onlyVariantDifference=different,stableSourceZipVerified=True,
            installed=False,runtimeValidated=False,
            limitations=['Drop guard runtime behavior unvalidated','Extra-monster replication not implemented','Excess DropPop state omitted on overflow'])
save(ROOT/'artifacts/verification/coop-lab4-packages.json',report)
print(json.dumps(report,indent=2))
