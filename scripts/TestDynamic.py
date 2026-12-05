"""Package integrity and absence of fixed slot/count allocation; no native calls."""
from BuildDynamic import build_dynamic
from spawner import ROOT,load,source_bytes
from pathlib import Path
import json,struct

manifest=build_dynamic()
assert manifest['reservedSlots']==0 and manifest['mode']=='onDemand'
assert not any(x['relative'].endswith('.sobjl') for x in manifest['files'])
files={x['relative']:Path(x['source']) for x in manifest['files']}
catalog=load(ROOT/'artifacts/full-catalog.json')
templates=json.loads(files['nativePC/plugins/CSharp/MonsterSpawner/SpawnCatalog.json'].read_text(encoding='utf-8'))
assert len(templates)==manifest['templates']==len({(x['map'],x['id']) for x in templates})
originals={Path(x['native']).stem:x for x in catalog['monsters']}
for template in templates:
    if not template['objects']:
        assert template['resource']=='' and template['risk']
        continue
    native=originals[Path(template['native']).stem]
    data=source_bytes(native)
    assert files['nativePC/'+template['resource']+'.sobj'].read_bytes()==data
    expected=struct.unpack_from('<I',data,20+struct.unpack_from('<I',data,16)[0]*4)[0]
    assert template['objects']==expected and 1<=expected<=64
assert len({x['id'] for x in templates if x['objects']})==71
assert len({x['id'] for x in templates})==102
assert any(x['name']=='Fatalis' and x['objects'] and x['risk'] for x in templates)
assert any('Upstream' in x['risk'] for x in templates)
for template in templates:
    if template.get('icon'):
        assert template['icon']==f"Icons/{template['id']}.png"
        png=files['nativePC/plugins/CSharp/MonsterSpawner/'+template['icon']].read_bytes()
        assert png[:8]==b'\x89PNG\r\n\x1a\n'
        width,height=struct.unpack_from('>II',png,16)
        assert 0<width<=2048 and 0<height<=2048
assert next(x for x in templates if x['map']==101 and x['id']=='em002_00')['objects']==10
assert all('count' not in x for x in templates)
report={'passed':True,'templates':len(templates),'checks':['No stage spawn-list overlay','No reserved holders or configured counts','Every template alias byte-identical to verified native source','Native object counts retained, including ten-object Rathalos regression','Unique species/map catalog entries','Runtime creation remains unvalidated']}
(ROOT/'artifacts/verification/dynamic-package-0.5.0.json').write_text(json.dumps(report,indent=2)+'\n')
print(json.dumps(report))
