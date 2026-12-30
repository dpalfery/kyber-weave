"""Offline check of routing-test.py's parser and prompt list: no Copilot run, no spend."""
import importlib.util
import json
import pathlib
import unittest

SPEC = importlib.util.spec_from_file_location("routing", pathlib.Path(__file__).with_name("routing-test.py"))
routing = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(routing)


def event(kind, **data):
    return json.dumps({"type": kind, "data": data})


def bash(command):
    return ("bash", {"command": command})


class ParserCheck(unittest.TestCase):
    def test_reads_units_tools_and_pick_and_skips_what_is_not_an_event(self):
        lines = ["not json", "3", '{"type": "x", "data": [1]}',
                 event("tool.execution_start", toolName="report_intent", arguments={}),
                 event("tool.execution_start", toolName="bash", arguments={"command": "gh issue view 414"}),
                 event("assistant.message", content="Flow: `kw-spec`, because you asked."),
                 event("session.usage_checkpoint", totalNanoAiu=2_000_000_000)]
        units, _, tools, pick = routing.parse("\n".join(lines))
        self.assertEqual((2_000_000_000, [bash("gh issue view 414")], "kw-spec"), (units, tools, pick))

    def test_no_usage_is_unknown_not_zero(self):
        for value in (True, -1):
            self.assertIsNone(routing.parse(event("session.usage_checkpoint", totalNanoAiu=value))[0], value)

    def test_two_different_picks_count_as_none(self):
        reply = event("assistant.message", content="Flow: kw-spec\nFlow: kw-plan-and-execute")
        self.assertIsNone(routing.parse(reply)[3])

    def test_only_a_lone_read_only_view_is_a_fetch(self):
        self.assertTrue(routing.is_fetch(bash("gh pr view 12 --comments")))
        for command in ("gh issue view 414 && cat src/Jobs.cs", "gh pr merge 12", "gh pr view $(cat x)", "cat a"):
            self.assertFalse(routing.is_fetch(bash(command)), command)

    def test_the_prompt_list_loads_with_its_must_pass_rows(self):
        rows = routing.load_prompts()
        self.assertEqual((20, 3), (len(rows), sum(row[3] for row in rows)))


if __name__ == "__main__":
    unittest.main()
