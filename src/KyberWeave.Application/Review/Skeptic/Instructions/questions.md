## Questions about single methods

Code looked at what each changed method uses, and chose the questions that bugs hide behind. A method that none of them fits gets **m**. Each letter asks one of them:

- **a**: One part of what it reads is missing, null or of another type. Does the rest still come through?
- **b**: What it gets is empty, blank or not there. What comes back, and can the caller tell that from a real answer?
- **c**: More arrives than its limit allows. Does the answer say so, and does the advice in it then help?
- **d**: Which call can throw something that no `catch` on the way names? Who sees it, and how?
- **e**: Does it ask for the same thing twice, or once for each item what it could ask once for all?
- **f**: The same name comes in another letter case, twice, or with another separator or ending. Does it still match, and only once?
- **g**: No recorded answer of the real program holds this field. Where does it come from?
- **h**: Does it give what the comment above it promises on each line where it ends?
- **i**: It catches an error and does nothing with it. Who should learn that it failed, and what do they see now?
- **j**: It reports a value that never changes. Does the reader of that value take it for a real one?
- **k**: It reads the same thing twice in a row. What goes wrong when the two answers differ, and why is one read not enough?
- **m**: What does it set, send or return now that it did not before this change? Follow that to every place that uses it, also later in the program. Does each one still get what it counts on?

Think of the input first, then follow it line by line to what the caller gets. A problem does not finish a question: go on until you have followed every way and seen every place. Write one line for each problem, as soon as you have it. Two problems get two lines with the same number and letter. Where you find none, one line says why:

M1a | handled | path/File.cs:40 | what handles it
M1b | Major | path/File.cs:52 | what goes wrong, and when | the input, and the wrong result it gives
M1b | Minor | path/Other.cs:17 | what else goes wrong, and when | the input, and the wrong result it gives
M1f | cannot happen | path/File.cs:31 | what rules it out

Put a severity where something goes wrong. That line is the report, so do not write the problem a second time.
