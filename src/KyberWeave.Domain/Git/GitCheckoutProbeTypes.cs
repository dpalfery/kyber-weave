namespace KyberWeave.Domain.Git;

/// <summary>Where a checkout is: its branch and the git directory shared by every worktree of the repository.</summary>
/// <param name="Branch">The branch name, <c>detached</c>, or <c>unavailable</c>.</param>
/// <param name="Repository">The shared git directory, or <c>unavailable</c>.</param>
public sealed record GitCheckoutLocation(string Branch, string Repository);

/// <summary>The revision a checkout is at.</summary>
/// <param name="Revision">The short revision, or <c>unavailable</c>.</param>
/// <param name="Dirty"><c>yes</c>, <c>no</c> or <c>unknown</c>.</param>
public sealed record GitCheckoutRevision(string Revision, string Dirty);
