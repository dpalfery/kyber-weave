using KyberWeave.Core.Configuration;
using KyberWeave.Domain.Docs;

namespace KyberWeave.Contracts.Services;

/// <summary>
/// Builds one task's prompt: the task's own text, the host facts, the shared rules, the parent
/// technology's rules and skills, then the technology's rules, skills and standard, each inside a named tag.
/// </summary>
/// <remarks>
/// One service, three callers — the dispatch hook, the docs tool and <c>docs packet</c> — so the same task
/// always yields the same text and the tool can never describe a prompt the worker did not receive. Nothing
/// is written: the prompt is not stored in the task file or any tracked file, so the task file's digest is
/// unaffected.
/// </remarks>
public interface ITaskPromptService
{
    /// <summary>Builds the prompt for <paramref name="request"/>, or says why it could not be built.</summary>
    /// <param name="request">The task or technology to build for, and the retry facts when there are some.</param>
    /// <param name="config">The effective host configuration, which holds the prompt budget.</param>
    TaskPromptResult Build(TaskPromptRequest request, KyberWeaveConfig config);

    /// <summary>
    /// Builds the prompt for <paramref name="request"/> without blocking a thread, checking the task file it comes
    /// from asynchronously, or says why it could not be built.
    /// </summary>
    /// <param name="request">The task or technology to build for, and the retry facts when there are some.</param>
    /// <param name="config">The effective host configuration, which holds the prompt budget.</param>
    /// <param name="cancellationToken">Cancels the task-file check.</param>
    /// <returns>The prompt, or the refusal that replaced it.</returns>
    Task<TaskPromptResult> BuildAsync(
        TaskPromptRequest request,
        KyberWeaveConfig config,
        CancellationToken cancellationToken = default);
}
