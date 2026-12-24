#!/usr/bin/env python3
# Makes the public car packs (packs/) from PSA-RE (https://github.com/prototux/PSA-RE, Apache-2.0).
# Usage: mk_packs.py <PSA-RE checkout> <app dir>
#   packs/cars/<code>.json   one file per car: names, years, VIN codes, which modules it can have
#   packs/ecus/<id>.json     one file per control unit: values, fault codes, layouts per part number
#   packs/index.json         every control unit in short (address, protocol, where its part number is)
#   packs/parts.txt          part number -> control unit and cars
# Nothing here comes from Diagbox. The VIN codes are in vin_codes.py. No GPL code is copied from PSA-RE.
import subprocess, collections, glob, json, os, re, shutil, sys
from concurrent.futures import ProcessPoolExecutor
import yaml
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from vin_codes import VIN

ROOT, APP = sys.argv[1], sys.argv[2]
DIAG = os.path.join(ROOT, 'diag') + '/'
OUT = os.path.join(APP, 'packs')
PARENT = {'AEE2004.ev': 'AEE2004.full', 'AEE2010.ev': 'AEE2010.full', 'AEE2010.eco': 'AEE2010.full', 'AEE2010.ev_eco': 'AEE2010.eco', 'AEE2004.hybrid': 'AEE2004.ev', 'AEE2004.electric': 'AEE2004.ev', 'AEE2010.hybrid': 'AEE2010.full', 'AEE2010.electric': 'AEE2010.ev'}
CHAIN = ['AEE2010.ev', 'AEE2010.full', 'AEE2010.eco', 'AEE2004.ev', 'AEE2004.full']

def load(p): return p, yaml.load(open(p, encoding='utf-8'), Loader=yaml.CSafeLoader)

def en(o):
    if isinstance(o, dict): o = o.get('en') or o.get('fr') or ''
    return re.sub(r'\s+', ' ', str(o or '').replace("''", "'").replace('ValÚo', 'Valeo')).strip()

def nice(n): return n.replace('_', ' ').strip().capitalize()

def hx(n, w): return ('%0' + str(w) + 'X') % n

def num(x):
    x = float(x)
    return int(x) if x == int(x) else x

class Sets:
    def __init__(s): s.l, s.i = [], {}
    def add(s, v):
        k = json.dumps(v)
        if k not in s.i: s.i[k] = len(s.l); s.l.append(v)
        return s.i[k]

def states(vals):
    r = []
    for k, t in (vals or {}).items():
        if isinstance(t, dict) and t.get('unused'): continue
        t = en(t)
        if t and t != '-': r.append([int(k), t])
    return sorted(r)

def value(name, p, sets, rec_name, many, index):
    t = p.get('type')
    if t is None or p.get('unused') or p.get('mux'): return None
    v = {'n': en(p.get('comment')) or nice(name)}
    if many and rec_name and rec_name.lower() != v['n'].lower() and not rec_name.startswith('Data record'): v['g'] = rec_name
    st = states(p.get('values'))
    if p.get('invalid') is not None: st = sorted(st + [[int(x), 'not available'] for x in (p['invalid'] if isinstance(p['invalid'], list) else [p['invalid']])])
    if index:
        if 'index' not in p: return None
        v['x'], v['w'] = p['index'], p.get('length', 1)
        bits = v['w']
    else:
        m = re.match(r'^(\d+)\.(\d)(?:-(\d+|n)(?:\.(\d))?)?$', str(p.get('bits')))
        if not m: return None
        a, b = int(m.group(1)), int(m.group(2))
        if m.group(3) == 'n': return None
        c, d = (int(m.group(3)), int(m.group(4))) if m.group(3) else (a, b)
        n = c - a + 1
        bits = (c - a) * 8 + b - d + 1
        if n < 1 or bits < 1: return None
        if a > 1: v['b'] = a - 1
        if n > 1: v['l'] = n
        if bits != n * 8:
            if n > 3: return None            # doesn't fit the reader's mask; the record is still shown in hex
            v['m'] = ((1 << bits) - 1) << d
    if p.get('byte_order') == 'little_endian': v['r'] = 1
    kind = {'uint': 'n', 'sint': 's', 'bool': 'e', 'enum': 'e', 'bcd': 'b', 'str': 'a', 'bytes': 'h'}.get(t, 'h')
    if kind == 'e' and (p.get('units') or p.get('factor')): kind = 'n'
    if kind in 'ns' and bits > 48: kind = 'h'
    if t == 'bool' and not st: st = [[0, 'Off'], [1, 'On']]
    if t == 'uint' and st and not p.get('units') and not p.get('factor'): kind = 'e' if len(st) > 1 else 'n'
    v['k'] = kind
    if st: v['s'] = sets.add(st)
    if kind in 'ns':
        if p.get('factor') not in (None, 1): v['f'] = num(p['factor'])
        if p.get('offset'): v['o'] = num(p['offset'])
        if p.get('units'): v['u'] = en(p['units'])
    return v

