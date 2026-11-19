using System.Text;
using System.Text.RegularExpressions;
using TableForge.Dice;
using TableForge.Domain;

namespace TableForge.Export.Fgu;

/// <summary>
/// Result text as an FGU module holds it. CoreRPG reads every <c>[tag]</c> in a result (Lua <c>%[([^%]]+)%]</c>, left to
/// right): a dice tag is rolled and replaced by the number, "[2x]" repeats the row's links, and a tag that is the exact name of
/// any loaded table rolls that table. There is no escape character. Gidubba never interprets brackets, so every authored "[" that
/// would start such a tag gets an invisible <see cref="Protector"/> after it: the tag then starts with a character no dice,
/// multiplier or table name has, and stays literal (P1 §3, probe B13). Whether FGU draws it as nothing, and what story and parcel
/// output do with it, are live checks.
/// </summary>
public static partial class FguText
{
    /// <summary>ZERO WIDTH SPACE, written after an authored "[" that would start a CoreRPG tag.</summary>
    public const char Protector = '​';

    /// <summary>What preparing one text did, for the report.</summary>
    /// <param name="Protected">Authored "[" made literal.</param>
    /// <param name="Wrapped">Inline dice written as FGU rolls ("[2d6+1]"); only with the opt-in.</param>
    /// <param name="Detected">Inline dice Gidubba detects, wrapped or not.</param>
    /// <param name="KeptD66">Detected d66 dice left as text (FGU would roll 1–66).</param>
    /// <param name="KeptInBrackets">Detected dice left as text because authored brackets enclose them.</param>
    /// <param name="Removed">Characters XML 1.0 can't hold (control characters), removed.</param>
    public sealed record Changes(int Protected, int Wrapped, int Detected, int KeptD66, int KeptInBrackets, int Removed);

    /// <summary>A CoreRPG tag in a result text: where it starts and its inside.</summary>
    public sealed record Tag(int Index, int Length, string Inside);

    /// <summary>The tags CoreRPG finds in <paramref name="text"/>, exactly as its <c>gmatch</c> does.</summary>
    public static IReadOnlyList<Tag> Tags(string text) =>
        TagPattern().Matches(text).Select(m => new Tag(m.Index, m.Length, m.Groups[1].Value)).ToList();

    /// <summary>
    /// The text to write: line breaks as "\n", characters XML can't hold removed, trimmed, every authored "[" that would start a
    /// tag protected, and, with <paramref name="wrapInlineDice"/>, each inline dice expression Gidubba detects written as a roll.
    /// </summary>
    public static string Prepare(string? text, bool wrapInlineDice, out Changes changes)
    {
        var clean = new StringBuilder();
        var removed = 0;
        var lines = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var c = lines[i];
            if (char.IsHighSurrogate(c) && i + 1 < lines.Length && char.IsLowSurrogate(lines[i + 1])) clean.Append(c).Append(lines[++i]);
            else if (IsXmlChar(c) && !char.IsSurrogate(c)) clean.Append(c);
            else removed++;
        }
        var source = clean.ToString().Trim();

        // Inline dice: never d66, never inside authored brackets (a wrapped roll there would be part of the authored tag).
        var detected = InlineDiceDetector.FindAll(source);
        var authored = Tags(source);
        var wraps = new List<InlineDiceMatch>();
        int keptD66 = 0, keptInBrackets = 0;
        foreach (var match in detected)
        {
            if (match.Expression.IsD66) keptD66++;
            else if (authored.Any(t => match.Index > t.Index && match.Index < t.Index + t.Length)) keptInBrackets++;
            else if (wrapInlineDice) wraps.Add(match);
        }

        // A wrapped roll that CoreRPG would read as part of a longer tag (an unclosed authored "[" before it) stays text.
        string result;
        int protectedCount;
        while (true)
        {
            result = Build(source, wraps, out protectedCount, out var ours);
            var tags = Tags(result);
            var swallowed = wraps.Where((_, i) => !tags.Any(t => t.Index == ours[i] && t.Inside == Roll(wraps[i].Expression))).ToList();
            if (swallowed.Count == 0) break;
            keptInBrackets += swallowed.Count;
            wraps = wraps.Except(swallowed).ToList();
        }
        changes = new Changes(protectedCount, wraps.Count, detected.Count, keptD66, keptInBrackets, removed);
        return result;
    }

    /// <summary>"1d6", "2d6+1", "1d20-2": how a wrapped roll is written inside its brackets (CoreRPG's dice grammar).</summary>
    public static string Roll(DiceExpression dice) =>
        $"{dice.Count}d{dice.Sides}" + (dice.Modifier == 0 ? "" : dice.Modifier > 0 ? $"+{dice.Modifier}" : $"-{-dice.Modifier}");

    /// <summary>
    /// The text with the wrapped rolls in place and a <see cref="Protector"/> after every authored "[" that would start a tag in
    /// that text (a "[" with something other than "]" right after it and a "]" further on). <paramref name="ours"/> is where each
    /// wrapped roll's "[" ends up.
    /// </summary>
    private static string Build(string source, List<InlineDiceMatch> wraps, out int protectedCount, out int[] ours)
    {
        // First the text with the rolls, remembering which "[" are ours.
        var text = new StringBuilder();
        var mine = new HashSet<int>();
        ours = new int[wraps.Count];
        var copied = 0;
        for (var i = 0; i < wraps.Count; i++)
        {
            text.Append(source, copied, wraps[i].Index - copied);
            mine.Add(text.Length);
            text.Append('[').Append(Roll(wraps[i].Expression)).Append(']');
            copied = wraps[i].Index + wraps[i].Length;
        }
        text.Append(source, copied, source.Length - copied);
        var withRolls = text.ToString();

        // Then the protectors, after each authored "[" that starts a tag.
        var result = new StringBuilder(withRolls.Length + 4);
        protectedCount = 0;
        var shift = 0;
        var position = new int[wraps.Count];
        var rollStarts = mine.Order().ToList();
        for (var i = 0; i < withRolls.Length; i++)
        {
            var c = withRolls[i];
            if (mine.Contains(i)) position[rollStarts.IndexOf(i)] = i + shift;
            result.Append(c);
            if (c == '[' && !mine.Contains(i) && i + 1 < withRolls.Length && withRolls[i + 1] != ']' && withRolls.IndexOf(']', i + 1) > 0)
            {
                result.Append(Protector);
                protectedCount++;
                shift++;
            }
        }
        // wraps are in text order, so the i-th roll start is the i-th wrap
        for (var i = 0; i < wraps.Count; i++) ours[i] = position[i];
        return result.ToString();
    }

    /// <summary>What XML 1.0 can hold: tab, line feed, carriage return and everything from space up, except surrogates on their own and U+FFFE/FFFF.</summary>
    public static bool IsXmlChar(char c) => c is '\t' or '\n' or '\r' || (c >= 0x20 && c != '￾' && c != '￿');

    [GeneratedRegex(@"\[([^\]]+)\]")]
    private static partial Regex TagPattern();
}
