Your part is the intent: what this change was asked to do, cut into promises. For each promise, find the code that keeps it, and the test that would fail if it were broken. Read that test before you name it: a test that only runs the code does not count.

Answer each number with one line of its own, in one of these forms:

P1 | kept | path/File.cs:12 | the name of the test method
P2 | kept | path/File.cs:40 | none
P3 | broken | path/File.cs:60 | what is missing, half done or different, and when | the input and the wrong result
P4 | no promise | why, such as background or a reason
P5 | see P1

Ask `docs_answer_question_from_repo_documentation` whether an earlier decision covers the subject.

Then look for what the change does that nobody asked for. Report each as a line of kind `promise`, under the name of its file. When there is nothing, write `No findings.`
