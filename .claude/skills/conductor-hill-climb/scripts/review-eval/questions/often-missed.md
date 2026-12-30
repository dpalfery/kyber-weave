<!-- files: * -->
# Often missed in any language

- **Right place.** Is each new file in the project, layer and folder the architecture documents give for that kind of thing? Is logic in a layer that should only hold data?
- **Uses what exists.** Is there already a type, helper or service that does this? Does the change go through the documented path (adapter, repository, shared client), or around it?
- **Other end.** What is written here must be read somewhere, and what is read here must be written somewhere, with the same name, order, unit and meaning. Which other place makes the same decision, and does it still agree?
- **Every sibling.** When one of several similar paths changes (install and update, create and edit, each platform, each scope), do the others need the same change?
- **Absent is not zero.** Can a missing, unreadable or failed value be taken for a real zero, empty list or "not found"?
- **Failure is visible.** Who learns that this failed, and is it the person who must act? Does one failure handler also swallow faults it was never meant for?
- **Half done.** If it stops after any one step, what is left behind, and does the next run repair it? Is a success reported as a failure, or the reverse?
- **Again and at once.** What if it runs twice, or two run together?
- **Shared things.** When this removes or replaces something, who else still depends on it?
- **Real inputs.** Which forms does the real producer send: missing, empty, a single item instead of a list, text instead of an object, odd spacing or case, a value from a newer version?
- **Trust.** Can text from outside reach a command, a query, a path, a page, a log line or a prompt without being made safe for that place? Is a permission checked on every way in?
- **Growth.** What grows without limit, and is it all read, held or sent at once?
- **Tests that can fail.** Which test would fail if this behaviour were removed? Does it go through the real dependency or only a fake? Which existing tests describe the old behaviour and now fail?
- **What was asked.** Is every part of the request done, on every path it covers? Does the change do something nobody asked for?
- **Told the truth.** Do comments, help text, messages and documents still say what the code does?
