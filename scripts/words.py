# python scripts/words.py: every sentence the app says is in every language, with the same {0}, and nothing left over.
import glob, json, os, re, sys
root = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..')
read = lambda *p: open(os.path.join(root, *p), encoding='utf-8-sig').read()
said = set()
for f in glob.glob(os.path.join(root, 'src', '*.cs')):
    if os.path.basename(f) not in ('Words.cs', 'SelfTest.cs'):
        said |= {json.loads('"' + s + '"') for s in re.findall(r'(?<![A-Za-z])T\("((?:[^"\\]|\\.)*)"', read(f))}
same = {'Slashtype', 'Slashtype Quick Search'}
for f in ('MainWindow.xaml', 'QuickSearch.xaml'):
    for s in re.findall(r'(?:\bText|\bContent|\bTag|AutomationProperties\.Name)="([^"{]+)"', read('src', f)):
        said.add(s.replace('&amp;', '&'))
said -= same
starters = {'starter%d.%s' % (n, p) for n in (1, 2, 3) for p in ('keyword', 'name', 'text')}
bad = []
files = sorted(glob.glob(os.path.join(root, 'words', '*.json')))
for f in files:
    words, name = json.load(open(f, encoding='utf-8')), os.path.basename(f)
    bad += [f'{name} has no: {k}' for k in sorted((said | starters) - set(words)) or [] ] + [f'{name}: nothing says: {k}' for k in sorted(set(words) - said - starters)]
    for k, v in words.items():
        if not v.strip() or '\u2014' in v or (k not in starters and sorted(re.findall(r'\{\d\}', k)) != sorted(re.findall(r'\{\d\}', v))): bad.append(f'{name}: wrong: {k} -> {v}')
print(*bad[:60], sep='\n')
print(len(said), 'sentences,', len(files), 'languages,', len(bad), 'to put right')
sys.exit(1 if bad or len(files) != 28 else 0)
