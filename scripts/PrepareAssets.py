"""Read-only native spawn extraction/catalog; never modifies game files."""
import ctypes
import re
import uuid
from pathlib import Path
from Archive import Archive, ROOT
from spawner import sha, save, setter_tag, parse_list, encode_list, load

GAME = Path('C:/Program Files (x86)/Steam/steamapps/common/Monster Hunter World')
MAPS = {'st101': 'Ancient Forest', 'st102': 'Wildspire Waste', 'st103': 'Coral Highlands',
        'st104': 'Rotten Vale', 'st105': "Elder's Recess", 'st108': 'Hoarfrost Reach'}

def main():
    provenance = load(ROOT / '.tools/oodle/provenance.json')
    dll_path = ROOT / '.tools/oodle/oo2core_9_win64.dll'
    if sha(dll_path.read_bytes()) != provenance['sha256']:
        raise ValueError('Decompressor provenance mismatch')
    dll = ctypes.CDLL(str(dll_path))
    decode = dll.OodleLZ_Decompress
    decode.restype = ctypes.c_ssize_t
    decode.argtypes = [ctypes.c_void_p, ctypes.c_ssize_t, ctypes.c_void_p, ctypes.c_ssize_t,
        ctypes.c_int, ctypes.c_int, ctypes.c_int, ctypes.c_void_p, ctypes.c_ssize_t,
        ctypes.c_void_p, ctypes.c_void_p, ctypes.c_void_p, ctypes.c_ssize_t, ctypes.c_int]
    # Adapt native ID/name facts and known-bad filenames from the pinned Randomizer.
    reference = ROOT / 'vendor/references/MHW-Randomizer/MHW Randomizer/Data/Quest/QuestData.cs'
    ref_lock = next(x for x in load(ROOT / 'references.lock.json')['repositories'] if x['name'] == 'MHW-Randomizer')
    ref_file = next(x for x in ref_lock['selectedSources'] if x['path'] == 'MHW Randomizer/Data/Quest/QuestData.cs')
    if sha(reference.read_bytes()) != ref_file['sha256']:
        raise ValueError('Pinned Randomizer reference changed; review provenance before preparing assets')
    text = reference.read_text(encoding='utf-8-sig')
    def array(name):
        block = re.search(r'public static string\[\] ' + name + r'\s*=\s*\{(.*?)\};', text, re.S)
        if not block:
            raise ValueError('Reference metadata layout changed')
        return re.findall(r'"([^"\n]*)"', block[1])
    names, ids = array('MonsterNames')[1:], array('MonsterEmNumber')
    if len(names) != len(ids):
        raise ValueError('Reference name/ID arrays disagree')
    name_by_id = dict(zip(ids, names))
    excluded = set(array('BadSobjs') + array('BadGuidingSobjs'))
    scripted = {'em013_00', 'em104_00', 'em105_00', 'em106_00', 'em121_00', 'em125_00', 'em127_00', 'em127_01', 'em063_05'}
    archives, candidates = [], {}
    try:
        for path in sorted((GAME / 'chunk').glob('chunkG*.bin'), key=lambda p: int(p.stem[6:])):
            print('Indexing ' + path.name, flush=True)
            archive = Archive(path, decode)
            archives.append(archive)
            for name, offset, size in archive.index():
                normalized = name.replace('\\', '/').lower().lstrip('/')
                match = re.fullmatch(r'quest/enemy/boss/(em\d{3}_\d{2})_(st\d{3})_00.sobj', normalized)
                list_match = re.fullmatch(r'quest/enemy/zako/zako_(st\d{3})_00.sobjl', normalized)
                if match and match[2] in MAPS and match[1] not in scripted and Path(normalized).name not in excluded:
                    candidates[normalized] = (archive, offset, size, match[1], match[2])
                elif list_match and list_match[1] in MAPS:
                    candidates[normalized] = (archive, offset, size, None, list_match[1])
        output = ROOT / 'artifacts/game-data' / ('native-' + uuid.uuid4().hex)
        output.mkdir(parents=True, exist_ok=False)
        catalog = {'schema': 1, 'maps': {}, 'monsters': [], 'skipped': [], 'provenance': provenance,
            'reference': {'repository': ref_lock['url'], 'commit': ref_lock['commit'], 'file': ref_file}}
        for name, (archive, offset, size, monster, stage) in sorted(candidates.items()):
            if size > 1024 * 1024:
                raise ValueError('Unexpected spawn resource size')
            data = archive.read(offset, size)
            try:
                if monster:
                    setter_tag(data)
                else:
                    signature, rows = parse_list(data)
                    if not rows or any(row[2] != 0x3BF9EA01 for row in rows) or encode_list(signature, rows) != data:
                        raise ValueError('Unsupported base list convention')
            except (ValueError, IndexError) as error:
                catalog['skipped'].append({'path': name, 'reason': str(error)})
                continue
            target = output / name
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(data)
            record = {'source': str(target.relative_to(ROOT)).replace('\\', '/'), 'sha256': sha(data), 'archive': archive.path.name}
            if monster:
                catalog['monsters'].append(dict(record, id=monster, name=name_by_id.get(monster, monster), map=stage,
                    runtimeValidated=False))
            else:
                catalog['maps'][stage] = {'name': MAPS[stage], 'list': record}
        catalog['monsters'] = [x for x in catalog['monsters'] if x['map'] in catalog['maps']]
        if not any(x['id'] == 'em002_00' and x['map'] == 'st101' for x in catalog['monsters']):
            raise ValueError('Known Rathalos baseline missing')
        save(ROOT / 'artifacts/catalog.json', catalog)
        print(f"Catalogued {len(catalog['monsters'])} native monster/map combinations across {len(catalog['maps'])} maps.")
    finally:
        for archive in archives:
            archive.stream.close()
        Archive.block.cache_clear()

if __name__ == '__main__':
    main()
