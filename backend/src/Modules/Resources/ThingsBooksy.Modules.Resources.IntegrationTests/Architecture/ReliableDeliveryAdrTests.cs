using System.IO;
using System.Text.RegularExpressions;
using ThingsBooksy.Shared.IntegrationTests;
using Xunit;

namespace ThingsBooksy.Modules.Resources.IntegrationTests.Architecture;

/// <summary>
/// Story 017, AC-11: the architecture decision record
/// <c>.specify/decisions/ADR-003-reliable-integration-events.md</c> exists and describes the delivery
/// guarantee (at-least-once, effect once, no out-of-order overwrite), the transaction shape, the
/// retry-then-park rule with its numbers (5 attempts, waits of 1, 2, 4 and 8 s), the read-model copy
/// rule (version), and states plainly the residual risk the owner accepted: a parked member removal
/// means the removed person keeps access until someone acts manually.
///
/// The file is located from the test assembly up to the repository root (<see cref="RepositoryPaths"/>).
/// Phrases are matched case-insensitively, with the usual spelling variants.
/// </summary>
public class ReliableDeliveryAdrTests
{
    private const string AdrRelativePath = ".specify/decisions/ADR-003-reliable-integration-events.md";

    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant;

    [Fact]
    [Trait("AC", "AC-11")]
    public void ReadAdr_ReliableIntegrationEvents_ExistsAndDescribesGuaranteeRetryParkVersionRuleAndResidualRisk()
    {
        // Arrange
        var path = Path.Combine(RepositoryPaths.Root, AdrRelativePath);

        // Act
        Assert.True(File.Exists(path), $"The decision record {AdrRelativePath} does not exist.");
        var text = Regex.Replace(File.ReadAllText(path), @"\s+", " ");

        // Assert — delivery guarantee
        AssertStates(text, @"at[- ]least[- ]once", "the at-least-once delivery guarantee");
        AssertStates(text, @"(effect|applied|processed|handled)[^.]{0,60}\bonce\b|\bonce\b[^.]{0,40}\beffect|exactly[- ]once", "that the effect is applied once");
        AssertStates(text, @"out[- ]of[- ]order", "that an out-of-order event never overwrites a copy");

        // Assert — transaction shape (DEC-2)
        AssertStates(text, @"same (database )?transaction|one (database )?transaction|single (database )?transaction", "that the change and its events commit in one transaction");

        // Assert — retry-then-park rule with its numbers (DEC-6)
        AssertStates(text, @"retr(y|ies|ied)", "the retry rule");
        AssertStates(text, @"\bpark(ed|s|ing)?\b", "the park rule");
        AssertStates(text, @"(\b5\b|\bfive\b)[^.]{0,40}attempts|attempts[^.]{0,40}(\b5\b|\bfive\b)", "the limit of 5 attempts");
        AssertStates(text, @"\b1\b[^.]{0,20}\b2\b[^.]{0,20}\b4\b[^.]{0,25}\b8\b", "the waits of 1, 2, 4 and 8 s between attempts");

        // Assert — read-model copy rule (DEC-3, DEC-4, DEC-5)
        AssertStates(text, @"version[^.]{0,120}(higher|greater|lower|older|newer|<=|≤|>)|(higher|greater|lower|older|newer)[^.]{0,120}version", "the version rule of the read-model copies");

        // Assert — the accepted residual risk of a parked member removal
        AssertStates(text, @"residual risk", "the residual risk");
        AssertStates(text, @"(member )?removal[^.]{0,200}(keeps?|retains?) (its |their |his or her )?access|(keeps?|retains?) (its |their |his or her )?access[^.]{0,200}removal",
            "that a parked member removal leaves the removed person with access");
        AssertStates(text, @"manual(ly)?", "that only manual action restores the right state");
        AssertStates(text, @"accept(ed|s)?", "that the owner accepted the risk");
    }

    private static void AssertStates(string text, string pattern, string what)
        => Assert.True(Regex.IsMatch(text, pattern, Options), $"{AdrRelativePath} does not state {what} (pattern: {pattern}).");
}
