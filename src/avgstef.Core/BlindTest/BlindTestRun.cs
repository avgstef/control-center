namespace avgstef.Core.BlindTest;

/// <summary>One of the two setups being compared.</summary>
public enum BlindChoice
{
    A,
    B,
}

/// <summary>What a blind test compares. The rates are display refresh rates; both are null for the test that runs inside avgstef.</summary>
public sealed record BlindTestDefinition(string Id, string NameA, string NameB, string Question, int? RateA = null, int? RateB = null)
{
    /// <summary>True when the test changes nothing on the PC and only uses avgstef's own window.</summary>
    public bool RunsInsideApp => RateA is null || RateB is null;
}

public sealed record BlindRound(int Number, BlindChoice Actual, BlindChoice Guess)
{
    public bool IsCorrect => Actual == Guess;
}

/// <summary>
/// The state of one blind test: a hidden random order, the guesses so far and the verdict. The order is drawn before
/// the first round and never shown until the last guess is in, so nothing can leak it.
/// </summary>
public sealed class BlindTestRun
{
    public const int DefaultRounds = 12;

    private readonly IReadOnlyList<BlindChoice> _order;
    private readonly List<BlindRound> _rounds = [];

    public BlindTestRun(BlindTestDefinition definition, IReadOnlyList<BlindChoice> order)
    {
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        ArgumentNullException.ThrowIfNull(order);
        ArgumentOutOfRangeException.ThrowIfZero(order.Count);
        _order = [.. order];
    }

    public static BlindTestRun Create(BlindTestDefinition definition, Random random, int rounds = DefaultRounds)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentOutOfRangeException.ThrowIfLessThan(rounds, 1);
        return new BlindTestRun(definition, Enumerable.Range(0, rounds).Select(_ => random.Next(2) == 0 ? BlindChoice.A : BlindChoice.B).ToList());
    }

    public BlindTestDefinition Definition { get; }

    public int TotalRounds => _order.Count;

    public int Answered => _rounds.Count;

    /// <summary>1-based number of the round being played.</summary>
    public int CurrentRound => Math.Min(Answered + 1, TotalRounds);

    public bool IsComplete => Answered == TotalRounds;

    /// <summary>The setup to show in the current round. For the code that applies it, never for the screen.</summary>
    public BlindChoice CurrentSetup => _order[CurrentRound - 1];

    public IReadOnlyList<BlindRound> Rounds => _rounds;

    public int Correct => _rounds.Count(r => r.IsCorrect);

    /// <summary>Records a guess. Returns false when the test is already over.</summary>
    public bool Guess(BlindChoice guess)
    {
        if (IsComplete)
        {
            return false;
        }

        _rounds.Add(new BlindRound(CurrentRound, CurrentSetup, guess));
        return true;
    }

    public BlindTestVerdict Verdict() => BlindTestVerdict.For(Correct, Answered);
}

/// <summary>What a score means. "Can tell" needs a score that luck alone reaches less than 5% of the time.</summary>
public sealed record BlindTestVerdict(int Correct, int Rounds, double LuckPercent, bool CanTell)
{
    public const double Threshold = 5;

    public static BlindTestVerdict For(int correct, int rounds)
    {
        var luck = ChanceOfAtLeast(correct, rounds) * 100;
        return new BlindTestVerdict(correct, rounds, luck, rounds > 0 && luck < Threshold);
    }

    /// <summary>The probability of getting at least <paramref name="correct"/> right by flipping a coin every round.</summary>
    public static double ChanceOfAtLeast(int correct, int rounds)
    {
        if (rounds <= 0 || correct <= 0)
        {
            return 1;
        }

        double ways = 0;
        double combination = 1;
        for (var k = 0; k <= rounds; k++)
        {
            if (k >= correct)
            {
                ways += combination;
            }

            combination = combination * (rounds - k) / (k + 1);
        }

        return ways / Math.Pow(2, rounds);
    }

    /// <summary>The lowest score that counts as a real difference.</summary>
    public static int NeededFor(int rounds)
        => Enumerable.Range(0, rounds + 1).FirstOrDefault(c => For(c, rounds).CanTell, rounds);
}

/// <summary>Which refresh rate tests a display allows, and how to switch without giving the answer away.</summary>
public static class BlindTestPlanner
{
    public const string PracticeId = "practice";

    public static BlindTestDefinition Practice { get; } = new(PracticeId, "Half speed", "Full speed", "A warm-up inside avgstef. Nothing on your PC changes.");

    /// <summary>The tests offered for a display. The warm-up is always there; the others need a screen faster than 60 Hz.</summary>
    public static IReadOnlyList<BlindTestDefinition> For(IReadOnlyList<int> availableRates)
    {
        ArgumentNullException.ThrowIfNull(availableRates);
        var tests = new List<BlindTestDefinition> { Practice };
        var rates = availableRates.Where(r => r >= 50).Distinct().Order().ToList();
        if (rates.Count < 2)
        {
            return tests;
        }

        var max = rates[^1];
        var slow = rates.LastOrDefault(r => r <= 60, rates[0]);
        if (max >= slow * 1.2)
        {
            tests.Add(Rate(slow, max, "Is your fast screen worth it to you?"));
        }

        var middle = rates.LastOrDefault(r => r > slow && r <= max * 0.85);
        if (middle > 0)
        {
            tests.Add(Rate(middle, max, "Do the last few hertz still matter?"));
        }

        return tests;
    }

    /// <summary>
    /// The refresh rates to step through before a round. Every round makes the same number of changes, even when the
    /// setup stays the same, so the number of screen blinks never gives the answer away. With only two rates to use,
    /// a round that must end on the other rate has one step fewer; the black screen covers the difference.
    /// </summary>
    public static IReadOnlyList<int> SwitchSteps(int current, int target, IReadOnlyList<int> availableRates)
    {
        ArgumentNullException.ThrowIfNull(availableRates);
        var detour = availableRates.Where(r => r != current && r != target && r >= 50).OrderBy(r => Math.Abs(r - target)).FirstOrDefault();
        if (detour > 0)
        {
            return [detour, target];
        }

        if (current != target)
        {
            return [target];
        }

        var other = availableRates.FirstOrDefault(r => r != target && r >= 50);
        return other > 0 ? [other, target] : [];
    }

    private static BlindTestDefinition Rate(int a, int b, string question)
        => new($"hz-{a}-{b}", $"{a}\u00A0Hz", $"{b}\u00A0Hz", question, a, b);
}
