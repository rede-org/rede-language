namespace Rede.Language.Semantics;

/// <summary>
/// The value of a <c>Num</c> (S-NUM-1): an exact decimal of any size. It is kept as its shortest text, such as <c>-2.5</c>,
/// so two numbers are equal when their texts are. The analyzer never calculates with numbers, so it needs nothing more.
/// </summary>
public sealed record RedeNumber
{
    private RedeNumber(string text) => Text = text;

    public static RedeNumber Zero { get; } = new("0");

    /// <summary>
    /// Digits with <c>-</c> in front if it is negative, and a decimal point only if it isn't a whole number. There are no
    /// unneeded zeros on either side.
    /// </summary>
    public string Text { get; }

    public bool IsZero => Text == "0";

    /// <summary>Reads a number as source writes it (G-LEX-3): digits, optionally a <c>.</c> and more digits.</summary>
    public static RedeNumber FromSource(string digits)
    {
        var point = digits.IndexOf('.');
        var whole = (point < 0 ? digits : digits[..point]).TrimStart('0');
        var fraction = point < 0 ? "" : digits[(point + 1)..].TrimEnd('0');
        if (whole.Length == 0)
        {
            whole = "0";
        }

        return new RedeNumber(fraction.Length == 0 ? whole : $"{whole}.{fraction}");
    }

    public RedeNumber Negate() => IsZero ? this : new RedeNumber(Text[0] == '-' ? Text[1..] : "-" + Text);

    public override string ToString() => Text;
}