def values(doc, rec_name, sets):
    idx = 'mapped' in doc and not doc.get('params')
    ps = (doc['mapped'].get('params') if idx else doc.get('params')) or {}
    r = [value(n, p, sets, rec_name, len(ps) > 1, idx) for n, p in ps.items()]
    r = [x for x in r if x]
    r.sort(key=lambda x: (x.get('x', -1), x.get('b', 0), -x.get('m', 0)))
    return r

def matcher(pats):
    exact, pre = {p for p in pats if not p.endswith('*')}, tuple(p[:-1] for p in pats if p.endswith('*'))
    return lambda v: v in exact or (bool(pre) and v.startswith(pre))

def ident(e):
    i = e.get('identification') or {}
    m = re.match(r'^(\d+)\.7-(\d+)\.0$', str(i.get('part_number')))
    if not i.get('request') or not m: return None
    q = i['request'].replace(' ', '')
    rec = q[2:] if q[:2] in ('21', '22') else q[:2] + ':' + q[2:]
    a, b = int(m.group(1)), int(m.group(2))
    return (rec, a - 1, b - a + 1) if b >= a else None

def fault_texts(doc):
    fts, codes, general = Sets(), {}, None
    def types(d): return {hx(int(k), 2): en(t) for k, t in (d or {}).items() if en(t) and en(t) != '-'}
    for c, t in (doc or {}).items():
        if c == 'failure_types': general = types(t); continue
        raw, txt = str(t.get('raw') or '').upper(), en(t.get('display_name'))
        if len(raw) not in (4, 6) or not txt: continue
        if t.get('clues'): txt += '. ' + en(t['clues'])
        codes[raw] = [txt, fts.add(types(t['failure_types']))] if types(t.get('failure_types')) else txt
    r = {'codes': codes}
    if general: r['ft'] = general
    if fts.l: r['fts'] = fts.l
    return r

# PSA-RE leaves out that these are sent low byte first. Seen on a real 2-Tronic gearbox (Peugeot 1007, 2009).
LOW_FIRST = {('AEE2004.ev_BVA_BVMP', r) for r in ('D2', 'D3', 'D5')}

def low_first(vs): return [dict(v, r=1) if v.get('l', 1) > 1 and v['k'] == 'n' else v for v in vs]

def ecu(job):
    key, e, recs, dtcs, addr = job
    sets, pool, use = Sets(), Sets(), []           # use: record, layout, None or a test for the variant
    live, idr, names = [], [], {}
    for rec, doc in sorted(recs.items()):
        if doc.get('access') == 'write': continue
        nm = en(doc.get('display_name'))
        names[rec] = nm if nm and not nm.startswith('Data record') else ''
        # PSA's 2001-2010 units keep measurements in C0 to CF (and often D0 to DF) and identification in 80 to 8F, whatever kind it says.
        old = key.startswith('AEE') and len(rec) == 2
        if (doc.get('kind') == 'live' and not (old and rec[0] == '8')) or (old and (rec[0] == 'C' or (rec[0] == 'D' and doc.get('kind') != 'config'))): live.append(rec)
        if doc.get('kind') == 'identification': idr.append(rec)
        vs = doc.get('variants')
        fix = low_first if (key, rec) in LOW_FIRST else list
        use.append((rec, pool.add(fix(values(doc, nm, sets))), matcher(vs) if vs else None, False))
        for a in doc.get('alternatives') or []:
            if a.get('variants'): use.append((rec, pool.add(fix(values(a, nm, sets))), matcher(a['variants']), True))
    groups = collections.OrderedDict()
    for vn, v in (e.get('variants') or {}).items():
        if not v.get('parts'): continue
        lay = {}
        for rec, i, test, alt in use:
            if test is None:
                lay.setdefault(rec, i)
            elif test(vn): lay[rec] = i
        g = groups.setdefault(json.dumps(sorted(lay.items())), {'name': vn, 'parts': [], 'use': lay})
        g['parts'] += [str(p).upper() for p in v['parts']]
    var = list(groups.values())
    base = {}
    for rec, i, test, alt in use:
        if not alt: base[rec] = i
    known = [g for g in var if g['use'] == base]
    if known: var = [g for g in var if g['use'] != base] + known
    else: var.append({'name': 'general', 'parts': [], 'use': base})
    out = {'id': key, 'source': 'PSA-RE (Apache-2.0)', 'sets': sets.l, 'recs': pool.l, 'var': var, 'live': live, 'ident': idr, 'names': {k: v for k, v in names.items() if v}}
    out.update(fault_texts(dtcs))
    with open(os.path.join(OUT, 'ecus', key + '.json'), 'w', encoding='utf-8') as f: json.dump(out, f, ensure_ascii=False, separators=(',', ':'))
    return key, len(var), sum(len(r) for r in pool.l), len(out['codes'])

