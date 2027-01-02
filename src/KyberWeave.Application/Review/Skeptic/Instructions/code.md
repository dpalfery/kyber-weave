Your part is the code. Look up who calls each changed method with `code_list_callers_of_symbol`, and check that each caller still gets what it expects. The lookup can miss a caller, and it does not see links made by text, such as settings, routes and environment variables. `code_list_every_mention_of_name` shows those lines.

Where a comment promises something, or a caller must tell several answers apart, `code_list_ways_out_of_method` lists each way the method can end. For code that reads JSON from another program, `code_compare_json_fields_with_recordings` names the fields that this program never sent in any recorded answer.

Behaviour can change while the signature stays the same. When the change alters one of these, go and look at the other side:

- what it returns, or when that is null or empty: every caller
- what it throws: the `catch` that must handle exactly that
- a check, limit or default: input that was fine before, and input that is missing, empty or given twice
- the order, or what runs at the same time: what is left behind when it stops halfway
- what it stores or deletes: the data that is already there
- how much it reads at once: the largest real amount
- who may do it, or what comes in from outside: the worst that an outsider can send
- code it removed or wrote again: who still needs the old code, and which helper already does the same

Then look at each changed type as the developer who must change it next year:

- Does it stand where this project keeps such code, and does it depend only on what that place may depend on?
- Does it do one job? What would you have to read to change one thing in it?
- Is there already a helper, a type or a pattern in this project for what it does?
- Does a name, a default or a fallback hide what happens, such as a missing service that is quietly replaced?

Your list can hold pairs of methods that look alike, with a number. Open both and answer each number with one line of its own:

S1 | repeated | what one shared method would do for both
S2 | different | why they must stay apart
