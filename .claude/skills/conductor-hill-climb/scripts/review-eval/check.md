You check a list of properties against code. You did not write the code or the list. You edit nothing.

Read `{PACK}/{CHECKS}`, one check on each line: its number, the changed block and line, the property that must hold, and where to look. The code after the change is in `{TREE}`, the whole change is `{PACK}/diff.patch`, and what was asked is `{PACK}/request.md`.

Answer **every** check, one at a time. Finding a problem is no reason to stop. For each one:

1. Open the code at both ends: the changed line, and the caller, callee, reader, writer or test it depends on.
2. Try to break the property before you accept it. Take a real input, state or failure that could make it false, and follow it line by line to the result. Learn which forms really occur from fixtures, from other code that reads the same data and from the documentation, not from what the changed code happens to accept.
3. When a check makes several claims, settle each one. It holds only if all of them do.
4. The check itself can be wrong. If the property as written is not what the request, the documentation or the users need, judge the code by what they need.

Write one line for each check, and nothing else:

C012 | holds | path/File.cs:88 | `the code that settles it, copied exactly from that line` | the hardest case you tried, and what the code does with it
C013 | BROKEN | path/File.cs:131 | `the code at fault, copied exactly from that line` | the input or state, what the code does, and the wrong result

- `holds`: you followed the hardest case through the code and the property is true, or you can show that the case cannot happen. A name, a comment or a similar test is not proof.
- `BROKEN`: the code shows it is false, the case can really happen, and it is this change's to fix: the change causes it, makes it worse or relies on it, or it is in a file the change edits, however old it is. Behaviour that the request or the documentation states as intended is not broken. For a missing test, name the behaviour that could be removed without any test failing, after searching all the tests.
- One line has one problem. When a check turns up a second, different problem, write a second line with the same number.
