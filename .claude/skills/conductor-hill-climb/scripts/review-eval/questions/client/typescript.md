<!-- files: *.ts, *.tsx, *.js, *.jsx, *.mjs, *.cts, *.mts -->
# TypeScript and JavaScript

- Is data from the network, storage, a file or a message checked at run time, or only cast with `as`? What if the reply is an error page or an older shape?
- Do `||` and `??` treat `0`, `''`, `false`, `null` and `NaN` as intended? What does `Number('')` or an invalid date do here?
- Is every promise awaited or given a failure path? Does `Promise.all` lose the good results when one fails? Is `response.ok` checked?
- Can an older, slower reply overwrite a newer one? Is the old request cancelled?
- Is every listener, timer and subscription removed, and the same function passed to remove it? What was missed while a connection was down, and is it fetched again?
- Is an object or array changed that someone else holds?
- Can a key from outside reach `__proto__`, or text from outside reach `innerHTML`, a URL or `eval`?
- In Node: are child process errors, exit codes and closed pipes handled? Is a file read, then checked again?
