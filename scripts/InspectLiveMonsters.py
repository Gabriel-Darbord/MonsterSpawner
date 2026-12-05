"""Read-only ownership inspection of a known game build while a solo quest is loaded.

No debugger attachment, injected calls, process writes, or entity wrappers.
The pool layout is derived from saved native code; actor/AI fields come from
the matching staged SPL source. Results remain observations, not a spawn API.
"""
import argparse
import ctypes
from ctypes import wintypes
import hashlib
import json
import math
from pathlib import Path
import struct

ROOT = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('target', type=Path, help='Observed pid/base/imagePath JSON from PowerShell')
parser.add_argument('output', type=Path)
args = parser.parse_args()
target = json.loads(args.target.read_text(encoding='utf-8-sig'))
output = args.output.resolve()
if output.exists() or not output.is_relative_to(ROOT / 'artifacts'):
    raise ValueError('Choose a new output inside repository artifacts')
pipeline = json.loads((ROOT / 'artifacts/native-research/creation-pipeline/pipeline.json').read_text())
image_path = Path(target['imagePath'])
if image_path.name.lower() != 'monsterhunterworld.exe' or hashlib.sha256(image_path.read_bytes()).hexdigest() != pipeline['disk_exe_sha256']:
    raise ValueError('Unexpected executable or changed build')
kernel = ctypes.WinDLL('kernel32', use_last_error=True)
kernel.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
kernel.OpenProcess.restype = wintypes.HANDLE
kernel.ReadProcessMemory.argtypes = [wintypes.HANDLE, ctypes.c_void_p, ctypes.c_void_p, ctypes.c_size_t, ctypes.POINTER(ctypes.c_size_t)]
kernel.ReadProcessMemory.restype = wintypes.BOOL
kernel.CloseHandle.argtypes = [wintypes.HANDLE]
kernel.QueryFullProcessImageNameW.argtypes = [wintypes.HANDLE, wintypes.DWORD, wintypes.LPWSTR, ctypes.POINTER(wintypes.DWORD)]
kernel.QueryFullProcessImageNameW.restype = wintypes.BOOL
handle = kernel.OpenProcess(0x10 | 0x1000, False, target['pid'])
if not handle:
    raise ctypes.WinError(ctypes.get_last_error())
try:
    name = ctypes.create_unicode_buffer(32768)
    length = wintypes.DWORD(len(name))
    if not kernel.QueryFullProcessImageNameW(handle, 0, name, ctypes.byref(length)) or Path(name.value).resolve() != image_path.resolve():
        raise ValueError('PID no longer matches expected game')
    def read(address, size):
        if not 0x10000 <= address < (1 << 48) or not 0 < size <= 4096:
            raise ValueError('Invalid bounded read')
        buffer, count = ctypes.create_string_buffer(size), ctypes.c_size_t()
        if not kernel.ReadProcessMemory(handle, address, buffer, size, ctypes.byref(count)) or count.value != size:
            raise OSError('Range no longer readable; entity may have changed')
        return buffer.raw
    def pointer(address):
        return struct.unpack('<Q', read(address, 8))[0]
    base = int(target['base'])
    if read(base, 2) != b'MZ':
        raise ValueError('Invalid module mapping')
    cache = json.loads((image_path.parent / 'nativePC/plugins/CSharp/Loader/NativeAddressCache.json').read_text())
    constructor = cache['Addresses']['Monster:Ctor']
    records = json.loads((ROOT / 'vendor/references/SharpPluginLoader/Assets/Common/AddressRecords.json').read_text())
    record = next(row for row in records if row['Name'] == 'Monster:Ctor')
    if read(constructor-record['Offset'], len(bytes.fromhex(record['Pattern']))) != bytes.fromhex(record['Pattern']):
        raise ValueError('Loader constructor signature does not match')
    manager_cell = base + pipeline['manager_singleton_cell_rva']
    manager = pointer(manager_cell)
    if not manager:
        raise ValueError('Observed manager pointer is null; quest context is not ready')
    pool = pipeline['observed_pool']
    before = read(manager+pool['offset'], pool['count']*8)
    entries, skipped = [], []
    for index, ai in enumerate(struct.unpack('<' + 'Q'*pool['count'], before)):
        if not ai:
            continue
        try:
            # AI backpointer: Monster.cs hooks use AiData + 0x138.
            actor = pointer(ai+0x138)
            # Monster.AiData, Type, Variant: same staged release's Monster.cs.
            if not actor or pointer(actor+0x12278) != ai:
                skipped.append({'slot': index, 'reason': 'candidate_did_not_match_actor_backreference'})
                continue
            monster_type = struct.unpack('<I', read(actor+0x12280, 4))[0]
            variant = struct.unpack('<I', read(actor+0x12288, 4))[0]
            # Model.Position's public SDK location. Never written.
            position = [value if math.isfinite(value) else None for value in struct.unpack('<3f', read(actor+0x160, 12))]
            actor_vtable = pointer(actor)
            tags = []
            if monster_type == 1 and variant == 0:
                # Previously verified cEmSetter->Rathalos tag-copy layout:
                # four slots, uint32 length followed by a 16-byte buffer.
                raw_tags = read(actor+0xE8, 80)
                for tag_offset in range(0, 80, 20):
                    tag_length = struct.unpack_from('<I', raw_tags, tag_offset)[0]
                    if tag_length > 15:
                        raise ValueError('Malformed native identity tag')
                    if tag_length:
                        start = tag_offset+4
                        if raw_tags[start+tag_length] != 0:
                            raise ValueError('Unterminated native identity tag')
                        tags.append(raw_tags[start:start+tag_length].decode('ascii'))
            if pointer(ai+0x138) != actor or pointer(actor+0x12278) != ai:
                skipped.append({'slot': index, 'reason': 'ownership_changed_during_read'})
                continue
            entries.append({'slot': index, 'monster_type': monster_type, 'variant': variant,
                'actor': hex(actor), 'ai': hex(ai), 'actor_vtable_rva': hex(actor_vtable-base),
                'mutual_backreference_verified': True, 'position': position, 'tags': tags})
        except (OSError, ValueError) as error:
            skipped.append({'slot': index, 'reason': type(error).__name__})
    stable = pointer(manager_cell) == manager and read(manager+pool['offset'], pool['count']*8) == before
    result = {'pid': target['pid'], 'exe_sha256': pipeline['disk_exe_sha256'],
        'manager': hex(manager), 'pool_unchanged_during_read': stable,
        'entries': entries, 'skipped': skipped,
        'limitations': 'Best-effort concurrent read, not atomic. Matching backreferences do not prove safe creation/teardown or available actor capacity.',
        'wrote_game_memory': False}
    output.mkdir(parents=True)
    (output / 'ownership.json').write_text(json.dumps(result, indent=2) + '\n')
    print(json.dumps({'matched_entries': len(entries), 'skipped_entries': len(skipped), 'stable_pool': stable,
        'monster_types': [entry['monster_type'] for entry in entries]}))
finally:
    kernel.CloseHandle(handle)

