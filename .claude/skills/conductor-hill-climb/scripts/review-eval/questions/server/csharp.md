<!-- files: *.cs -->
# C#

- Can a value be null where it is used: a failed `as`, a `Try` call that returned false, a lookup, deserialised data? Is `!` hiding a null that can happen?
- Who disposes each stream, connection, timer, semaphore and registration, also on an exception or early return? Is anything used after its `using` ended?
- Is every task awaited or its failure observed? Any `async void`, `.Result`, `.Wait()`, or a cancellation token accepted but not passed on? Is `OperationCanceledException` treated as an ordinary failure?
- Does an exception filter or a base-type `catch` take more kinds of failure than the block can handle? Can a handler or cleanup step itself throw?
- Is a lazy sequence enumerated twice, or after the thing it reads from changed or closed?
- Do `First`, `Single`, an indexer, or `ToDictionary` with repeated keys meet input that breaks them?
- For a `switch` or pattern match, what happens to a value no arm expects? Does a new enum member reach every switch?
- Do equality, hash codes and string comparisons agree on case and culture? Are numbers and dates formatted and parsed with the invariant culture? Are UTC and local times mixed?
- With `JsonElement` or `JsonNode`, is `ValueKind` checked for every shape that can arrive? What does a wrong type give: an exception, null or silence?
- Is shared state in a static, singleton or cache touched from several threads? Is a failed `Lazy` or `Task` kept forever?
- Is a service registered with a lifetime that fits what it holds? Does a singleton keep a scoped service?
- Is a parameter, header or key added twice on some path?
- Do new interface members have a correct implementation in every implementer, fakes included?
