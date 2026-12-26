#!/usr/bin/env python3
"""Checks mcp_stdio.py against small fake servers. Run: python3 mcp-stdio-test.py"""
import subprocess, sys, tempfile, unittest
from unittest import mock
from mcp_stdio import rpc_client

ANSWER = 'import sys; sys.stdin.readline(); '


class RpcClientTest(unittest.TestCase):
    def rpc(self, code):
        errors = tempfile.TemporaryFile(mode='w+')
        process = subprocess.Popen([sys.executable, '-c', code], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
            stderr=errors, text=True)
        self.addCleanup(errors.close)
        self.addCleanup(process.communicate)
        self.addCleanup(process.kill)
        return process, rpc_client(process, errors)

    def test_returns_the_matching_reply_past_blank_lines_and_other_messages(self):
        _, rpc = self.rpc(ANSWER + r"""print('\n  \n{"method":"note"}\n{"id":1,"result":7}', flush=True)""")
        self.assertEqual(rpc('ping')['result'], 7)

    def test_a_server_that_exits_is_named_with_its_code_and_last_messages(self):
        _, rpc = self.rpc(ANSWER + "sys.stderr.write('no index here'); sys.exit(3)")
        with self.assertRaisesRegex(RuntimeError, r'(?s)closed its output before answering ping \(exit code 3\).*no index here'):
            rpc('ping')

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
                with self.assertRaisesRegex(RuntimeError, 'not a JSON-RPC message while answering ping: '):
                    rpc('ping')


if __name__ == '__main__':
    unittest.main()