def main():
    if os.path.isdir(OUT): shutil.rmtree(OUT)
    os.makedirs(os.path.join(OUT, 'cars')); os.makedirs(os.path.join(OUT, 'ecus'))
    files = [p for p in glob.glob(DIAG + '*/**/*.yml', recursive=True) if '/ioctls/' not in p and '/routines/' not in p and '/protocols/' not in p]
    with ProcessPoolExecutor() as ex:
        docs = dict(ex.map(load, files, chunksize=50))
        ecus, recs, dtcs = {}, collections.defaultdict(dict), {}
        for p, d in docs.items():
            q = p[len(DIAG):].split('/')
            k = tuple(q[:3])
            if q[3] == 'ecu.yml': ecus[k] = d
            elif q[3] == 'dtcs.yml': dtcs[k] = d
            elif q[3] == 'dids': recs[k][hx(d['did'], 4)] = d
            elif q[3] == 'lids': recs[k][('%02X:' % d['service'] if d.get('service', 0x21) != 0x21 else '') + hx(d['lid'], 2)] = d
        nodes = {os.path.basename(p)[:-4]: d for p, d in map(load, glob.glob(os.path.join(ROOT, 'nodes/*.yml')))}
        jobs, index, forms, parts = [], collections.OrderedDict(), Sets(), []
        for k in sorted(ecus):
            e = ecus[k]
            ad = [a for a in e.get('addressing') or [] if (a.get('request_id') or 0x999) < 0x800 and a.get('response_id')]
            ad = [a for a in ad if not 0x730 <= a['request_id'] <= 0x737 and a['request_id'] != 0x7B0]   # LIN units share ids; 7B0 is a K-line bridge
            ad = [a for a in ad if not a.get('bus')] or ad
            if not ad: continue
            a, key = ad[0], '_'.join(k)
            node = (nodes.get(k[0]) or {}).get(k[1]) or next((n[k[1]] for n in nodes.values() if k[1] in n), {})
            fi = ident(e)
            index[key] = {'n': k[1], 'm': k[2], 't': en(node.get('name')) or en(e.get('display_name')) or k[1], 'd': en(e.get('display_name')), 'x': hx(a['request_id'], 3), 'r': hx(a['response_id'], 3), 'p': [p[:3] for p in e.get('protocols') or ['UDS']]}
            if fi: index[key]['f'] = forms.add(list(fi))
            if fi:
                for v in (e.get('variants') or {}).values():
                    for p in v.get('parts') or []:
                        if len(str(p)) == fi[2] * 2 and len(set(str(p))) > 2: parts.append((str(p).upper(), key, ','.join(v.get('cars') or e.get('cars') or [])))
            jobs.append((key, e, recs[k], dtcs.get(k), a))
        num_of = {k: i for i, k in enumerate(index)}
        # Addresses with a name but no documented control unit: still worth asking.
        extra = {}
        for arch in CHAIN:
            for n, d in (nodes.get(arch) or {}).items():
                q = (d.get('diag') or {})
                q = q[0] if isinstance(q, list) and q else q
                x, r = (q or {}).get('request_id'), (q or {}).get('response_id')
                if not x or not r or x >= 0x800 or 0x730 <= x <= 0x737 or x == 0x7B0: continue
                if hx(x, 3) not in extra: extra[hx(x, 3)] = {'n': n, 't': en(d.get('name')) or n, 'x': hx(x, 3), 'r': hx(r, 3)}
        have = {v['x'] for v in index.values()}
        extra = [v for x, v in sorted(extra.items()) if x not in have]
        res = list(ex.map(ecu, jobs, chunksize=2))
    json.dump({'source': 'PSA-RE (Apache-2.0)', 'forms': forms.l, 'ecus': [dict(i=k, **v) for k, v in index.items()], 'addresses': extra}, open(os.path.join(OUT, 'index.json'), 'w', encoding='utf-8'), ensure_ascii=False, separators=(',', ':'))
    with open(os.path.join(OUT, 'parts.txt'), 'w', encoding='utf-8') as f:
        for p, k, c in sorted(set(parts)): f.write('%s\t%d\t%s\n' % (p, num_of[k], c))
    # ---- cars ----
    by = {(a, n, m) for a, n, m in ecus}
    def find(arch, node, model):
        chain, a = [arch], arch
        while a in PARENT: a = PARENT[a]; chain.append(a)
        for a in chain + CHAIN + sorted({x[0] for x in by}):
            if (a, node, model) in by: return '_'.join((a, node, model))
        return None
    made = 0
    for p in sorted(glob.glob(os.path.join(ROOT, 'cars/*.yml'))):
        d, code = load(p)[1], os.path.basename(p)[:-4]
        names, codes = [], {}
        for c, n in (d.get('codes') or {}).items():
            codes[c] = n if isinstance(n, list) else [n]
            for x in codes[c]:
                x = re.sub(r'^(ds) ds ', r'\1 ', x)
                x = re.sub(r'^\w+', lambda m: {'ds': 'DS', 'citroen': 'Citroën'}.get(m.group(0), m.group(0).capitalize()), x)
                if x not in names: names.append(x)
        vs = []
        for vn, v in (d.get('versions') or {}).items():
            arch = v.get('architecture') or 'none'
            if arch == 'none': continue
            nl = sorted({n for l in (v.get('nodes') or {}).values() for n in l})
            mods = {}
            for n in nl:
                ms = [find(arch, n, m) for m in (v.get('ecu_models') or {}).get(n) or []]
                if not ms and arch in CHAIN + list(PARENT):
                    a = arch
                    while a:                       # the car's list doesn't say which: all of this generation
                        ms += ['_'.join(x) for x in sorted(by) if x[0] == a and x[1] == n]
                        a = PARENT.get(a)
                mods[n] = [num_of[m] for m in ms if m in num_of]
            vs.append({'name': vn, 'arch': arch, 'years': str(v.get('years') or ''), 'mods': mods, 'opt': sorted(v.get('optional_nodes') or [])})
        if not vs: continue
        car = {'pack': {'code': code, 'names': names, 'brand': d.get('brand') or [], 'years': str(d.get('years') or ''), 'vin': VIN.get(code, []), 'source': 'PSA-RE (Apache-2.0)'}, 'versions': vs}
        json.dump(car, open(os.path.join(OUT, 'cars', code + '.json'), 'w', encoding='utf-8'), ensure_ascii=False, separators=(',', ':'))
        made += 1
    print('cars', made, 'ecus', len(res), 'values', sum(r[2] for r in res), 'codes', sum(r[3] for r in res), 'parts', len(parts), 'max layouts', sorted(((r[1], r[0]) for r in res), reverse=True)[:5], 'extra addresses', len(extra))
    miss = [c for c in VIN if not os.path.exists(os.path.join(OUT, 'cars', c + '.json'))]
    if miss: print('VIN codes for cars without a pack:', miss)
    # The licence of the data goes with it.
    shutil.copy(os.path.join(ROOT, 'LICENCE'), os.path.join(OUT, 'LICENSE-PSA-RE.txt'))
    commit = subprocess.run(['git', '-C', ROOT, 'rev-parse', 'HEAD'], capture_output=True, text=True).stdout.strip() or 'unknown commit'
    with open(os.path.join(OUT, 'NOTICE.txt'), 'w', encoding='utf-8') as f:
        f.write('The files in this folder (index.json, parts.txt, cars, ecus) were made by tools/mk_packs.py from the\n'
                'PSA-RE project by prototux and contributors, https://github.com/prototux/PSA-RE, commit\n' + commit + '.\n\n'
                'PSA-RE is under the Apache License 2.0, see LICENSE-PSA-RE.txt. Changes: converted from YAML to compact\n'
                'JSON, English texts only, records that can only be written left out, part numbers put in one list,\n'
                'VIN patterns added (tools/vin_codes.py). PSA-RE has no NOTICE file of its own.\n')

if __name__ == '__main__': main()
