"""Summarize lab cases and reviewed late-join wire identities; no native calls."""
import argparse
import collections
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser()
parser.add_argument('trace', nargs='?', type=Path)
args = parser.parse_args()
trace = args.trace or max((ROOT / 'artifacts/traces').glob('*.jsonl'), key=lambda p: p.stat().st_mtime)
rows = [json.loads(line) for line in trace.read_text(encoding='utf-8-sig').splitlines() if line.strip()]
cases = []
trials = []
for row in rows:
    data = row['data']
    if row['kind'] == 'coop_trial_begin':
        trials.append(dict(data, utc=row['utc'], results=[], joinNotices=0, dropOverflowSkips=0, spawnOutcomes=[], questExitRecorded=False))
    elif row['kind'] == 'quest_leave':
        for trial in trials:
            trial['questExitRecorded']=True
    elif row['kind'].startswith('coop_trial_') or row['kind']=='coop_latejoin_drop_overflow_skipped':
        trial = next((t for t in trials if t['trial']==data.get('trial')),None)
        if trial is not None:
            if row['kind']=='coop_trial_result': trial['results'].append(data['outcome'])
            elif row['kind']=='coop_trial_join_notice': trial['joinNotices']+=1
            elif row['kind']=='coop_trial_spawn_outcome': trial['spawnOutcomes'].append(data)
            elif row['kind']=='coop_latejoin_drop_overflow_skipped': trial['dropOverflowSkips']+=1
    if row['kind'] == 'coop_case_begin':
        cases.append(dict(data, utc=row['utc'], localCreated=False, visibilityMarkers=[]))
    elif row['kind'] in ('coop_case_local_created', 'coop_user_result'):
        case = next((c for c in cases if c['test'] == data['test']), None)
        if case is not None:
            if row['kind'] == 'coop_case_local_created':
                case.update(localCreated=True, actor=data['actor'], creationIndex=data['creationIndex'], largeMonsterSlot=data['largeMonsterSlot'])
            else:
                case['visibilityMarkers'].append(data['visible'])

# Reviewed serializer 0xF35DA0 calls base serializer 0x45F850:
# optional six-byte packet header, then uint32 at packet+0x18.
# Helpers 0x21987C0 / 0x21E7950 write big-endian uint32.
# Complete observed body is 94 bytes. Reject other lengths, never guess offsets.
identities = []
for row in rows:
    data = row['data']
    if row['kind'] != 'coop_native_serialized' or data.get('name') != 'cPacketEmLateJoinSync':
        continue
    payload = bytes.fromhex(data['payload'])
    offset = 0
    if len(payload) == 100 and int.from_bytes(payload[:4], 'big') == data['id']:
        offset = 6
    elif len(payload) != 94:
        continue
    identities.append(dict(utc=row['utc'], test=data.get('test'), wireIdentity=f"0x{int.from_bytes(payload[offset:offset+4], 'big'):08X}", bodySize=len(payload)-offset))

report = dict(trace=str(trace.resolve()), events=dict(collections.Counter(r['kind'] for r in rows)), cases=cases,trials=trials,
              lateJoinIdentities=identities,
              interpretation='Raw serializer observations only. Serialization does not prove delivery or client entity creation. Identity field semantics and association with individual actors need native sender/receiver analysis.')
out = ROOT / 'artifacts/verification' / (trace.stem + '-coop-analysis.json')
out.parent.mkdir(parents=True, exist_ok=True)
out.write_text(json.dumps(report, indent=2) + '\n')
print(f'{len(cases)} cases; {sum(c["localCreated"] for c in cases)} locally created; {len(identities)} reviewed late-join records. {out}')
