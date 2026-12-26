namespace KyberDash.Data.Tests.Collector;

/// <summary>Finds the documented field register in the repository the tests run from.</summary>
internal static class FieldRegisterLocation
{
    /// <summary>Returns the path of <c>docs/dash/field-register.md</c> under the repository root.</summary>
    internal static string ResolveFieldRegisterPath()
    {
        DirectoryInfo? current = new(AppContext.BaseDirectory);
        while (current is not null)
        {
            string slnCandidate = Path.Combine(current.FullName, "dash", "server", "KyberDash.sln");
            string docsCandidate = Path.Combine(current.FullName, "docs");
            if (File.Exists(slnCandidate) && Directory.Exists(docsCandidate))
            {
                return Path.Combine(docsCandidate, "dash", "field-register.md");
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException(
            $"Could not locate repository root containing 'dash/server/KyberDash.sln' from '{AppContext.BaseDirectory}'.");
    }
}
