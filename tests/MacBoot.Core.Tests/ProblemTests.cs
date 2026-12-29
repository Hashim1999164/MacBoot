using System.Reflection;

namespace MacBoot.Core.Tests;

public class ProblemTests
{
    public static IEnumerable<Problem> All =>
    [
        .. typeof(Problems).GetProperties(BindingFlags.Public | BindingFlags.Static).Select(property => (Problem)property.GetValue(null)!),
        .. typeof(Problems).GetMethods(BindingFlags.Public | BindingFlags.Static).Where(method => !method.IsSpecialName)
            .Select(method => (Problem)method.Invoke(null, [.. method.GetParameters().Select(_ => (object)12_400_000_000L)])!),
    ];

    [Fact]
    public void Every_problem_says_what_happened_why_and_what_to_do() => Assert.All(All, problem =>
    {
        foreach (var text in new[] { problem.What, problem.Why, problem.Fix })
        {
            Assert.InRange(text.Length, 15, 200);
            Assert.EndsWith(".", text, StringComparison.Ordinal);
            Assert.True(char.IsUpper(text[0]) || char.IsDigit(text[0]), text);
            Assert.DoesNotContain("!", text, StringComparison.Ordinal);
        }
    });

    [Fact]
    public void No_problem_talks_like_a_programmer()
    {
        string[] jargon = ["exception", "null", "invalid", "error", "failed to", "IOCTL", "0x", "handle", "sector", "partition", "please"];
        Assert.All(All, problem => Assert.All(jargon, word =>
            Assert.DoesNotContain(word, $"{problem.What} {problem.Why} {problem.Fix}", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void Codes_are_unique_and_simple()
    {
        Assert.Equal(All.Count(), All.Select(problem => problem.Code).Distinct().Count());
        Assert.All(All, problem => Assert.Matches("^[a-z]+(-[a-z]+)*$", problem.Code));
    }
}
