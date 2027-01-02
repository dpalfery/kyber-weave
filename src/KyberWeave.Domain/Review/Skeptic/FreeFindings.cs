namespace KyberWeave.Domain.Review.Skeptic;

/// <summary>Lines of one file, one after the other.</summary>
/// <param name="Path">The repository-relative file.</param>
/// <param name="First">The first line.</param>
/// <param name="Last">The last line.</param>
public sealed record LineRange(string Path, int First, int Last);

/// <summary>The changed lines that no test ran.</summary>
/// <param name="HasReport">Whether the test run wrote a coverage report at all.</param>
/// <param name="Measured">How many changed lines the reports know about.</param>
/// <param name="Lines">The lines no test ran.</param>
public sealed record UntestedLines(bool HasReport, int Measured, IReadOnlyList<LineRange> Lines);

/// <summary>A method the change adds or rewrites, and one elsewhere that looks like it.</summary>
/// <param name="Changed">The method of the change.</param>
/// <param name="Name">Its name.</param>
/// <param name="Other">The one that looks like it.</param>
/// <param name="OtherName">Its name.</param>
/// <param name="Likeness">How much of the shape of the two is the same, from 0 to 1.</param>
public sealed record SimilarMethods(LineRange Changed, string Name, LineRange Other, string OtherName, double Likeness)
{
    /// <summary>How many lines the two places share word for word, or 0 when the methods as a whole were compared.</summary>
    public int SameLines { get; init; }
}

/// <summary>A mistake made on purpose on a changed line.</summary>
/// <param name="Id">The number that switches it on.</param>
/// <param name="Path">The repository-relative file.</param>
/// <param name="Line">The line.</param>
/// <param name="What">What was changed, such as <c>== became !=</c>.</param>
/// <param name="Code">The code it was done to.</param>
public sealed record DeliberateMistake(int Id, string Path, int Line, string What, string Code);

/// <summary>One file with every mistake in it, each asleep until its number is switched on.</summary>
/// <param name="Text">The text of the file.</param>
/// <param name="Mistakes">The mistakes in it.</param>
public sealed record PlantedFile(string Text, IReadOnlyList<DeliberateMistake> Mistakes);

/// <summary>What came of breaking the change on purpose.</summary>
/// <param name="Tried">How many mistakes the tests ran against.</param>
/// <param name="NotTried">How many were left when the time was up.</param>
/// <param name="Unnoticed">The mistakes that no test noticed.</param>
/// <param name="Notes">What limits this result, in words for the report.</param>
public sealed record MistakeResult(int Tried, int NotTried, IReadOnlyList<DeliberateMistake> Unnoticed, IReadOnlyList<string> Notes)
{
    /// <summary>The numbers of the mistakes that a test noticed.</summary>
    public IReadOnlyList<int> Noticed { get; init; } = [];
}
