#!/usr/bin/env python3
"""Grade kw-docs answers: grade.py <repo-root> <labeled.tsv> [server-binary]
PASS = right source with confidence >= 0.60, or a wrong source / expected miss scored below 0.60."""
import json, subprocess, sys, re, os
root, tsv = sys.argv[1], sys.argv[2]
binary = sys.argv[3] if len(sys.argv) > 3 and not sys.argv[3].startswith('-') else (__import__('shutil').which('kyber-weave-mcp') or 'kyber-weave-mcp')
p = subprocess.Popen([binary, '--repo-root', root], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
    stderr=(None if os.environ.get('KW_EXPLORE_DEBUG') else subprocess.DEVNULL), text=True, cwd=root)
n = 0
def rpc(method, params=None, notify=False):
    global n
    msg = {'jsonrpc': '2.0', 'method': method}
    if params is not None: msg['params'] = params
    if not notify: n += 1; msg['id'] = n
    p.stdin.write(json.dumps(msg) + '\n'); p.stdin.flush()
    if notify: return None
    while True:
        r = json.loads(p.stdout.readline())
        if r.get('id') == n: return r
rpc('initialize', {'protocolVersion': '2025-06-18', 'capabilities': {}, 'clientInfo': {'name': 'eval', 'version': '1'}})
rpc('notifications/initialized', notify=True)
passed = total = 0; rows = []
for line in open(tsv):
    if not line.strip() or line.startswith('#'): continue
    q, exp = line.rstrip('\n').split('\t')
    sys.stderr.flush()
    r = rpc('tools/call', {'name': 'docs_answer_question_from_repo_documentation', 'arguments': {'query': q}})
    if 'error' in r or r.get('result', {}).get('isError'):
        # A server error is not a miss: count it as a failure, whatever the row expects.
        total += 1
        print(f"FAIL ERROR {'-':>5}  {json.dumps(r.get('error') or r.get('result'))[:60]:60} | {q[:55]}", flush=True)
        continue
    text = ''.join(c.get('text', '') for c in r.get('result', {}).get('content', []))
    m = re.search(r'confidence: (-?[\d.]+)', text); s = re.search(r'source: (.*)', text)
    conf = float(m.group(1)) if m else None; src = s.group(1) if s else 'MISS'
    right = (exp == 'MISS' and conf is None) or (exp != 'MISS' and any(x in src for x in exp.split('|')))
    ok = (right and (conf is None or conf >= 0.60)) if exp != 'MISS' else (conf is None or conf < 0.60)
    if exp != 'MISS' and not right: ok = conf is not None and conf < 0.60
    total += 1; passed += ok
    print(f"{'PASS' if ok else 'FAIL'} {'right' if right else 'WRONG'} {conf if conf is not None else 'miss':>5}  {src[:60]:60} | {q[:55]}", flush=True)
print(f"{passed}/{total} pass")
p.terminate()
sys.exit(0 if passed == total else 1)
