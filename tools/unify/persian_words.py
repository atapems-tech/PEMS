"""Persian texts say Persian words (SCRUM-1512): the words stand in persian_words.json, one word for one term.

    python tools/unify/persian_words.py --check     refuses an English word that is neither translated nor kept
    python tools/unify/persian_words.py --write     writes the words of the list into the Persian texts

`same` in the list keeps one English text from being said in two ways that mean the same.
A name in capitals (MOC, RCM), a name of the code (CamelCase, lower case), a unit and what stands in quotes or braces are no words."""
import glob, json, os, re, sys

HERE = os.path.dirname(os.path.abspath(__file__))
LIST = json.load(open(os.path.join(HERE, 'persian_words.json'), encoding='utf-8'))
WORDS, PHRASES, SAME, STAYS = LIST['words'], LIST['phrases'], LIST['same'], set(LIST['stays'])
FILES = ('PEMS.Persistence/Definitions/System/*/core/*.json', 'PEMS.UI.Abstractions/default-texts.json')
TEXT = re.compile(r'("fa"\s*:\s*")((?:[^"\\]|\\.)*)(")')
BOTH = re.compile(r'("en"\s*:\s*"(?P<en>[^"\\]*)"\s*,\s*"fa"\s*:\s*"|"fa"\s*:\s*"(?=[^"\\]*"\s*,\s*"en"\s*:\s*"(?P<after>[^"\\]*)"))(?P<fa>[^"\\]*)(?=")')
PERSIAN = re.compile('[\u0600-\u06ff]')
TERM = '(?:' + '|'.join(sorted(map(re.escape, WORDS), key=len, reverse=True)) + ')'
ALONE = r'(?<![A-Za-z0-9_.\-/{\'`=:#+])(?<![A-Za-z] )(?<![A-Za-z], )(%s)(?![A-Za-z0-9_\-/}\'`=+])(?!,? [A-Za-z]{2})(?![.:][A-Za-z])'
WORD = re.compile(ALONE % TERM)
AGAIN = re.compile(r'(?<=[\u0600-\u06ff]) \(%s\)' % TERM)   # a Persian word with its English in brackets behind it
LEFT = re.compile(r'(?<![A-Za-z0-9_.\-/{\'`=:#+])[A-Z][a-z]{2,}(?: [A-Z][a-z]+)*(?![A-Za-z0-9_\-/}\'`=])')


def said(text):
    """The text with the words of the list, their endings joined the Persian way."""
    if not PERSIAN.search(text): return text
    for old, now in PHRASES.items(): text = text.replace(old, now)
    new = WORD.sub(lambda m: '\x01' + WORDS[m[1]] + '\x02', AGAIN.sub('', text))
    new = re.sub('\x02[ \u200c]?ها', '\x02\u200cها', new)
    new = re.sub('([\u0600-\u06ff])\x02 ای(?![\u0600-\u06ff])', lambda m: m[1] + ('\u200cای' if m[1] in 'یهاو' else 'ی') + '\x02', new)
    new = re.sub(r'(\S+ \S+): \x01\1\x02$', r'\1', new)
    return new.replace('\x01', '').replace('\x02', '')


def left(text):
    return [w for w in LEFT.findall(re.sub(r'\{[^}]*\}|<[^>]+>|https?://\S+|جدول‌?(?:های)? \w+', '', text)) if w not in STAYS] if PERSIAN.search(text) else []


def main(write):
    open_words, changed = {}, {}
    for path in sorted(p for pattern in FILES for p in glob.glob(pattern)):
        with open(path, encoding='utf-8', newline='') as f: raw = f.read()
        def one(m):
            new = said(m[2])
            if new != m[2]: changed[m[2]] = new
            for w in left(new): open_words.setdefault(w, (os.path.basename(path), new[:90]))
            return m[1] + new + m[3]
        def same(m):
            new = SAME.get(m['en'] or m['after'] or '', {}).get(m['fa'], m['fa'])
            if new != m['fa']: changed[m['fa']] = new
            return m[1] + new
        out = BOTH.sub(same, TEXT.sub(one, raw))
        if write and out != raw:
            json.loads(out)
            with open(path, 'w', encoding='utf-8', newline='') as f: f.write(out)
    return changed, open_words


if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8')
    changed, open_words = main('--write' in sys.argv)
    for word, (where, text) in open_words.items(): print(f'{word}: neither translated nor kept ({where}: {text})')
    if '--write' not in sys.argv: [print(f'not said yet: {old[:90]}') for old in changed]
    print(f'persian words: {len(changed)} text(s) {"written" if "--write" in sys.argv else "to write"}, {len(open_words)} open word(s)')
    sys.exit(1 if open_words or changed and '--write' not in sys.argv else 0)
