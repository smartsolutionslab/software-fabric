using System.Text.RegularExpressions;

namespace Fabric.Packs.Tests;

/// <summary>
/// GitHub's expressions as far as the generated CI uses them in <c>if:</c>, <c>env:</c> and <c>outputs:</c>: strings,
/// contexts, <c>==</c>, <c>!=</c>, <c>!</c>, <c>&amp;&amp;</c>, <c>||</c>, parentheses and the four status functions. A
/// context nobody set is empty and strings compare ignoring case, as on GitHub. Anything else is refused, never guessed.
/// </summary>
internal sealed partial class CiExpression
{
    private readonly IReadOnlyDictionary<string, string> context;
    private readonly bool succeeded;
    private readonly bool cancelled;
    private readonly List<string> tokens;
    private int next;

    private CiExpression(string text, IReadOnlyDictionary<string, string> context, bool succeeded, bool cancelled)
    {
        this.context = context;
        this.succeeded = succeeded;
        this.cancelled = cancelled;
        tokens = [.. Token().Matches(text).Select(match => match.Value)];
        string.Concat(tokens).ShouldBe(Whitespace().Replace(text, ""), $"an expression this evaluator does not know: {text}");
    }

    /// <summary>
    /// Whether a job or step with this <c>if:</c> runs. <paramref name="succeeded"/> is what came before it: a job's
    /// needs, a step's earlier steps. A condition that names no status function also asks for <c>success()</c>.
    /// </summary>
    public static bool Runs(string? condition, IReadOnlyDictionary<string, string> context, bool succeeded, bool cancelled)
    {
        if (condition is null)
        {
            return succeeded && !cancelled;
        }

        var text = Wrapped().Match(condition) is { Success: true } wrapped ? wrapped.Groups[1].Value : condition;
        var holds = Truthy(Evaluate(text, context, succeeded, cancelled));
        return holds && (StatusFunction().IsMatch(text) || (succeeded && !cancelled));
    }

    /// <summary>The value with every <c>${{ … }}</c> in it replaced by what it says.</summary>
    public static string Expand(string value, IReadOnlyDictionary<string, string> context) =>
        Wrapped().Replace(value, match => Evaluate(match.Groups[1].Value, context, succeeded: true, cancelled: false));

    private static string Evaluate(string text, IReadOnlyDictionary<string, string> context, bool succeeded, bool cancelled)
    {
        var expression = new CiExpression(text, context, succeeded, cancelled);
        var value = expression.Or();
        expression.next.ShouldBe(expression.tokens.Count, text);
        return value;
    }

    private string Or()
    {
        var value = And();
        while (Take("||"))
        {
            var right = And();
            value = Truthy(value) ? value : right;
        }

        return value;
    }

    private string And()
    {
        var value = Comparison();
        while (Take("&&"))
        {
            var right = Comparison();
            value = Truthy(value) ? right : value;
        }

        return value;
    }

    private string Comparison()
    {
        var left = Operand();
        if (Take("=="))
        {
            return Text(string.Equals(left, Operand(), StringComparison.OrdinalIgnoreCase));
        }

        return Take("!=") ? Text(!string.Equals(left, Operand(), StringComparison.OrdinalIgnoreCase)) : left;
    }

    private string Operand()
    {
        if (Take("!"))
        {
            return Text(!Truthy(Operand()));
        }

        if (Take("("))
        {
            var value = Or();
            Take(")").ShouldBeTrue("an unclosed parenthesis");
            return value;
        }

        var token = tokens[next++];
        return token switch
        {
            "always()" => "true",
            "cancelled()" => Text(cancelled),
            "success()" => Text(succeeded && !cancelled),
            "failure()" => Text(!succeeded && !cancelled),
            "true" or "false" => token,
            ['\'', ..] => token[1..^1],
            _ => context.GetValueOrDefault(token, ""),
        };
    }

    private bool Take(string token)
    {
        if (next >= tokens.Count || tokens[next] != token)
        {
            return false;
        }

        next++;
        return true;
    }

    private static string Text(bool value) => value ? "true" : "false";

    private static bool Truthy(string value) => value is not ("" or "false");

    [GeneratedRegex(@"\$\{\{\s*(.*?)\s*\}\}")]
    private static partial Regex Wrapped();

    [GeneratedRegex(@"'[^']*'|\|\||&&|==|!=|!|(?:always|cancelled|success|failure)\(\)|[A-Za-z_][\w-]*(?:\.[\w-]+)*|[()]")]
    private static partial Regex Token();

    [GeneratedRegex(@"\b(?:always|cancelled|success|failure)\(\)")]
    private static partial Regex StatusFunction();

    [GeneratedRegex(@"\s")]
    private static partial Regex Whitespace();
}
