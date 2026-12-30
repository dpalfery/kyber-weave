Read `{PACK}/confirmed.md` and nothing else: confirmed problems in one code change, one on each line, found by people who did not see each other's work. Join the lines that report the same problem, so that a developer reads each one once.

Join two lines only when one fix would remove both: the same missing test, the same wrong result from the same cause. Keep them apart when the cause or the fix differs, even on the same line of code. When in doubt, keep them apart.

Write one line for each problem, most harmful first, and nothing else. Name every number exactly once:

F002 F019 | Critical | path/File.cs:898 | the input or state, what the code does, and the wrong result, in one or two plain sentences

Take the severity that the most careful of the joined lines supports. Do not add a problem, drop one or change what it says.
