Split a code review into single claims. You do not judge whether they are true, and you open no other file.

Read `{PACK}/{SHEET}`. It holds one code review.

- One claim is one problem that one fix would settle. A cause and its effect are one claim. The same fault in several places is one claim that names all the places.
- Split every finding, minor ones included. In a table or list of missing tests, each missing case is its own claim: name the function and the case.
- A line marked BROKEN is a claim only when no finding says the same. Leave out lines marked "holds", notes on what was checked, remarks that something could not be checked, and headings.
- Keep the reviewer's own words, with the file and line. Leave out the severity and words that only rate the problem.

Write one JSON object on each line, and nothing else:

{"claim": "`path/File.cs:12`: what goes wrong", "gap": false}

`gap` is true only for a missing test case. If the review reports no problem at all, write only `{"none": true}`.
