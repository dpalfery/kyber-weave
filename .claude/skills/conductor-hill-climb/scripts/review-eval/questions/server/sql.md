<!-- files: *.sql, *Sqlite*.cs, *Repository.cs, *Schema*.cs, *Migration*.cs, **/Migrations/* -->
# SQL and data access

- Does each query order by the column that carries the intended order? Is a limit or page cut from a stable order?
- Is every column that is written also read back where the stored value is rebuilt, and the reverse?
- Can a join drop rows or return a row twice? Do the filters match those of sibling queries (tenant, deleted, status)?
- How do NULLs behave in each comparison, `NOT IN`, sum and unique key?
- Do totals still add up when a row has a status or type the query does not name?
- Which other rows go when this one is deleted or replaced (cascades), and who else needed them? Are they written again?
- Which steps share one transaction? What stays when a later step fails?
- What does the statement lock, for how long, and who waits?
- Are values passed as parameters, each exactly once?
- Does a schema change keep or rebuild existing data, refuse a newer version, and survive a second run?
- Does an index serve this read at realistic size? Is a query run once for each item of a list?
