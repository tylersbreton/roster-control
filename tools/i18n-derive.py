"""Derives two translations from their sister languages (tools/i18n/<code>/*.json batches):
- es-ES from es-MX: Spain's usual words (añadir, coste, introducir, ordenador) and Riot Spain's role names (Central, Apoyo).
- zh-TW from zh-CN: OpenCC Simplified → Traditional with Taiwan phrasing (s2twp), then Garena Taiwan's role names.
Also the translated What's new notes (src/RosterControl.UI/Strings/Changelog/<code>.md) and the website's texts.
Only what the sister language doesn't have yet is derived (new keyed files, versions and website texts), so hand fixes
to earlier ones stay.
Run with PYTHONUTF8=1; needs `pip install opencc-python-reimplemented`. Then node tools/i18n-merge.mjs es-ES zh-TW."""
import json, os, re, glob

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
I18N = os.path.join(ROOT, 'tools', 'i18n')

WORDS_ES = {
    'agregar': 'añadir', 'agrega': 'añade', 'agregan': 'añaden', 'agregó': 'añadió', 'agregado': 'añadido', 'agregada': 'añadida',
    'agregará': 'añadirá', 'agregarlo': 'añadirlo', 'agregarla': 'añadirla', 'agregarlos': 'añadirlos', 'agregarse': 'añadirse',
    'agregue': 'añada', 'agregues': 'añadas', 'ingresar': 'introducir', 'ingresa': 'introduce', 'costo': 'coste', 'costos': 'costes',
    'presiona': 'pulsa', 'presionar': 'pulsar', 'presione': 'pulse', 'computadora': 'ordenador','soporte': 'apoyo', 'soportes': 'apoyos', 'listo': 'listo', 'vence': 'caduca', 'venció': 'ha caducado',
    'jugar de': 'jugar de',
}
PHRASES_ES = [('otra computadora', 'otro ordenador'), ('una computadora', 'un ordenador'), ('esta computadora', 'este ordenador'), ('tu computadora', 'tu ordenador'), ('de la computadora', 'del ordenador'), ('la computadora', 'el ordenador')]
ROLE_ES = {'Medio': 'Central', 'MEDIO': 'CENTRAL'}

def match_case(word, repl):
    if word.isupper() and len(word) > 1: return repl.upper()
    if word[0].isupper(): return repl[0].upper() + repl[1:]
    return repl

def es_es(text):
    for a, b in PHRASES_ES:
        text = text.replace(a, b)
    if text in ROLE_ES: return ROLE_ES[text]
    text = re.sub(r'\bMedio\b(?=,| o | y |\))', 'Central', text)  # role lists: "Superior, Jungla, Medio, Inferior o Soporte"
    def repl(m):
        w = m.group(0)
        r = WORDS_ES.get(w.lower())
        return match_case(w, r) if r else w
    return re.sub(r'[A-Za-zÁÉÍÓÚáéíóúñÑüÜ]+', repl, text)

def zh_tw(text, cc):
    t = cc.convert(text)
    for a, b in [('上單', '上路'), ('中單', '中路'), ('主升', '主點'), ('程式碼', '代碼'), ('郵箱地址', '電子郵件地址'), ('郵箱', '電子郵件'), ('反饋', '意見回饋'), ('傷害型別', '傷害類型'), ('打賞', '贊助')]:
        t = t.replace(a, b)
    return t

def derive(src, dst, fn):
    os.makedirs(os.path.join(I18N, dst), exist_ok=True)
    for path in sorted(glob.glob(os.path.join(I18N, src, '*.json'))):
        b = json.load(open(path, encoding='utf-8'))
        if 'items' not in b:
            # A keyed addition ({"entries": …}) is derived once; after that the sister file is kept, hand fixes and all.
            target = os.path.join(I18N, dst, os.path.basename(path))
            if 'entries' in b and not os.path.exists(target):
                entries = {k: fn(v) if isinstance(v, str) else {f: fn(x) for f, x in v.items()} for k, v in b['entries'].items()}
                with open(target, 'w', encoding='utf-8', newline='\n') as f:
                    f.write(json.dumps({'entries': entries}, ensure_ascii=False, indent=1) + '\n')
            continue
        if 'list' in b and os.path.exists(os.path.join(I18N, dst, os.path.basename(path))): continue  # likewise for list batches
        items = [None if v is None else fn(v) if isinstance(v, str) else {k: fn(x) for k, x in v.items()} for v in b['items']]
        head = '"list": %s' % json.dumps(b['list']) if 'list' in b else '"start": %d' % b['start']
        out = '{' + head + ', "items": [\n' + ',\n'.join(json.dumps(x, ensure_ascii=False) for x in items) + '\n]}\n'
        open(os.path.join(I18N, dst, os.path.basename(path)), 'w', encoding='utf-8').write(out)
    print(dst, 'from', src)

