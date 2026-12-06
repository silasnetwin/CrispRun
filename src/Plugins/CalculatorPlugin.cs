using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;

namespace CrispRun.Plugins;

internal static class CalculatorPlugin
{
    private static readonly Regex ExprPattern = new(@"^[\s\d\+\-\*\/\^\%\(\)\.\,]+$", RegexOptions.Compiled);
    private static readonly Regex FuncPattern = new(@"\b(sqrt|sin|cos|tan|log|ln|abs|ceil|floor|round|pi|e)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static SearchResult? TryEvaluate(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return null;
        var q = query.Trim();
        if (q.Length < 2) return null;

        // Must look like math: digits/operators or known functions
        bool hasOperator = q.Any(c => c is '+' or '*' or '/' or '^' or '%');
        bool hasFunc = FuncPattern.IsMatch(q);
        bool isSimpleArithmetic = hasOperator && q.Any(char.IsDigit);
        // Also allow things like "(2+3)" or "-5+3"
        bool looksMath = (isSimpleArithmetic || hasFunc) && (ExprPattern.IsMatch(q.ToLowerInvariant().Replace("sqrt","").Replace("sin","").Replace("cos","").Replace("tan","").Replace("log","").Replace("ln","").Replace("abs","").Replace("ceil","").Replace("floor","").Replace("round","").Replace("pi","").Replace("e","")) || hasFunc);

        // Simpler check: if it contains letters (other than allowed funcs) reject
        var stripped = FuncPattern.Replace(q, "");
        if (!ExprPattern.IsMatch(stripped)) return null;
        if (!hasOperator && !hasFunc) return null;
        if (!q.Any(char.IsDigit) && !q.Contains("pi", StringComparison.OrdinalIgnoreCase) && !q.Contains("e", StringComparison.OrdinalIgnoreCase)) return null;

        try
        {
            double value = Evaluate(q);
            if (double.IsNaN(value) || double.IsInfinity(value)) return null;
            string text = Format(value);
            return new SearchResult
            {
                Title = text,
                Subtitle = $"= {q}",
                Kind = ResultKind.Calculator,
                CopyText = text,
                Score = 1000,
                Badge = "calc",
                Execute = () => CopyToClipboard(text)
            };
        }
        catch
        {
            return null;
        }
    }

    private static double Evaluate(string expr)
    {
        string s = expr.Trim().ToLowerInvariant();
        s = s.Replace(",", ".");
        // constants
        s = ReplaceWord(s, "pi", Math.PI.ToString(CultureInfo.InvariantCulture));
        // standalone 'e' constant (careful not to replace in numbers like 1e3) - only when isolated
        s = Regex.Replace(s, @"(?<![0-9\.])e(?![0-9\+\-])", Math.E.ToString(CultureInfo.InvariantCulture));

        // handle ^ as power by transforming a^b patterns iteratively
        while (s.Contains('^'))
        {
            var m = Regex.Match(s, @"(\d+(?:\.\d+)?|\))\s*\^\s*(\d+(?:\.\d+)?|\()");
            if (!m.Success) break;
            // Use a simple recursive approach: find left and right operands
            s = ReplacePower(s);
        }

        // functions
        s = EvalFunctions(s);

        // percentage: convert "number%" to "(number/100)"
        s = Regex.Replace(s, @"(\d+(?:\.\d+)?)\s*%", "($1/100)");

        // Use DataTable.Compute for basic arithmetic
        var table = new DataTable { Locale = CultureInfo.InvariantCulture };
        // DataTable.Compute doesn't support ^ or functions, we handled them
        // but supports + - * / % (mod) - wait, % is mod in DataTable. We already converted % above for percent.
        // Only allow safe chars now
        if (!Regex.IsMatch(s, @"^[\s\d\+\-\*\/\%\(\)\.]+$")) throw new InvalidOperationException("bad expr");
        var result = table.Compute(s, null);
        return Convert.ToDouble(result, CultureInfo.InvariantCulture);
    }

