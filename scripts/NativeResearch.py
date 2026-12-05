"""Offline helpers for observed code snapshots. Addresses are evidence, never callable APIs."""
import bisect
import json
import functools
import hashlib
from pathlib import Path
import struct
import sys

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / '.tools/research-python'))
import capstone
import pefile


class Snapshot:
    def __init__(self, path):
        self.path = Path(path)
        self.manifest = json.loads((self.path / 'manifest.json').read_text())
        self.base = self.manifest['image_base']
        self.sections = {s['name']: (s, (self.path / s['file']).read_bytes()) for s in self.manifest['sections']}
        for metadata, data in self.sections.values():
            if hashlib.sha256(data).hexdigest() != metadata['sha256']:
                raise ValueError('Snapshot section hash mismatch')
        if hashlib.sha256(Path(self.manifest['image_path']).read_bytes()).hexdigest() != self.manifest['disk_exe_sha256']:
            raise ValueError('Executable changed since snapshot; PE metadata cannot be reused')
        self.text_rva = self.sections['.text'][0]['rva']
        self.text = self.sections['.text'][1]
        pe = pefile.PE(self.manifest['image_path'], fast_load=True)
        directory = pe.OPTIONAL_HEADER.DATA_DIRECTORY[3]
        table = self.read(directory.VirtualAddress, directory.Size)
        self.functions = [struct.unpack_from('<III', table, i) for i in range(0, len(table)-11, 12)]
        self.starts = [row[0] for row in self.functions]
        if self.starts != sorted(self.starts):
            raise ValueError('Exception directory is not sorted')
        self.disassembler = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64)
        self.disassembler.detail = True

    def read(self, rva, size):
        for metadata, data in self.sections.values():
            offset = rva - metadata['rva']
            if 0 <= offset and offset + size <= len(data):
                for page in metadata['unreadable_pages']:
                    if rva < page['rva'] + page['bytes'] and rva + size > page['rva']:
                        raise ValueError('Attempt to analyze an unreadable snapshot page')
                return data[offset:offset+size]
        raise ValueError(f'RVA outside snapshot sections: 0x{rva:X}')

    def function(self, rva):
        index = bisect.bisect_right(self.starts, rva) - 1
        if index >= 0 and self.functions[index][0] <= rva < self.functions[index][1]:
            return self.functions[index]
        return None

    def instructions(self, rva):
        function = self.function(rva)
        if function is None:
            # Leaf functions may have no unwind record. This is only a bounded
            # prefix; stop at the first return/tail jump, without asserting a full CFG.
            prefix = []
            for instruction in self.disassembler.disasm(self.read(rva, 128), self.base+rva):
                prefix.append(instruction)
                if instruction.mnemonic in ('ret', 'jmp'):
                    break
            return prefix
        start, end, _ = function
        return list(self.disassembler.disasm(self.read(start, end-start), self.base+start))

    def assembly(self, rva):
        note = '; Bounded leaf prefix; no unwind-table extent.\n' if self.function(rva) is None else ''
        return note + '\n'.join(f'{ins.address-self.base:08X}: {ins.bytes.hex():<24} {ins.mnemonic} {ins.op_str}'
                         for ins in self.instructions(rva)) + '\n'

    @functools.lru_cache(maxsize=None)
    def unwind_root(self, function):
        header = self.read(function[2], 4)
        if header[0] >> 3 & 4:
            offset = function[2] + 4 + ((header[2]+1) & ~1)*2
            parent = struct.unpack('<III', self.read(offset, 12))
            if parent == function:
                raise ValueError('Cyclic chained unwind entry')
            return self.unwind_root(parent)
        return function

    def complete_instructions(self, rva):
        function = self.function(rva)
        if function is None:
            return self.instructions(rva)
        if not hasattr(self, 'unwind_groups'):
            self.unwind_groups = {}
            for item in self.functions:
                self.unwind_groups.setdefault(self.unwind_root(item), []).append(item)
        fragments = self.unwind_groups[self.unwind_root(function)]
        result = []
        for start, end, _ in sorted(fragments):
            result.extend(self.disassembler.disasm(self.read(start, end-start), self.base+start))
        return result

    def complete_assembly(self, rva):
        return '; Union of PE unwind fragments sharing a chained root; not a recovered high-level CFG.\n' + '\n'.join(
            f'{ins.address-self.base:08X}: {ins.bytes.hex():<24} {ins.mnemonic} {ins.op_str}'
            for ins in self.complete_instructions(rva)) + '\n'

    def direct_calls(self, target):
        result = []
        cursor = 0
        while True:
            offset = self.text.find(b'\xe8', cursor)
            if offset < 0 or offset + 5 > len(self.text):
                return result
            cursor = offset + 1
            call_rva = self.text_rva + offset
            if call_rva + 5 + struct.unpack_from('<i', self.text, offset+1)[0] != target:
                continue
            function = self.function(call_rva)
            if function and any(ins.address-self.base == call_rva and ins.mnemonic == 'call'
                                for ins in self.instructions(call_rva)):
                result.append({'call_rva': call_rva, 'function_rva': function[0]})

    def lea_references(self, target):
        result = []
        cursor = 0
        while True:
            offset = self.text.find(b'\x8d', cursor+1)
            if offset < 1 or offset + 6 > len(self.text):
                return result
            cursor = offset
            if not (0x48 <= self.text[offset-1] <= 0x4f and self.text[offset+1] & 0xc7 == 5):
                continue
            rva = self.text_rva + offset - 1
            if rva + 7 + struct.unpack_from('<i', self.text, offset+2)[0] != target:
                continue
            function = self.function(rva)
            if function and any(ins.address-self.base == rva and ins.mnemonic == 'lea'
                                for ins in self.instructions(rva)):
                result.append({'instruction_rva': rva, 'function_rva': function[0]})

    def find_string(self, value):
        metadata, data = self.sections['.rdata']
        needle = value.encode('ascii') + b'\0'
        matches = []
        cursor = 0
        while True:
            offset = data.find(needle, cursor)
            if offset < 0:
                return matches
            matches.append(metadata['rva']+offset)
            cursor = offset + 1

    def dti_evidence(self, name):
        strings = self.find_string(name)
        refs = [ref for string in strings for ref in self.lea_references(string)]
        if len(refs) != 1:
            raise ValueError('DTI initialization reference is not unique')
        instructions = self.instructions(refs[0]['function_rva'])
        # This exact initialization pattern is observed in the snapshot, not a generic spawn contract.
        vtable_lea = next(ins for ins in instructions if ins.mnemonic == 'lea' and ins.op_str.startswith('rax, [rip'))
        vtable_rva = vtable_lea.address + vtable_lea.size + vtable_lea.operands[1].mem.disp - self.base
        slots = [address-self.base for address in struct.unpack('<3Q', self.read(vtable_rva, 24))]
        return {'class': name, 'string_rvas': strings, 'initialization': refs[0],
                'dti_vtable_rva': vtable_rva, 'dti_slots_0_to_2': slots}


