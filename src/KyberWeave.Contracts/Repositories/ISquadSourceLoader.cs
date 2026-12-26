using KyberWeave.Core.Squad.Model;

namespace KyberWeave.Contracts.Repositories;

/// <summary>Loads and validates canonical Squad source from a directory.</summary>
public interface ISquadSourceLoader
{
    /// <summary>Loads the source under a root.</summary>
    SquadSource Load(string root);
}
