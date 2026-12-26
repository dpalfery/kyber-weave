"""JSON-RPC calls to an MCP server over its stdin and stdout."""
import json, os, subprocess, threading

STDERR_TAIL = 2000


def start_server(binary, root):
    """Start `binary` on `root` and return (process, rpc). KW_EXPLORE_DEBUG shows the server's stderr as it runs."""
    process = subprocess.Popen([binary, '--repo-root', root], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
        stderr=None if os.environ.get('KW_EXPLORE_DEBUG') else subprocess.PIPE, text=True, cwd=root)
    return process, rpc_client(process)


def keep_tail(stream):
    """Drain `stream` as it is written, so the writer never blocks, and return a function that gives its last STDERR_TAIL bytes."""
    tail = bytearray()

    def drain():
        with stream:
            while chunk := stream.buffer.read1(4096):
                tail.extend(chunk)
                del tail[:-STDERR_TAIL]

    reader = threading.Thread(target=drain, daemon=True)
    reader.start()

    def read():
        reader.join(timeout=1)
        return bytes(tail).decode(errors='replace').strip()

    return read


def rpc_client(process):
    """Return rpc(method, params=None, notify=False), which writes to `process` and waits for the matching reply.

    When the server's stderr is a pipe, its end is quoted if the server stops answering."""
    n = 0
    last_messages = keep_tail(process.stderr) if process.stderr else str

    def closed(method):
        try:
            state = f'exit code {process.wait(timeout=5)}'
        except subprocess.TimeoutExpired:
            state = 'still running'
        tail = last_messages()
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
