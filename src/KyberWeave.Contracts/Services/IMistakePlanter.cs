using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Contracts.Services;

/// <summary>Makes small mistakes on the changed lines of a file, each of which can be switched on alone.</summary>
public interface IMistakePlanter
{
    /// <summary>Whether this planter knows the language of a file.</summary>
    /// <param name="path">The file.</param>
    bool Reads(string path);

    /// <summary>Plants every mistake it can.</summary>
    /// <param name="path">The repository-relative file, for the mistakes' places.</param>
    /// <param name="text">Its text.</param>
    /// <param name="lines">The changed lines.</param>
    /// <param name="firstId">The number of the first mistake.</param>
    /// <param name="leaveOut">Numbers of mistakes that do not compile.</param>
    /// <param name="switchName">The name of the type that says which mistakes are on.</param>
    PlantedFile Plant(string path, string text, IReadOnlySet<int> lines, int firstId, IReadOnlySet<int> leaveOut, string switchName);

    /// <summary>Plants the mistakes that someone named.</summary>
    /// <param name="path">The repository-relative file, for the mistakes' places.</param>
    /// <param name="text">Its text.</param>
    /// <param name="asked">The mistakes, by number.</param>
    /// <param name="leaveOut">Numbers of mistakes that do not compile.</param>
    /// <param name="switchName">The name of the type that says which mistakes are on.</param>
    /// <returns>The file with every mistake that could be made; one that could not is missing from the list.</returns>
    PlantedFile PlantAsked(string path, string text, IReadOnlyDictionary<int, AskedMistake> asked, IReadOnlySet<int> leaveOut, string switchName);

    /// <summary>The source of the type that says which mistakes are on. It reads an environment variable.</summary>
    /// <param name="switchName">The name of the type.</param>
    /// <param name="variable">The environment variable that holds their numbers, with commas between them.</param>
    string Switch(string switchName, string variable);
}
