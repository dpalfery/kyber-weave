using KyberWeave.Contracts.Host;
using KyberWeave.Domain.Host;

namespace KyberWeave.Tests.Fakes;

/// <summary>
/// The resources a test adds, laid over the ones a build ships: a name the test added answers from the test,
/// and every other name from the build. A test uses it to ship something this build does not.
/// </summary>
/// <param name="added">The resources the test adds.</param>
/// <param name="shipped">The resources behind them.</param>
public sealed class LayeredEmbeddedResources(IEmbeddedResources added, IEmbeddedResources shipped) : IEmbeddedResources
{
    /// <inheritdoc />
    public Stream OpenRead(string name)
    {
        try
        {
            return added.OpenRead(name);
        }
        catch (MissingEmbeddedResourceException)
        {
            return shipped.OpenRead(name);
        }
    }

    /// <inheritdoc />
    public string ReadAllText(string name)
    {
        using StreamReader reader = new(OpenRead(name), detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }
}
