#!/usr/bin/env python3
"""Ask kw-docs questions over MCP stdio. Usage: ask.py <repo-root> <questions.txt> [server-binary]
One question per line; prints confidence, source and answer length per question."""
import json, subprocess, sys, re
root, qfile = sys.argv[1], sys.argv[2]
binary = sys.argv[3] if len(sys.argv) > 3 else (__import__('shutil').which('kyber-weave-mcp') or 'kyber-weave-mcp')
p = subprocess.Popen([binary, '--repo-root', root], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=(None if __import__('os').environ.get('KW_EXPLORE_DEBUG') else subprocess.DEVNULL), text=True, cwd=root)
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
verbose = '-v' in sys.argv
failed = False
for q in [l.strip() for l in open(qfile) if l.strip() and not l.startswith('#')]:
    r = rpc('tools/call', {'name': 'docs_answer_question_from_repo_documentation', 'arguments': {'query': q}})
    if 'error' in r or r.get('result', {}).get('isError'):
        failed = True
        print(f"{'ERROR':>6}  {json.dumps(r.get('error') or r.get('result'))[:80]}  | {q[:70]}")
        continue
    text = ''.join(c.get('text', '') for c in r.get('result', {}).get('content', []))
    conf = re.search(r'confidence: (-?[\d.]+)', text); src = re.search(r'source: (.*)', text)
    print(f"{conf.group(1) if conf else 'MISS':>6}  {len(text):6}  {src.group(1)[:80] if src else '-'}  | {q[:70]}")
    if verbose: print(text[:1500], '\n---')
p.terminate()
sys.exit(1 if failed else 0)
