"""Native preset builder serialization checks. No deployment or profile dependency."""
import json
from pathlib import Path
import uuid
from spawner import ROOT, load, save, build, parse_list, setter_tag, source_bytes


OUT = ROOT / 'artifacts/verification' / uuid.uuid4().hex
OUT.mkdir(parents=True)
checks = []

def require(value, message):
    if not value:
        raise AssertionError(message)

def refuses(action, fragment):
    try:
        action()
    except (ValueError, RuntimeError) as error:
        require(fragment in str(error), f'Wrong refusal: {error}')
    else:
        raise AssertionError('Expected refusal: ' + fragment)

catalog = load(ROOT / 'artifacts/catalog.json')
for candidate in catalog['monsters']:
    trial = build({'schema':1, 'map':candidate['map'], 'monsters':[{'monster':candidate['id'],'count':1}]})
    require(trial['extraMonsters'] == 1 and len(trial['files']) == 2, 'Catalog candidate failed to build')
checks.append(f"All {len(catalog['monsters'])} catalogued native monster/map combinations build; this is serialization validation, not runtime compatibility")
config = OUT / 'preset.json'
save(config, {'schema':1, 'map':'st101', 'monsters':[{'monster':'em002_00','count':2}, {'monster':'em100_00','count':1}]})
many = build(config)
manifest_many = load(ROOT / 'artifacts/package.json')['manifest']
base = source_bytes(catalog['maps']['st101']['list'])
base_sig, base_rows = parse_list(base)
changed = Path(many['files'][-1]['source']).read_bytes()
sig, rows = parse_list(changed)
require(sig == base_sig and rows[:len(base_rows)] == base_rows and len(rows) == len(base_rows) + 3, 'Native list entries changed')
require(len({x['tag'] for x in many['instances']}) == 3 and len({x['resource'] for x in many['instances']}) == 3, 'Duplicate instances')
for instance, resource in zip(many['instances'], many['files']):
    monster = next(x for x in catalog['monsters'] if x['id'] == instance['monster'] and x['map'] == 'st101')
    original = source_bytes(monster)
    start, end, _ = setter_tag(original)
    actual = Path(resource['source']).read_bytes()
    require(len(actual) == len(original) and actual[:start] == original[:start] and actual[end:] == original[end:], 'Changed native location or non-tag bytes')
again = build(config)
require([x['hash'] for x in many['files']] == [x['hash'] for x in again['files']], 'Preset payload is not deterministic')
checks.append('Mixed-species/quantity preset: original list entries and every non-tag setter byte preserved; unique resources/tags; deterministic payload')
for count in (0, -1, True, 1.5, 10000):
    save(config, {'schema':1,'map':'st101','monsters':[{'monster':'em002_00','count':count}]})
    refuses(lambda: build(config), 'count' if count != 10000 else 'limit')
save(config, {'schema':1,'map':'st101','monsters':[{'monster':'not-a-monster','count':1}]})
refuses(lambda: build(config), 'no supported native spawn')
checks.append('Malformed counts, serializer overflow and unsupported monster/map refused')
untagged = next((x for x in catalog['monsters'] if setter_tag(source_bytes(x))[2] == ''), None)
if untagged:
    blank = build({'schema':1,'map':untagged['map'],'monsters':[{'monster':untagged['id'],'count':2}]})
    require(all(Path(x['source']).read_bytes() == source_bytes(untagged) for x in blank['files'][:-1]), 'Empty-tag native setter was resized or edited')
    require(len({x['resource'] for x in blank['instances']}) == 2, 'Empty-tag setter resources collide')
    checks.append('Untagged native setters preserve every byte and receive distinct resource paths')
single = build({'schema':1, 'map':'st101', 'monsters':[{'monster':'em002_00','count':1}]})
manifest_one = load(ROOT / 'artifacts/package.json')['manifest']
build()
save(OUT / 'result.json', {'passed':True, 'checks':checks, 'scope':'Builder-only validation; no game installation or profile dependency'})
print(json.dumps({'passed':True, 'checks':checks, 'report':str(OUT/'result.json')}, indent=2))
