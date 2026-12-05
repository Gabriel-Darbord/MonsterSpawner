"""Inventory every native boss template, including excluded/special encounters."""
import ctypes,re,struct,uuid
from pathlib import Path
from Archive import Archive,ROOT
from spawner import load,save,sha,setter_tag
from PrepareAssets import GAME

def main():
    provenance=load(ROOT/'.tools/oodle/provenance.json')
    dllpath=ROOT/'.tools/oodle/oo2core_9_win64.dll'
    assert sha(dllpath.read_bytes())==provenance['sha256']
    library=ctypes.CDLL(str(dllpath));decode=library.OodleLZ_Decompress
    decode.restype=ctypes.c_ssize_t
    decode.argtypes=[ctypes.c_void_p,ctypes.c_ssize_t,ctypes.c_void_p,ctypes.c_ssize_t,ctypes.c_int,ctypes.c_int,ctypes.c_int,ctypes.c_void_p,ctypes.c_ssize_t,ctypes.c_void_p,ctypes.c_void_p,ctypes.c_void_p,ctypes.c_ssize_t,ctypes.c_int]
    ref=ROOT/'vendor/references/MHW-Randomizer/MHW Randomizer/Data/Quest/QuestData.cs'
    text=ref.read_text(encoding='utf-8-sig')
    locked=next(x for x in load(ROOT/'references.lock.json')['repositories'] if x['name']=='MHW-Randomizer')
    expected=next(x['sha256'] for x in locked['selectedSources'] if x['path'].endswith('QuestData.cs'))
    assert sha(ref.read_bytes())==expected,'Pinned reference changed'
    def array(name):return re.findall(r'"([^"\n]*)"',re.search(r'public static string\[\] '+name+r'\s*=\s*\{(.*?)\};',text,re.S)[1])
    names=dict(zip(array('MonsterEmNumber'),array('MonsterNames')[1:]))
    excluded=set(array('BadSobjs')+array('BadGuidingSobjs'))
    special={'em013_00','em104_00','em105_00','em106_00','em121_00','em127_00','em127_01','em063_05'}
    archives=[];found={}
    try:
        for path in sorted((GAME/'chunk').glob('chunkG*.bin'),key=lambda p:int(p.stem[6:])):
            print('Indexing '+path.name,flush=True)
            archive=Archive(path,decode);archives.append(archive)
            for name,offset,size in archive.index():
                name=name.replace('\\','/').lower().lstrip('/')
                match=re.fullmatch(r'quest/enemy/boss/(em\d{3}_\d{2})([^/]*)\.sobj',name)
                if match:found[name]=(archive,offset,size,match[1])
        output=ROOT/'artifacts/game-data'/('full-'+uuid.uuid4().hex)
        records=[];unavailable=[]
        for name,(archive,offset,size,monster) in sorted(found.items()):
            stage_match=re.search(r'_st(\d{3})',name);stage=int(stage_match[1]) if stage_match else 0
            reason=[]
            if Path(name).name in excluded:reason.append('Upstream exclusion: out-of-bounds or improper behavior; exact template cause not specified unless noted in reference.')
            if Path(name).name in array('BadGuidingSobjs'):reason=['Upstream: locked snow/lava region; monsters get stuck running into walls at area exits.']
            if monster in special:reason.append('Special encounter; stage/script dependencies untested (our classification).')
            try:
                if size>1024*1024:raise ValueError('Resource exceeds reviewed size bound')
                data=archive.read(offset,size);setter_tag(data)
                links=struct.unpack_from('<I',data,16)[0];count=struct.unpack_from('<I',data,20+links*4)[0]
                if not 1<=count<=64:raise ValueError('Object count outside reviewed format bounds')
            except (ValueError,IndexError,struct.error) as error:
                unavailable.append({'id':monster,'name':names.get(monster,monster),'native':name,'map':stage,'reason':str(error)})
                continue
            target=output/name;target.parent.mkdir(parents=True,exist_ok=True);target.write_bytes(data)
            records.append({'id':monster,'name':names.get(monster,monster),'map':stage,'native':name,
                'source':target.relative_to(ROOT).as_posix(),'sha256':sha(data),'risk':' '.join(reason),'objects':count})
        save(ROOT/'artifacts/full-catalog.json',{'schema':1,'monsters':records,'unavailable':unavailable,
            'referenceSha256':sha(ref.read_bytes()),'speciesNames':names,'note':'Archive inventory, not runtime compatibility validation.'})
        print(f'Full inventory: {len(records)} templates, {len(set(x["id"] for x in records))} species/variants, {len(unavailable)} unsupported-format records.')
    finally:
        for archive in archives:archive.stream.close()
        Archive.block.cache_clear()

if __name__=='__main__':main()
