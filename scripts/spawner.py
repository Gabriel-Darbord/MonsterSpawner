"""Native-location spawn preset builder. No game writes or injected calls."""
import hashlib
import json
from pathlib import Path, PurePosixPath
import struct
import re
import uuid

ROOT = Path(__file__).resolve().parents[1]

def sha(data):
    return hashlib.sha256(data).hexdigest()

def load(path):
    return json.loads(Path(path).read_text(encoding='utf-8-sig'))

def save(path, value):
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_name(path.name + '.' + uuid.uuid4().hex + '.tmp')
    temporary.write_text(json.dumps(value, indent=2, ensure_ascii=False) + '\n', encoding='utf-8')
    temporary.replace(path)

def relative(value):
    if not isinstance(value, str) or '\\' in value or ':' in value or '\x00' in value:
        raise ValueError('Invalid relative resource path')
    path = PurePosixPath(value)
    if path.is_absolute() or any(p in ('', '.', '..') for p in value.split('/')):
        raise ValueError('Resource path must remain inside its root')
    return str(path)

def parse_list(data):
    signature, kind, count = struct.unpack_from('<III', data)
    if kind != 10 or count > 10000:
        raise ValueError('Unsupported spawn-list header/count')
    cursor, entries = 12, []
    for _ in range(count):
        attr, index, resource_type = struct.unpack_from('<IiI', data, cursor)
        cursor += 12
        resource = ''
        if resource_type:
            end = data.index(0, cursor)
            resource = data[cursor:end].decode('ascii')
            cursor = end + 1
        tail, = struct.unpack_from('<I', data, cursor)
        cursor += 4
        entries.append((attr, index, resource_type, resource, tail))
    if cursor != len(data):
        raise ValueError('Unexpected spawn-list tail')
    return signature, entries

def encode_list(signature, entries):
    result = bytearray(struct.pack('<III', signature, 10, len(entries)))
    for attr, index, resource_type, resource, tail in entries:
        result.extend(struct.pack('<IiI', attr, index, resource_type))
        if resource_type:
            result.extend(resource.encode('ascii') + b'\0')
        result.extend(struct.pack('<I', tail))
    return bytes(result)

def setter_tag(data):
    # Serialized cEmSetter prefix documented by DaveuRrr/MHW_Research.
    if len(data) < 32 or struct.unpack_from('<I', data, 4)[0] != 6451059 or data.count(b'cEmSetter\0') != 1:
        raise ValueError('Expected exactly one documented cEmSetter')
    links = struct.unpack_from('<I', data, 16)[0]
    cursor = 24 + links * 4
    end = data.index(0, cursor + 4)
    if data[cursor + 4:end] != b'cEmSetter':
        raise ValueError('First object is not cEmSetter')
    cursor = end + 1 + 4 + 36
    cursor = data.index(0, cursor) + 1 + 22
    end = data.index(0, cursor)
    tag = data[cursor:end].decode('ascii')
    if tag and (not 8 <= len(tag) <= 15 or not re.fullmatch(r'em\d{3}_\d{2}(?:_\d{1,3})?', tag)):
        raise ValueError(f'Unexpected native monster tag: {tag!r}')
    return cursor, end, tag

def source_bytes(entry):
    path = (ROOT / relative(entry['source'])).resolve()
    path.relative_to(ROOT / 'artifacts/game-data')
    data = path.read_bytes()
    if sha(data) != entry['sha256']:
        raise ValueError(f'Source hash changed: {path.name}')
    return data

