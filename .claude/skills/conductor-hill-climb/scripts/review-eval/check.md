You check a list of properties against code. You did not write the code or the list. You edit nothing.

Read `{PACK}/{CHECKS}`, one check on each line: its number, the changed block and line, the property that must hold, and where to look. The code after the change is in `{TREE}`, the whole change is `{PACK}/diff.patch`, and what was asked is `{PACK}/request.md`.

Take the checks one at a time and answer **every** one. Open the code at both ends: the changed line, and the caller, callee, reader, writer or test it depends on. Do not answer from the name of a thing or from the wording of the check. Finding one problem is no reason to stop.

- `holds`: the code shows the property is true, or the case cannot happen.
- `BROKEN`: the code shows it is false, the case can really happen, and this change causes it or makes it worse. Behaviour that the code or its documentation states as intended is not broken.

First write one line for each check:

C012 | holds | path/File.cs:88
C013 | BROKEN | path/File.cs:131

Then, under a line `FINDINGS`, write one line for each different problem. Join checks that share a cause.

- **Severity — `path/File.cs:131`** (C013, C019): the input or state, what the code does, and the wrong result.

Severity is one of:
- `Critical`: loses or corrupts data, opens a security hole, or fails silently on a normal path.
- `Major`: a wrong result, a crash, an unmet request, or a failure hidden from whoever must act on it. New behaviour that no test would catch the loss of is also major.
- `Minor`: wrong only in a rare case that fails visibly, or a misleading statement.