    private static string ReplacePower(string s)
    {
        // find rightmost '^' and evaluate its immediate operands
        // supports parenthesized operands in a simple way
        int idx = s.IndexOf('^');
        if (idx < 0) return s;

        // left operand
        int leftEnd = idx - 1;
        while (leftEnd >= 0 && char.IsWhiteSpace(s[leftEnd])) leftEnd--;
        if (leftEnd < 0) throw new InvalidOperationException();
        int leftStart;
        string leftVal;
        if (s[leftEnd] == ')')
        {
            int depth = 0; leftStart = leftEnd;
            while (leftStart >= 0)
            {
                if (s[leftStart] == ')') depth++;
                else if (s[leftStart] == '(') { depth--; if (depth == 0) break; }
                leftStart--;
            }
            if (leftStart < 0) throw new InvalidOperationException();
            leftVal = s[leftStart..(leftEnd + 1)];
        }
        else
        {
            leftStart = leftEnd;
            while (leftStart >= 0 && (char.IsDigit(s[leftStart]) || s[leftStart] == '.')) leftStart--;
            leftStart++;
            leftVal = s[leftStart..(leftEnd + 1)];
        }

        // right operand
        int rightStart = idx + 1;
        while (rightStart < s.Length && char.IsWhiteSpace(s[rightStart])) rightStart++;
        if (rightStart >= s.Length) throw new InvalidOperationException();
        int rightEnd;
        string rightVal;
        if (s[rightStart] == '(')
        {
            int depth = 0; rightEnd = rightStart;
            while (rightEnd < s.Length)
            {
                if (s[rightEnd] == '(') depth++;
                else if (s[rightEnd] == ')') { depth--; if (depth == 0) break; }
                rightEnd++;
            }
            rightVal = s[rightStart..(rightEnd + 1)];
        }
        else
        {
            // allow leading minus for exponent
            rightEnd = rightStart;
            if (rightEnd < s.Length && s[rightEnd] == '-') rightEnd++;
            while (rightEnd < s.Length && (char.IsDigit(s[rightEnd]) || s[rightEnd] == '.')) rightEnd++;
            rightEnd--;
            rightVal = s[rightStart..(rightEnd + 1)];
        }

        double l = Evaluate(leftVal.Trim('(', ')'));
        double r = Evaluate(rightVal.Trim('(', ')'));
        double v = Math.Pow(l, r);
        return s[..leftStart] + v.ToString(CultureInfo.InvariantCulture) + s[(rightEnd + 1)..];
    }

    private static string EvalFunctions(string s)
    {
        // evaluate innermost function calls
        var funcs = new[] { "sqrt", "sin", "cos", "tan", "log", "ln", "abs", "ceil", "floor", "round" };
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var fn in funcs)
            {
                var pattern = $@"{fn}\s*\(([^()]+)\)";
                var m = Regex.Match(s, pattern, RegexOptions.IgnoreCase);
                if (!m.Success) continue;
                double inner = Evaluate(m.Groups[1].Value);
                double val = fn switch
                {
                    "sqrt" => Math.Sqrt(inner),
                    "sin" => Math.Sin(inner),
                    "cos" => Math.Cos(inner),
                    "tan" => Math.Tan(inner),
                    "log" => Math.Log10(inner),
                    "ln" => Math.Log(inner),
                    "abs" => Math.Abs(inner),
                    "ceil" => Math.Ceiling(inner),
                    "floor" => Math.Floor(inner),
                    "round" => Math.Round(inner),
                    _ => inner
                };
                s = s[..m.Index] + val.ToString(CultureInfo.InvariantCulture) + s[(m.Index + m.Length)..];
                changed = true;
                break;
            }
        }
        return s;
    }

    private static string ReplaceWord(string s, string word, string value)
    {
        return Regex.Replace(s, $@"\b{Regex.Escape(word)}\b", value);
    }

    private static string Format(double value)
    {
        // avoid floating noise
        double rounded = Math.Round(value, 10);
        if (Math.Abs(rounded - Math.Round(rounded)) < 1e-9)
            return ((long)Math.Round(rounded)).ToString(CultureInfo.InvariantCulture);
        return rounded.ToString("G10", CultureInfo.InvariantCulture);
    }

    public static void CopyToClipboard(string text)
    {
        try
        {
            var thread = new Thread(() => Clipboard.SetText(text));
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join(500);
        }
        catch { }
    }
}