def build(config_path=None, output_parent=None):
    config = config_path if isinstance(config_path, dict) else load(config_path or ROOT / 'config.json')
    if config.get('onDemand'):
        from BuildDynamic import build_dynamic
        return build_dynamic()
    catalog = load(ROOT / 'artifacts/catalog.json')
    if config.get('schema') != 1:
        raise ValueError('Unsupported preset schema')
    stage = config['map']
    if stage not in catalog['maps']:
        raise ValueError('Select a supported map from the catalog')
    selected = config['monsters']
    if not isinstance(selected, list) or not selected:
        raise ValueError('Select at least one monster; use Play to disable spawns')
    dynamic = config.get('dynamicProof', False)
    if dynamic and (stage != 'st101' or any(x['monster'] != 'em002_00' for x in selected)):
        raise ValueError('The first dynamic proof supports base Rathalos in Ancient Forest only')
    template = source_bytes(catalog['maps'][stage]['list'])
    signature, entries = parse_list(template)
    if encode_list(signature, entries) != template:
        raise ValueError('Base spawn list did not round-trip')
    total = 0
    choices = []
    for selection in selected:
        count = selection['count']
        if type(count) is not int or count < 1:
            raise ValueError('Each extra count must be a positive integer')
        total += count
        if total + len(entries) > 10000:
            raise ValueError('Preset exceeds the serializer list limit; this is not a proven engine capacity')
        candidates = [x for x in catalog['monsters'] if x['id'] == selection['monster'] and x['map'] == stage]
        if not candidates:
            raise ValueError(f"{selection['monster']} has no supported native spawn on {stage}")
        choices.append((candidates[0], count))
    if dynamic and total > 5:
        raise ValueError('The first dynamic proof has at most five prepared native slots')
    package = (output_parent or ROOT / 'artifacts/builds') / uuid.uuid4().hex
    package.mkdir(parents=True, exist_ok=False)
    files, instances = [], []
    def emit(path, data):
        destination = package / relative(path)
        destination.parent.mkdir(parents=True, exist_ok=True)
        with destination.open('xb') as stream:
            stream.write(data)
        files.append({'relative': path, 'source': str(destination), 'hash': sha(data)})
    for monster, count in choices:
        data = source_bytes(monster)
        start, end, original_tag = setter_tag(data)
        for _ in range(count):
            number = len(instances)
            # Empty native tags remain empty: resource paths still distinguish
            # the setters, and we do not resize an unverified serialized object.
            tag = 'msp_' + format(number, f'0{end-start-4}x') if original_tag else ''
            resource = f'quest/enemy/boss/msp_{stage}_{number:08x}'
            modified = data[:start] + tag.encode('ascii') + data[end:]
            if len(modified) != len(data) or modified[:start] != data[:start] or modified[end:] != data[end:]:
                raise ValueError('Setter changed outside the unique tag')
            emit('nativePC/' + resource + '.sobj', modified)
            entries.append((1, 1, 0x3BF9EA01, resource.replace('/', '\\'), 0))
            instances.append({'monster': monster['id'], 'name': monster['name'], 'tag': tag,
                'nativeTag': original_tag, 'resource': resource, 'originalSetter': monster['source']})
    emit(f'nativePC/quest/enemy/zako/zako_{stage}_00.sobjl', encode_list(signature, entries))
    if dynamic:
        runtime = ROOT / 'artifacts/runtime'
        for name in ('MonsterSpawner.dll','MonsterSpawner.settings.json','RuntimeLayout.json'):
            emit('nativePC/plugins/CSharp/MonsterSpawner/' + name, (runtime/name).read_bytes())
    result = {'schema': 1, 'packageKind': 'MonsterSpawner', 'version': '0.2.1' if dynamic else '0.1.0', 'map': stage,
        'dynamicProof':dynamic,
        'mapName': catalog['maps'][stage]['name'], 'extraMonsters': total, 'instances': instances, 'files': files,
        'runtimeValidated': False, 'limitations': 'Native locations preserved. Dynamic proof releases prepared native slots after map load; it is not arbitrary live resource creation or unlimited capacity.' if dynamic else 'Native locations preserved. Counts/species require runtime validation; not unlimited capacity or live spawning.'}
    save(package / 'manifest.json', result)
    save(ROOT / 'artifacts/package.json', {'manifest': str(package / 'manifest.json')})
    return result

if __name__ == '__main__':
    try:
        result = build()
        if result.get('mode') != 'onDemand':
            print(f"Built {result['extraMonsters']} extra monster(s) on {result['mapName']}; {len(result['files'])} files. Not installed.")
    except (ValueError, KeyError, OSError, struct.error) as error:
        raise SystemExit(str(error))
