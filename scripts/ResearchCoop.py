"""Extract current-build native packet serializers, without sending packets."""
from NativeResearch import ROOT,Snapshot
import re,json,struct
s=Snapshot(ROOT/'artifacts/native-research/reviewed-image')
out=ROOT/'artifacts/native-research/coop';out.mkdir(exist_ok=True)
names=['cPacketEmRepop','cPacketEmLateJoinNotice','cPacketEmLateJoinHoldEm','cPacketEmLateJoinSync','cPacketEmLateJoinSetupEnd','cPacketEmLateJoinSyncDeleted','cPacketQuestBossLoadDone','cPacketQuestLotExtraEnemy']
packets=[]
for name in names:
    e=s.dti_evidence(name);factory=e['dti_slots_0_to_2'][1]
    body=s.complete_instructions(factory)
    tables=[i for i in body if i.mnemonic=='lea' and i.op_str.startswith('rax, [rip')]
    if not tables:raise ValueError('No inline packet vtable: '+name)
    i=tables[-1];table=i.address+i.size+i.operands[1].mem.disp-s.base
    slots=[x-s.base for x in struct.unpack('<8Q',s.read(table,64))]
    (out/(name+'-factory.asm')).write_text(s.complete_assembly(factory))
    for slot in (5,6,7):(out/(name+f'-slot{slot}.asm')).write_text(s.complete_assembly(slots[slot]))
    packets.append({'name':name,'vtable':table,'serialize':slots[6],'serializePrefix':s.read(slots[6],32).hex(),'sizeFunction':slots[5],'deserialize':slots[7]})
text=(ROOT/'vendor/references/MHW_Research/dti_prop_dump_MHW_15_11_00.h').read_text(encoding='utf-8-sig')
packet_names=sorted(set(re.findall(r'^class (cPacket\w+)',text,re.M)))
report={'exeSha256':s.manifest['disk_exe_sha256'],'packets':packets,'packetNames':packet_names,
        'scope':'Observe actual game serializer calls and bounded bytes only; no fabricated or replayed native packets.'}
# The native late-join producer constructs four 0x30-byte DropPop packets
# at rbp+0x90 with count at rbp+0x150. Its sole append helper has no bound.
append=0x1bb2860
refs=s.direct_calls(append)
assert len(refs)==1 and refs[0]['call_rva']==0x1a60b16
producer=s.complete_assembly(0x1a60800)
assert 'mov esi, 4' in producer and 'lea rdx, [rbp + 0x90]' in producer
body=s.complete_assembly(append)
assert 'inc qword ptr [rdi + 0xc0]' in body
assert 'mov qword ptr [rdi + rcx*8 - 0x28], rax' in body
(out/'latejoin-drop-producer.asm').write_text(producer)
(out/'latejoin-drop-append.asm').write_text(body)
report['lateJoinDropPop']={'append':append,'prefix':s.read(append,32).hex(),'capacity':4,'countOffset':0xc0,'stride':0x30,'callSites':refs}
(out/'layout.json').write_text(json.dumps(report,indent=2)+'\n')
print(f'Reviewed {len(packets)} native packet types and {len(packet_names)} class names.')
