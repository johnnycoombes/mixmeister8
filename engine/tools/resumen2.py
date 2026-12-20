# Summary of a validation run (`mmn tsv` output per track): metric level, tempo, phase, bar,
# analysis time, and error types. Usage: resumen2.py validacion.tsv [--fallos]
import csv, statistics as st, sys
from collections import Counter
d = [x for x in csv.reader(open(sys.argv[1], encoding='utf-8', errors='replace'), delimiter='\t') if len(x) >= 11]
n = len(d)
ok = [x for x in d if x[5] == '1']
def ratio_kind(r):
    for k, v in [('×2', 2), ('×½', .5), ('×3/2', 1.5), ('×2/3', 2/3), ('×4/3', 4/3), ('×3/4', .75), ('×3', 3), ('×⅓', 1/3)]:
        if abs(r / v - 1) < 0.03: return k
    return 'other'
kinds = Counter(ratio_kind(float(x[4])) for x in d if x[5] != '1')
print(f'tracks: {n}')
print(f'same metric level: {len(ok)} ({100*len(ok)/n:.1f} %)   misses: ' + ', '.join(f'{k} {v}' for k, v in kinds.most_common()))
db = [abs(float(x[3]) - float(x[2])) for x in ok]
print(f'|ΔBPM| (same level): median {st.median(db):.4f}, p90 {sorted(db)[int(.9*len(db))]:.4f}, > 0.1 BPM: {sum(1 for v in db if v > .1)}')
ph = [x for x in ok if x[6] not in ('nan', '')]
fase = [x for x in ph if abs(float(x[6])) < 0.1]
media = [x for x in ph if abs(abs(float(x[6])) - 0.5) < 0.1]
print(f'phase (< 0.1 beats): {len(fase)} of {len(ph)} ({100*len(fase)/max(1,len(ph)):.1f} %); off-beat: {len(media)}')
bar = [x for x in fase if x[7] == '0']
print(f'bar (with phase correct): {len(bar)} of {len(fase)} ({100*len(bar)/max(1,len(fase)):.1f} %)')
ms = [float(x[10]) for x in d]; secs = [float(x[1]) for x in d]
print(f'time per track: mean {st.mean(ms):.0f} ms, median {st.median(ms):.0f} ms (tracks averaging {st.mean(secs)/60:.1f} min); {sum(secs)/max(1e-9,sum(ms)/1000):.0f}× realtime')
if '--fallos' in sys.argv:
    for x in d:
        if x[5] != '1': print('  LEVEL', ratio_kind(float(x[4])), f'mm {float(x[2]):.2f} new {float(x[3]):.2f}', x[0][:60])