if __name__ == '__main__':
    snapshot = Snapshot(ROOT / 'artifacts/native-research/startup-20261105')
    output = snapshot.path / 'spawn-evidence'
    output.mkdir(exist_ok=True)
    cache = json.loads((snapshot.path / 'loader-address-cache.json').read_text())
    constructor = cache['Addresses']['Monster:Ctor'] - snapshot.base
    calls = snapshot.direct_calls(constructor)
    dti = [snapshot.dti_evidence(name) for name in ('uEm002', 'cEmSetter', 'sEnemy')]
    for item in dti:
        name = item['class']
        (output / f'{name}-dti-init.asm').write_text(snapshot.assembly(item['initialization']['function_rva']))
        for slot in (1, 2):
            rva = item['dti_slots_0_to_2'][slot]
            (output / f'{name}-dti-slot{slot}.asm').write_text(snapshot.assembly(rva))
    result = {'constructor_rva': constructor, 'verified_direct_call_sites': calls, 'dti_classes': dti,
        'limitations': 'Snapshot-specific evidence only. Function boundaries use PE unwind entries; indirect calls and unlisted leaf functions are not reconstructed.'}
    (output / 'summary.json').write_text(json.dumps(result, indent=2) + '\n')
    print(json.dumps({'direct_ctor_calls': len(calls), 'dti_classes': dti}, indent=2))