CHANGELOG = os.path.join(ROOT, 'src', 'RosterControl.UI', 'Strings', 'Changelog')

def _sections(text):
    """(text before the first version, [(version, section text)]) of a What's new file."""
    parts = re.split(r'(?m)^(?=## )', text)
    head, rest = ('', parts) if parts[0].startswith('## ') else (parts[0], parts[1:])
    return head, [(p.split('\n', 1)[0][3:].strip(), p) for p in rest]

def derive_changelog(src, dst, fn):
    """Adds the versions the sister file doesn't have yet; versions already there (and their hand fixes) are kept."""
    path = os.path.join(CHANGELOG, src + '.md')
    if not os.path.exists(path): return
    # Code spans (`K7QM-4XPA`) stay as they are.
    conv = lambda text: '\n'.join(re.sub(r'([^`]+)|(`[^`]*`)', lambda m: fn(m.group(1)) if m.group(1) else m.group(2), l) for l in text.split('\n'))
    src_head, src_sections = _sections(open(path, encoding='utf-8').read().replace('\r\n', '\n'))
    dst_path = os.path.join(CHANGELOG, dst + '.md')
    if os.path.exists(dst_path):
        dst_head, dst_sections = _sections(open(dst_path, encoding='utf-8').read().replace('\r\n', '\n'))
    else:
        dst_head, dst_sections = conv(src_head), []
    have, src_versions = dict(dst_sections), {v for v, _ in src_sections}
    added = [v for v, _ in src_sections if v not in have]
    out = [have[v] if v in have else conv(sec) for v, sec in src_sections] + [sec for v, sec in dst_sections if v not in src_versions]
    with open(dst_path, 'w', encoding='utf-8', newline='\n') as f:
        f.write(dst_head + ''.join(sec if sec.endswith('\n') else sec + '\n' for sec in out).rstrip('\n') + '\n')
    print(dst + '.md', 'from', src + '.md', '(added ' + (', '.join(added) or 'nothing') + ')')

SITE = os.path.join(ROOT, 'tools', 'site')

def derive_site(src, dst, fn, src_dir, dst_dir):
    """The website's texts (tools/site/<code>.json, see tools/site-i18n.mjs); links to the sister site point here."""
    path = os.path.join(SITE, src + '.json')
    if not os.path.exists(path): return
    t = json.load(open(path, encoding='utf-8'))
    # Texts the sister site already has are kept (hand fixes included); only new ones are derived.
    dst_path = os.path.join(SITE, dst + '.json')
    old = json.load(open(dst_path, encoding='utf-8')) if os.path.exists(dst_path) else {}
    def conv(v):
        if isinstance(v, dict): return {k: conv(x) for k, x in v.items()}
        # Convert the words around URLs, not the URLs themselves.
        parts = re.split(r'(https?://\S+)', v)
        return ''.join(p.replace(f'/{src_dir}/', f'/{dst_dir}/') if p.startswith('http') else fn(p) for p in parts)
    kept = old.get('segments', {})
    out = {'languageLabel': old.get('languageLabel') or conv(t['languageLabel']),
           'segments': {k: kept[k] if k in kept else conv(v) for k, v in t['segments'].items()},
           'i18n': old.get('i18n') or conv(t['i18n'])}
    with open(dst_path, 'w', encoding='utf-8', newline='\n') as f:
        f.write(json.dumps(out, ensure_ascii=False, indent=1) + '\n')
    print('site', dst, 'from', src)

if __name__ == '__main__':
    import opencc
    cc = opencc.OpenCC('s2twp')
    derive('es-MX', 'es-ES', es_es)
    derive('zh-CN', 'zh-TW', lambda t: zh_tw(t, cc))
    derive_changelog('es-MX', 'es-ES', es_es)
    derive_changelog('zh-CN', 'zh-TW', lambda t: zh_tw(t, cc))
    derive_site('es-MX', 'es-ES', es_es, 'es', 'es-es')
    derive_site('zh-CN', 'zh-TW', lambda t: zh_tw(t, cc), 'zh-cn', 'zh-tw')
