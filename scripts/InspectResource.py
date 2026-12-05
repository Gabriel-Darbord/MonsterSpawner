"""Bounded read-only inspection of a trace-observed resource held by the plugin."""
import ctypes,hashlib,json,struct,sys,uuid
from ctypes import wintypes
from pathlib import Path
from spawner import ROOT,load,save

target=load(sys.argv[1]); trace=Path(sys.argv[2])
rows=[json.loads(x) for x in trace.read_text().splitlines()]
entry=next(x['data'] for x in reversed(rows) if x['kind']=='template_loaded')
resource=int(entry['resource'],16)
image=Path(target['imagePath'])
layout=load(ROOT/'artifacts/native-research/activation-evidence/layout.json')
assert image.name.lower()=='monsterhunterworld.exe' and hashlib.sha256(image.read_bytes()).hexdigest()==layout['exeSha256']
k=ctypes.WinDLL('kernel32',use_last_error=True)
k.OpenProcess.argtypes=[wintypes.DWORD,wintypes.BOOL,wintypes.DWORD];k.OpenProcess.restype=wintypes.HANDLE
k.ReadProcessMemory.argtypes=[wintypes.HANDLE,ctypes.c_void_p,ctypes.c_void_p,ctypes.c_size_t,ctypes.POINTER(ctypes.c_size_t)];k.ReadProcessMemory.restype=wintypes.BOOL
k.QueryFullProcessImageNameW.argtypes=[wintypes.HANDLE,wintypes.DWORD,wintypes.LPWSTR,ctypes.POINTER(wintypes.DWORD)];k.QueryFullProcessImageNameW.restype=wintypes.BOOL
k.CloseHandle.argtypes=[wintypes.HANDLE]
h=k.OpenProcess(0x10|0x1000,False,target['pid'])
if not h:raise ctypes.WinError(ctypes.get_last_error())
try:
    name=ctypes.create_unicode_buffer(32768);length=wintypes.DWORD(len(name))
    assert k.QueryFullProcessImageNameW(h,0,name,ctypes.byref(length)) and Path(name.value).resolve()==image.resolve()
    def read(addr,size):
        assert 0x10000<=addr<(1<<48) and 0<size<=4096
        b=ctypes.create_string_buffer(size);n=ctypes.c_size_t()
        if not k.ReadProcessMemory(h,addr,b,size,ctypes.byref(n)) or n.value!=size:raise ctypes.WinError(ctypes.get_last_error())
        return b.raw
    def ptr(addr):return struct.unpack('<Q',read(addr,8))[0]
    base=target['base'];assert read(base,2)==b'MZ'
    raw=read(resource,0xF0)
    report={'pid':target['pid'],'resource':hex(resource),'vtableRva':hex(ptr(resource)-base),'expectedVtableRva':hex(layout['resourceVtable']),
            'flags':hex(struct.unpack_from('<I',raw,0x60)[0]),'refCount':struct.unpack_from('<I',raw,0x5c)[0],
            'path':raw[0xC:0x5C].split(b'\0')[0].decode('ascii'),'raw':raw.hex(),'arrays':[],'writes':False}
    for offset in (0xA8,0xC8):
        count=struct.unpack_from('<I',raw,offset+8)[0];data=struct.unpack_from('<Q',raw,offset+24)[0]
        array={'offset':hex(offset),'count':count,'data':hex(data),'entries':[]}
        if 0<count<=32 and data:
            for i in range(count):
                obj=ptr(data+i*8);item={'object':hex(obj),'vtableRva':hex(ptr(obj)-base),'raw':read(obj,0x70).hex()}
                if offset==0xC8:
                    prototype=ptr(obj+8);item['prototype']=hex(prototype)
                    if prototype:
                        item['prototypeVtableRva']=hex(ptr(prototype)-base)
                        item['prototypePrefix']=read(prototype,0x180).hex()
                array['entries'].append(item)
        report['arrays'].append(array)
    out=ROOT/'artifacts/live'/uuid.uuid4().hex/'resource.json';save(out,report)
    print(json.dumps(report,indent=2));print(out)
finally:k.CloseHandle(h)
