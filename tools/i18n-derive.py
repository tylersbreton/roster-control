"""Derives two translations from their sister languages (tools/i18n/<code>/*.json batches):
- es-ES from es-MX: Spain's usual words (añadir, coste, introducir, ordenador) and Riot Spain's role names (Central, Apoyo).
- zh-TW from zh-CN: OpenCC Simplified → Traditional with Taiwan phrasing (s2twp), then Garena Taiwan's role names.
Also the translated What's new notes, src/RosterControl.UI/Strings/Changelog/<code>.md.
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
        if 'items' not in b: continue  # keyed additions are written per language
        items = [None if v is None else fn(v) if isinstance(v, str) else {k: fn(x) for k, x in v.items()} for v in b['items']]
        head = '"list": %s' % json.dumps(b['list']) if 'list' in b else '"start": %d' % b['start']
        out = '{' + head + ', "items": [\n' + ',\n'.join(json.dumps(x, ensure_ascii=False) for x in items) + '\n]}\n'
        open(os.path.join(I18N, dst, os.path.basename(path)), 'w', encoding='utf-8').write(out)
    print(dst, 'from', src)

CHANGELOG = os.path.join(ROOT, 'src', 'RosterControl.UI', 'Strings', 'Changelog')

def derive_changelog(src, dst, fn):
    path = os.path.join(CHANGELOG, src + '.md')
    if not os.path.exists(path): return
    lines = open(path, encoding='utf-8').read().splitlines()
    # Code spans (`K7QM-4XPA`) stay as they are.
    out = [re.sub(r'([^`]+)|(`[^`]*`)', lambda m: fn(m.group(1)) if m.group(1) else m.group(2), l) for l in lines]
    with open(os.path.join(CHANGELOG, dst + '.md'), 'w', encoding='utf-8', newline='\n') as f:
        f.write('\n'.join(out) + '\n')
    print(dst + '.md', 'from', src + '.md')

SITE = os.path.join(ROOT, 'tools', 'site')

def derive_site(src, dst, fn, src_dir, dst_dir):
    """The website's texts (tools/site/<code>.json, see tools/site-i18n.mjs); links to the sister site point here."""
    path = os.path.join(SITE, src + '.json')
    if not os.path.exists(path): return
    t = json.load(open(path, encoding='utf-8'))
    def conv(v):
        if isinstance(v, dict): return {k: conv(x) for k, x in v.items()}
        # Convert the words around URLs, not the URLs themselves.
        parts = re.split(r'(https?://\S+)', v)
        return ''.join(p.replace(f'/{src_dir}/', f'/{dst_dir}/') if p.startswith('http') else fn(p) for p in parts)
    out = {'languageLabel': conv(t['languageLabel']), 'segments': {k: conv(v) for k, v in t['segments'].items()}, 'i18n': conv(t['i18n'])}
    with open(os.path.join(SITE, dst + '.json'), 'w', encoding='utf-8', newline='\n') as f:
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
