<!-- files: *.tsx, *.jsx -->
# React

- Does each effect list everything it reads, and undo everything it starts? What happens when it runs twice, or after unmount?
- Does a query or memo key include everything that changes its result? After a write or a live event, is every view that shows the data refreshed?
- Are loading, empty, error and stale shown as different things? Does an error leave old data on screen without saying so?
- Is state copied from props or server data that later changes?
- Are list keys stable and unique? Does state follow the right row when the list changes?
- Does a callback use a value from an old render?
- Can a malformed item take down the whole page?
- Can the control be reached and understood by keyboard and screen reader, and are live changes announced?
- Is a user prevented only in the interface from doing what the server should refuse?
