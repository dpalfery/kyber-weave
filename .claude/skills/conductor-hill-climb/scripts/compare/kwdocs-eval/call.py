#!/usr/bin/env python3
"""call.py <server> <repo-root> <tool> '<json args>' [<tool> '<json>' ...] : print each response's size and text"""
import json,subprocess,sys
srv,root=sys.argv[1],sys.argv[2]; pairs=sys.argv[3:]
p=subprocess.Popen([srv,'--repo-root',root],stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.DEVNULL,text=True,cwd=root)
n=0
def rpc(m,pa=None,note=False):
    global n
    msg={'jsonrpc':'2.0','method':m}
    if pa is not None: msg['params']=pa
    if not note: n+=1; msg['id']=n
    p.stdin.write(json.dumps(msg)+'\n'); p.stdin.flush()
    if note: return
    while True:
        r=json.loads(p.stdout.readline())
        if r.get('id')==n: return r
rpc('initialize',{'protocolVersion':'2025-06-18','capabilities':{},'clientInfo':{'name':'e','version':'1'}}); rpc('notifications/initialized',note=True)
for i in range(0,len(pairs),2):
    r=rpc('tools/call',{'name':pairs[i],'arguments':json.loads(pairs[i+1])})
    t=''.join(c.get('text','') for c in r.get('result',{}).get('content',[])) or json.dumps(r)[:500]
    print(f'=== {pairs[i]} {pairs[i+1]} -> {len(t)} chars'); print(t[:1600])
p.terminate()
