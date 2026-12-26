#!/usr/bin/env python3
"""call.py <server> <repo-root> <tool> '<json args>' [<tool> '<json>' ...] : print each response's size and text"""
import json,subprocess,sys
from mcp_stdio import rpc_client
srv,root=sys.argv[1],sys.argv[2]; pairs=sys.argv[3:]
p=subprocess.Popen([srv,'--repo-root',root],stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.DEVNULL,text=True,cwd=root)
rpc = rpc_client(p)
rpc('initialize',{'protocolVersion':'2025-06-18','capabilities':{},'clientInfo':{'name':'e','version':'1'}}); rpc('notifications/initialized',notify=True)
for i in range(0,len(pairs),2):
    r=rpc('tools/call',{'name':pairs[i],'arguments':json.loads(pairs[i+1])})
    t=''.join(c.get('text','') for c in r.get('result',{}).get('content',[])) or json.dumps(r)[:500]
    print(f'=== {pairs[i]} {pairs[i+1]} -> {len(t)} chars'); print(t[:1600])
p.terminate()
