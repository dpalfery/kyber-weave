
  11. **MAKE A LIST FIRST, THEN PROVE EVERY LINE OF IT**
     - Do not start by looking for problems: you will find a few and stop. First go through the diff block by block, tests aside, and list what must be true for each block to be right.
     - Write each line as one case: when <one input, state or failure>, <the member> must <the exact result>. "Handles errors correctly" is not a line.
     - Give every changed block at least one line and a risky block up to five. Then add lines for the whole change: each thing the request asks for, and each caller, reader, document or list outside the diff that must change with it.
     - Write what the request and the users need, not what the code happens to do.
     - Take the lines one at a time. Open the code at both ends, the changed line and whatever calls it, reads its result or feeds it. Try to break the line before you accept it. Finding a problem is no reason to stop.
     - Report every broken line as a finding. End the report with a **CHECKED** section: one short row for each line, with `holds` or `BROKEN` and the file and line that settles it. A line without a place in the code has not been checked: go back and check it.
