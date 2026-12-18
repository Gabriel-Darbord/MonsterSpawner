"""Package all native templates once; no spawn list, counts, or reserved slots."""
from spawner import ROOT, load, save, source_bytes, relative, sha
import uuid,struct,re,subprocess
from pathlib import Path

def build_dynamic():
    catalog = load(ROOT/'artifacts/catalog.json')
    full=load(ROOT/'artifacts/full-catalog.json')
    package = ROOT/'artifacts/builds'/uuid.uuid4().hex
    package.mkdir(parents=True)
    files, templates = [], []
    def emit(path,data):
        destination=package/relative(path)
        destination.parent.mkdir(parents=True,exist_ok=True)
        destination.write_bytes(data)
        files.append({'relative':path,'source':str(destination),'hash':sha(data)})
    preferred={}
    for entry in full['monsters']:
        key=(entry['id'],entry['map'])
        def rank(x):return (bool(x['risk']),not x['native'].endswith('_00.sobj'),x['native'])
        if key not in preferred or rank(entry)<rank(preferred[key]):preferred[key]=entry
    for entry in preferred.values():
        resource=f"quest/enemy/boss/msp_catalog/full_{Path(entry['native']).stem}"
        data=source_bytes(entry)
        from spawner import setter_tag
        setter_tag(data) # Exactly one documented monster setter; support objects are retained.
        links=struct.unpack_from('<I',data,16)[0]
        object_count=struct.unpack_from('<I',data,20+links*4)[0]
        if not 1<=object_count<=64:raise ValueError('Native template object count outside reviewed bounds')
        emit('nativePC/'+resource+'.sobj', data)
        templates.append({'map':entry['map'],'id':entry['id'],'name':entry['name'],'resource':resource,'objects':object_count,'risk':entry['risk'],'native':entry['native']})
    present={x['id'] for x in templates}
    for monster,name in full['speciesNames'].items():
        if monster not in present:
            templates.append({'map':0,'id':monster,'name':name,'resource':'','objects':0,'risk':'No compatible single-monster template found; unavailable with the current creation path.','native':''})
    # Original monster artwork already bundled by the pinned reference project.
    icon_root=ROOT/'vendor/references/MHW-Randomizer/MHW Randomizer/Monster Icons'
    def icon_key(text):return re.sub('[^a-z0-9]','',text.lower())
    icons={icon_key(re.sub(r'^MHWI?_','',p.name).split('_Icon')[0]):p for p in icon_root.glob('*.png')}
    tree=subprocess.run(['git','-C',str(ROOT/'vendor/references/MHW-Randomizer'),'ls-tree','-rz','af6126ff5252633a908fb6b8af9d7f811506f16c','--','MHW Randomizer/Monster Icons'],capture_output=True,check=True,creationflags=getattr(subprocess,'CREATE_NO_WINDOW',0)).stdout
    pinned_icons={record.split(b'\t',1)[1].decode():record.split(b'\t',1)[0].split()[2].decode() for record in tree.split(b'\0') if record}
    icon_records=[]
    for monster in sorted({x['id'] for x in templates}):
        entries=[x for x in templates if x['id']==monster]
        name=re.sub(r'^\[s\]\s*','',entries[0]['name'])
        source=icons.get(icon_key(name))
        if source:
            png=source.read_bytes()
            tracked='MHW Randomizer/Monster Icons/'+source.name
            import hashlib
            blob=hashlib.sha1(b'blob '+str(len(png)).encode()+b'\0'+png).hexdigest()
            if blob!=pinned_icons.get(tracked):raise ValueError('Pinned icon bytes changed: '+tracked)
            icon='Icons/'+monster+'.png'
            emit('nativePC/plugins/CSharp/MonsterSpawner/'+icon,png)
            icon_records.append({'monster':monster,'source':tracked,'sha256':sha(png)})
        else:icon=''
        for entry in entries:entry['icon']=icon
    save(ROOT/'artifacts/verification/icon-provenance.json',{'repository':'https://github.com/ElusiveFluffy/MHW-Randomizer','commit':'af6126ff5252633a908fb6b8af9d7f811506f16c','icons':icon_records,'missing':[x['name'] for x in templates if not x['icon']]})
    plugin='nativePC/plugins/CSharp/MonsterSpawner/'
    emit(plugin+'SpawnCatalog.json', __import__('json').dumps(templates,ensure_ascii=False).encode('utf-8'))
    for name in ('MonsterSpawner.dll','MonsterSpawner.settings.json','RuntimeLayout.json'):
        emit(plugin+name,(ROOT/'artifacts/runtime'/name).read_bytes())
    result={'schema':1,'packageKind':'MonsterSpawner','version':re.search(r'<Version>([^<]+)</Version>',(ROOT/'src/MonsterSpawner/MonsterSpawner.csproj').read_text(encoding='utf-8-sig')).group(1),'mode':'onDemand',
            'templates':len(templates),'reservedSlots':0,'files':files,'runtimeValidated':False,
            'limitations':'Native template locations preserved. Species/quest compatibility and repeat activation require runtime validation; no unlimited capacity claim.'}
    save(package/'manifest.json',result)
    save(ROOT/'artifacts/package.json',{'manifest':str(package/'manifest.json')})
    print(f'Built on-demand package: {len(templates)} templates, no map overlay or reserved slots; {len(files)} files.')
    return result

if __name__=='__main__':build_dynamic()
