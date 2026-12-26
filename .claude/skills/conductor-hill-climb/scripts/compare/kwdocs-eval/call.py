#!/usr/bin/env python3
"""call.py <server> <repo-root> <tool> '<json args>' [<tool> '<json>' ...] : print each response's size and text"""
import json,sys
from mcp_stdio import start_server
srv,root=sys.argv[1],sys.argv[2]; pairs=sys.argv[3:]
p, rpc = start_server(srv, root)
rpc('initialize',{'protocolVersion':'2025-06-18','capabilities':{},'clientInfo':{'name':'e','version':'1'}}); rpc('notifications/initialized',notify=True)
for i in range(0,len(pairs),2):
    r=rpc('tools/call',{'name':pairs[i],'arguments':json.loads(pairs[i+1])})
    t=''.join(c.get('text','') for c in r.get('result',{}).get('content',[])) or json.dumps(r)[:500]
    print(f'=== {pairs[i]} {pairs[i+1]} -> {len(t)} chars'); print(t[:1600])
p.terminate()
