"""Summarize local creation evidence; never loads/invokes game code."""
from pathlib import Path
from spawner import ROOT, load, save, sha

sdk = ROOT / 'vendor/references/SharpPluginLoader/SharpPluginLoader.Core'
native = ROOT / 'artifacts/native-research/creation-pipeline'
pipeline = load(native / 'pipeline.json')
resource = (sdk / 'ResourceManager.cs').read_text(encoding='utf-8-sig')
dti = (sdk / 'MtDti.cs').read_text(encoding='utf-8-sig')
monster = (sdk / 'Entities/Monster.cs').read_text(encoding='utf-8-sig')
assert 'GetResource<T>' in resource and 'CreateInstance<T>' in dti
assert pipeline['safe_to_invoke'] is False
report = {
    'scope': 'Static/source evidence only. No live creation/destruction calls.',
    'sdkCommit': 'e9ebb5989e4b8288d7461ed50907ebefb2ac40d2',
    'gameExeSha256': pipeline['disk_exe_sha256'],
    'confirmed': [
        'SDK can load/retrieve a resource by DTI/path; loading a setter resource is not spawning its actor.',
        'SDK generic DTI creation allocates an object; it does not establish full monster/stage registration.',
        'Normal setter dispatch invokes separate actor and AI creation helpers and additional per-instance initialization.',
    ],
    'blockingUnknowns': pipeline['unresolved'],
    'currentProduct': 'Preset generator: extra native setters become active when a map loads.',
    'dynamicProduct': 'In-map menu spawning through a validated normal setter/stage lifecycle, with per-spawn cleanup and capacity checks.',
    'nextWork': 'Trace normal setter activation/registration and partial-failure cleanup before invoking a runtime creation path. Do not treat Monster:Ctor or resource loading as a complete spawn API.',
    'runtimeSpawnImplemented': False,
    'hashes': {str(path.relative_to(ROOT)).replace('\\','/'):sha(path.read_bytes()) for path in
        [sdk/'ResourceManager.cs',sdk/'MtDti.cs',sdk/'Entities/Monster.cs',native/'pipeline.json',native/'setter-dispatch.asm',native/'manager-dispatch.asm']},
}
save(ROOT / 'artifacts/native-research/dynamic-spawn-review.json', report)
print('Dynamic spawning is not implemented: normal stage/instance registration and cleanup remain unverified.')
