#!/usr/bin/env python3
"""Keeps the language files in lang/ in step with the program.

  python3 tools/langs.py            rebuild template.json, and put texts that are new (empty) into every language
  python3 tools/langs.py --check    change nothing; fail when a file is out of date or a translation has a mistake

The English texts are taken from the source: the first argument of Txt.T and Txt.F, and the lists in BLOCKS.
Texts that no longer exist are taken out of the files. Needs Python 3 only. GPL-3.0."""
import glob
import json
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
LANG = os.path.join(ROOT, 'lang')
STR = r'"(?:\\.|[^"\\])*"'

# Texts that are kept in lists and translated when they are shown: file, start, end.
BLOCKS = [
    ('Cars.cs', 'Dictionary<string, string> FailureTypes', '};'),
    ('Cars.cs', 'public string Certainty', 'public string Text()'),
    ('Cars.cs', 'public static string Maker(', 'default:'),
    ('Doors.cs', 'DoorSignal[] All', '};'),
    ('Doors.cs', 'string[] Steps', '};'),
    ('Doors.cs', 'private const string Shut', ';'),
    ('Graphs.cs', 'static CarModule Make', '\n\t\t}'),
    ('Locking.cs', 'LockSignal[][] Columns', '};'),
    ('Locking.cs', 'Dictionary<int, string> maybe', '};'),
    ('Locking.cs', 'string[] Steps', '};'),
    ('UI/CodesForm.cs', 'private const string Text =', '";\n'),
    ('UI/DoorForm.cs', 'class DoorHelp', '";\n'),
    ('UI/GraphForm.cs', 'private const string HelpText', '";\n'),
    ('UI/LockForm.cs', 'string Before', ';\n'),
    ('UI/LockForm.cs', 'string Text =', '";\n'),
    ('UI/MainForm.Car.cs', 'private const string Picked', ';'),
    ('UI/MainForm.Fields.cs', 'string[] Intro', '};'),
]
# Translated line by line.
BY_LINE = ('UI/CodesForm.cs', 'UI/DoorForm.cs', 'UI/GraphForm.cs', 'UI/LockForm.cs')
# Made in the code from pieces, or stored in session files.
MORE = ['permanent', 'intermittent', 'pending', ' ({0} types)', ', older electronics', ', address {0}', 'Identification', 'Values',
        'Full scan started', 'Full scan started, with all values', 'Full scan finished', 'Any PSA / Stellantis car']


def text(literal):
    def one(m):
        c = m.group(1)
        return chr(int(c[1:], 16)) if c[0] == 'u' else {'n': '\n', 'r': '\r', 't': '\t'}.get(c, c)
    return re.sub(r'\\(u[0-9a-fA-F]{4}|.)', one, literal[1:-1])


def words(s):
    return re.search(r'[A-Za-z]{2}', s) is not None


def read(name):
    with open(os.path.join(ROOT, name), encoding='utf-8-sig') as f:
        return f.read().replace('\r\n', '\n')


def texts():
    r = {}
    files = sorted(glob.glob(os.path.join(ROOT, '*.cs'))) + sorted(glob.glob(os.path.join(ROOT, 'Transports', '*.cs')))
    # The main window first: that is what a translator should start with.
    files = sorted(glob.glob(os.path.join(ROOT, 'UI', '*.cs')), key=lambda f: (not f.endswith('MainForm.cs'), 'MainForm' not in f, f)) + files
    for f in files:
        name = os.path.relpath(f, ROOT).replace(os.sep, '/')
        s = read(name)
        for m in re.finditer(r'\bTxt\.[TF]\((' + STR + ')', s):
            r[text(m.group(1))] = 1
        for file, start, end in BLOCKS:
            if file != name:
                continue
            i = s.find(start)
            if i < 0 or s.find(end, i) < 0:
                sys.exit('tools/langs.py: %r or its end %r is no longer in %s' % (start, end, name))
            block = s[i:s.index(end, i) + 2]
            whole = ''.join(text(x) for x in re.findall(STR, block))
            if name in BY_LINE and start != 'string Before':
                found = whole.split('\n')
            elif start == 'string Before':
                found = [whole]
            else:
                found = [text(x) for x in re.findall(STR, block)]
            for x in found:
                if words(x) and not re.fullmatch(r'[0-9A-F]{2}|C[02]|V[A-Z0-9]{2}|W0[LV]|ZFA|LDC|0x\w+', x):
                    r[x] = 1
    for x in MORE:
        r[x] = 1
    # Words of the car packs: kinds of control unit, and the states that occur most.
    index = json.loads(read('packs/index.json'))
    for e in index['ecus'] + index['addresses']:
        r[e['t']] = 1
    with open(os.path.join(LANG, 'car-words.txt'), encoding='utf-8') as f:
        for line in f:
            if line.strip() and not line.startswith('#'):
                r[line.rstrip('\n')] = 1
    return list(r)


def holes(s):
    return sorted(set(re.findall(r'(?<!\{)\{(\d+)\}', s)))


def dump(path, language, pairs):
    d = {'language': language}
    d.update(pairs)
    return json.dumps(d, ensure_ascii=False, indent=0) + '\n'


def main():
    check = '--check' in sys.argv
    keys = texts()
    bad = 0
    want = {'template.json': dump('', '', {k: '' for k in keys})}
    for f in sorted(glob.glob(os.path.join(LANG, '*.json'))):
        name = os.path.basename(f)
        if name == 'template.json':
            continue
        with open(f, encoding='utf-8') as h:
            old = json.load(h)
        done = {k: old.get(k, '') for k in keys}
        want[name] = dump(name, old.get('language', ''), done)
        for k, v in done.items():
            if v and holes(v) != holes(k):
                print('%s: {0}, {1}... differ: %r -> %r' % (name, k, v))
                bad += 1
            if v and (k[:1] == ' ') != (v[:1] == ' ') or v and (k[-1:] == ' ') != (v[-1:] == ' '):
                print('%s: a space at the start or end differs: %r -> %r' % (name, k, v))
                bad += 1
        print('%s: %d of %d texts translated' % (name, sum(1 for v in done.values() if v), len(keys)))
    for name, s in want.items():
        path = os.path.join(LANG, name)
        now = open(path, encoding='utf-8').read() if os.path.exists(path) else ''
        if now == s:
            continue
        if check:
            print('%s is out of date: run python3 tools/langs.py' % name)
            bad += 1
        else:
            with open(path, 'w', encoding='utf-8', newline='\n') as h:
                h.write(s)
    return 1 if bad else 0


if __name__ == '__main__':
    sys.exit(main())
