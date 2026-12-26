#!/usr/bin/env python3
"""Checks mcp_stdio.py against small fake servers. Run: python3 mcp-stdio-test.py"""
import contextlib, re, subprocess, sys, unittest
from unittest import mock
from mcp_stdio import STDERR_TAIL, rpc_client

ANSWER = 'import sys; sys.stdin.readline(); '


class RpcClientTest(unittest.TestCase):
    def rpc(self, code):
        process = subprocess.Popen([sys.executable, '-c', code], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
            stderr=subprocess.PIPE, text=True)
        rpc = rpc_client(process)
        self.addCleanup(self.stop, process)
        return process, rpc

    @staticmethod
    def stop(process):
        process.kill()
        process.wait()
        process.stdout.close()
        with contextlib.suppress(BrokenPipeError):
            process.stdin.close()

    def test_returns_the_matching_reply_past_blank_lines_and_other_messages(self):
        _, rpc = self.rpc(ANSWER + r"""print('\n  \n{"method":"note"}\n{"id":1,"result":7}', flush=True)""")
        self.assertEqual(rpc('ping')['result'], 7)

    def test_a_server_that_exits_is_named_with_its_code_and_last_messages(self):
        _, rpc = self.rpc(ANSWER + "sys.stderr.write('no index here'); sys.exit(3)")
        with self.assertRaisesRegex(RuntimeError, r'(?s)closed its output before answering ping \(exit code 3\).*no index here'):
            rpc('ping')

    def test_only_the_end_of_a_long_error_output_is_quoted(self):
        # More than a pipe holds, so this also shows that the server is never blocked on it.
        _, rpc = self.rpc("import sys; sys.stderr.write('start' + 'x' * 300000 + 'end'); sys.stderr.flush(); " + ANSWER)
        with self.assertRaises(RuntimeError) as caught:
            rpc('ping')
        self.assertTrue(str(caught.exception).endswith('xend'))
        self.assertNotIn('start', str(caught.exception))
        self.assertLess(len(str(caught.exception)), STDERR_TAIL + 200)

    def test_a_server_gone_before_the_request_is_reported_the_same_way(self):
        process, rpc = self.rpc('import sys; sys.exit(4)')
        process.wait()
        with self.assertRaisesRegex(RuntimeError, r'before answering ping \(exit code 4\)'):
            rpc('ping')

    def test_a_server_that_closes_its_output_but_runs_on_is_reported_as_running(self):
        process, rpc = self.rpc(ANSWER + 'import os, time; os.close(1); time.sleep(60)')
        with mock.patch.object(process, 'wait', side_effect=subprocess.TimeoutExpired('server', 5)):
            with self.assertRaisesRegex(RuntimeError, r'before answering ping \(still running\)'):
                rpc('ping')

    def test_a_line_that_is_not_a_message_is_quoted(self):
        for line in ('null', '42', '[]', 'Starting up'):
            with self.subTest(line=line):
                _, rpc = self.rpc(ANSWER + f'print({line!r}, flush=True)')
                with self.assertRaisesRegex(RuntimeError, 'not a JSON-RPC message while answering ping: ' + re.escape(line) + '$'):
                    rpc('ping')


if __name__ == '__main__':
    unittest.main()
