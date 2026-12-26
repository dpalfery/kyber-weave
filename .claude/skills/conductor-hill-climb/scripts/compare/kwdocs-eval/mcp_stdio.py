"""JSON-RPC calls to an MCP server over its stdin and stdout."""
import json


def rpc_client(process):
    """Return rpc(method, params=None, notify=False), which writes to `process` and waits for the matching reply."""
    n = 0

    def rpc(method, params=None, notify=False):
        nonlocal n
        msg = {'jsonrpc': '2.0', 'method': method}
        if params is not None: msg['params'] = params
        if not notify: n += 1; msg['id'] = n
        process.stdin.write(json.dumps(msg) + '\n'); process.stdin.flush()
        if notify: return None
        while True:
            r = json.loads(process.stdout.readline())
            if r.get('id') == n: return r

    return rpc
