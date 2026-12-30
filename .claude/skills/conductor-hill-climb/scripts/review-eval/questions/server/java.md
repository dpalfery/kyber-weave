<!-- files: *.java, *.kt -->
# Java and Kotlin (untested)

- Which call can return null or an empty `Optional`, and is it unboxed or used unchecked?
- Is every stream, connection and result set closed on failure (`try`-with-resources)?
- Is an exception swallowed, or rethrown without its cause? Is `InterruptedException` handled by restoring the interrupt?
- Is a check-then-act or compound update on shared state atomic? Is a plain collection shared between threads? Is lazy initialisation safe?
- Do `equals` and `hashCode` agree, over fields that do not change while used as a key? Are boxed values or strings compared with `==`?
- With Spring: does a call within the same class skip the `@Transactional` or `@Cacheable` proxy? Does a checked exception leave the transaction committed? Is mutable state kept in a singleton bean?
- With JPA: does a loop load relations one by one? Is a lazy relation read after the session closed?
- Does a request binding accept fields the user must not set?
