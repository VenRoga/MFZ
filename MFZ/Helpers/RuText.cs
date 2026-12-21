namespace MFZ.Helpers;

/// <summary>Русские окончания для чисел: «1 ролик», «3 ролика», «7 роликов».</summary>
public static class RuText
{
    public static string Plural(int n, string one, string few, string many)
    {
        var n100 = Math.Abs(n) % 100;
        var n10 = n100 % 10;
        var word = n100 is >= 11 and <= 14 ? many
            : n10 == 1 ? one
            : n10 is >= 2 and <= 4 ? few
            : many;
        return $"{n} {word}";
    }

    public static string Videos(int n) => Plural(n, "ролик", "ролика", "роликов");
}
