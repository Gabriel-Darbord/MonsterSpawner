"""Correlate the saved native context with reviewed late-join stack arrays.

Offline only. Reuses the minidump parser; does not attach to or write the game.
"""
import contextlib
import io
import json
import runpy
import struct
import sys
from pathlib import Path
from NativeResearch import ROOT, Snapshot

out = ROOT / 'artifacts/crashes/latejoin-20261107T205009Z'
sys.argv = ['InspectCrash.py', str(out/'game.dmp'), str(out/'report.json')]
with contextlib.redirect_stdout(io.StringIO()):
    dump = runpy.run_path(str(ROOT/'scripts/InspectCrash.py'))
context = next(c for c in dump['report']['nativeContextCandidates'] if c['rip'].get('rva') == '0xaf3f62')
regs = {name: int(value,16) for name,value in context['registers'].items()}
s = Snapshot(ROOT/'artifacts/native-research/reviewed-image')
producer = s.complete_assembly(0x1a60800)
append = s.complete_assembly(0x1bb2860)
for reviewed in ['lea rbp, [rsp - 0x70a0]', 'mov eax, 0x71a0', 'lea rcx, [rsp + 0x70]',
                 'lea rdx, [rbp + 0x90]', 'mov esi, 4', 'lea rdx, [rbp + 0x90]']:
    assert reviewed in producer, reviewed
assert 'inc qword ptr [rdi + 0xc0]' in append
batch = dump['read'](regs['rbx'],0x48)
assert batch is not None
batch_count = struct.unpack_from('<I',batch,0x40)[0]
# Producer batch object is rsp+0x70, frame rbp is rsp+0x100.
# Its DropPop array starts rbp+0x90. Entry four aliases the count.
array_base = regs['rbx'] - 0x70 + 0x100 + 0x90
counter = array_base + 0xc0
assert regs['rdi'] == 4 and regs['rcx'] == counter
counter_bytes = dump['read'](counter,8)
assert counter_bytes is not None
counter_value = struct.unpack('<Q',counter_bytes)[0]
assert counter_value == regs['rax'] == batch_count == 6
result = dict(dumpSha256=dump['report']['sha256'], faultRva='0xAF3F62',
              batchObject=hex(regs['rbx']), batchCount=batch_count,
              dropArray=hex(array_base), capacity=4, stride=0x30,
              counterAddress=hex(counter), invalidObjectAddress=hex(regs['rcx']),
              counterValue=counter_value, invalidVtable=hex(regs['rax']),
              conclusion='The fifth packet pointer aliases the six-valued DropPop counter, used as vtable 6. The native four-entry list was overrun. Other crash causes remain possible in later runs.')
(out/'drop-overflow-proof.json').write_text(json.dumps(result,indent=2)+'\n')
print(json.dumps(result,indent=2))
