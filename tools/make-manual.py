#!/usr/bin/env python3
"""The same as make-manual.ps1, for Linux and macOS: builds vawecui/manual.json from README.md. Keep the two alike."""
import json, os, re
here = os.path.dirname(os.path.abspath(__file__))
root = os.path.dirname(here)
GROUPS = ['Building', 'Looking', 'Control', '// commands', 'Build by hand']
# the sample values stand in the PowerShell script
SAMPLES = dict(re.findall(r"'([a-z0-9]+)' = '([^']*)'", re.search(r'\$samples = @\{(.*?)\n\}', open(here + '/make-manual.ps1', encoding='utf-8-sig').read(), re.S)[1]))

def clean(s): return s.replace('\\|', '|').replace('`', '').strip()

def example(s):
    if s.endswith('<time|forever>'): return '//butcher 50 2h'
    s = re.sub(r'\s*\[[^\]]*\]', '', s)
    s = re.sub(r'<([a-z0-9]+)>', lambda m: SAMPLES.get(m[1], m[0]), s)
    s = re.sub(r'\s+', ' ', s)
    return re.sub(r'(\S+?)\|\S+', r'\1', s).strip()

commands, guides, settings = [], [], []
h2 = h3 = ''
guide = None

def flush():
    global guide
    if guide is not None and guide.strip(): guides.append({'title': h3, 'text': guide.strip()})
    guide = None

for l in open(root + '/README.md', encoding='utf-8-sig').read().splitlines():
    if m := re.match(r'## (.+)', l): flush(); h2, h3 = m[1].strip(), ''; continue
    if m := re.match(r'### (.+)', l):
        flush(); h3 = m[1].strip()
        if h2 == 'Commands' and h3 not in GROUPS: guide = ''
        continue
    cells = re.split(r'(?<!\\)\|', l.strip().strip('|'))
    if h2 == 'Commands' and h3 in GROUPS and re.match(r'\| `(/vawe|//)', l):
        if len(cells) < 2: continue
        for syntax in re.findall(r'`((?:/vawe|//)[^`]*)`', cells[0]):
            syntax = clean(syntax)
            commands.append({'group': h3, 'syntax': syntax, 'text': clean('|'.join(cells[1:])), 'example': example(syntax)})
        continue
    if guide is not None:
        if l.startswith('|---'): continue
        t = re.sub(r' \|$', '', re.sub(r'^\| ', '', l)).replace(' | ', ': ').replace('`', '').replace('**', '')
        if t != '```': guide += t + '\n'
        continue
    if h2.startswith('Settings') and re.match(r'\| `([A-Za-z]+)`', l) and len(cells) >= 3:
        settings.append({'name': clean(cells[0]), 'default': clean(cells[1]), 'text': clean('|'.join(cells[2:]))})
flush()
out = {'source': 'README.md', 'commands': commands, 'guides': guides, 'settings': settings}
with open(root + '/vawecui/manual.json', 'w', encoding='utf-8', newline='\n') as f: json.dump(out, f, ensure_ascii=False, indent=2)
print(f'manual.json: {len(commands)} commands, {len(guides)} guide pages, {len(settings)} settings')
