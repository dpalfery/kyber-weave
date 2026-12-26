"""JSON-RPC calls to an MCP server over its stdin and stdout."""
import json, os, subprocess, tempfile

STDERR_TAIL = 2000


def start_server(binary, root):
    """Start `binary` on `root` and return (process, rpc). KW_EXPLORE_DEBUG shows the server's stderr as it runs."""
    # A file, not a pipe: nothing reads stderr while the server runs, and a full pipe would block it.
    errors = None if os.environ.get('KW_EXPLORE_DEBUG') else tempfile.TemporaryFile(mode='w+', errors='replace')
    process = subprocess.Popen([binary, '--repo-root', root], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
        stderr=errors, text=True, cwd=root)
    return process, rpc_client(process, errors)


def rpc_client(process, errors=None):
    """Return rpc(method, params=None, notify=False), which writes to `process` and waits for the matching reply.

    `errors` is the file that receives the server's stderr; its end is quoted when the server stops answering."""
    n = 0

    def closed(method):
        try:
            state = f'exit code {process.wait(timeout=5)}'
        except subprocess.TimeoutExpired:
            state = 'still running'
        tail = ''
        if errors is not None:
            errors.seek(0)
            tail = errors.read()[-STDERR_TAIL:].strip()
        return RuntimeError(f'the MCP server closed its output before answering {method} ({state})'
            + (f'; its last messages:\n{tail}' if tail else ''))

    def rpc(method, params=None, notify=False):
        nonlocal n
        msg = {'jsonrpc': '2.0', 'method': method}
        if params is not None: msg['params'] = params
        if not notify: n += 1; msg['id'] = n
        try:
            process.stdin.write(json.dumps(msg) + '\n'); process.stdin.flush()
        except BrokenPipeError:
            raise closed(method) from None
        if notify: return None
        while True:
            line = process.stdout.readline()
            if not line: raise closed(method)
            if not line.strip(): continue
            try:
                r = json.loads(line)
            except json.JSONDecodeError:
                r = None
            if not isinstance(r, dict):
                raise RuntimeError(f'the MCP server sent a line that is not a JSON-RPC message while answering {method}: {line.strip()[:200]}')
            if r.get('id') == n: return r

    return rpc
