"""Review normal whole-resource activation and removal in the verified snapshot."""
from NativeResearch import ROOT, Snapshot
import json
s = Snapshot(ROOT/'artifacts/native-research/reviewed-image')
out = ROOT/'artifacts/native-research/activation-evidence'
out.mkdir(exist_ok=True)
functions = {'activate':0x2108650,'deactivate':0x2108450,'registerResource':0x1B7E530,
             'registerHolder':0x1B7E9F0,'removeResource':0x1B7E700,'unitBegin':0x1B7DEB0,
             'unitEnd':0x1B7D950,'holderFactory':0x1A7CD00,'dispatch':0x1A6C1C0,
             'lifeAllocate':0x1AAE2B0,'lifeReset':0x1AAE5D0,'lifeGetter':0x1AAF5A0,'desireDispatch':0x1A6BBD0,
             'mapMonsterRow':0x1DB6A20}
for name,rva in functions.items():
    (out/(name+'.asm')).write_text(s.complete_assembly(rva))
activation = s.complete_assembly(functions['activate'])
for rva in ('141b7e530','141b7e9f0','141b7deb0','141b7d950'):
    assert rva in activation
assert 'qword ptr [r10 + 0x38]' in activation and 'qword ptr [rax + 0x28]' in activation
assert 'inc dword ptr [r14 + 0x40]' in s.complete_assembly(functions['registerResource'])
reset=s.complete_assembly(functions['lifeReset'])
assert 'r8d, 0xc0' in reset and 'edx, 0x200' in reset
assert '[rcx + 0xe740]' in reset and '[rcx + 0x1b250]' in reset
mapRows=s.complete_assembly(functions['mapMonsterRow'])
assert '[rsp + 0xd8]' in mapRows and '[rsp + 0xe0]' in mapRows and '[rsp + 0xe8]' in mapRows
mapParent=s.complete_assembly(0x1DB8577)
assert 'cmp r13d, 5' in mapParent and 'lea rbx, [rsi + 0x2beb8]' in mapParent
(out/'map-parent.asm').write_text(mapParent)
pipeline=json.loads((ROOT/'artifacts/native-research/creation-pipeline/pipeline.json').read_text())
lifeCtor=s.complete_instructions(0x1AAE0D0)
tableLea=next(i for i in lifeCtor if i.mnemonic=='lea' and i.op_str.startswith('rax, [rip'))
lifeTable=tableLea.address+tableLea.size+tableLea.operands[1].mem.disp-s.base
getter=s.instructions(functions['lifeGetter'])[0]
lifeCell=getter.address+getter.size+getter.operands[1].mem.disp-s.base
report = {'exeSha256':s.manifest['disk_exe_sha256'],
          'functions':{name:{'rva':rva,'prefix':s.read(rva,32).hex()} for name,rva in functions.items()},
          'resourceVtable':0x33EB768,'prototypeVtable':54467328,'holderVtable':54467448,
          'objectManagerCell':0x50134B8,'objectManagerVtable':0x34047F8,
          'lifeManagerCell':lifeCell,'lifeManagerVtable':lifeTable,'desireVtable':0x33F1C60,
          'lifeGroupFreeOffset':0xE740,'lifeTargetFreeOffset':0x1B250,'lifeGroupCapacity':192,'lifeTargetCapacity':512,
          'mapRowCapacity':5,'enemyManagerCell':pipeline['manager_singleton_cell_rva'],
          'enemyPoolOffset':pipeline['observed_pool']['offset'],'enemyPoolCapacity':pipeline['observed_pool']['count'],
          'activationAbi':'uint8(resource, pointer-to-empty-64-byte-callback, int32=0, optional-output-array=null)',
          'evidence':'Normal caller 0x2107AE0 passes mode=0; each activation appends a resource holder. Removal scans backward, removes every matching resource entry, calls holder virtual6 then destructor, and releases resource refs.',
          'runtimeValidated':False}
(out/'layout.json').write_text(json.dumps(report,indent=2)+'\n')
print('Reviewed activation, fresh holder registration, matching resource removal and empty callback ABI.')
