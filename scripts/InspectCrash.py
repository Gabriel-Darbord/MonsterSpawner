"""Read a Windows minidump locally; no debugger attachment or game writes."""
import hashlib,json,struct,sys
from pathlib import Path
from spawner import save

path=Path(sys.argv[1]);out=Path(sys.argv[2]);d=path.read_bytes()
def u32(p):return struct.unpack_from('<I',d,p)[0]
def u64(p):return struct.unpack_from('<Q',d,p)[0]
assert d[:4]==b'MDMP'
streams={}
for i in range(u32(8)):
    p=u32(12)+12*i;streams[u32(p)]=(u32(p+8),u32(p+4))
modules=[]
if 4 in streams:
    start=streams[4][0]
    for i in range(u32(start)):
        p=start+4+i*108;n=u32(p+20)
        modules.append({'base':u64(p),'size':u32(p+8),'name':d[n+4:n+4+u32(n)].decode('utf-16-le')})
def locate(addr):
    m=next((m for m in modules if m['base']<=addr<m['base']+m['size']),None)
    return {'address':hex(addr),'module':Path(m['name']).name,'rva':hex(addr-m['base'])} if m else {'address':hex(addr)}
r=streams[6][0];c=u32(r+164)
registers={name:u64(c+120+8*i) for i,name in enumerate(['rax','rcx','rdx','rbx','rsp','rbp','rsi','rdi','r8','r9','r10','r11','r12','r13','r14','r15','rip'])}
ranges=[]
if 5 in streams:
    p=streams[5][0]
    for i in range(u32(p)):
        x=p+4+16*i;ranges.append((u64(x),u32(x+8),u32(x+12)))
if 9 in streams:
    p=streams[9][0];offset=u64(p+8)
    for i in range(u64(p)):
        x=p+16+16*i;size=u64(x+8);ranges.append((u64(x),size,offset));offset+=size
if 3 in streams:
    p=streams[3][0]
    for i in range(u32(p)):
        x=p+4+48*i;ranges.append((u64(x+24),u32(x+32),u32(x+36)))
def read(addr,size):
    for start,length,offset in ranges:
        if start<=addr and addr+size<=start+length:return d[offset+addr-start:offset+addr-start+size]
    return None
stack_range=next((r for r in ranges if r[0]<=registers['rsp']<r[0]+r[1]),None)
stack=read(registers['rsp'],min(16384,stack_range[0]+stack_range[1]-registers['rsp'])) if stack_range else b''
stack=stack or b''
stack_candidates=[]
for i in range(0,len(stack)-7,8):
    address=struct.unpack_from('<Q',stack,i)[0];where=locate(address)
    if 'module' in where:stack_candidates.append({'stackOffset':hex(i),**where})
report={'dump':str(path),'sha256':hashlib.sha256(d).hexdigest(),'threadId':u32(r),'code':hex(u32(r+8)),
        'exception':locate(u64(r+24)),'parameters':[hex(u64(r+40+8*i)) for i in range(min(u32(r+32),15))],
        'registers':{k:hex(v) for k,v in registers.items()},'stackCandidates':stack_candidates,
        'note':'Stack candidates are pointer values, not an unwound call stack.','streams':list(streams),
        'nearFault':(read(registers['rip']-32,96) or b'').hex()}
# Fatal managed propagation may hide the original native access violation.
# Preserve candidates only; this scan is not a native stack unwinder.
original=[];cursor=0
while True:
    cursor=d.find(b'\x05\x00\x00\xc0',cursor+1)
    if cursor<0:break
    if cursor+56<=len(d) and u32(cursor+24)==2:
        address=locate(u64(cursor+16))
        if 'module' in address:
            original.append({'fileOffset':hex(cursor),'exception':address,'operation':hex(u64(cursor+32)),'badAddress':hex(u64(cursor+40))})
report['originalExceptionCandidates']=original
contexts=[]
block=next((r for r in ranges if r[0]<=registers['rsp']<r[0]+r[1]),None)
if block:
    start,size,offset=block
    for p in range(offset,offset+size-256,8):
        flags=u32(p+48)
        if flags&0xffff0000!=0x100000 or flags&3!=3:continue
        location=locate(u64(p+248))
        if location.get('module','').lower()=='monsterhunterworld.exe':
            contexts.append({'address':hex(start+p-offset),'flags':hex(flags),'rip':location,
                'registers':{name:hex(u64(p+120+8*i)) for i,name in enumerate(registers)}})
report['nativeContextCandidates']=contexts
save(out,report);print(json.dumps(report,indent=2))
