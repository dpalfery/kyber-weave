"""Run with: python3 -m unittest discover -s .claude/skills/kw-code-skeptic/scripts"""
import pathlib, sys, tempfile, unittest

sys.path.insert(0, str(pathlib.Path(__file__).parent))
import change_list as c

CS = """using System;

public sealed class Cart
{
    /// <summary>Adds it.</summary>
    public int Add(
        int price)
    {
        if (price < 0)
        {
            return 0;
        }
        var x = new Item(
            price);
        return x.Price;
    }

    public int Total => 3;
}
"""
TEST = "public class CartTests\n{\n    public void Add_NegativePrice_ReturnsZero() { }\n}\n"


def patch(name, first, rows, old=None):
    return f"diff --git a/{old or name} b/{name}\n--- a/{old or name}\n+++ b/{name}\n@@ -{first},0 +{first},{len(rows)} @@\n" + "".join(r + "\n" for r in rows)


class ChangeList(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.tree = pathlib.Path(folder.name)
        for name, text in {"src/Cart.cs": CS, "tests/CartTests.cs": TEST}.items():
            (self.tree / name).parent.mkdir(parents=True)
            (self.tree / name).write_text(text)
        self.good = ("### M001\nMUST: return 0 for a negative price\nVERDICT: holds\nPROOF: src/Cart.cs:9 | `if (price < 0)`\n"
                     "TESTS: tests/CartTests.cs:3 | `Add_NegativePrice_ReturnsZero`\nUNTESTED: a price of zero\n")

    def why(self, text, row="M001 | src/Cart.cs:9 | Add"):
        return [w for _, w in c.check(self.tree, [row], text)]

    def test_line_inside_a_method_belongs_to_that_method(self):
        code = CS.splitlines()
        for line in (5, 6, 7, 8, 11, 13, 14, 15, 16):
            self.assertEqual("Add", c.member_at(code, line)[0], f"line {line}")
        self.assertEqual("Total", c.member_at(code, 18)[0])

    def test_typescript_members_are_found(self):
        code = ["export const load = async (id: string) => {", "  const n = 1", "  void send({", "    n,", "  })", "}", "class A {", "  run(x: number): void {", "    go()", "  }", "}"]
        self.assertEqual(["load", "load", "run"], [c.member_at(code, n)[0] for n in (2, 4, 9)])

    def test_every_kind_of_file_is_listed(self):
        diff = (patch("src/Cart.cs", 9, ["+        if (price < 0)"]) + patch("tests/CartTests.cs", 3, ["+x"]) + patch("docs/a.md", 1, ["+a"]) + patch("docs/b.md", 1, ["+b"])
                + patch("ci.yml", 1, ["+a: 1"]) + patch("package-lock.json", 1, ["+{}"])
                + "diff --git a/src/Old.cs b/src/Old.cs\ndeleted file mode 100644\n--- a/src/Old.cs\n+++ /dev/null\n@@ -1 +0,0 @@\n-class Old {}\n"
                + "diff --git a/src/X.cs b/src/Y.cs\nsimilarity index 100%\nrename from src/X.cs\nrename to src/Y.cs\n"
                + "diff --git a/logo.png b/logo.png\nBinary files a/logo.png and b/logo.png differ\n")
        rows = "\n".join(map(c.show, c.parts(self.tree, diff)))
        for expected in ("M001 | src/Cart.cs:9 | Add", "T001 | tests/CartTests.cs", "documentation, with b.md", "ci.yml", "SKIPPED | package-lock.json", "src/Old.cs:1 | deleted", "src/Y.cs", "logo.png"):
            self.assertIn(expected, rows)

    def test_removed_line_that_looks_like_a_header_is_counted(self):
        self.assertEqual([("a.sql", False, [(4, "-- old note")])], list(c.changes(patch("a.sql", 4, ["--- old note"]))))

    def test_long_function_is_asked_about_in_parts(self):
        (self.tree / "big.py").write_text("def big():\n" + "    x = 1\n" * 150)
        rows = c.parts(self.tree, patch("big.py", 2, ["+    x = 1"] * 150))
        self.assertEqual(150, sum(int(r[3].split(", ")[-1].split()[0]) for r in rows))
        self.assertGreater(len(rows), 1)

    def test_complete_answer_is_accepted(self):
        self.assertEqual([], self.why(self.good))
        self.assertEqual([], self.why(self.good.replace("### M001", "**M001**").replace("MUST:", "- **MUST:**").replace("PROOF:", "- **PROOF**:")))

    def test_bad_answers_are_sent_back(self):
        for old, new, reason in (("if (price < 0)", "if (price <= 0)", "PROOF"), ("holds", "probably", "VERDICT"), ("Add_NegativePrice_ReturnsZero", "Add_Works", "TESTS"),
                                 ("return 0 for a negative price", "be right", "MUST"), ("UNTESTED: a price of zero", "", "UNTESTED"),
                                 ("tests/CartTests.cs:3 | `Add_NegativePrice_ReturnsZero`", "src/Cart.cs:9 | `if (price < 0)`", "test file"),
                                 ("src/Cart.cs:9 |", "../../etc/passwd:1 |", "PROOF")):
            with self.subTest(new):
                self.assertIn(reason, self.why(self.good.replace(old, new))[0])
        self.assertEqual(["no answer"], self.why(self.good.replace("M001", "M002")))

    def test_no_test_needs_the_missing_cases_or_a_reason(self):
        named = "tests/CartTests.cs:3 | `Add_NegativePrice_ReturnsZero`"
        self.assertEqual([], self.why(self.good.replace(named, "none")))
        self.assertIn("name the cases", self.why(self.good.replace(named, "none").replace("a price of zero", "none"))[0])
        self.assertEqual([], self.why(self.good.replace(named, "not needed: only a comment changed").replace("a price of zero", "none")))

    def test_last_answer_counts(self):
        self.assertEqual([], self.why(self.good.replace("holds", "maybe") + self.good))


if __name__ == "__main__":
    unittest.main()
