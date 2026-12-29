namespace MacBoot.Core;

/// <summary>
/// Something that went wrong, in words for the person using the app: what happened, why it may have happened, and what
/// to do about it. All of these texts live in <see cref="Problems"/>.
/// </summary>
public sealed record Problem(string Code, string What, string Why, string Fix);

/// <summary>An error that can be shown as it is. The inner exception holds the technical details, if there are any.</summary>
public sealed class MacBootException(Problem problem, Exception? inner = null) : Exception(problem.What, inner)
{
    public Problem Problem { get; } = problem;
}
