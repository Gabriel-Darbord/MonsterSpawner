from spawner import ROOT,load,save,sha
from pathlib import Path
import uuid,json
stable=load(ROOT/'artifacts/stable-release.json')
manifest=load(load(stable['packagePointer'])['manifest'])
for variant,hooks in [('coop-lab',False),('coop-lab-observer',True)]:
    output=ROOT/'artifacts'/variant/'builds'/uuid.uuid4().hex
    files=[]
    for entry in manifest['files']:
        data=Path(entry['source']).read_bytes()
        assert sha(data)==entry['hash']
        if entry['relative'].endswith('/MonsterSpawner.dll'):data=(ROOT/'artifacts/coop-lab/runtime/MonsterSpawner.dll').read_bytes()
        target=output/entry['relative'];target.parent.mkdir(parents=True,exist_ok=True);target.write_bytes(data)
        files.append(dict(entry,source=str(target),hash=sha(data)))
    extras={
        'CoopNativeLayout.json':(ROOT/'artifacts/native-research/coop/layout.json').read_bytes(),
        'CoopLab.settings.json':(json.dumps({'NativeSerializerHooks':hooks,'GuardLateJoinDropPop':True},indent=2)+'\n').encode(),
    }
    for name,data in extras.items():
        relative='nativePC/plugins/CSharp/MonsterSpawner/'+name
        target=output/relative;target.write_bytes(data)
        files.append({'relative':relative,'source':str(target),'hash':sha(data)})
    result=dict(manifest,version='0.6.3-lab4',files=files,variant=variant,nativeSerializerHooks=hooks,
                experiment='Startup observer control and numbered no-addition/one-addition join trials; remote replication unverified',stableRelease=stable['release'])
    save(output/'manifest.json',result);save(ROOT/'artifacts'/variant/'package.json',{'manifest':str(output/'manifest.json')})
    print(f'Packaged {variant}: {len(files)} files; serializer hooks {hooks}; stable package unchanged.')
