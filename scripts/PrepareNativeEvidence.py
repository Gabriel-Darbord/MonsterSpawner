"""Disassemble the reviewed disk image; no game process or native calls."""
import hashlib
import json
from pathlib import Path
import struct
import sys

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / '.tools/research-python'))
import pefile
from NativeResearch import Snapshot

image = Path('C:/Program Files (x86)/Steam/steamapps/common/Monster Hunter World/MonsterHunterWorld.exe')
raw = image.read_bytes()
expected = 'c2ebbbd2c49f216d484e31a5219bed419eb1e5e7d206d02cba040a3ab79d90ea'
if hashlib.sha256(raw).hexdigest() != expected:
    raise ValueError('Unreviewed game build')
pe = pefile.PE(data=raw, fast_load=True)
output = ROOT / 'artifacts/native-research/disk-image'
output.mkdir(parents=True, exist_ok=True)
sections = []
for section in pe.sections:
    name = section.Name.rstrip(b'\0').decode()
    data = section.get_data()
    filename = name.lstrip('.') + '.bin'
    (output / filename).write_bytes(data)
    sections.append({'name':name,'rva':section.VirtualAddress,'file':filename,'bytes':len(data),
        'sha256':hashlib.sha256(data).hexdigest(),'unreadable_pages':[]})
(output/'manifest.json').write_text(json.dumps({'image_base':pe.OPTIONAL_HEADER.ImageBase,'image_path':str(image),
    'disk_exe_sha256':expected,'sections':sections},indent=2))
snapshot = Snapshot(output)
prefix = snapshot.read(0x1A6C1C0,32).hex()
disk_prefix = prefix
if not prefix.startswith('40565741574881ecc00000008b9168010000'):
    # The disk image is protected. Use only the separately hash-verified reviewed
    # runtime snapshot, never interpret the mismatching disk bytes as code.
    snapshot = Snapshot(ROOT / 'artifacts/native-research/reviewed-image')
    prefix = snapshot.read(0x1A6C1C0,32).hex()
    if not prefix.startswith('40565741574881ecc00000008b9168010000'):
        raise ValueError('Reviewed runtime creation fingerprint mismatch')
    output = ROOT / 'artifacts/native-research/holder-evidence'
    output.mkdir(exist_ok=True)
report = {'exeSha256':expected,'diskPrefixRejected':disk_prefix != prefix,'setterDispatchPrefix':prefix,'classes':{}}
for name in ('cEmSetterHolder','cEmSetter'):
    evidence = snapshot.dti_evidence(name)
    slot = evidence['dti_slots_0_to_2'][1]
    body = snapshot.complete_instructions(slot)
    candidates = [i.operands[0].imm-snapshot.base for i in body if i.mnemonic in ('jmp','call') and i.operands[0].type==2]
    evidence['factory_calls'] = candidates
    (output/(name+'-factory.asm')).write_text(snapshot.complete_assembly(slot))
    for target in candidates:
        (output/(name+f'-candidate-{target:X}.asm')).write_text(snapshot.complete_assembly(target))
    constructor = candidates[-1]
    constructor_body = snapshot.complete_instructions(constructor)
    table_lea = next(i for i in constructor_body if i.mnemonic=='lea' and i.op_str.startswith('rax, [rip'))
    table = table_lea.address+table_lea.size+table_lea.operands[1].mem.disp-snapshot.base
    destructor = struct.unpack('<Q',snapshot.read(table,8))[0]-snapshot.base
    evidence.update(instanceVtable=table,destructor=destructor,constructor=constructor,
        destructorPrefix=snapshot.read(destructor,24).hex())
    (output/(name+'-destructor.asm')).write_text(snapshot.complete_assembly(destructor))
    report['classes'][name] = evidence
(output/'creation-review.json').write_text(json.dumps(report,indent=2))
print(json.dumps(report,indent=2))
