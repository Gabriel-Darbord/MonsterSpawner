"""Read-only chunk decoder reused for MonsterSpawner native spawn extraction.

Chunk decoding/directory layout adapted from JodoZT/MHWNoChunk (MIT), itself
crediting MHVuze/WorldChunkTool. See third-party/MHWNoChunk.LICENSE.
Only the directory and blocks containing selected assets are decompressed.
"""
import argparse
import ctypes
import functools
import hashlib
import json
from pathlib import Path, PureWindowsPath
import re
import struct

ROOT = Path(__file__).resolve().parents[1]
BLOCK = 0x40000
UPSTREAM = ROOT / 'vendor/MHWNoChunk/MHWNoChunk'


class Archive:
    def __init__(self, path, decompress):
        self.path = path
        self.stream = path.open('rb')
        self.decompress = decompress
        magic, count = struct.unpack('<II', self.stream.read(8))
        if magic != 0x00504D43 or not 0 < count < 1000000:
            raise ValueError(f'Bad chunk header: {path}')
        self.blocks = []
        for _ in range(count):
            raw = self.stream.read(8)
            encoded = int.from_bytes(bytes([raw[0] >> 4]) + raw[1:3], 'little')
            size = (encoded >> 4) + (encoded & 15)
            offset = int.from_bytes(raw[3:], 'little')
            if offset + (size or BLOCK) > path.stat().st_size:
                raise ValueError('Chunk block exceeds archive')
            self.blocks.append((offset, size))
        keydata = (UPSTREAM / 'Resources/chunk.key').read_bytes()
        first, last = struct.unpack_from('<II', keydata)
        self.key_pattern = {i-1: keydata[8+i-first] for i in range(first, last+1)}
        text = (UPSTREAM / 'Chunk.cs').read_text(encoding='utf-8-sig')
        self.keys = {int(i): bytes.fromhex(value) for i, value in re.findall(r'//(\d+) ([a-f0-9]{32})', text)}
        if len(self.keys) != 16:
            raise ValueError('Upstream key layout changed')

    @functools.lru_cache(maxsize=24)
    def block(self, index):
        offset, size = self.blocks[index]
        self.stream.seek(offset)
        data = self.stream.read(size or BLOCK)
        if size:
            output = ctypes.create_string_buffer(BLOCK)
            result = self.decompress(data, len(data), output, BLOCK, 1, 0, 0, None, 0, None, None, None, 0, 3)
            if not 0 < result <= BLOCK:
                raise ValueError(f'Decompression failed: {self.path.name}, block {index}, result {result}')
            data = output.raw[:result]
        key = self.keys.get(self.key_pattern[index], self.keys[0])
        return bytes(value ^ key[i % 16] for i, value in enumerate(data))

    def read(self, offset, size):
        output = bytearray()
        while size:
            index, within = divmod(offset, BLOCK)
            block = self.block(index)
            count = min(size, len(block)-within)
            if count <= 0:
                raise ValueError('Read exceeds decompressed block')
            output.extend(block[within:within+count])
            offset += count
            size -= count
        return bytes(output)

    def index(self):
        parents, _ = struct.unpack('<II', self.read(12, 8))
        cursor = 0x100
        for _ in range(parents):
            parent = self.read(cursor, 0x54)
            cursor += 0x54
            count = struct.unpack_from('<i', parent, 0x50)[0]
            if not 0 <= count < 1000000:
                raise ValueError('Invalid directory count')
            for _ in range(count):
                entry = self.read(cursor, 0xB8)
                cursor += 0xB8
                size, offset, kind = struct.unpack_from('<qqi', entry, 0xA0)
                if kind in (0, 2):
                    path = entry[:0x50 if kind == 2 else 0xA0].split(b'\0', 1)[0].decode('ascii')
                    if size < 0 or offset < 0 or offset + size > len(self.blocks) * BLOCK:
                        raise ValueError(f'Asset index exceeds archive: {path}, offset={offset}, size={size}')
                    yield path, offset, size


