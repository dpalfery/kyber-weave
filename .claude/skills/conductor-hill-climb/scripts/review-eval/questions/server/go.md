<!-- files: *.go -->
# Go (untested)

- Is every error checked, wrapped with `%w` where a caller tests it, and not replaced by a zero value?
- Can a typed nil end up in a non-nil interface? Is a nil map written to?
- Does each goroutine have a way to end and to report failure? Can a send or receive block forever once its peer stops?
- Is the caller's context passed on, and each cancel function called?
- Are response bodies, rows and files closed on every path, and `rows.Err()` checked? Is `defer` used in a long loop?
- Is a map, slice or counter shared without a lock? Is a lock copied, or held across I/O?
- Does an `append` or returned slice share memory with one that another owner changes?
- Can an integer conversion overflow or turn negative?
